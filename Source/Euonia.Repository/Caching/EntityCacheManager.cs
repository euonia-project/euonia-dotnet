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
	public async Task<TEntity?> GetAsync<TEntity, TKey>(TKey key, CancellationToken cancellationToken = default)
		where TKey : IEquatable<TKey>
		where TEntity : class, IEntity<TKey>
	{
		var policy = GetPolicy(typeof(TEntity));
		if (_provider == null || !policy.Enabled)
		{
			return null;
		}

		var cacheKey = BuildKey(typeof(TEntity), typeof(TKey), key, policy);
		var data = await _provider!.GetAsync(cacheKey, cancellationToken).ConfigureAwait(false);
		if (data == null || data.Length == 0)
		{
			return null;
		}

		var payload = _options.ValueTransformer?.Decode(data) ?? data;
		return _serializer.Deserialize<TEntity>(payload);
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

		var cacheKey = BuildKey(typeof(TEntity), typeof(TKey), key, policy);
		var payload = _serializer.Serialize(entity);
		if (_options.ValueTransformer != null)
		{
			payload = _options.ValueTransformer.Encode(payload);
		}

		await _provider.SetAsync(cacheKey, payload, CreateEntryOptions(policy), cancellationToken).ConfigureAwait(false);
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

		var cacheKey = BuildKey(typeof(TEntity), typeof(TKey), key, policy);
		await _provider!.RemoveAsync(cacheKey, cancellationToken).ConfigureAwait(false);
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

		var cacheKey = BuildKey(entityType, keyType, key, policy);
		await _provider!.RemoveAsync(cacheKey, cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public Task RemoveByEntityAsync(object entity, CancellationToken cancellationToken = default)
	{
		var entityType = entity.GetType();
		var key = TryGetEntityKey(entity, entityType, out var keyType);
		if (key == null || keyType == null)
		{
			return Task.CompletedTask;
		}

		return RemoveAsync(entityType, keyType, key, cancellationToken);
	}

	private string BuildKey(Type entityType, Type keyType, object key, EntityCachePolicy policy)
	{
		var context = new EntityCacheKeyContext(entityType, keyType, key)
		{
			Prefix = policy.KeyPrefix,
			Separator = _options.KeySeparator,
			Group = policy.Group
		};

		var rawKey = _options.KeyFactory?.Invoke(context) ?? _keyBuilder.Build(context);
		return _options.KeyProtector?.Protect(rawKey) ?? rawKey;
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
			EvictionPolicy = _options.EvictionPolicy,
			CacheOnUncommittedSave = _options.CacheOnUncommittedSave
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

		target.CacheOnUncommittedSave = source.CacheOnUncommittedSave;
		foreach (var item in source.Properties)
		{
			target.Properties[item.Key] = item.Value;
		}
	}
}