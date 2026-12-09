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
			LastAccessTicks = DateTimeOffset.UtcNow.UtcTicks;
			CreatedAtTicks = LastAccessTicks;
		}

		public byte[] Value { get; }

		public bool Pinned { get; }
		public DateTimeOffset? AbsoluteExpireAt { get; }
		public TimeSpan? SlidingExpiration { get; }
		public long LastAccessTicks;
		public long CreatedAtTicks { get; }

		public bool IsExpired(DateTimeOffset now)
		{
			if (AbsoluteExpireAt.HasValue && AbsoluteExpireAt.Value <= now)
			{
				return true;
			}

			if (SlidingExpiration.HasValue)
			{
				var lastAccess = new DateTimeOffset(Interlocked.Read(ref LastAccessTicks), TimeSpan.Zero);
				if (now - lastAccess > SlidingExpiration.Value)
				{
					return true;
				}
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
		return Task.FromResult(Get(key, cancellationToken));
	}

	/// <inheritdoc />
	public byte[]? Get(string key, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(key);
		cancellationToken.ThrowIfCancellationRequested();

		if (!_store.TryGetValue(key, out var entry))
		{
			return null;
		}

		var now = DateTimeOffset.UtcNow;
		if (entry.IsExpired(now))
		{
			_store.TryRemove(new KeyValuePair<string, CacheEntry>(key, entry));
			return null;
		}

		Interlocked.Exchange(ref entry.LastAccessTicks, now.UtcTicks);
		// 返回副本，避免调用方修改内部缓存数据。
		return entry.Value.ToArray();
	}

	/// <inheritdoc />
	public Task SetAsync(string key, byte[] value, EntityCacheEntryOptions options, CancellationToken cancellationToken = default)
	{
		Set(key, value, options, cancellationToken);
		return Task.CompletedTask;
	}

	/// <inheritdoc />
	public void Set(string key, byte[] value, EntityCacheEntryOptions options, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(key);
		ArgumentNullException.ThrowIfNull(value);
		cancellationToken.ThrowIfCancellationRequested();

		var now = DateTimeOffset.UtcNow;
		DateTimeOffset? absoluteExpireAt = null;
		if (options?.AbsoluteExpirationRelativeToNow is { } absolute)
		{
			if (absolute <= TimeSpan.Zero)
			{
				// 非正过期时间表示条目已过期，不写入。
				return;
			}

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
			_store[key] = new CacheEntry(value.ToArray(), absoluteExpireAt, sliding, pinned);
		}

		// 淘汰在锁外执行，避免持锁排序/扫描影响读路径。
		CompactIfNeeded(now);
	}

	/// <inheritdoc />
	public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
	{
		Remove(key, cancellationToken);
		return Task.CompletedTask;
	}

	/// <inheritdoc />
	public void Remove(string key, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(key);
		cancellationToken.ThrowIfCancellationRequested();
		_store.TryRemove(key, out _);
	}

	private void CompactIfNeeded(DateTimeOffset now)
	{
		var snapshot = _store.ToArray();

		// Remove expired entries first.
		foreach (var item in snapshot)
		{
			if (item.Value.IsExpired(now))
			{
				_store.TryRemove(item);
			}
		}

		var maxEntries = _options.MaxEntries;
		if (maxEntries <= 0)
		{
			return;
		}

		snapshot = _store.ToArray();
		var pinnedCount = snapshot.Count(x => x.Value.Pinned);
		var maxUnpinned = Math.Max(0, maxEntries - pinnedCount);
		var unpinnedCount = snapshot.Length - pinnedCount;
		if (unpinnedCount <= maxUnpinned)
		{
			return;
		}

		var overflow = unpinnedCount - maxUnpinned;
		var extra = (int)Math.Ceiling(maxEntries * _compactionRatio);
		var removeCount = Math.Max(1, overflow + extra);

		var evictionPolicy = (_options.EvictionPolicy ?? "LRU").Trim();
		IEnumerable<KeyValuePair<string, CacheEntry>> ordered = evictionPolicy.Equals("FIFO", StringComparison.OrdinalIgnoreCase)
			? snapshot.Where(x => !x.Value.Pinned).OrderBy(x => x.Value.CreatedAtTicks)
			: snapshot.Where(x => !x.Value.Pinned).OrderBy(x => Interlocked.Read(ref x.Value.LastAccessTicks));

		var removed = 0;
		foreach (var item in ordered)
		{
			if (removed >= removeCount)
			{
				break;
			}

			if (_store.TryRemove(item))
			{
				removed++;
			}
		}
	}
}