using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Modularity;
using Nerosoft.Euonia.Security;

namespace Nerosoft.Euonia.Hosting.Azfunc;

/// <summary>
/// 将函数上下文中的 HTTP 上下文注入 <see cref="IHttpContextAccessor"/>，并同步到请求上下文访问器。
/// </summary>
public sealed class HttpContextAccessorMiddleware : IFunctionsWorkerMiddleware
{
	/// <inheritdoc />
	public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
	{
		var httpContext = context.GetHttpContext();

		if (httpContext is null)
		{
			await next(context);
			return;
		}

		var httpContextAccessor = context.InstanceServices.GetRequiredService<IHttpContextAccessor>();
		var requestContextAccessor = context.InstanceServices.GetService<DefaultRequestContextAccessor>();

		var previousHttpContext = httpContextAccessor.HttpContext;
		var previousRequestContext = requestContextAccessor?.Context;

		try
		{
			httpContextAccessor.HttpContext = httpContext;

			var user = context.InstanceServices.GetService<UserPrincipal>();

			if (user is not null)
			{
				context.Items["User"] = user;
			}

			if (requestContextAccessor is not null)
			{
				requestContextAccessor.Context = new RequestContext
				{
					// 请求头名不区分大小写（HTTP/2 中一律小写），字典必须忽略大小写，
					// 否则按 "Authorization"、"User-Agent" 等规范大小写查找会全部 miss。
					Headers = httpContext.Request.Headers.ToDictionary(item => item.Key, item => item.Value.ToString(), StringComparer.OrdinalIgnoreCase),
					ConnectionId = httpContext.Connection.Id,
					User = new ClaimsPrincipal(httpContext.User),
					RemotePort = httpContext.Connection.RemotePort,
					RequestAborted = httpContext.RequestAborted,
					IsWebSocketRequest = httpContext.WebSockets.IsWebSocketRequest,
					TraceIdentifier = httpContext.TraceIdentifier,
					RequestServices = httpContext.RequestServices
				};

				var ipAddress = httpContext.GetRemoteIpAddress()?.Trim();
				if (!string.IsNullOrWhiteSpace(ipAddress))
				{
					if (IPAddress.TryParse(ipAddress, out var parsedIpAddress))
					{
						requestContextAccessor.Context.RemoteIpAddress = parsedIpAddress;
					}
					else
					{
						// 多级代理的 X-Forwarded-For 可能是 "1.2.3.4, 5.6.7.8"，无法解析时回退到连接地址。
						requestContextAccessor.Context.RemoteIpAddress = httpContext.Connection.RemoteIpAddress;
					}
				}
			}

			await next(context);
		}
		finally
		{
			// IHttpContextAccessor 与 AsyncLocal 请求上下文不清理会污染同执行流上的后续触发器（timer/queue）。
			httpContextAccessor.HttpContext = previousHttpContext;

			if (requestContextAccessor is not null)
			{
				requestContextAccessor.Context = previousRequestContext;
			}
		}
	}
}