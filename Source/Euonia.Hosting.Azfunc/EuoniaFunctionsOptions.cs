using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Nerosoft.Euonia.Hosting.RateLimiting;

namespace Nerosoft.Euonia.Hosting.Azfunc;

/// <summary>
/// Azure Functions 宿主的配置选项。
/// </summary>
public sealed class EuoniaFunctionsOptions
{
	/// <summary>
	/// 获取或设置 JWT 认证选项；
	/// </summary>
	public JwtAuthenticationOptions? JwtAuthentication { get; set; }

	/// <summary>
	/// 获取或设置函数级限流配置；
	/// </summary>
	public DualWindowRateLimiterOptions? RateLimiting { get; set; }

	/// <summary>
	/// 获取或设置限流分区键选择器；默认使用客户端 IP，缺失时使用 <c>unknown</c>。
	/// </summary>
	public Func<HttpContext, string>? RateLimitPartitionKeySelector { get; set; }
}
