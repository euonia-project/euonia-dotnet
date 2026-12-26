using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace Nerosoft.Euonia.Caching;

/// <summary>
/// 定义 <see cref="BaseCacheManager{TValue}"/> 的“获取或添加”成员：未命中时通过值工厂创建并写入缓存。
/// </summary>
public partial class BaseCacheManager<TValue>
{
    /// <inheritdoc />
    public TValue GetOrAdd(string key, TValue value)
        => GetOrAdd(key, _ => value);

    /// <inheritdoc />
    public TValue GetOrAdd(string key, string region, TValue value)
        => GetOrAdd(key, region, (_, _) => value);

    /// <inheritdoc />
    public TValue GetOrAdd(string key, Func<string, TValue> valueFactory)
    {
        Check.EnsureNotNullOrWhiteSpace(key, nameof(key));
        Check.EnsureNotNull(valueFactory, nameof(valueFactory));

        return GetOrAddInternal(key, null, (k, _) => new CacheItem<TValue>(k, valueFactory(k))).Value;
    }

    /// <inheritdoc />
    public TValue GetOrAdd(string key, string region, Func<string, string, TValue> valueFactory)
    {
        Check.EnsureNotNullOrWhiteSpace(key, nameof(key));
        Check.EnsureNotNullOrWhiteSpace(region, nameof(region));
        Check.EnsureNotNull(valueFactory, nameof(valueFactory));

        return GetOrAddInternal(key, region, (k, _) => new CacheItem<TValue>(k, region, valueFactory(k, region))).Value;
    }

    /// <inheritdoc />
    public CacheItem<TValue> GetOrAdd(string key, Func<string, CacheItem<TValue>> valueFactory)
    {
        Check.EnsureNotNullOrWhiteSpace(key, nameof(key));
        Check.EnsureNotNull(valueFactory, nameof(valueFactory));

        return GetOrAddInternal(key, null, (k, _) => valueFactory(k));
    }

    /// <inheritdoc />
    public CacheItem<TValue> GetOrAdd(string key, string region, Func<string, string, CacheItem<TValue>> valueFactory)
    {
        Check.EnsureNotNullOrWhiteSpace(key, nameof(key));
        Check.EnsureNotNullOrWhiteSpace(region, nameof(region));
        Check.EnsureNotNull(valueFactory, nameof(valueFactory));

        return GetOrAddInternal(key, region, (k, _) => valueFactory(k, region));
    }

    /// <inheritdoc />
    public bool TryGetOrAdd(string key, Func<string, TValue> valueFactory, [MaybeNullWhen(false)] out TValue value)
    {
        Check.EnsureNotNullOrWhiteSpace(key, nameof(key));
        Check.EnsureNotNull(valueFactory, nameof(valueFactory));

        if (TryGetOrAddInternal(
            key,
            null,
            (k, _) =>
            {
                var newValue = valueFactory(k);
                return newValue == null ? null : new CacheItem<TValue>(k, newValue);
            },
            out var item))
        {
            value = item.Value;
            return true;
        }

        value = default;
        return false;
    }

    /// <inheritdoc />
    public bool TryGetOrAdd(string key, string region, Func<string, string, TValue> valueFactory, [MaybeNullWhen(false)] out TValue value)
    {
        Check.EnsureNotNullOrWhiteSpace(key, nameof(key));
        Check.EnsureNotNullOrWhiteSpace(region, nameof(region));
        Check.EnsureNotNull(valueFactory, nameof(valueFactory));

        if (TryGetOrAddInternal(
            key,
            region,
            (k, r) =>
            {
                var newValue = valueFactory(k, region);
                return newValue == null ? null : new CacheItem<TValue>(k, region, newValue);
            },
            out var item))
        {
            value = item.Value;
            return true;
        }

        value = default;
        return false;
    }

    /// <inheritdoc />
    public bool TryGetOrAdd(string key, Func<string, CacheItem<TValue>> valueFactory, [MaybeNullWhen(false)] out CacheItem<TValue> item)
    {
        Check.EnsureNotNullOrWhiteSpace(key, nameof(key));
        Check.EnsureNotNull(valueFactory, nameof(valueFactory));

        return TryGetOrAddInternal(key, null, (k, _) => valueFactory(k), out item);
    }

    /// <inheritdoc />
    public bool TryGetOrAdd(string key, string region, Func<string, string, CacheItem<TValue>> valueFactory, [MaybeNullWhen(false)] out CacheItem<TValue> item)
    {
        Check.EnsureNotNullOrWhiteSpace(key, nameof(key));
        Check.EnsureNotNullOrWhiteSpace(region, nameof(region));
        Check.EnsureNotNull(valueFactory, nameof(valueFactory));

        return TryGetOrAddInternal(key, region, (k, _) => valueFactory(k, region), out item);
    }

    /// <summary>
    /// 单飞（single-flight）表：同一 (region, key) 的并发未命中共享一次值工厂执行，
    /// 避免冷键/过期瞬间 N 个调用者同时打穿到数据源。条目在本次解析结束后移除。
    /// </summary>
    private readonly ConcurrentDictionary<(string? Region, string Key), Lazy<CacheItem<TValue>?>> _getOrAddFlights = new();

    /// <summary>
    /// 尝试获取指定键的缓存项；若不存在，则通过值工厂创建并添加。返回是否成功获取到缓存项。
    /// </summary>
    /// <param name="key">缓存键。</param>
    /// <param name="region">缓存键所在的区域；可为 <c>null</c>。</param>
    /// <param name="valueFactory">用于创建缓存项的值工厂函数。</param>
    /// <param name="item">获取到或新创建的缓存项。</param>
    /// <returns>如果成功获取或添加缓存项，则为 <c>true</c>；否则为 <c>false</c>。</returns>
    private bool TryGetOrAddInternal(
        string key,
        string? region,
        Func<string, string?, CacheItem<TValue>?> valueFactory,
        [MaybeNullWhen(false)] out CacheItem<TValue> item)
    {
        item = GetOrAddSingleFlight(key, region, valueFactory);
        return item != null;
    }

    /// <summary>
    /// 获取指定键的缓存项；若不存在，则通过值工厂创建并添加，并在重试耗尽后抛出异常。
    /// </summary>
    /// <param name="key">缓存键。</param>
    /// <param name="region">缓存键所在的区域；可为 <c>null</c>。</param>
    /// <param name="valueFactory">用于创建缓存项的值工厂函数。</param>
    /// <returns>获取到或新创建的缓存项。</returns>
    /// <exception cref="InvalidOperationException">当值工厂返回 <c>null</c> 时抛出。</exception>
    private CacheItem<TValue> GetOrAddInternal(string key, string? region, Func<string, string?, CacheItem<TValue>> valueFactory)
    {
        // 显式抛出异常以保持行为一致；否则稍后最终也会抛出。
        return Check.EnsureNotNull(
            GetOrAddSingleFlight(key, region, valueFactory),
			static () => new InvalidOperationException(Resources.IDS_CACHE_ITEM_MUST_NOT_BE_NULL));
    }

    /// <summary>
    /// 同一 (region, key) 的并发未命中只执行一次值工厂，其余调用者等待并复用结果。
    /// </summary>
    private CacheItem<TValue>? GetOrAddSingleFlight(string key, string? region, Func<string, string?, CacheItem<TValue>?> valueFactory)
    {
        var flightKey = (region, key);
        var lazy = _getOrAddFlights.GetOrAdd(flightKey, _ => new Lazy<CacheItem<TValue>?>(
            () =>
            {
                var existing = GetCacheItemInternal(key, region);
                if (existing != null)
                {
                    return existing;
                }

                var created = valueFactory(key, region);
                if (created == null)
                {
                    return null;
                }

                // 添加失败说明其他实例（进程/节点）已写入：优先返回已存在的项，保持与旧重试逻辑一致。
                return AddInternal(created) ? created : GetCacheItemInternal(key, region) ?? created;
            },
            LazyThreadSafetyMode.ExecutionAndPublication));

        try
        {
            return lazy.Value;
        }
        finally
        {
            _getOrAddFlights.TryRemove(new KeyValuePair<(string? Region, string Key), Lazy<CacheItem<TValue>?>>(flightKey, lazy));
        }
    }
}
