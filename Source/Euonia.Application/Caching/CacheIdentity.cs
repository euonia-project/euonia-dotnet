using System.Security.Claims;
using Nerosoft.Euonia.Modularity;
using Nerosoft.Euonia.Security;

namespace Nerosoft.Euonia.Application;

/// <summary>
/// 解析缓存/幂等键所需的调用方身份（租户 + 用户）。
/// </summary>
/// <remarks>
/// 缓存与幂等存储通常是进程级或分布式共享的：键里不带身份会让不同用户/租户
/// 互相读取对方的结果，或让一个用户的幂等键静默屏蔽另一个用户的执行。
/// </remarks>
internal static class CacheIdentity
{
    /// <summary>
    /// 显式声明共享时使用的身份片段。
    /// </summary>
    internal const string SHARED = "shared";

    /// <summary>
    /// 解析当前调用方的身份片段；无法确定时返回 <c>anonymous</c>。
    /// </summary>
    /// <param name="provider">当前请求的服务提供程序。</param>
    /// <returns>形如 <c>{tenant}:{user}</c> 的稳定片段。</returns>
    internal static string Resolve(IServiceProvider provider)
    {
        if (provider.GetService(typeof(UserPrincipal)) is UserPrincipal user)
        {
            return Compose(user.Tenant, user.UserId);
        }

        if (provider.GetService(typeof(IRequestContextAccessor)) is IRequestContextAccessor accessor)
        {
            var principal = accessor.Context?.User;
            if (principal != null)
            {
                var userId = principal.FindFirst(UserClaimTypes.Subject)?.Value
                             ?? principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                var tenant = principal.FindFirst(UserClaimTypes.Tenant)?.Value;
                return Compose(tenant, userId);
            }
        }

        return "anonymous";
    }

    private static string Compose(string? tenant, string? user)
    {
        return $"{tenant ?? "-"}:{user ?? "-"}";
    }
}
