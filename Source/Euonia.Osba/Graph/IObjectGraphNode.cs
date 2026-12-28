namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 表示可以向对象图校验器提供直接子节点的节点。
/// </summary>
/// <remarks>
/// <para>
/// 本接口只表达<b>向下</b>的校验/图遍历关系。现有 <see cref="IChildGraphNode"/> 负责向上传播变更与
/// 规则绕过状态，两者职责不同：前者列出“我拥有哪些子节点”，后者回答“我的父对象是谁”。
/// </para>
/// <para>
/// 实现必须返回当前子节点的<strong>快照</strong>，并按稳定顺序排列，使同一对象图上的校验错误顺序可复现。
/// 返回值中的每个子节点都应带有非空的 <see cref="ObjectGraphChild.PathSegment"/>，用于拼出完整错误路径。
/// 只有 <see cref="ObjectBase"/> 节点自身参与规则校验；非 <see cref="ObjectBase"/> 的实现仅作为透明容器
/// 提供子节点（例如集合/字典），其自身不会被当作业务对象校验。
/// </para>
/// </remarks>
public interface IObjectGraphNode
{
	/// <summary>
	/// 获取直接子节点的快照。
	/// </summary>
	/// <returns>按稳定遍历顺序排列的直接子节点。</returns>
	IReadOnlyList<ObjectGraphChild> GetGraphChildren();
}
