namespace Nerosoft.Euonia.Modularity;

/// <summary>
/// 定义拦截器执行顺序；数字越小越靠外层。
/// </summary>
/// <remarks>
/// 位于 <c>Euonia.Modularity</c> 是因为宿主级拦截器（如 <c>Euonia.Uow</c> 的工作单元拦截器）与
/// 应用级拦截器需要共享同一套顺序语义，而前者不依赖应用层。
/// </remarks>
public interface IOrderedInterceptor
{
    /// <summary>
    /// 获取执行顺序。
    /// </summary>
    int Order { get; }
}

/// <summary>
/// 框架内置拦截器的默认顺序。
/// </summary>
/// <remarks>
/// 约定（外层 → 内层）：审计 / 日志 / 授权 / 校验 / 追踪 / 计时 → 幂等 → 缓存 → 缓存失效 →
/// 重试 → 熔断 → 分布式锁 → 工作单元。<para>关键约束：
/// <list type="bullet">
/// <item><description>重试必须在工作单元外层，每次尝试使用全新的工作单元，失败尝试不会被提交；</description></item>
/// <item><description>缓存 / 幂等标记必须在工作单元外层，只在提交成功后才写入；</description></item>
/// <item><description>锁必须在工作单元外层，临界区覆盖事务提交。</description></item>
/// </list>
/// </para>
/// </remarks>
public static class InterceptorOrders
{
    /// <summary>审计。</summary>
    public const int Auditing = -1000;

    /// <summary>日志。</summary>
    public const int Logging = -950;

    /// <summary>授权。</summary>
    public const int Authorization = -900;

    /// <summary>校验。</summary>
    public const int Validation = -850;

    /// <summary>追踪。</summary>
    public const int Tracing = -800;

    /// <summary>计时。</summary>
    public const int Timing = -750;

    /// <summary>幂等。</summary>
    public const int Idempotent = -700;

    /// <summary>缓存读取/写入。</summary>
    public const int Cache = -650;

    /// <summary>缓存失效。</summary>
    public const int CacheEviction = -640;

    /// <summary>重试。</summary>
    public const int Retry = -600;

    /// <summary>熔断。</summary>
    public const int CircuitBreaker = -550;

    /// <summary>分布式锁。</summary>
    public const int Lock = -500;

    /// <summary>工作单元（最内层：提交先于锁释放、缓存写入与幂等标记）。</summary>
    public const int UnitOfWork = 1000;
}
