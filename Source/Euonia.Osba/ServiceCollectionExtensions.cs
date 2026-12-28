using System.Reflection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Nerosoft.Euonia.Osba;
using Nerosoft.Euonia.Security;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// 用于在 <see cref="IServiceCollection" /> 中设置业务对象相关服务的扩展方法。
/// </summary>
public static class ServiceCollectionExtensions
{
	/// <summary>
	/// 向指定的 <see cref="IServiceCollection" /> 添加业务对象相关服务。
	/// </summary>
	/// <param name="services">要注册业务对象服务的 <see cref="IServiceCollection" />。</param>
	/// <param name="assemblies">要扫描业务对象类型的程序集数组。</param>
	/// <remarks>
	/// 不注册任何权限服务：Osba 本身不认识任何鉴权实现。
	/// 需要权限时注册引擎：<c>AddPermission(p =&gt; p.Scan(assemblies))</c>，类型与方法上的
	/// <c>[Permission]</c> 声明自动生效。需要自定义判定、要求来源或行级授权时，再注册
	/// <c>IPermissionChecker</c> / <c>IPermissionRequirementSource</c> / <c>IObjectScopeAuthorizer</c>。
	/// </remarks>
	public static IServiceCollection AddBusinessObject(this IServiceCollection services, params Assembly[] assemblies)
	{
		return AddBusinessObject(services, _ => { }, assemblies);
	}

	/// <summary>
	/// 向指定的 <see cref="IServiceCollection" /> 添加业务对象相关服务，并配置 <see cref="OsbaOptions" />。
	/// </summary>
	/// <param name="services">要注册业务对象服务的 <see cref="IServiceCollection" />。</param>
	/// <param name="configure">选项配置回调。</param>
	/// <param name="assemblies">要扫描业务对象类型的程序集数组。</param>
	/// <returns>同一个 <see cref="IServiceCollection" />，便于链式调用。</returns>
	public static IServiceCollection AddBusinessObject(this IServiceCollection services, Action<OsbaOptions> configure, params Assembly[] assemblies)
	{
		ArgumentNullException.ThrowIfNull(services);

		// 每个服务集合维护一份注册期选项状态：configure 只在注册时执行一次（避免非幂等回调被重复触发），
		// 同时把本次实际修改的属性以原位 Configure 的形式登记进 IOptions 管线，
		// 从而与后续/先前的 services.Configure<OsbaOptions> 按注册顺序正常组合。
		var state = services
			            .FirstOrDefault(descriptor => descriptor.ServiceType == typeof(OsbaRegistrationState))
			            ?.ImplementationInstance as OsbaRegistrationState;
		if (state == null)
		{
			state = new OsbaRegistrationState();
			services.AddSingleton(state);
		}

		state.Options.ResetMutationTracking();
		var before = OsbaOptionsSnapshot.Capture(state.Options);
		configure?.Invoke(state.Options);
		var after = OsbaOptionsSnapshot.Capture(state.Options);
		var mutationMask = state.Options.MutationMask;
		state.Options.ResetMutationTracking();
		var delta = before.CreateDelta(after, mutationMask);
		// AddOptions 确保即使无任何选项变更，IOptions<OsbaOptions> 也可解析为默认值。
		services.AddOptions<OsbaOptions>();
		if (delta != null)
		{
			services.Configure<OsbaOptions>(delta);
		}

		// 保持对具体类型 OsbaOptions 的直接注入兼容；实际配置始终来自 IOptions<OsbaOptions>。
		services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<OsbaOptions>>().Value);

		services.TryAddScoped<IActuator, Actuator>();

		// 规则的共享边界是容器，不是进程：每个容器一个注册表，测试/租户/插件互不可见。
		services.TryAddSingleton<IRuleRegistry, RuleRegistry>();

		// 「对象状态 → 业务操作」是对象模型自己的知识，与是否启用鉴权无关：
		// 这里注册一次，任何鉴权实现（引擎或宿主自建）都能直接消费，不必再写适配
		services.TryAddSingleton<IObjectOperationResolver, ObjectOperationResolver>();
		services.TryAddScoped<BusinessContextAccessor>();
		services.TryAddScoped<BusinessContext>();
		services.TryAddScoped<IObjectFactory, BusinessObjectFactory>();

		foreach (var type in BusinessObjectTypeScanner.GetBusinessObjectTypes(assemblies))
		{
			services.TryAddTransient(type);
		}

		// 启动期校验是显式选项：默认关闭，避免测试程序集中的半成品类型让 Host 启动失败。
		// 仅在 AddBusinessObject 注册时执行一次；相同程序集重复注册不会重复校验。
		if (state.Options.ValidateOnStartup)
		{
			var pendingAssemblies = (assemblies ?? [])
			                         .Where(assembly => !state.ValidatedAssemblies.Contains(assembly))
			                         .Distinct()
			                         .ToList();
			if (pendingAssemblies.Count > 0)
			{
				ValidateOnStartup([.. pendingAssemblies]);
				foreach (var assembly in pendingAssemblies)
				{
					state.ValidatedAssemblies.Add(assembly);
				}
			}
		}

		return services;
	}

	/// <summary>
	/// 服务集合级 Osba 注册状态；挂在服务集合描述符上，随容器注册周期结束释放。
	/// </summary>
	private sealed class OsbaRegistrationState
	{
		public OsbaOptions Options { get; } = new();

		public HashSet<Assembly> ValidatedAssemblies { get; } = [];
	}

	/// <summary>
	/// 注册期选项快照，用于计算 configure 回调实际修改了哪些属性。
	/// </summary>
	private readonly record struct OsbaOptionsSnapshot(
		bool ValidateOnStartup,
		bool CheckRuleOnPropertyChanged,
		ObjectGraphValidationMode GraphValidationMode,
		int ObjectGraphMaxDepth,
		bool StrictFactoryMethods,
		bool EnableDiagnostics,
		OsbaDiagnosticLevel DiagnosticLevel)
	{
		public static OsbaOptionsSnapshot Capture(OsbaOptions options)
		{
			return new OsbaOptionsSnapshot(
				options.ValidateOnStartup,
				options.CheckRuleOnPropertyChanged,
				options.GraphValidationMode,
				options.ObjectGraphMaxDepth,
				options.StrictFactoryMethods,
				options.EnableDiagnostics,
				options.DiagnosticLevel);
		}

		public Action<OsbaOptions>? CreateDelta(OsbaOptionsSnapshot after, int mutationMask)
		{
			Action<OsbaOptions>? apply = null;

			void Add(Action<OsbaOptions> setter) => apply += setter;

			if ((mutationMask & (1 << 0)) != 0 || ValidateOnStartup != after.ValidateOnStartup)
			{
				Add(options => options.ValidateOnStartup = after.ValidateOnStartup);
			}

			if ((mutationMask & (1 << 1)) != 0 || CheckRuleOnPropertyChanged != after.CheckRuleOnPropertyChanged)
			{
				Add(options => options.CheckRuleOnPropertyChanged = after.CheckRuleOnPropertyChanged);
			}

			if ((mutationMask & (1 << 2)) != 0 || GraphValidationMode != after.GraphValidationMode)
			{
				Add(options => options.GraphValidationMode = after.GraphValidationMode);
			}

			if ((mutationMask & (1 << 3)) != 0 || ObjectGraphMaxDepth != after.ObjectGraphMaxDepth)
			{
				Add(options => options.ObjectGraphMaxDepth = after.ObjectGraphMaxDepth);
			}

			if ((mutationMask & (1 << 4)) != 0 || StrictFactoryMethods != after.StrictFactoryMethods)
			{
				Add(options => options.StrictFactoryMethods = after.StrictFactoryMethods);
			}

			if ((mutationMask & (1 << 5)) != 0 || EnableDiagnostics != after.EnableDiagnostics)
			{
				Add(options => options.EnableDiagnostics = after.EnableDiagnostics);
			}

			if ((mutationMask & (1 << 6)) != 0 || DiagnosticLevel != after.DiagnosticLevel)
			{
				Add(options => options.DiagnosticLevel = after.DiagnosticLevel);
			}

			return apply;
		}
	}

	private static void ValidateOnStartup(Assembly[] assemblies)
	{
		var diagnostics = OsbaStartupValidator.Validate(assemblies);

		// 警告不阻止启动，但必须可见：否则「缺持久化方法」这类隐患要等到第一次保存才暴露。
		foreach (var warning in diagnostics.Where(d => d.Severity == OsbaDiagnosticSeverity.Warning))
		{
			OsbaDiagnostics.Log(
				null,
				OsbaDiagnosticLevel.Warning,
				$"{warning.Code}: {warning.Message}{(warning.Type == null ? string.Empty : $" ({warning.Type.FullName})")}");
		}

		OsbaStartupValidator.ThrowIfErrors(diagnostics);
	}

}
