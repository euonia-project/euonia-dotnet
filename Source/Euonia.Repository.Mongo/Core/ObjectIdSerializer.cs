using System.ComponentModel;
using MongoDB.Bson.Serialization;

namespace Nerosoft.Euonia.Repository.Mongo;

/// <summary>
/// 用于将 <see cref="ObjectId"/> 序列化为 <see cref="string"/> 的类。
/// </summary>
public class ObjectIdSerializer : IBsonSerializer
{
    /// <summary>
    /// 初始化 <see cref="ObjectIdSerializer"/> 类的新实例。
    /// </summary>
    /// <param name="valueType">序列化器要处理的值的 CLR 类型。</param>
    public ObjectIdSerializer(Type valueType)
    {
        ValueType = valueType;
    }

    /// <inheritdoc />
    public object Deserialize(BsonDeserializationContext context, BsonDeserializationArgs args)
    {
        var objectId = context.Reader.ReadObjectId();
        if (ValueType == typeof(MongoDB.Bson.ObjectId))
        {
            return objectId;
        }

        if (ValueType == typeof(string))
        {
            return objectId.ToString();
        }

        if (ValueType == typeof(Guid))
        {
            // ObjectId 是 12 字节，无法无损还原 16 字节 Guid；Guid 键应使用 GuidSerializer。
            throw new NotSupportedException("ObjectId cannot be converted to Guid losslessly; use GuidSerializer for Guid keys.");
        }

        return Check.EnsureNotNull(TypeDescriptor.GetConverter(ValueType).ConvertFrom(objectId.ToString()), () => new InvalidOperationException($"无法转换 ObjectId 为 {ValueType}。"));
    }

    /// <inheritdoc />
    public void Serialize(BsonSerializationContext context, BsonSerializationArgs args, object value)
    {
        context.Writer.WriteObjectId(ToObjectId(value));
    }

    /// <summary>
    /// 将键值转换为 BSON <see cref="ObjectId"/>。
    /// </summary>
    /// <param name="value">键值。</param>
    /// <returns>对应的 <see cref="ObjectId"/>。</returns>
    /// <exception cref="NotSupportedException">当键值无法表示为 <see cref="ObjectId"/> 时抛出。</exception>
    /// <remarks>
    /// 与 <see cref="Deserialize"/> 互为逆操作：反序列化走 <c>ObjectId → 24 位十六进制字符串 → ValueType</c>，
    /// 因此可序列化的键类型必须能表示为 <see cref="ObjectId"/>（即 <see cref="ObjectId"/>、其字符串形式，
    /// 或 12 字节原始值）。
    /// <para>
    /// 此前该方法忽略传入的 <paramref name="value"/>，无条件写入 <c>MongoDB.Bson.ObjectId.Empty</c>，
    /// 导致同类型的每个文档 <c>_id</c> 都是全零——第二次插入即主键冲突，按 id 的读取也失去意义。
    /// 对无法表示的键类型现在会显式失败，而不是静默写入错误的标识符。
    /// </para>
    /// </remarks>
    private static MongoDB.Bson.ObjectId ToObjectId(object? value)
    {
        switch (value)
        {
            case null:
                return MongoDB.Bson.ObjectId.Empty;
            case MongoDB.Bson.ObjectId id:
                return id;
            case string text when MongoDB.Bson.ObjectId.TryParse(text, out var parsed):
                return parsed;
            case byte[] { Length: 12 } bytes:
                return new MongoDB.Bson.ObjectId(bytes);
        }

        throw new NotSupportedException(string.Format(Resources.IDS_KEY_NOT_REPRESENTABLE_AS_OBJECT_ID, value, value.GetType()));
    }

    /// <inheritdoc />
    public Type ValueType { get; }
}

/// <summary>
/// 用于将 <see cref="ObjectId"/> 序列化为 <see cref="string"/> 的类。
/// </summary>
/// <typeparam name="T">要序列化为 <see cref="ObjectId"/>（或从其反序列化）的键类型。</typeparam>
public class ObjectIdSerializer<T> : ObjectIdSerializer, IBsonSerializer<T>
{
	/// <inheritdoc />
	public ObjectIdSerializer()
        : base(typeof(T))
    {
    }

	/// <inheritdoc />
	public new T Deserialize(BsonDeserializationContext context, BsonDeserializationArgs args)
    {
        return (T)base.Deserialize(context, args);
    }

	/// <inheritdoc />
	public void Serialize(BsonSerializationContext context, BsonSerializationArgs args, T value)
    {
		ArgumentNullException.ThrowIfNull(value);
        // null 由基类 ToObjectId 映射为 ObjectId.Empty（保持可空键字段序列化语义）。
        base.Serialize(context, args, value);
    }
}