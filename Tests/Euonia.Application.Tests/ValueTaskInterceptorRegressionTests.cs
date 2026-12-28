using System.Threading.Channels;
using System.Threading.Tasks.Sources;
using Castle.DynamicProxy;
using Microsoft.Extensions.Logging;

namespace Nerosoft.Euonia.Application.Tests;

/// <summary>
/// <see cref="TimingInterceptor"/> / <see cref="CircuitBreakerInterceptor"/> 消费 IValueTaskSource 型
/// ValueTask 后必须回写返回值，避免调用方二次消费同一源。
/// </summary>
[Collection("CircuitBreaker")]
public class ValueTaskInterceptorRegressionTests
{
	[Fact]
	public async Task TimingInterceptor_GenericValueTaskFromSource_ShouldBeAwaitableOnce()
	{
		var interceptor = new TimingInterceptor(new LoggerFactory());
		var proxy = new ProxyGenerator().CreateClassProxy<ValueTaskTimingTarget>(interceptor);

		proxy.Channel.Writer.TryWrite(42);
		Assert.Equal(42, await proxy.ReadAsync());
	}

	[Fact]
	public async Task TimingInterceptor_NonGenericValueTaskFromSource_ShouldBeAwaitableOnce()
	{
		var interceptor = new TimingInterceptor(new LoggerFactory());
		var proxy = new ProxyGenerator().CreateClassProxy<ValueTaskTimingTarget>(interceptor);

		var valueTask = proxy.CompleteAsync();
		proxy.Source!.SetResult();
		await valueTask;
	}

	[Fact]
	public async Task CircuitBreakerInterceptor_GenericValueTaskFromSource_ShouldBeAwaitableOnce()
	{
		CircuitStateStore.Clear();
		var interceptor = new CircuitBreakerInterceptor();
		var proxy = new ProxyGenerator().CreateClassProxy<ValueTaskCircuitTarget>(interceptor);

		proxy.Channel.Writer.TryWrite(7);
		var valueTask = proxy.ReadAsync();

		Assert.Equal(7, await valueTask);
	}

	[Fact]
	public async Task CircuitBreakerInterceptor_NonGenericValueTaskFromSource_ShouldBeAwaitableOnce()
	{
		CircuitStateStore.Clear();
		var interceptor = new CircuitBreakerInterceptor();
		var proxy = new ProxyGenerator().CreateClassProxy<ValueTaskCircuitTarget>(interceptor);

		var valueTask = proxy.CompleteAsync();
		proxy.Source!.SetResult();
		await valueTask;
	}

	public class ValueTaskTimingTarget
	{
		public Channel<int> Channel { get; } = System.Threading.Channels.Channel.CreateUnbounded<int>();

		public ManualValueTaskSource? Source { get; private set; }

		[Timing(ThresholdMs = 1000000)]
		public virtual ValueTask<int> ReadAsync()
		{
			return Channel.Reader.ReadAsync();
		}

		[Timing(ThresholdMs = 1000000)]
		public virtual ValueTask CompleteAsync()
		{
			Source = new ManualValueTaskSource();
			return new ValueTask(Source, Source.Version);
		}
	}

	public class ValueTaskCircuitTarget
	{
		public Channel<int> Channel { get; } = System.Threading.Channels.Channel.CreateUnbounded<int>();

		public ManualValueTaskSource? Source { get; private set; }

		[CircuitBreaker]
		public virtual ValueTask<int> ReadAsync()
		{
			return Channel.Reader.ReadAsync();
		}

		[CircuitBreaker]
		public virtual ValueTask CompleteAsync()
		{
			Source = new ManualValueTaskSource();
			return new ValueTask(Source, Source.Version);
		}
	}

	public sealed class ManualValueTaskSource : IValueTaskSource
	{
		private ManualResetValueTaskSourceCore<bool> _core = new();

		public short Version => _core.Version;

		public void SetResult() => _core.SetResult(true);

		public ValueTaskSourceStatus GetStatus(short token) => _core.GetStatus(token);

		public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags) =>
			_core.OnCompleted(continuation, state, token, flags);

		public void GetResult(short token) => _core.GetResult(token);
	}
}
