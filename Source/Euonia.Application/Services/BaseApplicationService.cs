using Microsoft.Extensions.Logging;
using Nerosoft.Euonia.Bus;
using Nerosoft.Euonia.Modularity;
using Nerosoft.Euonia.Security;

namespace Nerosoft.Euonia.Application;

/// <summary>
/// 应用服务的基础类型。
/// </summary>
/// <remarks>
/// 通过 <see cref="LazyServiceProvider"/> 懒加载解析常用服务（当前用户、请求上下文、日志），
/// 派生应用服务可直接使用 <see cref="User"/>、<see cref="HttpRequestAccessor"/>、
/// <see cref="RequestContext"/> 与 <see cref="Logger"/>。
/// <see cref="IBus"/> 应由派生类通过构造函数自行注入；<see cref="Bus"/> 仅为兼容保留并已过时。
/// </remarks>
public abstract class BaseApplicationService : IApplicationService
{
	/// <summary>
	/// 获取或设置懒加载服务提供程序。
	/// </summary>
	private ILazyServiceProvider? _lazyServiceProvider;

	/// <summary>
	/// 获取或设置懒加载服务提供程序。
	/// </summary>
	/// <exception cref="InvalidOperationException">当属性尚未设置时抛出。</exception>
	public virtual ILazyServiceProvider LazyServiceProvider
	{
		get => Check.EnsureNotNull(_lazyServiceProvider, () => new InvalidOperationException(Resources.IDS_LAZY_SERVICE_PROVIDER_NOT_SET));
		set => _lazyServiceProvider = value;
	}

	/// <summary>
	/// 获取 <see cref="IBus"/> 实例。
	/// </summary>
	[Obsolete("请改由派生类通过构造函数注入 IBus；此属性仅为兼容保留，将在下个主版本移除。")]
	protected virtual IBus? Bus => LazyServiceProvider.GetService<IBus>();

	/// <summary>
	/// 获取当前请求的用户主体。
	/// </summary>
	protected virtual UserPrincipal? User => LazyServiceProvider.GetService<UserPrincipal>();

	/// <summary>
	/// 获取当前请求上下文访问器。
	/// </summary>
	protected virtual IRequestContextAccessor? HttpRequestAccessor => LazyServiceProvider.GetService<IRequestContextAccessor>();

	/// <summary>
	/// 获取当前请求上下文；请求上下文访问器缺失或当前不在请求流内时返回 <see langword="null"/>。
	/// </summary>
	protected virtual RequestContext? RequestContext => HttpRequestAccessor?.Context;

	/// <summary>
	/// 获取当前请求的取消令牌；不在请求流内时返回 <see cref="CancellationToken.None"/>。
	/// </summary>
	protected virtual CancellationToken RequestAborted => RequestContext?.RequestAborted ?? CancellationToken.None;

	/// <summary>
	/// 获取以当前服务类型为类别的日志记录器。
	/// </summary>
	protected virtual ILogger Logger => LazyServiceProvider.GetService<ILoggerFactory>()?.CreateLogger(GetType()) ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

	/// <summary>
	/// 获取用例执行器，用于执行用例并分发结果到 presenter。
	/// </summary>
	protected virtual IUseCaseExecutor? Executor => LazyServiceProvider.GetService<IUseCaseExecutor>();
}