using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;

namespace Nerosoft.Euonia.Hosting.Azfunc.Tests;

/// <summary>
/// 本地 OIDC 元数据服务：提供发现文档与 JWKS，并使用同一 RSA 密钥签发测试令牌。
/// </summary>
/// <remarks>
/// 用于验证 <see cref="JwtTokenValidator"/> 在 <c>Authority</c> 模式下通过
/// OIDC 发现文档获取签名公钥的完整链路。
/// </remarks>
public sealed class TestOidcServer : IDisposable
{
	private const string KeyId = "test-key";

	private readonly HttpListener _listener = new();
	private readonly CancellationTokenSource _cancellation = new();
	private readonly RSA _rsa = RSA.Create(2048);

	/// <summary>
	/// 初始化本地 OIDC 服务，并在随机空闲端口上开始监听。
	/// </summary>
	public TestOidcServer()
	{
		using var probe = new TcpListener(IPAddress.Loopback, 0);
		probe.Start();
		var port = ((IPEndPoint)probe.LocalEndpoint).Port;
		probe.Stop();

		Address = $"http://127.0.0.1:{port}";
		_listener.Prefixes.Add(Address + "/");
		_listener.Start();
		_ = Task.Run(ServeAsync);
	}

	/// <summary>
	/// 获取服务的基址（即测试中的 authority 与 issuer）。
	/// </summary>
	public string Address { get; }

	/// <summary>
	/// 使用服务的 RSA 私钥签发一个 RS256 访问令牌。
	/// </summary>
	/// <param name="audience">令牌受众。</param>
	/// <param name="role">角色声明值。</param>
	/// <param name="expired">是否签发已过期的令牌。</param>
	/// <returns>JWT 字符串。</returns>
	public string CreateToken(string audience, string role = "admin", bool expired = false)
	{
		var credentials = new SigningCredentials(new RsaSecurityKey(_rsa) { KeyId = KeyId }, SecurityAlgorithms.RsaSha256);
		var now = DateTime.UtcNow;

		var descriptor = new SecurityTokenDescriptor
		{
			Issuer = Address,
			Audience = audience,
			TokenType = "at+jwt",
			Subject = new ClaimsIdentity(
			[
				new Claim(ClaimTypes.NameIdentifier, "user-1"),
				new Claim(ClaimTypes.Name, "user-1"),
				new Claim(ClaimTypes.Role, role)
			]),
			NotBefore = now.AddMinutes(-30),
			IssuedAt = now.AddMinutes(-30),
			Expires = expired ? now.AddMinutes(-10) : now.AddMinutes(5),
			SigningCredentials = credentials
		};

		return new JwtSecurityTokenHandler().CreateEncodedJwt(descriptor);
	}

	/// <inheritdoc/>
	public void Dispose()
	{
		_cancellation.Cancel();
		_listener.Close();
		_rsa.Dispose();
		_cancellation.Dispose();
	}

	private string DiscoveryDocument => JsonSerializer.Serialize(new
	{
		issuer = Address,
		jwks_uri = Address + "/jwks"
	});

	private string JwksDocument
	{
		get
		{
			var parameters = _rsa.ExportParameters(includePrivateParameters: false);
			return JsonSerializer.Serialize(new
			{
				keys = new[]
				{
					new
					{
						kty = "RSA",
						use = "sig",
						kid = KeyId,
						alg = "RS256",
						n = Base64UrlEncoder.Encode(parameters.Modulus),
						e = Base64UrlEncoder.Encode(parameters.Exponent)
					}
				}
			});
		}
	}

	private async Task ServeAsync()
	{
		while (!_cancellation.IsCancellationRequested)
		{
			HttpListenerContext context;
			try
			{
				context = await _listener.GetContextAsync();
			}
			catch
			{
				// 监听器关闭时结束循环。
				return;
			}

			var body = context.Request.Url?.AbsolutePath switch
			{
				"/.well-known/openid-configuration" => DiscoveryDocument,
				"/jwks" => JwksDocument,
				_ => null
			};

			context.Response.StatusCode = body is null ? (int)HttpStatusCode.NotFound : (int)HttpStatusCode.OK;
			context.Response.ContentType = "application/json";

			if (body is not null)
			{
				var bytes = Encoding.UTF8.GetBytes(body);
				await context.Response.OutputStream.WriteAsync(bytes);
			}

			context.Response.Close();
		}
	}
}
