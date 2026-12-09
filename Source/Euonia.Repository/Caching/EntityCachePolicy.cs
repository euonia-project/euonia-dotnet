namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 表示实体缓存的最终策略。
/// </summary>
public sealed class EntityCachePolicy
{
	/// <summary>
	/// 获取或设置一个值，指示是否启用缓存。
	/// </summary>
	/// <remarks>默认 <c>true</c>：通过 <c>EntityPolicies</c> 只覆盖过期时间等策略时不会意外关闭缓存。</remarks>
	public bool Enabled { get; set; } = true;

	/// <summary>
	/// 获取或设置缓存键前缀。
	/// </summary>
	public string KeyPrefix { get; set; } = "euonia:entity:";

	/// <summary>
	/// 获取或设置缓存分组。
	/// </summary>
	public string? Group { get; set; }

	/// <summary>
	/// 获取或设置绝对过期时间（相对当前时间）。
	/// </summary>
	public TimeSpan? AbsoluteExpirationRelativeToNow { get; set; }

	/// <summary>
	/// 获取或设置滑动过期时间。
	/// </summary>
	public TimeSpan? SlidingExpiration { get; set; }

	/// <summary>
	/// 获取或设置淘汰策略名称。
	/// </summary>
	public string? EvictionPolicy { get; set; }

	/// <summary>
	/// 获取扩展属性。
	/// </summary>
	public IDictionary<string, object> Properties { get; } = new Dictionary<string, object>(StringComparer.Ordinal);
}
