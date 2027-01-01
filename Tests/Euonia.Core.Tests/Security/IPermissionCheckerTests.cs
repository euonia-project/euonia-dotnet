using Nerosoft.Euonia.Security;

namespace Nerosoft.Euonia.Core.Tests.Security;

/// <summary>
/// 针对 <see cref="IPermissionChecker"/> 多权限码默认实现的测试。
/// </summary>
public class IPermissionCheckerTests
{
	/// <summary>
	/// 多个权限码任一持有即返回 <see langword="true"/>。
	/// </summary>
	[Fact]
	public void IsGranted_Multiple_AnyGranted_ReturnsTrue()
	{
		IPermissionChecker checker = new StubPermissionChecker("orders:read");
		Assert.True(checker.IsGranted("orders:delete", "orders:read"));
	}

	/// <summary>
	/// 多个权限码一个都没持有时返回 <see langword="false"/>。
	/// </summary>
	[Fact]
	public void IsGranted_Multiple_NoneGranted_ReturnsFalse()
	{
		IPermissionChecker checker = new StubPermissionChecker("orders:read");
		Assert.False(checker.IsGranted("orders:delete", "orders:update"));
	}

	/// <summary>
	/// 空集合没有任何可满足的权限码，按 OR 语义返回 <see langword="false"/>。
	/// </summary>
	[Fact]
	public void IsGranted_Empty_ReturnsFalse()
	{
		IPermissionChecker checker = new StubPermissionChecker("orders:read");
		Assert.False(checker.IsGranted());
	}

	/// <summary>
	/// 权限码集合为 <see langword="null"/> 时抛出 <see cref="ArgumentNullException"/>。
	/// </summary>
	[Fact]
	public void IsGranted_NullPermissions_Throws()
	{
		IPermissionChecker checker = new StubPermissionChecker("orders:read");
		Assert.Throws<ArgumentNullException>(() => checker.IsGranted((string[])null!));
	}

	/// <summary>
	/// 首个权限码命中后短路，不再检查后续权限码。
	/// </summary>
	[Fact]
	public void IsGranted_Multiple_ShortCircuits()
	{
		IPermissionChecker checker = new StubPermissionChecker("orders:read");
		Assert.True(checker.IsGranted("orders:read", "orders:delete", "orders:update"));
		Assert.Equal(new[] { "orders:read" }, Assert.IsType<StubPermissionChecker>(checker).SyncChecks);
	}

	/// <summary>
	/// 异步多权限任一持有即返回 <see langword="true"/>。
	/// </summary>
	[Fact]
	public async Task IsGrantedAsync_Multiple_AnyGranted_ReturnsTrue()
	{
		IPermissionChecker checker = new StubPermissionChecker("orders:write");
		Assert.True(await checker.IsGrantedAsync("orders:read", "orders:write"));
	}

	/// <summary>
	/// 异步多权限一个都没持有时返回 <see langword="false"/>。
	/// </summary>
	[Fact]
	public async Task IsGrantedAsync_Multiple_NoneGranted_ReturnsFalse()
	{
		IPermissionChecker checker = new StubPermissionChecker("orders:read");
		Assert.False(await checker.IsGrantedAsync("orders:delete", "orders:update"));
	}

	/// <summary>
	/// 异步空集合没有任何可满足的权限码，返回 <see langword="false"/>。
	/// </summary>
	[Fact]
	public async Task IsGrantedAsync_Empty_ReturnsFalse()
	{
		IPermissionChecker checker = new StubPermissionChecker("orders:read");
		Assert.False(await checker.IsGrantedAsync());
	}

	/// <summary>
	/// 异步数组重载把取消令牌透传给检查器。
	/// </summary>
	[Fact]
	public async Task IsGrantedAsync_Multiple_PassesCancellationToken()
	{
		using var source = new CancellationTokenSource();
		var token = source.Token;
		var stub = new StubPermissionChecker("orders:write");
		var captured = CancellationToken.None;
		stub.OnCheck = t => captured = t;
		IPermissionChecker checker = stub;

		Assert.True(await checker.IsGrantedAsync(new[] { "orders:read", "orders:write" }, token));
		Assert.Equal(token, captured);
	}

	/// <summary>
	/// 异步多权限首个命中后短路，不再检查后续权限码。
	/// </summary>
	[Fact]
	public async Task IsGrantedAsync_Multiple_ShortCircuits()
	{
		IPermissionChecker checker = new StubPermissionChecker("orders:write");
		Assert.True(await checker.IsGrantedAsync("orders:write", "orders:delete"));
		Assert.Equal(new[] { "orders:write" }, Assert.IsType<StubPermissionChecker>(checker).AsyncChecks);
	}

	/// <summary>
	/// 异步权限码集合为 <see langword="null"/> 时抛出 <see cref="ArgumentNullException"/>。
	/// </summary>
	[Fact]
	public async Task IsGrantedAsync_NullPermissions_Throws()
	{
		IPermissionChecker checker = new StubPermissionChecker("orders:read");
		await Assert.ThrowsAsync<ArgumentNullException>(() => checker.IsGrantedAsync((string[])null!).AsTask());
	}

	private sealed class StubPermissionChecker(params string[] granted) : IPermissionChecker
	{
		public List<string> SyncChecks { get; } = [];

		public List<string> AsyncChecks { get; } = [];

		public Action<CancellationToken>? OnCheck { get; set; }

		public bool IsGranted(string permission)
		{
			SyncChecks.Add(permission);
			return granted.Contains(permission, StringComparer.Ordinal);
		}

		public bool IsInRole(string role) => false;

		public ValueTask<bool> IsGrantedAsync(string permission, CancellationToken cancellationToken = default)
		{
			AsyncChecks.Add(permission);
			OnCheck?.Invoke(cancellationToken);
			return ValueTask.FromResult(granted.Contains(permission, StringComparer.Ordinal));
		}

		public ValueTask EnsureResolvedAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
	}
}
