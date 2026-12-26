using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Nerosoft.Euonia.Threading;

namespace Nerosoft.Euonia.Uow;

/// <summary>
/// <see cref="IUnitOfWork"/> 的具体实现，负责管理作用域内的上下文、提交/回滚生命周期以及完成处理器。
/// </summary>
public sealed class UnitOfWork : UnitOfWorkBase, IUnitOfWork
{
	#region Events

	/// <inheritdoc />
	public event EventHandler<UnitOfWorkEventArgs>? Completed;

	/// <inheritdoc />
	public event EventHandler<UnitOfWorkFailedEventArgs>? Failed;

	#endregion

	#region Fields

	/// <summary>
	/// 来自选项监视器的默认选项，用于补全调用方传入的选项。
	/// </summary>
	private readonly UnitOfWorkOptions _defaultOptions;

	/// <summary>
	/// 按名称键存储的上下文集合，使用并发字典保证线程安全。
	/// </summary>
	private readonly ConcurrentDictionary<string, IUnitOfWorkContext> _contexts = new();

	/// <summary>
	/// 已成功提交的上下文键；回滚时跳过，避免对已提交事务再次回滚。
	/// </summary>
	private readonly ConcurrentDictionary<string, byte> _committedContexts = new();

	/// <summary>
	/// 指示当前是否正在执行完成操作，用于防止重入。
	/// </summary>
	private bool _isCompleting;

	/// <summary>
	/// 保护完成/回滚状态迁移的同步对象（防止“回滚后又提交”等 check-then-act 竞态）。
	/// </summary>
	private readonly object _sync = new();

	#endregion

	#region Ctors

	/// <summary>
	/// 初始化 <see cref="UnitOfWork"/> 类的新实例。
	/// </summary>
	/// <param name="provider">限定于该工作单元作用域的服务提供程序。</param>
	/// <param name="options">提供默认工作单元选项的选项监视器。</param>
	public UnitOfWork(IServiceProvider provider, IOptionsMonitor<UnitOfWorkOptions> options)
	{
		ServiceProvider = provider;
		_defaultOptions = options.CurrentValue;
	}

	#endregion

	#region Properties of IUnitOfWork

	/// <inheritdoc />
	public Guid Id { get; } = Guid.NewGuid();

	/// <inheritdoc />
	public Dictionary<string, object> Items { get; } = new();

	/// <inheritdoc />
	/// <remarks>该只读视图直接基于内部的并发字典，内容随上下文注册而实时变化。</remarks>
	public IReadOnlyDictionary<string, IUnitOfWorkContext> Contexts => _contexts;

	/// <inheritdoc />
	public override IServiceProvider ServiceProvider { get; }

	/// <inheritdoc />
	public IUnitOfWork? Outer { get; private set; }

	/// <inheritdoc />
	public bool IsReserved { get; private set; }

	/// <inheritdoc />
	public string? ReservationName { get; private set; }

	/// <inheritdoc />
	public bool IsDisposed { get; private set; }

	/// <inheritdoc />
	public bool IsCompleted { get; private set; }

	#endregion

	#region Properties of self

	/// <summary>
	/// 工作单元成功完成后需要依次调用的处理器集合。
	/// </summary>
	private List<Func<Task>> CompletedHandlers { get; } = new();

	private IUnitOfWorkOptions? _options;

	/// <inheritdoc />
	public IUnitOfWorkOptions Options => Check.EnsureNotNull(_options, static () => new InvalidOperationException("工作单元尚未初始化。"));

	/// <summary>
	/// 完成过程中发生失败时捕获的异常。
	/// </summary>
	private Exception? Exception { get; set; }

	/// <summary>
	/// 指示该工作单元是否已回滚。
	/// </summary>
	private bool RolledBack { get; set; }

	#endregion

	#region Methods of IUnitOfWork

	/// <inheritdoc />
	/// <remarks>处理器将在工作单元成功完成并保存变更之后依次被调用。</remarks>
	public void OnCompleted(Func<Task> handler)
	{
		CompletedHandlers.Add(handler);
	}

	/// <summary>
	/// 使用指定选项初始化该工作单元，并使用选项监视器中的默认值进行补全。
	/// </summary>
	/// <param name="options">用于配置该工作单元的选项。</param>
	/// <exception cref="ArgumentNullException"><paramref name="options"/> 为 <c>null</c> 时抛出。</exception>
	/// <exception cref="Exception">该工作单元已被初始化过时抛出。</exception>
	/// <remarks>初始化同时会将 <see cref="IsReserved"/> 重置为 <c>false</c>。</remarks>
	public void Initialize(UnitOfWorkOptions options)
	{
		ArgumentNullException.ThrowIfNull(options);

		if (_options != null)
		{
			throw new Exception(Resources.IDS_UOW_ALREADY_INITIALIZED);
		}

		_options = _defaultOptions.Normalize(options);

		IsReserved = false;
	}

	/// <inheritdoc />
	/// <exception cref="ArgumentNullException"><paramref name="reservationName"/> 为 <c>null</c> 时抛出。</exception>
	public void Reserve(string reservationName)
	{
		Check.EnsureNotNull(reservationName, nameof(reservationName));

		ReservationName = reservationName;
		IsReserved = true;
	}

	/// <inheritdoc />
	public IUnitOfWorkContext? FindContext(string key)
	{
		return _contexts.GetOrDefault(key);
	}

	/// <inheritdoc />
	/// <exception cref="ArgumentException"><paramref name="key"/> 为 <c>null</c> 或空字符串时抛出。</exception>
	/// <exception cref="ArgumentNullException"><paramref name="context"/> 为 <c>null</c> 时抛出。</exception>
	/// <exception cref="InvalidOperationException">已存在相同键的上下文，或上下文添加失败时抛出。</exception>
	public void AddContext(string key, IUnitOfWorkContext context)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		ArgumentNullException.ThrowIfNull(context);

		if (_contexts.ContainsKey(key))
		{
			throw new InvalidOperationException(string.Format(Resources.IDS_UOW_CONTEXT_KEY_ALREADY_EXISTS, key));
		}

		if (!_contexts.TryAdd(key, context))
		{
			throw new InvalidOperationException(string.Format(Resources.IDS_UOW_ADD_CONTEXT_FAILED, key));
		}
	}

	/// <inheritdoc />
	/// <exception cref="ArgumentException"><paramref name="key"/> 为 <c>null</c> 或空字符串时抛出。</exception>
	/// <exception cref="ArgumentNullException"><paramref name="factory"/> 为 <c>null</c> 时抛出。</exception>
	public IUnitOfWorkContext GetOrAddContext(string key, Func<IUnitOfWorkContext> factory)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		ArgumentNullException.ThrowIfNull(factory);

		return _contexts.GetOrAdd(key, _ => factory());
	}

	/// <inheritdoc />
	public void SetOuter(IUnitOfWork? outer)
	{
		Outer = outer;
	}

	/// <inheritdoc />
	/// <exception cref="InvalidOperationException">该工作单元已完成或正在完成中时抛出。</exception>
	/// <remarks>
	/// 若该工作单元已回滚则直接返回，不做任何处理；
	/// 完成过程中发生异常会记录到内部字段并重新抛出，随后由释放流程触发失败事件。
	/// 多个上下文之间没有分布式事务：若中途某个上下文提交失败，之前已提交的上下文无法撤销，
	/// 其余未提交的上下文会在回滚流程中尽力回滚。
	/// </remarks>
	public async Task CompleteAsync(CancellationToken cancellationToken = default)
	{
		lock (_sync)
		{
			if (RolledBack)
			{
				return;
			}

			if (IsCompleted || _isCompleting || Exception != null)
			{
				// 失败的完成操作是终态：带上原始异常，调用方能看到真实原因而不是误导性的“已请求完成”。
				throw new InvalidOperationException(Resources.IDS_UOW_COMPLETION_ALREADY_REQUESTED, Exception);
			}

			_isCompleting = true;
		}

		try
		{
			await SaveChangesAsync(cancellationToken);

			// 事务性工作单元在保存成功后提交；非事务性上下文依赖 SaveChanges 的自动提交。
			if (_options is { IsTransactional: true })
			{
				foreach (var (key, context) in Contexts)
				{
					await context.CommitAsync(cancellationToken);
					// 提交成功后登记：后续若另一个上下文提交失败，回滚必须跳过已提交的上下文。
					_committedContexts.TryAdd(key, 0);
				}
			}

			IsCompleted = true;
			await OnCompletedAsync();
		}
		catch (Exception exception)
		{
			Exception = exception;
			throw;
		}
	}

	/// <inheritdoc />
	/// <remarks>依次调用每个已注册上下文的 <see cref="IUnitOfWorkContext.SaveChangesAsync(CancellationToken)"/>；若该工作单元已回滚则直接返回。</remarks>
	public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
	{
		if (RolledBack)
		{
			return;
		}

		foreach (var (_, context) in Contexts)
		{
			await context.SaveChangesAsync(cancellationToken);
		}
	}

	/// <summary>
	/// 依次调用已注册的完成处理器，并触发 <see cref="Completed"/> 事件。
	/// </summary>
	private async Task OnCompletedAsync()
	{
		foreach (var handler in CompletedHandlers)
		{
			await handler.Invoke();
		}

		Completed?.Invoke(this, new UnitOfWorkEventArgs(this));
	}

	/// <inheritdoc />
	/// <remarks>
	/// 将 <see cref="RolledBack"/> 置为 <c>true</c> 后依次回滚所有已注册的上下文；已回滚时直接返回。
	/// 已成功提交的上下文无法回滚，会被跳过；单个上下文回滚失败不会阻止其余上下文继续回滚，
	/// 所有失败汇总后在方法结束时抛出（调用方需要自行决定是否忽略）。
	/// </remarks>
	public async Task RollbackAsync(CancellationToken cancellationToken = default)
	{
		lock (_sync)
		{
			if (RolledBack || IsCompleted)
			{
				return;
			}

			// 正在提交时不允许并发回滚（会与提交竞争同一批上下文）；提交已失败时例外，
			// 因为此时回滚正是所需的清理动作。
			if (_isCompleting && Exception == null)
			{
				throw new InvalidOperationException(Resources.IDS_UOW_COMPLETION_ALREADY_REQUESTED);
			}

			RolledBack = true;
		}

		List<Exception>? exceptions = null;
		foreach (var (key, context) in Contexts)
		{
			// 已提交的上下文无法撤销；再次回滚只会抛出“事务已完成”类错误。
			if (_committedContexts.ContainsKey(key))
			{
				continue;
			}

			try
			{
				await context.RollbackAsync(cancellationToken);
			}
			catch (Exception exception)
			{
				(exceptions ??= []).Add(exception);
			}
		}

		if (exceptions != null)
		{
			throw exceptions.Count == 1 ? exceptions[0] : new AggregateException(exceptions);
		}
	}

	#endregion

	#region Methods

	/// <inheritdoc />
	/// <remarks>
	/// 若该工作单元尚未完成或完成过程存在异常，会先触发 <see cref="Failed"/> 事件，
	/// 随后抛出释放通知。重复调用不会重复执行释放逻辑。
	/// </remarks>
	private int _disposedEventRaised;

	/// <inheritdoc />
	protected override void InvokeDisposedEvent(object sender, DisposedEventArgs args)
	{
		// 基类 Dispose() 每次调用都会触发该事件；工作单元会被 DI 作用域再次释放，
		// 必须保证订阅者只收到一次通知。
		if (Interlocked.Exchange(ref _disposedEventRaised, 1) != 0)
		{
			return;
		}

		base.InvokeDisposedEvent(sender, args);
	}

	/// <summary>
	/// 释放工作单元持有的资源。
	/// </summary>
	/// <param name="disposing">指示是否由显式调用触发释放。</param>
	protected override void Dispose(bool disposing)
	{
		if (IsDisposed)
		{
			return;
		}

		IsDisposed = true;

		// 事务性工作单元未完成即被释放（异常/取消路径）：显式回滚，避免事务悬空。
		// 终结器线程（disposing == false）不得访问托管对象。
		if (disposing && _options is { IsTransactional: true } && !IsCompleted && !RolledBack)
		{
			try
			{
				AsyncContext.Run(() => RollbackAsync());
			}
			catch (Exception exception)
			{
				// Dispose 不应抛出；把回滚失败保留给 Failed 事件，避免完全吞掉。
				Exception ??= exception;
			}
		}

		// 上下文本身是 IDisposable（EF 实现会释放其仓储上下文）：工作单元拥有自己的 DI 作用域，
		// 因此在这里按注册的逆序释放；作用域随后释放时对同一对象的重复释放是安全的。
		if (disposing)
		{
			List<Exception>? failures = null;
			foreach (var (_, context) in Contexts.Reverse())
			{
				try
				{
					context.Dispose();
				}
				catch (Exception exception)
				{
					(failures ??= []).Add(exception);
				}
			}

			if (failures != null)
			{
				Exception ??= new AggregateException("One or more unit-of-work contexts failed to dispose.", failures);
			}
		}

		if (disposing && (!IsCompleted || Exception != null))
		{
			OnFailed();
		}

		// 不要在此触发 Disposed：基类 DisposableObject.Dispose() 已统一触发，
		// 且该方法也会被终结器以 disposing=false 调用，终结器线程不得触发托管事件。
	}

	#endregion

	#region Methods of self

	/// <summary>
	/// 使用捕获的异常与回滚状态触发 <see cref="Failed"/> 事件。
	/// </summary>
	private void OnFailed()
	{
		Failed?.Invoke(this, new UnitOfWorkFailedEventArgs(this, Exception, RolledBack));
	}

	#endregion
}