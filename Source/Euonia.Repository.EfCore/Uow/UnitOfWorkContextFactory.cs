using System.Runtime.CompilerServices;
using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Threading;
using Nerosoft.Euonia.Uow;

namespace Nerosoft.Euonia.Repository.EfCore;

/// <summary>
/// <see cref="IContextFactory"/> 的实现，根据当前工作单元创建或复用 <see cref="IRepositoryContext"/> 实例。
/// </summary>
/// <remarks>
/// <para>当没有活动的工作单元时返回 <c>null</c>，从而让其他工厂继续尝试。</para>
/// <para>对于非事务性工作单元，直接由服务提供程序解析上下文；对于事务性工作单元，则以数据上下文类型与连接字符串组合为键复用上下文。</para>
/// <para>
/// 连接字符串按以下优先级依次读取，取第一个非空白结果：
/// <c>ConnectionStrings:&lt;ConnectionStringAttribute.Name&gt;</c> →
/// <c>ConnectionStrings:&lt;数据上下文类型名&gt;</c> →
/// <c>ConnectionStrings:Default</c> →
/// <see cref="ConnectionStringAttribute.Value"/>（代码默认值，优先级最低）。
/// 环境变量（例如 <c>ConnectionStrings__Default</c>）通过配置自动进入前三步，并可覆盖 <see cref="ConnectionStringAttribute.Value"/>。
/// </para>
/// </remarks>
internal class UnitOfWorkContextFactory : IContextFactory
{
	private readonly IUnitOfWorkManager _manager;
	private readonly IConfiguration _configuration;

	/// <summary>
	/// 初始化 <see cref="UnitOfWorkContextFactory"/> 类的新实例。
	/// </summary>
	/// <param name="manager">工作单元管理器，用于获取当前工作单元。</param>
	/// <param name="configuration">配置源，用于按名称读取连接字符串。</param>
	public UnitOfWorkContextFactory(IUnitOfWorkManager manager, IConfiguration configuration)
	{
		_manager = manager;
		_configuration = configuration;
	}

	/// <inheritdoc />
	public TContext? GetContext<TContext>()
		where TContext : class, IRepositoryContext
	{
		var unitOfWork = _manager.Current;
		if (unitOfWork == null)
		{
			return null;
		}

		if (!unitOfWork.Options.IsTransactional)
		{
			return unitOfWork.ServiceProvider.GetService<TContext>();
		}

		var contextType = typeof(TContext);
		var attribute = contextType.GetCustomAttribute<ConnectionStringAttribute>();

		string? connectionString;

		// 按 ConnectionStrings:<Name> → <上下文类型名> → Default → ConnectionStringAttribute.Value 的顺序解析。
		if (attribute != null && !string.IsNullOrWhiteSpace(attribute.Name))
		{
			connectionString = _configuration.GetConnectionString(attribute.Name);
		}
		else
		{
			connectionString = null;
		}

		if (string.IsNullOrWhiteSpace(connectionString))
		{
			connectionString = _configuration.GetConnectionString(contextType.Name);
		}

		if (string.IsNullOrWhiteSpace(connectionString))
		{
			connectionString = _configuration.GetConnectionString("Default");
		}

		if (string.IsNullOrWhiteSpace(connectionString))
		{
			connectionString = attribute?.Value;
		}

		var key = $"{contextType.FullName}_{connectionString}";

		var dbContext = Check.EnsureNotNull(unitOfWork.ServiceProvider.GetService<TContext>(), () => new InvalidOperationException(Resources.IDS_UOW_DATA_CONTEXT_NOT_FOUND));

		// 同一 DbContext 可能被多个仓储/线程同时首次使用：以 DbContext 实例为粒度串行化，
		// 避免 check-then-act 竞态导致重复开启事务（“transaction already in progress”）或重复键。
		var gate = _contextLocks.GetValue(dbContext, static _ => new object());
		lock (gate)
		{
			var context = unitOfWork.FindContext(key);

			if (context is UnitOfWorkContext uowContext)
			{
				return (TContext)uowContext.Context;
			}

			// 事务性工作单元必须在上下文首次使用时开启事务，否则 SaveChanges 会逐次自动提交，
			// IsTransactional 形同虚设，RollbackAsync 也无法撤销已写入的数据。
			// 同一 DbContext 可能已经由另一个键登记并开启过事务，重复开启会抛异常。
			var alreadyRegistered = unitOfWork.Contexts.Values.Any(item => item is UnitOfWorkContext existing && ReferenceEquals(existing.Context, dbContext));
			if (!alreadyRegistered)
			{
				AsyncContext.Run(() => dbContext.BeginTransactionAsync());
			}

			unitOfWork.AddContext(key, new UnitOfWorkContext(dbContext));
			return dbContext;
		}
	}

	/// <summary>
	/// 按 DbContext 实例提供的串行化门，跨工厂实例共享。
	/// </summary>
	private static readonly ConditionalWeakTable<object, object> _contextLocks = new();

	/// <inheritdoc />
	public int Order => 1;
}