using System.Collections.Concurrent;

namespace Nerosoft.Euonia.Bus;

/// <summary>
/// 基于内存 <see cref="ConcurrentDictionary{TKey, TValue}"/> 的收件箱（Inbox）存储实现，仅用于开发与参考。
/// </summary>
/// <remarks>
/// 数据仅保存在当前进程内，进程重启后丢失。生产环境请使用数据库等持久化实现。
/// </remarks>
public class InMemoryInboxStore : IAtomicInboxStore
{
	private readonly ConcurrentDictionary<string, InboxEntry> _entries = new();

	/// <summary>
	/// 保护租约相关的条件状态转换，使认领、回收与续订之间互相可见且不交错。
	/// </summary>
	private readonly object _sync = new();

	/// <inheritdoc/>
	public bool Insert(InboxEntry entry)
	{
		ArgumentNullException.ThrowIfNull(entry);
		return _entries.TryAdd(entry.MessageId, entry);
	}

	/// <inheritdoc/>
	public InboxEntry? Get(string messageId)
	{
		return _entries.GetValueOrDefault(messageId);
	}

	/// <inheritdoc/>
	public void MarkAsSuccess(string messageId, string handler)
	{
		var entry = Get(messageId);
		var item = entry?.GetHandler(handler);
		if (item != null)
		{
			item.MarkAsSuccess();
		}
	}

	/// <inheritdoc/>
	public void MarkAsFailed(string messageId, string handler, string errorMessage)
	{
		var entry = Get(messageId);
		var item = entry?.GetHandler(handler);
		if (item != null)
		{
			item.MarkAsFailed(errorMessage);
		}
	}

	/// <inheritdoc/>
	public void RenewLease(string messageId, string handler, long fence, DateTime leaseExpiresAt)
	{
		lock (_sync)
		{
			var item = Get(messageId)?.GetHandler(handler);
			if (item is { Status: InboxHandlerStatus.Pending } && item.Fence == fence)
			{
				item.LeaseExpiresAt = leaseExpiresAt;
			}
		}
	}

	/// <inheritdoc/>
	public bool MarkAsSuccess(string messageId, string handler, long fence)
	{
		lock (_sync)
		{
			var item = Get(messageId)?.GetHandler(handler);
			if (item == null || item.Fence != fence)
			{
				return false;
			}

			item.MarkAsSuccess();
			return true;
		}
	}

	/// <inheritdoc/>
	public bool MarkAsFailed(string messageId, string handler, long fence, string errorMessage)
	{
		lock (_sync)
		{
			var item = Get(messageId)?.GetHandler(handler);
			if (item == null || item.Fence != fence)
			{
				return false;
			}

			item.MarkAsFailed(errorMessage);
			return true;
		}
	}

	/// <inheritdoc/>
	public bool TryAcquireLease(string messageId, string handler, DateTime now, DateTime leaseExpiresAt, int maxRetryAttempts, out long fence)
	{
		lock (_sync)
		{
			fence = 0;
			var item = Get(messageId)?.GetHandler(handler);
			if (item == null)
			{
				return false;
			}

			var claimable = item.Status == InboxHandlerStatus.Failed
			                || (item.Status == InboxHandlerStatus.Pending && item.LeaseExpiresAt is { } expiresAt && expiresAt < now);
			if (!claimable)
			{
				return false;
			}

			// 重试上限与认领在同一把锁内检查：超限的记录不能再被执行，必须转入死信。
			if (maxRetryAttempts > 0 && item.RetryAttempts > maxRetryAttempts)
			{
				return false;
			}

			item.Status = InboxHandlerStatus.Pending;
			item.LeaseExpiresAt = leaseExpiresAt;
			fence = ++item.Fence;
			return true;
		}
	}

	/// <inheritdoc/>
	public bool TryMarkAsDeadLettered(string messageId, string handler, string errorMessage)
	{
		lock (_sync)
		{
			var item = Get(messageId)?.GetHandler(handler);
			if (item is not { Status: InboxHandlerStatus.Failed })
			{
				return false;
			}

			item.MarkAsDeadLettered(errorMessage);
			return true;
		}
	}

	/// <inheritdoc/>
	public bool TryBeginDeadLetterHandoff(string messageId, string handler, string errorMessage)
	{
		lock (_sync)
		{
			var item = Get(messageId)?.GetHandler(handler);
			if (item is not { Status: InboxHandlerStatus.Failed })
			{
				return false;
			}

			item.MarkAsDeadLetterHandoffPending(errorMessage);
			return true;
		}
	}

	/// <inheritdoc/>
	public IReadOnlyList<InboxHandler> GetDeadLetterHandoffMessages()
	{
		return _entries.Values
		               .SelectMany(entry => entry.Handlers)
		               .Where(handler => handler.Status == InboxHandlerStatus.DeadLetterHandoffPending)
		               .ToList();
	}

	/// <inheritdoc/>
	public bool TryCompleteDeadLetterHandoff(string messageId, string handler)
	{
		lock (_sync)
		{
			var item = Get(messageId)?.GetHandler(handler);
			if (item is not { Status: InboxHandlerStatus.DeadLetterHandoffPending })
			{
				return false;
			}

			item.MarkAsDeadLettered(item.Error ?? string.Empty);
			return true;
		}
	}

	/// <inheritdoc/>
	public bool TryReclaim(string messageId, string handler, DateTime now, string errorMessage)
	{
		lock (_sync)
		{
			var item = Get(messageId)?.GetHandler(handler);
			if (item is not { Status: InboxHandlerStatus.Pending } || item.LeaseExpiresAt is not { } expiresAt || expiresAt >= now)
			{
				return false;
			}

			item.MarkAsFailed(errorMessage);
			// 回收即转移处理权：原持有者的代数随之失效。
			item.Fence++;
			return true;
		}
	}

	/// <inheritdoc/>
	public void MarkAsDeadLettered(string messageId, string handler, string errorMessage)
	{
		var entry = Get(messageId);
		var item = entry?.GetHandler(handler);
		if (item != null)
		{
			item.MarkAsDeadLettered(errorMessage);
		}
	}

	/// <inheritdoc/>
	public IReadOnlyList<InboxHandler> GetFailedMessages()
	{
		return _entries.Values
		               .SelectMany(entry => entry.Handlers)
		               .Where(handler => handler.Status == InboxHandlerStatus.Failed)
		               .ToList();
	}

	/// <inheritdoc/>
	public IReadOnlyList<InboxHandler> GetPendingMessages(DateTime cutoff)
	{
		return _entries.Values
		               .SelectMany(entry => entry.Handlers)
		               .Where(handler => handler.Status == InboxHandlerStatus.Pending && handler.LeaseExpiresAt is { } expiresAt && expiresAt < cutoff)
		               .ToList();
	}

	/// <inheritdoc/>
	public void Cleanup(DateTime cutoff)
	{
		// 只清理已终结的条目：Pending / Failed / DeadLetterHandoffPending 都必须保留，以免丢失处理或交接中的消息。
		foreach (var entry in _entries.Values)
		{
			if (entry.CreatedAt >= cutoff)
			{
				continue;
			}

			if (entry.Handlers.All(handler => handler.Status is InboxHandlerStatus.Success or InboxHandlerStatus.DeadLettered))
			{
				_entries.TryRemove(entry.MessageId, out _);
			}
		}
	}
}
