using System.Data.Common;
using System.Globalization;
using System.Text;

namespace Nerosoft.Euonia.Repository.EfCore.Caching;

/// <summary>
/// 查询结果缓存的序列化负载，用于保存 <see cref="DbDataReader"/> 读取到的全部结果集。
/// </summary>
/// <remarks>
/// 只接受已知的标量类型；未知类型（provider 私有类型、复杂对象等）会让查询放弃缓存，
/// 避免反序列化时把数据变成错误类型，也避免从缓存内容驱动任意类型解析。
/// </remarks>
internal sealed class CachedQueryPayload
{
	private const int MAGIC = 0x45514332; // "EQC2"
	private const byte VERSION = 3;

	private readonly List<CachedResultSet> _resultSets = new();

	public IReadOnlyList<CachedResultSet> ResultSets => _resultSets;

	public int RowCount
	{
		get
		{
			var count = 0;
			foreach (var set in _resultSets)
			{
				count += set.Rows.Count;
			}

			return count;
		}
	}

	internal void AddResultSet(CachedResultSet resultSet)
	{
		_resultSets.Add(resultSet);
	}

	internal void Clear()
	{
		_resultSets.Clear();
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
		writer.Write(_resultSets.Count);

		foreach (var set in _resultSets)
		{
			writer.Write(set.Names.Length);
			for (var index = 0; index < set.Names.Length; index++)
			{
				writer.Write(set.Names[index] ?? string.Empty);
				writer.Write((byte)GetTag(set.Types[index] ?? typeof(object)));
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
			if (reader.ReadInt32() != MAGIC || reader.ReadByte() != VERSION)
			{
				return false;
			}

			var setCount = reader.ReadInt32();
			var result = new CachedQueryPayload();
			for (var setIndex = 0; setIndex < setCount; setIndex++)
			{
				var columnCount = reader.ReadInt32();
				var names = new string[columnCount];
				var types = new Type[columnCount];
				for (var column = 0; column < columnCount; column++)
				{
					names[column] = reader.ReadString();
					var tag = (ValueTag)reader.ReadByte();
					if (!TryGetClrType(tag, out var type))
					{
						return false;
					}

					types[column] = type;
				}

				var rowCount = reader.ReadInt32();
				var set = new CachedResultSet(names, types);
				for (var rowIndex = 0; rowIndex < rowCount; rowIndex++)
				{
					var row = new object?[columnCount];
					for (var column = 0; column < columnCount; column++)
					{
						if (!TryReadValue(reader, out row[column]))
						{
							return false;
						}
					}

					set.Rows.Add(row);
				}

				result.AddResultSet(set);
			}

			payload = result;
			return true;
		}
		catch
		{
			payload = null;
			return false;
		}
	}

	internal static bool TryGetTag(object? value, out ValueTag tag)
	{
		if (value is null or DBNull)
		{
			tag = ValueTag.Null;
			return true;
		}

		tag = GetTag(value.GetType());
		return tag is not (ValueTag.Unsupported or ValueTag.Object);
	}

	internal static Type ResolveColumnType(Type providerType)
	{
		return GetTag(providerType) == ValueTag.Unsupported ? typeof(object) : providerType;
	}

	private static ValueTag GetTag(Type type)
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
		if (type == typeof(DateOnly)) return ValueTag.DateOnly;
		if (type == typeof(TimeOnly)) return ValueTag.TimeOnly;
		if (type == typeof(object)) return ValueTag.Object;
		return ValueTag.Unsupported;
	}

	private static bool TryGetClrType(ValueTag tag, out Type type)
	{
		switch (tag)
		{
			case ValueTag.Null: type = typeof(object); return true;
			case ValueTag.Boolean: type = typeof(bool); return true;
			case ValueTag.Byte: type = typeof(byte); return true;
			case ValueTag.SByte: type = typeof(sbyte); return true;
			case ValueTag.Int16: type = typeof(short); return true;
			case ValueTag.UInt16: type = typeof(ushort); return true;
			case ValueTag.Int32: type = typeof(int); return true;
			case ValueTag.UInt32: type = typeof(uint); return true;
			case ValueTag.Int64: type = typeof(long); return true;
			case ValueTag.UInt64: type = typeof(ulong); return true;
			case ValueTag.Single: type = typeof(float); return true;
			case ValueTag.Double: type = typeof(double); return true;
			case ValueTag.Decimal: type = typeof(decimal); return true;
			case ValueTag.DateTime: type = typeof(DateTime); return true;
			case ValueTag.DateTimeOffset: type = typeof(DateTimeOffset); return true;
			case ValueTag.TimeSpan: type = typeof(TimeSpan); return true;
			case ValueTag.Guid: type = typeof(Guid); return true;
			case ValueTag.String: type = typeof(string); return true;
			case ValueTag.ByteArray: type = typeof(byte[]); return true;
			case ValueTag.Char: type = typeof(char); return true;
			case ValueTag.DateOnly: type = typeof(DateOnly); return true;
			case ValueTag.TimeOnly: type = typeof(TimeOnly); return true;
			case ValueTag.Object: type = typeof(object); return true;
			default: type = typeof(object); return false;
		}
	}

	private static void WriteValue(BinaryWriter writer, object? value)
	{
		if (value is null or DBNull)
		{
			writer.Write((byte)ValueTag.Null);
			return;
		}

		var tag = GetTag(value.GetType());
		if (tag == ValueTag.Unsupported)
		{
			throw new NotSupportedException($"Unsupported cache value type '{value.GetType()}'.");
		}

		writer.Write((byte)tag);
		switch (tag)
		{
			case ValueTag.Boolean: writer.Write((bool)value); break;
			case ValueTag.Byte: writer.Write((byte)value); break;
			case ValueTag.SByte: writer.Write((sbyte)value); break;
			case ValueTag.Int16: writer.Write((short)value); break;
			case ValueTag.UInt16: writer.Write((ushort)value); break;
			case ValueTag.Int32: writer.Write((int)value); break;
			case ValueTag.UInt32: writer.Write((uint)value); break;
			case ValueTag.Int64: writer.Write((long)value); break;
			case ValueTag.UInt64: writer.Write((ulong)value); break;
			case ValueTag.Single: writer.Write((float)value); break;
			case ValueTag.Double: writer.Write((double)value); break;
			case ValueTag.Decimal: writer.Write((decimal)value); break;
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
			case ValueTag.TimeSpan: writer.Write(((TimeSpan)value).Ticks); break;
			case ValueTag.Guid: writer.Write(((Guid)value).ToByteArray()); break;
			case ValueTag.String: writer.Write((string)value); break;
			case ValueTag.ByteArray:
				var bytes = (byte[])value;
				writer.Write(bytes.Length);
				writer.Write(bytes);
				break;
			case ValueTag.Char: writer.Write((char)value); break;
			case ValueTag.DateOnly: writer.Write(((DateOnly)value).DayNumber); break;
			case ValueTag.TimeOnly: writer.Write(((TimeOnly)value).Ticks); break;
			default: throw new NotSupportedException();
		}
	}

	private static bool TryReadValue(BinaryReader reader, out object? value)
	{
		var tag = (ValueTag)reader.ReadByte();
		switch (tag)
		{
			case ValueTag.Null: value = null; return true;
			case ValueTag.Boolean: value = reader.ReadBoolean(); return true;
			case ValueTag.Byte: value = reader.ReadByte(); return true;
			case ValueTag.SByte: value = reader.ReadSByte(); return true;
			case ValueTag.Int16: value = reader.ReadInt16(); return true;
			case ValueTag.UInt16: value = reader.ReadUInt16(); return true;
			case ValueTag.Int32: value = reader.ReadInt32(); return true;
			case ValueTag.UInt32: value = reader.ReadUInt32(); return true;
			case ValueTag.Int64: value = reader.ReadInt64(); return true;
			case ValueTag.UInt64: value = reader.ReadUInt64(); return true;
			case ValueTag.Single: value = reader.ReadSingle(); return true;
			case ValueTag.Double: value = reader.ReadDouble(); return true;
			case ValueTag.Decimal: value = reader.ReadDecimal(); return true;
			case ValueTag.DateTime: value = new DateTime(reader.ReadInt64(), (DateTimeKind)reader.ReadByte()); return true;
			case ValueTag.DateTimeOffset: value = new DateTimeOffset(reader.ReadInt64(), TimeSpan.FromTicks(reader.ReadInt64())); return true;
			case ValueTag.TimeSpan: value = TimeSpan.FromTicks(reader.ReadInt64()); return true;
			case ValueTag.Guid: value = new Guid(reader.ReadBytes(16)); return true;
			case ValueTag.String: value = reader.ReadString(); return true;
			case ValueTag.ByteArray: value = reader.ReadBytes(reader.ReadInt32()); return true;
			case ValueTag.Char: value = reader.ReadChar(); return true;
			case ValueTag.DateOnly: value = DateOnly.FromDayNumber(reader.ReadInt32()); return true;
			case ValueTag.TimeOnly: value = new TimeOnly(reader.ReadInt64()); return true;
			default: value = null; return false;
		}
	}

	internal enum ValueTag : byte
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
		DateOnly,
		TimeOnly,
		Object,
		Unsupported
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
