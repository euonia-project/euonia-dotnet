using System.Globalization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Net.Http.Headers;
using Nerosoft.Euonia.Hosting;
using Nerosoft.Euonia.Modularity;

namespace Microsoft.AspNetCore.Builder;

/// <summary>
/// 为 <see cref="IApplicationBuilder"/> 提供 Euonia Hosting 相关的中间件与应用初始化扩展。
/// </summary>
public static class ApplicationBuilderExtensions
{
	/// <summary>
	/// 定义基于 <see cref="IApplicationBuilder"/> 的扩展成员块。
	/// </summary>
	/// <param name="app">当前应用构建器实例。</param>
	extension(IApplicationBuilder app)
	{
		/// <summary>
		/// 根据请求头 <c>Accept-Language</c> 设置当前线程的区域性。
		/// </summary>
		/// <returns>当前 <see cref="IApplicationBuilder"/> 实例，用于链式调用。</returns>
		public IApplicationBuilder UseCulture()
		{
			app.Use(async (context, next) =>
			{
				var originalCulture = CultureInfo.CurrentCulture;
				var originalUiCulture = CultureInfo.CurrentUICulture;

				// Accept-Language 通常是带 q 权重的列表（如 "en-US,en;q=0.9"），
				// 整体传给 GetCultureInfo 会抛 CultureNotFoundException；这里只取权重最高的语言标签。
				if (context.Request.Headers.TryGetValue(HeaderNames.AcceptLanguage, out var values)
				    && StringWithQualityHeaderValue.TryParseList(values, out var languages))
				{
					var language = languages.OrderByDescending(value => value.Quality ?? 1.0).FirstOrDefault();
					if (language?.Value.Value is { } cultureName)
					{
						try
						{
							var culture = CultureInfo.GetCultureInfo(cultureName);
							CultureInfo.CurrentCulture = culture;
							CultureInfo.CurrentUICulture = culture;
						}
						catch (CultureNotFoundException)
						{
							// 未安装的区域设置回退到服务器默认区域性。
						}
					}
				}

				try
				{
					await next();
				}
				finally
				{
					// CurrentCulture 是 AsyncLocal 流式的，不还原会污染同一线程上的后续请求。
					CultureInfo.CurrentCulture = originalCulture;
					CultureInfo.CurrentUICulture = originalUiCulture;
				}
			});
			return app;
		}

		/// <summary>
		/// 使用指定认证方案对当前请求执行认证，并在成功后设置 <see cref="Microsoft.AspNetCore.Http.HttpContext.User"/>。
		/// </summary>
		/// <param name="schema">要使用的认证方案名称，默认使用 JWT Bearer 方案。</param>
		/// <returns>当前 <see cref="IApplicationBuilder"/> 实例，用于链式调用。</returns>
		public IApplicationBuilder UseJwt(string schema = JwtBearerDefaults.AuthenticationScheme)
		{
			return app.Use(async (context, next) =>
			{
				if (context.User.Identity?.IsAuthenticated != true)
				{
					var result = await context.AuthenticateAsync(schema);
					if (result.Succeeded && result.Principal != null)
					{
						context.User = result.Principal;
					}
				}

				await next();
			});
		}

		/// <summary>
		/// 为每个请求创建并设置默认的请求上下文访问器内容。
		/// </summary>
		/// <returns>当前 <see cref="IApplicationBuilder"/> 实例，用于链式调用。</returns>
		public IApplicationBuilder UseDefaultRequestContextAccessor()
		{
			return app.Use(async (httpContext, next) =>
			{
				var accessor = httpContext.RequestServices.GetService<DefaultRequestContextAccessor>();
				var previous = accessor?.Context;
				try
				{
					if (accessor is not null)
					{
						accessor.Context = RequestContext.From(httpContext);
					}

					await next();
				}
				finally
				{
					// 与 Azfunc 中间件一致：恢复进入管道前的 AsyncLocal 值，避免请求上下文跨执行流残留。
					if (accessor is not null)
					{
						accessor.Context = previous;
					}
				}
			});
		}

		/// <summary>
		/// 初始化 Euonia 应用，并注册应用生命周期回调。
		/// </summary>
		public void InitializeApplication()
		{
			app.ApplicationServices.GetRequiredService<ObjectAccessor<IApplicationBuilder>>().Value = app;
			var application = app.ApplicationServices.GetRequiredService<IApplicationWithServiceProvider>();
			var applicationLifetime = app.ApplicationServices.GetRequiredService<IHostApplicationLifetime>();

			applicationLifetime.ApplicationStopping.Register(application.Shutdown);

			applicationLifetime.ApplicationStopped.Register(application.Dispose);

			application.Initialize(app.ApplicationServices);
		}
	}
}