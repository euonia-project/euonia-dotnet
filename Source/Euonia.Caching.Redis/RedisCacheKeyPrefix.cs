namespace Nerosoft.Euonia.Caching.Redis;

/// <summary>
/// 标识 Redis 缓存使用的键前缀，用于过滤数据库级 keyspace 事件。
/// </summary>
/// <remarks>
/// Redis keyspace 通知是整个逻辑库范围的；句柄需要知道自己的键前缀，
/// 才能忽略其他缓存实例写入的同名键事件。
/// </remarks>
public sealed class RedisCacheKeyPrefix
{
	/// <summary>
	/// 初始化 <see cref="RedisCacheKeyPrefix"/> 的新实例。
	/// </summary>
	/// <param name="prefix">缓存服务使用的原始键前缀。</param>
	public RedisCacheKeyPrefix(string prefix)
	{
		Prefix = prefix;
	}

	/// <summary>
	/// 获取原始键前缀。
	/// </summary>
	public string Prefix { get; }
}
