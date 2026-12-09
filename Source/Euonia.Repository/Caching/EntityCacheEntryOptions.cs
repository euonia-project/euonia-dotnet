namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 表示实体缓存条目的存储选项。
/// </summary>
public sealed class EntityCacheEntryOptions
{
	/// <summary>
	/// 获取或设置绝对过期时间（相对当前时间）。
	/// </summary>
	public TimeSpan? AbsoluteExpirationRelativeToNow { get; set; }

	/// <summary>
	/// 获取或设置滑动过期时间。
	/// </summary>
	public TimeSpan? SlidingExpiration { get; set; }

	/// <summary>
	/// 获取或设置缓存分组名称。
	/// </summary>
	public string? Group { get; set; }

	/// <summary>
	/// 获取或设置淘汰策略名称。
	/// </summary>
	/// <remarks>
	/// 由提供程序按自身能力解释；不支持的策略可忽略。
	/// </remarks>
	public string? EvictionPolicy { get; set; }

	/// <summary>
	/// 获取扩展属性。
	/// </summary>
	public IDictionary<string, object> Properties { get; } = new Dictionary<string, object>(StringComparer.Ordinal);
}
