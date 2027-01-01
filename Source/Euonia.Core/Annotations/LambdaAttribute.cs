using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// 使用自定义委托、命名方法或 lambda 表达式文本执行验证。
/// 支持以下用法：
/// <para>- 在代码中直接传入 <c>Func&lt;object?, bool&gt;</c>、<c>Func&lt;object?, ValidationContext, bool&gt;</c>
///   或 <c>Func&lt;object?, ValidationContext, ValidationResult?&gt;</c>。</para>
/// <para>- 在特性语法中使用 <c>[Lambda(nameof(Method))]</c> 引用验证对象自身类型上的方法。</para>
/// <para>- 在特性语法中使用 <c>[Lambda(typeof(Validator), nameof(Validator.Method))]</c> 引用指定类型上的静态方法。</para>
/// <para>- 在特性语法或构造函数中直接传入 lambda 表达式文本，例如 <c>[Lambda("x => x.Length >= 3")]</c>。</para>
/// 验证方法可接收值，或值加 <see cref="ValidationContext"/>，并返回 <see langword="bool"/> 或 <see cref="ValidationResult"/>。
/// <see langword="null"/> 被视为有效且不会调用委托或验证方法（如需禁止 null，请配合 <see cref="RequiredAttribute"/> 使用）。
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter, AllowMultiple = true)]
public class LambdaAttribute : ValidationAttribute
{
	private readonly Func<object?, ValidationContext, bool>? _predicate;
	private readonly Func<object?, ValidationContext, ValidationResult?>? _validator;
	private readonly string? _methodName;
	private readonly Type? _validatorType;
	private readonly string? _expressionText;
	private readonly Lazy<Func<object?, ValidationContext, object?>>? _expressionValidator;

	/// <summary>
	/// 初始化 <see cref="LambdaAttribute"/> 类的新实例，使用仅接收值的谓词。
	/// </summary>
	/// <param name="predicate">返回值是否有效的谓词。</param>
	/// <exception cref="ArgumentNullException"><paramref name="predicate"/> 为 <see langword="null"/>。</exception>
	public LambdaAttribute(Func<object?, bool> predicate)
	{
		ArgumentNullException.ThrowIfNull(predicate);
		_predicate = (value, _) => predicate(value);
	}

	/// <summary>
	/// 初始化 <see cref="LambdaAttribute"/> 类的新实例，使用可访问验证上下文的谓词。
	/// </summary>
	/// <param name="predicate">返回值是否有效的谓词。</param>
	/// <exception cref="ArgumentNullException"><paramref name="predicate"/> 为 <see langword="null"/>。</exception>
	public LambdaAttribute(Func<object?, ValidationContext, bool> predicate)
	{
		ArgumentNullException.ThrowIfNull(predicate);
		_predicate = predicate;
	}

	/// <summary>
	/// 初始化 <see cref="LambdaAttribute"/> 类的新实例，使用返回 <see cref="ValidationResult"/> 的验证委托。
	/// </summary>
	/// <param name="validator">验证委托；返回 <see langword="null"/> 或 <see cref="ValidationResult.Success"/> 表示通过。</param>
	/// <exception cref="ArgumentNullException"><paramref name="validator"/> 为 <see langword="null"/>。</exception>
	public LambdaAttribute(Func<object?, ValidationContext, ValidationResult?> validator)
	{
		ArgumentNullException.ThrowIfNull(validator);
		_validator = validator;
	}

	/// <summary>
	/// 初始化 <see cref="LambdaAttribute"/> 类的新实例，引用验证对象自身类型上的方法，或传入 lambda 表达式文本。
	/// </summary>
	/// <param name="methodName">验证方法名称，或包含 <c>=&gt;</c> 的 lambda 表达式文本。</param>
	/// <exception cref="ArgumentException"><paramref name="methodName"/> 为 null、空字符串或仅包含空白字符。</exception>
	public LambdaAttribute(string methodName)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(methodName);
		if (methodName.Contains("=>", StringComparison.Ordinal))
		{
			// 方法名不会包含 "=>"，据此区分表达式文本与方法名。
			_expressionText = methodName;
			_expressionValidator = new Lazy<Func<object?, ValidationContext, object?>>(
				() => LambdaExpressionCompiler.Compile(methodName),
				LazyThreadSafetyMode.ExecutionAndPublication);
		}
		else
		{
			_methodName = methodName;
		}
	}

	/// <summary>
	/// 初始化 <see cref="LambdaAttribute"/> 类的新实例，引用指定类型上的静态验证方法。
	/// </summary>
	/// <param name="validatorType">声明验证方法的类型。</param>
	/// <param name="methodName">验证方法名称。</param>
	/// <exception cref="ArgumentNullException"><paramref name="validatorType"/> 为 <see langword="null"/>。</exception>
	/// <exception cref="ArgumentException"><paramref name="methodName"/> 为 null、空字符串或仅包含空白字符。</exception>
	public LambdaAttribute(Type validatorType, string methodName)
	{
		ArgumentNullException.ThrowIfNull(validatorType);
		ArgumentException.ThrowIfNullOrWhiteSpace(methodName);
		_validatorType = validatorType;
		_methodName = methodName;
	}

	/// <summary>
	/// 获取验证方法名称；使用委托或表达式文本构造时为 <see langword="null"/>。
	/// </summary>
	public string? MethodName => _methodName;

	/// <summary>
	/// 获取验证方法所在类型；引用验证对象自身类型、使用委托或表达式文本构造时为 <see langword="null"/>。
	/// </summary>
	public Type? ValidatorType => _validatorType;

	/// <summary>
	/// 获取 lambda 表达式文本；使用委托或方法引用构造时为 <see langword="null"/>。
	/// </summary>
	public string? ExpressionText => _expressionText;

	/// <summary>
	/// 执行自定义验证。
	/// </summary>
	/// <param name="value">要验证的值。</param>
	/// <param name="validationContext">验证操作的上下文信息。</param>
	/// <returns>验证通过时返回 <see cref="ValidationResult.Success"/>，否则返回失败结果。</returns>
	/// <exception cref="InvalidOperationException">
	/// 找不到指定的验证方法、方法签名不符合要求、无法解析验证方法所在实例，
	/// 或表达式文本语法无效、求值失败、返回值不是 <see langword="bool"/> 或 <see cref="ValidationResult"/>。
	/// </exception>
	protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
	{
		if (value is null)
		{
			return ValidationResult.Success;
		}

		if (_predicate is not null)
		{
			return _predicate(value, validationContext)
				? ValidationResult.Success
				: new ValidationResult(GetFailureMessage(validationContext), GetMemberNames(validationContext));
		}

		if (_validator is not null)
		{
			return NormalizeResult(_validator(value, validationContext), validationContext);
		}

		if (_expressionValidator is not null)
		{
			return EvaluateExpression(value, validationContext);
		}

		var result = InvokeMethod(value, validationContext);
		if (result is null)
		{
			return ValidationResult.Success;
		}

		if (result is bool success)
		{
			return success
				? ValidationResult.Success
				: new ValidationResult(GetFailureMessage(validationContext), GetMemberNames(validationContext));
		}

		return NormalizeResult((ValidationResult)result, validationContext);
	}

	private ValidationResult? EvaluateExpression(object value, ValidationContext validationContext)
	{
		Func<object?, ValidationContext, object?> validator;
		try
		{
			validator = _expressionValidator!.Value;
		}
		catch (LambdaExpressionSyntaxException exception)
		{
			throw new InvalidOperationException(
				string.Format(CultureInfo.CurrentCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_LAMBDA_EXPRESSION_INVALID, _expressionText, exception.Message),
				exception);
		}

		object? result;
		try
		{
			result = validator(value, validationContext);
		}
		catch (LambdaExpressionEvaluationException exception)
		{
			throw new InvalidOperationException(
				string.Format(CultureInfo.CurrentCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_LAMBDA_EXPRESSION_EVALUATION_FAILED, _expressionText, exception.Message),
				exception);
		}

		if (result is bool success)
		{
			return success
				? ValidationResult.Success
				: new ValidationResult(GetFailureMessage(validationContext), GetMemberNames(validationContext));
		}

		if (result is ValidationResult validationResult)
		{
			return NormalizeResult(validationResult, validationContext);
		}

		throw new InvalidOperationException(
			string.Format(CultureInfo.CurrentCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_LAMBDA_EXPRESSION_RESULT_INVALID, _expressionText, result?.GetType().Name ?? "null"));
	}

	private object? InvokeMethod(object value, ValidationContext validationContext)
	{
		var targetType = _validatorType ?? validationContext.ObjectInstance?.GetType();
		if (targetType is null)
		{
			throw new InvalidOperationException(
				string.Format(CultureInfo.CurrentCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_LAMBDA_TARGET_REQUIRED, _methodName));
		}

		var candidates = targetType
			.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
			.Where(method => method.Name == _methodName && !method.IsGenericMethodDefinition)
			.ToArray();

		if (candidates.Length == 0)
		{
			throw new InvalidOperationException(
				string.Format(CultureInfo.CurrentCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_LAMBDA_METHOD_NOT_FOUND, _methodName, targetType.Name));
		}

		var methodInfo = candidates.FirstOrDefault(method => IsValidMethod(method, value));
		if (methodInfo is null)
		{
			throw new InvalidOperationException(
				string.Format(CultureInfo.CurrentCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_LAMBDA_METHOD_INVALID, _methodName, targetType.Name));
		}

		var instance = methodInfo.IsStatic ? null : validationContext.ObjectInstance;
		if (!methodInfo.IsStatic && (instance is null || methodInfo.DeclaringType is null || !methodInfo.DeclaringType.IsInstanceOfType(instance)))
		{
			throw new InvalidOperationException(
				string.Format(CultureInfo.CurrentCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_LAMBDA_TARGET_REQUIRED, _methodName));
		}

		var arguments = methodInfo.GetParameters().Length == 1
			? new object?[] { value }
			: new object?[] { value, validationContext };

		try
		{
			return methodInfo.Invoke(instance, arguments);
		}
		catch (TargetInvocationException exception) when (exception.InnerException is not null)
		{
			ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
			throw;
		}
	}

	private static bool IsValidMethod(MethodInfo method, object value)
	{
		var returnType = method.ReturnType;
		if (returnType != typeof(bool) && !typeof(ValidationResult).IsAssignableFrom(returnType))
		{
			return false;
		}

		var parameters = method.GetParameters();
		if (parameters.Length is < 1 or > 2)
		{
			return false;
		}

		if (parameters.Length == 2 && !typeof(ValidationContext).IsAssignableFrom(parameters[1].ParameterType))
		{
			return false;
		}

		var valueType = parameters[0].ParameterType;
		if (valueType.IsByRef || valueType.IsPointer)
		{
			return false;
		}

		var runtimeType = value.GetType();
		return valueType.IsAssignableFrom(runtimeType)
			|| (Nullable.GetUnderlyingType(valueType) is { } underlying && underlying.IsAssignableFrom(runtimeType));
	}

	private ValidationResult? NormalizeResult(ValidationResult? result, ValidationContext validationContext)
	{
		if (result is null || ReferenceEquals(result, ValidationResult.Success))
		{
			return ValidationResult.Success;
		}

		var memberNames = validationContext.MemberName is { } memberName && !result.MemberNames.Any()
			? new[] { memberName }
			: result.MemberNames;
		var message = result.ErrorMessage ?? GetFailureMessage(validationContext);
		return new ValidationResult(message, memberNames);
	}

	private string GetFailureMessage(ValidationContext validationContext)
	{
		return ErrorMessage is not null
			? FormatErrorMessage(validationContext.DisplayName)
			: string.Format(CultureInfo.CurrentCulture, Nerosoft.Euonia.Core.Properties.Resources.IDS_LAMBDA_VALIDATION_FAILED, validationContext.DisplayName);
	}

	private static string[] GetMemberNames(ValidationContext validationContext)
	{
		return validationContext.MemberName is { } memberName ? new[] { memberName } : Array.Empty<string>();
	}
}
