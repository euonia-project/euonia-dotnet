using System.Collections.Concurrent;
using Nerosoft.Euonia.Threading;

namespace Nerosoft.Euonia.Core.Tests.Threading;

/// <summary>
/// 覆盖 <see cref="TimeQueue{T}"/> 时间语义、排序、取消、完成、释放、取消令牌与并发行为的测试。
/// </summary>
public sealed class TimeQueueTests
{
	private static readonly DateTimeOffset StartUtc = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
	private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(15);

	private static ManualTimeProvider CreateTime() => new(StartUtc);

	private static Task<T> WithTimeout<T>(Task<T> task) => task.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);

	[Fact]
	public void Enqueue_ImmediateEntry_IsAvailableOnce()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);

		var entry = queue.Enqueue("first");

		Assert.True(entry.IsPending);
		Assert.Equal("first", entry.Value);
		Assert.Equal(StartUtc, entry.DueTime);
		Assert.Equal(1, queue.Count);
		Assert.Equal(StartUtc, queue.NextDueTime);
		Assert.False(queue.IsCompleted);
		Assert.Equal(0, time.ArmedTimerCount);

		Assert.True(queue.TryDequeue(out var dequeued));
		Assert.Same(entry, dequeued);
		Assert.False(entry.IsPending);
		Assert.False(entry.TryCancel());
		Assert.Equal(0, queue.Count);
		Assert.Null(queue.NextDueTime);
		Assert.False(queue.IsCompleted);
		Assert.False(queue.TryDequeue(out var empty));
		Assert.Null(empty);
	}

	[Fact]
	public void TryDequeue_OrdersByDueTimeThenEnqueueSequence()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);

		var late = queue.Enqueue("late", TimeSpan.FromSeconds(30));
		var tieFirst = queue.Enqueue("tie-1", TimeSpan.FromSeconds(10));
		var tieSecond = queue.Enqueue("tie-2", TimeSpan.FromSeconds(10));
		var immediate = queue.Enqueue("now");

		Assert.Equal(4, queue.Count);
		Assert.Equal(StartUtc, queue.NextDueTime);
		Assert.True(queue.TryDequeue(out var first));
		Assert.Same(immediate, first);
		Assert.False(queue.TryDequeue(out _));
		Assert.Equal(StartUtc.AddSeconds(10), queue.NextDueTime);

		time.Advance(TimeSpan.FromSeconds(9));
		Assert.False(queue.TryDequeue(out _));

		time.Advance(TimeSpan.FromSeconds(1));
		Assert.True(queue.TryDequeue(out var second));
		Assert.Same(tieFirst, second);
		Assert.True(queue.TryDequeue(out var third));
		Assert.Same(tieSecond, third);
		Assert.False(queue.TryDequeue(out _));
		Assert.Equal(late.DueTime, queue.NextDueTime);

		time.Advance(TimeSpan.FromSeconds(20));
		Assert.True(queue.TryDequeue(out var fourth));
		Assert.Same(late, fourth);
		Assert.False(queue.TryDequeue(out _));
		Assert.Equal(0, queue.Count);
		Assert.Null(queue.NextDueTime);
		Assert.Equal(0, time.ArmedTimerCount);
	}

	[Fact]
	public void Enqueue_WithAbsoluteTime_UsesUtcInstantAndPreservesOffset()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);

		var past = queue.Enqueue("past", StartUtc.AddSeconds(-1));
		var futureDueTime = StartUtc.AddMinutes(5).ToOffset(TimeSpan.FromHours(2));
		var future = queue.Enqueue("future", futureDueTime);

		Assert.Equal(futureDueTime, future.DueTime);
		Assert.Equal(TimeSpan.FromHours(2), future.DueTime.Offset);
		Assert.Equal(past.DueTime, queue.NextDueTime);
		Assert.True(queue.TryDequeue(out var first));
		Assert.Same(past, first);
		Assert.Equal(futureDueTime, queue.NextDueTime);

		time.Advance(TimeSpan.FromMinutes(4));
		Assert.False(queue.TryDequeue(out _));
		time.Advance(TimeSpan.FromMinutes(1));
		Assert.True(queue.TryDequeue(out var second));
		Assert.Same(future, second);
	}

	[Fact]
	public void Enqueue_WithZeroDelayOrPastDueTime_IsImmediatelyAvailable()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);

		var zero = queue.Enqueue("zero", TimeSpan.Zero);

		Assert.Equal(0, time.ArmedTimerCount);
		Assert.True(queue.TryDequeue(out var dequeued));
		Assert.Same(zero, dequeued);
	}

	[Fact]
	public void Enqueue_WithNegativeDelay_ThrowsAndLeavesQueueUnchanged()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);

		var exception = Assert.Throws<ArgumentOutOfRangeException>(() => queue.Enqueue("bad", TimeSpan.FromTicks(-1)));

		Assert.Equal("delay", exception.ParamName);
		Assert.Equal(0, queue.Count);
		Assert.Null(queue.NextDueTime);
		Assert.Equal(0, time.ArmedTimerCount);
	}

	[Fact]
	public void Enqueue_WithOverflowingDelay_ThrowsForDelayParameter()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);

		var exception = Assert.Throws<ArgumentOutOfRangeException>(() => queue.Enqueue("bad", TimeSpan.MaxValue));

		Assert.Equal("delay", exception.ParamName);
		Assert.Equal(0, queue.Count);
		Assert.Equal(0, time.ArmedTimerCount);
	}

	[Fact]
	public void Enqueue_WithNullReference_IsAllowed()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string?>(time);

		var entry = queue.Enqueue(null);

		Assert.Null(entry.Value);
		Assert.True(queue.TryDequeue(out var dequeued));
		Assert.Same(entry, dequeued);
		Assert.Null(dequeued.Value);
	}

	[Fact]
	public async Task DequeueAsync_WaitsUntilDueThenReturnsHandle()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);
		var entry = queue.Enqueue("later", TimeSpan.FromSeconds(10));

		var wait = queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask();
		Assert.False(wait.IsCompleted);

		time.Advance(TimeSpan.FromSeconds(9));
		Assert.False(wait.IsCompleted);
		Assert.Equal(1, time.ArmedTimerCount);

		time.Advance(TimeSpan.FromSeconds(1));
		var dequeued = await WithTimeout(wait);
		Assert.Same(entry, dequeued);
		Assert.False(entry.IsPending);
		Assert.Equal(0, queue.Count);
	}

	[Fact]
	public async Task DequeueAsync_WhenEarlierEntryEnqueued_RearmsTimer()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);
		var late = queue.Enqueue("late", TimeSpan.FromSeconds(10));
		var wait = queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask();

		var early = queue.Enqueue("early", TimeSpan.FromSeconds(2));
		time.Advance(TimeSpan.FromSeconds(2));

		Assert.Same(early, await WithTimeout(wait));
		Assert.Equal(1, queue.Count);
		Assert.False(queue.TryDequeue(out _));

		var nextWait = queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask();
		Assert.False(nextWait.IsCompleted);
		time.Advance(TimeSpan.FromSeconds(8));
		Assert.Same(late, await WithTimeout(nextWait));
	}

	[Fact]
	public async Task TryCancel_EarliestEntry_RearmsTimerToNextEntry()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);
		var first = queue.Enqueue("first", TimeSpan.FromSeconds(5));
		var second = queue.Enqueue("second", TimeSpan.FromSeconds(10));
		var wait = queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask();

		Assert.True(first.TryCancel());
		Assert.False(first.IsPending);
		Assert.False(first.TryCancel());
		Assert.Equal(1, queue.Count);
		Assert.Equal(second.DueTime, queue.NextDueTime);

		time.Advance(TimeSpan.FromSeconds(5));
		Assert.False(wait.IsCompleted);
		Assert.False(queue.TryDequeue(out _));

		time.Advance(TimeSpan.FromSeconds(5));
		Assert.Same(second, await WithTimeout(wait));
		Assert.Equal(0, queue.Count);
		Assert.Null(queue.NextDueTime);
	}

	[Fact]
	public void TryCancel_LaterEntry_DoesNotAffectEarlierDelivery()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);
		var first = queue.Enqueue("first", TimeSpan.FromSeconds(5));
		var later = queue.Enqueue("later", TimeSpan.FromSeconds(6));

		Assert.True(later.TryCancel());
		Assert.False(later.IsPending);
		Assert.Equal(1, queue.Count);
		Assert.Equal(first.DueTime, queue.NextDueTime);

		time.Advance(TimeSpan.FromSeconds(5));
		Assert.True(queue.TryDequeue(out var dequeued));
		Assert.Same(first, dequeued);

		time.Advance(TimeSpan.FromSeconds(1));
		Assert.False(queue.TryDequeue(out _));
		Assert.Equal(0, queue.Count);
		Assert.Null(queue.NextDueTime);
	}

	[Fact]
	public async Task DequeueAsync_WhenEarlierEntryEnqueuedWhileWaitingForNext_RearmsAgain()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);
		var late = queue.Enqueue("late", TimeSpan.FromSeconds(10));
		var firstWait = queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask();

		var early = queue.Enqueue("early", TimeSpan.FromSeconds(1));
		time.Advance(TimeSpan.FromSeconds(1));
		Assert.Same(early, await WithTimeout(firstWait));

		var secondWait = queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask();
		var middle = queue.Enqueue("middle", TimeSpan.FromSeconds(5));
		time.Advance(TimeSpan.FromSeconds(4));
		Assert.False(secondWait.IsCompleted);
		time.Advance(TimeSpan.FromSeconds(1));
		Assert.Same(middle, await WithTimeout(secondWait));

		var thirdWait = queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask();
		time.Advance(TimeSpan.FromSeconds(4));
		Assert.Same(late, await WithTimeout(thirdWait));
	}

	[Fact]
	public async Task Complete_WhenEmpty_WakesAllWaitersWithNull()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);
		var waiters = Enumerable.Range(0, 3).Select(_ => queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask()).ToArray();
		Assert.All(waiters, waiter => Assert.False(waiter.IsCompleted));

		queue.Complete();

		var results = await Task.WhenAll(waiters).WaitAsync(TestTimeout, TestContext.Current.CancellationToken);
		Assert.All(results, result => Assert.Null(result));
		Assert.True(queue.IsCompleted);
	}

	[Fact]
	public async Task Complete_WithPendingEntries_DrainsThemBeforeReturningNull()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);
		var first = queue.Enqueue("first", TimeSpan.FromSeconds(2));
		var second = queue.Enqueue("second", TimeSpan.FromSeconds(5));

		queue.Complete();
		queue.Complete();
		Assert.True(queue.IsCompleted);
		Assert.Equal(2, queue.Count);

		var wait = queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask();
		Assert.False(wait.IsCompleted);
		time.Advance(TimeSpan.FromSeconds(2));
		Assert.Same(first, await WithTimeout(wait));

		var nextWait = queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask();
		Assert.False(nextWait.IsCompleted);
		time.Advance(TimeSpan.FromSeconds(3));
		Assert.Same(second, await WithTimeout(nextWait));

		Assert.Null(await queue.DequeueAsync(TestContext.Current.CancellationToken));
		Assert.False(queue.TryDequeue(out _));
		Assert.Equal(0, queue.Count);
		Assert.Null(queue.NextDueTime);
	}

	[Fact]
	public void Enqueue_AfterComplete_ThrowsInvalidOperationException()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);
		queue.Complete();

		Assert.Throws<InvalidOperationException>(() => queue.Enqueue("x"));
		Assert.Throws<InvalidOperationException>(() => queue.Enqueue("x", TimeSpan.Zero));
		Assert.Throws<InvalidOperationException>(() => queue.Enqueue("x", time.UtcNow.AddSeconds(1)));
		Assert.Equal(0, queue.Count);
		Assert.True(queue.IsCompleted);
	}

	[Fact]
	public async Task Complete_ThenCancelLastEntry_WakesWaiterWithNull()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);
		var entry = queue.Enqueue("only", TimeSpan.FromSeconds(10));
		queue.Complete();
		var wait = queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask();
		Assert.False(wait.IsCompleted);

		Assert.True(entry.TryCancel());
		Assert.Null(await WithTimeout(wait));
		Assert.Equal(0, queue.Count);
		Assert.Equal(0, time.ArmedTimerCount);
	}

	[Fact]
	public async Task Dispose_WhenConsumerWaiting_WakesWithObjectDisposedException()
	{
		var time = CreateTime();
		var queue = new TimeQueue<string>(time);
		var wait = queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask();
		Assert.False(wait.IsCompleted);

		queue.Dispose();

		await Assert.ThrowsAsync<ObjectDisposedException>(() => wait);
		Assert.Throws<ObjectDisposedException>(() => { _ = queue.DequeueAsync(TestContext.Current.CancellationToken); });
	}

	[Fact]
	public void Dispose_CancelsPendingEntriesClearsQueueAndDisposesTimer()
	{
		var time = CreateTime();
		var queue = new TimeQueue<string>(time);
		var entry = queue.Enqueue("pending", TimeSpan.FromSeconds(10));
		Assert.Equal(1, time.ArmedTimerCount);

		queue.Dispose();
		queue.Dispose();

		Assert.True(queue.IsCompleted);
		Assert.Equal(0, queue.Count);
		Assert.Null(queue.NextDueTime);
		Assert.False(entry.IsPending);
		Assert.False(entry.TryCancel());
		Assert.Equal(0, time.ArmedTimerCount);
		Assert.Throws<ObjectDisposedException>(() => queue.Enqueue("x"));
		Assert.Throws<ObjectDisposedException>(() => queue.Enqueue("x", TimeSpan.Zero));
		Assert.Throws<ObjectDisposedException>(() => queue.Enqueue("x", time.UtcNow));
		Assert.Throws<ObjectDisposedException>(() => queue.TryDequeue(out _));
		Assert.Throws<ObjectDisposedException>(() => queue.Complete());

		time.Advance(TimeSpan.FromSeconds(20));
		Assert.Equal(0, queue.Count);
		Assert.Equal(0, time.ArmedTimerCount);
	}

	[Fact]
	public async Task DisposeAsync_WhenConsumerWaiting_WakesWithObjectDisposedException()
	{
		var time = CreateTime();
		var queue = new TimeQueue<int>(time);
		var wait = queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask();

		await queue.DisposeAsync();
		queue.Dispose();

		await Assert.ThrowsAsync<ObjectDisposedException>(() => wait);
		await Assert.ThrowsAsync<ObjectDisposedException>(async () => await queue.DequeueAsync(TestContext.Current.CancellationToken));
	}

	[Fact]
	public async Task DequeueAsync_WithCanceledWaitToken_ThrowsWithoutRemovingEntry()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);
		var scheduled = queue.Enqueue("scheduled", TimeSpan.FromSeconds(5));
		using var cancellation = new CancellationTokenSource();
		var wait = queue.DequeueAsync(cancellation.Token).AsTask();
		Assert.False(wait.IsCompleted);

		cancellation.Cancel();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
		Assert.Equal(1, queue.Count);
		Assert.True(scheduled.IsPending);

		time.Advance(TimeSpan.FromSeconds(5));
		var dequeued = await WithTimeout(queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask());
		Assert.Same(scheduled, dequeued);
		Assert.Equal(0, queue.Count);
	}

	[Fact]
	public async Task DequeueAsync_WithPreCanceledToken_ThrowsWithoutRemovingReadyEntry()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);
		var ready = queue.Enqueue("ready");
		using var cancellation = new CancellationTokenSource();
		await cancellation.CancelAsync();

		Assert.ThrowsAny<OperationCanceledException>(() => { _ = queue.DequeueAsync(cancellation.Token); });
		Assert.True(ready.IsPending);
		Assert.Equal(1, queue.Count);

		var dequeued = await WithTimeout(queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask());
		Assert.Same(ready, dequeued);
	}

	[Fact]
	public async Task DequeueAsync_AfterWallClockShift_StillUsesMonotonicDelay()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);
		var entry = queue.Enqueue("delay", TimeSpan.FromSeconds(10));
		var wait = queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask();

		time.ShiftUtcNow(TimeSpan.FromHours(1));
		Assert.False(wait.IsCompleted);
		Assert.False(queue.TryDequeue(out _));
		time.Advance(TimeSpan.FromSeconds(9));
		Assert.False(wait.IsCompleted);
		time.Advance(TimeSpan.FromSeconds(1));

		Assert.Same(entry, await WithTimeout(wait));
		Assert.Equal(StartUtc.AddSeconds(10), entry.DueTime);
	}

	[Fact]
	public async Task DequeueAsync_WithDelayLongerThanTimerLimit_RearmsUntilDue()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);
		var entry = queue.Enqueue("long", TimeSpan.FromDays(60));
		var wait = queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask();
		Assert.Equal(1, time.ArmedTimerCount);

		time.Advance(TimeSpan.FromDays(50));
		Assert.False(wait.IsCompleted);
		Assert.Equal(1, time.ArmedTimerCount);
		Assert.False(queue.TryDequeue(out _));

		time.Advance(TimeSpan.FromDays(9));
		Assert.False(wait.IsCompleted);
		Assert.Equal(1, time.ArmedTimerCount);

		time.Advance(TimeSpan.FromDays(1));
		Assert.Same(entry, await WithTimeout(wait));
		Assert.Equal(0, time.ArmedTimerCount);
	}

	[Fact]
	public async Task MultipleWaiters_AreAwakenedForEntriesInDueOrder()
	{
		var time = CreateTime();
		using var queue = new TimeQueue<string>(time);
		var first = queue.Enqueue("first", TimeSpan.FromSeconds(1));
		var second = queue.Enqueue("second", TimeSpan.FromSeconds(2));
		var firstWait = queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask();
		var secondWait = queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask();

		time.Advance(TimeSpan.FromSeconds(1));

		var winner = await Task.WhenAny(firstWait, secondWait).WaitAsync(TestTimeout, TestContext.Current.CancellationToken);
		Assert.Same(first, await WithTimeout(winner));
		var remainingWait = ReferenceEquals(winner, firstWait) ? secondWait : firstWait;
		Assert.False(remainingWait.IsCompleted);

		time.Advance(TimeSpan.FromSeconds(1));
		Assert.Same(second, await WithTimeout(remainingWait));
		Assert.Equal(0, queue.Count);
	}

	[Fact]
	public async Task DefaultTimeProvider_DelayedEntryBecomesAvailable()
	{
		using var queue = new TimeQueue<int>();
		var entry = queue.Enqueue(42, TimeSpan.FromMilliseconds(30));

		var dequeued = await WithTimeout(queue.DequeueAsync(TestContext.Current.CancellationToken).AsTask());

		Assert.NotNull(dequeued);
		Assert.Same(entry, dequeued);
	}

	[Fact]
	public async Task ConcurrentProducersAndConsumers_DeliverEveryEntryExactlyOnce()
	{
		const int producerCount = 8;
		const int perProducer = 250;
		const int consumerCount = 6;
		const int total = producerCount * perProducer;
		var received = new ConcurrentBag<int>();
		using var queue = new TimeQueue<int>();

		var consumers = Enumerable.Range(0, consumerCount).Select(_ => Task.Run(async () =>
		{
			while (true)
			{
				var entry = await queue.DequeueAsync(TestContext.Current.CancellationToken);
				if (entry is null)
				{
					return;
				}

				received.Add(entry.Value);
			}
		}, TestContext.Current.CancellationToken)).ToArray();

		var producers = Enumerable.Range(0, producerCount).Select(producer => Task.Run(() =>
		{
			var start = producer * perProducer;
			for (var index = 0; index < perProducer; index++)
			{
				queue.Enqueue(start + index);
			}
		}, TestContext.Current.CancellationToken)).ToArray();

		await Task.WhenAll(producers).WaitAsync(TestTimeout, TestContext.Current.CancellationToken);
		queue.Complete();
		await Task.WhenAll(consumers).WaitAsync(TestTimeout, TestContext.Current.CancellationToken);

		Assert.Equal(Enumerable.Range(0, total).ToArray(), received.OrderBy(value => value).ToArray());
		Assert.Equal(0, queue.Count);
	}

	[Fact]
	public async Task ConcurrentCancelAndDequeue_EachEntryIsEitherDeliveredOrCanceled()
	{
		const int total = 1000;
		var time = CreateTime();
		using var queue = new TimeQueue<int>(time);
		var entries = new TimeQueueEntry<int>[total];
		for (var index = 0; index < total; index++)
		{
			entries[index] = queue.Enqueue(index, TimeSpan.FromSeconds(1));
		}

		queue.Complete();
		time.Advance(TimeSpan.FromSeconds(1));
		var canceled = new int[total];
		Array.Fill(canceled, -1);
		var received = new ConcurrentDictionary<int, byte>();

		var consumers = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
		{
			while (true)
			{
				var entry = await queue.DequeueAsync(TestContext.Current.CancellationToken);
				if (entry is null)
				{
					return;
				}

				Assert.True(received.TryAdd(entry.Value, 0));
			}
		}, TestContext.Current.CancellationToken)).ToArray();

		var cancelers = Enumerable.Range(0, total).Select(index => Task.Run(() =>
		{
			canceled[index] = entries[index].TryCancel() ? 1 : 0;
		}, TestContext.Current.CancellationToken)).ToArray();

		await Task.WhenAll(cancelers).WaitAsync(TestTimeout, TestContext.Current.CancellationToken);
		await Task.WhenAll(consumers).WaitAsync(TestTimeout, TestContext.Current.CancellationToken);

		for (var index = 0; index < total; index++)
		{
			if (canceled[index] == 1)
			{
				Assert.False(received.ContainsKey(index));
			}
			else
			{
				Assert.Equal(0, canceled[index]);
				Assert.True(received.ContainsKey(index));
			}
		}

		Assert.Equal(total, received.Count + canceled.Count(static outcome => outcome == 1));
		Assert.Equal(0, queue.Count);
		Assert.False(queue.TryDequeue(out _));
	}
}
