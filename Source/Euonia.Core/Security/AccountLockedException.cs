namespace Nerosoft.Euonia.Security;

/// <summary>
/// 当账户被锁定且不能用于身份验证或访问时抛出的异常。
/// 携带被锁定账户的标识信息以便诊断。
/// </summary>
public class AccountLockedException : AccountException
{
	/// <summary>
	/// 使用指定的账户标识初始化 <see cref="AccountLockedException"/> 类的新实例。
	/// </summary>
	/// <param name="identity">被锁定账户的标识（例如用户名或账户 ID）。</param>
	/// <param name="lockoutUntil">账户锁定的截止时间。</param>
	/// <remarks>默认消息用 <paramref name="identity"/> 格式化（异常→状态码管道读取 <see cref="Exception.Message"/>，无参消息会停留在 BCL 默认值）。</remarks>
	public AccountLockedException(string identity, DateTimeOffset? lockoutUntil = null)
			: base(identity, string.Format(Resources.IDS_ACCOUNT_LOCKED, identity))
	{
		LockoutUntil = lockoutUntil;
	}

	/// <summary>
	/// 使用指定的错误消息和账户标识初始化 <see cref="AccountLockedException"/> 类的新实例。
	/// </summary>
	/// <param name="identity">被锁定账户的标识（例如用户名或账户 ID）。</param>
	/// <param name="message">描述错误的消息。</param>
	/// <param name="lockoutUntil">账户锁定的截止时间。</param>
	public AccountLockedException(string identity, string message, DateTimeOffset? lockoutUntil = null)
		: base(identity, message)
	{
		LockoutUntil = lockoutUntil;
	}

	/// <summary>
	/// 使用指定的错误消息、账户标识和对导致此异常的内部异常的引用初始化 <see cref="AccountLockedException"/> 类的新实例。
	/// </summary>
	/// <param name="identity">被锁定账户的标识（例如用户名或账户 ID）。</param>
	/// <param name="message">描述错误的消息。</param>
	/// <param name="innerException">导致当前异常的异常，如果没有内部异常则为 <c>null</c>。</param>
	/// <param name="lockoutUntil">账户锁定的截止时间。</param>
	public AccountLockedException(string identity, string message, Exception innerException, DateTimeOffset? lockoutUntil = null)
		: base(identity, message, innerException)
	{
		LockoutUntil = lockoutUntil;
	}

	/// <summary>
	/// 获取或设置账户锁定的截止时间。如果为 <c>null</c>，则表示账户已被永久锁定。
	/// </summary>
	public DateTimeOffset? LockoutUntil { get; set; }
}