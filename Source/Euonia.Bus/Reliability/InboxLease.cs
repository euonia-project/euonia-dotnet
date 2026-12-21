using Microsoft.Extensions.Logging;

namespace Nerosoft.Euonia.Bus;

/// <summary>
/// 在处理程序执行期间周期性续订收件箱处理租约。
/// </summary>
/// <remarks>
/// 租约时长为 <c>ttl</c>，每 <c>ttl / 3</c> 续订一次；释放后不再续订，记录随租约过期成为可回收的遗留记录。
/// </remarks>
internal sealed class InboxLease : IDisposable
{
	private readonly IInboxStore _store;
	private readonly string _messageId;
	private readonly string _handler;
	private readonly long _fence;
	private readonly TimeSpan _ttl;
	private readonly ILogger? _logger;
	private Timer? _timer;

	private InboxLease(IInboxStore store, string messageId, string handler, long fence, TimeSpan ttl, ILogger? logger)
	{
		_store = store;
		_messageId = messageId;
		_handler = handler;
		_fence = fence;
		_ttl = ttl;
		_logger = logger;
	}

	/// <summary>
	/// 立即续订一次租约，并启动后台续订。<paramref name="ttl"/> 不大于零时不做任何事。
	/// </summary>
	public static IDisposable Hold(IInboxStore store, string messageId, string handler, long fence, TimeSpan ttl, ILogger? logger = null)
	{
		if (ttl <= TimeSpan.Zero)
		{
			return NullLease.Instance;
		}

		var lease = new InboxLease(store, messageId, handler, fence, ttl, logger);
		lease.Renew();

		// 续租周期始终小于租约时长（约为其三分之一），保证首次周期性续租发生在到期之前。
		var period = TimeSpan.FromTicks(Math.Max(ttl.Ticks / 3, TimeSpan.TicksPerMillisecond));
		lease._timer = new Timer(_ => lease.Renew(), null, period, period);
		return lease;
	}

	private void Renew()
	{
		try
		{
			_store.RenewLease(_messageId, _handler, _fence, DateTime.Now + _ttl);
		}
		catch (Exception exception)
		{
			_logger?.LogWarning(exception, "Failed to renew the inbox lease for message {MessageId} handler {Handler}.", _messageId, _handler);
		}
	}

	/// <inheritdoc/>
	public void Dispose()
	{
		_timer?.Dispose();
		_timer = null;
	}

	private sealed class NullLease : IDisposable
	{
		public static readonly NullLease Instance = new();

		public void Dispose()
		{
		}
	}
}
