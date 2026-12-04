using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Reflection;
using System.Security.Authentication;

namespace Nerosoft.Euonia.Hosting;

/// <summary>
/// 提供将异常映射为 HTTP 状态码、错误明细与错误消息的扩展方法。
/// </summary>
public static class ExceptionExtensions
{
	/// <summary>
	/// 为 <see cref="Exception"/> 提供响应输出所需的转换成员。
	/// </summary>
	extension(Exception exception)
	{
		/// <summary>
		/// 根据异常类型获取对应的 HTTP 状态码。
		/// </summary>
		/// <returns>异常映射得到的 HTTP 状态码；无法识别时返回 <see cref="HttpStatusCode.InternalServerError"/>。</returns>
		public HttpStatusCode GetStatusCode()
		{
			return exception switch
			{
				HttpStatusException ex => ex.StatusCode,
				// 业务异常优先采用自身指定的状态码，其次按类型上的特性映射，默认视为客户端错误。
				BusinessException ex => ex.StatusCode
				                        ?? ex.GetType().GetCustomAttribute<HttpStatusCodeAttribute>()?.StatusCode
				                        ?? HttpStatusCode.BadRequest,
				ArgumentException => HttpStatusCode.BadRequest,
				ValidationException => HttpStatusCode.BadRequest,
				Validation.ValidationException => HttpStatusCode.BadRequest,
				AuthenticationException => HttpStatusCode.Unauthorized,
				UnauthorizedAccessException => HttpStatusCode.Forbidden,
				NotImplementedException => HttpStatusCode.NotImplemented,
				TimeoutException => HttpStatusCode.GatewayTimeout,
				AggregateException aggEx => aggEx.InnerExceptions.Count == 0 ? HttpStatusCode.InternalServerError : aggEx.InnerExceptions[0].GetStatusCode(),
				TargetInvocationException ex => ex.InnerException?.GetStatusCode() ?? HttpStatusCode.InternalServerError,
				_ => exception.GetType().GetCustomAttribute<HttpStatusCodeAttribute>()?.StatusCode ?? HttpStatusCode.InternalServerError
			};
		}

		/// <summary>
		/// 提取验证异常中的字段错误明细，或业务异常携带的明细。
		/// </summary>
		/// <returns>以属性名为键、错误消息数组为值的字典；异常既不是验证异常也不带明细时返回 <c>null</c>。</returns>
		public IReadOnlyDictionary<string, string?[]>? GetErrorDetails()
		{
			var ex = exception;
			while (true)
			{
				switch (ex)
				{
					case AggregateException { InnerException: not null } aggregateException:
						ex = aggregateException.InnerException;
						continue;
					case TargetInvocationException { InnerException: not null } targetInvocationException:
						ex = targetInvocationException.InnerException;
						continue;
					case BusinessException businessException when businessException.Details.Count > 0:
						return businessException.Details.ToDictionary(item => item.Key, item => new string?[] { item.Value });
					case Nerosoft.Euonia.Validation.ValidationException euoniaValidationException:
						return euoniaValidationException.Errors
						                                 .Where(result => !string.IsNullOrWhiteSpace(result.PropertyName))
						                                 .GroupBy(result => result.PropertyName)
						                                 .ToDictionary(group => group.Key, group => group.Select(result => (string?)result.ErrorMessage).ToArray());
					case ValidationException validationException:
						// MemberNames 可能含重复或空白键，直接 ToDictionary 会在异常处理器内再次抛异常。
						return validationException.ValidationResult
						                          .MemberNames
						                          .Where(name => !string.IsNullOrWhiteSpace(name))
						                          .GroupBy(name => name!)
						                          .ToDictionary(group => group.Key, _ => new[]
						                          {
							                          validationException.ValidationResult.ErrorMessage
						                          });
					default:
						return null;
				}
			}
		}

		/// <summary>
		/// 获取用于响应的错误消息，聚合异常与反射调用异常会递归取其内部异常的消息。
		/// </summary>
		/// <returns>最内层可用的错误消息；无内部异常时返回异常自身的消息。</returns>
		public string GetErrorMessage()
		{
			return exception switch
			{
				AggregateException ex => ex.InnerException == null ? ex.Message : ex.InnerException.GetErrorMessage(),
				TargetInvocationException ex => ex.InnerException == null ? ex.Message : ex.InnerException.GetErrorMessage(),
				_ => exception.Message
			};
		}
	}
}