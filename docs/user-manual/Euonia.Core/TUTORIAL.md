# Euonia.Core 教程

> 本页是教程部分；API 参考见 [API.md](API.md)。

Euonia 的基础库：断言、ID 生成、异步协调原语、对象池、释放模式、反射/集合工具与常用扩展方法。本页是端到端教程；安装、完整类型清单与注意事项见 [项目 README](../../../Source/Euonia.Core/README.md)。

- **NuGet 包**：`Euonia.Core`
- **目标框架**：`net10.0`、`net11.0`
- **根命名空间**：`Nerosoft.Euonia.*`；`Check`、`ObjectId`、`Extensions` 在**全局命名空间**，`Optional<T>`、`ObjectPool<T>`、`Singleton<T>` 在 `System`
- **第三方依赖**：无（仅 BCL）
- **完整参考**：[Source/Euonia.Core/README.md](../../../Source/Euonia.Core/README.md)

## 教程

### 场景：库存预占工具（控制台，零依赖）

一个后台脚本要按 SKU 预占库存：校验入参、并发扣减、为每次预占生成有序订单号、打印明细。整个场景只用 `Euonia.Core`，不引入 DI、不接数据库。

### 前置条件

- .NET 10 SDK（`dotnet --version` ≥ 10）；任意控制台项目；无需外部服务。

### 1. 安装

```bash
dotnet new console -n StockTool
cd StockTool
dotnet add package Euonia.Core
```

### 2. 断言 + ID：入参与订单号

```csharp
using System.Collections.Concurrent;
using Nerosoft.Euonia.Threading;

var inventory = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
inventory["SKU-1001"] = 5;

var gate = new AsyncLock();

async Task<ObjectId> ReserveAsync(string sku, int quantity)
{
    // 参数校验：null/空 → ArgumentException（字符串版）
    Check.EnsureNotNullOrEmpty(sku, nameof(sku));
    Check.Ensure(sku.Length <= 32, "sku 长度不能超过 32");

    // 业务前置条件：失败抛 InvalidOperationException
    Check.Ensure(quantity > 0, "quantity 必须大于 0");

    using (await gate.LockAsync())
    {
        var available = inventory.GetValueOrDefault(sku);
        Check.Ensure(available >= quantity, $"库存不足：{sku} 剩余 {available}");

        inventory[sku] = available - quantity;

        // ULID：26 位、按时间有序，适合多实例部署
        return ObjectId.Ulid();
    }
}
```

要点：`AsyncLock` 不可重入，锁内只做内存操作；`ObjectId.Ulid()` 不依赖机器位，多实例也不会重复。

### 3. 对象池 + 扩展方法：组装明细

```csharp
sealed class DetailBufferPolicy : IObjectPoolPolicy<List<string>>
{
    public List<string> CreateNew() => new(capacity: 8);

    public bool Return(List<string> value)
    {
        value.Clear();   // 归还前重置，避免下一位租用者读到脏数据
        return true;
    }
}

var pool = new ObjectPool<List<string>>(new DetailBufferPolicy(), maxItems: 4);
var buffer = pool.Lease();

try
{
    var orderId = await ReserveAsync("SKU-1001", 2);

    buffer.Add($"order={orderId}");
    buffer.Add($"sku={"SKU-1001".ToKebabCase()}");   // "sku-1001"
    buffer.Add($"remaining={inventory.GetValueOrDefault("SKU-1001")}");

    Console.WriteLine(string.Join(", ", buffer));
}
finally
{
    pool.Return(buffer);
}
```

### 4. Optional：表达「可能没有」而不是 null

```csharp
// 命令行参数可能缺失：用 Optional 明确表达，不把 null 语义漏到下游
Optional<string> remark = Optional<string>.OfNullable(args.FirstOrDefault());

var label = remark
    .Select(value => value.Trim().ToUpperInvariant())
    .Or("(无备注)");

Console.WriteLine($"remark={label}");
Console.WriteLine($"stock={inventory.GetValueOrDefault("SKU-1001")}");
```

### 5. 运行与验证

```bash
dotnet run
# 期望输出（ULID 每次不同）：
# order=01J8Z...9K, sku=sku-1001, remaining=3
# remark=(无备注)
# stock=3

dotnet run -- 加急
# remark=加急
```

再跑一次不存在的 SKU，确认断言形态：

```bash
# 把 ReserveAsync 的 sku 改成 "SKU-9999" 后运行
# 未处理异常：System.InvalidOperationException: 库存不足：SKU-9999 剩余 0
```

### 常见失败点

- **多实例部署出现重复 ID**：`ObjectId.Snowflake()` 的 machineId/datacenterId 固定为 0，分布式场景请用 `ObjectId.Ulid()` 或 `ObjectId.Guid(GuidType)`。
- **异步锁卡死**：`AsyncLock` 不可重入，同一异步流里嵌套 `LockAsync()` 会等待自己；把加锁范围收敛到一个方法。
- **catch 不到预期的异常**：`Check.Ensure` 抛 `InvalidOperationException`；`EnsureNotNull<T>`（泛型）抛 `ArgumentNullException`，而字符串版 `EnsureNotNull` / `EnsureNotNullOrEmpty` 抛的是 `ArgumentException`。
- **对象池泄漏**：`Lease()` 后必须 `Return()`（用 `try/finally`），否则策略里的清理逻辑不会执行。
- **CS0104 二义性**：全局命名空间的 `Check` / `ObjectId` 与 `using` 引入的同名类型冲突，用 `global::Check` 限定。

## 密码学

`Euonia.Core` 在 `Nerosoft.Euonia.Security` 下提供 AES/DES/SHA/MD5/Base64/RSA、密码生成与安全随机数。

### 1. 加密与摘要

```csharp
using Nerosoft.Euonia.Security;

var salt = RandomUtility.GenerateRandomString(32);        // 32 字节 UTF-8
var cipher = Cryptography.AES.Encrypt(clientSecret, salt);
var digest = Cryptography.SHA.Encrypt(cipher!);           // 存储摘要

var actual = Cryptography.SHA.Encrypt(Cryptography.AES.Encrypt(input, salt)!);
if (!CryptographicOperations.FixedTimeEquals(
        Encoding.UTF8.GetBytes(actual),
        Encoding.UTF8.GetBytes(digest)))
{
    throw new UnauthorizedAccessException();
}
```

密钥长度必须是 16 / 24 / 32 字节；`RandomUtility.GenerateRandomString(32)` 正好生成 32 个十六进制字符（32 字节）。
所有加解密重载都要求显式密钥（内置默认密钥的无参重载已删除）。

上例的 `Encrypt` / `Decrypt` 使用 ECB + PKCS7，仅用于兼容遗留数据；**新数据请改用 AES-GCM**：

```csharp
var cipher = Cryptography.AES.EncryptGcm(clientSecret, salt);   // Base64(nonce + 认证标签 + 密文)
var plain = Cryptography.AES.DecryptGcm(cipher!, salt);          // 密文被篡改时抛 CryptographicException
```

RSA（`Cryptography.RSA`）默认使用 OAEP（SHA-256）填充；解密遗留的 PKCS#1 v1.5 密文时显式传入
`RSAEncryptionPadding.Pkcs1` 重载。`Cryptography.DES` 整体仅限兼容遗留数据。

### 2. 生成密码与验证码

```csharp
var password = PasswordGenerator.GeneratePassword(
    PasswordComplexity.ContainsLowercase
    | PasswordComplexity.ContainsUppercase
    | PasswordComplexity.ContainsDigit,
    minLength: 48,
    maxLength: 48);

var otp = RandomUtility.GenerateRandomDigit(6);
```

### 3. 验证

```bash
dotnet test Tests/Euonia.Core.Tests/Euonia.Core.Tests.csproj
```

### 4. 常见失败点

| 现象 | 原因 | 处理 |
|---|---|---|
| `ArgumentException: AES 密钥长度必须为 16、24 或 32 字节` | 密钥长度不对 | 使用 `RandomUtility.GenerateRandomString(32)` 或显式 16/24/32 字节 |
| `FormatException` | 待解密的字符串不是合法 Base64 | 检查密文来源，确认未被截断 |
| `CryptographicException` | 密文被篡改、密钥不匹配或填充非法 | 检查密钥与完整性校验 |
| RSA 构造抛 `CryptographicException` | 密钥不是 PEM / PKCS#1 / PKCS#8 / SPKI | 用 `RSA.ExportRSAPrivateKeyPem()` 等平台 API 重新导出 |

## 定时队列

`TimeQueue<T>` 适合“先入队，到期后才能被取走”的进程内任务：它不会自动执行回调，由消费者调用 `DequeueAsync` 等待条目，再自行处理业务逻辑。以下示例先等待 1 秒取到 `welcome`，取消安排在 30 秒后的 `order-42`，最后关闭入队并排空 2 秒后的 `audit`：

```csharp
using Nerosoft.Euonia.Threading;

using var queue = new TimeQueue<string>();
var reminder = queue.Enqueue("order-42", TimeSpan.FromSeconds(30));
queue.Enqueue("welcome", TimeSpan.FromSeconds(1));

var first = await queue.DequeueAsync();   // 等待约 1 秒
Console.WriteLine(first!.Value);           // welcome
Console.WriteLine(reminder.TryCancel());  // True

queue.Enqueue("audit", TimeSpan.FromSeconds(2));
queue.Complete();
while (await queue.DequeueAsync() is { } item)
{
    Console.WriteLine(item.Value);         // audit
}
```

- 测试或宿主有虚拟时钟时，把 `TimeProvider` 传入构造函数即可；等待长度按单调时间计算，默认使用 `TimeProvider.System`。
- `Complete` 只停止接收新条目，已入队条目仍会按到期时间交付；`Dispose` / `DisposeAsync` 才会中止等待、取消待处理句柄并清空队列。
- 条目句柄的 `TryCancel()` 在成功取消时返回 `true`；取消、已出队或队列已释放时返回 `false`。

## 相关文档

- [API 参考](API.md)
- [项目 README](../../../Source/Euonia.Core/README.md) —— 完整类型清单、注意事项、版本与兼容
- [Euonia.Osba 用户手册](../Euonia.Osba/TUTORIAL.md) —— 基于本包权限契约的业务对象运行时
- [Euonia.Security 用户手册](../Euonia.Security/TUTORIAL.md) —— 使用本包 `UserPrincipal` / `IPermissionChecker`
- [Euonia.Mapping 用户手册](../Euonia.Mapping/TUTORIAL.md) —— 对象映射抽象
- [仓库根 README](../../../README.md)
