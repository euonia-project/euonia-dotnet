using System.Collections.Concurrent;

namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 基于内存的实体缓存提供程序。
/// </summary>
/// <remarks>
/// 该实现仅作为默认示例/本地开发用途，不提供分布式一致性。
/// 支持容量限制与简单淘汰（LRU/FIFO）；压缩建议通过 <see cref="EntityCacheOptions.ValueTransformer"/> 配置。
/// </remarks>
internal sealed class LocalEntityCacheProvider : IEntityCacheProvider
{
	private sealed class CacheEntry
	{
		public CacheEntry(byte[] value, DateTimeOffset? absoluteExpireAt, TimeSpan? slidingExpiration, bool pinned)
		{
			Value = value;
			AbsoluteExpireAt = absoluteExpireAt;
			SlidingExpiration = slidingExpiration;
			Pinned = pinned;
			LastAccessAtUtc = DateTimeOffset.UtcNow;
			CreatedAtUtc = LastAccessAtUtc;
		}

		public byte[] Value { get; }

		public bool Pinned { get; }
		public DateTimeOffset? AbsoluteExpireAt { get; }
		public TimeSpan? SlidingExpiration { get; }
		public DateTimeOffset LastAccessAtUtc { get; set; }
		public DateTimeOffset CreatedAtUtc { get; }

		public bool IsExpired(DateTimeOffset now)
		{
			if (AbsoluteExpireAt.HasValue && AbsoluteExpireAt.Value <= now)
			{
				return true;
			}

			if (SlidingExpiration.HasValue && now - LastAccessAtUtc > SlidingExpiration.Value)
			{
				return true;
			}

			return false;
		}
	}

	private readonly ConcurrentDictionary<string, CacheEntry> _store = new(StringComparer.Ordinal);
	private readonly object _gate = new();
	private readonly LocalEntityCacheOptions _options;
	private readonly double _compactionRatio;

	/// <summary>
	/// 初始化 <see cref="LocalEntityCacheProvider"/> 类的新实例。
	/// </summary>
	public LocalEntityCacheProvider()
		: this(new LocalEntityCacheOptions())
	{
	}

	/// <summary>
	/// 初始化 <see cref="LocalEntityCacheProvider"/> 类的新实例。
	/// </summary>
	/// <param name="options">内存缓存选项。</param>
	public LocalEntityCacheProvider(LocalEntityCacheOptions options)
	{
		_options = options;
		_compactionRatio = _options.CompactionRatio is > 0 and <= 1 ? _options.CompactionRatio : 0.1d;
	}

	/// <inheritdoc />
	public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(key);
		cancellationToken.ThrowIfCancellationRequested();

		if (!_store.TryGetValue(key, out var entry))
		{
			return Task.FromResult<byte[]?>(null);
		}

		var now = DateTimeOffset.UtcNow;
		if (entry.IsExpired(now))
		{
			_store.TryRemove(key, out _);
			return Task.FromResult<byte[]?>(null);
		}

		entry.LastAccessAtUtc = now;
		return Task.FromResult<byte[]?>(entry.Value);
	}

	/// <inheritdoc />
	public Task SetAsync(string key, byte[] value, EntityCacheEntryOptions options, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(key);
		ArgumentNullException.ThrowIfNull(value);
		cancellationToken.ThrowIfCancellationRequested();

		var now = DateTimeOffset.UtcNow;
		DateTimeOffset? absoluteExpireAt = null;
		if (options?.AbsoluteExpirationRelativeToNow is { } absolute && absolute > TimeSpan.Zero)
		{
			absoluteExpireAt = now.Add(absolute);
		}

		TimeSpan? sliding = null;
		if (options?.SlidingExpiration is { } slidingExpiration && slidingExpiration > TimeSpan.Zero)
		{
			sliding = slidingExpiration;
		}

		var pinned = options?.Properties.ContainsKey("never-evict") == true;
		lock (_gate)
		{
			_store[key] = new CacheEntry(value, absoluteExpireAt, sliding, pinned);
			CompactIfNeeded(now);
		}

		return Task.CompletedTask;
	}

	/// <inheritdoc />
	public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(key);
		cancellationToken.ThrowIfCancellationRequested();
		_store.TryRemove(key, out _);
		return Task.CompletedTask;
	}

	private void CompactIfNeeded(DateTimeOffset now)
	{
		// Remove expired entries first.
		foreach (var item in _store)
		{
			if (item.Value.IsExpired(now))
			{
				_store.TryRemove(item.Key, out _);
			}
		}

		var maxEntries = _options.MaxEntries;
		if (maxEntries <= 0 || _store.Count <= maxEntries)
		{
			return;
		}

		var overflow = _store.Count - maxEntries;
		var extra = (int)Math.Ceiling(maxEntries * _compactionRatio);
		var removeCount = Math.Max(1, overflow + extra);

		var evictionPolicy = (_options.EvictionPolicy ?? "LRU").Trim();
		IEnumerable<KeyValuePair<string, CacheEntry>> ordered = evictionPolicy.Equals("FIFO", StringComparison.OrdinalIgnoreCase)
			? _store.Where(x => !x.Value.Pinned).OrderBy(x => x.Value.CreatedAtUtc)
			: _store.Where(x => !x.Value.Pinned).OrderBy(x => x.Value.LastAccessAtUtc); // LRU default

		foreach (var item in ordered.Take(removeCount))
		{
			_store.TryRemove(item.Key, out _);
			if (_store.Count <= maxEntries)
			{
				break;
			}
		}
	}
}