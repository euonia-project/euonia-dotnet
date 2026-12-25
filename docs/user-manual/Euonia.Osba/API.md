# Euonia.Osba API 参考

> 本页是 API 参考；教程见 [TUTORIAL.md](TUTORIAL.md)。
> 完整公开类型与成员签名见 [API-FULL.md](API-FULL.md)。

面向对象的业务对象运行时：属性元数据与变更追踪、状态机、规则校验、反射驱动的工厂分派、执行器管道与权限边界。本页是 API 速查；架构与 50 条陷阱见 [项目 README](../../../Source/Euonia.Osba/README.md)。

- **NuGet 包**：`Euonia.Osba`
- **目标框架**：`net10.0`、`net11.0`
- **根命名空间**：`Nerosoft.Euonia.Osba`
- **依赖**：`Euonia.Core`、`Euonia.Modularity`、`Euonia.Pipeline`、`Euonia.Validation`（不引用具体鉴权引擎 / `Euonia.Domain`）
- **完整参考**：[Source/Euonia.Osba/README.md](../../../Source/Euonia.Osba/README.md)

## API 参考

| 类型/成员 | 说明 | 关键参数/默认值 |
|---|---|---|
| `AddBusinessObject(params Assembly[])` / `AddBusinessObject(Action<OsbaOptions>, params Assembly[])` | 注册基础设施并扫描业务对象；选项通过 .NET DI 的 `Configure<OsbaOptions>` 注册 | 遵循 Options 注册顺序，后注册回调可覆盖先前字段值 |
| `IOptions<OsbaOptions>` | 装配选项（代码配置，通过 `IOptions<OsbaOptions>` 注入读取） | `ValidateOnStartup=false`、`StrictFactoryMethods=true`、`EnableDiagnostics=true`、`DiagnosticLevel=Warning`、`CheckRuleOnPropertyChanged=false`、`GraphValidationMode=SelfOnly`、`ObjectGraphMaxDepth=64` |
| `EditableObject<T>` | 可编辑对象：属性 + 变更追踪 + 状态机 | `SaveAsync(bool forceUpdate, CancellationToken)` |
| `ReadOnlyObject<T>` / `ServiceObject<T>` | 只读对象 / 服务对象 | 无 `SaveAsync`；服务对象校验写对象级规则 |
| `RegisterProperty<TValue>` | 注册属性元数据 | 表达式 / 字符串名 / 默认值重载 |
| `GetProperty` / `SetProperty` / `LoadProperty` | 读 / 用户写 / 装载 | `LoadProperty` 不标脏、不触发规则 |
| `ChangedProperties` / `HasChangedProperties` / `RejectChanges()` | 变更追踪与回滚 | 改回基线自动移出 |
| `ValidateAsync(bool cascade, CancellationToken)` / `EnsureValidAsync(ct)` | 显式校验 | `cascade = true`；后者失败抛 `ValidationException` |
| `IActuator.For<TTarget>()` | 执行器入口 | `TTarget : ObjectBase<TTarget>` |
| `ActuatorBuilderExtensions` | `Fetch` / `Create` / `Update` / `Delete` / `Execute(params object[] criteria)` | `Update`/`Delete` 仅可编辑对象 |
| `ActuatorBase<T>` | `Handle(Action<T>)`、`WithRule(...)`、`BypassRule<TRule>()`、`ExecuteAsync(ct)` | 规则只作用于本次执行 |
| `BusinessContext` / `BusinessContextAccessor` | 业务上下文与手动作用域 | `GetRequiredService<T>()`、`SetCurrent`、`Clear` |
| `[FactoryCreate]` … `[FactoryDelete]` / `[FactoryExecute]` | 工厂方法标记 | 也可用约定名（`CreateAsync` 等，大小写敏感） |
| `[Permission("...")]` | 声明权限要求（类型级 / 方法级） | 码为任意非空字符串；方法级只在工厂调用该方法时生效 |
| `AddPermission(p => p.Scan(asm))` | 由策略引擎提供：读取声明并注册判定 | 新增码 / 操作无需改配置；码来自数据时用 `Requirements(...)` |
| `CanPerformOperation(string operation)` | 操作权限查询（不抛异常） | 只含类型级 + 已登记来源，**不含方法级**；拦截在工厂边界 |
| `CommonRule.Required` / `Regular` / `Lambda` | 内置属性规则 | 经 `Rules.AddRule(...)` 注册 |

已废弃 API：

| 已废弃成员 | 现状 | 替代 |
|---|---|---|
| `ObjectPermissionCodeSource` | 保留，标 `[Obsolete]` | 无需登记；声明自动生效 |
| `PermissionOptions.Source(...)` | 保留，标 `[Obsolete]` | `Requirements(...)` |

`OsbaOptions` **没有配置节**，不读取 `IConfiguration`：全部选项在 `AddBusinessObject(options => ...)` 回调里以代码给出；选项通过 `services.Configure<OsbaOptions>(...)` 注册并用 `IOptions<OsbaOptions>` 注入读取，遵循标准 Options 注册顺序。

## 宿主装配

需要策略引擎时，可选装配 `Euonia.Security`，调用 `AddPermission(p => p.Scan(asm))`；
具体装配见 [Euonia.Security 用户手册](../Euonia.Security/API.md)。

## 相关文档

- [教程](TUTORIAL.md)
- [项目 README](../../../Source/Euonia.Osba/README.md) —— 架构设计、逐文件结构、陷阱清单
- [Euonia.Core 用户手册](../Euonia.Core/API.md) —— 本包依赖的权限契约与反射工具
- [Euonia.Mapping 用户手册](../Euonia.Mapping/API.md) —— DTO 投影
- [仓库根 README](../../../README.md)
