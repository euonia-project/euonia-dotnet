namespace Nerosoft.Euonia.Security;

/// <summary>
/// 当账户已过期且不能继续用于身份验证或访问时抛出的异常。
/// 携带已过期账户的标识信息以便诊断。
/// </summary>
public class AccountExpiredException : AccountException
{
	/// <summary>
	/// 使用指定的账户标识初始化 <see cref="AccountExpiredException"/> 类的新实例。
	/// </summary>
	/// <param name="identity">已过期账户的标识（例如用户名或账户 ID）。</param>
        /// <remarks>默认消息用 <paramref name="identity"/> 格式化（异常→状态码管道读取 <see cref="Exception.Message"/>，无参消息会停留在 BCL 默认值）。</remarks>
        public AccountExpiredException(string identity)
                : base(identity, string.Format(Resources.IDS_ACCOUNT_EXPIRED, identity))
        {
        }

	/// <summary>
	/// 使用指定的错误消息和账户标识初始化 <see cref="AccountExpiredException"/> 类的新实例。
	/// </summary>
	/// <param name="identity">已过期账户的标识（例如用户名或账户 ID）。</param>
	/// <param name="message">描述错误的消息。</param>
	public AccountExpiredException(string identity, string message)
		: base(identity, message)
	{
	}

	/// <summary>
	/// 使用指定的错误消息、账户标识和对导致此异常的内部异常的引用初始化 <see cref="AccountExpiredException"/> 类的新实例。
	/// </summary>
	/// <param name="identity">已过期账户的标识（例如用户名或账户 ID）。</param>
	/// <param name="message">描述错误的消息。</param>
	/// <param name="innerException">导致当前异常的异常，如果没有内部异常则为 <c>null</c>。</param>
	public AccountExpiredException(string identity, string message, Exception innerException)
		: base(identity, message, innerException)
	{
	}
}