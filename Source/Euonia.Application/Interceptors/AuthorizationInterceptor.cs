using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Authentication;
using System.Security.Claims;
using Castle.DynamicProxy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Security;

namespace Nerosoft.Euonia.Application;

/// <summary>
/// 方法拦截器，在方法调用前基于 <see cref="AuthorizeAttribute"/> 执行用户身份与角色授权检查。
/// </summary>
/// <remarks>
/// 基于 Castle DynamicProxy 实现，按以下顺序执行授权：
/// <para>1. 通过 <see cref="IServiceScopeFactory"/> 创建作用域并解析 scoped 的 <see cref="UserPrincipal"/>；</para>
/// <para>2. 用户未通过身份验证时抛出 <see cref="AuthenticationException"/>；</para>
/// <para>3. 特性声明了策略（<see cref="AuthorizeAttribute.Policy"/>）时通过 <see cref="IAuthorizationService"/> 评估；</para>
/// <para>4. 特性声明了角色（以逗号分隔）且用户不属于任一角色时抛出 <see cref="UnauthorizedAccessException"/>。</para>
/// <see cref="AuthorizeAttribute"/> 可在接口方法、实现类方法或实现类类型（类级授权，作用于其所有方法）上声明；
/// <see cref="AllowAnonymousAttribute"/> 在任一位置声明时优先于授权特性，直接放行。
/// 未标注授权特性时不执行任何检查，直接放行。
/// </remarks>
public class AuthorizationInterceptor : IInterceptor, IOrderedInterceptor
{

	/// <summary>
	/// 获取执行顺序：数字越小越靠外层。
	/// </summary>
	public int Order => Nerosoft.Euonia.Modularity.InterceptorOrders.Authorization;
	// 缓存每个方法上的授权特性，避免每次拦截调用都执行反射特性查找。
	// 方法未标注授权特性时缓存 null，避免每次重复反射。
	private static readonly ConcurrentDictionary<(MethodInfo Target, MethodInfo Interface), AuthorizeAttribute?> _attributeCache = new();

	// 缓存 [AllowAnonymous] 判定：标准语义下它优先于任何层级的 [Authorize]。
	private static readonly ConcurrentDictionary<(MethodInfo Target, MethodInfo Interface), bool> _allowAnonymousCache = new();

	private readonly IServiceScopeFactory _scopeFactory;

	/// <summary>
	/// 初始化 <see cref="AuthorizationInterceptor"/> 类的新实例。
	/// </summary>
	/// <param name="scopeFactory">用于在每次拦截时创建作用域以解析 scoped 的 <see cref="UserPrincipal"/>。</param>
	/// <remarks>
	/// <see cref="UserPrincipal"/> 注册为 scoped 服务，不能在构造函数中直接解析（依赖捕获），
	/// 因此仅在方法声明了 <see cref="AuthorizeAttribute"/> 时才创建作用域解析。
	/// </remarks>
	public AuthorizationInterceptor(IServiceScopeFactory scopeFactory)
	{
		_scopeFactory = scopeFactory;
	}

	/// <summary>
	/// 在方法调用前依据方法上的 <see cref="AuthorizeAttribute"/> 执行授权检查，随后继续执行被拦截的方法。
	/// </summary>
	/// <param name="invocation">被拦截的方法调用，提供目标方法、实参以及继续执行的入口。</param>
	/// <exception cref="AuthenticationException">用户未通过身份验证时抛出。</exception>
	/// <exception cref="UnauthorizedAccessException">用户不属于特性声明的任一角色时抛出。</exception>
	public void Intercept(IInvocation invocation)
	{
		var method = invocation.MethodInvocationTarget ?? invocation.Method;

		// [AllowAnonymous] 优先于任何层级的 [Authorize]：方法或类型上任一位置声明都直接放行。
		var allowAnonymous = _allowAnonymousCache.GetOrAdd((method, invocation.Method), key =>
			key.Target.GetCustomAttribute<AllowAnonymousAttribute>() != null
			|| key.Interface.GetCustomAttribute<AllowAnonymousAttribute>() != null
			|| key.Target.DeclaringType?.GetCustomAttribute<AllowAnonymousAttribute>() != null
			|| key.Interface.DeclaringType?.GetCustomAttribute<AllowAnonymousAttribute>() != null);

		if (allowAnonymous)
		{
			invocation.Proceed();
			return;
		}

		// 代理基于接口创建时，invocation.Method 是接口方法；特性可能标注在接口方法、实现类方法或实现类类型上，
		// 三种位置都查找，避免实现类上的特性被静默忽略。
		var attribute = _attributeCache.GetOrAdd((method, invocation.Method),
			key => key.Target.GetCustomAttribute<AuthorizeAttribute>()
			       ?? key.Interface.GetCustomAttribute<AuthorizeAttribute>()
			       ?? key.Target.DeclaringType?.GetCustomAttribute<AuthorizeAttribute>()
			       ?? key.Interface.DeclaringType?.GetCustomAttribute<AuthorizeAttribute>());

		if (attribute != null)
		{
			Authorize(attribute);
		}

		invocation.Proceed();
	}

	/// <summary>
	/// 执行授权检查：验证用户是否已通过身份验证，评估特性声明的策略，并在特性声明角色时验证用户是否属于其中任一角色。
	/// </summary>
	/// <param name="attribute">方法上声明的授权特性。</param>
	/// <exception cref="AuthenticationException">无法解析 <see cref="UserPrincipal"/> 或用户未通过身份验证时抛出。</exception>
	/// <exception cref="UnauthorizedAccessException">用户不满足 <see cref="AuthorizeAttribute.Policy"/> 或不属于 <see cref="AuthorizeAttribute.Roles"/> 中的任一角色时抛出。</exception>
	/// <exception cref="InvalidOperationException">声明了策略但容器中未注册 <see cref="IAuthorizationService"/> 时抛出（失败关闭）。</exception>
	/// <remarks>
	/// <see cref="AuthorizeAttribute.AuthenticationSchemes"/> 描述的是上游认证方案，由宿主认证中间件负责；
	/// 进入应用服务时用户已完成认证，因此这里不重复评估。
	/// </remarks>
	private void Authorize(AuthorizeAttribute attribute)
	{
		using var scope = _scopeFactory.CreateScope();
		var user = scope.ServiceProvider.GetService<UserPrincipal>();

		if (user is not { IsAuthenticated: true })
		{
			throw new AuthenticationException();
		}

		if (!string.IsNullOrEmpty(attribute.Policy))
		{
			// 失败关闭：声明了策略却无法评估时抛异常，绝不能静默放行。
			var authorizationService = scope.ServiceProvider.GetService<IAuthorizationService>()
			                            ?? throw new InvalidOperationException($"An authorization policy '{attribute.Policy}' was declared, but {nameof(IAuthorizationService)} is not registered in the service container.");

			var principal = user.Claims ?? new ClaimsPrincipal(new ClaimsIdentity());
			var result = authorizationService.AuthorizeAsync(principal, attribute.Policy).GetAwaiter().GetResult();
			if (!result.Succeeded)
			{
				throw new UnauthorizedAccessException(Resources.IDS_UNAUTHORIZED);
			}
		}

		if (string.IsNullOrEmpty(attribute.Roles))
		{
			return;
		}

		var roles = attribute.Roles.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
		if (!user.IsInRoles(roles))
		{
			throw new UnauthorizedAccessException(Resources.IDS_UNAUTHORIZED);
		}
	}
}
