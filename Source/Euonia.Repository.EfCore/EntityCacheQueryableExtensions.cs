using Microsoft.EntityFrameworkCore;

namespace Nerosoft.Euonia.Repository.EfCore;

/// <summary>
/// EF Core 实体/查询缓存的查询侧扩展。
/// </summary>
/// <remarks>
/// 缓存由框架在 <c>DbCommand</c> / <c>SaveChanges</c> 层自动处理，业务查询无需包裹任何缓存 API。
/// 该类型只提供“退出缓存”的显式控制。
/// </remarks>
public static class EntityCacheQueryableExtensions
{
	/// <summary>
	/// 标记该查询绕过实体/查询缓存（直接访问数据库）。
	/// </summary>
	/// <typeparam name="TEntity">实体类型。</typeparam>
	/// <param name="query">查询对象。</param>
	/// <returns>带上 <see cref="EntityCacheTags.NoCache"/> 标记的查询。</returns>
	public static IQueryable<TEntity> NoCache<TEntity>(this IQueryable<TEntity> query)
	{
		ArgumentNullException.ThrowIfNull(query);
		return query.TagWith(EntityCacheTags.NoCache);
	}
}

/// <summary>
/// 实体/查询缓存使用的 SQL 标记。
/// </summary>
public static class EntityCacheTags
{
	/// <summary>
	/// 用于绕过缓存的查询标记。
	/// </summary>
	public const string NoCache = "Euonia:NoCache";
}
