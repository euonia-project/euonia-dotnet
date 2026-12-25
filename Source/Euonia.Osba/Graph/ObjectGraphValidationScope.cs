namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 指定图校验遍历时选择待校验节点的范围。
/// </summary>
public enum ObjectGraphValidationScope
{
	/// <summary>
	/// 校验根节点（启用时）以及图中所有可达的可校验节点。
	/// </summary>
	Reachable,

	/// <summary>
	/// 除根节点外，只校验存在未提交变更或编辑状态不是 <see cref="ObjectEditState.None"/> 的节点。
	/// 没有变更追踪能力的节点（例如 <see cref="ServiceObject{T}"/> 或直接继承 <see cref="ObjectBase"/> 的节点）
	/// 不能判定为干净，因此始终校验。干净节点仍会被借道遍历，以便发现其更深层的脏子节点。
	/// </summary>
	ChangedOnly,
}
