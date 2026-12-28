using System.Diagnostics.CodeAnalysis;

namespace Nerosoft.Euonia.Threading;

/// <summary>
/// 表示一个线程安全、按到期时间出队的进程内定时队列。
/// </summary>
/// <typeparam name="T">队列中条目的值类型。</typeparam>
/// <remarks>
/// <para>条目按到期时间升序出队；到期时间相同的条目按入队顺序出队。到期前条目保留在队列中，可以用 <see cref="TimeQueueEntry{T}.TryCancel"/> 取消。</para>
/// <para>队列不自动执行回调。调用方可使用 <see cref="DequeueAsync"/> 等待下一个到期条目，或使用 <see cref="TryDequeue"/> 非阻塞取出。</para>
/// <para>内部使用 <see cref="TimeProvider"/> 的单调时间戳计算等待时长，并通过单个定时器唤醒等待者；队列不保存到磁盘，也不提供跨进程语义。</para>
/// </remarks>
public sealed class TimeQueue<T> : IDisposable, IAsyncDisposable
{
	// .NET 定时器单次到期时间上限为 uint.MaxValue - 1 毫秒，超过上限时在回调中重新分段设置。
	private static readonly TimeSpan MaxTimerDelay = TimeSpan.FromMilliseconds(uint.MaxValue - 1d);

	private readonly object _sync = new();
	private readonly TimeProvider _timeProvider;
	private readonly long _originTimestamp;
	private readonly PriorityQueue<TimeQueueEntry<T>, QueuePriority> _queue = new();
	private readonly ITimer _timer;

	private TaskCompletionSource<bool> _signal = CreateSignal();
	private long _nextSequence;
	private int _activeCount;
	private int _waiterCount;
	private bool _completed;
	private bool _disposed;

	/// <summary>
	/// 初始化 <see cref="TimeQueue{T}"/> 的新实例。
	/// </summary>
	/// <param name="timeProvider">用于读取时间和创建定时器的提供程序；为 <c>null</c> 时使用 <see cref="TimeProvider.System"/>。</param>
	public TimeQueue(TimeProvider? timeProvider = null)
	{
		_timeProvider = timeProvider ?? TimeProvider.System;
		_originTimestamp = _timeProvider.GetTimestamp();
		_timer = _timeProvider.CreateTimer(_ => OnTimer(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
	}

	/// <summary>
	/// 获取当前等待交付的条目数量。已取消、已出队或已因释放而移除的条目不计入。
	/// </summary>
	public int Count
	{
		get
		{
			lock (_sync)
			{
				return _activeCount;
			}
		}
	}

	/// <summary>
	/// 获取是否已调用 <see cref="Complete"/> 或已释放队列。完成或释放后不能再入队。
	/// </summary>
	public bool IsCompleted
	{
		get
		{
			lock (_sync)
			{
				return _completed || _disposed;
			}
		}
	}

	/// <summary>
	/// 获取最早等待交付条目的到期时间；没有等待交付的条目或队列已释放时为 <c>null</c>。
	/// </summary>
	public DateTimeOffset? NextDueTime
	{
		get
		{
			lock (_sync)
			{
				if (_disposed || _activeCount == 0)
				{
					return null;
				}

				PruneCanceledRootLocked();
				return _queue.TryPeek(out var entry, out _) ? entry.DueTime : null;
			}
		}
	}

	/// <summary>
	/// 将条目立即入队，等价于使用零延迟。
	/// </summary>
	/// <param name="item">要入队的值。</param>
	/// <returns>表示该条目的句柄，可用于在出队前取消。</returns>
	/// <exception cref="InvalidOperationException">队列已调用 <see cref="Complete"/>。</exception>
	/// <exception cref="ObjectDisposedException">队列已释放。</exception>
	public TimeQueueEntry<T> Enqueue(T item)
	{
		lock (_sync)
		{
			ThrowIfCannotEnqueueLocked();
			var dueTime = _timeProvider.GetUtcNow();
			var elapsedTicks = GetElapsedTicksLocked();
			return EnqueueLocked(item, dueTime, elapsedTicks);
		}
	}

	/// <summary>
	/// 将条目入队，并在指定延迟后使其可被取出。
	/// </summary>
	/// <param name="item">要入队的值。</param>
	/// <param name="delay">从入队时起等待的延迟；零表示立即可取，不能为负数。</param>
	/// <returns>表示该条目的句柄，可用于在出队前取消。</returns>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="delay"/> 为负数，或其换算结果超出 <see cref="DateTimeOffset"/> 支持的范围。</exception>
	/// <exception cref="InvalidOperationException">队列已调用 <see cref="Complete"/>。</exception>
	/// <exception cref="ObjectDisposedException">队列已释放。</exception>
	public TimeQueueEntry<T> Enqueue(T item, TimeSpan delay)
	{
		if (delay < TimeSpan.Zero)
		{
			throw new ArgumentOutOfRangeException(nameof(delay), delay, Resources.IDS_DELAY_CANNOT_BE_NEGATIVE);
		}

		lock (_sync)
		{
			ThrowIfCannotEnqueueLocked();
			var now = _timeProvider.GetUtcNow();
			DateTimeOffset dueTime;
			try
			{
				dueTime = now.Add(delay);
			}
			catch (ArgumentOutOfRangeException)
			{
				throw new ArgumentOutOfRangeException(nameof(delay), delay, Resources.IDS_DELAY_OUT_OF_RANGE);
			}

			var elapsedTicks = GetElapsedTicksLocked();
			var dueElapsedTicks = AddTicksSaturating(elapsedTicks, delay.Ticks);
			return EnqueueLocked(item, dueTime, dueElapsedTicks);
		}
	}

	/// <summary>
	/// 将条目入队，并在指定的绝对时刻之后使其可被取出。
	/// </summary>
	/// <param name="item">要入队的值。</param>
	/// <param name="dueTime">到期时刻；比较按 UTC 时刻进行，已到或已过时立即可取。</param>
	/// <returns>表示该条目的句柄，可用于在出队前取消。</returns>
	/// <exception cref="InvalidOperationException">队列已调用 <see cref="Complete"/>。</exception>
	/// <exception cref="ObjectDisposedException">队列已释放。</exception>
	public TimeQueueEntry<T> Enqueue(T item, DateTimeOffset dueTime)
	{
		lock (_sync)
		{
			ThrowIfCannotEnqueueLocked();
			var now = _timeProvider.GetUtcNow();
			var elapsedTicks = GetElapsedTicksLocked();
			var dueElapsedTicks = elapsedTicks;
			if (dueTime > now)
			{
				dueElapsedTicks = AddTicksSaturating(elapsedTicks, (dueTime - now).Ticks);
			}

			return EnqueueLocked(item, dueTime, dueElapsedTicks);
		}
	}

	/// <summary>
	/// 尝试非阻塞取出当前已到期的队首条目。
	/// </summary>
	/// <param name="entry">成功时返回被取出的条目；否则为 <c>null</c>。</param>
	/// <returns>如果取出了到期条目则为 <c>true</c>；否则为 <c>false</c>。</returns>
	/// <exception cref="ObjectDisposedException">队列已释放。</exception>
	public bool TryDequeue([NotNullWhen(true)] out TimeQueueEntry<T>? entry)
	{
		lock (_sync)
		{
			ObjectDisposedException.ThrowIf(_disposed, this);
			entry = TakeDueEntryLocked(GetElapsedTicksLocked());
			return entry is not null;
		}
	}

	/// <summary>
	/// 异步等待并取出下一个到期条目。
	/// </summary>
	/// <param name="cancellationToken">用于取消本次等待的令牌；取消不会移除队列中的任何条目。</param>
	/// <returns>到期条目；如果队列已完成且没有有效条目，则为 <c>null</c>。</returns>
	/// <exception cref="OperationCanceledException">等待被 <paramref name="cancellationToken"/> 取消。</exception>
	/// <exception cref="ObjectDisposedException">等待期间或调用前队列已释放。</exception>
	public ValueTask<TimeQueueEntry<T>?> DequeueAsync(CancellationToken cancellationToken = default)
	{
		lock (_sync)
		{
			ObjectDisposedException.ThrowIf(_disposed, this);
			cancellationToken.ThrowIfCancellationRequested();

			var entry = TakeDueEntryLocked(GetElapsedTicksLocked());
			if (entry is not null)
			{
				return ValueTask.FromResult<TimeQueueEntry<T>?>(entry);
			}

			if (_completed && _activeCount == 0)
			{
				return ValueTask.FromResult<TimeQueueEntry<T>?>(null);
			}
		}

		return WaitForEntryAsync(cancellationToken);
	}

	/// <summary>
	/// 停止接受新的条目。已入队的条目仍会按原到期时间交付，排空后 <see cref="DequeueAsync"/> 返回 <c>null</c>。
	/// </summary>
	/// <remarks>此方法可重复调用。</remarks>
	/// <exception cref="ObjectDisposedException">队列已释放。</exception>
	public void Complete()
	{
		lock (_sync)
		{
			ObjectDisposedException.ThrowIf(_disposed, this);
			if (_completed)
			{
				return;
			}

			_completed = true;
			PulseLocked();
		}
	}

	/// <summary>
	/// 释放队列：取消所有等待中的条目句柄、清空队列、释放内部定时器，并唤醒等待者使其收到 <see cref="ObjectDisposedException"/>。
	/// </summary>
	/// <remarks>此方法可重复调用。</remarks>
	public void Dispose()
	{
		ITimer? timer;
		lock (_sync)
		{
			if (_disposed)
			{
				return;
			}

			_disposed = true;
			foreach (var (entry, _) in _queue.UnorderedItems)
			{
				entry.TryMarkCanceled();
			}

			_queue.Clear();
			_activeCount = 0;
			timer = _timer;
			PulseLocked();
		}

		timer.Dispose();
		GC.SuppressFinalize(this);
	}

	/// <summary>
	/// 异步释放队列；与 <see cref="Dispose"/> 执行相同的同步清理。
	/// </summary>
	/// <returns>表示释放完成的任务。</returns>
	public ValueTask DisposeAsync()
	{
		Dispose();
		return ValueTask.CompletedTask;
	}

	/// <summary>
	/// 在条目仍为待处理状态时取消它；由 <see cref="TimeQueueEntry{T}.TryCancel"/> 调用。
	/// </summary>
	internal bool TryCancel(TimeQueueEntry<T> entry)
	{
		lock (_sync)
		{
			if (_disposed || !entry.TryMarkCanceled())
			{
				return false;
			}

			_activeCount--;
			if (_activeCount == 0)
			{
				_queue.Clear();
			}
			else
			{
				PruneCanceledRootLocked();
			}

			var elapsedNow = GetElapsedTicksLocked();
			PulseLocked();
			ArmTimerLocked(elapsedNow);
			return true;
		}
	}

	private async ValueTask<TimeQueueEntry<T>?> WaitForEntryAsync(CancellationToken cancellationToken)
	{
		while (true)
		{
			Task signal;
			lock (_sync)
			{
				ObjectDisposedException.ThrowIf(_disposed, this);
				cancellationToken.ThrowIfCancellationRequested();

				var elapsedNow = GetElapsedTicksLocked();
				var entry = TakeDueEntryLocked(elapsedNow);
				if (entry is not null)
				{
					return entry;
				}

				if (_completed && _activeCount == 0)
				{
					return null;
				}

				_waiterCount++;
				signal = _signal.Task;
				ArmTimerLocked(elapsedNow);
			}

			try
			{
				await signal.WaitAsync(cancellationToken).ConfigureAwait(false);
			}
			finally
			{
				lock (_sync)
				{
					_waiterCount--;
				}
			}
		}
	}

	private TimeQueueEntry<T> EnqueueLocked(T item, DateTimeOffset dueTime, long dueElapsedTicks)
	{
		var sequence = _nextSequence++;
		var entry = new TimeQueueEntry<T>(this, item, dueTime, dueElapsedTicks);
		_queue.Enqueue(entry, new QueuePriority(dueElapsedTicks, sequence));
		_activeCount++;

		var elapsedNow = GetElapsedTicksLocked();
		if (dueElapsedTicks <= elapsedNow)
		{
			PulseLocked();
		}

		ArmTimerLocked(elapsedNow);
		return entry;
	}

	private TimeQueueEntry<T>? TakeDueEntryLocked(long elapsedNow)
	{
		while (_queue.TryPeek(out var candidate, out _))
		{
			if (!candidate.IsPending)
			{
				_queue.Dequeue();
				continue;
			}

			if (candidate.DueAtElapsedTicks > elapsedNow)
			{
				return null;
			}

			_queue.Dequeue();
			if (!candidate.TryMarkDequeued())
			{
				continue;
			}

			_activeCount--;
			if (_activeCount == 0)
			{
				_queue.Clear();
			}
			else
			{
				PruneCanceledRootLocked();
			}

			AfterDequeuedLocked(elapsedNow);
			return candidate;
		}

		return null;
	}

	private void AfterDequeuedLocked(long elapsedNow)
	{
		var hasDueEntry = _queue.TryPeek(out var next, out _) && next.DueAtElapsedTicks <= elapsedNow;
		if (hasDueEntry || (_completed && _activeCount == 0))
		{
			PulseLocked();
		}

		ArmTimerLocked(elapsedNow);
	}

	private void OnTimer()
	{
		lock (_sync)
		{
			if (_disposed)
			{
				return;
			}

			var elapsedNow = GetElapsedTicksLocked();
			PulseLocked();
			ArmTimerLocked(elapsedNow);
		}
	}

	private void ArmTimerLocked(long elapsedNow)
	{
		if (_disposed)
		{
			return;
		}

		PruneCanceledRootLocked();
		if (_queue.TryPeek(out var next, out _) && next.DueAtElapsedTicks > elapsedNow)
		{
			var remaining = TimeSpan.FromTicks(next.DueAtElapsedTicks - elapsedNow);
			if (remaining > MaxTimerDelay)
			{
				remaining = MaxTimerDelay;
			}

			_timer.Change(remaining, Timeout.InfiniteTimeSpan);
		}
		else
		{
			_timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
		}
	}

	private void PruneCanceledRootLocked()
	{
		if (_activeCount == 0)
		{
			if (_queue.Count > 0)
			{
				_queue.Clear();
			}

			return;
		}

		while (_queue.TryPeek(out var entry, out _) && !entry.IsPending)
		{
			_queue.Dequeue();
		}
	}

	private void PulseLocked()
	{
		if (_waiterCount == 0)
		{
			return;
		}

		var signal = _signal;
		_signal = CreateSignal();
		signal.TrySetResult(true);
	}

	private long GetElapsedTicksLocked()
	{
		return _timeProvider.GetElapsedTime(_originTimestamp, _timeProvider.GetTimestamp()).Ticks;
	}

	private static long AddTicksSaturating(long left, long right)
	{
		var sum = left + right;
		return right > 0 && sum < left ? long.MaxValue : sum;
	}

	private static TaskCompletionSource<bool> CreateSignal()
	{
		return new(TaskCreationOptions.RunContinuationsAsynchronously);
	}

	private void ThrowIfCannotEnqueueLocked()
	{
		ObjectDisposedException.ThrowIf(_disposed, this);
		if (_completed)
		{
			throw new InvalidOperationException(Resources.IDS_TIME_QUEUE_ENQUEUE_COMPLETED);
		}
	}

	private readonly struct QueuePriority : IComparable<QueuePriority>
	{
		public QueuePriority(long dueAtElapsedTicks, long sequence)
		{
			DueAtElapsedTicks = dueAtElapsedTicks;
			Sequence = sequence;
		}

		private long DueAtElapsedTicks { get; }

		private long Sequence { get; }

		public int CompareTo(QueuePriority other)
		{
			var result = DueAtElapsedTicks.CompareTo(other.DueAtElapsedTicks);
			return result != 0 ? result : Sequence.CompareTo(other.Sequence);
		}
	}
}

/// <summary>
/// 表示 <see cref="TimeQueue{T}"/> 中的一个条目。条目从入队起为待处理状态，之后只能迁移为已出队或已取消。
/// </summary>
/// <typeparam name="T">条目的值类型。</typeparam>
public sealed class TimeQueueEntry<T>
{
	private const int PendingState = 0;
	private const int DequeuedState = 1;
	private const int CanceledState = 2;

	private readonly TimeQueue<T> _owner;
	private int _state;

	internal TimeQueueEntry(TimeQueue<T> owner, T value, DateTimeOffset dueTime, long dueAtElapsedTicks)
	{
		_owner = owner;
		Value = value;
		DueTime = dueTime;
		DueAtElapsedTicks = dueAtElapsedTicks;
	}

	/// <summary>
	/// 获取入队时传入的值。
	/// </summary>
	public T Value { get; }

	/// <summary>
	/// 获取条目的到期时间。相对延迟入队的条目以入队时读取的 UTC 时间加上延迟计算。
	/// </summary>
	public DateTimeOffset DueTime { get; }

	/// <summary>
	/// 获取条目是否仍在队列中等待到期交付。
	/// </summary>
	public bool IsPending => Volatile.Read(ref _state) == PendingState;

	internal long DueAtElapsedTicks { get; }

	/// <summary>
	/// 尝试取消该条目。仅在条目仍为待处理且所属队列尚未释放时成功。
	/// </summary>
	/// <returns>如果本次调用取消了条目则为 <c>true</c>；如果条目已出队、已取消或队列已释放则为 <c>false</c>。</returns>
	public bool TryCancel()
	{
		return _owner.TryCancel(this);
	}

	internal bool TryMarkDequeued()
	{
		return Interlocked.CompareExchange(ref _state, DequeuedState, PendingState) == PendingState;
	}

	internal bool TryMarkCanceled()
	{
		return Interlocked.CompareExchange(ref _state, CanceledState, PendingState) == PendingState;
	}
}
