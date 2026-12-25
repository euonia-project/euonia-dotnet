using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Nerosoft.Euonia.Bus.SystemTextJson;

namespace Nerosoft.Euonia.Bus;

/// <summary>
/// 基于 System.Text.Json 的消息序列化器实现。
/// 提供消息对象与 JSON 之间的同步和异步序列化/反序列化功能。
/// </summary>
public class SystemTextJsonSerializer : IMessageSerializer
{
	private readonly JsonSerializerOptions _options;

	/// <summary>
	/// 初始化 <see cref="SystemTextJsonSerializer"/> 的新实例。
	/// </summary>
	/// <param name="options">包装在 <see cref="IOptions{T}"/> 中的 <see cref="MessageSerializerOptions"/> 配置。</param>
	public SystemTextJsonSerializer(IOptions<MessageSerializerOptions> options)
	{
		_options = new JsonSerializerOptions
		{
			DefaultIgnoreCondition = options.Value.IgnoreNullValues ? JsonIgnoreCondition.WhenWritingNull : JsonIgnoreCondition.Never,
			PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
			PropertyNameCaseInsensitive = true,
			Converters =
			{
				new ClaimsPrincipalJsonConverter(),
				new ClaimsIdentityJsonConverter(),
				new ClaimJsonConverter()
			},
		};
		_options.ReferenceHandler = options.Value.ReferenceLoop switch
		{
			MessageSerializerOptions.ReferenceLoopStrategy.Ignore => ReferenceHandler.IgnoreCycles,
			MessageSerializerOptions.ReferenceLoopStrategy.Preserve => ReferenceHandler.Preserve,
			MessageSerializerOptions.ReferenceLoopStrategy.Serialize => null,
			_ => _options.ReferenceHandler
		};
	}

	/// <summary>
	/// 将对象异步序列化为 UTF-8 字节数组。
	/// </summary>
	/// <typeparam name="T">要序列化的对象类型。</typeparam>
	/// <param name="source">要序列化的对象。</param>
	/// <param name="cancellationToken">用于取消操作的令牌。</param>
	/// <returns>序列化后的 UTF-8 字节数组。</returns>
	public Task<byte[]> SerializeAsync<T>(T source, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return Task.FromResult(Encoding.UTF8.GetBytes(Serialize(source)));
	}

	/// <summary>
	/// 将源对象序列化为 JSON 节点；对消息信封按负载的运行时类型写入 payload。
	/// </summary>
	/// <remarks>
	/// System.Text.Json 按属性<b>声明类型</b>序列化。装载消息的泛型参数可能是
	/// <c>IRequest&lt;T&gt;</c> 之类的空接口（如 <c>CallAsync(IRequest&lt;T&gt;)</c> 重载），
	/// 直接序列化会得到 <c>"payload": {}</c>。这里把 payload 节点替换为按运行时类型的序列化结果。
	/// </remarks>
	private JsonNode? SerializeToNode<T>(T source)
	{
		if (source is IMessageEnvelope { Payload: not null } envelope)
		{
			if (JsonSerializer.SerializeToNode(source, source.GetType(), _options) is JsonObject node)
			{
				// 该序列化器的命名策略固定为 CamelCase。
				node["payload"] = JsonSerializer.SerializeToNode(envelope.Payload, envelope.Payload.GetType(), _options);
				return node;
			}
		}

		return JsonSerializer.SerializeToNode(source, _options);
	}

	/// <summary>
	/// 从流中异步反序列化为指定类型的对象。
	/// </summary>
	/// <typeparam name="T">目标反序列化类型。</typeparam>
	/// <param name="source">包含 JSON 数据的流。</param>
	/// <param name="cancellationToken">用于取消操作的令牌。</param>
	/// <returns>反序列化后的对象。</returns>
	public async Task<T> DeserializeAsync<T>(Stream source, CancellationToken cancellationToken = default)
	{
		// IMessageSerializer 的契约声明反序列化结果非空。
		return Check.EnsureNotNull(await JsonSerializer.DeserializeAsync<T>(source, _options, cancellationToken: cancellationToken), () => new InvalidOperationException("反序列化结果为空。"));
	}

	/// <summary>
	/// 从字节数组中异步反序列化为指定类型的对象。
	/// </summary>
	/// <typeparam name="T">目标反序列化类型。</typeparam>
	/// <param name="source">包含 JSON 数据的字节数组。</param>
	/// <param name="cancellationToken">用于取消操作的令牌。</param>
	/// <returns>反序列化后的对象。</returns>
	public async Task<T> DeserializeAsync<T>(byte[] source, CancellationToken cancellationToken = default)
	{
		await using var stream = new MemoryStream(source);
		return await DeserializeAsync<T>(stream, cancellationToken);
	}

	/// <summary>
	/// 从字节数组中同步反序列化为指定类型的对象。
	/// </summary>
	/// <typeparam name="T">目标反序列化类型。</typeparam>
	/// <param name="source">包含 JSON 数据的字节数组。</param>
	/// <returns>反序列化后的对象。</returns>
	public T Deserialize<T>(byte[] source)
	{
		return Check.EnsureNotNull(JsonSerializer.Deserialize<T>(Encoding.UTF8.GetString(source), _options), () => new InvalidOperationException("反序列化结果为空。"));
	}

	/// <summary>
	/// 从 JSON 字符串中同步反序列化为指定类型的对象。
	/// </summary>
	/// <typeparam name="T">目标反序列化类型。</typeparam>
	/// <param name="source">JSON 字符串。</param>
	/// <returns>反序列化后的对象。</returns>
	public T Deserialize<T>(string source)
	{
		return Check.EnsureNotNull(JsonSerializer.Deserialize<T>(source, _options), () => new InvalidOperationException("反序列化结果为空。"));
	}

	/// <summary>
	/// 从流中同步反序列化为指定类型的对象。
	/// </summary>
	/// <typeparam name="T">目标反序列化类型。</typeparam>
	/// <param name="stream">包含 JSON 数据的流。</param>
	/// <returns>反序列化后的对象。</returns>
	public T Deserialize<T>(Stream stream)
	{
		return Check.EnsureNotNull(JsonSerializer.Deserialize<T>(stream, _options), () => new InvalidOperationException("反序列化结果为空。"));
	}

	/// <summary>
	/// 将对象同步序列化为 JSON 字符串。
	/// </summary>
	/// <typeparam name="T">要序列化的对象类型。</typeparam>
	/// <param name="source">要序列化的对象。</param>
	/// <returns>序列化后的 JSON 字符串。</returns>
	public string Serialize<T>(T source)
	{
		return SerializeToNode(source)?.ToJsonString(_options) ?? "null";
	}

	/// <summary>
	/// 从 JSON 字符串中同步反序列化为指定类型的对象。
	/// </summary>
	/// <param name="source">JSON 字符串。</param>
	/// <param name="type">目标反序列化的运行时类型。</param>
	/// <returns>反序列化后的对象。</returns>
	public object Deserialize(string source, Type type)
	{
		return Check.EnsureNotNull(JsonSerializer.Deserialize(source, type, _options), () => new InvalidOperationException("反序列化结果为空。"));
	}

	/// <summary>
	/// 从 JSON 字符串中反序列化为指定负载类型的消息信封。
	/// </summary>
	/// <param name="source">包含信封数据的 JSON 字符串。</param>
	/// <param name="payloadType">信封中消息负载的运行时类型。</param>
	/// <returns>反序列化后的 <see cref="IMessageEnvelope"/> 实例。</returns>
	public IMessageEnvelope DeserializeEnvelope(string source, Type payloadType)
	{
		var type = typeof(RoutedMessage<>).MakeGenericType(payloadType);
		var envelope = JsonSerializer.Deserialize(source, type, _options) is IMessageEnvelope deserializedEnvelope ? deserializedEnvelope : throw new InvalidOperationException("反序列化结果为空。");

		NormalizeMetadata(envelope.Metadata);

		return envelope;
	}

	/// <summary>
	/// 把反序列化后仍为 <see cref="JsonElement"/> 的元数据值还原为 CLR 基础类型。
	/// </summary>
	/// <remarks>
	/// <see cref="MessageMetadata"/> 的值类型是 <see cref="object"/>，System.Text.Json 默认会把
	/// JSON 值保留为 <see cref="JsonElement"/>。租户、用户、traceparent 等下游消费者按
	/// <c>value is string</c>（或 bool）读取，若不还原，跨进程序列化后的上下文会全部丢失。
	/// </remarks>
	private static void NormalizeMetadata(MessageMetadata? metadata)
	{
		if (metadata == null)
		{
			return;
		}

		foreach (var key in metadata.Keys.ToArray())
		{
			if (metadata.TryGetValue(key, out var value) && value is JsonElement element)
			{
				var converted = ConvertElement(element);
				if (converted != null)
				{
					metadata[key] = converted;
				}
			}
		}
	}

	/// <summary>
	/// 将 <see cref="JsonElement"/> 递归还原为对应的 CLR 值。
	/// </summary>
	private static object? ConvertElement(JsonElement element)
	{
		return element.ValueKind switch
		{
			JsonValueKind.String => element.GetString(),
			JsonValueKind.True => true,
			JsonValueKind.False => false,
			JsonValueKind.Number => element.TryGetInt64(out var integer)
				? integer
				: element.TryGetDouble(out var number)
					? number
					: element.GetRawText(),
			JsonValueKind.Null or JsonValueKind.Undefined => null,
			JsonValueKind.Array => element.EnumerateArray().Select(ConvertElement).ToArray(),
			JsonValueKind.Object => element.EnumerateObject().ToDictionary(property => property.Name, property => ConvertElement(property.Value)),
			_ => element.Clone(),
		};
	}
}