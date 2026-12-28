namespace Nerosoft.Euonia.Security;

/// <summary>
/// 为 <see cref="IPermissionChecker"/> 提供“断言已授权”的扩展方法。
/// </summary>
public static class PermissionCheckerExtensions
{
	/// <summary>
	/// 确保当前用户持有指定权限码，否则抛出 <see cref="ForbiddenException"/>。
	/// </summary>
	/// <param name="checker">权限检查器。</param>
	/// <param name="permission">权限码；空权限码由检查器视为不作要求。</param>
	/// <param name="cancellationToken">用于取消操作的令牌。</param>
	/// <returns>表示异步操作的任务；未授权时任务以 <see cref="ForbiddenException"/> 失败。</returns>
	/// <remarks>
	/// 适用于无法使用策略授权的宿主路径（例如 Azure Functions 函数方法内部）；
	/// 抛出的 <see cref="ForbiddenException"/> 由宿主异常处理映射为 HTTP 403。
	/// </remarks>
	/// <exception cref="ArgumentNullException">当 <paramref name="checker"/> 为 <see langword="null"/> 时抛出。</exception>
	public static async ValueTask EnsureGrantedAsync(this IPermissionChecker checker, string permission, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(checker);

		if (!await checker.IsGrantedAsync(permission, cancellationToken).ConfigureAwait(false))
		{
			throw new ForbiddenException(string.Format(Resources.IDS_PERMISSION_MISSING, permission));
		}
	}
}
