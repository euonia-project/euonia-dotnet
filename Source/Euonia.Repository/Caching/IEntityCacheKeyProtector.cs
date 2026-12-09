namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 定义实体缓存键的保护器。
/// </summary>
public interface IEntityCacheKeyProtector
{
	/// <summary>
	/// 保护（例如加密或哈希）原始缓存键。
	/// </summary>
	/// <param name="rawKey">原始缓存键。</param>
	/// <returns>保护后的缓存键。</returns>
	string Protect(string rawKey);
}
