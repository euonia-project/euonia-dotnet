# Euonia.Hosting.Azfunc

Azure Functions 隔离工作进程宿主包，依赖 `Euonia.Hosting`，提供函数基类、请求追踪、统一异常响应、JWT 认证、HTTP 请求上下文中转、Security 体系与双窗口流控。

> 目标框架为 `net10.0`；Azure Functions Worker 当前不作为 net11 目标发布。

## 安装

```bash
dotnet add package Euonia.Hosting.Azfunc
```

## 快速开始

```csharp
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Nerosoft.Euonia.Hosting.Azfunc;

var builder = FunctionsApplication.CreateBuilder(args);

builder.ConfigureFunctionsWebApplication();
builder.Services.AddFunctions();

builder.UseMiddleware<RequestTraceMiddleware>();
builder.UseMiddleware<ExceptionHandlingMiddleware>();
builder.UseMiddleware<JwtAuthenticationMiddleware>();
builder.UseMiddleware<HttpContextAccessorMiddleware>();

// 仅在配置 RateLimiting 后注册：
// builder.UseMiddleware<RateLimitingMiddleware>();

var host = builder.Build();

// 使用 Euonia.Modularity 时，初始化模块并接好宿主停止时的关闭与释放生命周期：
host.InitializeApplication();

await host.RunAsync();
```

推荐顺序为请求追踪 → 异常处理 → JWT 认证 → HTTP 上下文桥接 → 限流：

- 追踪中间件靠前，确保正常与异常响应都带追踪标识。
- 异常中间件需要尽量靠外，才能捕获认证、限流与函数执行异常。
- JWT 认证先于上下文桥接，确保后续 `ClaimsPrincipal` / `UserPrincipal` 基于已认证用户创建。
- `RateLimitingMiddleware` 仅在配置 `RateLimiting` 后注册；当前实现不能安全地在该选项为 `null` 时处理 HTTP 请求。

## 选项

`EuoniaFunctionsOptions` 当前只有以下三个属性，原 `Enable*` 开关已全部移除。

| 属性 | 默认值 | 说明 |
|---|---|---|
| `JwtAuthentication` | `null` | 赋值 `JwtAuthenticationOptions` 后启用 JWT 校验；未赋值时认证中间件直接放行 |
| `RateLimiting` | `null` | 赋值 `DualWindowRateLimiterOptions` 后配置函数级限流 |
| `RateLimitPartitionKeySelector` | `null` | 自定义限流分区键；为空时回退到连接远程 IP，仍缺失则使用 `"unknown"` |

`AddFunctions()` 会注册选项、`IHttpContextAccessor`、`ClaimsPrincipal` 与 `UserPrincipal`，并校验 JWT 和限流配置；它不会自动注册任何函数中间件。

后续 JWT 与限流配置应合并到快速开始中的 `AddFunctions` 回调，不要重复调用 `AddFunctions()`。

## JWT 认证

配置 JWT 支持两种模式。

对称密钥（本地自签令牌）：

```csharp
using Microsoft.AspNetCore.Authentication;

builder.Services.AddFunctions(options =>
{
    options.JwtAuthentication = new JwtAuthenticationOptions
    {
        SigningKey = "replace-with-a-strong-secret-at-least-32-bytes",
        Issuer = ["https://identity.example.com"],
        Audience = "orders-api"
    };
});
```

OIDC 发现 + JWKS（如 IdentityServer、Entra ID 等）：

```csharp
builder.Services.AddFunctions(options =>
{
    options.JwtAuthentication = new JwtAuthenticationOptions
    {
        Authority = "https://identity.example.com",
        RequireHttpsMetadata = true,
        Audience = "orders-api"
    };
});
```

注册时会校验：

- 未配置 `Authority` 时，`SigningKey` 必须非空白；配置 `Authority` 后使用 JWKS 公钥，无需签名密钥。
- `ValidateIssuer` 默认为 `true`：配置 `Authority` 时颁发者取自发现文档，否则 `Issuer` 必须非空。
- `ValidateAudience` 默认为 `true`，此时 `Audience` 必须非空白。

令牌校验固定开启签名与生命周期校验，要求包含 `exp`，时钟偏差为 `1 分钟`。
`Authority` 模式的元数据（发现文档与 JWKS）按 authority 缓存并支持密钥轮换，
`RequireHttpsMetadata` 控制是否只允许通过 HTTPS 拉取元数据（生产环境应为 `true`）。
Azfunc 的认证中间件目前不使用 `Scheme` 与 `UsePolicy`。

受保护函数使用 `[Authorize]` / `[AllowAnonymous]`：

```csharp
using Microsoft.AspNetCore.Authorization;
using Microsoft.Azure.Functions.Worker;

[Function("GetOrders")]
[Authorize(Roles = "admin,operator")]
public Task<IActionResult> Run(...)
```

行为说明：

- 未配置 `JwtAuthentication` 时，中间件完全放行，也不会执行 `[Authorize]`。
- 有 `[Authorize]` 的受保护函数严格认证；无令牌或无效令牌返回 401，角色不匹配返回 403。
- 无 `[Authorize]` 或具有 `[AllowAnonymous]` 的函数采用尽力认证：有效令牌会设置用户，无效或过期令牌会被忽略并继续执行。
- `[RequiresPermission]`（权限策略特性）在认证通过后通过 `IPermissionChecker` 判定，不满足返回 403；其它非空 `[Authorize(Policy = ...)]` 仍会被显式拒绝并返回 403。
- 同一特性的角色列表为“任一匹配”，函数与类型上的多个 `[Authorize]` 特性为“全部满足”。
- 启用 JWT 后，入口方法无法解析或同名方法存在重载时会拒绝执行，不会猜测授权特性。

## Security 体系

`AddFunctions()` 已注册当前请求的用户主体。需要 `IPermissionChecker` 时，再传入权限配置：

```csharp
builder.Services.AddFunctionsSecurity(options =>
{
    // 无权限模型/声明时：
    options.NoModels();

    // 有权限模型时改用：
    // options.Scan(typeof(Program).Assembly);
});
```

不传配置回调时，只注册用户主体，不注册 `IPermissionChecker`。使用权限码时，宿主仍需注册 `IScopeSubjectResolver`；本包不提供默认授权数据源。

### 声明式权限（`[RequiresPermission]`）

配置 JWT 认证与权限体系后，可像 Webapi 一样在函数类或函数方法上直接标注所需权限码：

```csharp
using Microsoft.AspNetCore.Authorization;

[RequiresPermission(PermissionCode.ExchangeManage)]
public sealed class ExchangeFunctions(ILoggerFactory loggerFactory)
    : FunctionBase<ExchangeFunctions>(loggerFactory)
{
    [Function("manage-exchange")]
    public Task<IActionResult> Manage([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "api/manage/exchange")] HttpRequest request)
    {
        return ExecuteAsync(() => Task.FromResult("ok"));
    }
}
```

行为说明：

- 由 `JwtAuthenticationMiddleware` 在认证与角色检查之后判定，因而需要配置 `EuoniaFunctionsOptions.JwtAuthentication` 并调用 `AddFunctionsSecurity(options => ...)`；未注册 `IPermissionChecker` 时抛出 `InvalidOperationException`（fail closed，不会静默忽略）。
- 认证失败返回 401；权限不满足抛出 `UnauthorizedAccessException`，由 `ExceptionHandlingMiddleware` 映射为 403。
- 单个特性内多个权限码为“任一满足”；多个特性（包括函数类与函数方法同时标注）为“同时满足”。
- `[AllowAnonymous]` 优先于 `[RequiresPermission]` 放行，与 Webapi 的授权语义一致。
- 与 `[Authorize]` 一致，仅对 HTTP 触发函数生效；非 HTTP 触发器不执行该判定。

仍可在函数方法内显式判定权限；未授权时可直接调用 `EnsureGrantedAsync`，它抛出 `ForbiddenException`，由 `ExceptionHandlingMiddleware` 映射为 403：

```csharp
public sealed class OrdersFunction(IPermissionChecker permissions, ILoggerFactory loggerFactory)
    : FunctionBase<OrdersFunction>(loggerFactory)
{
    public async Task<IActionResult> Run(HttpRequest request)
    {
        await permissions.EnsureGrantedAsync("orders.read", request.HttpContext.RequestAborted);

        return await ExecuteAsync(() => Task.FromResult(new[] { "order-1" }));
    }
}
```

`EnsureGrantedAsync` 定义在 `Euonia.Core` 的 `Nerosoft.Euonia.Security` 命名空间，不依赖 HTTP 类型，也可传入 `CancellationToken` 使用。

注册 `HttpContextAccessorMiddleware` 后，可解析的 `UserPrincipal` 还会写入 `FunctionContext.Items["User"]`。

## 请求追踪与 HTTP 上下文

`RequestTraceMiddleware` 仅处理 HTTP 请求，追踪标识按以下顺序取得：

1. `Activity.Current?.TraceId`
2. `HttpContext.TraceIdentifier`
3. 新生成的 `Guid`（`"N"` 格式）

标识会同时写入响应头 `x-request-trace-id`、`HttpContext.TraceIdentifier` 与 `FunctionContext.Items["RequestTraceId"]`。不需要追踪时，不注册该中间件即可。

`HttpContextAccessorMiddleware` 将函数 HTTP 上下文写入 `IHttpContextAccessor`；如果宿主已注册 `DefaultRequestContextAccessor`，还会同步创建 `RequestContext`。请求结束后会恢复之前的上下文，避免污染后续 timer、queue 等非 HTTP 触发器。

## 异常处理

`ExceptionHandlingMiddleware` 复用 `Euonia.Hosting` 的异常映射，并输出：

```json
{
  "status": 500,
  "message": "服务器内部错误，请稍后重试",
  "details": null
}
```

主要规则：

- `ArgumentException` 与验证异常映射为 400，认证失败为 401，禁止访问为 403，未实现为 501，超时为 504，其余异常通常为 500。
- `BusinessException` 优先使用 `StatusCode` 属性，其次使用类型上的 `HttpStatusCodeAttribute`，都未提供时映射为 400；`Details` 会一并写入响应明细。
- `HttpStatusException` 与带 `HttpStatusCodeAttribute` 的异常可使用自定义状态码。
- 聚合异常与 `TargetInvocationException` 会解包；验证异常可附带 `details`。
- 非 Development 环境下，5xx 对外返回通用消息并清空 `details`；Development 保留原始消息与明细。
- 无 HTTP 上下文、响应已开始或请求已中止时重新抛出异常，不尝试写入错误响应。

## 流控

先配置限流，再注册中间件：

```csharp
using Nerosoft.Euonia.Hosting.RateLimiting;

builder.Services.AddFunctions(options =>
{
    options.RateLimiting = new DualWindowRateLimiterOptions
    {
        MinutePermitLimit = 5,
        HourPermitLimit = 10
    };
});

builder.UseMiddleware<RateLimitingMiddleware>();
```

`DualWindowRateLimiterOptions` 的默认值：

| 属性 | 默认值 |
|---|---|
| `MinutePermitLimit` | `5` |
| `MinuteWindow` | `1 分钟` |
| `HourPermitLimit` | `10` |
| `HourWindow` | `1 小时` |
| `QueueLimit` | `0` |
| `AutoReplenishment` | `true` |

限流按“函数名 + 分区键”计数。默认分区键读取 `HttpContext.Connection.RemoteIpAddress`，不解析代理转发头；自定义选择器返回空白时仍会回退到连接 IP 或 `"unknown"`。

反向代理场景可自定义分区键：

```csharp
using Microsoft.AspNetCore.Http;

options.RateLimitPartitionKeySelector = context => context.GetRemoteIpAddress() ?? "unknown";
```

`GetRemoteIpAddress()` 会读取代理请求头，只应在可信代理正确设置这些头时使用。

超限时返回 HTTP 429、`Retry-After` 与 JSON：

```json
{
  "code": 429,
  "message": "请求过于频繁，请稍后重试",
  "retryAfterSeconds": 10
}
```

分钟与小时任一窗口超限都会拒绝请求。中间件使用 `AttemptAcquire()`，不会等待 `QueueLimit` 指定的队列；`AutoReplenishment = false` 时会在请求到达时惰性补充计数。限流状态保存在进程内，不是分布式限流。

## 函数基类

```csharp
public sealed class OrdersFunction(ILoggerFactory loggerFactory)
    : FunctionBase<OrdersFunction>(loggerFactory)
{
    [Function("GetOrders")]
    public Task<IActionResult> Run([HttpTrigger(AuthorizationLevel.Anonymous, "get")] HttpRequestData request)
    {
        return ExecuteAsync(() => Task.FromResult(new[] { "order-1" }));
    }
}
```

`ExecuteAsync(Func<Task<TResult>>)` 返回 HTTP 200 对象结果，`ExecuteAsync(Func<Task>)` 返回无内容的 HTTP 200。基类不捕获异常，异常处理依赖 `ExceptionHandlingMiddleware`。

## HTTP 请求参数绑定

Azure Functions 原生绑定不支持枚举、复杂类型查询模型等 MVC 语义，`HttpRequestExtensions` 提供与 Webapi 一致的读取规则：

```csharp
using Nerosoft.Euonia.Hosting.Azfunc;

public async Task<IActionResult> Search(HttpRequest request)
{
    var page = request.QueryValue("page", 1);              // 缺失或为空时使用默认值
    var keyword = request.QueryValue<string?>("keyword");  // 可选，缺失返回 null
    var id = request.QueryRequired<Guid>("id");            // 必填，缺失或非法抛 400
    var roles = request.QueryValues<int>("roles");         // 重复键与逗号分隔均支持
    var filter = request.QueryModel<SearchFilter>();       // 复杂类型按属性名绑定
    var routeId = request.RouteValue<int>("id");           // 必填路由参数
    var fileName = request.HeaderValue("X-File-Name");     // 可选请求头
    var body = await request.ReadBodyAsync<CreateOrderRequest>(); // JSON 请求体
    var raw = await request.ReadBodyTextAsync();           // 原始文本请求体
}
```

语义约定：

- 解析失败或必填参数缺失时抛出 `HttpStatusException`（400），由 `ExceptionHandlingMiddleware` 输出统一错误响应。
- 标量解析使用不变文化：支持枚举、`Guid`、`DateTime`（`RoundtripKind`，保留 UTC/本地种类）、`DateTimeOffset`、`DateOnly`、`TimeOnly`、`TimeSpan`、`Uri`、布尔（含 `1`/`0`）与数值类型。
- `ReadBodyAsync<T>`：非 JSON 的 `Content-Type` 返回 415；空请求体（含 chunked 空 body）、非法 JSON 或解析为 `null` 时，可空值类型（`Nullable<T>`）返回默认值，其余类型返回 400。反序列化使用 MVC 配置的 `JsonOptions`，未注册 MVC 时使用 Web 默认选项。
- `QueryModel<T>` 只绑定顶层公共可写属性，不处理嵌套类型、数据注解校验与特性重命名。

## 模块化应用初始化

使用 `Euonia.Modularity` 时，在构建宿主后、运行前调用 `host.InitializeApplication()`：

```csharp
using Nerosoft.Euonia.Hosting.Azfunc;

var host = builder.Build();
host.InitializeApplication();
await host.RunAsync();
```

该扩展初始化模块，并在 `IHostApplicationLifetime.ApplicationStopping` 时调用模块关闭、`ApplicationStopped` 时释放应用；对同一宿主重复调用是幂等的。

## 变更与迁移

- `AddEuoniaFunctions` 已更名为 `AddFunctions`，`AddEuoniaFunctionsSecurity` 已更名为 `AddFunctionsSecurity`。
- `UseEuoniaFunctions()` 已移除；改为使用 `FunctionsApplication` 的 `UseMiddleware<T>()` 显式注册。
- `EnableExceptionHandling`、`EnableHttpContext`、`EnableRequestTrace`、`EnableJwtAuthentication` 与 `EnableRateLimiting` 已移除。
- JWT 与限流是否生效由对应选项是否赋值决定；追踪、异常、上下文桥接等中间件是否生效由是否注册决定。
- `RateLimitingMiddleware` 当前必须在 `RateLimiting` 已配置后才可注册。

## 边界

- 依赖 `Euonia.Hosting`，复用其用户主体、权限与流控基础设施；不直接依赖 `Euonia.Security`。
- 启用 JWT 后自行校验令牌并执行 `[Authorize]` 角色规则与 `[RequiresPermission]` 权限判定；其它非空 `[Authorize(Policy = ...)]` 仍被显式拒绝。
- 不自动注册函数中间件，也不包含函数扫描容器；模块化应用由 `HostExtensions.InitializeApplication` 显式初始化。
- 请求追踪、HTTP 上下文桥接与限流仅处理 HTTP 请求；非 HTTP 触发器直接跳过。
- 异常中间件无法处理非 HTTP 触发器或已开始的响应，而是重新抛出异常。
- 不注册功能管理或 Application Insights。
