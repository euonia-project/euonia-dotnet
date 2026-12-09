using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Moq;
using Nerosoft.Euonia.Repository;
using Nerosoft.Euonia.Repository.Mongo;

namespace Nerosoft.Euonia.Repository.Tests.ChangeTracking;

/// <summary>
/// 验证 MongoDB 仓储的变更跟踪：登记、延迟写入、自动保存与主键处理。
/// </summary>
public sealed class MongoChangeTrackingTests
{
	private readonly List<BsonDocument> _inserted = [];
	private readonly List<BsonValue> _updates = [];
	private readonly List<BsonValue> _deletes = [];

	/// <summary>
	/// <c>autoSave: false</c> 时插入只登记变更，保存时才真正写入。
	/// </summary>
	[Fact]
	public async Task InsertAsync_WithoutAutoSave_ShouldDeferWrite()
	{
		var (context, _) = CreateContext();
		using (context)
		{
			var cancellationToken = TestContext.Current.CancellationToken;
			var repository = CreateRepository(context);
			var order = NewOrder("SO-1");

			await repository.InsertAsync(order, autoSave: false, cancellationToken);

			Assert.Empty(_inserted);
			Assert.Same(order, Assert.Single(context.GetTrackedEntries()));

			var affected = await context.SaveChangesAsync(cancellationToken);

			Assert.Equal(1, affected);
			Assert.Single(_inserted);
			Assert.Equal("SO-1", _inserted[0]["Number"].AsString);
			Assert.Equal(MongoDB.Bson.ObjectId.Parse(order.Id), _inserted[0]["_id"].AsObjectId);
		}
	}

	/// <summary>
	/// <c>autoSave: true</c> 时插入立即写入，无需再次调用保存。
	/// </summary>
	[Fact]
	public async Task InsertAsync_WithAutoSave_ShouldWriteImmediately()
	{
		var (context, _) = CreateContext();
		using (context)
		{
			var cancellationToken = TestContext.Current.CancellationToken;
			var repository = CreateRepository(context);

			await repository.InsertAsync(NewOrder("SO-2"), cancellationToken: cancellationToken);

			Assert.Single(_inserted);
			Assert.Equal(0, await context.SaveChangesAsync(cancellationToken));
		}
	}

	/// <summary>
	/// 从数据存储读取并跟踪的实体被直接修改后，保存会将其识别为更新。
	/// </summary>
	[Fact]
	public async Task SaveChanges_ShouldDetectDirectMutationOfTrackedEntity()
	{
		var (context, _) = CreateContext();
		using (context)
		{
			var cancellationToken = TestContext.Current.CancellationToken;
			var order = NewOrder("SO-3");
			context.ChangeTracker.TrackUnchanged(order);

			order.Amount = 42m;
			var affected = await context.SaveChangesAsync(cancellationToken);

			Assert.Equal(1, affected);
			var update = Assert.Single(_updates).AsBsonDocument;
			Assert.Equal(42m, update["$set"]["Amount"].AsDecimal);
		}
	}

	/// <summary>
	/// 跟踪实体被修改后又恢复原值时，保存不会产生写入。
	/// </summary>
	[Fact]
	public async Task SaveChanges_ShouldIgnoreEntityRestoredToOriginalValue()
	{
		var (context, _) = CreateContext();
		using (context)
		{
			var cancellationToken = TestContext.Current.CancellationToken;
			var order = NewOrder("SO-4");
			context.ChangeTracker.TrackUnchanged(order);

			order.Number = "changed";
			Assert.Equal(MongoEntityState.Modified, Assert.Single(context.ChangeTracker.DetectChanges()).State);

			order.Number = "SO-4";
			Assert.Equal(MongoEntityState.Unchanged, Assert.Single(context.ChangeTracker.DetectChanges()).State);
			Assert.Equal(0, await context.SaveChangesAsync(cancellationToken));
			Assert.Empty(_updates);
		}
	}

	/// <summary>
	/// 删除只登记变更，保存时按主键删除并移出跟踪器。
	/// </summary>
	[Fact]
	public async Task DeleteAsync_WithAutoSave_ShouldDeleteAndUntrack()
	{
		var (context, _) = CreateContext();
		using (context)
		{
			var cancellationToken = TestContext.Current.CancellationToken;
			var repository = CreateRepository(context);
			var order = NewOrder("SO-5");
			context.ChangeTracker.TrackUnchanged(order);

			await repository.DeleteAsync(order, cancellationToken: cancellationToken);

			var filter = Assert.Single(_deletes).AsBsonDocument;
			Assert.Equal(MongoDB.Bson.ObjectId.Parse(order.Id), filter["_id"].AsObjectId);
			Assert.Empty(context.GetTrackedEntries());
		}
	}

	/// <summary>
	/// 同一个实体先登记插入再登记删除时，两张操作都不应发送到数据存储。
	/// </summary>
	[Fact]
	public async Task InsertThenDelete_ShouldCancelBothWrites()
	{
		var (context, _) = CreateContext();
		using (context)
		{
			var cancellationToken = TestContext.Current.CancellationToken;
			var repository = CreateRepository(context);
			var order = NewOrder("SO-6");

			await repository.InsertAsync(order, autoSave: false, cancellationToken);
			await repository.DeleteAsync(order, autoSave: false, cancellationToken);

			Assert.Empty(context.GetTrackedEntries());
			Assert.Equal(0, await context.SaveChangesAsync(cancellationToken));
			Assert.Empty(_inserted);
			Assert.Empty(_deletes);
		}
	}

	/// <summary>
	/// 按键读取的实体默认进入变更跟踪，保存前被直接修改时会被识别为更新。
	/// </summary>
	[Fact]
	public async Task GetAsync_ShouldTrackEntityByDefault()
	{
		var order = NewOrder("SO-7");
		var (context, database) = CreateContext();
		using (context)
		{
			var entities = new Mock<IMongoCollection<TrackedOrder>>();
			var cursor = new Mock<IAsyncCursor<TrackedOrder>>();
			cursor.SetupSequence(c => c.MoveNextAsync(It.IsAny<CancellationToken>()))
			      .ReturnsAsync(true)
			      .ReturnsAsync(false);
			cursor.SetupSequence(c => c.MoveNext(It.IsAny<CancellationToken>()))
			      .Returns(true)
			      .Returns(false);
			cursor.SetupGet(c => c.Current).Returns([order]);
			entities.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<TrackedOrder>>(), It.IsAny<FindOptions<TrackedOrder>>(), It.IsAny<CancellationToken>()))
			        .ReturnsAsync(cursor.Object);
			database.Setup(d => d.GetCollection<TrackedOrder>(It.IsAny<string>(), It.IsAny<MongoCollectionSettings>()))
			        .Returns(entities.Object);

			var repository = CreateRepository(context);
			var result = await repository.GetAsync(order.Id, TestContext.Current.CancellationToken);

			Assert.Same(order, result);
			Assert.Same(order, Assert.Single(context.GetTrackedEntries()));
		}
	}

	private static TrackedOrder NewOrder(string number)
	{
		return new TrackedOrder
		{
			Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
			Number = number,
			Amount = 1m
		};
	}

	private static MongoRepository<TrackingContext, TrackedOrder, string> CreateRepository(TrackingContext context)
	{
		return new MongoRepository<TrackingContext, TrackedOrder, string>(new FakeContextProvider(context));
	}

	private (TrackingContext Context, Mock<IMongoDatabase> Database) CreateContext()
	{
		var collection = new Mock<IMongoCollection<BsonDocument>>();

		collection
			.Setup(c => c.InsertOneAsync(It.IsAny<BsonDocument>(), It.IsAny<InsertOneOptions>(), It.IsAny<CancellationToken>()))
			.Callback<BsonDocument, InsertOneOptions, CancellationToken>((document, _, _) => _inserted.Add(document))
			.Returns(Task.CompletedTask);

		collection
			.Setup(c => c.UpdateOneAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<UpdateDefinition<BsonDocument>>(), It.IsAny<UpdateOptions>(), It.IsAny<CancellationToken>()))
			.Callback<FilterDefinition<BsonDocument>, UpdateDefinition<BsonDocument>, UpdateOptions, CancellationToken>(
				(_, update, _, _) => _updates.Add(Render(update)))
			.ReturnsAsync(new UpdateResult.Acknowledged(1, 1, null));

		collection
			.Setup(c => c.DeleteOneAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<CancellationToken>()))
			.Callback<FilterDefinition<BsonDocument>, CancellationToken>((filter, _) => _deletes.Add(Render(filter)))
			.ReturnsAsync(new DeleteResult.Acknowledged(1));

		var session = new Mock<IClientSessionHandle>();
		session.SetupGet(s => s.IsInTransaction).Returns(false);

		var client = new Mock<IMongoClient>();
		client.Setup(c => c.StartSession(It.IsAny<ClientSessionOptions>(), It.IsAny<CancellationToken>()))
		      .Returns(session.Object);

		var database = new Mock<IMongoDatabase>();
		database.SetupGet(d => d.Client).Returns(client.Object);
		database.Setup(d => d.GetCollection<BsonDocument>(It.IsAny<string>(), It.IsAny<MongoCollectionSettings>()))
		        .Returns(collection.Object);

		return (new TrackingContext(database.Object), database);
	}

	private static BsonValue Render<T>(FilterDefinition<T> filter)
	{
		return filter.Render(new RenderArgs<T>(BsonSerializer.SerializerRegistry.GetSerializer<T>(), BsonSerializer.SerializerRegistry));
	}

	private static BsonValue Render<T>(UpdateDefinition<T> update)
	{
		return update.Render(new RenderArgs<T>(BsonSerializer.SerializerRegistry.GetSerializer<T>(), BsonSerializer.SerializerRegistry));
	}

	private sealed class FakeContextProvider(TrackingContext context) : IContextProvider
	{
		public TContext GetContext<TContext>()
			where TContext : class, IRepositoryContext
		{
			return (TContext)(object)context;
		}

		public void SetFactory<TContext>(Func<TContext> factory)
			where TContext : class, IRepositoryContext
		{
		}
	}

	private sealed class TrackingContext : DataContextBase<TrackingContext>
	{
		public TrackingContext(IMongoDatabase database)
			: base(database, NullLoggerFactory.Instance)
		{
		}

		protected override bool EnabledPublishEvents => false;

		protected override void OnModelCreating(ModelBuilder builder)
		{
			builder.For<TrackedOrder>(profile =>
			{
				profile.ToCollection("tracked_orders");
				profile.HasKey(order => order.Id);
			});
		}
	}

	public sealed class TrackedOrder : IEntity<string>
	{
		public string Id { get; set; } = string.Empty;

		public string Number { get; set; } = string.Empty;

		public decimal Amount { get; set; }

		public object[] GetKeys()
		{
			return [Id];
		}
	}
}
