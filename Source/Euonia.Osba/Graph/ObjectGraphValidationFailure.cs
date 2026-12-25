namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 对象图校验过程中的一条违规记录，携带节点路径与属性路径。
/// </summary>
/// <param name="ObjectPath">违规所属节点在对象图中的路径；根节点为 <c>$</c>，子节点示例为 <c>$.Members[2]</c>。</param>
/// <param name="PropertyName">违规绑定的属性名；对象级规则为 <see langword="null"/>。</param>
/// <param name="ObjectType">违规所属节点的运行时类型。</param>
/// <param name="Message">违规描述。</param>
/// <param name="Severity">违规严重级别。</param>
public sealed record ObjectGraphValidationFailure(
	string ObjectPath,
	string? PropertyName,
	Type ObjectType,
	string Message,
	RuleSeverity Severity)
{
	/// <summary>
	/// 获取可直接展示的完整路径。
	/// </summary>
	/// <remarks>
	/// 根对象级违规返回 <c>$</c>；根属性违规返回 <c>$.Role</c>；其余返回“对象路径.属性名”或对象路径本身。
	/// </remarks>
	public string Path
	{
		get
		{
			var objectPath = string.IsNullOrEmpty(ObjectPath) ? "$" : ObjectPath;
			return string.IsNullOrEmpty(PropertyName) ? objectPath : $"{objectPath}.{PropertyName}";
		}
	}
}
