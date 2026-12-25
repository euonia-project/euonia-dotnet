namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 对象图遍历达到深度上限而未能完成校验时抛出的异常。
/// </summary>
/// <remarks>
/// 这是遍历边界/配置问题，不是业务规则违规，因此不继承 <see cref="Nerosoft.Euonia.Validation.ValidationException"/>，
/// 也不会伪装成 <see cref="ObjectGraphValidationException"/>。需要校验更深的聚合时提高
/// <see cref="ObjectGraphValidationOptions.MaxDepth"/>。
/// </remarks>
public sealed class ObjectGraphDepthExceededException : InvalidOperationException
{
	/// <summary>
	/// 初始化深度超限异常。
	/// </summary>
	/// <param name="maxDepth">本次校验配置的最大深度。</param>
	/// <param name="truncatedPaths">因超过深度上限而未校验的节点路径。</param>
	public ObjectGraphDepthExceededException(int maxDepth, IReadOnlyList<string> truncatedPaths)
		: base(BuildMessage(maxDepth, truncatedPaths))
	{
		MaxDepth = maxDepth;
		TruncatedPaths = truncatedPaths.ToArray();
	}

	private static string BuildMessage(int maxDepth, IReadOnlyList<string> truncatedPaths)
	{
		ArgumentNullException.ThrowIfNull(truncatedPaths);
		return $"Object graph validation was truncated because the configured maximum depth of {maxDepth} was exceeded. Truncated paths: {string.Join(", ", truncatedPaths)}.";
	}

	/// <summary>
	/// 获取本次校验配置的最大深度。
	/// </summary>
	public int MaxDepth { get; }

	/// <summary>
	/// 获取因超过深度上限而未校验的节点路径。
	/// </summary>
	public IReadOnlyList<string> TruncatedPaths { get; }
}
