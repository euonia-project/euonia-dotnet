using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Nerosoft.Euonia.Osba;

namespace Nerosoft.Euonia.Osba.Tests;

/// <summary>
/// 第二轮审查发现的问题回归用例：延迟校验的陈旧违规、取消状态与选项装配语义。
/// </summary>
public class SecondRoundRegressionTests
{
	private static ServiceProvider CreateDefaultProvider(Action<IServiceCollection>? configure = null)
	{
		var services = new ServiceCollection();
		services.AddBusinessObject();
		configure?.Invoke(services);
		return services.BuildServiceProvider();
	}

	private static T Attach<T>(T instance, IServiceProvider provider)
		where T : ObjectBase
	{
		instance.BusinessContext = provider.GetRequiredService<BusinessContext>();
		return instance;
	}

	[Fact]
	public async Task DelayedValidation_PropertyReturningToBaseline_ShouldClearStaleBrokenRules()
	{
		using var provider = CreateDefaultProvider();
		var probe = Attach(new StaleRuleProbe(), provider);

		probe.Name = "bad";
		Assert.False(await probe.ValidateAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.False(probe.IsValid);
		Assert.Single(probe.GetBrokenRules());

		// 回到默认基线：属性退出变更集合，延迟校验不会再检查它，旧错误必须同步清除。
		probe.Name = string.Empty;
		Assert.Empty(probe.ChangedProperties);
		Assert.Empty(probe.GetBrokenRules());

		Assert.True(await probe.ValidateAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.True(probe.IsValid);
	}

	[Fact]
	public async Task ValidateAsync_Cancelled_ShouldNotMarkObjectValid()
	{
		using var provider = CreateDefaultProvider();
		var probe = Attach(new CancelAwareProbe(), provider);
		probe.Name = "ok";
		Assert.True(await probe.ValidateAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal(ValidationState.Valid, probe.ValidationState);

		probe.Name = "changed";
		using var source = new CancellationTokenSource();
		source.Cancel();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => probe.ValidateAsync(cancellationToken: source.Token));
		Assert.Equal(ValidationState.NotValidated, probe.ValidationState);
	}

	[Fact]
	public void AddBusinessObject_Configure_ShouldRunOnce_AndPreserveEarlierConfigure()
	{
		var services = new ServiceCollection();
		var calls = 0;
		services.Configure<OsbaOptions>(options => options.StrictFactoryMethods = false);
		services.AddBusinessObject(options =>
		{
			calls++;
			options.CheckRuleOnPropertyChanged = true;
		});
		using var provider = services.BuildServiceProvider();

		var configured = provider.GetRequiredService<IOptions<OsbaOptions>>().Value;
		Assert.Equal(1, calls);
		Assert.True(configured.CheckRuleOnPropertyChanged);
		Assert.False(configured.StrictFactoryMethods);
	}

	[Fact]
	public void AddBusinessObject_ConfigureExplicitDefaultValue_ShouldOverrideEarlierConfigure()
	{
		var services = new ServiceCollection();
		services.Configure<OsbaOptions>(options => options.CheckRuleOnPropertyChanged = true);
		services.AddBusinessObject(options => options.CheckRuleOnPropertyChanged = false);
		using var provider = services.BuildServiceProvider();

		var configured = provider.GetRequiredService<IOptions<OsbaOptions>>().Value;
		Assert.False(configured.CheckRuleOnPropertyChanged);
	}

	[Fact]
	public void AddBusinessObject_DirectOsbaOptionsSingleton_ShouldNotShadowIOptions()
	{
		var services = new ServiceCollection();
		services.AddSingleton(new OsbaOptions { ObjectGraphMaxDepth = 64 });
		services.AddBusinessObject(options => options.ObjectGraphMaxDepth = 7);
		using var provider = services.BuildServiceProvider();

		var probe = Attach(new StaleRuleProbe(), provider);
		Assert.Equal(7, probe.GetOsbaOptions().ObjectGraphMaxDepth);
		Assert.Equal(7, provider.GetRequiredService<IOptions<OsbaOptions>>().Value.ObjectGraphMaxDepth);
	}

	[Fact]
	public void OptionsResolution_ShouldNotOverwriteProcessDiagnosticsFlag()
	{
		var original = OsbaDiagnostics.Enabled;
		try
		{
			OsbaDiagnostics.Enabled = true;
			var services = new ServiceCollection();
			services.AddBusinessObject(options => options.EnableDiagnostics = false);
			using var provider = services.BuildServiceProvider();

			Assert.False(provider.GetRequiredService<IOptions<OsbaOptions>>().Value.EnableDiagnostics);
			Assert.True(OsbaDiagnostics.Enabled);
		}
		finally
		{
			OsbaDiagnostics.Enabled = original;
		}
	}

	private sealed class RejectBadRule(IPropertyInfo property) : PropertyRuleBase(property)
	{
		public override Task ExecuteAsync(IRuleContext context, CancellationToken cancellationToken = default)
		{
			var target = (IOsbaObject)context.Target;
			if (string.Equals(target.ReadProperty(Property)?.ToString(), "bad", StringComparison.Ordinal))
			{
				context.AddErrorResult("bad value");
			}

			return Task.CompletedTask;
		}
	}

	private sealed class CancelAwareRule(IPropertyInfo property) : PropertyRuleBase(property)
	{
		public override Task ExecuteAsync(IRuleContext context, CancellationToken cancellationToken = default)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (string.Equals(context.Target is IOsbaObject target ? target.ReadProperty(Property)?.ToString() : null, "never", StringComparison.Ordinal))
			{
				context.AddErrorResult("never");
			}

			return Task.CompletedTask;
		}
	}

	private sealed class StaleRuleProbe : EditableObject<StaleRuleProbe>
	{
		public static readonly PropertyInfo<string> NameProperty = RegisterProperty<string>("Name", "名称");

		public string Name
		{
			get => GetProperty(NameProperty);
			set => SetProperty(NameProperty, value);
		}

		protected override void AddRules()
		{
			Rules.AddRule(new RejectBadRule(NameProperty));
		}
	}

	private sealed class CancelAwareProbe : EditableObject<CancelAwareProbe>
	{
		public static readonly PropertyInfo<string> NameProperty = RegisterProperty<string>("Name", "名称");

		public string Name
		{
			get => GetProperty(NameProperty);
			set => SetProperty(NameProperty, value);
		}

		protected override void AddRules()
		{
			Rules.AddRule(new CancelAwareRule(NameProperty));
		}
	}
}
