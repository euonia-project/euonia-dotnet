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
		Invalidate();
		base.TransactionCommitted(transaction, eventData);
	}

	/// <inheritdoc />
	public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
	{
		Invalidate();
		return base.TransactionCommittedAsync(transaction, eventData, cancellationToken);
	}

	private void Invalidate()
	{
		try
		{
			if (!_cacheManager.IsEnabled)
			{
				return;
			}

			_cacheManager.InvalidateQueriesByEntityTypesAsync(Array.Empty<Type>()).GetAwaiter().GetResult();
		}
		catch
		{
			// 缓存失效失败不应影响事务结果。
		}
	}
}
