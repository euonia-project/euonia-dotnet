using Nerosoft.Euonia.Execution;
using Nerosoft.Euonia.Tenancy;

namespace Nerosoft.Euonia.Core.Tests.Tenancy;

/// <summary>
/// 验证执行上下文、租户作用域、写入守卫、解析链与键转换的核心行为。
/// </summary>
public class TenancyCoreTests
{
	private static TenantInfo NewTenant(string id, string? identifier = null, TenantStatus status = TenantStatus.Active)
	{
		return new TenantInfo { Id = id, Identifier = identifier, Name = id, Status = status };
	}

	/// <summary>
	/// 执行上下文按后进先出恢复，嵌套作用域互不覆盖。
	/// </summary>
	[Fact]
	public void AmbientExecutionContext_ShouldRestoreInLifoOrder()
	{
		AmbientExecutionContext.Reset();

		using (AmbientExecutionContext.Push(context => context.TenantId = "a"))
		{
			Assert.Equal("a", AmbientExecutionContext.Current!.TenantId);

			using (AmbientExecutionContext.Push(context => context.TenantId = "b"))
			{
				Assert.Equal("b", AmbientExecutionContext.Current!.TenantId);
			}

			Assert.Equal("a", AmbientExecutionContext.Current!.TenantId);
		}

		Assert.Null(AmbientExecutionContext.Current);
	}

	/// <summary>
	/// 乱序释放不会覆盖当前快照。
	/// </summary>
	[Fact]
	public void AmbientExecutionContext_ShouldIgnoreOutOfOrderDispose()
	{
		AmbientExecutionContext.Reset();

		var outer = AmbientExecutionContext.Push(context => context.TenantId = "a");
		var inner = AmbientExecutionContext.Push(context => context.TenantId = "b");

		outer.Dispose();

		Assert.Equal("b", AmbientExecutionContext.Current!.TenantId);
		inner.Dispose();
		Assert.Equal("a", AmbientExecutionContext.Current!.TenantId);
		outer.Dispose();
		AmbientExecutionContext.Reset();
	}

	/// <summary>
	/// 租户作用域释放后恢复进入前的租户。
	/// </summary>
	[Fact]
	public void TenantScopeFactory_ShouldRestorePreviousTenant()
	{
		AmbientExecutionContext.Reset();
		var factory = new TenantScopeFactory();

		using (factory.Begin(NewTenant("a")))
		{
			Assert.Equal("a", AmbientExecutionContext.Current!.TenantId);

			using (new TenantScopeFactory(new MultiTenancyOptions { CrossTenantScopeAuthorizer = _ => true }).BeginCrossTenant("support", "b"))
			{
				Assert.Equal("b", AmbientExecutionContext.Current!.TenantId);
				Assert.True(AmbientExecutionContext.Current!.IsCrossTenant);
				Assert.Equal("b", AmbientExecutionContext.Current!.TargetTenantId);
			}

			Assert.Equal("a", AmbientExecutionContext.Current!.TenantId);
			Assert.False(AmbientExecutionContext.Current!.IsCrossTenant);
		}

		Assert.Null(AmbientExecutionContext.Current);
	}

	/// <summary>
	/// 系统级跨租户作用域内进入具体租户时，target 收敛到该租户，不继续代表全租户。
	/// </summary>
	[Fact]
	public void TenantScopeFactory_ShouldNarrowFullCrossTenantWhenEnteringTenant()
	{
		AmbientExecutionContext.Reset();
		var factory = new TenantScopeFactory(new MultiTenancyOptions { AllowSystemCrossTenant = true });

		using (factory.BeginCrossTenant("retention"))
		using (factory.Begin(NewTenant("a")))
		{
			// 无操作人身份的全租户作用域进入具体租户后，actor 与 target 相同，不再具有跨租户语义。
			Assert.Equal("a", AmbientExecutionContext.Current!.TenantId);
			Assert.False(AmbientExecutionContext.Current!.IsCrossTenant);
			Assert.Equal("a", AmbientExecutionContext.Current!.TargetTenantId);
			Assert.Null(AmbientExecutionContext.Current!.CrossTenantReason);
		}
	}

	/// <summary>
	/// 未配置授权回调时跨租户作用域默认拒绝。
	/// </summary>
	[Fact]
	public void TenantScopeFactory_ShouldRejectUnauthorizedCrossTenant()
	{
		AmbientExecutionContext.Reset();
		var factory = new TenantScopeFactory(new MultiTenancyOptions());

		Assert.Throws<UnauthorizedAccessException>(() => factory.BeginCrossTenant("support", "b"));
	}

	/// <summary>
	/// 四参数 Begin 在未配置授权回调时拒绝跨租户作用域。
	/// </summary>
	[Fact]
	public void TenantScopeFactory_BeginWithActorAndTarget_ShouldRejectUnauthorizedCrossTenant()
	{
		AmbientExecutionContext.Reset();
		var factory = new TenantScopeFactory(new MultiTenancyOptions());

		Assert.Throws<UnauthorizedAccessException>(() => factory.Begin(NewTenant("b"), "a", "b", "support"));

		AmbientExecutionContext.Reset();
	}

	/// <summary>
	/// 四参数 Begin 经宿主授权后安装跨租户作用域，操作人、目标与原因均正确。
	/// </summary>
	[Fact]
	public void TenantScopeFactory_BeginWithActorAndTarget_ShouldAuthorizeCrossTenant()
	{
		AmbientExecutionContext.Reset();
		var factory = new TenantScopeFactory(new MultiTenancyOptions { CrossTenantScopeAuthorizer = _ => true });

		using (var scope = factory.Begin(NewTenant("b"), "a", "b", "support"))
		{
			Assert.Equal("a", AmbientExecutionContext.Current!.ActorTenantId);
			Assert.Equal("b", AmbientExecutionContext.Current!.TargetTenantId);
			Assert.True(AmbientExecutionContext.Current!.IsCrossTenant);
			Assert.Equal("support", AmbientExecutionContext.Current!.CrossTenantReason);

			Assert.Equal("a", scope.Context.ActorTenantId);
			Assert.Equal("b", scope.Context.TargetTenantId);
			Assert.True(scope.Context.IsCrossTenant);
			Assert.Equal("support", scope.Context.CrossTenantReason);
		}

		Assert.Null(AmbientExecutionContext.Current);
	}

	/// <summary>
	/// 四参数 Begin 在 actor 与 target 相同时无需授权，也不标记为跨租户。
	/// </summary>
	[Fact]
	public void TenantScopeFactory_BeginWithSameActorAndTarget_ShouldNotRequireAuthorization()
	{
		AmbientExecutionContext.Reset();
		var factory = new TenantScopeFactory(new MultiTenancyOptions());

		using (var scope = factory.Begin(NewTenant("a"), "a", "a", "support"))
		{
			Assert.Equal("a", AmbientExecutionContext.Current!.ActorTenantId);
			Assert.Equal("a", AmbientExecutionContext.Current!.TargetTenantId);
			Assert.False(AmbientExecutionContext.Current!.IsCrossTenant);
			Assert.Null(AmbientExecutionContext.Current!.CrossTenantReason);

			Assert.Equal("a", scope.Context.ActorTenantId);
			Assert.Equal("a", scope.Context.TargetTenantId);
			Assert.False(scope.Context.IsCrossTenant);
			Assert.Null(scope.Context.CrossTenantReason);
		}

		Assert.Null(AmbientExecutionContext.Current);
	}

	/// <summary>
	/// 同一作用域内切换到另一个租户应被拒绝。
	/// </summary>
	[Fact]
	public void TenantScopeFactory_ShouldRejectSwitchingTenant()
	{
		AmbientExecutionContext.Reset();
		var factory = new TenantScopeFactory();

		using (factory.Begin(NewTenant("a")))
		{
			Assert.Throws<TenantScopeConflictException>(() => factory.Begin(NewTenant("b")));
		}

		AmbientExecutionContext.Reset();
	}

	/// <summary>
	/// 新增实体缺少租户时自动写入当前租户。
	/// </summary>
	[Fact]
	public void TenantEntryGuard_ShouldAssignScopeTenantOnAdd()
	{
		var context = new TenantEntryContext(
			TenantEntryOperation.Added,
			null,
			null,
			"a",
			null,
			TenantStatus.Active,
			false,
			false);

		Assert.Equal("a", TenantEntryGuard.Validate(context));
	}

	/// <summary>
	/// 全租户跨租户作用域只读，写入应被拒绝。
	/// </summary>
	[Fact]
	public void TenantEntryGuard_ShouldRejectWritesInAllTenantScope()
	{
		var context = new TenantEntryContext(
			TenantEntryOperation.Added,
			null,
			null,
			null,
			null,
			TenantStatus.Active,
			true,
			false);

		Assert.Throws<CrossTenantOperationException>(() => TenantEntryGuard.Validate(context));
	}

	/// <summary>
	/// 目标租户跨租户作用域允许写入目标租户。
	/// </summary>
	[Fact]
	public void TenantEntryGuard_ShouldAllowTargetTenantWrite()
	{
		var context = new TenantEntryContext(
			TenantEntryOperation.Added,
			null,
			null,
			"b",
			"b",
			TenantStatus.Active,
			true,
			false);

		Assert.Equal("b", TenantEntryGuard.Validate(context));
	}

	/// <summary>
	/// 修改实体租户应被拒绝。
	/// </summary>
	[Fact]
	public void TenantEntryGuard_ShouldRejectTenantMigration()
	{
		var context = new TenantEntryContext(
			TenantEntryOperation.Modified,
			"b",
			"a",
			"a",
			null,
			TenantStatus.Active,
			false,
			false);

		Assert.Throws<CrossTenantOperationException>(() => TenantEntryGuard.Validate(context));
	}

	/// <summary>
	/// 停用租户默认拒绝写入。
	/// </summary>
	[Fact]
	public void TenantEntryGuard_ShouldRejectInactiveTenantWrite()
	{
		var context = new TenantEntryContext(
			TenantEntryOperation.Added,
			null,
			null,
			"a",
			null,
			TenantStatus.Archived,
			false,
			false);

		Assert.Throws<TenantSuspendedException>(() => TenantEntryGuard.Validate(context));
	}

	/// <summary>
	/// 解析链按优先级选择候选，并拒绝不一致的候选。
	/// </summary>
	[Fact]
	public async Task TenantResolver_ShouldResolveAndDetectConflicts()
	{
		var store = new InMemoryTenantStore([NewTenant("a", "alpha"), NewTenant("b", "beta")]);
		var options = Microsoft.Extensions.Options.Options.Create(new MultiTenancyOptions());

		var resolver = new TenantResolver(
			[
				new StaticContributor(100, "a"),
				new StaticContributor(200, "alpha"),
			],
			store,
			new StaticOptionsMonitor(options));

		var result = await resolver.ResolveAsync(new TenantResolveContext(), TestContext.Current.CancellationToken);

		Assert.True(result.Succeeded);
		Assert.Equal("a", result.Tenant!.Id);

		var conflictResolver = new TenantResolver(
			[
				new StaticContributor(100, "a"),
				new StaticContributor(200, "beta"),
			],
			store,
			new StaticOptionsMonitor(options));

		var conflict = await conflictResolver.ResolveAsync(new TenantResolveContext(), TestContext.Current.CancellationToken);

		Assert.False(conflict.Succeeded);
		Assert.Equal(TenantFailureCodes.Conflict, conflict.FailureCode);

		var missing = await resolver.ResolveAsync(new TenantResolveContext(), TestContext.Current.CancellationToken);
		Assert.True(missing.Succeeded);
	}

	/// <summary>
	/// 两个租户共享同一 Identifier 时，移除其中一个不能删除另一个租户仍生效的标识映射。
	/// </summary>
	[Fact]
	public async Task InMemoryTenantStore_Remove_ShouldKeepSharedIdentifierMappingOfRemainingTenant()
	{
		var loser = NewTenant("b", "shared");
		var winner = NewTenant("a", "shared");
		var store = new InMemoryTenantStore([loser, winner]);

		Assert.Same(winner, await store.FindByIdentifierAsync("shared", TestContext.Current.CancellationToken));

		Assert.True(store.Remove("b"));

		Assert.Same(winner, await store.FindByIdentifierAsync("shared", TestContext.Current.CancellationToken));
	}

	/// <summary>
	/// RequireTenant=false 时无候选值不视为失败。
	/// </summary>
	[Fact]
	public async Task TenantResolver_WithoutRequirement_ShouldAllowEmpty()
	{
		var store = new InMemoryTenantStore([]);
		var resolver = new TenantResolver([], store, new StaticOptionsMonitor(
			Microsoft.Extensions.Options.Options.Create(new MultiTenancyOptions { RequireTenant = false })));

		var result = await resolver.ResolveAsync(new TenantResolveContext(), TestContext.Current.CancellationToken);

		Assert.Null(result.FailureCode);
		Assert.Null(result.Tenant);
		Assert.False(result.Succeeded);
	}

	/// <summary>
	/// 键转换器按租户添加前缀，并在逃逸作用域内原样返回。
	/// </summary>
	[Fact]
	public void TenantKeyTransformer_ShouldPrefixAndRespectSuppression()
	{
		AmbientExecutionContext.Reset();
		var transformer = new TenantKeyTransformer();

		Assert.Equal("order:1", transformer.Transform("order:1"));

		using (new TenantScopeFactory().Begin(NewTenant("a")))
		{
			Assert.Equal("t:a:order:1", transformer.Transform("order:1"));

			using (KeyTransformSuppression.Suppress())
			{
				Assert.Equal("order:1", transformer.Transform("order:1"));
			}
		}

		AmbientExecutionContext.Reset();
	}

	private sealed class StaticContributor : ITenantResolveContributor
	{
		private readonly string? _value;

		public StaticContributor(int order, string? value)
		{
			Order = order;
			_value = value;
		}

		public int Order { get; }

		public ValueTask<string?> ResolveAsync(TenantResolveContext context, CancellationToken cancellationToken = default)
		{
			return ValueTask.FromResult(_value);
		}
	}

	private sealed class StaticOptionsMonitor : Microsoft.Extensions.Options.IOptionsMonitor<MultiTenancyOptions>
	{
		private readonly MultiTenancyOptions _value;

		public StaticOptionsMonitor(Microsoft.Extensions.Options.IOptions<MultiTenancyOptions> options)
		{
			_value = options.Value;
		}

		public MultiTenancyOptions CurrentValue => _value;

		public MultiTenancyOptions Get(string? name) => _value;

		public IDisposable? OnChange(Action<MultiTenancyOptions, string?> listener) => null;
	}
}
