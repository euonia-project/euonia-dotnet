using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Authentication;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Nerosoft.Euonia.Hosting.Azfunc;

/// <summary>
/// 使用 <see cref="JwtAuthenticationOptions"/> 校验 JWT 并返回声明主体。
/// </summary>
/// <remarks>
/// 配置了 <see cref="JwtAuthenticationOptions.Authority"/> 时，从 OIDC 发现文档获取
/// 签发者与 JWKS 公钥（支持密钥轮换，元数据按 authority 缓存）；
/// 否则使用 <see cref="JwtAuthenticationOptions.SigningKey"/> 作为对称签名密钥。
/// </remarks>
internal static class JwtTokenValidator
{
	/// <summary>
	/// 按 authority 缓存的 OIDC 元数据管理器，避免每个请求都重新拉取发现文档与 JWKS。
	/// </summary>
	private static readonly ConcurrentDictionary<string, ConfigurationManager<OpenIdConnectConfiguration>> MetadataCache = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// 校验令牌；失败时抛出 <see cref="AuthenticationException"/>。
	/// </summary>
	/// <param name="token">JWT 字符串。</param>
	/// <param name="options">JWT 认证选项。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>校验通过的声明主体。</returns>
	/// <exception cref="AuthenticationException">令牌无效、过期或签名不匹配。</exception>
	public static async Task<ClaimsPrincipal> ValidateAsync(string token, JwtAuthenticationOptions options, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(token);
		ArgumentNullException.ThrowIfNull(options);

		var parameters = new TokenValidationParameters
		{
			NameClaimType = options.NameClaimType,
			RoleClaimType = options.RoleClaimType,
			ValidIssuers = options.Issuer,
			ValidateIssuer = options.ValidateIssuer,
			ValidateAudience = options.ValidateAudience,
			ValidAudience = options.Audience,
			ValidateIssuerSigningKey = true,
			ValidateLifetime = true,
			RequireExpirationTime = true,
			ClockSkew = TimeSpan.FromMinutes(1)
		};

		if (!string.IsNullOrWhiteSpace(options.Authority))
		{
			var configuration = await GetConfigurationAsync(options, cancellationToken);
			parameters.IssuerSigningKeys = configuration.SigningKeys;

			// 未显式配置颁发者时以发现文档的 issuer 为准。
			if (options.Issuer is null || !options.Issuer.Any())
			{
				parameters.ValidIssuers = [configuration.Issuer];
			}
		}
		else
		{
			var signingKey = Check.EnsureNotNull(options.SigningKey, static () => new InvalidOperationException(Resources.IDS_SIGNING_KEY_REQUIRED_WITHOUT_AUTHORITY));
			parameters.IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey));
		}

		try
		{
			// MapInboundClaims 默认为 true，会把 "role" 等短声明重映射为 WS-Fed 长 URI，
			// 而 RoleClaimType 默认是短名 "role" → IsInRole 永远为 false。必须关闭映射。
			return new JwtSecurityTokenHandler { MapInboundClaims = false }.ValidateToken(token, parameters, out _);
		}
		catch (Exception exception) when (exception is SecurityTokenException or ArgumentException)
		{
			throw new AuthenticationException(Resources.IDS_INVALID_ACCESS_TOKEN, exception);
		}
	}

	/// <summary>
	/// 获取指定 authority 的 OIDC 配置（发现文档 + JWKS），结果由
	/// <see cref="ConfigurationManager{T}"/> 缓存并按需刷新。
	/// </summary>
	/// <param name="options">JWT 认证选项。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>OIDC 配置。</returns>
	private static Task<OpenIdConnectConfiguration> GetConfigurationAsync(JwtAuthenticationOptions options, CancellationToken cancellationToken)
	{
		var authority = Check.EnsureNotNull(options.Authority, () => new InvalidOperationException(Resources.IDS_AUTHORITY_NOT_CONFIGURED)).TrimEnd('/');
		var manager = MetadataCache.GetOrAdd(authority, _ => new ConfigurationManager<OpenIdConnectConfiguration>(
			$"{authority}/.well-known/openid-configuration",
			new OpenIdConnectConfigurationRetriever(),
			new HttpDocumentRetriever { RequireHttps = options.RequireHttpsMetadata }));

		return manager.GetConfigurationAsync(cancellationToken);
	}
}
