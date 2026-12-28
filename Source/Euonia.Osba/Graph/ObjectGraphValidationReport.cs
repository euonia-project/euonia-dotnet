namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 一次对象图校验的结果报告。
/// </summary>
public sealed class ObjectGraphValidationReport
{
	private readonly IReadOnlyList<ObjectGraphValidationFailure> _failures;
	private readonly IReadOnlyList<string> _inconclusivePaths;
	private readonly IReadOnlyList<string> _truncatedPaths;
	private readonly int _errorCount;
	private readonly int _warningCount;
	private readonly int _informationCount;

	/// <summary>
	/// 初始化报告。
	/// </summary>
	/// <param name="failures">所有非成功的违规记录。</param>
	/// <param name="inconclusivePaths">因规则检查被挂起而没有结论的节点路径。</param>
	/// <param name="truncatedPaths">因超过最大遍历深度而未校验的节点路径。</param>
	internal ObjectGraphValidationReport(
		IReadOnlyList<ObjectGraphValidationFailure> failures,
		IReadOnlyList<string> inconclusivePaths,
		IReadOnlyList<string> truncatedPaths)
	{
		_failures = failures.ToArray();
		_inconclusivePaths = inconclusivePaths.ToArray();
		_truncatedPaths = truncatedPaths.ToArray();
		_errorCount = _failures.Count(failure => failure.Severity == RuleSeverity.Error);
		_warningCount = _failures.Count(failure => failure.Severity == RuleSeverity.Warning);
		_informationCount = _failures.Count(failure => failure.Severity == RuleSeverity.Information);
	}

	/// <summary>
	/// 获取一个值，指示本次校验是否没有 Error 级违规。
	/// </summary>
	public bool IsValid => _errorCount == 0;

	/// <summary>
	/// 获取是否至少有一个节点因规则检查挂起而没有得出结论。
	/// </summary>
	public bool IsInconclusive => _inconclusivePaths.Count > 0;

	/// <summary>
	/// 获取遍历是否完整；存在 <see cref="TruncatedPaths"/> 时为 <see langword="false"/>。
	/// </summary>
	/// <remarks>
	/// 截断不是业务违规：<see cref="IsValid"/> 仍只由 Error 级业务违规决定。
	/// 但调用方不能把 <c>IsValid = true &amp;&amp; !IsComplete</c> 当作整图通过；
	/// <c>EnsureGraphValidAsync</c> / <c>EnsureValidAsync</c> 会抛出
	/// <see cref="ObjectGraphDepthExceededException"/>。
	/// </remarks>
	public bool IsComplete => _truncatedPaths.Count == 0;

	/// <summary>
	/// 获取 Error 级违规数量。
	/// </summary>
	public int ErrorCount => _errorCount;

	/// <summary>
	/// 获取 Warning 级违规数量。
	/// </summary>
	public int WarningCount => _warningCount;

	/// <summary>
	/// 获取 Information 级违规数量。
	/// </summary>
	public int InformationCount => _informationCount;

	/// <summary>
	/// 获取所有非成功的违规记录。
	/// </summary>
	/// <remarks>
	/// 顺序确定：先按树的前序节点遍历顺序；同一节点内先按属性注册顺序（对象级违规排最后），
	/// 再按严重级别、消息序数顺序排列，不依赖异步规则的完成先后。
	/// </remarks>
	public IReadOnlyList<ObjectGraphValidationFailure> Failures => _failures;

	/// <summary>
	/// 获取因规则检查挂起而没有得出结论的节点路径。
	/// </summary>
	public IReadOnlyList<string> InconclusivePaths => _inconclusivePaths;

	/// <summary>
	/// 获取因超过最大深度而未校验的节点路径。
	/// </summary>
	public IReadOnlyList<string> TruncatedPaths => _truncatedPaths;
}
