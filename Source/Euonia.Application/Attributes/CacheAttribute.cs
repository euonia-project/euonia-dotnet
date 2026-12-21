namespace Nerosoft.Euonia.Application;

/// <summary>
/// 标记方法的结果需要缓存。
/// </summary>
/// <remarks>
/// 由 <see cref="CacheInterceptor"/> 处理：方法调用前先按缓存键查询，命中则直接返回缓存结果
/// （不再执行方法体），未命中则执行并把结果写回缓存。缓存实现通过容器中的 <see cref="Nerosoft.Euonia.Caching.ICacheService"/> 解析。
/// <para>仅对返回 <see cref="Task{TResult}"/>、<see cref="System.Threading.Tasks.ValueTask{TResult}"/> 或非 void 同步返回值的方法生效。</para>
/// </remarks>
[AttributeUsage(AttributeTargets.Method)]
public sealed class CacheAttribute : Attribute
{
	/// <summary>
	/// 获取或设置缓存键模板。
	/// </summary>
	/// <remarks>
	/// 支持占位符 {service}（服务类型全名）、{method}（方法名）与按序参数占位符（0、1...）。
	/// 未设置时使用默认格式 {service}.{method}:args。
	/// 无论是否自定义模板，默认都会加上调用方身份前缀，避免用户/租户间串读；
	/// 仅当结果确实对所有调用方相同时，才应设置 <see cref="Shared"/> = true。
	/// </remarks>
	public string? Key { get; set; }

	/// <summary>
	/// 获取或设置缓存键是否跨调用方共享（默认 false）。
	/// </summary>
	/// <remarks>
	/// 为 false 时键会加上租户与用户身份前缀；仅对与调用方无关的公共数据显式设为 true。
	/// </remarks>
	public bool Shared { get; set; }

	/// <summary>
	/// 获取或设置缓存过期秒数；不大于 0 表示不设置相对 TTL。
	/// </summary>
	public int TimeoutSeconds { get; set; }

	/// <summary>
	/// 获取或设置绝对过期秒数（自写入时刻起算）；不大于 0 表示不用绝对过期。
	/// </summary>
	/// <remarks>
	/// 大于 0 时以「写入时刻 + 该秒数」作为绝对到期时间写入缓存（优先于 <see cref="TimeoutSeconds"/>），
	/// 到期时间据 <see cref="IsUtc"/> 决定使用 UTC 或本地时间起算。
	/// </remarks>
	public double AbsoluteExpirationSeconds { get; set; }

	/// <summary>
	/// 获取或设置是否使用 UTC 时间起算绝对过期时间（默认 true）。
	/// </summary>
	public bool IsUtc { get; set; } = true;

	/// <summary>
	/// 获取或设置缓存组名称；写回时按组登记键，供 <see cref="CacheEvictAttribute"/> 按组失效。
	/// </summary>
	public string[]? Groups { get; set; }
}