using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Nerosoft.Euonia.Repository.EfCore.Caching;

namespace Nerosoft.Euonia.Repository.EfCore;

/// <summary>
/// 在 EF Core 命令层实现查询结果缓存。
/// </summary>
/// <remarks>
/// <para>
/// 拦截 <see cref="DbCommand"/> 的读取执行：命中缓存时用缓存结果构造 <see cref="DbDataReader"/>；
/// 未命中时不预先物化结果，而是返回一个边读边录制的包装 reader，完整读完且满足条件后才写入缓存。
/// </para>
/// <para>
/// 仅缓存涉及已启用缓存实体类型的查询；实体类型与缓存策略由开发者通过标记或选项决定，
/// 不需要改动既有查询代码。
/// </para>
/// <para>
/// 写入路径（<c>SaveChanges</c> / DML 命令）只让查询缓存失效，不回填或更新缓存。
/// </para>
/// <para>
/// 事务中的查询不缓存；带 <see cref="EntityCacheTags.NoCache"/> 标记、锁定读、非确定性/会话相关函数的查询不缓存。
/// </para>
/// </remarks>
public sealed class EntityCacheCommandInterceptor : DbCommandInterceptor
{
	private const string QUERY_KEY_PREFIX = "command:";

	private static readonly string[] _nonDeterministicTokens =
	[
		"RAND(", "RANDOM(", "NEWID(", "UUID(", "GETDATE(", "GETUTCDATE(", "SYSDATETIME(", "SYSUTCDATETIME(",
		"SYSDATETIMEOFFSET(", "NOW()", "CURRENT_TIMESTAMP", "CURRENT_DATE", "CURRENT_TIME", "LOCALTIME", "LOCALTIMESTAMP",
		"NEXT VALUE", "NEWSEQUENTIALID(", "@@", "PG_BACKEND_PID", "TXID_CURRENT", "CURRENT_SETTING"
	];

	private static readonly string[] _sessionDependentTokens =
	[
		"SESSION_CONTEXT", "CURRENT_USER", "USER_NAME", "SUSER_SNAME", "SYSTEM_USER", "CURRENT_ROLE"
	];

	private readonly IEntityCacheManager _cacheManager;
	private readonly ConditionalWeakTable<DbCommand, VersionHolder> _readVersions = new();

	/// <summary>
	/// 初始化 <see cref="EntityCacheCommandInterceptor"/> 的新实例。
	/// </summary>
	/// <param name="cacheManager">实体/查询缓存管理器。</param>
	public EntityCacheCommandInterceptor(IEntityCacheManager cacheManager)
	{
		ArgumentNullException.ThrowIfNull(cacheManager);
		_cacheManager = cacheManager;
	}

	/// <inheritdoc />
	public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
	{
		if (TryReadCache(command, eventData, out var cached) && cached is not null)
		{
			return InterceptionResult<DbDataReader>.SuppressWithResult(cached);
		}

		return base.ReaderExecuting(command, eventData, result);
	}

	/// <inheritdoc />
	public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
	{
		var cached = await TryReadCacheAsync(command, eventData, cancellationToken).ConfigureAwait(false);
		if (cached != null)
		{
			return InterceptionResult<DbDataReader>.SuppressWithResult(cached);
		}

		return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
	{
		InvalidateIfWriteCommand(command);

		if (result is CachedDbDataReader)
		{
			_readVersions.Remove(command);
			return result;
		}

		if (!TryCreateCacheInfo(command, eventData, out var info)
		    || !_readVersions.TryGetValue(command, out var holder)
		    || holder.Info.Key != info.Key)
		{
			_readVersions.Remove(command);
			return base.ReaderExecuted(command, eventData, result);
		}

		_readVersions.Remove(command);
		return new TeeCachingDbDataReader(result, _cacheManager.QueryCacheMaxRows, payload => StoreAsync(info, holder.Version, payload), payload => Store(info, holder.Version, payload));
	}

	/// <inheritdoc />
	public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
	{
		await InvalidateIfWriteCommandAsync(command, cancellationToken).ConfigureAwait(false);

		if (result is CachedDbDataReader)
		{
			_readVersions.Remove(command);
			return result;
		}

		if (!TryCreateCacheInfo(command, eventData, out var info)
		    || !_readVersions.TryGetValue(command, out var holder)
		    || holder.Info.Key != info.Key)
		{
			_readVersions.Remove(command);
			return await base.ReaderExecutedAsync(command, eventData, result, cancellationToken).ConfigureAwait(false);
		}

		_readVersions.Remove(command);
		return new TeeCachingDbDataReader(result, _cacheManager.QueryCacheMaxRows, payload => StoreAsync(info, holder.Version, payload), payload => Store(info, holder.Version, payload));
	}

	/// <inheritdoc />
	public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
	{
		InvalidateIfWriteCommand(command);
		return base.NonQueryExecuted(command, eventData, result);
	}

	/// <inheritdoc />
	public override async ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
	{
		await InvalidateIfWriteCommandAsync(command, cancellationToken).ConfigureAwait(false);
		return await base.NonQueryExecutedAsync(command, eventData, result, cancellationToken).ConfigureAwait(false);
	}

	private async ValueTask<CachedDbDataReader?> TryReadCacheAsync(DbCommand command, CommandEventData eventData, CancellationToken cancellationToken)
	{
		if (!TryCreateCacheInfo(command, eventData, out var info))
		{
			return null;
		}

		try
		{
			var (payload, version) = await _cacheManager.GetQueryPayloadWithVersionAsync(info.Key, cancellationToken).ConfigureAwait(false);
			if (payload != null && payload.Length > 0 && CachedQueryPayload.TryDeserialize(payload, out var cached) && cached != null)
			{
				return new CachedDbDataReader(cached);
			}

			if (version != null)
			{
				_readVersions.AddOrUpdate(command, new VersionHolder(version, info));
			}
		}
		catch
		{
			// 缓存读取失败时退化为直接查询。
		}

		return null;
	}

	private bool TryReadCache(DbCommand command, CommandEventData eventData, out DbDataReader? cached)
	{
		cached = null;
		if (!TryCreateCacheInfo(command, eventData, out var info))
		{
			return false;
		}

		try
		{
			var (payload, version) = _cacheManager.GetQueryPayloadWithVersion(info.Key);
			if (payload != null && payload.Length > 0 && CachedQueryPayload.TryDeserialize(payload, out var cachedPayload) && cachedPayload != null)
			{
				cached = new CachedDbDataReader(cachedPayload);
				return true;
			}

			if (version != null)
			{
				_readVersions.AddOrUpdate(command, new VersionHolder(version, info));
			}
		}
		catch
		{
			// 缓存读取失败时退化为直接查询。
		}

		return false;
	}

	private void Store(CacheQueryInfo info, string version, CachedQueryPayload payload)
	{
		try
		{
			_cacheManager.SetQueryPayload(info.Key, payload.Serialize(), version, info.Expiration);
		}
		catch
		{
			// 缓存写入失败不影响查询结果。
		}
	}

	private async Task StoreAsync(CacheQueryInfo info, string version, CachedQueryPayload payload)
	{
		try
		{
			await _cacheManager.SetQueryPayloadAsync(info.Key, payload.Serialize(), version, info.Expiration, CancellationToken.None).ConfigureAwait(false);
		}
		catch
		{
			// 缓存写入失败不影响查询结果。
		}
	}

	private void InvalidateIfWriteCommand(DbCommand command)
	{
		try
		{
			if (!_cacheManager.IsEnabled || !IsWriteCommand(GetLeadingCommandText(command.CommandText)))
			{
				return;
			}

			EntityCacheTransactionTracker.Mark(command.Transaction);
			_cacheManager.InvalidateQueriesByEntityTypes(Array.Empty<Type>());
		}
		catch
		{
			// 缓存失效失败不应阻断写入命令。
		}
	}

	private async Task InvalidateIfWriteCommandAsync(DbCommand command, CancellationToken cancellationToken)
	{
		try
		{
			if (!_cacheManager.IsEnabled || !IsWriteCommand(GetLeadingCommandText(command.CommandText)))
			{
				return;
			}

			EntityCacheTransactionTracker.Mark(command.Transaction);
			await _cacheManager.InvalidateQueriesByEntityTypesAsync(Array.Empty<Type>(), cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// 缓存失效失败不应阻断写入命令。
		}
	}

	private bool TryCreateCacheInfo(DbCommand command, CommandEventData eventData, out CacheQueryInfo info)
	{
		try
		{
			return TryCreateCacheInfoCore(command, eventData, out info);
		}
		catch
		{
			// 缓存判定/键构造失败时退化为不缓存，绝不阻断查询。
			info = default;
			return false;
		}
	}

	private bool TryCreateCacheInfoCore(DbCommand command, CommandEventData eventData, out CacheQueryInfo info)
	{
		info = default;

		if (!_cacheManager.IsEnabled || command == null)
		{
			return false;
		}

		// 事务中的查询可能读取未提交数据，不进入缓存。
		if (command.Transaction != null)
		{
			return false;
		}

		if (command.CommandType != CommandType.Text)
		{
			return false;
		}

		if (command.CommandText.Contains(EntityCacheTags.NoCache, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}

		var leading = GetLeadingCommandText(command.CommandText);
		if (!IsReadCommand(leading) || ContainsNonDeterministic(command.CommandText) || ContainsLockingClause(leading))
		{
			return false;
		}

		var model = eventData.Context?.Model;
		if (model == null)
		{
			return false;
		}

		var entityTypes = EntityCacheModelResolver.ResolveEnabledEntityTypes(model, command.CommandText, _cacheManager.IsEnabledFor);
		if (entityTypes.Count == 0)
		{
			return false;
		}

		var scope = _cacheManager.ResolveQueryScope(Check.EnsureNotNull(eventData.Context, () => new InvalidOperationException(Resources.IDS_COMMAND_EVENT_CONTEXT_MISSING)));
		if (_cacheManager.RequireQueryCacheScope && string.IsNullOrEmpty(scope))
		{
			// 多租户/RLS 场景未提供作用域时默认不缓存，避免跨会话复用。
			return false;
		}

		var builder = new StringBuilder();
		builder.Append(eventData.Context?.GetType().FullName).Append('\n');
		builder.Append(command.Connection?.ConnectionString).Append('\n');
		builder.Append(command.CommandText).Append('\n');
		foreach (DbParameter parameter in command.Parameters)
		{
			builder.Append(parameter.ParameterName).Append('|')
			       .Append(parameter.DbType).Append('|')
			       .Append(parameter.Direction).Append('|')
			       .Append(parameter.Value?.GetType().FullName).Append('|')
			       .Append(FormatParameterValue(parameter.Value))
			       .Append('\n');
		}

		if (!string.IsNullOrEmpty(scope))
		{
			builder.Append("scope:").Append(scope).Append('\n');
		}

		var hash = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
		info = new CacheQueryInfo(QUERY_KEY_PREFIX + Convert.ToHexString(hash), _cacheManager.ResolveQueryExpiration(entityTypes));
		return true;
	}

	private static string FormatParameterValue(object? value)
	{
		var formatted = value switch
		{
			null or DBNull => "<null>",
			byte[] bytes => Convert.ToHexString(bytes),
			DateTime dateTime => dateTime.ToString("O", CultureInfo.InvariantCulture),
			DateTimeOffset dateTimeOffset => dateTimeOffset.ToString("O", CultureInfo.InvariantCulture),
			IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
			IEnumerable enumerable => FormatEnumerable(enumerable),
			_ => value.ToString() ?? string.Empty
		};

		// 统一编码后再拼接：参数值中的 '|'、换行、逗号等分隔符不再能与其他参数组合产生相同缓存键。
		return Convert.ToBase64String(Encoding.UTF8.GetBytes(formatted));
	}

	private static string FormatEnumerable(IEnumerable enumerable)
	{
		var builder = new StringBuilder("[");
		var first = true;
		foreach (var item in enumerable)
		{
			if (!first)
			{
				builder.Append(',');
			}

			builder.Append(FormatParameterValue(item));
			first = false;
		}

		builder.Append(']');
		return builder.ToString();
	}

	private static bool IsReadCommand(string commandText)
	{
		return ClassifyOperation(commandText) == OperationKind.Read;
	}

	private static bool IsWriteCommand(string commandText)
	{
		return ClassifyOperation(commandText) == OperationKind.Write;
	}

	private static OperationKind ClassifyOperation(string commandText)
	{
		// 跳过 SET NOCOUNT ON、DECLARE、BEGIN 等前置语句，定位真正的读取/写入操作。
		foreach (var keyword in EnumerateKeywords(commandText))
		{
			switch (keyword)
			{
				case "SELECT":
				case "SHOW":
				case "VALUES":
					return OperationKind.Read;
				case "INSERT":
				case "UPDATE":
				case "DELETE":
				case "MERGE":
				case "TRUNCATE":
				case "ALTER":
				case "DROP":
				case "CREATE":
				case "EXEC":
				case "EXECUTE":
				case "CALL":
					// 存储过程可能写入；无法判断时按写入处理（代价是额外失效）。
					return OperationKind.Write;
				case "WITH":
					// CTE 可能包裹写入（WITH ... DELETE/UPDATE ... RETURNING）。
					return ContainsWriteKeyword(commandText) ? OperationKind.Write : OperationKind.Read;
			}
		}

		return OperationKind.None;
	}

	private static IEnumerable<string> EnumerateKeywords(string text)
	{
		var start = -1;
		for (var index = 0; index < text.Length; index++)
		{
			var value = text[index];
			if (char.IsLetter(value))
			{
				if (start < 0)
				{
					start = index;
				}
			}
			else if (start >= 0)
			{
				yield return text.Substring(start, index - start).ToUpperInvariant();
				start = -1;
			}
		}

		if (start >= 0)
		{
			yield return text.Substring(start).ToUpperInvariant();
		}
	}

	private static bool ContainsWriteKeyword(string commandText)
	{
		return ContainsKeyword(commandText, "INSERT")
		       || ContainsKeyword(commandText, "UPDATE")
		       || ContainsKeyword(commandText, "DELETE")
		       || ContainsKeyword(commandText, "MERGE");
	}

	private static bool ContainsLockingClause(string commandText)
	{
		// 锁定读会参与事务语义，缓存结果会绕过锁。
		return commandText.Contains("FOR UPDATE", StringComparison.OrdinalIgnoreCase)
		       || commandText.Contains("FOR NO KEY UPDATE", StringComparison.OrdinalIgnoreCase)
		       || commandText.Contains("FOR SHARE", StringComparison.OrdinalIgnoreCase);
	}

	private static bool ContainsNonDeterministic(string? commandText)
	{
		if (string.IsNullOrWhiteSpace(commandText))
		{
			return false;
		}

		foreach (var token in _nonDeterministicTokens.Concat(_sessionDependentTokens))
		{
			if (commandText.Contains(token, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// 去掉开头空白与 SQL 注释，便于可靠识别命令类型。
	/// </summary>
	private static string GetLeadingCommandText(string? commandText)
	{
		if (string.IsNullOrWhiteSpace(commandText))
		{
			return string.Empty;
		}

		var span = commandText.AsSpan().TrimStart();
		while (!span.IsEmpty)
		{
			if (span.StartsWith("--", StringComparison.Ordinal))
			{
				var lineEnd = span.IndexOf('\n');
				if (lineEnd < 0)
				{
					return string.Empty;
				}

				span = span[(lineEnd + 1)..].TrimStart();
				continue;
			}

			if (span.StartsWith("/*", StringComparison.Ordinal))
			{
				var commentEnd = span.IndexOf("*/".AsSpan(), StringComparison.Ordinal);
				if (commentEnd < 0)
				{
					return string.Empty;
				}

				span = span[(commentEnd + 2)..].TrimStart();
				continue;
			}

			break;
		}

		return span.ToString();
	}

	private static bool ContainsKeyword(string text, string keyword)
	{
		var index = 0;
		while ((index = text.IndexOf(keyword, index, StringComparison.OrdinalIgnoreCase)) >= 0)
		{
			var before = index == 0 || !IsIdentifierChar(text[index - 1]);
			var afterIndex = index + keyword.Length;
			var after = afterIndex >= text.Length || !IsIdentifierChar(text[afterIndex]);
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

	private sealed class VersionHolder(string version, CacheQueryInfo info)
	{
		public string Version { get; } = version;

		public CacheQueryInfo Info { get; } = info;
	}

	private enum OperationKind
	{
		None,
		Read,
		Write
	}

	private readonly record struct CacheQueryInfo(string Key, TimeSpan? Expiration);
}
