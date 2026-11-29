# Euonia.Hosting.Webapi

ASP.NET Core Web API 适配包，在 `Euonia.Hosting` 之上提供权限授权与双窗口限流。

控制器、统一异常处理、OpenAPI、健康检查、CORS、HTTPS 重定向与请求追踪由宿主使用 ASP.NET Core API 显式装配；本包不再提供 `AddEuoniaWebApi` / `UseEuoniaWebApi` 组合式入口。

- **目标框架**：`net10.0`、`net11.0`
- **NuGet 包**：`Euonia.Hosting.Webapi`

## 安装

```bash
dotnet add package Euonia.Hosting.Webapi
```

## 快速开始

```csharp
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Hosting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins("https://app.example.com")
          .AllowAnyHeader()
          .AllowAnyMethod()));

builder.Services.AddPermissionGuard(options => options.NoModels());
builder.Services.AddEuoniaRateLimiting();

var app = builder.Build();

app.UseHttpsRedirection();
app.UseRouting();
app.UseCors();
app.UseEuoniaRateLimiting();
app.UseAuthorization();

app.MapOpenApi();
app.MapControllers();
app.MapHealthChecks("/health");

app.Run();
```

如果使用 `Euonia.Hosting` 的 JWT 认证，请先调用 `AddJwtAuthentication(...)`，并在限流与授权之前调用 `app.UseAuthentication()`。

后续章节中的权限与流控注册片段应与快速开始中的调用合并，不要重复注册。

## 宿主装配

本包只注册权限与限流相关服务，不替宿主决定完整的 Web API 管道。

| 能力 | 当前接入方式 |
|---|---|
| 控制器 | `AddControllers()` / `MapControllers()` |
| 统一异常处理 | 应用实现并注册 `IExceptionHandler`，或使用自己的异常中间件，再调用 `UseExceptionHandler()` |
| OpenAPI | `AddOpenApi()` / `MapOpenApi()` |
| 健康检查 | `AddHealthChecks()` / `MapHealthChecks(path)` |
| CORS | `AddCors(...)` / `UseCors()` |
| HTTPS 重定向 | `UseHttpsRedirection()` |
| 请求追踪 | 由应用自定义中间件写入响应头 |

包内的 `ExceptionHandler` 与 `RequestTraceMiddleware` 均为内部实现，当前没有公开注册入口，也不会自动启用。

## 权限控制

权限授权需要显式注册：

```csharp
builder.Services.AddPermissionGuard(options => options.NoModels());
```

无参重载 `AddPermissionGuard()` 与上面的写法等价。`NoModels()` 表示显式声明没有权限模型或声明扫描范围，不会关闭 `[RequiresPermission]`。

存在权限模型时，可改为扫描程序集：

```csharp
builder.Services.AddPermissionGuard(options => options.Scan(typeof(OrdersController).Assembly));
```

控制器通过 `[RequiresPermission]` 声明权限码：

```csharp
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/orders")]
[RequiresPermission("orders.read")]
public sealed class OrdersController : ControllerBase
{
}
```

权限语义：

- `[RequiresPermission("orders.read", "orders.export")]` 表示持有任一权限码即可。
- 类与方法同时标注时，两组要求需要同时满足。
- 权限策略要求当前用户已通过认证。
- 权限码会裁剪首尾空白；空白、含 `|` 或使用保留前缀 `@` 的权限码会在构造时被拒绝。
- `AddPermissionGuard` 不注册认证方案，也不会自动安装 `UseAuthentication()` / `UseAuthorization()`。
- 使用权限码时，宿主仍需注册 `IScopeSubjectResolver`；本包不提供默认授权数据源。

## 流控

注册双窗口限流：

```csharp
builder.Services.AddEuoniaRateLimiting(options =>
{
    options.PolicyName = "euonia";
    options.DefaultLimiter.MinutePermitLimit = 5;
    options.DefaultLimiter.HourPermitLimit = 10;
});
```

在路由之后、端点执行之前启用中间件：

```csharp
app.UseRouting();
app.UseEuoniaRateLimiting();
app.UseAuthorization();
```

端点通过命名策略引用限流器：

```csharp
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

[EnableRateLimiting("euonia")]
[HttpGet]
public IActionResult Get() => Ok();
```

### 选项

`AddEuoniaRateLimiting` 的回调类型为 `Nerosoft.Euonia.Hosting.RateLimiting.RateLimitingOptions`。

| 属性 | 默认值 | 说明 |
|---|---|---|
| `PolicyName` | `"euonia"` | 默认策略名 |
| `EnableDefaultPolicy` | `true` | 是否注册默认命名策略 |
| `DefaultLimiter.MinutePermitLimit` | `5` | 分钟窗口许可数 |
| `DefaultLimiter.MinuteWindow` | `1 分钟` | 分钟窗口长度 |
| `DefaultLimiter.HourPermitLimit` | `10` | 小时窗口许可数 |
| `DefaultLimiter.HourWindow` | `1 小时` | 小时窗口长度 |
| `DefaultLimiter.QueueLimit` | `0` | 队列长度；默认不排队 |
| `DefaultLimiter.AutoReplenishment` | `true` | 是否由内部定时器自动补充 |
| `PartitionKeySelector` | `null` | 自定义分区键；为空时回退到连接远程 IP，仍缺失则使用 `"unknown"` |

分钟与小时是两个固定窗口，任一窗口超限都会拒绝请求。默认注册的是命名策略，不是全局限流器；只有附加该策略的端点受限。

### 拒绝响应

超限时返回 HTTP 429，并在租约提供 `Retry-After` 元数据时写入响应头：

```json
{
  "code": 429,
  "message": "请求过于频繁，请稍后重试",
  "retryAfterSeconds": 10
}
```

`Retry-After` 与 `retryAfterSeconds` 的单位为秒，向上取整且最小为 `1`；没有对应元数据时，`retryAfterSeconds` 为 `null`。

### 代理与分区键

默认分区键直接读取 `HttpContext.Connection.RemoteIpAddress`，不解析 `X-Forwarded-For` 等转发头。反向代理场景应先配置 Forwarded Headers，或自定义分区键：

```csharp
using Microsoft.AspNetCore.Http;

options.PartitionKeySelector = context => context.GetRemoteIpAddress() ?? "unknown";
```

`GetRemoteIpAddress()` 会读取代理请求头，只应在可信代理正确设置这些头时使用。

## 变更与迁移

- `AddEuoniaWebApi`、`UseEuoniaWebApi` 与 `EuoniaWebApiOptions` 已移除；宿主装配改由应用显式完成。
- `EuoniaRateLimitingOptions` 已更名为 `RateLimitingOptions`，显式引用旧类型的代码需要同步修改。
- 原统一异常处理与请求追踪不再自动启用；需要时由应用提供实现。
- `AddPermissionGuard` 与 `AddEuoniaRateLimiting` 仍需显式调用。

## 边界

- 不自动注册认证、权限授权、流控、控制器、异常处理、OpenAPI、健康检查或 CORS。
- 权限判定所需的 `IScopeSubjectResolver` 由应用提供。
- 限流计数保存在进程内 `MemoryCache` 中，不是分布式限流；多实例部署时各实例独立计数。
- 不引入 Swagger UI、Serilog 或 Swashbuckle；OpenAPI 使用 ASP.NET Core 内置的 `AddOpenApi` / `MapOpenApi`。
