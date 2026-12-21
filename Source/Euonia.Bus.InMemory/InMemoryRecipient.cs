using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Nerosoft.Euonia.Bus.InMemory;

/// <summary>
/// 内存接收者的抽象基类，提供接收消息并委托给子类处理的通用逻辑。
/// </summary>
/// <typeparam name="TRecipient">具体的接收者子类类型，用于创建类型化日志记录器。</typeparam>
public abstract class InMemoryRecipient<TRecipient> : DisposableObject, IRecipient<MessagePack>
	where TRecipient : InMemoryRecipient<TRecipient>
{
	/// <summary>
	/// 初始化 <see cref="InMemoryRecipient{TRecipient}"/> 类的新实例。
	/// </summary>
	/// <param name="handler">用于业务处理的消息处理器上下文。</param>
	/// <param name="factory">用于创建类型化日志记录器的日志工厂。</param>
	/// <param name="options">内存总线选项；为 <c>null</c> 时使用默认待处理队列容量。</param>
	protected InMemoryRecipient(IHandlerContext handler, ILoggerFactory factory, IOptions<InMemoryBusOptions>? options = null)
	{
		Handler = handler;
		Logger = factory.CreateLogger<TRecipient>();
		_pendingCapacity = options?.Value.PendingQueueCapacity ?? InMemoryBusOptions.DefaultPendingQueueCapacity;
	}

	/// <summary>
	/// 获取消息处理器上下文。
	/// </summary>
	protected virtual IHandlerContext Handler { get; }

	/// <summary>
	/// 获取类型化日志记录器。
	/// </summary>
	protected virtual ILogger<TRecipient> Logger { get; }

	/// <summary>
	/// 获取接收者的名称。
	/// </summary>
	public abstract string Name { get; }

	/// <summary>
	/// 当消息被接收到时触发。
	/// </summary>
	public event EventHandler<MessageReceivedEventArgs> MessageReceived = null!;

	/// <summary>
	/// 当消息处理完成并确认时触发。
	/// </summary>
	public event EventHandler<MessageAcknowledgedEventArgs> MessageAcknowledged = null!;

	#region IDisposable

	/// <inheritdoc />
	protected override void Dispose(bool disposing)
	{
	}

	#endregion

	/// <summary>
	/// 当前执行流的处理器调用链：记录正在执行处理程序的接收者实例（自顶向下）。
	/// </summary>
	/// <remarks>
	/// 使用 <see cref="AsyncLocal{T}"/> 以便随 await 传播到处理器内部。
	/// </remarks>
	private static readonly AsyncLocal<HandlerFrame?> _handlerChain = new();

	/// <summary>
	/// 处理器调用链中的一帧，记录接收者实例与其外层帧。
	/// </summary>
	private sealed record HandlerFrame(object Recipient, HandlerFrame? Parent);

	/// <summary>
	/// 判断当前接收者实例是否已在调用链上（其串行泵正被外层处理器占用）。
	/// </summary>
	/// <remarks>
	/// 处理器内部再次发送给<b>同一接收者实例</b>（嵌套 <c>SendAsync</c> / <c>CallAsync</c>）时，若排入其串行泵，
	/// 泵正等待外层处理器完成、外层处理器又在等待嵌套消息，必然死锁，因此只对这种情况内联执行。
	/// 发送给其它接收者实例（即使是同一类型）时仍排入该实例自己的队列，保持其顺序保证且不会被误内联。
	/// </remarks>
	private bool IsOnHandlerChain()
	{
		for (var frame = _handlerChain.Value; frame != null; frame = frame.Parent)
		{
			if (ReferenceEquals(frame.Recipient, this))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// 接收消息包，触发 <see cref="MessageReceived"/> 事件后交由后台泵异步处理，
	/// 处理完成后再触发 <see cref="MessageAcknowledged"/> 事件。
	/// </summary>
	/// <param name="pack">消息包。</param>
	/// <remarks>
	/// <see cref="IMessenger"/> 的接收契约是同步的（信使在同一线程上同步调用本方法），
	/// 因此这里不能直接 <c>await</c> 异步处理。此前的实现用 <c>AsyncContext.Run</c> 同步阻塞等待处理完成，
	/// 使得每次 <c>PublishAsync</c> 都会阻塞调用方线程直到所有处理程序执行完毕
	/// （在 ASP.NET Core 请求线程下存在饥饿与死锁风险）。
	/// <para>
	/// 现在改为投递到接收者自己的串行泵：同一接收者内仍按入队顺序逐个处理，
	/// 但 <c>PublishAsync</c> 不再等待处理完成。请求-响应（<c>SendAsync</c> / <c>CallAsync</c>）
	/// 仍然会等待，因为它们 await 的是处理程序写入结果的 <see cref="System.Threading.Tasks.TaskCompletionSource"/>。
	/// </para>
	/// <para>
	/// 处理器内部的嵌套发送不进入队列（否则自等待死锁），而是在当前调用栈内联执行。
	/// </para>
	/// </remarks>
	public void Receive(MessagePack pack)
	{
		MessageReceived?.Invoke(this, new MessageReceivedEventArgs(pack.Message, pack.Context));

		if (IsOnHandlerChain())
		{
			// 嵌套发送：本实例的串行泵正等待外层处理器，而外层处理器正在等待这条消息。
			// 内联同步执行可保持与外层处理器串行（同一 scoped 作用域同一时刻只有一个处理器在跑），
			// 且嵌套消息完成后外层等待才会解除。
			ProcessAsync(pack).GetAwaiter().GetResult();
			return;
		}

		// 待处理队列必须有界：内存总线是同步投递的 fire-and-forget 路径，若消费端落后于生产端，
		// 无界队列会持续增长直至耗尽内存。队列满时拒绝新消息并显式失败，避免发送方永久等待。
		if (_pendingCapacity > 0 && Interlocked.Increment(ref _pendingCount) > _pendingCapacity)
		{
			Interlocked.Decrement(ref _pendingCount);
			Logger.LogWarning(
				"In-memory pending queue for recipient {Recipient} is full (capacity {Capacity}); message {MessageId} was rejected.",
				Name,
				_pendingCapacity,
				pack.Message.MessageId);
			pack.Context?.Failure(new InvalidOperationException($"The in-memory pending queue for recipient '{Name}' is full (capacity {_pendingCapacity}); the message was rejected."));
			return;
		}

		_pending.Enqueue(pack);
		EnsurePumpRunning();
	}

	/// <summary>
	/// 待处理的消息包，由 <see cref="PumpAsync"/> 按入队顺序逐个处理。
	/// </summary>
	private readonly ConcurrentQueue<MessagePack> _pending = new();

	/// <summary>
	/// 待处理消息数量，用于无锁地判断队列是否超出容量。
	/// </summary>
	private int _pendingCount;

	/// <summary>
	/// 待处理队列容量上限；<c>0</c> 或负数表示不限制。
	/// </summary>
	private readonly int _pendingCapacity;

	/// <summary>
	/// 泵的运行标志（0 = 空闲，1 = 运行中），用于保证同一接收者内只有一个泵在消费队列。
	/// </summary>
	private int _pumping;

	/// <summary>
	/// 在泵未运行时启动它。
	/// </summary>
	/// <remarks>
	/// <see cref="Task.Run(Action)"/> 会捕获当前 <see cref="System.Threading.ExecutionContext"/>：
	/// 若首次投递发生在某个请求内，泵会继承该请求的异步状态。处理作用域虽按消息描述符
	/// 安装/恢复上下文，但长驻泵不应携带任何请求环境，因此统一抑制执行流启动，
	/// 与总线后台重试调度器的做法保持一致。
	/// </remarks>
	private void EnsurePumpRunning()
	{
		if (Interlocked.CompareExchange(ref _pumping, 1, 0) == 0)
		{
			using (ExecutionContext.SuppressFlow())
			{
				_ = Task.Run(PumpAsync);
			}
		}
	}

	/// <summary>
	/// 串行消费待处理队列，直到队列为空。
	/// </summary>
	private async Task PumpAsync()
	{
		try
		{
			while (_pending.TryDequeue(out var pack))
			{
				Interlocked.Decrement(ref _pendingCount);
				await ProcessAsync(pack).ConfigureAwait(false);
			}
		}
		finally
		{
			Interlocked.Exchange(ref _pumping, 0);

			// 置空闲后必须复查队列：否则与本次退出并发的 Enqueue 可能观察到"泵在运行"而不再启动泵，
			// 导致该消息永久滞留在队列中。
			if (!_pending.IsEmpty)
			{
				EnsurePumpRunning();
			}
		}
	}

	/// <summary>
	/// 处理单个消息包：标记处理器执行流、调用 <see cref="HandleAsync"/>，并触发确认事件与释放上下文。
	/// </summary>
	private async Task ProcessAsync(MessagePack pack)
	{
		// 调用方已取消：不再借用其作用域继续执行处理程序。
		if (pack.Aborted.IsCancellationRequested)
		{
			pack.Context?.Dispose();
			return;
		}

		var previous = _handlerChain.Value;
		_handlerChain.Value = new HandlerFrame(this, previous);

		try
		{
			try
			{
				await HandleAsync(pack.Message.Channel, pack.Message.Payload, pack.Context, pack.Aborted).ConfigureAwait(false);
			}
			catch (Exception exception)
			{
				// HandleAsync 自身已捕获处理程序异常并转为 context.Failure；
				// 这里仅兜底，避免后台任务出现未被观察到的异常。
				var context = pack.Context;
				Logger.LogError(exception, "Message '{Id}' pump error: {Message}", context?.MessageId, exception.Message);
			}

			try
			{
				MessageAcknowledged?.Invoke(this, new MessageAcknowledgedEventArgs(pack.Message, pack.Context));
			}
			finally
			{
				pack.Context?.Dispose();
			}
		}
		finally
		{
			_handlerChain.Value = previous;
		}
	}

	/// <summary>
	/// 处理接收到的消息，委托给 <see cref="IHandlerContext"/> 执行业务逻辑。
	/// 异常时会记录错误日志并通知 <see cref="MessageContext.Failure"/>，最终总是调用 <see cref="MessageContext.Complete(string)"/>。
	/// </summary>
	/// <param name="channel">消息通道。</param>
	/// <param name="message">消息负载。</param>
	/// <param name="context">消息上下文。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示消息处理异步操作的任务。</returns>
	protected virtual async Task HandleAsync(string channel, object message, MessageContext context, CancellationToken cancellationToken = default)
	{
		try
		{
			var result = await Handler.HandleAsync(channel, message, context, cancellationToken);
			context.Response(result);
		}
		catch (Exception exception)
		{
			Logger.LogError(exception, "Message '{Id}' Handle Error: {Message}", context.MessageId, exception.Message);
			context.Failure(exception);
		}
		finally
		{
			context.Complete(null);
		}
	}
}