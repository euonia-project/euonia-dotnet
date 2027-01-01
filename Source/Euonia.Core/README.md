# Euonia.Core

Euonia.Core 是 Euonia 框架的基础库，提供一组必备的、与具体框架解耦的通用构建模块——集合、反射辅助、扩展方法、异步线程原语、释放工具、异常类型与常用工具类——这些模块被 Euonia 下其他所有包复用。

- **目标框架**：`net10.0`、`net11.0`
- **根命名空间**：`Nerosoft.Euonia.*`（部分工具按惯例直接放入 `System` / 全局命名空间）
- **NuGet 包**：`Euonia.Core`
- **开源**：依据仓库内 `LICENSE` 许可发布

## 安装

通过 NuGet 安装：

```bash
dotnet add package Euonia.Core
```

## 快速开始

直接使用库中的类型，无需额外配置：

```csharp
using Nerosoft.Euonia;

var snowflakeId = ObjectId.Snowflake();   // 时间有序的唯一 ID
```

## 命名空间导航

| 命名空间 | 内容 |
| --- | --- |
| （全局命名空间 + `System`） | 断言、`Optional<T>`、ID 生成、单例/对象池、弱引用、异常类型、扩展方法等 |
| `Nerosoft.Euonia.Collections` | 双端队列、类型列表、可观测分组、分页集合、树等 |
| `Nerosoft.Euonia.Reflection` | 类型内省、反射读写、枚举辅助、程序集加载 |
| `Nerosoft.Euonia.Threading` | `AsyncLock`、信号量、事件、监视器、`TimeQueue<T>`、`AsyncContext` 等异步原语 |
| `Nerosoft.Euonia.Threading.Interop` | 将 `WaitHandle` / .NET 事件转为 `Task` |
| `Nerosoft.Euonia.Disposing` | 同步/异步幂等释放原语 |
| `Nerosoft.Euonia.Security` | 用户主体、声明类型、权限声明与契约、账号/凭据异常 |
| `Nerosoft.Euonia.Windows` | `ICommand` 实现（`DelegateCommand`、`GenericCommand`） |
| `System.ComponentModel.DataAnnotations` | Guid、集合元素数量校验特性 |

## 核心类型

高频入口的一张速查表，逐条说明见后续各节：

| 类型 | 命名空间 | 作用 |
|---|---|---|
| `Check` / `CheckResult<TValue>` | 全局 | 参数断言与可链式校验结果 |
| `Optional<T>` | `System` | 显式表达「有值 / 无值」，避免 `null` 语义歧义 |
| `ObjectId` / `ObjectId<T>` | 全局 | 统一 ID 类型，支持 Snowflake / ULID / Guid / 随机值 |
| `Singleton<T>` / `ObjectPool<T>` | `System` | 进程级单例容器与对象池 |
| `DisposableObject` | `System` | 幂等的同步/异步释放基类 |
| `Weak<T>` / `WeakEventManager` | `System` | 弱引用与弱事件 |
| `DequeCollection<T>` / `TypeList<T>` | `Nerosoft.Euonia.Collections` | 双端队列、类型列表 |
| `Reflect` / `PropertyAccessorCache<T>` | `Nerosoft.Euonia.Reflection` | 反射读写与访问器缓存 |
| `AsyncLock` / `AsyncSemaphore` / `AsyncLazy<T>` | `Nerosoft.Euonia.Threading` | 异步协调原语 |
| `TimeQueue<T>` / `TimeQueueEntry<T>` | `Nerosoft.Euonia.Threading` | 按到期时间出队的线程安全内存定时队列 |
| `UserPrincipal` / `UserClaimTypes` | `Nerosoft.Euonia.Security` | 当前用户主体与声明常量 |
| `PermissionAttribute` / `PermissionRequirements` / `IPermissionRequirementSource` | `Nerosoft.Euonia.Security` | 权限声明、内建读取器与可选的要求来源 |
| `Extensions` | 全局 | 字符串、集合、反射、Task、JSON 路径读取等扩展方法 |

## 全局命名空间与 `System`

以下工具类按惯例直接放到全局命名空间或 `System` 命名空间（`using System;` 即可用，无需额外引入）。

### 断言与校验

#### `Check`

断言工具类，条件不满足时抛出异常：

```csharp
Check.Ensure(list != null && list.Count > 0, "list 不能为空");
var item = Check.EnsureNotNull(value, nameof(value));
var code = Check.EnsureNotNullOrEmpty(code, nameof(code), maxLength: 16, minLength: 2);
Check.EnsureIsMatch(email, nameof(email), @"^[^@\s]+@[^@\s]+$");
Check.EnsureAssignableTo<Animal>(typeof(Dog), nameof(type));
Check.EnsureLengthInRange(name, "name", maxLength: 50);
```

#### `CheckResult<TValue>`

携带值与校验状态的结果对象，可链式处理：

```csharp
var result = Check.Ensure(42, v => v > 0);          // IsValid == true
result.Success(v => Console.WriteLine($"ok: {v}"))
      .Failure(v => Console.WriteLine($"bad: {v}"));

if (result.IsValid)
{
    int value = result;   // 隐式转换为 TValue
}
```

#### `ExceptionAssert`

按条件抛出指定类型异常：

```csharp
ExceptionAssert.ThrowIf<ArgumentOutOfRangeException>(count < 0, "count 必须大于等于 0");
ExceptionAssert.ThrowIf<InvalidOperationException>(notReady,
    () => new InvalidOperationException("未就绪"));
ExceptionAssert.ThrowIf<NotSupportedException>(unsupported);
```

#### `Invariant`

仅在 DEBUG 构建下生效的不变量断言（Release 中被编译移除）：

```csharp
Invariant.Require(_state == State.Ready, "状态必须为 Ready");
```

### `Optional<T>`

可空值的容器（有值时保证非空）：

```csharp
Optional<string> maybe = Optional<string>.OfNullable(GetNameOrNull());

maybe.IfPresent(n => Console.WriteLine(n));            // 有值才执行
string name = maybe.Or("guest");                        // 默认值
int length = maybe.Select(s => s.Length).Or(-1);        // 链式转换
string value = maybe.GetOrThrow<InvalidOperationException>(
    () => new InvalidOperationException("缺失"));
```

### `Check`（全局、非泛型断言之补充）

见上文 `Check` 一节。另外还有：

#### `CheckResult<TValue>`、`ExceptionAssert`、`Invariant`

均已包含在使用示例中，此处从略。

### `Clock`

Unix 时间戳辅助：

```csharp
long ms = Clock.GetUnixTimestampMillis();
long ticks = Clock.GetUnixTimestampTicks();
long then = Clock.ToUnixTimestampMillis(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc));
```

### ID 生成

#### `ObjectId` 与 `ObjectId<T>`

可包装 `int` / `long` / `Guid` / `string` 的值类型 ID，支持双向隐式转换，并提供多种 ID 生成器入口：

```csharp
ObjectId snowflake = ObjectId.Snowflake();               // long 雪花 ID
ObjectId ulid = ObjectId.Ulid();                         // 26 位 ULID 字符串
ObjectId guid = ObjectId.NewGuid(GuidType.SequentialAtEnd); // SQL Server 风格顺序 Guid
ObjectId random = ObjectId.Random();                     // 随机字符串 ID

ObjectId id = 42;                                        // long -> ObjectId
long back = id;                                          // ObjectId -> long

ObjectId<Guid> gid = Guid.NewGuid();                     // 泛型变体
Guid g = gid;
```

#### `GuidType`

Guid 生成策略枚举：`Empty`、`Simple`（随机 v4）、`SequentialAsString`（MySQL/PostgreSQL 风格）、`SequentialAsBinary`（Oracle 风格）、`SequentialAtEnd`（SQL Server 风格）。

### 单例与对象池

#### `Singleton<T>`

```csharp
var svc = Singleton<MyService>.Get(() => new MyService());
MyService same = Singleton<MyService>.Instance;
```

#### `ObjectPool<T>` 与 `IObjectPoolPolicy<T>`

```csharp
sealed class ListPolicy : IObjectPoolPolicy<List<int>>
{
    public List<int> CreateNew() => new();
    public bool Return(List<int> value) { value.Clear(); return true; }
}

var pool = new ObjectPool<List<int>>(new ListPolicy());
var list = pool.Lease();
try { list.Add(1); }
finally { pool.Return(list); }
```

### 生命周期、弱引用与事件

#### `DisposableObject` / `DisposedEventArgs`

提供 `Disposed` 事件与终结器兜底的抽象基类：

```csharp
sealed class Resource : DisposableObject
{
    private Stream? _stream;
    protected override void Dispose(bool disposing)
    {
        if (disposing) _stream?.Dispose();
    }
}

using var r = new Resource();
r.Disposed += (s, e) => Console.WriteLine($"Disposed, hash={e.HashCode}");
```

#### `Weak<T>` 与 `WeakEventManager`

```csharp
var weak = new Weak<MyClass>(instance);
if (weak.Target is { } alive)
{
    alive.DoWork();
}
```

#### `AsyncEventHandler<TEventArgs>` 与 `Empty`、`Unit`

```csharp
bool isEmpty = Empty.Value.ToString() == "";   // true
Task unitTask = Unit.Task;                    // 已完成的任务
```

#### `LikeOperator` 与 `TextCaseType` / `TextTrimType`

```csharp
bool a = LikeOperator.LikeString("Hello, World!", "hello*"); // true
bool b = LikeOperator.LikeString("abc", "a?c");              // true

string trimmed = "  text  ".Trim(TextTrimType.Both);
string camel = "hello_world".ToCamelCase();                 // "helloWorld"
```

#### `EnumHelper` 与 `EnumParser<T>`、`Reflect`（见下方 Reflection 章节）

### `RequestContext`

HTTP 请求上下文载体：

```csharp
var ctx = new RequestContext
{
    Method = "GET",
    Path = "/api/orders",
    Headers = new Dictionary<string, string> { ["Authorization"] = "Bearer abc" }
};
string auth = ctx.Authorization;   // "Bearer abc"
```

### 其它

#### `ShortUniqueId`

Hashids 风格的短 ID 编码器：

```csharp
var codec = new ShortUniqueId(salt: "my-key", minHashLength: 8);
string hash = codec.Encode(12345);                 // 例如 "Mz4ZQJkX"
long decoded = codec.DecodeSingleInt64(hash);      // 12345
```

#### `ObjectId` / `ObjectId<T>`、`UlidGenerator`、`GuidGenerator`、`RandomId`

见上方「ID 生成」一节。

---

### JSON 路径读取

`Extensions.GetValue<TValue>` 按 `.` 或 `/` 分隔的路径读取 `JsonNode`，路径不存在时返回目标类型的默认值：

```csharp
var node = JsonNode.Parse("""{"user":{"name":"Alice"},"items":[{"id":1}]}""")!;

var name = node.GetValue<string>("user.name");
var id = node.GetValue<int>("items/0/id");
```

## `Nerosoft.Euonia.Collections`

```csharp
using Nerosoft.Euonia.Collections;
```

### `DequeCollection<T>`

环形缓冲实现的双端队列，两端 O(1) 进出队，同时实现 `IList<T>`：

```csharp
var deque = new DequeCollection<string>();
deque.AddToBack("b");
deque.AddToFront("a");                    // [a, b]
deque.InsertRange(2, new[] { "c", "d" }); // [a, b, c, d]

string first = deque.RemoveFromFront();   // "a"
string last = deque.RemoveFromBack();     // "d"
deque[0] = "B";
string[] snapshot = deque.ToArray();      // ["B", "c"]
```

### `TypeList` / `TypeList<T>`

仅允许"可赋值给基类型"的类型集合：

```csharp
class Animal { }
class Dog : Animal { }
class Cat : Animal { }

var types = new TypeList<Animal>();
types.AddType<Dog>();
types.TryAddType<Dog>();                  // false，已存在
bool hasDog = types.ContainsType<Dog>(); // true
types.RemoveType<Cat>();
```

### `ObservableGroup` / `ReadOnlyObservableGroup` / `ObservableGroupedCollection`

可观测分组集合（每个组本身是 `ObservableCollection` + 不可变 `Key`）：

```csharp
var group = new ObservableGroup<string, int>("A", new[] { 1, 2, 3 });
group.Add(4);
string key = group.Key;   // "A"

var grouped = new ObservableGroupedCollection<char, string>(
    words.GroupBy(w => w[0]));
grouped.Add(new ObservableGroup<char, string>('x', new[] { "xray" }));
```

### `PageableCollection` / `ViewCollection`

分页 / 视图集合：

```csharp
var page = new PageableCollection<int>(new[] { 1, 2, 3, 4 })
{
    PageNumber = 2,
    PageSize = 2,
    TotalCount = 4
};
page.StartPosition;   // 3
page.EndPosition;     // 4
page.PageCount;       // 2

var view = new ViewCollection<string>(items, totalCount: 120);
view.TotalCount;      // 120
```

### 其它

`TreeView<TEntity>`（树节点）、`EquatableReadOnlyList<T>`（按元素比较相等性）、`ReadOnlyObservableGroup`、`ObservableGroupedCollection` 等，API 详见源码与下文"反射/工具"章节示例。

---

## `Nerosoft.Euonia.Reflection`

```csharp
using Nerosoft.Euonia.Reflection;
```

### 类型内省：

```csharp
var isDerived = typeof(Dog).IsSubclassOf(typeof(Animal));
var isGeneric = typeof(List<int>).IsAssignableToGenericType(typeof(IList<>));  // true
```

### `Reflect` / `Reflect<TTarget>`

从 Lambda 表达式提取 `PropertyInfo` / `MethodInfo`，并支持读写属性值（含点分隔路径）：

```csharp
class Address { public string City { get; set; } }
class Person
{
    public string Name { get; set; }
    public Address Address { get; set; }
    public void Work() { }
}

var person = new Person { Name = "Alice", Address = new Address { City = "Rome" } };

Reflect.SetValue(person, "Bob", p => p.Name);
object name = Reflect.GetValue(person, p => p.Name);          // "Bob"

object city = Reflect.GetValue(person, typeof(Person), "Address.City"); // "Rome"
Reflect.SetValue(person, typeof(Person), "Address.City", "Paris");
```

### `TypeHelper` / `EnumHelper` / `EnumParser<T>`

```csharp
int n = TypeHelper.CoerceValue<int, string>("42");            // 42
var color = TypeHelper.CoerceValue<ConsoleColor>(typeof(string), "Red");

var desc = EnumHelper.GetCustomerAttribute<DescriptionAttribute>(Status.Active);
if (EnumParser<DayOfWeek>.TryParse("Friday", out var day)) { }
```

### `AssemblyHelper` / `AssemblyLoadContextManager`

```csharp
var types = AssemblyHelper.GetAllTypes(typeof(string).Assembly);
var assemblies = AssemblyHelper.LoadAssemblies(AppContext.BaseDirectory,
    SearchOption.TopDirectoryOnly)-var
```

### `PropertyAccessorCache<T>`

缓存属性的 Lambda 访问器表达式：

```csharp
LambdaExpression expr = PropertyAccessorCache<Person>.Get(nameof(Person.Name));
// expr 形如 p => p.Name
```

---

## `Nerosoft.Euonia.Threading`

所有协调原语均返回 `AwaitableDisposable<T>`，请始终使用 `using (await x.LockAsync())` 形式。

### `AsyncLock`

不可重入的异步互斥锁：

```csharp
private readonly AsyncLock _mutex = new();

public async Task DoStuffAsync()
{
    using (await _mutex.LockAsync())
    {
        await Task.Delay(TimeSpan.FromSeconds(1));
    }
}
```

### `AsyncSemaphore`

异步计数信号量：

```csharp
var semaphore = new AsyncSemaphore(2apsed);

using (await semaphore.LockAsync())   // 占一个槽位
{
    // 最多 2 个并发调用者
}

await semaphore.WaitAsync();
try { /* ... */ }
finally { semaphore.Release(); }
```

### `AsyncAutoResetEvent` / `AsyncManualResetEvent`

```csharp
var are = new AsyncAutoResetEvent();
are.Set();
await are.WaitAsync();   // 已置位则立即返回并自动复位

var mre = new AsyncManualResetEvent();
Task waiter = mre.WaitAsync();
mre.Set();               // 所有等待者完成
await waiter;
mre.Reset();             // 复位后新等待者再次阻塞
```

### `AsyncLazy<T>`

线程安全、可直接 await 的异步惰性初始化：

```csharp
var lazy = new AsyncLazy<int>(async () =>
{
    await Task.Delay(100);
    return 42;
}, AsyncLazyFlags.RetryOnFailure);

int answer = await lazy;
```

### `AsyncMonitor` 与 `AsyncConditionVariable`

```csharp
var monitor = new AsyncMonitor();

using (await monitor.EnterAsync())
{
    while (!IsReady)
        await monitor.WaitAsync();   // 等待期间释放监视器
    monitor.Pulse();                 // 唤醒一个等待者
}
```

### `AsyncCountdownEvent`

```csharp
var cde = new AsyncCountdownEvent(2);
Task allDone = cde.WaitAsync();
cde.Signal();
cde.Signal();          // 归零 -> allDone 完成
await allDone;
```

### `AsyncProducerConsumerQueue` / `AsyncCollection`

```csharp
var queue = new AsyncProducerConsumerQueue<int>(maxCount: 5);
await queue.EnqueueAsync(10);
int value = await queue.DequeueAsync();

queue.CompleteAdding();
foreach (var item in queue.GetConsumingEnumerable()) { }
```

### `TimeQueue<T>`

线程安全、进程内的定时队列：按“到期时间优先、同到期时间先进先出”的顺序交付条目。使用 `TimeProvider`（默认 `TimeProvider.System`）计时，内部只保留一个定时器，不引入第三方依赖，也不自动执行回调。

```csharp
using Nerosoft.Euonia.Threading;

using var queue = new TimeQueue<string>();
var reminder = queue.Enqueue("order-42", TimeSpan.FromSeconds(30));
queue.Enqueue("welcome", TimeSpan.FromSeconds(1));

var first = await queue.DequeueAsync();  // 约 1 秒后到期：welcome
Console.WriteLine(first!.Value);
Console.WriteLine(reminder.TryCancel()); // True；取消后不再出队

queue.Enqueue("audit", TimeSpan.FromSeconds(2));
queue.Complete();                        // 停止入队，仍按到期顺序排空既有条目
while (await queue.DequeueAsync() is { } item)
{
    Console.WriteLine(item.Value);       // audit；随后 DequeueAsync 返回 null
}
```

- `Enqueue` 支持立即可取、相对延迟和绝对 `DateTimeOffset`，返回可取消的 `TimeQueueEntry<T>`；`Count` / `NextDueTime` / `IsCompleted` 可观察状态，`TryDequeue` 只取已到期条目。
- `Complete` 只拒绝新入队，已入队条目继续按原到期时间交付；`Dispose` / `DisposeAsync` 会清空待处理条目、释放定时器，并让等待者收到 `ObjectDisposedException`。
- 等待长度按 `TimeProvider` 的单调时间计算，墙钟跳变不会移动已入队条目的相对延迟；超过单次定时器上限的长延迟会分段唤醒。队列不持久化、不跨进程。

### `PauseToken` / `PauseTokenSource`

协作式暂停：

```csharp
var source = new PauseTokenSource();
var pauseToken = source.Token;

async Task WorkerAsync()
{
    while (true)
    {
        await pauseToken.WaitWhilePausedAsync();  // 未暂停时立即返回
        await DoWorkAsync();
    }
}

source.IsPaused = true;    // 工作循环在此阻塞
source.IsPaused = false;   // 恢复
```

### `DeferralManager` / `IDeferralSource`

让事件参数声明"异步处理器仍在运行"：

```csharp
var manager = new DeferralManager();

using (manager.DeferralSource.GetDeferral())
{
    await ProcessSlowlyAsync();   // 离开作用域才算完成
}

await manager.WaitForDeferralsAsync();
```

### `State` 与 `StatefulMutex`

绑定状态令牌的跨任务互斥锁，状态失效则获取失败：

```csharp
var mutex = new StatefulMutex();
var state = mutex.State;

using (await mutex.AcquireAsync(state)) { }

mutex.InvalidateState();
using (await mutex.AcquireAsync(state)) { }   // 抛出 InvalidOperationException
```

### `NotifyTaskCompletion<T>`

任务包装器，完成时触发 `PropertyChanged`：

```csharp
var watcher = new NotifyTaskCompletion<int>(LoadAsync());
watcher.PropertyChanged += (s, e) =>
{
    if (e.PropertyName == nameof(watcher.IsFaulted) && watcher.IsFaulted)
        Console.WriteLine(watcher.ErrorMessage);
};
```

### `AsyncContext` 与 `AsyncContextThread`

```csharp
AsyncContext.Run(async () =>
{
    await Task.Delay(100);
    // 此处 AsyncContext.Current != null
});

int result = AsyncContext.Run(async () =>
{
    await Task.Delay(100);
    return 42;
});

using (var thread = new AsyncContextThread())
{
    await thread.Factory.Run(async () => await DoWorkAsync());
    await thread.JoinAsync();
}
```

### `TimeoutValue` / `TimeoutTask`

```csharp
TimeoutValue timeout = TimeSpan.FromSeconds(5);   // TimeSpan 隐式转换
timeout.InMilliseconds;                           // 5000
timeout.IsInfinite;

using (var t = new TimeoutTask(TimeSpan.FromSeconds(5), CancellationToken.None))
{
    await t.Task; // 5 秒后完成
}
```

### `TaskHelper` / `TaskConstants` / `CancellationTokenTaskSource`

```csharp
Task done = TaskConstants.Completed;               // 复用已完成实例
Task<int> zero = TaskConstants<int>.Default;

int result = TaskHelper.Run(async (int x) => new ValueTask<int>(x * 2), 21);

using (var source = new CancellationTokenTaskSource<int>(cts.Token))
{
    Task<int> first = await Task.WhenAny(source.Task, DoWorkAsync());
    if (first == source.Task) { /* 已取消 */ }
}
```

---

## `Nerosoft.Euonia.Threading.Interop`

```csharp
using Nerosoft.Euonia.Threading.Interop;
```

将回调 / 句柄等待转换为 `Task`：

```csharp
public event EventHandler? MyEvent;

Task<EventArguments<object, EventArgs>> next =
    EventAsyncFactory.FromEvent(h => MyEvent += h, h => MyEvent -= h);

MyEvent?.Invoke(this, EventArgs.Empty);
var args = await next;
```

```csharp
var wh = new ManualResetEvent(false);
Task signalled = WaitHandleAsyncFactory.FromWaitHandle(wh);
wh.Set();
await signalledEDER;
```

---

## 释放（`Nerosoft.Euonia.Disposing`）

幂等的同步 / 异步释放原语。

### 同步

```csharp
public sealed class Resource : SingleDisposable<FileStream>
{
    public Resource(FileStream stream) : base(stream) { }
    protected override void Dispose(FileStream context) => context.Dispose();
}

using (var r = new Resource(stream)) { }

// 委托释放
using (AnonymousDisposable.Create(() => Console.WriteLine("cleanup"))) { }

// 组合释放
using (var group = new CollectionDisposable(stream1, stream2))
{
    group.Add(someExtraDisposable);
}
```

### 异步

```csharp
public sealed class Resource : AsyncSingleDisposable<Stream>
{
    public Resource(Stream stream) : base(stream) { }
    protected override ValueTask DisposeAsync(Stream context) => context.DisposeAsync();
}

await using (var r = new Resource(stream)) { }
```

---

## 异常类型（`System` 命名空间）

所有异常均声明在 `System` 命名空间，抛出 / 捕获无需额外 `using`。

### HTTP 状态异常

| 异常 | HTTP 状态码 |
| --- | --- |
| `BadRequestException` | 400 |
| `ForbiddenException` | 403 |
| `NotFoundException` | 404 |
| `MethodNotAllowedException` | 405 |
| `RequestTimeoutException` | 408 |
| `ConflictException` | 409 |
| `TooManyRequestsException` | 429 |
| `UpgradeRequiredException` | 426 |
| `InternalServerErrorException` | 500 |
| `BadGatewayException` | 502 |
| `ServiceUnavailableException` | 503 |
| `GatewayTimeoutException` | 504 |

```csharp
throw new NotFoundException("订单 42 不存在。");
```

### `HttpStatusException`

携带任意状态码的基异常：

```csharp
throw new HttpStatusException(HttpStatusCode.Forbidden, "不能执行此操作");
```

### `HttpStatusCodeAttribute` 与 `ExceptionPrompt`

```csharp
var status = ex switch
{
    HttpStatusException http => http.StatusCode,
    _ => ex.GetType().GetCustomAttribute<HttpStatusCodeAttribute>()?.StatusCode
         ?? HttpStatusCode.InternalServerError
};
```

### 业务与通用异常

```csharp
throw new NotFoundException("订单 42 不存在。");     // 404
throw new BusinessException("ORDER_OUT_OF_STOCK", "库存不足");
throw new ConfigurationException("缺失必要配置。");
throw new InvalidValueException("值无效。");
```

---

## `Nerosoft.Euonia.Security`

```csharp
using Nerosoft.Euonia.Security;
```

### `UserPrincipal`

基于 `ClaimsPrincipal` 的只读类型化访问器：

```csharp
var principal = new UserPrincipal(httpContext.User);

if (principal.IsAuthenticated && principal.IsInRole("Admin"))
{
    string id = principal.UserId;
    string name = principal.Username;
    string tenant = principal.Tenant;
    IEnumerable<string> roles = principal.Roles;
}

bool any = principal.IsInRoles("Admin,User", separator: ",");
var claim = principal.FindClaim("email");
```

### `UserClaimTypes`

OIDC/JWT 声明名常量（`Subject = "sub"`、`Name = "name"`、`Role = "role"`、`Tenant = "tenant"` 等）。

### 权限声明与契约

权限的「基础词汇」与跨边界契约都在这里；Core 只定义契约，不绑定任何实现。

| 类型 | 用途 |
|---|---|
| `PermissionAttribute` | 声明权限要求；权限码是任意非空字符串、单一维度（`order:read` 的冒号只是命名习惯），不得以 `@` 开头，首尾空白会被裁剪 |
| `BusinessOperation` | **数据权限**的授权标识词汇（`read` / `create` / `update` / `delete` / `execute`），与权限码没有映射关系 |
| `PermissionRequirements` | 内建读取器：`For(type)` / `For(method)` / `For(type, method)` / `Merge` / `Adapt`，带缓存、裁剪与去重 |
| `IPermissionRequirementSource` | 要求来源（推荐）：`RequirementsFor(Type, MethodInfo?, string)`；不注册也能工作，码来自数据时才实现 |
| `IPermissionChecker` / `IObjectScopeAuthorizer` / `IObjectOperationResolver` | 操作权限判定 / 行级数据权限判定 / 对象状态 → 操作的跨边界契约 |

已废弃成员：

| 成员 | 现状 | 替代 |
|---|---|---|
| `IPermissionCodeSource` | 保留，标 `[Obsolete]` | `IPermissionRequirementSource` |

契约关系如图 1 所示。

<img src="../../docs/assets/permission/core-contracts.svg" alt="图 1：Core 权限契约关系" width="760" />

**图 1：Core 权限契约关系**

如图 1 所示，声明由 `PermissionRequirements` 读取并缓存；`IPermissionRequirementSource` 是可选增量；
`IPermissionChecker` / `IObjectScopeAuthorizer` / `IObjectOperationResolver` 由使用方实现。

```csharp
[Permission("order:read")]                  // 类型级：对该类型的所有方法生效
public class Order
{
    [Permission("order:cancel")]            // 方法级：只在 Cancel 被调用时生效
    public void Cancel() { }
}

var typeRequirements = PermissionRequirements.For(typeof(Order));
var method = typeof(Order).GetMethod(nameof(Order.Cancel))!;
var requirements = PermissionRequirements.For(typeof(Order), method);   // 类型级 ∪ 方法级
```


### 账号与凭据异常

```csharp
throw new AccountNotFoundException("user@example.com");    // 账号不存在
throw new AccountLockedException("user@example.com");     // 账号已锁定
throw new CredentialIncorrectException(userName);         // 凭据不正确

catch (AccountException ex)
{
    var identity = ex.Identity;
    var details = ex.Details;
}
```

### 密码学

`Cryptography`（AES/DES/SHA/MD5/Base64/RSA）、`PasswordComplexity`、`PasswordGenerator` 与 `RandomUtility` 提供常用的安全原语：

```csharp
using Nerosoft.Euonia.Security;

var key = RandomUtility.GenerateRandomString(32);          // 32 字节 UTF-8 密钥
var cipher = Cryptography.AES.EncryptGcm("secret", key);   // AES-GCM 认证加密（推荐）
var plain = Cryptography.AES.DecryptGcm(cipher!, key);     // 密文被篡改时抛 CryptographicException
var digest = Cryptography.SHA.Encrypt(cipher!);            // SHA-256 / Base64

var password = PasswordGenerator.GeneratePassword(PasswordComplexity.All, 12, 16);
var otp = RandomUtility.GenerateRandomDigit(6);
```

| 类型 | 用途 |
|---|---|
| `Cryptography.AES` | AES 加密/解密（推荐 GCM；ECB + PKCS7 仅兼容遗留数据） |
| `Cryptography.DES` | DES 加密 / 字节数组密钥的 AES 兼容实现（ECB + PKCS7，仅限兼容遗留数据） |
| `Cryptography.MD5` | MD5 摘要（小写十六进制） |
| `Cryptography.SHA` | SHA-256 摘要（Base64 输出） |
| `Cryptography.Base64` | UTF-8 字符串的 Base64 编解码 |
| `Cryptography.RSA` | RSA 加密/解密（PEM、PKCS#1、PKCS#8、SPKI；默认 OAEP-SHA256 填充） |
| `PasswordComplexity` / `PasswordGenerator` | 按字符类型要求生成密码学安全密码 |
| `RandomUtility` | 安全随机字符串/数字/字节，`Random` 的安全实现 |

安全约束：

- 新数据请使用 AES-GCM（`EncryptGcm` / `DecryptGcm`，随机 nonce + 认证标签，篡改抛 `CryptographicException`）；ECB + PKCS7 不隐藏明文模式，仅用于兼容遗留数据。
- 所有加解密 API 均要求显式传入密钥；内置默认密钥的无参重载已删除。
- RSA 默认使用 OAEP（SHA-256）填充；PKCS#1 v1.5 仅通过显式传入 `RSAEncryptionPadding.Pkcs1` 的重载兼容遗留数据。
- `Cryptography.SHA` 是一次 SHA-256，不能替代 PBKDF2/Argon2 等慢哈希。
- `Cryptography.DES` / `Cryptography.MD5` 仅限兼容遗留数据；新数据请优先使用 AES-GCM 与 SHA-256。

完整 API 见 [Euonia.Core API 手册](../../docs/user-manual/Euonia.Core/API.md)，用法见 [教程](../../docs/user-manual/Euonia.Core/TUTORIAL.md)。

---

## `Nerosoft.Euonia.Windows`

```csharp
using Nerosoft.Euonia.Windows;
```

`ICommand` 实现，适用于 WPF / WinUI 等 MVVM 场景。

### `DelegateCommand` / `DelegateCommand<T>`

```csharp
var cmd = new DelegateCommand<string>(
    s => Save(s),
    s => !string.IsNullOrEmpty(s));

if (cmd.CanExecute(text)) { cmd.Execute(text); }
cmd.RaiseCanExecuteChanged();
```

### `GenericCommand` / `GenericCommand<T>`

```csharp
var cmd = new GenericCommand
{
    CanExecuteCallback = p => p is int n && n > 0,
    ExecuteCallback = p => Process((int)p!)
};

cmd.Execute(42);
```

---

## `System.ComponentModel.DataAnnotations` 验证特性

### `GuidAttribute`

校验字符串是否为合法 GUID：

```csharp
public class OrderModel
{
    [Required, Guid]
    public string OrderId { get; set; }
}
```

### `CollectionCountAttribute`

校验集合元素数量范围：

```csharp
public class PagedModel
{
    [CollectionCount(1, 100)]   // 至少 1 个，至多 100 个
    public ICollection<string> Tags { get; set; }
}
```

### `JsonAttribute`

校验字符串是否为格式良好的 JSON；null 放行，需要非空时配合 `[Required]`：

```csharp
public class PayloadModel
{
    [Required, Json]
    public string Payload { get; set; }
}
```

### `PasswordAttribute`

校验密码长度与字符类型复杂度（默认 8 至 128 位，且同时包含小写、大写、数字与符号；null 放行）：

```csharp
public class RegisterModel
{
    [Required, Password]
    public string Password { get; set; }

    [Password(10, 64, PasswordComplexity.ContainsLowercase | PasswordComplexity.ContainsDigit)]
    public string NewPassword { get; set; }
}
```

### `DateTimeRangeAttribute`

校验 `DateTime`、`DateTimeOffset`、`DateOnly`、`TimeOnly` 是否位于范围内，边界收录方式使用 `RangeBoundary`（默认 `Both`）：

```csharp
public class BookingModel
{
    [DateTimeRange("2026-01-01", "2026-12-31")]
    public DateOnly Date { get; set; }

    [DateTimeRange("09:00", "18:00", RangeBoundary.Left)]
    public TimeOnly StartTime { get; set; }
}
```

### `GreaterThanAttribute` / `LessThanAttribute`

校验当前成员严格大于或严格小于同一对象上的属性或字段值；任一方为 null 时放行，数值类型支持相互比较：

```csharp
public class PeriodModel
{
    public DateOnly StartDate { get; set; }

    [GreaterThan(nameof(StartDate))]
    public DateOnly? EndDate { get; set; }

    public int MinAmount { get; set; }

    [GreaterThan(nameof(MinAmount))]
    [LessThan(nameof(MaxAmount))]
    public int? Amount { get; set; }

    public int MaxAmount { get; set; }
}
```

### `LambdaAttribute`

使用自定义委托、命名方法或 lambda 表达式文本验证（null 放行且不调用委托或表达式；验证方法可接收值或值 + `ValidationContext`，返回 `bool` 或 `ValidationResult`）：

```csharp
public class OrderModel
{
    // 特性语法：引用模型自身或指定类型上的方法
    [Lambda(nameof(ValidateNumber))]
    public string Number { get; set; }

    [Lambda(typeof(OrderRules), nameof(OrderRules.ValidateStatus))]
    public string Status { get; set; }

    // 特性语法：直接传入 lambda 表达式文本
    [Lambda(@"x => x.StartsWith(""SO-"")")]
    public string NumberText { get; set; }

    private static bool ValidateNumber(string value) => value.StartsWith("SO-");
}

// 代码中直接传入 lambda 委托
var attribute = new LambdaAttribute(value => value is int count && count > 0)
{
    ErrorMessage = "{0} 必须大于 0"
};
var valid = Validator.TryValidateValue(1, new ValidationContext(new object()), results, new[] { attribute });

// 也可以直接传入表达式文本；支持单参数或 (value, context) 双参数
var expression = new LambdaAttribute("(value, ctx) => value.Length >= 3 && ctx.DisplayName == \"Code\"");
```

表达式文本支持：成员访问（`x.Length`）、方法调用（`x.StartsWith("SO-")`）、索引器（`x[0]`）、字面量（布尔、null、数字、字符串、字符）、`!`、`&&`、`||`、`==`、`!=`、`<`、`<=`、`>`、`>=`、`+`、`-`、`*`、`/`、`%`、`??`、三元表达式与括号，表达式结果需为 `bool` 或 `ValidationResult`。

---

## 扩展方法（全局 `Extensions`）

库在全局命名空间提供了 `Extensions` 静态扩展类，按领域分文件组织：

```csharp
// 字符串
string kebab = "HelloWorld".ToKebabCase();     // "hello-world"
string snake = "HelloWorld".ToSnakeCase();     // "hello_world"
string camel = "hello_world".ToCamelCase();    // "helloWorld"
bool isMail = "a@b.com".IsEmail();             // true
var trimmed = "  text  ".Trim(TextTrimType.Both);

// 集合
items.ForEach(x => Console.WriteLine(x));
var filtered = people.WhereIf(onlyAdults, p => p.Age >= 18);
var v = dict.GetValueOrDefault("k");
dict.GetOrAdd("k", () => new Value());
var sorted = deps.SortByDependencies();        // 拓扑排序

// 对象 / 反射
var session = obj.As<ISession>();
var to = obj.To<double>();
object city = Reflect.GetValue(person, typeof(Person), "Address.City");

// 异常 / 事件
string full = ex.GetFullMessage();
handler.CheckAndInvoke(this, e);

// 枚举
bool valid = someEnum.IsValid();
string desc = DayOfWeek.Monday.GetDescription();

// 线程 / Task
await someTask.WaitAsync(ct);
Task ignored = someTask.Ignore();
SynchronizationContextSwitcher.NoContext(() => { });
```

## 文档

更多详细信息与高级用法，参见 [Euonia GitHub 仓库](https://github.com/euonia-project/euonia-dotnet) 上的官方文档。

## 注意事项 / 限制

- 大量类型位于**全局命名空间**或 `System`（`Check`、`Optional<T>`、`ObjectId`、`Singleton<T>`、`Extensions` 等），与用户代码同名时需要用 `global::` 或全名限定，否则会解析到本库类型。
- `Singleton<T>.Instance` 在尚未赋值时直接读 `ConcurrentDictionary` 索引器，会抛 `KeyNotFoundException`；请先 `Singleton<T>.Get(factory)` 或赋值（`Source/Euonia.Core/System/Singleton.cs:12-24`）。
- `ObjectId.Snowflake()` 使用进程内单例 `SnowflakeId`，而 `SnowflakeId` 是 `internal`，machineId 与 datacenterId 固定为 0、外部无法配置（`Source/Euonia.Core/System/SnowflakeId.cs:4`）；多进程/多机部署需要自行保证唯一性（例如改用 `ObjectId.Ulid()` / `ObjectId.Guid(GuidType)`），否则同一毫秒内可能生成相同 ID。
- `SnowflakeId.Next()` 在同一毫秒内自增序列号，序列耗尽时忙等下一毫秒；检测到时钟回拨会抛异常（`IDS_TIMESTAMP_EARLIER_THAN_LAST`），不会静默重试。
- `AsyncLock` / `AsyncSemaphore` 等原语是**进程内**且**不可重入**的（`Source/Euonia.Core/Threading/Coordination/AsyncLock.cs:10-12`）；跨进程互斥请使用 `Euonia.Concurrency` 系列包。
- `TimeQueue<T>` 是**进程内**定时队列，不持久化、不自动执行或重试回调；需要重启恢复或分布式调度时，请使用持久化发件箱或 `Euonia.Quartz`。
- 本包没有 DI 注册入口（没有 `AddCore`）：类型要么是静态工具，要么可直接 `new`，直接调用即可，不要期待 `services.AddCore()`。
- 目标框架为 `net10.0` / `net11.0`；更低 TFM 不在支持范围。

## 相关包

- [`Euonia.Domain`](../Euonia.Domain/README.md) —— DDD 构建块（聚合根、值对象、领域事件、仓储契约）
- [`Euonia.Modularity`](../Euonia.Modularity/README.md) —— 模块化启动与依赖注入
- [`Euonia.Mapping`](../Euonia.Mapping/README.md) —— 对象映射抽象
- [`Euonia.Validation`](../Euonia.Validation/README.md) —— 参数与对象校验

## 常见问题与故障排查

### 多实例部署时 `ObjectId.Snowflake()` 生成重复 ID

**原因**：`SnowflakeId` 是 `internal` 单例，machineId 与 datacenterId 固定为 0（`Source/Euonia.Core/System/SnowflakeId.cs:4`），同一毫秒内两个进程会算出相同值（`Source/Euonia.Core/System/ObjectId.cs:191`）。
**解决**：分布式场景改用 `ObjectId.Ulid()` 或 `ObjectId.Guid(GuidType)`；确实需要雪花 ID 时由宿主生成并保证机器位唯一，再 `new ObjectId(long)`。

### 读 `Singleton<T>.Instance` 抛 `KeyNotFoundException`

**原因**：`Instance` 的 getter 直接索引 `ConcurrentDictionary`，未初始化就抛异常（`Source/Euonia.Core/System/Singleton.cs:12-16`）。
**解决**：先 `Singleton<T>.Get(() => new T())`，或显式赋值 `Singleton<T>.Instance = ...`；需要随容器释放的对象不要放进 `Singleton<T>`。

### 异步锁偶发卡死

**原因**：`AsyncLock` 不可重入（`Source/Euonia.Core/Threading/Coordination/AsyncLock.cs:10-12`），同一异步流里嵌套 `await _lock.LockAsync()` 会等待自己已持有的锁。
**解决**：把加锁范围收敛到单个方法；跨方法时改用 `AsyncMonitor`，或给 `LockAsync(ct)` 传超时令牌。

### 业务代码里 `Check` / `ObjectId` 报 CS0104 二义性

**原因**：这些类型位于全局命名空间，与 `using` 引入的同名类型同时可见。
**解决**：用 `global::Check` / `global::ObjectId` 限定，或在文件顶部起别名；不要为此修改库的命名空间。

### `Check.Ensure` 抛的是 `InvalidOperationException`

**原因**：`Ensure` 表示状态断言，失败抛 `InvalidOperationException`；只有 `EnsureNotNull` 抛 `ArgumentNullException`（`Source/Euonia.Core/System/Check.cs:106-133`）。
**解决**：参数校验用 `EnsureNotNull` / `EnsureNotNullOrEmpty`，业务前置条件用 `Ensure`，并在调用方 catch 对应类型。

## 最佳实践

- **ID 选型跟着部署形态走**：单进程用 `ObjectId.Snowflake()`，分布式默认 `ObjectId.Ulid()`，需要与 Guid 生态互操作时用 `ObjectId.Guid(GuidType)`。
- **锁只包住共享可变状态**：`using (await _lock.LockAsync(ct))` 里不要放长耗时 I/O 或再次获取同一把锁。
- **异步原语一律传 `CancellationToken`**：请求取消时等待能及时退出，避免线程与请求堆积。
- **进程级单例只放无状态工具**：有生命周期的东西交给 DI 容器，不要塞进 `Singleton<T>`。
- **升级前读 `## 版本与兼容`**：本包被所有 Euonia 包引用，TFM 或 BCL 行为变化会向下游扩散。

## 版本与兼容

| 项 | 值 |
|---|---|
| 目标框架 | `net10.0`、`net11.0` |
| 第三方依赖 | 无（仅 BCL） |

- 文档标注的命名空间即当前源码位置（`Check` / `ObjectId` / `Extensions` 在全局，`Optional<T>` / `Singleton<T>` 在 `System`）；升级后若发现位置变化，以源码为准并回提本文档。
- `SnowflakeId` 是 `internal`，不在兼容性承诺内；外部只应依赖 `ObjectId` 的公开工厂方法。
- 更低 TFM（`net8.0` / `net9.0`）不在支持范围；跨大版本升级时先升 TFM，再升包。

## 许可证

本项目依据仓库根目录的 [GNU General Public License v3.0](../../LICENSE) 发布。
