using System.Collections.Concurrent;
using System.Data.Common;
using System.Runtime.CompilerServices;

namespace Nerosoft.Euonia.Repository.EfCore;

/// <summary>
/// 记录事务内发生过写入的实体类型，用于提交后再次失效实体缓存与查询缓存。
/// </summary>
/// <remarks>
/// 保存发生在提交前：此时实体缓存已被移除，但并发读取者可能在提交前读到旧的已提交数据并重新写入缓存。
/// 提交后按类型递增版本，才能保证这类旧数据不会再被读到。
/// </remarks>
internal static class EntityCacheTransactionTracker
{
	private static readonly ConditionalWeakTable<DbTransaction, ConcurrentDictionary<Type, byte>> Writes = new();

	/// <summary>
	/// 标记事务内发生过写入，并可选地记录受影响的实体类型。
	/// </summary>
	/// <param name="transaction">当前数据库事务。</param>
	/// <param name="entityTypes">受影响的实体类型；为 <c>null</c> 时仅记录“发生过写入”。</param>
	public static void Mark(DbTransaction? transaction, IEnumerable<Type>? entityTypes = null)
	{
		if (transaction == null)
		{
			return;
		}

		var types = Writes.GetOrCreateValue(transaction);
		if (entityTypes == null)
		{
			return;
		}

		foreach (var type in entityTypes)
		{
			if (type != null)
			{
				types.TryAdd(type, 0);
			}
		}
	}

	/// <summary>
	/// 移除并返回事务内记录的实体类型。
	/// </summary>
	/// <param name="transaction">当前数据库事务。</param>
	/// <returns>
	/// 事务内发生过写入时返回受影响类型（可能为空集合，表示类型未知）；
	/// 未发生过写入时返回 <c>null</c>。
	/// </returns>
	public static IReadOnlyCollection<Type>? TryRemove(DbTransaction? transaction)
	{
		if (transaction == null || !Writes.TryGetValue(transaction, out var types))
		{
			return null;
		}

		Writes.Remove(transaction);
		return types.Keys.ToArray();
	}
}
