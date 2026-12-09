using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Nerosoft.Euonia.Repository.EfCore.Caching;

/// <summary>
/// 查询结果缓存的序列化负载，用于保存 <see cref="DbDataReader"/> 读取到的全部结果集。
/// </summary>
/// <remarks>
/// 采用自定义二进制格式保存列名、列类型与逐行值，避免 JSON 反序列化后数值类型退化为
/// <see cref="System.Text.Json.JsonElement"/> 而导致的 <c>GetFieldValue&lt;T&gt;</c> 转换失败。
/// </remarks>
internal sealed class CachedQueryPayload
{
	private const int MAGIC = 0x45514331; // "EQC1"
	private const byte VERSION = 1;

	private CachedQueryPayload(List<CachedResultSet> resultSets)
	{
		ResultSets = resultSets;
	}

	public IReadOnlyList<CachedResultSet> ResultSets { get; }

	public int RowCount => ResultSets.Sum(set => set.Rows.Count);

	/// <summary>
	/// 从 <see cref="DbDataReader"/> 读取全部数据（同步）。
	/// </summary>
	public static CachedQueryPayload Capture(DbDataReader reader)
	{
		ArgumentNullException.ThrowIfNull(reader);

		var sets = new List<CachedResultSet>();
		do
		{
			sets.Add(CaptureResultSet(reader));
		}
		while (reader.NextResult());

		return new CachedQueryPayload(sets);
	}

	/// <summary>
	/// 从 <see cref="DbDataReader"/> 读取全部数据（异步）。
	/// </summary>
	public static async Task<CachedQueryPayload> CaptureAsync(DbDataReader reader, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(reader);

		var sets = new List<CachedResultSet>();
		do
		{
			sets.Add(await CaptureResultSetAsync(reader, cancellationToken).ConfigureAwait(false));
		}
		while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false));

		return new CachedQueryPayload(sets);
	}

	private static CachedResultSet CaptureResultSet(DbDataReader reader)
	{
		var set = BuildResultSet(reader);
		while (reader.Read())
		{
			set.Rows.Add(ReadRow(reader));
		}

		return set;
	}

	private static async Task<CachedResultSet> CaptureResultSetAsync(DbDataReader reader, CancellationToken cancellationToken)
	{
		var set = BuildResultSet(reader);
		while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
		{
			set.Rows.Add(ReadRow(reader));
		}

		return set;
	}

	private static CachedResultSet BuildResultSet(DbDataReader reader)
	{
		var count = reader.FieldCount;
		var names = new string[count];
		var types = new Type[count];
		for (var index = 0; index < count; index++)
		{
			names[index] = reader.GetName(index);
			types[index] = ResolveFieldType(reader, index);
		}

		return new CachedResultSet(names, types);
	}

	private static Type ResolveFieldType(DbDataReader reader, int ordinal)
	{
		try
		{
			var type = reader.GetFieldType(ordinal);
			if (type != null && type != typeof(object))
			{
				return type;
			}
		}
		catch
		{
			// 部分提供程序可能对未知类型抛异常，退回运行时类型判定。
		}

		return typeof(object);
	}

	private static object?[] ReadRow(DbDataReader reader)
	{
		var values = new object[reader.FieldCount];
		reader.GetValues(values);

		var row = new object?[values.Length];
		for (var index = 0; index < values.Length; index++)
		{
			row[index] = values[index] is DBNull ? null : values[index];
		}

		return row;
	}

	/// <summary>
	/// 序列化为二进制负载。
	/// </summary>
	public byte[] Serialize()
	{
		using var stream = new MemoryStream();
		using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
		writer.Write(MAGIC);
		writer.Write(VERSION);
		writer.Write(ResultSets.Count);

		foreach (var set in ResultSets)
		{
			writer.Write(set.Names.Length);
			for (var index = 0; index < set.Names.Length; index++)
			{
				writer.Write(set.Names[index] ?? string.Empty);
				var type = set.Types[index] ?? typeof(object);
				writer.Write((byte)GetTypeTag(type));
				if (GetTypeTag(type) == ValueTag.Other)
				{
					writer.Write(type.AssemblyQualifiedName ?? type.FullName ?? type.Name);
				}
			}

			writer.Write(set.Rows.Count);
			foreach (var row in set.Rows)
			{
				for (var index = 0; index < set.Names.Length; index++)
				{
					WriteValue(writer, index < row.Length ? row[index] : null);
				}
			}
		}

		writer.Flush();
		return stream.ToArray();
	}

	/// <summary>
	/// 尝试从二进制负载反序列化。
	/// </summary>
	public static bool TryDeserialize(byte[]? data, out CachedQueryPayload? payload)
	{
		payload = null;
		if (data == null || data.Length == 0)
		{
			return false;
		}

		try
		{
			using var stream = new MemoryStream(data);
			using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: false);
			if (reader.ReadInt32() != MAGIC)
			{
				return false;
			}

			if (reader.ReadByte() != VERSION)
			{
				return false;
			}

			var setCount = reader.ReadInt32();
			var sets = new List<CachedResultSet>(setCount);
			for (var setIndex = 0; setIndex < setCount; setIndex++)
			{
				var columnCount = reader.ReadInt32();
				var names = new string[columnCount];
				var types = new Type[columnCount];
				for (var column = 0; column < columnCount; column++)
				{
					names[column] = reader.ReadString();
					var tag = (ValueTag)reader.ReadByte();
					types[column] = tag == ValueTag.Other
						? ResolveType(reader.ReadString()) ?? typeof(object)
						: GetClrType(tag);
				}

				var rowCount = reader.ReadInt32();
				var set = new CachedResultSet(names, types);
				for (var rowIndex = 0; rowIndex < rowCount; rowIndex++)
				{
					var row = new object?[columnCount];
					for (var column = 0; column < columnCount; column++)
					{
						row[column] = ReadValue(reader);
					}

					set.Rows.Add(row);
				}

				sets.Add(set);
			}

			payload = new CachedQueryPayload(sets);
			return true;
		}
		catch
		{
			payload = null;
			return false;
		}
	}

	private enum ValueTag : byte
	{
		Null = 0,
		Boolean,
		Byte,
		SByte,
		Int16,
		UInt16,
		Int32,
		UInt32,
		Int64,
		UInt64,
		Single,
		Double,
		Decimal,
		DateTime,
		DateTimeOffset,
		TimeSpan,
		Guid,
		String,
		ByteArray,
		Char,
		Other
	}

	private static ValueTag GetTypeTag(Type type)
	{
		if (type == typeof(bool)) return ValueTag.Boolean;
		if (type == typeof(byte)) return ValueTag.Byte;
		if (type == typeof(sbyte)) return ValueTag.SByte;
		if (type == typeof(short)) return ValueTag.Int16;
		if (type == typeof(ushort)) return ValueTag.UInt16;
		if (type == typeof(int)) return ValueTag.Int32;
		if (type == typeof(uint)) return ValueTag.UInt32;
		if (type == typeof(long)) return ValueTag.Int64;
		if (type == typeof(ulong)) return ValueTag.UInt64;
		if (type == typeof(float)) return ValueTag.Single;
		if (type == typeof(double)) return ValueTag.Double;
		if (type == typeof(decimal)) return ValueTag.Decimal;
		if (type == typeof(DateTime)) return ValueTag.DateTime;
		if (type == typeof(DateTimeOffset)) return ValueTag.DateTimeOffset;
		if (type == typeof(TimeSpan)) return ValueTag.TimeSpan;
		if (type == typeof(Guid)) return ValueTag.Guid;
		if (type == typeof(string)) return ValueTag.String;
		if (type == typeof(byte[])) return ValueTag.ByteArray;
		if (type == typeof(char)) return ValueTag.Char;
		return ValueTag.Other;
	}

	private static Type GetClrType(ValueTag tag)
	{
		return tag switch
		{
			ValueTag.Boolean => typeof(bool),
			ValueTag.Byte => typeof(byte),
			ValueTag.SByte => typeof(sbyte),
			ValueTag.Int16 => typeof(short),
			ValueTag.UInt16 => typeof(ushort),
			ValueTag.Int32 => typeof(int),
			ValueTag.UInt32 => typeof(uint),
			ValueTag.Int64 => typeof(long),
			ValueTag.UInt64 => typeof(ulong),
			ValueTag.Single => typeof(float),
			ValueTag.Double => typeof(double),
			ValueTag.Decimal => typeof(decimal),
			ValueTag.DateTime => typeof(DateTime),
			ValueTag.DateTimeOffset => typeof(DateTimeOffset),
			ValueTag.TimeSpan => typeof(TimeSpan),
			ValueTag.Guid => typeof(Guid),
			ValueTag.String => typeof(string),
			ValueTag.ByteArray => typeof(byte[]),
			ValueTag.Char => typeof(char),
			_ => typeof(object)
		};
	}

	private static void WriteValue(BinaryWriter writer, object? value)
	{
		if (value is null or DBNull)
		{
			writer.Write((byte)ValueTag.Null);
			return;
		}

		var type = value.GetType();
		var tag = GetTypeTag(type);
		writer.Write((byte)tag);
		switch (tag)
		{
			case ValueTag.Boolean:
				writer.Write((bool)value);
				break;
			case ValueTag.Byte:
				writer.Write((byte)value);
				break;
			case ValueTag.SByte:
				writer.Write((sbyte)value);
				break;
			case ValueTag.Int16:
				writer.Write((short)value);
				break;
			case ValueTag.UInt16:
				writer.Write((ushort)value);
				break;
			case ValueTag.Int32:
				writer.Write((int)value);
				break;
			case ValueTag.UInt32:
				writer.Write((uint)value);
				break;
			case ValueTag.Int64:
				writer.Write((long)value);
				break;
			case ValueTag.UInt64:
				writer.Write((ulong)value);
				break;
			case ValueTag.Single:
				writer.Write((float)value);
				break;
			case ValueTag.Double:
				writer.Write((double)value);
				break;
			case ValueTag.Decimal:
				writer.Write((decimal)value);
				break;
			case ValueTag.DateTime:
				var dateTime = (DateTime)value;
				writer.Write(dateTime.Ticks);
				writer.Write((byte)dateTime.Kind);
				break;
			case ValueTag.DateTimeOffset:
				var dateTimeOffset = (DateTimeOffset)value;
				writer.Write(dateTimeOffset.Ticks);
				writer.Write(dateTimeOffset.Offset.Ticks);
				break;
			case ValueTag.TimeSpan:
				writer.Write(((TimeSpan)value).Ticks);
				break;
			case ValueTag.Guid:
				writer.Write(((Guid)value).ToByteArray());
				break;
			case ValueTag.String:
				writer.Write((string)value);
				break;
			case ValueTag.ByteArray:
				var bytes = (byte[])value;
				writer.Write(bytes.Length);
				writer.Write(bytes);
				break;
			case ValueTag.Char:
				writer.Write((char)value);
				break;
			default:
				writer.Write(type.AssemblyQualifiedName ?? type.FullName ?? type.Name);
				writer.Write(TrySerializeOther(value, type));
				break;
		}
	}

	private static object? ReadValue(BinaryReader reader)
	{
		var tag = (ValueTag)reader.ReadByte();
		return tag switch
		{
			ValueTag.Null => null,
			ValueTag.Boolean => reader.ReadBoolean(),
			ValueTag.Byte => reader.ReadByte(),
			ValueTag.SByte => reader.ReadSByte(),
			ValueTag.Int16 => reader.ReadInt16(),
			ValueTag.UInt16 => reader.ReadUInt16(),
			ValueTag.Int32 => reader.ReadInt32(),
			ValueTag.UInt32 => reader.ReadUInt32(),
			ValueTag.Int64 => reader.ReadInt64(),
			ValueTag.UInt64 => reader.ReadUInt64(),
			ValueTag.Single => reader.ReadSingle(),
			ValueTag.Double => reader.ReadDouble(),
			ValueTag.Decimal => reader.ReadDecimal(),
			ValueTag.DateTime => new DateTime(reader.ReadInt64(), (DateTimeKind)reader.ReadByte()),
			ValueTag.DateTimeOffset => new DateTimeOffset(reader.ReadInt64(), TimeSpan.FromTicks(reader.ReadInt64())),
			ValueTag.TimeSpan => TimeSpan.FromTicks(reader.ReadInt64()),
			ValueTag.Guid => new Guid(reader.ReadBytes(16)),
			ValueTag.String => reader.ReadString(),
			ValueTag.ByteArray => reader.ReadBytes(reader.ReadInt32()),
			ValueTag.Char => reader.ReadChar(),
			_ => ReadOther(reader)
		};
	}

	private static string TrySerializeOther(object value, Type type)
	{
		try
		{
			return JsonSerializer.Serialize(value, type);
		}
		catch
		{
			return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
		}
	}

	private static Type? ResolveType(string typeName)
	{
		var type = Type.GetType(typeName, throwOnError: false);
		if (type != null)
		{
			return type;
		}

		var fullName = typeName.Split(',')[0].Trim();
		foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
		{
			type = assembly.GetType(fullName, throwOnError: false);
			if (type != null)
			{
				return type;
			}
		}

		return null;
	}

	private static object? ReadOther(BinaryReader reader)
	{
		var typeName = reader.ReadString();
		var text = reader.ReadString();
		var type = ResolveType(typeName);
		if (type == null || type == typeof(object))
		{
			return text;
		}

		if (type == typeof(string))
		{
			return text;
		}

		try
		{
			return JsonSerializer.Deserialize(text, type);
		}
		catch
		{
			try
			{
				return Convert.ChangeType(text, type, CultureInfo.InvariantCulture);
			}
			catch
			{
				return text;
			}
		}
	}
}

/// <summary>
/// 单个结果集的缓存表示。
/// </summary>
internal sealed class CachedResultSet
{
	public CachedResultSet(string[] names, Type[] types)
	{
		Names = names;
		Types = types;
	}

	public string[] Names { get; }

	public Type[] Types { get; }

	public List<object?[]> Rows { get; } = new();
}
