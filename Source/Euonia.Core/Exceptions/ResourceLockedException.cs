using System.Net;
using System.Runtime.Serialization;

namespace System;

/// <summary>
/// 表示因资源被锁定而引发的异常
/// </summary>
[Serializable, HttpStatusCode(HttpStatusCode.Locked)]
public class ResourceLockedException : Exception
{
	/// <summary>
	/// 初始化 <see cref="ResourceLockedException"/> 类的新实例。
	/// </summary>
	public ResourceLockedException()
	{

	}

	/// <summary>
	/// 使用指定的错误消息初始化 <see cref="ResourceLockedException"/> 类的新实例。
	/// </summary>
	/// <param name="message">错误消息</param>
	public ResourceLockedException(string message)
	 : base(message)
	{

	}

	/// <summary>
	/// 使用指定的错误消息和内部异常初始化 <see cref="ResourceLockedException"/> 类的新实例。
	/// </summary>
	/// <param name="message">错误消息</param>
	/// <param name="innerException">内部异常</param>
	public ResourceLockedException(string message, Exception innerException)
	 : base(message, innerException)
	{

	}
}