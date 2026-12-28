using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Nerosoft.Euonia.Bus;

/// <inheritdoc cref="IDeadLetterService"/>
internal sealed class DeadLetterService : IDeadLetterService
{
	private static readonly MethodInfo _redeliverMethod
		= Check.EnsureNotNull(typeof(DeadLetterService).GetMethod(nameof(RedeliverAsync), BindingFlags.Instance | BindingFlags.NonPublic), () => new MissingMethodException(nameof(RedeliverAsync)));

	/// <summary>
	/// 重放租约时长：重放进行中由定时器续租；进程崩溃后租约过期，记录可再次重放（至少一次语义）。
	/// </summary>
	private static readonly TimeSpan ReplayLeaseDuration = TimeSpan.FromMinutes(5);

	private readonly IServiceProvider _provider;
	private readonly IDeadLetterStore _store;
	private readonly MessageExecutionEnvironment _execution;
	private readonly ILogger? _logger;

	/// <summary>
	/// 初始化 <see cref="DeadLetterService"/> 类的新实例。
	/// </summary>
	/// <param name="store">死信存储。</param>
	/// <param name="provider">当前作用域的服务提供程序。</param>
	public DeadLetterService(IDeadLetterStore store, IServiceProvider provider)
	{
		_store = store;
		_provider = provider;
		_logger = provider.GetService<ILoggerFactory>()?.CreateLogger<DeadLetterService>();
		_execution = new MessageExecutionEnvironment(provider, _logger);
	}

	/// <inheritdoc/>
	public IReadOnlyList<DeadLetterEntry> GetAll()
	{
		return _store.GetAll();
	}

	/// <inheritdoc/>
	public DeadLetterEntry? Get(string messageId)
	{
		return string.IsNullOrWhiteSpace(messageId) ? null : _store.Get(messageId);
	}

	/// <inheritdoc/>
	public DeadLetterEntry? GetById(string id)
	{
		return string.IsNullOrWhiteSpace(id) ? null : _store.GetById(id);
	}

	/// <inheritdoc/>
	public Task<bool> ReplayAsync(string messageId, CancellationToken cancellationToken = default)
	{
		if (string.IsNullOrWhiteSpace(messageId))
		{
			return Task.FromResult(false);
		}

		var entry = _store.Get(messageId);
		return entry == null ? Task.FromResult(false) : ReplayEntryAsync(entry.Id, cancellationToken);
	}

	/// <inheritdoc/>
	public Task<bool> ReplayByIdAsync(string id, CancellationToken cancellationToken = default)
	{
		if (string.IsNullOrWhiteSpace(id))
		{
			return Task.FromResult(false);
		}

		return _store.GetById(id) == null ? Task.FromResult(false) : ReplayEntryAsync(id, cancellationToken);
	}

	/// <summary>
	/// 先原子认领重放权再执行；并发的重放请求只有一方能取得处理权，避免同一死信的副作用被重复执行。
	/// </summary>
	private async Task<bool> ReplayEntryAsync(string id, CancellationToken cancellationToken)
	{
		var now = DateTime.Now;
		if (!_store.TryBeginReplay(id, now, now + ReplayLeaseDuration, out var fence))
		{
			return false;
		}

		var entry = _store.GetById(id);
		if (entry == null)
		{
			return false;
		}

		var period = TimeSpan.FromTicks(ReplayLeaseDuration.Ticks / 3);
		using var heartbeat = new System.Threading.Timer(_ => RenewReplayLease(id, fence), null, period, period);

		try
		{
			if (entry.Source == DeadLetterSource.Inbox)
			{
				await ReplayInboxAsync(entry, cancellationToken);
			}
			else
			{
				await ReplayOutboxAsync(entry, cancellationToken);
			}
		}
		catch (Exception exception)
		{
			if (!_store.TryFailReplay(id, fence, exception.Message))
			{
				_logger?.LogWarning("Dead letter {Id} replay failed after its replay claim was taken over; the failure was not recorded.", id);
			}

			return false;
		}

		// 代数不匹配说明重放权已被转移（租约过期后他人接管），本次结果不再清除死信。
		return _store.TryCompleteReplay(id, fence);
	}

	private void RenewReplayLease(string id, long fence)
	{
		try
		{
			_store.RenewReplayLease(id, fence, DateTime.Now + ReplayLeaseDuration);
		}
		catch (Exception exception)
		{
			_logger?.LogWarning(exception, "Failed to renew the replay lease of dead letter {Id}.", id);
		}
	}

	/// <inheritdoc/>
	public bool Discard(string messageId)
	{
		return !string.IsNullOrWhiteSpace(messageId) && _store.Remove(messageId);
	}

	/// <inheritdoc/>
	public bool DiscardById(string id)
	{
		return !string.IsNullOrWhiteSpace(id) && _store.RemoveById(id);
	}

	/// <summary>
	/// 收件箱重放：直接经由处理程序上下文在原通道上重新处理，无需反射。
	/// </summary>
	private async Task ReplayInboxAsync(DeadLetterEntry entry, CancellationToken cancellationToken)
	{
		var handlerContext = Check.EnsureNotNull(_provider.GetService<IHandlerContext>(), () => new InvalidOperationException(string.Format(Resources.IDS_DEAD_LETTER_REPLAY_CONTEXT_MISSING, entry.MessageId, nameof(IHandlerContext))));

		var content = Check.EnsureNotNull(entry.Content, () => new InvalidOperationException(Resources.IDS_DEAD_LETTER_CONTENT_MISSING));
		using var context = new MessageContext(content)
		{
			ExecutionDescriptor = MessageExecutionDescriptor.Replay,
			Transport = "deadletter",
		};

		// 重放必须绕过收件箱去重：原条目仍以 DeadLettered 状态存在，
		// 走 HandleAsync 会因 Insert 返回 false 而跳过所有处理器，然后死信却被删除。
		if (handlerContext is DefaultHandlerContext defaultContext && !string.IsNullOrWhiteSpace(entry.Target))
		{
			await defaultContext.ReplayDeadLetterAsync(entry.Channel, content.Payload, context, entry.Target, cancellationToken);
			return;
		}

		await handlerContext.HandleAsync(entry.Channel, content.Payload, context, cancellationToken);
	}

	/// <summary>
	/// 发件箱重放：把信封重新交给原传输器投递。
	/// </summary>
	/// <remarks>
	/// <see cref="ITransporter.PublishAsync{TMessage}"/> 是泛型方法，而此处只知道负载的运行时类型，
	/// 因此需要按负载类型构造并调用泛型方法（与 <c>OutboxDispatcher</c> 的重投递路径一致）。
	/// </remarks>
	private Task ReplayOutboxAsync(DeadLetterEntry entry, CancellationToken cancellationToken)
	{
		var content = Check.EnsureNotNull(entry.Content, () => new InvalidOperationException(Resources.IDS_DEAD_LETTER_CONTENT_MISSING));
		var payloadType = EnvelopeTypeResolver.GetMessageType(content);
		var method = _redeliverMethod.MakeGenericMethod(payloadType);
		return method.Invoke(this, [entry, cancellationToken]) is Task task ? task : throw new InvalidOperationException(Resources.IDS_DEAD_LETTER_REPLAY_TASK_REQUIRED);
	}

	private Task RedeliverAsync<TMessage>(DeadLetterEntry entry, CancellationToken cancellationToken)
	{
		return _execution.RunAsync(
			MessageExecutionDescriptor.OutboxDispatch,
			null,
			async provider =>
			{
				var transporter = Check.EnsureNotNull(provider.GetKeyedService<ITransporter>(entry.Target), () => new MessageTransportException(string.Format(Resources.IDS_TRANSPORT_NOT_REGISTERED, entry.Target)));

				if (entry.Content is not IMessageEnvelope<TMessage> content)
				{
					throw new InvalidOperationException(string.Format(Resources.IDS_DEAD_LETTER_CONTENT_TYPE_MISMATCH, typeof(IMessageEnvelope<TMessage>).FullName, entry.Content?.GetType().FullName ?? "null"));
				}

				await transporter.PublishAsync(content, cancellationToken).ConfigureAwait(false);
			});
	}
}
