namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 描述对象图中的一条向下边及其路径片段。
/// </summary>
/// <param name="Value">直接子节点；实现应返回非空节点。</param>
/// <param name="PathSegment">追加到父路径之后的片段，例如属性名、<c>[0]</c> 或 <c>[key]</c>。</param>
/// <param name="Property">直接属性边对应的父对象属性；集合元素等非属性边为 <see langword="null"/>。</param>
public readonly record struct ObjectGraphChild(object Value, string PathSegment, IPropertyInfo? Property = null);
