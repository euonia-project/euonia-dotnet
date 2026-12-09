using System.Collections;
using System.Data;
using System.Data.Common;
using System.IO;
using System.Text;

namespace Nerosoft.Euonia.Repository.EfCore.Caching;

/// <summary>
/// 在把读取委托给底层 <see cref="DbDataReader"/> 的同时，按需录制结果集用于查询缓存。
/// </summary>
/// <remarks>
/// 不会预先缓冲全部结果：只有底层 reader 被完整读完（或到达结果集末尾）且行数未超限、
/// 未出现不支持的类型时才写入缓存；否则仍保持流式读取语义。
/// </remarks>
internal sealed class TeeCachingDbDataReader : DbDataReader
{
	private readonly DbDataReader _inner;
	private readonly int _maxRows;
	private readonly Func<CachedQueryPayload, Task> _persist;
	private readonly Action<CachedQueryPayload> _persistSync;

	private readonly CachedQueryPayload _payload = new();
	private CachedResultSet? _currentSet;
	private int _rowCount;
	private bool _recording = true;
	private bool _completed;
	private bool _setEnded;
	private bool _disposed;

	public TeeCachingDbDataReader(DbDataReader inner, int maxRows, Func<CachedQueryPayload, Task> persist, Action<CachedQueryPayload> persistSync)
	{
		_inner = inner ?? throw new ArgumentNullException(nameof(inner));
		_maxRows = maxRows;
		_persist = persist ?? throw new ArgumentNullException(nameof(persist));
		_persistSync = persistSync ?? throw new ArgumentNullException(nameof(persistSync));
	}

	private bool CanStore => _completed && _recording;

	public override int Depth => _inner.Depth;

	public override int FieldCount => _inner.FieldCount;

	public override bool HasRows => _inner.HasRows;

	public override bool IsClosed => _inner.IsClosed;

	public override int RecordsAffected => _inner.RecordsAffected;

	public override int VisibleFieldCount => _inner.VisibleFieldCount;

	public override object this[int ordinal] => _inner[ordinal];

	public override object this[string name] => _inner[name];

	public override bool Read()
	{
		BeginResultSetIfNeeded();
		var hasRow = _inner.Read();
		if (hasRow)
		{
			RecordRow();
		}
		else
		{
			_setEnded = true;
			CompleteResultSet();
			_completed = true;
		}

		return hasRow;
	}

	public override async Task<bool> ReadAsync(CancellationToken cancellationToken)
	{
		BeginResultSetIfNeeded();
		var hasRow = await _inner.ReadAsync(cancellationToken).ConfigureAwait(false);
		if (hasRow)
		{
			RecordRow();
		}
		else
		{
			_setEnded = true;
			CompleteResultSet();
			_completed = true;
		}

		return hasRow;
	}

	public override bool NextResult()
	{
		if (_recording && !_setEnded)
		{
			StopRecording();
		}

		CompleteResultSet();
		var hasNext = _inner.NextResult();
		_completed = !hasNext;
		_currentSet = null;
		_setEnded = !hasNext;
		return hasNext;
	}

	public override async Task<bool> NextResultAsync(CancellationToken cancellationToken)
	{
		if (_recording && !_setEnded)
		{
			StopRecording();
		}

		CompleteResultSet();
		var hasNext = await _inner.NextResultAsync(cancellationToken).ConfigureAwait(false);
		_completed = !hasNext;
		_currentSet = null;
		_setEnded = !hasNext;
		return hasNext;
	}

	public override T GetFieldValue<T>(int ordinal) => _inner.GetFieldValue<T>(ordinal);

	public override Task<T> GetFieldValueAsync<T>(int ordinal, CancellationToken cancellationToken)
	{
		return _inner.GetFieldValueAsync<T>(ordinal, cancellationToken);
	}

	public override bool GetBoolean(int ordinal) => _inner.GetBoolean(ordinal);

	public override byte GetByte(int ordinal) => _inner.GetByte(ordinal);

	public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length)
	{
		return _inner.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);
	}

	public override char GetChar(int ordinal) => _inner.GetChar(ordinal);

	public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length)
	{
		return _inner.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);
	}

	public override string GetDataTypeName(int ordinal) => _inner.GetDataTypeName(ordinal);

	public override DateTime GetDateTime(int ordinal) => _inner.GetDateTime(ordinal);

	public override decimal GetDecimal(int ordinal) => _inner.GetDecimal(ordinal);

	public override double GetDouble(int ordinal) => _inner.GetDouble(ordinal);

	public override IEnumerator GetEnumerator() => _inner.GetEnumerator();

	public override Type GetFieldType(int ordinal) => _inner.GetFieldType(ordinal);

	public override float GetFloat(int ordinal) => _inner.GetFloat(ordinal);

	public override Guid GetGuid(int ordinal) => _inner.GetGuid(ordinal);

	public override short GetInt16(int ordinal) => _inner.GetInt16(ordinal);

	public override int GetInt32(int ordinal) => _inner.GetInt32(ordinal);

	public override long GetInt64(int ordinal) => _inner.GetInt64(ordinal);

	public override string GetName(int ordinal) => _inner.GetName(ordinal);

	public override int GetOrdinal(string name) => _inner.GetOrdinal(name);

	public override Type GetProviderSpecificFieldType(int ordinal) => _inner.GetProviderSpecificFieldType(ordinal);

	public override object GetProviderSpecificValue(int ordinal) => _inner.GetProviderSpecificValue(ordinal);

	public override int GetProviderSpecificValues(object[] values) => _inner.GetProviderSpecificValues(values);

	public override DataTable? GetSchemaTable() => _inner.GetSchemaTable();

	public override Stream GetStream(int ordinal) => _inner.GetStream(ordinal);

	public override string GetString(int ordinal) => _inner.GetString(ordinal);

	public override TextReader GetTextReader(int ordinal) => _inner.GetTextReader(ordinal);

	public override object GetValue(int ordinal) => _inner.GetValue(ordinal);

	public override int GetValues(object[] values) => _inner.GetValues(values);

	public override bool IsDBNull(int ordinal) => _inner.IsDBNull(ordinal);

	public override Task<bool> IsDBNullAsync(int ordinal, CancellationToken cancellationToken)
	{
		return _inner.IsDBNullAsync(ordinal, cancellationToken);
	}

	public override void Close()
	{
		_inner.Close();
	}

	protected override void Dispose(bool disposing)
	{
		if (!disposing || _disposed)
		{
			return;
		}

		var canStore = CanStore;
		_disposed = true;
		try
		{
			if (canStore)
			{
				_persistSync(_payload);
			}
		}
		catch
		{
			// 缓存写入失败不影响查询结果。
		}
		finally
		{
			_inner.Dispose();
			base.Dispose(disposing);
		}
	}

	public override async ValueTask DisposeAsync()
	{
		if (_disposed)
		{
			return;
		}

		var canStore = CanStore;
		_disposed = true;
		try
		{
			if (canStore)
			{
				await _persist(_payload).ConfigureAwait(false);
			}
		}
		catch
		{
			// 缓存写入失败不影响查询结果。
		}
		finally
		{
			await _inner.DisposeAsync().ConfigureAwait(false);
			GC.SuppressFinalize(this);
		}
	}

	private void BeginResultSetIfNeeded()
	{
		if (_currentSet != null || !_recording || _setEnded)
		{
			return;
		}

		try
		{
			var fieldCount = _inner.FieldCount;
			if (fieldCount <= 0)
			{
				StopRecording();
				return;
			}

			var names = new string[fieldCount];
			var types = new Type[fieldCount];
			for (var index = 0; index < fieldCount; index++)
			{
				if (!IsProviderSpecificCompatible(_inner, index))
				{
					// provider 特有值无法在 replay reader 中无损重建，放弃缓存。
					StopRecording();
					return;
				}

				names[index] = _inner.GetName(index);
				types[index] = CachedQueryPayload.ResolveColumnType(_inner.GetFieldType(index));
			}

			_currentSet = new CachedResultSet(names, types);
		}
		catch
		{
			// 无法读取列元数据时放弃缓存，但继续正常读取。
			StopRecording();
		}
	}

	private bool ProviderSpecificValueMatches(int index, object standardValue)
	{
		try
		{
			var providerValue = _inner.GetProviderSpecificValue(index);
			if (providerValue is null)
			{
				return standardValue is null;
			}

			if (providerValue is DBNull)
			{
				return standardValue is null or DBNull;
			}

			if (providerValue.GetType() != standardValue.GetType())
			{
				return false;
			}

			if (providerValue is byte[] providerBytes && standardValue is byte[] standardBytes)
			{
				return providerBytes.AsSpan().SequenceEqual(standardBytes);
			}

			return Equals(providerValue, standardValue);
		}
		catch
		{
			// provider 未实现 provider-specific API 时按兼容处理。
			return true;
		}
	}

	private static bool IsProviderSpecificCompatible(DbDataReader reader, int index)
	{
		try
		{
			var providerType = reader.GetProviderSpecificFieldType(index);
			var standardType = reader.GetFieldType(index);
			return providerType == null || standardType == null || providerType == standardType;
		}
		catch
		{
			// provider 未实现 provider-specific API 时按兼容处理。
			return true;
		}
	}

	private void RecordRow()
	{
		if (!_recording || _currentSet == null)
		{
			return;
		}

		if (_maxRows > 0 && _rowCount >= _maxRows)
		{
			StopRecording();
			return;
		}

		object[] values;
		try
		{
			values = new object[_currentSet.Names.Length];
			_inner.GetValues(values);
		}
		catch
		{
			StopRecording();
			return;
		}

		var row = new object?[values.Length];
		for (var index = 0; index < values.Length; index++)
		{
			var value = values[index];
			if (value is DBNull)
			{
				row[index] = null;
				continue;
			}

			if (!CachedQueryPayload.TryGetTag(value, out _))
			{
				// 未知/复杂类型：放弃缓存，保持查询结果原样返回。
				StopRecording();
				return;
			}

			if (!ProviderSpecificValueMatches(index, value))
			{
				// provider 特有值与通用值不一致：replay 无法无损还原，放弃缓存。
				StopRecording();
				return;
			}

			row[index] = value;
			if (_currentSet.Types[index] == typeof(object) && value != null)
			{
				_currentSet.Types[index] = value.GetType();
			}
		}

		_currentSet.Rows.Add(row);
		_rowCount++;
	}

	private void CompleteResultSet()
	{
		if (_currentSet == null)
		{
			return;
		}

		if (!_recording)
		{
			_currentSet = null;
			return;
		}

		if (!_setEnded)
		{
			// 当前结果集未读完就进入下一个结果集：不缓存裁剪后的结果。
			StopRecording();
			return;
		}

		_payload.AddResultSet(_currentSet);
		_currentSet = null;
	}

	private void StopRecording()
	{
		_recording = false;
		_currentSet = null;
		_payload.Clear();
	}
}
