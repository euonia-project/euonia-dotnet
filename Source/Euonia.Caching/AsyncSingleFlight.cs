using System.Collections.Concurrent;

namespace Nerosoft.Euonia.Caching;

/// <summary>
/// 异步单飞（single-flight）：同一个键上的并发调用共享一次异步工厂执行，
/// 其余调用者等待并复用结果，避免冷键/过期瞬间的缓存击穿。
/// </summary>
/// <typeparam name="TKey">用于区分飞行的键类型。</typeparam>
/// <typeparam name="TValue">工厂结果类型。</typeparam>
public sealed class AsyncSingleFlight<TKey, TValue>
    where TKey : notnull
{
    private readonly ConcurrentDictionary<TKey, Lazy<Task<TValue>>> _flights = new();

    /// <summary>
    /// 在指定键上执行工厂：同一时刻只有一个工厂在运行，其余调用者等待同一任务。
    /// </summary>
    /// <param name="key">区分不同飞行的键。</param>
    /// <param name="factory">要执行的异步工厂。</param>
    /// <returns>工厂（或并发中先启动的同键工厂）的结果。</returns>
    public async Task<TValue> RunAsync(TKey key, Func<Task<TValue>> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        var lazy = _flights.GetOrAdd(
            key,
            _ => new Lazy<Task<TValue>>(factory, LazyThreadSafetyMode.ExecutionAndPublication));

        try
        {
            return await lazy.Value.ConfigureAwait(false);
        }
        finally
        {
            // 只移除自己参与的那次飞行，避免误删后来者的新飞行。
            _flights.TryRemove(new KeyValuePair<TKey, Lazy<Task<TValue>>>(key, lazy));
        }
    }
}
