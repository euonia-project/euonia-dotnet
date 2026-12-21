using Nerosoft.Euonia.Bus.Tests.Consistency;

namespace Nerosoft.Euonia.Bus.Tests;

/// <summary>
/// 针对死信重放认领与收件箱原子能力声明的测试。
/// </summary>
public class ReplayClaimTests
{
	private static DeadLetterEntry CreateEntry(string messageId = "dead-claim-1")
	{
		var message = TestMessages.Envelope(new TestMessages.OrderPlacedEvent { OrderId = "orders/1" }, "test.events", messageId);
		return new DeadLetterEntry
		{
			MessageId = messageId,
			Channel = "test.events",
			Content = message,
			Source = DeadLetterSource.Inbox,
			Target = "handler-a",
		};
	}

	/// <summary>
	/// 验证并发重放请求只有一方能认领；认领期间另一方不能再次取得重放权。
	/// </summary>
	[Fact]
	public async Task TryBeginReplay_ConcurrentClaims_OnlyOneWins()
	{
		IDeadLetterStore store = new InMemoryDeadLetterStore();
		var entry = CreateEntry();
		store.Add(entry);

		var now = DateTime.Now;
		var results = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(() => store.TryBeginReplay(entry.Id, now, now.AddMinutes(5), out long _))));

		Assert.Equal(1, results.Count(won => won));
	}

	/// <summary>
	/// 验证租约被接管后，旧重放者的完成与失败写回都会被代数拒绝。
	/// </summary>
	[Fact]
	public void ReplayFence_StaleOwnerCannotCompleteOrFail()
	{
		IDeadLetterStore store = new InMemoryDeadLetterStore();
		var entry = CreateEntry("dead-claim-2");
		store.Add(entry);

		var now = DateTime.Now;
		Assert.True(store.TryBeginReplay(entry.Id, now, now.AddMinutes(-1), out var staleFence));
		Assert.True(store.TryBeginReplay(entry.Id, now, now.AddMinutes(5), out var currentFence));
		Assert.NotEqual(staleFence, currentFence);

		Assert.False(store.TryCompleteReplay(entry.Id, staleFence));
		Assert.False(store.TryFailReplay(entry.Id, staleFence, "late"));
		Assert.NotNull(store.GetById(entry.Id));

		Assert.True(store.TryCompleteReplay(entry.Id, currentFence));
		Assert.Null(store.GetById(entry.Id));
	}

	/// <summary>
	/// 验证没有实现原子能力的收件箱存储不会被识别为可重试，且其认领方法 fail closed。
	/// </summary>
	[Fact]
	public void NonAtomicInboxStore_IsNotAtomicAndFailsClosed()
	{
		IInboxStore store = new NonAtomicInboxStore();

		Assert.False(store is IAtomicInboxStore);
		Assert.Throws<NotSupportedException>(() => store.TryAcquireLease("m", "h", DateTime.Now, DateTime.Now.AddMinutes(5), 0, out _));
		Assert.Throws<NotSupportedException>(() => store.TryMarkAsDeadLettered("m", "h", "e"));
	}

	/// <summary>
	/// 仅实现必需成员的收件箱存储，用于验证默认接口实现的 fail closed 行为。
	/// </summary>
	private sealed class NonAtomicInboxStore : IInboxStore
	{
		public bool Insert(InboxEntry entry) => true;

		public void MarkAsSuccess(string messageId, string handler)
		{
		}

		public void MarkAsFailed(string messageId, string handler, string errorMessage)
		{
		}

		public void MarkAsDeadLettered(string messageId, string handler, string errorMessage)
		{
		}

		public InboxEntry? Get(string messageId) => null;

		public IReadOnlyList<InboxHandler> GetFailedMessages() => [];
	}
}
