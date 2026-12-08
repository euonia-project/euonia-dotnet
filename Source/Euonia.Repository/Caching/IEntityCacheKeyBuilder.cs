namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 定义实体缓存键构建器。
/// </summary>
public interface IEntityCacheKeyBuilder
{
	/// <summary>
	/// 构建缓存键（未保护的原始键）。
	/// </summary>
	/// <param name="context">键构建上下文。</param>
	/// <returns>原始缓存键。</returns>
	string Build(EntityCacheKeyContext context);
}
