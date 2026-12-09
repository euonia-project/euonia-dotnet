using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;
using Nerosoft.Euonia.Caching.Internal;

namespace Nerosoft.Euonia.Caching.Memory;

/// <summary>
/// 使用 <see cref="Microsoft.Extensions.Caching.Memory"/> 的缓存句柄实现。
/// </summary>
/// <typeparam name="TCacheValue">缓存值的类型。</typeparam>
public class MemoryCacheHandle<TCacheValue> : BaseCacheHandle<TCacheValue>
{
	/// <summary>
	/// 区域 token 的专用键类型：避免与普通字符串键共享命名空间而互相覆盖。
	/// </summary>
	private readonly record struct RegionTokenKey(string Region);

	private volatile MemoryCache _cache;

	/// <summary>
	/// 初始化 <see cref="MemoryCacheHandle{TCacheValue}"/> 类的新实例。
	/// </summary>
	/// <param name="managerConfiguration">管理器配置。</param>
	/// <param name="configuration">缓存句柄配置。</param>
	/// <param name="options">供应商特定的选项。</param>
	///
	public MemoryCacheHandle(CacheManagerConfiguration managerConfiguration, CacheHandleConfiguration configuration, MemoryCacheOptions? options = null)
		: base(managerConfiguration, configuration)
	{
		Check.EnsureNotNull(configuration, nameof(configuration));

		Options = options ?? new MemoryCacheOptions();
		_cache = MemoryCacheStoreRegistry.GetOrCreate(Options);
	}

	/// <inheritdoc/>
	public override int Count => _cache.Count;

	/// <summary>
	/// 获取创建该句柄时使用的内存缓存选项，同时用作共享底层存储的标识。
	/// </summary>
	internal MemoryCacheOptions Options { get; }

	/// <inheritdoc/>
	protected override void Dispose(bool disposeManaged)
	{
		// 存储按配置共享，不能在此释放：其他 TCacheValue 的句柄仍在使用同一实例。
		// 共享存储随 MemoryCacheOptions 实例一同被回收（见 _sharedStores 的说明）。
		base.Dispose(disposeManaged);
	}

	/// <inheritdoc/>
	public override void Clear()
	{
		// 存储为多句柄共享，因此只能清空内容，不能替换实例（替换并释放会让其他句柄失去存储）。
		// 这也修正了语义：文档承诺「清空本缓存及其所有区域」，而此前只清空了当前 TCacheValue 的那一份。
		lock (MemoryCacheStoreRegistry.GetAddLock(_cache))
		{
			_cache.Clear();
			MemoryCacheStoreRegistry.ClearTracked(_cache);
		}
	}

	/// <inheritdoc/>
	public override void ClearRegion(string region)
	{
		var token = new RegionTokenKey(region);
		lock (MemoryCacheStoreRegistry.GetAddLock(_cache))
		{
			_cache.RemoveChildren(token);
			_cache.Remove(token);
			MemoryCacheStoreRegistry.UntrackByPrefix(_cache, region + ":");
		}
	}

	/// <inheritdoc />
	public override bool Exists(string key)
	{
		return _cache.Contains(GetItemKey(key));
	}

	/// <inheritdoc />
	public override bool Exists(string key, string region)
	{
		Check.EnsureNotNullOrWhiteSpace(region, nameof(region));

		return _cache.Contains(GetItemKey(key, region));
	}

	/// <inheritdoc/>
	protected override CacheItem<TCacheValue>? GetCacheItemInternal(string key)
	{
		return GetCacheItemInternal(key, null);
	}

	/// <inheritdoc/>
	protected override CacheItem<TCacheValue>? GetCacheItemInternal(string key, string? region)
	{
		var fullKey = GetItemKey(key, region);

		if (_cache.Get(fullKey) is not CacheItem<TCacheValue> item)
		{
			return null;
		}

		if (item.IsExpired)
		{
			RemoveInternal(item.Key, item.Region);
			TriggerCacheSpecificRemove(item.Key, item.Region, CacheItemRemovedReason.Expired, item.Value);
			return null;
		}

		if (item.ExpirationMode == CacheExpirationMode.Sliding)
		{
			// 底层 MemoryCache 在读取时已刷新滑动过期；只需同步项的最后访问时间。
			// 绝不能把刚读出的旧项重新 Set 回去：并发写入的新值会被这个旧值覆盖。
			item.LastAccessedUtc = DateTime.UtcNow;
		}

		return item;
	}

	/// <inheritdoc/>
	protected override bool RemoveInternal(string key)
	{
		return RemoveInternal(key, null);
	}

	/// <inheritdoc/>
	protected override bool RemoveInternal(string key, string? region)
	{
		var fullKey = GetItemKey(key, region);
		var result = _cache.Contains(fullKey);
		if (result)
		{
			_cache.Remove(fullKey);
			MemoryCacheStoreRegistry.Untrack(_cache, fullKey);
		}

		return result;
	}

	/// <inheritdoc/>
	protected override bool AddInternalPrepared(CacheItem<TCacheValue> item)
	{
		var key = GetItemKey(item);
		var token = item.Region == null ? default : new RegionTokenKey(item.Region);

		// MemoryCache 没有原子 Add；在共享存储级锁内完成「检查 + 写入」，避免并发 Add 同时成功。
		lock (MemoryCacheStoreRegistry.GetAddLock(_cache))
		{
			if (_cache.Contains(key))
			{
				return false;
			}

			var options = GetOptions(item);
			_cache.Set(key, item, options);
			MemoryCacheStoreRegistry.Track(_cache, key);

			if (item.Region != null)
			{
				_cache.RegisterChild(token, key);
			}
		}

		return true;
	}

	/// <inheritdoc/>
	protected override void PutInternalPrepared(CacheItem<TCacheValue> item)
	{
		var key = GetItemKey(item);

		var options = GetOptions(item);
		_cache.Set(key, item, options);
		MemoryCacheStoreRegistry.Track(_cache, key);

		if (item.Region != null)
		{
			_cache.RegisterChild(new RegionTokenKey(item.Region), key);
		}
	}

	/// <inheritdoc />
	public override Task<long> RemoveByPrefixAsync(string prefix, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
		return Task.FromResult(MemoryCacheStoreRegistry.RemoveByPrefix(_cache, prefix));
	}

	private string GetItemKey(CacheItem<TCacheValue> item) => GetItemKey(item.Key, item.Region);

	private string GetItemKey(string key, string? region = null)
	{
		Check.EnsureNotNullOrWhiteSpace(key, nameof(key));

		if (string.IsNullOrWhiteSpace(region))
		{
			return key;
		}

		return region + ":" + key;
	}

	private MemoryCacheEntryOptions GetOptions(CacheItem<TCacheValue> item)
	{
		if (item.Region != null)
		{
			var token = new RegionTokenKey(item.Region);
			if (!_cache.Contains(token))
			{
				CreateRegionToken(token);
			}
		}

		var options = new MemoryCacheEntryOptions()
			.SetPriority(CacheItemPriority.Normal);

		if (item.ExpirationMode == CacheExpirationMode.Absolute)
		{
			// 用创建时间推算剩余有效期；直接使用完整超时会让缓存提升后的条目重新计时。
			var remaining = item.CreatedUtc.Add(item.ExpirationTimeout) - DateTime.UtcNow;
			options.SetAbsoluteExpiration(remaining > TimeSpan.Zero ? remaining : TimeSpan.FromMilliseconds(1));
			options.RegisterPostEvictionCallback(ItemRemoved, Tuple.Create(item.Key, item.Region));
		}

		if (item.ExpirationMode == CacheExpirationMode.Sliding)
		{
			options.SetSlidingExpiration(item.ExpirationTimeout);
			options.RegisterPostEvictionCallback(ItemRemoved, Tuple.Create(item.Key, item.Region));
		}

		item.LastAccessedUtc = DateTime.UtcNow;

		return options;
	}

	private void CreateRegionToken(object token)
	{
		var options = new MemoryCacheEntryOptions
		{
			Priority = CacheItemPriority.Normal,
			AbsoluteExpiration = DateTimeOffset.MaxValue,
			SlidingExpiration = TimeSpan.MaxValue,
		};

		_cache.Set(token, new ConcurrentDictionary<object, bool>(), options);
	}

	private void ItemRemoved(object key, object? value, EvictionReason reason, object? state)
	{
		var strKey = key as string;
		if (string.IsNullOrWhiteSpace(strKey))
		{
			return;
		}

		// 手动移除时不触发相关事件
		if (reason == EvictionReason.Removed)
		{
			return;
		}

		// 过期/逐出后同步回收键记录，避免共享存储的键集合随使用时间无界增长。
		if (reason is EvictionReason.Expired or EvictionReason.Capacity or EvictionReason.TokenExpired)
		{
			MemoryCacheStoreRegistry.Untrack(_cache, strKey);
		}

		if (state is Tuple<string, string> tuple)
		{
			if (tuple.Item2 != null)
			{
				Stats.OnRemove(tuple.Item2);
			}
			else
			{
				Stats.OnRemove();
			}

			object? originalValue = null;
			if (value is CacheItem<TCacheValue> item)
			{
				originalValue = item.Value;
			}

			// ReSharper disable once SwitchStatementMissingSomeEnumCasesNoDefault
			switch (reason)
			{
				case EvictionReason.Capacity:
					TriggerCacheSpecificRemove(tuple.Item1, tuple.Item2, CacheItemRemovedReason.Evicted, originalValue);
					break;
				case EvictionReason.Expired:
					TriggerCacheSpecificRemove(tuple.Item1, tuple.Item2, CacheItemRemovedReason.Expired, originalValue);
					break;
			}
		}
		else
		{
			Stats.OnRemove();
		}
	}
}