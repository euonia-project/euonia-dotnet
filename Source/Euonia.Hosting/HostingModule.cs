using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nerosoft.Euonia.Execution;
using Nerosoft.Euonia.Modularity;

namespace Nerosoft.Euonia.Hosting;

/// <summary>
/// 用于配置托管环境的模块。
/// </summary>
public class HostingModule : ModuleContextBase
{
	/// <summary>
	/// 配置服务：注册请求上下文访问器、作用域转换、用户主体与应用程序构建器访问器。
	/// </summary>
	/// <param name="context">服务配置上下文。</param>
	public override void ConfigureServices(ServiceConfigurationContext context)
	{
		context.Services.TryAddSingleton<IExecutionContextAccessor, ExecutionContextAccessor>();
		context.Services.TryAddSingleton<IExecutionContextScopeFactory, ExecutionContextScopeFactory>();

		context.Services.TryAddScoped<DefaultRequestContextAccessor>();
		context.Services.TryAddScoped<DelegateRequestContextAccessor>(provider =>
		{
			// 请求流之外（如 broker 消费者回调）没有 HttpContext，返回 null 由访问器回退处理。
			return () => provider.GetService<IHttpContextAccessor>()?.HttpContext is { } httpContext
				              ? RequestContext.From(httpContext)
				              : null;
		});
		context.Services.AddScopeTransformation();
		context.Services.AddUserPrincipal();
		context.Services.AddObjectAccessor<IApplicationBuilder>();
	}

	/// <summary>
	/// 应用程序初始化完成后执行：把请求上下文安装到请求作用域。
	/// </summary>
	/// <param name="context">应用程序初始化上下文。</param>
	public override void OnApplicationInitialization(ApplicationInitializationContext context)
	{
		base.OnApplicationInitialization(context);
		// 非 Web 宿主（例如 Azfunc 的 InitializeApplication）不会设置 IApplicationBuilder，
		// 此时跳过请求上下文安装而不是让应用启动失败。
		var app = context.ServiceProvider.GetService<IObjectAccessor<IApplicationBuilder>>()?.Value;
		if (app == null)
		{
			return;
		}

		// 请求上下文安装到请求作用域的访问器实例；服务访问器已是作用域服务，无需额外绑定。
		app.UseDefaultRequestContextAccessor();
	}
}