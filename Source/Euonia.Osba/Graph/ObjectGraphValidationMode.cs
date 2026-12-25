namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 保存一个可编辑对象时使用的对象图校验策略。
/// </summary>
public enum ObjectGraphValidationMode
{
	/// <summary>
	/// 只校验当前对象，保持 Osba 原有的保存语义。
	/// </summary>
	SelfOnly,

	/// <summary>
	/// 校验当前对象，并校验图中存在未提交变更或编辑状态不是 <see cref="ObjectEditState.None"/> 的后代节点；
	/// 没有变更追踪的后代节点始终校验。
	/// </summary>
	ChangedGraph,

	/// <summary>
	/// 校验当前对象以及从它可达的全部后代节点。
	/// </summary>
	ReachableGraph,
}
