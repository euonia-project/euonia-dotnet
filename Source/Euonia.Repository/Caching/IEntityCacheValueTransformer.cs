namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 定义实体缓存值的转换器。
/// </summary>
/// <remarks>
/// 可用于压缩、加密或其他二进制转换；框架在序列化后调用 <see cref="Encode"/>，在反序列化前调用 <see cref="Decode"/>。
/// </remarks>
public interface IEntityCacheValueTransformer
{
	/// <summary>
	/// 对序列化后的缓存值进行编码。
	/// </summary>
	/// <param name="data">原始字节数据。</param>
	/// <returns>编码后的字节数据。</returns>
	byte[] Encode(byte[] data);

	/// <summary>
	/// 对缓存中的字节数据进行解码。
	/// </summary>
	/// <param name="data">编码后的字节数据。</param>
	/// <returns>解码后的字节数据。</returns>
	byte[] Decode(byte[] data);
}
