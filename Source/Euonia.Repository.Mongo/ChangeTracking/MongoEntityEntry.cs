using MongoDB.Bson;

namespace Nerosoft.Euonia.Repository.Mongo;

/// <summary>
/// 表示一个被 Mongo 变更跟踪器跟踪的实体条目。
/// </summary>
internal sealed class MongoEntityEntry
{
	/// <summary>
	/// 初始化 <see cref="MongoEntityEntry"/> 的新实例。
	/// </summary>
	/// <param name="entity">被跟踪的实体实例。</param>
	/// <param name="state">实体的初始状态。</param>
	/// <param name="originalDocument">实体最近一次与数据存储同步时的 BSON 快照；没有快照时为 <see langword="null"/>。</param>
	internal MongoEntityEntry(object entity, MongoEntityState state, BsonDocument? originalDocument = null)
	{
		Entity = entity;
		EntityType = entity.GetType();
		State = state;
		OriginalDocument = originalDocument;
	}

	/// <summary>
	/// 获取被跟踪的实体实例。
	/// </summary>
	internal object Entity { get; }

	/// <summary>
	/// 获取被跟踪实体的运行时类型。
	/// </summary>
	internal Type EntityType { get; }

	/// <summary>
	/// 获取或设置实体当前的跟踪状态。
	/// </summary>
	internal MongoEntityState State { get; set; }

	/// <summary>
	/// 获取或设置实体最近一次与数据存储同步时的 BSON 快照。
	/// </summary>
	internal BsonDocument? OriginalDocument { get; set; }
}
