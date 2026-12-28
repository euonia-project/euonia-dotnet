using System.ComponentModel;

namespace Nerosoft.Euonia.Reflection;

/// <summary>
/// 提供类型转换和强制转换的辅助方法。
/// </summary>
public class TypeHelper
{
	/// <summary>
	/// 将值强制转换为所需的目标类型。
	/// </summary>
	/// <param name="desiredType">目标类型。</param>
	/// <param name="valueType">值的原始类型。</param>
	/// <param name="value">要转换的值。</param>
	/// <returns>转换后的对象。</returns>
	/// <remarks>
	/// 此方法处理多种转换场景，包括：直接赋值兼容、可空类型、枚举解析、基本类型转换以及通过 <see cref="TypeDescriptor"/> 进行的类型转换。
	/// </remarks>
	public static object? CoerceValue(Type desiredType, Type valueType, object? value)
	{
		if (desiredType.IsAssignableFrom(valueType))
		{
			// 类型匹配，直接返回值
			return value;
		}

		if (desiredType.IsGenericType)
		{
			if (desiredType.GetGenericTypeDefinition() == typeof(Nullable<>))
			{
				if (value == null)
				{
					return null;
				}

				if (valueType == typeof(string) && Convert.ToString(value) == string.Empty)
				{
					return null;
				}
			}
		}

		desiredType = desiredType.GetPropertyType();

		if (desiredType.IsEnum)
		{
			if (value is byte byteValue)
			{
				return Enum.Parse(desiredType, byteValue.ToString());
			}

			if (value is short shortValue)
			{
				return Enum.Parse(desiredType, shortValue.ToString());
			}

			if (value is int intValue)
			{
				return Enum.Parse(desiredType, intValue.ToString());
			}

			if (value is long longValue)
			{
				return Enum.Parse(desiredType, longValue.ToString());
			}
		}

		if (desiredType.IsEnum && (valueType == typeof(string) || Enum.GetUnderlyingType(desiredType) == valueType))
		{
			return Enum.Parse(desiredType, value?.ToString() ?? string.Empty);
		}

		if ((desiredType.IsPrimitive || desiredType == typeof(decimal)) && valueType == typeof(string) && string.IsNullOrEmpty(value as string))
		{
			value = 0;
		}

		try
		{
			if (desiredType == typeof(string) && value != null)
			{
				return value.ToString();
			}

			return Convert.ChangeType(value, desiredType);
		}
		catch
		{
			var converter = TypeDescriptor.GetConverter(desiredType);
			if (valueType != null)
			{
				var cnv1 = TypeDescriptor.GetConverter(valueType);
				if (converter.CanConvertFrom(valueType))
				{
					// 把 null 原样交给转换器：自定义转换器可能显式支持 null 映射。
					return converter.ConvertFrom(value!);
				}

				if (cnv1.CanConvertTo(desiredType))
				{
					return cnv1.ConvertTo(value, desiredType);
				}
			}

			throw;
		}
	}

	/// <summary>
	/// 将值强制转换为指定的目标类型 <typeparamref name="T"/>。
	/// </summary>
	/// <typeparam name="T">目标类型。</typeparam>
	/// <param name="valueType">值的原始类型。</param>
	/// <param name="value">要转换的值。</param>
	/// <returns>转换后的 <typeparamref name="T"/> 类型值。</returns>
	public static T CoerceValue<T>(Type valueType, object? value)
	{
		var coerced = CoerceValue(typeof(T), valueType, value);
		if (coerced is null)
		{
			if (default(T) is null)
			{
				return default!;
			}

			throw new InvalidCastException(string.Format(Resources.IDS_NULL_TO_TYPE_FAILED, typeof(T)));
		}

		return (T)coerced;
	}

	/// <summary>
	/// 将输入类型的值强制转换为输出类型。
	/// </summary>
	/// <typeparam name="TOutput">输出目标类型。</typeparam>
	/// <typeparam name="TInput">输入值类型。</typeparam>
	/// <param name="value">要转换的值。</param>
	/// <returns>转换后的 <typeparamref name="TOutput"/> 类型值。</returns>
	public static TOutput CoerceValue<TOutput, TInput>(TInput value)
	{
		var coerced = CoerceValue(typeof(TOutput), typeof(TInput), value);
		if (coerced is null)
		{
			if (default(TOutput) is null)
			{
				return default!;
			}

			throw new InvalidCastException(string.Format(Resources.IDS_NULL_TO_TYPE_FAILED, typeof(TOutput)));
		}

		return (TOutput)coerced;
	}
}