namespace Nerosoft.Euonia.Bus;

/// <summary>
/// 标记收件箱存储已原子地实现了租约认领、回收、带代数写入、条件死信转换与可恢复的死信交接。
/// </summary>
/// <remarks>
/// 只有实现本接口的存储才会参与重试、回收与死信转换；其余存储由调度器 fail closed：
/// 记录会保持原状态并输出警告，而不会在缺少互斥的情况下执行处理程序。
/// 实现者必须覆写 <see cref="IInboxStore.TryAcquireLease(string, string, DateTime, DateTime, int, out long)"/>、
/// <see cref="IInboxStore.TryReclaim(string, string, DateTime, string)"/>、
/// <see cref="IInboxStore.TryMarkAsDeadLettered(string, string, string)"/> 以及带代数的续租与写入方法，并保证它们的检查与状态转换原子完成。
/// 所有实现还必须原子实现 <see cref="IInboxStore.TryBeginDeadLetterHandoff(string, string, string)"/>、
/// <see cref="IInboxStore.GetDeadLetterHandoffMessages"/> 和 <see cref="IInboxStore.TryCompleteDeadLetterHandoff(string, string)"/>。
/// </remarks>
public interface IAtomicInboxStore : IInboxStore
{
}
