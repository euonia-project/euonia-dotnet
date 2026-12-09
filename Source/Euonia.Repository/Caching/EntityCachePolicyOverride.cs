namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 表示针对单个实体类型的缓存策略覆盖值；未设置的属性不会覆盖全局/解析后的策略。
/// </summary>
public sealed class EntityCachePolicyOverride
{
	/// <summary>
	/// 获取或设置是否启用缓存；<c>null</c> 表示不覆盖。
	/// </summary>
	public bool? Enabled { get; set; }

	/// <summary>
	/// 获取或设置缓存键前缀；<c>null</c>/空白表示不覆盖。
	/// </summary>
	public string? KeyPrefix { get; set; }

	/// <summary>
	/// 获取或设置缓存分组；<c>null</c>/空白表示不覆盖。
	/// </summary>
	public string? Group { get; set; }

	/// <summary>
	/// 获取或设置绝对过期时间（相对当前时间）；<c>null</c> 表示不覆盖。
	/// </summary>
	public TimeSpan? AbsoluteExpirationRelativeToNow { get; set; }

	/// <summary>
	/// 获取或设置滑动过期时间；<c>null</c> 表示不覆盖。
	/// </summary>
	public TimeSpan? SlidingExpiration { get; set; }

	/// <summary>
	/// 获取或设置淘汰策略名称；<c>null</c>/空白表示不覆盖。
	/// </summary>
	public string? EvictionPolicy { get; set; }

	/// <summary>
	/// 获取扩展属性；仅在非空时覆盖同名属性。
	/// </summary>
	public IDictionary<string, object> Properties { get; } = new Dictionary<string, object>(StringComparer.Ordinal);
}
