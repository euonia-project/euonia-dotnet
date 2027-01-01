using System.Globalization;

namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// 验证日期或时间值是否位于指定范围内。
/// 支持 <see cref="DateTime"/>、<see cref="DateTimeOffset"/>、<see cref="DateOnly"/> 与 <see cref="TimeOnly"/>。
/// 范围边界按 <see cref="RangeBoundary"/> 指定是否包含。
/// <see langword="null"/> 被视为有效（如需禁止 null，请配合 <see cref="RequiredAttribute"/> 使用）。
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public class DateTimeRangeAttribute : ValidationAttribute
{
	/// <summary>
	/// 初始化 <see cref="DateTimeRangeAttribute"/> 类的新实例。
	/// </summary>
	/// <param name="minimum">范围下界，使用固定区域性可解析的日期/时间文本。</param>
	/// <param name="maximum">范围上界，使用固定区域性可解析的日期/时间文本。</param>
	/// <param name="boundary">范围边界的包含方式，默认为 <see cref="RangeBoundary.Both"/>。</param>
	/// <exception cref="ArgumentException"><paramref name="minimum"/> 或 <paramref name="maximum"/> 为 null、空字符串或仅包含空白字符。</exception>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="boundary"/> 不是有效的 <see cref="RangeBoundary"/> 值。</exception>
	public DateTimeRangeAttribute(string minimum, string maximum, RangeBoundary boundary = RangeBoundary.Both)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(minimum);
		ArgumentException.ThrowIfNullOrWhiteSpace(maximum);

		if (!Enum.IsDefined(boundary))
		{
			throw new ArgumentOutOfRangeException(nameof(boundary));
		}

		Minimum = minimum;
		Maximum = maximum;
		Boundary = boundary;
	}

	/// <summary>
	/// 获取范围下界文本。
	/// </summary>
	public string Minimum { get; }

	/// <summary>
	/// 获取范围上界文本。
	/// </summary>
	public string Maximum { get; }

	/// <summary>
	/// 获取范围边界的包含方式。
	/// </summary>
	public RangeBoundary Boundary { get; }

	/// <summary>
	/// 验证值是否位于配置的日期/时间范围内。
	/// </summary>
	/// <param name="value">要验证的值。</param>
	/// <param name="validationContext">验证操作的上下文信息。</param>
	/// <returns>
	/// 当值为 <see langword="null"/> 或在范围内时返回 <see cref="ValidationResult.Success"/>；
	/// 否则返回包含错误消息与成员名称的 <see cref="ValidationResult"/>。
	/// </returns>
	/// <exception cref="InvalidOperationException">
	/// <see cref="Minimum"/> 或 <see cref="Maximum"/> 无法按当前值类型解析。
	/// </exception>
	protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
	{
		if (value is null)
		{
			return ValidationResult.Success;
		}

		bool inRange;
		switch (value)
		{
			case DateTime dateTime:
				inRange = IsInRange(dateTime, ParseDateTime(Minimum, nameof(Minimum)), ParseDateTime(Maximum, nameof(Maximum)));
				break;
			case DateTimeOffset dateTimeOffset:
				inRange = IsInRange(dateTimeOffset, ParseDateTimeOffset(Minimum, nameof(Minimum)), ParseDateTimeOffset(Maximum, nameof(Maximum)));
				break;
			case DateOnly dateOnly:
				inRange = IsInRange(dateOnly, ParseDateOnly(Minimum, nameof(Minimum)), ParseDateOnly(Maximum, nameof(Maximum)));
				break;
			case TimeOnly timeOnly:
				inRange = IsInRange(timeOnly, ParseTimeOnly(Minimum, nameof(Minimum)), ParseTimeOnly(Maximum, nameof(Maximum)));
				break;
			default:
				return Fail(
					validationContext,
					string.Format(CultureInfo.CurrentCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_INVALID_DATETIME_VALUE, validationContext.DisplayName));
		}

		if (inRange)
		{
			return ValidationResult.Success;
		}

		return Fail(
			validationContext,
			string.Format(CultureInfo.CurrentCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_DATETIME_OUT_OF_RANGE, validationContext.DisplayName, Minimum, Maximum));
	}

	private bool IsInRange<T>(T value, T minimum, T maximum)
		where T : struct, IComparable<T>
	{
		var lower = value.CompareTo(minimum);
		var upper = value.CompareTo(maximum);
		var lowerIncluded = Boundary is RangeBoundary.Left or RangeBoundary.Both;
		var upperIncluded = Boundary is RangeBoundary.Right or RangeBoundary.Both;
		var lowerValid = lowerIncluded ? lower >= 0 : lower > 0;
		var upperValid = upperIncluded ? upper <= 0 : upper < 0;
		return lowerValid && upperValid;
	}

	private static DateTime ParseDateTime(string text, string boundName)
	{
		if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.RoundtripKind, out var result))
		{
			return result;
		}

		throw InvalidBound(boundName, text, nameof(DateTime));
	}

	private static DateTimeOffset ParseDateTimeOffset(string text, string boundName)
	{
		if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal, out var result))
		{
			return result;
		}

		throw InvalidBound(boundName, text, nameof(DateTimeOffset));
	}

	private static DateOnly ParseDateOnly(string text, string boundName)
	{
		if (DateOnly.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var result))
		{
			return result;
		}

		throw InvalidBound(boundName, text, nameof(DateOnly));
	}

	private static TimeOnly ParseTimeOnly(string text, string boundName)
	{
		if (TimeOnly.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var result))
		{
			return result;
		}

		throw InvalidBound(boundName, text, nameof(TimeOnly));
	}

	private static InvalidOperationException InvalidBound(string boundName, string text, string typeName)
	{
		return new InvalidOperationException(
			string.Format(CultureInfo.InvariantCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_DATETIME_RANGE_BOUND_INVALID, boundName, text, typeName));
	}

	private ValidationResult Fail(ValidationContext validationContext, string defaultMessage)
	{
		var message = ErrorMessage ?? defaultMessage;
		var memberNames = validationContext.MemberName is { } memberName ? new[] { memberName } : Array.Empty<string>();
		return new ValidationResult(message, memberNames);
	}
}
