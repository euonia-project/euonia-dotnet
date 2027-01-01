using System.Globalization;

namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// 验证当前成员值严格大于同一对象上的指定属性或字段值。
/// 当前值为 <see langword="null"/> 或被比较成员值为 <see langword="null"/> 时验证通过。
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter, AllowMultiple = true)]
public class GreaterThanAttribute : ValidationAttribute
{
	/// <summary>
	/// 初始化 <see cref="GreaterThanAttribute"/> 类的新实例。
	/// </summary>
	/// <param name="target">用于比较的同一对象上的属性或字段名称。</param>
	/// <exception cref="ArgumentException"><paramref name="target"/> 为 null、空字符串或仅包含空白字符。</exception>
	public GreaterThanAttribute(string target)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(target);
		Target = target;
	}

	/// <summary>
	/// 获取用于比较的属性或字段名称。
	/// </summary>
	public string Target { get; }

	/// <summary>
	/// 验证当前值是否严格大于 <see cref="Target"/> 的值。
	/// </summary>
	/// <param name="value">要验证的当前成员值。</param>
	/// <param name="validationContext">验证操作的上下文信息。</param>
	/// <returns>验证通过时返回 <see cref="ValidationResult.Success"/>，否则返回失败结果。</returns>
	/// <exception cref="InvalidOperationException">找不到 <see cref="Target"/>，或两个值的类型无法比较。</exception>
	protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
	{
		if (value is null || validationContext.ObjectInstance is null)
		{
			return ValidationResult.Success;
		}

		var otherValue = ComparisonHelper.GetMemberValue(validationContext.ObjectInstance, Target);
		if (otherValue is null)
		{
			return ValidationResult.Success;
		}

		if (ComparisonHelper.Compare(value, otherValue) > 0)
		{
			return ValidationResult.Success;
		}

		var message = ErrorMessage is not null
			? FormatErrorMessage(validationContext.DisplayName)
			: string.Format(CultureInfo.CurrentCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_GREATER_THAN, validationContext.DisplayName, Target);
		return new ValidationResult(message, ComparisonHelper.GetMemberNames(validationContext));
	}
}
