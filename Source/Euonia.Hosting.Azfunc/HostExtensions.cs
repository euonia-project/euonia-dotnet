using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Nerosoft.Euonia.Modularity;

namespace Nerosoft.Euonia.Hosting.Azfunc;

/// <summary>
/// 为 Azure Functions 宿主（<see cref="IHost"/>）提供 Euonia 应用初始化扩展。
/// </summary>
public static class HostExtensions
{
	/// <summary>
	/// 记录已完成初始化的宿主，保证重复调用幂等，且不阻止宿主被回收。
	/// </summary>
	private static readonly ConditionalWeakTable<IHost, InitializationState> Initializations = new();

	/// <summary>
	/// 定义基于 <see cref="IHost"/> 的扩展成员块。
	/// </summary>
	/// <param name="host">当前宿主实例。</param>
	extension(IHost host)
	{
		/// <summary>
		/// 初始化 Euonia 模块化应用，并注册宿主停止时的关闭与释放回调。
		/// </summary>
		/// <returns>当前宿主实例，便于链式调用。</returns>
		/// <remarks>
		/// 与 Webapi 的 <c>IApplicationBuilder.InitializeApplication</c> 保持一致：
		/// 在宿主停止时调用 <see cref="IApplicationWithServiceProvider.Shutdown"/>，停止完成后调用 <see cref="IDisposable.Dispose"/>，
		/// 使模块的关闭生命周期正常执行。对同一宿主重复调用不会重复初始化。
		/// </remarks>
		/// <exception cref="ArgumentNullException">当 <paramref name="host"/> 为 <see langword="null"/> 时抛出。</exception>
		/// <exception cref="InvalidOperationException">容器中未注册 <see cref="IApplicationWithServiceProvider"/> 时抛出。</exception>
		public IHost InitializeApplication()
		{
			ArgumentNullException.ThrowIfNull(host);

			Initializations.GetValue(host, static instance => InitializeCore(instance));
			return host;
		}
	}

	private static InitializationState InitializeCore(IHost host)
	{
		var application = host.Services.GetRequiredService<IApplicationWithServiceProvider>();
		var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();

		application.Initialize(host.Services);

		lifetime.ApplicationStopping.Register(application.Shutdown);
		lifetime.ApplicationStopped.Register(application.Dispose);

		return new InitializationState();
	}

	private sealed class InitializationState;
}
