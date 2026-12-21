using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Nerosoft.Euonia.Bus.InMemory;

namespace Nerosoft.Euonia.Bus.Tests;

/// <summary>
/// 针对 <see cref="InMemoryRecipient{TRecipient}.Receive"/> 投递语义的回归测试。
/// </summary>
/// <remarks>
/// <see cref="IMessenger"/> 的接收契约是同步的，但处理是异步的。
/// 此前的实现用 <c>AsyncContext.Run</c> 同步阻塞等待处理完成，导致每次发布都会阻塞调用方线程
/// 直到所有处理程序执行完毕。现在改为投递到接收者的串行后台泵。
/// </remarks>
public class InMemoryRecipientPumpTests
{
	/// <summary>
	/// <c>Receive</c> 应立即返回而不等待处理程序完成，放行处理程序后确认事件最终触发。
	/// </summary>
	[Fact]
	public async Task Receive_DoesNotBlockUntilHandlerCompletes()
	{
		var gate = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
		var recipient = new InMemoryConsumer(new GatedHandlerContext(gate.Task), NullLoggerFactory.Instance);
		var pack = CreatePack("pump-1");

		var acknowledged = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
		recipient.MessageAcknowledged += (_, _) => acknowledged.TrySetResult(null!);

		// 处理程序被 gate 挡住。若 Receive 仍同步等待处理完成，下面的等待会超时，
		// 从而把"再次引入阻塞"表现为一次明确的失败，而不是让整个测试宿主挂起。
		await Task.Run(() => recipient.Receive(pack), TestContext.Current.CancellationToken)
		          .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

		Assert.False(acknowledged.Task.IsCompleted, "Receive must not wait for the handler to complete");

		// 放行处理程序后，确认事件应在泵内被触发。
		gate.SetResult(null!);
		await acknowledged.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
	}

	/// <summary>
	/// 连续投递的消息应按接收顺序串行处理。
	/// </summary>
	[Fact]
	public async Task Receive_ProcessesMessagesInOrder()
	{
		var order = new List<int>();
		var recipient = new InMemoryConsumer(new RecordingHandlerContext(order), NullLoggerFactory.Instance);

		for (var index = 0; index < 20; index++)
		{
			recipient.Receive(CreatePack($"pump-order-{index}", index));
		}

		// 泵是串行的：出队顺序即为处理顺序。
		var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
		while (order.Count < 20 && DateTime.UtcNow < deadline)
		{
			await Task.Delay(20, TestContext.Current.CancellationToken);
		}

		Assert.Equal(Enumerable.Range(0, 20), order);
	}

	/// <summary>
	/// 待处理队列达到容量上限时拒绝新消息，并通知等待的发送方失败而不是让其永久挂起。
	/// </summary>
	[Fact]
	public async Task Receive_WhenQueueFull_RejectsNewMessageAndSignalsFailure()
	{
		var gate = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
		var entered = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
		var recipient = new InMemoryConsumer(
			new GatedHandlerContext(gate.Task, entered),
			NullLoggerFactory.Instance,
			Options.Create(new InMemoryBusOptions { PendingQueueCapacity = 1 }));

		// 等泵确实出队并阻塞在第一条消息的处理器中：此时第一条处于“在途”，不占队列容量。
		var first = CreatePack("full-1");
		recipient.Receive(first);
		await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

		// 第二条占满容量；第三条必须被拒绝。
		var second = CreatePack("full-2", 1);
		recipient.Receive(second);

		var third = CreatePack("full-3", 2);
		var failed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
		third.Context.Failed += (_, exception) => failed.TrySetResult(exception);
		recipient.Receive(third);

		var exception = await failed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
		Assert.IsType<InvalidOperationException>(exception);
		Assert.Contains("full", exception.Message, StringComparison.OrdinalIgnoreCase);

		gate.SetResult(null!);
	}

	/// <summary>
	/// 已取消的消息不应再借用调用方作用域执行处理程序。
	/// </summary>
	[Fact]
	public async Task Receive_WhenCancelled_DoesNotInvokeHandler()
	{
		var order = new List<int>();
		var recipient = new InMemoryConsumer(new RecordingHandlerContext(order), NullLoggerFactory.Instance);
		var pack = CreatePack("cancelled", 42);

		using var source = new CancellationTokenSource();
		await source.CancelAsync();
		pack.Aborted = source.Token;

		var disposed = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
		pack.Context.Completed += (_, _) => disposed.TrySetResult(null!);

		recipient.Receive(pack);

		await disposed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
		Assert.Empty(order);
	}

	/// <summary>
	/// 处理器内部再次投递消息（嵌套 Send）时不应排到同一个泵后面自等待，而应内联处理完成。
	/// </summary>
	[Fact]
	public async Task Receive_FromWithinHandler_ProcessesNestedMessageInsteadOfDeadlocking()
	{
		InMemoryConsumer recipient = null!;
		var nestedAcknowledged = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
		recipient = new InMemoryConsumer(new NestedSendingHandlerContext(() => recipient, nestedAcknowledged.Task), NullLoggerFactory.Instance);

		// recipient 的事件是普通强引用事件；不要依赖 MessageContext 的弱事件订阅（订阅闭包可能被回收）。
		var outerAcknowledged = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
		recipient.MessageAcknowledged += (_, args) =>
		{
			if (args.Message is RoutedMessage<int> { Payload: 0 })
			{
				outerAcknowledged.TrySetResult(null!);
			}
			else if (args.Message is RoutedMessage<int> { Payload: 1 })
			{
				nestedAcknowledged.TrySetResult(null!);
			}
		};

		recipient.Receive(CreatePack("outer"));

		// 修复前：外层处理器在泵内等待嵌套消息，而嵌套消息排在同一泵后面 → 永久死锁，此处超时。
		await outerAcknowledged.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
		Assert.True(nestedAcknowledged.Task.IsCompleted, "the nested message must be fully handled before the outer handler completes");
	}

	/// <summary>
	/// 处理器内投递给<b>另一个</b>同类型接收者实例时，应排入该实例自己的队列而不是在当前线程内联执行。
	/// </summary>
	[Fact]
	public async Task Receive_FromHandlerOfAnotherInstance_QueuesInsteadOfInlining()
	{
		var gate = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
		var receiveReturned = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
		var consumerB = new InMemoryConsumer(new GatedHandlerContext(gate.Task), NullLoggerFactory.Instance);
		var forwardedAcknowledged = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
		consumerB.MessageAcknowledged += (_, _) => forwardedAcknowledged.TrySetResult(null!);

		var consumerA = new InMemoryConsumer(new ForwardingHandlerContext(() =>
		{
			// 修复前：静态标记让这里被误判为嵌套而内联执行，Receive 会被 B 的闸门阻塞直到超时。
			consumerB.Receive(CreatePack("forwarded", 1));
			receiveReturned.TrySetResult(null!);
		}), NullLoggerFactory.Instance);

		consumerA.Receive(CreatePack("outer"));

		await receiveReturned.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
		gate.SetResult(null!);
		await forwardedAcknowledged.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
	}

	private static MessagePack CreatePack(string messageId, int payload = 0)
	{
		var envelope = new RoutedMessage<int>(payload, "test.channel") { MessageId = messageId };
		return new MessagePack(envelope, new MessageContext(envelope));
	}

	/// <summary>
	/// 处理程序被 <see cref="TaskCompletionSource{TResult}"/> 挡住，直到测试显式放行。
	/// </summary>
	private sealed class GatedHandlerContext(Task gate, TaskCompletionSource<object>? entered = null) : IHandlerContext
	{
		public event EventHandler<MessageSubscribedEventArgs> MessageSubscribed
		{
			add { }
			remove { }
		}

		public async Task<object> HandleAsync(string channel, object message, MessageContext context, CancellationToken cancellationToken = default)
		{
			entered?.TrySetResult(null!);
			await gate;
			return message;
		}
	}

	/// <summary>
	/// 处理时执行一次指定动作（用于在处理器内向其它接收者投递消息）。
	/// </summary>
	private sealed class ForwardingHandlerContext(Action forward) : IHandlerContext
	{
		public event EventHandler<MessageSubscribedEventArgs> MessageSubscribed
		{
			add { }
			remove { }
		}

		public Task<object> HandleAsync(string channel, object message, MessageContext context, CancellationToken cancellationToken = default)
		{
			if ((int)message == 0)
			{
				forward();
			}

			return Task.FromResult(message);
		}
	}

	/// <summary>
	/// 在第一次处理时向同一接收者嵌套投递一条消息，并等待其完成（模拟处理器内 await Send）。
	/// </summary>
	private sealed class NestedSendingHandlerContext(Func<InMemoryConsumer> recipientAccessor, Task nestedCompletion) : IHandlerContext
	{
		public event EventHandler<MessageSubscribedEventArgs> MessageSubscribed
		{
			add { }
			remove { }
		}

		public async Task<object> HandleAsync(string channel, object message, MessageContext context, CancellationToken cancellationToken = default)
		{
			if ((int)message == 0)
			{
				recipientAccessor().Receive(CreatePack("nested", 1));
				await nestedCompletion;
			}

			return message;
		}
	}

	/// <summary>
	/// 记录处理顺序的处理程序上下文。
	/// </summary>
	private sealed class RecordingHandlerContext(List<int> order) : IHandlerContext	{
		public event EventHandler<MessageSubscribedEventArgs> MessageSubscribed
		{
			add { }
			remove { }
		}

		public Task<object> HandleAsync(string channel, object message, MessageContext context, CancellationToken cancellationToken = default)
		{
			lock (order)
			{
				order.Add((int)message);
			}

			return Task.FromResult(message);
		}
	}
}
