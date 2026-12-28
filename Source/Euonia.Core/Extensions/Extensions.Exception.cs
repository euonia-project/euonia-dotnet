using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;

/// <summary>
/// 提供异常消息提取与重新抛出操作的扩展方法。
/// </summary>
public static partial class Extensions
{
    /// <summary>
    /// 获取异常链的完整消息，包括内部异常。
    /// </summary>
    /// <param name="exception">异常。</param>
    /// <param name="maxDepths">最大遍历深度。</param>
    /// <returns>完整的异常消息字符串。</returns>
    public static string? GetFullMessage(this Exception? exception, int maxDepths = 3)
    {
        if (exception == null)
        {
            return null;
        }

        var message = new StringBuilder();
        while (exception != null && maxDepths > 0)
        {
            message.AppendLine(exception.Message);
            message.AppendLine("====================");
            exception = exception.InnerException;
            maxDepths--;
        }

        return message.ToString();
    }

    /// <summary>
    /// 获取异常链中最底层异常的消息。
    /// </summary>
    /// <param name="exception">捕获的异常。</param>
    /// <returns>根异常的消息。</returns>
    public static string GetRootMessage(this Exception? exception)
    {
        while (true)
        {
            if (exception == null)
            {
                return string.Empty;
            }

            if (exception.InnerException == null)
            {
                return exception.Message;
            }

            exception = exception.InnerException;
        }
    }

    /// <summary>
    /// 准备重新抛出异常，保留堆栈跟踪。返回的异常应立即抛出。
    /// </summary>
    /// <param name="exception">异常，不能为 <c>null</c>。</param>
    /// <returns>传入此方法的 <see cref="Exception"/>。</returns>
    public static Exception PrepareForRethrow(this Exception exception)
    {
        ExceptionDispatchInfo.Capture(exception).Throw();

        // 代码永远不会执行到这里。返回值只是为了绕过设计不佳的 API。
		//  https://connect.microsoft.com/VisualStudio/feedback/details/689516/exceptiondispatchinfo-api-modifications (http://www.webcitation.org/6XQ7RoJmO)
        return exception;
    }

    extension(InvalidOperationException)
    {
        /// <summary>
        /// 当对象值为 <c>null</c> 时抛出 <see cref="InvalidOperationException"/>。
        /// </summary>
        /// <param name="value">要检查的值。</param>
        /// <param name="message">值为 <c>null</c> 时包含在异常中的消息。</param>
        /// <exception cref="InvalidOperationException">当 <paramref name="value"/> 为 <c>null</c> 时抛出。</exception>
        public static void ThrowIfNull([NotNull] object? value, string? message = null)
        {
            if (value is null)
            {
                throw new InvalidOperationException(message);
            }
        }

        /// <summary>
        /// 当引用类型值为 <c>null</c> 时抛出 <see cref="InvalidOperationException"/>。
        /// </summary>
        /// <typeparam name="T">引用类型。</typeparam>
        /// <param name="value">要检查的值。</param>
        /// <param name="message">值为 <c>null</c> 时包含在异常中的消息。</param>
        /// <exception cref="InvalidOperationException">当 <paramref name="value"/> 为 <c>null</c> 时抛出。</exception>
        public static void ThrowIfNull<T>([NotNull] T? value, string? message = null)
            where T : class
        {
            if (value is null)
            {
                throw new InvalidOperationException(message);
            }
        }

        /// <summary>
        /// 当可空值类型为 <c>null</c> 时抛出 <see cref="InvalidOperationException"/>。
        /// </summary>
        /// <typeparam name="T">值类型。</typeparam>
        /// <param name="value">要检查的可空值。</param>
        /// <param name="message">值为 <c>null</c> 时包含在异常中的消息。</param>
        /// <exception cref="InvalidOperationException">当 <paramref name="value"/> 为 <c>null</c> 时抛出。</exception>
        public static void ThrowIfNull<T>([NotNull] T? value, string? message = null)
            where T : struct
        {
            if (value is null)
            {
                throw new InvalidOperationException(message);
            }
        }
    }

    extension<TException>(TException)
        where TException : Exception
    {
        /// <summary>
        /// 当给定条件为 <see langword="true"/> 时抛出指定类型的异常。
        /// </summary>
        /// <param name="condition">要检查的条件。</param>
        /// <param name="message">条件为 <see langword="true"/> 时包含在异常中的消息。</param>
        /// <exception cref="Exception">当 <paramref name="condition"/> 为 <see langword="true"/> 时抛出。</exception>
        public static void ThrowIf([DoesNotReturnIf(true)] bool condition, string? message = null)
        {
            ExceptionAssert.ThrowIf<TException>(condition, message ?? string.Empty);
        }

        /// <summary>
        /// 当给定条件为 <see langword="true"/> 时使用工厂方法创建并抛出指定类型的异常。
        /// </summary>
        /// <param name="condition">要检查的条件。</param>
        /// <param name="exceptionFactory">创建异常实例的工厂方法。</param>
        /// <exception cref="Exception">当 <paramref name="condition"/> 为 <see langword="true"/> 时抛出。</exception>
        public static void ThrowIf([DoesNotReturnIf(true)] bool condition, Func<TException> exceptionFactory)
        {
            ExceptionAssert.ThrowIf(condition, exceptionFactory);
        }
    }
}
