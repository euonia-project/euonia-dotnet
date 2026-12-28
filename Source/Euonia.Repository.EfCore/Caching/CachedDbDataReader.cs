using System.ComponentModel;
using System.Data;
using System.Data.Common;
using System.Globalization;

namespace Nerosoft.Euonia.Repository.EfCore.Caching;

/// <summary>
/// 基于 <see cref="CachedQueryPayload"/> 重放的只读 <see cref="DbDataReader"/>。
/// </summary>
internal sealed class CachedDbDataReader : DbDataReader
{
	private readonly CachedQueryPayload _payload;
	private readonly Dictionary<string, int> _ordinals = new(StringComparer.OrdinalIgnoreCase);
	private int _setIndex;
	private int _rowIndex = -1;
	private bool _closed;

	public CachedDbDataReader(CachedQueryPayload payload)
	{
		_payload = Check.EnsureNotNull(payload, nameof(payload));
		ResetOrdinals();
	}

	private CachedResultSet? CurrentSet => _setIndex < _payload.ResultSets.Count ? _payload.ResultSets[_setIndex] : null;

	private object?[]? CurrentRow
	{
		get
		{
			var set = CurrentSet;
			if (set == null || _rowIndex < 0 || _rowIndex >= set.Rows.Count)
			{
				return null;
			}

			return set.Rows[_rowIndex];
		}
	}

	public override int Depth => 0;

	public override int FieldCount => CurrentSet?.Names.Length ?? 0;

	public override bool HasRows => CurrentSet?.Rows.Count > 0;

	public override bool IsClosed => _closed;

	public override int RecordsAffected => -1;

	public override int VisibleFieldCount => FieldCount;

	public override object this[int ordinal] => GetValue(ordinal);

	public override object this[string name] => GetValue(GetOrdinal(name));

	public override bool Read()
	{
		ThrowIfClosed();
		var set = CurrentSet;
		if (set == null)
		{
			return false;
		}

		if (_rowIndex + 1 >= set.Rows.Count)
		{
			_rowIndex = set.Rows.Count;
			return false;
		}

		_rowIndex++;
		return true;
	}

	public override Task<bool> ReadAsync(CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return Task.FromResult(Read());
	}

	public override bool NextResult()
	{
		ThrowIfClosed();
		if (_setIndex + 1 >= _payload.ResultSets.Count)
		{
			_setIndex = _payload.ResultSets.Count;
			_rowIndex = -1;
			return false;
		}

		_setIndex++;
		_rowIndex = -1;
		ResetOrdinals();
		return true;
	}

	public override Task<bool> NextResultAsync(CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return Task.FromResult(NextResult());
	}

	public override string GetName(int ordinal) => GetCurrentSet().Names[ordinal];

	public override int GetOrdinal(string name)
	{
		if (_ordinals.TryGetValue(name, out var ordinal))
		{
			return ordinal;
		}

		throw new IndexOutOfRangeException(name);
	}

	public override string GetDataTypeName(int ordinal) => GetFieldType(ordinal).Name;

	public override Type GetFieldType(int ordinal)
	{
		var set = GetCurrentSet();
		var type = set.Types[ordinal];
		if (type == typeof(object))
		{
			// 列类型未知时，用首个非空值的运行时类型兜底，并缓存结果避免重复扫描。
			foreach (var row in set.Rows)
			{
				if (ordinal < row.Length && row[ordinal] is { } value)
				{
					type = value.GetType();
					set.Types[ordinal] = type;
					break;
				}
			}
		}

		return type;
	}

	public override object GetValue(int ordinal)
	{
		var row = Check.EnsureNotNull(CurrentRow, () => new InvalidOperationException(Resources.IDS_NO_CURRENT_ROW));
		return ordinal < row.Length && row[ordinal] is { } value ? value : DBNull.Value;
	}

	public override int GetValues(object[] values)
	{
		ArgumentNullException.ThrowIfNull(values);
		var count = Math.Min(values.Length, FieldCount);
		for (var index = 0; index < count; index++)
		{
			values[index] = GetValue(index);
		}

		return count;
	}

	public override bool IsDBNull(int ordinal) => GetValue(ordinal) is DBNull;

	public override Task<bool> IsDBNullAsync(int ordinal, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return Task.FromResult(IsDBNull(ordinal));
	}

	public override T GetFieldValue<T>(int ordinal)
	{
		var value = GetValue(ordinal);
		if (value is T typed)
		{
			return typed;
		}

		if (value is DBNull)
		{
			throw new InvalidCastException(string.Format(Resources.IDS_COLUMN_CONTAINS_NULL, ordinal));
		}

		return ConvertValue<T>(value, ordinal);
	}

	public override Task<T> GetFieldValueAsync<T>(int ordinal, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return Task.FromResult(GetFieldValue<T>(ordinal));
	}

	public override bool GetBoolean(int ordinal)
	{
		var value = GetFieldValue<object>(ordinal);
		if (value is string text)
		{
			if (text == "0") return false;
			if (text == "1") return true;
			return bool.Parse(text);
		}

		return Convert.ToBoolean(value, CultureInfo.InvariantCulture);
	}

	public override byte GetByte(int ordinal) => Convert.ToByte(GetFieldValue<object>(ordinal), CultureInfo.InvariantCulture);

	public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length)
	{
		var value = GetValue(ordinal);
		var bytes = value switch
		{
			byte[] data => data,
			string text => Encoding.UTF8.GetBytes(text),
			_ => throw new InvalidCastException(string.Format(Resources.IDS_COLUMN_NOT_BINARY, ordinal))
		};

		if (buffer == null)
		{
			return bytes.Length;
		}

		var available = Math.Max(0, bytes.Length - (int)dataOffset);
		var count = Math.Min(length, available);
		Array.Copy(bytes, dataOffset, buffer, bufferOffset, count);
		return count;
	}

	public override char GetChar(int ordinal)
	{
		var value = GetValue(ordinal);
		if (value is char c)
		{
			return c;
		}

		if (value is string text && text.Length > 0)
		{
			return text[0];
		}

		return Convert.ToChar(value, CultureInfo.InvariantCulture);
	}

	public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length)
	{
		var text = GetString(ordinal);
		if (buffer == null)
		{
			return text.Length;
		}

		var available = Math.Max(0, text.Length - (int)dataOffset);
		var count = Math.Min(length, available);
		text.CopyTo((int)dataOffset, buffer, bufferOffset, count);
		return count;
	}

	public override DateTime GetDateTime(int ordinal) => GetFieldValue<DateTime>(ordinal);

	public override decimal GetDecimal(int ordinal) => Convert.ToDecimal(GetFieldValue<object>(ordinal), CultureInfo.InvariantCulture);

	public override double GetDouble(int ordinal) => Convert.ToDouble(GetFieldValue<object>(ordinal), CultureInfo.InvariantCulture);

	public override float GetFloat(int ordinal) => Convert.ToSingle(GetFieldValue<object>(ordinal), CultureInfo.InvariantCulture);

	public override Guid GetGuid(int ordinal)
	{
		var value = GetValue(ordinal);
		return value switch
		{
			Guid guid => guid,
			byte[] bytes => new Guid(bytes),
			string text => Guid.Parse(text),
			_ => ConvertValue<Guid>(value, ordinal)
		};
	}

	public override short GetInt16(int ordinal) => Convert.ToInt16(GetFieldValue<object>(ordinal), CultureInfo.InvariantCulture);

	public override int GetInt32(int ordinal) => Convert.ToInt32(GetFieldValue<object>(ordinal), CultureInfo.InvariantCulture);

	public override long GetInt64(int ordinal) => Convert.ToInt64(GetFieldValue<object>(ordinal), CultureInfo.InvariantCulture);

	public override string GetString(int ordinal) => Convert.ToString(GetValue(ordinal), CultureInfo.InvariantCulture) ?? string.Empty;

	private static T ConvertValue<T>(object? value, int ordinal)
	{
		if (value is null or DBNull)
		{
			throw new InvalidCastException(string.Format(Resources.IDS_COLUMN_CONTAINS_NULL, ordinal));
		}

		var target = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
		try
		{
			if (target.IsEnum)
			{
				return value is string enumText
					? (T)Enum.Parse(target, enumText, ignoreCase: true)
					: (T)Enum.ToObject(target, value);
			}

			if (target == typeof(DateTime) && value is DateTimeOffset dateTimeOffset)
			{
				return (T)(object)dateTimeOffset.DateTime;
			}

			if (target == typeof(DateTimeOffset) && value is DateTime dateTime)
			{
				return (T)(object)new DateTimeOffset(dateTime);
			}

			if (value is string text)
			{
				if (target == typeof(Guid)) return (T)(object)Guid.Parse(text);
				if (target == typeof(DateTime)) return (T)(object)DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
				if (target == typeof(DateTimeOffset)) return (T)(object)DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
				if (target == typeof(DateOnly)) return (T)(object)DateOnly.Parse(text, CultureInfo.InvariantCulture);
				if (target == typeof(TimeOnly)) return (T)(object)TimeOnly.Parse(text, CultureInfo.InvariantCulture);
				if (target == typeof(byte[])) return (T)(object)Encoding.UTF8.GetBytes(text);
				if (target.IsEnum) return (T)Enum.Parse(target, text, ignoreCase: true);
				if (target == typeof(char)) return (T)(object)text[0];
			}

			if (target == typeof(string))
			{
				return (T)(object)Convert.ToString(value, CultureInfo.InvariantCulture)!;
			}

			var converter = TypeDescriptor.GetConverter(target);
			if (converter.CanConvertFrom(value.GetType()))
			{
				var converted = converter.ConvertFrom(null, CultureInfo.InvariantCulture, value);
				if (converted is null)
				{
					if (default(T) is null)
					{
						return default!;
					}

					throw new InvalidCastException(string.Format(Resources.IDS_COLUMN_CONVERSION_FAILED, ordinal, typeof(T)));
				}

				return (T)converted;
			}

			return (T)Convert.ChangeType(value, target, CultureInfo.InvariantCulture);
		}
		catch (Exception exception) when (exception is not InvalidCastException)
		{
			throw new InvalidCastException(string.Format(Resources.IDS_COLUMN_CONVERSION_FROM_TYPE_FAILED, ordinal, value.GetType(), typeof(T)), exception);
		}
	}

	public override object GetProviderSpecificValue(int ordinal) => GetValue(ordinal);

	public override int GetProviderSpecificValues(object[] values) => GetValues(values);

	public override Type GetProviderSpecificFieldType(int ordinal) => GetFieldType(ordinal);

	public override DataTable? GetSchemaTable()
	{
		var set = CurrentSet;
		if (set == null)
		{
			return null;
		}

		var table = new DataTable();
		table.Columns.Add("ColumnName", typeof(string));
		table.Columns.Add("ColumnOrdinal", typeof(int));
		table.Columns.Add("ColumnSize", typeof(int));
		table.Columns.Add("NumericPrecision", typeof(short));
		table.Columns.Add("NumericScale", typeof(short));
		table.Columns.Add("DataType", typeof(Type));
		table.Columns.Add("ProviderType", typeof(int));
		table.Columns.Add("IsLong", typeof(bool));
		table.Columns.Add("AllowDBNull", typeof(bool));
		table.Columns.Add("IsReadOnly", typeof(bool));
		table.Columns.Add("IsRowVersion", typeof(bool));
		table.Columns.Add("IsUnique", typeof(bool));
		table.Columns.Add("IsKey", typeof(bool));
		table.Columns.Add("IsAutoIncrement", typeof(bool));

		for (var ordinal = 0; ordinal < set.Names.Length; ordinal++)
		{
			var row = table.NewRow();
			row["ColumnName"] = set.Names[ordinal];
			row["ColumnOrdinal"] = ordinal;
			row["ColumnSize"] = -1;
			row["NumericPrecision"] = (short)0;
			row["NumericScale"] = (short)0;
			row["DataType"] = GetFieldType(ordinal);
			row["ProviderType"] = 0;
			row["IsLong"] = false;
			row["AllowDBNull"] = true;
			row["IsReadOnly"] = true;
			row["IsRowVersion"] = false;
			row["IsUnique"] = false;
			row["IsKey"] = false;
			row["IsAutoIncrement"] = false;
			table.Rows.Add(row);
		}

		return table;
	}

	public override Stream GetStream(int ordinal)
	{
		return GetValue(ordinal) switch
		{
			byte[] bytes => new MemoryStream(bytes, writable: false),
			string text => new MemoryStream(Encoding.UTF8.GetBytes(text), writable: false),
			_ => throw new NotSupportedException(string.Format(Resources.IDS_COLUMN_NOT_BINARY, ordinal))
		};
	}

	public override TextReader GetTextReader(int ordinal) => new StringReader(GetString(ordinal));

	public override IEnumerator GetEnumerator() => new DbEnumerator(this, closeReader: false);

	public override void Close()
	{
		_closed = true;
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			Close();
		}

		base.Dispose(disposing);
	}

	private CachedResultSet GetCurrentSet()
	{
		ThrowIfClosed();
		return Check.EnsureNotNull(CurrentSet, () => new InvalidOperationException(Resources.IDS_NO_RESULT_SET));
	}

	private void ThrowIfClosed()
	{
		if (_closed)
		{
			throw new InvalidOperationException(Resources.IDS_DATA_READER_CLOSED);
		}
	}

	private void ResetOrdinals()
	{
		_ordinals.Clear();
		var set = CurrentSet;
		if (set == null)
		{
			return;
		}

		for (var index = 0; index < set.Names.Length; index++)
		{
			_ordinals[set.Names[index]] = index;
		}
	}

}
