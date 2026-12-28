using System.Diagnostics;
using System.Reflection;
using Castle.DynamicProxy;
using Microsoft.Extensions.Logging;

namespace Nerosoft.Euonia.Application;

/// <summary>
/// 方法拦截器，为标注 <see cref="TimingAttribute"/> 的方法记录执行耗时时长。
/// </summary>
/// <remarks>
/// 同步方法与 <c>void</c> 在 <see cref="IInvocation.Proceed"/> 返回后度量；异步方法（返回 <see cref="Task"/>、
/// <see cref="Task{TResult}"/>、<see cref="ValueTask"/>、<see cref="ValueTask{TResult}"/>）以任务完成时刻度量。
/// 耗时大于等于 <see cref="TimingAttribute.ThresholdMs"/> 时以 Information 级别记录，
/// 大于等于 <see cref="TimingAttribute.WarningThresholdMs"/> 时升级为 Warning 级别，否则不输出。
/// </remarks>
public class TimingInterceptor : IInterceptor, IOrderedInterceptor
{

	/// <summary>
	/// 获取执行顺序：数字越小越靠外层。
	/// </summary>
	public int Order => Nerosoft.Euonia.Modularity.InterceptorOrders.Timing;
	private static readonly MethodInfo _attachValueTaskMethod = Check.EnsureNotNull(typeof(TimingInterceptor).GetMethod(nameof(AttachValueTask), BindingFlags.NonPublic | BindingFlags.Static), () => new InvalidOperationException(string.Format(Resources.IDS_INTERCEPTOR_MEMBER_NOT_FOUND, nameof(TimingInterceptor), nameof(AttachValueTask))));

	private readonly ILogger _logger;

	/// <summary>
	/// 初始化 <see cref="TimingInterceptor"/> 类的新实例。
	/// </summary>
	/// <param name="loggerFactory">用于创建日志记录器的工厂。</param>
	public TimingInterceptor(ILoggerFactory loggerFactory)
	{
		_logger = loggerFactory.CreateLogger<TimingInterceptor>();
	}

	/// <summary>
	/// 度量被拦截方法的执行耗时，并按阈值输出日志，随后继续执行被拦截的方法。
	/// </summary>
	/// <param name="invocation">被拦截的方法调用，提供目标方法、实参以及继续执行的入口。</param>
	public void Intercept(IInvocation invocation)
	{
		var attribute = ResolveAttribute(invocation);
		if (attribute == null)
		{
			invocation.Proceed();
			return;
		}

		var stopwatch = Stopwatch.StartNew();
		var returnType = invocation.Method.ReturnType;

		if (returnType == typeof(Task) || (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>)))
		{
			invocation.Proceed();
			// Proceed 之后返回 Task/Task<T> 的方法其 ReturnValue 必为任务实例。
			InvocationReturnValue.AsTask(invocation.ReturnValue).ContinueWith(_ => LogIfSlow(invocation, stopwatch, attribute), TaskScheduler.Default);
			return;
		}

		if (returnType == typeof(ValueTask))
		{
			invocation.Proceed();
			var task = InvocationReturnValue.AsValueTask(invocation.ReturnValue).AsTask();
			// AsTask 已消费原 ValueTask 的 IValueTaskSource：回写由 Task 支持的实例，避免调用方再次 await 同一源。
			invocation.ReturnValue = new ValueTask(task);
			task.ContinueWith(_ => LogIfSlow(invocation, stopwatch, attribute), TaskScheduler.Default);
			return;
		}

		if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(ValueTask<>))
		{
			invocation.Proceed();
			_attachValueTaskMethod.MakeGenericMethod(returnType.GetGenericArguments()[0])
			                      .Invoke(null, [invocation.ReturnValue, this, stopwatch, invocation, attribute]);
			return;
		}

		invocation.Proceed();
		LogIfSlow(invocation, stopwatch, attribute);
	}

	private static void AttachValueTask<T>(object? rawReturnValue, TimingInterceptor owner, Stopwatch stopwatch, IInvocation invocation, TimingAttribute attribute)
	{
		// 反射传入的是被拦截方法返回的非空 ValueTask<T> 装箱值。
		var task = InvocationReturnValue.AsTask<T>(rawReturnValue, isValueTask: true);
		// 回写由 Task 支持的 ValueTask<T>，避免调用方再次消费已被 AsTask 消费的 IValueTaskSource。
		invocation.ReturnValue = new ValueTask<T>(task);
		task.ContinueWith(_ => owner.LogIfSlow(invocation, stopwatch, attribute), TaskScheduler.Default);
	}

	private void LogIfSlow(IInvocation invocation, Stopwatch stopwatch, TimingAttribute attribute)
	{
		var elapsed = stopwatch.Elapsed;
		if (elapsed.TotalMilliseconds < attribute.ThresholdMs)
		{
			return;
		}

		var className = invocation.Method.DeclaringType?.FullName;
		var message = "Timing: {Method} took {ElapsedMs:F3} ms (threshold {ThresholdMs} ms, warning {WarningThresholdMs} ms)";
		if (elapsed.TotalMilliseconds >= attribute.WarningThresholdMs)
		{
			_logger.LogWarning(
				message,
				$"{className}.{invocation.Method.Name}",
				elapsed.TotalMilliseconds,
				attribute.ThresholdMs,
				attribute.WarningThresholdMs);
		}
		else
		{
			_logger.LogInformation(
				message,
				$"{className}.{invocation.Method.Name}",
				elapsed.TotalMilliseconds,
				attribute.ThresholdMs,
				attribute.WarningThresholdMs);
		}
	}

	private static TimingAttribute? ResolveAttribute(IInvocation invocation)
	{
		return invocation.Method.GetCustomAttribute<TimingAttribute>()
		       ?? invocation.MethodInvocationTarget?.GetCustomAttribute<TimingAttribute>()
		       ?? invocation.Method.DeclaringType?.GetCustomAttribute<TimingAttribute>()
		       ?? invocation.InvocationTarget?.GetType().GetCustomAttribute<TimingAttribute>();
	}
}