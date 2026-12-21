using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Nerosoft.Euonia.Hosting.Azfunc;
using System.Text;

namespace Nerosoft.Euonia.Hosting.Azfunc.Tests;

/// <summary>
/// 针对 <see cref="HttpRequestExtensions"/> 的请求绑定测试。
/// </summary>
public class HttpRequestExtensionsTests
{
	/// <summary>
	/// 查询参数支持可选、默认值、必填与多值，非法值与缺失必填均返回 400。
	/// </summary>
	[Fact]
	public void QueryParameters_BindAndRejectInvalidValues()
	{
		var request = CreateRequest("?page=2&name=abc&roles=1&roles=2&tags=a,b&optional=&price=12.50&kind=Second&flag=1&when=2026-12-22T00%3A00%3A00Z&duration=01%3A30%3A00");

		Assert.Equal(2, request.QueryValue("page", 1));
		Assert.Null(request.QueryValue<string>("optional"));
		Assert.Equal("default", request.QueryValue("missing", "default"));
		Assert.Equal("abc", request.QueryRequired<string>("name"));
		Assert.Equal([1, 2], request.QueryValues<int>("roles"));
		Assert.Equal(["a", "b"], request.QueryValues<string>("tags"));
		Assert.Null(request.QueryValues<int>("missing"));
		Assert.Equal(12.5m, request.QueryValue<decimal?>("price"));
		Assert.Equal(SampleKind.Second, request.QueryValue<SampleKind?>("kind"));
		Assert.True(request.QueryValue<bool?>("flag"));
		Assert.Equal(new TimeSpan(1, 30, 0), request.QueryValue<TimeSpan?>("duration"));

		var when = request.QueryValue<DateTime?>("when");
		Assert.NotNull(when);
		Assert.Equal(DateTimeKind.Utc, when.Value.Kind);
		Assert.Equal(new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc), when.Value);

		var missing = Assert.Throws<HttpStatusException>(() => request.QueryRequired<string>("missing"));
		Assert.Equal(400, (int)missing.StatusCode);

		var invalid = Assert.Throws<HttpStatusException>(() => request.QueryValue<int?>("name"));
		Assert.Equal(400, (int)invalid.StatusCode);
	}

	/// <summary>
	/// 复杂类型查询模型按属性名绑定，跳过缺失或为空的属性，非法值返回 400。
	/// </summary>
	[Fact]
	public void QueryModel_BindsWritableProperties()
	{
		var request = CreateRequest("?Page=3&Name=abc&Optional=");

		var model = request.QueryModel<QueryModelSample>();

		Assert.Equal(3, model.Page);
		Assert.Equal("abc", model.Name);
		Assert.Null(model.Optional);
		Assert.Equal(1, model.Unchanged);

		var invalidRequest = CreateRequest("?Page=not-a-number");
		var exception = Assert.Throws<HttpStatusException>(() => invalidRequest.QueryModel<QueryModelSample>());
		Assert.Equal(400, (int)exception.StatusCode);
		Assert.Contains("Page", exception.Message, StringComparison.Ordinal);
	}

	/// <summary>
	/// 路由参数与请求头按名称读取，缺失的路由参数返回 400。
	/// </summary>
	[Fact]
	public void RouteAndHeader_ReadValues()
	{
		var request = CreateRequest();
		request.RouteValues["id"] = "42";
		request.Headers["X-File-Name"] = "report.txt";

		Assert.Equal(42, request.RouteValue<int>("id"));
		Assert.Equal("report.txt", request.HeaderValue("x-file-name"));
		Assert.Null(request.HeaderValue("X-Missing"));

		var missing = Assert.Throws<HttpStatusException>(() => request.RouteValue<int>("missing"));
		Assert.Equal(400, (int)missing.StatusCode);
	}

	/// <summary>
	/// JSON 请求体正常反序列化；非法 JSON、非 JSON 内容类型、空请求体分别返回对应状态码。
	/// </summary>
	[Fact]
	public async Task ReadBodyAsync_HandlesJsonErrorsAndEmptyBodies()
	{
		var request = CreateJsonRequest("{\"page\":5,\"name\":\"ok\"}");
		var body = await request.ReadBodyAsync<QueryModelSample>();
		Assert.Equal(5, body.Page);
		Assert.Equal("ok", body.Name);

		var invalidJson = CreateJsonRequest("{");
		var badRequest = await Assert.ThrowsAsync<HttpStatusException>(() => invalidJson.ReadBodyAsync<QueryModelSample>());
		Assert.Equal(400, (int)badRequest.StatusCode);

		var nonJson = CreateJsonRequest("{\"page\":1}");
		nonJson.ContentType = "text/plain";
		var unsupported = await Assert.ThrowsAsync<HttpStatusException>(() => nonJson.ReadBodyAsync<QueryModelSample>());
		Assert.Equal(415, (int)unsupported.StatusCode);

		var emptyRequired = new DefaultHttpContext().Request;
		emptyRequired.Body = new MemoryStream();
		emptyRequired.ContentLength = 0;
		var empty = await Assert.ThrowsAsync<HttpStatusException>(() => emptyRequired.ReadBodyAsync<QueryModelSample>());
		Assert.Equal(400, (int)empty.StatusCode);

		var emptyNullable = new DefaultHttpContext().Request;
		emptyNullable.Body = new MemoryStream();
		emptyNullable.ContentLength = 0;
		Assert.Null(await emptyNullable.ReadBodyAsync<int?>());
	}

	/// <summary>
	/// 分块传输的空请求体按空 body 处理，而不是 JSON 解析失败。
	/// </summary>
	[Fact]
	public async Task ReadBodyAsync_ChunkedEmptyBody_TreatedAsEmpty()
	{
		var nullableRequest = new DefaultHttpContext().Request;
		nullableRequest.Body = new MemoryStream();
		nullableRequest.ContentType = "application/json";
		Assert.Null(await nullableRequest.ReadBodyAsync<int?>());

		var requiredRequest = new DefaultHttpContext().Request;
		requiredRequest.Body = new MemoryStream();
		requiredRequest.ContentType = "application/json";
		var exception = await Assert.ThrowsAsync<HttpStatusException>(() => requiredRequest.ReadBodyAsync<QueryModelSample>());
		Assert.Equal(400, (int)exception.StatusCode);
	}

	/// <summary>
	/// 应用程序配置的 MVC JSON 选项应生效：属性名大小写不敏感。
	/// </summary>
	[Fact]
	public async Task ReadBodyAsync_UsesConfiguredJsonOptions()
	{
		var services = new ServiceCollection()
		               .AddSingleton<IOptions<JsonOptions>>(Options.Create(new JsonOptions()))
		               .BuildServiceProvider();
		var context = new DefaultHttpContext { RequestServices = services };
		context.Request.ContentType = "application/json";
		var bytes = Encoding.UTF8.GetBytes("{\"page\":7}");
		context.Request.Body = new MemoryStream(bytes);
		context.Request.ContentLength = bytes.Length;

		var body = await context.Request.ReadBodyAsync<QueryModelSample>();

		Assert.Equal(7, body.Page);
	}

	/// <summary>
	/// 原始文本请求体按原样读取。
	/// </summary>
	[Fact]
	public async Task ReadBodyTextAsync_ReturnsRawText()
	{
		var request = new DefaultHttpContext().Request;
		request.Body = new MemoryStream(Encoding.UTF8.GetBytes("raw payload"));

		Assert.Equal("raw payload", await request.ReadBodyTextAsync());
	}

	private static HttpRequest CreateRequest(string query = "")
	{
		var context = new DefaultHttpContext();
		context.Request.QueryString = new QueryString(query);
		return context.Request;
	}

	private static HttpRequest CreateJsonRequest(string json)
	{
		var context = new DefaultHttpContext();
		context.Request.ContentType = "application/json";
		var bytes = Encoding.UTF8.GetBytes(json);
		context.Request.Body = new MemoryStream(bytes);
		context.Request.ContentLength = bytes.Length;
		return context.Request;
	}

	private enum SampleKind
	{
		First,
		Second,
	}

	private sealed class QueryModelSample
	{
		public int Page { get; set; }

		public string? Name { get; set; }

		public int? Optional { get; set; }

		public int Unchanged { get; set; } = 1;
	}
}
