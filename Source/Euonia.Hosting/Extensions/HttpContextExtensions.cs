namespace Microsoft.AspNetCore.Http;

/// <summary>
/// 提供 <see cref="HttpContext"/> 远程地址读取功能的扩展方法。
/// </summary>
public static class HttpContextExtensions
{
	/// <summary>
	/// 为 <see cref="HttpContext"/> 提供远程地址读取成员。
	/// </summary>
	/// <param name="context">当前 HTTP 请求的上下文。</param>
	extension(HttpContext context)
	{
		/// <summary>
		/// 按优先级从请求头或连接信息中获取当前请求的远程 IP 地址文本。
		/// </summary>
		/// <param name="keys">按优先级从高到低排列的请求头名称。未指定时使用内置代理请求头顺序。</param>
		/// <returns>首个非空白的请求头值；未找到时返回连接的远程 IP 地址；两者均不可用时返回 <c>null</c>。</returns>
		/// <remarks>
		/// 默认请求头顺序为 <c>X-Forwarded-For</c>、<c>x-client-ip</c>、<c>CF-Connecting-IP</c>、
		/// <c>X-Forwarded-Client-Ip</c>、<c>X-Real-IP</c> 和 <c>CLIENT-IP</c>。请求头值按原样返回，不进行 IP 格式校验。
		/// 当结果为 IPv6 回环地址 <c>::1</c> 时，将返回 <c>127.0.0.1</c>。
		/// </remarks>
		public string? GetRemoteIpAddress(params string[] keys)
		{
			var desired = keys.Length > 0 ? keys : ["X-Forwarded-For", "x-client-ip", "CF-Connecting-IP", "X-Forwarded-Client-Ip", "X-Real-IP", "CLIENT-IP"];

			var result = PriorityValueFinder.Find<string?>(queue =>
			{
				for (var i = 0; i < desired.Length; i++)
				{
					var index = i;
					queue.Enqueue(() => context.Request.Headers.TryGetValue(desired[index], out var headerValue) ? headerValue.ToString() : null, i);
				}
			}, value => !string.IsNullOrWhiteSpace(value), context.Connection.RemoteIpAddress?.ToString());

			if (string.Equals(result, "::1"))
			{
				result = "127.0.0.1";
			}

			return result;
		}
	}
}