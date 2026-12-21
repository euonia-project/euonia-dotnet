using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Tenancy;
using Quartz;
using Quartz.Extensibility;

namespace Nerosoft.Euonia.Quartz;

/// <summary>
/// 基于依赖注入的 Quartz 作业工厂；按作业数据中的租户标识安装租户作用域。
/// </summary>
public class DefaultJobFactory : IJobFactory
{
    private readonly IServiceScopeFactory _scopeFactory;

    /// <summary>
    /// 初始化 <see cref="DefaultJobFactory"/> 的新实例。
    /// </summary>
    /// <param name="provider">根服务提供程序，用于取得创建每作业作用域的工厂。</param>
    public DefaultJobFactory(IServiceProvider provider)
    {
        _scopeFactory = Check.EnsureNotNull(provider, nameof(provider)).GetRequiredService<IServiceScopeFactory>();
    }

    /// <inheritdoc />
    public async ValueTask<JobScope> CreateJob(TriggerFiredBundle bundle, IScheduler scheduler, CancellationToken cancellationToken)
    {
        var type = bundle.JobDetail.JobType.Type;
        if (type == null)
        {
            throw new NullReferenceException();
        }

        // 每次触发都使用独立作用域：作业依赖的 scoped 服务（DbContext/UoW/仓储等）
        // 既不能从根容器解析（启用作用域校验时会抛异常），也不能被并发触发共享。
        var scope = _scopeFactory.CreateAsyncScope();

        try
        {
            var provider = scope.ServiceProvider;

            var job = (IJob)ActivatorUtilities.GetServiceOrCreateInstance(provider, type);

            // 容器注册的作业由作用域负责释放；ActivatorUtilities 创建的作业不由容器跟踪，
            // 必须由本工厂在 ReturnJob 时释放，否则两者会重复释放或泄漏。
            var ownedByFactory = provider.GetService<IServiceProviderIsService>()?.IsService(type) != true;
            var innerJob = job;

            // 作业数据里的租户标识来自调度方；租户在工厂阶段解析，但作用域必须在作业执行体内安装：
            // Quartz 在独立的异步流中调用 Execute，工厂方法里设置的 AsyncLocal 不会流向执行阶段。
            var tenant = await TenantJobScope.ResolveAsync(bundle.JobDetail, provider, cancellationToken).ConfigureAwait(false);
            if (tenant != null)
            {
                var tenantScopeFactory = provider.GetRequiredService<ITenantScopeFactory>();
                job = new TenantScopedJob(job, tenant, tenantScopeFactory);
            }

            return new JobScope(job, new JobScopeState(scope, innerJob, ownedByFactory));
        }
        catch
        {
            await scope.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    public ValueTask ReturnJob(JobScope scope, CancellationToken cancellationToken)
    {
        if (scope.State is JobScopeState state)
        {
            return state.DisposeAsync();
        }

        if (scope.State is IAsyncDisposable asyncDisposable)
        {
            return DisposeStateAsync(scope, asyncDisposable);
        }

        (scope.State as IDisposable)?.Dispose();

        // ReSharper disable once SuspiciousTypeConversion.Global
        if (scope.Job is IDisposable disposable)
        {
            disposable.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    private static async ValueTask DisposeStateAsync(JobScope scope, IAsyncDisposable disposable)
    {
        await disposable.DisposeAsync().ConfigureAwait(false);

        // ReSharper disable once SuspiciousTypeConversion.Global
        if (scope.Job is IDisposable job)
        {
            job.Dispose();
        }
    }

    /// <summary>
    /// 每作业状态：持有本次触发的作用域，并记录作业实例是否由本工厂创建。
    /// </summary>
    private sealed class JobScopeState(AsyncServiceScope scope, IJob job, bool ownsJob) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            // 先释放作业再释放作用域：工厂创建的作业，其构造函数依赖来自该作用域，
            // 反过来会在作业清理时访问已释放的服务。
            if (ownsJob)
            {
                if (job is IAsyncDisposable asyncDisposable)
                {
                    await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                }
                else
                {
                    (job as IDisposable)?.Dispose();
                }
            }

            await scope.DisposeAsync().ConfigureAwait(false);
        }
    }
}

/// <summary>
/// 作业租户解析：把作业数据中的租户标识转换为租户信息。
/// </summary>
internal static class TenantJobScope
{
    /// <summary>
    /// 租户标识的作业数据键。
    /// </summary>
    public const string TenantIdKey = "tenantId";

    /// <summary>
    /// 解析作业数据中的租户；没有租户标识时返回 <c>null</c>。
    /// </summary>
    /// <param name="jobDetail">作业详情。</param>
    /// <param name="provider">服务提供程序。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>租户信息。</returns>
    /// <exception cref="TenantNotFoundException">租户标识存在但查不到租户。</exception>
    public static async ValueTask<ITenantInfo?> ResolveAsync(IJobDetail jobDetail, IServiceProvider provider, CancellationToken cancellationToken)
    {
        if (!jobDetail.JobDataMap.TryGetString(TenantIdKey, out var tenantId) || string.IsNullOrWhiteSpace(tenantId))
        {
            return null;
        }

        var store = provider.GetService<ITenantStore>();
        var tenant = store == null
                         ? null
                         : await store.FindByIdAsync(tenantId, cancellationToken).ConfigureAwait(false);

        if (tenant == null)
        {
            throw new TenantNotFoundException(tenantId);
        }

        return tenant;
    }
}

/// <summary>
/// 在作业执行体内安装租户作用域；工厂阶段设置的 AsyncLocal 不会流向 Quartz 的执行异步流。
/// </summary>
internal sealed class TenantScopedJob : IJob
{
    private readonly IJob _inner;
    private readonly ITenantInfo _tenant;
    private readonly ITenantScopeFactory _scopeFactory;

    public TenantScopedJob(IJob inner, ITenantInfo tenant, ITenantScopeFactory scopeFactory)
    {
        _inner = inner;
        _tenant = tenant;
        _scopeFactory = scopeFactory;
    }

    /// <inheritdoc />
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.Begin(_tenant);
        await _inner.Execute(context, cancellationToken).ConfigureAwait(false);
    }
}
