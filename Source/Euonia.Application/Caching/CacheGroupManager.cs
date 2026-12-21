using System.Collections.Concurrent;
using Nerosoft.Euonia.Caching;

namespace Nerosoft.Euonia.Application;

/// <summary>
/// <see cref="ICacheGroupManager"/> 的内存实现，持有缓存键—组索引并调用 <see cref="ICacheService.Remove{TValue}"/> 失效缓存。
/// </summary>
public class CacheGroupManager : ICacheGroupManager
{
	/// <summary>
	/// 默认索引条目上限：缓存条目按 TTL 过期时不会回调本索引，
	/// 若不做上限，长进程中的索引会随缓存键基数无界增长（键里通常含有序列化参数）。
	/// </summary>
	private const int DEFAULT_MAX_ENTRIES = 100_000;

	private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _index = new(StringComparer.Ordinal);
	private readonly ConcurrentQueue<(string Group, string Key)> _insertionOrder = new();
	private readonly IServiceProvider _serviceProvider;
	private readonly int _maxEntries;
	private int _count;

	/// <summary>
	/// 初始化 <see cref="CacheGroupManager"/> 类的新实例。
	/// </summary>
	/// <param name="serviceProvider">用于惰性解析 <see cref="ICacheService"/> 的服务容器。</param>
	/// <param name="maxEntries">索引条目上限；超出后按插入顺序淘汰最旧的条目。非正值表示不限制。</param>
	public CacheGroupManager(IServiceProvider serviceProvider, int maxEntries = DEFAULT_MAX_ENTRIES)
	{
		_serviceProvider = serviceProvider;
		_maxEntries = maxEntries;
	}

	/// <inheritdoc />
	public void Register(string key, IEnumerable<string> groups)
	{
		if (string.IsNullOrEmpty(key))
		{
			return;
		}

		foreach (var group in groups)
		{
			if (string.IsNullOrEmpty(group))
			{
				continue;
			}

			var bucket = _index.GetOrAdd(group, _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal));
			if (bucket.TryAdd(key, 0))
			{
				Interlocked.Increment(ref _count);
				_insertionOrder.Enqueue((group, key));
				Trim();
			}
		}
	}

	/// <summary>
	/// 超过上限时按插入顺序淘汰最旧的索引项；被淘汰的缓存条目本身仍按 TTL 过期，
	/// 只是不再能通过组失效命中它（有界内存优先于索引完整性）。
	/// </summary>
	private void Trim()
	{
		while (_maxEntries > 0 && Volatile.Read(ref _count) > _maxEntries && _insertionOrder.TryDequeue(out var entry))
		{
			if (_index.TryGetValue(entry.Group, out var bucket) && bucket.TryRemove(entry.Key, out _))
			{
				Interlocked.Decrement(ref _count);
				if (bucket.IsEmpty)
				{
					_index.TryRemove(entry.Group, out _);
				}
			}
		}
	}

	/// <inheritdoc />
	public IReadOnlyCollection<string> GetKeys(string group)
	{
		return _index.TryGetValue(group, out var bucket) ? bucket.Keys.ToArray() : [];
	}

	/// <inheritdoc />
	public void Remove(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return;
		}

		foreach (var bucket in _index.Values)
		{
			if (bucket.TryRemove(key, out _))
			{
				Interlocked.Decrement(ref _count);
			}
		}
	}

	/// <inheritdoc />
	public int Evict(IEnumerable<string> groups)
	{
		var cache = _serviceProvider.GetService(typeof(ICacheService)) as ICacheService;
		var removed = 0;
		foreach (var group in groups)
		{
			if (string.IsNullOrEmpty(group) || !_index.TryGetValue(group, out var bucket))
			{
				continue;
			}

			// 先失效条目，再移除索引。
			// 反过来的话，等待"索引被清空"的调用方会在条目仍然存活时就开始读取，
			// 命中本应失效的缓存；中途失败时索引也仍保留这些键，便于重试。
			foreach (var key in bucket.Keys)
			{
				if (cache != null)
				{
					cache.Remove<object>(key);
				}

				removed++;
			}

			_index.TryRemove(group, out var removedBucket);
			if (removedBucket != null)
			{
				Interlocked.Add(ref _count, -removedBucket.Count);
			}
		}

		return removed;
	}
}