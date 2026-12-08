using System.IO.Compression;

namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 使用 GZip 对缓存值进行压缩/解压的转换器。
/// </summary>
internal sealed class GZipEntityCacheValueTransformer : IEntityCacheValueTransformer
{
	/// <inheritdoc />
	public byte[] Encode(byte[] payload)
	{
		ArgumentNullException.ThrowIfNull(payload);
		if (payload.Length == 0)
		{
			return payload;
		}

		using var input = new MemoryStream(payload);
		using var output = new MemoryStream();
		using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
		{
			input.CopyTo(gzip);
		}

		return output.ToArray();
	}

	/// <inheritdoc />
	public byte[] Decode(byte[] payload)
	{
		ArgumentNullException.ThrowIfNull(payload);
		if (payload.Length == 0)
		{
			return payload;
		}

		using var input = new MemoryStream(payload);
		using var gzip = new GZipStream(input, CompressionMode.Decompress);
		using var output = new MemoryStream();
		gzip.CopyTo(output);
		return output.ToArray();
	}
}