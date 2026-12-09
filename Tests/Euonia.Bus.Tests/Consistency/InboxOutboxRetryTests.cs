using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nerosoft.Euonia.Bus.Tests.Consistency;
using Nerosoft.Euonia.Modularity;

namespace Nerosoft.Euonia.Bus.Tests;

/// <summary>
/// 针对 <see cref="OutboxDispatcher"/> 与 <see cref="InboxDispatcher"/> 后台重试逻辑的测试。
/// </summary>
public class InboxOutboxRetryTests
{
	private static ServiceProvider BuildOutboxProvider(IEnumerable<string> delivered)
	{
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddOptions();
		services.Configure<MessageBusOptions>(options => options.DefaultTransporter = "test");
		services.AddScoped<IServiceAccessor, ServiceAccessor>();
		services.AddScoped<DefaultRequestContextAccessor>();
		services.AddScoped<DelegateRequestContextAccessor>(_ => () => new RequestContext());
		services.TryAddScoped<IRequestContextAccessor, RequestContextAccessor>();
		services.AddEuoniaBus();
		services.AddSingleton<IOutboxStore, InMemoryOutboxStore>();
		services.AddKeyedSingleton<ITransporter>("test", (_, _) => new RecordingTransporter(delivered));
		return services.BuildServiceProvider();
	}

	/// <summary>
	/// 验证发件箱重试会重新投递失败消息，累加重试次数并转为 <see cref="OutboxTransportStatus.Success"/>。
	/// </summary>
	[Fact]
	public async Task OutboxDispatcher_RetryAllAsync_RedeliversFailedMessageAndMarksSuccess()
	{
		var delivered = new List<string>();
		await using var provider = BuildOutboxProvider(delivered);
		IOutboxStore store = provider.GetRequiredService<IOutboxStore>();

		var envelope = TestMessages.Envelope(new TestMessages.OrderPlacedEvent { OrderId = "orders/retry" }, "test.events", "outbox-retry-1");
		store.Insert(envelope, ["test"]);
		var failed = store.Get("outbox-retry-1")!.GetTransport("test")!;
		failed.MarkAsFailed("first attempt failed");

		var dispatcher = new OutboxDispatcher(provider, store, new OutboxOptions());
		await dispatcher.RetryAllAsync();

		Assert.Contains("outbox-retry-1", delivered);
		var transport = store.Get("outbox-retry-1")!.GetTransport("test")!;
		Assert.Equal(OutboxTransportStatus.Success, transport.Status);
		Assert.Equal(1, transport.RetryAttempts);
		Assert.Empty(store.GetFailedMessages());
	}

	/// <summary>
	/// 验证收件箱重试会重新执行失败的处理器，累加重试次数并转为 <see cref="InboxHandlerStatus.Success"/>。
	/// </summary>
	[Fact]
	public async Task InboxDispatcher_RetryAllAsync_ReexecutesFailedHandlerAndMarksSuccess()
	{
		var handled = 0;
		var services = new ServiceCollection();
		services.AddLogging();
		await using var provider = services.BuildServiceProvider();

		var container = new ConcurrentDictionary<string, List<HandlerRegistration>>
		{
			["test.events"] =
			[
				new HandlerRegistration("MyHandler", _ => (message, context, token) =>
				{
					handled++;
					return Task.FromResult<object>(null!);
				})
			]
		};

		var envelope = TestMessages.Envelope(new TestMessages.OrderPlacedEvent { OrderId = "orders/retry" }, "test.events", "inbox-retry-1");
		IInboxStore store = new InMemoryInboxStore();
		store.Insert("test.events", envelope, ["MyHandler"]);
		var failed = store.Get("inbox-retry-1")!.GetHandler("MyHandler")!;
		failed.MarkAsFailed("first attempt failed");

		var dispatcher = new InboxDispatcher(provider, store, new InboxOptions { Enabled = true }, container);
		await dispatcher.RetryAllAsync();

		Assert.Equal(1, handled);
		var handler = store.Get("inbox-retry-1")!.GetHandler("MyHandler")!;
		Assert.Equal(InboxHandlerStatus.Success, handler.Status);
		Assert.Equal(1, handler.RetryAttempts);
		Assert.Empty(store.GetFailedMessages());
	}

	/// <summary>
	/// 验证重试次数耗尽后不再投递，记录转为 <see cref="OutboxTransportStatus.DeadLettered"/> 并移出失败集合。
	/// </summary>
	[Fact]
	public async Task OutboxDispatcher_RetryAllAsync_RespectsMaxRetryAttempts()
	{
		var delivered = new List<string>();
		await using var provider = BuildOutboxProvider(delivered);

		var envelope = TestMessages.Envelope(new TestMessages.OrderPlacedEvent { OrderId = "orders/retry" }, "test.events", "outbox-retry-2");
		IOutboxStore store = new InMemoryOutboxStore();
		store.Insert(envelope, ["test"]);
		var failed = store.Get("outbox-retry-2")!.GetTransport("test")!;
		failed.MarkAsFailed("first attempt failed");
		failed.MarkAsFailed("second attempt failed");

		var dispatcher = new OutboxDispatcher(provider, store, new OutboxOptions { MaxRetryAttempts = 1 });
		await dispatcher.RetryAllAsync();

		Assert.DoesNotContain("outbox-retry-2", delivered);
		var transport = store.Get("outbox-retry-2")!.GetTransport("test")!;
		// 重试耗尽后记录转为终态 DeadLettered（而非停留在 Failed）：
		// 否则 GetFailedMessages 会每轮都返回它，导致后台调度器反复扫描同一条永不成功的记录。
		Assert.Equal(OutboxTransportStatus.DeadLettered, transport.Status);
		Assert.Equal(2, transport.RetryAttempts);
		Assert.Empty(store.GetFailedMessages());
	}

	/// <summary>
	/// 验证仍处于 <see cref="OutboxTransportStatus.Pending"/> 的在途记录不会被重试投递。
	/// </summary>
	[Fact]
	public async Task OutboxDispatcher_RetryAllAsync_DoesNotRedeliverPendingInFlightMessages()
	{
		var delivered = new List<string>();
		await using var provider = BuildOutboxProvider(delivered);

		var envelope = TestMessages.Envelope(new TestMessages.OrderPlacedEvent { OrderId = "orders/retry" }, "test.events", "outbox-inflight-1");
		IOutboxStore store = new InMemoryOutboxStore();
		store.Insert(envelope, ["test"]);

		var dispatcher = new OutboxDispatcher(provider, store, new OutboxOptions());
		await dispatcher.RetryAllAsync();

		Assert.Empty(delivered);
		var transport = store.Get("outbox-inflight-1")!.GetTransport("test")!;
		Assert.Equal(OutboxTransportStatus.Pending, transport.Status);
		Assert.Empty(store.GetFailedMessages());
	}

	/// <summary>
	/// 验证创建时间早于宽限期的 <see cref="OutboxTransportStatus.Pending"/> 记录会被回收并重新投递。
	/// </summary>
	[Fact]
	public async Task OutboxDispatcher_RetryAllAsync_ReclaimsAbandonedPendingMessages()
	{
		var delivered = new List<string>();
		await using var provider = BuildOutboxProvider(delivered);

		var envelope = TestMessages.Envelope(new TestMessages.OrderPlacedEvent { OrderId = "orders/retry" }, "test.events", "outbox-abandoned-1");
		IOutboxStore store = new InMemoryOutboxStore();
		store.Insert(envelope, ["test"]);

		// 模拟进程在延迟分发期间崩溃：记录停留在 Pending 且创建时间早于调度器启动。
		store.Get("outbox-abandoned-1")!.CreatedAt = DateTime.Now.AddMinutes(-10);

		var dispatcher = new OutboxDispatcher(provider, store, new OutboxOptions { MaxRetryAttempts = 5 });
		await dispatcher.RetryAllAsync();

		Assert.Contains("outbox-abandoned-1", delivered);

		// 回收会把 Pending 标记为 Failed（计一次重试），随后由正常的重投递路径处理。
		var transport = store.Get("outbox-abandoned-1")!.GetTransport("test")!;
		Assert.Equal(1, transport.RetryAttempts);
		Assert.NotEqual(OutboxTransportStatus.Pending, transport.Status);
	}

	/// <summary>
	/// 验证将宽限期配置为 <see cref="TimeSpan.Zero"/> 后，创建不久的待处理记录也会被立即回收并投递。
	/// </summary>
	[Fact]
	public async Task OutboxDispatcher_RetryAllAsync_ReclaimsPendingAfterConfiguredGracePeriod()
	{
		var delivered = new List<string>();
		await using var provider = BuildOutboxProvider(delivered);

		var envelope = TestMessages.Envelope(new TestMessages.OrderPlacedEvent { OrderId = "orders/retry" }, "test.events", "outbox-abandoned-2");
		IOutboxStore store = new InMemoryOutboxStore();
		store.Insert(envelope, ["test"]);

		// 记录只比当前时间早一分钟：默认 5 分钟宽限期内不会回收，
		// 配置为 0 后应立即进入重试流程。
		store.Get("outbox-abandoned-2")!.CreatedAt = DateTime.Now.AddMinutes(-1);

		var dispatcher = new OutboxDispatcher(provider, store, new OutboxOptions { MaxRetryAttempts = 5, PendingReclaimGracePeriod = TimeSpan.Zero });
		await dispatcher.RetryAllAsync();

		Assert.Contains("outbox-abandoned-2", delivered);
	}

	/// <summary>
	/// 验证仍在执行中的收件箱处理器不会被重试路径重复执行。
	/// </summary>
	[Fact]
	public async Task InboxDispatcher_RetryAllAsync_DoesNotReexecutePendingInFlightHandlers()
	{
		var handled = 0;
		var services = new ServiceCollection();
		services.AddLogging();
		await using var provider = services.BuildServiceProvider();

		var container = new ConcurrentDictionary<string, List<HandlerRegistration>>
		{
			["test.events"] =
			[
				new HandlerRegistration("MyHandler", _ => (message, context, token) =>
				{
					handled++;
					return Task.FromResult<object>(null!);
				})
			]
		};

		var envelope = TestMessages.Envelope(new TestMessages.OrderPlacedEvent { OrderId = "orders/retry" }, "test.events", "inbox-inflight-1");
		IInboxStore store = new InMemoryInboxStore();
		store.Insert("test.events", envelope, ["MyHandler"]);

		var dispatcher = new InboxDispatcher(provider, store, new InboxOptions { Enabled = true }, container);
		await dispatcher.RetryAllAsync();

		Assert.Equal(0, handled);
		Assert.Empty(store.GetFailedMessages());
	}

	/// <summary>
	/// 验证首轮重投递仍在执行时，再次直接调用 <see cref="OutboxDispatcher.RetryAllAsync"/> 不会重复投递同一记录。
	/// </summary>
	[Fact]
	public async Task OutboxDispatcher_ConcurrentRetry_DoesNotRedeliverInFlightMessage()
	{
		var transporter = new BlockingTransporter();
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddOptions();
		services.Configure<MessageBusOptions>(options => options.DefaultTransporter = "test");
		services.AddScoped<IServiceAccessor, ServiceAccessor>();
		services.AddScoped<DefaultRequestContextAccessor>();
		services.AddScoped<DelegateRequestContextAccessor>(_ => () => new RequestContext());
		services.TryAddScoped<IRequestContextAccessor, RequestContextAccessor>();
		services.AddEuoniaBus();
		services.AddSingleton<IOutboxStore, InMemoryOutboxStore>();
		services.AddKeyedSingleton<ITransporter>("test", (_, _) => transporter);
		await using var provider = services.BuildServiceProvider();

		IOutboxStore store = provider.GetRequiredService<IOutboxStore>();
		var envelope = TestMessages.Envelope(new TestMessages.OrderPlacedEvent { OrderId = "orders/concurrent" }, "test.events", "outbox-concurrent-1");
		store.Insert(envelope, ["test"]);
		store.Get("outbox-concurrent-1")!.GetTransport("test")!.MarkAsFailed("first attempt failed");

		var dispatcher = new OutboxDispatcher(provider, store, new OutboxOptions());

		var firstRun = dispatcher.RetryAllAsync();
		await transporter.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

		// 首轮仍在投递：第二轮必须直接返回，不能把同一条失败记录再次投递。
		await dispatcher.RetryAllAsync();

		transporter.Release.TrySetResult();
		await firstRun.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

		Assert.Equal(1, transporter.Deliveries);
		Assert.Equal(OutboxTransportStatus.Success, store.Get("outbox-concurrent-1")!.GetTransport("test")!.Status);
	}

	/// <summary>
	/// 首次投递时阻塞、直到测试放行后才完成的传输器。
	/// </summary>
	private sealed class BlockingTransporter : ITransporter
	{
		private int _deliveries;

		public string Name => "test";

		public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public int Deliveries => Volatile.Read(ref _deliveries);

		public event EventHandler<MessageDeliveredEventArgs> Delivered
		{
			add { }
			remove { }
		}

		public async Task PublishAsync<TMessage>(IMessageEnvelope<TMessage> message, CancellationToken cancellationToken = default)
		{
			Interlocked.Increment(ref _deliveries);
			Started.TrySetResult();
			await Release.Task.WaitAsync(cancellationToken);
		}

		public Task<TResponse> SendAsync<TMessage, TResponse>(IMessageEnvelope<TMessage> message, CancellationToken cancellationToken = default)
		{
			throw new NotImplementedException();
		}

		public Task<TResponse> CallAsync<TRequest, TResponse>(IMessageEnvelope<TRequest> message, CancellationToken cancellationToken = default)
		{
			throw new NotImplementedException();
		}
	}

	/// <summary>
	/// 记录已投递消息标识符的测试传输器。
	/// </summary>
	private sealed class RecordingTransporter : ITransporter
	{
		private readonly List<string> _delivered;

		public RecordingTransporter(IEnumerable<string> delivered)
		{
		_delivered = delivered as List<string> ?? delivered.ToList();
		}

		public string Name => "test";

		public event EventHandler<MessageDeliveredEventArgs> Delivered
		{
			add { }
			remove { }
		}

		public Task PublishAsync<TMessage>(IMessageEnvelope<TMessage> message, CancellationToken cancellationToken = default)
		{
			_delivered.Add(message.MessageId);
			return Task.CompletedTask;
		}

		public Task<TResponse> SendAsync<TMessage, TResponse>(IMessageEnvelope<TMessage> message, CancellationToken cancellationToken = default)
		{
			throw new NotImplementedException();
		}

		public Task<TResponse> CallAsync<TRequest, TResponse>(IMessageEnvelope<TRequest> message, CancellationToken cancellationToken = default)
		{
			throw new NotImplementedException();
		}
	}
}