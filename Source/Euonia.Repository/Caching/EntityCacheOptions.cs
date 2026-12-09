namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 表示实体缓存的全局选项。
/// </summary>
public sealed class EntityCacheOptions
{
	/// <summary>
	/// 获取或设置一个值，指示是否启用实体缓存。
	/// </summary>
	/// <remarks>
	/// 默认 <c>false</c>。需显式启用，且必须注册 <see cref="IEntityCacheProvider"/> 后实体缓存才会生效。
	/// </remarks>
	public bool Enabled { get; set; }

	/// <summary>
	/// 获取或设置默认缓存键前缀。
	/// </summary>
	public string KeyPrefix { get; set; } = "euonia:entity:";

	/// <summary>
	/// 获取或设置键分隔符。
	/// </summary>
	public string KeySeparator { get; set; } = ":";

	/// <summary>
	/// 获取或设置默认绝对过期时间。
	/// </summary>
	/// <remarks>默认 30 分钟，避免无 TTL 的实体缓存长期占用内存；可按实体策略覆盖。</remarks>
	public TimeSpan? AbsoluteExpirationRelativeToNow { get; set; } = TimeSpan.FromMinutes(30);

	/// <summary>
	/// 获取或设置默认滑动过期时间。
	/// </summary>
	public TimeSpan? SlidingExpiration { get; set; }

	/// <summary>
	/// 获取或设置默认淘汰策略名称。
	/// </summary>
	public string? EvictionPolicy { get; set; }

	/// <summary>
	/// 获取或设置一个值，指示实现了 <see cref="IEntityCache"/> 的实体是否默认启用缓存。
	/// </summary>
	public bool EnableForEntityCacheInterface { get; set; } = true;

	/// <summary>
	/// 获取或设置一个值，指示标注了 <see cref="EntityCacheAttribute"/> 且 <c>Enabled=true</c> 的实体是否启用缓存。
	/// </summary>
	public bool EnableForAttribute { get; set; } = true;

	/// <summary>
	/// 获取按实体类型配置的策略覆盖值。
	/// </summary>
	/// <remarks>只覆盖显式设置的属性，未设置的属性沿用全局/标记解析结果。</remarks>
	public IDictionary<Type, EntityCachePolicyOverride> EntityPolicies { get; } = new System.Collections.Concurrent.ConcurrentDictionary<Type, EntityCachePolicyOverride>();

	/// <summary>
	/// 获取或设置自定义实体筛选器。
	/// </summary>
	/// <remarks>返回 <c>true</c> 表示启用；返回 <c>false</c> 表示不启用；返回 <c>null</c> 表示按其他规则判定。</remarks>
	public Func<Type, bool?>? EntityFilter { get; set; }

	/// <summary>
	/// 获取或设置自定义键命名函数。
	/// </summary>
	/// <remarks>设置后优先使用该函数生成原始键（保护器仍会在之后应用）。</remarks>
	public Func<EntityCacheKeyContext, string>? KeyFactory { get; set; }

	/// <summary>
	/// 获取或设置分组解析函数。
	/// </summary>
	public Func<Type, string>? GroupResolver { get; set; }

	/// <summary>
	/// 获取或设置键保护器。
	/// </summary>
	public IEntityCacheKeyProtector? KeyProtector { get; set; }

	/// <summary>
	/// 获取或设置值转换器。
	/// </summary>
	public IEntityCacheValueTransformer? ValueTransformer { get; set; }

	/// <summary>
	/// 获取或设置查询结果缓存默认过期时间。
	/// </summary>
	/// <remarks>默认 5 分钟；单实体策略中更短的绝对过期时间会优先生效。</remarks>
	public TimeSpan? QueryCacheExpiration { get; set; } = TimeSpan.FromMinutes(5);

	/// <summary>
	/// 获取或设置单次查询允许缓存的最大行数；超过该值时只返回结果而不写入缓存。
	/// </summary>
	/// <remarks>默认 <c>1000</c>；小于等于 <c>0</c> 表示不限制。</remarks>
	public int QueryCacheMaxRows { get; set; } = 1000;

	/// <summary>
	/// 获取或设置查询缓存的会话作用域解析器（参数为当前数据上下文对象）。
	/// </summary>
	/// <remarks>
	/// 用于把租户/用户/会话标识并入命令缓存键，避免 RLS、SESSION_CONTEXT 等
	/// 会话相关查询结果跨作用域复用。未配置时仅依赖 SQL/参数与全局失效。
	/// </remarks>
	public Func<object, string?>? QueryCacheScope { get; set; }

	/// <summary>
	/// 获取或设置一个值，指示查询缓存是否必须配置 <see cref="QueryCacheScope"/> 才能生效。
	/// </summary>
	/// <remarks>多租户/RLS 场景建议开启，避免会话相关结果跨作用域复用。</remarks>
	public bool RequireQueryCacheScope { get; set; } = true;
}
