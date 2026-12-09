using System.Text.Json;
using System.Text.Json.Serialization;
using Nerosoft.Euonia.Repository;
using BsonObjectId = MongoDB.Bson.ObjectId;

namespace Nerosoft.Euonia.Repository.Mongo;

/// <summary>
/// MongoDB 实体缓存序列化器：在默认 System.Text.Json 行为上补充 <see cref="BsonObjectId"/> 支持。
/// </summary>
/// <remarks>
/// 默认序列化器会把 <see cref="BsonObjectId"/> 当作普通对象序列化为 <c>{}</c>，反序列化得到全零 ObjectId，
/// 导致重复读取返回损坏实体。这里把 ObjectId 写成 24 位十六进制字符串并在读取时还原。
/// </remarks>
internal sealed class MongoEntityCacheSerializer : IEntityCacheSerializer
{
	private static readonly JsonSerializerOptions _options = new(JsonSerializerDefaults.Web)
	{
		WriteIndented = false,
		Converters = { new ObjectIdJsonConverter() }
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

/// <summary>
/// <see cref="BsonObjectId"/> 的 JSON 转换器。
/// </summary>
internal sealed class ObjectIdJsonConverter : JsonConverter<BsonObjectId>
{
	/// <inheritdoc />
	public override BsonObjectId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		if (reader.TokenType == JsonTokenType.String)
		{
			return BsonObjectId.Parse(reader.GetString()!);
		}

		if (reader.TokenType == JsonTokenType.StartObject)
		{
			// 兼容旧数据：历史默认序列化器把 ObjectId 写成 {}，无法还原，只能回退为空值。
			using var document = JsonDocument.ParseValue(ref reader);
			return BsonObjectId.Empty;
		}

		throw new JsonException("ObjectId must be a 24-character hex string.");
	}

	/// <inheritdoc />
	public override void Write(Utf8JsonWriter writer, BsonObjectId value, JsonSerializerOptions options)
	{
		writer.WriteStringValue(value.ToString());
	}
}
