using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Nerosoft.Euonia.Osba;
using ValidationException = Nerosoft.Euonia.Validation.ValidationException;

namespace Nerosoft.Euonia.Osba.Tests;

/// <summary>
/// 验证属性级规则即时检查的全局选项、默认关闭语义与类型覆写优先级。
/// </summary>
public class PropertyRuleCheckOptionTests
{
	private static ServiceProvider CreateProvider(bool? checkOnPropertyChanged = null, Action<OsbaOptions>? configure = null)
	{
		var services = new ServiceCollection();
		if (checkOnPropertyChanged.HasValue || configure != null)
		{
			services.AddBusinessObject(options =>
			{
				if (checkOnPropertyChanged.HasValue)
				{
					options.CheckRuleOnPropertyChanged = checkOnPropertyChanged.Value;
				}

				configure?.Invoke(options);
			});
		}
		else
		{
			services.AddBusinessObject();
		}

		return services.BuildServiceProvider();
	}

	[Fact]
	public void OsbaOptions_ShouldExposeAndValidateGraphDefaults()
	{
		var options = new OsbaOptions();
		Assert.Equal(ObjectGraphValidationMode.SelfOnly, options.GraphValidationMode);
		Assert.Equal(ObjectGraphValidationOptions.DefaultMaxDepth, options.ObjectGraphMaxDepth);
		Assert.Throws<ArgumentOutOfRangeException>(() => options.ObjectGraphMaxDepth = -1);
		Assert.Throws<ArgumentOutOfRangeException>(() => options.GraphValidationMode = (ObjectGraphValidationMode)999);
	}

	[Fact]
	public async Task GlobalGraphValidationMode_ShouldApplyUnlessTypeOverrides()
	{
		using var defaultProvider = CreateProvider();
		var defaultRoot = Attach(new OptionDefaultGraphRoot(), defaultProvider);
		var defaultChild = Attach(new OptionProbe(), defaultProvider);
		defaultChild.Name = "bad";
		defaultRoot.Child = defaultChild;
		defaultRoot.MarkAsChanged();
		await defaultRoot.SaveAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal(1, defaultRoot.UpdateCount);
		Assert.True(defaultChild.IsValid);

		using var reachableProvider = CreateProvider(configure: options => options.GraphValidationMode = ObjectGraphValidationMode.ReachableGraph);
		var reachableRoot = Attach(new OptionDefaultGraphRoot(), reachableProvider);
		var reachableChild = Attach(new OptionProbe(), reachableProvider);
		reachableChild.Name = "bad";
		reachableRoot.Child = reachableChild;
		reachableRoot.MarkAsChanged();
		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(() => reachableRoot.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("$.Child.Name", Assert.Single(exception.Failures).Path);
		Assert.Equal(0, reachableRoot.UpdateCount);

		var optOutRoot = Attach(new OptionSelfOnlyGraphRoot(), reachableProvider);
		var optOutChild = Attach(new OptionProbe(), reachableProvider);
		optOutChild.Name = "bad";
		optOutRoot.Child = optOutChild;
		optOutRoot.MarkAsChanged();
		await optOutRoot.SaveAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal(1, optOutRoot.UpdateCount);
		Assert.True(optOutChild.IsValid);
	}

	[Fact]
	public async Task ObjectGraphMaxDepthOption_ShouldApplyUnlessExplicitOptionsOverride()
	{
		using var provider = CreateProvider(configure: options =>
		{
			options.GraphValidationMode = ObjectGraphValidationMode.ReachableGraph;
			options.ObjectGraphMaxDepth = 0;
		});
		var root = Attach(new OptionDefaultGraphRoot(), provider);
		var child = Attach(new OptionProbe(), provider);
		child.Name = "bad";
		root.Child = child;

		var report = await root.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.True(report.IsValid);
		Assert.False(report.IsComplete);
		Assert.Empty(report.Failures);
		Assert.Equal(new[] { "$.Child" }, report.TruncatedPaths);

		var depthException = await Assert.ThrowsAsync<ObjectGraphDepthExceededException>(() => root.EnsureGraphValidAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal(0, depthException.MaxDepth);

		root.MarkAsChanged();
		var saveException = await Assert.ThrowsAsync<ObjectGraphDepthExceededException>(() => root.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal(0, saveException.MaxDepth);
		Assert.Equal(0, root.UpdateCount);

		var explicitReport = await root.ValidateGraphAsync(new ObjectGraphValidationOptions { MaxDepth = 1 }, TestContext.Current.CancellationToken);
		Assert.True(explicitReport.IsComplete);
		Assert.Equal("$.Child.Name", Assert.Single(explicitReport.Failures).Path);
	}

	private static T Attach<T>(T instance, IServiceProvider provider)
		where T : ObjectBase
	{
		instance.BusinessContext = provider.GetRequiredService<BusinessContext>();
		return instance;
	}

	[Fact]
	public void AddBusinessObject_ShouldRegisterAndResolveOptionsThroughIOptions()
	{
		var services = new ServiceCollection();
		services.AddBusinessObject(options => options.CheckRuleOnPropertyChanged = true);
		services.AddBusinessObject(options => options.CheckRuleOnPropertyChanged = false);
		services.Configure<OsbaOptions>(options => options.EnableDiagnostics = false);
		using var provider = services.BuildServiceProvider();

		var configured = provider.GetRequiredService<IOptions<OsbaOptions>>().Value;
		Assert.False(configured.CheckRuleOnPropertyChanged);
		Assert.False(configured.EnableDiagnostics);
	}

	[Fact]
	public async Task Default_ShouldDeferPropertyRulesUntilValidateOrSave()
	{
		Assert.False(new OsbaOptions().CheckRuleOnPropertyChanged);
		using var provider = CreateProvider();
		Assert.False(provider.GetRequiredService<IOptions<OsbaOptions>>().Value.CheckRuleOnPropertyChanged);
		var probe = Attach(new OptionProbe(), provider);

		probe.Name = "bad";
		Assert.True(probe.IsValid);
		Assert.Empty(probe.GetBrokenRules());
		Assert.Equal(ValidationState.NotValidated, probe.ValidationState);

		Assert.False(await probe.ValidateAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.False(probe.IsValid);
		Assert.Equal(ValidationState.Invalid, probe.ValidationState);
		var broken = Assert.Single(probe.GetBrokenRules());
		Assert.Equal(nameof(OptionProbe.Name), broken.Property);

		var saveProbe = Attach(new OptionProbe(), provider);
		saveProbe.Name = "bad";
		saveProbe.MarkAsChanged();
		var exception = await Assert.ThrowsAsync<ValidationException>(() => saveProbe.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal(nameof(OptionProbe.Name), Assert.Single(exception.Errors).PropertyName);
		Assert.Equal(0, saveProbe.UpdateCount);

		var fixedProbe = Attach(new OptionProbe(), provider);
		fixedProbe.Name = "bad";
		fixedProbe.Name = "ok";
		Assert.True(await fixedProbe.ValidateAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.True(fixedProbe.IsValid);
		Assert.Empty(fixedProbe.GetBrokenRules());
	}

	[Fact]
	public async Task Default_EnsureValidAsync_ShouldRunChangedPropertyRules()
	{
		using var provider = CreateProvider();
		var probe = Attach(new OptionProbe(), provider);
		probe.Name = "bad";

		var exception = await Assert.ThrowsAsync<ValidationException>(() => probe.EnsureValidAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal(nameof(OptionProbe.Name), Assert.Single(exception.Errors).PropertyName);
		Assert.False(probe.IsValid);
	}

	[Fact]
	public async Task OptionEnabled_ShouldCheckImmediately_AndTypeOptOutShouldOverride()
	{
		using var provider = CreateProvider(checkOnPropertyChanged: true);
		var configured = provider.GetRequiredService<IOptions<OsbaOptions>>().Value;
		Assert.True(configured.CheckRuleOnPropertyChanged);
		var probe = Attach(new OptionProbe(), provider);

		probe.Name = "bad";
		Assert.False(probe.IsValid);
		Assert.Equal(ValidationState.Invalid, probe.ValidationState);
		Assert.Equal(nameof(OptionProbe.Name), Assert.Single(probe.GetBrokenRules()).Property);

		probe.Name = "ok";
		Assert.True(probe.IsValid);
		// 单属性即时检查通过只说明当前没有违规，不代表整对象已完成一轮校验。
		Assert.Equal(ValidationState.NotValidated, probe.ValidationState);
		Assert.Empty(probe.GetBrokenRules());

		var optOut = Attach(new OptionOptOutProbe(), provider);
		optOut.Name = "bad";
		Assert.True(optOut.IsValid);
		Assert.Empty(optOut.GetBrokenRules());
		Assert.False(await optOut.ValidateAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal(nameof(OptionOptOutProbe.Name), Assert.Single(optOut.GetBrokenRules()).Property);
	}

	[Fact]
	public void TypeOptIn_ShouldOverrideGlobalDefaultOff()
	{
		using var provider = CreateProvider();
		var probe = Attach(new OptionForceImmediateProbe(), provider);

		probe.Name = "bad";
		Assert.False(probe.IsValid);
		Assert.Equal(ValidationState.Invalid, probe.ValidationState);
		Assert.Equal(nameof(OptionForceImmediateProbe.Name), Assert.Single(probe.GetBrokenRules()).Property);
	}

	[Fact]
	public async Task Option_ShouldResolveFromTheObjectsOwnProvider()
	{
		using var enabledProvider = CreateProvider(checkOnPropertyChanged: true);
		using var disabledProvider = CreateProvider();
		var enabled = Attach(new OptionProbe(), enabledProvider);
		var disabled = Attach(new OptionProbe(), disabledProvider);

		enabled.Name = "bad";
		disabled.Name = "bad";

		Assert.False(enabled.IsValid);
		Assert.Single(enabled.GetBrokenRules());
		Assert.True(disabled.IsValid);
		Assert.Empty(disabled.GetBrokenRules());
		Assert.False(await disabled.ValidateAsync(cancellationToken: TestContext.Current.CancellationToken));
	}

	[Fact]
	public async Task DisabledOption_ShouldNotChangeFullObjectGraphValidation()
	{
		using var provider = CreateProvider();
		var root = Attach(new OptionGraphRoot(), provider);
		var child = Attach(new OptionProbe(), provider);
		child.Name = "bad";
		Assert.True(child.IsValid);
		root.Child = child;

		var report = await root.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal("$.Child.Name", Assert.Single(report.Failures).Path);

		root.MarkAsChanged();
		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(() => root.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("$.Child.Name", Assert.Single(exception.Failures).Path);
		Assert.Equal(0, root.UpdateCount);
		Assert.False(child.IsValid);
	}

	private sealed class OptionRejectRule(IPropertyInfo property) : PropertyRuleBase(property)
	{
		public override Task ExecuteAsync(IRuleContext context, CancellationToken cancellationToken = default)
		{
			var value = context.Target is IOsbaObject target ? target.ReadProperty(Property)?.ToString() : null;
			if (string.Equals(value, "bad", StringComparison.Ordinal))
			{
				context.AddErrorResult($"{Property.FriendlyName}无效。");
			}

			return Task.CompletedTask;
		}
	}

	private sealed class OptionProbe : EditableObject<OptionProbe>
	{
		public static readonly PropertyInfo<string> NameProperty = RegisterProperty<string>("Name", "名称");

		public string Name
		{
			get => GetProperty(NameProperty);
			set => SetProperty(NameProperty, value);
		}

		public int UpdateCount { get; private set; }

		protected override void AddRules()
		{
			Rules.AddRule(new OptionRejectRule(NameProperty));
		}

		[FactoryUpdate]
		protected internal override Task UpdateAsync(CancellationToken cancellationToken = default)
		{
			UpdateCount++;
			return Task.CompletedTask;
		}
	}

	private sealed class OptionOptOutProbe : EditableObject<OptionOptOutProbe>
	{
		public static readonly PropertyInfo<string> NameProperty = RegisterProperty<string>("Name", "名称");

		public string Name
		{
			get => GetProperty(NameProperty);
			set => SetProperty(NameProperty, value);
		}

		protected internal override bool CheckRuleOnPropertyChanged => false;

		protected override void AddRules()
		{
			Rules.AddRule(new OptionRejectRule(NameProperty));
		}
	}

	private sealed class OptionForceImmediateProbe : EditableObject<OptionForceImmediateProbe>
	{
		public static readonly PropertyInfo<string> NameProperty = RegisterProperty<string>("Name", "名称");

		public string Name
		{
			get => GetProperty(NameProperty);
			set => SetProperty(NameProperty, value);
		}

		protected internal override bool CheckRuleOnPropertyChanged => true;

		protected override void AddRules()
		{
			Rules.AddRule(new OptionRejectRule(NameProperty));
		}
	}

	private sealed class OptionGraphRoot : EditableObject<OptionGraphRoot>
	{
		public static readonly PropertyInfo<OptionProbe> ChildProperty = RegisterProperty<OptionProbe>("Child", "子对象");

		public OptionProbe Child
		{
			get => GetProperty(ChildProperty);
			set => SetProperty(ChildProperty, value);
		}

		public int UpdateCount { get; private set; }

		protected internal override ObjectGraphValidationMode GraphValidationMode => ObjectGraphValidationMode.ReachableGraph;

		[FactoryUpdate]
		protected internal override Task UpdateAsync(CancellationToken cancellationToken = default)
		{
			UpdateCount++;
			return Task.CompletedTask;
		}
	}

	private sealed class OptionDefaultGraphRoot : EditableObject<OptionDefaultGraphRoot>
	{
		public static readonly PropertyInfo<OptionProbe> ChildProperty = RegisterProperty<OptionProbe>("Child", "子对象");

		public OptionProbe Child
		{
			get => GetProperty(ChildProperty);
			set => SetProperty(ChildProperty, value);
		}

		public int UpdateCount { get; private set; }

		[FactoryUpdate]
		protected internal override Task UpdateAsync(CancellationToken cancellationToken = default)
		{
			UpdateCount++;
			return Task.CompletedTask;
		}
	}

	private sealed class OptionSelfOnlyGraphRoot : EditableObject<OptionSelfOnlyGraphRoot>
	{
		public static readonly PropertyInfo<OptionProbe> ChildProperty = RegisterProperty<OptionProbe>("Child", "子对象");

		public OptionProbe Child
		{
			get => GetProperty(ChildProperty);
			set => SetProperty(ChildProperty, value);
		}

		public int UpdateCount { get; private set; }

		protected internal override ObjectGraphValidationMode GraphValidationMode => ObjectGraphValidationMode.SelfOnly;

		[FactoryUpdate]
		protected internal override Task UpdateAsync(CancellationToken cancellationToken = default)
		{
			UpdateCount++;
			return Task.CompletedTask;
		}
	}
}
