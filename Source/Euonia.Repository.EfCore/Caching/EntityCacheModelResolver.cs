using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Nerosoft.Euonia.Repository.EfCore.Caching;

/// <summary>
/// 将 SQL 命令映射到 EF Core 模型中的实体类型，用于判断查询是否涉及已启用缓存的实体。
/// </summary>
internal static class EntityCacheModelResolver
{
	private static readonly ConditionalWeakTable<IModel, Dictionary<string, Type[]>> Maps = new();

	/// <summary>
	/// 解析命令涉及的、已启用缓存的实体类型。
	/// </summary>
	/// <param name="model">EF Core 模型。</param>
	/// <param name="commandText">SQL 命令文本。</param>
	/// <param name="isEnabled">判断实体类型是否启用缓存。</param>
	/// <returns>命令涉及的已启用实体类型；为空表示该命令不应缓存。</returns>
	public static IReadOnlyList<Type> ResolveEnabledEntityTypes(IModel model, string commandText, Func<Type, bool> isEnabled)
	{
		if (string.IsNullOrWhiteSpace(commandText))
		{
			return Array.Empty<Type>();
		}

		var map = Maps.GetValue(model, BuildMap);
		if (map.Count == 0)
		{
			return Array.Empty<Type>();
		}

		List<Type>? matched = null;
		foreach (var pair in map)
		{
			if (!ContainsTableName(commandText, pair.Key))
			{
				continue;
			}

			foreach (var entityType in pair.Value)
			{
				if (!isEnabled(entityType))
				{
					continue;
				}

				matched ??= new List<Type>();
				if (!matched.Contains(entityType))
				{
					matched.Add(entityType);
				}
			}
		}

		return matched ?? (IReadOnlyList<Type>)Array.Empty<Type>();
	}

	private static bool ContainsTableName(string commandText, string tableName)
	{
		var index = 0;
		while ((index = commandText.IndexOf(tableName, index, StringComparison.OrdinalIgnoreCase)) >= 0)
		{
			var before = index == 0 || !IsIdentifierChar(commandText[index - 1]);
			var afterIndex = index + tableName.Length;
			var after = afterIndex >= commandText.Length || !IsIdentifierChar(commandText[afterIndex]);
			if (before && after)
			{
				return true;
			}

			index = afterIndex;
		}

		return false;
	}

	private static bool IsIdentifierChar(char value)
	{
		return char.IsLetterOrDigit(value) || value == '_';
	}

	private static Dictionary<string, Type[]> BuildMap(IModel model)
	{
		var accumulator = new Dictionary<string, List<Type>>(StringComparer.OrdinalIgnoreCase);
		foreach (var entityType in model.GetEntityTypes())
		{
			var tableName = entityType.GetTableName();
			if (string.IsNullOrWhiteSpace(tableName))
			{
				tableName = entityType.GetViewName();
			}

			if (string.IsNullOrWhiteSpace(tableName))
			{
				continue;
			}

			if (!accumulator.TryGetValue(tableName, out var types))
			{
				types = new List<Type>();
				accumulator[tableName] = types;
			}

			var clrType = entityType.ClrType;
			if (clrType != null && !types.Contains(clrType))
			{
				types.Add(clrType);
			}
		}

		return accumulator.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
	}
}
