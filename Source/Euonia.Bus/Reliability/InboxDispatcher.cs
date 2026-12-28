using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nerosoft.Euonia.Bus.Telemetry;

namespace Nerosoft.Euonia.Bus;

/// <summary>
/// 收件箱（Inbox）后台调度器，定期扫描执行失败的处理记录并重新执行。
/// </summary>
/// <remarks>
/// 调度器由 <see cref="DefaultHandlerContext"/> 在构造时创建并启动；依赖 <see cref="System.Threading.Timer"/> 定时轮询
/// <see cref="IInboxStore.GetFailedMessages"/>，使用互斥锁保证同一时刻只有一个扫描周期在运行。
/// 每个轮询周期与每次重执行都创建独立作用域并从中解析存储，调度器本身不捕获 scoped 服务。
/// </remarks>
internal sealed class InboxDispatcher : IDisposable
{
	private readonly IServiceProvider _provider;
	private readonly IInboxStore? _storeOverride;
	private readonly InboxOptions _options;
	private readonly ConcurrentDictionary<string, List<HandlerRegistration>> _container;
	private readonly ILogger? _logger;
	private readonly MessageExecutionEnvironment _execution;
	private readonly IServiceProviderIsService? _serviceProbe;
	private Timer? _timer;
	private int _running;

	/// <summary>
	/// 初始化 <see cref="InboxDispatcher"/> 类的新实例。
	/// </summary>
	/// <param name="provider">宿主容器，用于创建轮询与执行作用域。</param>
	/// <param name="store">收件箱存储覆盖；传 <c>null</c> 时按作用域解析。</param>
	/// <param name="options">收件箱配置选项。</param>
	/// <param name="container">已注册处理程序的容器（与 <see cref="DefaultHandlerContext"/> 共享）。</param>
	public InboxDispatcher(IServiceProvider provider, IInboxStore? store, InboxOptions options, ConcurrentDictionary<string, List<HandlerRegistration>> container)
	{
		_provider = provider;
		_storeOverride = store;
		_options = options ?? new InboxOptions();
		_container = container;
		_logger = provider.GetService<ILoggerFactory>()?.CreateLogger<InboxDispatcher>();
		_execution = new MessageExecutionEnvironment(provider, _logger);
		_serviceProbe = provider.GetService<IServiceProviderIsService>();
	}

	/// <summary>
	/// 启动轮询定时器。收件箱未启用或无法确定存储注册时不执行任何操作。
	/// </summary>
	public void Start()
	{
		if (!_options.Enabled)
		{
			return;
		}

		if (_storeOverride == null && _serviceProbe != null && !_serviceProbe.IsService(typeof(IInboxStore)))
		{
			return;
		}

		var interval = _options.PollingInterval > TimeSpan.Zero ? _options.PollingInterval : TimeSpan.FromSeconds(60);
		_timer = new Timer(OnTimerTick, null, interval, interval);
	}

	private void OnTimerTick(object? state)
	{
		if (Interlocked.Exchange(ref _running, 1) == 1)
		{
			return;
		}

		BackgroundExecution.Run(RetryAllAsync);
	}

	/// <summary>
	/// 重试所有执行失败的处理记录。
	/// </summary>
	public async Task RetryAllAsync()
	{
		IServiceScope? scope = null;
		IInboxStore? store = null;

		try
		{
			scope = _provider.CreateScope();
			store = _storeOverride ?? scope.ServiceProvider.GetService<IInboxStore>();
			if (store == null)
			{
				return;
			}

			var deadLetterStore = scope.ServiceProvider.GetService<IDeadLetterStore>();

			// 无原子能力的存储不能保证处理权互斥：不进行回收与重试（fail closed），仅保留清理。
			var atomic = store is IAtomicInboxStore;
			if (!atomic)
			{
				_logger?.LogWarning("Inbox store {Store} does not implement {Interface}; inbox retries, reclaims and dead-lettering are disabled to prevent duplicate execution.", store.GetType().FullName, nameof(IAtomicInboxStore));
			}
			else
			{
				// 回收崩溃遗留的 Pending 记录，否则重复投递会被去重丢弃、消息永久丢失。
				ReclaimAbandonedPending(store);
				// 恢复上轮在死信存储写入或终态确认前中断的交接。
				CompletePendingDeadLetterHandoffs(store, deadLetterStore);
			}

			// 每轮顺带按保留策略清理已终结的旧条目，避免内存实现无界增长。
			CleanupExpired(store);

			if (!atomic)
			{
				return;
			}

			var items = store.GetFailedMessages();
			if (items == null || items.Count == 0)
			{
				return;
			}

			var tasks = new List<Task>(items.Count);
			foreach (var item in items)
			{
				var entry = store.GetAndCache(item.MessageId);
				if (entry == null)
				{
					continue;
				}

				if (!_container.TryGetValue(entry.Channel, out var registrations) || registrations is not { Count: > 0 })
				{
					_logger?.LogWarning("Inbox message {MessageId} has no handler registered on channel {Channel}; it will be moved to the dead letter store.", item.MessageId, entry.Channel);
					DeadLetter(store, deadLetterStore, entry, item, Resources.IDS_INBOX_NO_HANDLER_REGISTERED);
					continue;
				}

				var registration = registrations.FirstOrDefault(r => string.Equals(r.Name, item.Name, StringComparison.Ordinal));
				if (registration == null)
				{
					_logger?.LogWarning("Inbox message {MessageId} has no handler named {Handler} on channel {Channel}; it will be moved to the dead letter store.", item.MessageId, item.Name, entry.Channel);
					DeadLetter(store, deadLetterStore, entry, item, Resources.IDS_INBOX_HANDLER_NOT_REGISTERED);
					continue;
				}

				if (!CanRetry(item))
				{
					DeadLetter(store, deadLetterStore, entry, item, item.Error);
					continue;
				}

				tasks.Add(ExecuteSafeAsync(registration, entry, item));
			}

			if (tasks.Count > 0)
			{
				await Task.WhenAll(tasks);
			}
		}
		catch (Exception exception)
		{
			_logger?.LogError(exception, "Inbox retry failed: {Error}", exception.Message);
		}
		finally
		{
			Interlocked.Exchange(ref _running, 0);

			try
			{
				store?.ClearCache();
				scope?.Dispose();
			}
			catch (Exception exception)
			{
				_logger?.LogWarning(exception, "Failed to release the inbox retry scope.");
			}
		}
	}

	private async Task ExecuteSafeAsync(HandlerRegistration registration, InboxEntry entry, InboxHandler item)
	{
		BusTelemetry.InboxRetries.Add(1, new TagList { { "messaging.channel", entry.Channel } });

		try
		{
			await ExecuteAsync(registration, entry);
		}
		catch (Exception exception)
		{
			_logger?.LogWarning(exception, "Failed to redeliver inbox message {MessageId} for handler {Handler}.", item.MessageId, item.Name);
		}
	}

	/// <summary>
	/// 尝试认领处理权。禁用租约（时长不大于零）时仍必须互斥认领，但租约永不过期，因此不会被回收。
	/// </summary>
	private bool TryAcquire(IInboxStore store, string messageId, string handler, out long fence)
	{
		var now = DateTime.Now;
		var ttl = _options.PendingReclaimGracePeriod;
		var expiresAt = ttl > TimeSpan.Zero ? now + ttl : DateTime.MaxValue;
		return store.TryAcquireLease(messageId, handler, now, expiresAt, _options.MaxRetryAttempts, out fence);
	}

	/// <summary>
	/// 把处理租约已过期（进程已停止续租）的 Pending 处理程序条件回收为失败，使其进入正常重试流程。
	/// </summary>
	private void ReclaimAbandonedPending(IInboxStore store)
	{
		if (_options.PendingReclaimGracePeriod <= TimeSpan.Zero)
		{
			return;
		}

		try
		{
			var now = DateTime.Now;
			foreach (var item in store.GetPendingMessages(now))
			{
				// 条件回收：候选记录在读取后可能已被续订，由存储在原子检查租约后再转换状态。
				if (store.TryReclaim(item.MessageId, item.Name, now, "Pending handler lease expired (process restart); reclaimed for retry."))
				{
					_logger?.LogWarning("Reclaimed abandoned inbox handler {Handler} for message {MessageId}.", item.Name, item.MessageId);
				}
			}
		}
		catch (Exception exception)
		{
			_logger?.LogWarning(exception, "Failed to reclaim abandoned inbox entries.");
		}
	}

	private bool CanRetry(InboxHandler item)
	{
		return _options.MaxRetryAttempts <= 0 || item.RetryAttempts <= _options.MaxRetryAttempts;
	}

	/// <summary>
	/// 按 <see cref="InboxOptions.RetentionPeriod"/> 清理已终结的旧条目。
	/// </summary>
	/// <remarks>
	/// 清理失败不应影响本轮重执行，因此仅记录警告。
	/// </remarks>
	private void CleanupExpired(IInboxStore store)
	{
		if (store == null || _options.RetentionPeriod <= TimeSpan.Zero)
		{
			return;
		}

		try
		{
			store.Cleanup(DateTime.Now - _options.RetentionPeriod);
		}
		catch (Exception exception)
		{
			_logger?.LogWarning(exception, "Failed to clean up expired inbox entries.");
		}
	}

	/// <summary>
	/// 将处理记录转入死信：标记为 <see cref="InboxHandlerStatus.DeadLettered"/>
	/// （从而被 <see cref="IInboxStore.GetFailedMessages"/> 排除，不再被每轮轮询重复扫描），
	/// 并在已注册死信存储时写入一条死信记录。
	/// </summary>
	/// <param name="store">收件箱存储。</param>
	/// <param name="deadLetterStore">死信存储；未注册时为 <c>null</c>。</param>
	/// <param name="entry">消息条目。</param>
	/// <param name="item">处理记录快照。</param>
	/// <param name="error">转入死信的原因；重试耗尽时使用最后一次错误。</param>
	private void DeadLetter(IInboxStore store, IDeadLetterStore? deadLetterStore, InboxEntry entry, InboxHandler item, string? error)
	{
		if (deadLetterStore == null)
		{
			if (store.TryMarkAsDeadLettered(entry.MessageId, item.Name, error ?? string.Empty))
			{
				BusTelemetry.InboxDeadLettered.Add(1, new TagList { { "messaging.channel", entry.Channel } });
				_logger?.LogWarning("Inbox message {MessageId} for handler {Handler} was moved to the dead letter state ({Error}) but no IDeadLetterStore is registered. Register one (e.g. services.AddInMemoryDeadLetters()) to capture dead letters.", item.MessageId, item.Name, error);
			}
			return;
		}

		// 先在 Inbox 原子认领交接权，阻止其他实例重试；死信写入失败时保留中间状态供后续轮询恢复。
		if (!store.TryBeginDeadLetterHandoff(entry.MessageId, item.Name, error ?? string.Empty))
		{
			_logger?.LogDebug("Inbox handler {Handler} for message {MessageId} is no longer failed; skipping dead-letter hand-off.", item.Name, entry.MessageId);
			return;
		}

		CompleteDeadLetterHandoff(store, deadLetterStore, entry.MessageId, item.Name);
	}

	/// <summary>
	/// 恢复并完成尚未交接到死信存储的 Inbox 记录。
	/// </summary>
	private void CompletePendingDeadLetterHandoffs(IInboxStore store, IDeadLetterStore? deadLetterStore)
	{
		if (deadLetterStore == null)
		{
			try
			{
				if (store.GetDeadLetterHandoffMessages().Count > 0)
				{
					_logger?.LogWarning("Inbox has pending dead-letter hand-offs, but no {Store} is registered; the records will be retained until the store is available.", nameof(IDeadLetterStore));
				}
			}
			catch (Exception exception)
			{
				_logger?.LogWarning(exception, "Failed to inspect pending inbox dead-letter hand-offs.");
			}

			return;
		}

		try
		{
			foreach (var item in store.GetDeadLetterHandoffMessages())
			{
				CompleteDeadLetterHandoff(store, deadLetterStore, item.MessageId, item.Name);
			}
		}
		catch (Exception exception)
		{
			_logger?.LogWarning(exception, "Failed to recover pending inbox dead-letter hand-offs.");
		}
	}

	/// <summary>
	/// 幂等写入死信后，将 Inbox 中间状态条件推进为终态。
	/// </summary>
	private void CompleteDeadLetterHandoff(IInboxStore store, IDeadLetterStore deadLetterStore, string messageId, string handlerName)
	{
		try
		{
			// 使用直接读取而非 GetAndCache，避免从当前轮询缓存取得交接前的 Failed 快照。
			var entry = store.Get(messageId);
			var item = entry?.GetHandler(handlerName);
			if (entry == null || item is not { Status: InboxHandlerStatus.DeadLetterHandoffPending })
			{
				return;
			}

			// Add 按 DeadLetterEntry.Id 幂等；若进程在 Add 后、完成源状态前崩溃，下一轮可安全重试。
			deadLetterStore.Add(new DeadLetterEntry
			{
				MessageId = entry.MessageId,
				Channel = entry.Channel,
				MessageType = entry.MessageType,
				Content = entry.Content,
				Source = DeadLetterSource.Inbox,
				Target = item.Name,
				Error = item.Error,
				RetryAttempts = item.RetryAttempts,
			});

			if (!store.TryCompleteDeadLetterHandoff(messageId, handlerName))
			{
				_logger?.LogWarning("Dead letter for inbox message {MessageId} handler {Handler} was persisted, but the hand-off state could not be completed; it will be reconciled on the next poll.", messageId, handlerName);
				return;
			}

			BusTelemetry.InboxDeadLettered.Add(1, new TagList { { "messaging.channel", entry.Channel } });
			_logger?.LogWarning("Inbox message {MessageId} for handler {Handler} was moved to the dead letter store ({Error}).", messageId, handlerName, item.Error);
		}
		catch (Exception exception)
		{
			_logger?.LogError(exception, "Failed to hand inbox message {MessageId} for handler {Handler} over to the dead letter store; the hand-off remains pending for retry.", messageId, handlerName);
		}
	}

	private async Task ExecuteAsync(HandlerRegistration registration, InboxEntry entry)
	{
		var context = new MessageContext(Check.EnsureNotNull(entry.Content, () => new InvalidOperationException(Resources.IDS_INBOX_ENTRY_CONTENT_MISSING)))
		{
			Transport = "inbox",
		};

		// 重执行按原消息的身份进行，而不是触发本轮重试的调用方身份。
		await _execution.RunAsync(
			MessageExecutionDescriptor.Replay,
			context,
			async provider =>
			{
				var store = _storeOverride ?? provider.GetService<IInboxStore>();
				var fence = 0L;
				if (store != null && !TryAcquire(store, entry.MessageId, registration.Name, out fence))
				{
					// 其他实例已认领该处理程序（或记录已终结）：本实例不得再次执行，避免重复副作用。
					_logger?.LogInformation("Inbox handler {Handler} for message {MessageId} is owned by another worker; skipping retry.", registration.Name, entry.MessageId);
					return;
				}

				var handler = registration.Factory(provider);
				using var lease = store == null
					? null
					: InboxLease.Hold(store, entry.MessageId, registration.Name, fence, _options.PendingReclaimGracePeriod, _logger);
				try
				{
					await handler(entry.Content.Payload, context, CancellationToken.None);
					store?.MarkAsSuccess(entry.MessageId, registration.Name, fence);
				}
				catch (Exception exception)
				{
					store?.MarkAsFailed(entry.MessageId, registration.Name, fence, exception.Message);
				}
			}).ConfigureAwait(false);
	}

	/// <inheritdoc/>
	public void Dispose()
	{
		_timer?.Dispose();
		_timer = null;
	}
}
