using System.Net;

namespace System;

/// <summary>
/// 表示因请求内容无法处理而引发的异常
/// </summary>
[Serializable, HttpStatusCode(HttpStatusCode.UnprocessableEntity)]
public class UnprocessableContentException : Exception
{
	/// <summary>
	/// 初始化 <see cref="UnprocessableContentException"/> 类的新实例。
	/// </summary>
	public UnprocessableContentException()
	{

	}

	/// <summary>
	/// 使用指定的错误消息初始化 <see cref="UnprocessableContentException"/> 类的新实例。
	/// </summary>
	/// <param name="message">错误消息</param>
	public UnprocessableContentException(string message)
	 : base(message)
	{

	}

	/// <summary>
	/// 使用指定的错误消息和内部异常初始化 <see cref="UnprocessableContentException"/> 类的新实例。
	/// </summary>
	/// <param name="message">错误消息</param>
	/// <param name="innerException">内部异常</param>
	public UnprocessableContentException(string message, Exception innerException)
	 : base(message, innerException)
	{

	}
}