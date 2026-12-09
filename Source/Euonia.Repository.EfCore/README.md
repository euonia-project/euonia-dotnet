# Euonia.Repository.EfCore

Euonia 仓储抽象的 Entity Framework Core 实现：提供 `DataContextBase<TContext>` 上下文基类与 `EfCoreRepository<TContext, TEntity, TKey>` 仓储，并通过 `AddEfCoreRepository` 注册上下文、仓储与工作单元上下文工厂。

- **目标框架**：`net10.0`、`net11.0`
- **根命名空间**：`Nerosoft.Euonia.Repository.EfCore`
- **NuGet 包**：`Euonia.Repository.EfCore`

## 安装

```bash
dotnet add package Euonia.Repository.EfCore
```

## 快速开始

定义上下文：

```csharp
using Microsoft.EntityFrameworkCore;
using Nerosoft.Euonia.Repository.EfCore;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : DataContextBase<AppDbContext>(options)
{
    protected override bool AutoSetEntryValues => true;

    public DbSet<Order> Orders => Set<Order>();
}
```

注册仓储：

```csharp
using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Repository;
using Nerosoft.Euonia.Repository.EfCore;

services.AddContextProvider();
services.AddEfCoreRepository<AppDbContext>(options =>
{
    options.UseNpgsql(configuration.GetConnectionString("Default"));
});
```

> 也可使用 `AddEfCoreRepository<TContextService, TContextImplementation>(...)`、带 `IServiceProvider` 的重载，以及只注册开放式泛型仓储的 `AddEfCoreRepository(ServiceLifetime)`。

使用仓储：

```csharp
using Nerosoft.Euonia.Repository;

public sealed class OrderService(IRepository<AppDbContext, Order, long> repository)
{
    public Task<Order?> GetAsync(long id, CancellationToken cancellationToken)
        => repository.GetAsync(id, cancellationToken);

    public async Task<Order> CreateAsync(Order order, CancellationToken cancellationToken)
        => await repository.InsertAsync(order, autoSave: true, cancellationToken);
}
```

## 主要功能

- **上下文基类**：`DataContextBase<TContext>` 实现 `IRepositoryContext`，提供 `SetEntryValues` 与 `ConfigureModel` 钩子。
- **审计**：`DataContextBase<TContext>` 在 `AutoSetEntryValues` 为 `true` 时，为实现 `IHasCreateTime` / `IHasUpdateTime` / `IHasDeleteTime` / `ITombstone` 的实体填充审计字段，并将删除转换为软删除；当前用户标识由 `GetCurrentUserId()` 提供，操作人字段名默认为 `CreatedBy` / `UpdatedBy` / `DeletedBy` 且可重写。
- **仓储实现**：`EfCoreRepository<TContext, TEntity, TKey>` 基于 `IRepositoryContext` + `DbSet` 完成查询与 CRUD，并记录仓储遥测。
- **统一注册**：`AddEfCoreRepository` 注册 `DbContext` 与开放式泛型仓储，并注册 `UnitOfWorkContextFactory`。
- **连接串解析**：`AddDataContextFactory<TContext>` 按名称、上下文类型名、`Default`、解析器与代码默认值依次解析。
- **工作单元**：`UnitOfWorkContext` / `UnitOfWorkContextFactory` 在事务性工作单元中复用上下文并开启事务。
- **值转换与生成**：`UniversalTimeConverter`、`SnowflakeIdValueGenerator`、`GuidVersion7ValueGenerator`、`UlidValueGenerator`、`EpochTimestampGenerator` 等。
- **实体条目扩展**：`EntityEntryExtensions.TrySetProperty` 在属性存在时设置当前值。
- **查询扩展**：`Include` / `IncludeIf` / `Tracking` / `Attach`（EF Core 专用）。
- **多租户**：`MultiTenantDataContextBase<TContext>`、`TenantConnectionStringResolver<TContext>` 等。
- **查询结果缓存（可选）**：`EntityCacheCommandInterceptor` 在 `DbCommand` 读取层透明缓存查询结果；启用缓存后由 `AddEfCoreRepository` / `AddDataContextFactory` 自动注册。写入成功后通过写入全新的查询缓存版本令牌整体失效，不在写入路径回填缓存。

## 查询结果缓存

启用方式见 [`Euonia.Repository`](../Euonia.Repository/README.md) 的“实体缓存 / 查询结果缓存”章节。

- **任意 DbContext 可用**：不要求继承 `DataContextBase`；只要实体标记 `IEntityCache` / `[EntityCache]`（或通过 `EntityFilter` 配置），既有查询代码无需修改。
- 通过 `AddEfCoreRepository` / `AddDataContextFactory` 注册时自动启用。
- 自有 `AddDbContext` 注册时，只需在选项回调中调用一次 `UseEntityCache`：

```csharp
services.AddDbContext<AppDbContext>((provider, options) =>
{
    options.UseSqlServer(connectionString);
    options.UseEntityCache(provider);
});
```

```csharp
// 透明缓存：与普通查询写法一致
var users = await dbContext.Users.AsNoTracking().Where(x => x.Enabled).ToListAsync(ct);

// 绕过缓存：直接访问数据库
var latest = await dbContext.Users.AsNoTracking().Where(x => x.Id == id).NoCache().FirstOrDefaultAsync(ct);
```

- 仅缓存涉及已启用实体类型的查询；未标记/未启用的实体不会被缓存。
- 事务中的查询不缓存；包含 `RAND/RANDOM/NEWID/UUID/GETDATE/NOW/CURRENT_TIMESTAMP` 等非确定性函数的查询不缓存。
- 单次结果行数超过 `EntityCacheOptions.QueryCacheMaxRows`（默认 1000）时只返回结果、不写入缓存。
- 写入成功后由 `EntityCacheSaveChangesInterceptor` 只失效缓存、不回填；下一次查询未命中后重新缓存。

## 使用示例

按连接串名称解析并注册上下文工厂（`{provider}://{connection}` 前缀用于选择已注册的 `ConnectionConfigurator`）：

```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Modularity;
using Nerosoft.Euonia.Repository;
using Nerosoft.Euonia.Repository.EfCore;

[ConnectionString(Name = "Default")]
public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : DataContextBase<AppDbContext>(options)
{
    protected override bool AutoSetEntryValues => true;
}

[DependsOn(typeof(RepositoryModule))]
public sealed class PersistModule : ModuleContextBase
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.AddKeyedSingleton<ConnectionConfigurator>("sqlite",
            (builder, connection) => builder.UseSqlite(connection));

        context.Services.AddDataContextFactory<AppDbContext>();
    }
}
```

> `AddEfCoreRepository` 只接收 `Action<DbContextOptionsBuilder>`，不读取 `ConnectionStrings`；需要按配置/环境变量解析时使用 `AddDataContextFactory<TContext>`。

## 配置项

`AddDataContextFactory<TContext>()` 的连接串解析顺序：

| 优先级 | 来源 | 说明 |
|--------|------|------|
| 1 | 显式 `connectionStringFactory` | 调用方直接返回连接串 |
| 2 | `ConnectionStrings:<ConnectionStringAttribute.Name>` | 上下文特性上的名称 |
| 3 | `ConnectionStrings:<TContext 类型名>` | 如 `ConnectionStrings:AppDbContext` |
| 4 | `ConnectionStrings:Default` | 通用回退 |
| 5 | `IConnectionStringResolver<TContext>` | 异步解析器 |
| 6 | `ConnectionStringAttribute.Value` | 代码默认值 |

```json
{
  "ConnectionStrings": {
    "Default": "sqlite://Data Source=app.db"
  }
}
```

```bash
ConnectionStrings__Default="sqlite://Data Source=app.db"   # .NET 原生
CONNECTION_STRING_DEFAULT="sqlite://Data Source=app.db"   # 仓库 alias
```

### 代码选项

| 成员 | 默认值 | 说明 |
|------|--------|------|
| `AutoSetEntryValues` | 抽象属性 | 保存时是否调用 `SetEntryValues`；派生类必须重写 |
| `DateTimeKind` | `Unspecified` | 派生类在 `SetEntryValues` 中写入日期时间时使用的 Kind |
| `contextLifeTime` | `Scoped` | `AddEfCoreRepository` / `AddDataContextFactory` 的生命周期参数 |
| `SetEntryValues` | 基类实现 | 按四个审计接口写入时间与操作人；可重写，重写时应调用 `base` |
| `CreatedByFieldName` / `UpdatedByFieldName` / `DeletedByFieldName` | `CreatedBy` / `UpdatedBy` / `DeletedBy` | 操作人字段名称，供字段名不同的实体重写 |
| `ConfigureModel` | 空实现 | 在软删除过滤器之后追加模型配置 |

> 本包没有 `Euonia:Repository` 配置节；除 `ConnectionStrings` 外均为代码配置。

## 核心类型

| 类型 | 作用 |
|------|------|
| `DataContextBase<TContext>` | EF Core 上下文基类 |
| `EfCoreRepository<TContext, TEntity, TKey>` | EF Core 仓储实现 |
| `UnitOfWorkContext` / `UnitOfWorkContextFactory`（internal） | 工作单元上下文与工厂，由 DI 注册 |
| `AddEfCoreRepository<TContext>(...)` | 注册上下文与仓储 |
| `AddDataContextFactory<TContext>(...)` | 按连接串解析注册 `IDbContextFactory<TContext>` |
| `ConnectionConfigurator` | `(DbContextOptionsBuilder, string) -> DbContextOptionsBuilder` 委托 |
| `DataContextExtensions` | `GetTableName`、`GetForeignKey`、`SetTombstoneQueryFilter` |
| `RepositoryExtensions` | EF Core 专用 `Include` / `IncludeIf` / `Tracking` / `Attach` |
| `EntityEntryExtensions.TrySetProperty` | 属性存在时设置实体条目的当前值 |
| `EpochTimestampGenerator` | 为 `long` 属性生成毫秒级 Unix 时间戳 |
| `UniversalTimeConverter` / `SnowflakeIdValueGenerator` / `GuidVersion7ValueGenerator` / `UlidValueGenerator` | 值转换与值生成器 |

## 注意事项 / 限制

1. `AddEfCoreRepository` **不注册** `IContextProvider`；需要 `[DependsOn(typeof(RepositoryModule))]` 或显式 `services.AddContextProvider()`，否则解析仓储会失败。
2. `AddEfCoreRepository` 不解析 `ConnectionStrings`；要使用名称回退、环境变量与 `{provider}://` 前缀，请改用 `AddDataContextFactory<TContext>()`。
3. `DataContextBase.OnModelCreating` 只应用带 `[DbContext(typeof(TContext))]` 的 `IEntityTypeConfiguration`；没有该特性的配置不会被加载。
4. `AutoSetEntryValues => true` 时，基类会为实现了四个审计接口的实体写入字段；实体没有实现对应接口、`GetCurrentUserId()` 返回 `null`，或字段名与默认值不同且未重写 `*FieldName` 时，对应字段不会被写入。
5. 软删除过滤器以命名过滤器 `TenantFilterNames.Tombstone` 注册；EF Core 不允许命名与匿名查询过滤器混用。
6. `AddDataContextFactory` 要求连接串带 `{provider}://` 前缀，并为该 provider 注册键控 `ConnectionConfigurator`；否则抛 `NotSupportedException`。
7. `AddEfCoreRepository<TContext>(..., ServiceLifetime.Singleton)` 会把 `DbContext` 注册为单例，`AddEfCoreRepository(ServiceLifetime.Singleton)` 会把开放式仓储注册为单例；两者都与 EF Core 的线程模型冲突，生产环境应保持 `Scoped`。
8. `UnitOfWorkContextFactory` 只在 `IUnitOfWork.Options.IsTransactional` 为 `true` 时开启事务；非事务性工作单元直接解析上下文，不会提交/回滚。

## 相关包

- [`Euonia.Repository`](../Euonia.Repository/README.md) —— 仓储抽象
- [`Euonia.Repository.Mongo`](../Euonia.Repository.Mongo/README.md) —— MongoDB 实现
- [`Euonia.Uow`](../Euonia.Uow/README.md) —— 工作单元
- [`Euonia.Linq`](../Euonia.Linq/README.md) —— 查询与规约
- [`Euonia.Tenancy`](../Euonia.Tenancy/README.md) —— 多租户过滤器与连接串

## 常见问题与故障排查

### 解析仓储时报 `Unable to resolve service for type 'IContextProvider'`
`AddEfCoreRepository` 只注册 `DbContext`、开放式仓储与 `IContextFactory`，不会注册 `IContextProvider`。在模块上添加 `[DependsOn(typeof(RepositoryModule))]`，或显式调用 `services.AddContextProvider()`。

### `AddDataContextFactory` 抛 `ArgumentException` / `NotSupportedException`
连接串必须带 `{provider}://` 前缀，例如 `sqlite://Data Source=app.db`；前缀对应的 provider 还必须注册键控 `ConnectionConfigurator`。缺少前缀会抛 `ArgumentException`，provider 未注册会抛 `NotSupportedException`。

### `AutoSetEntryValues => true`，审计字段仍为空
检查实体是否实现对应的审计接口（`IHasCreateTime` / `IHasUpdateTime` / `IHasDeleteTime` / `ITombstone`），`GetCurrentUserId()` 是否返回非 `null`，以及操作人字段名是否与 `CreatedByFieldName` / `UpdatedByFieldName` / `DeletedByFieldName` 一致。

### 实体配置没有生效
`DataContextBase.OnModelCreating` 只加载带 `[DbContext(typeof(TContext))]` 的 `IEntityTypeConfiguration`。没有该特性、或指向其他上下文类型的配置不会被应用。

### `ValidateScopes` 下启动失败
把 `DbContext` 或仓储注册为 `Singleton` 会与 EF Core 的线程模型冲突；`AddEfCoreRepository<TContext>(..., ServiceLifetime.Singleton)` 与 `AddEfCoreRepository(ServiceLifetime.Singleton)` 都可能触发。生产环境保持 `Scoped`。

## 最佳实践

- 模块同时使用 `[DependsOn(typeof(RepositoryModule))]` 与 `AddDataContextFactory<TContext>()`，让连接串按名称/环境变量解析。
- 每个 provider 注册一个键控 `ConnectionConfigurator`（如 `"sqlite"`），连接串用 `ConnectionStrings__Default` 或 `CONNECTION_STRING_DEFAULT` 覆盖。
- 迁移与建库放在部署阶段；不要在请求路径里 `EnsureCreated`。
- 如需自定义审计逻辑，重写 `SetEntryValues` 时调用 `base.SetEntryValues(entries)`，保持审计字段、软删除过滤器和租户过滤器顺序一致。

## 版本与兼容

- 目标框架：`net10.0`、`net11.0`（`Source/common.props`）。
- 关键依赖：`Euonia.Repository`、`Euonia.Uow`、`Microsoft.EntityFrameworkCore` / `Relational`；具体版本由仓库构建属性决定。
- 已知边界：`AddEfCoreRepository` 不解析 `ConnectionStrings`；`DataContextBase` 的操作人字段名默认 `CreatedBy` / `UpdatedBy` / `DeletedBy`；软删除使用命名过滤器，不能与匿名过滤器混用。

## 许可证

本项目依据仓库根目录的 [GNU General Public License v3.0](../../LICENSE) 发布。
