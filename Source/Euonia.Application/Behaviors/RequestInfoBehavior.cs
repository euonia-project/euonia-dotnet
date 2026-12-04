using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Bus;
using Nerosoft.Euonia.Modularity;
using Nerosoft.Euonia.Pipeline;

namespace Nerosoft.Euonia.Application;

/// <summary>
/// 将当前请求的追踪标识、客户端 IP、User-Agent、Referer 与客户端名称/版本写入消息元数据。
/// </summary>
/// <typeparam name="TMessage">由管道处理的消息类型。必须是实现了 <see cref="IMessageEnvelope"/> 接口的类。</typeparam>
/// <typeparam name="TResponse">管道返回的响应类型。</typeparam>
/// <remarks>
/// <para>
/// 请求上下文不存在时直接调用下一个管道委托，不写入任何元数据。IP 地址优先从代理头读取，
/// 依次尝试 <c>X-Forwarded-For</c>、<c>x-client-ip</c>、<c>CF-Connecting-IP</c>、
/// <c>X-Forwarded-Client-Ip</c>、<c>X-Real-IP</c>、<c>CLIENT-IP</c>；
/// <c>X-Forwarded-For</c> 为逗号分隔的多跳链时取第一个（最初客户端）地址。
/// 所有候选值均须经 <c>IPAddress.TryParse</c> 校验，非法值继续尝试下一来源，
/// 均缺失或非法时回退到 <see cref="RequestContext.RemoteIpAddress"/>。
/// </para>
/// <para>
/// 代理头可被客户端伪造，仅在可信代理部署（由代理覆写或校验这些头）下，
/// 从中解析的 IP 才可信；不可信网络环境中不应将其用于安全决策。
/// </para>
/// </remarks>
public class RequestInfoBehavior<TMessage, TResponse> : IPipelineBehavior<TMessage, TResponse>
	where TMessage : class, IMessageEnvelope
{
	private const string REQUEST_ID_KEY = "RequestId";
	private const string IP_ADDRESS_KEY = "IpAddress";
	private const string USER_AGENT_KEY = "UserAgent";
	private const string REFERER_KEY = "Referer";
	private const string APP_NAME_KEY = "AppName";
	private const string APP_VERSION_KEY = "AppVersion";

	private static readonly string[] _ipHeaderKeys =
	[
		"X-Forwarded-For",
		"x-client-ip",
		"CF-Connecting-IP",
		"X-Forwarded-Client-Ip",
		"X-Real-IP",
		"CLIENT-IP"
	];

	private readonly IRequestContextAccessor? _accessor;

	/// <summary>
	/// 初始化 <see cref="RequestInfoBehavior{TMessage,TResponse}"/> 类的新实例。
	/// </summary>
	/// <param name="provider">服务提供程序，用于解析可选的 <see cref="IRequestContextAccessor"/>。</param>
	public RequestInfoBehavior(IServiceProvider provider)
	{
		_accessor = provider.GetService<IRequestContextAccessor>();
	}

	/// <summary>
	/// 将请求信息写入消息元数据，然后调用下一个管道行为。
	/// </summary>
	/// <param name="context">要写入元数据的消息。</param>
	/// <param name="next">管道中下一个要调用的行为。</param>
	/// <returns>表示异步操作的任务，其结果为处理后的响应。</returns>
	public Task<TResponse> HandleAsync(TMessage context, PipelineDelegate<TMessage, TResponse> next)
	{
		var requestContext = _accessor?.Context;

		if (requestContext is null)
		{
			return next(context);
		}

		SetMetadata(context, REQUEST_ID_KEY, requestContext.TraceIdentifier);
		SetMetadata(context, IP_ADDRESS_KEY, GetRemoteIpAddress(requestContext));
		SetMetadata(context, USER_AGENT_KEY, GetHeaderValue(requestContext, "User-Agent"));
		SetMetadata(context, REFERER_KEY, GetHeaderValue(requestContext, "Referer"));
		SetMetadata(context, APP_NAME_KEY, GetHeaderValue(requestContext, "x-client-name"));
		SetMetadata(context, APP_VERSION_KEY, GetHeaderValue(requestContext, "x-client-version"));

		return next(context);
	}

	private static void SetMetadata(TMessage context, string key, string? value)
	{
		if (!string.IsNullOrWhiteSpace(value))
		{
			context.Metadata[key] = value;
		}
	}

	private static string? GetRemoteIpAddress(RequestContext requestContext)
	{
		var headers = requestContext.Headers;

		if (headers is not null)
		{
			foreach (var headerKey in _ipHeaderKeys)
			{
				if (!headers.TryGetValue(headerKey, out var value) || string.IsNullOrWhiteSpace(value))
				{
					continue;
				}

				// X-Forwarded-For 可能是逗号分隔的多跳链，取第一个（最初客户端）地址；
				// 其余头为单值，Split 取首段亦无副作用。
				var candidate = value.Split(',')[0].Trim();

				// 代理头可被伪造且可能携带非法值，校验失败时继续尝试下一来源。
				if (IPAddress.TryParse(candidate, out _))
				{
					return candidate;
				}
			}
		}

		return requestContext.RemoteIpAddress?.ToString();
	}

	private static string? GetHeaderValue(RequestContext requestContext, string headerName)
	{
		return requestContext.Headers is not null && requestContext.Headers.TryGetValue(headerName, out var value)
			       ? value
			       : null;
	}
}
