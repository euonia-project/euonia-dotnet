using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Nerosoft.Euonia.Modularity;

namespace Nerosoft.Euonia.Hosting.Azfunc.Tests;

/// <summary>
/// 针对 <see cref="HostExtensions.InitializeApplication"/> 的测试。
/// </summary>
public class HostExtensionsTests
{
	/// <summary>
	/// 初始化应触发模块初始化；重复调用幂等；宿主停止时执行模块关闭生命周期。
	/// </summary>
	[Fact]
	public async Task InitializeApplication_InitializesOnceAndWiresShutdownLifecycle()
	{
		using var host = new HostBuilder()
		                  .ConfigureServices((_, services) => services.AddModularityApplication<HostExtensionsTestModule>())
		                  .Build();

		var module = host.Services.GetRequiredService<HostExtensionsTestModule>();

		Assert.Same(host, host.InitializeApplication());
		host.InitializeApplication();

		Assert.Equal(1, module.InitializationCount);

		await host.StartAsync(TestContext.Current.CancellationToken);
		await host.StopAsync(TestContext.Current.CancellationToken);

		Assert.Equal(1, module.ShutdownCount);
	}

	/// <summary>
	/// 未注册 Euonia 模块化应用时应快速失败。
	/// </summary>
	[Fact]
	public void InitializeApplication_WithoutModularity_Throws()
	{
		using var host = new HostBuilder().Build();

		Assert.Throws<InvalidOperationException>(() => host.InitializeApplication());
	}
}

/// <summary>
/// 测试用模块，记录初始化和关闭次数。
/// </summary>
public class HostExtensionsTestModule : ModuleContextBase
{
	/// <summary>
	/// 获取初始化次数。
	/// </summary>
	public int InitializationCount { get; private set; }

	/// <summary>
	/// 获取关闭次数。
	/// </summary>
	public int ShutdownCount { get; private set; }

	/// <inheritdoc />
	public override void OnApplicationInitialization(ApplicationInitializationContext context)
	{
		InitializationCount++;
	}

	/// <inheritdoc />
	public override void OnApplicationShutdown(ApplicationShutdownContext context)
	{
		ShutdownCount++;
	}
}
