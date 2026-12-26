using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Options;

namespace Nerosoft.Euonia.Caching.Memory;

/// <summary>
/// 使用 <see cref="Microsoft.Extensions.Caching.Memory"/> 实现的 <see cref="ICacheService"/>。
/// </summary>
public class MemoryCacheService : BaseCacheService, ICacheService
{

	/// <summary>
	/// 同一键的并发未命中共享一次工厂执行（缓存击穿保护）。
	/// </summary>
	private readonly AsyncSingleFlight<(string Key, Type ValueType), object?> _getOrAddFlights = new();
	private readonly MemoryCacheManager _manager;

	/// <summary>
	/// 初始化 <see cref="MemoryCacheService"/> 类的新实例。
	/// </summary>
	/// <param name="options">包含缓存选项（如键前缀）的选项包装器。</param>
	/// <param name="keyTransformer">租户键转换器；未注册时为 <c>null</c>。</param>
	public MemoryCacheService(IOptions<MemoryCacheOptions> options, IKeyTransformer? keyTransformer = null)
	{
		_manager = new MemoryCacheManager(options.Value);
		KeyPrefix = options.Value.KeyPrefix;

		if (keyTransformer != null)
		{
			KeyTransformer = keyTransformer;
		}
	}

	/// <inheritdoc />
	[return: MaybeNull]
	public TValue Get<TValue>(string key)
	{
		key = RewriteKey(key);
		return GetCacheManager<TValue>().Get(key);
	}

	/// <inheritdoc />
	public bool TryGet<TValue>(string key, [MaybeNullWhen(false)] out TValue value)
	{
		key = RewriteKey(key);
		var item = GetCacheManager<TValue>().GetCacheItem(key);
		if (item != null)
		{
			value = item.Value;
			return true;
		}

		value = default;
		return false;
	}

	/// <inheritdoc />
	public TValue GetOrAdd<TValue>(string key, Func<TValue> factory, TimeSpan? timeout = null)
	{
		key = RewriteKey(key);
		var result = GetCacheManager<TValue>().GetOrAdd(key, _ =>
		{
			var value = factory();
			return GetCacheItem(key, value, timeout);
		});
		return result.Value;
	}

	/// <inheritdoc />
	public TValue GetOrAdd<TValue>(string key, Func<TValue> factory, DateTime timeout, bool isUtcTime = true)
	{
		var timespan = timeout - (isUtcTime ? DateTime.UtcNow : DateTime.Now);

		return GetOrAdd(key, factory, timespan);
	}

	/// <inheritdoc />
	[return: MaybeNull]
	public TValue AddOrUpdate<TValue>(string key, Func<TValue> factory, TimeSpan? timeout = null)
	{
		var value = factory();
		return AddOrUpdate(key, value, timeout);
	}

	/// <inheritdoc />
	[return: MaybeNull]
	public TValue AddOrUpdate<TValue>(string key, Func<TValue> factory, DateTime timeout, bool isUtcTime = true)
	{
		var timespan = timeout - (isUtcTime ? DateTime.UtcNow : DateTime.Now);
		return AddOrUpdate(key, factory, timespan);
	}

	/// <inheritdoc />
	[return: MaybeNull]
	public TValue AddOrUpdate<TValue>(string key, TValue value, TimeSpan? timeout = null)
	{
		key = RewriteKey(key);
		var cacheItem = GetCacheItem(key, value, timeout);
		return GetCacheManager<TValue>().AddOrUpdate(cacheItem, _ => value);
	}

	/// <inheritdoc />
	[return: MaybeNull]
	public TValue AddOrUpdate<TValue>(string key, TValue value, DateTime timeout, bool isUtcTime = true)
	{
		var timespan = timeout - (isUtcTime ? DateTime.UtcNow : DateTime.Now);

		return AddOrUpdate(key, value, timespan);
	}

	/// <inheritdoc />
	[return: MaybeNull]
	public TValue AddOrUpdate<TValue>(CacheItem<TValue> item)
	{
		// 应用键前缀（CacheItem 不可变，通过 WithKey 生成带前缀的新项）
		item = item.WithKey(RewriteKey(item.Key));

		return GetCacheManager<TValue>().AddOrUpdate(item, _ => item.Value);
	}

	/// <inheritdoc />
	public bool Remove<TValue>(string key)
	{
		key = RewriteKey(key);
		return GetCacheManager<TValue>().Remove(key);
	}

	/// <inheritdoc />
	public Task<Tuple<bool, TValue?>> TryGetAsync<TValue>(string key, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();

		key = RewriteKey(key);
		var item = GetCacheManager<TValue>().GetCacheItem(key);
		var value = item != null ? item.Value : default;

		return Task.FromResult(Tuple.Create<bool, TValue?>(item != null, value));
	}

	/// <inheritdoc />
	public async Task<TValue> GetOrAddAsync<TValue>(string key, Func<Task<TValue>> factory, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();

		key = RewriteKey(key);
		var manager = GetCacheManager<TValue>();

		var existing = manager.GetCacheItem(key);
		if (existing != null)
		{
			return existing.Value;
		}

		// 缓存写入放在飞行内部：飞行记录在写入完成后才移除，之后到达的请求要么命中缓存，要么仍能加入飞行，
		// 不会在“飞行已移除、缓存未写入”的窗口里再次执行工厂。
		var value = await _getOrAddFlights.RunAsync(
			(key, typeof(TValue)),
			async () =>
			{
				var produced = await factory().ConfigureAwait(false);
				var stored = manager.GetOrAdd(key, _ => GetCacheItem(key, produced, timeout));
				return (object?)stored.Value;
			}).ConfigureAwait(false);
		return value is TValue typedValue ? typedValue : throw new InvalidOperationException("缓存工厂未能返回有效值。");
	}

	/// <inheritdoc />
	public async Task<TValue> GetOrAddAsync<TValue>(string key, Func<Task<TValue>> factory, DateTime timeout, bool isUtcTime = true, CancellationToken cancellationToken = default)
	{
		var timespan = timeout - (isUtcTime ? DateTime.UtcNow : DateTime.Now);
		return await GetOrAddAsync(key, factory, timespan, cancellationToken);
	}

	/// <inheritdoc />
	public async Task<TValue> AddOrUpdateAsync<TValue>(string key, Func<Task<TValue>> factory, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();

		// 不要在此处重写键：AddOrUpdate 内部会重写，避免双重前缀
		var value = await factory();
		var updated = AddOrUpdate(key, value, timeout);
		return Check.EnsureNotNull(updated, () => new InvalidOperationException("缓存更新未能返回值。"));
	}

	/// <inheritdoc />
	public async Task<TValue> AddOrUpdateAsync<TValue>(string key, Func<Task<TValue>> factory, DateTime timeout, bool isUtcTime = true, CancellationToken cancellationToken = default)
	{
		var timespan = timeout - (isUtcTime ? DateTime.UtcNow : DateTime.Now);
		return await AddOrUpdateAsync(key, factory, timespan, cancellationToken);
	}

	/// <inheritdoc />
	public async Task<TValue> AddOrUpdateAsync<TValue>(Func<Task<CacheItem<TValue>>> factory, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();

		var item = await factory();
		var updated = AddOrUpdate(item);
		return Check.EnsureNotNull(updated, () => new InvalidOperationException("缓存更新未能返回值。"));
	}

	/// <inheritdoc />
	protected override ICacheManager<TValue> GetCacheManager<TValue>()
	{
		return _manager.Instance<TValue>();
	}
}
