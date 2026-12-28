using ValidationException = Nerosoft.Euonia.Validation.ValidationException;

namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 按确定的向下遍历顺序校验整个对象图。
/// </summary>
/// <remarks>
/// <para>
/// 遍历只跟随 <see cref="IObjectGraphNode.GetGraphChildren"/> 暴露的子节点，不按任意反射字段猜测对象关系。
/// 每个节点按引用去重（共享子对象只校验一次），因此可以安全处理共享引用与环形引用。
/// </para>
/// <para>
/// 每个业务节点执行<b>完整</b>节点校验：检查所有可读且存在规则的属性（不因属性未修改或经
/// <c>LoadProperty</c> 装载而跳过），再检查对象级规则。根对象上的操作级规则范围会向下传播其
/// 排除项与跳过检查语义；附加规则仍只作用于挂载它的根目标。
/// </para>
/// <para>
/// 规则检查被挂起（含根节点挂起或其子树继承的挂起）的节点不产生结论，其路径记入
/// <see cref="ObjectGraphValidationReport.InconclusivePaths"/>。超过 <c>MaxDepth</c> 时节点路径进入
/// <see cref="ObjectGraphValidationReport.TruncatedPaths"/>，不会伪造业务违规。
/// </para>
/// </remarks>
public static class ObjectGraphValidator
{
	/// <summary>
	/// 校验对象图并返回完整报告；有 Error 也不抛异常。
	/// </summary>
	/// <param name="root">图的根节点，必须是 <see cref="ObjectBase"/> 或实现了 <see cref="IObjectGraphNode"/> 的容器。</param>
	/// <param name="options">遍历范围与边界；为 <see langword="null"/> 时使用根对象解析的 <see cref="OsbaOptions.ObjectGraphMaxDepth"/>。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>对象图校验报告。</returns>
	/// <exception cref="ArgumentNullException"><paramref name="root"/> 为 <see langword="null"/>。</exception>
	/// <exception cref="ArgumentException"><paramref name="root"/> 既不是 <see cref="ObjectBase"/> 也不是 <see cref="IObjectGraphNode"/>。</exception>
	/// <exception cref="ArgumentOutOfRangeException"><c>MaxDepth</c> 小于 0。</exception>
	/// <exception cref="InvalidOperationException">
	/// 待校验节点未接入 <see cref="BusinessContext"/>，或图节点返回了无路径段的子节点。
	/// </exception>
	public static Task<ObjectGraphValidationReport> ValidateAsync(
		object root,
		ObjectGraphValidationOptions? options = null,
		CancellationToken cancellationToken = default)
	{
		return ValidateCoreAsync(root, options ?? ResolveDefaultOptions(root), cancellationToken);
	}

	/// <summary>
	/// 校验对象图，存在 Error 级业务违规时抛出 <see cref="ObjectGraphValidationException"/>；
	/// 没有业务违规但遍历因深度上限被截断时抛出 <see cref="ObjectGraphDepthExceededException"/>。
	/// </summary>
	/// <param name="root">图的根节点。</param>
	/// <param name="options">遍历范围与边界；为 <see langword="null"/> 时使用根对象解析的 <see cref="OsbaOptions.ObjectGraphMaxDepth"/>。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步校验操作的任务。</returns>
	/// <exception cref="ObjectGraphValidationException">对象图中存在 Error 级违规。</exception>
	/// <exception cref="ObjectGraphDepthExceededException">遍历因深度上限未能完整完成。</exception>
	public static async Task EnsureValidAsync(
		object root,
		ObjectGraphValidationOptions? options = null,
		CancellationToken cancellationToken = default)
	{
		var effectiveOptions = options ?? ResolveDefaultOptions(root);
		var report = await ValidateCoreAsync(root, effectiveOptions, cancellationToken).ConfigureAwait(false);
		ThrowIfInvalidOrIncomplete(report, "Object graph is not valid.", effectiveOptions.MaxDepth);
	}

	/// <summary>
	/// 保存路径使用：按保存期策略完整校验根对象及后代，聚合全部业务错误后再抛出。
	/// </summary>
	/// <param name="root">本次要保存的根对象。</param>
	/// <param name="mode">保存期图校验模式，不能为 <see cref="ObjectGraphValidationMode.SelfOnly"/>。</param>
	/// <param name="message">存在业务违规时的异常说明。</param>
	/// <param name="cancellationToken">取消令牌。</param>
	/// <returns>表示异步校验操作的任务。</returns>
	internal static async Task EnsureSaveGraphValidAsync(
		ObjectBase root,
		ObjectGraphValidationMode mode,
		string message,
		CancellationToken cancellationToken = default)
	{
		var scope = mode switch
		{
			ObjectGraphValidationMode.ChangedGraph => ObjectGraphValidationScope.ChangedOnly,
			ObjectGraphValidationMode.ReachableGraph => ObjectGraphValidationScope.Reachable,
			_ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Only graph validation modes are accepted.")
		};

		var options = new ObjectGraphValidationOptions
		{
			Scope = scope,
			IncludeRoot = true,
			MaxDepth = root.GetOsbaOptions().ObjectGraphMaxDepth,
			SkipDeletedNodesWithoutRules = true,
		};

		var report = await ValidateCoreAsync(root, options, cancellationToken).ConfigureAwait(false);
		ThrowIfInvalidOrIncomplete(report, message, options.MaxDepth);
	}

	private static ObjectGraphValidationOptions ResolveDefaultOptions(object? root)
	{
		var maxDepth = root is ObjectBase node
			? node.GetOsbaOptions().ObjectGraphMaxDepth
			: OsbaOptions.Default.ObjectGraphMaxDepth;

		return new ObjectGraphValidationOptions { MaxDepth = maxDepth };
	}

	private static async Task<ObjectGraphValidationReport> ValidateCoreAsync(
		object root,
		ObjectGraphValidationOptions options,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(root);
		ArgumentNullException.ThrowIfNull(options);

		if (root is not ObjectBase && root is not IObjectGraphNode)
		{
			throw new ArgumentException(
				"Graph root must be an ObjectBase or implement IObjectGraphNode.",
				nameof(root));
		}

		if (options.MaxDepth < 0)
		{
			throw new ArgumentOutOfRangeException(nameof(options), options.MaxDepth, "MaxDepth cannot be negative.");
		}

		var failures = new List<ObjectGraphValidationFailure>();
		var inconclusivePaths = new List<string>();
		var truncatedPaths = new List<string>();
		var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
		var rootScopes = root is ObjectBase rootNode
			? rootNode.RuleSet.GetOperationScopesSnapshot()
			: Array.Empty<RuleScope>();
		var rootSuspended = root is ObjectBase rootObject && rootObject.RuleSet.IsRuleCheckingSuspendedFor(rootScopes);

		var stack = new Stack<PendingNode>();
		stack.Push(new PendingNode(root, ROOT_PATH, 0, IsRoot: true));

		while (stack.Count > 0)
		{
			cancellationToken.ThrowIfCancellationRequested();

			var pending = stack.Pop();
			if (!visited.Add(pending.Value))
			{
				continue;
			}

			if (pending.Value is ObjectBase && pending.Depth > options.MaxDepth)
			{
				// 深度上限是遍历边界，不是业务规则违规：截断并记录路径，由 Ensure 抛专用异常。
				truncatedPaths.Add(pending.Path);
				continue;
			}

			// 保存期节点默认不校验已标记删除的对象（与 EditableObject.SaveAsync 的默认删除语义一致），
			// 并连同其子树一起跳过：被删除的子图不再属于本次要落库的有效数据。
			if (options.SkipDeletedNodesWithoutRules &&
			    !pending.IsRoot &&
			    pending.Value is IEditableObject { IsDeleted: true, CheckObjectRulesOnDelete: false })
			{
				continue;
			}

			// 先拍下子节点快照再 await 规则：规则内部即使修改集合，也不会让本轮遍历漏项或重项。
			IReadOnlyList<ObjectGraphChild>? children = null;
			if (pending.Value is IObjectGraphNode graphNode)
			{
				// 自定义节点契约声明非空，但历史实现可能返回 null；按叶子节点处理而不是抛出 NRE。
				children = graphNode.GetGraphChildren() ?? Array.Empty<ObjectGraphChild>();
			}

			if (pending.Value is ObjectBase node)
			{
				var shouldValidate = ShouldValidate(node, pending.IsRoot, options);
				if (shouldValidate)
				{
					// 根级挂起（显式 SuspendRuleChecking 或根操作范围 SkipChecks）会覆盖整张图；
					// 非根节点自身挂起只影响该节点自身，不传染后代。
					var suspended = rootSuspended || node.RuleSet.IsRuleCheckingSuspendedFor(rootScopes);
					if (suspended)
					{
						inconclusivePaths.Add(pending.Path);
					}
					else
					{
						await ValidateNodeAsync(node, pending.Path, failures, rootScopes, cancellationToken)
							.ConfigureAwait(false);
					}
				}
			}

			if (children is not { Count: > 0 })
			{
				continue;
			}

			// 倒序压栈，使第一个子节点先被弹出，保证深度优先的前序顺序。
			for (var index = children.Count - 1; index >= 0; index--)
			{
				var child = children[index];
				if (child.Value == null)
				{
					continue;
				}

				if (string.IsNullOrWhiteSpace(child.PathSegment))
				{
					throw new InvalidOperationException(
						$"Object graph node '{pending.Value.GetType().FullName}' returned a child without a path segment.");
				}

				if (child.Property != null &&
				    pending.Value is ObjectBase parentNode &&
				    (!parentNode.CanReadProperty(child.Property) ||
				     ObjectGraphPropertyFilter.IsReference(child.Property)))
				{
					continue;
				}

				// 深度只统计业务对象层级：集合/字典等容器不增加业务深度；
				// 业务对象到任意直接子边增加 1，其容器再把同一深度传给内部业务对象。
				var childDepth = pending.Value is ObjectBase ? pending.Depth + 1 : pending.Depth;

				stack.Push(new PendingNode(
					child.Value,
					CombinePath(pending.Path, child.PathSegment),
					childDepth,
					IsRoot: false));
			}
		}

		return new ObjectGraphValidationReport(failures, inconclusivePaths, truncatedPaths);
	}

	private static async Task ValidateNodeAsync(
		ObjectBase node,
		string objectPath,
		List<ObjectGraphValidationFailure> failures,
		RuleScope[] rootScopes,
		CancellationToken cancellationToken)
	{
		if (node.BusinessContext == null)
		{
			throw new InvalidOperationException(
				$"Object '{objectPath}' ({node.GetType().FullName}) is not attached to a BusinessContext, so its rules cannot be validated.");
		}

		try
		{
			await node.EnsureGraphNodeRulesAsync("Object graph contains invalid objects.", rootScopes, cancellationToken)
			          .ConfigureAwait(false);
		}
		catch (ValidationException)
		{
			// 违规内容统一从 BrokenRules 读取：EnsureGraphNodeRulesAsync 抛出的 Errors 与其同源，
			// 这里不把异常文本当作数据源，避免丢失严重级别与属性归因。
		}

		foreach (var brokenRule in OrderBrokenRules(node))
		{
			failures.Add(new ObjectGraphValidationFailure(
				objectPath,
				brokenRule.Property,
				node.GetType(),
				brokenRule.Description,
				brokenRule.Severity));
		}
	}

	private static IReadOnlyList<BrokenRule> OrderBrokenRules(ObjectBase node)
	{
		var brokenRules = node.GetBrokenRules();
		if (brokenRules.Count == 0)
		{
			return Array.Empty<BrokenRule>();
		}

		var propertyOrder = new Dictionary<string, int>(StringComparer.Ordinal);
		var registered = node.FieldManager.RegisteredProperties;
		for (var index = 0; index < registered.Count; index++)
		{
			propertyOrder[registered[index].Name] = index;
		}

		return brokenRules.Where(rule => rule.Severity != RuleSeverity.Success)
		                  .OrderBy(rule => GetRuleOrder(rule.Property, propertyOrder))
		                  .ThenBy(rule => rule.Severity)
		                  .ThenBy(rule => rule.Description, StringComparer.Ordinal)
		                  .ToArray();

		static int GetRuleOrder(string? propertyName, Dictionary<string, int> order)
		{
			if (propertyName == null)
			{
				return int.MaxValue;
			}

			return order.TryGetValue(propertyName, out var index) ? index : int.MaxValue - 1;
		}
	}

	private static bool ShouldValidate(ObjectBase node, bool isRoot, ObjectGraphValidationOptions options)
	{
		if (isRoot)
		{
			return options.IncludeRoot;
		}

		if (options.Scope == ObjectGraphValidationScope.Reachable)
		{
			return true;
		}

		if (node is IEditableObject editable && editable.State != ObjectEditState.None)
		{
			return true;
		}

		// BusinessObject<T> 提供未提交字段标记；ServiceObject 等没有变更追踪的节点无法判定“干净”，
		// 因此 ChangedOnly 下必须校验它们，而不是把它们永久视为干净。
		return node is not IObjectGraphChangeSource changeSource || changeSource.HasPendingGraphChanges;
	}

	private static string CombinePath(string parentPath, string segment)
	{
		// 集合索引/键段以 '[' 开头，直接贴在父路径后（$.Members + [0]）；
		// 普通属性段与父路径之间用 '.' 分隔（$.Members[0] + Role）。
		return segment.StartsWith('[') ? parentPath + segment : parentPath + "." + segment;
	}

	private static void ThrowIfInvalidOrIncomplete(ObjectGraphValidationReport report, string message, int maxDepth)
	{
		if (report.ErrorCount > 0)
		{
			var errors = report.Failures
				.Where(failure => failure.Severity == RuleSeverity.Error)
				.ToArray();

			throw new ObjectGraphValidationException(message, errors);
		}

		if (!report.IsComplete)
		{
			throw new ObjectGraphDepthExceededException(maxDepth, report.TruncatedPaths);
		}
	}

	private const string ROOT_PATH = "$";

	private readonly record struct PendingNode(
		object Value,
		string Path,
		int Depth,
		bool IsRoot);
}
