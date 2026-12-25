namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 向图校验器暴露“当前节点是否有未提交字段变更”的内部能力。
/// </summary>
/// <remarks>
/// 变更追踪位于泛型 <c>BusinessObject&lt;T&gt;</c>，非泛型接口层拿不到它；
/// 该内部接口只供图校验判断 <see cref="ObjectGraphValidationScope.ChangedOnly"/> 的节点范围。
/// </remarks>
internal interface IObjectGraphChangeSource
{
	/// <summary>
	/// 获取当前节点是否存在未提交的字段变更。
	/// </summary>
	bool HasPendingGraphChanges { get; }
}
