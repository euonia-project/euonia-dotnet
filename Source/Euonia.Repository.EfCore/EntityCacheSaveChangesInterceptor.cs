using Microsoft.EntityFrameworkCore;
using Nerosoft.Euonia.Repository;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Nerosoft.Euonia.Repository.EfCore;

/// <summary>
/// 在 EF Core 保存更改后使受影响实体的缓存失效的拦截器。
/// </summary>
/// <remarks>
/// 用于覆盖直接通过 <see cref="DbContext"/> 操作实体而绕过仓储的场景。
/// 该拦截器不会默认注册，需由应用显式添加到 DbContext 拦截器中。
/// </remarks>
public sealed class EntityCacheSaveChangesInterceptor : SaveChangesInterceptor
{
	private readonly IEntityCacheManager _cacheManager;

	/// <summary>
	/// 初始化 <see cref="EntityCacheSaveChangesInterceptor"/> 类的新实例。
	/// </summary>
	/// <param name="cacheManager">实体缓存管理器。</param>
	public EntityCacheSaveChangesInterceptor(IEntityCacheManager cacheManager)
	{
		_cacheManager = cacheManager;
	}

	/// <inheritdoc />
		public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
	{
		if (eventData.Context != null)
		{
			await InvalidateAsync(eventData.Context, cancellationToken).ConfigureAwait(false);
		}
		return await base.SavedChangesAsync(eventData, result, cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
	{
		if (eventData.Context != null)
		{
			InvalidateAsync(eventData.Context, CancellationToken.None).GetAwaiter().GetResult();
		}
		return base.SavedChanges(eventData, result);
	}

	private async Task InvalidateAsync(DbContext context, CancellationToken cancellationToken)
	{
		if (_cacheManager == null)
		{
			return;
		}

		foreach (var entry in context.ChangeTracker.Entries())
		{
			var entity = entry.Entity;
			if (entity == null)
			{
				continue;
			}

			if (!_cacheManager.IsEnabledFor(entity.GetType()))
			{
				continue;
			}

			await _cacheManager.RemoveByEntityAsync(entity, cancellationToken).ConfigureAwait(false);
		}
	}
}
