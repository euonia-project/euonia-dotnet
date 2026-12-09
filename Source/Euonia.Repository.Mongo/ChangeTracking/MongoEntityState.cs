namespace Nerosoft.Euonia.Repository.Mongo;

/// <summary>
/// 描述实体在 Mongo 变更跟踪器中的状态。
/// </summary>
internal enum MongoEntityState
{
	/// <summary>
	/// 实体未被跟踪。
	/// </summary>
	Detached,

	/// <summary>
	/// 实体已被跟踪，且与数据存储中的值一致。
	/// </summary>
	Unchanged,

	/// <summary>
	/// 实体已在跟踪器中登记为待插入。
	/// </summary>
	Added,

	/// <summary>
	/// 实体已在跟踪器中登记为待更新。
	/// </summary>
	Modified,

	/// <summary>
	/// 实体已在跟踪器中登记为待删除。
	/// </summary>
	Deleted
}
