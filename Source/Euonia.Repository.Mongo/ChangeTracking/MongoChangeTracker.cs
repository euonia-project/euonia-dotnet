using MongoDB.Bson;

namespace Nerosoft.Euonia.Repository.Mongo;

/// <summary>
/// 跟踪 MongoDB 上下文中被登记插入、修改或删除的实体，并在保存时按顺序生成写入操作。
/// </summary>
/// <remarks>
/// <para>
/// 变更跟踪以实体实例的引用相等性识别同一个对象；从查询结果登记的实体额外保留 BSON 快照，
/// 保存前通过比较快照与当前序列化结果来发现属性被直接修改的情况。
/// </para>
/// <para>
/// 该类型不是线程安全的公开契约，所有入口都在内部锁下执行，供作用域内的数据上下文独占使用。
/// </para>
/// </remarks>
internal sealed class MongoChangeTracker
{
	private readonly object _syncRoot = new();
	private readonly Dictionary<object, MongoEntityEntry> _entries = new(ReferenceEqualityComparer.Instance);
	private readonly List<MongoEntityEntry> _orderedEntries = new();

	/// <summary>
	/// 获取当前被跟踪的条目快照。
	/// </summary>
	internal IReadOnlyList<MongoEntityEntry> Entries
	{
		get
		{
			lock (_syncRoot)
			{
				return _orderedEntries.ToArray();
			}
		}
	}

	/// <summary>
	/// 将实体登记为待插入。
	/// </summary>
	/// <param name="entity">要插入的实体。</param>
	/// <returns>对应的跟踪条目。</returns>
	/// <exception cref="ArgumentNullException"><paramref name="entity"/> 为 <see langword="null"/> 时抛出。</exception>
	internal MongoEntityEntry TrackAdded(object entity)
	{
		return Track(entity, MongoEntityState.Added);
	}

	/// <summary>
	/// 将实体登记为待更新。
	/// </summary>
	/// <param name="entity">要更新的实体。</param>
	/// <returns>对应的跟踪条目。</returns>
	/// <exception cref="ArgumentNullException"><paramref name="entity"/> 为 <see langword="null"/> 时抛出。</exception>
	internal MongoEntityEntry TrackModified(object entity)
	{
		return Track(entity, MongoEntityState.Modified);
	}

	/// <summary>
	/// 将实体登记为待删除。
	/// </summary>
	/// <param name="entity">要删除的实体。</param>
	/// <returns>对应的跟踪条目。</returns>
	/// <exception cref="ArgumentNullException"><paramref name="entity"/> 为 <see langword="null"/> 时抛出。</exception>
	internal MongoEntityEntry TrackDeleted(object entity)
	{
		return Track(entity, MongoEntityState.Deleted);
	}

	/// <summary>
	/// 将从查询结果读取的实体登记为未修改，并记录其 BSON 快照用于后续变更检测。
	/// </summary>
	/// <param name="entity">从数据存储读取的实体。</param>
	/// <exception cref="ArgumentNullException"><paramref name="entity"/> 为 <see langword="null"/> 时抛出。</exception>
	/// <remarks>已进入新增、修改或删除状态的实体不会被该调用降级为未修改。</remarks>
	internal void TrackUnchanged(object entity)
	{
		ArgumentNullException.ThrowIfNull(entity);

		lock (_syncRoot)
		{
			if (_entries.TryGetValue(entity, out var existing))
			{
				if (existing.OriginalDocument is null)
				{
					existing.OriginalDocument = Serialize(entity);
				}

				return;
			}

			Add(new MongoEntityEntry(entity, MongoEntityState.Unchanged, Serialize(entity)));
		}
	}

	/// <summary>
	/// 比较已跟踪实体的 BSON 快照与当前值，更新其状态。
	/// </summary>
	/// <returns>当前所有被跟踪条目的快照，按登记顺序排列。</returns>
	/// <remarks>
	/// 状态为 <see cref="MongoEntityState.Unchanged"/> 但内容已变化的条目会升级为
	/// <see cref="MongoEntityState.Modified"/>；内容恢复为快照值的修改条目会回退为未修改。
	/// </remarks>
	internal IReadOnlyList<MongoEntityEntry> DetectChanges()
	{
		lock (_syncRoot)
		{
			foreach (var entry in _orderedEntries)
			{
				if (entry.State is not (MongoEntityState.Unchanged or MongoEntityState.Modified))
				{
					continue;
				}

				var current = Serialize(entry.Entity);
				var isUnchanged = entry.OriginalDocument is not null && entry.OriginalDocument.Equals(current);

				if (entry.State == MongoEntityState.Unchanged && !isUnchanged)
				{
					entry.State = MongoEntityState.Modified;
				}
				else if (entry.State == MongoEntityState.Modified && isUnchanged)
				{
					entry.State = MongoEntityState.Unchanged;
				}
			}

			return _orderedEntries.ToArray();
		}
	}

	/// <summary>
	/// 在单个条目成功写入数据存储后更新跟踪状态。
	/// </summary>
	/// <param name="entry">已成功写入的条目。</param>
	/// <remarks>新增与修改的条目转为未修改并刷新快照；删除的条目从跟踪器中移除。</remarks>
	internal void AcceptChanges(MongoEntityEntry entry)
	{
		lock (_syncRoot)
		{
			switch (entry.State)
			{
				case MongoEntityState.Added:
				case MongoEntityState.Modified:
					entry.State = MongoEntityState.Unchanged;
					entry.OriginalDocument = Serialize(entry.Entity);
					break;
				case MongoEntityState.Deleted:
					Remove(entry);
					break;
			}
		}
	}

	/// <summary>
	/// 清空所有跟踪条目与快照。
	/// </summary>
	internal void Clear()
	{
		lock (_syncRoot)
		{
			_entries.Clear();
			_orderedEntries.Clear();
		}
	}

	/// <summary>
	/// 按实体的运行时类型序列化，避免以 <see cref="object"/> 为标称类型时丢失自定义类映射。
	/// </summary>
	/// <param name="entity">要序列化的实体。</param>
	/// <returns>实体的 BSON 文档表示。</returns>
	private static BsonDocument Serialize(object entity)
	{
		return entity.ToBsonDocument(entity.GetType());
	}

	private MongoEntityEntry Track(object entity, MongoEntityState state)
	{
		ArgumentNullException.ThrowIfNull(entity);

		lock (_syncRoot)
		{
			if (_entries.TryGetValue(entity, out var entry))
			{
				var merged = Merge(entry.State, state);
				if (merged == MongoEntityState.Detached)
				{
					Remove(entry);
				}
				else
				{
					entry.State = merged;
				}

				return entry;
			}

			entry = new MongoEntityEntry(entity, state);
			Add(entry);
			return entry;
		}
	}

	private void Add(MongoEntityEntry entry)
	{
		_entries.Add(entry.Entity, entry);
		_orderedEntries.Add(entry);
	}

	private void Remove(MongoEntityEntry entry)
	{
		_entries.Remove(entry.Entity);
		_orderedEntries.Remove(entry);
	}

	/// <summary>
	/// 合并同一实体上先后登记的两种状态。
	/// </summary>
	/// <param name="current">已记录的状态。</param>
	/// <param name="incoming">新登记的状态。</param>
	/// <returns>合并后的状态；返回 <see cref="MongoEntityState.Detached"/> 表示该实体不应再被写入。</returns>
	private static MongoEntityState Merge(MongoEntityState current, MongoEntityState incoming)
	{
		return (current, incoming) switch
		{
			// 新增后又被删除：从未提交到数据存储，直接丢弃即可。
			(MongoEntityState.Added, MongoEntityState.Deleted) => MongoEntityState.Detached,
			// 新增后的修改仍然只需一次插入。
			(MongoEntityState.Added, MongoEntityState.Modified) => MongoEntityState.Added,
			// 已登记删除的实体又被重新保存：按已存在实体更新处理。
			(MongoEntityState.Deleted, MongoEntityState.Added) => MongoEntityState.Modified,
			(MongoEntityState.Deleted, MongoEntityState.Modified) => MongoEntityState.Modified,
			_ => incoming
		};
	}
}
