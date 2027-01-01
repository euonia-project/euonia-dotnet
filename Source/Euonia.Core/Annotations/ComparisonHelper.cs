using System.Globalization;
using System.Reflection;

namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// 为跨成员比较特性提供成员读取与值比较的共享逻辑。
/// </summary>
internal static class ComparisonHelper
{
	private const BindingFlags MemberFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.IgnoreCase;

	/// <summary>
	/// 读取指定实例上同名属性或字段的值。
	/// </summary>
	/// <param name="instance">要读取成员的对象实例。</param>
	/// <param name="memberName">属性或字段名称，查找时忽略大小写。</param>
	/// <returns>成员的值；成员本身值为 <see langword="null"/> 时返回 <see langword="null"/>。</returns>
	/// <exception cref="InvalidOperationException">在实例类型上找不到对应的属性或字段。</exception>
	public static object? GetMemberValue(object instance, string memberName)
	{
		var type = instance.GetType();

		var property = type.GetProperty(memberName, MemberFlags);
		if (property is not null && property.GetIndexParameters().Length == 0)
		{
			return property.GetValue(instance);
		}

		var field = type.GetField(memberName, MemberFlags);
		if (field is not null)
		{
			return field.GetValue(instance);
		}

		throw new InvalidOperationException(
			string.Format(CultureInfo.InvariantCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_COMPARISON_MEMBER_NOT_FOUND, memberName, type.Name));
	}

	/// <summary>
	/// 比较两个非空值，数值类型之间按数值大小比较，字符串按序数比较，其余类型要求相同或可转换。
	/// </summary>
	/// <param name="value">当前成员的值。</param>
	/// <param name="other">用于比较的另一个值。</param>
	/// <returns>小于 0 表示 <paramref name="value"/> 小于 <paramref name="other"/>，0 表示相等，大于 0 表示大于。</returns>
	/// <exception cref="InvalidOperationException">两个值的类型无法比较。</exception>
	public static int Compare(object value, object other)
	{
		if (IsNumeric(value) && IsNumeric(other))
		{
			var doubleSide = value is float or double || other is float or double;
			if (doubleSide)
			{
				return Convert.ToDouble(value, CultureInfo.InvariantCulture).CompareTo(Convert.ToDouble(other, CultureInfo.InvariantCulture));
			}

			var decimalSide = value is decimal || other is decimal;
			if (decimalSide)
			{
				return Convert.ToDecimal(value, CultureInfo.InvariantCulture).CompareTo(Convert.ToDecimal(other, CultureInfo.InvariantCulture));
			}

			return Convert.ToInt64(value, CultureInfo.InvariantCulture).CompareTo(Convert.ToInt64(other, CultureInfo.InvariantCulture));
		}

		if (value is string left && other is string right)
		{
			return string.CompareOrdinal(left, right);
		}

		var valueType = value.GetType();
		if (valueType == other.GetType() && value is IComparable sameTypeComparable)
		{
			return sameTypeComparable.CompareTo(other);
		}

		if (value is IComparable comparable && other is IConvertible)
		{
			try
			{
				var converted = Convert.ChangeType(other, valueType, CultureInfo.InvariantCulture);
				return comparable.CompareTo(converted);
			}
			catch (Exception exception) when (exception is InvalidCastException or FormatException or OverflowException)
			{
				// 回退到类型不兼容错误。
			}
		}

		throw new InvalidOperationException(
			string.Format(CultureInfo.InvariantCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_COMPARISON_INCOMPATIBLE, valueType.Name, other.GetType().Name));
	}

	/// <summary>
	/// 获取当前验证上下文对应的成员名称集合。
	/// </summary>
	/// <param name="validationContext">验证操作的上下文信息。</param>
	/// <returns>包含当前成员名的数组；成员名为空时返回空数组。</returns>
	public static string[] GetMemberNames(ValidationContext validationContext)
	{
		return validationContext.MemberName is { } memberName ? new[] { memberName } : Array.Empty<string>();
	}

	private static bool IsNumeric(object value)
	{
		return Type.GetTypeCode(value.GetType()) is TypeCode.SByte
			or TypeCode.Byte
			or TypeCode.Int16
			or TypeCode.UInt16
			or TypeCode.Int32
			or TypeCode.UInt32
			or TypeCode.Int64
			or TypeCode.UInt64
			or TypeCode.Single
			or TypeCode.Double
			or TypeCode.Decimal;
	}
}
