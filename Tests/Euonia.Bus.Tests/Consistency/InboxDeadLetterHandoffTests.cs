using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nerosoft.Euonia.Bus.Tests.Consistency;

namespace Nerosoft.Euonia.Bus.Tests;

/// <summary>
/// 验证 Inbox 到死信存储的交接可在失败后恢复，且交接期间不会再次重试。
/// </summary>
public class InboxDeadLetterHandoffTests
{
	[Fact]
	public async Task Dispatcher_RecoversWhenDeadLetterWasWrittenBeforeCrash()
	{
		var deadLetters = new InMemoryDeadLetterStore();
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddSingleton<IDeadLetterStore>(deadLetters);
		await using var provider = services.BuildServiceProvider();

		var store = new InMemoryInboxStore();
		IInboxStore inboxStore = store;
		var envelope = TestMessages.Envelope(
			new TestMessages.OrderPlacedEvent { OrderId = "orders/handoff-recovery" },
			"test.events",
			"inbox-handoff-recovery-1");
		inboxStore.Insert("test.events", envelope, ["handler-a"]);
		store.MarkAsFailed(envelope.MessageId, "handler-a", "exhausted");
		Assert.True(store.TryBeginDeadLetterHandoff(envelope.MessageId, "handler-a", "exhausted"));

		// 模拟死信 Add 已持久化，但进程在推进 Inbox 终态前崩溃。
		Assert.True(deadLetters.Add(new DeadLetterEntry
		{
			MessageId = envelope.MessageId,
			Channel = "test.events",
			MessageType = typeof(TestMessages.OrderPlacedEvent).FullName,
			Content = envelope,
			Source = DeadLetterSource.Inbox,
			Target = "handler-a",
			Error = "exhausted",
			RetryAttempts = 1,
		}));

		var dispatcher = new InboxDispatcher(
			provider,
			store,
			new InboxOptions { Enabled = true },
			new ConcurrentDictionary<string, List<HandlerRegistration>>());

		await dispatcher.RetryAllAsync();

		Assert.Equal(InboxHandlerStatus.DeadLettered, store.Get(envelope.MessageId)!.GetHandler("handler-a")!.Status);
		Assert.Single(deadLetters.GetAll());
	}

	[Fact]
	public async Task Dispatcher_RetriesDeadLetterHandoffAfterStoreFailure()
	{
		var deadLetters = new FailOnceDeadLetterStore();
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddSingleton<IDeadLetterStore>(deadLetters);
		await using var provider = services.BuildServiceProvider();

		var store = new InMemoryInboxStore();
		IInboxStore inboxStore = store;
		var envelope = TestMessages.Envelope(
			new TestMessages.OrderPlacedEvent { OrderId = "orders/handoff" },
			"test.events",
			"inbox-handoff-1");
		inboxStore.Insert("test.events", envelope, ["handler-a"]);
		store.MarkAsFailed(envelope.MessageId, "handler-a", "first failure");
		store.MarkAsFailed(envelope.MessageId, "handler-a", "retry exhausted");

		var registrations = new ConcurrentDictionary<string, List<HandlerRegistration>>
		{
			["test.events"] =
			[
				new HandlerRegistration("handler-a", _ => (_, _, _) => Task.FromResult<object>(null!)),
			],
		};
		var dispatcher = new InboxDispatcher(
			provider,
			store,
			new InboxOptions { Enabled = true, MaxRetryAttempts = 1 },
			registrations);

		await dispatcher.RetryAllAsync();

		var pending = store.Get(envelope.MessageId)!.GetHandler("handler-a")!;
		Assert.Equal(InboxHandlerStatus.DeadLetterHandoffPending, pending.Status);
		Assert.Empty(deadLetters.GetAll());
		Assert.False(store.TryAcquireLease(
			envelope.MessageId,
			"handler-a",
			DateTime.Now,
			DateTime.Now.AddMinutes(5),
			0,
			out _));

		// 下一轮重试恢复交接；Add 以死信唯一 ID 幂等，成功后再将 Inbox 推进到终态。
		await dispatcher.RetryAllAsync();

		Assert.Equal(InboxHandlerStatus.DeadLettered, store.Get(envelope.MessageId)!.GetHandler("handler-a")!.Status);
		Assert.Single(deadLetters.GetAll());
	}

	private sealed class FailOnceDeadLetterStore : IDeadLetterStore
	{
		private readonly InMemoryDeadLetterStore _inner = new();
		private int _failNextAdd = 1;

		public bool Add(DeadLetterEntry entry)
		{
			if (Interlocked.Exchange(ref _failNextAdd, 0) == 1)
			{
				throw new InvalidOperationException("Simulated dead-letter store outage.");
			}

			return _inner.Add(entry);
		}

		public DeadLetterEntry? Get(string messageId) => _inner.Get(messageId);

		public IReadOnlyList<DeadLetterEntry> GetAll() => _inner.GetAll();

		public bool Remove(string messageId) => _inner.Remove(messageId);
	}
}
