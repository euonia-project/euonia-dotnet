using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using Castle.DynamicProxy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Nerosoft.Euonia.Threading;

namespace Nerosoft.Euonia.Uow;

/// <summary>
/// 工作单元拦截器，为标注了 <see cref="UnitOfWorkAttribute"/> 或实现 <see cref="IUnitOfWorkEnabled"/> 的方法提供事务边界。
/// </summary>
/// <inheritdoc />
public class UnitOfWorkInterceptor : IInterceptor, Nerosoft.Euonia.Modularity.IOrderedInterceptor
{

	/// <summary>
	/// 获取执行顺序：工作单元位于最内层，保证提交先于锁释放、缓存写入与幂等标记。
	/// </summary>
	public int Order => Nerosoft.Euonia.Modularity.InterceptorOrders.UnitOfWork;
	// 缓存 WrapAsync 的闭包泛型 MethodInfo（按结果类型），避免每次调用 MakeGenericMethod。
	private static readonly MethodInfo _wrapAsyncMethod = Check.EnsureNotNull(
		typeof(UnitOfWorkInterceptor).GetMethod(nameof(WrapAsync), BindingFlags.Instance | BindingFlags.NonPublic),
		static () => new MissingMethodException(nameof(WrapAsync)));
	private static readonly ConcurrentDictionary<Type, MethodInfo> _wrapAsyncMethods = new();

	// IAsyncEnumerable<T> 的包装方法按元素类型缓存。
	private static readonly MethodInfo _wrapAsyncEnumerableMethod = Check.EnsureNotNull(
		typeof(UnitOfWorkInterceptor).GetMethod(nameof(WrapAsyncEnumerable), BindingFlags.Instance | BindingFlags.NonPublic),
		static () => new MissingMethodException(nameof(WrapAsyncEnumerable)));
	private static readonly ConcurrentDictionary<Type, MethodInfo> _wrapAsyncEnumerableMethods = new();

	private readonly IServiceScopeFactory _factory;

	/// <summary>
	/// 初始化 <see cref="UnitOfWorkInterceptor"/> 类的新实例。
	/// </summary>
	/// <param name="factory">用于为每个被拦截调用创建作用域的服务作用域工厂。</param>
	public UnitOfWorkInterceptor(IServiceScopeFactory factory)
	{
		_factory = factory;
	}

	/// <summary>
	/// 拦截方法调用：为需要工作单元的方法创建作用域与工作单元，并在目标方法成功返回后完成工作单元。
	/// </summary>
	/// <param name="invocation">当前拦截的调用上下文。</param>
	/// <remarks>
	/// 若目标方法不需要工作单元，则直接继续执行原有调用。
	/// 异步方法（返回 <see cref="Task"/>、<see cref="Task{TResult}"/> 或 <see cref="IAsyncEnumerable{T}"/>）会在异步操作完成后再提交工作单元；
	/// 其中 <see cref="IAsyncEnumerable{T}"/> 的工作单元覆盖整个枚举过程，而不是仅覆盖方法返回。
	/// 目标方法抛出异常时不执行提交，由工作单元释放时触发失败与回滚语义。
	/// </remarks>
	public void Intercept(IInvocation invocation)
	{
		var method = invocation.MethodInvocationTarget ?? invocation.Method;
		// 特性可能标注在接口方法或实现类方法上（UnitOfWorkAttribute 支持 Class/Method/Interface），
		// 两种位置都查找，避免接口代理下实现类上的特性被静默忽略。
		if (!UnitOfWorkHelper.IsUnitOfWorkMethod(method, out var attribute)
		    && !UnitOfWorkHelper.IsUnitOfWorkMethod(invocation.Method, out attribute))
		{
			invocation.Proceed();
			return;
		}

		if (IsAsyncEnumerableMethod(method, out var elementType))
		{
			// IAsyncEnumerable<T> 是惰性的：UoW 必须在枚举期间存活，不能像普通方法那样在返回后立即 Complete。
			var proceedInfo = invocation.CaptureProceedInfo();
			invocation.ReturnValue = _wrapAsyncEnumerableMethods
			                         .GetOrAdd(elementType, static type => _wrapAsyncEnumerableMethod.MakeGenericMethod(type))
			                         .Invoke(this, [invocation, proceedInfo, attribute, CancellationToken.None]);
		}
		else if (IsTaskMethod(method, out var resultType))
		{
			// 必须在拦截器链展开前同步捕获 Proceed 信息：Castle 的拦截器索引在链展开后会复位，
			// 若在异步续延中直接调用 invocation.Proceed()，会重新派发整个拦截器链。
			var proceedInfo = invocation.CaptureProceedInfo();
			var returnType = method.ReturnType;
			var isValueTask = returnType == typeof(ValueTask);
			var isGenericValueTask = returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(ValueTask<>);

			if (resultType == null)
			{
				var task = InterceptAsync(invocation, proceedInfo, attribute);
				// 代理方法的返回类型必须精确匹配：ValueTask 不能直接接收 Task。
				invocation.ReturnValue = isValueTask ? new ValueTask(task) : task;
			}
			else
			{
				var task = _wrapAsyncMethods.GetOrAdd(resultType, static type => _wrapAsyncMethod.MakeGenericMethod(type))
				                            .Invoke(this, new object?[] { invocation, proceedInfo, attribute });

				invocation.ReturnValue = isGenericValueTask
					                         ? Activator.CreateInstance(returnType, task)
					                         : task;
			}
		}
		else
		{
			InterceptSync(invocation, attribute);
		}
	}

	/// <summary>
	/// 同步方法路径：创建作用域与工作单元，调用目标方法后完成工作单元。
	/// </summary>
	private void InterceptSync(IInvocation invocation, UnitOfWorkAttribute? attribute)
	{
		using var scope = _factory.CreateScope();
		var provider = scope.ServiceProvider;
		var manager = provider.GetRequiredService<IUnitOfWorkManager>();

		var isTransactional = ResolveIsTransactional(attribute, provider);
		var timeout = ResolveTimeout(attribute, provider);

		using var uow = manager.Begin(isTransactional);
		invocation.Proceed();

		using var timeoutSource = timeout.HasValue ? new CancellationTokenSource(timeout.Value) : null;
		AsyncContext.Run(() => uow.CompleteAsync(timeoutSource?.Token ?? CancellationToken.None));
	}

	/// <summary>
	/// 异步方法路径：创建作用域与工作单元，在目标方法返回的 <see cref="Task"/> 完成后再完成工作单元，
	/// 使工作单元覆盖目标方法的整个异步执行体。
	/// </summary>
	private async Task InterceptAsync(IInvocation invocation, IInvocationProceedInfo proceedInfo, UnitOfWorkAttribute? attribute)
	{
		using var scope = _factory.CreateScope();
		var provider = scope.ServiceProvider;
		var manager = provider.GetRequiredService<IUnitOfWorkManager>();

		var isTransactional = ResolveIsTransactional(attribute, provider);
		var timeout = ResolveTimeout(attribute, provider);

		using var uow = manager.Begin(isTransactional);
		proceedInfo.Invoke();
		// 目标方法抛出异常时在此传播，工作单元不 Complete，由 Dispose 触发 Failed/回滚语义。
		await AwaitReturnValueAsync(invocation.ReturnValue);

		using var timeoutSource = timeout.HasValue ? new CancellationTokenSource(timeout.Value) : null;
		await uow.CompleteAsync(timeoutSource?.Token ?? CancellationToken.None);
	}

	/// <summary>
	/// 异步方法路径（<see cref="Task{TResult}"/>）：同上，并返回目标方法的执行结果。
	/// </summary>
	private async Task<T> WrapAsync<T>(IInvocation invocation, IInvocationProceedInfo proceedInfo, UnitOfWorkAttribute? attribute)
	{
		using var scope = _factory.CreateScope();
		var provider = scope.ServiceProvider;
		var manager = provider.GetRequiredService<IUnitOfWorkManager>();

		var isTransactional = ResolveIsTransactional(attribute, provider);
		var timeout = ResolveTimeout(attribute, provider);

		using var uow = manager.Begin(isTransactional);
		proceedInfo.Invoke();
		var result = await AwaitReturnValueAsync<T>(invocation.ReturnValue);

		using var timeoutSource = timeout.HasValue ? new CancellationTokenSource(timeout.Value) : null;
		await uow.CompleteAsync(timeoutSource?.Token ?? CancellationToken.None);
		return result;
	}

	/// <summary>
	/// 异步流路径：作用域与工作单元存活到整个枚举结束（或枚举被提前释放）。
	/// </summary>
	/// <remarks>
	/// <see cref="IAsyncEnumerable{T}"/> 是惰性的：方法返回时查询尚未执行，若立即 Complete 并释放作用域，
	/// 调用方开始枚举时会访问已释放的 DbContext。这里把作用域与工作单元移到枚举体内，
	/// 正常枚举结束后提交；提前中断或异常时由 <c>using</c> 触发回滚。
	/// </remarks>
	private async IAsyncEnumerable<T> WrapAsyncEnumerable<T>(
		IInvocation invocation,
		IInvocationProceedInfo proceedInfo,
		UnitOfWorkAttribute? attribute,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		using var scope = _factory.CreateScope();
		var provider = scope.ServiceProvider;
		var manager = provider.GetRequiredService<IUnitOfWorkManager>();

		var isTransactional = ResolveIsTransactional(attribute, provider);
		var timeout = ResolveTimeout(attribute, provider);

		using var uow = manager.Begin(isTransactional);
		proceedInfo.Invoke();

		if (invocation.ReturnValue is not IAsyncEnumerable<T> enumerable)
		{
			throw new InvalidOperationException(string.Format(Resources.IDS_UOW_ASYNC_ENUMERABLE_RETURN_UNSUPPORTED, invocation.ReturnValue?.GetType().FullName));
		}

		await foreach (var item in enumerable.WithCancellation(cancellationToken).ConfigureAwait(false))
		{
			yield return item;
		}

		using var timeoutSource = timeout.HasValue ? new CancellationTokenSource(timeout.Value) : null;
		await uow.CompleteAsync(timeoutSource?.Token ?? CancellationToken.None).ConfigureAwait(false);
	}

	/// <summary>
	/// 解析工作单元是否为事务性，优先取 <see cref="UnitOfWorkAttribute.IsTransactional"/>，其次取 <see cref="UnitOfWorkOptions"/> 配置。
	/// </summary>
	/// <param name="attribute">方法或类型上的工作单元特性，可为 <c>null</c>。</param>
	/// <param name="provider">用于解析 <see cref="UnitOfWorkOptions"/> 的服务提供程序。</param>
	/// <returns>解析结果；均未配置时返回 <c>false</c>。</returns>
	private static bool ResolveIsTransactional(UnitOfWorkAttribute? attribute, IServiceProvider provider)
	{
		return PriorityValueFinder.Find<bool?>(queue =>
		{
			queue.Enqueue(() => attribute?.IsTransactional, 1);
			queue.Enqueue(() => provider.GetService<IOptions<UnitOfWorkOptions>>()?.Value.IsTransactional, 2);
		}, t => t.HasValue) ?? false;
	}

	/// <summary>
	/// 解析工作单元的超时时长，优先取 <see cref="UnitOfWorkAttribute.Timeout"/>，其次取 <see cref="UnitOfWorkOptions"/> 配置。
	/// </summary>
	/// <param name="attribute">方法或类型上的工作单元特性，可为 <c>null</c>。</param>
	/// <param name="provider">用于解析 <see cref="UnitOfWorkOptions"/> 的服务提供程序。</param>
	/// <returns>解析出的超时时长；均未配置时返回 <c>null</c>。</returns>
	private static TimeSpan? ResolveTimeout(UnitOfWorkAttribute? attribute, IServiceProvider provider)
	{
		return PriorityValueFinder.Find<TimeSpan?>(queue =>
		{
			queue.Enqueue(() => attribute?.Timeout, 1);
			queue.Enqueue(() => provider.GetService<IOptions<UnitOfWorkOptions>>()?.Value.Timeout, 2);
		}, t => t.HasValue);
	}

	/// <summary>
	/// 等待目标方法返回的 <see cref="Task"/> 或 <see cref="ValueTask"/>。
	/// </summary>
	private static async Task AwaitReturnValueAsync(object? returnValue)
	{
		switch (returnValue)
		{
			case Task task:
				await task.ConfigureAwait(false);
				break;
			case ValueTask valueTask:
				await valueTask.ConfigureAwait(false);
				break;
			default:
				throw new InvalidOperationException(string.Format(Resources.IDS_UOW_ASYNC_RETURN_UNSUPPORTED, returnValue?.GetType().FullName));
		}
	}

	/// <summary>
	/// 等待目标方法返回的 <see cref="Task{TResult}"/> 或 <see cref="ValueTask{TResult}"/>。
	/// </summary>
	private static async Task<T> AwaitReturnValueAsync<T>(object? returnValue)
	{
		return returnValue switch
		{
			Task<T> task => await task.ConfigureAwait(false),
			ValueTask<T> valueTask => await valueTask.ConfigureAwait(false),
			_ => throw new InvalidOperationException(string.Format(Resources.IDS_UOW_ASYNC_RETURN_UNSUPPORTED, returnValue?.GetType().FullName))
		};
	}

	/// <summary>
	/// 判断指定方法是否返回 <see cref="Task"/>、<see cref="Task{TResult}"/>、<see cref="ValueTask"/> 或 <see cref="ValueTask{TResult}"/>。
	/// </summary>
	/// <param name="method">要判断的方法。</param>
	/// <param name="resultType">输出参数：泛型任务的结果类型；非泛型任务或非任务方法时为 <c>null</c>。</param>
	/// <returns>若为任务返回类型则返回 <c>true</c>，否则返回 <c>false</c>。</returns>
	private static bool IsTaskMethod(MethodInfo method, out Type? resultType)
	{
		if (method.ReturnType == typeof(Task) || method.ReturnType == typeof(ValueTask))
		{
			resultType = null;
			return true;
		}

		if (method.ReturnType.IsGenericType
		    && !method.ReturnType.IsGenericTypeDefinition
		    && (method.ReturnType.GetGenericTypeDefinition() == typeof(Task<>)
		        || method.ReturnType.GetGenericTypeDefinition() == typeof(ValueTask<>)))
		{
			resultType = method.ReturnType.GetGenericArguments()[0];
			return true;
		}

		resultType = null;
		return false;
	}

	/// <summary>
	/// 判断指定方法是否返回 <see cref="IAsyncEnumerable{T}"/>。
	/// </summary>
	/// <param name="method">要判断的方法。</param>
	/// <param name="elementType">输出参数：异步流的元素类型。</param>
	/// <returns>返回 <see cref="IAsyncEnumerable{T}"/> 时为 <c>true</c>。</returns>
	private static bool IsAsyncEnumerableMethod(MethodInfo method, [NotNullWhen(true)] out Type? elementType)
	{
		var returnType = method.ReturnType;
		if (returnType.IsGenericType
		    && !returnType.IsGenericTypeDefinition
		    && returnType.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>))
		{
			elementType = returnType.GetGenericArguments()[0];
			return true;
		}

		elementType = null;
		return false;
	}
}
