using System.Globalization;

namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// 用于验证集合属性中元素数量的特性。
/// 确保集合至少包含 <see cref="MinimumCount"/> 个元素，
/// 并可选择性地限制不超过 <see cref="MaximumCount"/> 个元素。
/// 当 <see cref="AllowNull"/> 为 true 时，null 值将被视为有效。
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public class CollectionCountAttribute : ValidationAttribute
{
	/// <summary>
	/// 初始化 <see cref="CollectionCountAttribute"/> 类的新实例，
	/// 强制要求最小元素数量。
	/// </summary>
	/// <param name="minimumCount">集合中所需的最小元素数量。</param>
	public CollectionCountAttribute(int minimumCount)
	{
		ValidateRange(minimumCount, null);
		MinimumCount = minimumCount;
	}

	/// <summary>
	/// 初始化 <see cref="CollectionCountAttribute"/> 类的新实例，
	/// 强制要求最小和最大元素数量。
	/// </summary>
	/// <param name="minimumCount">集合中所需的最小元素数量。</param>
	/// <param name="maximumCount">集合中允许的最大元素数量。</param>
	public CollectionCountAttribute(int minimumCount, int maximumCount)
	{
		ValidateRange(minimumCount, maximumCount);
		MinimumCount = minimumCount;
		MaximumCount = maximumCount;
	}

	/// <summary>
	/// 初始化 <see cref="CollectionCountAttribute"/> 类的新实例，
	/// 强制要求最小元素数量，并使用错误消息访问器。
	/// </summary>
	/// <param name="minimumCount">集合中所需的最小元素数量。</param>
	/// <param name="errorMessageAccessor">返回错误消息的函数。</param>
	public CollectionCountAttribute(int minimumCount, Func<string> errorMessageAccessor)
		: base(errorMessageAccessor)
	{
		ValidateRange(minimumCount, null);
		MinimumCount = minimumCount;
	}

	/// <summary>
	/// 初始化 <see cref="CollectionCountAttribute"/> 类的新实例，
	/// 强制要求最小和最大元素数量，并使用错误消息访问器。
	/// </summary>
	/// <param name="minimumCount">集合中所需的最小元素数量。</param>
	/// <param name="maximumCount">集合中允许的最大元素数量。</param>
	/// <param name="errorMessageAccessor">返回错误消息的函数。</param>
	public CollectionCountAttribute(int minimumCount, int maximumCount, Func<string> errorMessageAccessor)
		: base(errorMessageAccessor)
	{
		ValidateRange(minimumCount, maximumCount);
		MinimumCount = minimumCount;
		MaximumCount = maximumCount;
	}

	/// <summary>
	/// 初始化 <see cref="CollectionCountAttribute"/> 类的新实例，
	/// 强制要求最小元素数量，并使用静态错误消息。
	/// </summary>
	/// <param name="minimumCount">集合中所需的最小元素数量。</param>
	/// <param name="errorMessage">验证失败时使用的错误消息。</param>
	public CollectionCountAttribute(int minimumCount, string errorMessage)
		: base(errorMessage)
	{
		ValidateRange(minimumCount, null);
		MinimumCount = minimumCount;
	}

	/// <summary>
	/// 初始化 <see cref="CollectionCountAttribute"/> 类的新实例，
	/// 强制要求最小和最大元素数量，并使用静态错误消息。
	/// </summary>
	/// <param name="minimumCount">集合中所需的最小元素数量。</param>
	/// <param name="maximumCount">集合中允许的最大元素数量。</param>
	/// <param name="errorMessage">验证失败时使用的错误消息。</param>
	public CollectionCountAttribute(int minimumCount, int maximumCount, string errorMessage)
		: base(errorMessage)
	{
		ValidateRange(minimumCount, maximumCount);
		MinimumCount = minimumCount;
		MaximumCount = maximumCount;
	}

	private static void ValidateRange(int minimumCount, int? maximumCount)
	{
		if (minimumCount < 0)
		{
			throw new ArgumentOutOfRangeException(nameof(minimumCount), Nerosoft.Euonia.Core.Properties.Resources.IDS_MINIMUM_COUNT_MAY_NOT_BE_NEGATIVE);
		}

		if (maximumCount.HasValue && maximumCount.Value < minimumCount)
		{
			throw new ArgumentOutOfRangeException(nameof(maximumCount), Nerosoft.Euonia.Core.Properties.Resources.IDS_MAXIMUM_COUNT_MUST_BE_GREATER_THAN_OR_EQUAL_TO_MINIMUM);
		}
	}

	/// <summary>
	/// 获取集合中所需的最小元素数量。
	/// 默认值为 0。
	/// </summary>
	public int MinimumCount { get; }

	/// <summary>
	/// 获取或设置集合中允许的可选最大元素数量。
	/// 为 null 时，不强制上限。
	/// </summary>
	public int? MaximumCount { get; }

	/// <summary>
	/// 获取或设置一个值，指示 null 集合是否被视为有效。
	/// 默认值为 true。
	/// </summary>
	public bool AllowNull { get; set; } = true;

	/// <summary>
	/// 根据配置的最小/最大数量验证指定的值。
	/// 当值有效时返回 <see cref="ValidationResult.Success"/>；
	/// 否则返回包含格式化错误消息的 <see cref="ValidationResult"/>。
	/// 行为说明：
	/// - 如果值为 null 且 <see cref="AllowNull"/> 为 true，则验证成功。
	/// - 如果值为 null 且 <see cref="AllowNull"/> 为 false，则返回验证错误。
	/// - 如果值实现了 <c>ICollection</c> 且其 <c>Count</c> 小于
	///   <see cref="MinimumCount"/>，则返回验证错误。
	/// - 如果值实现了 <c>ICollection</c> 且 <see cref="MaximumCount"/> 有值
	///   并且 <c>Count</c> 大于 <see cref="MaximumCount"/>，则返回验证错误。
	/// </summary>
	/// <param name="value">要验证的属性值（预期为集合）。</param>
	/// <param name="validationContext">验证操作的上下文信息。</param>
	/// <returns>指示成功或失败的 <see cref="ValidationResult"/>。</returns>
	protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
	{
		if (value == null)
		{
			return AllowNull ? ValidationResult.Success : new ValidationResult(ErrorMessage ?? Nerosoft.Euonia.Core.Properties.Resources.IDS_COLLECTION_MUST_NOT_BE_NULL);
		}

		// 字符串不是集合，保持原有行为：不按字符数校验。
		if (value is string)
		{
			return ValidationResult.Success;
		}

		if (!TryGetCount(value, out var count))
		{
			return new ValidationResult(ErrorMessage ?? string.Format(Nerosoft.Euonia.Core.Properties.Resources.IDS_VALUE_MUST_BE_COLLECTION, validationContext.DisplayName));
		}

		var memberNames = validationContext.MemberName is { } memberName ? new[] { memberName } : Array.Empty<string>();

		if (count < MinimumCount)
		{
			var message = ErrorMessage != null
				? FormatErrorMessage(ErrorMessage)
				: string.Format(Nerosoft.Euonia.Core.Properties.Resources.IDS_COLLECTION_MINIMUM_COUNT, validationContext.DisplayName, MinimumCount);
			return new ValidationResult(message, memberNames);
		}

		if (MaximumCount.HasValue && count > MaximumCount.Value)
		{
			var message = ErrorMessage != null
				? FormatErrorMessage(ErrorMessage)
				: string.Format(Nerosoft.Euonia.Core.Properties.Resources.IDS_COLLECTION_MAXIMUM_COUNT, validationContext.DisplayName, MaximumCount.Value);
			return new ValidationResult(message, memberNames);
		}

		return ValidationResult.Success;
	}

	/// <summary>
	/// 尝试获取集合的元素数量。支持 <see cref="ICollection"/> 以及所有公开
	/// <c>Count</c> 属性的集合类型（如 <see cref="ICollection{T}"/>、
	/// <see cref="IReadOnlyCollection{T}"/>、<see cref="IReadOnlyList{T}"/>、
	/// <see cref="HashSet{T}"/> 等）。对于既不实现 <see cref="ICollection"/>、
	/// 也不暴露 <c>Count</c> 属性的序列，则通过枚举计算数量。
	/// </summary>
	private static bool TryGetCount(object value, out int count)
	{
		if (value is ICollection collection)
		{
			count = collection.Count;
			return true;
		}

		var type = value.GetType();
		var countProperty = type.GetProperty("Count");
		if (countProperty?.GetValue(value) is int intCount)
		{
			count = intCount;
			return true;
		}

		if (value is IEnumerable enumerable)
		{
			var result = 0;
			var enumerator = enumerable.GetEnumerator();
			try
			{
				while (enumerator.MoveNext())
				{
					result = checked(result + 1);
				}
			}
			finally
			{
				(enumerator as IDisposable)?.Dispose();
			}

			count = result;
			return true;
		}

		count = 0;
		return false;
	}

	/// <summary>
	/// 使用当前区域性和提供的显示名称格式化错误消息。
	/// 消息应包含用于显示名称的单个格式占位符 ({0})。
	/// </summary>
	/// <param name="message">要格式化的消息模板。</param>
	/// <param name="displayName">已验证成员的显示名称。</param>
	/// <returns>格式化后的错误消息。</returns>
	private static string FormatErrorMessage(string message, string displayName)
	{
		return string.Format(CultureInfo.CurrentCulture, message, displayName);
	}
}