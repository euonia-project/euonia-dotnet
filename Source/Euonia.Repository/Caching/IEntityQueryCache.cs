namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 定义查询结果缓存的上下文能力。
/// </summary>
/// <remarks>
/// 由数据上下文（EF Core / Mongo）实现，用于把查询结果缓存约束在 Context 层，
/// 而不是散落到仓储实现中。
/// </remarks>
public interface IEntityQueryCache
{
	/// <summary>
	/// 获取一个值，指示实体/查询缓存是否可用。
	/// </summary>
	bool IsEnabled { get; }

	/// <summary>
	/// 获取或回填查询结果缓存（读穿透）。
	/// </summary>
	/// <typeparam name="TResult">查询结果类型。</typeparam>
	/// <param name="cacheKey">缓存键（需保证语义唯一）。</param>
	/// <param name="dependencyEntityTypes">依赖的实体类型（写入后用于失效）。</param>
	/// <param name="queryFactory">缓存未命中时执行的查询委托。</param>
	/// <param name="expiration">可选过期时间。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>查询结果。</returns>
	Task<TResult> CacheQueryAsync<TResult>(string cacheKey, IReadOnlyCollection<Type> dependencyEntityTypes, Func<CancellationToken, Task<TResult>> queryFactory, TimeSpan? expiration = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// 移除查询结果缓存。
	/// </summary>
	/// <param name="cacheKey">缓存键。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步操作的任务。</returns>
	Task RemoveCachedQueryAsync(string cacheKey, CancellationToken cancellationToken = default);
}
