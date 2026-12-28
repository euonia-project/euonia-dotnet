using System.Collections.Concurrent;
using System.Reflection;
using Nerosoft.Euonia.Security;

namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 对象反射器。
/// </summary>
public class ObjectReflector
{
	private const BindingFlags BINDING_FLAGS = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;

	/// <summary>
	/// 工厂方法特性名称的前缀：约定方法名需在去除该前缀后展开，使 <c>Update</c> 与 <c>FactoryUpdate</c> 两种写法都成立。
	/// </summary>
	private const string FACTORY_PREFIX = "Factory";

	private static readonly string[] _collectionTypesName =
	[
		Check.EnsureNotNull(typeof(IList<>).FullName, () => new InvalidOperationException(Resources.IDS_ILIST_FULLNAME_MISSING)),
		Check.EnsureNotNull(typeof(ICollection<>).FullName, () => new InvalidOperationException(Resources.IDS_ICOLLECTION_FULLNAME_MISSING)),
		Check.EnsureNotNull(typeof(IEnumerable<>).FullName, () => new InvalidOperationException(Resources.IDS_IENUMERABLE_FULLNAME_MISSING))
	];

	private static readonly ConcurrentDictionary<Type, List<Tuple<PropertyInfo, Type, bool, object?>>> _propertyCache = new();
	private static readonly ConcurrentDictionary<string, MethodInfo> _factoryMethods = new();

	/// <summary>
	/// 无参工厂方法缓存：键为（目标类型，特性类型）。
	/// </summary>
	private static readonly ConcurrentDictionary<(Type Target, Type Attribute), MethodInfo> _noArgFactoryMethods = new();

	/// <summary>
	/// 单参工厂方法缓存：键为（目标类型，特性类型，实参运行时类型）。
	/// </summary>
	/// <remarks>
	/// 保存/创建/读取绝大多数只有一个实参（id、名称或取消令牌），用强类型键避免
	/// 每次调用拼字符串。
	/// </remarks>
	private static readonly ConcurrentDictionary<(Type Target, Type Attribute, Type Argument, bool IsNull), MethodInfo> _singleArgFactoryMethods = new();

	/// <summary>
	/// 获取指定类型上标记了 <see cref="InjectAttribute"/> 的属性及其解析出的服务类型。
	/// </summary>
	/// <param name="objectType">要扫描的对象类型。</param>
	/// <returns>每项依次包含属性信息、服务类型、是否多实例注入与服务键；结果按类型缓存。</returns>
	internal static List<Tuple<PropertyInfo, Type, bool, object?>> GetAutoInjectProperties(Type objectType)
	{
		return _propertyCache.GetOrAdd(objectType, type =>
		{
			var autoInjectProperties = new List<Tuple<PropertyInfo, Type, bool, object?>>();
			var propertiesOfType = type.GetRuntimeProperties().ToList();

			foreach (var property in propertiesOfType)
			{
				var attribute = property.GetCustomAttribute<InjectAttribute>();

				if (attribute == null)
				{
					continue;
				}

				var (propertyType, multiple) = FindServiceType(property.Name, property.PropertyType);

				autoInjectProperties.Add(Tuple.Create(property, propertyType, multiple, attribute.ServiceKey));
			}

			return autoInjectProperties;
		});
	}

	/// <summary>
	/// 查找目标类型上匹配指定条件与工厂方法特性的工厂方法。
	/// </summary>
	/// <typeparam name="TTarget">要查找工厂方法的目标类型。</typeparam>
	/// <typeparam name="TAttribute">用于筛选方法的工厂方法特性类型。</typeparam>
	/// <param name="criteria">匹配方法参数的条件值。</param>
	/// <returns>匹配的工厂方法；未找到时抛出 <see cref="MissingMethodException"/>。</returns>
	internal static MethodInfo FindFactoryMethod<TTarget, TAttribute>(object?[] criteria)
		where TAttribute : FactoryMethodAttribute
	{
		return FindFactoryMethod<TTarget>(typeof(TAttribute), criteria);
	}

	/// <summary>
	/// 查找目标类型上匹配指定条件与工厂方法特性的工厂方法，并按条件数量选择对应缓存。
	/// </summary>
	/// <typeparam name="TTarget">要查找工厂方法的目标类型。</typeparam>
	/// <param name="attributeType">用于筛选方法的工厂方法特性类型。</param>
	/// <param name="criteria">匹配方法参数的条件值。</param>
	/// <returns>匹配的工厂方法；未找到时抛出 <see cref="MissingMethodException"/>。</returns>
	internal static MethodInfo FindFactoryMethod<TTarget>(Type attributeType, object?[] criteria)
	{
		var targetType = typeof(TTarget);
		var length = criteria?.Length ?? 0;

		if (length == 0)
		{
			return _noArgFactoryMethods.GetOrAdd((targetType, attributeType),
				_ => FindMatchedMethod<TTarget>(attributeType, Array.Empty<object>()));
		}

		if (length == 1 && criteria is { } singleCriteria)
		{
			var argument = singleCriteria[0];
			var argumentType = argument?.GetType() ?? typeof(object);
			return _singleArgFactoryMethods.GetOrAdd((targetType, attributeType, argumentType, argument == null),
				_ => FindMatchedMethod<TTarget>(attributeType, singleCriteria));
		}

		var name = GetMethodName<TTarget>(attributeType, criteria ?? []);
		return _factoryMethods.GetOrAdd(name, () => FindMatchedMethod<TTarget>(attributeType, criteria ?? []));
	}

	private static MethodInfo FindMatchedMethod<TTarget>(Type attributeType, object?[] criteria)
	{
		var candidates = GetCandidateMethods(typeof(TTarget), attributeType);
		if (candidates == null || candidates.Count == 0)
		{
			throw new MissingMethodException(typeof(TTarget).FullName, GetConventionalMethodNames(attributeType).JoinAsString("/"));
		}

		var matches = new List<Tuple<MethodInfo, int>>();

		int parameterCount;
		if (criteria != null)
		{
			parameterCount = criteria.GetType() == typeof(object[]) ? criteria.GetLength(0) : 1;
		}
		else
		{
			parameterCount = 1;
		}

		if (parameterCount > 0)
		{
			foreach (var candidate in candidates)
			{
				var methodParameters = candidate.Item1.GetParameters();

				// 目标方法的参数数量可以多于传入条件，多出的参数必须带默认值（可选参数）
				var optionalCount = methodParameters.Length - parameterCount;
				if (optionalCount < 0 || (optionalCount > 0 && methodParameters.Skip(parameterCount).Any(t => !t.HasDefaultValue)))
				{
					continue;
				}

				// 可选参数匹配降低优先级，使长度精确匹配的重载优先
				var score = -Math.Max(optionalCount, 0);
				var index = 0;

				if (criteria != null && criteria.GetType() == typeof(object[]))
				{
					foreach (var c in criteria)
					{
						var currentScore = CalculateParameterMatchScore(methodParameters[index], c);
						if (currentScore == 0)
						{
							break;
						}

						score += currentScore;
						index++;
					}
				}
				else
				{
					var currentScore = CalculateParameterMatchScore(methodParameters[index], criteria);
					if (currentScore != 0)
					{
						score += currentScore;
						index++;
					}
				}

				if (index == parameterCount)
				{
					matches.Add(Tuple.Create(candidate.Item1, score + candidate.Item2));
				}
			}
		}
		else
		{
			foreach (var (method, score) in candidates)
			{
				var methodParameters = method.GetParameters();
				if (methodParameters.Length == 0 || methodParameters.All(t => t.HasDefaultValue))
				{
					// 无参数方法优先于全为可选参数的方法
					matches.Add(Tuple.Create(method, score - methodParameters.Length));
				}
			}
		}

		if (matches.Count == 0)
		{
			// 查找 params 数组
			foreach (var (method, score) in candidates)
			{
				var lastParam = method.GetParameters().LastOrDefault();
				if (lastParam != null && lastParam.ParameterType == typeof(object[]) &&
				    lastParam.GetCustomAttributes<ParamArrayAttribute>().Any())
				{
					matches.Add(Tuple.Create(method, 1 + score));
				}
			}
		}

		if (matches.Count == 0)
		{
			var methodNames = GetConventionalMethodNames(attributeType).JoinAsString("/");
			var paramsNames = GetParameterTypeNames(criteria ?? []);
			throw new MissingMethodException(typeof(TTarget).FullName, $"{methodNames}({paramsNames})");
		}

		var matchedMethod = matches[0];
		if (matches.Count > 1)
		{
			var maxScore = int.MinValue;
			var maxCount = 0;
			foreach (var item in matches)
			{
				if (item.Item2 > maxScore)
				{
					maxScore = item.Item2;
					maxCount = 1;
					matchedMethod = item;
				}
				else if (item.Item2 == maxScore)
				{
					maxCount++;
				}
			}

			if (maxCount > 1)
			{
				throw new AmbiguousMatchException(Resources.IDS_MULTIPLE_METHOD_MATCHED);
			}
		}

		return matchedMethod.Item1;
	}

	/// <summary>
	/// 查找匹配的方法。
	/// </summary>
	/// <param name="attributeType">方法应具有的特性类型。</param>
	/// <param name="parameterTypes">方法的参数类型列表。</param>
	/// <typeparam name="TTarget">目标类型。</typeparam>
	/// <returns>匹配的 <see cref="MethodInfo"/>。</returns>
	/// <exception cref="MissingMethodException">当未找到匹配的方法时抛出。</exception>
	/// <exception cref="AmbiguousMatchException">当找到多个匹配的方法时抛出。</exception>
	public static MethodInfo FindMatchedMethod<TTarget>(Type attributeType, IReadOnlyList<Type> parameterTypes)
	{
		var methods = typeof(TTarget).GetRuntimeMethods()
		                             .Where(t => t.GetCustomAttribute(attributeType) != null)
		                             .ToList();
		if (methods is not { Count: > 0 })
		{
			throw new MissingMethodException(string.Format(Resources.IDS_MISSING_METHOD_WITH_ATTRIBUTE, attributeType.Name, typeof(TTarget).FullName));
		}

		var matches = new List<MethodInfo>();

		foreach (var method in methods)
		{
			var parameters = method.GetParameters();

			if (parameters.Length == 0 && parameterTypes.Count == 0)
			{
				matches.Add(method);
				continue;
			}

			if (parameters.Length != parameterTypes.Count)
			{
				continue;
			}

			var isAllParameterMatched = Enumerable.Range(0, parameters.Length).Select(index => parameters[index].ParameterType == parameterTypes[index]).All(t => t);
			if (isAllParameterMatched)
			{
				matches.Add(method);
			}
		}

		return matches.Count switch
		{
			0 => throw new MissingMethodException(Resources.IDS_MISSING_METHOD_MATCHED_ARGUMENTS),
			1 => matches[0],
			_ => throw new AmbiguousMatchException(Resources.IDS_MULTIPLE_METHODS_MATCHED)
		};
	}

	private static List<Tuple<MethodInfo, int>> GetCandidateMethods(Type targetType, Type attributeType, int level = 0)
	{
		var validNames = GetConventionalMethodNames(attributeType);

		var methods = targetType.GetMethods(BINDING_FLAGS)
		                        .Where(t => t.GetCustomAttribute(attributeType) != null || validNames.Contains(t.Name));

		var result = methods.Select(method => Tuple.Create(method, level)).ToList();

		if (result.Count == 0 && targetType.BaseType != null && targetType.BaseType != typeof(object) && !targetType.BaseType.IsInterface)
		{
			level--;
			result.AddRange(GetCandidateMethods(targetType.BaseType, attributeType, level));
		}

		return result;
	}

	/// <summary>
	/// 为属性类型查找注入的服务类型。
	/// </summary>
	/// <param name="name">属性名称。</param>
	/// <param name="type">属性类型。</param>
	/// <returns>包含服务类型和是否为多实现的元组。</returns>
	/// <exception cref="NotSupportedException">当属性类型不受支持时抛出。</exception>
	/// <exception cref="InvalidOperationException">当属性类型无效时抛出。</exception>
	private static Tuple<Type, bool> FindServiceType(string name, Type type)
	{
		// multiple 是下钻收集状态（遇到集合即置位），不是入参：调用方只关心最终结果。
		var multiple = false;

		while (true)
		{
			if (type.IsPrimitive)
			{
				throw new NotSupportedException(Resources.IDS_INJECT_PRIMITIVE_PROPERTY);
			}

			if (!type.IsClass && !type.IsInterface)
			{
				throw new NotSupportedException(string.Format(Resources.IDS_INJECT_PROPERTY_TYPE_NOT_SUPPORTED, name, type.FullName));
			}

			if (type == typeof(object))
			{
				throw new NotSupportedException(string.Format(Resources.IDS_INJECT_PROPERTY_TYPE_NOT_SUPPORTED, name, type.FullName));
			}

			var @interface = type.GetInterface(nameof(IEnumerable));
			if (@interface == null)
			{
				return Tuple.Create(type, multiple);
			}

			// 只解一层集合：进入第二层（T[][]、IEnumerable<List<T>> 等）说明属性本身是嵌套集合，
			// 必须在此终止，否则会退化成元素类型 + 多实现的错误组合，晚爆于 PropertyInfo.SetValue。
			if (multiple)
			{
				throw new NotSupportedException(string.Format(Resources.IDS_INJECT_ENUMERABLE_AS_SINGLE, name, type.FullName));
			}

			if (type.IsArray)
			{
				var interfaces = type.FindInterfaces(HandlerInterfaceFilter, null);
				if (interfaces == null || interfaces.Length == 0)
				{
					throw new InvalidOperationException(string.Format(Resources.IDS_INJECT_ARRAY_WITHOUT_COLLECTION_INTERFACE, name, type.FullName));
				}

				type = interfaces[0].GenericTypeArguments[0];
				multiple = true;
				continue;
			}

			if (type.IsGenericType)
			{
				// _collectionTypesName 列出的三种集合接口都按同一方式解出元素类型，
				// 否则常量宣称支持的 IList<> / ICollection<> 会在下一行抛出 NotSupportedException。
				var propertyTypeFullname = $"{type.Namespace}.{type.Name}";
				if (_collectionTypesName.Contains(propertyTypeFullname))
				{
					if (type.GenericTypeArguments.Length != 1)
					{
						throw new InvalidOperationException(string.Format(Resources.IDS_INJECT_GENERIC_ARGUMENT_COUNT, name, type.FullName, type.GenericTypeArguments.Length));
					}

					var genericArgumentType = type.GenericTypeArguments[0];

					type = genericArgumentType;
					multiple = true;
					continue;
				}
			}


			throw new NotSupportedException(string.Format(Resources.IDS_INJECT_PROPERTY_TYPE_NOT_SUPPORTED, name, type.FullName));
		}
	}

	private static bool HandlerInterfaceFilter(Type type, object? criteria)
	{
		var typeName = $"{type.Namespace}.{type.Name}";
		return _collectionTypesName.Contains(typeName);
	}

	private static string GetMethodName<TTarget>(Type attributeType, object?[] criteria)
	{
		var name = $"{typeof(TTarget).FullName}.{attributeType.Name.Replace(nameof(Attribute), string.Empty)}({GetParameterTypeNames(criteria)})";
		return name;
	}

	/// <summary>
	/// 获取条件数组的参数类型名称列表。
	/// </summary>
	/// <param name="criteria">条件数组。</param>
	/// <returns>以逗号连接的类型名称字符串。</returns>
	private static string GetParameterTypeNames(object?[] criteria)
	{
		if (criteria == null)
		{
			return string.Empty;
		}

		var parameterTypeNames = new List<string>();
		if (criteria != null && criteria.GetType() == typeof(object[]))
		{
			parameterTypeNames.AddRange(criteria.Select(item => item == null ? "null" : GetTypeName(item.GetType())));
		}
		else
		{
			// 协变场景（如传入 string[]）只登记数组类型本身，而不是逐个展开元素类型。
			parameterTypeNames.Add(criteria is null ? "null" : GetTypeName(criteria.GetType()));
		}

		return parameterTypeNames.Join(", ");
	}

	private static string GetTypeName(Type type)
	{
		if (type.IsArray)
		{
			return $"{GetTypeName(type.GetElementType()!)}[]";
		}

		if (!type.IsGenericType)
		{
			return type.FullName ?? type.Name;
		}

		var result = new StringBuilder();
		var genericArguments = type.GetGenericArguments();
		result.Append(type.GetGenericTypeDefinition().FullName);
		result.Append('<');

		for (var index = 0; index < genericArguments.Length; index++)
		{
			if (index > 0)
			{
				result.Append(',');
			}

			result.Append(GetTypeName(genericArguments[index]));
		}

		result.Append('>');

		return result.ToString();
	}

	/// <summary>
	/// 计算参数匹配分数。
	/// </summary>
	private static int CalculateParameterMatchScore(ParameterInfo parameter, object? criteria)
	{
		if (criteria == null)
		{
			if (parameter.ParameterType.IsPrimitive)
			{
				return 0;
			}

			if (parameter.ParameterType == typeof(object))
			{
				return 2;
			}

			if (parameter.ParameterType == typeof(object[]))
			{
				return 2;
			}

			if (parameter.ParameterType.IsClass)
			{
				return 1;
			}

			if (parameter.ParameterType.IsArray)
			{
				return 1;
			}

			if (parameter.ParameterType.IsInterface)
			{
				return 1;
			}

			if (Nullable.GetUnderlyingType(parameter.ParameterType) != null)
			{
				return 2;
			}
		}
		else
		{
			if (criteria.GetType() == parameter.ParameterType)
			{
				return 3;
			}

			if (parameter.ParameterType == typeof(object))
			{
				return 1;
			}

			if (parameter.ParameterType.IsInstanceOfType(criteria))
			{
				return 2;
			}
		}

		return 0;
	}

	/// <summary>
	/// 获取约定的方法名称。
	/// </summary>
	/// <param name="attributeType">特性类型。</param>
	/// <returns>约定的方法名称数组。</returns>
	/// <remarks>
	/// 推导逻辑归 <see cref="OperationConventions.Names"/> 独有：它是<b>工厂查找</b>与<b>权限入口规则</b>
	/// 共用的那一份，分叉会让「工厂会调用的方法」与「权限扫描会看的方法」静默错开。
	/// 对 <see cref="FactoryUpdateAttribute"/> 返回
	/// <c>Update</c>、<c>UpdateAsync</c>、<c>FactoryUpdate</c>、<c>FactoryUpdateAsync</c>。
	/// </remarks>
	internal static string[] GetConventionalMethodNames(Type attributeType)
	{
		// 缓存由 OperationConventions 自己按（特性类型，前缀）维护，这里不重复缓存
		return OperationConventions.Names(attributeType, FACTORY_PREFIX);
	}

	/// <summary>
	/// 枚举类型上「属于指定工厂操作」的方法：与 <c>FindMatchedMethod</c> 共用同一套候选口径
	/// （<see cref="BindingFlags.DeclaredOnly"/> 逐层查找，当前层没有候选才上溯基类）。
	/// </summary>
	/// <param name="targetType">业务对象类型。</param>
	/// <param name="attributeType">工厂方法特性类型（如 <c>FactoryUpdateAttribute</c>）。</param>
	/// <returns>候选方法；没有则返回空列表。</returns>
	/// <remarks>
	/// 权限扫描必须用本方法而不是自己走一遍反射：「工厂会调用哪些方法」与「权限声明从哪些方法上收集」
	/// 只要分叉，就会出现声明了权限却从不生效（或反之）的静默缺口。
	/// </remarks>
	internal static IReadOnlyList<MethodInfo> GetFactoryMethods(Type targetType, Type attributeType)
	{
		return [.. GetCandidateMethods(targetType, attributeType).Select(candidate => candidate.Item1).Distinct()];
	}
}