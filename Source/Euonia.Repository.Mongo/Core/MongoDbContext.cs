using System.Linq.Expressions;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Linq;

namespace Nerosoft.Euonia.Repository.Mongo;

/// <summary>
/// 抽象的 Mongo 数据库上下文。
/// </summary>
public abstract class MongoDbContext : IEntityQueryCache
{
	/// <summary>
	/// 获取 Mongo 数据库。
	/// </summary>
	protected IMongoDatabase Database { get; }

	private readonly ModelProfileContainer _container;
	private readonly IEntityCacheManager? _cacheManager;

	// 必须允许驱动在插入时分配 Id：ModelBuilder 注册的 Id 生成器只会在此开关为 true 时生效。
	// 手动赋值的 Id 不会被覆盖，驱动仅在 Id 为默认值时生成。
	private readonly MongoCollectionSettings _collectionSettings = new() { AssignIdOnInsert = true };

	/// <summary>
	/// 初始化 <see cref="MongoDbContext"/> 类的新实例。
	/// </summary>
	/// <param name="database">该上下文使用的 Mongo 数据库实例，所有集合操作均基于此数据库。</param>
	/// <param name="cacheManager">可选的实体缓存管理器。</param>
	/// <remarks>
	/// 构造时按当前上下文的运行时类型获取模型配置，<see cref="OnModelCreating"/> 对每个上下文类型只执行一次。
	/// </remarks>
	protected MongoDbContext(IMongoDatabase database, IEntityCacheManager? cacheManager = null)
	{
		_container = ModelProfileContainer.GetInstance(GetType(), OnModelCreating);
		Database = database;
		_cacheManager = cacheManager;
	}

	/// <summary>
	/// 获取当前上下文的变更跟踪器。
	/// </summary>
	/// <remarks>
	/// 仓储通过该跟踪器登记插入、修改与删除操作，实际写入由数据上下文的
	/// <see cref="IRepositoryContext.SaveChangesAsync"/> 统一完成。
	/// </remarks>
	internal MongoChangeTracker ChangeTracker { get; } = new();

	/// <summary>
	/// 构建模型配置的逻辑。
	/// </summary>
	/// <param name="builder">用于注册集合名称、主键与属性映射的模型构建器。</param>
	/// <remarks>派生类重写此方法以配置模型；默认实现不添加任何配置。</remarks>
	protected virtual void OnModelCreating(ModelBuilder builder)
	{
	}

	/// <summary>
	/// 获取指定类型的 Mongo 集合。
	/// </summary>
	/// <typeparam name="T">集合的文档类型，必须为引用类型。</typeparam>
	/// <returns>集合名称取自 <typeparamref name="T"/> 的模型配置，未配置时使用类型名；该集合启用了插入时自动分配 Id。</returns>
	public IMongoCollection<T> Collection<T>()
		where T : class
	{
		var type = typeof(T);
		var profile = _container.GetProfile<T>();
		return Database.GetCollection<T>(profile.CollectionName ?? type.Name, _collectionSettings);
	}

	/// <summary>
	/// 获取指定类型的 Mongo 集合。
	/// </summary>
	/// <param name="type">要获取集合的模型类型，其集合名取自该类型的模型配置，未配置时使用类型名。</param>
	/// <returns>以 <see cref="BsonDocument"/> 为文档类型的集合，启用了插入时自动分配 Id。</returns>
	public IMongoCollection<BsonDocument> Collection(Type type)
	{
		var profile = _container.GetProfile(type);
		return Database.GetCollection<BsonDocument>(profile.CollectionName ?? type.Name, _collectionSettings);
	}

	/// <summary>
	/// 获取指定类型的模型配置。
	/// </summary>
	/// <param name="type">要查询配置的模型类型。</param>
	/// <returns>模型配置；未注册时返回默认配置。</returns>
	internal ModelProfile GetProfile(Type type)
	{
		return _container.GetProfile(type);
	}

	/// <summary>
	/// 获取应用了租户过滤器的可查询集合；非租户上下文返回普通查询。
	/// </summary>
	/// <typeparam name="T">实体类型。</typeparam>
	/// <returns>可直接继续组合 LINQ 的查询。</returns>
	internal IQueryable<T> Queryable<T>()
		where T : class
	{
		var query = Collection<T>().AsQueryable();
		var filter = GetTenantFilter<T>();

		// 非租户实体或全租户只读作用域注入空过滤器；直接返回可避免给普通查询增加无谓的注入。
		return ReferenceEquals(filter, FilterDefinition<T>.Empty) ? query : query.Where(_ => filter.Inject());
	}

	/// <summary>
	/// 获取按实体类型构造的租户过滤器；非租户上下文返回空过滤器。
	/// </summary>
	/// <typeparam name="T">实体类型。</typeparam>
	internal virtual FilterDefinition<T> GetTenantFilter<T>() => FilterDefinition<T>.Empty;

	/// <summary>
	/// 获取按运行时实体类型构造的租户过滤器；用于以 BsonDocument 读写集合的路径。
	/// </summary>
	/// <param name="entityType">实体类型。</param>
	internal virtual FilterDefinition<BsonDocument> GetTenantFilter(Type entityType) => FilterDefinition<BsonDocument>.Empty;

	/// <summary>
	/// 写入前让租户感知上下文校验并打标实体；非租户上下文不做处理。
	/// </summary>
	/// <param name="entity">待写入实体。</param>
	private protected void StampTenant(object entity)
	{
		if (this is ITenantEntityStamper stamper)
		{
			stamper.StampTenant(entity);
		}
	}

	/// <summary>
	/// 按 Id 获取指定类型的单个模型。
	/// </summary>
	/// <typeparam name="T">模型类型。</typeparam>
	/// <param name="id">目标文档的主键值。</param>
	/// <returns>匹配的模型；未找到时返回 <typeparamref name="T"/> 的默认值，即引用类型为 <see langword="null"/>。</returns>
	public T Find<T>(MongoDB.Bson.ObjectId id)
	{
		var type = typeof(T);
		var profile = _container.GetProfile<T>();
		var collection = Database.GetCollection<T>(profile.CollectionName ?? type.Name);
		var filter = Builders<T>.Filter.And(GetTenantFilter<T>(), Builders<T>.Filter.Eq("_id", id));
		return collection.FindSync(filter).FirstOrDefault();
	}

	/// <summary>
	/// 按 Id 获取指定类型的单个模型。
	/// </summary>
	/// <typeparam name="T">模型类型。</typeparam>
	/// <param name="id">目标文档的主键值。</param>
	/// <param name="cancellationToken">用于取消查询的取消令牌。</param>
	/// <returns>表示异步查询的任务；结果为匹配的模型，未找到时为 <typeparamref name="T"/> 的默认值。</returns>
	public async Task<T?> FindAsync<T>(MongoDB.Bson.ObjectId id, CancellationToken cancellationToken = default)
		where T : class
	{
		return await FindByKeyAsync<T>(id, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// 按主键值获取指定类型的单个模型。
	/// </summary>
	/// <typeparam name="T">模型类型。</typeparam>
	/// <param name="id">目标文档的主键值；类型由实体主键定义决定（ObjectId、Guid、字符串、枚举、数值等）。</param>
	/// <param name="cancellationToken">用于取消查询的取消令牌。</param>
	/// <returns>表示异步查询的任务；结果为匹配的模型，未找到时为 <c>null</c>。</returns>
	public async Task<T?> FindByKeyAsync<T>(object id, CancellationToken cancellationToken = default)
		where T : class
	{
		if (id == null)
		{
			return null;
		}

		var keyString = id.ToString() ?? string.Empty;
		if (!TryResolveEntityKeyType<T>(out var keyType) || keyType == null
			|| !TryConvertKey(keyString, keyType, out var typedKey) || typedKey == null)
		{
			// 主键类型未知或无法转换：不猜测为 ObjectId，直接视为未找到。
			return null;
		}

		string? version = null;
		if (_cacheManager != null && _cacheManager.IsEnabledFor(typeof(T)))
		{
			// 在读取数据库前获取版本，回填时写回同一版本，避免失效后旧数据写入新代。
			version = await _cacheManager.GetEntityVersionAsync(typeof(T), cancellationToken).ConfigureAwait(false);
			if (version != null)
			{
				var cached = await TryGetCachedEntityAsync<T>(keyString, cancellationToken).ConfigureAwait(false);
				if (cached != null)
				{
					return cached;
				}
			}
		}

		var profile = _container.GetProfile<T>();
		var collection = Database.GetCollection<T>(profile.CollectionName ?? typeof(T).Name, _collectionSettings);
		var filter = Builders<T>.Filter.And(GetTenantFilter<T>(), Builders<T>.Filter.Eq("_id", typedKey));
		using var query = await collection.FindAsync(filter, cancellationToken: cancellationToken).ConfigureAwait(false);
		var entity = await query.FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);

		if (entity != null && version != null)
		{
			await TrySetCachedEntityAsync(entity, version, cancellationToken).ConfigureAwait(false);
		}

		return entity;
	}

	/// <summary>
	/// 按筛选器获取指定类型的模型。
	/// </summary>
	/// <typeparam name="T">模型类型。</typeparam>
	/// <param name="filter">用于筛选文档的表达式，由驱动翻译为 Mongo 查询条件。</param>
	/// <param name="options">查询选项，如排序、分页、投影等。</param>
	/// <param name="cancellationToken">用于取消查询的取消令牌。</param>
	/// <returns>表示异步查询的任务；结果为可逐条读取匹配文档的游标，需由调用方释放。</returns>
	public async Task<IAsyncCursor<T>> FindAsync<T>(Expression<Func<T, bool>> filter, FindOptions<T> options, CancellationToken cancellationToken = default)
	{
		var type = typeof(T);
		var profile = _container.GetProfile<T>();
		var collection = Database.GetCollection<T>(profile.CollectionName ?? type.Name, _collectionSettings);
		var combined = Builders<T>.Filter.And(GetTenantFilter<T>(), Builders<T>.Filter.Where(filter));
		var query = await collection.FindAsync(combined, options, cancellationToken: cancellationToken);
		return query;
	}

	/// <summary>
	/// 按筛选器获取指定类型的模型。
	/// </summary>
	/// <typeparam name="T">模型类型。</typeparam>
	/// <param name="filter">预先构造的筛选定义，可组合多个查询条件。</param>
	/// <param name="options">查询选项，如排序、分页、投影等。</param>
	/// <param name="cancellationToken">用于取消查询的取消令牌。</param>
	/// <returns>表示异步查询的任务；结果为可逐条读取匹配文档的游标，需由调用方释放。</returns>
	public async Task<IAsyncCursor<T>> FindAsync<T>(FilterDefinition<T> filter, FindOptions<T> options, CancellationToken cancellationToken = default)
	{
		var type = typeof(T);
		var profile = _container.GetProfile<T>();
		var collection = Database.GetCollection<T>(profile.CollectionName ?? type.Name, _collectionSettings);
		var combined = Builders<T>.Filter.And(GetTenantFilter<T>(), filter);
		return await collection.FindAsync(combined, options, cancellationToken);
	}

	// /// <summary>
	// /// Gets model of specified type by filter.
	// /// </summary>
	// /// <param name="filter"></param>
	// /// <param name="options"></param>
	// /// <param name="cancellationToken"></param>
	// /// <typeparam name="T"></typeparam>
	// /// <returns></returns>
	// public async Task<IAsyncCursor<T>> FindAsync<T>(QueryDocument filter, FindOptions<T> options, CancellationToken cancellationToken = default)
	// {
	//     var type = typeof(T);
	//     var profile = _container.GetProfile<T>();
	//     var collection = Database.GetCollection<T>(profile.CollectionName ?? type.Name, _collectionSettings);
	//     return await collection.FindAsync(filter, options, cancellationToken);
	// }

	/// <summary>
	/// 按筛选器查找指定类型的模型。
	/// </summary>
	/// <typeparam name="T">模型类型。</typeparam>
	/// <param name="filter">用于筛选文档的表达式，由驱动翻译为 Mongo 查询条件。</param>
	/// <returns>尚未执行的查询对象，可继续追加排序、分页、投影等操作。</returns>
	public IFindFluent<T, T> Find<T>(Expression<Func<T, bool>> filter)
	{
		var type = typeof(T);
		var profile = _container.GetProfile<T>();
		var collection = Database.GetCollection<T>(profile.CollectionName ?? type.Name, _collectionSettings);
		return collection.Find(Builders<T>.Filter.And(GetTenantFilter<T>(), Builders<T>.Filter.Where(filter)));
	}

	/// <summary>
	/// 按筛选器查找指定类型的模型。
	/// </summary>
	/// <typeparam name="T">模型类型。</typeparam>
	/// <param name="filter">预先构造的筛选定义，可组合多个查询条件。</param>
	/// <returns>尚未执行的查询对象，可继续追加排序、分页、投影等操作。</returns>
	public IFindFluent<T, T> Find<T>(FilterDefinition<T> filter)
	{
		var type = typeof(T);
		var profile = _container.GetProfile<T>();
		var collection = Database.GetCollection<T>(profile.CollectionName ?? type.Name, _collectionSettings);
		return collection.Find(Builders<T>.Filter.And(GetTenantFilter<T>(), filter));
	}

	/// <summary>
	/// 按 Id 查找指定集合中的文档。
	/// </summary>
	/// <param name="collectionName">目标集合名称，直接使用该名称，不读取模型配置。</param>
	/// <param name="id">目标文档的主键值。</param>
	/// <returns>匹配的文档；不存在时返回 <see langword="null"/>。</returns>
	public BsonDocument Find(string collectionName, MongoDB.Bson.ObjectId id)
	{
		var collection = Database.GetCollection<BsonDocument>(collectionName, _collectionSettings);
		var filter = Builders<BsonDocument>.Filter.Eq("_id", id);
		var query = collection.FindSync(filter);
		return query.FirstOrDefault();
	}

	/// <summary>
	/// 按 Id 异步查找指定集合中的文档。
	/// </summary>
	/// <param name="collectionName">目标集合名称，直接使用该名称，不读取模型配置。</param>
	/// <param name="id">目标文档的主键值。</param>
	/// <returns>表示异步查询的任务；结果为匹配的文档，不存在时为 <see langword="null"/>。</returns>
	public async Task<BsonDocument> FindAsync(string collectionName, MongoDB.Bson.ObjectId id)
	{
		var collection = Database.GetCollection<BsonDocument>(collectionName, _collectionSettings);
		var filter = Builders<BsonDocument>.Filter.Eq("_id", id);
		var query = await collection.FindAsync(filter);
		return await query.FirstOrDefaultAsync();
	}

	/// <summary>
	/// 插入单个模型。
	/// </summary>
	/// <typeparam name="T">模型类型，必须为引用类型。</typeparam>
	/// <param name="model">要插入的模型实例，将按其 BSON 序列化结果写入集合。</param>
	/// <returns>写入集合的 BSON 文档；若模型未提供主键，则由驱动生成并补充 <c>_id</c> 后写入。</returns>
	/// <remarks>集合名取自模型配置，未配置时使用类型名；是否跳过文档验证由模型的验证配置决定。</remarks>
	public BsonDocument Insert<T>(T model)
		where T : class
	{
		StampTenant(model);

		var type = typeof(T);
		var profile = _container.GetProfile<T>();
		var collection = Database.GetCollection<BsonDocument>(profile.CollectionName ?? type.Name, _collectionSettings);
		var document = model.ToBsonDocument();
		collection.InsertOne(document, new InsertOneOptions { BypassDocumentValidation = profile.BypassDocumentValidation });
		if (document.TryGetValue("_id", out var key))
		{
			InvalidateEntityCacheByKeyAsync(typeof(T), key, CancellationToken.None).GetAwaiter().GetResult();
		}

		InvalidateQueryCacheAsync(typeof(T), CancellationToken.None).GetAwaiter().GetResult();
		return document;
	}

	/// <summary>
	/// 插入单个模型。
	/// </summary>
	/// <typeparam name="T">模型类型，必须为引用类型。</typeparam>
	/// <param name="model">要插入的模型实例，将按其 BSON 序列化结果写入集合。</param>
	/// <param name="cancellationToken">用于取消插入操作的取消令牌。</param>
	/// <returns>表示异步插入的任务；结果为写入集合的 BSON 文档，若模型未提供主键则由驱动生成并补充 <c>_id</c>。</returns>
	public async Task<BsonDocument> InsertAsync<T>(T model, CancellationToken cancellationToken = default)
		where T : class
	{
		StampTenant(model);

		var type = typeof(T);
		var profile = _container.GetProfile<T>();
		var collection = Database.GetCollection<BsonDocument>(profile.CollectionName ?? type.Name, _collectionSettings);
		var document = model.ToBsonDocument();
		await collection.InsertOneAsync(document, new InsertOneOptions { BypassDocumentValidation = profile.BypassDocumentValidation }, cancellationToken);
		if (document.TryGetValue("_id", out var key))
		{
			await InvalidateEntityCacheByKeyAsync(typeof(T), key, cancellationToken).ConfigureAwait(false);
		}

		await InvalidateQueryCacheAsync(typeof(T), cancellationToken).ConfigureAwait(false);
		return document;
	}

	/// <summary>
	/// 插入多个模型。
	/// </summary>
	/// <typeparam name="T">模型类型，必须为引用类型。</typeparam>
	/// <param name="models">要插入的模型集合，会被逐个序列化后一次性批量写入。</param>
	/// <param name="cancellationToken">用于取消插入操作的取消令牌。</param>
	/// <remarks>集合名与文档验证设置取自模型配置；未提供主键的模型由驱动生成并补充 <c>_id</c>。</remarks>
	public async Task InsertAsync<T>(IEnumerable<T> models, CancellationToken cancellationToken = default)
		where T : class
	{
		var type = typeof(T);
		var profile = _container.GetProfile<T>();
		var collection = Database.GetCollection<BsonDocument>(profile.CollectionName ?? type.Name, _collectionSettings);
		var list = models as IList<T> ?? models.ToList();
		foreach (var model in list)
		{
			StampTenant(model);
		}

		var documents = list.Select(model => model.ToBsonDocument()).ToList();
		if (documents.Count == 0)
		{
			return;
		}

		await collection.InsertManyAsync(documents, new InsertManyOptions { BypassDocumentValidation = profile.BypassDocumentValidation }, cancellationToken);
		foreach (var document in documents)
		{
			if (document.TryGetValue("_id", out var key))
			{
				await InvalidateEntityCacheByKeyAsync(typeof(T), key, cancellationToken).ConfigureAwait(false);
			}
		}

		await InvalidateQueryCacheAsync(typeof(T), cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// 将文档插入指定集合。
	/// </summary>
	/// <param name="collectionName">目标集合名称，直接使用该名称，不读取模型配置。</param>
	/// <param name="document">要插入的 BSON 文档。</param>
	/// <returns>写入集合的文档；若原本不含 <c>_id</c>，驱动会生成并补充到该文档中。</returns>
	/// <remarks>插入时不跳过文档验证；由于启用了插入时自动分配 Id，传入的 <paramref name="document"/> 会因此被修改。</remarks>
	public BsonDocument Insert(string collectionName, BsonDocument document)
	{
		var collection = Database.GetCollection<BsonDocument>(collectionName, _collectionSettings);
		collection.InsertOne(document);
		InvalidateAllQueryCaches();
		return document;
	}

	/// <summary>
	/// 将文档插入指定集合。
	/// </summary>
	/// <param name="collectionName">目标集合名称，直接使用该名称，不读取模型配置。</param>
	/// <param name="document">要插入的 BSON 文档。</param>
	/// <param name="cancellationToken">用于取消插入操作的取消令牌。</param>
	/// <returns>表示异步插入的任务；结果为写入集合的文档，若原本不含 <c>_id</c>，驱动会生成并补充到该文档中。</returns>
	/// <remarks>插入时跳过文档验证；由于启用了插入时自动分配 Id，传入的 <paramref name="document"/> 会因此被修改。</remarks>
	public async Task<BsonDocument> InsertAsync(string collectionName, BsonDocument document, CancellationToken cancellationToken = default)
	{
		var collection = Database.GetCollection<BsonDocument>(collectionName, _collectionSettings);
		await collection.InsertOneAsync(document, new InsertOneOptions { BypassDocumentValidation = true }, cancellationToken);
		await InvalidateAllQueryCachesAsync(cancellationToken).ConfigureAwait(false);
		return document;
	}

	/// <summary>
	/// 更新单个模型。
	/// </summary>
	/// <typeparam name="T">模型类型。</typeparam>
	/// <param name="id">目标文档的主键值，用于构造匹配 <c>_id</c> 的过滤器。</param>
	/// <param name="model">提供新字段值的模型实例，其序列化结果中除 <c>_id</c> 外的字段都会以 <c>$set</c> 写入。</param>
	/// <returns>实际被修改的文档数，0 表示未找到匹配文档或字段值未发生变化。</returns>
	/// <remarks><c>_id</c> 为不可变字段，因此模型中的 <c>_id</c> 不会参与更新。</remarks>
	public int Update<T>(MongoDB.Bson.ObjectId id, T model)
	{
		ArgumentNullException.ThrowIfNull(model);
		StampTenant(model);

		var type = typeof(T);
		var profile = _container.GetProfile<T>();
		var collection = Database.GetCollection<T>(profile.CollectionName ?? type.Name);
		var filter = Builders<T>.Filter.And(GetTenantFilter<T>(), Builders<T>.Filter.Eq("_id", id));
		var document = model.ToBsonDocument();
		// _id 是不可变字段，不能出现在 $set 中；其值已用于构造过滤器。
		document.Remove("_id");
		var result = collection.UpdateOne(filter, new BsonDocument("$set", document));
		InvalidateAfterSyncWrite(typeof(T), model, id);
		return (int)result.ModifiedCount;
	}

	/// <summary>
	/// 更新单个模型。
	/// </summary>
	/// <typeparam name="T">模型类型。</typeparam>
	/// <param name="id">目标文档的主键值，用于构造匹配 <c>_id</c> 的过滤器。</param>
	/// <param name="model">提供新字段值的模型实例，其序列化结果中除 <c>_id</c> 外的字段都会以 <c>$set</c> 写入。</param>
	/// <param name="cancellationToken">用于取消更新操作的取消令牌。</param>
	/// <returns>表示异步更新的任务；结果为实际被修改的文档数，0 表示未找到匹配文档或字段值未发生变化。</returns>
	/// <remarks><c>_id</c> 为不可变字段，因此模型中的 <c>_id</c> 不会参与更新。</remarks>
	public async Task<int> UpdateAsync<T>(MongoDB.Bson.ObjectId id, T model, CancellationToken cancellationToken = default)
		where T : class
	{
		StampTenant(model);

		var type = typeof(T);
		var profile = _container.GetProfile<T>();
		var collection = Database.GetCollection<T>(profile.CollectionName ?? type.Name, _collectionSettings);
		var filter = Builders<T>.Filter.And(GetTenantFilter<T>(), Builders<T>.Filter.Eq("_id", id));
		var document = model.ToBsonDocument();
		// _id 是不可变字段，不能出现在 $set 中；其值已用于构造过滤器。
		document.Remove("_id");
		var result = await collection.UpdateOneAsync(filter, new BsonDocument("$set", document), cancellationToken: cancellationToken);
		await RemoveEntityCacheByIdAsync(typeof(T), id, cancellationToken).ConfigureAwait(false);
		await RemoveEntityCacheByEntityAsync(model, typeof(T), cancellationToken).ConfigureAwait(false);
		await InvalidateQueryCacheAsync(typeof(T), cancellationToken).ConfigureAwait(false);
		return (int)result.ModifiedCount;
	}

	/// <summary>
	/// 更新指定文档。
	/// </summary>
	/// <param name="collectionName">目标集合名称，直接使用该名称，不读取模型配置。</param>
	/// <param name="id">目标文档的主键值，用于构造匹配 <c>_id</c> 的过滤器。</param>
	/// <param name="document">提供新字段值的 BSON 文档，其中的 <c>_id</c> 会在更新前被移除。</param>
	/// <returns>实际被修改的文档数，0 表示未找到匹配文档或字段值未发生变化。</returns>
	/// <remarks>传入的 <paramref name="document"/> 会因移除 <c>_id</c> 而被直接修改，其余字段以 <c>$set</c> 写入。</remarks>
	public int Update(string collectionName, MongoDB.Bson.ObjectId id, BsonDocument document)
	{
		var collection = Database.GetCollection<BsonDocument>(collectionName);
		var filter = Builders<BsonDocument>.Filter.Eq("_id", id);
		document.Remove("_id");
		var result = collection.UpdateOne(filter, new BsonDocument("$set", document));
		InvalidateAllQueryCaches();
		return (int)result.ModifiedCount;
	}

	/// <summary>
	/// 更新指定文档。
	/// </summary>
	/// <param name="collectionName">目标集合名称，直接使用该名称，不读取模型配置。</param>
	/// <param name="id">目标文档的主键值，用于构造匹配 <c>_id</c> 的过滤器。</param>
	/// <param name="document">提供新字段值的 BSON 文档，其中的 <c>_id</c> 会在更新前被移除。</param>
	/// <param name="cancellationToken">用于取消更新操作的取消令牌。</param>
	/// <returns>表示异步更新的任务；结果为实际被修改的文档数，0 表示未找到匹配文档或字段值未发生变化。</returns>
	/// <remarks>传入的 <paramref name="document"/> 会因移除 <c>_id</c> 而被直接修改，其余字段以 <c>$set</c> 写入。</remarks>
	public async Task<int> UpdateAsync(string collectionName, MongoDB.Bson.ObjectId id, BsonDocument document, CancellationToken cancellationToken = default)
	{
		var collection = Database.GetCollection<BsonDocument>(collectionName, _collectionSettings);
		var filter = Builders<BsonDocument>.Filter.Eq("_id", id);
		document.Remove("_id");
		var result = await collection.UpdateOneAsync(filter, new BsonDocument("$set", document), cancellationToken: cancellationToken);
		await InvalidateAllQueryCachesAsync(cancellationToken).ConfigureAwait(false);
		return (int)result.ModifiedCount;
	}

	/// <summary>
	/// 更新多个模型。
	/// </summary>
	/// <typeparam name="T">模型类型。</typeparam>
	/// <param name="models">待更新的模型集合，会逐个执行更新。</param>
	/// <param name="keyGetter">当模型序列化结果不含 <c>_id</c> 时，用于获取主键值的委托。</param>
	/// <param name="cancellationToken">用于取消更新操作的取消令牌。</param>
	/// <returns>所有模型累计被修改的文档数。</returns>
	/// <remarks>过滤器优先使用模型序列化结果中的 <c>_id</c>，缺失时才使用 <paramref name="keyGetter"/> 的结果；每个模型单独发起一次更新请求。</remarks>
	public async Task<int> UpdateAsync<T>(IEnumerable<T> models, Func<T, object> keyGetter, CancellationToken cancellationToken = default)
		where T : class
	{
		var type = typeof(T);
		var profile = _container.GetProfile<T>();
		var collection = Database.GetCollection<BsonDocument>(profile.CollectionName ?? type.Name, _collectionSettings);

		var count = 0;
		var list = models as IList<T> ?? models.ToList();
		foreach (var model in list)
		{
			StampTenant(model);

			var document = model.ToBsonDocument();

			// 以序列化后的 _id 构造过滤器：调用方传入的 key 可能是 string，而库中存的是 ObjectId。
			var id = document.TryGetValue("_id", out var idValue) ? idValue : BsonValue.Create(keyGetter(model));
			document.Remove("_id");

			var filter = Builders<BsonDocument>.Filter.And(GetTenantFilter(typeof(T)), Builders<BsonDocument>.Filter.Eq("_id", id));
			var result = await collection.UpdateOneAsync(filter, new BsonDocument("$set", document), cancellationToken: cancellationToken);
			count += (int)result.ModifiedCount;

			if (id.IsObjectId)
			{
				await RemoveEntityCacheByIdAsync(typeof(T), id.AsObjectId, cancellationToken).ConfigureAwait(false);
			}
			else if (id.ToString() is { Length: > 0 } stringKey)
			{
				await RemoveEntityCacheByKeyAsync(typeof(T), stringKey, cancellationToken).ConfigureAwait(false);
			}
		}

		if (list.Count > 0)
		{
			await InvalidateQueryCacheAsync(typeof(T), cancellationToken).ConfigureAwait(false);
		}

		return count;
	}

	/// <summary>
	/// 删除单个模型。
	/// </summary>
	/// <typeparam name="T">模型类型，用于解析集合名称。</typeparam>
	/// <param name="id">要删除的文档的主键值。</param>
	/// <param name="cancellationToken">用于取消删除操作的取消令牌。</param>
	/// <returns>表示异步删除的任务；结果为被删除的文档数，0 表示未找到匹配文档。</returns>
	public async Task<int> DeleteAsync<T>(MongoDB.Bson.ObjectId id, CancellationToken cancellationToken = default)
		where T : class
	{
		var type = typeof(T);
		var profile = _container.GetProfile<T>();
		var collection = Database.GetCollection<BsonDocument>(profile.CollectionName ?? type.Name, _collectionSettings);
		var filter = Builders<BsonDocument>.Filter.And(GetTenantFilter(typeof(T)), Builders<BsonDocument>.Filter.Eq("_id", id));
		var result = await collection.DeleteOneAsync(filter: filter, cancellationToken: cancellationToken);
		await RemoveEntityCacheByIdAsync(typeof(T), id, cancellationToken).ConfigureAwait(false);
		await InvalidateQueryCacheAsync(typeof(T), cancellationToken).ConfigureAwait(false);
		return (int)result.DeletedCount;
	}

	/// <summary>
	/// 删除所有匹配筛选器的模型。
	/// </summary>
	/// <typeparam name="T">模型类型。</typeparam>
	/// <param name="filter">用于筛选待删除文档的表达式，由驱动翻译为 Mongo 查询条件。</param>
	/// <param name="cancellationToken">用于取消删除操作的取消令牌。</param>
	/// <returns>表示异步删除的任务；结果为被删除的文档总数。</returns>
	public async Task<int> DeleteAsync<T>(Expression<Func<T, bool>> filter, CancellationToken cancellationToken = default)
	{
		var type = typeof(T);
		var profile = _container.GetProfile<T>();
		var collection = Database.GetCollection<T>(profile.CollectionName ?? type.Name, _collectionSettings);
		var combined = Builders<T>.Filter.And(GetTenantFilter<T>(), Builders<T>.Filter.Where(filter));
		var result = await collection.DeleteManyAsync(combined, null, cancellationToken);
		if (_cacheManager != null && result.DeletedCount > 0)
		{
			try
			{
				// 批量删除无法解析具体主键，直接递增该类型的实体缓存版本使既有键值全部失效。
				await _cacheManager.InvalidateEntitiesByTypeAsync(typeof(T), cancellationToken).ConfigureAwait(false);
				await _cacheManager.InvalidateQueriesByEntityTypesAsync(new[] { typeof(T) }, cancellationToken).ConfigureAwait(false);
			}
			catch
			{
				// 缓存失效失败不应影响已成功的删除。
			}
		}
		return (int)result.DeletedCount;
	}

	/// <summary>
	/// 使实体缓存失效。
	/// </summary>
	/// <typeparam name="T">实体类型。</typeparam>
	/// <param name="entity">实体实例。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	protected Task InvalidateEntityCacheAsync<T>(T entity, CancellationToken cancellationToken = default)
		where T : class
	{
		return InvalidateEntityCacheAsync((object)entity, cancellationToken);
	}

	/// <summary>
	/// 使实体缓存失效。
	/// </summary>
	/// <param name="entity">实体实例，其运行时类型用于判断缓存是否启用。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	internal async Task InvalidateEntityCacheAsync(object entity, CancellationToken cancellationToken = default)
	{
		if (_cacheManager == null || entity == null)
		{
			return;
		}

		try
		{
			await _cacheManager.RemoveByEntityAsync(entity, cancellationToken);
			await _cacheManager.InvalidateQueriesByEntityTypesAsync([entity.GetType()], cancellationToken);
		}
		catch
		{
			// 缓存失效失败不应影响已成功的写入。
		}
	}

	private async Task InvalidateBulkAsync(IEnumerable<object> entities, Type entityType, CancellationToken cancellationToken)
	{
		if (_cacheManager == null)
		{
			return;
		}

		try
		{
			foreach (var entity in entities)
			{
				await _cacheManager.RemoveByEntityAsync(entity, entityType, cancellationToken).ConfigureAwait(false);
			}

			await _cacheManager.InvalidateQueriesByEntityTypesAsync(new[] { entityType }, cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 缓存失效失败不应影响已成功的写入。
		}
	}

	/// <summary>
	/// 按实体实例主键使实体缓存失效（用于 _id 与实体主键可能不一致的场景）。
	/// </summary>
	/// <param name="entity">实体实例。</param>
	/// <param name="entityType">实体类型。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	protected async Task InvalidateEntityCacheByEntityAsync(object entity, Type entityType, CancellationToken cancellationToken)
	{
		if (_cacheManager == null || entity == null || !_cacheManager.IsEnabledFor(entityType))
		{
			return;
		}

		try
		{
			await _cacheManager.RemoveByEntityAsync(entity, entityType, cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 缓存失效失败不应影响已成功的写入。
		}
	}

	/// <summary>
	/// 使全部查询缓存失效（用于事务提交后二次确认失效）。
	/// </summary>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	protected async Task InvalidateAllQueryCachesAsync(CancellationToken cancellationToken = default)
	{
		if (_cacheManager == null)
		{
			return;
		}

		try
		{
			await _cacheManager.InvalidateQueriesByEntityTypesAsync(Array.Empty<Type>(), cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 缓存失效失败不应影响已成功的写入。
		}
	}

	private void InvalidateAllQueryCaches()
	{
		try
		{
			InvalidateAllQueryCachesAsync().GetAwaiter().GetResult();
		}
		catch
		{
			// 缓存失效失败不应影响已成功的写入。
		}
	}

	/// <summary>
	/// 使指定实体类型相关的查询缓存失效。
	/// </summary>
	/// <param name="entityType">实体类型。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	protected async Task InvalidateQueryCacheAsync(Type entityType, CancellationToken cancellationToken)
	{
		if (_cacheManager == null)
		{
			return;
		}

		try
		{
			await _cacheManager.InvalidateQueriesByEntityTypesAsync(new[] { entityType }, cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 缓存失效失败不应影响已成功的写入。
		}
	}

	private Task RemoveEntityCacheByIdAsync(Type entityType, MongoDB.Bson.ObjectId id, CancellationToken cancellationToken)
	{
		return InvalidateEntityCacheByKeyAsync(entityType, id, cancellationToken);
	}

	/// <summary>
	/// 按 BSON 主键值使指定实体的缓存失效。
	/// </summary>
	/// <param name="entityType">实体类型。</param>
	/// <param name="key">BSON 主键值。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	protected async Task InvalidateEntityCacheByKeyAsync(Type entityType, BsonValue key, CancellationToken cancellationToken)
	{
		if (_cacheManager == null || !_cacheManager.IsEnabledFor(entityType) || key == null || key.IsBsonNull)
		{
			return;
		}

		var iface = TryGetEntityKeyInterface(entityType);
		var keyType = iface?.GetGenericArguments()[0];
		if (keyType == null)
		{
			return;
		}

		object? typedKey;
		try
		{
			if (keyType == typeof(MongoDB.Bson.ObjectId) && key.IsObjectId)
			{
				typedKey = key.AsObjectId;
			}
			else if (keyType == typeof(string))
			{
				typedKey = key.IsString ? key.AsString : Check.EnsureNotNull(key.ToString(), () => new InvalidOperationException(Resources.IDS_MONGO_KEY_REQUIRED));
			}
			else if (keyType == typeof(Guid))
			{
				typedKey = Guid.Parse(Check.EnsureNotNull(key.ToString(), () => new InvalidOperationException(Resources.IDS_MONGO_KEY_REQUIRED)));
			}
			else
			{
				typedKey = Convert.ChangeType(key.ToString(), keyType, System.Globalization.CultureInfo.InvariantCulture);
			}
		}
		catch
		{
			return;
		}

		if (typedKey == null)
		{
			return;
		}

		try
		{
			await _cacheManager.RemoveAsync(entityType, keyType, typedKey, cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 缓存失效失败不应影响已成功的写入。
		}
	}

	private void InvalidateAfterSyncWrite(Type entityType, object? entity, MongoDB.Bson.ObjectId? id)
	{
		if (_cacheManager == null || entity == null)
		{
			return;
		}

		try
		{
			if (id.HasValue)
			{
				RemoveEntityCacheByIdAsync(entityType, id.Value, CancellationToken.None).GetAwaiter().GetResult();
			}
			else
			{
				_cacheManager.RemoveByEntityAsync(entity, entityType).GetAwaiter().GetResult();
			}

			InvalidateQueryCacheAsync(entityType, CancellationToken.None).GetAwaiter().GetResult();
		}
		catch
		{
			// 缓存失效失败不应影响已成功的写入。
		}
	}

	private async Task RemoveEntityCacheByEntityAsync(object? entity, Type entityType, CancellationToken cancellationToken)
	{
		if (_cacheManager == null || entity == null || !_cacheManager.IsEnabledFor(entityType))
		{
			return;
		}

		try
		{
			await _cacheManager.RemoveByEntityAsync(entity, entityType, cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 缓存失效失败不应影响已成功的写入。
		}
	}

	private async Task RemoveEntityCacheByKeyAsync(Type entityType, string key, CancellationToken cancellationToken)
	{
		if (_cacheManager == null || !_cacheManager.IsEnabledFor(entityType))
		{
			return;
		}

		var iface = TryGetEntityKeyInterface(entityType);
		var keyType = iface?.GetGenericArguments()[0];
		if (keyType == null)
		{
			return;
		}

		try
		{
			var typedKey = keyType == typeof(string)
				? key
				: Convert.ChangeType(key, keyType, System.Globalization.CultureInfo.InvariantCulture);
			if (typedKey != null)
			{
				await _cacheManager.RemoveAsync(entityType, keyType, typedKey, cancellationToken).ConfigureAwait(false);
			}
		}
		catch
		{
			// 缓存失效失败不应影响已成功的写入。
		}
	}


	/// <summary>
	/// 尝试按实体主键字符串从缓存获取实体（读穿透）。
	/// </summary>
	protected async Task<T?> TryGetCachedEntityAsync<T>(string key, CancellationToken cancellationToken = default)
		where T : class
	{
		if (_cacheManager == null || string.IsNullOrWhiteSpace(key) || !_cacheManager.IsEnabledFor(typeof(T)))
		{
			return null;
		}

		if (!TryResolveEntityKeyType<T>(out var keyType) || keyType == null)
		{
			return null;
		}

		if (!TryConvertKey(key, keyType, out var typedKey) || typedKey == null)
		{
			return null;
		}

		try
		{
			var method = Check.EnsureNotNull(
				typeof(IEntityCacheManager).GetMethod(nameof(IEntityCacheManager.GetAsync)),
				() => new MissingMethodException(nameof(IEntityCacheManager), nameof(IEntityCacheManager.GetAsync)));
			var generic = method.MakeGenericMethod(typeof(T), keyType);
			var task = generic.Invoke(_cacheManager, new object[] { typedKey, cancellationToken }) is Task invokedTask
					? invokedTask
					: throw new InvalidOperationException(Resources.IDS_ENTITY_CACHE_CALL_TASK_REQUIRED);
			await task.ConfigureAwait(false);
			var resultProperty = task.GetType().GetProperty("Result");
			return resultProperty?.GetValue(task) as T;
		}
		catch
		{
			return null;
		}
	}

	/// <summary>
	/// 尝试在读取未命中后回填实体缓存（不用于写入路径）。
	/// </summary>
	protected async Task TrySetCachedEntityAsync<T>(T entity, string version, CancellationToken cancellationToken = default)
		where T : class
	{
		if (_cacheManager == null || entity == null || string.IsNullOrWhiteSpace(version) || !_cacheManager.IsEnabledFor(typeof(T)))
		{
			return;
		}

		try
		{
			// 使用实体自身主键回填，避免用 Mongo _id 反推的键与失效键不一致。
			await _cacheManager.SetByEntityAsync(entity, version, cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 缓存写入失败不影响查询结果。
		}
	}

	private static bool TryResolveEntityKeyType<T>(out Type? keyType)
	{
		var iface = TryGetEntityKeyInterface(typeof(T));
		keyType = iface?.GetGenericArguments()[0];
		return keyType != null;
	}

	private static Type? TryGetEntityKeyInterface(Type entityType)
	{
		return entityType.GetInterfaces().FirstOrDefault(x =>
			x.IsGenericType
			&& x.GetGenericTypeDefinition().FullName is "Nerosoft.Euonia.Repository.IEntity`1" or "Nerosoft.Euonia.Domain.IEntity`1");
	}

	private static bool TryConvertKey(string key, Type keyType, out object? typedKey)
	{
		try
		{
			if (keyType == typeof(string))
			{
				typedKey = key;
				return true;
			}

			if (keyType == typeof(MongoDB.Bson.ObjectId))
			{
				typedKey = MongoDB.Bson.ObjectId.Parse(key);
				return true;
			}

			if (keyType == typeof(Guid))
			{
				typedKey = Guid.Parse(key);
				return true;
			}

			if (keyType.IsEnum)
			{
				typedKey = Enum.Parse(keyType, key, true);
				return true;
			}

			typedKey = Convert.ChangeType(key, keyType, System.Globalization.CultureInfo.InvariantCulture);
			return true;
		}
		catch
		{
			typedKey = null;
			return false;
		}
	}

	/// <inheritdoc />
	public bool IsEnabled => _cacheManager?.IsEnabled == true;

	/// <summary>
	/// 获取或回填查询结果缓存（读穿透）。写入/更新/删除后会自动失效相关实体类型的查询缓存。
	/// </summary>
	/// <typeparam name="TEntity">查询根实体类型。</typeparam>
	/// <typeparam name="TResult">查询结果类型。</typeparam>
	/// <param name="cacheKey">缓存键（业务侧需保证唯一性）。</param>
	/// <param name="queryFactory">缓存未命中时的查询委托。</param>
	/// <param name="expiration">可选过期时间。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>查询结果。</returns>
	public Task<TResult> CacheQueryAsync<TEntity, TResult>(string cacheKey, Func<CancellationToken, Task<TResult>> queryFactory, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
		where TEntity : class
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
		ArgumentNullException.ThrowIfNull(queryFactory);

		if (_cacheManager == null)
		{
			return queryFactory(cancellationToken);
		}

		var scope = _cacheManager.ResolveQueryScope(this);
		if (_cacheManager.RequireQueryCacheScope && string.IsNullOrEmpty(scope))
		{
			return queryFactory(cancellationToken);
		}

		var effectiveKey = string.IsNullOrEmpty(scope) ? cacheKey : $"{cacheKey}|scope:{scope}";
		return _cacheManager.GetOrSetQueryAsync(effectiveKey, new[] { typeof(TEntity) }, queryFactory, expiration, cancellationToken);
	}

	/// <summary>
	/// 获取或回填查询结果缓存（读穿透），并指定依赖实体类型用于自动失效。
	/// </summary>
	/// <typeparam name="TResult">查询结果类型。</typeparam>
	/// <param name="cacheKey">缓存键（业务侧需保证唯一性）。</param>
	/// <param name="dependencyEntityTypes">依赖实体类型集合。</param>
	/// <param name="queryFactory">缓存未命中时的查询委托。</param>
	/// <param name="expiration">可选过期时间。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>查询结果。</returns>
	public Task<TResult> CacheQueryAsync<TResult>(string cacheKey, IReadOnlyCollection<Type> dependencyEntityTypes, Func<CancellationToken, Task<TResult>> queryFactory, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
		ArgumentNullException.ThrowIfNull(queryFactory);

		if (_cacheManager == null)
		{
			return queryFactory(cancellationToken);
		}

		var scope = _cacheManager.ResolveQueryScope(this);
		if (_cacheManager.RequireQueryCacheScope && string.IsNullOrEmpty(scope))
		{
			return queryFactory(cancellationToken);
		}

		var effectiveKey = string.IsNullOrEmpty(scope) ? cacheKey : $"{cacheKey}|scope:{scope}";
		return _cacheManager.GetOrSetQueryAsync(effectiveKey, dependencyEntityTypes ?? Array.Empty<Type>(), queryFactory, expiration, cancellationToken);
	}

	/// <summary>
	/// 移除查询结果缓存。
	/// </summary>
	/// <param name="cacheKey">缓存键（业务侧传入的原始键）。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	public Task RemoveCachedQueryAsync(string cacheKey, CancellationToken cancellationToken = default)
	{
		if (_cacheManager == null)
		{
			return Task.CompletedTask;
		}

		var scope = _cacheManager.ResolveQueryScope(this);
		var effectiveKey = string.IsNullOrEmpty(scope) ? cacheKey : $"{cacheKey}|scope:{scope}";
		return _cacheManager.RemoveQueryAsync(effectiveKey, cancellationToken);
	}
}
