using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Nerosoft.Euonia.Repository;
using Nerosoft.Euonia.Repository.Mongo;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// 用于 <see cref="IServiceCollection"/> 的扩展方法。
/// </summary>
public static class ServiceCollectionExtensions
{
	/// <summary>
	/// 用于 <see cref="IServiceCollection"/> 的扩展方法。
	/// </summary>
	/// <param name="services">服务集合实例。</param>
	extension(IServiceCollection services)
	{
		/// <summary>
		/// 添加 Mongo 上下文与仓储。
		/// </summary>
		/// <typeparam name="TContext">Mongo 数据库上下文类型，须同时实现 <see cref="IRepositoryContext"/>。</typeparam>
		/// <param name="configure">Mongo 数据库选项配置操作。</param>
		/// <param name="contextLifeTime">上下文与仓储注册使用的服务生命周期，默认为 <see cref="ServiceLifetime.Scoped"/>。</param>
		/// <returns>同一 <paramref name="services"/> 实例，以便链式调用。</returns>
		/// <exception cref="ArgumentOutOfRangeException">当 <paramref name="contextLifeTime"/> 不是 <see cref="ServiceLifetime"/> 的有效取值时抛出。</exception>
		public IServiceCollection AddMongoRepository<TContext>(Action<MongoDbOptions> configure, ServiceLifetime contextLifeTime = ServiceLifetime.Scoped)
			where TContext : MongoDbContext, IRepositoryContext
		{
			services.AddMongoDbContext<TContext>(configure, contextLifeTime)
			        .AddMongoRepository(contextLifeTime);

			return services;
		}

		/// <summary>
		/// 添加 Mongo 上下文与仓储。
		/// </summary>
		/// <typeparam name="TContextService">作为服务契约注册的 Mongo 上下文类型。</typeparam>
		/// <typeparam name="TContextImplementation">实际实例化的上下文类型，须可赋值给 <typeparamref name="TContextService"/>。</typeparam>
		/// <param name="configure">Mongo 数据库选项配置操作。</param>
		/// <param name="contextLifeTime">上下文与仓储注册使用的服务生命周期，默认为 <see cref="ServiceLifetime.Scoped"/>。</param>
		/// <returns>同一 <paramref name="services"/> 实例，以便链式调用。</returns>
		/// <exception cref="ArgumentOutOfRangeException">当 <paramref name="contextLifeTime"/> 不是 <see cref="ServiceLifetime"/> 的有效取值时抛出。</exception>
		public IServiceCollection AddMongoRepository<TContextService, TContextImplementation>(Action<MongoDbOptions> configure, ServiceLifetime contextLifeTime = ServiceLifetime.Scoped)
			where TContextService : MongoDbContext, IRepositoryContext
			where TContextImplementation : TContextService
		{
			services.AddMongoDbContext<TContextService, TContextImplementation>(configure, contextLifeTime)
			        .AddMongoRepository(contextLifeTime);

			return services;
		}

		/// <summary>
		/// 添加 Mongo 仓储。
		/// </summary>
		/// <param name="contextLifeTime">仓储注册使用的服务生命周期，默认为 <see cref="ServiceLifetime.Scoped"/>。</param>
		/// <returns>同一 <paramref name="services"/> 实例，以便链式调用。</returns>
		/// <exception cref="ArgumentOutOfRangeException">当 <paramref name="contextLifeTime"/> 不是 <see cref="ServiceLifetime"/> 的有效取值时抛出。</exception>
		/// <remarks>
		/// 将开放泛型 <see cref="IRepository{TContext, TEntity, TKey}"/> 注册为 <see cref="MongoRepository{TContext, TEntity, TKey}"/>，
		/// 使任意实体类型都可解析到 Mongo 仓储实现。
		/// </remarks>
		public IServiceCollection AddMongoRepository(ServiceLifetime contextLifeTime = ServiceLifetime.Scoped)
		{
			switch (contextLifeTime)
			{
				case ServiceLifetime.Scoped:
					services.AddScoped(typeof(IRepository<,,>), typeof(MongoRepository<,,>));
					break;
				case ServiceLifetime.Singleton:
					services.AddSingleton(typeof(IRepository<,,>), typeof(MongoRepository<,,>));
					break;
				case ServiceLifetime.Transient:
					services.AddTransient(typeof(IRepository<,,>), typeof(MongoRepository<,,>));
					break;
				default:
					throw new ArgumentOutOfRangeException(nameof(contextLifeTime), contextLifeTime, null);
			}

			return services;
		}

		/// <summary>
		/// 添加 Mongo 数据库上下文。
		/// </summary>
		/// <typeparam name="TContextService">作为服务契约注册的 Mongo 上下文类型。</typeparam>
		/// <typeparam name="TContextImplementation">实际实例化的上下文类型，须可赋值给 <typeparamref name="TContextService"/>。</typeparam>
		/// <param name="configure">Mongo 数据库选项配置操作。</param>
		/// <param name="contextLifeTime">上下文注册使用的服务生命周期，默认为 <see cref="ServiceLifetime.Scoped"/>。</param>
		/// <returns>同一 <paramref name="services"/> 实例，以便链式调用。</returns>
		/// <exception cref="ArgumentOutOfRangeException">当 <paramref name="contextLifeTime"/> 不是 <see cref="ServiceLifetime"/> 的有效取值时抛出。</exception>
		/// <remarks>
		/// 同时以单例方式注册无键 <see cref="IMongoDatabase"/>，仅用于单上下文场景的兼容解析；
		/// 多上下文时该无键实例是歧义的，解析会抛出 <see cref="InvalidOperationException"/>，
		/// 请通过各上下文自身使用其独立数据库。
		/// <para>
		/// 选项在注册时由 <paramref name="configure"/> 捕获，并绑定到为该上下文创建的独立数据库实例。
		/// 之后通过 <c>services.Configure&lt;MongoDbOptions&gt;(...)</c> 修改的全局选项只影响解析
		/// <see cref="IOptions{MongoDbOptions}"/> 的代码，不会改变已注册上下文的连接；
		/// 每个上下文请在各自的 <paramref name="configure"/> 中配置连接与数据库。
		/// </para>
		/// </remarks>
		public IServiceCollection AddMongoDbContext<TContextService, TContextImplementation>(Action<MongoDbOptions> configure, ServiceLifetime contextLifeTime = ServiceLifetime.Scoped)
			where TContextService : MongoDbContext, IRepositoryContext
			where TContextImplementation : TContextService
		{
			AddMongoDbContextCore<TContextService, TContextImplementation>(services, configure, contextLifeTime);
			return services;
		}

		/// <summary>
		/// 添加 Mongo 数据库上下文。
		/// </summary>
		/// <typeparam name="TContext">Mongo 数据库上下文类型，须同时实现 <see cref="IRepositoryContext"/>。</typeparam>
		/// <param name="configure">Mongo 数据库选项配置操作。</param>
		/// <param name="contextLifeTime">上下文注册使用的服务生命周期，默认为 <see cref="ServiceLifetime.Scoped"/>。</param>
		/// <returns>同一 <paramref name="services"/> 实例，以便链式调用。</returns>
		/// <exception cref="ArgumentOutOfRangeException">当 <paramref name="contextLifeTime"/> 不是 <see cref="ServiceLifetime"/> 的有效取值时抛出。</exception>
		/// <remarks>
		/// 同时以单例方式注册无键 <see cref="IMongoDatabase"/>，仅用于单上下文场景的兼容解析；
		/// 多上下文时该无键实例是歧义的，解析会抛出 <see cref="InvalidOperationException"/>，
		/// 请通过各上下文自身使用其独立数据库。
		/// <para>
		/// 选项在注册时由 <paramref name="configure"/> 捕获，并绑定到为该上下文创建的独立数据库实例。
		/// 之后通过 <c>services.Configure&lt;MongoDbOptions&gt;(...)</c> 修改的全局选项只影响解析
		/// <see cref="IOptions{MongoDbOptions}"/> 的代码，不会改变已注册上下文的连接；
		/// 每个上下文请在各自的 <paramref name="configure"/> 中配置连接与数据库。
		/// </para>
		/// </remarks>
		public IServiceCollection AddMongoDbContext<TContext>(Action<MongoDbOptions> configure, ServiceLifetime contextLifeTime = ServiceLifetime.Scoped)
			where TContext : MongoDbContext, IRepositoryContext
		{
			AddMongoDbContextCore<TContext, TContext>(services, configure, contextLifeTime);
			return services;
		}
	}

	/// <summary>
	/// 以每次注册独立的 <see cref="MongoDbOptions"/> 与 <see cref="IMongoDatabase"/> 注册上下文。
	/// </summary>
	/// <remarks>
	/// 不能把配置与数据库做成进程级唯一的 <c>IOptions&lt;MongoDbOptions&gt;</c>/<see cref="IMongoDatabase"/>：
	/// 多个上下文先后注册时，后注册者会覆盖前面所有上下文的数据库，导致不同上下文静默连到同一个库。
	/// 这里为每个上下文捕获自己的配置并持有独立数据库；无键 <see cref="IMongoDatabase"/> 仅在只有一个
	/// 上下文时可用，多上下文解析会明确失败，而不是按最后注册者静默生效。
	/// </remarks>
	private static void AddMongoDbContextCore<TContextService, TContextImplementation>(IServiceCollection services, Action<MongoDbOptions> configure, ServiceLifetime contextLifeTime)
		where TContextService : MongoDbContext, IRepositoryContext
		where TContextImplementation : TContextService
	{
		ArgumentNullException.ThrowIfNull(configure);

		var options = new MongoDbOptions();
		configure(options);

		// 保留 IOptions<MongoDbOptions> 的既有可读性；真正的上下文不再依赖这份共享选项。
		services.Configure<MongoDbOptions>(current =>
		{
			current.UseConnection(options.ConnectionString);
			current.UseDatabase(options.Database);
		});

		var database = new Lazy<IMongoDatabase>(() =>
		{
			var client = new MongoClient(options.ConnectionString);
			return client.GetDatabase(options.Database);
		}, LazyThreadSafetyMode.ExecutionAndPublication);

		// 无键 IMongoDatabase 仅用于单上下文兼容；多上下文时在解析阶段明确失败，
		// 避免静默采用“最后注册者”的数据库。上下文自身始终使用自己的 database 实例。
		services.AddSingleton(new MongoDatabaseRegistration(database));
		services.TryAddSingleton(provider =>
		{
			var registrations = provider.GetServices<MongoDatabaseRegistration>().ToArray();
			return registrations.Length == 1
				       ? registrations[0].Database.Value
				       : throw new InvalidOperationException(registrations.Length == 0
					       ? "No Mongo database is registered."
					       : "Multiple Mongo contexts are registered; the keyless IMongoDatabase is ambiguous. Resolve the database through a single context or avoid resolving it from the root container.");
		});

		// Mongo 实体缓存需要能还原 ObjectId；默认 STJ 会把 ObjectId 序列化为 {} 并读回全零。
		services.Replace(ServiceDescriptor.Singleton<IEntityCacheSerializer>(_ => new MongoEntityCacheSerializer()));

		services.Add(new ServiceDescriptor(
			typeof(TContextService),
			provider => ActivatorUtilities.CreateInstance<TContextImplementation>(provider, database.Value),
			contextLifeTime));
	}

	/// <summary>
	/// 记录一个上下文注册的数据库实例，供无键 <see cref="IMongoDatabase"/> 判断是否唯一。
	/// </summary>
	private sealed record MongoDatabaseRegistration(Lazy<IMongoDatabase> Database);
}