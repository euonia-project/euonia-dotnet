using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Nerosoft.Euonia.Repository;
using Nerosoft.Euonia.Repository.EfCore;
using Nerosoft.Euonia.Threading;

// ReSharper disable MemberCanBePrivate.Global

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// 用于向 <see cref="IServiceCollection"/> 注册 <see cref="IRepository{TEntity,TKey}"/> 及 EF Core 数据上下文的扩展方法。
/// </summary>
public static class ServiceCollectionExtensions
{
	private const string CONNECTION_STRING_PATTERN = @"^(?<provider>(?:\w|\-)+):\/\/(?<conn>.*)";

	/// <param name="services">接收扩展方法的 <see cref="IServiceCollection"/>，即服务注册的目标容器。</param>
	extension(IServiceCollection services)
	{
		/// <summary>
		/// 将 EF Core 仓储及数据上下文注册到 <see cref="IServiceCollection"/>。
		/// </summary>
		/// <param name="options">用于配置数据上下文选项的委托。</param>
		/// <param name="contextLifeTime">仓储与数据上下文的注册生命周期，默认为作用域（Scoped）。</param>
		/// <typeparam name="TContext">数据上下文类型。</typeparam>
		/// <returns>注册完成后的 <paramref name="services"/>，以便链式调用。</returns>
		public IServiceCollection AddEfCoreRepository<TContext>(Action<DbContextOptionsBuilder> options, ServiceLifetime contextLifeTime = ServiceLifetime.Scoped)
			where TContext : DbContext, IRepositoryContext
		{
			services.AddDbContext<TContext>((provider, builder) =>
			        {
				        options(builder);
				        AddEntityCacheInterceptor(provider, builder);
			        }, contextLifeTime)
			        .AddEfCoreRepository(contextLifeTime);

			return services;
		}

		/// <summary>
		/// 将 EF Core 仓储及数据上下文注册到 <see cref="IServiceCollection"/>，并指定服务类型与实现类型。
		/// </summary>
		/// <param name="options">用于配置数据上下文选项的委托。</param>
		/// <param name="contextLifeTime">仓储与数据上下文的注册生命周期，默认为作用域（Scoped）。</param>
		/// <typeparam name="TContextService">注册为服务的数据上下文类型。</typeparam>
		/// <typeparam name="TContextImplementation">实际使用的数据上下文实现类型。</typeparam>
		/// <returns>注册完成后的 <paramref name="services"/>，以便链式调用。</returns>
		public IServiceCollection AddEfCoreRepository<TContextService, TContextImplementation>(Action<DbContextOptionsBuilder> options, ServiceLifetime contextLifeTime = ServiceLifetime.Scoped)
			where TContextService : DbContext, IRepositoryContext
			where TContextImplementation : TContextService
		{
			services.AddDbContext<TContextService, TContextImplementation>((provider, builder) =>
			        {
				        options(builder);
				        AddEntityCacheInterceptor(provider, builder);
			        }, contextLifeTime)
			        .AddEfCoreRepository(contextLifeTime);

			return services;
		}

		/// <summary>
		/// 将 EF Core 仓储及数据上下文注册到 <see cref="IServiceCollection"/>，并使用可访问服务提供程序的选项配置。
		/// </summary>
		/// <param name="options">使用 <see cref="IServiceProvider"/> 配置数据上下文选项的委托。</param>
		/// <param name="contextLifeTime">仓储与数据上下文的注册生命周期，默认为作用域（Scoped）。</param>
		/// <typeparam name="TContext">数据上下文类型。</typeparam>
		/// <returns>注册完成后的 <paramref name="services"/>，以便链式调用。</returns>
		public IServiceCollection AddEfCoreRepository<TContext>(Action<IServiceProvider, DbContextOptionsBuilder> options, ServiceLifetime contextLifeTime = ServiceLifetime.Scoped)
			where TContext : DbContext, IRepositoryContext
		{
			services.AddDbContext<DbContext, TContext>((provider, builder) =>
			        {
				        options(provider, builder);
				        AddEntityCacheInterceptor(provider, builder);
			        }, contextLifeTime)
			        .AddEfCoreRepository(contextLifeTime);

			return services;
		}

		/// <summary>
		/// 将 EF Core 仓储及数据上下文注册到 <see cref="IServiceCollection"/>，并使用可访问服务提供程序的选项配置及指定的服务类型与实现类型。
		/// </summary>
		/// <param name="options">使用 <see cref="IServiceProvider"/> 配置数据上下文选项的委托。</param>
		/// <param name="contextLifeTime">仓储与数据上下文的注册生命周期，默认为作用域（Scoped）。</param>
		/// <typeparam name="TContextService">注册为服务的数据上下文类型。</typeparam>
		/// <typeparam name="TContextImplementation">实际使用的数据上下文实现类型。</typeparam>
		/// <returns>注册完成后的 <paramref name="services"/>，以便链式调用。</returns>
		public IServiceCollection AddEfCoreRepository<TContextService, TContextImplementation>(Action<IServiceProvider, DbContextOptionsBuilder> options, ServiceLifetime contextLifeTime = ServiceLifetime.Scoped)
			where TContextService : DbContext, IRepositoryContext
			where TContextImplementation : TContextService
		{
			services.AddDbContext<TContextService, TContextImplementation>((provider, builder) =>
			        {
				        options(provider, builder);
				        AddEntityCacheInterceptor(provider, builder);
			        }, contextLifeTime)
			        .AddEfCoreRepository(contextLifeTime);

			return services;
		}

		/// <summary>
		/// 以泛型开放式类型注册 EF Core 仓储实现，按指定生命周期注册 <see cref="IRepository{TContext,TEntity,TKey}"/>。
		/// </summary>
		/// <param name="contextLifeTime">仓储的注册生命周期，默认为作用域（Scoped）。</param>
		/// <returns>注册完成后的 <paramref name="services"/>，以便链式调用。</returns>
		/// <exception cref="ArgumentOutOfRangeException">当 <paramref name="contextLifeTime"/> 不是受支持的生命周期值时抛出。</exception>
		/// <remarks>
		/// 同时以瞬态生命周期注册 <c>UnitOfWorkContextFactory</c> 作为 <see cref="IContextFactory"/> 实现。
		/// <para>
		/// 生命周期选择：默认的 <see cref="ServiceLifetime.Scoped"/> 是唯一不会捕获请求级依赖的选项。
		/// <see cref="ServiceLifetime.Singleton"/> 会让仓储捕获 scoped 的上下文提供程序与工作单元访问器
		/// （captive dependency，仅在启用作用域校验时才抛错），并让 <c>Actions</c> 列表跨请求共享；
		/// 仅在确知仓储不依赖请求级服务时使用。
		/// </para>
		/// </remarks>
		public IServiceCollection AddEfCoreRepository(ServiceLifetime contextLifeTime = ServiceLifetime.Scoped)
		{
			services.AddTransient<IContextFactory, UnitOfWorkContextFactory>();
			switch (contextLifeTime)
			{
				case ServiceLifetime.Scoped:
					services.AddScoped(typeof(IRepository<,,>), typeof(EfCoreRepository<,,>));
					break;
				case ServiceLifetime.Singleton:
					services.AddSingleton(typeof(IRepository<,,>), typeof(EfCoreRepository<,,>));
					break;
				case ServiceLifetime.Transient:
					services.AddTransient(typeof(IRepository<,,>), typeof(EfCoreRepository<,,>));
					break;
				default:
					throw new ArgumentOutOfRangeException(nameof(contextLifeTime), contextLifeTime, null);
			}

			return services;
		}

		/// <summary>
		/// 使用固定连接字符串注册数据上下文工厂。
		/// </summary>
		/// <typeparam name="TContext">数据上下文类型。</typeparam>
		/// <param name="connectionString">连接字符串；为 <c>null</c> 时将回退到其它解析来源（如 <see cref="ConnectionStringAttribute"/> 或配置）。</param>
		/// <param name="seeding">可选的数据初始化委托，参数依次为数据上下文、是否为新库以及取消令牌。</param>
		/// <param name="lifetime">数据上下文工厂的生命周期；注入 scoped 服务时应使用 <see cref="ServiceLifetime.Scoped"/>。</param>
		/// <returns>注册完成后的 <paramref name="services"/>，以便链式调用。</returns>
		/// <exception cref="InvalidOperationException">无法解析到任何有效连接字符串时抛出。</exception>
		public IServiceCollection AddDataContextFactory<TContext>(string? connectionString = null, Func<DbContext, bool, CancellationToken, Task>? seeding = null, ServiceLifetime lifetime = ServiceLifetime.Scoped)
			where TContext : DataContextBase<TContext>
		{
			return services.AddDataContextFactory<TContext>(_ => connectionString, seeding, lifetime);
		}

		/// <summary>
		/// 使用动态获取连接字符串的工厂注册数据上下文工厂。
		/// </summary>
		/// <typeparam name="TContext">数据上下文类型。</typeparam>
		/// <param name="connectionStringFactory">根据服务提供程序返回连接字符串的工厂委托。</param>
		/// <param name="seeding">可选的数据初始化委托，参数依次为数据上下文、是否为新库以及取消令牌。</param>
		/// <param name="lifetime">数据上下文工厂的生命周期；注入 scoped 服务时应使用 <see cref="ServiceLifetime.Scoped"/>。</param>
		/// <returns>注册完成后的 <paramref name="services"/>，以便链式调用。</returns>
		/// <exception cref="InvalidOperationException">无法解析到任何有效连接字符串时抛出。</exception>
		/// <remarks>
		/// <para>连接字符串按以下优先级依次尝试，取第一个非空白结果：</para>
		/// <list type="number">
		/// <item><paramref name="connectionStringFactory"/> 的返回值（显式编程入参，优先级最高）。</item>
		/// <item>以 <see cref="ConnectionStringAttribute"/> 的 <see cref="ConnectionStringAttribute.Name"/> 为键读取配置（<c>ConnectionStrings:&lt;Name&gt;</c>）。</item>
		/// <item>以数据上下文类型名称为键读取配置（<c>ConnectionStrings:&lt;TContext&gt;</c>）。</item>
		/// <item><c>Default</c> 连接字符串。</item>
		/// <item>可选的 <see cref="IConnectionStringResolver{TContext}"/> 实现（异步解析）。</item>
		/// <item><see cref="ConnectionStringAttribute"/> 的 <see cref="ConnectionStringAttribute.Value"/>（代码默认值，优先级最低）。</item>
		/// </list>
		/// <para>
		/// 配置项（第 2-4 步）同时覆盖 appsettings 与环境变量：设置 <c>ConnectionStrings__&lt;Name&gt;</c> 等环境变量即可覆盖配置文件与
		/// <see cref="ConnectionStringAttribute.Value"/> 提供的默认值；自定义大写单下划线格式同样可用，例如
		/// <c>CONNECTION_STRING_DEFAULT</c> 映射为 <c>ConnectionStrings:Default</c>。
		/// 同一键上原生 <c>__</c> 格式优先于自定义 <c>_</c> 格式。
		/// </para>
		/// <para>连接字符串需包含 <c>{provider}://{connection}</c> 格式的提供程序前缀，用于选择已注册的 <see cref="ConnectionConfigurator"/>。</para>
		/// </remarks>
		public IServiceCollection AddDataContextFactory<TContext>(Func<IServiceProvider, string?>? connectionStringFactory, Func<DbContext, bool, CancellationToken, Task>? seeding = null, ServiceLifetime lifetime = ServiceLifetime.Scoped)
			where TContext : DataContextBase<TContext>
		{
			services.AddDbContextFactory<TContext>((provider, options) =>
			{
				var connectionString = connectionStringFactory?.Invoke(provider);

				var connection = PriorityValueFinder.Find<string?>(queue =>
				{
					// 1. 显式工厂：调用方明确意图，优先级最高。
					queue.Enqueue(() => connectionString, 1);

					// 2. ConnectionStrings:<ConnectionStringAttribute.Name>
					queue.Enqueue(() =>
					{
						var attribute = typeof(TContext).GetCustomAttribute<ConnectionStringAttribute>();
						if (attribute != null && !string.IsNullOrWhiteSpace(attribute.Name))
						{
							return provider.GetRequiredService<IConfiguration>().GetConnectionString(attribute.Name);
						}

						return null;
					}, 2);

					// 3. ConnectionStrings:<TContext 类型名>
					queue.Enqueue(() => provider.GetRequiredService<IConfiguration>().GetConnectionString(typeof(TContext).Name), 3);

					// 4. ConnectionStrings:Default
					queue.Enqueue(() => provider.GetRequiredService<IConfiguration>().GetConnectionString("Default"), 4);

					// 5. IConnectionStringResolver<TContext>（异步解析器）
					queue.Enqueue(() =>
					{
						var connectionStringResolver = provider.GetService<IConnectionStringResolver<TContext>>();
						if (connectionStringResolver == null)
						{
							// 未注册解析器时直接返回 null。若不判空而调用
							// `connectionStringResolver?.GetConnectionStringAsync()`，会得到一个值为 null 的
							// Task<string>，随后 AsyncContext.Run 内部的 StartNew(...).Unwrap() 会将其转为
							// 已取消任务，导致抛出误导性的 TaskCanceledException，
							// 而不是落到后续设计好的 InvalidOperationException。
							return null;
						}

						return AsyncContext.Run(() => connectionStringResolver.GetConnectionStringAsync());
					}, 5);

					// 6. ConnectionStringAttribute.Value：代码默认值，优先级最低，可被配置/环境变量覆盖。
					queue.Enqueue(() => typeof(TContext).GetCustomAttribute<ConnectionStringAttribute>()?.Value, 6);
				}, t => !string.IsNullOrWhiteSpace(t));

				if (string.IsNullOrWhiteSpace(connection))
				{
					throw new InvalidOperationException(Resources.IDS_CONNECTION_STRING_NOT_RESOLVED);
				}

				ConfigureDataContext(connection, provider, options, seeding);
				AddEntityCacheInterceptor(provider, options);
			}, lifetime);
			return services;
		}
	}

	private static void ConfigureDataContext(string connectionString, IServiceProvider provider, DbContextOptionsBuilder options, Func<DbContext, bool, CancellationToken, Task>? seeding = null)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

		var match = Regex.Match(connectionString, CONNECTION_STRING_PATTERN);
		if (!match.Success)
		{
			throw new ArgumentException(Resources.IDS_INVALID_CONNECTION_STRING);
		}

		var databaseProvider = match.Groups["provider"].Value;
		var connection = match.Groups["conn"].Value;

		var configurer = provider.GetKeyedService<ConnectionConfigurator>(databaseProvider);
		if (configurer == null)
		{
			throw new NotSupportedException(string.Format(Resources.IDS_DATABASE_PROVIDER_NOT_SUPPORTED, databaseProvider));
		}

		configurer(options, connection);

		if (seeding != null)
		{
			options.UseAsyncSeeding(seeding);
		}
	}

	/// <summary>
	/// 在已启用查询缓存时注册 EF Core 命令级查询缓存拦截器。
	/// </summary>
	/// <param name="provider">应用服务提供程序。</param>
	/// <param name="builder">数据上下文选项构建器。</param>
	private static void AddEntityCacheInterceptor(IServiceProvider provider, DbContextOptionsBuilder builder)
	{
		builder.UseEntityCache(provider);
	}
}
