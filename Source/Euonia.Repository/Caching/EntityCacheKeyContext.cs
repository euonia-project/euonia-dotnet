namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 表示实体缓存键构建上下文。
/// </summary>
public sealed class EntityCacheKeyContext
{
	/// <summary>
	/// 初始化 <see cref="EntityCacheKeyContext"/> 类的新实例。
	/// </summary>
	/// <param name="entityType">实体类型。</param>
	/// <param name="keyType">主键类型。</param>
	/// <param name="key">主键值。</param>
	public EntityCacheKeyContext(Type entityType, Type keyType, object key)
	{
		EntityType = entityType;
		KeyType = keyType;
		Key = key;
	}

	/// <summary>
	/// 获取实体类型。
	/// </summary>
	public Type EntityType { get; }

	/// <summary>
	/// 获取主键类型。
	/// </summary>
	public Type KeyType { get; }

	/// <summary>
	/// 获取主键值。
	/// </summary>
	public object Key { get; }

	/// <summary>
	/// 获取或设置缓存分组。
	/// </summary>
	public string? Group { get; set; }

	/// <summary>
	/// 获取或设置键前缀。
	/// </summary>
	public string? Prefix { get; set; }

	/// <summary>
	/// 获取或设置键分隔符。
	/// </summary>
	public string Separator { get; set; } = ":";

	/// <summary>
	/// 获取扩展属性。
	/// </summary>
	public IDictionary<string, object> Properties { get; } = new Dictionary<string, object>(StringComparer.Ordinal);
}
