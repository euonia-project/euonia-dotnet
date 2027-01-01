# 更新日志

本文件记录 Euonia 各版本的更新内容，格式参考 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)，
版本号遵循 `年份.主版本.修订号`（如 `2026.4.3`）。

## [未发布]

<!-- 在此累积下一个版本的变更，发布时改写为正式版本号与日期 -->

## [2027.1.1] - 2027-01-01

### 核心（Euonia.Core）

- **新增**：新增 `JsonAttribute` 验证特性，校验字符串是否为格式良好的 JSON（null 放行），补齐 9 种文化资源文案与单元测试。
- **新增**：新增 `PasswordAttribute` 与 `DateTimeRangeAttribute`：前者按长度与 `PasswordComplexity` 校验密码，后者支持 `DateTime` / `DateTimeOffset` / `DateOnly` / `TimeOnly` 与 `RangeBoundary` 边界校验；同步补齐 9 种文化资源文案与单元测试。
- **新增**：新增 `LambdaAttribute`，支持在代码中传入 `Func<object?, bool>` / `Func<object?, ValidationContext, bool>` / `Func<object?, ValidationContext, ValidationResult?>` 委托，也支持在特性语法中通过 `[Lambda(nameof(Method))]`、`[Lambda(typeof(T), nameof(T.Method))]` 引用验证方法，或直接传入 lambda 表达式文本（如 `[Lambda("x => x.Length >= 3")]`）；同步补齐 9 种文化资源文案与单元测试。
- **新增**：新增 `GreaterThanAttribute` 与 `LessThanAttribute`，支持校验当前成员严格大于或小于同一对象上的属性或字段值，支持数值类型转换、常用可比较类型、自定义错误消息，并补齐 9 种文化资源文案与单元测试。
- **新增**：`IPermissionChecker` 新增 `params string[] permissions` 多权限码重载（同步 `IsGranted` 与异步 `IsGrantedAsync`，异步另提供数组 + 取消令牌重载），语义为任一满足（OR），空集合返回 `false`；`PermissionCheckerExtensions.EnsureGrantedAsync` 同步支持多权限码断言，全部未授予时抛出消息包含全部权限码的 `ForbiddenException`。

### 安全（Euonia.Security）

- **新增**：`SubjectPermissionChecker` 实现多权限码重载，支持直接调用 `IsGranted("a", "b")` / `IsGrantedAsync("a", "b")` 的任一满足判定。

## [2027.1.0] - 2026-12-29

### 资源本地化

- **调整**：将各模块仍内联的异常/错误响应消息统一迁移到 `Properties/Resources.resx`，并补齐 9 种文化（中性英文 + de / es / fr / ja / ko / zh-CN / zh-HK / zh-TW）文案；覆盖 Core、Application、Bus 各传输适配器、Caching、Concurrency、Endpoint（含 Grpc / Http / SourceGenerator 诊断）、Hosting（Webapi / Azfunc 统一异常响应与限流响应）、Linq、Mapping、Modularity、Osba、Pipeline、Quartz、Repository（含 EfCore / Mongo）、Security、Telemetry、Tenancy、Uow、Validation 等模块。
- **新增**：为 Auditing、Caching.Runtime、Domain、Endpoint、Endpoint.Grpc、Endpoint.Http、Endpoint.SourceGenerator、Hosting.Azfunc、Hosting.Webapi、Mapping、Telemetry、Tenancy 补齐完整的 9 种文化资源文件；补齐 Modularity 与 Security 缺失的本地化条目。
- **测试**：新增 `ResourceLocalizationGuardTests` 护栏，校验各模块 9 种文化资源齐全、键集合一致、占位符数量一致且中性资源不含 CJK 字符。

### 核心（Euonia.Core）

- **新增**：`Check.EnsureNotNull` 新增自定义异常工厂重载，覆盖引用类型与可空值类型，统一使用 `Func<Exception>` 报告空值。
- **新增**：`InvalidOperationException.ThrowIfNull` 静态扩展成员（仅校验并抛出异常，配合 `[NotNull]` 参与流分析），以及适用于所有异常类型的 `ThrowIf(condition, message)` / `ThrowIf(condition, factory)` 静态扩展成员（`[DoesNotReturnIf(true)]`）；`ExceptionAssert.ThrowIf` 同步补充非返回流标注。
- **调整**：完善 `Check`、`Optional`、`RequestContext`、`MethodInvokerBuilder` 等核心类型的可空标注与空值处理，统一以显式校验替代隐式空值假设。

### 应用层（Euonia.Application）

- **新增**：`InvocationReturnValue` 统一解析 `Task` / `Task<T>` / `ValueTask` / `ValueTask<T>`，拦截器对非任务返回值抛出明确的 `InvalidOperationException`。
- **修复**：审计、缓存、缓存淘汰、熔断、幂等、锁、重试、计时等拦截器统一使用任务返回值校验，避免错误类型或空值导致的隐式转换异常。
- **修复**：`TimingInterceptor` / `CircuitBreakerInterceptor` 消费 `ValueTask` / `ValueTask<T>` 后回写由 `Task` 支持的实例，避免调用方再次消费同一 `IValueTaskSource` 而抛出异常。

### 管道（Euonia.Pipeline）

- **修复**：管道泛型默认响应不再依赖 null 抑制，保留合法的 `null` 响应语义。

### 验证（Euonia.Validation）

- **修复**：`ValidatableObject<T>.Value` 允许合法的 `null` 值，避免设置可空值时抛异常。
- **修复**：`ValidationRegistrar` 无法解析验证器泛型参数时抛出明确的 `InvalidOperationException`。

### 工作单元（Euonia.Uow）

- **修复**：`UnitOfWork.Options` 未初始化时抛出 `InvalidOperationException`；事件回调与异步工作单元包装链路补充空值保护，异步流包装方法查找失败时抛出明确异常；超时 `CancellationTokenSource` 在同步与异步完成路径中及时释放。

### 缓存（Euonia.Caching.Redis）

- **修复**：`RedisConfiguration` 对外连接字符串显式脱敏（`ToString(includePassword: false)`）；`RedisConnectionManager`、缓存句柄与背板内部从 `ConfigurationOptions` 补齐真实密码。说明：StackExchange.Redis 3.5 的 `ConfigurationOptions.ToString()` 默认已包含密码，因此此项修复的是明文泄露而不是鉴权失败。
- **修复**：Redis 非 Lua 路径的缓存未命中允许返回 `null`（拆分允许空结果与要求非空结果的重试辅助方法）；`GetOrAddAsync` 恢复结果类型守卫，避免错误值被静默强转或抛出隐式异常；缓存读写不再把合法的空字符串/空字节数组误判为未命中。

### 总线（Euonia.Bus / 传输适配器）

- **调整**：消息上下文标识保持可空契约；各传输器在投递前校验 `Delivered` 所需的非空负载，并恢复对 `null` 负载信封的兼容；避免投递/远端调用成功后才抛异常及重复投递。
- **修复**：序列化器、响应读取与处理器不再拒绝合法的 `null` 响应/负载（如 `"null"` 反序列化与未找到结果），仅对协议或配置缺失保留明确异常；通道/会话解析保持可空回退语义；发件箱单条缺失内容不再中断整轮重试，死信重放错误信息与序列化器缺失提示保持准确。
- **行为变更**：`MessageMetadata` 的显式 `IDictionary<string, object>` 索引器在键不存在时抛出 `KeyNotFoundException`（符合 `IDictionary` 契约）；公开索引器仍返回 `null` 以兼容既有调用方，需要区分缺失与 `null` 时请使用 `TryGetValue`。

### 对象模型（Euonia.Osba）

- **新增**：`OsbaOptions.GraphValidationMode`（默认 `SelfOnly`，控制保存期默认图校验策略，可被 `EditableObject<T>.GraphValidationMode` 覆写）与 `OsbaOptions.ObjectGraphMaxDepth`（默认 64，控制对象图校验最大业务层级深度，显式 `ObjectGraphValidationOptions.MaxDepth` 优先）。
- **行为变更**：属性级规则即时检查默认关闭。新增 `OsbaOptions.CheckRuleOnPropertyChanged`（默认 `false`），作为全局默认值；`OsbaOptions` 改用 .NET DI 的 `Configure<OsbaOptions>` 与 `IOptions<OsbaOptions>`（新增 `Microsoft.Extensions.Options` 依赖，同时保留直接注册具体类型的兼容入口）；`ObjectBase` / `BusinessObjectFactory` 只以 `IOptions<OsbaOptions>.Value` 为准，宿主旧式直接注册的 `OsbaOptions` 不再遮蔽后续配置。`AddBusinessObject` 的配置回调在注册时只执行一次，启动期校验按程序集去重且只执行一次，不再由 `PostConfigure` 改写进程级诊断开关。`ObjectBase.CheckRuleOnPropertyChanged` 默认读取该选项，业务类型仍可覆写为 `true` / `false` 覆盖全局设置（类型优先）。默认模式下属性赋值只做变更追踪与通知，属性级规则在保存、命令执行、`ValidateAsync` / `EnsureValidAsync`（先补跑已变更属性规则再对象级）或完整图校验时执行。需要纯本地即时反馈时可在 `AddBusinessObject(options => options.CheckRuleOnPropertyChanged = true)` 或类型覆写中显式开启。
- **修复**：延迟属性规则下，属性回到基线或被操作范围排除时同步清除陈旧 `BrokenRules`，即时模式也会清理被操作范围排除的属性违规，避免历史错误永久阻断合法对象；`ValidateAsync` / `EnsureValidAsync` / 图节点校验在取消时保持 `NotValidated` 而不再标记为 `Valid`；`AddBusinessObject` 回调显式写回默认值也按配置管线顺序生效。
- **修复**：`Rules.RunRule` 恢复对自定义规则返回 `null` 任务的守卫；`ObjectGraphValidator` 将自定义节点返回的 `null` 子节点视为叶子；`FieldDataManager.GetOriginalValue` / `ReadProperty` 对自定义 `IFieldData` 恢复类型回退与明确 `InvalidOperationException`，同时保留引用类型/可空类型的合法 `null` 原值。
- **调整**：`IUseBusinessContext.BusinessContext` / `ObjectBase.BusinessContext` 标注为可空，如实反映未接入容器时的状态。

### 其他项目

- **调整**：`Domain`、`Security`、`Modularity`、`Osba`、`Repository` / `EfCore` / `Mongo`、`Hosting` / `Azfunc`、`Endpoint` / `SourceGenerator`、`Concurrency`、`Tenancy`、`Telemetry`、`Linq`、`Mapping`、`Caching` 等全面补齐可空标注与显式校验；反射、反序列化、集合构造与依赖解析失败改为明确异常（如重定向服务或模块配置缺失抛出 `InvalidOperationException`），并保留 `IModuleSource` 返回 `null` 模块时的过滤兼容。
- **破坏性变更**：`EventAggregate.Id` 与 `TenantInfo.Id` 改为 `required`，不再支持 `new EventAggregate()` / `new TenantInfo()` 后延迟赋值，需在对象初始化器中提供标识或改用带初始化参数的构造方式。
- **行为变更**：Mapster 的 `JsonValueConverter` 对空字符串或非法 JSON 静默返回 `default`（与 AutoMapper 转换器对齐），不再向外抛出 `JsonException`。
- **修复**：`ApplicationInitializationContextExtensions` 文档与实际明确异常对齐；`HostingModule` 保留非 Web 宿主未设置 `IApplicationBuilder` 时跳过请求上下文安装的兼容行为；`DefaultPipelineProvider` 允许 `null` 构造参数，`PipelineBase.RunAsync` 对 `null` 上下文抛出 `ArgumentNullException`；`EntityCacheSaveChangesInterceptor` 在实体为空时仍先登记实体类型失效信息；自定义弱引用表终结器不再分配空数组；`LazyServiceProvider` 文档注明 `null` 结果不缓存；数据权限模型扫描收到 `null` 程序集改为显式失败；`ObjectIdSerializer<T>` 保留可空键序列化语义；`JsonValueConverter` 之外的类型转换恢复明确异常而非静默 `default`。
- **修复**：修正 `HostExtensions` XML 注释中的 `Shutdown` 引用（`CS1574`）。
- **测试**：新增异常检查扩展方法测试（`ExtensionsExceptionTests`），并同步调整测试代码以适配可空契约。

## [2026.6.4] - 2026-12-25

### 对象模型（Euonia.Osba）

- **新增**：对象图规则校验：`IObjectGraphNode` 向下子节点快照、`ObjectGraphValidator`、`ObjectGraphValidationReport`、`ObjectGraphValidationException`、`ObjectGraphDepthExceededException`、`ObjectGraphReferenceAttribute`；`ObjectBase` 新增 `ValidateGraphAsync` / `EnsureGraphValidAsync` / `GetGraphChildren`，`ObservableList<T>` 与 `ObservableDictionary<TKey,TValue>` 支持子节点枚举。
- **新增**：`EditableObject<T>.GraphValidationMode` 可选保存期策略（默认 `SelfOnly` 保持旧行为；`ChangedGraph` / `ReachableGraph` 在工厂保存前统一完整校验根与后代并聚合错误）。图校验完整重跑所有可读属性规则（包括 `LoadProperty` / 绕过写入 / 未触碰的 `[Required]`），支持推迟属性规则、`$` 统一根路径、稳定错误排序、共享节点/环去重、业务层级深度截断、节点挂起无结论（仅根挂起向整图传播，非根挂起不传染后代）、根操作范围以显式参数传给当前校验节点（不写入异步环境污染无关对象）以及未标记脏的干净根保存前校验；失败时不调用工厂保存方法，不修改节点编辑状态或脏追踪。
- **测试**：新增对象图校验测试，覆盖默认兼容、全属性校验、干净根、根/子聚合异常、集合/字典路径、嵌套聚合、共享节点、环、推迟属性规则、根/非根挂起、执行器作用域与不泄漏到无关对象、RelatedProperties 既有级联回归、属性规则去重、非 BusinessObject 节点、无读权限、外部聚合引用、删除策略、深度/截断/参数/取消、未接线配置错误与确定性排序。

## [2026.6.3] - 2026-12-24

### 应用层（Euonia.Application）

- **破坏性变更**：`BaseApplicationService` 不再默认注入 `IBus`，派生应用服务需通过构造函数自行注入；原 `Bus` 属性仅为兼容保留并标记为 `[Obsolete]`，将在下个主版本移除。

### 核心（Euonia.Core）

- **新增**：`TimeQueue<T>` 与 `TimeQueueEntry<T>`，提供零第三方依赖的线程安全内存定时队列：按到期时间与入队顺序交付、条目取消、优雅完成、幂等释放、`TimeProvider` 注入，以及超长延迟分段唤醒。

## [2026.6.2] - 2026-12-22

### 破坏性变更

- 缓存与幂等键默认绑定调用方身份：`CacheAttribute` / `IdempotentAttribute` 的自定义 `Key` 模板现在与默认键一样加上 `租户:用户` 前缀；结果确实对所有调用方共享时需显式设置 `Shared = true`。已有自定义键的缓存/幂等数据在升级后键名变化。
- 收件箱（Inbox）处理记录新增处理租约与处理权代数（`InboxHandler.LeaseExpiresAt`、`InboxHandler.Fence`），`InboxOptions.PendingReclaimGracePeriod` 语义改为租约时长（默认 5 分钟，拒绝 0 到 1 秒之间的值，`0` 表示禁用回收）。
- 重启回收不再按记录创建时间判断：仍在运行的处理程序会持续续租，只有租约过期的 Pending 记录才会被回收为 Failed。

### 核心（Euonia.Core）

- **修复**：`DequeCollection`、集合/枚举/字符串扩展、`TimeoutTask`、`WeakEventManager`、`Singleton` 等多处边界与并发缺陷。
- **修复**：`StatefulMutex.InvalidateState` 改为比较交换循环，并发推进不再丢失状态变化。
- **新增**：`IPermissionChecker` 的 `EnsureGrantedAsync(permission, cancellationToken)` 扩展方法，未授权时抛出 `ForbiddenException`，供无法使用策略授权的宿主路径（如 Azure Functions 函数内）直接判定权限码。

### 管道与模块化（Euonia.Pipeline / Euonia.Modularity）

- **性能**：`Pipeline` 缓存编译后的委托并严格校验处理方法签名。
- **修复**：模块初始化串行化，避免并发初始化竞态；修正惰性服务（`LazyServiceProvider`）的缓存键，并支持 keyed 服务。

### 领域与查询（Euonia.Domain / Euonia.Linq）

- **性能**：值对象比较属性缓存，`Equals` / `GetHashCode` 不再每次反射。
- **修复**：`Euonia.Linq` 使用不变文化转换；过滤表达式构建失败时不再静默返回全量数据。

### 应用层（Euonia.Application）

- **修复**：拦截器按显式顺序执行；授权拦截器按策略评估而非仅检查是否声明；缓存与幂等键绑定用户/租户身份。
- **新增**：`IOrderedInterceptor`，拦截器可声明显式执行顺序。
- **新增**：`CacheAttribute.Shared` / `IdempotentAttribute.Shared`，显式声明跨调用方共享键的 opt-out。
- **修复**：`CacheGroupManager` 的 `Trim` / `Remove` / `Evict` 在桶增删时加锁并使用引用比较移除，避免并发注册的键随桶整体丢失、计数失准。
- **修复**：`CacheInterceptor` / `IdempotentInterceptor` 的默认键、请求键与自定义模板键统一使用身份前缀。

### 安全（Euonia.Security）

- **修复**：scope 键写入与查询统一 `Trim` 口径，避免带空白键的权限边界不一致。

### 总线（Euonia.Bus / Euonia.Bus.Abstract / Euonia.Bus.InMemory / RabbitMQ / ActiveMQ）

- **修复**：内存总线处理器内嵌套发送不再死锁；嵌套标记改为按接收者实例的调用链追踪，发给其它同类型实例的消息仍进入其队列。
- **修复**：请求-应答默认 30 秒超时（显式 `Timeout` 优先），`SendOptions.Timeout` 生效；RabbitMQ 用本通道 TCS 捕获 `BasicReturn`，不可路由消息不再误报成功，也不再重试可能已投递的 `TimeoutException`。
- **修复**：ActiveMQ 重连重启信号量串行化。
- **修复**：收件箱引入可续期的处理租约与处理权代数（fencing），重试、回收、死信转换与状态写入均在存储层以条件操作完成；新增 `IAtomicInboxStore` 标记接口，无原子能力的存储由调度器 fail closed。
- **新增**：`IDeadLetterStore` 重放认领 API（`TryBeginReplay` / `RenewReplayLease` / `TryCompleteReplay` / `TryFailReplay`），`DeadLetterService` 并发重放同一死信时只有一方执行，完成/失败写回需代数匹配。
- **修复**：死信交接改为先写死信存储再终结源记录，交接中断的记录由调度器恢复；`TryAcquireLease` 校验重试上限，死信转换仅在记录仍为 Failed 时生效。
- **测试**：新增内存总线嵌套发送回归用例、收件箱租约/认领/回收/代数/死信交接与重放认领测试。

### 缓存（Euonia.Caching / Memory / Redis / Runtime）

- **修复**：`GetOrAddAsync` 把单飞（single-flight）缓存写入移入飞行工厂内，关闭“飞行记录已移除、缓存尚未写入”的重复执行窗口。
- **修复**：Redis 连接异步化与重试；按前缀删除兼容集群模式。

### 并发（Euonia.Concurrency / Azure / FileSystem / ZooKeeper / Redis）

- **修复**：校验租约续约节奏，观察后台释放任务，修复 ZooKeeper 释放竞态。

### 数据访问（Euonia.Repository / EfCore / Mongo）

- **修复**：正确持有事务并在释放时释放上下文资源；Mongo 按实体主键查询；事务提交后再次按实体类型失效缓存，避免提交窗口内把旧数据写回缓存。
- **调整**：保留 `EntityFilter` 与 `[EntityCache]` 的既有优先级约定，修正相关文档表述。

### 宿主、端点与多租户（Euonia.Hosting / Azfunc / Endpoint / Tenancy）

- **修复**：JWT 角色声明映射、集合类型 body 绑定、按实现类解析授权元数据；Azfunc README 移除内部开发代号示例。
- **修复**：租户 claim 只按租户 Id 解析（新增 `ITenantClaimResolveContributor` 标记，Claim 来源不再匹配可变的 Identifier），并校验非法标识、支持单租户兼容模式。
- **修复**：分区限流存储启用 `SizeLimit`，避免轮换客户端地址打爆内存与计时器。
- **新增**：`Euonia.Hosting.Azfunc` 提供 `HttpRequestExtensions`：按 MVC 口径读取查询参数（可选/默认值/必填/多值/复杂类型模型）、路由参数、请求头与 JSON/原始请求体；非 JSON 请求体返回 415，缺失或非法参数返回 400，`DateTime` 使用 `RoundtripKind` 保留时区种类。
- **新增**：`Euonia.Hosting.Azfunc` 提供 `IHost.InitializeApplication()` 扩展：初始化 `Euonia.Modularity` 模块并在宿主停止时执行模块关闭与释放，重复调用幂等。
- **新增**：Azure Functions 支持在函数类或函数方法上使用 `[RequiresPermission]` 声明式声明权限码，由 `JwtAuthenticationMiddleware` 在认证与角色检查后通过 `IPermissionChecker` 判定（单个特性内任一满足、多个特性/类与方法同时满足；`[AllowAnonymous]` 优先放行；未注册检查器 fail closed）。
- **调整**：`RequiresPermissionAttribute` 由 `Euonia.Hosting.Webapi` 下沉至共享的 `Euonia.Hosting`，`Euonia.Hosting.Azfunc` 与 `Euonia.Hosting.Webapi` 均可直接使用。

### 审计（Euonia.Auditing）

- **修复**：批量写入批窗口到期时取消挂起的读取等待者，避免等待者泄漏；写入循环停止超时后 `FlushAsync` 直接返回，关闭不再挂起。
- **调整**：`AuditingOptions.QueueCapacity` 默认改为有界 10000；`FileAuditingSpool` 单次启动最多重放 1000 条，避免停机积压一次性读入内存。

### Quartz 与工作单元（Euonia.Quartz / Euonia.Uow）

- **修复**：Quartz 构建选项按 `IServiceCollection` 隔离，不再跨宿主/测试污染；修正 Job 释放顺序；`UnitOfWork` 完成/回滚状态迁移串行化并释放上下文资源。

### 规则引擎与单元测试（Euonia.Osba / Tests）

- **修复**：Osba 字段数据原子发布、违规计数线程安全、失败的规则初始化清理干净。
- **测试**：新增 `StatefulMutex` 并发推进、`InMemoryRecipient` 跨实例投递、`MemoryCacheService` 并发单飞、收件箱租约/认领/重放等回归用例。

### 依赖与构建

- **新增**：`Directory.Packages.props` 开启传递版本固定，统一 Roslyn（`Microsoft.CodeAnalysis.CSharp` 5.12.0）版本并修复构建失败与漏洞依赖。
- **升级**：Mapster 10.0.15、MongoDB.Driver 3.14.2、protobuf-net 3.4.68、Google.Protobuf 3.37.1、RabbitMQ.Client 7.3.1、StackExchange.Redis 3.6.0、System.Collections.Immutable / System.Text.Json 等 System.* 11.0.1、Microsoft.NET.Test.Sdk 18.13.0、OpenTelemetry 系列包。
- **说明**：`CORE-5` 静态缓存阻止可收集程序集卸载的问题经评估未修改，涉及 9 个缓存点，需配合插件卸载场景统一改造。

## [2026.6.1] - 2026-12-15

### 核心（Euonia.Core）

- **新增**：`ResourceLockedException`（映射 HTTP 423 Locked）与 `UnprocessableContentException`（映射 HTTP 422 Unprocessable Entity）异常类。

### 宿主（Euonia.Hosting.Azfunc）

- **新增**：`JwtAuthenticationMiddleware` 支持 `JwtAuthenticationOptions.Authority`：从 OIDC 发现文档获取签发者与 JWKS 公钥（按 authority 缓存、支持密钥轮换），此时不再要求配置对称 `SigningKey`；`RequireHttpsMetadata` 控制元数据拉取是否要求 HTTPS。

## [2026.6.0] - 2026-12-10

### 核心（Euonia.Core）

- **新增**：`HttpStatusException` 增加接受 `int` 状态码的构造函数重载，无需先转换为 `HttpStatusCode`。
- **调整**：`UserPrincipal` / `ClaimsPrincipal` 扩展方法改用 C# 14 extension 块；实例调用语法不变，直接以静态类名 `Extensions.XXX(user)` 调用的代码需改为扩展方法语法。
- **修复**：`PropertyAccessorCache` 构建表达式时跳过索引器与非公共 getter 属性，避免类型静态构造抛 `TypeInitializationException`。
- **修复**：`ShortUniqueId` 所需缓冲区超过堆栈分配上限时改用动态数组，避免大字符集场景的堆栈溢出。

### 应用层（Euonia.Application）

- **新增**：`AuthorizationInterceptor` 支持 `[AllowAnonymous]`，在方法、接口、实现方法与实现类型任一层级声明均优先于 `[Authorize]` 放行，并缓存判定结果。
- **新增**：`IdempotentInterceptor`、`LockInterceptor` 支持 `ValueTask` / `ValueTask<T>` 返回值。
- **修复**：`CircuitBreakerInterceptor` 在 `Proceed` 同步抛出时记录失败并释放半开探测配额；非任务泛型返回值不再错误包装为 `Task<T>`。

### 数据访问（Euonia.Repository / Euonia.Repository.EfCore / Euonia.Repository.Mongo）

- **新增**：实体缓存能力：`EntityCacheAttribute` / `IEntityCache`、`EntityCacheOptions` / `EntityCachePolicy`、`IEntityCacheManager`、`IEntityCacheProvider`，以及键构建、键保护、值序列化/转换等扩展点；提供 `AddEntityCache` / `AddEntityCacheProvider<TProvider>()` / `AddLocalEntityCache()` 注册方法。
- **新增**：进程内 `LocalEntityCacheProvider` 支持容量限制、LRU/FIFO 淘汰与可选 GZip 压缩。
- **新增**：EF Core `DataContextBase.SaveChanges/SaveChangesAsync` 在持久化成功后失效受影响实体的缓存，并提供 `EntityCacheSaveChangesInterceptor`；Mongo `MongoDbContext` 在实体写入/删除成功后失效缓存。
- **行为说明**：缓存读取下沉到数据上下文层，仓储不直接处理缓存；写入路径只失效、不更新缓存，避免缓存未提交数据或数据库生成值。
- **新增**：实体缓存演进为“实体缓存 + 查询结果缓存”：EF Core 通过 `EntityCacheCommandInterceptor` 在 `DbCommand` 读取层透明缓存查询结果，Mongo 通过 `MongoDbContext.CacheQueryAsync` 提供读穿透能力，业务查询代码无需改动；`EntityCacheSaveChangesInterceptor`、`EntityCacheTransactionInterceptor` 随注册自动接入。
- **新增**：查询缓存支持 `NoCache()` 绕过，以及 `QueryCacheExpiration` / `QueryCacheMaxRows` / `QueryCacheScope` / `RequireQueryCacheScope` 配置；事务中、非确定性/会话相关函数、锁定读、流式未完整读取的结果不缓存。
- **新增**：查询缓存按全局版本令牌整体失效（写入成功后换用新令牌），实体缓存按主键精确失效；事务提交后再次失效，避免缓存未提交数据。
- **新增**：`EntityCachePolicyOverride` 支持按类型仅覆盖显式设置的策略；`IEntityCacheProvider` 增加同步 `Get` / `Set` / `Remove` 默认实现。
- **调整**：实体缓存默认绝对过期时间改为 30 分钟，`QueryCacheExpiration` 默认 5 分钟；`EntityCachePolicy.Enabled` 默认 `true`；查询缓存默认要求配置 `QueryCacheScope`。
- **新增**：MongoDB 数据上下文实现变更跟踪：仓储登记插入、更新、删除后由 `SaveChangesAsync` 统一写入，`GetTrackedEntries()` 返回当前跟踪的实体。
- **调整**：`MongoRepository` 的 `autoSave` 参数生效；`autoSave: false` 只登记变更，交由工作单元提交或显式保存，`autoSave: true` 立即写入。
- **调整**：`GetAsync(key)` 默认跟踪读取的实体，保存前对属性的直接修改会被识别为更新；`tracking: false` 可关闭跟踪。
- **修复**：插入返回传入的同一个实体实例，不再返回反序列化副本；驱动生成的主键会在保存后回写到该实例。
- **修复**：`SaveChangesAsync` 返回实际受影响的文档数，并在写入成功后刷新跟踪快照，避免重复写入。
- **修复**：`EfCoreRepository.UpdateAsync` 不再用分离实体中未加载列的默认值覆盖数据库真实值：已跟踪实体沿用 EF 变更跟踪，分离实体仅标记非默认值的标量属性（主键、并发令牌与数据库生成列除外）。
- **新增**：Mongo 多租户读取自动合并租户过滤器，写入前校验并打标 `TenantId`；租户实体必须实现 `IMultiTenantEntity`，否则写入直接拒绝。
- **修复**：Mongo `ModelBuilder` 在类型已有 BSON 映射且存在显式配置时抛出明确异常，避免 `KeyName` / `IdGenerator` / 属性映射被静默忽略。
- **测试**：新增 MongoDB 变更跟踪、实体/查询缓存、键构建与本地 provider 测试。

### 宿主（Euonia.Hosting / Euonia.Hosting.Webapi / Euonia.Hosting.Azfunc）

- **调整**：统一异常明细提取新增 FluentValidation `ValidationException` 支持，并将 System / FluentValidation / Euonia 三种校验异常统一映射为 400。
- **修复**：Azfunc `HttpContextAccessorMiddleware` 请求头字典改为不区分大小写；远程 IP 先裁剪再 `TryParse`，解析失败回退到连接地址。
- **修复**：Azfunc JWT 中间件改用 `ReflectedType` 解析授权/匿名特性，派生函数类上的类级特性不再遗漏。
- **修复**：Azfunc 限流中间件未配置限流时直接放行；`DualWindowRateLimiter` 在小时窗口取消/异常时归还已获取的分钟窗口配额；`DualWindowRateLimiterStore.TryGet` 增加空值检查。

### 总线（Euonia.Bus / Euonia.Bus.InMemory）

- **新增**：`InMemoryBusOptions.PendingQueueCapacity`（默认 10000）限制每个接收者的待处理队列；队列满时拒绝新消息并记录警告，避免无限堆积。
- **调整**：System.Text.Json 反序列化信封后把元数据中的 `JsonElement` 还原为 CLR 基础类型，修复跨进程消息的租户、用户、`traceparent` 等上下文丢失。
- **修复**：重构单播/多播处理器执行：多播并行处理器各自创建独立作用域，避免共享 `DbContext`/工作单元；单播与多播的收件箱标记、异常日志、未注册处理器空值检查保持一致；`DefaultHandlerContext` 释放时退订通道注册事件。

### 缓存（Euonia.Caching / Euonia.Caching.Memory / Euonia.Caching.Redis / Euonia.Caching.Runtime）

- **新增**：`RemoveByPrefixAsync` 支持按前缀移除缓存项，Memory/Redis 句柄实现并同步本地与远程节点；Redis 键事件按缓存键前缀过滤，避免处理其他实例的键。
- **修复**：绝对过期按条目创建时间计算剩余 TTL，缓存提升后不再重新计时；滑动过期读取时不再把旧项写回覆盖并发写入的新值。
- **修复**：Redis Lua 脚本加载与执行统一在锁内完成，`NOSCRIPT` 时重新加载；`RedisConfigurations` 的字典访问加锁，`RedisCacheManager` 使用实例唯一配置键，避免多实例/多容器串用配置。
- **修复**：Redis backplane 发送时对消息取快照并按快照清理，发送期间新加入的消息不再丢失。

### 审计（Euonia.Auditing / Euonia.Auditing.EfCore / Euonia.Auditing.Mongo）

- **调整**：跨租户查询授权从进程级静态回调改为按容器保存在 `AuditingOptions`，审计存储构造时读取，避免多容器/多租户互相覆盖；新增 `AuditingQueryAuthorizer.Authorize` / `Normalize` 授权器重载。
- **修复**：审计记录仅在最终 `TenantId` 与上下文租户一致时写入 `TenantName`，避免把目标租户名称写到操作人租户。
- **修复**：敏感数据脱敏补充 Bearer/Basic/Digest 令牌、JSON 敏感键与 URI userinfo 规则。
- **修复**：文件审计暂存拒绝包含路径分隔符/穿越的键，并校验最终路径位于暂存目录内。
- **修复**：审计批量写入使用固定批截止时间，批窗口内新记录不再无限重置 `BatchInterval`。

### 工作单元（Euonia.Uow）

- **新增**：`[UnitOfWork]` 支持 `IAsyncEnumerable<T>`：工作单元与作用域覆盖整个枚举过程，正常结束提交、提前中断或异常回滚。
- **修复**：`ChildUnitOfWork` 释放时退订父工作单元事件，避免长生命周期父级累积已释放子对象。
- **修复**：`UnitOfWork.RollbackAsync` 跳过已提交上下文并汇总回滚异常；`Dispose` 不再完全吞掉回滚失败。

### 模块化与并发

- **修复**：`ModuleManager` 初始化失败时恢复到未初始化状态，避免关闭流程对未完成初始化的模块执行 `Finalize`。
- **修复**：`AzureLockProvider` 获取租约后元数据读取/句柄构造失败时归还或删除租约，避免锁长期占用。

### Quartz

- **修复**：`DefaultJobFactory` 为每次触发创建独立异步作用域，容器注册作业与工厂创建作业分别按正确方式释放，修复从根容器解析 scoped 服务与重复释放/泄漏。

### 端点（Euonia.Endpoint.*）

- **新增**：gRPC 授权元数据支持按参数类型解析重载；Source Generator 为每个方法生成参数类型列表，泛型类型/方法以 `EUONIA003` 诊断跳过。
- **修复**：HTTP 生成器对 `List<T>` / `HashSet<T>` 等简单集合先按元素数组绑定 query 再转换，`byte[]` 不再当作简单集合；同步 `void` 方法生成 204 响应。

### 验证、安全与多租户

- **修复**：FluentValidation 验证器改为 `Transient` 注册，`DefaultValidator` / `DefaultValidatorFactory` 只持有 `IServiceScopeFactory`，避免 scoped 依赖被根容器捕获。
- **修复**：`ScopeGuard` 在授权解析器返回 `null` 时按空主体集合处理，保持 fail-closed。
- **修复**：`InMemoryTenantStore` 移除标识映射时仅删除仍指向该租户的映射，修复共享标识的租户互相覆盖。

### 破坏性变更

- `EntityCacheAttribute` 与 `IEntityCache` 由 `Nerosoft.Euonia.Domain` 迁移至 `Nerosoft.Euonia.Repository`，命名空间变更，需更新 `using`。
- `EntityCacheOptions.EntityPolicies` 的值类型由 `EntityCachePolicy` 改为 `EntityCachePolicyOverride`；移除 `EntityCacheOptions.CacheOnUncommittedSave` 与 `EntityCachePolicy.CacheOnUncommittedSave`（写入路径始终只失效、不回填）。
- 移除 `AuditingQueryAuthorizer.ConfigureCrossTenantAuthorization`；跨租户授权改由 `AuditingOptions.CrossTenantQueryAuthorizer` 按容器配置。

### 依赖

- **升级**：Refit 16.4.0 → 17.1.0（主版本）、Autofac 9.3.4 → 9.3.5、Autofac.Extensions.DependencyInjection 11.0.2 → 11.0.3、Autofac.Extras.DynamicProxy 8.1.0 → 8.1.1、Serilog.AspNetCore 11.0.0 → 11.0.1、Serilog.Sinks.File 7.0.0 → 8.0.0、Microsoft.NET.Test.Sdk 18.11.0 → 18.12.0、xunit.v3 4.0.3 → 4.0.4、xunit.runner.visualstudio 4.0.1 → 4.0.2。

## [2026.5.6] - 2026-12-07

### 宿主（Euonia.Hosting）

- **修复**：修复从 HTTP 上下文获取远程 IP 地址的逻辑，添加解析失败的处理

## [2026.5.5] - 2026-12-07

### 核心（Euonia.Core）

- **新增**：`BusinessException.Throw(...)` 静态抛出方法，提供错误代码、消息与内部异常三种重载，可直接 `throw` 或用于表达式分支。
- **新增**：`AccountLockedException` 增加 `LockoutUntil` 属性，各构造函数新增可选的锁定截止时间参数。

### 数据访问（Euonia.Repository / Euonia.Repository.EfCore / Euonia.Repository.Mongo）

- **新增**：`IRepository<TEntity, TKey>` 与 `Repository` 新增按主键读取的重载 `GetAsync(TKey key, bool tracking, ...)` 与 `GetAsync(TKey key, bool tracking, string[] includeProperties, ...)`，可指定是否跟踪变更及需要包含的导航属性；EF Core 与 Mongo 仓储均已实现。
- **调整**：`EfCoreRepository` 提取 `BuildQuery(query, tracking, properties)` 重载，统一跟踪与包含属性的处理。
- **调整**：`DeleteAsync(TKey)` 改用 `switch` 分支，行为不变。

## [2026.5.4] - 2026-12-04

### 核心（Euonia.Core）

- **新增**：`BusinessException` 增加 `Details` 与 `StatusCode` 属性，以及链式的 `WithDetails(...)` / `WithStatusCode(...)` 方法，用于在异常上附加结构化错误明细与 HTTP 状态码。

### 应用层（Euonia.Application）

- **重构**：统一行为与拦截器的常量、私有字段命名，改用集合表达式与泛型 `GetService<T>()`，清理冗余空值判断。
- **调整**：`BaseApplicationService` 的 `Bus`、`User`、`HttpRequestAccessor`、`Executor` 返回类型标注为可空，服务未注册时返回 `null`。

### 宿主（Euonia.Hosting / Euonia.Hosting.Webapi / Euonia.Hosting.Azfunc）

- **新增**：统一异常映射纳入 `BusinessException`：优先使用异常自身 `StatusCode`，其次使用类型上的 `HttpStatusCodeAttribute`，均未提供时映射为 400；`Details` 会写入响应的 `details` 字段。
- **调整**：Webapi `RequestContext.From` 与 Azfunc `HttpContextAccessorMiddleware` 的远端 IP 改为调用 `GetRemoteIpAddress()`，优先读取代理请求头，非法地址不再写入上下文。
- **修复**：`GetRemoteIpAddress` 遍历候选请求头时复制循环变量，避免闭包共享索引导致越界。

### 模块化（Euonia.Modularity）

- **调整**：`ILazyServiceProvider.GetService<T>()` 与 `GetService(Type)` 返回类型标注为可空，与未注册时返回 `null` 的契约一致。

### 测试

- **新增**：补充 `BusinessException` 状态码映射与错误明细测试，覆盖 `ExceptionExtensions` 解包及 Web API 统一 JSON 响应。

### 依赖

- **升级**：Quartz 4.7.3 → 4.9.2、protobuf-net 3.4.40 → 3.4.51、Serilog 4.4.0 → 4.4.2、StackExchange.Redis 3.4.35 → 3.5.0、coverlet.collector 10.1.0 → 10.1.1。

## [2026.5.3] - 2026-11-30

### 宿主（Euonia.Hosting / Euonia.Hosting.Webapi）

- **新增**：`HttpContext.GetRemoteIpAddress(...)` 按优先级读取代理请求头和连接远程地址。
- **调整**：Web API 移除旧自动装配选项，权限、异常处理、请求追踪与限流改为应用显式配置。
- **调整**：限流注册方法统一为 `AddRateLimiting`。

### 遥测（Euonia.Telemetry.Otel）

- **新增**：OpenTelemetry 扩展接入 Euonia 遥测。
- **调整**：装配方法统一为 `AddOtel` / `AddOtelSources`。

### 破坏性变更

- 移除 `AddEuoniaWebApi`、`UseEuoniaWebApi` 与 `EuoniaWebApiOptions`。
- `AddEuoniaRateLimiting` 更名为 `AddRateLimiting`，`EuoniaRateLimitingOptions` 更名为 `RateLimitingOptions`。
- `AddEuoniaOpenTelemetry` 更名为 `AddOtel`，`AddEuoniaSources` 更名为 `AddOtelSources`。

### 文档

- **调整**：移除迁移章节，更新宿主显式装配、快速开始与遥测示例。

## [2026.5.2] - 2026-11-28

### 宿主（Euonia.Hosting.Azfunc）

- **重构**：简化中间件与选项配置，移除不必要的启用标志。
- **调整**：删除中间件注册扩展，减少重复注册逻辑。

## [2026.5.1] - 2026-11-25

### 修复（本次审查修复）

#### 安全与密码学（Euonia.Core）

- **修复**：删除 AES/DES 硬编码默认密钥重载及 `DefaultSalt` 常量（未发布 API，直接移除）；DES 整体标注为仅限兼容遗留数据。
- **新增**：AES 提供基于 `AesGcm` 的推荐加密 API（`EncryptGcm`/`DecryptGcm`，随机 nonce + 认证标签，篡改检测）；现有 ECB 方法保留并标注"仅兼容遗留数据"。
- **修复**：RSA 加密/解密默认改用 `RSAEncryptionPadding.OaepSHA256`，新增显式 padding 重载供 Pkcs1 兼容使用。
- **修复**：`JsonNode.GetValue<TValue>` 兑现文档契约——类型不匹配时返回默认值而非抛异常；新增 `JsonArray` 终点反序列化支持。
- **修复**：`PasswordGenerator` 将字符类型校验移至随机取长度之前，消除非确定性失败；修复 `maxLength == int.MaxValue` 溢出。
- **修复**：MD5 改用 `Encoding.UTF8`（跨运行时一致）；RSA 构造函数公钥导入失败时释放已导入私钥；DES 字符串密钥 ECB 不再复用密钥作 IV；DES byte[] 重载增加显式密钥长度校验。

#### 权限体系（Euonia.Security / Euonia.Osba / Euonia.Hosting.Webapi）

- **修复**：工厂权限收集改为按运行时类型 + override/new 遮蔽并集判定，修复 DI 映射派生类时方法级 `[Permission]` 被绕过的 fail-open 回归。
- **修复**：`RequiresPermissionAttribute` 拒绝含 `|` 的权限码并复用 `ScopeKeys.Validate`，统一两入口校验口径，防止分隔符注入弱化授权。
- **修复**：`PermissionRequirement.Permissions` 改 `IReadOnlyList<string>` 防静态策略缓存污染；构造时拒绝空白码项。
- **修复**：`AddPermissionGuard` 改 `TryAddSingleton` 并将注册移至 `AddAuthorization()` 之前，避免被宿主默认策略提供程序覆盖。
- **修复**：扫描器去重键改用 `StringComparer.OrdinalIgnoreCase` 复合键，修复 Unicode 展开字符（如 ß/SS）启动误报。

#### 宿主与限流（Euonia.Hosting / Euonia.Hosting.Webapi / Euonia.Hosting.Azfunc）

- **修复**：Webapi 按 IP 限流分区改用 MemoryCache 承载 + 驱逐回调 Dispose，修复定时器永久泄漏导致的远程可触发 DoS。
- **修复**：`DualWindowRateLimiter` 新增 `TryReplenish()` 公开方法，修复 `AutoReplenishment=false` 时永久 429 锁死。
- **修复**：两宿主异常处理器对 5xx 一律返回通用消息，完整异常仅写日志，防止内部信息泄漏。
- **修复**：Azfunc JWT 中间件先解析授权特性再认证，匿名函数带过期令牌不再 401，与 Webapi 行为一致。
- **修复**：`FunctionMethodResolver` 同名重载 fail-closed 并缓存解析结果，防止授权绕过与每请求全程序集扫描。
- **修复**：`HttpContextAccessorMiddleware` 在 finally 中还原 `IHttpContextAccessor` 与 `RequestContext`，防止跨触发器上下文污染。
- **修复**：Azfunc 限流 `MemoryCache.GetOrCreate` 改用 `Lazy<T>` + 双重检查锁，修复并发竞态下实例泄漏。
- **修复**：`ExceptionExtensions.GetErrorDetails` 对 DataAnnotations `MemberNames` 过滤空白并 GroupBy 去重，防止异常处理器内再抛异常。
- **修复**：两宿主异常中间件在 `RequestAborted` 时不写响应、不记 500。

#### 数据访问与应用层（Euonia.Repository.EfCore / Euonia.Application）

- **修复**：`DataContextBase.SetEntryValues` 解耦操作人写入与时间戳/软删除转换，`GetCurrentUserId()` 为 null 时仍执行软删除，修复匿名/后台场景物理删除数据丢失。
- **修复**：Deleted→Modified 转换仅标记审计列为 `IsModified`，stub 删除不再用默认值覆盖整行数据。
- **修复**：Modified 分支访问 `IsDeleted` 前检查元数据判空，`[NotMapped] IsDeleted` 实体 SaveChanges 不再抛异常。
- **修复**：`EfCoreRepository.DeleteAsync(TKey)` 改用带全局过滤器的查询，修复绕过墓碑/租户过滤器导致的跨租户写风险。
- **修复**：`RequestContextExtensions` Headers 构建改用 `StringComparer.OrdinalIgnoreCase`，修复 HTTP/2 下元数据丢失。
- **修复**：`RequestInfoBehavior` IP 解析取 XFF 首跳并经 `IPAddress.TryParse` 校验，非法值回退 `RemoteIpAddress`。
- **修复**：`EpochTimestampGenerator` 用 `Interlocked.CompareExchange` 保证进程内严格单调，文档注明跨进程不保证唯一。
- **修复**：`EntityEntryExtensions.TrySetProperty` 增加类型兼容性检查，不兼容时跳过，兑现 Try 语义。
- **修复**：`IAuditable` XML 文档更正 `DeletedBy` 值类型语义说明。

#### 测试

- 新增 89 个回归测试覆盖上述所有修复路径（加密 GCM/OAEP/契约/边界、权限 override 并集/码校验/缓存防污染、限流分区驱逐/TryReplenish/竞态、JWT 匿名认证/重载歧义、软删除 null 用户/stub/NotMapped/过滤器绕过、HTTP/2 头大小写、IP 校验、时间戳单调等）。


### 核心（Core）

- **新增**：`Extensions.GetValue<TValue>` 按点/斜杠路径读取 `JsonNode`，路径不存在时返回默认值。

### 安全与密码学（Euonia.Core）

- **新增**：`Euonia.Core` 在 `Nerosoft.Euonia.Security` 下提供 `Cryptography.AES`/`DES`/`SHA`/`MD5`/`Base64`/`RSA`、`PasswordComplexity`/`PasswordGenerator`、`RandomUtility`。
- **安全说明**：AES/DES 使用 ECB + PKCS7，ECB 不隐藏明文模式；MD5 不具备抗碰撞性。新数据应使用带随机 IV 的 AES 与 SHA-256。

### 宿主（Hosting）

- **新增**：`Euonia.Hosting.Webapi` 提供 `AddEuoniaWebApi` / `UseEuoniaWebApi`，组合控制器、统一异常响应、OpenAPI、健康检查与 CORS；并提供 `AddPermissionGuard` 与 `AddEuoniaRateLimiting` / `UseEuoniaRateLimiting`。
- **新增**：`Euonia.Hosting.Azfunc`（仅 `net10.0`）提供 `AddEuoniaFunctions` / `UseEuoniaFunctions`、请求上下文中转、请求追踪、JWT 认证、函数级双窗口限流、异常中间件与 `FunctionBase<T>`；并支持 Security 体系（`ClaimsPrincipal`、`UserPrincipal`、`AddEuoniaFunctionsSecurity`、`IPermissionChecker`）。
- **新增**：`JwtAuthenticationMiddleware` 校验 Bearer JWT，并按函数/类型上的 `[Authorize]` 角色与 `[AllowAnonymous]` 执行认证；基于策略的授权仍使用 `IPermissionChecker`。
- **修复**：`AddJwtAuthentication` 将 `JwtAuthenticationOptions.Audience` 写入 `ValidAudience`；Azure Functions 对 `[AllowAnonymous]` 先放行 JWT 校验，并支持方法/类型上的多个 `[Authorize]` 特性。
- **完善**：`AddEuoniaWebApi` 归一化空的 CORS 来源并校验健康检查路径；JWT 校验失败与角色不足分别返回 401/403。
- **调整**：Web API 请求追踪与权限、流控适配迁移到 `Euonia.Hosting.Webapi`；异常处理改用 ASP.NET Core 内置 `UseExceptionHandler()` + `EuoniaExceptionHandler`。
- **调整**：`Euonia.Hosting.Azfunc` 依赖 `Euonia.Hosting`，复用其用户主体、权限、异常映射与限流核心，不再直接依赖 `Euonia.Security`。
- **新增**：`Euonia.Hosting` 公开 `ExceptionExtensions` 的异常状态码/消息/明细映射，供 Web API 与 Azure Functions 共用。
- **调整**：ASP.NET Core 权限授权适配（`AddPermissionGuard`、`[RequiresPermission]`、`PermissionPolicyProvider`、`PermissionAuthorizationHandler`）与流控适配（`AddEuoniaRateLimiting` / `UseEuoniaRateLimiting`）迁移到 `Euonia.Hosting.Webapi`；`Euonia.Hosting` 仅保留 `DualWindowRateLimiter` 核心。

### 应用层（Application）

- **新增**：`RequestInfoBehavior` 将请求追踪标识、IP、User-Agent、Referer 与客户端名称/版本写入消息元数据，并在 `ApplicationModule` 中默认注册。
- **新增**：`DomainMessageConvention` 按 `ICommand` / `IEvent` / `IRequest<>` 将领域消息分类为单播、多播或请求。

### 数据访问（Repository）

- **新增**：`Euonia.Repository.EfCore` 的 `DataContextBase` 增加自动审计与软删除（按四个审计接口写入，操作人字段名可重写，默认 `CreatedBy` / `UpdatedBy` / `DeletedBy`），并增加 `EntityEntryExtensions.TrySetProperty`、`EpochTimestampGenerator`、`EfCoreRepository.SetOf<T>` / `LookupAsync`。
- **新增**：`Euonia.Repository` 的 `IRepository` 增加 `GetAsync` / `FindAsync` / `CountAsync` 查询委托重载与 `DeleteAsync(TKey)`；`IAuditable<TUser>` 增加 `DeletedBy`、`DeletedAt`、`IsDeleted`，`UpdatedBy` 改为可空。
- **升级提示**：`IAuditable<TUser>` 新增成员，现有实现需补齐；`DataContextBase` 在 `AutoSetEntryValues` 为 `true` 时写入这些字段。
- **变更**：`IHasUpdateTime.UpdatedAt` 改为 `DateTime?`，实现类与 EF 映射需允许 `null`。

## [2026.5.0] - 2026-11-13

### 全库

- **目标框架**：移除 `netstandard2.1` 支持；当前 Source 库项目面向 `net10.0` / `net11.0`，测试与示例项目面向 `net11.0`。删除相关条件编译分支、仅 netstandard 使用的包引用与 `ArgumentAssert` 兼容 polyfill（改用 `ArgumentNullException.ThrowIfNull`）。
- **可空引用类型**：所有项目（含测试与示例）启用 `<Nullable>enable</Nullable>`，公开 API 补充可空性标注。
- **消息信封契约**：`IMessageEnvelope` / `IMessageContext` 的 `RequestTraceId`、`Authorization` 改为 `string?`，
  `User` 改为可空；请求作用域外或外部消息未携带时确实为 `null`，不再用 `null!` 掩盖。
- **消息完成/回复事件**：`MessageRepliedEventArgs.Result` 改为 `object?`；`MessageHandledEventArgs.MessageId` 与
  `MessageContext.Complete(string?)` 允许 `null`，用于“仅完成通知、无响应结果”的语义。
- **行为变化**：`RoutedMessage.GetTypeName()` 在元数据缺失时返回 `string.Empty`（原为 `null`）；
  `MessageBusOptions.DefaultTransporter` 默认值改为 `string.Empty`（原为 `null`）；`BusinessException.Code`、
  若干校验消息默认值由 `null` 改为 `string.Empty`。
- **Source-level 兼容性**：`ICacheManager` 的泛型方法新增 `where TKey : notnull` 约束（二进制兼容，
  未约束泛型调用方可能产生 CS8714 警告）。
- **异常类型**：`Lambda.GetAttribute` / `GetAttributes` 在表达式无法解析出成员时抛出 `ArgumentNullException`
  （原为 `NullReferenceException`）。

### 平台能力（Tenancy / Auditing / Telemetry）

- **新增产品包**：`Euonia.Tenancy`、`Euonia.Auditing`、`Euonia.Auditing.EfCore`、`Euonia.Auditing.Mongo`、`Euonia.Telemetry`、`Euonia.Telemetry.Otel`，均面向 `net10.0` / `net11.0`。
- **执行上下文**：新增 `Nerosoft.Euonia.Execution`（`ExecutionContextValues` / `AmbientExecutionContext` / accessor / scope factory），Tenant / User / Correlation 只维护一份来源；后进先出恢复，乱序释放不覆盖。
- **多租户**：租户作用域（普通 / 隔离 / 跨租户）、解析链（Claim / Host / Route / Header / Message）、配置与缓存存储、写入守卫；EF 影子属性 `tenant_id` + 命名过滤器 `Tenant`、DatabasePerTenant 连接路由、SharedSchema 模型缓存键、Mongo 过滤与写入打标、Quartz 作业租户作用域、缓存键前缀与 `RemoveByPrefixAsync`。
- **审计**：`IAuditingRecorder` 作用域/动作模型、Castle 拦截器（`[Audited]`，Order -1000）、HTTP 中间件、Bus 参与者、参数脱敏、内存/EF/Mongo 存储、查询与按时间保留、文件 durable spool。
- **遥测**：`TelemetrySource` / `TelemetryActivity`、标签脱敏与上下文补充、W3C 传播、Bus 消费 Span、HTTP 标签补充、OpenTelemetry 显式源目录与 Resource 接入。
- **消息**：`MessageContext.Transport`、`IMessageExecutionScopeParticipant`、`MessageExecutionResult`（Skip / DeadLetter）、租户与审计参与者；发布侧把租户 / 用户 / `traceparent` 写入信封元数据。
- **破坏性变更**：
  - `SensitiveDataAttribute` / `SensitiveDataMasker` 从 `Nerosoft.Euonia.Application` 迁至 `Euonia.Core/Security`（命名空间 `Nerosoft.Euonia.Security`）。
  - 软删除查询过滤器改为命名过滤器 `Tombstone`（EF 不允许匿名与命名混用）；`IgnoreQueryFilters()` 仍忽略全部过滤器。
  - `IMessageContext` 新增 `Transport` 成员；自定义实现需补齐。
  - `IMessageExecutionScopeParticipant` 采用“异步决议 + 同步安装”模型：`EnterAsync` 只计算，返回 `Install` 委托由执行作用域同步调用。
  - 应用服务代理新增 `IOrderedInterceptor`；`AuditingInterceptor` 固定最外层。
- **测试**：Core 103、Repository 14、Application 196、Bus 157、Bus.InMemory 33、Caching.Default 5。

### Euonia.Endpoint

- **新能力族**：新增 `Euonia.Endpoint`、`Euonia.Endpoint.Http`、`Euonia.Endpoint.Grpc`、`Euonia.Endpoint.SourceGenerator`。
- **契约特性**：`ExposeWebApiAttribute`（`Prefix` / `Route` / `Method` 字符串数组）与 `ExposeGrpcAttribute`（`Prefix` / `Route` / `GrpcMethod`）。
- **HTTP**：运行时扫描 + Source Generator 生成强类型 Minimal API 映射；支持开关 `Euonia:Endpoint:Http:EnableExposeApplicationServiceAsWebApi`。
- **gRPC**：基于 `protobuf-net.Grpc` 的代码优先服务，Source Generator 生成 `[Service]` 契约与适配器，支持 unary/server/client/duplex streaming；开关 `Euonia:Endpoint:Grpc:EnableExposeApplicationServiceAsGrpc`。
- **proto 导出**：`EndpointProtoExporter` 使用 `protobuf-net.Grpc.Reflection` 生成 `.proto`；当前类型映射沿用 protobuf-net 内建 BCL schema。
- **测试**：新增 `Euonia.Endpoint.Http.Tests` 与 `Euonia.Endpoint.Grpc.Tests`。
- **路由冲突**：区分“生成路径已映射”和“运行时方法间冲突”；后者按 `ThrowOnRouteConflict` 抛异常或记警告。
- **参数绑定**：空 body 的必填引用类型返回 400；绑定异常区分 400/500，Problem `detail` 不再外泄原始异常消息。
- **Generator 对齐**：跳过 `HttpContext` / `IFormFile` / `IAsyncEnumerable` 等运行时拒绝或特殊处理的签名；按参数类型精确匹配重载；`GrpcMethod` 与流式签名不一致时报诊断并跳过。
- **安全默认值**：HTTP 与 gRPC 的 `RequireAuthorization` 均默认 `true`。
- **gRPC 注册**：生成适配器仅在开关开启时注册；重复 `Prefix + Route` 自动跳过。
- **扫描范围**：HTTP 与 gRPC 均支持 `ScanAssemblies` / `ScanEntryAssembly`（HTTP 另支持 `ScanNamespaces` / `ScanTypes`）；未配置时只扫描入口程序集，不再回退到所有模块程序集。
- **认证特性继承**：HTTP 端点元数据会合并接口方法、实现类、实现方法上的 `[Authorize]` / `[AllowAnonymous]`。
- **生成路径 body 语义**：生成端点的空 body、JSON `null`、非法 JSON 与非 JSON Content-Type 统一返回 400，与运行时兜底一致。
- **扫描范围一致性**：`ScanNamespaces` / `ScanTypes` 同时作用于生成路径和运行时兜底；命名空间匹配按段边界判断。
- **gRPC 启动校验**：生成契约对应的应用服务未注册时默认在 `MapDynamicGrpcEndpoint` 抛出；新增 `ThrowOnUnregisteredService`。
- **gRPC 认证元数据**：实现类上的 `[Authorize]` / `[AllowAnonymous]` 会合并到 gRPC 服务端点元数据。
- **路由与类型细节**：运行时兜底支持部分动词预留（如同一路由生成 PUT、运行时补 PATCH）；`TimestampValue` 修正 1970 年之前的时间小数秒；生成参数名对 C# 关键字安全转义。
- **SourceGenerator 工具链**：Roslyn 包升级到 5.9.0；项目目标 `netstandard2.0;net10.0`，NuGet 包只携带 `netstandard2.0` analyzer。
- **注册/映射方法命名**：`AddEndpointWebApi` → `AddDynamicHttpEndpoint`、`MapEndpointWebApi` → `MapDynamicHttpEndpoint`、`AddEndpointGrpc` → `AddDynamicGrpcEndpoint`、`MapEndpointGrpc` → `MapDynamicGrpcEndpoint`。
- **多实现授权**：HTTP/gRPC 仅在接口只有一个实现时合并实现类/方法认证特性；多实现时只用接口元数据，避免任一实现 `[AllowAnonymous]` 误放开端点。
- **gRPC 插件**：明确 gRPC 仅支持编译期生成；未生成映射但包含 `[ExposeGrpc]` 的程序集在映射时记录 Warning。
- **生成器对齐**：gRPC 跳过带默认值参数的方法；HTTP 拒绝 ref struct 参数；简单集合生成 `[FromQuery]`；运行时支持 `IReadOnlySet<T>`；`nint`/`nuint` 按简单类型处理；生成参数名规避 `__` 保留前缀。
- **错误响应**：生成路径 body 绑定失败返回与运行时一致的 ProblemDetails；gRPC 未注册服务在跳过时记录 Warning；gRPC 程序集解析失败记录 Warning。
- **可选集合**：缺失的可选 query 集合参数返回空集合而不是 `null`。
- **gRPC 方法级授权**：新增 `GrpcMethodAuthorizationInterceptor`，按生成的方法描述符读取接口/实现方法上的 `[Authorize]` / `[AllowAnonymous]` 并执行策略校验。
- **增量与兜底性能**：生成器只缓存运行时引用布尔值，避免 `CompilationProvider` 每次编辑触发全量重算；运行时集合绑定在 descriptor 构建阶段缓存工厂。
- **数值与调用**：`DurationValue` 负小数改为 floor + 正 `Nanos`；反射调用生成映射时解包 `TargetInvocationException`；删除 HTTP 生成器死变量。

### Euonia.Modularity

- **模块依赖图**：加载阶段新增循环依赖、模块依赖自身与非法模块类型校验，错误信息包含具体模块；模块描述符的依赖快照改为不可变列表，并按类型字典查找依赖（O(1)）。
- **应用程序生命周期**：`Initialize` / `Shutdown` / `Dispose` 幂等且线程安全；新增 `IsInitialized` / `IsShutdown`；初始化后拒绝更换服务提供程序，关闭后拒绝再次初始化。
- **模块生命周期**：生命周期参与者改为在当前初始化/关闭作用域中解析，支持作用域依赖；重复初始化与卸载自动忽略；`ModuleManager` 暴露 `IsInitialized`。
- **异步生命周期**：`IModuleContext`、`IModuleLifecycle`、`IModuleManager`、`IApplicationWithServiceProvider`、`IModularityApplication` 均新增异步方法；异步方法未重写时回退到同步方法，二者都重写时异步路径只执行异步版本。
- **异步应用创建**：新增 `ApplicationFactory.CreateAsync(...)`、`ApplicationWithServiceProvider.InitializeAsync(...)`、`ShutdownAsync(...)` 与 `DisposeAsync()`，支持在模块服务配置和初始化阶段使用 `await`。
- **插件式模块**：新增 `IModuleSource` / `DelegateModuleSource` / `FileModuleSource` / `FolderModuleSource` 与 `ApplicationCreationOptions.ModuleSources`、`AddModuleFolder`、`AddModuleFiles`，用于加载启动模块依赖图之外的额外模块；排序时若存在模块依赖启动模块，不再强制把启动模块移动到末尾。
- **自动注册**：同一程序集只扫描一次，避免多模块同程序集导致服务重复注册；支持一个类型声明多个 `ExportService` 特性（修复原先的 `AmbiguousMatchException`）；新增 `[DisableAutomaticRegistration]`、`IncludeSelf`、`AddAssemblyOf(Type)` / `AddTypes(...)`；`OnExposing` 与 `Registry` 回调现在真正参与注册流程。
- **命名服务**：命名注册表由全局静态字典改为每个 `IServiceCollection` 独立存储，修复多容器之间名称冲突与泄漏；新增按名称取默认值重载。
- **延迟服务提供程序**：修复键控默认值重载完全忽略已注册服务的问题；默认值结果同样按标识缓存；补充参数校验与线程安全说明。
- **配置**：显式传入的 `IConfiguration` 不再被忽略；环境名未指定时回退读取 `DOTNET_ENVIRONMENT` / `ASPNETCORE_ENVIRONMENT`；新增 `ReloadOnChange`，构建过程不再修改传入选项；`GetConfiguration` 不再因配置不是根配置而返回 `null`。
- **模块查找**：新增 `FindModule` / `GetModule` / `TryGetModule` / `IsModuleLoaded` 扩展方法。
- **代理注册**：合并重复的 `AddProxied*` 实现，新增按 `ServiceLifetime` 注册的 `AddProxied(...)`；注册时校验服务类型必须为接口且实现类型可赋值。
- **测试**：新增 `Euonia.Modularity.Tests`，覆盖模块排序/循环依赖、自动注册、多个导出特性、命名服务隔离、延迟解析、配置构建与应用生命周期幂等性。
- **API 变更**：`ExportServiceAttribute.ServiceTypes` 改为只读列表；`IServiceRegistrationContext` 增加 `Services` / `Lifetime` / `ExposedTypes`；`IModularityApplication` 与 `IModuleManager` 增加状态属性；移除始终被注释的 `DependencyAttribute.cs` 与未使用的 `ServiceRegistrationAction.IsClassInterceptorsDisabled`。

### Euonia.Quartz

- **Quartz.NET 4.6.2**：迁移到 Quartz 4 API。配置入口由 `IServiceCollectionQuartzConfigurator` 改为 `IQuartzBuilder`；
  `QuartzOptions.Scheduling` 改为 `OverwriteExistingData`（原 `OverWriteExistingData`）；调度器设置移入 `QuartzSchedulerOptions`；
  `IJob` / `IJobFactory` / `IJobStore` / `IThreadPool` / `ITypeLoader` 等 SPI 类型移至 `Quartz.Extensibility`。
- **目标框架**：`Euonia.Quartz` 随全库升级为 `net10.0` / `net11.0`，不再限制为单一目标框架。
- **依赖**：移除已合并进 `Quartz` 包的 `Quartz.Extensions.DependencyInjection` 与 `Quartz.Extensions.Hosting`。
- **行为对齐**：`SchedulerId = "AUTO" / "SYS_PROP"` 映射为 `GenerateInstanceId`；两个 `InterruptJobsOnShutdown*` 标志合并为
  `ShutdownJobInterruption`；`MisfireThreshold` 通过 `quartz.jobStore.misfireThreshold` 同时作用于内存与持久化存储；
  `SetProperty` 改为在注册调度器前注入扁平属性，确保配置桥接真正生效。
- **修复**：`BackgroundBuildOptions` 单例从未初始化导致 `AddQuartz` 抛 `KeyNotFoundException`；同时写入
  `IgnoreDuplicates` 与 `OverWriteExistingData` 触发 Quartz 4 启动校验失败。
- **移除/限制**：Quartz 4 不再提供专用线程池与零大小线程池，`UseDedicatedThreadPool` / `UseZeroSizeThreadPool` 会抛出
  `NotSupportedException`，请改用 `UseDefaultThreadPool` 或 `UseThreadPool<T>`。

### 权限系统（Euonia.Security / Euonia.Osba）

- **新增：权限码单维度任意字符串**：`[Permission]` 的权限码不再拆成「资源 + 操作」，任意非空字符串
  （可含 `:`、`-`、`.`）都是合法码；冒号只是命名习惯，不是结构。首尾空白在读取时裁剪，码与策略标识
  一律忽略大小写。
- **新增：`[Permission]` 零配置发现**：类型级（含继承链）与**将被调用的那个方法**级（含 override 链）
  声明直接生效，新增权限码或新增操作都不需要修改 `AddPermission`；
  `services.AddPermission(p => p.Scan(typeof(Order).Assembly))` 即完整配置。方法级声明只在该方法被宿主
  工厂调用时生效，不波及同类型的其它方法。
- **新增：`IPermissionRequirementSource` / `PermissionRequirements`（Core）**：按「类型 + 将被调用的方法」
  回答权限要求；`PermissionRequirements.For(Type, MethodInfo?)` / `Merge` / `Adapt` 提供带缓存的读取、
  按「码 + 角色」去重与旧契约适配，判定路径不再新增反射。
- **新增：`PermissionOptions.Requirements(IPermissionRequirementSource)`**：权限码来自数据库 / 配置表 /
  既有鉴权系统时登记要求来源，与声明取并集（增量，不是替换）；`Scan` / `NoModels` 语义不变。
- **新增：启动期声明校验**：空权限码（且未声明角色）、保留前缀 `@`、同一成员重复声明同一个码，
  在注册期**一次报全**（`IDS_PERMISSION_CODE_EMPTY` / `IDS_SCOPE_CODE_RESERVED_PREFIX` /
  `IDS_PERMISSION_CODE_DUPLICATE`），不再等到运行期才发现声明永远匹配不上。
- **变更：旧 API 标记 `[Obsolete]`**：`PermissionOptions.OnAttributeOrName` / `OnMethod` / `Source` /
  `NoOperationCodes`、`IPermissionCodeSource`、`ObjectPermissionCodeSource` 全部保留（编译警告 CS0618，
  不是错误），旧来源仍作为并集的一份参与判定；新代码请改用 `Requirements` / `IPermissionRequirementSource`。
- **破坏性变更**：
  - **B1**：未在旧配置里声明的操作方法，其方法级 `[Permission]` **现在也会生效**（修复「漏配置即放行」）；
    确实不该被约束的方法请删除其声明。
  - **B2**：同一操作下多个入口方法的要求**不再互相叠加**，只取实际被调用方法的要求；需要叠加时把两个码
    写在同一方法上或写到类型级。
  - **B3**：`ObjectBase.CanPerformOperation(operation)` 只含类型级与旧来源要求，**不含方法级**；它是查询
    入口而不是闸门，需要在方法级码上分支时用 `IPermissionChecker.IsGranted("order:update")`。
- **测试**：1360 total / 0 failed / 13 skipped（基线 1329 + 新增 31）。

### Euonia.Osba

- **规则基类拆分**：新增 `ObjectRuleBase` / `PropertyRuleBase` 与 `IObjectRule` / `IPropertyRule` 契约。
  `IRuleBase` 不再暴露 `Property`；对象级规则继承 `ObjectRuleBase`（无 `Property`），属性级规则继承
  `PropertyRuleBase`（`Property` 保证非空）。`RuleManager` 按 `IPropertyRule` 分类属性规则，其余规则归为对象级。
- **易用性：属性注册推断类型**：新增 `RegisterProperty(Expression<Func<T, TValue>>, ...)` 重载，
  可直接写 `RegisterProperty(p => p.Name)`，无需显式泛型参数，值类型也不再装箱。
- **易用性：读取执行器**：新增 `FetchActuator<T>` 与 `IActuator.For<T>().Fetch(...)`；
  读取只调用工厂读取方法，不触发保存，便于把「读取 → 处理」也纳入执行器管道。
- **扩展性：生命周期回调**：新增 `IObjectLifecycle` 与 `OnSavingAsync` / `OnSavedAsync` /
  `OnExecutingAsync` / `OnExecutedAsync` 四个可覆写回调，用于审计、缓存失效、事件收集等横切逻辑。
- **性能**：规则内部结果由 `Tuple` 改为 `ValueTuple`，减少属性检查路径的元组分配；
  库内异步路径统一 `ConfigureAwait(false)`，避免同步上下文捕获与线程跳转。
- **性能：执行器空管道快路径**：没有 `Handle` / `Behavior` / `IActuatorBehavior` 时，
  执行器直接执行「后续处理 → 终结」，跳过管道组件快照与委托组合；`FetchActuator` 从
  1.41 µs / 2.69 KB 降至 1.28 µs / 1.98 KB（ShortRun）。
- **测试**：新增 25 个用例，覆盖属性类型推断、读取执行器、生命周期回调、领域对象控制、规则服务解析、外部规则注册、自定义工厂与旧公共 API 兼容性。
- **API 兼容性**：新增 5 个回归测试，覆盖旧 `RegisterProperty` 表达式重载、`IFieldData` / `IRuleContext` 默认接口成员、旧 `BusinessObjectFactory` 构造函数，以及宿主注册的自定义 `IPipeline` 仍会执行。
- **文档**：新增 `Source/Euonia.Osba/DESIGN.md`，集中记录业务模型定位、与 DDD/MVVM 的关系、对象模型、规则、工厂、执行器、性能与 API 兼容性设计。
- **基准**：新增 `DomainControlBenchmarks` 与 `RuleAndFactoryBenchmarks.FetchActuator`；
  ShortRun 参考值：属性写 44 ns / 24 B、带一条属性规则写 134 ns / 304 B、
  `GetOriginalValue` 8 ns / 0 B、`RejectChanges` 100 ns / 112 B、`FetchFactory` 1.09 µs / 1.52 KB、`FetchActuator` 1.28 µs / 1.98 KB。
- **修复：`FieldManager` 可绕过属性写入控制**：`FieldDataManager.GetFieldData` 与 `MarkAllAsUnchanged` 收窄为 internal；公开的 `FieldManager` 只保留元数据、`FieldExists` 与 `GetOriginalValue` 查询，外部不再能通过 `FieldManager` 取得已挂接的真实字段对象、直接写值或清空基线。
- **修复：属性改回原值后仍为脏**：`FieldData<T>.SetValue` 现在按当前值与基线重新计算 `IsChanged`；
  直接赋值路径通过 `OnPropertyValueChanged` 在值回到基线时从 `ChangedProperties` 移除该属性，
  子对象/集合内容变化仍保持父对象为脏；绕过规则检查的写入仍保留变更追踪，只是不触发通知/规则；
  内部修改真实字段后可用 `RefreshChangedProperties()` 重新同步脏状态。
- **领域对象控制：原始值与回滚**：`IFieldData` 增加 `OriginalValue`；`BusinessObject<T>` 增加
  `GetOriginalValue` / `GetOriginalValues` / `GetChangedValues` / `IsDirty` / `RejectChanges`；
  `FieldData<T>` 用独立的变更标记记录基线，历史深度为 0 时也能正确判断 `IsChanged`。
- **领域对象控制：状态机**：`MarkAsNew/Changed/Deleted` 改为 virtual 并统一经过 `TransitionTo`；
  派生类可重写 `CanTransitionTo` 禁止非法迁移，通过 `StateChanged` 观察状态变化。
- **领域对象控制：装载与属性访问**：`IsLoading`、`BeginLoad` 开放给派生类；
  `GetProperty(IPropertyInfo)` / `SetProperty(IPropertyInfo, object)` 改为 virtual，便于派生类完全接管属性访问。
- **规则扩展**：`IRuleContext` 增加 `ServiceProvider` 与 `GetService<T>()`，规则可在执行时从目标对象的当前作用域解析服务，而不必把 Scoped 依赖塞进共享规则实例。
- **规则扩展**：`RuleManager.AddRule(IRuleBase)` 公开，宿主/插件可通过 `IRuleRegistry.GetRules(type).AddRule(rule)` 在 `AddRules()` 之外注册类型级规则；线程安全，并使规则缓存失效。
- **工厂扩展**：`BusinessObjectFactory` 的公开操作方法与 `GetObjectInstance` / `WithActivator` / `WithActivatorAsync` 改为 virtual，宿主可派生工厂接管实例创建、注入或操作流程。
- **严格化工厂边界**：工厂方法返回 `ValueTask`/`ValueTask<T>` 时会被真正等待；
  解析到 `EditableObject<T>`/`ServiceObject<T>` 的基类空实现时抛 `NotSupportedException`，
  不再“保存成功但什么也没做”；反射调用抛出的业务异常不再被 `TargetInvocationException` 包裹。
- **统一字段视图**：`ref` 字段写入同步到 `FieldData`，规则与 DataAnnotations 通过 `ReadProperty`
  能读到真实值；字段装载不再记录历史，装载后 `IsChanged` 正确复位。
- **只读对象装载边界**：`LoadProperty` 增加 `CanLoadProperty` 钩子；工厂方法执行期间自动进入
  按异步流隔离的装载作用域，外部对只读对象的装载抛 `SecurityException`。
- **删除幂等**：删除成功后对象复位为 `None`，重复 `SaveAsync` 不再重复删除。
- **规则范围栈**：嵌套/并发执行器的操作级规则范围不再互相覆盖；同步规则走无状态机快路径。
- **环境上下文去副作用**：`BusinessContextAccessor` 构造函数不再写静态 `AsyncLocal`，
  必须显式 `SetCurrent`/`Clear`。
- **性能**：移除 Rx 依赖与每字段 `BehaviorSubject`；撤销历史改为环形缓冲区；属性元数据按类型缓存、
  字段值改为索引数组；工厂方法缓存改为强类型键；属性通知无订阅者时零分配。
  稳态属性写约 **0.24 µs / 24 B**（原 0.66 µs / 464 B），带一条规则的写约 **0.79 µs / 0.30 KB**
  （原 2.18 µs / 1.5 KB），无持久化 `SaveAsync` 约 **2.25 µs / 1.14 KB**（原 4.53 µs / 2.6 KB）。
- **基准**：新增 `Benchmarks/Euonia.Osba.Benchmarks`；新增 13 个回归测试（共 253 个）。
- **未包含**：EF Core 物化拦截器与部分更新（不引入 EF Core 依赖）；criteria 写入口在无持久化
  抽象时仍只能后置判定，已通过诊断告警提示改用 `Fetch → 判定 → Save`。

#### M4：装配、诊断与易用性

- **`AddBusinessObject` 返回 `IServiceCollection`**，新增 `AddOsbaOptions` 风格的
  `AddBusinessObject(Action<OsbaOptions>, params Assembly[])`；`OsbaOptions` 提供
  `ValidateOnStartup`、`StrictFactoryMethods`、`EnableDiagnostics`、`DiagnosticLevel`。
- **启动期校验**：`OsbaStartupValidator` 检查工厂方法签名、`[Inject]` 可解析性、属性元数据与
  缺失的持久化方法；`OsbaConfigurationException` 聚合 Error 级诊断。默认关闭，生产宿主显式开启。
- **容器级规则注册表**：新增 `IRuleRegistry`/`RuleRegistry`，每个容器独立；无 `BusinessContext`
  时回退到进程级 `RuleManager`。测试、租户、插件之间不再共享类型级规则。
- **`ValidationState`**：新增 `NotValidated / Valid / Invalid` 三态；属性变更会将其置回
  `NotValidated`，避免把“没校验过”误当“通过”。
- **API 收敛**：`IObjectFactory.InsertAsync(criteria)` 与 `ExecuteAsync(criteria)` 标记为
  `[Obsolete]`，提示改用 `CreateAsync + SaveAsync` / `CreateAsync + ExecuteAsync(target)`。
- **可观测性**：新增 `ActivitySource("Euonia.Osba")`、`Meter("Euonia.Osba")` 与
  `ILoggerFactory` 回退；指标覆盖保存、授权、规则耗时与失败次数。
- **文档**：修正 README 继承图、规则共享边界、`BusinessContextAccessor` 显式上下文、
  删除幂等、`ValueTask` 工厂与启动期校验说明。
- **测试**：`Euonia.Osba.Tests` 当前总计 276 个（含 M4 与子对象图回归）。

#### ServiceObject：从 CommandObject 重命名并拆出变更追踪层级

- **`CommandObject<T>` / `ICommandObject` 重命名为 `ServiceObject<T>` / `IServiceObject`**：
  名字直接对应“封装一次独立业务操作”的定位。
- 公共根由 `BusinessObject` 重命名为 **`ObjectBase`**；`ObjectBase<T>` 只负责属性注册
  （`RegisterProperty`）与公共对象能力。
- `BusinessObject<T>` 作为 `ObjectBase<T>` 的派生类，独占变更追踪
  （`ChangedProperties` / `HasChangedProperties` / `AcceptChanges` / `PropertyHasChanged`）。
  非泛型 `BusinessObject` 已移除；需要公共能力的代码改用 `ObjectBase`。
- **`ServiceObject<T>` 改为直接继承 `ObjectBase<T>`**，不再继承 `BusinessObject<T>`：
  保留属性、规则、上下文与权限能力，但没有脏状态/变更追踪/`SaveAsync`，
  与“独立业务操作对象”的定位一致。
- 执行器/构建器/行为（`ActuatorBase`、`ActuatorBuilder`、`IActuatorBehavior`、
  `Actuator.For`、`CreateActuator`）的泛型约束从 `BusinessObject<T>` 放宽为 `ObjectBase<T>`，
  服务对象与可编辑对象共用同一条管道，但生命周期语义分离。
- 新增 `IOsbaObject`（所有 Osba 对象的公共契约：属性存储 + `IUseBusinessContext`）。`IBusinessObject` 改为
  `IOsbaObject + INotifyPropertyChanged + INotifyPropertyChanging`；
  **`IServiceObject` 改为 `IOsbaObject + IHasRuleCheck`**，不再继承 `IBusinessObject`，
  因此服务对象不承诺属性变更通知，也不暴露可编辑对象契约。

#### 子对象图：父对象通知与规则绕过传播

- `ObjectBase` 增加父子链接：子对象属性变化时，父对象上持有该子对象的属性会被标脏并发出
  `PropertyChanged`；变更沿父链逐级上浮，支持多父对象与祖父层级。
- `BypassRuleChecks` 沿父链向下穿透：父对象进入绕过作用域时，子对象（含 `ObservableList` 中的元素）
  同样处于绕过状态；子对象自身的绕过不会反向影响父对象。嵌套 `using` 只恢复“自身”的绕过值，
  不会把父对象传播的绕过状态固化为自身状态。
- `ObservableList<T>` / `ObservableDictionary<TKey,TValue>` 实现 `IChildGraphNode`：元素/值自动挂到父对象；
  元素属性变化直接通知父对象，集合增删/字典项变化同样通知父对象。替换/移除子对象或容器时自动解除链接，
  `Dispose` 会清理父链。

## [2026.4.5] - 2026-10-19

从根上重构消息处理的生命周期：服务提供程序不再通过异步流环境隐式传递，改为显式作用域；
请求上下文仍作为流级信息传播，但不再承担服务定位职责。
变更规模：28 个源文件（含 6 个新增、3 个删除）、示例与测试同步迁移；新增回归测试 19 个。

### 变更

- **服务访问器改为作用域服务**：`IServiceAccessor` 注入当前作用域的 `IServiceProvider`，
  删除 `AsyncLocal`、兜底作用域、`ServiceProvider` setter 与 `TryGetServiceProvider`。
  单例组件不再可能捕获某个请求的 provider，未释放的兜底作用域随之消失。
- **请求上下文访问器改为作用域服务**：`IRequestContextAccessor`/`RequestContextAccessor`
  直接解析当前作用域的 `DefaultRequestContextAccessor`，不再依赖服务访问器。
  `DefaultRequestContextAccessor` 保持静态存储，使嵌套作用域（用例、工作单元、管道行为）
  仍能读取同一异步流的上下文；它只承载信息，不参与服务定位。
- **`IBus`/`MessageBus` 改为作用域服务**：从所在作用域解析 pipeline、transporter、logger 与 store；
  不再创建/持有 `OutboxDispatcher`。`OutboxDispatcher` 改为激活单例，每次轮询与重投递创建独立作用域，
  支持单例或 scoped 的存储实现。`InboxDispatcher` 同样按轮询周期解析存储。
- **统一执行模型**：`MessageContext.ExecutionDescriptor` + `MessageExecutionDescriptor`
  描述“provider 是新作用域还是复用调用方作用域”“请求上下文来自发布方快照、信封、覆盖信封还是不修改”；
  `MessageExecutionScope` 只负责获取/借用 provider、安装请求上下文、释放自有作用域，不再绑定任何环境访问器。
- **进程内单播/请求复用调用方作用域**：`SendAsync`/`CallAsync`（含嵌套发送）由调用方等待处理完成，
  处理程序复用调用方作用域，共享 scoped 服务（如 `DbContext`/事务）；内存传输器改为作用域服务以读取调用方作用域。
  多播 `PublishAsync` 仍是 fire-and-forget，使用消息专用作用域，并按消息保留发布方完整请求信息
  （`RequestServices` 除外，指向实际执行作用域）。
- **入站请求复用请求作用域**：HTTP/gRPC 入站处理不再创建新作用域，而是复用请求作用域；
  已有请求上下文时保留，否则从消息信封恢复。gRPC 远程服务改为作用域服务。
- **跨进程消费与重放使用信封身份**：RabbitMQ/ActiveMQ 消费者始终以信封中的
  `User`/`Authorization`/`RequestTraceId` 为准；死信重放与收件箱重执行以原消息身份覆盖触发方身份。
- **后台调度器不继承创建时的执行流**：后台任务统一经 `BackgroundExecution.Run`
  在 `ExecutionContext.SuppressFlow()` 下启动。
- **EF 数据上下文工厂可指定生命周期**：`AddDataContextFactory` 新增 `ServiceLifetime` 参数，
  示例使用 Scoped，避免单例工厂从根容器解析 `IBus` 等 scoped 服务。

### 破坏性变更

- `IServiceAccessor`、`IRequestContextAccessor`、`IBus`、`IDeadLetterService`、
  `InMemoryTransporter` 及其 keyed `ITransporter` 注册改为 Scoped；
  根容器解析在启用作用域校验时失败，单例捕获这些服务会成为 captive dependency。
- `IServiceAccessor.ServiceProvider` 改为只读；删除 `TryGetServiceProvider`；`ServiceAccessor` 构造签名变化。
- `HostingModule` 不再为 `IServiceAccessor` 绑定请求 provider；自定义代码应通过作用域解析。
- 删除 `PublisherContextSnapshot`、`MessageContext.PublisherContext`、`MessageContext.HandlingServiceProvider`，
  使用 `MessageContext.ExecutionDescriptor` 与 `MessageExecutionDescriptor` 的语义化工厂迁移。
- `MessageBus` 不再实现 `IDisposable`，不再在首次解析时启动发件箱轮询（改由宿主激活）。
- `RemoteReceiver` 新增接收请求作用域的重载；`RemoteMessageService` 改为 Scoped。

### 行为说明

- 处理器与处理程序内部继续发出的消息，经由 `IServiceAccessor`/`IRequestContextAccessor`
  看到的服务与上下文都来自当前执行作用域：进程内 `SendAsync`/`CallAsync` 与 HTTP/gRPC 入站使用调用方作用域；
  多播发布、跨进程消费与后台重试使用消息专用作用域。嵌套作用域共享同一流级请求上下文。
- 处理器内启动的 fire-and-forget 任务会捕获本次处理作用域，并在处理器返回后随作用域释放；
  需要延后执行的后台工作应自行创建作用域。

### 测试

- 新增 `MessageScopeLifetimeTests`：复现“请求作用域内发布事件 → 请求结束 → 后台泵处理 →
  订阅者解析服务并发送嵌套命令”的完整链路，验证处理程序不再解析到已释放的发布方作用域。
- 新增 `MessageExecutionScopeTests`：覆盖发件箱重投递、收件箱重执行与死信重放始终使用本次执行作用域；
  并直接验证统一作用域的语义——已释放/根容器提供程序回退、信封覆盖清空触发方身份、
  发布方快照每次执行独立副本且 `RequestServices` 重绑到执行作用域。
- 新增 `MessageRequestContextTests`：验证内存传输中同一后台泵处理多条消息时各自保留自己的
  发布方上下文，`SendAsync` 复用调用方作用域，多播发布使用独立作用域，
  以及无发布方上下文时从信封恢复身份、授权与跟踪标识。
- 新增 `ScopedLifetimeTests`：在 `ValidateScopes = true` 下验证服务访问器与总线只能从作用域解析、
  激活单例构造期不解析 scoped 服务，以及入站 `RemoteInboundBorrowed` 复用请求作用域。
- 新增 `DatabaseLifetimeTests`：使用 EF Core InMemory 数据库，验证多轮 `Send`/`Call`/`Publish`
  以及连续发布批次之后，调用方的 `DbContext` 仍可正常查询与写入、新作用域能看到全部已提交数据；
  同时断言命令/请求复用调用方作用域、发布使用独立作用域。

## [2026.4.4] - 2026-10-19

对 32 个源项目完成缺陷扫描，共修复 60 余处可复现缺陷；无新功能主线。
变更规模：21 个提交，180 个文件，+3,100 余 / −500 余行。

### 概要

最值得关注的变化：

- **消息不再静默丢失**：发布与 outbox 重投递失败会正确重试；inbox 死信可真正重放；
  进程崩溃遗留的 `Pending` 发件箱记录会被自动回收并重试。
- **多播处理器真正扇形执行**：同一 `IHandler<T,R>` 的多个实现都会收到消息；
  升级时注意 inbox/死信记录中的处理器名已改为具体实现类型。
- **事务边界生效**：`[UnitOfWork(IsTransactional = true)]` 现在会开启真实事务并在完成后提交、
  异常时回滚。
- **权限判定收紧**：派生类用 `new` 遮蔽基类工厂方法不再绕过 `[Permission]`；
  缺少 `BusinessContext` 时 fail-closed。
- **传输与缓存可靠性**：RabbitMQ 持久化、毒消息 `nack` 与自动恢复；ActiveMQ 断线重连；
  Redis 空值、过期与 region 索引修复。
- **一批影响正确性的基础缺陷**：ULID 时间戳编码、分页整数溢出、嵌套属性表达式、
  `ShortUniqueId` 边界、管道优先级与执行顺序。
- **升级必读**：接口处理器在持久化 inbox/死信中的名称由接口全名改为具体实现全名，旧记录需要迁移。

### 破坏性变更

升级前请重点关注本节。

#### 接口处理器与收件箱记录名

- `ChannelHandler` 新增 `ImplementationType` 参数。同一 `IHandler<T,R>` 的多个实现现在按具体类型分别注册，
  多播通道会依次执行全部实现（此前第二个实现会被去重丢弃，或只能解析到 DI 中最后注册的实现）。
- 接口处理器在收件箱/死信中的名称由**接口全名**改为**具体实现全名**。
  升级后旧持久化 inbox / 死信记录中的处理器名可能无法匹配，需要迁移或重新登记。

#### `BypassRuleChecks` 管理器 API

`BypassRuleChecksObject.GetManager(...)` 与 `RefCount` 已删除。`BypassRuleChecks` 每次访问返回独立的
流级作用域对象，修复并发异步流共享引用计数导致的绕过状态失效；调用方只需保持 `using` 用法不变。

#### 事务性工作单元

`IsTransactional = true` 的 `[UnitOfWork]` 现在会真正开启数据库事务，并在 `CompleteAsync` 时提交、
未完成释放时回滚。此前该标志不生效，每次 `SaveChanges` 都自动提交；升级后中途异常将按事务语义回滚。

#### MongoDB

- `AssignIdOnInsert` 改为 `true`：模型配置中的 Id 生成器恢复生效；手动赋值的 Id 不受影响。
- `ModelProfileContainer` 改为按数据上下文类型缓存，避免第二个上下文的 `OnModelCreating` 被忽略。

#### 授权

`BusinessObjectFactory.SaveAsync` / `ExecuteAsync(target)` 按**工厂使用的静态类型**收集权限要求。
派生类型用 `new` 遮蔽基类工厂方法时，基类方法上的 `[Permission]` 现在会生效（此前可被绕过）。

#### 管道与缓存

- 静态 `Pipeline.RunAsync` 的行为执行顺序与 `PipelineBase` 一致（按枚举顺序，从外到内）；
  同步重载不再重复调用下游委托。
- `MemoryCacheOptions.Expires` / `RedisCacheOptions.Expires` / `RuntimeCacheOptions.Expires`
  改为绝对过期并真正生效（此前因 `CacheExpirationMode.Default` 被忽略）。
- `RuntimeCacheManager` 对默认实例名不再传入 options，修复 `"default"` 实例首次操作抛异常。

#### 传输层

- RabbitMQ 不再在连接关闭时销毁并重建自动恢复连接；连接、通道与消费者交由客户端自动恢复。
- RabbitMQ `user_id` 不再使用终端用户身份（避免 broker 以 `PRECONDITION_FAILED` 关闭信道）。
- ActiveMQ 重试仅覆盖连接级异常（`SocketException` / `IOException` / `NMSConnectionException`），
  超时与取消不再重试，降低重复发送风险。

### 新增

- `IOutboxStore.GetPendingMessages(cutoff)`（默认空实现）：调度器据此回收进程崩溃/取消后遗留的
  `Pending` 发件箱记录，避免消息永远不重试也不清理。
- `IRepositoryContext.BeginTransactionAsync`（默认实现）：EF Core 与 MongoDB 分别提供事务开启实现。
- `InMemoryMessengerProvider`：每个服务容器使用独立的一对信使，避免进程级静态 Messenger
  在多容器之间串消息。
- `EnvelopeTypeResolver`：按信封声明的泛型类型（而非负载运行时类型）执行 outbox 重投递。
- 新增测试项目 `Euonia.Repository.Tests`。

### 修复

#### 消息总线与可靠性

- 发布与 outbox 重投递的异常不再被 `ContinueWith(_ => Unit.Value)` 吞掉，失败会正确标记并重试。
- 收件箱死信重放现在绕过 inbox 去重、只执行目标处理器，并在成功后标记为 `Success`。
- 同一接口的多个处理器实现可正确多播扇出，不再被去重或只解析最后一个实现。
- 同类型 Lambda 处理器的收件箱记录名冲突：重名时追加稳定序号。
- `CallOptions.Delay` / `WithDelay` 对请求-响应调用生效（此前被忽略）。
- 自动装配（`AutoLoadAssemblies`）使用用户配置的通道解析器。
- System.Text.Json 序列化接口声明类型的负载时按运行时类型写入 `payload`，
  修复 `CallAsync(IRequest<T>)` 经 HTTP/gRPC 丢失请求字段。
- 超出 `MaxRetryAttempts` 的死信、Pending 回收与重试状态现在保持一致。

#### 传输层

- RabbitMQ：消息持久化（`DeliveryMode`）与 `Mandatory` 配置生效；反序列化失败的毒消息会 `nack`，
  处理失败且无回复通道时不再错误 `ACK`；请求发布与回复订阅分开重试，避免重复发布。
- ActiveMQ：断线后 `IsConnected` 正确复位并重建连接；取消不再触发重试。
- InMemory：传输器与接收者注册器共享容器级信使，避免跨容器投递和重复执行。

#### 缓存

- Redis FireAndForget 正确识别 `RedisResult.IsNull`，region 索引不再丢失。
- `TryUpdate` / `AddOrUpdate` 在 `FactoryReturnedNull` 且不抛错时返回而非落空异常。
- 反射构造支持带默认值的可选参数，`WithRuntimeCacheHandle` 无 options 重载恢复可用。
- Redis 背板三参重载补齐连接字符串参数。
- 空字符串/空字节数组不再被当作“不存在”。
- `GetOrAdd` / `GetOrAddAsync` 与 `TryGet` 一致地检查 token 失效。
- 过期扫描只删除仍指向快照实例的条目，避免误删同键新值。
- `TypeCache` 在解析时快照解析器列表，避免并发注册导致“集合已修改”。

#### 并发与后台任务

- ZooKeeper 池的簿记续延不再使用调用方取消令牌，失败的连接不会永久滞留。
- `LeaseMonitor` 的监控任务与 CTS 释放续延不再被取消令牌跳过。
- Azure 删除锁 Blob 时忽略 `LeaseIdMissing` 竞争；同步路径改用同步 API，避免同步上下文死锁。
- FileSystem 目录创建同时重试瞬时 `IOException`。
- Quartz 的 `StartDelay` / `WaitForJobsToComplete` / `AwaitApplicationStarted` 配置生效。

#### Core / LINQ / Pipeline / Validation

- ULID 编码按标准 130 位布局重写，时间戳与字典序恢复正确。
- `ShortUniqueId` 修复守卫字符输入的索引越界，以及小字符集编码缓冲区溢出。
- `AsyncManualResetEvent.Wait(pre-canceled)` 正确抛出取消异常。
- 管道累积终结点不再按优先级混入组件表，正优先级组件不会被跳过。
- 嵌套属性表达式（`x => x.Owner.Name`）保留完整访问链。
- 直接实现 `IValidator<T>` 的验证器不再在扫描时抛 `NullReferenceException`。
- `QueryHandler`：`AddCriteria(null)` 立即失败；排序在过滤之后执行；`GetCount` 不再应用排序。
- `RepositoryExtensions.Paginate` 使用 `long` 计算偏移，修复 `page * size` 整数溢出。

#### 应用、仓储与宿主

- `UseCaseExecutor` 的 DI 作用域覆盖用例完整执行过程，修复 scoped 依赖（如 DbContext）在用例执行前被释放。
- Mongo 更新操作从 `$set` 中移除不可变的 `_id`，批量更新用序列化后的 `_id` 匹配。
- `UseCulture` 正确解析带权重的 `Accept-Language`，设置并还原 `CurrentCulture` / `CurrentUICulture`。
- `DefaultAutomaticRegistration` 的可赋值性判断方向修正，显式服务类型不再导致启动失败。
- Hosting 将框架自身的 `ValidationException` 映射为 400 并返回字段明细。
- 幂等键包含服务标识，避免不同服务的同名方法互相误判。
- `[UnitOfWork]` 支持 `ValueTask` / `ValueTask<T>`，不再提前提交。
- `UnitOfWork.Disposed` 单次释放只触发一次，且终结器线程不再触发托管事件。

#### 诊断与本地化

- 处理程序发现、无接收方与传输失败等异常/日志补充处理程序类型、方法名、消息类型、通道与消息 ID 等上下文。
- 验证消息、连接字符串与数据库提供程序错误迁移到 `Resources.*.resx`，补齐 8 个文化的本地化文案。

#### Osba / Security / Mapping

- 无 `BusinessContext` 的手工构造对象仍使用宿主注册的权限来源（无上下文时 fail-closed）。
- `ScopeGuard` 在失效阶段推进代数，避免旧授权快照写回缓存。
- `FieldData.TrimOldest` 不再反转撤销历史。
- 工厂方法的 `params object[]` 回退正确打包实参。
- 授权失败时不再 `FinalizeInstance` 一个从未初始化的对象。
- Mapster 键控工厂改为单例安全的 `ServiceMapper` 构造，`ValidateScopes` 下可正常启动。

### 测试

- 全量回归：18 个测试套件、912 项测试通过；`Euonia.slnx` 与 `Euonia.Test.slnx` 构建 0 errors。
- 新增覆盖：接口处理器扇出、收件箱死信重放、Pending 发件箱回收、基类类型 outbox 重投递、
  ULID、ShortUniqueId 边界、管道优先级与静态门面、ValueTask UoW、隐藏基类权限、并发绕过、
  Mapster 作用域校验、分页溢出等。
- 需要外部服务的 Redis（配置端口 6399）、RabbitMQ / ActiveMQ 集成测试未在本次环境运行。

### 文档

- 补充 `ObjectAuthorization`、`ModelProfileContainer`、`BypassRuleChecksObject` 等新增/变更成员的
  XML 注释，并消除空文档标签。

## [2026.4.3] - 2026-10-01

本版以**权限体系解耦**为主线：策略引擎从 `Euonia.Osba` 剥离为独立的 `Euonia.Security`；同时完成全模块异常消息的
本地化资源迁移，并修复对象模型的一批并发与异步缺陷。

变更规模：79 个提交，696 个文件，+57,005 / −7,663 行。

### 破坏性变更

升级前请重点关注本节。

#### 权限服务注册方式

`AddBusinessObject` 不再注册任何鉴权服务（`IPermissionChecker`、`IScopeGuard`、权限模型注册表均已移出）。
必须显式调用 `AddPermission`，否则行级数据权限会静默失效。

```csharp
// 变更前
services.AddBusinessObject(typeof(Order).Assembly);
services.AddScoped<IScopeSubjectResolver, MySubjectResolver>();
provider.ValidatePermissionSetup();

// 变更后
services.AddBusinessObject(typeof(Order).Assembly);
services.AddPermission(p =>
{
    p.Scan(typeof(Order).Assembly);
    p.Source(ObjectPermissionCodeSource.Instance);
});
```

#### 已删除的 API

| 删除项 | 替代方案 |
|---|---|
| `ServiceProviderExtensions.ValidatePermissionSetup()` | 首次解析 `IScopeGuard` 时自动执行启动校验 |
| `ServiceCollectionExtensions.AddPermissionModels()` | `AddPermission(p => p.Scan(assemblies))` |
| `ServiceCollectionExtensions.AssertNoPermissionModels()` | `AddPermission(p => p.NoModels())` |
| `PermissionOptions.UseOperations()` | 操作词汇一律由入口规则推导 |
| `EmptyCodeSource`（公开可见） | 收敛为 `internal`，不再作为公开 API |
| `IScopeKeyResolver` / 配置节注册载体 | 并入 `ScopeKeys`，仅保留约定名 |
| `PermissionRule` / `ScopePolicyRule` | 权限只由工厂边界裁决，越权一律 `SecurityException` |
| `ClaimPermissionChecker` | 由宿主自建 `IPermissionChecker` 承接 |
| `UserClaimTypes.Permission`（`"perm"` 声明） | 权限码一律从授权数据实时解析，不再固化进令牌 |
| `AssemblyHelper.GetAllTypes(Assembly)` | 重命名为 `LoadTypes`，并新增批量重载 |
| `IPermissionUserAccessor` | 改用 `ClaimsPrincipal` |

#### 命名空间迁移

`Nerosoft.Euonia.Osba.Permission.*` 下的权限契约与引擎类型整体迁至 `Nerosoft.Euonia.Security`。

#### 行为变更

- **`ReadOnlyObject<T>` 拒绝一切属性写入**：改由 `CanWriteProperty` 返回 `false` 表达只读，越权写入抛
  `SecurityException`（此前为静默绕过）。显式 `BypassRuleChecks` 仍可写，语义统一由 `ObservableObject` 定义。
- **权限失败形态统一为 `SecurityException`**：越权（新增 / 更新 / 删除 / 命令）不再以规则阶段的
  `ValidationException` 暴露；规则通道只做数据校验。
- **操作名与权限码比较统一为 `OrdinalIgnoreCase`**，不再静默丢失大小写不同的规则。

### 新增

#### `Euonia.Security` 权限引擎

新增独立程序集 `Euonia.Security`，仅依赖 `Euonia.Core`，承载策略引擎：
`IScopeGuard`、`IScopeModel`、`IScopeModelBuilder`、`IScopeSubjectResolver`、`ScopeModel`、`ScopePolicyCompiler`、
`ScopePolicySet`、`ScopeModelRegistry`、`CompiledScopePolicy`、`ScopeDecision`、`SubjectPermissionChecker` 等。

该引擎与 `Euonia.Osba` **互不引用，也不需要适配包**：Osba 只面对 `Euonia.Core` 中的权限契约并实现其中「对象状态 → 操作、
来源、工厂边界强制」的一半，引擎实现「策略编译、行级判定」的一半，由宿主用 `AddPermission` 接线。
新增测试项目 `Euonia.Osba.Standalone.Tests` 以引用图作为架构护栏——一旦 Osba 被加回引擎引用即编译失败。

#### 统一注册入口 `AddPermission`

```csharp
services.AddPermission(p =>
{
    p.Scan(typeof(Order).Assembly);                              // 扫描范围（可多次调用，按并集累积）
    p.OnAttributeOrName(BusinessOperation.Read, "Order",
        typeof(FactoryFetchAttribute));                          // 入口规则：打特性或按约定名匹配
    p.OnMethod(BusinessOperation.Read, m => …);                  // 入口规则：任意谓词（逃生舱）
    p.Source(ObjectPermissionCodeSource.Instance);                // 显式来源（与入口规则互斥）
    p.NoOperationCodes();                                        // 断言：本应用没有方法级权限码
    p.NoModels();                                                // 断言：本应用没有任何权限模型
});
```

未调用 `Scan()` 且未断言 `NoModels()` 时，启动期校验会拒绝——空扫描范围会让行级数据权限静默失效。
`PermissionSetup` 改为注册期一次创建的可变单例，不再每次 `RemoveAll` + 重建快照。

#### 异步授权链路

- `IScopeGuard` 新增 `EnsureResolvedAsync()`、`GetSubjectsAsync()`、`RefreshAsync()`；
  同步成员只读已解析快照，绝不隐式等待，冷缓存时 `GetSubjects()` 抛 `InvalidOperationException`。
- `IPermissionChecker` 补充 `IsGrantedAsync` 与预热方法。
- `BusinessObjectFactory` 全部 `*Async` 入口改为先 await 预热、再执行同步判定，避免 sync-over-async 造成线程池饥饿。
- 新增 `AuthorizationWarmup`。

#### 行级策略与维度

- `ScopePolicySet<T>` 支持按操作名寻址：新增 `ForOperation(operation, policy, scopeKey)`；
  原有 `For(code, policy)` 按权限码声明（标识与授予键均为该码）。
- `ScopeModelBuilder<T>` 新增 `MapMany(dimension, selector)`，支持集合 / 子表维度。
- `ScopeDimensions` 新增 `Team`、`Member`、`Region`、`Project` 常量与 `Register(name)`。

#### 下沉至 `Euonia.Core` 的权限契约

`IPermissionChecker`、`IPermissionCodeSource`、`IObjectScopeAuthorizer`、`IObjectOperationResolver`、
`PermissionAttribute`、`BusinessOperation`、`OperationConventions`。

#### 示例应用

`Samples/Euonia.Sample.Webapi` 新增 Project / Team / Repository 三个聚合（含 `TeamMember` 子表）的完整 DDD
权限示例：命令与处理器、EF Core 持久化与规格、Scope 模型与 `AuthorizationStore`、`AuthController` + JWT、
`ApiExceptionMiddleware`。

### 变更

#### 全模块异常消息本地化

32 个模块的内联异常消息全部迁移到资源文件，共 **291 个 resx / 35 个 `Resources.Designer.cs`**，
每模块 9 份文化（neutral 英文 + de / es / fr / ja / ko / zh-CN / zh-HK / zh-TW）。

- 覆盖模块：Application、Bus（Abstract / ActiveMq / Grpc / HealthChecks / Http / InMemory / RabbitMq）、
  Caching（Memory / Redis）、Concurrency（Azure / FileSystem / Redis / ZooKeeper）、Core、Hosting、Linq、
  Mapping（Automapper / Mapster）、Modularity、Osba、Pipeline、Quartz、Repository（EfCore / Mongo）、
  Security、Uow、Validation。
- `resource.props` 新增 `ResourcesNamespace`，用于隔离同 `RootNamespace` 项目
  （`Euonia.Bus` 与 `Euonia.Bus.Abstract` 同为 `Nerosoft.Euonia.Bus`）生成的同名 `Resources` 类型，规避 CS0436。
- 新增资源键 `IDS_PERMISSION_*` / `IDS_VALIDATION_*` / `IDS_DECISION_*` 等，各语言文案同步补齐。
- 新增 `ResourceLocalizationRegressionTests` 护栏：断言英文文案不含 CJK、占位符数量中英一致
  （防止 `string.Format` 运行期抛 `FormatException`）。

#### 其他

- `UserPrincipal` 合并 Windows 与 Cookie 身份验证的 claims 优先逻辑，并为 netstandard2.1 补
  `PriorityValueFinder` 降级分支。
- `AssemblyHelper.LoadTypes` 新增批量程序集重载。
- `AddBusinessObject` 统一注册 `IObjectOperationResolver`（对象状态 → 业务操作），
  任何鉴权实现（引擎或宿主自建）均可直接消费。

### 修复

- **规则绕过改为异步流作用域**：修复并发外溢与嵌套还原缺陷，新增属性规则异步出口，并补齐流语义护栏测试。
- **对象模型并发安全加固**：限制字段撤销历史深度，适配 netstandard2.1，并补齐降级诊断。
- **`ReadOnlyObject<T>` / `ObservableObject` 旧值读取逻辑统一**：收敛为 `FieldManager.GetExistingOrInit`。
- **账户与凭据异常补描述性消息**：`AccountLocked`、`AccountNotFound`、`AccountExpired`、
  `CredentialIncorrect`、`CredentialExpired`、`CredentialNotFound` 的默认构造函数不再返回 BCL 默认值、
  不再向异常管道泄漏类型名。
- **`ReflectionTypeLoadException` 不再零痕迹降级**：逐条写入 `Trace`，避免拼错依赖表现为「扫描什么都没找到」。
- 修复 `BusinessOperation.All` 的数组初始化语法；`ExecuteAsync` 移除多余的 `await`。
- `GlobalUsings` 与 ReSharper 抑制指令清理。

### 测试

- 新增 3 个测试项目：`Euonia.Security.Tests`（含 `Fixtures` / `BrokenFixtures` 两个独立程序集）、
  `Euonia.Osba.Standalone.Tests`、`Euonia.Security.Tests.Fixtures`。
- 新增用例覆盖：集合 / 子表维度、大小写忽略、锁序与注入解析护栏、授权预热、异步快照与声明读取、
  快照回写回归、管道生命周期回归、用户主体回归。
- `ValidatePermissionSetup_*` 系列用例重命名为 `GuardResolution_*`。

### 文档

- 新增 `Source/Euonia.Security/README.md`、`Source/Euonia.Security/DESIGN.md`。
- 新增 `Source/Euonia.Osba/PERMISSION.md`、`PERMISSION-SAMPLE.md`、`PERMISSION-DESIGN.md`。
- 新增设计评审文档 `docs/Euonia.Osba-Security-Design-Review-Report.md`、
  `docs/Euonia.Security-Registration-Redesign-Proposal.md`、`docs/REFACTOR-CHECKLIST.md`。
- 删除 12 份历史修复报告（`docs/Euonia.*-Report.md`）。
- `README.md` / `README.en.md` 同步更新权限章节与包清单（新增 `Euonia.Security`）。

## [2026.4.2] - 2026-09-27

Actuator 支持任意业务对象类型，小幅重构。

变更规模：4 个提交，12 个文件，+251 / −41 行。

### 破坏性变更

- `ActuatorBase<TTarget>.WithoutRuleChecks()` 重命名为 **`BypassRuleChecks()`**，与
  `Rules.SuppressRuleChecking()` 的术语统一。
- `CreateActuator<TTarget>` 的类型约束由 `EditableObject<TTarget>` 放宽为 **`BusinessObject<TTarget>`**，
  基类由 `EditableActuator<TTarget>` 改为直接继承 `ActuatorBase<TTarget>`。
- `ActuatorBuilderExtensions.Create<TTarget>` 随之放宽约束：可编辑对象创建后标记新增并保存（插入语义），
  只读对象、服务对象等不可持久化类型仅构造实例、不落库。

### 变更

- Actuator 体系支持任意业务对象类型，`SAMPLE.md` 与 `Permission/{README,DESIGN}.md` 同步更新。

### 测试

- 新增 `CreateActuatorTests`，扩充 `ActuatorRuleTests`。

## [2026.4.1] - 2026-09-24

消息总线补齐延迟派发与投递属性，缓存拦截器异步化，规则检查抽离为独立作用域。

变更规模：7 个提交，73 个文件，+5,435 / −384 行。

### 新增

- **消息投递属性** `MessageProperties`：`GetQueue` / `SetQueue` / `GetPriority` / `SetPriority` 扩展方法，
  并在 `MessageContext` 中落地；`ActiveMqDelivery`、`RabbitMqDelivery` 对应新增。
- **消息总线自动加载程序集**：无需手工登记程序集即可发现处理器。
- **延迟派发**：`DispatchBuilder` 支持延迟投递。
- **规则作用域** `RuleScope`（internal）与 `ObjectRuleGuard`（internal）：把「本次操作跑哪些规则、是否跳过」
  从 `Rules` 中抽出，属性规则触发时机可独立测试。

### 变更

- `CacheInterceptor` / `CacheEvictionInterceptor`：缓存拦截器与失效逻辑适配异步方法的缓存写入。
- `MessageHandlerFinder`、`StrategicDispatcher`、`ServiceActivator`、`DefaultConfigurator` 等重构，
  处理器缓存与约定缓存的失效路径得到覆盖。
- `Bus.HealthChecks` 模块补充 README 文档。

### 测试

- 新增测试项目 `Euonia.Bus.ActiveMq.Tests`。
- 新增 `DelayedDispatchTests`、`DeliveryPropertiesTests`、`ConventionCacheInvalidationTests`、
  `DispatcherCacheInvalidationTests`、`TransportStrategyCacheInvalidationTests`、
  `AutoLoadAssembliesTests`、`ChannelResolverRegistrationTests`、`ActiveMqDeliveryTests`、
  `RabbitMqDeliveryTests`、`RulePathTests`、`PropertyRuleTriggerTests`、`ScopeRuleInjectionTests`。

## [2026.4.0] - 2026-09-22

大版本。引入 **Inbox/Outbox** 与**远程调用**两大能力、完整的**横切治理套件**（缓存 / 重试 / 熔断 / 幂等 / 计时），
以及 `Euonia.Osba` 的**权限体系**（操作权限 + 数据权限）。

变更规模：63 个提交，415 个文件，+32,620 / −2,595 行。

### 破坏性变更

| 变更 | 说明 |
|---|---|
| `Euonia.Grpc` 项目移除 | 协议定义与通用 gRPC 工具并入 `Euonia.Bus.Grpc` |
| `IBus.CallAsync` 扩展 | 新增超时与取消支持，签名变更 |
| `PermissionRequirementAttribute` → `PermissionAttribute` | 权限声明特性重命名 |
| `IMessageStore` / `IMessageTracking` 删除 | 由 `IInboxStore` / `IOutboxStore` 取代 |

### 新增

#### 消息可靠性（Inbox / Outbox）

`Euonia.Bus.Abstract/Consistency/` 新增 `IInboxStore`、`IOutboxStore`、`IDeadLetterService`、`IDeadLetterStore`、
`InboxEntry`、`OutboxEntry`、`DeadLetterEntry`、`InboxHandler`、`OutboxTransport`、`StoreEntryCache`；
`Euonia.Bus/Reliability/` 提供 `InboxDispatcher`、`OutboxDispatcher`、`InboxOptions`、`OutboxOptions`、
`DeadLetterService` 及内存实现。

#### 远程调用

- `Euonia.Bus/Remote/`：`RemoteReply<T>`、`RemoteError`、`RemoteReceiver`。
- 新增 `Euonia.Bus.Http` 与 `Euonia.Bus.Grpc` 传输适配器，支持请求-响应式远程调用。
- **gRPC 泛化调用**：客户端运行时构造 `Method<GrpcRequest, GrpcResponse>` 经 `CallInvoker` 执行，
  服务名 / 方法名由 `GrpcBusOptions` 动态指定，移除客户端桩代码生成。
- `Euonia.Bus.HealthChecks` 新增健康检查模块。

#### 横切治理（`Euonia.Application`）

| 特性 / 行为 | 说明 |
|---|---|
| `[Cache]` / `[CacheEvict]` | 方法结果缓存；缓存组失效、绝对过期 |
| `[Retry]` / `[RetryBackoffMode]` | 重试，支持 `ValueTask` 重试、退避策略与抖动 |
| `[CircuitBreaker]` | 熔断，含半开状态下单飞探测；新增 `CircuitBreakerOpenException` |
| `[Idempotent]` | 幂等控制，重复调用去重，支持分布式锁工厂 |
| `[Timing]` | 方法耗时日志与链路 ID 追踪 |
| `[SensitiveData]` | 敏感数据脱敏（`SensitiveDataMasker`） |
| `CorrelationIdBehavior` | 支持从请求头 `X-Correlation-ID` 取关联标识 |

- 新增 `IUseCaseExecutor` / `UseCaseExecutor`（支持容器解析）。
- 新增 `ICacheGroupManager` / `CacheGroupManager`。

#### 管道

`PipelineBase<TRequest, TResponse>` 新增 `RunAsync(context, accumulate)` 重载，支持直接使用累积委托作为终结点，
减少线程池调度开销；`Pipeline` 统一入口提供 `RunAsync` / `Run` 同步与异步执行。

#### 缓存

- `Euonia.Caching` 抽象收敛，`ICacheService` 扩展。
- 新增 `MemoryCacheStoreRegistry`、`RedisConfigurations`，完善 Redis 缓存后端。
- 缓存句柄补齐 `Dispose`，修复句柄释放不完整导致的资源泄漏。

#### 权限体系（`Euonia.Osba`，全新）

- 操作权限：`PermissionAttribute`、`IPermissionChecker`、`ClaimPermissionChecker`、`SubjectPermissionChecker`、
  `BusinessOperation`、`ObjectAuthorization`。
- 数据权限：`ScopeModel`、`ScopeModelBuilder`、`ScopePolicy` / `ScopePolicyCompiler` / `ScopePolicySet`、
  `IScopeGuard`、`ScopeGuard`、`ScopeSubjectSet`、`ScopeKeyResolver`、`ScopeAuthorization`、`ScopeOperationMap` 等 30+ 类型。
- 启动期校验：检测死策略与多重策略键解析错误；强制要求接入 `BusinessContext`，无法判定时抛
  `InvalidOperationException`。
- `Create` 操作不做数据范围判定。

#### 其他

- 新增 `GuidVersion7ValueGenerator`（EF Core）。
- 新增 `IValueObject` 值对象语义（`Euonia.Domain`）。
- `EnumHelper` 补充枚举本地化描述与显示名获取方法。
- 新增 `IServiceCollection.Extensions`，简化服务注册与配置。
- `BusinessContext` / `IAuditable` 增强；`BusinessObject` / `EditableObject` 新增
  `AcceptChanges`、`MarkAsClean`。
- gRPC 与 HTTP 传输实现补充完整示例。

### 修复

- **`IsValid` 判定方向完全相反**（`ValidatableObject`）：此前写作 `Errors.Count > 0`，
  导致合法对象被判定为无效并抛出空的 `ValidationException`，非法对象反而被放行——校验同时过度触发与失效。
- 重试机制竞态条件：确保仅返回失败的消息记录。
- 在途授权解析不会被陈旧快照回滚。
- `InMemoryRecipientRegistrar` 改为管理收件人实例，避免过早被垃圾回收。
- 逻辑删除处理优化，更新审计信息。
- `[NotNull]` 参数检查：确保空参抛出异常。
- 缓存句柄释放不完整导致的资源泄漏（补 `Dispose`）。
- 测试对象不再跨测试泄漏规则。
- `ObjectId` 改为按数值比较与哈希。

### 文档

- 新增中英文 `README`（仓库根、`Euonia.Core`）。
- 新增 `Source/Euonia.Bus/SAMPLE.md`、`Source/Euonia.Osba/SAMPLE.md`、
  `Source/Euonia.Osba/Permission/{README,DESIGN}.md` 及权限控制完整示例文档。
- 新增 `Samples/Euonia.Sample.Webapi` 的 Osba 综合示例（业务对象、工厂、状态机、规则、执行器、权限体系）。
- 新增缓存 / Core / Pipeline 修复报告。
- 大量 XML 注释完善。

### 测试

- 新增 5 个测试项目：`Euonia.Bus.Grpc.Tests`、`Euonia.Bus.Http.Tests`、`Euonia.Bus.HealthChecks.Tests`、
  `Euonia.Caching.Redis.Tests`、`Euonia.Domain.Tests`。
- 新增 `ScopePolicy` 单元测试、缓存分组失效测试、缓存类型无关性测试、Redis 缓存服务测试、
  重试组合测试、熔断半开探测测试、UoW 作用域回归测试等。

[未发布]: https://github.com/Nerosoft/Euonia/compare/v2027.1.1...HEAD
[2027.1.1]: https://github.com/Nerosoft/Euonia/compare/v2027.1.0...v2027.1.1
[2027.1.0]: https://github.com/Nerosoft/Euonia/compare/v2026.6.4...v2027.1.0
[2026.6.4]: https://github.com/Nerosoft/Euonia/compare/v2026.6.3...v2026.6.4
[2026.6.3]: https://github.com/Nerosoft/Euonia/compare/v2026.6.2...v2026.6.3
[2026.6.2]: https://github.com/Nerosoft/Euonia/compare/v2026.6.1...v2026.6.2
[2026.6.1]: https://github.com/Nerosoft/Euonia/compare/v2026.6.0...v2026.6.1
[2026.6.0]: https://github.com/Nerosoft/Euonia/compare/v2026.5.6...v2026.6.0
[2026.5.6]: https://github.com/Nerosoft/Euonia/compare/v2026.5.5...v2026.5.6
[2026.5.5]: https://github.com/Nerosoft/Euonia/compare/v2026.5.4...v2026.5.5
[2026.5.4]: https://github.com/Nerosoft/Euonia/compare/v2026.5.3...v2026.5.4
[2026.5.3]: https://github.com/Nerosoft/Euonia/compare/v2026.5.2...v2026.5.3
[2026.5.2]: https://github.com/Nerosoft/Euonia/compare/v2026.5.1...v2026.5.2
[2026.5.1]: https://github.com/Nerosoft/Euonia/compare/v2026.5.0...v2026.5.1
[2026.5.0]: https://github.com/Nerosoft/Euonia/compare/v2026.4.4...v2026.5.0
[2026.4.0]: https://github.com/Nerosoft/Euonia/compare/v2026.3.16...v2026.4.0
[2026.4.1]: https://github.com/Nerosoft/Euonia/compare/v2026.4.0...v2026.4.1
[2026.4.2]: https://github.com/Nerosoft/Euonia/compare/v2026.4.1...v2026.4.2
[2026.4.3]: https://github.com/Nerosoft/Euonia/compare/v2026.4.2...v2026.4.3
[2026.4.4]: https://github.com/Nerosoft/Euonia/compare/v2026.4.3...v2026.4.4
