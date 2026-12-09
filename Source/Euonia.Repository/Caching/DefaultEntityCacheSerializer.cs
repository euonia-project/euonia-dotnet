using System.Text.Json;

namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 默认的实体缓存序列化器（基于 System.Text.Json）。
/// </summary>
internal sealed class DefaultEntityCacheSerializer : IEntityCacheSerializer
{
	private static readonly JsonSerializerOptions _options = new(JsonSerializerDefaults.Web)
	{
		WriteIndented = false
	};

	/// <inheritdoc />
	public byte[] Serialize<TEntity>(TEntity entity)
	{
		return JsonSerializer.SerializeToUtf8Bytes(entity, _options);
	}

	/// <inheritdoc />
	public TEntity? Deserialize<TEntity>(byte[] data)
	{
		if (data == null || data.Length == 0)
		{
			return default;
		}

		return JsonSerializer.Deserialize<TEntity>(data, _options);
	}
}
