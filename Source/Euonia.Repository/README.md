# Euonia.Repository

Euonia 的持久化无关仓储抽象：定义实体契约、`IRepository<TEntity>` 系列接口、上下文提供者（`IContextProvider` / `IContextFactory`）与分页排序扩展；具体实现由 EF Core 或 MongoDB 包提供。

- **目标框架**：`net10.0`、`net11.0`
- **根命名空间**：`Nerosoft.Euonia.Repository`
- **NuGet 包**：`Euonia.Repository`

## 安装

```bash
dotnet add package Euonia.Repository
```

选择并添加一个实现：

```bash
dotnet add package Euonia.Repository.EfCore
# 或
dotnet add package Euonia.Repository.Mongo
```

## 主要功能

- **分层仓储接口**：`IRepository<TEntity>`、`IRepository<TEntity, TKey>`、`IRepository<TContext, TEntity, TKey>`。
- **统一 CRUD**：`InsertAsync`、`UpdateAsync`、`DeleteAsync` 支持 `autoSave`；`SaveChangesAsync` 显式保存挂起变更。
- **查询能力**：`GetAsync`、`FindAsync`、`CountAsync`、`LongCountAsync`、`AnyAsync`、`AllAsync`、`BuildQuery`。
- **附加句柄**：所有查询可传入 `Func<IQueryable<TEntity>, IQueryable<TEntity>>` 追加过滤/排序/预加载。
- **上下文管理**：`IContextProvider`、`IContextFactory`、`IRepositoryContext` 与 `AddContextProvider()`。
- **实体契约**：`IEntity` / `IEntity<TKey>`、`IAuditable<TUser>`（创建/更新/删除审计与软删除）、`IHasCreateTime`、`IHasUpdateTime`、`IHasDeleteTime`、`IHasSnowflakeId`、`ITombstone`、`IConcurrentEntity<T>`。
- **实体缓存**：`EntityCacheAttribute`/`IEntityCache`（从 `Euonia.Domain` 迁移至本包）、`IEntityCacheProvider`（KV 抽象）、`IEntityCacheManager`、`AddEntityCacheProvider<T>()`、`AddLocalEntityCache()`。
- **分页排序**：`Paginate`、`Sort`、`GetPagedCollectionAsync`。
- **连接串契约**：`ConnectionStringAttribute`、`IConnectionStringResolver<TContext>`。
- **遥测**：`RepositoryTelemetry` 提供 `euonia.repository.execute` 活动与耗时指标。

## 快速开始

声明实体并注入仓储：

```csharp
using Nerosoft.Euonia.Repository;

public sealed class Order : IEntity<long>, IHasCreateTime
{
    public long Id { get; set; }
    public string Number { get; set; } = null!;
    public DateTime CreatedAt { get; set; }

    public object[] GetKeys() => [Id];
}

public sealed class OrderService(IRepository<Order, long> repository)
{
    public Task<Order?> GetAsync(long id, CancellationToken cancellationToken)
        => repository.GetAsync(id, cancellationToken);

    public Task<List<Order>> FindRecentAsync(CancellationToken cancellationToken)
        => repository.FindAsync(
            order => order.CreatedAt > DateTime.UtcNow.AddDays(-7),
            query => query.OrderByDescending(order => order.CreatedAt),
            cancellationToken);

    public async Task<Order> CreateAsync(Order order, CancellationToken cancellationToken)
        => await repository.InsertAsync(order, autoSave: true, cancellationToken);
}
```

注册上下文提供者：

```csharp
using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Repository;

services.AddContextProvider();
```

分页查询：

```csharp
using Nerosoft.Euonia.Repository;

var page = await db.Orders
    .Where(order => order.Number.StartsWith("SO"))
    .Paginate(page: 1, size: 20, sorts: "-CreatedAt")
    .ToListAsync(cancellationToken);
```

## 使用示例

自定义 `IContextFactory` 可以接入非 EF Core / Mongo 的上下文；工厂按 `Order` 升序尝试：

```csharp
using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Repository;

public sealed class OrderContextFactory(IServiceProvider provider) : IContextFactory
{
    public int Order => 0;

    public TContext? GetContext<TContext>() where TContext : class, IRepositoryContext
        => provider.GetService<TContext>();
}

services.AddContextProvider();
services.AddTransient<IContextFactory, OrderContextFactory>();
```

也可以直接在提供者上注册工厂（`OrderContext` 为自定义 `IRepositoryContext` 实现）：

```csharp
using Nerosoft.Euonia.Repository;

public sealed class ContextBootstrapper(IContextProvider provider)
{
    public void Configure() => provider.SetFactory(() => new OrderContext());
}
```

## 配置项

本包只定义连接串契约，实际读取发生在 `Euonia.Repository.EfCore` 的 `AddDataContextFactory<TContext>()` 与 EF Core / Mongo 的 `IContextFactory` 实现中。解析顺序（第一个非空白值获胜）：

| 优先级 | 来源 | 说明 |
|--------|------|------|
| 1 | 显式 `connectionStringFactory` | 仅 `AddDataContextFactory<TContext>(Func<IServiceProvider, string?>)` |
| 2 | `ConnectionStrings:<ConnectionStringAttribute.Name>` | 特性上的名称，如 `[ConnectionString(Name = "Orders")]` |
| 3 | `ConnectionStrings:<数据上下文类型名>` | 如 `ConnectionStrings:OrderDbContext` |
| 4 | `ConnectionStrings:Default` | 通用回退 |
| 5 | `IConnectionStringResolver<TContext>` | 异步解析器（仅 EF Core 的 `AddDataContextFactory`） |
| 6 | `ConnectionStringAttribute.Value` | 代码默认值，优先级最低 |

```json
{
  "ConnectionStrings": {
    "Default": "sqlite://Data Source=app.db"
  }
}
```

```bash
ConnectionStrings__Default="sqlite://Data Source=app.db"   # .NET 原生：双下划线表示层级
CONNECTION_STRING_DEFAULT="sqlite://Data Source=app.db"   # 仓库 alias：大写单下划线
```

> `{provider}://{connection}` 前缀由 EF Core 的 `AddDataContextFactory` 解析；Mongo 与直接传 `DbContextOptionsBuilder` 的注册方式不经过该前缀。

## 核心类型

| 类型 | 作用 |
|------|------|
| `IRepository<TEntity>` | 基础仓储（查询、CRUD、分页） |
| `IRepository<TEntity, TKey>` | 增加按键查询 |
| `IRepository<TContext, TEntity, TKey>` | 绑定上下文的仓储 |
| `IRepositoryContext` | 数据上下文契约（连接、事务、保存） |
| `IContextProvider` / `IContextFactory` | 解析或创建上下文 |
| `ConnectionStringAttribute` | 声明上下文使用的连接串名称与代码默认值 |
| `IConnectionStringResolver<TContext>` | 按上下文类型异步解析连接串 |
| `RepositoryExtensions` | `Paginate`、`Sort`、`GetPagedCollectionAsync` |
| `RepositoryModule` | 注册 `AddContextProvider()` 的模块 |
| `RepositoryTelemetry` | 仓储 ActivitySource 与耗时指标 |


## 实体缓存 / 查询结果缓存（可选）

缓存默认**不启用**，且不会因为注册了其他缓存而自动启用。启用后框架会自动缓存“涉及已启用实体类型”的查询结果，业务查询代码无需改动。

- **标记迁移**：`EntityCacheAttribute` / `IEntityCache` 已从 `Nerosoft.Euonia.Domain` 迁移到 `Nerosoft.Euonia.Repository`（破坏性变更：命名空间变更）。
- **KV 抽象**：开发者只需实现 `IEntityCacheProvider`（`Get/Set/Remove` 字节 KV）；key 前缀/命名/分组/保护、值序列化/转换由框架完成。
- **开发者只需要决定“哪些类型要缓存、怎么缓存”**：
  - 哪些类型：实现 `IEntityCache`，或标注 `[EntityCache]`，或通过 `EntityCacheOptions.EntityFilter` / `EntityPolicies` 配置；
  - 怎么缓存：`[EntityCache(AbsoluteExpirationSeconds = ...)]`、`EntityPolicies`、全局 `EntityCacheOptions`。
  - 不想改实体也只想做配置时：

```csharp
services.AddLocalEntityCache(options =>
{
    options.Enabled = true;
    // 方式一：按命名空间/基类等规则启用
    options.EntityFilter = type => type.Namespace == "MyApp.Domain";
    // 方式二：仅对某个类型覆盖部分策略（未赋值字段保持全局/标记结果）
    options.EntityPolicies[typeof(Order)] = new EntityCachePolicyOverride
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30)
        // Enabled = true 仅在需要显式覆盖筛选结果时设置
    };
});
```
- **显式注册**：

```csharp
services.AddLocalEntityCache(
    options =>
    {
        options.KeyPrefix = "myapp:entity:";
        options.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
        options.QueryCacheExpiration = TimeSpan.FromSeconds(30);
        // 默认 RequireQueryCacheScope = true；按租户/用户提供作用域后才启用查询缓存。
        options.QueryCacheScope = _ => "default";
    },
    memory =>
    {
        memory.MaxEntries = 10_000;      // 容量限制（<=0 表示不限制，默认 10_000）
        memory.EvictionPolicy = "LRU";   // LRU / FIFO
        memory.CompactionRatio = 0.1;    // 超限时额外淘汰比例
        memory.EnableCompression = true; // 可选：GZip 压缩缓存值
    });
// 或自定义 provider
services.AddEntityCacheProvider<MyEntityCacheProvider>(options => options.Enabled = true);
```

### 缓存行为

缓存逻辑全部在框架内部完成，Repository 与查询代码都不需要处理缓存。

- **写入路径只失效，不更新**：任何 Insert/Update/Delete 在持久化成功后只做失效，不做回填/更新，避免 C 层审计字段赋值、数据库生成值、事务提交前后不一致的数据进入缓存。
- **读取路径读穿透回填**：下一次查询未命中时才重新缓存。
- **查询结果缓存（EF Core）**：`EntityCacheCommandInterceptor` 在 `DbCommand` 读取层透明缓存查询结果（等价于二级查询缓存）。仅缓存涉及已启用实体类型的查询；由 `AddEfCoreRepository` / `AddDataContextFactory` 自动注册。
- **任意 DbContext 可用**：不要求继承 `DataContextBase`。自行注册 `DbContext` 时，只需在选项回调中调用一次 `UseEntityCache`：

```csharp
services.AddDbContext<MyDbContext>((provider, options) =>
{
    options.UseSqlServer(connectionString);
    options.UseEntityCache(provider); // 任意 DbContext 均可，查询代码不变
});
```

- **查询结果缓存（Mongo）**：`MongoDbContext.CacheQueryAsync<TEntity, TResult>(...)`。
- **绕过缓存**：在查询上调用 `NoCache()`，该查询直接访问数据库：

```csharp
var latest = await dbContext.Set<User>()
    .Where(x => x.Id == id)
    .NoCache()
    .FirstOrDefaultAsync(ct);
```

- **失效机制**：查询缓存键包含全局查询缓存版本令牌；写入成功后写入一个全新的唯一令牌，使所有既有查询缓存整体失效。令牌方式不依赖原子自增、键枚举或前缀扫描，即使并发失效互相覆盖也不会让旧代重新可达（对 Redis 等分布式 KV 同样适用）。
- **实体键缓存**：按主键缓存实体；写入后按主键精确失效，无法解析主键的批量删除按实体类型版本失效。
- **事务安全**：事务中执行的查询不进入缓存，避免缓存未提交数据；事务提交后会再次失效查询缓存。
- **不确定/会话相关查询**：包含 `RAND/RANDOM/NEWID/UUID/GETDATE/NOW/CURRENT_TIMESTAMP`、`CURRENT_USER`、`SESSION_CONTEXT`、`NEXT VALUE` 等非确定性或会话相关函数的查询不缓存；锁定读（`FOR UPDATE` / `FOR SHARE`）也不缓存。
- **会话作用域**：使用 SQL Server RLS、`SESSION_CONTEXT` 等会话相关机制时，应配置 `QueryCacheScope` 把租户/用户标识并入缓存键：

```csharp
services.AddLocalEntityCache(options =>
{
    options.Enabled = true;
    options.QueryCacheScope = context => ((MyDbContext)context).TenantId;
    options.RequireQueryCacheScope = true; // 未提供作用域时不缓存
});
```

- **类型安全**：只缓存已知标量类型（数值/字符串/布尔/时间/Guid/byte[]/DateOnly/TimeOnly 等）；provider 私有类型、复杂对象，或 `GetProviderSpecificValue/GetProviderSpecificFieldType` 与通用值不一致的查询会放弃缓存，避免命中时类型退化。
- **流式读取**：未命中时不会预先物化全部结果；框架在读取过程中按 `QueryCacheMaxRows` 限量录制，超限、未完整读取或中途切换结果集则不写缓存，查询仍保持流式语义。
- **可缓存查询形态**：完整读取（如 `ToList`/`ToArray`）的查询才会回填缓存；`First`/`Any` 等提前停止的查询通常不缓存（避免缓存截断结果）。
- **手动注册拦截器**：不使用上述注册方式时，可显式添加：

```csharp
optionsBuilder.UseEntityCache(cacheManager);
// 或注册全部拦截器
optionsBuilder.AddInterceptors(
    new EntityCacheCommandInterceptor(cacheManager),
    new EntityCacheSaveChangesInterceptor(cacheManager),
    new EntityCacheTransactionInterceptor(cacheManager));
```

### 注意事项

- 未启用缓存的实体类型不会被查询缓存；这是“只缓存需要缓存的类型”的默认行为。
- 内置 `LocalEntityCacheProvider` 为进程内缓存，不具备分布式一致性；多实例部署建议替换为分布式 provider。
- 默认 `LocalEntityCacheOptions.MaxEntries = 10_000`、`EntityCacheOptions.AbsoluteExpirationRelativeToNow = 30 分钟`，避免旧代条目长期占用内存；可按需覆盖。
- `EntityPolicies` 的值类型是 `EntityCachePolicyOverride`：只覆盖显式赋值的字段，不会把未赋值的前缀/启用状态当成配置。
- 批量/表达式写操作（如 `ExecuteUpdate`/`ExecuteDelete`）会通过命令拦截器使查询缓存失效；直接执行原生 SQL 写入时需自行调用 `IEntityCacheManager.InvalidateQueriesByEntityTypesAsync(...)`。
- 查询缓存是**全局版本失效**（任一实体写入都会使全部查询缓存失效），以换取跨 provider 的正确性与实现简单性；可通过较短的 `QueryCacheExpiration` 控制缓存收益与失效频率。

## 注意事项 / 限制

1. `autoSave` 默认是 `true`；工作单元内应传 `autoSave: false`，由 `IUnitOfWork.CompleteAsync()` 统一保存，否则每次 CRUD 都会立即提交。
2. `IRepository<TEntity>` 继承 `IDisposable`，实现通常是 Scoped；不要把它捕获到单例或跨请求复用。
3. `GetAsync(TKey key)` 通过 `nameof(IEntity<TKey>.Id)` 构造谓词，实体必须实现 `IEntity<TKey>` 并公开 `Id`。
4. `FindAsync(IEnumerable<TKey> keys)` 在键集合为空时直接返回空列表，不会访问数据库。
5. `Sort` 只识别公共实例属性，未知属性名会被静默忽略；`Paginate` 会把小于 1 的页码按 1、小于 0 的页大小按 0 处理。
6. `IRepositoryContext.BeginTransactionAsync` 的默认实现只是调用 `GetConnection().BeginTransaction()` 并丢弃返回值；自定义上下文应重写它，否则事务不会挂到上下文上。
7. `RepositoryTelemetry` 只记录操作名与实体名，不记录 SQL、连接串或参数；没有监听者时开销接近零。

## 相关包

- [`Euonia.Repository.EfCore`](../Euonia.Repository.EfCore/README.md) —— EF Core 实现
- [`Euonia.Repository.Mongo`](../Euonia.Repository.Mongo/README.md) —— MongoDB 实现
- [`Euonia.Uow`](../Euonia.Uow/README.md) —— 工作单元
- [`Euonia.Domain`](../Euonia.Domain/README.md) —— 实体与聚合
- [`Euonia.Linq`](../Euonia.Linq/README.md) —— 查询与规约
- [`Euonia.Modularity`](../Euonia.Modularity/README.md) —— `RepositoryModule` 所在框架

## 常见问题与故障排查

### 配置了连接串，但仓储没有使用它
`AddEfCoreRepository<TContext>(options => ...)` 直接接收 `DbContextOptionsBuilder`，不会读取 `ConnectionStrings`。要使用名称回退、环境变量与 `{provider}://` 前缀，改用 `AddDataContextFactory<TContext>()`；同时确认 `[ConnectionString(Name = "...")]` 的名称与配置键一致，且为该 provider 注册了键控 `ConnectionConfigurator`。

### 工作单元回滚了，数据却已经写入
仓储的 `autoSave` 默认是 `true`，每次 `InsertAsync`/`UpdateAsync`/`DeleteAsync` 都会立即保存，工作单元之后无法回滚已提交的数据。工作单元内统一传 `autoSave: false`，由 `IUnitOfWork.CompleteAsync()` 统一保存。

### 排序参数不生效
`Sort` 只接受 `[+|-]属性名` 格式，例如 `-CreatedAt`；写成 `"CreateTime desc"` 或带空格的字符串会被正则忽略，查询保持原顺序。`Paginate` 也会把小于 1 的页码按 1、小于 0 的页大小按 0 处理。

### `GetAsync(key)` 总是返回 `null`
`IRepository<TEntity, TKey>` 按键查询依赖 `IEntity<TKey>.Id` 属性；实体没有实现该接口、`Id` 名称不匹配，或 Mongo 的键不是可解析的 `ObjectId` 字符串时都会查不到；Mongo 的键格式错误会抛 `FormatException`。检查实体契约与键类型，Mongo 场景不要用 `long`/`Guid` 作为 `TKey`。

### 自定义上下文的 `BeginTransactionAsync` 没有开启事务
`IRepositoryContext.BeginTransactionAsync` 的默认实现只是调用 `GetConnection().BeginTransaction()` 并丢弃返回值；自定义上下文必须重写它并保存事务句柄，否则后续 `CommitAsync`/`RollbackAsync` 无法作用于真实事务。

## 最佳实践

- 用稳定的 `[ConnectionString(Name = "Orders")]` 命名连接串，环境差异用 `ConnectionStrings__Orders` 或 `CONNECTION_STRING_ORDERS` 覆盖；需要解析链时统一走 `AddDataContextFactory`。
- 工作单元内 `autoSave: false`，仓储按 Scoped 解析，不要把 `IRepository` 捕获到单例或跨请求复用。
- 分页排序使用 `Paginate(page, size, "-CreatedAt")` 这类格式；对外部传入的页码/页大小先做边界校验。
- 连接串与凭据放环境变量或密钥库，不要写进源码；用 `RepositoryTelemetry` 观察操作耗时，不记录 SQL 与参数。

## 版本与兼容

- 目标框架：`net10.0`、`net11.0`（`Source/common.props`）。
- 关键依赖：`Euonia.Linq`、`Euonia.Modularity`、`Euonia.Uow`；具体包版本由仓库构建属性决定。
- 已知边界：连接串解析由 EF Core 适配包与 `IContextFactory` 实现，本包只定义契约；默认 `BeginTransactionAsync` 不保存事务；Mongo 的键与事务语义由 Mongo 适配包决定。

## 许可证

本项目依据仓库根目录的 [GNU General Public License v3.0](../../LICENSE) 发布。
