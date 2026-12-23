# TimeQueue 规划与设计

> 状态：已评审并实施。所属：`Euonia.Core`（`Nerosoft.Euonia.Threading`）。

## 1. 规划

### 1.1 背景

`Euonia.Core` 已提供 `AsyncProducerConsumerQueue<T>` 等异步协调原语，但缺少“在指定时间之后才能被取走”的队列。业务侧若用 `Task.Delay` 加普通队列自行拼装，容易在重排、取消、完成和释放并发发生时丢条目、重复唤醒或挂起等待者。

### 1.2 目标

- 在 `Euonia.Core` 内提供纯内存、进程内的 `TimeQueue<T>`，**不引入任何第三方依赖**（仅使用 BCL）。
- 支持按绝对时间或相对延迟入队；到期前不可出队，到期后按“到期时间优先、同到期时间先进先出”的顺序出队。
- 支持多个并发生产者、多个并发消费者，以及一个或多个异步等待者。
- 支持在条目出队前取消；支持停止入队后继续按到期时间排空；支持幂等释放。
- 通过 `TimeProvider` 注入时钟和定时器，便于宿主统一时间源并进行确定性测试。
- 公开 API 完整 XML 文档，并提供设计与测试证据。

### 1.3 非目标

- 不提供持久化、跨进程/分布式调度、重启恢复或投递保证；这些能力应由持久化发件箱或调度框架负责。
- 不自动执行回调。`TimeQueue<T>` 只负责“何时可出队”，消费者自行处理异常、重试与并发度（可作为调度器的基础构件）。
- 不提供容量上限和背压；`Enqueue` 只做内存入队，不使用异步等待。
- 不依赖墙钟漂移重新计算已有条目的等待时长。

### 1.4 验收标准

1. 条目严格按到期时间与入队序号出队，未到期条目无法通过 `TryDequeue` 或 `DequeueAsync` 获取。
2. 新入队的更早到期条目会重新设置唤醒；取消最早条目后定时器指向下一个有效条目；超过单次定时器上限的长延迟会分段等待。
3. 多个等待者能被到期、新增、完成、取消、释放正确唤醒，不发生丢失唤醒或以轮询忙等。
4. `Complete` 后仍交付所有已入队条目，排空后 `DequeueAsync` 返回 `null`；等待中的消费者会被唤醒。
5. `Dispose`/`DisposeAsync` 后释放定时器与所有条目，等待者收到 `ObjectDisposedException`，重复释放安全。
6. 测试不依赖第三方库，不靠长时间真实等待，覆盖功能、参数边界、定时器重排与并发压力。
7. 目标框架 `net10.0`、`net11.0` 构建通过，`Euonia.Core.Tests` 全部通过。

## 2. 设计

### 2.1 公共 API

命名空间：`Nerosoft.Euonia.Threading`。

```csharp
public sealed class TimeQueue<T> : IDisposable, IAsyncDisposable
{
    public TimeQueue(TimeProvider? timeProvider = null);
    public int Count { get; }
    public bool IsCompleted { get; }
    public DateTimeOffset? NextDueTime { get; }
    public TimeQueueEntry<T> Enqueue(T item);
    public TimeQueueEntry<T> Enqueue(T item, TimeSpan delay);
    public TimeQueueEntry<T> Enqueue(T item, DateTimeOffset dueTime);
    public bool TryDequeue([NotNullWhen(true)] out TimeQueueEntry<T>? entry);
    public ValueTask<TimeQueueEntry<T>?> DequeueAsync(CancellationToken cancellationToken = default);
    public void Complete();
    public void Dispose();
    public ValueTask DisposeAsync();
}

public sealed class TimeQueueEntry<T>
{
    public T Value { get; }
    public DateTimeOffset DueTime { get; }
    public bool IsPending { get; }
    public bool TryCancel();
}
```

API 约定：

- `Enqueue(item)` 等价于延迟为 0，立即可取。
- `Enqueue(item, delay)`：`delay < TimeSpan.Zero` 抛 `ArgumentOutOfRangeException`；`delay == 0` 立即可取；导致 `DateTimeOffset` 溢出的延迟抛 `ArgumentOutOfRangeException`（参数名 `delay`）。
- `Enqueue(item, dueTime)`：`dueTime` 已到或已过时立即可取；`DueTime` 保留调用方传入的偏移量；比较使用 UTC 时刻。
- `Enqueue` 返回条目句柄。`TryCancel()` 只在条目仍为 `Pending` 时返回 `true`，随后它不再出队、不计入 `Count`、不阻止完成排空；已出队、已取消或队列已释放时返回 `false`。
- `DequeueAsync`：有到期条目时同步完成，否则异步等待下一个到期条目；已 `Complete` 且没有有效条目时返回 `null`；参数取消抛 `OperationCanceledException`；队列已释放抛 `ObjectDisposedException`。
- `TryDequeue`：仅取当前已到期的队首；没有到期条目时返回 `false`。已释放时抛 `ObjectDisposedException`。
- `Count`：当前 `Pending` 条目数；已取消条目不计入。`NextDueTime`：最早 `Pending` 条目的 `DueTime`，没有则为 `null`。
- `IsCompleted`：已调用 `Complete` 或已释放时为 `true`。
- `Complete`：幂等；拒绝后续入队（`InvalidOperationException`），但已入队条目仍按原到期时间交付，排空后等待者返回 `null`。
- `Dispose` / `DisposeAsync`：幂等；清空有效条目并将它们的句柄置为不可取消，释放内部定时器；正在等待的 `DequeueAsync` 以 `ObjectDisposedException` 结束；此后除释放与只读状态外的操作抛 `ObjectDisposedException`。
- 队列不禁止 `null` 元素或 `null` 引用条目，元素由调用方按 `T` 的可空性约定处理。

### 2.2 时间语义

- 内部使用 `TimeProvider`。构造时记录基准 `GetTimestamp()` 与 `GetUtcNow()`；所有等待和排序均基于 `GetElapsedTime(baseTimestamp, GetTimestamp())` 的**单调已流逝时间**，不受系统墙钟回拨或跳变影响。
- 相对延迟在入队时换算为相对队列基准的单调截止刻度；绝对时间按入队时的 `GetUtcNow()` 换算，已是过去时间则立即可取。`DueTime` 是入队时确定的展示用 UTC 时刻。
- 仅使用一个由 `TimeProvider.CreateTimer` 创建的 `ITimer`，默认不启用；只在最早的有效条目仍未来到时设置一次性回调。
- 单次定时器延迟限制为 `uint.MaxValue - 1` 毫秒（约 49.7 天）。超过时先等待该上限，回调中重新按剩余单调时间设置；所以 `DateTimeOffset` 支持范围内的远期时间也能正确调度，无需轮询。

### 2.3 数据结构与排序

- `PriorityQueue<TimeQueueEntry<T>, QueuePriority>`；优先级键为 `(DueAtElapsedTicks, Sequence)`，其中 `Sequence` 是入队时单调递增的 `long`。先比到期时间，再比入队顺序，保证同一到期时刻 FIFO。
- 取消采用惰性删除：句柄状态从 `Pending` 原子迁移到 `Canceled`，`Count` 立即减一；堆中失效节点在成为堆顶检查时或清空时剔除。
- 条目状态只有 `Pending -> Dequeued` 与 `Pending -> Canceled` 两种迁移；出队和取消都在队列锁内完成，句柄的可读状态用 `Volatile.Read` 暴露。
- 每次入队、出队、取消、完成、释放或定时器触发后，都在锁内维护两项：`_activeCount == 堆中 Pending 条目数`；`_timer` 只指向最早未来条目的到期时间（或已停用）。

### 2.4 并发与唤醒协议

单把私有 `lock` 保护优先队列、有效计数、完成/释放标志、定时器和广播信号。锁内只做 O(log n) 内存操作与 `ITimer.Change`，不执行用户回调。

**广播信号**：

- 每个 `TimeQueue<T>` 持有 `TaskCompletionSource<bool>`（`RunContinuationsAsynchronously`）和等待者计数。
- 等待者在锁内检查状态；无可取条目时取得当前信号的 `Task`、计数加一、确保定时器就绪，然后出锁 `await signal.Task.WaitAsync(cancellationToken)`。
- 状态变化在锁内把信号替换为新实例并完成旧实例，从而唤醒全部等待者；等待者被唤醒后统一回到锁内重新检查。取消令牌只停止该次等待，不从队列移除任何条目。
- 没有等待者时不分配/完成广播信号；没有丢失唤醒的窗口，因为“检查状态并取得信号”与“改变状态并完成旧信号”互斥。

**定时器协议**：

- `ArmTimerLocked(elapsedNow)` 先剔除失效堆顶：若最早条目未来到期，则 `Change(min(remaining, MaxTimerDelay), Infinite)`；若最早条目已到期或队列无有效条目，则停用定时器。
- 定时器回调：锁内重新读取单调时间，广播一次让等待者检查到期条目，再重新设置定时器。若回调提前触发，剩余时间仍为正，会再次设置。
- 新条目到期时间早于当前定时器时，`Change` 会前移唤醒；取消当前最早条目时，`ArmTimerLocked` 会指向下一个有效条目或停用；队列停用或释放后回调即使迟到也因 `_disposed` 检查直接返回。

### 2.5 完成与释放状态

| 操作 | 正常 | 有未来条目 | 已 `Complete` | 已释放 |
|---|---|---|---|---|
| `Enqueue` | 入队 | 入队并前移/保持定时器 | 抛 `InvalidOperationException` | 抛 `ObjectDisposedException` |
| `DequeueAsync` | 等到期或取消 | 等到到期或取消 | 继续排空到期条目；空则 `null` | 抛 `ObjectDisposedException` |
| `TryDequeue` | 到期才返回 `true` | 返回 `false` | 仍可取出到期条目 | 抛 `ObjectDisposedException` |
| `Complete` | 设为完成 | 设完成，继续交付 | 无操作 | 抛 `ObjectDisposedException` |
| `TryCancel` | 按状态迁移 | 按状态迁移 | 仍可按状态迁移 | 返回 `false` |
| `Dispose` | 清理并释放 | 取消全部条目并释放 | 清理并释放 | 无操作 |

### 2.6 复杂度

- `Enqueue`：O(log n)；`DequeueAsync` 到期立即返回或等待：成功取出 O(log n)，等待 O(1) + 唤醒后的重新检查。
- `TryCancel`：均摊 O(log n)（句柄状态迁移 O(1)，失效堆顶最多逐步弹出）。
- `Count`/`NextDueTime`/`TryDequeue` 的读取/成功路径 O(log n)；`Dispose` O(n)。
- 队列本身不保留已取出或已取消条目的额外链表，失效节点最终随堆顶清理或清空释放。

### 2.7 方案取舍

- **轮询检查**：实现简单但浪费 CPU 且延迟受轮询周期限制，拒绝。
- **每个条目一个 `Task.Delay`**：条目多时占用大量定时器，且新入队更早条目、取消与完成时无法统一收敛；拒绝。
- **`SemaphoreSlim` 逐个 `Release` 唤醒**：必须精确知道等待者数量并与取消竞争，容易在“已释放许可但等待者取消”时产生许可泄漏；广播 + 重新检查更易证明正确，接受少量惊群。
- **堆内精确删除**：`PriorityQueue` 不提供任意删除；惰性删除把复杂度保持在可控范围且不破坏堆序。

## 3. 实施与测试计划

### 3.1 实施拆分

1. 新增 `Source/Euonia.Core/Threading/Coordination/TimeQueue.cs`（或同命名空间下的 `TimeQueue` 专用文件），包含 `TimeQueue<T>` 与 `TimeQueueEntry<T>`。
2. 新增 `Tests/Euonia.Core.Tests/Threading/TimeQueueTests.cs` 和测试内自包含的可控 `ManualTimeProvider`。
3. 更新 `Source/Euonia.Core/README.md`、`docs/user-manual/Euonia.Core/API.md`、`API-FULL.md`（如公共 API 列表需要同步）与 `CHANGELOG.md` 未发布节。
4. 单项目构建/测试，再复核差异与双目标框架构建。

### 3.2 测试矩阵

| 分组 | 场景 | 断言 |
|---|---|---|
| 入队与时间 | 0 延迟/已过绝对时间立即可取；负延迟与溢出拒绝；绝对时间偏移按 UTC 比较 | 正确排序、`DueTime` 保留、参数异常与状态不变 |
| 排序 | 到期时间乱序入队；同一到期时刻多个条目 | 到期时间优先；同刻严格 FIFO；未到期不可取 |
| 定时重排 | 等待较晚条目时入队更早条目；取消最早条目；长于 49.7 天的延迟 | 提前到期能提前唤醒；取消后正确指向下一条；长延迟分段后仍精确到期 |
| 取消 | 待处理条目取消、已出队/已取消后再取消、取消最后条目触发完成等待者 | 返回布尔符合状态；条目不再交付、计数与 `NextDueTime` 更新 |
| 完成 | 空队列完成唤醒所有等待者；有未来条目完成仍按到期交付，排空后返回 `null`；完成后入队拒绝 | 不丢条目、不挂起、异常类型正确 |
| 释放 | 有等待者时同步/异步释放；有未来条目时句柄失效；重复释放 | 等待者收到 `ObjectDisposedException`；后续操作抛异常；定时器释放 |
| 取消令牌 | 预取消令牌；等待中取消；取消后其他等待者/条目不受影响 | `OperationCanceledException`；无条目丢失 |
| 并发 | 多生产者并发入队 + 多消费者并发出队/等待；取消与入队竞争 | 每个条目恰好交付一次，无挂起、无重复、最终清空 |

### 3.3 完成定义

- 设计文档与实现一致；公共成员均有 XML 注释；`Euonia.Core` 无新增包引用。
- `dotnet test Tests/Euonia.Core.Tests/Euonia.Core.Tests.csproj -c Debug` 全部通过。
- `dotnet build Source/Euonia.Core/Euonia.Core.csproj -c Release` 的 `net10.0`、`net11.0` 均通过。
- `git diff --check` 无空白错误，最终回复列出设计、实现、测试与文档结果。

## 4. 实施与验收记录（2026-12-22）

| 阶段 | 产出 | 验证结果 |
|---|---|---|
| 规划与设计 | 本文档 | 明确目标/非目标、API、时间语义、并发协议与测试矩阵 |
| 编码 | `Source/Euonia.Core/Threading/Coordination/TimeQueue.cs` | 仅使用 BCL（`TimeProvider`、`ITimer`、`PriorityQueue` 等）；无新增 NuGet 引用 |
| 测试 | `Tests/Euonia.Core.Tests/Threading/TimeQueueTests.cs`、`ManualTimeProvider.cs` | 27 个 `TimeQueueTests` 全部通过，覆盖 3.2 全部测试分组 |
| 文档 | Core README（中/英）、`API.md`、`API-FULL.md`、`TUTORIAL.md`、`CHANGELOG.md` | 公共 API 与示例已同步 |

最终验证：

- `dotnet build Source/Euonia.Core/Euonia.Core.csproj -c Release --no-restore`：`net10.0`、`net11.0` 均构建成功，0 warning / 0 error。
- `dotnet test Tests/Euonia.Core.Tests/Euonia.Core.Tests.csproj -c Debug --no-build`：连续 5 轮均为 **218 total / 218 succeeded / 0 failed / 0 skipped**（其中 `TimeQueueTests` 27 个）。
- 取消最早条目并重新定时的竞态场景另用独立压力程序连续验证 10,000 次，无超时或错序。
- `git diff --check` 通过；未修改任何项目依赖或包引用。
