namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 定义实体缓存的键值存储提供程序。
/// </summary>
/// <remarks>
/// 实现仅负责按 key 存取字节数据；key 构造、序列化、加解密与策略解析由框架完成。
/// </remarks>
public interface IEntityCacheProvider
{
	/// <summary>
	/// 同步获取指定键的缓存值。
	/// </summary>
	/// <param name="key">框架生成的完整缓存键。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>缓存的字节数据；未命中时返回 <c>null</c>。</returns>
	/// <remarks>默认实现等待异步方法；同步专用 provider 可重写以避免线程阻塞。</remarks>
	byte[]? Get(string key, CancellationToken cancellationToken = default)
	{
		return GetAsync(key, cancellationToken).GetAwaiter().GetResult();
	}

	/// <summary>
	/// 同步写入指定键的缓存值。
	/// </summary>
	/// <param name="key">框架生成的完整缓存键。</param>
	/// <param name="value">已序列化（并可能已转换）的缓存值。</param>
	/// <param name="options">缓存条目选项。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	void Set(string key, byte[] value, EntityCacheEntryOptions options, CancellationToken cancellationToken = default)
	{
		SetAsync(key, value, options, cancellationToken).GetAwaiter().GetResult();
	}

	/// <summary>
	/// 同步移除指定键的缓存值。
	/// </summary>
	/// <param name="key">框架生成的完整缓存键。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	void Remove(string key, CancellationToken cancellationToken = default)
	{
		RemoveAsync(key, cancellationToken).GetAwaiter().GetResult();
	}

	/// <summary>
	/// 异步获取指定键的缓存值。
	/// </summary>
	/// <param name="key">框架生成的完整缓存键。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>缓存的字节数据；未命中时返回 <c>null</c>。</returns>
	Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken = default);

	/// <summary>
	/// 异步写入指定键的缓存值。
	/// </summary>
	/// <param name="key">框架生成的完整缓存键。</param>
	/// <param name="value">已序列化（并可能已转换）的缓存值。</param>
	/// <param name="options">缓存条目选项。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	Task SetAsync(string key, byte[] value, EntityCacheEntryOptions options, CancellationToken cancellationToken = default);

	/// <summary>
	/// 异步移除指定键的缓存值。
	/// </summary>
	/// <param name="key">框架生成的完整缓存键。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	Task RemoveAsync(string key, CancellationToken cancellationToken = default);
}
