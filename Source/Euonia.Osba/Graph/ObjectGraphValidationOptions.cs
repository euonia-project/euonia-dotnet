namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 控制显式对象图校验的范围与边界。
/// </summary>
public sealed class ObjectGraphValidationOptions
{
	/// <summary>
	/// 默认允许的最大业务对象层级深度（根业务对象为 0；集合/字典容器不增加深度）。
	/// </summary>
	public const int DefaultMaxDepth = 64;

	/// <summary>
	/// 默认选项：校验根节点及所有可达节点，最大深度 <see cref="DefaultMaxDepth"/>。
	/// </summary>
	public static ObjectGraphValidationOptions Default { get; } = new();

	/// <summary>
	/// 获取要校验的节点范围。默认校验所有可达节点。
	/// </summary>
	public ObjectGraphValidationScope Scope { get; init; } = ObjectGraphValidationScope.Reachable;

	/// <summary>
	/// 获取是否校验根节点本身。默认 <see langword="true"/>。
	/// </summary>
	public bool IncludeRoot { get; init; } = true;

	/// <summary>
	/// 获取允许的最大业务对象层级深度，根业务对象为 0。集合/字典等非 <see cref="ObjectBase"/> 容器节点不增加深度。
	/// 必须大于等于 0；超过时节点进入报告的 <see cref="ObjectGraphValidationReport.TruncatedPaths"/>，
	/// 而不是伪造业务规则 Error。
	/// </summary>
	public int MaxDepth { get; init; } = DefaultMaxDepth;

	/// <summary>
	/// 保存期图校验使用：对 <c>IsDeleted</c> 为 <see langword="true"/> 且
	/// <see cref="IEditableObject.CheckObjectRulesOnDelete"/> 为 <see langword="false"/> 的节点，
	/// 跳过其校验与其子树，保持删除默认不校验规则的语义。
	/// </summary>
	internal bool SkipDeletedNodesWithoutRules { get; init; }
}
