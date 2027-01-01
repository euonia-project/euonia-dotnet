using System.Globalization;
using Nerosoft.Euonia.Security;

namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// 验证字符串是否为符合长度与字符类型要求的密码。
/// 默认要求长度为 8 至 128 个字符，并同时包含小写字母、大写字母、数字与符号。
/// <see langword="null"/> 被视为有效（如需禁止 null，请配合 <see cref="RequiredAttribute"/> 使用）。
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public class PasswordAttribute : ValidationAttribute
{
	private const int DefaultMinLength = 8;
	private const int DefaultMaxLength = 128;

	/// <summary>
	/// 初始化 <see cref="PasswordAttribute"/> 类的新实例，使用默认长度与复杂度要求。
	/// </summary>
	public PasswordAttribute()
		: this(DefaultMinLength, DefaultMaxLength, PasswordComplexity.All)
	{
	}

	/// <summary>
	/// 初始化 <see cref="PasswordAttribute"/> 类的新实例，指定最小长度并使用默认最大长度与复杂度要求。
	/// </summary>
	/// <param name="minLength">密码最小长度。</param>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="minLength"/> 小于 1。</exception>
	/// <exception cref="ArgumentException"><paramref name="minLength"/> 小于默认复杂度要求的字符类型数量。</exception>
	public PasswordAttribute(int minLength)
		: this(minLength, DefaultMaxLength, PasswordComplexity.All)
	{
	}

	/// <summary>
	/// 初始化 <see cref="PasswordAttribute"/> 类的新实例，指定长度范围并使用默认复杂度要求。
	/// </summary>
	/// <param name="minLength">密码最小长度。</param>
	/// <param name="maxLength">密码最大长度。</param>
	/// <exception cref="ArgumentOutOfRangeException">
	/// <paramref name="minLength"/> 小于 1，或 <paramref name="maxLength"/> 小于 <paramref name="minLength"/>。
	/// </exception>
	/// <exception cref="ArgumentException"><paramref name="minLength"/> 小于默认复杂度要求的字符类型数量。</exception>
	public PasswordAttribute(int minLength, int maxLength)
		: this(minLength, maxLength, PasswordComplexity.All)
	{
	}

	/// <summary>
	/// 初始化 <see cref="PasswordAttribute"/> 类的新实例。
	/// </summary>
	/// <param name="minLength">密码最小长度，必须大于 0。</param>
	/// <param name="maxLength">密码最大长度，不得小于 <paramref name="minLength"/>。</param>
	/// <param name="complexity">要求包含的字符类型；为 <see cref="PasswordComplexity.None"/> 时仅校验长度。</param>
	/// <exception cref="ArgumentOutOfRangeException">
	/// <paramref name="minLength"/> 小于 1，<paramref name="maxLength"/> 小于 <paramref name="minLength"/>，
	/// 或 <paramref name="complexity"/> 包含未定义的标志。
	/// </exception>
	/// <exception cref="ArgumentException"><paramref name="minLength"/> 小于要求的字符类型数量。</exception>
	public PasswordAttribute(int minLength, int maxLength, PasswordComplexity complexity)
	{
		if (minLength < 1)
		{
			throw new ArgumentOutOfRangeException(nameof(minLength), Nerosoft.Euonia.Core.Properties.Resources.IDS_PASSWORD_MIN_LENGTH_INVALID);
		}

		if (maxLength < minLength)
		{
			throw new ArgumentOutOfRangeException(nameof(maxLength), Nerosoft.Euonia.Core.Properties.Resources.IDS_PASSWORD_MAX_LENGTH_BELOW_MIN);
		}

		if ((complexity & ~PasswordComplexity.All) != 0)
		{
			throw new ArgumentOutOfRangeException(nameof(complexity), Nerosoft.Euonia.Core.Properties.Resources.IDS_PASSWORD_COMPLEXITY_INVALID);
		}

		var requiredTypeCount = CountRequiredTypes(complexity);
		if (minLength < requiredTypeCount)
		{
			throw new ArgumentException(
				string.Format(CultureInfo.InvariantCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_PASSWORD_MIN_LENGTH_TOO_SMALL, requiredTypeCount),
				nameof(minLength));
		}

		MinLength = minLength;
		MaxLength = maxLength;
		Complexity = complexity;
	}

	/// <summary>
	/// 获取密码最小长度。
	/// </summary>
	public int MinLength { get; }

	/// <summary>
	/// 获取密码最大长度。
	/// </summary>
	public int MaxLength { get; }

	/// <summary>
	/// 获取要求包含的字符类型。
	/// </summary>
	public PasswordComplexity Complexity { get; }

	/// <summary>
	/// 验证值是否为满足长度与复杂度要求的密码字符串。
	/// </summary>
	/// <param name="value">要验证的值。</param>
	/// <param name="validationContext">验证操作的上下文信息。</param>
	/// <returns>
	/// 当值为 <see langword="null"/> 或是符合要求的密码字符串时返回 <see cref="ValidationResult.Success"/>；
	/// 否则返回包含错误消息与成员名称的 <see cref="ValidationResult"/>。
	/// </returns>
	protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
	{
		if (value is null)
		{
			return ValidationResult.Success;
		}

		if (value is not string text)
		{
			return Fail(validationContext, string.Format(CultureInfo.CurrentCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_PASSWORD_MUST_BE_STRING, validationContext.DisplayName));
		}

		if (text.Length < MinLength)
		{
			return Fail(validationContext, string.Format(CultureInfo.CurrentCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_PASSWORD_TOO_SHORT, validationContext.DisplayName, MinLength));
		}

		if (text.Length > MaxLength)
		{
			return Fail(validationContext, string.Format(CultureInfo.CurrentCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_PASSWORD_TOO_LONG, validationContext.DisplayName, MaxLength));
		}

		if (Complexity != PasswordComplexity.None && !MeetsComplexity(text))
		{
			return Fail(validationContext, string.Format(CultureInfo.CurrentCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_PASSWORD_COMPLEXITY_NOT_MET, validationContext.DisplayName));
		}

		return ValidationResult.Success;
	}

	private bool MeetsComplexity(string text)
	{
		var needsLowercase = Complexity.HasFlag(PasswordComplexity.ContainsLowercase);
		var needsUppercase = Complexity.HasFlag(PasswordComplexity.ContainsUppercase);
		var needsDigit = Complexity.HasFlag(PasswordComplexity.ContainsDigit);
		var needsSymbol = Complexity.HasFlag(PasswordComplexity.ContainsSymbol);

		var hasLowercase = false;
		var hasUppercase = false;
		var hasDigit = false;
		var hasSymbol = false;

		foreach (var character in text)
		{
			if (character is >= 'a' and <= 'z')
			{
				hasLowercase = true;
			}
			else if (character is >= 'A' and <= 'Z')
			{
				hasUppercase = true;
			}
			else if (character is >= '0' and <= '9')
			{
				hasDigit = true;
			}
			else if (char.IsPunctuation(character) || char.IsSymbol(character))
			{
				hasSymbol = true;
			}

			if ((!needsLowercase || hasLowercase)
				&& (!needsUppercase || hasUppercase)
				&& (!needsDigit || hasDigit)
				&& (!needsSymbol || hasSymbol))
			{
				return true;
			}
		}

		return (!needsLowercase || hasLowercase)
			&& (!needsUppercase || hasUppercase)
			&& (!needsDigit || hasDigit)
			&& (!needsSymbol || hasSymbol);
	}

	private static int CountRequiredTypes(PasswordComplexity complexity)
	{
		var count = 0;
		if (complexity.HasFlag(PasswordComplexity.ContainsLowercase))
		{
			count++;
		}

		if (complexity.HasFlag(PasswordComplexity.ContainsUppercase))
		{
			count++;
		}

		if (complexity.HasFlag(PasswordComplexity.ContainsDigit))
		{
			count++;
		}

		if (complexity.HasFlag(PasswordComplexity.ContainsSymbol))
		{
			count++;
		}

		return count;
	}

	private ValidationResult Fail(ValidationContext validationContext, string defaultMessage)
	{
		var message = ErrorMessage ?? defaultMessage;
		var memberNames = validationContext.MemberName is { } memberName ? new[] { memberName } : Array.Empty<string>();
		return new ValidationResult(message, memberNames);
	}
}
