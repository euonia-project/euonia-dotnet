using System.Net;

namespace System;

/// <summary>
/// 表示因请求不正确而发生的错误。
/// </summary>
[Serializable, HttpStatusCode(HttpStatusCode.BadRequest)]
public class BadRequestException : Exception
{
    private static string DefaultMessage => Nerosoft.Euonia.Core.Properties.Resources.IDS_HTTP_BAD_REQUEST;

    /// <summary>
    /// 初始化 <see cref="BadRequestException"/> 类的新实例。
    /// </summary>
    public BadRequestException()
        : base(DefaultMessage)
    {
    }

    /// <summary>
    /// 初始化 <see cref="BadRequestException"/> 类的新实例。
    /// </summary>
    /// <param name="message">错误消息。</param>
    public BadRequestException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// 初始化 <see cref="BadRequestException"/> 类的新实例。
    /// </summary>
    /// <param name="message">错误消息。</param>
    /// <param name="innerException">导致当前异常的内部异常。</param>
    public BadRequestException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

#pragma warning disable SYSLIB0051
    /// <summary>
    /// 初始化 <see cref="BadRequestException"/> 类的新实例。
    /// </summary>
    /// <param name="info">序列化对象所需的信息。</param>
    /// <param name="context">序列化的上下文。</param>
    public BadRequestException(SerializationInfo info, StreamingContext context)
	    : base(info, context)
    {
    }
#pragma warning restore SYSLIB0051
}