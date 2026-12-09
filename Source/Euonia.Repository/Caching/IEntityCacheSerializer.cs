namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 定义实体缓存值的序列化器。
/// </summary>
public interface IEntityCacheSerializer
{
	/// <summary>
	/// 序列化实体。
	/// </summary>
	/// <typeparam name="TEntity">实体类型。</typeparam>
	/// <param name="entity">实体实例。</param>
	/// <returns>序列化后的字节数据。</returns>
	byte[] Serialize<TEntity>(TEntity entity);

	/// <summary>
	/// 反序列化实体。
	/// </summary>
	/// <typeparam name="TEntity">实体类型。</typeparam>
	/// <param name="data">字节数据。</param>
	/// <returns>实体实例；数据为空时返回 <c>null</c>。</returns>
	TEntity? Deserialize<TEntity>(byte[] data);
}
