using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace Nerosoft.Euonia.Hosting.Azfunc;

/// <summary>
/// 校验 Bearer JWT，并按函数或类型上的 <see cref="AuthorizeAttribute"/> / <see cref="AllowAnonymousAttribute"/> 执行认证与角色检查。
/// </summary>
public sealed class JwtAuthenticationMiddleware(ILogger<JwtAuthenticationMiddleware> logger) : IFunctionsWorkerMiddleware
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

		var options = context.InstanceServices.GetService<EuoniaFunctionsOptions>();

		if (options?.JwtAuthentication == null)
		{
			await next(context);
			return;
		}

		var method = FunctionMethodResolver.Resolve(context);

		if (method is null)
		{
			logger.LogWarning("无法解析函数 {Function} 的入口方法，已拒绝请求。", context.FunctionDefinition.Name);
			throw new AuthenticationException("无法解析函数入口方法。");
		}

		// 函数入口类型即解析时所用的类型（ReflectedType）；继承自基类函数类时
		// DeclaringType 会指向基类，从而漏掉派生函数类上的类级授权特性。
		var functionType = method.ReflectedType ?? method.DeclaringType;

		var authorizeAttributes = method.GetCustomAttributes<AuthorizeAttribute>(inherit: true)
			.Concat(functionType?.GetCustomAttributes<AuthorizeAttribute>(inherit: true) ?? [])
			.ToArray();

		// 先解析授权特性再认证：无 [Authorize] 或显式 [AllowAnonymous] 的函数仅尝试认证，
		// 成功则设置 User，失败静默放行，避免匿名函数因携带过期或无效令牌被 401。
		if (authorizeAttributes.Length == 0 || IsAllowAnonymous(method))
		{
			var anonymousPrincipal = await TryAuthenticateAsync(httpContext.Request.Headers[HeaderNames.Authorization].ToString(), options.JwtAuthentication, context.CancellationToken);

			if (anonymousPrincipal is not null)
			{
				httpContext.User = anonymousPrincipal;
			}

			await next(context);
			return;
		}

		var principal = await AuthenticateAsync(httpContext.Request.Headers[HeaderNames.Authorization].ToString(), options.JwtAuthentication, context.CancellationToken);

		if (principal is not null)
		{
			httpContext.User = principal;
		}

		if (httpContext.User.Identity?.IsAuthenticated != true)
		{
			throw new AuthenticationException("请求未经身份验证。");
		}

		foreach (var authorize in authorizeAttributes)
		{
			if (!string.IsNullOrWhiteSpace(authorize.Policy))
			{
				throw new UnauthorizedAccessException("Azure Functions 不支持基于策略的授权特性，请使用角色或 IPermissionChecker。");
			}

			if (string.IsNullOrWhiteSpace(authorize.Roles))
			{
				continue;
			}

			var roles = authorize.Roles.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

			if (!roles.Any(httpContext.User.IsInRole))
			{
				throw new UnauthorizedAccessException("当前用户不属于所需角色。");
			}
		}

		await next(context);
	}

	private static async Task<System.Security.Claims.ClaimsPrincipal?> TryAuthenticateAsync(string authorization, Microsoft.AspNetCore.Authentication.JwtAuthenticationOptions options, CancellationToken cancellationToken)
	{
		try
		{
			return await AuthenticateAsync(authorization, options, cancellationToken);
		}
		catch (AuthenticationException)
		{
			// 匿名路径：无效或过期令牌不影响放行。
			return null;
		}
	}

	private static async Task<System.Security.Claims.ClaimsPrincipal?> AuthenticateAsync(string authorization, Microsoft.AspNetCore.Authentication.JwtAuthenticationOptions options, CancellationToken cancellationToken)
	{
		if (string.IsNullOrWhiteSpace(authorization))
		{
			return null;
		}

		if (!AuthenticationHeaderValue.TryParse(authorization, out var header)
			|| !string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase)
			|| string.IsNullOrWhiteSpace(header.Parameter))
		{
			throw new AuthenticationException("Authorization 头不是有效的 Bearer 令牌。");
		}

		return await JwtTokenValidator.ValidateAsync(header.Parameter, options, cancellationToken);
	}

	private static bool IsAllowAnonymous(MethodInfo method)
	{
		var functionType = method.ReflectedType ?? method.DeclaringType;

		return method.GetCustomAttribute<AllowAnonymousAttribute>(inherit: true) is not null
			   || functionType?.GetCustomAttribute<AllowAnonymousAttribute>(inherit: true) is not null;
	}
}
