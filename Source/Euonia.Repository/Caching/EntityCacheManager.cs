using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 定义实体缓存管理器。
/// </summary>
public interface IEntityCacheManager
{
	/// <summary>
	/// 判断指定实体类型是否启用缓存。
	/// </summary>
	/// <typeparam name="TEntity">实体类型。</typeparam>
	/// <returns>启用则返回 <c>true</c>；否则返回 <c>false</c>。</returns>
	bool IsEnabledFor<TEntity>();

	/// <summary>
	/// 异步获取实体缓存。
	/// </summary>
	/// <typeparam name="TEntity">实体类型。</typeparam>
	/// <typeparam name="TKey">主键类型。</typeparam>
	/// <param name="key">主键值。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>缓存命中时返回实体；否则返回 <c>null</c>。</returns>
	Task<TEntity?> GetAsync<TEntity, TKey>(TKey key, CancellationToken cancellationToken = default)
		where TKey : IEquatable<TKey>
		where TEntity : class, IEntity<TKey>;

	/// <summary>
	/// 异步设置实体缓存，并写到指定的（读取阶段获取的）版本下。
	/// </summary>
	/// <typeparam name="TEntity">实体类型。</typeparam>
	/// <typeparam name="TKey">主键类型。</typeparam>
	/// <param name="key">主键值。</param>
	/// <param name="entity">实体实例。</param>
	/// <param name="version">读取阶段获取的版本令牌。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	/// <remarks>若期间版本已递增，写入会落到旧版本成为孤儿，避免把旧数据写入新版本。</remarks>
	Task SetAsync<TEntity, TKey>(TKey key, TEntity entity, string version, CancellationToken cancellationToken = default)
		where TKey : IEquatable<TKey>
		where TEntity : class, IEntity<TKey>;

	/// <summary>
	/// 异步设置实体缓存（非泛型，使用 entity 自身声明的实体类型与主键）。
	/// </summary>
	/// <param name="entity">实体实例。</param>
	/// <param name="version">读取阶段获取的版本令牌。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	Task SetByEntityAsync(object entity, string version, CancellationToken cancellationToken = default);

	/// <summary>
	/// 异步设置实体缓存（非泛型，显式指定实体类型与主键）。
	/// </summary>
	/// <param name="entityType">实体类型。</param>
	/// <param name="keyType">主键类型。</param>
	/// <param name="key">主键值。</param>
	/// <param name="entity">实体实例。</param>
	/// <param name="version">读取阶段获取的版本令牌。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	Task SetAsync(Type entityType, Type keyType, object key, object entity, string version, CancellationToken cancellationToken = default);

	/// <summary>
	/// 获取指定实体类型当前的实体缓存版本令牌。
	/// </summary>
	/// <param name="entityType">实体类型。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>版本令牌；缓存不可用或 provider 读取失败时返回 <c>null</c>。</returns>
	Task<string?> GetEntityVersionAsync(Type entityType, CancellationToken cancellationToken = default);

	/// <summary>
	/// 异步移除实体缓存。
	/// </summary>
	/// <typeparam name="TEntity">实体类型。</typeparam>
	/// <typeparam name="TKey">主键类型。</typeparam>
	/// <param name="key">主键值。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	Task RemoveAsync<TEntity, TKey>(TKey key, CancellationToken cancellationToken = default)
		where TKey : IEquatable<TKey>
		where TEntity : class, IEntity<TKey>;

	/// <summary>
	/// 判断指定实体类型是否启用缓存。
	/// </summary>
	/// <param name="entityType">实体类型。</param>
	/// <returns>启用则返回 <c>true</c>；否则返回 <c>false</c>。</returns>
	bool IsEnabledFor(Type entityType);

	/// <summary>
	/// 异步移除实体缓存。
	/// </summary>
	/// <param name="entityType">实体类型。</param>
	/// <param name="keyType">主键类型。</param>
	/// <param name="key">主键值。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	Task RemoveAsync(Type entityType, Type keyType, object key, CancellationToken cancellationToken = default);

	/// <summary>
	/// 根据实体实例解析主键并移除缓存。
	/// </summary>
	/// <param name="entity">实体实例。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	Task RemoveByEntityAsync(object entity, CancellationToken cancellationToken = default);

	/// <summary>
	/// 同步根据实体实例解析主键并移除缓存（供同步 EF 保存路径使用）。
	/// </summary>
	/// <param name="entity">实体实例。</param>
	/// <param name="entityType">实体类型。</param>
	void RemoveByEntity(object entity, Type entityType);

	/// <summary>
	/// 同步使查询结果缓存失效（供同步 EF 事务/保存路径使用）。
	/// </summary>
	/// <param name="entityTypes">受影响的实体类型集合。</param>
	void InvalidateQueriesByEntityTypes(IEnumerable<Type> entityTypes);

	/// <summary>
	/// 根据实体实例解析主键并移除缓存，使用指定的实体类型解析策略与缓存键。
	/// </summary>
	/// <param name="entity">实体实例。</param>
	/// <param name="entityType">实体类型（应使用模型声明的类型，而非运行时代理类型）。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	Task RemoveByEntityAsync(object entity, Type entityType, CancellationToken cancellationToken = default);

	/// <summary>
	/// 异步获取或回填查询结果缓存。
	/// </summary>
	/// <typeparam name="TResult">结果类型。</typeparam>
	/// <param name="cacheKey">业务缓存键。</param>
	/// <param name="dependencyEntityTypes">依赖的实体类型（用于写入后自动失效）。</param>
	/// <param name="factory">未命中时的查询工厂。</param>
	/// <param name="expiration">可选过期时间。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>查询结果。</returns>
	Task<TResult> GetOrSetQueryAsync<TResult>(string cacheKey, IReadOnlyCollection<Type> dependencyEntityTypes, Func<CancellationToken, Task<TResult>> factory, TimeSpan? expiration = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// 异步获取原始查询缓存负载（框架内部使用，供查询拦截器复用）。
	/// </summary>
	/// <param name="cacheKey">业务缓存键。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>已解码的负载字节；未命中时返回 <c>null</c>。</returns>
	Task<byte[]?> GetQueryPayloadAsync(string cacheKey, CancellationToken cancellationToken = default);

	/// <summary>
	/// 异步获取原始查询缓存负载及读取时的版本令牌。
	/// </summary>
	/// <param name="cacheKey">业务缓存键。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>负载与版本令牌；provider 不可用时版本为 <c>null</c>。</returns>
	Task<(byte[]? Payload, string? Version)> GetQueryPayloadWithVersionAsync(string cacheKey, CancellationToken cancellationToken = default);

	/// <summary>
	/// 同步获取原始查询缓存负载及读取时的版本令牌（供同步查询路径使用）。
	/// </summary>
	/// <param name="cacheKey">业务缓存键。</param>
	/// <returns>负载与版本令牌；provider 不可用时版本为 <c>null</c>。</returns>
	(byte[]? Payload, string? Version) GetQueryPayloadWithVersion(string cacheKey);

	/// <summary>
	/// 异步获取当前查询缓存版本令牌。
	/// </summary>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>版本令牌；缓存不可用或读取失败时返回 <c>null</c>。</returns>
	Task<string?> GetQueryVersionAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// 异步写入原始查询缓存负载到指定版本下（避免 TOCTOU）。
	/// </summary>
	/// <param name="cacheKey">业务缓存键。</param>
	/// <param name="payload">待编码的负载字节。</param>
	/// <param name="version">读取阶段获取的版本令牌。</param>
	/// <param name="expiration">可选过期时间。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	Task SetQueryPayloadAsync(string cacheKey, byte[] payload, string version, TimeSpan? expiration = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// 同步写入原始查询缓存负载到指定版本下（供同步数据读取路径使用）。
	/// </summary>
	/// <param name="cacheKey">业务缓存键。</param>
	/// <param name="payload">待编码的负载字节。</param>
	/// <param name="version">读取阶段获取的版本令牌。</param>
	/// <param name="expiration">可选过期时间。</param>
	void SetQueryPayload(string cacheKey, byte[] payload, string version, TimeSpan? expiration = null);

	/// <summary>
	/// 异步移除查询结果缓存。
	/// </summary>
	/// <param name="cacheKey">业务缓存键。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	Task RemoveQueryAsync(string cacheKey, CancellationToken cancellationToken = default);

	/// <summary>
	/// 使查询结果缓存失效。
	/// </summary>
	/// <param name="entityTypes">受影响的实体类型集合。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	/// <remarks>
	/// 当前实现通过递增全局查询缓存版本号使所有既有查询缓存整体失效，
	/// 不依赖 provider 的键枚举/前缀扫描能力，可安全用于分布式 KV。
	/// </remarks>
	Task InvalidateQueriesByEntityTypesAsync(IEnumerable<Type> entityTypes, CancellationToken cancellationToken = default);

	/// <summary>
	/// 获取一个值，指示缓存是否可用（已注册 provider 且全局启用）。
	/// </summary>
	bool IsEnabled { get; }

	/// <summary>
	/// 获取单次查询允许缓存的最大行数；小于等于 <c>0</c> 表示不限制。
	/// </summary>
	int QueryCacheMaxRows { get; }

	/// <summary>
	/// 获取一个值，指示查询缓存是否必须配置会话作用域。
	/// </summary>
	bool RequireQueryCacheScope { get; }

	/// <summary>
	/// 使指定实体类型的实体缓存全部失效（用于无法解析具体主键的批量写操作）。
	/// </summary>
	/// <param name="entityType">实体类型。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	/// <remarks>
	/// 通过递增该实体类型的缓存版本号实现：既有键值不再可达，后续读写使用新版本。
	/// </remarks>
	Task InvalidateEntitiesByTypeAsync(Type entityType, CancellationToken cancellationToken = default);

	/// <summary>
	/// 解析给定实体类型对应的查询缓存过期时间。
	/// </summary>
	/// <param name="entityTypes">参与查询的实体类型集合。</param>
	/// <returns>取各启用类型绝对过期时间的最小值；均未配置时返回全局默认值。</returns>
	TimeSpan? ResolveQueryExpiration(IReadOnlyCollection<Type> entityTypes);

	/// <summary>
	/// 解析查询缓存的会话作用域（如租户/用户），用于隔离 RLS 等会话相关结果。
	/// </summary>
	/// <param name="context">当前数据上下文。</param>
	/// <returns>作用域值；未配置时返回 <c>null</c>。</returns>
	string? ResolveQueryScope(object context);
}

/// <summary>
/// 默认实体缓存管理器。
/// </summary>
internal sealed class DefaultEntityCacheManager : IEntityCacheManager
{
	private readonly IEntityCacheProvider? _provider;
	private readonly ILogger<DefaultEntityCacheManager>? _logger;
	private readonly IEntityCacheKeyBuilder _keyBuilder;
	private readonly IEntityCacheSerializer _serializer;
	private readonly IOptionsMonitor<EntityCacheOptions> _optionsMonitor;
	private EntityCacheOptions Options => _optionsMonitor.CurrentValue;
	private readonly ConcurrentDictionary<Type, (EntityCacheOptions Snapshot, EntityCachePolicy Policy)> _policies = new();

	/// <summary>
	/// 初始化 <see cref="DefaultEntityCacheManager"/> 类的新实例。
	/// </summary>
	/// <param name="keyBuilder">键构建器。</param>
	/// <param name="serializer">序列化器。</param>
	/// <param name="options">缓存选项。</param>
	/// <param name="provider">缓存提供程序。</param>
	/// <param name="logger">可选的日志记录器。</param>
	public DefaultEntityCacheManager(
		IEntityCacheKeyBuilder keyBuilder,
		IEntityCacheSerializer serializer,
		IOptionsMonitor<EntityCacheOptions> options,
		IEntityCacheProvider? provider = null,
		ILogger<DefaultEntityCacheManager>? logger = null)
	{
		_keyBuilder = keyBuilder;
		_serializer = serializer;
		_optionsMonitor = Check.EnsureNotNull(options, nameof(options));
		_provider = provider;
		_logger = logger;
	}

	/// <inheritdoc />
	public bool IsEnabledFor<TEntity>()
	{
		return _provider != null && GetPolicy(typeof(TEntity)).Enabled;
	}

	/// <inheritdoc />
	public bool IsEnabled => _provider != null && Options.Enabled;

	/// <inheritdoc />
	public int QueryCacheMaxRows => Options.QueryCacheMaxRows;

	/// <inheritdoc />
	public bool RequireQueryCacheScope => Options.RequireQueryCacheScope;

	/// <inheritdoc />
	public async Task<TEntity?> GetAsync<TEntity, TKey>(TKey key, CancellationToken cancellationToken = default)
		where TKey : IEquatable<TKey>
		where TEntity : class, IEntity<TKey>
	{
		var policy = GetPolicy(typeof(TEntity));
		if (_provider == null || !policy.Enabled || key == null)
		{
			return null;
		}

		var version = await TryReadVersionAsync(EntityVersionKey(typeof(TEntity)), cancellationToken).ConfigureAwait(false);
		if (version == null)
		{
			return null;
		}

		var cacheKey = TryBuildKey(typeof(TEntity), typeof(TKey), key, policy, version);
		if (cacheKey == null)
		{
			return null;
		}

		byte[]? data;
		try
		{
			data = await _provider.GetAsync(cacheKey, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			LogCacheFailure(exception, "get-entity");
			return null;
		}

		if (data == null || data.Length == 0)
		{
			return null;
		}

		try
		{
			var payload = Options.ValueTransformer?.Decode(data) ?? data;
			return _serializer.Deserialize<TEntity>(payload);
		}
		catch (Exception exception)
		{
			// 负载损坏/转换器不匹配时按未命中处理，避免缓存故障影响查询。
			LogCacheFailure(exception, "deserialize-entity");
			return null;
		}
	}

	/// <inheritdoc />
	public Task SetAsync<TEntity, TKey>(TKey key, TEntity entity, string version, CancellationToken cancellationToken = default)
		where TKey : IEquatable<TKey>
		where TEntity : class, IEntity<TKey>
	{
		return SetAsyncCore(key, entity, version, cancellationToken);
	}

	/// <inheritdoc />
	public async Task SetByEntityAsync(object entity, string version, CancellationToken cancellationToken = default)
	{
		if (entity == null || string.IsNullOrWhiteSpace(version))
		{
			return;
		}

		var entityType = ResolveEntityType(entity);
		var key = TryGetEntityKey(entity, entityType, out var keyType);
		if (key == null || keyType == null)
		{
			return;
		}

		await SetAsync(entityType, keyType, key, entity, version, cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task SetAsync(Type entityType, Type keyType, object key, object entity, string version, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(entityType);
		ArgumentNullException.ThrowIfNull(keyType);

		var policy = GetPolicy(entityType);
		if (_provider == null || !policy.Enabled || key == null || entity == null || string.IsNullOrWhiteSpace(version))
		{
			return;
		}

		var cacheKey = TryBuildKey(entityType, keyType, key, policy, version);
		if (cacheKey == null)
		{
			return;
		}

		byte[] payload;
		try
		{
			var serializeMethod = Check.EnsureNotNull(
				typeof(IEntityCacheSerializer).GetMethod(nameof(IEntityCacheSerializer.Serialize)),
				() => new MissingMethodException(nameof(IEntityCacheSerializer), nameof(IEntityCacheSerializer.Serialize)));
			var serializer = serializeMethod.MakeGenericMethod(entityType);
			payload = serializer.Invoke(_serializer, new[] { entity }) is byte[] serialized
				? serialized
				: throw new InvalidOperationException(Resources.IDS_ENTITY_SERIALIZATION_RESULT_REQUIRED);
			if (Options.ValueTransformer != null)
			{
				payload = Check.EnsureNotNull(Options.ValueTransformer.Encode(payload), () => new InvalidOperationException(Resources.IDS_CACHE_VALUE_TRANSFORM_RESULT_REQUIRED));
			}
		}
		catch (Exception exception)
		{
			LogCacheFailure(exception, "serialize-entity");
			return;
		}

		try
		{
			var cacheProvider = Check.EnsureNotNull(_provider, () => new InvalidOperationException(Resources.IDS_CACHE_PROVIDER_NOT_CONFIGURED));
			await cacheProvider.SetAsync(cacheKey, payload, CreateEntryOptions(policy), cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			LogCacheFailure(exception, "set-entity");
		}
	}

	/// <inheritdoc />
	public async Task<string?> GetEntityVersionAsync(Type entityType, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(entityType);
		if (!IsEnabled || !IsEnabledFor(entityType))
		{
			return null;
		}

		return await TryReadVersionAsync(EntityVersionKey(entityType), cancellationToken).ConfigureAwait(false);
	}

	private async Task SetAsyncCore<TEntity, TKey>(TKey key, TEntity entity, string version, CancellationToken cancellationToken)
		where TKey : IEquatable<TKey>
		where TEntity : class, IEntity<TKey>
	{
		var policy = GetPolicy(typeof(TEntity));
		if (_provider == null || !policy.Enabled || key == null || entity == null || string.IsNullOrWhiteSpace(version))
		{
			return;
		}

		var cacheKey = TryBuildKey(typeof(TEntity), typeof(TKey), key, policy, version);
		if (cacheKey == null)
		{
			return;
		}

		byte[] payload;
		try
		{
			payload = _serializer.Serialize(entity);
			if (Options.ValueTransformer != null)
			{
				payload = Check.EnsureNotNull(Options.ValueTransformer.Encode(payload), () => new InvalidOperationException(Resources.IDS_CACHE_VALUE_TRANSFORM_RESULT_REQUIRED));
			}
		}
		catch (Exception exception)
		{
			LogCacheFailure(exception, "serialize-entity");
			return;
		}

		try
		{
			var cacheProvider = Check.EnsureNotNull(_provider, () => new InvalidOperationException(Resources.IDS_CACHE_PROVIDER_NOT_CONFIGURED));
			await cacheProvider.SetAsync(cacheKey, payload, CreateEntryOptions(policy), cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			// 缓存写入失败不应影响业务流程。
			LogCacheFailure(exception, "set-entity");
		}
	}

	/// <inheritdoc />
	public async Task RemoveAsync<TEntity, TKey>(TKey key, CancellationToken cancellationToken = default)
		where TKey : IEquatable<TKey>
		where TEntity : class, IEntity<TKey>
	{
		var policy = GetPolicy(typeof(TEntity));
		if (_provider == null || !policy.Enabled || key == null)
		{
			return;
		}

		var version = await TryReadVersionAsync(EntityVersionKey(typeof(TEntity)), cancellationToken).ConfigureAwait(false);
		if (version == null)
		{
			return;
		}

		var cacheKey = TryBuildKey(typeof(TEntity), typeof(TKey), key, policy, version);
		if (cacheKey == null)
		{
			return;
		}

		try
		{
			await _provider.RemoveAsync(cacheKey, cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 缓存失效失败不应影响业务流程。
		}
	}

	/// <inheritdoc />
	public bool IsEnabledFor(Type entityType)
	{
		ArgumentNullException.ThrowIfNull(entityType);
		return _provider != null && GetPolicy(entityType).Enabled;
	}

	/// <inheritdoc />
	public async Task RemoveAsync(Type entityType, Type keyType, object key, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(entityType);
		ArgumentNullException.ThrowIfNull(keyType);

		var policy = GetPolicy(entityType);
		if (_provider == null || !policy.Enabled || key == null)
		{
			return;
		}

		var version = await TryReadVersionAsync(EntityVersionKey(entityType), cancellationToken).ConfigureAwait(false);
		if (version == null)
		{
			return;
		}

		var cacheKey = TryBuildKey(entityType, keyType, key, policy, version);
		if (cacheKey == null)
		{
			return;
		}

		try
		{
			await _provider.RemoveAsync(cacheKey, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			// 缓存失效失败不应影响业务流程。
			LogCacheFailure(exception, "remove-entity");
		}
	}

	/// <inheritdoc />
	public Task RemoveByEntityAsync(object entity, CancellationToken cancellationToken = default)
	{
		if (entity == null)
		{
			return Task.CompletedTask;
		}

		return RemoveByEntityAsync(entity, ResolveEntityType(entity), cancellationToken);
	}

	private Type ResolveEntityType(object entity)
	{
		var runtimeType = entity.GetType();
		for (var current = runtimeType; current != null && current != typeof(object); current = current.BaseType)
		{
			if (current != runtimeType && TryGetEntityKeyInterface(current) != null && IsEnabledFor(current))
			{
				return current;
			}
		}

		return runtimeType;
	}

	/// <inheritdoc />
	public Task RemoveByEntityAsync(object entity, Type entityType, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(entity);
		ArgumentNullException.ThrowIfNull(entityType);

		var key = TryGetEntityKey(entity, entityType, out var keyType);
		if (key == null || keyType == null)
		{
			return Task.CompletedTask;
		}

		return RemoveAsync(entityType, keyType, key, cancellationToken);
	}

	/// <inheritdoc />
	public void RemoveByEntity(object entity, Type entityType)
	{
		if (entity == null)
		{
			return;
		}

		ArgumentNullException.ThrowIfNull(entityType);
		var policy = GetPolicy(entityType);
		if (_provider == null || !policy.Enabled)
		{
			return;
		}

		var key = TryGetEntityKey(entity, entityType, out var keyType);
		if (key == null || keyType == null)
		{
			return;
		}

		var version = TryReadVersion(EntityVersionKey(entityType));
		if (version == null)
		{
			return;
		}

		var cacheKey = TryBuildKey(entityType, keyType, key, policy, version);
		if (cacheKey == null)
		{
			return;
		}

		try
		{
			_provider.Remove(cacheKey);
		}
		catch (Exception exception)
		{
			LogCacheFailure(exception, "remove-entity");
		}
	}

	/// <inheritdoc />
	public void InvalidateQueriesByEntityTypes(IEnumerable<Type> entityTypes)
	{
		if (!IsEnabled)
		{
			return;
		}

		BumpVersion(QueryVersionKey);
	}

	/// <inheritdoc />
	public async Task<TResult> GetOrSetQueryAsync<TResult>(string cacheKey, IReadOnlyCollection<Type> dependencyEntityTypes, Func<CancellationToken, Task<TResult>> factory, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
		ArgumentNullException.ThrowIfNull(factory);

		if (!IsEnabled)
		{
			return await factory(cancellationToken).ConfigureAwait(false);
		}

		var (cached, version) = await GetQueryPayloadWithVersionAsync(cacheKey, cancellationToken).ConfigureAwait(false);
		if (cached != null && cached.Length > 0)
		{
			try
			{
				// 空结果同样属于合法缓存值，因此不以 null 作为未命中判断。
				return _serializer.Deserialize<TResult>(cached)!;
			}
			catch
			{
				// 负载损坏或类型不兼容时回退到数据库查询。
			}
		}

		var result = await factory(cancellationToken).ConfigureAwait(false);
		if (version == null)
		{
			// provider 不可用：不写缓存，但查询结果照常返回。
			return result;
		}

		var effectiveExpiration = expiration ?? ResolveQueryExpiration(dependencyEntityTypes ?? Array.Empty<Type>());
		try
		{
			// 使用读取阶段拿到的版本写入：若期间已失效，该写入成为孤儿，不会污染新版本。
			await SetQueryPayloadAsync(cacheKey, _serializer.Serialize(result), version, effectiveExpiration, cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 序列化失败（如导航属性循环）时只返回结果，不影响查询。
		}

		return result;
	}

	/// <inheritdoc />
	public async Task<byte[]?> GetQueryPayloadAsync(string cacheKey, CancellationToken cancellationToken = default)
	{
		var (payload, _) = await GetQueryPayloadWithVersionAsync(cacheKey, cancellationToken).ConfigureAwait(false);
		return payload;
	}

	/// <inheritdoc />
	public async Task<(byte[]? Payload, string? Version)> GetQueryPayloadWithVersionAsync(string cacheKey, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);

		if (!IsEnabled)
		{
			return (null, null);
		}

		var version = await TryReadVersionAsync(QueryVersionKey, cancellationToken).ConfigureAwait(false);
		if (version == null)
		{
			return (null, null);
		}

		var key = BuildQueryCacheKey(cacheKey, version);
		byte[]? data;
		try
		{
			var cacheProvider = Check.EnsureNotNull(_provider, () => new InvalidOperationException(Resources.IDS_CACHE_PROVIDER_NOT_CONFIGURED));
			data = await cacheProvider.GetAsync(key, cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			return (null, version);
		}

		if (data == null || data.Length == 0)
		{
			return (null, version);
		}

		try
		{
			return (Options.ValueTransformer?.Decode(data) ?? data, version);
		}
		catch
		{
			return (null, version);
		}
	}

	/// <inheritdoc />
	public (byte[]? Payload, string? Version) GetQueryPayloadWithVersion(string cacheKey)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);

		if (!IsEnabled)
		{
			return (null, null);
		}

		var version = TryReadVersion(QueryVersionKey);
		if (version == null)
		{
			return (null, null);
		}

		var key = BuildQueryCacheKey(cacheKey, version);
		byte[]? data;
		try
		{
			data = Check.EnsureNotNull(_provider, () => new InvalidOperationException(Resources.IDS_CACHE_PROVIDER_NOT_CONFIGURED)).Get(key);
		}
		catch (Exception exception)
		{
			LogCacheFailure(exception, "get-query-payload");
			return (null, version);
		}

		if (data == null || data.Length == 0)
		{
			return (null, version);
		}

		try
		{
			return (Options.ValueTransformer?.Decode(data) ?? data, version);
		}
		catch (Exception exception)
		{
			LogCacheFailure(exception, "decode-query-payload");
			return (null, version);
		}
	}

	/// <inheritdoc />
	public async Task<string?> GetQueryVersionAsync(CancellationToken cancellationToken = default)
	{
		return IsEnabled
			? await TryReadVersionAsync(QueryVersionKey, cancellationToken).ConfigureAwait(false)
			: null;
	}

	/// <inheritdoc />
	/// <inheritdoc />
	public Task SetQueryPayloadAsync(string cacheKey, byte[] payload, string version, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
	{
		if (!IsEnabled)
		{
			return Task.CompletedTask;
		}

		return SetQueryPayloadCoreAsync(cacheKey, payload, version, expiration, cancellationToken);
	}

	/// <inheritdoc />
	public void SetQueryPayload(string cacheKey, byte[] payload, string version, TimeSpan? expiration = null)
	{
		if (!IsEnabled)
		{
			return;
		}

		ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
		ArgumentNullException.ThrowIfNull(payload);
		ArgumentException.ThrowIfNullOrWhiteSpace(version);

		var key = BuildQueryCacheKey(cacheKey, version);
		try
		{
			if (Options.ValueTransformer != null)
			{
				payload = Check.EnsureNotNull(Options.ValueTransformer.Encode(payload), () => new InvalidOperationException(Resources.IDS_CACHE_VALUE_TRANSFORM_RESULT_REQUIRED));
			}
		}
		catch (Exception exception)
		{
			LogCacheFailure(exception, "set-query-payload");
			return;
		}

		try
		{
			Check.EnsureNotNull(_provider, () => new InvalidOperationException(Resources.IDS_CACHE_PROVIDER_NOT_CONFIGURED)).Set(key, payload, new EntityCacheEntryOptions
			{
				AbsoluteExpirationRelativeToNow = expiration ?? Options.QueryCacheExpiration ?? Options.AbsoluteExpirationRelativeToNow,
				SlidingExpiration = Options.SlidingExpiration,
				EvictionPolicy = Options.EvictionPolicy,
				Group = "query"
			});
		}
		catch (Exception exception)
		{
			LogCacheFailure(exception, "set-query-payload");
		}
	}

	private async Task SetQueryPayloadCoreAsync(string cacheKey, byte[] payload, string version, TimeSpan? expiration, CancellationToken cancellationToken)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
		ArgumentNullException.ThrowIfNull(payload);
		ArgumentException.ThrowIfNullOrWhiteSpace(version);

		var key = BuildQueryCacheKey(cacheKey, version);
		try
		{
			if (Options.ValueTransformer != null)
			{
				payload = Check.EnsureNotNull(Options.ValueTransformer.Encode(payload), () => new InvalidOperationException(Resources.IDS_CACHE_VALUE_TRANSFORM_RESULT_REQUIRED));
			}
		}
		catch
		{
			return;
		}

		try
		{
			var cacheProvider = Check.EnsureNotNull(_provider, () => new InvalidOperationException(Resources.IDS_CACHE_PROVIDER_NOT_CONFIGURED));
			await cacheProvider.SetAsync(key, payload, new EntityCacheEntryOptions
			{
				AbsoluteExpirationRelativeToNow = expiration ?? Options.QueryCacheExpiration ?? Options.AbsoluteExpirationRelativeToNow,
				SlidingExpiration = Options.SlidingExpiration,
				EvictionPolicy = Options.EvictionPolicy,
				Group = "query"
			}, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			// 缓存写入失败不应影响业务流程。
			LogCacheFailure(exception, "set-query-payload");
		}
	}

	/// <inheritdoc />
	public async Task RemoveQueryAsync(string cacheKey, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
		if (_provider == null)
		{
			return;
		}

		var version = await TryReadVersionAsync(QueryVersionKey, cancellationToken).ConfigureAwait(false);
		if (version == null)
		{
			return;
		}

		try
		{
			await _provider.RemoveAsync(BuildQueryCacheKey(cacheKey, version), cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 缓存失效失败不应影响业务流程。
		}
	}

	/// <inheritdoc />
	public async Task InvalidateQueriesByEntityTypesAsync(IEnumerable<Type> entityTypes, CancellationToken cancellationToken = default)
	{
		if (!IsEnabled || entityTypes == null)
		{
			return;
		}

		// 写入一个全新的唯一令牌使所有既有查询缓存整体失效。
		// 唯一令牌不依赖原子自增/键枚举，即使并发失效发生写入覆盖，旧代也不会重新可达。
		await BumpVersionAsync(QueryVersionKey, cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task InvalidateEntitiesByTypeAsync(Type entityType, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(entityType);
		if (!IsEnabled || !IsEnabledFor(entityType))
		{
			return;
		}

		await BumpVersionAsync(EntityVersionKey(entityType), cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public TimeSpan? ResolveQueryExpiration(IReadOnlyCollection<Type> entityTypes)
	{
		TimeSpan? expiration = null;
		if (entityTypes != null)
		{
			foreach (var entityType in entityTypes.Where(x => x != null).Distinct())
			{
				var policy = GetPolicy(entityType);
				if (!policy.Enabled || policy.AbsoluteExpirationRelativeToNow is not { } candidate)
				{
					continue;
				}

				if (expiration == null || candidate < expiration.Value)
				{
					expiration = candidate;
				}
			}
		}

		// 取所有已配置值中最短的一个：实体策略、查询缓存默认值与全局绝对过期都可能限制有效期。
		foreach (var fallback in new[] { Options.QueryCacheExpiration, Options.AbsoluteExpirationRelativeToNow })
		{
			if (fallback is { } value && (expiration == null || value < expiration.Value))
			{
				expiration = value;
			}
		}

		return expiration;
	}

	/// <summary>
	/// 读取版本令牌；键缺失时创建新令牌，provider 读取失败时返回 <c>null</c>。
	/// </summary>
	private string? TryReadVersion(string key)
	{
		if (_provider == null)
		{
			return null;
		}

		byte[]? data;
		try
		{
			data = Check.EnsureNotNull(_provider, () => new InvalidOperationException(Resources.IDS_CACHE_PROVIDER_NOT_CONFIGURED)).Get(key);
		}
		catch (Exception exception)
		{
			LogCacheFailure(exception, "read-version");
			return null;
		}

		if (data != null && data.Length > 0)
		{
			var text = Encoding.UTF8.GetString(data);
			if (!string.IsNullOrWhiteSpace(text))
			{
				return text;
			}
		}

		var token = CreateVersionToken();
		try
		{
			_provider.Set(key, Encoding.UTF8.GetBytes(token), CreateVersionEntryOptions());
		}
		catch (Exception exception)
		{
			LogCacheFailure(exception, "initialize-version");
		}

		return token;
	}

	private void BumpVersion(string key)
	{
		if (_provider == null)
		{
			return;
		}

		try
		{
			_provider.Set(key, Encoding.UTF8.GetBytes(CreateVersionToken()), CreateVersionEntryOptions());
		}
		catch (Exception exception)
		{
			LogCacheFailure(exception, "bump-version");
		}
	}

	private async Task<string?> TryReadVersionAsync(string key, CancellationToken cancellationToken)
	{
		if (_provider == null)
		{
			return null;
		}

		byte[]? data;
		try
		{
			var cacheProvider = Check.EnsureNotNull(_provider, () => new InvalidOperationException(Resources.IDS_CACHE_PROVIDER_NOT_CONFIGURED));
			data = await cacheProvider.GetAsync(key, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			// 读取失败不能假定版本为 0，否则可能导致版本回退。
			LogCacheFailure(exception, "read-version");
			return null;
		}

		if (data != null && data.Length > 0)
		{
			var text = Encoding.UTF8.GetString(data);
			if (!string.IsNullOrWhiteSpace(text))
			{
				return text;
			}
		}

		// 键缺失/损坏：生成全新唯一令牌并落库，旧代键值不会再可达。
		var token = CreateVersionToken();
		try
		{
			await _provider.SetAsync(key, Encoding.UTF8.GetBytes(token), CreateVersionEntryOptions(), cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			// 写入失败仍返回新令牌，保证本次会话不会命中旧代。
			LogCacheFailure(exception, "initialize-version");
		}

		return token;
	}

	private async Task BumpVersionAsync(string key, CancellationToken cancellationToken)
	{
		if (_provider == null)
		{
			return;
		}

		// 直接写入全新令牌，无需读取旧值；并发失效即使互相覆盖，也不会回退到旧代。
		try
		{
			await _provider.SetAsync(key, Encoding.UTF8.GetBytes(CreateVersionToken()), CreateVersionEntryOptions(), cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			// 版本写入失败不应影响业务流程（缓存可能短暂过期，但不会污染新代）。
			LogCacheFailure(exception, "bump-version");
		}
	}

	private static string CreateVersionToken()
	{
		return $"{DateTime.UtcNow.Ticks:x}-{Guid.NewGuid():N}";
	}

	private static EntityCacheEntryOptions CreateVersionEntryOptions()
	{
		var options = new EntityCacheEntryOptions { Group = "version" };
		// 版本键被淘汰会导致旧缓存重新可达，内置 provider 需避免淘汰该键。
		options.Properties["never-evict"] = true;
		return options;
	}

	/// <inheritdoc />
	public string? ResolveQueryScope(object context)
	{
		if (Options.QueryCacheScope == null || context == null)
		{
			return null;
		}

		try
		{
			return Options.QueryCacheScope(context);
		}
		catch
		{
			return null;
		}
	}

	private string NormalizedPrefix => string.IsNullOrWhiteSpace(Options.KeyPrefix) ? "entity-cache" : Options.KeyPrefix.TrimEnd(':');

	private string QueryVersionKey => $"{NormalizedPrefix}:query-version";

	private string EntityVersionKey(Type entityType) => $"{NormalizedPrefix}:entity-version:{entityType.FullName ?? entityType.Name}";

	private string BuildQueryCacheKey(string cacheKey, string version)
	{
		return $"{NormalizedPrefix}:query:{version}:{cacheKey}";
	}

	private string? TryBuildKey(Type entityType, Type keyType, object key, EntityCachePolicy policy, string version)
	{
		try
		{
			return BuildKey(entityType, keyType, key, policy, version);
		}
		catch (Exception exception)
		{
			LogCacheFailure(exception, "build-key");
			return null;
		}
	}

	private string BuildKey(Type entityType, Type keyType, object key, EntityCachePolicy policy, string version)
	{
		var context = new EntityCacheKeyContext(entityType, keyType, key)
		{
			Prefix = policy.KeyPrefix,
			Separator = Options.KeySeparator,
			Group = policy.Group
		};

		var rawKey = Options.KeyFactory?.Invoke(context) ?? _keyBuilder.Build(context);
		var protectedKey = Options.KeyProtector?.Protect(rawKey) ?? rawKey;
		var separator = string.IsNullOrEmpty(Options.KeySeparator) ? ":" : Options.KeySeparator;
		return $"{protectedKey}{separator}v={version}";
	}

	private static object? TryGetEntityKey(object entity, Type entityType, out Type? keyType)
	{
		var iface = TryGetEntityKeyInterface(entityType);
		if (iface != null)
		{
			keyType = iface.GetGenericArguments()[0];
			var prop = iface.GetProperty("Id");
			if (prop != null)
			{
				return prop.GetValue(entity);
			}
		}

		keyType = null;
		return null;
	}

	private static Type? TryGetEntityKeyInterface(Type entityType)
	{
		return entityType.GetInterfaces().FirstOrDefault(x =>
			x.IsGenericType
			&& x.GetGenericTypeDefinition().FullName is "Nerosoft.Euonia.Repository.IEntity`1" or "Nerosoft.Euonia.Domain.IEntity`1");
	}

	private static EntityCacheEntryOptions CreateEntryOptions(EntityCachePolicy policy)
	{
		var options = new EntityCacheEntryOptions
		{
			AbsoluteExpirationRelativeToNow = policy.AbsoluteExpirationRelativeToNow,
			SlidingExpiration = policy.SlidingExpiration,
			Group = policy.Group,
			EvictionPolicy = policy.EvictionPolicy
		};

		foreach (var item in policy.Properties)
		{
			options.Properties[item.Key] = item.Value;
		}

		return options;
	}

	private void LogCacheFailure(Exception exception, string operation)
	{
		_logger?.LogWarning(exception, "Entity cache operation '{Operation}' failed.", operation);
	}

	private EntityCachePolicy GetPolicy(Type entityType)
	{
		var snapshot = Options;
		if (_policies.TryGetValue(entityType, out var entry) && ReferenceEquals(entry.Snapshot, snapshot))
		{
			return entry.Policy;
		}

		var policy = ResolvePolicy(entityType, snapshot);
		_policies[entityType] = (snapshot, policy);
		return policy;
	}

	private EntityCachePolicy ResolvePolicy(Type entityType, EntityCacheOptions options)
	{
		var attribute = entityType.GetCustomAttribute<EntityCacheAttribute>(false);
		var hasMarker = typeof(IEntityCache).IsAssignableFrom(entityType);

		var enabled = options.Enabled;
		if (enabled)
		{
			var filterResult = options.EntityFilter?.Invoke(entityType);
			if (filterResult.HasValue)
			{
				enabled = filterResult.Value;
			}
			else if (attribute != null)
			{
				enabled = attribute.Enabled && options.EnableForAttribute;
			}
			else if (hasMarker)
			{
				enabled = options.EnableForEntityCacheInterface;
			}
			else
			{
				enabled = false;
			}
		}

		var policy = new EntityCachePolicy
		{
			Enabled = enabled,
			KeyPrefix = options.KeyPrefix,
			Group = options.GroupResolver?.Invoke(entityType),
			AbsoluteExpirationRelativeToNow = options.AbsoluteExpirationRelativeToNow,
			SlidingExpiration = options.SlidingExpiration,
			EvictionPolicy = options.EvictionPolicy
		};

		if (attribute != null)
		{
			policy.Enabled = options.Enabled && attribute.Enabled && options.EnableForAttribute;
			if (!string.IsNullOrWhiteSpace(attribute.Group))
			{
				policy.Group = attribute.Group;
			}

			if (attribute.AbsoluteExpirationSeconds > 0)
			{
				policy.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(attribute.AbsoluteExpirationSeconds);
			}

			if (attribute.SlidingExpirationSeconds > 0)
			{
				policy.SlidingExpiration = TimeSpan.FromSeconds(attribute.SlidingExpirationSeconds);
			}
		}

		// 实体级覆盖最后应用，确保显式配置优先于特性/全局默认值。
		if (options.EntityPolicies.TryGetValue(entityType, out var entityPolicy))
		{
			ApplyPolicyOverride(policy, entityPolicy);
		}

		// Explicit entity policy can enable a specific entity even when global default is off? No: global Enabled is master switch.
		if (!options.Enabled)
		{
			policy.Enabled = false;
		}

		return policy;
	}

	private static void ApplyPolicyOverride(EntityCachePolicy target, EntityCachePolicyOverride source)
	{
		if (source.Enabled.HasValue)
		{
			target.Enabled = source.Enabled.Value;
		}

		if (!string.IsNullOrWhiteSpace(source.KeyPrefix))
		{
			target.KeyPrefix = source.KeyPrefix;
		}

		if (!string.IsNullOrWhiteSpace(source.Group))
		{
			target.Group = source.Group;
		}

		if (source.AbsoluteExpirationRelativeToNow.HasValue)
		{
			target.AbsoluteExpirationRelativeToNow = source.AbsoluteExpirationRelativeToNow;
		}

		if (source.SlidingExpiration.HasValue)
		{
			target.SlidingExpiration = source.SlidingExpiration;
		}

		if (!string.IsNullOrWhiteSpace(source.EvictionPolicy))
		{
			target.EvictionPolicy = source.EvictionPolicy;
		}

		foreach (var item in source.Properties)
		{
			target.Properties[item.Key] = item.Value;
		}
	}
}