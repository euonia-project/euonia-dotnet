namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// 验证属性或字段的小数位数是否符合要求。
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public class DecimalPlacesAttribute : ValidationAttribute
{
	/// <summary>
	/// 获取允许的小数位数。
	/// </summary>
	public int DecimalPlaces { get; }

	/// <summary>
	/// 初始化 <see cref="DecimalPlacesAttribute"/> 类的新实例。
	/// </summary>
	/// <param name="decimalPlaces">允许的小数位数。</param>
	public DecimalPlacesAttribute(int decimalPlaces)
	{
		DecimalPlaces = decimalPlaces;
	}

	/// <summary>
	/// 验证值的小数位数是否符合要求。
	/// </summary>
	/// <param name="value">要验证的值。</param>
	/// <returns>如果值的小数位数符合要求返回 <see langword="true"/>，否则返回 <see langword="false"/>。</returns>
	public override bool IsValid(object? value)
	{
		if (value is decimal decimalValue)
		{
			var decimalPlaces = BitConverter.GetBytes(decimal.GetBits(decimalValue)[3])[2];
			if (decimalPlaces > DecimalPlaces)
			{
				return false;
			}
		}
		return true;
	}
}