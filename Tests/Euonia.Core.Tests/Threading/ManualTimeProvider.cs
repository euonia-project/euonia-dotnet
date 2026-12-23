namespace Nerosoft.Euonia.Core.Tests.Threading;

/// <summary>
/// 测试用可控时间提供程序：墙钟与单调时间可以分别推进，定时器只在单调时间越过到期点时触发。
/// </summary>
internal sealed class ManualTimeProvider : TimeProvider
{
	// 与 BCL 定时器支持的单次最大到期时间一致，用于捕获误传给定时器的超限延迟。
	private static readonly TimeSpan MaxTimerDelay = TimeSpan.FromMilliseconds(uint.MaxValue - 1d);

	private readonly object _gate = new();
	private readonly List<ManualTimer> _timers = new();
	private DateTimeOffset _utcNow;
	private long _elapsedTicks;
	private long _nextTimerId;

	public ManualTimeProvider(DateTimeOffset utcNow)
	{
		_utcNow = utcNow;
	}

	/// <summary>
	/// 获取当前墙钟时间（不推进）。
	/// </summary>
	public DateTimeOffset UtcNow
	{
		get
		{
			lock (_gate)
			{
				return _utcNow;
			}
		}
	}

	/// <summary>
	/// 获取当前已设置到期时间且尚未释放的定时器数量。
	/// </summary>
	public int ArmedTimerCount
	{
		get
		{
			lock (_gate)
			{
				return _timers.Count(static timer => timer.IsArmed);
			}
		}
	}

	public override DateTimeOffset GetUtcNow()
	{
		lock (_gate)
		{
			return _utcNow;
		}
	}

	public override long GetTimestamp()
	{
		lock (_gate)
		{
			return _elapsedTicks;
		}
	}

	// 时间戳单位设为 100ns（TimeSpan 的 tick），让默认的 GetElapsedTime 直接按该频率换算。
	public override long TimestampFrequency => TimeSpan.TicksPerSecond;

	public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
	{
		ArgumentNullException.ThrowIfNull(callback);

		lock (_gate)
		{
			var timer = new ManualTimer(this, callback, state, _nextTimerId++, _elapsedTicks, dueTime, period);
			_timers.Add(timer);
			return timer;
		}
	}

	/// <summary>
	/// 同时推进墙钟与单调时间，并按到期顺序触发到期的定时器。
	/// </summary>
	public void Advance(TimeSpan delta)
	{
		if (delta < TimeSpan.Zero)
		{
			throw new ArgumentOutOfRangeException(nameof(delta), delta, "时间不能倒退。");
		}

		lock (_gate)
		{
			_utcNow = _utcNow.Add(delta);
			_elapsedTicks = checked(_elapsedTicks + delta.Ticks);
		}

		FireDueTimers();
	}

	/// <summary>
	/// 只移动墙钟，不改变单调时间，也不触发已按单调时间设置的定时器。
	/// </summary>
	public void ShiftUtcNow(TimeSpan delta)
	{
		lock (_gate)
		{
			_utcNow = _utcNow.Add(delta);
		}
	}

	private void FireDueTimers()
	{
		while (true)
		{
			ManualTimer? due = null;
			lock (_gate)
			{
				foreach (var candidate in _timers)
				{
					if (!candidate.IsDueLocked(_elapsedTicks))
					{
						continue;
					}

					if (due is null || candidate.Precedes(due))
					{
						due = candidate;
					}
				}

				due?.PrepareToFireLocked();
			}

			if (due is null)
			{
				return;
			}

			due.Callback(due.State);
		}
	}

	private bool ChangeTimer(ManualTimer timer, TimeSpan dueTime, TimeSpan period)
	{
		ValidateTimerTimeSpan(dueTime, nameof(dueTime));
		ValidateTimerTimeSpan(period, nameof(period));

		lock (_gate)
		{
			if (timer.IsDisposed)
			{
				return false;
			}

			timer.ApplyChangeLocked(_elapsedTicks, dueTime, period);
			return true;
		}
	}

	private void DisposeTimer(ManualTimer timer)
	{
		lock (_gate)
		{
			if (timer.IsDisposed)
			{
				return;
			}

			timer.MarkDisposedLocked();
			_timers.Remove(timer);
		}
	}

	private static void ValidateTimerTimeSpan(TimeSpan value, string parameterName)
	{
		if (value == Timeout.InfiniteTimeSpan)
		{
			return;
		}

		if (value < TimeSpan.Zero || value > MaxTimerDelay)
		{
			throw new ArgumentOutOfRangeException(parameterName, value, "定时器时间超出 BCL 定时器支持的范围。");
		}
	}

	private sealed class ManualTimer : ITimer
	{
		private readonly ManualTimeProvider _provider;
		private readonly long _id;
		private long _dueAtElapsedTicks;
		private long _periodTicks;
		private bool _armed;
		private bool _disposed;

		internal ManualTimer(
			ManualTimeProvider provider,
			TimerCallback callback,
			object? state,
			long id,
			long elapsedTicks,
			TimeSpan dueTime,
			TimeSpan period)
		{
			ValidateTimerTimeSpan(dueTime, nameof(dueTime));
			ValidateTimerTimeSpan(period, nameof(period));
			_provider = provider;
			Callback = callback;
			State = state;
			_id = id;
			ApplyChangeLocked(elapsedTicks, dueTime, period);
		}

		internal TimerCallback Callback { get; }

		internal object? State { get; }

		internal bool IsArmed => _armed;

		internal bool IsDisposed => _disposed;

		internal bool IsDueLocked(long elapsedTicks) => _armed && _dueAtElapsedTicks <= elapsedTicks;

		internal bool Precedes(ManualTimer other)
		{
			var result = _dueAtElapsedTicks.CompareTo(other._dueAtElapsedTicks);
			return result != 0 ? result < 0 : _id < other._id;
		}

		internal void PrepareToFireLocked()
		{
			if (_periodTicks > 0)
			{
				_dueAtElapsedTicks += _periodTicks;
			}
			else
			{
				_armed = false;
			}
		}

		internal void ApplyChangeLocked(long elapsedTicks, TimeSpan dueTime, TimeSpan period)
		{
			_periodTicks = period == Timeout.InfiniteTimeSpan ? 0 : period.Ticks;
			if (dueTime == Timeout.InfiniteTimeSpan)
			{
				_dueAtElapsedTicks = 0;
				_armed = false;
			}
			else
			{
				_dueAtElapsedTicks = checked(elapsedTicks + dueTime.Ticks);
				_armed = true;
			}
		}

		internal void MarkDisposedLocked()
		{
			_disposed = true;
			_armed = false;
		}

		public bool Change(TimeSpan dueTime, TimeSpan period) => _provider.ChangeTimer(this, dueTime, period);

		public void Dispose() => _provider.DisposeTimer(this);

		public ValueTask DisposeAsync()
		{
			Dispose();
			return ValueTask.CompletedTask;
		}
	}
}

