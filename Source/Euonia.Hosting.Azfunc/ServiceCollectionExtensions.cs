using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nerosoft.Euonia.Hosting.Azfunc;
using Nerosoft.Euonia.Security;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// 为 <see cref="IServiceCollection"/> 提供 Azure Functions 宿主注册扩展。
/// </summary>
public static class ServiceCollectionExtensions
{
	/// <param name="services">服务集合。</param>
	extension(IServiceCollection services)
	{
		/// <summary>
		/// 注册 Azure Functions 宿主选项与 HTTP 上下文访问器。
		/// </summary>
		/// <param name="configure">可选的宿主配置回调。</param>
		/// <returns>传入的服务集合，以便链式调用。</returns>
		public IServiceCollection AddFunctions(Action<EuoniaFunctionsOptions>? configure = null)
		{
			var options = new EuoniaFunctionsOptions();
			configure?.Invoke(options);
			options.RateLimiting?.Validate();
			ValidateJwt(options);

			services.TryAddSingleton(options);
			services.AddHttpContextAccessor();
			services.AddFunctionsSecurity();

			return services;
		}

		/// <summary>
		/// 注册当前请求的 <see cref="ClaimsPrincipal"/> 与 <see cref="UserPrincipal"/>；可选地启用权限体系。
		/// </summary>
		/// <param name="configurePermissions">
		/// 权限体系配置回调；为 <c>null</c> 时只注册用户主体，不注册 <see cref="IPermissionChecker"/>。
		/// 仅需控制器的权限声明、没有权限模型时可传 <c>options =&gt; options.NoModels()</c>。
		/// </param>
		/// <returns>传入的服务集合，以便链式调用。</returns>
		public IServiceCollection AddFunctionsSecurity(Action<PermissionOptions>? configurePermissions = null)
		{
			ArgumentNullException.ThrowIfNull(services);

			services.AddHttpContextAccessor();
			services.TryAddScoped(provider => provider.GetRequiredService<IHttpContextAccessor>().HttpContext?.User
											   ?? new ClaimsPrincipal(new ClaimsIdentity()));
			services.AddUserPrincipal(provider => new UserPrincipal(provider.GetRequiredService<ClaimsPrincipal>()));

			if (configurePermissions is not null)
			{
				services.AddPermission(configurePermissions);
			}

			return services;
		}

		private static void ValidateJwt(EuoniaFunctionsOptions options)
		{
			if (options.JwtAuthentication == null)
			{
				return;
			}

			var jwt = options.JwtAuthentication;

			if (string.IsNullOrWhiteSpace(jwt.Authority))
			{
				// 对称密钥模式：必须提供签名密钥。
				ArgumentException.ThrowIfNullOrWhiteSpace(jwt.SigningKey);
			}
			else if (!Uri.TryCreate(jwt.Authority, UriKind.Absolute, out var authority)
			         || (authority.Scheme != Uri.UriSchemeHttps && authority.Scheme != Uri.UriSchemeHttp))
			{
				throw new ArgumentException(Resources.IDS_AUTHORITY_MUST_BE_ABSOLUTE_HTTP_URI, nameof(options));
			}

			// Authority 模式下颁发者来自发现文档；其余情况启用颁发者校验时必须显式配置。
			if (jwt.ValidateIssuer
			    && string.IsNullOrWhiteSpace(jwt.Authority)
			    && (jwt.Issuer is null || !jwt.Issuer.Any()))
			{
				throw new ArgumentException(Resources.IDS_ISSUER_REQUIRED, nameof(options));
			}

			if (jwt.ValidateAudience
			    && string.IsNullOrWhiteSpace(jwt.Audience))
			{
				throw new ArgumentException(Resources.IDS_AUDIENCE_REQUIRED, nameof(options));
			}
		}
	}
}
