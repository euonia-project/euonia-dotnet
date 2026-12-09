using System.Collections.Concurrent;
using System.Reflection;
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
	/// 异步设置实体缓存（仅读取穿透回填时使用）。
	/// </summary>
	/// <typeparam name="TEntity">实体类型。</typeparam>
	/// <typeparam name="TKey">主键类型。</typeparam>
	/// <param name="key">主键值。</param>
	/// <param name="entity">实体实例。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	Task SetAsync<TEntity, TKey>(TKey key, TEntity entity, CancellationToken cancellationToken = default)
		where TKey : IEquatable<TKey>
		where TEntity : class, IEntity<TKey>;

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
	/// 异步写入原始查询缓存负载（框架内部使用，供查询拦截器复用）。
	/// </summary>
	/// <param name="cacheKey">业务缓存键。</param>
	/// <param name="payload">待编码的负载字节。</param>
	/// <param name="expiration">可选过期时间。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	Task SetQueryPayloadAsync(string cacheKey, byte[] payload, TimeSpan? expiration = null, CancellationToken cancellationToken = default);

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
}

/// <summary>
/// 默认实体缓存管理器。
/// </summary>
internal sealed class DefaultEntityCacheManager : IEntityCacheManager
{
	private readonly IEntityCacheProvider? _provider;
	private readonly IEntityCacheKeyBuilder _keyBuilder;
	private readonly IEntityCacheSerializer _serializer;
	private readonly EntityCacheOptions _options;
	private readonly ConcurrentDictionary<Type, EntityCachePolicy> _policies = new();

	/// <summary>
	/// 初始化 <see cref="DefaultEntityCacheManager"/> 类的新实例。
	/// </summary>
	/// <param name="keyBuilder">键构建器。</param>
	/// <param name="serializer">序列化器。</param>
	/// <param name="options">缓存选项。</param>
	/// <param name="provider">缓存提供程序。</param>
	public DefaultEntityCacheManager(
		IEntityCacheKeyBuilder keyBuilder,
		IEntityCacheSerializer serializer,
		IOptions<EntityCacheOptions> options,
		IEntityCacheProvider? provider = null)
	{
		_keyBuilder = keyBuilder;
		_serializer = serializer;
		_options = options?.Value ?? new EntityCacheOptions();
		_provider = provider;
	}

	/// <inheritdoc />
	public bool IsEnabledFor<TEntity>()
	{
		return _provider != null && GetPolicy(typeof(TEntity)).Enabled;
	}

	/// <inheritdoc />
	public bool IsEnabled => _provider != null && _options.Enabled;

	/// <inheritdoc />
	public int QueryCacheMaxRows => _options.QueryCacheMaxRows;

	/// <inheritdoc />
	public async Task<TEntity?> GetAsync<TEntity, TKey>(TKey key, CancellationToken cancellationToken = default)
		where TKey : IEquatable<TKey>
		where TEntity : class, IEntity<TKey>
	{
		var policy = GetPolicy(typeof(TEntity));
		if (_provider == null || !policy.Enabled)
		{
			return null;
		}

		var version = await ReadVersionAsync(EntityVersionKey(typeof(TEntity)), cancellationToken).ConfigureAwait(false);
		var cacheKey = BuildKey(typeof(TEntity), typeof(TKey), key, policy, version);
		byte[]? data;
		try
		{
			data = await _provider!.GetAsync(cacheKey, cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			return null;
		}

		if (data == null || data.Length == 0)
		{
			return null;
		}

		try
		{
			var payload = _options.ValueTransformer?.Decode(data) ?? data;
			return _serializer.Deserialize<TEntity>(payload);
		}
		catch
		{
			// 负载损坏/转换器不匹配时按未命中处理，避免缓存故障影响查询。
			return null;
		}
	}

	/// <inheritdoc />
	public async Task SetAsync<TEntity, TKey>(TKey key, TEntity entity, CancellationToken cancellationToken = default)
		where TKey : IEquatable<TKey>
		where TEntity : class, IEntity<TKey>
	{
		var policy = GetPolicy(typeof(TEntity));
		if (_provider == null || !policy.Enabled || key == null || entity == null)
		{
			return;
		}

		var version = await ReadVersionAsync(EntityVersionKey(typeof(TEntity)), cancellationToken).ConfigureAwait(false);
		var cacheKey = BuildKey(typeof(TEntity), typeof(TKey), key, policy, version);
		byte[] payload;
		try
		{
			payload = _serializer.Serialize(entity);
			if (_options.ValueTransformer != null)
			{
				payload = _options.ValueTransformer.Encode(payload);
			}
		}
		catch
		{
			return;
		}

		try
		{
			await _provider.SetAsync(cacheKey, payload, CreateEntryOptions(policy), cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 缓存写入失败不应影响业务流程。
		}
	}

	/// <inheritdoc />
	public async Task RemoveAsync<TEntity, TKey>(TKey key, CancellationToken cancellationToken = default)
		where TKey : IEquatable<TKey>
		where TEntity : class, IEntity<TKey>
	{
		var policy = GetPolicy(typeof(TEntity));
		if (_provider == null || !policy.Enabled)
		{
			return;
		}

		var version = await ReadVersionAsync(EntityVersionKey(typeof(TEntity)), cancellationToken).ConfigureAwait(false);
		var cacheKey = BuildKey(typeof(TEntity), typeof(TKey), key, policy, version);
		try
		{
			await _provider!.RemoveAsync(cacheKey, cancellationToken).ConfigureAwait(false);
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
		if (_provider == null || !policy.Enabled)
		{
			return;
		}

		var version = await ReadVersionAsync(EntityVersionKey(entityType), cancellationToken).ConfigureAwait(false);
		var cacheKey = BuildKey(entityType, keyType, key, policy, version);
		try
		{
			await _provider!.RemoveAsync(cacheKey, cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 缓存失效失败不应影响业务流程。
		}
	}

	/// <inheritdoc />
	public Task RemoveByEntityAsync(object entity, CancellationToken cancellationToken = default)
	{
		return RemoveByEntityAsync(entity, entity.GetType(), cancellationToken);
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
	public async Task<TResult> GetOrSetQueryAsync<TResult>(string cacheKey, IReadOnlyCollection<Type> dependencyEntityTypes, Func<CancellationToken, Task<TResult>> factory, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
		ArgumentNullException.ThrowIfNull(factory);

		if (!IsEnabled)
		{
			return await factory(cancellationToken).ConfigureAwait(false);
		}

		var cached = await GetQueryPayloadAsync(cacheKey, cancellationToken).ConfigureAwait(false);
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
		var effectiveExpiration = expiration ?? ResolveQueryExpiration(dependencyEntityTypes ?? Array.Empty<Type>());
		try
		{
			await SetQueryPayloadAsync(cacheKey, _serializer.Serialize(result), effectiveExpiration, cancellationToken).ConfigureAwait(false);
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
		ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);

		if (!IsEnabled)
		{
			return null;
		}

		var version = await ReadVersionAsync(QueryVersionKey, cancellationToken).ConfigureAwait(false);
		var key = BuildQueryCacheKey(cacheKey, version);
		byte[]? data;
		try
		{
			data = await _provider!.GetAsync(key, cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			return null;
		}

		if (data == null || data.Length == 0)
		{
			return null;
		}

		try
		{
			return _options.ValueTransformer?.Decode(data) ?? data;
		}
		catch
		{
			return null;
		}
	}

	/// <inheritdoc />
	public async Task SetQueryPayloadAsync(string cacheKey, byte[] payload, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
		ArgumentNullException.ThrowIfNull(payload);

		if (!IsEnabled)
		{
			return;
		}

		var version = await ReadVersionAsync(QueryVersionKey, cancellationToken).ConfigureAwait(false);
		var key = BuildQueryCacheKey(cacheKey, version);
		try
		{
			if (_options.ValueTransformer != null)
			{
				payload = _options.ValueTransformer.Encode(payload);
			}
		}
		catch
		{
			return;
		}

		try
		{
			await _provider!.SetAsync(key, payload, new EntityCacheEntryOptions
			{
				AbsoluteExpirationRelativeToNow = expiration ?? _options.QueryCacheExpiration ?? _options.AbsoluteExpirationRelativeToNow,
				SlidingExpiration = _options.SlidingExpiration,
				EvictionPolicy = _options.EvictionPolicy,
				Group = "query"
			}, cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 缓存写入失败不应影响业务流程。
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

		var version = await ReadVersionAsync(QueryVersionKey, cancellationToken).ConfigureAwait(false);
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

		// 通过递增查询缓存版本号使所有既有查询缓存整体失效。
		// 版本号方式不依赖 provider 的键枚举/前缀扫描能力，适用于任意 KV 实现（含分布式缓存）。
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

		return expiration ?? _options.QueryCacheExpiration ?? _options.AbsoluteExpirationRelativeToNow;
	}

	private async Task<long> ReadVersionAsync(string key, CancellationToken cancellationToken)
	{
		if (_provider == null)
		{
			return 0;
		}

		byte[]? data;
		try
		{
			data = await _provider.GetAsync(key, cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			return 0;
		}

		if (data != null && data.Length > 0)
		{
			var text = System.Text.Encoding.UTF8.GetString(data);
			if (long.TryParse(text, out var version))
			{
				return version;
			}
		}

		// 版本键缺失/损坏时生成一个全新版本并落库：
		// 避免 provider 淘汰版本键后，旧版本键值重新变为可达（脏缓存）。
		var initial = DateTime.UtcNow.Ticks;
		try
		{
			var bytes = System.Text.Encoding.UTF8.GetBytes(initial.ToString(System.Globalization.CultureInfo.InvariantCulture));
			await _provider.SetAsync(key, bytes, CreateVersionEntryOptions(), cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 版本写入失败时仍返回新版本，确保旧缓存不可达。
		}

		return initial;
	}

	private async Task BumpVersionAsync(string key, CancellationToken cancellationToken)
	{
		if (_provider == null)
		{
			return;
		}

		var current = await ReadVersionAsync(key, cancellationToken).ConfigureAwait(false);
		var bytes = System.Text.Encoding.UTF8.GetBytes((current + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
		try
		{
			await _provider.SetAsync(key, bytes, CreateVersionEntryOptions(), cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 版本写入失败不应影响业务流程。
		}
	}

	private static EntityCacheEntryOptions CreateVersionEntryOptions()
	{
		var options = new EntityCacheEntryOptions { Group = "version" };
		// 版本键被淘汰会导致旧缓存重新可达，内置 provider 需避免淘汰该键。
		options.Properties["never-evict"] = true;
		return options;
	}

	private string NormalizedPrefix => string.IsNullOrWhiteSpace(_options.KeyPrefix) ? "entity-cache" : _options.KeyPrefix.TrimEnd(':');

	private string QueryVersionKey => $"{NormalizedPrefix}:query-version";

	private string EntityVersionKey(Type entityType) => $"{NormalizedPrefix}:entity-version:{entityType.FullName ?? entityType.Name}";

	private string BuildQueryCacheKey(string cacheKey, long version)
	{
		return $"{NormalizedPrefix}:query:{version}:{cacheKey}";
	}

	private string BuildKey(Type entityType, Type keyType, object key, EntityCachePolicy policy, long version)
	{
		var context = new EntityCacheKeyContext(entityType, keyType, key)
		{
			Prefix = policy.KeyPrefix,
			Separator = _options.KeySeparator,
			Group = policy.Group
		};

		var rawKey = _options.KeyFactory?.Invoke(context) ?? _keyBuilder.Build(context);
		var protectedKey = _options.KeyProtector?.Protect(rawKey) ?? rawKey;
		var separator = string.IsNullOrEmpty(_options.KeySeparator) ? ":" : _options.KeySeparator;
		return $"{protectedKey}{separator}v={version}";
	}

	private static object? TryGetEntityKey(object entity, Type entityType, out Type? keyType)
	{
		var iface = entityType.GetInterfaces().FirstOrDefault(x => x.IsGenericType && x.GetGenericTypeDefinition() == typeof(IEntity<>));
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

	private EntityCachePolicy GetPolicy(Type entityType)
	{
		return _policies.GetOrAdd(entityType, ResolvePolicy);
	}

	private EntityCachePolicy ResolvePolicy(Type entityType)
	{
		var attribute = entityType.GetCustomAttribute<EntityCacheAttribute>(false);
		var hasMarker = typeof(IEntityCache).IsAssignableFrom(entityType);

		var enabled = _options.Enabled;
		if (enabled)
		{
			var filterResult = _options.EntityFilter?.Invoke(entityType);
			if (filterResult.HasValue)
			{
				enabled = filterResult.Value;
			}
			else if (attribute != null)
			{
				enabled = attribute.Enabled && _options.EnableForAttribute;
			}
			else if (hasMarker)
			{
				enabled = _options.EnableForEntityCacheInterface;
			}
			else
			{
				enabled = false;
			}
		}

		var policy = new EntityCachePolicy
		{
			Enabled = enabled,
			KeyPrefix = _options.KeyPrefix,
			Group = _options.GroupResolver?.Invoke(entityType),
			AbsoluteExpirationRelativeToNow = _options.AbsoluteExpirationRelativeToNow,
			SlidingExpiration = _options.SlidingExpiration,
			EvictionPolicy = _options.EvictionPolicy
		};

		if (_options.EntityPolicies.TryGetValue(entityType, out var entityPolicy))
		{
			ApplyPolicyOverride(policy, entityPolicy);
		}

		if (attribute != null)
		{
			policy.Enabled = _options.Enabled && attribute.Enabled && _options.EnableForAttribute;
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

		// Explicit entity policy can enable a specific entity even when global default is off? No: global Enabled is master switch.
		if (!_options.Enabled)
		{
			policy.Enabled = false;
		}

		return policy;
	}

	private static void ApplyPolicyOverride(EntityCachePolicy target, EntityCachePolicy source)
	{
		target.Enabled = source.Enabled;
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