using System.Globalization;
using System.Text;

namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 默认实体缓存键构建器。
/// </summary>
/// <remarks>
/// 使用长度前缀的分段格式，避免 group/key 中的分隔符造成键碰撞；
/// 主键值使用可往返格式（DateTime "O"、byte[] Base64 等），并包含主键类型。
/// </remarks>
internal sealed class DefaultEntityCacheKeyBuilder : IEntityCacheKeyBuilder
{
	/// <inheritdoc />
	public string Build(EntityCacheKeyContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(context.EntityType);
		ArgumentNullException.ThrowIfNull(context.Key);

		var prefix = context.Prefix ?? string.Empty;
		var entityName = context.EntityType.FullName ?? context.EntityType.Name;
		var keyTypeName = context.KeyType?.FullName ?? context.KeyType?.Name ?? string.Empty;
		var key = FormatKey(context.Key);

		var builder = new StringBuilder(prefix.Length + entityName.Length + key.Length + 48);
		builder.Append(prefix);
		AppendSegment(builder, entityName);
		AppendSegment(builder, keyTypeName);
		if (!string.IsNullOrEmpty(context.Group))
		{
			AppendSegment(builder, "g=" + context.Group);
		}

		AppendSegment(builder, key);
		return builder.ToString();
	}

	private static void AppendSegment(StringBuilder builder, string value)
	{
		builder.Append(value.Length.ToString(CultureInfo.InvariantCulture));
		builder.Append(':');
		builder.Append(value);
	}

	private static string FormatKey(object key)
	{
		return key switch
		{
			byte[] bytes => Convert.ToBase64String(bytes),
			Guid guid => guid.ToString("D"),
			DateTime dateTime => dateTime.ToString("O", CultureInfo.InvariantCulture),
			DateTimeOffset dateTimeOffset => dateTimeOffset.ToString("O", CultureInfo.InvariantCulture),
			DateOnly dateOnly => dateOnly.ToString("O", CultureInfo.InvariantCulture),
			TimeOnly timeOnly => timeOnly.ToString("O", CultureInfo.InvariantCulture),
			TimeSpan timeSpan => timeSpan.ToString("c", CultureInfo.InvariantCulture),
			bool value => value ? "true" : "false",
			IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
			_ => key.ToString() ?? string.Empty
		};
	}
}
