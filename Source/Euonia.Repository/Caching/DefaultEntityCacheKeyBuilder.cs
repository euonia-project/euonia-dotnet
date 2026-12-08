using System.Globalization;
using System.Text;

namespace Nerosoft.Euonia.Repository;

/// <summary>
/// 默认实体缓存键构建器。
/// </summary>
internal sealed class DefaultEntityCacheKeyBuilder : IEntityCacheKeyBuilder
{
	/// <inheritdoc />
	public string Build(EntityCacheKeyContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(context.EntityType);
		ArgumentNullException.ThrowIfNull(context.Key);

		var separator = string.IsNullOrEmpty(context.Separator) ? ":" : context.Separator;
		var prefix = context.Prefix ?? string.Empty;
		var entityName = context.EntityType.FullName ?? context.EntityType.Name;
		var key = Convert.ToString(context.Key, CultureInfo.InvariantCulture) ?? string.Empty;

		var builder = new StringBuilder(prefix.Length + entityName.Length + key.Length + 32);
		builder.Append(prefix);
		builder.Append(entityName);
		if (!string.IsNullOrEmpty(context.Group))
		{
			builder.Append(separator);
			builder.Append("g=");
			builder.Append(context.Group);
		}

		builder.Append(separator);
		builder.Append(key);
		return builder.ToString();
	}
}
