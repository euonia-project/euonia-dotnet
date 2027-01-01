using System.Globalization;
using System.Text.Json;

namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// 验证字符串是否为格式良好的 JSON 文本。
/// <see langword="null"/> 被视为有效（如需禁止 null，请配合 <see cref="RequiredAttribute"/> 使用）。
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public class JsonAttribute : ValidationAttribute
{
	/// <summary>
	/// 验证值是否为有效的 JSON 字符串。
	/// </summary>
	/// <param name="value">要验证的值。</param>
	/// <param name="validationContext">验证操作的上下文信息。</param>
	/// <returns>
	/// 当值为 <see langword="null"/> 或是格式良好的 JSON 字符串时返回 <see cref="ValidationResult.Success"/>；
	/// 否则返回包含错误消息与成员名称的 <see cref="ValidationResult"/>。
	/// </returns>
	protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
	{
		if (value is null)
		{
			return ValidationResult.Success;
		}

		if (value is string text && IsValidJson(text))
		{
			return ValidationResult.Success;
		}

		var message = ErrorMessage
			?? string.Format(CultureInfo.CurrentCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_INVALID_JSON, validationContext.DisplayName);
		var memberNames = validationContext.MemberName is { } memberName ? new[] { memberName } : Array.Empty<string>();
		return new ValidationResult(message, memberNames);
	}

	private static bool IsValidJson(string text)
	{
		try
		{
			using var document = JsonDocument.Parse(text);
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}
}
