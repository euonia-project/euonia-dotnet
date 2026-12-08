namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 指示被修饰的实体是否启用实体缓存，以及可选的缓存策略覆盖。
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class EntityCacheAttribute : Attribute
{
	/// <summary>
	/// 初始化 <see cref="EntityCacheAttribute"/> 的新实例。
	/// </summary>
	/// <param name="enabled">是否启用缓存，默认为 <c>true</c>。</param>
	public EntityCacheAttribute(bool enabled = true)
	{
		Enabled = enabled;
	}

	/// <summary>
	/// 获取一个值，指示是否启用实体缓存。
	/// </summary>
	public bool Enabled { get; }

	/// <summary>
	/// 获取或设置缓存分组名称。
	/// </summary>
	public string? Group { get; set; }

	/// <summary>
	/// 获取或设置绝对过期时间（秒）。小于等于 0 表示不由特性指定。
	/// </summary>
	public int AbsoluteExpirationSeconds { get; set; }

	/// <summary>
	/// 获取或设置滑动过期时间（秒）。小于等于 0 表示不由特性指定。
	/// </summary>
	public int SlidingExpirationSeconds { get; set; }
}
