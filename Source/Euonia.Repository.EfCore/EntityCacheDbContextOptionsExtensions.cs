using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Repository;

namespace Nerosoft.Euonia.Repository.EfCore;

/// <summary>
/// EF Core 实体/查询缓存配置扩展。
/// </summary>
/// <remarks>
/// 用于任意 <see cref="DbContext"/>：无需继承 <see cref="DataContextBase{TContext}"/>，
/// 也无需修改既有查询代码，只需在注册上下文时启用缓存。
/// </remarks>
public static class EntityCacheDbContextOptionsExtensions
{
	/// <summary>
	/// 为数据上下文启用实体/查询缓存拦截器。
	/// </summary>
	/// <param name="builder">数据上下文选项构建器。</param>
	/// <param name="cacheManager">实体缓存管理器。</param>
	/// <returns>传入的 <paramref name="builder"/>，以便链式调用。</returns>
	public static DbContextOptionsBuilder UseEntityCache(this DbContextOptionsBuilder builder, IEntityCacheManager cacheManager)
	{
		ArgumentNullException.ThrowIfNull(builder);
		ArgumentNullException.ThrowIfNull(cacheManager);

		if (!cacheManager.IsEnabled || HasEntityCacheInterceptors(builder))
		{
			return builder;
		}

		return builder.AddInterceptors(
			new EntityCacheCommandInterceptor(cacheManager),
			new EntityCacheSaveChangesInterceptor(cacheManager),
			new EntityCacheTransactionInterceptor(cacheManager));
	}

	/// <summary>
	/// 为数据上下文启用实体/查询缓存拦截器。
	/// </summary>
	/// <typeparam name="TContext">数据上下文类型。</typeparam>
	/// <param name="builder">数据上下文选项构建器。</param>
	/// <param name="cacheManager">实体缓存管理器。</param>
	/// <returns>传入的 <paramref name="builder"/>，以便链式调用。</returns>
	public static DbContextOptionsBuilder<TContext> UseEntityCache<TContext>(this DbContextOptionsBuilder<TContext> builder, IEntityCacheManager cacheManager)
		where TContext : DbContext
	{
		ArgumentNullException.ThrowIfNull(builder);
		ArgumentNullException.ThrowIfNull(cacheManager);

		if (cacheManager.IsEnabled && !HasEntityCacheInterceptors(builder))
		{
			builder.AddInterceptors(
				new EntityCacheCommandInterceptor(cacheManager),
				new EntityCacheSaveChangesInterceptor(cacheManager),
				new EntityCacheTransactionInterceptor(cacheManager));
		}

		return builder;
	}

	/// <summary>
	/// 为数据上下文启用实体/查询缓存拦截器，缓存管理器从服务提供程序解析。
	/// </summary>
	/// <param name="builder">数据上下文选项构建器。</param>
	/// <param name="serviceProvider">应用服务提供程序。</param>
	/// <returns>传入的 <paramref name="builder"/>，以便链式调用。</returns>
	public static DbContextOptionsBuilder UseEntityCache(this DbContextOptionsBuilder builder, IServiceProvider serviceProvider)
	{
		ArgumentNullException.ThrowIfNull(builder);
		ArgumentNullException.ThrowIfNull(serviceProvider);

		var cacheManager = serviceProvider.GetService<IEntityCacheManager>();
		return cacheManager == null ? builder : builder.UseEntityCache(cacheManager);
	}

	/// <summary>
	/// 为数据上下文启用实体/查询缓存拦截器，缓存管理器从服务提供程序解析。
	/// </summary>
	/// <typeparam name="TContext">数据上下文类型。</typeparam>
	/// <param name="builder">数据上下文选项构建器。</param>
	/// <param name="serviceProvider">应用服务提供程序。</param>
	/// <returns>传入的 <paramref name="builder"/>，以便链式调用。</returns>
	public static DbContextOptionsBuilder<TContext> UseEntityCache<TContext>(this DbContextOptionsBuilder<TContext> builder, IServiceProvider serviceProvider)
		where TContext : DbContext
	{
		ArgumentNullException.ThrowIfNull(builder);
		ArgumentNullException.ThrowIfNull(serviceProvider);

		var cacheManager = serviceProvider.GetService<IEntityCacheManager>();
		return cacheManager == null ? builder : builder.UseEntityCache(cacheManager);
	}

	private static bool HasEntityCacheInterceptors(DbContextOptionsBuilder builder)
	{
		foreach (var extension in builder.Options.Extensions.OfType<CoreOptionsExtension>())
		{
			if (extension.Interceptors?.Any(interceptor => interceptor is EntityCacheCommandInterceptor or EntityCacheSaveChangesInterceptor or EntityCacheTransactionInterceptor) == true)
			{
				return true;
			}
		}

		return false;
	}
}
