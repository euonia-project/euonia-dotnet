using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Osba;
using ValidationException = Nerosoft.Euonia.Validation.ValidationException;

namespace Nerosoft.Euonia.Osba.Tests;

/// <summary>
/// 对象图校验的行为测试：覆盖默认兼容、保存期策略、图遍历、路径、聚合、共享/循环、挂起、删除、取消与配置错误。
/// </summary>
public class ObjectGraphValidationTests
{
	private static ServiceProvider CreateProvider()
	{
		var services = new ServiceCollection();
		// 本类保留首轮/复审的行为基线（属性赋值即时记录违规）；独立用例覆盖默认 false。
		services.AddBusinessObject(options => options.CheckRuleOnPropertyChanged = true);
		return services.BuildServiceProvider();
	}

	private static T Attach<T>(T value, IServiceProvider provider)
		where T : ObjectBase
	{
		value.BusinessContext = provider.GetRequiredService<BusinessContext>();
		return value;
	}

	[Fact]
	public async Task SaveAsync_DefaultSelfOnly_ShouldKeepLegacyBehaviorAndIgnoreInvalidChild()
	{
		using var provider = CreateProvider();
		var family = Attach(new BasicFamily(), provider);
		var member = Attach(new BasicMember(), provider);
		member.Role = "bad";
		family.Members.Add(member);

		Assert.False(member.IsValid);
		Assert.True(family.IsValid);

		family.MarkAsChanged();
		await family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken);

		Assert.Equal(1, family.UpdateCount);
		Assert.False(member.IsValid);
		Assert.True(member.HasChangedProperties);
		Assert.Equal(ObjectEditState.None, family.State);
	}

	[Fact]
	public async Task ReachableGraph_Save_ShouldFailOnInvalidChildBeforeFactoryAndKeepParentDirty()
	{
		using var provider = CreateProvider();
		var family = Attach(new ReachableFamily(), provider);
		var valid = Attach(new ReachableMember(), provider);
		var invalid = Attach(new ReachableMember(), provider);
		valid.Role = "ok";
		invalid.Role = "bad";
		family.Members.Add(valid);
		family.Members.Add(invalid);
		family.MarkAsChanged();

		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));

		Assert.IsAssignableFrom<ValidationException>(exception);
		Assert.Equal(0, family.UpdateCount);
		Assert.Equal(0, family.DeleteCount);
		Assert.Equal(ObjectEditState.Changed, family.State);
		Assert.True(family.HasChangedProperties);
		Assert.False(family.IsBusy);
		Assert.True(family.IsValid);
		Assert.False(invalid.IsValid);
		Assert.True(invalid.HasChangedProperties);

		var failure = Assert.Single(exception.Failures);
		Assert.Equal("$.Members[1].Role", failure.Path);
		Assert.Equal("$.Members[1]", failure.ObjectPath);
		Assert.Equal(nameof(ReachableMember.Role), failure.PropertyName);
		Assert.Equal(typeof(ReachableMember), failure.ObjectType);
		Assert.Equal(RuleSeverity.Error, failure.Severity);
		Assert.Equal("$.Members[1].Role", Assert.Single(exception.Errors).PropertyName);
	}

	[Fact]
	public async Task ReachableGraph_Save_ShouldSucceedWhenAllNodesValid_AndNotAcceptChildChanges()
	{
		using var provider = CreateProvider();
		var family = Attach(new ReachableFamily(), provider);
		var member = Attach(new ReachableMember(), provider);
		member.Role = "ok";
		family.Members.Add(member);
		family.MarkAsChanged();

		await family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken);

		Assert.Equal(1, family.UpdateCount);
		Assert.Equal(ObjectEditState.None, family.State);
		Assert.True(member.IsValid);
		// 图校验只负责判定能否保存，不替业务方法持久化并提交子对象变更。
		Assert.True(member.HasChangedProperties);
	}

	[Fact]
	public async Task ReachableGraph_ShouldValidateCleanChildWithExistingBrokenRule()
	{
		using var provider = CreateProvider();
		var family = Attach(new ReachableFamily(), provider);
		var member = Attach(new ReachableMember(), provider);
		member.Role = "bad";
		member.AcceptChanges();
		Assert.False(member.HasChangedProperties);
		Assert.False(member.IsValid);
		family.Members.Add(member);
		family.MarkAsChanged();

		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));

		Assert.Equal("$.Members[0].Role", Assert.Single(exception.Failures).Path);
		Assert.Equal(0, family.UpdateCount);
	}

	[Fact]
	public async Task ChangedGraph_ShouldSkipCleanDescendantButKeepRootValidation()
	{
		using var provider = CreateProvider();
		var family = Attach(new ChangedFamily(), provider);
		var member = Attach(new ChangedMember(), provider);
		member.Role = "bad";
		member.AcceptChanges();
		Assert.False(member.HasChangedProperties);
		family.Members.Add(member);
		family.MarkAsChanged();

		await family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal(1, family.UpdateCount);

		var report = await family.ValidateGraphAsync(
			new ObjectGraphValidationOptions { Scope = ObjectGraphValidationScope.ChangedOnly },
			TestContext.Current.CancellationToken);
		Assert.True(report.IsValid);
		Assert.Empty(report.Failures);

		// 变更图也包含编辑状态不是 None 的节点，即使它的字段本身已经干净。
		member.MarkAsNew();
		Assert.False(member.HasChangedProperties);
		Assert.Equal(ObjectEditState.New, member.State);
		var markedReport = await family.ValidateGraphAsync(
			new ObjectGraphValidationOptions { Scope = ObjectGraphValidationScope.ChangedOnly },
			TestContext.Current.CancellationToken);
		Assert.Equal("$.Members[0].Role", Assert.Single(markedReport.Failures).Path);
	}

	[Fact]
	public async Task ValidateGraphAsync_StaticApi_ShouldSupportContainerRoot()
	{
		using var provider = CreateProvider();
		var list = new ObservableList<ReachableMember>();
		var valid = Attach(new ReachableMember(), provider);
		var invalid = Attach(new ReachableMember(), provider);
		valid.Role = "ok";
		invalid.Role = "bad";
		list.Add(valid);
		list.Add(invalid);

		var report = await ObjectGraphValidator.ValidateAsync(
			list,
			cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal("$[1].Role", Assert.Single(report.Failures).Path);
		Assert.Equal("$[1]", Assert.Single(report.Failures).ObjectPath);

		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => ObjectGraphValidator.EnsureValidAsync(
				list,
				cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("$[1].Role", Assert.Single(exception.Failures).Path);
	}

	[Fact]
	public async Task ChangedGraph_ShouldValidateDirtyGrandchildUnderCleanIntermediateNode()
	{
		using var provider = CreateProvider();
		var family = Attach(new ChangedFamily(), provider);
		var member = Attach(new ChangedMember(), provider);
		var validDetail = Attach(new ChangedDetail(), provider);
		var invalidDetail = Attach(new ChangedDetail(), provider);
		validDetail.Code = "ok";
		invalidDetail.Code = "bad";
		member.Details.Add(validDetail);
		member.Details.Add(invalidDetail);
		member.AcceptChanges();
		Assert.False(member.HasChangedProperties);
		Assert.True(invalidDetail.HasChangedProperties);
		family.Members.Add(member);
		family.MarkAsChanged();

		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));

		Assert.Equal("$.Members[0].Details[1].Code", Assert.Single(exception.Failures).Path);
		Assert.Equal(0, family.UpdateCount);
	}

	[Fact]
	public async Task ReachableGraph_ShouldAggregateNestedViolationsInDeterministicOrder()
	{
		using var provider = CreateProvider();
		var family = Attach(new NestedRoot(), provider);
		var branch = Attach(new NestedBranch(), provider);
		var validLeaf = Attach(new NestedLeaf(), provider);
		var invalidLeaf = Attach(new NestedLeaf(), provider);
		branch.Name = "bad";
		validLeaf.Code = "ok";
		invalidLeaf.Code = "bad";
		branch.Leaves.Add(validLeaf);
		branch.Leaves.Add(invalidLeaf);
		family.Branches.Add(branch);
		family.MarkAsChanged();

		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));

		Assert.Equal(0, family.UpdateCount);
		Assert.Equal(
			new[] { "$.Branches[0].Name", "$.Branches[0].Leaves[1].Code" },
			exception.Failures.Select(failure => failure.Path).ToArray());
		Assert.Equal(
			new[] { "$.Branches[0].Name", "$.Branches[0].Leaves[1].Code" },
			exception.Errors.Select(error => error.PropertyName).ToArray());
		Assert.All(exception.Failures, failure => Assert.Equal(RuleSeverity.Error, failure.Severity));
	}

	[Fact]
	public async Task ValidateGraphAsync_ShouldReturnAllViolations_AndEnsureThrowStructuredException()
	{
		using var provider = CreateProvider();
		var family = Attach(new NestedRoot(), provider);
		var branch = Attach(new NestedBranch(), provider);
		var validLeaf = Attach(new NestedLeaf(), provider);
		var invalidLeaf = Attach(new NestedLeaf(), provider);
		branch.Name = "bad";
		validLeaf.Code = "ok";
		invalidLeaf.Code = "bad";
		branch.Leaves.Add(validLeaf);
		branch.Leaves.Add(invalidLeaf);
		family.Branches.Add(branch);

		var report = await family.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.False(report.IsValid);
		Assert.False(report.IsInconclusive);
		Assert.Equal(2, report.ErrorCount);
		Assert.Equal(0, report.WarningCount);
		Assert.Equal(0, report.InformationCount);
		Assert.Empty(report.InconclusivePaths);
		Assert.Equal(
			new[] { "$.Branches[0].Name", "$.Branches[0].Leaves[1].Code" },
			report.Failures.Select(failure => failure.Path).ToArray());
		Assert.Equal("$.Branches[0]", report.Failures[0].ObjectPath);
		Assert.Equal(nameof(NestedBranch.Name), report.Failures[0].PropertyName);
		Assert.Equal("$.Branches[0].Leaves[1]", report.Failures[1].ObjectPath);
		Assert.Equal(nameof(NestedLeaf.Code), report.Failures[1].PropertyName);

		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => family.EnsureGraphValidAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal(2, exception.Failures.Count);
		Assert.Equal(report.Failures.Select(failure => failure.Path), exception.Errors.Select(error => error.PropertyName));
		Assert.Equal(ObjectEditState.None, family.State);
		Assert.Equal(0, family.UpdateCount);
	}

	[Fact]
	public async Task ValidateGraphAsync_ShouldReportRootFailurePaths()
	{
		using var provider = CreateProvider();
		var member = Attach(new ReachableMember(), provider);
		member.Role = "bad";

		var report = await member.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		var failure = Assert.Single(report.Failures);
		Assert.Equal("$.Role", failure.Path);
		Assert.Equal("$", failure.ObjectPath);
		Assert.Equal(nameof(ReachableMember.Role), failure.PropertyName);
		Assert.Equal(RuleSeverity.Error, failure.Severity);

		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => member.EnsureGraphValidAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("$.Role", Assert.Single(exception.Errors).PropertyName);

		var family = Attach(new ReachableFamily(), provider);
		family.PublicRules.AddInstanceRule(new AlwaysFailGraphRule());
		var objectReport = await family.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		var objectFailure = Assert.Single(objectReport.Failures);
		Assert.Equal("$", objectFailure.Path);
		Assert.Equal("$", objectFailure.ObjectPath);
		Assert.Null(objectFailure.PropertyName);
		Assert.Equal(typeof(ReachableFamily), objectFailure.ObjectType);

		var objectException = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => family.EnsureGraphValidAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("$", Assert.Single(objectException.Errors).PropertyName);
	}

	[Fact]
	public async Task ValidateGraphAsync_ShouldReportChildObjectLevelViolationAtNodePath()
	{
		using var provider = CreateProvider();
		var family = Attach(new ReachableFamily(), provider);
		var member = Attach(new ReachableMember(), provider);
		member.Role = "ok";
		member.PublicRules.AddInstanceRule(new AlwaysFailGraphRule());
		family.Members.Add(member);

		var report = await family.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		var failure = Assert.Single(report.Failures);
		Assert.Equal("$.Members[0]", failure.Path);
		Assert.Equal("$.Members[0]", failure.ObjectPath);
		Assert.Null(failure.PropertyName);
		Assert.Equal(RuleSeverity.Error, failure.Severity);
		Assert.Equal(typeof(ReachableMember), failure.ObjectType);

		family.MarkAsChanged();
		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("$.Members[0]", Assert.Single(exception.Errors).PropertyName);
		Assert.Null(Assert.Single(exception.Failures).PropertyName);
	}

	[Fact]
	public async Task ValidateGraphAsync_ShouldIncludeWarningsAndInformationWithoutFailing()
	{
		using var provider = CreateProvider();
		var family = Attach(new ReachableFamily(), provider);
		var member = Attach(new ReachableMember(), provider);
		member.Role = "ok";
		member.PublicRules.AddInstanceRule(new WarningOnlyGraphRule());
		member.PublicRules.AddInstanceRule(new InformationOnlyGraphRule());
		family.Members.Add(member);

		var report = await family.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.True(report.IsValid);
		Assert.False(report.IsInconclusive);
		Assert.Equal(0, report.ErrorCount);
		Assert.Equal(1, report.WarningCount);
		Assert.Equal(1, report.InformationCount);
		Assert.Equal(
			new[] { RuleSeverity.Warning, RuleSeverity.Information },
			report.Failures.Select(failure => failure.Severity).ToArray());
		Assert.All(report.Failures, failure => Assert.Equal("$.Members[0]", failure.Path));

		await family.EnsureGraphValidAsync(cancellationToken: TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task ValidateGraphAsync_ChangedOnly_ShouldAlwaysIncludeRootAndSkipCleanChildren()
	{
		using var provider = CreateProvider();
		var family = Attach(new ChangedFamily(), provider);
		var cleanInvalid = Attach(new ChangedMember(), provider);
		cleanInvalid.Role = "bad";
		cleanInvalid.AcceptChanges();
		family.Members.Add(cleanInvalid);

		var changedReport = await family.ValidateGraphAsync(
			new ObjectGraphValidationOptions { Scope = ObjectGraphValidationScope.ChangedOnly },
			TestContext.Current.CancellationToken);
		Assert.True(changedReport.IsValid);
		Assert.Empty(changedReport.Failures);

		var reachableReport = await family.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal("$.Members[0].Role", Assert.Single(reachableReport.Failures).Path);

		var rootOnly = Attach(new ChangedFamily(), provider);
		rootOnly.PublicRules.AddInstanceRule(new AlwaysFailGraphRule());
		var rootReport = await rootOnly.ValidateGraphAsync(
			new ObjectGraphValidationOptions { Scope = ObjectGraphValidationScope.ChangedOnly },
			TestContext.Current.CancellationToken);
		Assert.Equal("$", Assert.Single(rootReport.Failures).Path);
	}

	[Fact]
	public async Task ValidateGraphAsync_AndSave_ShouldRunDeferredPropertyRules()
	{
		using var provider = CreateProvider();
		var explicitFamily = Attach(new DeferredFamily(), provider);
		var explicitMember = Attach(new DeferredMember(), provider);
		explicitMember.Role = "bad";
		explicitFamily.Members.Add(explicitMember);
		Assert.False(await explicitMember.ValidateAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("Role", Assert.Single(explicitMember.GetBrokenRules()).Property);

		var report = await explicitFamily.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal("$.Members[0].Role", Assert.Single(report.Failures).Path);
		Assert.False(explicitMember.IsValid);

		var saveFamily = Attach(new DeferredFamily(), provider);
		var saveMember = Attach(new DeferredMember(), provider);
		saveMember.Role = "bad";
		saveFamily.Members.Add(saveMember);
		saveFamily.MarkAsChanged();

		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => saveFamily.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("$.Members[0].Role", Assert.Single(exception.Failures).Path);
		Assert.Equal(0, saveFamily.UpdateCount);
		Assert.False(saveMember.IsValid);
	}

	[Fact]
	public async Task ReachableGraph_Save_ShouldTreatSuspendedChildAsInconclusive()
	{
		using var provider = CreateProvider();
		var family = Attach(new ReachableFamily(), provider);
		var member = Attach(new ReachableMember(), provider);
		member.Role = "bad";
		family.Members.Add(member);
		family.MarkAsChanged();
		member.SuspendRuleChecking();

		await family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal(1, family.UpdateCount);

		var report = await family.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.True(report.IsValid);
		Assert.True(report.IsInconclusive);
		Assert.Equal(0, report.ErrorCount);
		Assert.Empty(report.Failures);
		Assert.Equal(new[] { "$.Members[0]" }, report.InconclusivePaths);

		member.ResumeRuleChecking();
		var afterResume = await family.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.False(afterResume.IsValid);
		Assert.Equal("$.Members[0].Role", Assert.Single(afterResume.Failures).Path);
	}

	[Fact]
	public async Task ReachableGraph_Save_ShouldHonorChildDeletionRuleSwitch()
	{
		using var provider = CreateProvider();
		var skipFamily = Attach(new ReachableFamily(), provider);
		var skipMember = Attach(new ReachableMember(), provider);
		skipMember.Role = "bad";
		skipMember.MarkAsDeleted(checkObjectRules: false);
		skipFamily.Members.Add(skipMember);
		skipFamily.MarkAsChanged();

		await skipFamily.SaveAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal(1, skipFamily.UpdateCount);
		Assert.False(skipMember.IsValid);
		Assert.Equal(ObjectEditState.Deleted, skipMember.State);

		var checkFamily = Attach(new ReachableFamily(), provider);
		var checkMember = Attach(new ReachableMember(), provider);
		checkMember.Role = "bad";
		checkMember.MarkAsDeleted(checkObjectRules: true);
		checkFamily.Members.Add(checkMember);
		checkFamily.MarkAsChanged();

		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => checkFamily.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("$.Members[0].Role", Assert.Single(exception.Failures).Path);
		Assert.Equal(0, checkFamily.UpdateCount);
	}

	[Fact]
	public async Task ReachableGraph_Save_ShouldSkipGraphValidationWhenRootDeleteSkipsRules()
	{
		using var provider = CreateProvider();
		var family = Attach(new ReachableFamily(), provider);
		var member = Attach(new ReachableMember(), provider);
		member.Role = "bad";
		family.Members.Add(member);
		family.MarkAsDeleted(checkObjectRules: false);

		await family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal(0, family.UpdateCount);
		Assert.Equal(1, family.DeleteCount);
		Assert.False(member.IsValid);
		Assert.Equal(ObjectEditState.None, family.State);
	}

	[Fact]
	public async Task ValidateGraphAsync_ShouldTraverseDictionaryByKey_AndIgnoreRemovedEntry()
	{
		using var provider = CreateProvider();
		var family = Attach(new DictFamily(), provider);
		var first = Attach(new DictMember(), provider);
		var second = Attach(new DictMember(), provider);
		first.Role = "ok";
		second.Role = "bad";
		family.Members.Add("first", first);
		family.Members.Add("second", second);
		family.MarkAsChanged();

		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("$.Members[second].Role", Assert.Single(exception.Failures).Path);
		Assert.Equal(0, family.UpdateCount);

		Assert.True(family.Members.Remove("second"));
		await family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal(1, family.UpdateCount);
	}

	[Fact]
	public async Task ValidateGraphAsync_ShouldKeepRealListIndexesWhenSkippingNonGraphItems()
	{
		using var provider = CreateProvider();
		var family = Attach(new MixedListRoot(), provider);
		var member = Attach(new ReachableMember(), provider);
		member.Role = "bad";
		family.Items.Add("ignored");
		family.Items.Add(member);
		family.MarkAsChanged();

		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("$.Items[1].Role", Assert.Single(exception.Failures).Path);
		Assert.Equal(0, family.UpdateCount);
	}

	[Fact]
	public async Task ValidateGraphAsync_ShouldVisitSharedChildOnceAndReportFirstPath()
	{
		using var provider = CreateProvider();
		var root = Attach(new SharedRoot(), provider);
		var shared = Attach(new SharedLeaf(), provider);
		shared.Role = "bad";
		root.Left = shared;
		root.Right = shared;
		_countingObjectRuleCalls = 0;

		var report = await root.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal(1, _countingObjectRuleCalls);
		Assert.Equal("$.Left.Role", Assert.Single(report.Failures).Path);
		Assert.Equal("$.Left", Assert.Single(report.Failures).ObjectPath);
	}

	[Fact]
	public async Task ValidateGraphAsync_ShouldTerminateOnCycle()
	{
		using var provider = CreateProvider();
		var root = Attach(new CycleRoot(), provider);
		var child = Attach(new CycleChild(), provider);
		root.Child = child;
		child.Parent = root;
		child.Role = "bad";

		var report = await root.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal("$.Child.Role", Assert.Single(report.Failures).Path);
		Assert.False(report.IsInconclusive);
	}

	[Fact]
	public async Task ValidateGraphAsync_ShouldRespectMaxDepth()
	{
		using var provider = CreateProvider();
		var root = Attach(new NestedRoot(), provider);
		var branch = Attach(new NestedBranch(), provider);
		var leaf = Attach(new NestedLeaf(), provider);
		branch.Name = "ok";
		leaf.Code = "bad";
		branch.Leaves.Add(leaf);
		root.Branches.Add(branch);

		// 深度只统计业务对象：Family(0) -> Branch(1) -> Leaf(2)，两层容器不额外计深。
		var reportAtTwo = await root.ValidateGraphAsync(
			new ObjectGraphValidationOptions { MaxDepth = 2 },
			TestContext.Current.CancellationToken);
		Assert.True(reportAtTwo.IsComplete);
		Assert.Equal("$.Branches[0].Leaves[0].Code", Assert.Single(reportAtTwo.Failures).Path);

		var report = await root.ValidateGraphAsync(
			new ObjectGraphValidationOptions { MaxDepth = 1 },
			TestContext.Current.CancellationToken);
		Assert.True(report.IsValid);
		Assert.False(report.IsComplete);
		Assert.Empty(report.Failures);
		Assert.Equal(new[] { "$.Branches[0].Leaves[0]" }, report.TruncatedPaths);

		var exception = await Assert.ThrowsAsync<ObjectGraphDepthExceededException>(
			() => root.EnsureGraphValidAsync(
				new ObjectGraphValidationOptions { MaxDepth = 1 },
				TestContext.Current.CancellationToken));
		Assert.Equal(1, exception.MaxDepth);
		Assert.Equal(new[] { "$.Branches[0].Leaves[0]" }, exception.TruncatedPaths);
		Assert.IsNotAssignableFrom<ValidationException>(exception);
	}

	[Fact]
	public async Task ValidateGraphAsync_ShouldRejectInvalidArgumentsAndBadGraphNode()
	{
		using var provider = CreateProvider();
		var root = Attach(new NestedRoot(), provider);

		await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
			() => root.ValidateGraphAsync(
				new ObjectGraphValidationOptions { MaxDepth = -1 },
				TestContext.Current.CancellationToken));
		await Assert.ThrowsAsync<ArgumentNullException>(
			() => ObjectGraphValidator.ValidateAsync(
				null!,
				cancellationToken: TestContext.Current.CancellationToken));
		await Assert.ThrowsAsync<ArgumentException>(
			() => ObjectGraphValidator.ValidateAsync(
				new object(),
				cancellationToken: TestContext.Current.CancellationToken));
		await Assert.ThrowsAsync<InvalidOperationException>(
			() => ObjectGraphValidator.ValidateAsync(
				new BrokenGraphNode(),
				cancellationToken: TestContext.Current.CancellationToken));
		await Assert.ThrowsAsync<InvalidOperationException>(
			() => ObjectGraphValidator.EnsureValidAsync(
				new BrokenGraphNode(),
				cancellationToken: TestContext.Current.CancellationToken));
	}

	[Fact]
	public async Task ValidateGraphAsync_ShouldHonorCancellationBeforeRunningRules()
	{
		using var provider = CreateProvider();
		var root = Attach(new SharedRoot(), provider);
		var shared = Attach(new SharedLeaf(), provider);
		shared.Role = "bad";
		root.Left = shared;
		root.Right = shared;
		_countingObjectRuleCalls = 0;
		using var cts = new CancellationTokenSource();
		cts.Cancel();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(
			() => root.ValidateGraphAsync(cancellationToken: cts.Token));
		Assert.Equal(0, _countingObjectRuleCalls);
	}

	[Fact]
	public async Task ValidateGraphAsync_AndSave_ShouldRejectUnwiredNodeWithPath()
	{
		using var provider = CreateProvider();
		var family = Attach(new ReachableFamily(), provider);
		var unwired = new ReachableMember();
		family.Members.Add(unwired);

		var reportException = await Assert.ThrowsAsync<InvalidOperationException>(
			() => family.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Contains("$.Members[0]", reportException.Message);
		Assert.Contains(typeof(ReachableMember).FullName!, reportException.Message);

		family.MarkAsChanged();
		var saveException = await Assert.ThrowsAsync<InvalidOperationException>(
			() => family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Contains("$.Members[0]", saveException.Message);
		Assert.Equal(0, family.UpdateCount);
	}

	[Fact]
	public void GetGraphChildren_ShouldSnapshotDirectFieldsAndContainerItems()
	{
		using var provider = CreateProvider();
		var family = Attach(new BasicFamily(), provider);
		Assert.Empty(family.GetGraphChildren());

		var members = family.Members;
		var familyChildren = Assert.Single(family.GetGraphChildren());
		Assert.Same(members, familyChildren.Value);
		Assert.Equal(nameof(BasicFamily.Members), familyChildren.PathSegment);
		Assert.Same(BasicFamily.MembersProperty, familyChildren.Property);

		var emptySnapshot = members.GetGraphChildren();
		Assert.Empty(emptySnapshot);
		var member = Attach(new BasicMember(), provider);
		members.Add(member);
		Assert.Empty(emptySnapshot);
		var item = Assert.Single(members.GetGraphChildren());
		Assert.Same(member, item.Value);
		Assert.Equal("[0]", item.PathSegment);
		Assert.Null(item.Property);
	}

	[Fact]
	public async Task ValidateGraphAsync_AndSave_ShouldValidateLoadedAndBypassWrittenChildProperties()
	{
		using var provider = CreateProvider();
		var family = Attach(new ReachableFamily(), provider);
		var loaded = Attach(new ReachableMember(), provider);
		loaded.LoadProperty(ReachableMember.RoleProperty, "bad");
		Assert.False(loaded.HasChangedProperties);
		Assert.True(loaded.IsValid);
		family.Members.Add(loaded);

		var report = await family.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal("$.Members[0].Role", Assert.Single(report.Failures).Path);
		Assert.False(loaded.IsValid);

		family.MarkAsChanged();
		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("$.Members[0].Role", Assert.Single(exception.Failures).Path);
		Assert.Equal(0, family.UpdateCount);

		using var provider2 = CreateProvider();
		var bypassFamily = Attach(new ReachableFamily(), provider2);
		var bypassed = Attach(new ReachableMember(), provider2);
		using (bypassed.Bypass())
		{
			bypassed.Role = "bad";
		}
		Assert.True(bypassed.IsValid);
		bypassFamily.Members.Add(bypassed);
		bypassFamily.MarkAsChanged();

		var bypassException = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => bypassFamily.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("$.Members[0].Role", Assert.Single(bypassException.Failures).Path);
		Assert.Equal(0, bypassFamily.UpdateCount);
	}

	[Fact]
	public async Task ValidateGraphAsync_AndSave_ShouldCheckUntouchedRequiredChildProperty()
	{
		using var provider = CreateProvider();
		var family = Attach(new RequiredFamily(), provider);
		var member = Attach(new RequiredMember(), provider);
		Assert.False(member.HasChangedProperties);
		family.Members.Add(member);

		var report = await family.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal("$.Members[0].Name", Assert.Single(report.Failures).Path);
		Assert.Equal(nameof(RequiredMember.Name), Assert.Single(report.Failures).PropertyName);

		family.MarkAsChanged();
		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("$.Members[0].Name", Assert.Single(exception.Failures).Path);
		Assert.Equal(0, family.UpdateCount);
	}

	[Fact]
	public async Task ReachableGraph_Save_ShouldValidateCleanRootWhenCollectionChangeWasSuppressed()
	{
		using var provider = CreateProvider();
		var family = Attach(new ReachableFamily(), provider);
		var invalid = Attach(new ReachableMember(), provider);
		invalid.Role = "bad";
		using (family.Members.SuppressListChangedEvents)
		{
			family.Members.Add(invalid);
		}
		Assert.False(family.HasChangedProperties);
		Assert.Equal(ObjectEditState.None, family.State);

		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("$.Members[0].Role", Assert.Single(exception.Failures).Path);
		Assert.Equal(0, family.UpdateCount);
		Assert.Equal(ObjectEditState.None, family.State);

		var dictFamily = Attach(new DictFamily(), provider);
		var dictInvalid = Attach(new DictMember(), provider);
		dictInvalid.Role = "bad";
		var dictionary = dictFamily.Members;
		((Dictionary<string, DictMember>)dictionary).Add("second", dictInvalid);
		Assert.False(dictFamily.HasChangedProperties);
		var dictException = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => dictFamily.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("$.Members[second].Role", Assert.Single(dictException.Failures).Path);
		Assert.Equal(0, dictFamily.UpdateCount);

		var cleanFamily = Attach(new ReachableFamily(), provider);
		var valid = Attach(new ReachableMember(), provider);
		valid.Role = "ok";
		using (cleanFamily.Members.SuppressListChangedEvents)
		{
			cleanFamily.Members.Add(valid);
		}
		Assert.False(cleanFamily.HasChangedProperties);
		var result = await cleanFamily.SaveAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Same(cleanFamily, result);
		Assert.Equal(0, cleanFamily.UpdateCount);
	}

	[Fact]
	public async Task ReachableGraph_Save_ShouldAggregateRootAndChildViolations()
	{
		using var provider = CreateProvider();
		var family = Attach(new ReachableFamily(), provider);
		var invalid = Attach(new ReachableMember(), provider);
		invalid.Role = "bad";
		family.Members.Add(invalid);
		family.PublicRules.AddInstanceRule(new AlwaysFailGraphRule());
		family.MarkAsChanged();

		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));

		Assert.Equal(0, family.UpdateCount);
		Assert.Equal(
			new[] { "$", "$.Members[0].Role" },
			exception.Failures.Select(failure => failure.Path).ToArray());
		Assert.Equal(
			new[] { "$", "$.Members[0].Role" },
			exception.Errors.Select(error => error.PropertyName).ToArray());
		Assert.Null(exception.Failures[0].PropertyName);
		Assert.Equal("$", exception.Failures[0].ObjectPath);
	}

	[Fact]
	public async Task ReachableGraph_Save_ShouldHonorRootSuspendRuleChecking()
	{
		using var provider = CreateProvider();
		var family = Attach(new ReachableFamily(), provider);
		var invalid = Attach(new ReachableMember(), provider);
		invalid.Role = "bad";
		family.Members.Add(invalid);
		family.MarkAsChanged();
		family.SuspendRuleChecking();

		await family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal(1, family.UpdateCount);
		Assert.False(invalid.IsValid);
		Assert.Equal(ObjectEditState.None, family.State);

		var report = await family.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.True(report.IsValid);
		Assert.True(report.IsInconclusive);
		Assert.Empty(report.Failures);
		Assert.Equal(new[] { "$", "$.Members[0]" }, report.InconclusivePaths);

		family.ResumeRuleChecking();
		var resumed = await family.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.False(resumed.IsInconclusive);
		Assert.Equal("$.Members[0].Role", Assert.Single(resumed.Failures).Path);
	}

	[Fact]
	public async Task ReachableGraph_Save_ShouldPropagateRootOperationScopesToDescendants()
	{
		using var provider = CreateProvider();

		// 1. BypassRule<T> 在根挂载，子对象同名规则也必须被排除。
		var family = Attach(new ReachableFamily(), provider);
		var invalid = Attach(new ReachableMember(), provider);
		invalid.Role = "bad";
		family.Members.Add(invalid);
		family.MarkAsChanged();
		var excludeScope = new RuleScope();
		excludeScope.Exclude(typeof(RejectValueRule));
		family.RuleSet.AttachOperationRules(excludeScope);
		try
		{
			await family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken);
		}
		finally
		{
			family.RuleSet.DetachOperationRules(excludeScope);
		}
		Assert.Equal(1, family.UpdateCount);

		var afterDetach = await family.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal("$.Members[0].Role", Assert.Single(afterDetach.Failures).Path);

		// 2. BypassRuleChecks 挂起根范围后，整个图都不产生业务结论。
		var skipFamily = Attach(new ReachableFamily(), provider);
		var skipInvalid = Attach(new ReachableMember(), provider);
		skipInvalid.Role = "bad";
		skipFamily.Members.Add(skipInvalid);
		skipFamily.MarkAsChanged();
		var skipScope = new RuleScope();
		skipScope.SkipAllChecks();
		skipFamily.RuleSet.AttachOperationRules(skipScope);
		try
		{
			await skipFamily.SaveAsync(cancellationToken: TestContext.Current.CancellationToken);
		}
		finally
		{
			skipFamily.RuleSet.DetachOperationRules(skipScope);
		}
		Assert.Equal(1, skipFamily.UpdateCount);

		// 3. WithRule 只作用于挂载目标的根节点，不把根属性规则误用到子对象。
		var ruleFamily = Attach(new ReachableFamily(), provider);
		var validMember = Attach(new ReachableMember(), provider);
		validMember.Role = "ok";
		ruleFamily.Members.Add(validMember);
		ruleFamily.MarkAsChanged();
		var addScope = new RuleScope();
		addScope.Add(new AlwaysFailGraphRule());
		ruleFamily.RuleSet.AttachOperationRules(addScope);
		try
		{
			var ruleException = await Assert.ThrowsAsync<ObjectGraphValidationException>(
				() => ruleFamily.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
			Assert.Equal("$", Assert.Single(ruleException.Failures).Path);
		}
		finally
		{
			ruleFamily.RuleSet.DetachOperationRules(addScope);
		}
		Assert.Equal(0, ruleFamily.UpdateCount);
	}

	[Fact]
	public async Task ChangedOnly_ShouldValidateNonBusinessObjectChild()
	{
		using var provider = CreateProvider();
		var root = Attach(new ServiceGraphRoot(), provider);
		var child = Attach(new GraphServiceChild(), provider);
		root.Children.Add(child);

		var changedReport = await root.ValidateGraphAsync(
			new ObjectGraphValidationOptions { Scope = ObjectGraphValidationScope.ChangedOnly },
			TestContext.Current.CancellationToken);
		Assert.Equal("$.Children[0]", Assert.Single(changedReport.Failures).Path);
		Assert.Equal(typeof(GraphServiceChild), changedReport.Failures[0].ObjectType);

		root.MarkAsChanged();
		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => root.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("$.Children[0]", Assert.Single(exception.Failures).Path);
		Assert.Equal(0, root.UpdateCount);
	}

	[Fact]
	public async Task ValidateGraphAsync_ShouldSkipUnreadablePropertiesAndReferenceAggregates()
	{
		using var provider = CreateProvider();
		var unreadable = Attach(new UnreadableFamily(), provider);
		var hiddenList = new ObservableList<ReachableMember>();
		var hiddenInvalid = Attach(new ReachableMember(), provider);
		hiddenInvalid.Role = "bad";
		hiddenList.Add(hiddenInvalid);
		unreadable.Members = hiddenList;

		Assert.Empty(unreadable.GetGraphChildren());
		var unreadableReport = await unreadable.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.True(unreadableReport.IsValid);
		unreadable.MarkAsChanged();
		await unreadable.SaveAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal(1, unreadable.UpdateCount);

		var external = Attach(new ExternalAggregate(), provider);
		external.Name = "bad";
		external.MarkAsChanged();
		Assert.False(external.IsValid);
		Assert.True(external.HasChangedProperties);
		var referenceRoot = Attach(new ReferenceRoot(), provider);
		referenceRoot.External = external;
		Assert.Empty(referenceRoot.GetGraphChildren());
		var referenceReport = await referenceRoot.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.True(referenceReport.IsValid);
		referenceRoot.MarkAsChanged();
		await referenceRoot.SaveAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal(1, referenceRoot.UpdateCount);
		Assert.False(external.IsValid);
		Assert.True(external.HasChangedProperties);
		Assert.Equal(ObjectEditState.Changed, external.State);
		Assert.False(referenceRoot.HasChangedProperties);

		external.Name = "changed";
		Assert.False(referenceRoot.HasChangedProperties);

		var unwiredReferenceRoot = Attach(new ReferenceRoot(), provider);
		unwiredReferenceRoot.External = new ExternalAggregate();
		Assert.True((await unwiredReferenceRoot.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken)).IsValid);
	}

	[Fact]
	public async Task ValidateGraphAsync_ShouldOrderSameNodeFailuresDeterministically()
	{
		using var provider = CreateProvider();
		var member = Attach(new OrderMember(), provider);
		member.B = "bad";
		member.A = "bad";
		Assert.Equal(new[] { nameof(OrderMember.B), nameof(OrderMember.A) },
			member.GetBrokenRules().Select(rule => rule.Property).ToArray());

		var report = await member.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal(new[] { "$.A", "$.B" }, report.Failures.Select(failure => failure.Path).ToArray());

		var asyncMember = Attach(new AsyncOrderMember(), provider);
		asyncMember.Value = "bad";
		Assert.Equal(new[] { "Z 快", "A 慢" },
			asyncMember.GetBrokenRules().Select(rule => rule.Description).ToArray());
		var asyncReport = await asyncMember.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal(new[] { "A 慢", "Z 快" }, asyncReport.Failures.Select(failure => failure.Message).ToArray());
	}

	[Fact]
	public async Task ReachableGraph_Save_ShouldSurfaceDepthTruncationAsDedicatedException()
	{
		using var provider = CreateProvider();
		var root = Attach(new DeepNode(), provider);
		var current = root;
		for (var index = 0; index < 65; index++)
		{
			var next = Attach(new DeepNode(), provider);
			current.Next = next;
			current = next;
		}
		current.MarkAsChanged();
		root.MarkAsChanged();

		var exception = await Assert.ThrowsAsync<ObjectGraphDepthExceededException>(
			() => root.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal(ObjectGraphValidationOptions.DefaultMaxDepth, exception.MaxDepth);
		Assert.Single(exception.TruncatedPaths);
		Assert.EndsWith(".Next", exception.TruncatedPaths[0]);
		Assert.Equal(0, root.UpdateCount);
		Assert.True(root.HasChangedProperties);
	}

	[Fact]
	public async Task Actuator_GraphSave_ShouldApplyBypassRulesToDescendants()
	{
		try
		{
			using var scope = RuleTestHarness.CreateScope(out var provider);
			var actuator = provider.GetRequiredService<IActuator>();

			await Assert.ThrowsAsync<ObjectGraphValidationException>(async () =>
				await actuator.For<ActuatorGraphFamily>()
				             .Update("id")
				             .Handle(family => family.Note = "changed")
				             .ExecuteAsync(TestContext.Current.CancellationToken));

			var bypassedByType = await actuator.For<ActuatorGraphFamily>()
			                                   .Update("id")
			                                   .Handle(family => family.Note = "changed")
			                                   .BypassRule<ActuatorRejectRoleRule>()
			                                   .ExecuteAsync(TestContext.Current.CancellationToken);
			Assert.Equal(1, bypassedByType.UpdateCount);

			var roleRuleName = new ActuatorRejectRoleRule(ActuatorGraphMember.RoleProperty).Name;
			var bypassedByName = await actuator.For<ActuatorGraphFamily>()
			                                   .Update("id")
			                                   .Handle(family => family.Note = "changed-by-name")
			                                   .BypassRule(roleRuleName)
			                                   .ExecuteAsync(TestContext.Current.CancellationToken);
			Assert.Equal(1, bypassedByName.UpdateCount);

			var bypassedAll = await actuator.For<ActuatorGraphFamily>()
			                                .Update("id")
			                                .Handle(family => family.Note = "changed-again")
			                                .BypassRuleChecks()
				                                .ExecuteAsync(TestContext.Current.CancellationToken);
			Assert.Equal(1, bypassedAll.UpdateCount);

			var withRuleException = await Assert.ThrowsAsync<ObjectGraphValidationException>(async () =>
				await actuator.For<ActuatorGraphFamily>()
				             .Update("id")
				             .Handle(family => family.Note = "with-rule")
				             .BypassRule<ActuatorRejectRoleRule>()
				             .WithRule(new AlwaysFailObjectRule())
				             .ExecuteAsync(TestContext.Current.CancellationToken));
			Assert.Equal("$", Assert.Single(withRuleException.Failures).Path);
			Assert.Contains("对象级规则失败", withRuleException.Errors.Select(error => error.ErrorMessage));
		}
		finally
		{
			BusinessContextAccessor.Clear();
		}
	}

	[Fact]
	public async Task GraphValidation_ShouldRunSupplementalPropertyRuleOnce()
	{
		using var provider = CreateProvider();
		var family = Attach(new ReachableFamily(), provider);
		var member = Attach(new ReachableMember(), provider);
		member.Role = "ok";
		member.PublicRules.AddInstanceRule(new PropertyBoundFailRule(ReachableMember.RoleProperty));
		family.Members.Add(member);
		family.MarkAsChanged();

		var report = await family.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		var failure = Assert.Single(report.Failures);
		Assert.Equal("$.Members[0].Role", failure.Path);
		Assert.Equal("属性级规则失败", failure.Message);

		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => family.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Single(exception.Failures);
		Assert.Equal(0, family.UpdateCount);
	}

	[Fact]
	public async Task SelfOnlySave_ShouldPreserveRelatedPropertiesCascadeForEditableAndService()
	{
		using var provider = CreateProvider();
		var root = Attach(new LegacyRelatedRoot(), provider);
		root.LoadProperty(LegacyRelatedRoot.BProperty, "bad");
		root.MarkAsChanged();

		var editableException = await Assert.ThrowsAsync<ValidationException>(
			() => root.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal(0, root.UpdateCount);
		Assert.Equal("B", Assert.Single(editableException.Errors).PropertyName);

		var service = Attach(new LegacyRelatedService(), provider);
		service.LoadProperty(LegacyRelatedService.BProperty, "bad");
		var serviceException = await Assert.ThrowsAsync<ValidationException>(
			() => ObjectRuleGuard.EnsureRulesAsync(
				service,
				"Service related rule failed.",
				TestContext.Current.CancellationToken));
		Assert.Equal("B", Assert.Single(serviceException.Errors).PropertyName);
	}

	[Fact]
	public async Task GraphValidation_ShouldNotCascadeRelatedRulesAfterFullPropertyPass()
	{
		using var provider = CreateProvider();
		var root = Attach(new RelatedSpyRoot(), provider);
		root.B = "bad";
		_countingRejectRuleCalls = 0;

		var report = await root.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.Equal(1, _countingRejectRuleCalls);
		Assert.Equal("$.B", Assert.Single(report.Failures).Path);
	}

	[Fact]
	public async Task IntermediateNodeSuspension_ShouldNotSuppressDescendants()
	{
		using var provider = CreateProvider();
		var root = Attach(new NestedRoot(), provider);
		var branch = Attach(new NestedBranch(), provider);
		var leaf = Attach(new NestedLeaf(), provider);
		branch.Name = "ok";
		leaf.Code = "bad";
		branch.Leaves.Add(leaf);
		root.Branches.Add(branch);
		branch.SuspendRuleChecking();

		Assert.False(await leaf.ValidateAsync(cancellationToken: TestContext.Current.CancellationToken));

		var report = await root.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
		Assert.False(report.IsValid);
		Assert.Equal(new[] { "$.Branches[0]" }, report.InconclusivePaths);
		Assert.Equal("$.Branches[0].Leaves[0].Code", Assert.Single(report.Failures).Path);

		root.MarkAsChanged();
		var exception = await Assert.ThrowsAsync<ObjectGraphValidationException>(
			() => root.SaveAsync(cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal("$.Branches[0].Leaves[0].Code", Assert.Single(exception.Failures).Path);
		Assert.Equal(0, root.UpdateCount);
	}

	[Fact]
	public async Task GraphScopes_ShouldNotLeakToUnrelatedObjectsValidatedInsideRules()
	{
		using var provider = CreateProvider();
		var probe = Attach(new UnrelatedProbe(), provider);
		var root = Attach(new AmbientScopeRoot(), provider);
		var callback = new ProbeCallbackRule(probe);
		root.PublicRules.AddInstanceRule(callback);
		var scope = new RuleScope();
		scope.Exclude(typeof(ProbeFailRule));
		root.RuleSet.AttachOperationRules(scope);
		try
		{
			var report = await root.ValidateGraphAsync(cancellationToken: TestContext.Current.CancellationToken);
			Assert.True(report.IsValid);
			Assert.False(callback.ProbeIsValid);
			Assert.False(probe.IsValid);
		}
		finally
		{
			root.RuleSet.DetachOperationRules(scope);
		}
	}

	private static int _countingRejectRuleCalls;
	private static int _countingObjectRuleCalls;

	private sealed class RejectValueRule(IPropertyInfo property) : PropertyRuleBase(property)
	{
		public override Task ExecuteAsync(IRuleContext context, CancellationToken cancellationToken = default)
		{
			var value = context.Target is IOsbaObject target ? target.ReadProperty(Property)?.ToString() : null;
			if (string.Equals(value, "bad", StringComparison.Ordinal))
			{
				context.AddErrorResult($"{Property.FriendlyName} 的值无效。");
			}

			return Task.CompletedTask;
		}
	}

	private sealed class CountingRejectRule(IPropertyInfo property) : PropertyRuleBase(property)
	{
		public override Task ExecuteAsync(IRuleContext context, CancellationToken cancellationToken = default)
		{
			Interlocked.Increment(ref _countingRejectRuleCalls);
			var value = context.Target is IOsbaObject target ? target.ReadProperty(Property)?.ToString() : null;
			if (string.Equals(value, "bad", StringComparison.Ordinal))
			{
				context.AddErrorResult("共享节点的角色无效。");
			}

			return Task.CompletedTask;
		}
	}

	private sealed class CountingPassObjectRule : ObjectRuleBase
	{
		public override Task ExecuteAsync(IRuleContext context, CancellationToken cancellationToken = default)
		{
			Interlocked.Increment(ref _countingObjectRuleCalls);
			return Task.CompletedTask;
		}
	}

	private sealed class AlwaysFailGraphRule : ObjectRuleBase
	{
		public override Task ExecuteAsync(IRuleContext context, CancellationToken cancellationToken = default)
		{
			context.AddErrorResult("对象级规则失败。");
			return Task.CompletedTask;
		}
	}

	private sealed class WarningOnlyGraphRule : ObjectRuleBase
	{
		public override Task ExecuteAsync(IRuleContext context, CancellationToken cancellationToken = default)
		{
			context.AddWarningResult("对象级警告。");
			return Task.CompletedTask;
		}
	}

	private sealed class InformationOnlyGraphRule : ObjectRuleBase
	{
		public override Task ExecuteAsync(IRuleContext context, CancellationToken cancellationToken = default)
		{
			context.AddInformationResult("对象级信息。");
			return Task.CompletedTask;
		}
	}

	private sealed class BrokenGraphNode : IObjectGraphNode
	{
		public IReadOnlyList<ObjectGraphChild> GetGraphChildren()
		{
			return [new ObjectGraphChild(new object(), " ")];
		}
	}

	private sealed class BasicFamily : EditableObject<BasicFamily>
	{
		public static readonly PropertyInfo<ObservableList<BasicMember>> MembersProperty =
			RegisterProperty<ObservableList<BasicMember>>("Members", "成员", () => []);

		public ObservableList<BasicMember> Members
		{
			get => GetProperty(MembersProperty);
			set => SetProperty(MembersProperty, value);
		}

		public int UpdateCount { get; private set; }

		[FactoryUpdate]
		protected internal override Task UpdateAsync(CancellationToken cancellationToken = default)
		{
			UpdateCount++;
			return Task.CompletedTask;
		}
	}

	private sealed class BasicMember : EditableObject<BasicMember>
	{
		public static readonly PropertyInfo<string> RoleProperty = RegisterProperty<string>("Role", "角色");

		public string Role
		{
			get => GetProperty(RoleProperty);
			set => SetProperty(RoleProperty, value);
		}

		protected override void AddRules()
		{
			Rules.AddRule(new RejectValueRule(RoleProperty));
		}
	}

	private sealed class ReachableFamily : EditableObject<ReachableFamily>
	{
		public static readonly PropertyInfo<ObservableList<ReachableMember>> MembersProperty =
			RegisterProperty<ObservableList<ReachableMember>>("Members", "成员", () => []);

		public ObservableList<ReachableMember> Members
		{
			get => GetProperty(MembersProperty);
			set => SetProperty(MembersProperty, value);
		}

		public Nerosoft.Euonia.Osba.Rules PublicRules => Rules;

		public int UpdateCount { get; private set; }

		public int DeleteCount { get; private set; }

		protected internal override ObjectGraphValidationMode GraphValidationMode => ObjectGraphValidationMode.ReachableGraph;

		[FactoryUpdate]
		protected internal override Task UpdateAsync(CancellationToken cancellationToken = default)
		{
			UpdateCount++;
			return Task.CompletedTask;
		}

		[FactoryDelete]
		protected internal override Task DeleteAsync(CancellationToken cancellationToken = default)
		{
			DeleteCount++;
			return Task.CompletedTask;
		}
	}

	private sealed class ReachableMember : EditableObject<ReachableMember>
	{
		public static readonly PropertyInfo<string> RoleProperty = RegisterProperty<string>("Role", "角色");

		public string Role
		{
			get => GetProperty(RoleProperty);
			set => SetProperty(RoleProperty, value);
		}

		public Nerosoft.Euonia.Osba.Rules PublicRules => Rules;

		public IDisposable Bypass() => BypassRuleChecks;

		protected override void AddRules()
		{
			Rules.AddRule(new RejectValueRule(RoleProperty));
		}
	}

	private sealed class ChangedFamily : EditableObject<ChangedFamily>
	{
		public static readonly PropertyInfo<ObservableList<ChangedMember>> MembersProperty =
			RegisterProperty<ObservableList<ChangedMember>>("Members", "成员", () => []);

		public ObservableList<ChangedMember> Members
		{
			get => GetProperty(MembersProperty);
			set => SetProperty(MembersProperty, value);
		}

		public Nerosoft.Euonia.Osba.Rules PublicRules => Rules;

		public int UpdateCount { get; private set; }

		protected internal override ObjectGraphValidationMode GraphValidationMode => ObjectGraphValidationMode.ChangedGraph;

		[FactoryUpdate]
		protected internal override Task UpdateAsync(CancellationToken cancellationToken = default)
		{
			UpdateCount++;
			return Task.CompletedTask;
		}
	}

	private sealed class ChangedMember : EditableObject<ChangedMember>
	{
		public static readonly PropertyInfo<string> RoleProperty = RegisterProperty<string>("Role", "角色");
		public static readonly PropertyInfo<ObservableList<ChangedDetail>> DetailsProperty =
			RegisterProperty<ObservableList<ChangedDetail>>("Details", "明细", () => []);

		public string Role
		{
			get => GetProperty(RoleProperty);
			set => SetProperty(RoleProperty, value);
		}

		public ObservableList<ChangedDetail> Details
		{
			get => GetProperty(DetailsProperty);
			set => SetProperty(DetailsProperty, value);
		}

		protected override void AddRules()
		{
			Rules.AddRule(new RejectValueRule(RoleProperty));
		}
	}

	private sealed class ChangedDetail : EditableObject<ChangedDetail>
	{
		public static readonly PropertyInfo<string> CodeProperty = RegisterProperty<string>("Code", "编码");

		public string Code
		{
			get => GetProperty(CodeProperty);
			set => SetProperty(CodeProperty, value);
		}

		protected override void AddRules()
		{
			Rules.AddRule(new RejectValueRule(CodeProperty));
		}
	}

	private sealed class DeferredFamily : EditableObject<DeferredFamily>
	{
		public static readonly PropertyInfo<ObservableList<DeferredMember>> MembersProperty =
			RegisterProperty<ObservableList<DeferredMember>>("Members", "成员", () => []);

		public ObservableList<DeferredMember> Members
		{
			get => GetProperty(MembersProperty);
			set => SetProperty(MembersProperty, value);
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

	private sealed class DeferredMember : EditableObject<DeferredMember>
	{
		public static readonly PropertyInfo<string> RoleProperty = RegisterProperty<string>("Role", "角色");

		public string Role
		{
			get => GetProperty(RoleProperty);
			set => SetProperty(RoleProperty, value);
		}

		protected internal override bool CheckRuleOnPropertyChanged => false;

		protected override void AddRules()
		{
			Rules.AddRule(new RejectValueRule(RoleProperty));
		}
	}

	private sealed class DictFamily : EditableObject<DictFamily>
	{
		public static readonly PropertyInfo<ObservableDictionary<string, DictMember>> MembersProperty =
			RegisterProperty<ObservableDictionary<string, DictMember>>("Members", "成员", () => []);

		public ObservableDictionary<string, DictMember> Members
		{
			get => GetProperty(MembersProperty);
			set => SetProperty(MembersProperty, value);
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

	private sealed class DictMember : EditableObject<DictMember>
	{
		public static readonly PropertyInfo<string> RoleProperty = RegisterProperty<string>("Role", "角色");

		public string Role
		{
			get => GetProperty(RoleProperty);
			set => SetProperty(RoleProperty, value);
		}

		protected override void AddRules()
		{
			Rules.AddRule(new RejectValueRule(RoleProperty));
		}
	}

	private sealed class MixedListRoot : EditableObject<MixedListRoot>
	{
		public static readonly PropertyInfo<ObservableList<object>> ItemsProperty =
			RegisterProperty<ObservableList<object>>("Items", "项目", () => []);

		public ObservableList<object> Items
		{
			get => GetProperty(ItemsProperty);
			set => SetProperty(ItemsProperty, value);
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

	private sealed class NestedRoot : EditableObject<NestedRoot>
	{
		public static readonly PropertyInfo<ObservableList<NestedBranch>> BranchesProperty =
			RegisterProperty<ObservableList<NestedBranch>>("Branches", "分支", () => []);

		public ObservableList<NestedBranch> Branches
		{
			get => GetProperty(BranchesProperty);
			set => SetProperty(BranchesProperty, value);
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

	private sealed class NestedBranch : EditableObject<NestedBranch>
	{
		public static readonly PropertyInfo<string> NameProperty = RegisterProperty<string>("Name", "分支名");
		public static readonly PropertyInfo<ObservableList<NestedLeaf>> LeavesProperty =
			RegisterProperty<ObservableList<NestedLeaf>>("Leaves", "叶子", () => []);

		public string Name
		{
			get => GetProperty(NameProperty);
			set => SetProperty(NameProperty, value);
		}

		public ObservableList<NestedLeaf> Leaves
		{
			get => GetProperty(LeavesProperty);
			set => SetProperty(LeavesProperty, value);
		}

		protected override void AddRules()
		{
			Rules.AddRule(new RejectValueRule(NameProperty));
		}
	}

	private sealed class NestedLeaf : EditableObject<NestedLeaf>
	{
		public static readonly PropertyInfo<string> CodeProperty = RegisterProperty<string>("Code", "编码");

		public string Code
		{
			get => GetProperty(CodeProperty);
			set => SetProperty(CodeProperty, value);
		}

		protected override void AddRules()
		{
			Rules.AddRule(new RejectValueRule(CodeProperty));
		}
	}


	private sealed class SharedRoot : EditableObject<SharedRoot>
	{
		public static readonly PropertyInfo<SharedLeaf> LeftProperty = RegisterProperty<SharedLeaf>("Left", "左节点");
		public static readonly PropertyInfo<SharedLeaf> RightProperty = RegisterProperty<SharedLeaf>("Right", "右节点");

		public SharedLeaf Left
		{
			get => GetProperty(LeftProperty);
			set => SetProperty(LeftProperty, value);
		}

		public SharedLeaf Right
		{
			get => GetProperty(RightProperty);
			set => SetProperty(RightProperty, value);
		}
	}

	private sealed class SharedLeaf : EditableObject<SharedLeaf>
	{
		public static readonly PropertyInfo<string> RoleProperty = RegisterProperty<string>("Role", "角色");

		public string Role
		{
			get => GetProperty(RoleProperty);
			set => SetProperty(RoleProperty, value);
		}

		protected override void AddRules()
		{
			Rules.AddRule(new CountingRejectRule(RoleProperty));
			Rules.AddRule<CountingPassObjectRule>();
		}
	}

	private sealed class CycleRoot : EditableObject<CycleRoot>
	{
		public static readonly PropertyInfo<CycleChild> ChildProperty = RegisterProperty<CycleChild>("Child", "子节点");

		public CycleChild Child
		{
			get => GetProperty(ChildProperty);
			set => SetProperty(ChildProperty, value);
		}
	}

	private sealed class CycleChild : EditableObject<CycleChild>
	{
		public static readonly PropertyInfo<string> RoleProperty = RegisterProperty<string>("Role", "角色");
		public static readonly PropertyInfo<CycleRoot> ParentProperty = RegisterProperty<CycleRoot>("Parent", "父节点");

		public string Role
		{
			get => GetProperty(RoleProperty);
			set => SetProperty(RoleProperty, value);
		}

		public CycleRoot Parent
		{
			get => GetProperty(ParentProperty);
			set => SetProperty(ParentProperty, value);
		}

		protected override void AddRules()
		{
			Rules.AddRule(new RejectValueRule(RoleProperty));
		}
	}

	private sealed class RequiredFamily : EditableObject<RequiredFamily>
	{
		public static readonly PropertyInfo<ObservableList<RequiredMember>> MembersProperty =
			RegisterProperty<ObservableList<RequiredMember>>("Members", "成员", () => []);

		public ObservableList<RequiredMember> Members
		{
			get => GetProperty(MembersProperty);
			set => SetProperty(MembersProperty, value);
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

	private sealed class RequiredMember : EditableObject<RequiredMember>
	{
		public static readonly PropertyInfo<string> NameProperty = RegisterProperty<string>("Name", "名称");

		[System.ComponentModel.DataAnnotations.Required(ErrorMessage = "{0} 不能为空。")]
		public string Name
		{
			get => GetProperty(NameProperty);
			set => SetProperty(NameProperty, value);
		}
	}

	private sealed class ServiceGraphRoot : EditableObject<ServiceGraphRoot>
	{
		public static readonly PropertyInfo<ObservableList<GraphServiceChild>> ChildrenProperty =
			RegisterProperty<ObservableList<GraphServiceChild>>("Children", "子服务", () => []);

		public ObservableList<GraphServiceChild> Children
		{
			get => GetProperty(ChildrenProperty);
			set => SetProperty(ChildrenProperty, value);
		}

		public int UpdateCount { get; private set; }

		protected internal override ObjectGraphValidationMode GraphValidationMode => ObjectGraphValidationMode.ChangedGraph;

		[FactoryUpdate]
		protected internal override Task UpdateAsync(CancellationToken cancellationToken = default)
		{
			UpdateCount++;
			return Task.CompletedTask;
		}
	}

	private sealed class GraphServiceChild : ServiceObject<GraphServiceChild>
	{
		protected override void AddRules()
		{
			Rules.AddRule<AlwaysFailGraphRule>();
		}
	}

	private sealed class UnreadableFamily : EditableObject<UnreadableFamily>
	{
		public static readonly PropertyInfo<ObservableList<ReachableMember>> MembersProperty =
			RegisterProperty<ObservableList<ReachableMember>>("Members", "成员", () => []);

		public ObservableList<ReachableMember> Members
		{
			get => GetProperty(MembersProperty);
			set => SetProperty(MembersProperty, value);
		}

		public int UpdateCount { get; private set; }

		public override bool CanReadProperty(IPropertyInfo property)
		{
			return !ReferenceEquals(property, MembersProperty);
		}

		protected internal override ObjectGraphValidationMode GraphValidationMode => ObjectGraphValidationMode.ReachableGraph;

		[FactoryUpdate]
		protected internal override Task UpdateAsync(CancellationToken cancellationToken = default)
		{
			UpdateCount++;
			return Task.CompletedTask;
		}
	}

	private sealed class ExternalAggregate : EditableObject<ExternalAggregate>
	{
		public static readonly PropertyInfo<string> NameProperty = RegisterProperty<string>("Name", "名称");

		public string Name
		{
			get => GetProperty(NameProperty);
			set => SetProperty(NameProperty, value);
		}

		public Nerosoft.Euonia.Osba.Rules PublicRules => Rules;

		protected override void AddRules()
		{
			Rules.AddRule(new RejectValueRule(NameProperty));
		}
	}

	private sealed class ReferenceRoot : EditableObject<ReferenceRoot>
	{
		public static readonly PropertyInfo<ExternalAggregate> ExternalProperty =
			RegisterProperty<ExternalAggregate>(p => p.External);

		[ObjectGraphReference]
		public ExternalAggregate External
		{
			get => GetProperty(ExternalProperty);
			set => SetProperty(ExternalProperty, value);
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

	private sealed class OrderMember : EditableObject<OrderMember>
	{
		public static readonly PropertyInfo<string> AProperty = RegisterProperty<string>("A", "A");
		public static readonly PropertyInfo<string> BProperty = RegisterProperty<string>("B", "B");

		public string A
		{
			get => GetProperty(AProperty);
			set => SetProperty(AProperty, value);
		}

		public string B
		{
			get => GetProperty(BProperty);
			set => SetProperty(BProperty, value);
		}

		protected override void AddRules()
		{
			Rules.AddRule(new RejectValueRule(AProperty));
			Rules.AddRule(new RejectValueRule(BProperty));
		}
	}

	private sealed class AsyncOrderMember : EditableObject<AsyncOrderMember>
	{
		public static readonly PropertyInfo<string> ValueProperty = RegisterProperty<string>("Value", "值");

		public string Value
		{
			get => GetProperty(ValueProperty);
			set => SetProperty(ValueProperty, value);
		}

		protected override void AddRules()
		{
			Rules.AddRule(new AsyncDelayedFailRule(ValueProperty, 60, "A 慢"));
			Rules.AddRule(new AsyncDelayedFailRule(ValueProperty, 1, "Z 快"));
		}
	}

	private sealed class AsyncDelayedFailRule(IPropertyInfo property, int delayMilliseconds, string message)
		: PropertyRuleBase(property)
	{
		public override async Task ExecuteAsync(IRuleContext context, CancellationToken cancellationToken = default)
		{
			await Task.Delay(delayMilliseconds, cancellationToken).ConfigureAwait(false);
			context.AddErrorResult(message);
		}
	}

	private sealed class RelatedPassRule : ObjectRuleBase
	{
		public RelatedPassRule(IPropertyInfo relatedProperty)
		{
			RelatedProperties.Add(relatedProperty);
		}

		public override Task ExecuteAsync(IRuleContext context, CancellationToken cancellationToken = default)
		{
			return Task.CompletedTask;
		}
	}

	private sealed class LegacyRelatedRoot : EditableObject<LegacyRelatedRoot>
	{
		public static readonly PropertyInfo<string> BProperty = RegisterProperty<string>("B", "B");

		public string B
		{
			get => GetProperty(BProperty);
			set => SetProperty(BProperty, value);
		}

		public int UpdateCount { get; private set; }

		protected override void AddRules()
		{
			Rules.AddRule(new RejectValueRule(BProperty));
			Rules.AddRule(new RelatedPassRule(BProperty));
		}

		[FactoryUpdate]
		protected internal override Task UpdateAsync(CancellationToken cancellationToken = default)
		{
			UpdateCount++;
			return Task.CompletedTask;
		}
	}

	private sealed class LegacyRelatedService : ServiceObject<LegacyRelatedService>
	{
		public static readonly PropertyInfo<string> BProperty = RegisterProperty<string>("B", "B");

		protected override void AddRules()
		{
			Rules.AddRule(new RejectValueRule(BProperty));
			Rules.AddRule(new RelatedPassRule(BProperty));
		}
	}

	private sealed class RelatedSpyRoot : EditableObject<RelatedSpyRoot>
	{
		public static readonly PropertyInfo<string> BProperty = RegisterProperty<string>("B", "B");

		public string B
		{
			get => GetProperty(BProperty);
			set => SetProperty(BProperty, value);
		}

		protected override void AddRules()
		{
			Rules.AddRule(new CountingRejectRule(BProperty));
			Rules.AddRule(new RelatedPassRule(BProperty));
		}
	}

	private sealed class ProbeFailRule : ObjectRuleBase
	{
		public override Task ExecuteAsync(IRuleContext context, CancellationToken cancellationToken = default)
		{
			context.AddErrorResult("Unrelated probe failed.");
			return Task.CompletedTask;
		}
	}

	private sealed class UnrelatedProbe : EditableObject<UnrelatedProbe>
	{
		protected override void AddRules()
		{
			Rules.AddRule<ProbeFailRule>();
		}
	}

	private sealed class ProbeCallbackRule(UnrelatedProbe probe) : ObjectRuleBase
	{
		public bool ProbeIsValid { get; private set; } = true;

		public override async Task ExecuteAsync(IRuleContext context, CancellationToken cancellationToken = default)
		{
			await probe.ValidateAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
			ProbeIsValid = probe.IsValid;
		}
	}

	private sealed class AmbientScopeRoot : EditableObject<AmbientScopeRoot>
	{
		public Nerosoft.Euonia.Osba.Rules PublicRules => Rules;
	}

	private sealed class DeepNode : EditableObject<DeepNode>
	{
		public static readonly PropertyInfo<DeepNode> NextProperty = RegisterProperty<DeepNode>("Next", "下一个节点");

		public DeepNode Next
		{
			get => GetProperty(NextProperty);
			set => SetProperty(NextProperty, value);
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
}

/// <summary>供执行器集成测试使用的图聚合根。</summary>
internal sealed class ActuatorGraphFamily : EditableObject<ActuatorGraphFamily>
{
	public static readonly PropertyInfo<ObservableList<ActuatorGraphMember>> MembersProperty =
		RegisterProperty<ObservableList<ActuatorGraphMember>>("Members", "成员", () => []);

	public static readonly PropertyInfo<string> NoteProperty = RegisterProperty<string>("Note", "备注");

	public ObservableList<ActuatorGraphMember> Members
	{
		get => GetProperty(MembersProperty);
		set => SetProperty(MembersProperty, value);
	}

	public string Note
	{
		get => GetProperty(NoteProperty);
		set => SetProperty(NoteProperty, value);
	}

	public int UpdateCount { get; private set; }

	protected internal override ObjectGraphValidationMode GraphValidationMode => ObjectGraphValidationMode.ReachableGraph;

	[FactoryFetch]
	private void Fetch(string id)
	{
		var member = new ActuatorGraphMember { BusinessContext = BusinessContext };
		member.Role = "bad";
		Members.Add(member);
		AcceptChanges();
	}

	[FactoryUpdate]
	protected internal override Task UpdateAsync(CancellationToken cancellationToken = default)
	{
		UpdateCount++;
		return Task.CompletedTask;
	}
}

/// <summary>供执行器集成测试使用的图子对象。</summary>
internal sealed class ActuatorGraphMember : EditableObject<ActuatorGraphMember>
{
	public static readonly PropertyInfo<string> RoleProperty = RegisterProperty<string>("Role", "角色");

	public string Role
	{
		get => GetProperty(RoleProperty);
		set => SetProperty(RoleProperty, value);
	}

	protected override void AddRules()
	{
		Rules.AddRule(new ActuatorRejectRoleRule(RoleProperty));
	}
}

/// <summary>供执行器 BypassRule 精确类型匹配使用的属性级规则。</summary>
internal sealed class ActuatorRejectRoleRule(IPropertyInfo property) : PropertyRuleBase(property)
{
	public override Task ExecuteAsync(IRuleContext context, CancellationToken cancellationToken = default)
	{
		var value = context.Target is IOsbaObject target ? target.ReadProperty(Property)?.ToString() : null;
		if (string.Equals(value, "bad", StringComparison.Ordinal))
		{
			context.AddErrorResult("执行器图子对象角色无效。");
		}

		return Task.CompletedTask;
	}
}
