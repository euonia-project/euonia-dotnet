namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 标记一个业务属性是<b>外部聚合引用</b>，不纳入默认的向下对象图遍历、图保存校验、父链接与级联提交。
/// </summary>
/// <remarks>
/// <para>
/// 默认情况下，对象中实现了 <see cref="IObjectGraphNode"/> 的已注册属性都会被视为图子节点。
/// 如果属性指向另一个聚合根（例如 <c>Order.Customer</c>），应由那个聚合自己的保存流程校验/提交；
/// 给它加上本特性即可从 <see cref="ObjectBase.GetGraphChildren"/> 的默认结果中排除，
/// 同时不建立父子通知链接，也不随当前对象级联 <c>AcceptChanges</c> / <c>RejectChanges</c>。
/// </para>
/// <para>
/// 该特性只影响默认遍历；自定义 <see cref="ObjectBase.GetGraphChildren"/> 仍可主动返回被排除的节点。
/// 与 DataAnnotations 一致，<c>IPropertyInfo.Name</c> 必须与带特性的 CLR 属性名一致，
/// 元数据才能解析到对应的 CLR 成员；使用自定义注册名的属性请通过重写 <see cref="ObjectBase.GetGraphChildren"/> 排除。
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Property, Inherited = true, AllowMultiple = false)]
public sealed class ObjectGraphReferenceAttribute : Attribute
{
}
