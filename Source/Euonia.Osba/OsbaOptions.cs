namespace Nerosoft.Euonia.Osba;

/// <summary>
/// Osba 的装配选项。
/// </summary>
/// <remarks>
/// 选项影响装配、诊断与全局默认校验策略；单个业务类型仍可覆写
/// <see cref="ObjectBase.CheckRuleOnPropertyChanged"/> 或 <see cref="EditableObject{T}.GraphValidationMode"/> 覆盖全局设置。
/// 默认值偏向安全与显式：启动期校验、属性变更即检查与保存期图校验默认关闭/仅自身。
/// </remarks>
public sealed class OsbaOptions
{
	private ObjectGraphValidationMode _graphValidationMode = ObjectGraphValidationMode.SelfOnly;
	private int _objectGraphMaxDepth = ObjectGraphValidationOptions.DefaultMaxDepth;
	private int _mutationMask;

	/// <summary>
	/// 默认选项。
	/// </summary>
	public static OsbaOptions Default { get; } = new();

	/// <summary>
	/// 记录本次 configure 回调实际赋值过的属性位掩码；供 <c>AddBusinessObject</c> 证明
	/// “显式写回默认值”也是一次有效赋值，而不是相对前值没有变化。
	/// </summary>
	internal int MutationMask => _mutationMask;

	/// <summary>
	/// 清除属性赋值追踪标记。
	/// </summary>
	internal void ResetMutationTracking() => _mutationMask = 0;

	/// <summary>
	/// 标记指定属性被 setter 赋值。
	/// </summary>
	private void MarkMutation(int bit) => _mutationMask |= bit;

	/// <summary>
	/// 获取或设置是否在 <c>AddBusinessObject</c> 时执行启动期校验。
	/// </summary>
	/// <remarks>
	/// 默认关闭：测试程序集里常有意为之的“半成品”业务对象，自动校验会让
	/// <c>AddBusinessObject(typeof(Startup).Assembly)</c> 直接失败。生产宿主应显式开启。
	/// 该选项在 <c>AddBusinessObject</c> 注册时读取并执行一次校验；相同程序集后续重复注册不会重复校验。
	/// </remarks>
	public bool ValidateOnStartup
	{
		get;
		set
		{
			field = value;
			MarkMutation(1 << 0);
		}
	}

	/// <summary>
	/// 获取或设置属性变更时是否立即执行该属性的属性级规则。
	/// </summary>
	/// <remarks>
	/// <para>
	/// 默认 <see langword="false"/>：属性赋值只负责变更追踪与通知，属性级规则推迟到保存、命令执行、
	/// 显式校验或完整图校验时执行。这避免中间编辑状态误报、setter 中产生 I/O 副作用以及阻塞调用线程。
	/// </para>
	/// <para>
	/// 业务类型可覆写 <see cref="ObjectBase.CheckRuleOnPropertyChanged"/> 以显式开启或关闭即时检查；
	/// 类型覆写优先于本全局设置。对象图校验不受该开关影响，始终完整检查可读且存在规则的属性。
	/// </para>
	/// </remarks>
	public bool CheckRuleOnPropertyChanged
	{
		get;
		set
		{
			field = value;
			MarkMutation(1 << 1);
		}
	}

	/// <summary>
	/// 获取或设置保存可编辑对象时的默认对象图校验策略。
	/// </summary>
	/// <remarks>
	/// 默认 <see cref="ObjectGraphValidationMode.SelfOnly"/>，只校验当前对象自身；需要聚合根保存前校验子图时
	/// 可设为 <see cref="ObjectGraphValidationMode.ChangedGraph"/> 或 <see cref="ObjectGraphValidationMode.ReachableGraph"/>。
	/// 业务类型可覆写 <see cref="EditableObject{T}.GraphValidationMode"/> 覆盖该全局设置。
	/// </remarks>
	public ObjectGraphValidationMode GraphValidationMode
	{
		get => _graphValidationMode;
		set
		{
			if (!Enum.IsDefined(typeof(ObjectGraphValidationMode), value))
			{
				throw new ArgumentOutOfRangeException(nameof(value), value, Resources.IDS_UNKNOWN_GRAPH_VALIDATION_MODE);
			}

			_graphValidationMode = value;
			MarkMutation(1 << 2);
		}
	}

	/// <summary>
	/// 获取或设置对象图校验允许的最大业务对象层级深度（根业务对象为 0；集合/字典容器不增加深度）。
	/// </summary>
	/// <remarks>
	/// 默认 <see cref="ObjectGraphValidationOptions.DefaultMaxDepth"/>（64）。该值用于保存期图校验及未显式传入
	/// <see cref="ObjectGraphValidationOptions"/> 的 <c>ValidateGraphAsync</c> / <c>EnsureGraphValidAsync</c>；
	/// 显式传入的 <see cref="ObjectGraphValidationOptions.MaxDepth"/> 优先于本设置。不能为负数。
	/// </remarks>
	public int ObjectGraphMaxDepth
	{
		get => _objectGraphMaxDepth;
		set
		{
			if (value < 0)
			{
				throw new ArgumentOutOfRangeException(nameof(value), value, Resources.IDS_OBJECT_GRAPH_MAX_DEPTH_NEGATIVE);
			}

			_objectGraphMaxDepth = value;
			MarkMutation(1 << 3);
		}
	}

	/// <summary>
	/// 获取或设置是否对缺少持久化工厂方法（Insert/Update/Delete）的对象抛错。
	/// </summary>
	/// <remarks>
	/// 默认开启。关闭后允许缺少持久化方法时调用基类空实现，只应在确有需要时临时使用。
	/// </remarks>
	public bool StrictFactoryMethods
	{
		get;
		set
		{
			field = value;
			MarkMutation(1 << 4);
		}
	} = true;

	/// <summary>
	/// 获取或设置是否启用 <see cref="System.Diagnostics.ActivitySource"/> 与
	/// <see cref="System.Diagnostics.Metrics.Meter"/> 指标。
	/// </summary>
	/// <remarks>
	/// 诊断开关是进程级静态状态；本配置项不会在解析选项时改写该全局开关，
	/// 以免同一进程内多个容器互相影响。
	/// </remarks>
	public bool EnableDiagnostics
	{
		get;
		set
		{
			field = value;
			MarkMutation(1 << 5);
		}
	} = true;

	/// <summary>
	/// 获取或设置诊断日志的最低级别。
	/// </summary>
	public OsbaDiagnosticLevel DiagnosticLevel
	{
		get;
		set
		{
			field = value;
			MarkMutation(1 << 6);
		}
	} = OsbaDiagnosticLevel.Warning;
}

/// <summary>
/// Osba 诊断级别；与 <c>Microsoft.Extensions.Logging.LogLevel</c> 对齐但避免把日志包变成硬依赖。
/// </summary>
public enum OsbaDiagnosticLevel
{
	/// <summary>
	/// 详细跟踪。
	/// </summary>
	Trace,

	/// <summary>
	/// 调试信息。
	/// </summary>
	Debug,

	/// <summary>
	/// 一般信息。
	/// </summary>
	Information,

	/// <summary>
	/// 警告级别。
	/// </summary>
	Warning,

	/// <summary>
	/// 错误级别。
	/// </summary>
	Error,

	/// <summary>
	/// 关闭诊断日志。
	/// </summary>
	None
}
