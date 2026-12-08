using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Nerosoft.Euonia.Repository;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// 用于向依赖注入容器注册仓储相关服务的扩展方法。
/// </summary>
public static class ServiceCollectionExtensions
{
	/// <param name="services">要注册服务的 <see cref="IServiceCollection"/>。</param>
	extension(IServiceCollection services)
	{
		/// <summary>
		/// 注册默认的上下文提供程序及其默认上下文工厂。
		/// </summary>
		/// <returns>注册完成后的 <paramref name="services"/>，以便链式调用。</returns>
		/// <remarks>
		/// <see cref="IContextProvider"/> 以作用域（Scoped）生命周期注册，
		/// 而 <see cref="IContextFactory"/> 以瞬态（Transient）生命周期注册。
		/// </remarks>
		public IServiceCollection AddContextProvider()
		{
			services.TryAddScoped<IContextProvider, DefaultContextProvider>();
			services.AddTransient<IContextFactory, DefaultContextFactory>();
			return services;
		}

		/// <summary>
		/// 注册实体缓存核心服务。
		/// </summary>
		/// <param name="configure">选项配置委托。</param>
		/// <returns>服务集合。</returns>
		public IServiceCollection AddEntityCache(Action<EntityCacheOptions>? configure = null)
		{
			ArgumentNullException.ThrowIfNull(services);

			services.AddOptions();
			if (configure != null)
			{
				services.Configure(configure);
			}
			else
			{
				services.TryAddSingleton<IOptions<EntityCacheOptions>>(_ => Microsoft.Extensions.Options.Options.Create(new EntityCacheOptions()));
			}

			services.TryAddSingleton<IEntityCacheKeyBuilder, DefaultEntityCacheKeyBuilder>();
			services.TryAddSingleton<IEntityCacheSerializer, DefaultEntityCacheSerializer>();
			services.TryAddSingleton<IEntityCacheManager, DefaultEntityCacheManager>();
			return services;
		}

		/// <summary>
		/// 注册实体缓存提供程序。
		/// </summary>
		/// <typeparam name="TProvider">提供程序类型。</typeparam>
		/// <param name="configure">选项配置委托。</param>
		/// <returns>服务集合。</returns>
		public IServiceCollection AddEntityCacheProvider<TProvider>(Action<EntityCacheOptions>? configure = null)
			where TProvider : class, IEntityCacheProvider
		{
			ArgumentNullException.ThrowIfNull(services);
			services.AddEntityCache(configure);
			services.TryAddSingleton<IEntityCacheProvider, TProvider>();
			return services;
		}

		/// <summary>
		/// 注册内置本地实体缓存提供程序。
		/// </summary>
		/// <param name="configure">选项配置委托。</param>
		/// <param name="memoryConfigure">本地提供程序选项配置委托。</param>
		/// <returns>服务集合。</returns>
		/// <remarks>默认不注册；需由开发者显式调用。</remarks>
		public IServiceCollection AddLocalEntityCache(Action<EntityCacheOptions>? configure = null, Action<LocalEntityCacheOptions>? memoryConfigure = null)
		{
			ArgumentNullException.ThrowIfNull(services);
			services.AddEntityCache(options =>
			{
				options.Enabled = true;
				configure?.Invoke(options);
			});

			var memoryOptions = new LocalEntityCacheOptions();
			memoryConfigure?.Invoke(memoryOptions);
			services.TryAddSingleton(memoryOptions);
			services.TryAddSingleton<IEntityCacheProvider>(sp =>
			{
				var options = sp.GetService<LocalEntityCacheOptions>() ?? new LocalEntityCacheOptions();
				return new LocalEntityCacheProvider(options);
			});

			// Optional convenience: enable compression when requested.
			services.PostConfigure<EntityCacheOptions>(options =>
			{
				if (memoryOptions.EnableCompression && options.ValueTransformer == null)
				{
					options.ValueTransformer = new GZipEntityCacheValueTransformer();
				}
			});

			return services;
		}
	}
}