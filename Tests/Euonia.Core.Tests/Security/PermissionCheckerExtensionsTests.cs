using Nerosoft.Euonia.Security;

namespace Nerosoft.Euonia.Core.Tests.Security;

/// <summary>
/// 针对 <see cref="PermissionCheckerExtensions.EnsureGrantedAsync"/> 的测试。
/// </summary>
public class PermissionCheckerExtensionsTests
{
	/// <summary>
	/// 已授权时正常完成，且取消令牌透传给检查器。
	/// </summary>
	[Fact]
	public async Task EnsureGrantedAsync_Granted_CompletesAndPassesToken()
	{
		using var source = new CancellationTokenSource();
		var token = source.Token;
		var checker = new StubPermissionChecker(true);
		var captured = CancellationToken.None;
		checker.OnCheck = t => captured = t;

		await checker.EnsureGrantedAsync("orders:read", token);

		Assert.Equal(token, captured);
	}

	/// <summary>
	/// 未授权时抛出 <see cref="ForbiddenException"/> 并包含权限码，宿主映射为 403。
	/// </summary>
	[Fact]
	public async Task EnsureGrantedAsync_Denied_ThrowsForbiddenException()
	{
		var checker = new StubPermissionChecker(false);

		var exception = await Assert.ThrowsAsync<ForbiddenException>(() => checker.EnsureGrantedAsync("orders:write").AsTask());

		Assert.Contains("orders:write", exception.Message, StringComparison.Ordinal);
	}

	/// <summary>
	/// 检查器为空时应快速失败。
	/// </summary>
	[Fact]
	public async Task EnsureGrantedAsync_NullChecker_Throws()
	{
		IPermissionChecker checker = null!;

		await Assert.ThrowsAsync<ArgumentNullException>(() => checker.EnsureGrantedAsync("orders:read").AsTask());
	}

	private sealed class StubPermissionChecker(bool granted) : IPermissionChecker
	{
		public Action<CancellationToken>? OnCheck { get; set; }

		public bool IsGranted(string permission) => granted;

		public bool IsInRole(string role) => false;

		public ValueTask<bool> IsGrantedAsync(string permission, CancellationToken cancellationToken = default)
		{
			OnCheck?.Invoke(cancellationToken);
			return new ValueTask<bool>(granted);
		}

		public ValueTask EnsureResolvedAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
	}
}
