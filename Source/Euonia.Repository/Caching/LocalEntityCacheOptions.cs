namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 表示内置内存实体缓存提供程序选项。
/// </summary>
public sealed class LocalEntityCacheOptions
{
	/// <summary>
	/// 获取或设置最大缓存条目数。小于等于 0 表示不限制。
	/// </summary>
	public int MaxEntries { get; set; } = 10_000;

	/// <summary>
	/// 获取或设置淘汰策略。默认 <c>LRU</c>。
	/// </summary>
	public string EvictionPolicy { get; set; } = "LRU";

	/// <summary>
	/// 获取或设置达到容量上限时的淘汰比例（0-1 之间）。默认 0.1。
	/// </summary>
	public double CompactionRatio { get; set; } = 0.1d;

	/// <summary>
	/// 获取或设置一个值，指示是否启用 GZip 压缩（通过值转换器）。
	/// </summary>
	public bool EnableCompression { get; set; }
}
