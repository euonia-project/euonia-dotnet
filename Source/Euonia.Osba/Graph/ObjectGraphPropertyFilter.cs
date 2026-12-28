using System.Collections.Concurrent;

namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 缓存对象图上与属性元数据相关的标记，避免每次遍历重复反射。
/// </summary>
/// <remarks>
/// 引用标记按注册属性的 <see cref="IPropertyInfo.GetPropertyInfo"/> 解析到的 CLR 属性实例缓存；
/// 与 DataAnnotations 一样，注册名称必须与 CLR 属性名一致。若使用自定义注册名，注册元数据无法关联到
/// CLR 属性上的 <see cref="ObjectGraphReferenceAttribute"/>，此时请改为重写 <see cref="ObjectBase.GetGraphChildren"/>。
/// </remarks>
internal static class ObjectGraphPropertyFilter
{
	private static readonly ConcurrentDictionary<System.Reflection.PropertyInfo, bool> _referencePropertyCache = new();

	/// <summary>
	/// 判断指定已注册属性是否声明了 <see cref="ObjectGraphReferenceAttribute"/>。
	/// </summary>
	/// <param name="property">已注册属性元数据。</param>
	/// <returns>属于外部聚合引用则返回 <see langword="true"/>。</returns>
	internal static bool IsReference(IPropertyInfo property)
	{
		var reflection = property.GetPropertyInfo();
		if (reflection == null)
		{
			return false;
		}

		return _referencePropertyCache.GetOrAdd(
			reflection,
			static clrProperty => clrProperty.IsDefined(typeof(ObjectGraphReferenceAttribute), inherit: true));
	}
}
