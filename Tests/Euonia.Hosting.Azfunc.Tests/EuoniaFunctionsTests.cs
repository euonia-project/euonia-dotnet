using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Nerosoft.Euonia.Hosting.Azfunc;
using Nerosoft.Euonia.Hosting.RateLimiting;
using Nerosoft.Euonia.Security;

namespace Nerosoft.Euonia.Hosting.Azfunc.Tests;

/// <summary>
/// 针对 Azure Functions 宿主选项、注册与函数基类的测试。
/// </summary>
public class EuoniaFunctionsTests
{
	/// <summary>
	/// 默认选项不应启用可选的 JWT 认证与函数级限流。
	/// </summary>
	[Fact]
	public void Options_Defaults_DoNotEnableOptionalFeatures()
	{
		var options = new EuoniaFunctionsOptions();

		Assert.Null(options.JwtAuthentication);
		Assert.Null(options.RateLimiting);
		Assert.Null(options.RateLimitPartitionKeySelector);
	}

	/// <summary>
	/// 非法的限流配置应在注册时失败。
	/// </summary>
	[Fact]
	public void AddFunctions_InvalidRateLimiting_Throws()
	{
		var services = new ServiceCollection();

		Assert.Throws<ArgumentOutOfRangeException>(() =>
			services.AddFunctions(options => options.RateLimiting = new DualWindowRateLimiterOptions
			{
				MinutePermitLimit = 0
			}));
	}

	/// <summary>
	/// 注册后应能解析选项与 HTTP 上下文访问器。
	/// </summary>
	[Fact]
	public void AddFunctions_RegistersOptionsAndHttpContextAccessor()
	{
		var services = new ServiceCollection();

		services.AddFunctions();

		using var provider = services.BuildServiceProvider();

		Assert.NotNull(provider.GetRequiredService<EuoniaFunctionsOptions>());
		Assert.NotNull(provider.GetRequiredService<IHttpContextAccessor>());
	}

	/// <summary>
	/// <see cref="FunctionBase{T}.ExecuteAsync{TResult}(Func{Task{TResult}})"/> 应把结果包装为 200 对象结果。
	/// </summary>
	[Fact]
	public async Task ExecuteAsync_WrapsResultInOkObjectResult()
	{
		var function = new TestFunction();
		var result = await function.InvokeAsync(() => Task.FromResult(42));

		var objectResult = Assert.IsType<OkObjectResult>(result);
		Assert.Equal(42, objectResult.Value);
	}

	/// <summary>
	/// <see cref="FunctionBase{T}.Ok(object)"/> 应返回对象结果。
	/// </summary>
	[Fact]
	public void Ok_ReturnsObjectResult()
	{
		var function = new TestFunction();
		var result = function.InvokeOk("value");

		var objectResult = Assert.IsType<OkObjectResult>(result);
		Assert.Equal("value", objectResult.Value);
	}

	/// <summary>
	/// 注册函数宿主时应从 HTTP 上下文构建用户主体。
	/// </summary>
	[Fact]
	public void AddFunctions_RegistersUserPrincipalFromHttpContext()
	{
		var httpContext = new DefaultHttpContext
		{
			User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(UserClaimTypes.Subject, "user-1")], "Bearer"))
		};
		var services = new ServiceCollection();
		services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = httpContext });

		services.AddFunctions();

		using var provider = services.BuildServiceProvider();

		Assert.Equal("user-1", provider.GetRequiredService<UserPrincipal>().UserId);
	}

	/// <summary>
	/// 启用权限体系后应能解析 <see cref="IPermissionChecker"/>。
	/// </summary>
	[Fact]
	public void AddFunctionsSecurity_RegistersPermissionChecker()
	{
		var services = new ServiceCollection();

		services.AddFunctionsSecurity(options => options.NoModels());

		using var provider = services.BuildServiceProvider();

		Assert.NotNull(provider.GetRequiredService<IPermissionChecker>());
	}

	/// <summary>
	/// 启用 JWT 但未配置签名密钥且没有 Authority 时应失败。
	/// </summary>
	[Fact]
	public void AddFunctions_JwtWithoutSigningKey_Throws()
	{
		var services = new ServiceCollection();

		Assert.ThrowsAny<ArgumentException>(() =>
			services.AddFunctions(options => options.JwtAuthentication = new JwtAuthenticationOptions()));
	}

	/// <summary>
	/// 配置 Authority 时不再要求对称签名密钥。
	/// </summary>
	[Fact]
	public void AddFunctions_JwtWithAuthority_DoesNotRequireSigningKey()
	{
		var services = new ServiceCollection();

		services.AddFunctions(options => options.JwtAuthentication = new JwtAuthenticationOptions
		{
			Authority = "https://identity.example.com",
			Audience = "test-audience"
		});

		using var provider = services.BuildServiceProvider();
		var options = provider.GetRequiredService<EuoniaFunctionsOptions>();

		Assert.Equal("https://identity.example.com", options.JwtAuthentication!.Authority);
	}

	/// <summary>
	/// Authority 不是绝对地址时应失败。
	/// </summary>
	[Fact]
	public void AddFunctions_JwtWithInvalidAuthority_Throws()
	{
		var services = new ServiceCollection();

		Assert.Throws<ArgumentException>(() =>
			services.AddFunctions(options => options.JwtAuthentication = new JwtAuthenticationOptions
			{
				Authority = "not-a-url",
				Audience = "test-audience"
			}));
	}

	/// <summary>
	/// 启用 JWT 且要求受众校验但未配置受众时应失败。
	/// </summary>
	[Fact]
	public void AddFunctions_JwtWithoutAudience_Throws()
	{
		var services = new ServiceCollection();

		Assert.Throws<ArgumentException>(() =>
			services.AddFunctions(options => options.JwtAuthentication = new JwtAuthenticationOptions
			{
				SigningKey = "0123456789abcdef0123456789abcdef",
				Issuer = ["issuer"]
			}));
	}

	/// <summary>
	/// 有效令牌应通过校验并保留角色声明。
	/// </summary>
	[Fact]
	public async Task JwtTokenValidator_ValidToken_ReturnsPrincipal()
	{
		var options = CreateJwtOptions();
		var token = CreateToken(options, "user-1");

		var principal = await JwtTokenValidator.ValidateAsync(token, options);

		Assert.True(principal.Identity?.IsAuthenticated);
		Assert.Equal("user-1", principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value);
		Assert.True(principal.IsInRole("admin"));
	}

	/// <summary>
	/// 签名不匹配的令牌应被拒绝。
	/// </summary>
	[Fact]
	public async Task JwtTokenValidator_InvalidSignature_Throws()
	{
		var options = CreateJwtOptions();
		var token = CreateToken(options, "user-1");
		options.SigningKey = "ffffffffffffffffffffffffffffffff";

		await Assert.ThrowsAsync<AuthenticationException>(() => JwtTokenValidator.ValidateAsync(token, options));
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

	private static string CreateToken(JwtAuthenticationOptions options, string userId)
	{
		var credentials = new SigningCredentials(
			new SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(options.SigningKey)),
			SecurityAlgorithms.HmacSha256);

		var descriptor = new SecurityTokenDescriptor
		{
			Issuer = options.Issuer!.First(),
			Audience = options.Audience,
			Subject = new ClaimsIdentity(
			[
				new Claim(JwtRegisteredClaimNames.Sub, userId),
				new Claim(JwtRegisteredClaimNames.Name, userId),
				new Claim("role", "admin")
			]),
			Expires = DateTime.UtcNow.AddMinutes(5),
			SigningCredentials = credentials
		};

		return new JwtSecurityTokenHandler().CreateEncodedJwt(descriptor);
	}

	/// <summary>
	/// 应按程序集路径与入口点解析函数方法。
	/// </summary>
	[Fact]
	public void FunctionMethodResolver_ResolvesEntryPoint()
	{
		var method = FunctionMethodResolver.Resolve(
			typeof(EuoniaFunctionsTests).Assembly.Location,
			typeof(EuoniaFunctionsTests).FullName + "." + nameof(Marker));

		Assert.NotNull(method);
		Assert.Equal(nameof(Marker), method.Name);
	}

	/// <summary>
	/// 供入口点解析测试使用。
	/// </summary>
	public static void Marker()
	{
	}

	private sealed class TestFunction() : FunctionBase<TestFunction>(NullLoggerFactory.Instance)
	{
		public Task<IActionResult> InvokeAsync(Func<Task<int>> action)
		{
			return ExecuteAsync(action);
		}

		public IActionResult InvokeOk(object? value)
		{
			return Ok(value);
		}
	}
}
