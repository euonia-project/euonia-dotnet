namespace Nerosoft.Euonia.Bus.InMemory;

/// <summary>
/// 用于配置内存总线传输的选项。
/// </summary>
public class InMemoryBusOptions
{
	/// <summary>
	/// 获取或设置传输名称。
	/// </summary>
	public string Name { get; set; } = Constants.DefaultTransportName;

	/// <summary>
	/// 获取或设置一个值，指示是否延迟初始化内存消息信使。默认值为 <see langword="true"/>。
	/// </summary>
	/// <remarks>当前实现未读取该选项。</remarks>
	public bool LazyInitialize { get; set; } = true;

	/// <summary>
	/// 获取或设置最大并发调用数。
	/// </summary>
	public int MaxConcurrentCalls { get; set; } = 1;

	/// <summary>
	/// 获取或设置每个接收者待处理队列的容量上限。
	/// </summary>
	/// <remarks>
	/// 队列满时新消息会被拒绝并记录警告，而不是无限堆积占用内存；<c>0</c> 或负数表示不限制。
	/// 默认容量为 <see cref="DefaultPendingQueueCapacity"/>。
	/// </remarks>
	public int PendingQueueCapacity { get; set; } = DefaultPendingQueueCapacity;

	/// <summary>
	/// 默认的接收者待处理队列容量。
	/// </summary>
	public const int DefaultPendingQueueCapacity = 10_000;

	/// <summary>
	/// 获取或设置一个值，指示是否为每个消息通道创建独立的订阅者。
	/// </summary>
	/// <value>
	/// 如果为每个消息通道创建独立的订阅者，则为 <c>true</c>；否则为 <c>false</c>。默认值为 <c>false</c>。
	/// </value>
	public bool MultipleSubscriberInstance { get; set; }
}