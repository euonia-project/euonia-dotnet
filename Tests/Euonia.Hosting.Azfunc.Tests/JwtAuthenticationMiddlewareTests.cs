using System.IdentityModel.Tokens.Jwt;
using System.Security.Authentication;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using Nerosoft.Euonia.Security;

namespace Nerosoft.Euonia.Hosting.Azfunc.Tests;

/// <summary>
/// 针对 JWT 认证中间件授权特性解析顺序的测试。
/// </summary>
/// <param name="authority">本地 OIDC 元数据服务，用于 Authority 模式的测试。</param>
public class JwtAuthenticationMiddlewareTests(TestOidcServer authority) : IClassFixture<TestOidcServer>
{
	/// <summary>
	/// 无授权特性的匿名函数携带过期令牌仍应放行。
	/// </summary>
	[Fact]
	public async Task NoAttributes_ExpiredToken_CallsNext()
	{
		var (nextCalled, _) = await InvokeAsync(nameof(AuthFunctions.NoAttributes), CreateToken(expired: true));

		Assert.True(nextCalled);
	}

	/// <summary>
	/// 显式 [AllowAnonymous] 函数携带过期令牌仍应放行。
	/// </summary>
	[Fact]
	public async Task ExplicitAnonymous_ExpiredToken_CallsNext()
	{
		var (nextCalled, _) = await InvokeAsync(nameof(AuthFunctions.ExplicitAnonymous), CreateToken(expired: true));

		Assert.True(nextCalled);
	}

	/// <summary>
	/// 匿名函数携带有效令牌时应设置 User。
	/// </summary>
	[Fact]
	public async Task NoAttributes_ValidToken_SetsUser()
	{
		var (nextCalled, httpContext) = await InvokeAsync(nameof(AuthFunctions.NoAttributes), CreateToken());

		Assert.True(nextCalled);
		Assert.True(httpContext.User.Identity?.IsAuthenticated);
	}

	/// <summary>
	/// 匿名函数不携带令牌时应放行且不设置认证身份。
	/// </summary>
	[Fact]
	public async Task NoAttributes_NoToken_CallsNext()
	{
		var (nextCalled, httpContext) = await InvokeAsync(nameof(AuthFunctions.NoAttributes), token: null);

		Assert.True(nextCalled);
		Assert.NotEqual(true, httpContext.User.Identity?.IsAuthenticated);
	}

	/// <summary>
	/// [Authorize] 函数携带过期令牌应拒绝（401 语义）。
	/// </summary>
	[Fact]
	public async Task Protected_ExpiredToken_Throws()
	{
		await Assert.ThrowsAsync<AuthenticationException>(() => InvokeAsync(nameof(AuthFunctions.Protected), CreateToken(expired: true)));
	}

	/// <summary>
	/// [Authorize] 函数不携带令牌应拒绝（401 语义）。
	/// </summary>
	[Fact]
	public async Task Protected_NoToken_Throws()
	{
		await Assert.ThrowsAsync<AuthenticationException>(() => InvokeAsync(nameof(AuthFunctions.Protected), token: null));
	}

	/// <summary>
	/// [Authorize] 函数携带有效令牌应放行。
	/// </summary>
	[Fact]
	public async Task Protected_ValidToken_CallsNext()
	{
		var (nextCalled, _) = await InvokeAsync(nameof(AuthFunctions.Protected), CreateToken());

		Assert.True(nextCalled);
	}

	/// <summary>
	/// 角色不足应拒绝（403 语义）。
	/// </summary>
	[Fact]
	public async Task AdminOnly_WrongRole_Throws()
	{
		await Assert.ThrowsAsync<UnauthorizedAccessException>(() => InvokeAsync(nameof(AuthFunctions.AdminOnly), CreateToken(role: "user")));
	}

	/// <summary>
	/// 角色满足应放行。
	/// </summary>
	[Fact]
	public async Task AdminOnly_AdminRole_CallsNext()
	{
		var (nextCalled, _) = await InvokeAsync(nameof(AuthFunctions.AdminOnly), CreateToken(role: "admin"));

		Assert.True(nextCalled);
	}

	/// <summary>
	/// Authority 模式下，使用发现文档中的 JWKS 公钥校验通过的令牌应放行。
	/// </summary>
	[Fact]
	public async Task Protected_AuthorityToken_ValidSignature_CallsNext()
	{
		var token = authority.CreateToken("test-audience");
		var (nextCalled, httpContext) = await InvokeAsync(nameof(AuthFunctions.Protected), token, CreateAuthorityOptions());

		Assert.True(nextCalled);
		Assert.True(httpContext.User.Identity?.IsAuthenticated);
	}

	/// <summary>
	/// Authority 模式下，匿名函数携带有效令牌应设置 User。
	/// </summary>
	[Fact]
	public async Task NoAttributes_AuthorityToken_SetsUser()
	{
		var token = authority.CreateToken("test-audience");
		var (nextCalled, httpContext) = await InvokeAsync(nameof(AuthFunctions.NoAttributes), token, CreateAuthorityOptions());

		Assert.True(nextCalled);
		Assert.True(httpContext.User.Identity?.IsAuthenticated);
	}

	/// <summary>
	/// Authority 模式下，受众不匹配的令牌应被拒绝。
	/// </summary>
	[Fact]
	public async Task Protected_AuthorityToken_WrongAudience_Throws()
	{
		var token = authority.CreateToken("other-audience");

		await Assert.ThrowsAsync<AuthenticationException>(() => InvokeAsync(nameof(AuthFunctions.Protected), token, CreateAuthorityOptions()));
	}

	/// <summary>
	/// Authority 模式下，过期令牌应被拒绝。
	/// </summary>
	[Fact]
	public async Task Protected_AuthorityToken_Expired_Throws()
	{
		var token = authority.CreateToken("test-audience", expired: true);

		await Assert.ThrowsAsync<AuthenticationException>(() => InvokeAsync(nameof(AuthFunctions.Protected), token, CreateAuthorityOptions()));
	}

	/// <summary>
	/// 声明 [RequiresPermission] 的函数未携带令牌应被拒绝（认证失败）。
	/// </summary>
	[Fact]
	public async Task Permission_NoToken_ThrowsAuthenticationException()
	{
		await Assert.ThrowsAsync<AuthenticationException>(() => InvokeAsync(nameof(PermissionFunctions.Single), token: null, functionType: typeof(PermissionFunctions)));
	}

	/// <summary>
	/// 持有任一所需权限码时应放行。
	/// </summary>
	[Fact]
	public async Task Permission_Granted_CallsNext()
	{
		var (nextCalled, _) = await InvokeAsync(nameof(PermissionFunctions.Single), CreateToken(), configureServices: services => services.AddSingleton<IPermissionChecker>(new StubPermissionChecker("orders.read")), functionType: typeof(PermissionFunctions));

		Assert.True(nextCalled);
	}

	/// <summary>
	/// 未持有任何所需权限码时应拒绝（403 语义）。
	/// </summary>
	[Fact]
	public async Task Permission_Denied_ThrowsForbidden()
	{
		var exception = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => InvokeAsync(nameof(PermissionFunctions.Single), CreateToken(), configureServices: services => services.AddSingleton<IPermissionChecker>(new StubPermissionChecker("other.permission")), functionType: typeof(PermissionFunctions)));

		Assert.Contains("orders.read", exception.Message, StringComparison.Ordinal);
	}

	/// <summary>
	/// 单个特性内的多个权限码为“任一满足”。
	/// </summary>
	[Fact]
	public async Task Permission_AnyOfMultiple_OneHeld_CallsNext()
	{
		var (nextCalled, _) = await InvokeAsync(nameof(PermissionFunctions.AnyOf), CreateToken(), configureServices: services => services.AddSingleton<IPermissionChecker>(new StubPermissionChecker("orders.export")), functionType: typeof(PermissionFunctions));

		Assert.True(nextCalled);
	}

	/// <summary>
	/// 多个权限特性（含重复标注与类+方法）为“同时满足”：只满足其中一个应拒绝。
	/// </summary>
	[Fact]
	public async Task Permission_MultipleRequirements_PartialGrant_ThrowsForbidden()
	{
		await Assert.ThrowsAsync<UnauthorizedAccessException>(() => InvokeAsync(nameof(PermissionFunctions.MultipleRequirements), CreateToken(), configureServices: services => services.AddSingleton<IPermissionChecker>(new StubPermissionChecker("orders.read")), functionType: typeof(PermissionFunctions)));
	}

	/// <summary>
	/// 类级与方法级权限同时满足时放行。
	/// </summary>
	[Fact]
	public async Task Permission_ClassAndMethod_BothHeld_CallsNext()
	{
		var (nextCalled, _) = await InvokeAsync(nameof(ClassLevelPermissionFunctions.PlusMethod), CreateToken(), configureServices: services => services.AddSingleton<IPermissionChecker>(new StubPermissionChecker("orders.read", "orders.write")), functionType: typeof(ClassLevelPermissionFunctions));

		Assert.True(nextCalled);
	}

	/// <summary>
	/// 类级权限未满足时即使方法级满足也应拒绝。
	/// </summary>
	[Fact]
	public async Task Permission_ClassAndMethod_ClassGrantMissing_ThrowsForbidden()
	{
		await Assert.ThrowsAsync<UnauthorizedAccessException>(() => InvokeAsync(nameof(ClassLevelPermissionFunctions.PlusMethod), CreateToken(), configureServices: services => services.AddSingleton<IPermissionChecker>(new StubPermissionChecker("orders.write")), functionType: typeof(ClassLevelPermissionFunctions)));
	}

	/// <summary>
	/// [AllowAnonymous] 优先于 [RequiresPermission]（与 Webapi 行为一致）。
	/// </summary>
	[Fact]
	public async Task Permission_AllowAnonymous_BypassesPermission()
	{
		var (nextCalled, _) = await InvokeAsync(nameof(PermissionFunctions.AnonymousWithPermission), token: null, functionType: typeof(PermissionFunctions));

		Assert.True(nextCalled);
	}

	/// <summary>
	/// 声明权限要求但未注册 IPermissionChecker 时应 fail closed，而不是静默放行。
	/// </summary>
	[Fact]
	public async Task Permission_NoCheckerRegistered_ThrowsInvalidOperation()
	{
		await Assert.ThrowsAsync<InvalidOperationException>(() => InvokeAsync(nameof(PermissionFunctions.Single), CreateToken(), functionType: typeof(PermissionFunctions)));
	}

	/// <summary>
	/// 其它基于策略的授权特性仍应被显式拒绝。
	/// </summary>
	[Fact]
	public async Task CustomPolicy_StillRejected()
	{
		await Assert.ThrowsAsync<UnauthorizedAccessException>(() => InvokeAsync(nameof(PermissionFunctions.CustomPolicy), CreateToken(), functionType: typeof(PermissionFunctions)));
	}

	/// <summary>
	/// 真实注册的 SubjectPermissionChecker 应能读取已认证用户：中间件在解析检查器前临时桥接 HttpContext，结束后恢复访问器。
	/// </summary>
	[Fact]
	public async Task Permission_ScopedChecker_ReadsAuthenticatedUserThroughHttpContextBridge()
	{
		IHttpContextAccessor? accessor = null;
		var resolver = new StaticScopeSubjectResolver("orders.read");
		var (nextCalled, _) = await InvokeAsync(
			nameof(PermissionFunctions.Single),
			CreateToken(),
			configureServices: services => services
				.AddFunctionsSecurity(options => options.NoModels())
				.AddSingleton<IScopeSubjectResolver>(resolver),
			functionType: typeof(PermissionFunctions),
			captureServices: provider =>
			{
				accessor = provider.GetRequiredService<IHttpContextAccessor>();
				Assert.Null(accessor.HttpContext);
			});

		Assert.True(nextCalled);
		Assert.NotNull(accessor);
		Assert.Null(accessor.HttpContext);
	}

	private JwtAuthenticationOptions CreateAuthorityOptions()
	{
		return new JwtAuthenticationOptions
		{
			Authority = authority.Address,
			RequireHttpsMetadata = false,
			Audience = "test-audience",
			NameClaimType = JwtRegisteredClaimNames.Name,
			RoleClaimType = "role"
		};
	}

	private static async Task<(bool NextCalled, DefaultHttpContext HttpContext)> InvokeAsync(
		string methodName,
		string? token,
		JwtAuthenticationOptions? jwtAuthentication = null,
		Action<IServiceCollection>? configureServices = null,
		Type? functionType = null,
		Action<IServiceProvider>? captureServices = null)
	{
		var options = new EuoniaFunctionsOptions
		{
			JwtAuthentication = jwtAuthentication ?? CreateJwtOptions()
		};
		var collection = new ServiceCollection().AddSingleton(options);
		configureServices?.Invoke(collection);
		var services = collection.BuildServiceProvider();
		captureServices?.Invoke(services);

		var httpContext = new DefaultHttpContext();

		if (token is not null)
		{
			httpContext.Request.Headers.Authorization = "Bearer " + token;
		}

		var targetType = functionType ?? typeof(AuthFunctions);
		var definition = TestFunctionContext.CreateDefinition(
			"TestFunction",
			targetType.FullName + "." + methodName,
			targetType.Assembly.Location);
		var context = TestFunctionContext.Create(httpContext, services, definition);
		var middleware = new JwtAuthenticationMiddleware(NullLogger<JwtAuthenticationMiddleware>.Instance);

		var nextCalled = false;
		await middleware.Invoke(context, _ =>
		{
			nextCalled = true;
			return Task.CompletedTask;
		});

		return (nextCalled, httpContext);
	}

	private static JwtAuthenticationOptions CreateJwtOptions()
	{
		return new JwtAuthenticationOptions
		{
			SigningKey = "0123456789abcdef0123456789abcdef",
			Issuer = ["test-issuer"],
			Audience = "test-audience",
			NameClaimType = JwtRegisteredClaimNames.Name,
			RoleClaimType = "role"
		};
	}

	private static string CreateToken(bool expired = false, string role = "admin")
	{
		var options = CreateJwtOptions();
		var credentials = new SigningCredentials(
			new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.SigningKey)),
			SecurityAlgorithms.HmacSha256);

		var now = DateTime.UtcNow;
		var descriptor = new SecurityTokenDescriptor
		{
			Issuer = options.Issuer!.First(),
			Audience = options.Audience,
			Subject = new ClaimsIdentity(
			[
				new Claim(JwtRegisteredClaimNames.Sub, "user-1"),
				new Claim(JwtRegisteredClaimNames.Name, "user-1"),
				new Claim("role", role)
			]),
			NotBefore = now.AddMinutes(-30),
			IssuedAt = now.AddMinutes(-30),
			Expires = expired ? now.AddMinutes(-10) : now.AddMinutes(5),
			SigningCredentials = credentials
		};

		return new JwtSecurityTokenHandler().CreateEncodedJwt(descriptor);
	}

	private sealed class AuthFunctions
	{
		[AllowAnonymous]
		public void ExplicitAnonymous()
		{
		}

		public void NoAttributes()
		{
		}

		[Authorize]
		public void Protected()
		{
		}

		[Authorize(Roles = "admin")]
		public void AdminOnly()
		{
		}
	}

	private sealed class PermissionFunctions
	{
		[RequiresPermission("orders.read")]
		public void Single()
		{
		}

		[RequiresPermission("orders.read", "orders.export")]
		public void AnyOf()
		{
		}

		[RequiresPermission("orders.read")]
		[RequiresPermission("orders.write")]
		public void MultipleRequirements()
		{
		}

		[AllowAnonymous]
		[RequiresPermission("orders.read")]
		public void AnonymousWithPermission()
		{
		}

		[Authorize(Policy = "custom-policy")]
		public void CustomPolicy()
		{
		}
	}

	[RequiresPermission("orders.read")]
	private sealed class ClassLevelPermissionFunctions
	{
		public void Implicit()
		{
		}

		[RequiresPermission("orders.write")]
		public void PlusMethod()
		{
		}
	}

	private sealed class StubPermissionChecker(params string[] granted) : IPermissionChecker
	{
		public bool IsGranted(string permission) => granted.Contains(permission, StringComparer.Ordinal);

		public bool IsInRole(string role) => false;

		public ValueTask<bool> IsGrantedAsync(string permission, CancellationToken cancellationToken = default) => ValueTask.FromResult(IsGranted(permission));

		public ValueTask EnsureResolvedAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
	}

	private sealed class StaticScopeSubjectResolver(string code) : IScopeSubjectResolver
	{
		public ValueTask<ScopeSubjectSet> ResolveAsync(ClaimsPrincipal? user, CancellationToken cancellationToken = default)
		{
			return ValueTask.FromResult(ScopeSubjectSet.CreateBuilder().AddCode(code).Build());
		}
	}
}
