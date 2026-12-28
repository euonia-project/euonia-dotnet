using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using Nerosoft.Euonia.Security;

namespace Nerosoft.Euonia.Hosting.Azfunc;

/// <summary>
/// 校验 Bearer JWT，并按函数或类型上的 <see cref="AuthorizeAttribute"/> / <see cref="AllowAnonymousAttribute"/> 执行认证、角色与权限检查。
/// </summary>
/// <remarks>
/// <see cref="RequiresPermissionAttribute"/> 在认证通过后通过 <see cref="IPermissionChecker"/> 判定：
/// 多个权限码为“任一满足”，函数类与方法同时标注时为“同时满足”；<see cref="AllowAnonymousAttribute"/> 优先放行。
/// 未注册 <see cref="IPermissionChecker"/> 时 fail closed（抛出 <see cref="InvalidOperationException"/>），不会静默忽略权限要求。
/// </remarks>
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
			throw new AuthenticationException(Resources.IDS_FUNCTION_ENTRY_METHOD_UNRESOLVABLE);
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
			throw new AuthenticationException(Resources.IDS_REQUEST_NOT_AUTHENTICATED);
		}

		var permissionAttributes = new List<RequiresPermissionAttribute>();

		foreach (var authorize in authorizeAttributes)
		{
			if (authorize is RequiresPermissionAttribute requiresPermission)
			{
				permissionAttributes.Add(requiresPermission);
				continue;
			}

			if (!string.IsNullOrWhiteSpace(authorize.Policy))
			{
				throw new UnauthorizedAccessException(Resources.IDS_POLICY_AUTHORIZATION_NOT_SUPPORTED);
			}

			if (string.IsNullOrWhiteSpace(authorize.Roles))
			{
				continue;
			}

			var roles = authorize.Roles.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

			if (!roles.Any(httpContext.User.IsInRole))
			{
				throw new UnauthorizedAccessException(Resources.IDS_USER_NOT_IN_REQUIRED_ROLE);
			}
		}

		if (permissionAttributes.Count > 0)
		{
			await EnsurePermissionsAsync(context, httpContext, permissionAttributes, context.CancellationToken).ConfigureAwait(false);
		}

		await next(context);
	}

	/// <summary>
	/// 按 <see cref="RequiresPermissionAttribute"/> 检查当前用户权限；任一特性未满足即拒绝（403）。
	/// </summary>
	private static async Task EnsurePermissionsAsync(FunctionContext context, HttpContext httpContext, IReadOnlyList<RequiresPermissionAttribute> requirements, CancellationToken cancellationToken)
	{
		// 推荐中间件顺序中 HttpContextAccessorMiddleware 位于本中间件之后，
		// 此时 IHttpContextAccessor 尚未指向当前请求。而 IPermissionChecker 依赖的 UserPrincipal
		// 由 IHttpContextAccessor.HttpContext.User 解析，因此判定前临时桥接当前 HTTP 上下文，结束后恢复。
		var accessor = context.InstanceServices.GetService<IHttpContextAccessor>();
		var previousHttpContext = accessor?.HttpContext;

		if (accessor is not null && !ReferenceEquals(previousHttpContext, httpContext))
		{
			accessor.HttpContext = httpContext;
		}

		try
		{
			var checker = Check.EnsureNotNull(
				context.InstanceServices.GetService<IPermissionChecker>(),
				() => new InvalidOperationException(Resources.IDS_PERMISSION_CHECKER_NOT_REGISTERED));

			foreach (var requirement in requirements)
			{
				var granted = false;

				foreach (var permission in requirement.Permissions)
				{
					if (await checker.IsGrantedAsync(permission, cancellationToken).ConfigureAwait(false))
					{
						granted = true;
						break;
					}
				}

				if (!granted)
				{
					throw new UnauthorizedAccessException(string.Format(Resources.IDS_USER_MISSING_REQUIRED_PERMISSIONS, string.Join(" | ", requirement.Permissions)));
				}
			}
		}
		finally
		{
			if (accessor is not null)
			{
				accessor.HttpContext = previousHttpContext;
			}
		}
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
			throw new AuthenticationException(Resources.IDS_AUTHORIZATION_HEADER_NOT_BEARER);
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
