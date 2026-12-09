using System.ComponentModel;
using System.Data;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Nerosoft.Euonia.Repository.Mongo;

/// <summary>
/// MongoDB 的 <see cref="IRepositoryContext"/> 抽象实现。
/// </summary>
/// <typeparam name="TContext">MongoDB 数据上下文的类型。</typeparam>
public abstract class DataContextBase<TContext> : MongoDbContext, IRepositoryContext
	where TContext : MongoDbContext, IRepositoryContext
{
	private readonly ILogger<TContext> _logger;

	/// <summary>
	/// 使用数据库和日志记录器初始化 <see cref="DataContextBase{TContext}"/> 的新实例。
	/// </summary>
	/// <param name="database">要使用的 MongoDB 数据库。</param>
	/// <param name="logger">用于创建数据上下文日志记录器的日志工厂。</param>
	protected DataContextBase(IMongoDatabase database, ILoggerFactory logger)
		: this(database, logger, null)
	{
	}

	/// <summary>
	/// 使用数据库和日志记录器初始化 <see cref="DataContextBase{TContext}"/> 的新实例。
	/// </summary>
	/// <param name="database">要使用的 MongoDB 数据库。</param>
	/// <param name="logger">用于创建数据上下文日志记录器的日志工厂。</param>
	/// <param name="cacheManager">可选的实体缓存管理器。</param>
	protected DataContextBase(IMongoDatabase database, ILoggerFactory logger, IEntityCacheManager? cacheManager = null)
		: base(database, cacheManager)
	{
		Session = Database.Client.StartSession();
		_logger = logger.CreateLogger<TContext>();
		//using (var cursor = database.Watch())
		//{
		//    foreach (var change in cursor.ToEnumerable())
		//    {
		//        change.
		//    }
		//}
	}

	/// <inheritdoc />
	public void Dispose()
	{
		ChangeTracker.Clear();
		Session.Dispose();
		GC.SuppressFinalize(this);
	}

	/// <summary>
	/// 获取一个值，指示是否启用事件发布。
	/// </summary>
	protected abstract bool EnabledPublishEvents { get; }

	/// <summary>
	/// 获取会话句柄。
	/// </summary>
	protected IClientSessionHandle Session { get; }

	/// <summary>
	/// 获取当前上下文实例的唯一标识。
	/// </summary>
	/// <remarks>
	/// 此前该属性返回 <c>Guid.NewGuid()</c>，每次读取都是一个新的值，
	/// 任何以它为键、为日志关联标识或为幂等依据的逻辑都失效。现改为实例创建时固定一次。
	/// </remarks>
	public Guid Id { get; } = Guid.NewGuid();

	/// <summary>
	/// 获取数据提供程序名称。
	/// </summary>
	public virtual string Provider => "MongoDB";

	/// <inheritdoc />
	public IQueryable<TEntity> SetOf<TEntity>()
		where TEntity : class
	{
		return Queryable<TEntity>();
	}

	/// <inheritdoc />
	public IDbConnection GetConnection()
	{
		throw new NotSupportedException();
	}

	/// <inheritdoc />
	public IDbTransaction GetTransaction()
	{
		throw new NotSupportedException();
	}

	/// <inheritdoc />
	/// <remarks>
	/// 先检测已跟踪实体自读取以来是否被直接修改，再按登记顺序写入数据存储。
	/// 存在活动事务时所有写入复用同一个会话，由事务的提交或回滚决定最终结果。
	/// </remarks>
	public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
	{
		var entries = ChangeTracker.DetectChanges();
		if (entries.Count == 0)
		{
			return 0;
		}

		// 只有显式开启的事务才需要把会话传给驱动；普通写入不绑定会话，避免单机部署的额外约束。
		var session = Session.IsInTransaction ? Session : null;
		var affected = 0;

		foreach (var entry in entries)
		{
			switch (entry.State)
			{
				case MongoEntityState.Added:
					affected += await InsertEntryAsync(entry, session, cancellationToken).ConfigureAwait(false);
					break;
				case MongoEntityState.Modified:
					affected += await UpdateEntryAsync(entry, session, cancellationToken).ConfigureAwait(false);
					break;
				case MongoEntityState.Deleted:
					affected += await DeleteEntryAsync(entry, session, cancellationToken).ConfigureAwait(false);
					break;
				default:
					continue;
			}

			// 每条写入成功后立即更新跟踪状态；中途失败时已成功的条目不会在重试中重复写入。
			ChangeTracker.AcceptChanges(entry);
		}

		return affected;
	}

	/// <inheritdoc />
	public Task BeginTransactionAsync(CancellationToken cancellationToken = default)
	{
		Session.StartTransaction();
		return Task.CompletedTask;
	}

	/// <inheritdoc />
	public async Task CommitAsync(CancellationToken cancellationToken = default)
	{
		await Session.CommitTransactionAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			// 事务内的保存发生在提交前，提交后再次失效，避免其他会话在提交前重新缓存旧数据。
			await InvalidateAllQueryCachesAsync(cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 缓存失效失败不应影响事务结果。
		}
	}

	/// <inheritdoc />
	public Task RollbackAsync(CancellationToken cancellationToken = default)
	{
		return Session.AbortTransactionAsync(cancellationToken);
	}

	/// <inheritdoc />
	public virtual IEnumerable<object> GetTrackedEntries()
	{
		return ChangeTracker.Entries.Select(entry => entry.Entity).ToList();
	}

	private async Task<int> InsertEntryAsync(MongoEntityEntry entry, IClientSessionHandle? session, CancellationToken cancellationToken)
	{
		StampTenant(entry.Entity);

		var profile = GetProfile(entry.EntityType);
		var collection = Collection(entry.EntityType);
		var document = entry.Entity.ToBsonDocument(entry.EntityType);
		var options = new InsertOneOptions { BypassDocumentValidation = profile.BypassDocumentValidation };

		if (session is null)
		{
			await collection.InsertOneAsync(document, options, cancellationToken).ConfigureAwait(false);
		}
		else
		{
			await collection.InsertOneAsync(session, document, options, cancellationToken).ConfigureAwait(false);
		}

		ApplyGeneratedKey(entry.Entity, document, profile);
		if (document.TryGetValue("_id", out var key))
		{
			await InvalidateEntityCacheByKeyAsync(entry.EntityType, key, cancellationToken).ConfigureAwait(false);
		}

		await InvalidateQueryCacheAsync(entry.EntityType, cancellationToken).ConfigureAwait(false);
		return 1;
	}

	private async Task<int> UpdateEntryAsync(MongoEntityEntry entry, IClientSessionHandle? session, CancellationToken cancellationToken)
	{
		StampTenant(entry.Entity);

		var collection = Collection(entry.EntityType);
		var document = entry.Entity.ToBsonDocument(entry.EntityType);
		if (!TryGetDocumentKey(document, out var key))
		{
			throw CreateMissingKeyException(entry.EntityType);
		}

		// _id 是不可变字段，不能出现在 $set 中；其值已用于构造过滤器。
		document.Remove("_id");
		if (document.ElementCount == 0)
		{
			return 0;
		}

		var filter = Builders<BsonDocument>.Filter.And(GetTenantFilter(entry.EntityType), Builders<BsonDocument>.Filter.Eq("_id", key));
		var update = new BsonDocument("$set", document);
		var result = session is null
			? await collection.UpdateOneAsync(filter, update, cancellationToken: cancellationToken).ConfigureAwait(false)
			: await collection.UpdateOneAsync(session, filter, update, cancellationToken: cancellationToken).ConfigureAwait(false);

		await InvalidateEntityCacheByKeyAsync(entry.EntityType, key, cancellationToken).ConfigureAwait(false);
		await InvalidateEntityCacheByEntityAsync(entry.Entity, entry.EntityType, cancellationToken).ConfigureAwait(false);
		await InvalidateQueryCacheAsync(entry.EntityType, cancellationToken).ConfigureAwait(false);
		return (int)result.ModifiedCount;
	}

	private async Task<int> DeleteEntryAsync(MongoEntityEntry entry, IClientSessionHandle? session, CancellationToken cancellationToken)
	{
		StampTenant(entry.Entity);

		var collection = Collection(entry.EntityType);
		var document = entry.OriginalDocument ?? entry.Entity.ToBsonDocument(entry.EntityType);
		if (!TryGetDocumentKey(document, out var key))
		{
			throw CreateMissingKeyException(entry.EntityType);
		}

		var filter = Builders<BsonDocument>.Filter.And(GetTenantFilter(entry.EntityType), Builders<BsonDocument>.Filter.Eq("_id", key));
		var result = session is null
			? await collection.DeleteOneAsync(filter, cancellationToken).ConfigureAwait(false)
			: await collection.DeleteOneAsync(session, filter, null, cancellationToken).ConfigureAwait(false);

		await InvalidateEntityCacheByKeyAsync(entry.EntityType, key, cancellationToken).ConfigureAwait(false);
		await InvalidateEntityCacheByEntityAsync(entry.Entity, entry.EntityType, cancellationToken).ConfigureAwait(false);
		await InvalidateQueryCacheAsync(entry.EntityType, cancellationToken).ConfigureAwait(false);
		return (int)result.DeletedCount;
	}

	/// <summary>
	/// 从 BSON 文档中读取 <c>_id</c>，并排除空值。
	/// </summary>
	/// <param name="document">包含主键的 BSON 文档。</param>
	/// <param name="key">读取到的主键值。</param>
	/// <returns>存在非空主键时返回 <see langword="true"/>，否则返回 <see langword="false"/>。</returns>
	private static bool TryGetDocumentKey(BsonDocument document, out BsonValue key)
	{
		if (document.TryGetValue("_id", out key) && !IsEmptyKey(key))
		{
			return true;
		}

		key = BsonNull.Value;
		return false;
	}

	private static bool IsEmptyKey(BsonValue key)
	{
		return key.IsBsonNull
		       || (key.IsObjectId && key.AsObjectId == MongoDB.Bson.ObjectId.Empty)
		       || (key.IsString && string.IsNullOrEmpty(key.AsString));
	}

	/// <summary>
	/// 把驱动在插入时生成的主键回写到实体，调用方无需再依赖返回的文档。
	/// </summary>
	/// <param name="entity">被插入的实体。</param>
	/// <param name="document">插入后包含 <c>_id</c> 的 BSON 文档。</param>
	/// <param name="profile">该实体的模型配置。</param>
	private static void ApplyGeneratedKey(object entity, BsonDocument document, ModelProfile profile)
	{
		if (!TryGetDocumentKey(document, out var key))
		{
			return;
		}

		var property = entity.GetType().GetProperty(profile.KeyName ?? "Id");
		if (property is null || !property.CanWrite || !IsDefaultKey(property.GetValue(entity), property.PropertyType))
		{
			return;
		}

		var converted = ConvertKey(key, property.PropertyType);
		if (converted is not null)
		{
			property.SetValue(entity, converted);
		}
	}

	private static bool IsDefaultKey(object? value, Type keyType)
	{
		return value switch
		{
			null => true,
			string text => string.IsNullOrEmpty(text),
			MongoDB.Bson.ObjectId id => id == MongoDB.Bson.ObjectId.Empty,
			_ when keyType.IsValueType => value.Equals(Activator.CreateInstance(keyType)),
			_ => false
		};
	}

	private static object? ConvertKey(BsonValue key, Type keyType)
	{
		try
		{
			if (keyType == typeof(MongoDB.Bson.ObjectId))
			{
				return key.IsObjectId ? key.AsObjectId : MongoDB.Bson.ObjectId.Parse(key.AsString);
			}

			var text = key.IsObjectId ? key.AsObjectId.ToString() : key.AsString;
			if (keyType == typeof(string))
			{
				return text;
			}

			return TypeDescriptor.GetConverter(keyType).ConvertFromInvariantString(text);
		}
		catch (Exception)
		{
			// 写入已经成功，无法转换主键时保留实体原有值，避免把成功写入报告为失败。
			return null;
		}
	}

	private static InvalidOperationException CreateMissingKeyException(Type entityType)
	{
		return new InvalidOperationException(string.Format(Resources.IDS_ENTITY_KEY_REQUIRED, entityType.FullName ?? entityType.Name));
	}

}
