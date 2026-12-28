namespace Nerosoft.Euonia.Bus;

/// <summary>
/// 收件箱（Inbox）持久化存储接口。
/// </summary>
/// <remarks>
/// 调用方（消息消费端）在执行业务处理前将已接收消息插入收件箱存储实现去重，
/// 处理完成或失败后更新对应处理程序记录。实现应提供持久化能力；内存实现仅用于开发与参考。
/// </remarks>
public interface IInboxStore
{
	/// <summary>
	/// 将一条已接收消息及其涉及的处理程序列表插入收件箱存储。
	/// </summary>
	/// <param name="channel">消息通道名称。</param>
	/// <param name="message">消息信封。</param>
	/// <param name="handlers">该消息需要执行的处理程序类型名称列表。</param>
	/// <returns>插入成功返回 <c>true</c>；当消息已存在（重复）时返回 <c>false</c>。</returns>
	/// <exception cref="ArgumentNullException">当 <paramref name="message"/> 或 <paramref name="handlers"/> 为 <c>null</c> 时抛出。</exception>
	bool Insert(string channel, IMessageEnvelope message, IReadOnlyList<string> handlers)
	{
		ArgumentNullException.ThrowIfNull(message);
		ArgumentNullException.ThrowIfNull(handlers);

		var entry = new InboxEntry
		{
			MessageId = message.MessageId,
			Channel = channel,
			MessageType = message.Payload?.GetType().FullName ?? string.Empty,
			Content = message,
			CreatedAt = DateTime.Now,
		};

		foreach (var handlerName in handlers)
		{
			entry.AddHandler(handlerName);
		}

		return Insert(entry);
	}

	/// <summary>
	/// 将指定的收件箱条目插入存储。
	/// </summary>
	/// <param name="entry">要插入的收件箱条目。</param>
	/// <returns>插入成功返回 <c>true</c>；当消息已存在（重复）时返回 <c>false</c>。</returns>
	bool Insert(InboxEntry entry);

	/// <summary>
	/// 将指定消息在指定处理程序上的执行状态标记为成功。
	/// </summary>
	/// <param name="messageId">消息标识符。</param>
	/// <param name="handler">处理程序类型名称。</param>
	void MarkAsSuccess(string messageId, string handler);

	/// <summary>
	/// 将指定消息在指定处理程序上的执行状态标记为失败。
	/// </summary>
	/// <param name="messageId">消息标识符。</param>
	/// <param name="handler">处理程序类型名称。</param>
	/// <param name="errorMessage">失败原因的描述信息。</param>
	void MarkAsFailed(string messageId, string handler, string errorMessage);

	/// <summary>
	/// 将指定消息在指定处理程序上的执行状态标记为已转入死信队列。
	/// </summary>
	/// <remarks>
	/// 这是一个**终态**：标记后该记录不应再被 <see cref="GetFailedMessages"/> 返回，
	/// 否则后台调度器会每轮重复扫描一条永远不会成功的记录。
	/// <para>
	/// 必须通过本方法持久化终态，而不是去修改 <see cref="GetFailedMessages"/> 返回的对象：
	/// 那只是存储的快照，对它的修改在持久化实现（数据库 / 远程存储）中会丢失。
	/// </para>
	/// </remarks>
	/// <param name="messageId">消息标识符。</param>
	/// <param name="handler">处理程序类型名称。</param>
	/// <param name="errorMessage">导致转入死信的最后一次错误信息。</param>
	void MarkAsDeadLettered(string messageId, string handler, string errorMessage);

	/// <summary>
	/// 根据消息标识符获取收件箱条目；未找到时返回 <c>null</c>。
	/// </summary>
	/// <param name="messageId">消息标识符。</param>
	/// <returns>对应的收件箱条目；未找到时返回 <c>null</c>。</returns>
	InboxEntry? Get(string messageId);

	/// <summary>
	/// 获取收件箱条目并写入缓存。
	/// </summary>
	/// <remarks>
	/// 优先从当前存储实例的缓存读取；缓存未命中时调用 <see cref="Get"/> 并将结果缓存。
	/// 缓存按存储实例隔离，不同实例之间互不影响。
	/// </remarks>
	/// <param name="messageId">消息标识符。</param>
	/// <returns>对应的收件箱条目；未找到时返回 <c>null</c>。</returns>
	/// <exception cref="ArgumentException">当 <paramref name="messageId"/> 为 <c>null</c> 或空白时抛出。</exception>
	InboxEntry? GetAndCache(string messageId)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
		return StoreEntryCache<IInboxStore, InboxEntry>.GetOrAdd(this, messageId, Get);
	}

	/// <summary>
	/// 清空当前存储实例的收件箱条目缓存。
	/// </summary>
	void ClearCache()
	{
		StoreEntryCache<IInboxStore, InboxEntry>.Clear(this);
	}

	/// <summary>
	/// 获取所有执行失败且等待重试的处理程序记录，供后台调度器重试。
	/// </summary>
	/// <returns>失败的处理程序记录集合。</returns>
	/// <remarks>
	/// 不应返回已转入死信（<see cref="InboxHandlerStatus.DeadLettered"/>）或正在交接至死信存储
	/// （<see cref="InboxHandlerStatus.DeadLetterHandoffPending"/>）的记录，否则会被当作普通失败反复重试。
	/// </remarks>
	IReadOnlyList<InboxHandler> GetFailedMessages();

	/// <summary>
	/// 续订指定处理程序的处理租约。
	/// </summary>
	/// <remarks>
	/// 处理程序开始执行时以及执行期间周期性调用，把 <see cref="InboxHandler.LeaseExpiresAt"/> 推迟到 <paramref name="leaseExpiresAt"/>。
	/// 仅当 <paramref name="fence"/> 与当前代数一致时生效，已失去处理权的持有者无法续租他人的租约。
	/// 默认实现为空操作（兼容自定义存储，此时不会进行遗留回收）；持久化实现应覆写。
	/// </remarks>
	/// <param name="messageId">消息标识符。</param>
	/// <param name="handler">处理程序类型名称。</param>
	/// <param name="fence">认领时取得的处理权代数。</param>
	/// <param name="leaseExpiresAt">新的租约到期时间（本地时间）。</param>
	void RenewLease(string messageId, string handler, long fence, DateTime leaseExpiresAt)
	{
	}

	/// <summary>
	/// 带处理权代数地把处理程序标记为成功；代数不匹配时不写入并返回 <c>false</c>。
	/// </summary>
	/// <remarks>
	/// 默认实现忽略代数并转调 <see cref="MarkAsSuccess(string, string)"/>，因此不提供防护；持久化实现应覆写。
	/// </remarks>
	bool MarkAsSuccess(string messageId, string handler, long fence)
	{
		MarkAsSuccess(messageId, handler);
		return true;
	}

	/// <summary>
	/// 带处理权代数地把处理程序标记为失败；代数不匹配时不写入并返回 <c>false</c>。
	/// </summary>
	/// <remarks>
	/// 默认实现忽略代数并转调 <see cref="MarkAsFailed(string, string, string)"/>，因此不提供防护；持久化实现应覆写。
	/// </remarks>
	bool MarkAsFailed(string messageId, string handler, long fence, string errorMessage)
	{
		MarkAsFailed(messageId, handler, errorMessage);
		return true;
	}

	/// <summary>
	/// 原子地认领指定处理程序的处理权：仅当记录为 <see cref="InboxHandlerStatus.Failed"/>，或为租约已过期的 <see cref="InboxHandlerStatus.Pending"/> 时，
	/// 将其转为带有新租约的 Pending 并返回 <c>true</c>。
	/// </summary>
	/// <remarks>
	/// 多个实例可能同时读取同一条失败记录，重试前必须通过本方法取得处理权，只有认领成功的一方才能执行处理程序。
	/// 检查与状态转换必须在存储内以原子方式完成（如条件更新、事务或行锁）。
	/// 默认实现抛出 <see cref="NotSupportedException"/>（fail closed）：未提供原子认领的存储不能参与重试。
	/// </remarks>
	/// <param name="messageId">消息标识符。</param>
	/// <param name="handler">处理程序类型名称。</param>
	/// <param name="now">当前时间（本地时间），用于判断租约是否已过期。</param>
	/// <param name="leaseExpiresAt">认领成功后的租约到期时间（本地时间）。</param>
	/// <param name="maxRetryAttempts">最大重试次数；小于等于 0 表示不限制。已超出上限的记录不可认领，必须交由死信流程处理。</param>
	/// <param name="fence">认领成功时返回新的处理权代数，之后续租与写入必须使用该代数。</param>
	/// <returns>认领成功返回 <c>true</c>；记录不存在、已被其他实例持有、已终结或已超出重试上限时返回 <c>false</c>。</returns>
	bool TryAcquireLease(string messageId, string handler, DateTime now, DateTime leaseExpiresAt, int maxRetryAttempts, out long fence)
	{
		throw new NotSupportedException(string.Format(Resources.IDS_INBOX_STORE_ATOMIC_LEASE_NOT_SUPPORTED, GetType().FullName, nameof(IAtomicInboxStore)));
	}

	/// <summary>
	/// 仅当记录仍为 <see cref="InboxHandlerStatus.Failed"/> 时，原子地将其转入死信。
	/// </summary>
	/// <remarks>
	/// 调度器依据快照判断是否转入死信，而快照可能已过期：记录可能已被其他实例认领为 Pending，此时不得覆盖其活跃状态。
	/// 默认实现抛出 <see cref="NotSupportedException"/>（fail closed），持久化实现必须覆写为条件更新。
	/// </remarks>
	/// <param name="messageId">消息标识符。</param>
	/// <param name="handler">处理程序类型名称。</param>
	/// <param name="errorMessage">转入死信的原因。</param>
	/// <returns>转换成功返回 <c>true</c>；记录已不再是 Failed 时返回 <c>false</c>。</returns>
	bool TryMarkAsDeadLettered(string messageId, string handler, string errorMessage)
	{
		throw new NotSupportedException(string.Format(Resources.IDS_INBOX_STORE_CONDITIONAL_DEAD_LETTER_NOT_SUPPORTED, GetType().FullName, nameof(IAtomicInboxStore)));
	}

	/// <summary>
	/// 原子地把 Failed 记录认领为待死信交接状态，防止它被其他工作者重试。
	/// </summary>
	/// <remarks>
	/// 死信存储与收件箱通常不能共享事务。先持久化此中间状态，再向死信存储幂等写入；
	/// 进程中断后可通过 <see cref="GetDeadLetterHandoffMessages"/> 恢复交接。
	/// 默认实现抛出 <see cref="NotSupportedException"/>。
	/// </remarks>
	bool TryBeginDeadLetterHandoff(string messageId, string handler, string errorMessage)
	{
		throw new NotSupportedException(string.Format(Resources.IDS_INBOX_STORE_ATOMIC_DEAD_LETTER_HANDOFF_NOT_SUPPORTED, GetType().FullName));
	}

	/// <summary>
	/// 获取等待写入死信存储的收件箱处理记录。
	/// </summary>
	/// <remarks>原子收件箱实现必须覆写，以便调度器恢复中断的死信交接。</remarks>
	IReadOnlyList<InboxHandler> GetDeadLetterHandoffMessages()
	{
		throw new NotSupportedException(string.Format(Resources.IDS_INBOX_STORE_DEAD_LETTER_HANDOFF_RECOVERY_NOT_SUPPORTED, GetType().FullName));
	}

	/// <summary>
	/// 在死信已持久化后，原子地将待交接记录标记为终态 DeadLettered。
	/// </summary>
	/// <remarks>只有仍处于 <see cref="InboxHandlerStatus.DeadLetterHandoffPending"/> 的记录才能完成。</remarks>
	bool TryCompleteDeadLetterHandoff(string messageId, string handler)
	{
		throw new NotSupportedException(string.Format(Resources.IDS_INBOX_STORE_ATOMIC_DEAD_LETTER_HANDOFF_NOT_SUPPORTED, GetType().FullName));
	}

	/// <summary>
	/// 原子地把租约已过期的 Pending 处理程序记录回收为 <see cref="InboxHandlerStatus.Failed"/>，使其进入正常重试流程。
	/// </summary>
	/// <remarks>
	/// 检查租约与状态转换必须原子完成：若在检查后、转换前租约被续订，回收必须失败，从而不会中断仍在运行的处理。
	/// 默认实现抛出 <see cref="NotSupportedException"/>（fail closed）。
	/// </remarks>
	/// <param name="messageId">消息标识符。</param>
	/// <param name="handler">处理程序类型名称。</param>
	/// <param name="now">当前时间（本地时间），用于判断租约是否已过期。</param>
	/// <param name="errorMessage">回收时记录的原因。</param>
	/// <returns>回收成功返回 <c>true</c>；租约仍有效或状态已变化时返回 <c>false</c>。</returns>
	bool TryReclaim(string messageId, string handler, DateTime now, string errorMessage) => throw new NotSupportedException(string.Format(Resources.IDS_INBOX_STORE_TRYRECLAIM_REQUIRES_ATOMIC, nameof(TryReclaim), nameof(IAtomicInboxStore)));

	/// <summary>
	/// 获取租约已过期（早于 <paramref name="cutoff"/>）且仍处于 <see cref="InboxHandlerStatus.Pending"/> 的处理程序记录。
	/// </summary>
	/// <param name="cutoff">租约到期时间早于该值的记录视为遗留（通常为当前时间）。</param>
	/// <returns>遗留的待处理记录集合。</returns>
	/// <remarks>
	/// 进程在处理程序执行期间崩溃时，租约停止续期并最终过期，记录会停留在 Pending：重复投递因去重被丢弃，
	/// 调度器又只扫描 Failed。调度器据此把这些记录标记为失败后进入正常重试流程。
	/// 仍在运行的处理程序会持续续租，因此不会被误回收。没有租约的记录不会被回收。
	/// 默认实现返回空集合（兼容自定义存储）；持久化实现应覆写。
	/// </remarks>
	IReadOnlyList<InboxHandler> GetPendingMessages(DateTime cutoff) => [];

	/// <summary>
	/// 清理早于 <paramref name="cutoff"/> 且已终结（全部处理程序记录均为
	/// <see cref="InboxHandlerStatus.Success"/> 或 <see cref="InboxHandlerStatus.DeadLettered"/>）的条目。
	/// </summary>
	/// <remarks>
	/// 仅当条目内所有处理器均已成功或完成死信交接后才可清理；处于待死信交接状态的记录必须保留以支持崩溃恢复。
	/// 默认实现为空操作，因此既有实现无需改动即可继续工作。
	/// 持久化实现应真正删除记录，避免存储无界增长。
	/// <paramref name="cutoff"/> 与 <see cref="InboxEntry.CreatedAt"/> 均为本地时间。
	/// </remarks>
	/// <param name="cutoff">清理截止时间（本地时间）；早于该时间的已终结条目将被移除。</param>
	void Cleanup(DateTime cutoff)
	{
	}
}
