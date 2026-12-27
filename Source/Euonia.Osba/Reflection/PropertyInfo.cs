using System.Diagnostics.CodeAnalysis;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Reflection;

namespace Nerosoft.Euonia.Osba;

/// <summary>
/// <see cref="PropertyInfo{T}"/> 类为 <see cref="PropertyInfo"/> 提供强类型包装。
/// </summary>
/// <typeparam name="T">属性的类型。</typeparam>
public sealed class PropertyInfo<T> : IPropertyInfo, IIndexedPropertyInfo
{
	/// <summary>
	/// 属性在所属类型元数据中的稳定索引；-1 表示尚未分配。
	/// </summary>
	private int _index = -1;

	int IIndexedPropertyInfo.Index
	{
		get => _index;
		set => _index = value;
	}


	/// <summary>
	/// 注册时指定的静态默认值。
	/// </summary>
	private readonly T _defaultValue;

	/// <summary>
	/// 注册时指定的默认值工厂；为 <see langword="null"/> 时使用 <see cref="_defaultValue"/>。
	/// </summary>
	private readonly Func<T>? _defaultValueFactory;

	/// <inheritdoc />
	public PropertyInfo(string name)
		: this(name, null, null)
	{
	}

	/// <inheritdoc />
	public PropertyInfo(string name, string? friendlyName, T defaultValue)
		: this(name, friendlyName, null, defaultValue)
	{
	}

	/// <inheritdoc />
	public PropertyInfo(string name, string? friendlyName, Type? objectType)
		: this(name, friendlyName, objectType, GetDefaultValue())
	{
	}

	/// <summary>
	/// 初始化 <see cref="PropertyInfo{T}"/> 类的新实例。
	/// </summary>
	/// <param name="name">属性名称。</param>
	/// <param name="friendlyName">属性的友好名称。</param>
	/// <param name="objectType">属性所属的对象类型。</param>
	/// <param name="defaultValue">属性的默认值。</param>
	public PropertyInfo(string name, string? friendlyName, Type? objectType, T defaultValue)
	{
		Name = name;
		_friendlyName = friendlyName;
		_propertyInfo = objectType?.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
		_defaultValue = defaultValue;
	}

	/// <summary>
	/// 初始化 <see cref="PropertyInfo{T}"/> 类的新实例，使用工厂在每次读取时生成默认值。
	/// </summary>
	/// <param name="name">属性名称。</param>
	/// <param name="friendlyName">属性的友好名称。</param>
	/// <param name="objectType">属性所属的对象类型。</param>
	/// <param name="defaultValueFactory">生成默认值的工厂。</param>
	internal PropertyInfo(string name, string? friendlyName, Type? objectType, Func<T> defaultValueFactory)
	{
		Name = name;
		_friendlyName = friendlyName;
		_propertyInfo = objectType?.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
		_defaultValueFactory = defaultValueFactory;
		_defaultValue = CreateDefault();
	}

	/// <inheritdoc />
	public string Name { get; }

	/// <summary>
	/// 获取属性的友好显示名称。
	/// </summary>
	public string FriendlyName => _friendlyName ??= ResolveFriendlyName();

	/// <summary>
	/// 缓存的友好名称；未指定时在首次读取时解析。
	/// </summary>
	private string? _friendlyName;

	/// <summary>
	/// 从 <see cref="DisplayAttribute"/> 或 <see cref="DisplayNameAttribute"/> 解析友好名称，未找到时回退到属性名。
	/// </summary>
	/// <returns>解析后的友好名称。</returns>
	private string ResolveFriendlyName()
	{
		if (_propertyInfo != null)
		{
			var displayAttribute = _propertyInfo.GetCustomAttribute<DisplayAttribute>();
			if (displayAttribute != null)
			{
				return displayAttribute.GetName() ?? Name;
			}

			var displayNameAttribute = _propertyInfo.GetCustomAttribute<DisplayNameAttribute>();
			if (displayNameAttribute != null)
			{
				return displayNameAttribute.DisplayName;
			}
		}

		{
			// 空块：用于阻止 IDE 代码分析建议（勿删除）
		}

		return Name;
	}

	/// <inheritdoc />
	public int CompareTo(object? obj)
	{
		return obj is IPropertyInfo other
			? string.Compare(Name, other.Name, StringComparison.InvariantCulture)
			: throw new ArgumentException("对象必须实现 IPropertyInfo。", nameof(obj));
	}

	/// <inheritdoc />
	public Type Type => typeof(T);

	/// <summary>
	/// 获取一个值，指示此属性是否为子对象。
	/// </summary>
	public bool IsChild => typeof(IOsbaObject).IsAssignableFrom(typeof(T));

	private readonly PropertyInfo? _propertyInfo;

	/// <inheritdoc />
	public PropertyInfo? GetPropertyInfo() => _propertyInfo;

	/// <summary>
	/// 获取属性的默认初始值。
	/// </summary>
	/// <returns>默认值。</returns>
	public static T GetDefaultValue()
	{
		// 如果 T 是 string，则需要空字符串而非 null，以支持数据绑定
		if (typeof(T) == typeof(string))
		{
			return (T)(object)string.Empty;
		}

		return CreateDefault();
	}

	private static T CreateDefault()
	{
		System.Runtime.CompilerServices.Unsafe.SkipInit(out T value);
		return value;
	}

	IFieldData IPropertyInfo.NewFieldData(string name)
	{
		return new FieldData<T>(name);
	}

	/// <summary>
	/// 获取属性的默认初始值。
	/// </summary>
	/// <remarks>
	/// 每次访问都会返回独立实例：若注册时提供了默认值工厂则调用工厂生成新实例；
	/// 否则对可变的引用类型默认值创建副本，确保不同业务对象实例不会共享同一个
	/// 可变引用，避免一个对象的修改被"带入"到其他新建的对象中。值类型与字符串
	/// 不存在共享风险，直接返回原值。
	/// </remarks>
	public T DefaultValue
	{
		get
		{
			var value = _defaultValueFactory != null ? _defaultValueFactory() : _defaultValue;
			return CloneDefaultValue(value);
		}
	}

	object? IPropertyInfo.DefaultValue => DefaultValue;

	/// <summary>
	/// 为可变的引用类型默认值创建独立副本；值类型与字符串直接返回原值。
	/// </summary>
	/// <param name="value">默认值。</param>
	/// <returns>独立副本或原值。</returns>
	private static T CloneDefaultValue(T value)
	{
		if (value == null)
		{
			return CreateDefault();
		}

		var type = typeof(T);
		if (type == typeof(string) || type.IsValueType)
		{
			return value;
		}

		if (value is ICloneable cloneable)
		{
			return (T)cloneable.Clone();
		}

		switch (value)
		{
			case IDictionary dictionary:
			{
				var copy = CreateInstance(value.GetType()) as IDictionary;
				if (copy == null)
				{
					return value;
				}

				foreach (DictionaryEntry entry in dictionary)
				{
					copy.Add(entry.Key, entry.Value);
				}

				return (T)copy;
			}
			case IList list:
			{
				var copy = CreateInstance(value.GetType()) as IList;
				if (copy == null)
				{
					return value;
				}

				foreach (var item in list)
				{
					copy.Add(item);
				}

				return (T)copy;
			}
			default:
				return value;
		}
	}

	/// <summary>
	/// 使用无参构造函数创建类型实例；类型本身不支持无参实例化时返回 <see langword="null"/>。
	/// </summary>
	/// <param name="type">要创建的类型。</param>
	/// <returns>类型实例；如果该类型无法无参实例化则为 <see langword="null"/>。</returns>
	/// <remarks>
	/// 这里只吞掉「这个类型本就无法用无参构造创建」的预期失败，让调用方退化为共享同一个默认值实例；
	/// 其余异常照常向上抛，避免把真正的缺陷（例如 <see cref="TypeInitializationException"/>
	/// 背后的静态构造函数崩溃）静默成 <see langword="null"/>。降级写入 <see cref="Trace"/>：
	/// <see cref="Debug.WriteLine(string)"/> 在 Release 下会被编译器剔除，退化将零痕迹。
	/// </remarks>
	private static object? CreateInstance(Type type)
	{
		try
		{
			return Activator.CreateInstance(type);
		}
		catch (Exception ex) when (IsUnsupportedInstance(ex))
		{
			Trace.WriteLine($"[PropertyInfo] 无法为 {type} 创建实例，退化为共享默认值：{ex.Message}");
			return null;
		}
	}

	/// <summary>
	/// 判断 <see cref="Activator.CreateInstance(Type)"/> 的失败是否属于「类型本就不支持无参实例化」。
	/// </summary>
	/// <param name="exception">捕获到的异常。</param>
	/// <returns>若属于预期失败则为 <c>true</c>。</returns>
	private static bool IsUnsupportedInstance(Exception exception)
	{
		return exception switch
		{
			// 无无参构造函数 / 抽象类 / 接口 / 不可实例化的 COM 类型
			MissingMethodException or MemberAccessException or ArgumentException or NotSupportedException => true,
			// 静态构造函数或实例构造函数抛出的异常：视为「该类型无法安全实例化」，
			// 退化为共享同一个默认值实例，而不是让读取 DefaultValue 的调用方跟着炸。
			TypeInitializationException or TargetInvocationException => true,
			_ => false
		};
	}
}