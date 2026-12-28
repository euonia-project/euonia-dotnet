using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using Castle.DynamicProxy;

namespace Nerosoft.Euonia.Application;

/// <summary>
/// 方法拦截器，为标注 <see cref="CircuitBreakerAttribute"/> 的方法在连续失败达到阈值后快速失败。
/// </summary>
/// <remarks>
/// 行为：
/// <list type="bullet">
/// <item><description>每个方法（<c>{service}.{method}</c>）维护独立的熔断状态，状态存储于进程本地；</description></item>
/// <item><description>打开状态同步快速失败：同步方法抛 <see cref="CircuitBreakerOpenException"/>，异步方法返回等价的任务失败结果；</description></item>
/// <item><description>异步方法（<see cref="Task"/>/<see cref="Task{TResult}"/>、<see cref="ValueTask"/>/<see cref="ValueTask{TResult}"/>）
/// 以任务完成结果更新成功/失败计数，同步方法依据 <see cref="IInvocation.Proceed"/> 是否抛出异常判定；</description></item>
/// <item><description>打开状态经过 <see cref="CircuitBreakerAttribute.ResetTimeoutSeconds"/> 后转入半开放行探测，
/// 探测成功达到 <see cref="CircuitBreakerAttribute.SuccessThreshold"/> 关闭熔断，探测失败立即重新打开。</description></item>
/// </list>
/// </remarks>
public class CircuitBreakerInterceptor : IInterceptor, IOrderedInterceptor
{

	/// <summary>
	/// 获取执行顺序：数字越小越靠外层。
	/// </summary>
	public int Order => Nerosoft.Euonia.Modularity.InterceptorOrders.CircuitBreaker;
	private static readonly MethodInfo _handleTypedMethod = Check.EnsureNotNull(typeof(CircuitBreakerInterceptor).GetMethod(nameof(HandleTypedAsync), BindingFlags.NonPublic | BindingFlags.Static), () => new InvalidOperationException(string.Format(Resources.IDS_INTERCEPTOR_MEMBER_NOT_FOUND, nameof(CircuitBreakerInterceptor), nameof(HandleTypedAsync))));

	private static readonly ConcurrentDictionary<Type, MethodInfo> _handleTypedMethods = new();

	private static readonly MethodInfo _failFastTypedMethod = Check.EnsureNotNull(typeof(CircuitBreakerInterceptor).GetMethod(nameof(FailFastTyped), BindingFlags.NonPublic | BindingFlags.Static), () => new InvalidOperationException(string.Format(Resources.IDS_INTERCEPTOR_MEMBER_NOT_FOUND, nameof(CircuitBreakerInterceptor), nameof(FailFastTyped))));

	private static readonly ConcurrentDictionary<Type, MethodInfo> _failFastTypedMethods = new();

	private static readonly MethodInfo _wrapValueTaskMethod = Check.EnsureNotNull(typeof(CircuitBreakerInterceptor).GetMethod(nameof(WrapValueTask), BindingFlags.NonPublic | BindingFlags.Static), () => new InvalidOperationException(string.Format(Resources.IDS_INTERCEPTOR_MEMBER_NOT_FOUND, nameof(CircuitBreakerInterceptor), nameof(WrapValueTask))));

	private static readonly ConcurrentDictionary<Type, MethodInfo> _wrapValueTaskMethods = new();

	/// <summary>
	/// 按 <see cref="CircuitBreakerAttribute"/> 对方法执行熔断判定，允许时继续执行被拦截的方法。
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

		var key = BuildKey(invocation);
		var entry = CircuitStateStore.Get(key);

		if (!entry.TryGetPermission(attribute, CircuitStateStore.GetUtcNow(), out _))
		{
			FailFast(invocation, key, attribute);
			return;
		}

		var returnType = invocation.Method.ReturnType;

		if (returnType == typeof(Task) || returnType == typeof(ValueTask))
		{
			try
			{
				invocation.Proceed();
			}
			catch (Exception)
			{
				// Proceed 可能在返回任务前同步抛出（参数校验、代理目标内部同步异常等）：
				// 必须记录失败并释放半开探测配额，否则 _inFlightProbes 会永久占用。
				entry.OnFailure(attribute, CircuitStateStore.GetUtcNow());
				throw;
			}

			HandleUntypedTask(entry, attribute, invocation, returnType == typeof(ValueTask));
			return;
		}

		if (returnType is { IsGenericType: true, IsGenericTypeDefinition: false } &&
		    (returnType.GetGenericTypeDefinition() == typeof(Task<>) || returnType.GetGenericTypeDefinition() == typeof(ValueTask<>)))
		{
			var resultType = returnType.GetGenericArguments()[0];
			var isValueTask = returnType.GetGenericTypeDefinition() == typeof(ValueTask<>);

			try
			{
				invocation.Proceed();
			}
			catch (Exception)
			{
				// 同无结果任务分支：同步抛出时也要记录失败并释放探测配额。
				entry.OnFailure(attribute, CircuitStateStore.GetUtcNow());
				throw;
			}

			_handleTypedMethods.GetOrAdd(resultType, type => _handleTypedMethod.MakeGenericMethod(type))
			                   .Invoke(null, [entry, attribute, invocation, isValueTask]);
			return;
		}

		// 同步方法：异常与正常路径就地更新状态。
		try
		{
			invocation.Proceed();
			entry.OnSuccess(attribute, CircuitStateStore.GetUtcNow());
		}
		catch (Exception)
		{
			entry.OnFailure(attribute, CircuitStateStore.GetUtcNow());
			throw;
		}
	}

	private static void HandleUntypedTask(CircuitState entry, CircuitBreakerAttribute attribute, IInvocation invocation, bool isValueTask)
	{
		// Proceed 之后返回 Task/ValueTask 的方法其 ReturnValue 必为任务实例。
		var task = InvocationReturnValue.AsTask(invocation.ReturnValue, isValueTask);
		if (isValueTask)
		{
			// AsTask 已消费原 ValueTask 的 IValueTaskSource：回写由 Task 支持的实例，避免调用方双重消费。
			invocation.ReturnValue = new ValueTask(task);
		}

		task.ContinueWith(completed => Record(entry, attribute, completed.IsCompletedSuccessfully), TaskScheduler.Default);
	}

	private static void HandleTypedAsync<T>(CircuitState entry, CircuitBreakerAttribute attribute, IInvocation invocation, bool isValueTask)
	{
		// 反射传入的是被拦截方法返回的 Task<T>/ValueTask<T>。
		var task = InvocationReturnValue.AsTask<T>(invocation.ReturnValue, isValueTask);
		if (isValueTask)
		{
			invocation.ReturnValue = new ValueTask<T>(task);
		}

		task.ContinueWith(completed => Record(entry, attribute, completed.IsCompletedSuccessfully), TaskScheduler.Default);
	}

	private static void Record(CircuitState entry, CircuitBreakerAttribute attribute, bool succeeded)
	{
		var now = CircuitStateStore.GetUtcNow();
		if (succeeded)
		{
			entry.OnSuccess(attribute, now);
		}
		else
		{
			entry.OnFailure(attribute, now);
		}
	}

	private static void FailFast(IInvocation invocation, string key, CircuitBreakerAttribute attribute)
	{
		var message = string.Format(CultureInfo.CurrentCulture, Resources.IDS_CIRCUIT_OPEN, key, attribute.MaxFailures, attribute.ResetTimeoutSeconds);
		var exception = new CircuitBreakerOpenException(message);
		var returnType = invocation.Method.ReturnType;

		if (returnType == typeof(void))
		{
			throw exception;
		}

		if (returnType == typeof(Task))
		{
			invocation.ReturnValue = Task.FromException(exception);
			return;
		}

		if (returnType == typeof(ValueTask))
		{
			invocation.ReturnValue = ValueTask.FromException(exception);
			return;
		}

		if (returnType.IsGenericType && !returnType.IsGenericTypeDefinition)
		{
			var definition = returnType.GetGenericTypeDefinition();
			if (definition != typeof(Task<>) && definition != typeof(ValueTask<>))
			{
				// 非任务泛型返回值（如 List<T>、IEnumerable<T>）无法用 Task<T> 表示，
				// 否则赋给 invocation.ReturnValue 会在代理层产生 InvalidCastException。
				throw exception;
			}

			var resultType = returnType.GetGenericArguments()[0];
			var task = _failFastTypedMethods.GetOrAdd(resultType, type => _failFastTypedMethod.MakeGenericMethod(type))
			                                .Invoke(null, [message]);

			if (definition == typeof(ValueTask<>))
			{
				invocation.ReturnValue = _wrapValueTaskMethods.GetOrAdd(resultType, type => _wrapValueTaskMethod.MakeGenericMethod(type))
				                                              .Invoke(null, [task]);
				return;
			}

			invocation.ReturnValue = task;
			return;
		}

		throw exception;
	}

	private static Task<T> FailFastTyped<T>(string message)
	{
		return Task.FromException<T>(new CircuitBreakerOpenException(message));
	}

	private static ValueTask<T> WrapValueTask<T>(object? rawTask)
	{
		return new ValueTask<T>(InvocationReturnValue.AsTask<T>(rawTask));
	}

	private static string BuildKey(IInvocation invocation)
	{
		var serviceType = invocation.InvocationTarget?.GetType() ?? invocation.Method.DeclaringType;
		var method = invocation.MethodInvocationTarget ?? invocation.Method;
		return $"{serviceType?.FullName}.{method.Name}";
	}

	private static CircuitBreakerAttribute? ResolveAttribute(IInvocation invocation)
	{
		return invocation.Method.GetCustomAttribute<CircuitBreakerAttribute>()
		       ?? invocation.MethodInvocationTarget?.GetCustomAttribute<CircuitBreakerAttribute>()
		       ?? invocation.Method.DeclaringType?.GetCustomAttribute<CircuitBreakerAttribute>()
		       ?? invocation.InvocationTarget?.GetType().GetCustomAttribute<CircuitBreakerAttribute>();
	}
}

/// <summary>
/// 进程本地的熔断状态存储，按方法键（<c>{service}.{method}</c>）维护各自的 <see cref="CircuitState"/>。
/// </summary>
internal static class CircuitStateStore
{
	private static readonly ConcurrentDictionary<string, CircuitState> _states = new();

	/// <summary>
	/// 获取或设置时钟提供器，默认返回 <see cref="DateTime.UtcNow"/>；测试可替换为受控时钟以验证超时转换。
	/// </summary>
	public static Func<DateTime> UtcNowProvider { get; set; } = () => DateTime.UtcNow;

	/// <summary>
	/// 返回当前 UTC 时间；实际取值来自 <see cref="UtcNowProvider"/>，便于测试替换受控时钟。
	/// </summary>
	public static DateTime GetUtcNow() => UtcNowProvider();

	/// <summary>
	/// 获取指定方法键对应的熔断状态；键不存在时创建并登记一个 Closed 状态。
	/// </summary>
	/// <param name="key">由服务类型与方法名组成的状态键。</param>
	/// <returns>该键对应的熔断状态，同一键始终返回同一实例。</returns>
	public static CircuitState Get(string key)
	{
		return _states.GetOrAdd(key, _ => new CircuitState());
	}

	/// <summary>
	/// 清空全部熔断状态（测试辅助）。
	/// </summary>
	public static void Clear()
	{
		_states.Clear();
	}

	/// <summary>
	/// 获取指定键的当前熔断状态（测试辅助）。键不存在时视为 Closed。
	/// </summary>
	public static CircuitStateKind GetStateKind(string key)
	{
		return _states.TryGetValue(key, out var state) ? state.CurrentKind : CircuitStateKind.Closed;
	}
}

/// <summary>
/// 熔断器的状态机实现（Closed/Open/HalfOpen），通过内部锁保证状态迁移的原子性。
/// </summary>
internal sealed class CircuitState
{
	private readonly object _syncRoot = new();

	private CircuitStateKind _kind = CircuitStateKind.Closed;
	private int _failureCount;
	private int _successCount;
	private int _inFlightProbes;
	private DateTime _openedAtUtc;

	/// <summary>
	/// 获取当前状态（测试辅助）。
	/// </summary>
	public CircuitStateKind CurrentKind
	{
		get
		{
			lock (_syncRoot)
			{
				return _kind;
			}
		}
	}

	/// <summary>
	/// 尝试获取本次调用权限。返回 <see langword="false"/> 表示应快速失败。
	/// </summary>
	public bool TryGetPermission(CircuitBreakerAttribute attribute, DateTime now, out bool halfOpenProbe)
	{
		lock (_syncRoot)
		{
			if (_kind == CircuitStateKind.Closed)
			{
				halfOpenProbe = false;
				return true;
			}

			if (_kind == CircuitStateKind.Open)
			{
				if (now - _openedAtUtc >= TimeSpan.FromSeconds(attribute.ResetTimeoutSeconds))
				{
					// 超时转入半开，放行首个探测请求并重置成功计数（单飞：预留探测配额）。
					_kind = CircuitStateKind.HalfOpen;
					_successCount = 0;
					_inFlightProbes = 1;
					halfOpenProbe = true;
					return true;
				}

				halfOpenProbe = false;
				return false;
			}

			// HalfOpen：仅放行未达关闭阈值的探测请求，且同一时刻只允许一个在途探测（单飞）。
			halfOpenProbe = false;
			if (_successCount >= attribute.SuccessThreshold || _inFlightProbes > 0)
			{
				return false;
			}

			_inFlightProbes++;
			halfOpenProbe = true;
			return true;
		}
	}

	/// <summary>
	/// 记录一次成功，并释放半开探测的在途配额。半开状态下连续成功达到阈值即关闭熔断。
	/// </summary>
	public void OnSuccess(CircuitBreakerAttribute attribute, DateTime now)
	{
		lock (_syncRoot)
		{
			if (_kind == CircuitStateKind.Closed)
			{
				_failureCount = 0;
				return;
			}

			if (_kind == CircuitStateKind.HalfOpen)
			{
				_successCount++;
				_inFlightProbes--;
				if (_successCount >= attribute.SuccessThreshold)
				{
					_kind = CircuitStateKind.Closed;
					_failureCount = 0;
					_successCount = 0;
				}
			}
		}
	}

	/// <summary>
	/// 记录一次失败，并释放半开探测的在途配额。半开状态下任意失败立即重新打开；关闭状态下连续失败达到阈值即打开。
	/// </summary>
	public void OnFailure(CircuitBreakerAttribute attribute, DateTime now)
	{
		lock (_syncRoot)
		{
			if (_kind == CircuitStateKind.HalfOpen)
			{
				_kind = CircuitStateKind.Open;
				_openedAtUtc = now;
				_successCount = 0;
				_inFlightProbes = 0;
				return;
			}

			if (_kind == CircuitStateKind.Closed)
			{
				_failureCount++;
				if (_failureCount >= attribute.MaxFailures)
				{
					_kind = CircuitStateKind.Open;
					_openedAtUtc = now;
					_successCount = 0;
					_inFlightProbes = 0;
				}
			}
		}
	}
}

/// <summary>
/// 熔断器的状态类型。
/// </summary>
internal enum CircuitStateKind
{
	/// <summary>
	/// 关闭状态：正常放行调用并累计连续失败次数。
	/// </summary>
	Closed,

	/// <summary>
	/// 打开状态：直接快速失败，直到重置超时结束。
	/// </summary>
	Open,

	/// <summary>
	/// 半开状态：放行单个探测请求，以确认依赖是否已恢复。
	/// </summary>
	HalfOpen
}