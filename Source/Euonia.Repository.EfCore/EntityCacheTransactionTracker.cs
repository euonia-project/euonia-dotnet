using System.Data.Common;
using System.Runtime.CompilerServices;

namespace Nerosoft.Euonia.Repository.EfCore;

/// <summary>
/// 记录事务内是否发生过写入，用于避免只读事务提交时无谓地失效查询缓存。
/// </summary>
internal static class EntityCacheTransactionTracker
{
	private static readonly ConditionalWeakTable<DbTransaction, object> Writes = new();
	private static readonly object Marker = new();

	public static void Mark(DbTransaction? transaction)
	{
		if (transaction != null)
		{
			Writes.AddOrUpdate(transaction, Marker);
		}
	}

	public static bool TryRemove(DbTransaction? transaction)
	{
		if (transaction == null)
		{
			return false;
		}

		var hadWrite = Writes.TryGetValue(transaction, out _);
		Writes.Remove(transaction);
		return hadWrite;
	}
}
