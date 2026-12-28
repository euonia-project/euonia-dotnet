using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;

namespace Nerosoft.Euonia.Repository.Mongo;

/// <summary>
/// 模型构建器。
/// </summary>
public class ModelBuilder
{
    /// <summary>
    /// 获取或设置模型配置完成时的回调，用于将类型与配置登记到模型配置容器。
    /// </summary>
    internal Action<Type, ModelProfile>? OnConfigure { get; set; }

    /// <summary>
    /// 为指定模型类型设置配置操作。
    /// </summary>
    /// <param name="buildAction">用于配置指定模型类型的委托。</param>
    /// <typeparam name="T">要配置的模型类型。</typeparam>
    /// <returns>当前构建器实例，以支持链式调用。</returns>
    public ModelBuilder For<T>(Action<ModelProfile<T>> buildAction)
        where T : class
    {
        var profile = new ModelProfile<T>();
        buildAction(profile);
        OnConfigure?.Invoke(typeof(T), profile);

        var mapAction = profile.MapAction ?? DefaultMapAction;
        if (BsonClassMap.IsClassMapRegistered(typeof(T)))
        {
            // 已有映射通常是驱动在类型首次序列化时自动建立的（此时映射已冻结），无法再应用 profile。
            // 直接跳过会让 KeyName / IdGenerator / 属性映射等配置静默失效，因此显式失败并给出可操作提示。
            var hasExplicitConfiguration = profile.MapAction != null
                                           || !string.IsNullOrEmpty(profile.KeyName)
                                           || profile.KeyType != null
                                           || profile.IdGenerator != null
                                           || !profile.AutoMapProperty
                                           || profile.Properties.Count > 0;
            if (hasExplicitConfiguration)
            {
                throw new InvalidOperationException(
                    $"A BSON class map for '{typeof(T).FullName}' is already registered before this model profile was applied. " +
                    "Explicit key/generator/property mappings would be silently ignored; configure the entity before its first use or remove the duplicate profile.");
            }

            return this;
        }

        BsonClassMap.RegisterClassMap(mapAction);

        return this;

        void DefaultMapAction(BsonClassMap<T> map)
        {
            if (profile.AutoMapProperty)
            {
                map.AutoMap();
            }

            map.SetIgnoreExtraElements(true);
            if (!string.IsNullOrEmpty(profile.KeyName))
            {
                var type = profile.KeyType ?? Check.EnsureNotNull(typeof(T).GetProperty(profile.KeyName)?.PropertyType, () => new InvalidOperationException($"无法解析模型 {typeof(T)} 的主键类型。"));
                var memberMap = map.MapIdProperty(profile.KeyName);
                if (type == typeof(Guid))
                {
                    // ObjectId 只有 12 字节，无法无损表示 16 字节的 Guid；Guid 键必须使用 BSON Guid 序列化。
                    memberMap.SetSerializer(new GuidSerializer(GuidRepresentation.Standard));
                }
                else
                {
                    memberMap.SetSerializer(new ObjectIdSerializer(type));
                }

                if (profile.IdGenerator != null)
                {
                    memberMap.SetIdGenerator(profile.IdGenerator);
                }
            }

            foreach (var (name, property) in profile.Properties)
            {
                var member = map.MapProperty(name);
                if (!string.IsNullOrEmpty(property.ElementName))
                {
                    member.SetElementName(property.ElementName);
                }
                if (property.IsRequired.HasValue)
                {
                    member.SetIsRequired(property.IsRequired.Value);
                }
                if (property.ValueGenerator != null)
                {
                    member.SetDefaultValue(property.ValueGenerator.Generate);
                }
            }
        }
    }
}