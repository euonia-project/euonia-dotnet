using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Nerosoft.Euonia.Repository.EfCore;

/// <summary>
/// 在 EF Core 事务提交后使查询缓存失效，避免事务中保存的数据被提前失效后又被重新缓存。
/// </summary>
/// <remarks>
/// 事务中的查询本身不会进入缓存；但保存操作发生在提交前，
/// 若此时其他会话读取到旧的已提交数据并写入缓存，提交后需要再次失效。
/// </remarks>
public sealed class EntityCacheTransactionInterceptor : DbTransactionInterceptor
{
	private readonly IEntityCacheManager _cacheManager;

	/// <summary>
	/// 初始化 <see cref="EntityCacheTransactionInterceptor"/> 的新实例。
	/// </summary>
	/// <param name="cacheManager">实体缓存管理器。</param>
	public EntityCacheTransactionInterceptor(IEntityCacheManager cacheManager)
	{
		ArgumentNullException.ThrowIfNull(cacheManager);
		_cacheManager = cacheManager;
	}

	/// <inheritdoc />
	public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
	{
		try
		{
			var entityTypes = EntityCacheTransactionTracker.TryRemove(transaction);
			if (_cacheManager.IsEnabled && entityTypes != null)
			{
				_cacheManager.InvalidateQueriesByEntityTypes(Array.Empty<Type>());
				// 提交前已被移除的实体缓存可能被并发读取者用旧数据重新填回：提交后按类型再次失效。
				foreach (var entityType in entityTypes.Distinct())
				{
					_cacheManager.InvalidateEntitiesByTypeAsync(entityType).GetAwaiter().GetResult();
				}
			}
		}
		catch
		{
			// 缓存失效失败不应影响事务结果。
		}

		base.TransactionCommitted(transaction, eventData);
	}

	/// <inheritdoc />
	public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
	{
		try
		{
			var entityTypes = EntityCacheTransactionTracker.TryRemove(transaction);
			if (_cacheManager.IsEnabled && entityTypes != null)
			{
				// 异步路径避免同步阻塞。
				await _cacheManager.InvalidateQueriesByEntityTypesAsync(Array.Empty<Type>(), cancellationToken).ConfigureAwait(false);
				foreach (var entityType in entityTypes.Distinct())
				{
					await _cacheManager.InvalidateEntitiesByTypeAsync(entityType, cancellationToken).ConfigureAwait(false);
				}
			}
		}
		catch
		{
			// 缓存失效失败不应影响事务结果。
		}

		await base.TransactionCommittedAsync(transaction, eventData, cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public override void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData)
	{
		EntityCacheTransactionTracker.TryRemove(transaction);
		base.TransactionRolledBack(transaction, eventData);
	}

	/// <inheritdoc />
	public override Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
	{
		EntityCacheTransactionTracker.TryRemove(transaction);
		return base.TransactionRolledBackAsync(transaction, eventData, cancellationToken);
	}
}
