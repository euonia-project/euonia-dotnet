using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;

namespace Nerosoft.Euonia.Repository.EfCore;

/// <summary>
/// 在 EF Core 保存更改成功后使受影响的实体/查询缓存失效。
/// </summary>
/// <remarks>
/// <para>
/// 该拦截器不依赖特定的 <see cref="DbContext"/> 基类，可用于任意 EF Core 上下文；
/// 由 <c>UseEntityCache()</c> / <c>AddEfCoreRepository</c> / <c>AddDataContextFactory</c> 自动注册。
/// </para>
/// <para>
/// 写入路径只做失效，不回填或更新缓存。事务提交前不会写入缓存。
/// </para>
/// </remarks>
public sealed class EntityCacheSaveChangesInterceptor : SaveChangesInterceptor
{
	private readonly IEntityCacheManager _cacheManager;
	private readonly ConditionalWeakTable<DbContext, AffectedEntries> _affectedEntries = new();

	/// <summary>
	/// 初始化 <see cref="EntityCacheSaveChangesInterceptor"/> 类的新实例。
	/// </summary>
	/// <param name="cacheManager">实体缓存管理器。</param>
	public EntityCacheSaveChangesInterceptor(IEntityCacheManager cacheManager)
	{
		ArgumentNullException.ThrowIfNull(cacheManager);
		_cacheManager = cacheManager;
	}

	/// <inheritdoc />
	public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
	{
		Capture(eventData.Context);
		return base.SavingChanges(eventData, result);
	}

	/// <inheritdoc />
	public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
	{
		Capture(eventData.Context);
		return base.SavingChangesAsync(eventData, result, cancellationToken);
	}

	/// <inheritdoc />
	public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
	{
		Invalidate(eventData.Context, result);
		return base.SavedChanges(eventData, result);
	}

	/// <inheritdoc />
	public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
	{
		await InvalidateAsync(eventData.Context, result, cancellationToken).ConfigureAwait(false);
		return await base.SavedChangesAsync(eventData, result, cancellationToken).ConfigureAwait(false);
	}

	private void Capture(DbContext? context)
	{
		if (context == null || !_cacheManager.IsEnabled)
		{
			return;
		}

		try
		{
			EntityCacheTransactionTracker.Mark(context.Database.CurrentTransaction?.GetDbTransaction());
			CaptureCore(context);
		}
		catch
		{
			// 缓存失效信息采集失败不应影响保存。
		}
	}

	private void CaptureCore(DbContext context)
	{
		var state = _affectedEntries.GetOrCreateValue(context);
		state.Entities.Clear();
		state.Types.Clear();

		foreach (var entry in context.ChangeTracker.Entries())
		{
			if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
			{
				continue;
			}

			var entity = entry.Entity;
			if (entity == null)
			{
				continue;
			}

			// 使用模型声明的类型，避免代理类型导致策略判定/缓存键不一致。
			var entityType = entry.Metadata.ClrType;
			state.Types.Add(entityType);
			if (_cacheManager.IsEnabledFor(entityType))
			{
				// 保存成功后再解析主键，以覆盖数据库生成值。
				state.Entities.Add(new TrackedEntity(entity, entityType));
			}
		}
	}

	private void Invalidate(DbContext? context, int result)
	{
		if (context == null)
		{
			return;
		}

		try
		{
			if (!_affectedEntries.TryGetValue(context, out var state))
			{
				return;
			}

			_affectedEntries.Remove(context);
			EntityCacheTransactionTracker.Mark(context.Database.CurrentTransaction?.GetDbTransaction(), state.Types.Concat(state.Entities.Select(entry => entry.EntityType)));

			if (!_cacheManager.IsEnabled)
			{
				return;
			}

			if (state.Entities.Count == 0 && state.Types.Count == 0)
			{
				if (result > 0)
				{
					_cacheManager.InvalidateQueriesByEntityTypes(Array.Empty<Type>());
				}

				return;
			}

			foreach (var tracked in state.Entities)
			{
				_cacheManager.RemoveByEntity(tracked.Entity, tracked.EntityType);
			}

			if (state.Types.Count > 0 || result > 0)
			{
				_cacheManager.InvalidateQueriesByEntityTypes(state.Types);
			}
		}
		catch
		{
			// 缓存失效失败不应影响已成功的持久化结果。
		}
	}

	private async Task InvalidateAsync(DbContext? context, int result, CancellationToken cancellationToken)
	{
		if (context == null)
		{
			return;
		}

		try
		{
			if (!_affectedEntries.TryGetValue(context, out var state))
			{
				return;
			}

			_affectedEntries.Remove(context);
			EntityCacheTransactionTracker.Mark(context.Database.CurrentTransaction?.GetDbTransaction(), state.Types.Concat(state.Entities.Select(entry => entry.EntityType)));

			if (!_cacheManager.IsEnabled)
			{
				return;
			}

			// 即使没有采集到变更（例如其他拦截器在保存阶段修改了状态），
			// 只要保存实际写入了数据，也必须使查询缓存失效。
			if (state.Entities.Count == 0 && state.Types.Count == 0)
			{
				if (result > 0)
				{
					await InvalidateQueriesAsync(Array.Empty<Type>(), cancellationToken).ConfigureAwait(false);
				}

				return;
			}

			foreach (var tracked in state.Entities)
			{
				await _cacheManager.RemoveByEntityAsync(tracked.Entity, tracked.EntityType, cancellationToken).ConfigureAwait(false);
			}

			if (state.Types.Count > 0 || result > 0)
			{
				await _cacheManager.InvalidateQueriesByEntityTypesAsync(state.Types, cancellationToken).ConfigureAwait(false);
			}
		}
		catch
		{
			// 缓存失效失败不应影响已成功的持久化结果；上下文若已释放也不会中断保存流程。
		}
	}

	private async Task InvalidateQueriesAsync(IEnumerable<Type> types, CancellationToken cancellationToken)
	{
		try
		{
			await _cacheManager.InvalidateQueriesByEntityTypesAsync(types, cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 缓存失效失败不应影响已成功的持久化结果。
		}
	}

	private sealed record TrackedEntity(object Entity, Type EntityType);

	private sealed class AffectedEntries
	{
		public List<TrackedEntity> Entities { get; } = new();

		public HashSet<Type> Types { get; } = new();
	}
}
