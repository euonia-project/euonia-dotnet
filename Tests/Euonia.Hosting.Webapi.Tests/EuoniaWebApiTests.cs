using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Nerosoft.Euonia.Hosting.Webapi;

namespace Nerosoft.Euonia.Hosting.Webapi.Tests;

/// <summary>
/// 针对 Web API 异常响应的测试。
/// </summary>
public class EuoniaWebApiTests
{
	/// <summary>
	/// 参数异常应映射为 400，并写出统一 JSON 响应。
	/// </summary>
	[Fact]
	public async Task ExceptionHandler_MapsArgumentExceptionToBadRequest()
	{
		var handler = new ExceptionHandler(NullLogger<ExceptionHandler>.Instance);
		var context = new DefaultHttpContext
		{
			Response = { Body = new MemoryStream() }
		};

		var handled = await handler.TryHandleAsync(context, new ArgumentException("bad"), TestContext.Current.CancellationToken);

		Assert.True(handled);
		Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);

		context.Response.Body.Position = 0;
		using var document = await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal(400, document.RootElement.GetProperty("status").GetInt32());
		Assert.Equal("bad", document.RootElement.GetProperty("message").GetString());
	}

	/// <summary>
	/// 业务异常应使用自身状态码与明细输出统一 JSON 响应。
	/// </summary>
	[Fact]
	public async Task ExceptionHandler_BusinessException_UsesStatusCodeAndDetails()
	{
		var handler = new ExceptionHandler(NullLogger<ExceptionHandler>.Instance);
		var context = new DefaultHttpContext
		{
			Response = { Body = new MemoryStream() }
		};
		var exception = new BusinessException("ORDER_OUT_OF_STOCK", "库存不足")
		                .WithStatusCode(HttpStatusCode.Conflict)
		                .WithDetails("sku", "A-1");

		var handled = await handler.TryHandleAsync(context, exception, TestContext.Current.CancellationToken);

		Assert.True(handled);
		Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);

		context.Response.Body.Position = 0;
		using var document = await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal(409, document.RootElement.GetProperty("status").GetInt32());
		Assert.Equal("库存不足", document.RootElement.GetProperty("message").GetString());
		Assert.Equal("A-1", document.RootElement.GetProperty("details").GetProperty("sku")[0].GetString());
	}

	/// <summary>
	/// 500 响应不应包含原始异常消息，仅返回通用提示。
	/// </summary>
	[Fact]
	public async Task ExceptionHandler_ServerError_ReturnsGenericMessage()
	{
		var originalCulture = CultureInfo.CurrentUICulture;
		CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
		try
		{
			var handler = new ExceptionHandler(NullLogger<ExceptionHandler>.Instance);
			var context = new DefaultHttpContext
			{
				Response = { Body = new MemoryStream() }
			};

			var handled = await handler.TryHandleAsync(context, new InvalidOperationException("数据库连接字符串泄露"), TestContext.Current.CancellationToken);

			Assert.True(handled);
			Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);

			context.Response.Body.Position = 0;
			using var document = await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
			Assert.Equal(500, document.RootElement.GetProperty("status").GetInt32());
			var message = document.RootElement.GetProperty("message").GetString();
			Assert.NotNull(message);
			Assert.Equal("服务器内部错误，请稍后重试。", message);
			Assert.DoesNotContain("数据库连接字符串泄露", message);
		}
		finally
		{
			CultureInfo.CurrentUICulture = originalCulture;
		}
	}

	/// <summary>
	/// Development 环境下 500 响应应保留原始异常消息便于调试。
	/// </summary>
	[Fact]
	public async Task ExceptionHandler_ServerError_Development_ReturnsOriginalMessage()
	{
		var services = new ServiceCollection();
		services.AddSingleton<IHostEnvironment>(new TestHostEnvironment("Development"));
		var handler = new ExceptionHandler(NullLogger<ExceptionHandler>.Instance);
		var context = new DefaultHttpContext
		{
			Response = { Body = new MemoryStream() },
			RequestServices = services.BuildServiceProvider()
		};

		await handler.TryHandleAsync(context, new InvalidOperationException("调试详情"), TestContext.Current.CancellationToken);

		context.Response.Body.Position = 0;
		using var document = await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal("调试详情", document.RootElement.GetProperty("message").GetString());
	}

	/// <summary>
	/// 客户端已中止时不应写响应，直接返回未处理。
	/// </summary>
	[Fact]
	public async Task ExceptionHandler_RequestAborted_SkipsResponse()
	{
		var handler = new ExceptionHandler(NullLogger<ExceptionHandler>.Instance);
		using var cts = new CancellationTokenSource();
		cts.Cancel();
		var context = new DefaultHttpContext
		{
			Response = { Body = new MemoryStream() },
			RequestAborted = cts.Token
		};

		var handled = await handler.TryHandleAsync(context, new InvalidOperationException("不应输出"), TestContext.Current.CancellationToken);

		Assert.False(handled);
		Assert.Equal(0, context.Response.Body.Length);
		Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
	}

	private sealed class TestHostEnvironment(string environmentName) : IHostEnvironment
	{
		public string EnvironmentName { get; set; } = environmentName;

		public string ApplicationName { get; set; } = "Euonia.Hosting.Webapi.Tests";

		public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

		public IFileProvider ContentRootFileProvider { get; set; } = null!;
	}
}
