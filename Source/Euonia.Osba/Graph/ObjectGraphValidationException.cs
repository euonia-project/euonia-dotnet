using Nerosoft.Euonia.Validation;

namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 对象图校验存在 Error 级违规时抛出的验证异常。
/// </summary>
/// <remarks>
/// 继承自 <see cref="ValidationException"/>，因此既有捕获 <see cref="ValidationException"/> 的代码仍能拦截；
/// 同时通过 <see cref="Failures"/> 提供带对象路径、属性和类型的结构化违规信息。
/// </remarks>
public sealed class ObjectGraphValidationException : ValidationException
{
	/// <summary>
	/// 初始化对象图校验异常。
	/// </summary>
	/// <param name="message">异常说明。</param>
	/// <param name="failures">Error 级违规记录。</param>
	public ObjectGraphValidationException(string message, IReadOnlyList<ObjectGraphValidationFailure> failures)
		: base(message, BuildErrors(failures))
	{
		Failures = failures.ToArray();
	}

	private static ValidationResult[] BuildErrors(IReadOnlyList<ObjectGraphValidationFailure> failures)
	{
		ArgumentNullException.ThrowIfNull(failures);
		return failures
			.Select(failure => new ValidationResult(failure.Path, failure.Message))
			.ToArray();
	}

	/// <summary>
	/// 获取按节点遍历顺序排列的 Error 级违规记录。
	/// </summary>
	public IReadOnlyList<ObjectGraphValidationFailure> Failures { get; }
}
