using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Nerosoft.Euonia.Auditing;

/// <summary>
/// 定义审计记录的持久化暂存（durable spool）契约。
/// </summary>
public interface IAuditingSpool
{
	/// <summary>
	/// 在入队前持久化记录。
	/// </summary>
	/// <param name="record">审计记录。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>暂存键；落库成功后用于删除。</returns>
	ValueTask<string> PersistAsync(AuditingRecord record, CancellationToken cancellationToken = default);

	/// <summary>
	/// 删除已落库的暂存记录。
	/// </summary>
	/// <param name="key">暂存键。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	ValueTask DeleteAsync(string key, CancellationToken cancellationToken = default);

	/// <summary>
	/// 加载尚未落库的记录；启动时重放。
	/// </summary>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>暂存键与记录。</returns>
	ValueTask<IReadOnlyList<KeyValuePair<string, AuditingRecord>>> LoadPendingAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// 基于文件的审计暂存：每条记录一个 JSON 文件，原子写入；落库成功后删除。
/// </summary>
public sealed class FileAuditingSpool : IAuditingSpool
{
	private static readonly JsonSerializerOptions _options = new(JsonSerializerDefaults.Web);

	/// <summary>
	/// 单次启动最多重放的记录数：避免长时间停机后积压的 spool 在启动阶段全部读入内存。
	/// </summary>
	private const int MAX_REPLAY_BATCH = 1000;

	private readonly string _directory;
	private readonly Microsoft.Extensions.Logging.ILogger<FileAuditingSpool>? _logger;

	/// <summary>
	/// 初始化 <see cref="FileAuditingSpool"/> 的新实例。
	/// </summary>
	/// <param name="directory">暂存目录；不存在时自动创建。</param>
	/// <param name="logger">可选日志记录器。</param>
	public FileAuditingSpool(string directory, Microsoft.Extensions.Logging.ILogger<FileAuditingSpool>? logger = null)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(directory);
		_directory = directory;
		_logger = logger;
		Directory.CreateDirectory(directory);
	}

	/// <inheritdoc />
	public async ValueTask<string> PersistAsync(AuditingRecord record, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(record);

		var key = CreateKey(record);
		var path = GetFilePath(key);
		// 唯一临时名：同一 key 的并发写入不会互相覆盖/删除对方的临时文件。
		var temp = $"{path}.{Guid.NewGuid():N}.tmp";

		await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(record, _options), cancellationToken).ConfigureAwait(false);
		File.Move(temp, path, overwrite: true);
		return key;
	}

	/// <inheritdoc />
	public ValueTask DeleteAsync(string key, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(key);

		var path = GetFilePath(key);
		if (File.Exists(path))
		{
			File.Delete(path);
		}

		return ValueTask.CompletedTask;
	}

	/// <inheritdoc />
	public async ValueTask<IReadOnlyList<KeyValuePair<string, AuditingRecord>>> LoadPendingAsync(CancellationToken cancellationToken = default)
	{
		var result = new List<KeyValuePair<string, AuditingRecord>>();

		// 只清理明显陈旧的临时文件（多进程共享目录时不能删除其他进程正在写的文件）。
		foreach (var temp in Directory.EnumerateFiles(_directory, "*.tmp"))
		{
			try
			{
				if (DateTime.UtcNow - File.GetLastWriteTimeUtc(temp) >= TimeSpan.FromHours(1))
				{
					File.Delete(temp);
				}
			}
			catch (IOException exception)
			{
				_logger?.LogWarning(exception, "Failed to delete stale auditing spool temp file {Path}.", temp);
			}
		}

		foreach (var file in Directory.EnumerateFiles(_directory, "*.json"))
		{
			cancellationToken.ThrowIfCancellationRequested();

			if (result.Count >= MAX_REPLAY_BATCH)
			{
				// 有界重放：积压很多时不在启动阶段一次性读入内存，剩余文件留待下次启动继续。
				_logger?.LogWarning("Auditing spool backlog exceeds {Limit} records; the remaining files will be replayed on a later start.", MAX_REPLAY_BATCH);
				break;
			}

			try
			{
				var json = await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
				var record = JsonSerializer.Deserialize<AuditingRecord>(json, _options);
				if (record != null)
				{
					result.Add(new KeyValuePair<string, AuditingRecord>(Path.GetFileNameWithoutExtension(file), record));
				}
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch (Exception exception)
			{
				// 损坏文件保留现场，并留下可检索的告警。
				_logger?.LogError(exception, "Corrupt auditing spool file {Path}; it will be skipped.", file);
			}
		}

		return result;
	}

	/// <summary>
	/// 将暂存键解析为受目录约束的完整文件路径，拒绝路径穿越。
	/// </summary>
	private string GetFilePath(string key)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(key);

		if (key is "." or ".."
		    || key.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, Path.VolumeSeparatorChar]) >= 0)
		{
			throw new ArgumentException("Auditing spool key must be a single file name.", nameof(key));
		}

		var path = Path.GetFullPath(Path.Combine(_directory, key + ".json"));
		var root = Path.GetFullPath(_directory);
		var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;

		if (!path.StartsWith(prefix, StringComparison.Ordinal))
		{
			throw new ArgumentException("Auditing spool key escapes the spool directory.", nameof(key));
		}

		return path;
	}

	private static string CreateKey(AuditingRecord record)
	{
		var value = record.ScopeId ?? record.Id.ToString("N");
		return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
	}
}
