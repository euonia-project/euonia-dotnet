// ReSharper disable All
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Nerosoft.Euonia.Security;
using Xunit;

namespace Nerosoft.Euonia.Core.Tests.Annotations;

/// <summary>
/// 验证 <c>CollectionCountAttribute</c> 对集合元素数量的校验规则，包括上下限、空值与非法构造参数。
/// </summary>
public class CollectionCountAttributeTest
{
    private static bool IsValid(ValidationAttribute attribute, object value)
    {
        var validationResults = new List<ValidationResult>();
        return Validator.TryValidateValue(
            value,
            new ValidationContext(value ?? new object()) { MemberName = "TestProperty", DisplayName = "TestProperty" },
            validationResults,
            new[] { attribute });
    }

    /// <summary>
    /// 验证元素数量处于 1 至 3 之间（含边界）时校验通过。
    /// </summary>
    [Fact]
    public void ValidValues_Pass()
    {
        var attribute = new CollectionCountAttribute(1, 3);

        Assert.True(IsValid(attribute, new[] { "a" }));
        Assert.True(IsValid(attribute, new[] { "a", "b", "c" }));
    }

    /// <summary>
    /// 验证仅指定最小数量 3 时，元素数量为 2 的集合校验失败。
    /// </summary>
    [Fact]
    public void TooFewItems_Fail()
    {
        var attribute = new CollectionCountAttribute(3);

        Assert.False(IsValid(attribute, new[] { "a", "b" }));
    }

    /// <summary>
    /// 验证最大数量为 2 时，元素数量为 3 的集合校验失败。
    /// </summary>
    [Fact]
    public void TooManyItems_Fail()
    {
        var attribute = new CollectionCountAttribute(1, 2);

        Assert.False(IsValid(attribute, new[] { "a", "b", "c" }));
    }

    /// <summary>
    /// 验证默认允许空值时，<see langword="null"/> 校验通过。
    /// </summary>
    [Fact]
    public void Null_IsValidByDefault()
    {
        var attribute = new CollectionCountAttribute(1);

        Assert.True(IsValid(attribute, null!));
    }

    /// <summary>
    /// 验证将 <c>AllowNull</c> 设为 <see langword="false"/> 后，<see langword="null"/> 校验失败。
    /// </summary>
    [Fact]
    public void Null_IsInvalidWhenAllowNullFalse()
    {
        var attribute = new CollectionCountAttribute(1)
        {
            AllowNull = false
        };

        Assert.False(IsValid(attribute, null!));
    }

    /// <summary>
    /// 验证字符串不会被当作集合计数，即使长度超出上限也校验通过。
    /// </summary>
    [Fact]
    public void String_IsNotValidatedAsCollection()
    {
        var attribute = new CollectionCountAttribute(1, 2);

        Assert.True(IsValid(attribute, "abc"));
    }

    /// <summary>
    /// 验证非集合值（如整数）无法计数，校验失败。
    /// </summary>
    [Fact]
    public void NonCollectionValue_Fails()
    {
        var attribute = new CollectionCountAttribute(1);

        Assert.False(IsValid(attribute, 42));
    }

    /// <summary>
    /// 验证没有 <c>Count</c> 属性的可枚举对象会被实际枚举并计数后完成校验。
    /// </summary>
    [Fact]
    public void EnumerableWithoutCountProperty_IsEnumerated()
    {
        var attribute = new CollectionCountAttribute(1, 2);
        static IEnumerable<int> Items()
        {
            yield return 1;
            yield return 2;
        }

        Assert.True(IsValid(attribute, Items()));
    }

    /// <summary>
    /// 验证最小数量为负数时构造函数抛出 <see cref="ArgumentOutOfRangeException"/>。
    /// </summary>
    [Fact]
    public void Constructor_ThrowsForNegativeMinimum()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CollectionCountAttribute(-1));
    }

    /// <summary>
    /// 验证最大数量小于最小数量时构造函数抛出 <see cref="ArgumentOutOfRangeException"/>。
    /// </summary>
    [Fact]
    public void Constructor_ThrowsWhenMaximumBelowMinimum()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CollectionCountAttribute(3, 2));
    }
}

/// <summary>
/// 验证 <c>GuidAttribute</c> 对 Guid 字符串与 Guid 值的校验规则。
/// </summary>
public class GuidAttributeTest
{
    private static bool IsValid(ValidationAttribute attribute, object value)
    {
        var validationResults = new List<ValidationResult>();
        return Validator.TryValidateValue(
            value,
            new ValidationContext(value ?? new object()) { MemberName = "TestProperty", DisplayName = "TestProperty" },
            validationResults,
            new[] { attribute });
    }

    /// <summary>
    /// 验证格式合法的 Guid 字符串校验通过。
    /// </summary>
    [Fact]
    public void ValidGuidString_Passes()
    {
        var attribute = new GuidAttribute();

        Assert.True(IsValid(attribute, "3F2504E0-4F89-41D3-9A0C-0305E82C3301"));
    }

    /// <summary>
    /// 验证无法解析为 Guid 的字符串校验失败。
    /// </summary>
    [Fact]
    public void InvalidGuidString_Fails()
    {
        var attribute = new GuidAttribute();

        Assert.False(IsValid(attribute, "not-a-guid"));
    }

    /// <summary>
    /// 验证非空的 <see cref="Guid"/> 值校验通过。
    /// </summary>
    [Fact]
    public void NonEmptyGuidValue_Passes()
    {
        var attribute = new GuidAttribute();

        Assert.True(IsValid(attribute, Guid.NewGuid()));
    }

    /// <summary>
    /// 验证 <see cref="Guid.Empty"/> 校验失败。
    /// </summary>
    [Fact]
    public void EmptyGuid_Fails()
    {
        var attribute = new GuidAttribute();

        Assert.False(IsValid(attribute, Guid.Empty));
    }

    /// <summary>
    /// 验证 <see langword="null"/> 校验通过，空值交由其他规则处理。
    /// </summary>
    [Fact]
    public void Null_IsValid()
    {
        var attribute = new GuidAttribute();

        Assert.True(IsValid(attribute, null!));
    }
}

/// <summary>
/// 验证 <c>JsonAttribute</c> 对 JSON 文本的校验规则。
/// </summary>
public class JsonAttributeTest
{
	private static bool IsValid(ValidationAttribute attribute, object? value)
	{
		var validationResults = new List<ValidationResult>();
		return Validator.TryValidateValue(
			value!,
			new ValidationContext(value ?? new object()) { MemberName = "TestProperty", DisplayName = "TestProperty" },
			validationResults,
			new[] { attribute });
	}

	/// <summary>
	/// 验证合法的 JSON 对象与数组字符串校验通过。
	/// </summary>
	[Fact]
	public void ValidJson_Passes()
	{
		var attribute = new JsonAttribute();

		Assert.True(IsValid(attribute, "{\"name\":\"euonia\",\"enabled\":true}"));
		Assert.True(IsValid(attribute, "[1,2,3]"));
		Assert.True(IsValid(attribute, "\"text\""));
	}

	/// <summary>
	/// 验证格式错误的 JSON 字符串校验失败。
	/// </summary>
	[Fact]
	public void InvalidJson_Fails()
	{
		var attribute = new JsonAttribute();

		Assert.False(IsValid(attribute, "{name:}"));
		Assert.False(IsValid(attribute, "not-json"));
		Assert.False(IsValid(attribute, string.Empty));
	}

	/// <summary>
	/// 验证 <see langword="null"/> 校验通过，非字符串值校验失败。
	/// </summary>
	[Fact]
	public void NullAndNonString_Behavior()
	{
		var attribute = new JsonAttribute();

		Assert.True(IsValid(attribute, null));
		Assert.False(IsValid(attribute, 42));
	}
}

/// <summary>
/// 验证 <c>PasswordAttribute</c> 对密码长度与复杂度要求的校验规则。
/// </summary>
public class PasswordAttributeTest
{
	private static bool IsValid(ValidationAttribute attribute, object? value)
	{
		var validationResults = new List<ValidationResult>();
		return Validator.TryValidateValue(
			value!,
			new ValidationContext(value ?? new object()) { MemberName = "TestProperty", DisplayName = "TestProperty" },
			validationResults,
			new[] { attribute });
	}

	/// <summary>
	/// 验证默认策略（8 至 128 位且包含四类字符）对合规密码校验通过。
	/// </summary>
	[Fact]
	public void DefaultPolicy_ValidPassword_Passes()
	{
		var attribute = new PasswordAttribute();

		Assert.True(IsValid(attribute, "Aa1!aaaa"));
		Assert.True(IsValid(attribute, "Abcdef1@"));
	}

	/// <summary>
	/// 验证密码长度低于下限时校验失败，达到下限时通过。
	/// </summary>
	[Fact]
	public void TooShort_Fails()
	{
		var attribute = new PasswordAttribute(10);

		Assert.False(IsValid(attribute, "Aa1!aaaa"));
		Assert.True(IsValid(attribute, "Aa1!aaaaaa"));
	}

	/// <summary>
	/// 验证密码长度超过上限时校验失败。
	/// </summary>
	[Fact]
	public void TooLong_Fails()
	{
		var attribute = new PasswordAttribute(8, 10);

		Assert.True(IsValid(attribute, "Aa1!aaaaaa"));
		Assert.False(IsValid(attribute, "Aa1!aaaaaaa"));
	}

	/// <summary>
	/// 验证缺少任一要求的字符类型时校验失败。
	/// </summary>
	[Fact]
	public void MissingRequiredCharacters_Fails()
	{
		var attribute = new PasswordAttribute();

		Assert.False(IsValid(attribute, "aa1!aaaa"));
		Assert.False(IsValid(attribute, "AA1!AAAA"));
		Assert.False(IsValid(attribute, "Aa!!aaaa"));
		Assert.False(IsValid(attribute, "Aa11aaaa"));
	}

	/// <summary>
	/// 验证可自定义字符类型要求，<see cref="PasswordComplexity.None"/> 仅校验长度。
	/// </summary>
	[Fact]
	public void CustomComplexity_Behavior()
	{
		var lowercaseOnly = new PasswordAttribute(8, 32, PasswordComplexity.ContainsLowercase);
		Assert.True(IsValid(lowercaseOnly, "abcdefgh"));
		Assert.False(IsValid(lowercaseOnly, "ABCDEFGH"));

		var lengthOnly = new PasswordAttribute(8, 32, PasswordComplexity.None);
		Assert.True(IsValid(lengthOnly, "abcdefgh"));
		Assert.True(IsValid(lengthOnly, "12345678"));
		Assert.False(IsValid(lengthOnly, "short"));
	}

	/// <summary>
	/// 验证 <see langword="null"/> 校验通过，非字符串值校验失败。
	/// </summary>
	[Fact]
	public void NullAndNonString_Behavior()
	{
		var attribute = new PasswordAttribute();

		Assert.True(IsValid(attribute, null));
		Assert.False(IsValid(attribute, 12345678));
		Assert.False(IsValid(attribute, string.Empty));
	}

	/// <summary>
	/// 验证自定义错误消息优先生效且错误归属当前成员。
	/// </summary>
	[Fact]
	public void CustomErrorMessage_IsUsed()
	{
		var attribute = new PasswordAttribute(8, 16, PasswordComplexity.None)
		{
			ErrorMessage = "密码不符合要求"
		};
		var result = attribute.GetValidationResult("short", new ValidationContext(new object()) { MemberName = "Password", DisplayName = "Password" });

		Assert.NotNull(result);
		Assert.Equal("密码不符合要求", result!.ErrorMessage);
		Assert.Contains("Password", result.MemberNames);
	}

	/// <summary>
	/// 验证非法构造参数抛出对应异常。
	/// </summary>
	[Fact]
	public void Constructor_ThrowsForInvalidArguments()
	{
		Assert.Throws<ArgumentOutOfRangeException>(() => new PasswordAttribute(0));
		Assert.Throws<ArgumentOutOfRangeException>(() => new PasswordAttribute(5, 4));
		Assert.Throws<ArgumentOutOfRangeException>(() => new PasswordAttribute(8, 16, (PasswordComplexity)16));
		Assert.Throws<ArgumentException>(() => new PasswordAttribute(2, 8, PasswordComplexity.All));
	}
}

/// <summary>
/// 验证 <c>DateTimeRangeAttribute</c> 对日期时间范围与边界包含方式的校验规则。
/// </summary>
public class DateTimeRangeAttributeTest
{
	private static bool IsValid(ValidationAttribute attribute, object? value)
	{
		var validationResults = new List<ValidationResult>();
		return Validator.TryValidateValue(
			value!,
			new ValidationContext(value ?? new object()) { MemberName = "TestProperty", DisplayName = "TestProperty" },
			validationResults,
			new[] { attribute });
	}

	/// <summary>
	/// 验证 <see cref="DateTime"/> 在闭区间边界内通过、区间外失败。
	/// </summary>
	[Fact]
	public void DateTime_InclusiveRange_Behavior()
	{
		var attribute = new DateTimeRangeAttribute("2026-01-01", "2026-12-31");

		Assert.True(IsValid(attribute, new DateTime(2026, 1, 1)));
		Assert.True(IsValid(attribute, new DateTime(2026, 12, 31)));
		Assert.False(IsValid(attribute, new DateTime(2025, 12, 31)));
		Assert.False(IsValid(attribute, new DateTime(2027, 1, 1)));
	}

	/// <summary>
	/// 验证 <see cref="DateTimeOffset"/> 按时间点比较。</summary>
	[Fact]
	public void DateTimeOffset_ComparesInstant()
	{
		var attribute = new DateTimeRangeAttribute("2026-01-01T00:00:00Z", "2026-01-01T12:00:00Z");

		Assert.True(IsValid(attribute, new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.FromHours(8))));
		Assert.True(IsValid(attribute, new DateTimeOffset(2026, 1, 1, 13, 0, 0, TimeSpan.FromHours(8))));
		Assert.False(IsValid(attribute, new DateTimeOffset(2026, 1, 1, 1, 0, 0, TimeSpan.FromHours(8))));
	}

	/// <summary>
	/// 验证 <see cref="DateOnly"/> 与 <see cref="TimeOnly"/> 支持。</summary>
	[Fact]
	public void DateOnlyAndTimeOnly_Behavior()
	{
		var dateAttribute = new DateTimeRangeAttribute("2026-01-01", "2026-12-31");
		Assert.True(IsValid(dateAttribute, new DateOnly(2026, 1, 1)));
		Assert.True(IsValid(dateAttribute, new DateOnly(2026, 12, 31)));
		Assert.False(IsValid(dateAttribute, new DateOnly(2027, 1, 1)));

		var timeAttribute = new DateTimeRangeAttribute("09:00", "18:00");
		Assert.True(IsValid(timeAttribute, new TimeOnly(9, 0)));
		Assert.True(IsValid(timeAttribute, new TimeOnly(18, 0)));
		Assert.False(IsValid(timeAttribute, new TimeOnly(8, 59)));
		Assert.False(IsValid(timeAttribute, new TimeOnly(18, 1)));
	}

	/// <summary>
	/// 验证 <see cref="RangeBoundary"/> 的四种边界包含方式。
	/// </summary>
	[Fact]
	public void Boundary_Inclusion_Behavior()
	{
		var left = new DateTimeRangeAttribute("10:00", "12:00", RangeBoundary.Left);
		Assert.True(IsValid(left, new TimeOnly(10, 0)));
		Assert.False(IsValid(left, new TimeOnly(12, 0)));

		var right = new DateTimeRangeAttribute("10:00", "12:00", RangeBoundary.Right);
		Assert.False(IsValid(right, new TimeOnly(10, 0)));
		Assert.True(IsValid(right, new TimeOnly(12, 0)));

		var neither = new DateTimeRangeAttribute("10:00", "12:00", RangeBoundary.Neither);
		Assert.False(IsValid(neither, new TimeOnly(10, 0)));
		Assert.False(IsValid(neither, new TimeOnly(12, 0)));
		Assert.True(IsValid(neither, new TimeOnly(11, 0)));
	}

	/// <summary>
	/// 验证 <see langword="null"/> 校验通过，不支持的值类型校验失败。
	/// </summary>
	[Fact]
	public void NullAndUnsupportedType_Behavior()
	{
		var attribute = new DateTimeRangeAttribute("2026-01-01", "2026-12-31");

		Assert.True(IsValid(attribute, null));
		Assert.False(IsValid(attribute, "2026-06-01"));
		Assert.False(IsValid(attribute, 20260601));
	}

	/// <summary>
	/// 验证边界文本无法按当前值类型解析时抛出 <see cref="InvalidOperationException"/>。
	/// </summary>
	[Fact]
	public void InvalidBound_Throws()
	{
		var attribute = new DateTimeRangeAttribute("not-a-date", "2026-12-31");

		Assert.Throws<InvalidOperationException>(() => IsValid(attribute, new DateTime(2026, 6, 1)));
	}

	/// <summary>
	/// 验证自定义错误消息优先生效。
	/// </summary>
	[Fact]
	public void CustomErrorMessage_IsUsed()
	{
		var attribute = new DateTimeRangeAttribute("2026-01-01", "2026-12-31")
		{
			ErrorMessage = "日期超出范围"
		};
		var result = attribute.GetValidationResult(new DateOnly(2027, 1, 1), new ValidationContext(new object()) { MemberName = "Date", DisplayName = "Date" });

		Assert.NotNull(result);
		Assert.Equal("日期超出范围", result!.ErrorMessage);
		Assert.Contains("Date", result.MemberNames);
	}

	/// <summary>
	/// 验证非法构造参数抛出对应异常。
	/// </summary>
	[Fact]
	public void Constructor_ThrowsForInvalidArguments()
	{
		Assert.ThrowsAny<ArgumentException>(() => new DateTimeRangeAttribute(" ", "2026-12-31"));
		Assert.ThrowsAny<ArgumentException>(() => new DateTimeRangeAttribute("2026-01-01", null!));
		Assert.Throws<ArgumentOutOfRangeException>(() => new DateTimeRangeAttribute("2026-01-01", "2026-12-31", (RangeBoundary)99));
	}
}

/// <summary>
/// 验证 <c>LambdaAttribute</c> 的委托与方法引用校验规则。
/// </summary>
public class LambdaAttributeTest
{
	private static bool IsValid(ValidationAttribute attribute, object? value, object? instance = null, string? memberName = "TestProperty")
	{
		var results = new List<ValidationResult>();
		var context = new ValidationContext(instance ?? value ?? new object())
		{
			MemberName = memberName,
			DisplayName = memberName ?? "TestProperty"
		};
		return Validator.TryValidateValue(value!, context, results, new[] { attribute });
	}

	private sealed class LambdaModel
	{
		[Lambda(nameof(ValidateCode))]
		public string? Code { get; set; }

		[Lambda(nameof(IsEven))]
		public int Count { get; set; }

		[Lambda(typeof(LambdaRules), nameof(LambdaRules.ValidateTag))]
		public string? Tag { get; set; }

		private static bool ValidateCode(string? value)
		{
			return value?.StartsWith("SO-", StringComparison.Ordinal) == true;
		}

		private bool IsEven(int value)
		{
			return value % 2 == 0;
		}
	}

	private static class LambdaRules
	{
		public static ValidationResult? ValidateTag(object? value, ValidationContext context)
		{
			return value is string text && text.Length >= 3
				? ValidationResult.Success
				: new ValidationResult($"{context.DisplayName} too short");
		}
	}

	private sealed class MissingMethodModel
	{
		[Lambda("Missing")]
		public string? Value { get; set; } = "x";
	}

	private sealed class InvalidMethodModel
	{
		[Lambda(nameof(Invalid))]
		public string? Value { get; set; } = "x";

		private static int Invalid(string? value)
		{
			return value?.Length ?? 0;
		}
	}

	private sealed class ThrowingMethodModel
	{
		[Lambda(nameof(Throw))]
		public string? Value { get; set; } = "x";

		private static bool Throw(string? value)
		{
			throw new InvalidOperationException("boom");
		}
	}

	private static List<ValidationResult> ValidateModel(object model)
	{
		var results = new List<ValidationResult>();
		Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
		return results;
	}

	/// <summary>
	/// 验证仅接收值的谓词委托能够校验并支持错误消息占位符。
	/// </summary>
	[Fact]
	public void Predicate_WithValue_Validates()
	{
		var attribute = new LambdaAttribute(value => value is int number && number > 10)
		{
			ErrorMessage = "{0} must be greater than 10"
		};

		Assert.True(IsValid(attribute, 11));
		Assert.False(IsValid(attribute, 5));

		var result = attribute.GetValidationResult(5, new ValidationContext(new object()) { MemberName = "Age", DisplayName = "Age" });
		Assert.NotNull(result);
		Assert.Equal("Age must be greater than 10", result!.ErrorMessage);
		Assert.Contains("Age", result.MemberNames);
	}

	/// <summary>
	/// 验证 <see langword="null"/> 不调用委托并直接通过。
	/// </summary>
	[Fact]
	public void Null_SkipsPredicate()
	{
		var called = false;
		var attribute = new LambdaAttribute(value =>
		{
			called = true;
			return false;
		});

		Assert.True(IsValid(attribute, null));
		Assert.False(called);
	}

	/// <summary>
	/// 验证可访问 <see cref="ValidationContext"/> 的谓词委托。
	/// </summary>
	[Fact]
	public void Predicate_WithContext_Validates()
	{
		var attribute = new LambdaAttribute((value, context) =>
			context.DisplayName == "Code" && value is string text && text.Length == 3);

		Assert.True(IsValid(attribute, "abc", instance: new object(), memberName: "Code"));
		Assert.False(IsValid(attribute, "abcd", instance: new object(), memberName: "Code"));
	}

	/// <summary>
	/// 验证返回 <see cref="ValidationResult"/> 的委托，失败时补齐成员名称并保留自定义成员名称。
	/// </summary>
	[Fact]
	public void ValidatorDelegate_ReturnsValidationResult()
	{
		var attribute = new LambdaAttribute((value, _) =>
			value is string text && text.Length >= 3 ? ValidationResult.Success : new ValidationResult("too short"));

		Assert.True(IsValid(attribute, "abc"));
		Assert.False(IsValid(attribute, "ab"));

		var result = attribute.GetValidationResult("ab", new ValidationContext(new object()) { MemberName = "Code", DisplayName = "Code" });
		Assert.NotNull(result);
		Assert.Equal("too short", result!.ErrorMessage);
		Assert.Contains("Code", result.MemberNames);

		var named = new LambdaAttribute((_, _) => new ValidationResult("bad", new[] { "Other" }));
		var namedResult = named.GetValidationResult("x", new ValidationContext(new object()) { MemberName = "Code", DisplayName = "Code" });
		Assert.NotNull(namedResult);
		Assert.Contains("Other", namedResult!.MemberNames);
		Assert.DoesNotContain("Code", namedResult.MemberNames);

		var success = new LambdaAttribute((Func<object?, ValidationContext, ValidationResult?>)((_, _) => null));
		Assert.True(IsValid(success, "x"));
	}

	/// <summary>
	/// 验证特性语法可引用模型自身的静态/实例方法及指定类型的静态方法。
	/// </summary>
	[Fact]
	public void MethodReference_Works()
	{
		Assert.Empty(ValidateModel(new LambdaModel { Code = "SO-1", Count = 2, Tag = "abc" }));

		var invalidCode = Assert.Single(ValidateModel(new LambdaModel { Code = "BAD" }));
		Assert.Contains(nameof(LambdaModel.Code), invalidCode.MemberNames);

		var invalidCount = Assert.Single(ValidateModel(new LambdaModel { Count = 3 }));
		Assert.Contains(nameof(LambdaModel.Count), invalidCount.MemberNames);

		var invalidTag = Assert.Single(ValidateModel(new LambdaModel { Tag = "ab" }));
		Assert.Contains(nameof(LambdaModel.Tag), invalidTag.MemberNames);
		Assert.Equal("Tag too short", invalidTag.ErrorMessage);
	}

	/// <summary>
	/// 验证找不到方法、方法签名不合法及方法抛出异常时的行为。
	/// </summary>
	[Fact]
	public void MethodReference_ErrorHandling()
	{
		Assert.Throws<InvalidOperationException>(() => ValidateModel(new MissingMethodModel()));
		Assert.Throws<InvalidOperationException>(() => ValidateModel(new InvalidMethodModel()));

		var exception = Assert.Throws<InvalidOperationException>(() => ValidateModel(new ThrowingMethodModel()));
		Assert.Equal("boom", exception.Message);
	}

	/// <summary>
	/// 验证公开属性与非法构造参数。
	/// </summary>
	[Fact]
	public void PropertiesAndConstructor_Behavior()
	{
		var attribute = new LambdaAttribute(typeof(LambdaRules), nameof(LambdaRules.ValidateTag));
		Assert.Equal(typeof(LambdaRules), attribute.ValidatorType);
		Assert.Equal(nameof(LambdaRules.ValidateTag), attribute.MethodName);

		Assert.Throws<ArgumentNullException>(() => new LambdaAttribute((Func<object?, bool>)null!));
		Assert.Throws<ArgumentException>(() => new LambdaAttribute(" "));
		Assert.Throws<ArgumentNullException>(() => new LambdaAttribute((Type)null!, "Method"));
		Assert.Throws<ArgumentException>(() => new LambdaAttribute(typeof(LambdaRules), " "));
	}

	private sealed class ExpressionModel
	{
		[Lambda(@"x => x.StartsWith(""SO-"")")]
		public string? Code { get; set; }
	}

	/// <summary>
	/// 验证表达式文本模式支持比较、成员访问、方法调用与自定义错误消息。
	/// </summary>
	[Fact]
	public void ExpressionMode_CommonExpressions_Work()
	{
		var greater = new LambdaAttribute("x => x > 10");
		Assert.True(IsValid(greater, 11));
		Assert.False(IsValid(greater, 10));
		Assert.True(IsValid(greater, null));
		Assert.Equal("x => x > 10", greater.ExpressionText);
		Assert.Null(greater.MethodName);

		var length = new LambdaAttribute("value => value.Length >= 3")
		{
			ErrorMessage = "{0} too short"
		};
		Assert.True(IsValid(length, "abc"));
		Assert.False(IsValid(length, "ab"));

		var result = length.GetValidationResult("ab", new ValidationContext(new object()) { MemberName = "Code", DisplayName = "Code" });
		Assert.NotNull(result);
		Assert.Equal("Code too short", result!.ErrorMessage);
		Assert.Contains("Code", result.MemberNames);

		var startsWith = new LambdaAttribute(@"x => x.StartsWith(""SO-"")");
		Assert.True(IsValid(startsWith, "SO-1"));
		Assert.False(IsValid(startsWith, "AB-1"));

		var even = new LambdaAttribute("x => x % 2 == 0");
		Assert.True(IsValid(even, 4));
		Assert.False(IsValid(even, 5));
	}

	/// <summary>
	/// 验证表达式文本模式支持上下文参数、逻辑运算、算术运算、三元与字符串操作。
	/// </summary>
	[Fact]
	public void ExpressionMode_ContextAndOperators_Work()
	{
		var contextExpression = new LambdaAttribute("(value, ctx) => ctx.DisplayName == \"Code\" && value.Length == 3");
		Assert.True(IsValid(contextExpression, "abc", instance: new object(), memberName: "Code"));
		Assert.False(IsValid(contextExpression, "abcd", instance: new object(), memberName: "Code"));

		var logical = new LambdaAttribute("x => x >= 0 && x <= 100");
		Assert.True(IsValid(logical, 0));
		Assert.True(IsValid(logical, 100));
		Assert.False(IsValid(logical, 101));

		var arithmetic = new LambdaAttribute("x => (x + 2) * 3 / 2 == 9");
		Assert.True(IsValid(arithmetic, 4));
		Assert.False(IsValid(arithmetic, 5));

		var negative = new LambdaAttribute("x => x > -5");
		Assert.True(IsValid(negative, -1));
		Assert.False(IsValid(negative, -10));

		var conditional = new LambdaAttribute("x => x > 0 ? true : false");
		Assert.True(IsValid(conditional, 1));
		Assert.False(IsValid(conditional, -1));

		var concatenation = new LambdaAttribute(@"x => x + ""!"" == ""abc!""");
		Assert.True(IsValid(concatenation, "abc"));
		Assert.False(IsValid(concatenation, "ab"));
	}

	/// <summary>
	/// 验证表达式文本模式支持索引器与常见集合成员。
	/// </summary>
	[Fact]
	public void ExpressionMode_IndexerAndCollections_Work()
	{
		var arrayLength = new LambdaAttribute("x => x.Length == 3");
		Assert.True(IsValid(arrayLength, new[] { 1, 2, 3 }));
		Assert.False(IsValid(arrayLength, new[] { 1, 2 }));

		var arrayIndex = new LambdaAttribute("x => x[0] == 1");
		Assert.True(IsValid(arrayIndex, new[] { 1, 2 }));
		Assert.False(IsValid(arrayIndex, new[] { 2, 1 }));

		var stringIndex = new LambdaAttribute("x => x[0] == 'a'");
		Assert.True(IsValid(stringIndex, "abc"));
		Assert.False(IsValid(stringIndex, "bbc"));

		var list = new LambdaAttribute("x => x.Count == 2 && x[1] == 2");
		Assert.True(IsValid(list, new List<int> { 1, 2 }));
		Assert.False(IsValid(list, new List<int> { 1, 2, 3 }));
	}

	/// <summary>
	/// 验证特性语法可直接使用表达式文本。
	/// </summary>
	[Fact]
	public void ExpressionMode_AttributeSyntax_Works()
	{
		Assert.Empty(ValidateModel(new ExpressionModel { Code = "SO-1" }));
		var result = Assert.Single(ValidateModel(new ExpressionModel { Code = "BAD" }));
		Assert.Contains(nameof(ExpressionModel.Code), result.MemberNames);
	}

	/// <summary>
	/// 验证非法表达式、未知标识符、缺失成员与非法返回值均抛出 <see cref="InvalidOperationException"/>。
	/// </summary>
	[Fact]
	public void ExpressionMode_ErrorsThrow()
	{
		Assert.Throws<InvalidOperationException>(() => IsValid(new LambdaAttribute("x => x +"), 1));
		Assert.Throws<InvalidOperationException>(() => IsValid(new LambdaAttribute("x => "), 1));
		Assert.Throws<InvalidOperationException>(() => IsValid(new LambdaAttribute("(a, b, c) => true"), 1));
		Assert.Throws<InvalidOperationException>(() => IsValid(new LambdaAttribute("x => missing == 1"), 1));
		Assert.Throws<InvalidOperationException>(() => IsValid(new LambdaAttribute("x => x.Missing == 1"), "abc"));
		Assert.Throws<InvalidOperationException>(() => IsValid(new LambdaAttribute("x => x.Length"), "abc"));
		Assert.Throws<InvalidOperationException>(() => IsValid(new LambdaAttribute("x => x / 0 == 0"), 1));
	}
}

/// <summary>
/// 验证 <c>GreaterThanAttribute</c> 的跨属性比较规则。
/// </summary>
public class GreaterThanAttributeTest
{
	private static List<ValidationResult> Validate(object model)
	{
		var results = new List<ValidationResult>();
		Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
		return results;
	}

	private sealed class NumberModel
	{
		public int Min { get; set; }

		[GreaterThan(nameof(Min))]
		public int? Max { get; set; }
	}

	private sealed class CrossTypeModel
	{
		public decimal Limit { get; set; }

		[GreaterThan(nameof(Limit))]
		public double? Value { get; set; }
	}

	private sealed class DateModel
	{
		public DateOnly Start { get; set; }

		[GreaterThan(nameof(Start))]
		public DateOnly? End { get; set; }
	}

	private sealed class FieldModel
	{
		public int Floor;

		[GreaterThan(nameof(Floor))]
		public int? Value { get; set; }
	}

	private sealed class NullableOtherModel
	{
		public int? Min { get; set; }

		[GreaterThan(nameof(Min))]
		public int? Max { get; set; }
	}

	private sealed class IncompatibleModel
	{
		public string Text { get; set; } = "abc";
	}

	/// <summary>
	/// 验证必须严格大于，等于或小于时失败，空值放行。
	/// </summary>
	[Fact]
	public void StrictGreaterThan_Behavior()
	{
		Assert.Empty(Validate(new NumberModel { Min = 5, Max = 6 }));
		Assert.Single(Validate(new NumberModel { Min = 5, Max = 5 }));
		Assert.Single(Validate(new NumberModel { Min = 5, Max = 4 }));
		Assert.Empty(Validate(new NumberModel { Min = 5, Max = null }));
		Assert.Empty(Validate(new NullableOtherModel { Min = null, Max = 5 }));
	}

	/// <summary>
	/// 验证数值类型转换与日期比较，支持属性与字段引用。
	/// </summary>
	[Fact]
	public void CrossTypeDateAndField_Work()
	{
		Assert.Empty(Validate(new CrossTypeModel { Limit = 10.5m, Value = 10.6 }));
		Assert.Single(Validate(new CrossTypeModel { Limit = 10.5m, Value = 10.5 }));

		Assert.Empty(Validate(new DateModel { Start = new DateOnly(2026, 1, 1), End = new DateOnly(2026, 1, 2) }));
		Assert.Single(Validate(new DateModel { Start = new DateOnly(2026, 1, 1), End = new DateOnly(2026, 1, 1) }));

		Assert.Empty(Validate(new FieldModel { Floor = 10, Value = 11 }));
		Assert.Single(Validate(new FieldModel { Floor = 10, Value = 10 }));
	}

	/// <summary>
	/// 验证失败结果包含成员名称，并支持自定义错误消息。
	/// </summary>
	[Fact]
	public void FailureResult_AndCustomMessage()
	{
		var result = Assert.Single(Validate(new NumberModel { Min = 5, Max = 5 }));
		Assert.Contains(nameof(NumberModel.Max), result.MemberNames);
		Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));

		var attribute = new GreaterThanAttribute(nameof(NumberModel.Min))
		{
			ErrorMessage = "{0} is too small"
		};
		var custom = attribute.GetValidationResult(5, new ValidationContext(new NumberModel { Min = 5 }) { MemberName = nameof(NumberModel.Max), DisplayName = "Max" });
		Assert.NotNull(custom);
		Assert.Equal("Max is too small", custom!.ErrorMessage);
	}

	/// <summary>
	/// 验证缺失成员、不可比较类型与非法构造参数抛出对应异常。
	/// </summary>
	[Fact]
	public void ErrorHandling()
	{
		var missing = new GreaterThanAttribute("Missing");
		var missingContext = new ValidationContext(new NumberModel()) { MemberName = nameof(NumberModel.Max), DisplayName = "Max" };
		Assert.Throws<InvalidOperationException>(() => missing.GetValidationResult(10, missingContext));

		var incompatible = new GreaterThanAttribute(nameof(IncompatibleModel.Text));
		var incompatibleContext = new ValidationContext(new IncompatibleModel()) { MemberName = "Value", DisplayName = "Value" };
		Assert.Throws<InvalidOperationException>(() => incompatible.GetValidationResult(5, incompatibleContext));

		Assert.Throws<ArgumentException>(() => new GreaterThanAttribute(" "));
	}
}

/// <summary>
/// 验证 <c>LessThanAttribute</c> 的跨属性比较规则。
/// </summary>
public class LessThanAttributeTest
{
	private static List<ValidationResult> Validate(object model)
	{
		var results = new List<ValidationResult>();
		Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
		return results;
	}

	private sealed class NumberModel
	{
		public int Limit { get; set; }

		[LessThan(nameof(Limit))]
		public int? Value { get; set; }
	}

	private sealed class DateModel
	{
		public DateOnly End { get; set; }

		[LessThan(nameof(End))]
		public DateOnly? Start { get; set; }
	}

	private sealed class TimeModel
	{
		public TimeOnly Close { get; set; }

		[LessThan(nameof(Close))]
		public TimeOnly? Open { get; set; }
	}

	private sealed class FieldModel
	{
		public int Ceiling;

		[LessThan(nameof(Ceiling))]
		public int? Value { get; set; }
	}

	private sealed class IncompatibleModel
	{
		public string Text { get; set; } = "abc";
	}

	/// <summary>
	/// 验证必须严格小于，等于或大于时失败，空值放行。
	/// </summary>
	[Fact]
	public void StrictLessThan_Behavior()
	{
		Assert.Empty(Validate(new NumberModel { Limit = 5, Value = 4 }));
		Assert.Single(Validate(new NumberModel { Limit = 5, Value = 5 }));
		Assert.Single(Validate(new NumberModel { Limit = 5, Value = 6 }));
		Assert.Empty(Validate(new NumberModel { Limit = 5, Value = null }));
	}

	/// <summary>
	/// 验证日期、时间比较及字段引用。
	/// </summary>
	[Fact]
	public void DateAndTimeAndField_Work()
	{
		Assert.Empty(Validate(new DateModel { End = new DateOnly(2026, 1, 2), Start = new DateOnly(2026, 1, 1) }));
		Assert.Single(Validate(new DateModel { End = new DateOnly(2026, 1, 1), Start = new DateOnly(2026, 1, 1) }));

		Assert.Empty(Validate(new TimeModel { Close = new TimeOnly(18, 0), Open = new TimeOnly(9, 0) }));
		Assert.Single(Validate(new TimeModel { Close = new TimeOnly(18, 0), Open = new TimeOnly(18, 0) }));

		Assert.Empty(Validate(new FieldModel { Ceiling = 10, Value = 9 }));
		Assert.Single(Validate(new FieldModel { Ceiling = 10, Value = 10 }));
	}

	/// <summary>
	/// 验证失败结果与自定义错误消息。
	/// </summary>
	[Fact]
	public void FailureResult_AndCustomMessage()
	{
		var result = Assert.Single(Validate(new NumberModel { Limit = 5, Value = 5 }));
		Assert.Contains(nameof(NumberModel.Value), result.MemberNames);
		Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));

		var attribute = new LessThanAttribute(nameof(NumberModel.Limit))
		{
			ErrorMessage = "{0} is too large"
		};
		var custom = attribute.GetValidationResult(5, new ValidationContext(new NumberModel { Limit = 5 }) { MemberName = nameof(NumberModel.Value), DisplayName = "Value" });
		Assert.NotNull(custom);
		Assert.Equal("Value is too large", custom!.ErrorMessage);
	}

	/// <summary>
	/// 验证缺失成员、不可比较类型与非法构造参数抛出对应异常。
	/// </summary>
	[Fact]
	public void ErrorHandling()
	{
		var missing = new LessThanAttribute("Missing");
		var missingContext = new ValidationContext(new NumberModel()) { MemberName = nameof(NumberModel.Value), DisplayName = "Value" };
		Assert.Throws<InvalidOperationException>(() => missing.GetValidationResult(1, missingContext));

		var incompatible = new LessThanAttribute(nameof(IncompatibleModel.Text));
		var incompatibleContext = new ValidationContext(new IncompatibleModel()) { MemberName = "Value", DisplayName = "Value" };
		Assert.Throws<InvalidOperationException>(() => incompatible.GetValidationResult(5, incompatibleContext));

		Assert.Throws<ArgumentException>(() => new LessThanAttribute(" "));
	}
}
