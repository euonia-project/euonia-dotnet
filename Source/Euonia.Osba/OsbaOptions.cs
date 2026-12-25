namespace Nerosoft.Euonia.Osba;

/// <summary>
/// Osba 的装配选项。
/// </summary>
/// <remarks>
/// 选项影响装配、诊断与全局默认校验时机；单个业务对象仍可通过覆写
/// <see cref="ObjectBase.CheckRuleOnPropertyChanged"/> 覆盖全局设置。
/// 默认值偏向安全与显式：启动期校验默认关闭，属性变更即检查也默认关闭。
/// </remarks>
public sealed class OsbaOptions
{
	/// <summary>
	/// 默认选项。
	/// </summary>
	public static OsbaOptions Default { get; } = new();

	/// <summary>
	/// 获取或设置是否在 <c>AddBusinessObject</c> 时执行启动期校验。
	/// </summary>
	/// <remarks>
	/// 默认关闭：测试程序集里常有意为之的“半成品”业务对象，自动校验会让
	/// <c>AddBusinessObject(typeof(Startup).Assembly)</c> 直接失败。生产宿主应显式开启。
	/// </remarks>
	public bool ValidateOnStartup { get; set; }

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
	public bool CheckRuleOnPropertyChanged { get; set; }

	/// <summary>
	/// 获取或设置是否对缺少持久化工厂方法（Insert/Update/Delete）的对象抛错。
	/// </summary>
	/// <remarks>
	/// 默认开启。关闭后允许缺少持久化方法时调用基类空实现，只应在确有需要时临时使用。
	/// </remarks>
	public bool StrictFactoryMethods { get; set; } = true;

	/// <summary>
	/// 获取或设置是否启用 <see cref="System.Diagnostics.ActivitySource"/> 与
	/// <see cref="System.Diagnostics.Metrics.Meter"/> 指标。
	/// </summary>
	public bool EnableDiagnostics { get; set; } = true;

	/// <summary>
	/// 获取或设置诊断日志的最低级别。
	/// </summary>
	public OsbaDiagnosticLevel DiagnosticLevel { get; set; } = OsbaDiagnosticLevel.Warning;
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
