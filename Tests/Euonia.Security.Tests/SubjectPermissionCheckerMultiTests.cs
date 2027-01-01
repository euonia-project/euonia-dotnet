using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;

namespace Nerosoft.Euonia.Security.Tests;

/// <summary>
/// 针对 <see cref="SubjectPermissionChecker"/> 多权限码检查的测试。
/// </summary>
public class SubjectPermissionCheckerMultiTests
{
	/// <summary>
	/// 同步多权限检查：任一持有即返回 <see langword="true"/>，全未持有或空集合返回 <see langword="false"/>。
	/// </summary>
	[Fact]
	public void IsGranted_Multiple_Should_ReturnTrue_WhenAnyHeld()
	{
		var provider = Build("order:update");
		var checker = provider.GetRequiredService<IPermissionChecker>();

		Assert.True(checker.IsGranted("order:archive", "order:update"));
		Assert.False(checker.IsGranted("order:archive", "order:delete"));
		Assert.False(checker.IsGranted());
	}

	/// <summary>
	/// 异步多权限检查：任一持有即返回 <see langword="true"/>，全未持有或空集合返回 <see langword="false"/>。
	/// </summary>
	[Fact]
	public async Task IsGrantedAsync_Multiple_Should_ReturnTrue_WhenAnyHeld()
	{
		var provider = Build("order:update");
		var checker = provider.GetRequiredService<IPermissionChecker>();

		Assert.True(await checker.IsGrantedAsync("order:archive", "order:update"));
		Assert.False(await checker.IsGrantedAsync("order:archive", "order:delete"));
		Assert.False(await checker.IsGrantedAsync());
	}

	/// <summary>
	/// 具体类型 <see cref="SubjectPermissionChecker"/> 上也能直接调用多权限重载。
	/// </summary>
	[Fact]
	public async Task ConcreteChecker_Should_ExposeMultipleOverloads()
	{
		var provider = Build("order:update");
		var checker = Assert.IsType<SubjectPermissionChecker>(provider.GetRequiredService<IPermissionChecker>());

		Assert.True(checker.IsGranted("order:archive", "order:update"));
		Assert.True(await checker.IsGrantedAsync("order:archive", "order:update"));
	}

	private static ServiceProvider Build(params string[] codes)
	{
		var services = new ServiceCollection();
		services.AddSingleton(User("dev"));
		services.AddSingleton<IScopeSubjectResolver>(new FixedSubjectResolver(codes));
		services.AddPermission(p => p.Scan(typeof(SubjectPermissionCheckerMultiTests).Assembly));

		return services.BuildServiceProvider().Warm();
	}

	private static UserPrincipal User(string userId)
	{
		var identity = new ClaimsIdentity(
			[new Claim(ClaimTypes.Name, userId)],
			"Bearer",
			ClaimTypes.Name,
			ClaimTypes.Role);

		return new UserPrincipal(new ClaimsPrincipal(identity));
	}
}
