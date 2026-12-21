using Nerosoft.Euonia.Bus.Tests.Consistency;

namespace Nerosoft.Euonia.Bus.Tests;

/// <summary>
/// 针对 <see cref="InboxEntry"/> 与 <see cref="IInboxStore"/>（含默认方法）的测试。
/// </summary>
public class InboxStoreTests
{
	private static IMessageEnvelope CreateEnvelope(string messageId = "inbox-1")
	{
		return TestMessages.Envelope(new TestMessages.OrderPlacedEvent { OrderId = "orders/1" }, "test.events", messageId);
	}

	/// <summary>
	/// 验证插入消息时为每个处理器名称创建一个处于 <see cref="InboxHandlerStatus.Pending"/> 状态的处理记录。
	/// </summary>
	[Fact]
	public void Insert_WithHandlers_AddsPendingHandlerForEachName()
	{
		IInboxStore store = new InMemoryInboxStore();
		var message = CreateEnvelope();

		var inserted = store.Insert("test.events", message, ["handler-a", "handler-b"]);

		Assert.True(inserted);
		var entry = store.Get(message.MessageId);
		Assert.NotNull(entry);
		Assert.Equal(message.MessageId, entry.MessageId);
		Assert.Equal("test.events", entry.Channel);
		Assert.Equal(typeof(TestMessages.OrderPlacedEvent).FullName, entry.MessageType);
		Assert.Same(message, entry.Content);
		Assert.Equal(2, entry.Handlers.Count);
		Assert.All(entry.Handlers, handler =>
		{
			Assert.Equal(message.MessageId, handler.MessageId);
			Assert.Equal(InboxHandlerStatus.Pending, handler.Status);
			Assert.Equal(0, handler.RetryAttempts);
		});
		Assert.Equal(["handler-a", "handler-b"], entry.Handlers.Select(handler => handler.Name));
	}

	/// <summary>
	/// 验证重复插入相同消息标识时返回 <c>false</c>，保持首次写入的条目。
	/// </summary>
	[Fact]
	public void Insert_DuplicateMessageId_ReturnsFalse()
	{
		IInboxStore store = new InMemoryInboxStore();
		var message = CreateEnvelope("duplicate-1");

		Assert.True(store.Insert("test.events", message, ["handler-a"]));
		Assert.False(store.Insert("test.events", message, ["handler-a"]));
	}

	/// <summary>
	/// 验证标记成功后仅目标处理器变为 <see cref="InboxHandlerStatus.Success"/>，其他处理器仍保持待处理。
	/// </summary>
	[Fact]
	public void MarkAsSuccess_UpdatesHandlerStatus()
	{
		IInboxStore store = new InMemoryInboxStore();
		var message = CreateEnvelope();

		store.Insert("test.events", message, ["handler-a", "handler-b"]);
		store.MarkAsSuccess(message.MessageId, "handler-a");

		var handlerA = store.Get(message.MessageId)!.GetHandler("handler-a")!;
		var handlerB = store.Get(message.MessageId)!.GetHandler("handler-b")!;

		Assert.Equal(InboxHandlerStatus.Success, handlerA.Status);
		Assert.Equal(InboxHandlerStatus.Pending, handlerB.Status);
		Assert.DoesNotContain(handlerA, store.GetFailedMessages());
		Assert.DoesNotContain(handlerB, store.GetFailedMessages());
	}

	/// <summary>
	/// 验证尚未标记失败的待处理处理器不会出现在失败消息集合中，避免被重复执行。
	/// </summary>
	[Fact]
	public void GetFailedMessages_ExcludesPendingInFlightHandlers()
	{
		IInboxStore store = new InMemoryInboxStore();
		var message = CreateEnvelope("inflight-1");

		store.Insert("test.events", message, ["handler-a"]);

		// 尚未标记失败（仍在执行中/未被调度器接管）的记录不应被返回，避免重复执行破坏去重。
		Assert.Empty(store.GetFailedMessages());
	}

	/// <summary>
	/// 验证标记失败后处理器转为 <see cref="InboxHandlerStatus.Failed"/>、累加重试次数并记入失败消息集合。
	/// </summary>
	[Fact]
	public void MarkAsFailed_UpdatesStatusAndIsIncludedInFailedMessages()
	{
		IInboxStore store = new InMemoryInboxStore();
		var message = CreateEnvelope();

		store.Insert("test.events", message, ["handler-a"]);
		store.MarkAsFailed(message.MessageId, "handler-a", "handler threw");

		var handler = store.Get(message.MessageId)!.GetHandler("handler-a")!;
		Assert.Equal(InboxHandlerStatus.Failed, handler.Status);
		Assert.Equal(1, handler.RetryAttempts);
		Assert.Equal("handler threw", handler.Error);

		var failed = Assert.Single(store.GetFailedMessages());
		Assert.Same(handler, failed);
	}

	/// <summary>
	/// 验证第二次读取命中缓存不再回查底层存储，清空缓存后重新回查。
	/// </summary>
	[Fact]
	public void GetAndCache_ReturnsCachedEntryOnSecondCall()
	{
		var counter = new CountingInboxStore();
		IInboxStore store = counter;
		var message = CreateEnvelope("cache-1");

		store.Insert("test.events", message, ["handler-a"]);
		var first = store.GetAndCache("cache-1");
		var second = store.GetAndCache("cache-1");

		Assert.NotNull(first);
		Assert.Same(first, second);
		// 第二次应命中缓存，不再回查底层存储。
		Assert.Equal(1, counter.GetCallCount);

		store.ClearCache();
		store.GetAndCache("cache-1");
		Assert.Equal(2, counter.GetCallCount);
	}

	/// <summary>
	/// 回归测试：缓存曾以接口上的 <c>static</c> 字段实现，导致进程内所有存储实例共享同一份缓存，
	/// 且仅以消息标识符为键，不同数据库 / 租户 / 并行测试之间会互相读到对方的条目。
	/// </summary>
	[Fact]
	public void GetAndCache_DoesNotLeakAcrossStoreInstances()
	{
		IInboxStore populated = new CountingInboxStore();
		IInboxStore empty = new CountingInboxStore();

		populated.Insert("test.events", CreateEnvelope("shared-id"), ["handler-a"]);

		Assert.NotNull(populated.GetAndCache("shared-id"));

		// empty 中并不存在该消息；若缓存跨实例共享，此处会错误地返回 populated 的条目。
		Assert.Null(empty.GetAndCache("shared-id"));
	}

	/// <summary>
	/// 验证消息标识不存在时返回 <c>null</c>。
	/// </summary>
	[Fact]
	public void GetAndCache_WithMissingMessageId_ReturnsNull()
	{
		IInboxStore store = new InMemoryInboxStore();
		Assert.Null(store.GetAndCache("missing"));
	}

	/// <summary>
	/// 验证对不存在的条目标记成功或失败均为空操作，不产生失败记录。
	/// </summary>
	[Fact]
	public void InMemoryInboxStore_MarkWithoutEntry_IsNoOp()
	{
		IInboxStore store = new InMemoryInboxStore();
		store.MarkAsSuccess("missing", "handler-a");
		store.MarkAsFailed("missing", "handler-a", "error");
		Assert.Empty(store.GetFailedMessages());
	}

	/// <summary>
	/// 统计 <see cref="IInboxStore.Get"/> 调用次数的存储替身，用于观察缓存是否真正生效。
	/// </summary>
	/// <remarks>
	/// 直接实现接口而非继承 <see cref="InMemoryInboxStore"/>：<c>GetAndCache</c> 是默认接口方法，
	/// 通过接口槽位调用 <c>Get</c>，因此只能通过接口实现来拦截计数。
	/// </remarks>
	private sealed class CountingInboxStore : IInboxStore
	{
		private readonly Dictionary<string, InboxEntry> _entries = [];

		public int GetCallCount { get; private set; }

		public bool Insert(InboxEntry entry)
		{
			return _entries.TryAdd(entry.MessageId, entry);
		}

		public InboxEntry Get(string messageId)
		{
			GetCallCount++;
			return _entries.GetValueOrDefault(messageId)!;
		}

		public void MarkAsSuccess(string messageId, string handler)
		{
		}

		public void MarkAsFailed(string messageId, string handler, string errorMessage)
		{
		}

		public void MarkAsDeadLettered(string messageId, string handler, string errorMessage)
		{
		}

		public IReadOnlyList<InboxHandler> GetFailedMessages()
		{
			return [];
		}
	}

	/// <summary>
	/// 验证租约未过期的 Pending 记录不会被回收；仍在续租的长任务不会被误判为遗留。
	/// </summary>
	[Fact]
	public void GetPendingMessages_LiveLease_IsNotReclaimed()
	{
		IInboxStore store = new InMemoryInboxStore();
		var message = CreateEnvelope("lease-live-1");
		store.Insert("test.events", message, ["handler-a"]);
		store.RenewLease(message.MessageId, "handler-a", 0, DateTime.Now.AddMinutes(5));

		Assert.Empty(store.GetPendingMessages(DateTime.Now));
	}

	/// <summary>
	/// 验证租约已过期的 Pending 记录会被回收；没有租约的记录不会被回收。
	/// </summary>
	[Fact]
	public void GetPendingMessages_ExpiredLease_IsReclaimedAndUnleasedIsKept()
	{
		IInboxStore store = new InMemoryInboxStore();
		var expired = CreateEnvelope("lease-expired-1");
		var unleased = CreateEnvelope("lease-none-1");
		store.Insert("test.events", expired, ["handler-a"]);
		store.Insert("test.events", unleased, ["handler-a"]);
		store.RenewLease(expired.MessageId, "handler-a", 0, DateTime.Now.AddMinutes(-1));

		var pending = store.GetPendingMessages(DateTime.Now);

		var handler = Assert.Single(pending);
		Assert.Equal(expired.MessageId, handler.MessageId);
	}

	/// <summary>
	/// 验证标记为成功或失败后租约被清除，记录不再作为遗留 Pending 回收。
	/// </summary>
	[Fact]
	public void MarkAsFailed_ClearsLease()
	{
		IInboxStore store = new InMemoryInboxStore();
		var message = CreateEnvelope("lease-fail-1");
		store.Insert("test.events", message, ["handler-a"]);
		store.RenewLease(message.MessageId, "handler-a", 0, DateTime.Now.AddMinutes(-1));
		store.MarkAsFailed(message.MessageId, "handler-a", "boom");

		Assert.Empty(store.GetPendingMessages(DateTime.Now));
		Assert.Null(store.Get(message.MessageId)!.GetHandler("handler-a")!.LeaseExpiresAt);
	}

	/// <summary>
	/// 验证同一失败记录被多方并发认领时，只有一方能取得处理权。
	/// </summary>
	[Fact]
	public async Task TryAcquireLease_ConcurrentClaimsOnFailed_OnlyOneWins()
	{
		IInboxStore store = new InMemoryInboxStore();
		var message = CreateEnvelope("claim-1");
		store.Insert("test.events", message, ["handler-a"]);
		store.MarkAsFailed(message.MessageId, "handler-a", "boom");

		var now = DateTime.Now;
		var results = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(() => store.TryAcquireLease(message.MessageId, "handler-a", now, now.AddMinutes(5), 0, out long _))));

		Assert.Equal(1, results.Count(won => won));
		Assert.Equal(InboxHandlerStatus.Pending, store.Get(message.MessageId)!.GetHandler("handler-a")!.Status);
	}

	/// <summary>
	/// 验证有效租约不能被其他实例认领，过期租约可以被认领。
	/// </summary>
	[Fact]
	public void TryAcquireLease_LiveLeaseRejected_ExpiredLeaseAccepted()
	{
		IInboxStore store = new InMemoryInboxStore();
		var message = CreateEnvelope("claim-2");
		store.Insert("test.events", message, ["handler-a"]);
		store.RenewLease(message.MessageId, "handler-a", 0, DateTime.Now.AddMinutes(5));

		Assert.False(store.TryAcquireLease(message.MessageId, "handler-a", DateTime.Now, DateTime.Now.AddMinutes(5), 0, out _));

		store.RenewLease(message.MessageId, "handler-a", 0, DateTime.Now.AddMinutes(-1));
		Assert.True(store.TryAcquireLease(message.MessageId, "handler-a", DateTime.Now, DateTime.Now.AddMinutes(5), 0, out _));
	}

	/// <summary>
	/// 验证回收检查租约时是原子的：若租约在候选读取之后被续订，回收必须失败。
	/// </summary>
	[Fact]
	public void TryReclaim_RenewedAfterCandidateRead_IsRejected()
	{
		IInboxStore store = new InMemoryInboxStore();
		var message = CreateEnvelope("reclaim-1");
		store.Insert("test.events", message, ["handler-a"]);
		store.RenewLease(message.MessageId, "handler-a", 0, DateTime.Now.AddMinutes(-1));

		var candidates = store.GetPendingMessages(DateTime.Now);
		Assert.Single(candidates);

		store.RenewLease(message.MessageId, "handler-a", 0, DateTime.Now.AddMinutes(5));

		Assert.False(store.TryReclaim(message.MessageId, "handler-a", DateTime.Now, "stale"));
		Assert.Equal(InboxHandlerStatus.Pending, store.Get(message.MessageId)!.GetHandler("handler-a")!.Status);
	}

	/// <summary>
	/// 验证短于最小值的正数租约被拒绝，禁用（0）与合法值可以设置。
	/// </summary>
	[Fact]
	public void InboxOptions_PendingReclaimGracePeriod_RejectsSubSecondLease()
	{
		var options = new InboxOptions();

		Assert.Throws<ArgumentOutOfRangeException>(() => options.PendingReclaimGracePeriod = TimeSpan.FromMilliseconds(500));

		options.PendingReclaimGracePeriod = TimeSpan.Zero;
		options.PendingReclaimGracePeriod = TimeSpan.FromSeconds(1);
		Assert.Equal(TimeSpan.FromSeconds(1), options.PendingReclaimGracePeriod);
	}

	/// <summary>
	/// 验证停顿后恢复的旧持有者无法用过期代数续租或写入结果，新持有者的状态不受影响。
	/// </summary>
	[Fact]
	public void Fence_StalledOwnerCannotWriteAfterReclaimAndReacquire()
	{
		IInboxStore store = new InMemoryInboxStore();
		var message = CreateEnvelope("fence-1");
		store.Insert("test.events", message, ["handler-a"]);
		var staleFence = store.Get(message.MessageId)!.GetHandler("handler-a")!.Fence;
		store.RenewLease(message.MessageId, "handler-a", staleFence, DateTime.Now.AddMinutes(-1));

		Assert.True(store.TryReclaim(message.MessageId, "handler-a", DateTime.Now, "stalled"));
		Assert.True(store.TryAcquireLease(message.MessageId, "handler-a", DateTime.Now, DateTime.Now.AddMinutes(5), 0, out var currentFence));
		Assert.NotEqual(staleFence, currentFence);

		Assert.False(store.MarkAsSuccess(message.MessageId, "handler-a", staleFence));
		Assert.False(store.MarkAsFailed(message.MessageId, "handler-a", staleFence, "late"));
		store.RenewLease(message.MessageId, "handler-a", staleFence, DateTime.Now.AddMinutes(10));

		var handler = store.Get(message.MessageId)!.GetHandler("handler-a")!;
		Assert.Equal(InboxHandlerStatus.Pending, handler.Status);
		Assert.True(handler.LeaseExpiresAt < DateTime.Now.AddMinutes(10));

		Assert.True(store.MarkAsSuccess(message.MessageId, "handler-a", currentFence));
		Assert.Equal(InboxHandlerStatus.Success, store.Get(message.MessageId)!.GetHandler("handler-a")!.Status);
	}

	/// <summary>
	/// 验证已超出重试上限的失败记录不能被认领执行，即使调度器快照过期。
	/// </summary>
	[Fact]
	public void TryAcquireLease_RetryLimitExceeded_IsRejected()
	{
		IInboxStore store = new InMemoryInboxStore();
		var message = CreateEnvelope("limit-1");
		store.Insert("test.events", message, ["handler-a"]);
		store.MarkAsFailed(message.MessageId, "handler-a", "e1");
		store.MarkAsFailed(message.MessageId, "handler-a", "e2");

		Assert.False(store.TryAcquireLease(message.MessageId, "handler-a", DateTime.Now, DateTime.Now.AddMinutes(5), 1, out _));
		Assert.Equal(InboxHandlerStatus.Failed, store.Get(message.MessageId)!.GetHandler("handler-a")!.Status);
		Assert.True(store.TryAcquireLease(message.MessageId, "handler-a", DateTime.Now, DateTime.Now.AddMinutes(5), 0, out _));
	}

	/// <summary>
	/// 验证死信转换只作用于仍为 Failed 的记录：已被认领为 Pending 的记录不会被覆盖。
	/// </summary>
	[Fact]
	public void TryMarkAsDeadLettered_OnlyWhenStillFailed()
	{
		IInboxStore store = new InMemoryInboxStore();
		var message = CreateEnvelope("dead-1");
		store.Insert("test.events", message, ["handler-a"]);
		store.MarkAsFailed(message.MessageId, "handler-a", "e1");
		Assert.True(store.TryAcquireLease(message.MessageId, "handler-a", DateTime.Now, DateTime.Now.AddMinutes(5), 0, out _));

		Assert.False(store.TryMarkAsDeadLettered(message.MessageId, "handler-a", "stale snapshot"));
		Assert.Equal(InboxHandlerStatus.Pending, store.Get(message.MessageId)!.GetHandler("handler-a")!.Status);
	}

	/// <summary>
	/// 验证死信交接认领会与重试认领互斥，并能在写入死信存储后完成终态转换。
	/// </summary>
	[Fact]
	public void DeadLetterHandoff_ClaimsFailedRecordAndPreventsRetry()
	{
		IInboxStore store = new InMemoryInboxStore();
		var message = CreateEnvelope("handoff-1");
		store.Insert("test.events", message, ["handler-a"]);
		store.MarkAsFailed(message.MessageId, "handler-a", "failed");

		Assert.True(store.TryBeginDeadLetterHandoff(message.MessageId, "handler-a", "exhausted"));
		Assert.False(store.TryAcquireLease(message.MessageId, "handler-a", DateTime.Now, DateTime.Now.AddMinutes(5), 0, out _));

		var pending = Assert.Single(store.GetDeadLetterHandoffMessages());
		Assert.Equal("exhausted", pending.Error);
		Assert.Equal(InboxHandlerStatus.DeadLetterHandoffPending, pending.Status);

		Assert.True(store.TryCompleteDeadLetterHandoff(message.MessageId, "handler-a"));
		Assert.Equal(InboxHandlerStatus.DeadLettered, store.Get(message.MessageId)!.GetHandler("handler-a")!.Status);
		Assert.Empty(store.GetDeadLetterHandoffMessages());
	}

	/// <summary>
	/// 验证重试认领与死信交接并发竞争时，仅有一个操作能取得 Failed 记录。
	/// </summary>
	[Fact]
	public async Task DeadLetterHandoff_ConcurrentRetryClaim_OnlyOneWins()
	{
		IInboxStore store = new InMemoryInboxStore();
		var message = CreateEnvelope("handoff-race-1");
		store.Insert("test.events", message, ["handler-a"]);
		store.MarkAsFailed(message.MessageId, "handler-a", "failed");

		var results = await Task.WhenAll(Enumerable.Range(0, 32).Select(index => Task.Run(() =>
			index % 2 == 0
				? store.TryBeginDeadLetterHandoff(message.MessageId, "handler-a", "exhausted")
				: store.TryAcquireLease(message.MessageId, "handler-a", DateTime.Now, DateTime.Now.AddMinutes(5), 0, out _))));

		Assert.Equal(1, results.Count(won => won));
		var handler = store.Get(message.MessageId)!.GetHandler("handler-a")!;
		Assert.Contains(handler.Status, new[] { InboxHandlerStatus.Pending, InboxHandlerStatus.DeadLetterHandoffPending });
	}
}
