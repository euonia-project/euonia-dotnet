using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Nerosoft.Euonia.Bus.InMemory;

/// <summary>
/// 基于内存的主题订阅者实现，用于接收和处理多播消息。
/// </summary>
public class InMemorySubscriber : InMemoryRecipient<InMemorySubscriber>, ISubscriber
{
	/// <summary>
	/// 初始化 <see cref="InMemorySubscriber"/> 类的新实例。
	/// </summary>
	/// <param name="handler">用于业务处理的消息处理器上下文。</param>
	/// <param name="logger">用于创建类型化日志记录器的日志工厂。</param>
	/// <param name="options">内存总线选项；为 <c>null</c> 时使用默认待处理队列容量。</param>
	public InMemorySubscriber(IHandlerContext handler, ILoggerFactory logger, IOptions<InMemoryBusOptions>? options = null)
		: base(handler, logger, options)
	{
	}
	
	/// <summary>
	/// 获取接收者的名称。
	/// </summary>
	public override string Name => nameof(InMemorySubscriber);
}