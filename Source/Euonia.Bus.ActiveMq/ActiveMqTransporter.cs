using System.Net.Sockets;
using Apache.NMS;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;

namespace Nerosoft.Euonia.Bus.ActiveMq;

/// <summary>
/// 基于 ActiveMQ 的 <see cref="ITransporter"/> 实现。
/// </summary>
internal class ActiveMqTransporter : ITransporter
{
	/// <summary>
	/// 当消息成功投递到 ActiveMQ 时触发。
	/// </summary>
	public event EventHandler<MessageDeliveredEventArgs>? Delivered;

	private readonly ActiveMqBusOptions _options;
	private readonly IPersistentConnection _connection;
	private readonly ILogger<ActiveMqTransporter> _logger;
	private readonly IMessageSerializer _serializer;

	/// <summary>
	/// 获取传输器名称。
	/// </summary>
	public string Name { get; }

	/// <summary>
	/// 初始化 <see cref="ActiveMqTransporter"/> 的新实例。
	/// </summary>
	/// <param name="provider">用于解析依赖项的服务提供者。</param>
	/// <param name="connection">用于与 ActiveMQ 建立持久连接的连接实例。</param>
	/// <param name="options">包含 ActiveMQ 总线配置的选项。</param>
	/// <param name="logger">用于记录日志的日志工厂。</param>
	public ActiveMqTransporter(IServiceProvider provider, IPersistentConnection connection, IOptions<ActiveMqBusOptions> options, ILoggerFactory logger)
	{
		_options = options.Value;
		_serializer = Check.EnsureNotNull(provider.GetKeyedService<IMessageSerializer>(_options.SerializerProvider), () => new InvalidOperationException($"Message serializer '{_options.SerializerProvider}' is not registered."));
		_logger = logger.CreateLogger<ActiveMqTransporter>();
		_connection = connection;
		Name = _options.Name ?? Constants.DefaultTransportName;
	}

	/// <inheritdoc />
	/// <remarks>
	/// 以持久投递方式把消息发送到对应主题，并对投递过程中的异常按配置次数重试；
	/// 每次成功投递后触发 <see cref="Delivered"/>。临时会话与生产者在使用后立即释放。
	/// </remarks>
	public async Task PublishAsync<TMessage>(IMessageEnvelope<TMessage> message, CancellationToken cancellationToken = default)
	{
		using var session = await _connection.CreateSessionAsync();
		var destination = await session.GetTopicAsync(message.Channel);
		using var producer = await session.CreateProducerAsync(destination);
		producer.DeliveryMode = MsgDeliveryMode.Persistent;
		producer.RequestTimeout = TimeSpan.FromSeconds(30);
		var request = await BuildRequestAsync(session, message);

		await Policy.Handle<Exception>()
		            .WaitAndRetryAsync(_options.MaxFailureRetries, _ => TimeSpan.FromSeconds(3), (exception, _, retryCount, _) =>
		            {
			            _logger.LogError(exception, "Retry:{RetryCount}, {Message}", retryCount, exception.Message);
		            }).ExecuteAsync(async () =>
		            {
			            await producer.SendAsync(request, MsgDeliveryMode.Persistent, ActiveMqDelivery.ResolvePriority(message.GetPriority()), TimeSpan.MaxValue);

			            if (Delivered != null)
			            {
				            var payload = Check.EnsureNotNull<object>(message.Payload, () => new InvalidOperationException("消息负载不能为 null。"));
				            Delivered.Invoke(this, new MessageDeliveredEventArgs(payload, null));
			            }
		            });
	}

	/// <summary>
	/// 发送消息并等待回复。
	/// </summary>
	/// <typeparam name="TMessage">表示发送的消息类型。</typeparam>
	/// <typeparam name="TResponse">表示回复的消息类型。</typeparam>
	/// <param name="message">表示要发送的消息封装。</param>
	/// <param name="cancellationToken">表示取消操作的令牌。</param>
	/// <returns>表示异步操作的任务，任务结果为回复的消息。</returns>
	public async Task<TResponse> SendAsync<TMessage, TResponse>(IMessageEnvelope<TMessage> message, CancellationToken cancellationToken = default)
	{
		var task = new TaskCompletionSource<TResponse>(TaskCreationOptions.RunContinuationsAsynchronously);

		CancellationTokenRegistration cancellationRegistration = default;
		if (cancellationToken != CancellationToken.None)
		{
			cancellationRegistration = cancellationToken.Register(() => task.TrySetCanceled());
		}

		using var session = await _connection.CreateSessionAsync();

		// 1. 创建用于接收回复的临时队列（生命周期由当前 Connection 管理）
		var replyQueue = await session.CreateTemporaryQueueAsync();

		// 2. 创建一个消费者，专门用来监听这个临时队列（等待消费回复消息）
		using var replyConsumer = await session.CreateConsumerAsync(replyQueue);
		replyConsumer.Listener += OnReceived;

		var destination = await session.GetQueueAsync(ActiveMqDelivery.ResolveQueueName(message.Channel, message.GetQueue()));
		using var producer = await session.CreateProducerAsync(destination);
		producer.DeliveryMode = MsgDeliveryMode.Persistent;
		producer.RequestTimeout = TimeSpan.FromSeconds(30);
		var request = await BuildRequestAsync(session, message, replyQueue);

		try
		{
			// 只重试连接级故障：请求超时时 broker 可能已经接收消息，重试会产生重复投递。
			await Policy.Handle<SocketException>()
			            .Or<IOException>()
			            .Or<NMSConnectionException>()
			            .WaitAndRetryAsync(_options.MaxFailureRetries, _ => TimeSpan.FromSeconds(3), (exception, _, retryCount, _) =>
			            {
				            _logger.LogError(exception, "Retry:{RetryCount}, {Message}", retryCount, exception.Message);
			            }).ExecuteAsync(async () =>
			            {
				            await producer.SendAsync(request, MsgDeliveryMode.Persistent, ActiveMqDelivery.ResolvePriority(message.GetPriority()), TimeSpan.MaxValue);

				            if (Delivered != null)
				            {
					            var payload = Check.EnsureNotNull<object>(message.Payload, () => new InvalidOperationException("消息负载不能为 null。"));
					            Delivered.Invoke(this, new MessageDeliveredEventArgs(payload, null));
				            }
			            });

			return await task.Task;
		}
		finally
		{
			cancellationRegistration.Dispose();
			replyConsumer.Listener -= OnReceived;
			// 显式删除临时队列：其生命周期绑定在长驻的 IConnection 上，
			// 若只依赖连接回收，每次调用都会在 broker 上留下一个临时队列。
			try
			{
				replyQueue.Delete();
			}
			catch (Exception exception)
			{
				_logger.LogDebug(exception, "Failed to delete the temporary reply queue.");
			}
		}

		void OnReceived(IMessage replyMessage)
		{
			if (replyMessage is not ITextMessage reply)
			{
				task.TrySetException(new InvalidOperationException("Received message is not a text message."));
				return;
			}

			if (reply.NMSCorrelationID != message.CorrelationId)
			{
				return;
			}

			reply.Acknowledge();

			if (typeof(TResponse).IsIn(typeof(Unit), typeof(Task), typeof(ValueTask), typeof(void)))
			{
				var response = _serializer.Deserialize<ActiveMqReply<object>>(reply.Text);
				if (response.IsSuccess)
				{
					task.TrySetResult(DefaultResponse<TResponse>());
			}
				else
				{
					task.TrySetException(response.ToException());
				}
			}
			else
			{
				var response = _serializer.Deserialize<ActiveMqReply<TResponse>>(reply.Text);
				if (response.IsSuccess)
				{
					task.TrySetResult(Check.EnsureNotNull(response.Result, () => new InvalidOperationException("消息响应不能为 null。")));
				}
				else
				{
					task.TrySetException(response.ToException());
				}
			}
		}
	}

	/// <summary>
	/// 发送消息并等待回复。
	/// </summary>
	/// <typeparam name="TRequest">表示发送的消息类型。</typeparam>
	/// <typeparam name="TResponse">表示回复的消息类型。</typeparam>
	/// <param name="message">表示要发送的消息封装。</param>
	/// <param name="cancellationToken">表示取消操作的令牌。</param>
	/// <returns>表示异步操作的任务，任务结果为回复的消息。</returns>
	public async Task<TResponse> CallAsync<TRequest, TResponse>(IMessageEnvelope<TRequest> message, CancellationToken cancellationToken = default)
	{
		var task = new TaskCompletionSource<TResponse>(TaskCreationOptions.RunContinuationsAsynchronously);

		CancellationTokenRegistration cancellationRegistration = default;
		if (cancellationToken != CancellationToken.None)
		{
			cancellationRegistration = cancellationToken.Register(() => task.TrySetCanceled());
		}

		using var session = await _connection.CreateSessionAsync();

		// 1. 创建用于接收回复的临时队列（生命周期由当前 Connection 管理）
		var replyQueue = await session.CreateTemporaryQueueAsync();

		// 2. 创建一个消费者，专门用来监听这个临时队列（等待消费回复消息）
		using var replyConsumer = await session.CreateConsumerAsync(replyQueue);
		replyConsumer.Listener += OnReceived;

		var destination = await session.GetQueueAsync(ActiveMqDelivery.ResolveQueueName(message.Channel, message.GetQueue()));
		using var producer = await session.CreateProducerAsync(destination);
		producer.DeliveryMode = MsgDeliveryMode.Persistent;
		producer.RequestTimeout = TimeSpan.FromSeconds(30);
		var request = await BuildRequestAsync(session, message, replyQueue);

		try
		{
			// 只重试连接级故障：请求超时时 broker 可能已经接收消息，重试会产生重复投递。
			await Policy.Handle<SocketException>()
			            .Or<IOException>()
			            .Or<NMSConnectionException>()
			            .WaitAndRetryAsync(_options.MaxFailureRetries, _ => TimeSpan.FromSeconds(3), (exception, _, retryCount, _) =>
			            {
				            _logger.LogError(exception, "Retry:{RetryCount}, {Message}", retryCount, exception.Message);
			            }).ExecuteAsync(async () =>
			            {
				            await producer.SendAsync(request, MsgDeliveryMode.Persistent, ActiveMqDelivery.ResolvePriority(message.GetPriority()), TimeSpan.MaxValue);

				            if (Delivered != null)
				            {
					            var payload = Check.EnsureNotNull<object>(message.Payload, () => new InvalidOperationException("消息负载不能为 null。"));
					            Delivered.Invoke(this, new MessageDeliveredEventArgs(payload, null));
				            }
			            });

			return await task.Task;
		}
		finally
		{
			cancellationRegistration.Dispose();
			replyConsumer.Listener -= OnReceived;
			// 显式删除临时队列：其生命周期绑定在长驻的 IConnection 上，
			// 若只依赖连接回收，每次调用都会在 broker 上留下一个临时队列。
			try
			{
				replyQueue.Delete();
			}
			catch (Exception exception)
			{
				_logger.LogDebug(exception, "Failed to delete the temporary reply queue.");
			}
		}

		void OnReceived(IMessage replyMessage)
		{
			if (replyMessage is not ITextMessage reply)
			{
				task.TrySetException(new InvalidOperationException("Received message is not a text message."));
				return;
			}

			if (reply.NMSCorrelationID != message.CorrelationId)
			{
				return;
			}

			reply.Acknowledge();

			var response = _serializer.Deserialize<ActiveMqReply<TResponse>>(reply.Text);
			if (response.IsSuccess)
			{
				task.TrySetResult(Check.EnsureNotNull(response.Result, () => new InvalidOperationException("消息响应不能为 null。")));
			}
			else
			{
				task.TrySetException(response.ToException());
			}
		}
	}

	private async Task<ITextMessage> BuildRequestAsync<TMessage>(ISession session, IMessageEnvelope<TMessage> message, IDestination? replyTo = null)
	{
		var messageBody = _serializer.Serialize(message);
		var request = await session.CreateTextMessageAsync(messageBody);
		request.NMSCorrelationID = message.CorrelationId;
		request.NMSReplyTo = replyTo;
		request.Properties[MessageHeaders.MessageId] = message.MessageId;
		request.Properties[MessageHeaders.ConversationId] = message.ConversationId;
		request.Properties[MessageHeaders.RequestTraceId] = message.RequestTraceId;
		request.Properties[MessageHeaders.Authorization] = message.Authorization;
		request.Properties[MessageHeaders.Channel] = message.Channel;
		request.Properties[MessageHeaders.UserId] = message.User?.Identity?.Name;
		request.Properties[MessageHeaders.MessageType] = message.TypeName;
		return request;
	}

	private static T DefaultResponse<T>()
	{
		System.Runtime.CompilerServices.Unsafe.SkipInit(out T value);
		return value;
	}

}