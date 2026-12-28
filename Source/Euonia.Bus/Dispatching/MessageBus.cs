using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reactive.Subjects;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nerosoft.Euonia.Bus.Behaviors;
using Nerosoft.Euonia.Bus.Telemetry;
using System.Security.Claims;
using Nerosoft.Euonia.Execution;
using Nerosoft.Euonia.Messaging;
using Nerosoft.Euonia.Modularity;
using Nerosoft.Euonia.Telemetry;
using Nerosoft.Euonia.Pipeline;

namespace Nerosoft.Euonia.Bus;

/// <summary>
/// 核心消息总线的实现，负责消息路由、分发和管道处理。
/// </summary>
/// <remarks>
/// <see cref="MessageBus"/> 类提供了用于发布事件、发送命令和进行请求-响应调用的集中式机制。
/// 支持多种传输机制、用于横切关注点的管道行为，以及通过分发器服务进行消息路由。
/// <para>
/// 主要功能：
/// <list type="bullet">
/// <item><description>多播消息发布（发布/订阅模式）</description></item>
/// <item><description>单播消息发送（命令模式）</description></item>
/// <item><description>请求-响应调用（RPC 模式）</description></item>
/// <item><description>可配置的消息处理管道行为</description></item>
/// <item><description>支持多种传输机制</description></item>
/// <item><description>自动消息追踪和关联</description></item>
/// </list>
/// </para>
/// </remarks>
internal sealed class MessageBus : IBus
{

	/// <summary>
	/// 请求-应答的默认超时：未显式指定 <see cref="ExtendableOptions.Timeout"/> 时使用，
	/// 避免丢失的回复让调用永久挂起。
	/// </summary>
	private static readonly TimeSpan DefaultCallTimeout = TimeSpan.FromSeconds(30);
	/// <summary>
	/// 负责确定给定消息类型应使用哪些传输器的分发器。
	/// </summary>
	private readonly IDispatcher _dispatcher;

	/// <summary>
	/// 用于检索当前请求上下文（例如 HTTP 请求信息）的可选访问器。
	/// </summary>
	private readonly IRequestContextAccessor _requestAccessor;

	/// <summary>
	/// 当前消息总线所在作用域的服务提供程序。
	/// </summary>
	private readonly IServiceProvider _provider;

	/// <summary>
	/// 消息总线配置器，提供消息约定、注册信息和默认传输器配置。
	/// </summary>
	private readonly IConfigurator _configurator;

	/// <summary>
	/// 已注册的传输器集合，按名称索引，用于实际的消息传输操作。
	/// </summary>
	private readonly ConcurrentDictionary<string, ITransporter> _transporters = new();

	/// <summary>
	/// 发件箱（Outbox）存储，未注册时为 <c>null</c>。
	/// </summary>
	private readonly IOutboxStore? _outboxStore;

	/// <summary>
	/// 发件箱（Outbox）配置选项。
	/// </summary>
	private readonly OutboxOptions _outboxOptions;

	/// <summary>
	/// 初始化 <see cref="MessageBus"/> 类的新实例，并支持请求上下文。
	/// </summary>
	/// <param name="provider">当前作用域的服务提供程序。</param>
	/// <param name="configurator">消息总线设置的配置器。</param>
	/// <param name="dispatcher">用于确定消息传输的分发器。</param>
	/// <param name="requestAccessor">用于检索当前请求上下文的访问器。</param>
	public MessageBus(IServiceProvider provider, IConfigurator configurator, IDispatcher dispatcher, IRequestContextAccessor requestAccessor)
	{
		_dispatcher = dispatcher;
		_provider = provider;
		_configurator = configurator;
		_requestAccessor = requestAccessor;

		_outboxStore = provider.GetService<IOutboxStore>();
		_outboxOptions = provider.GetService<IOptions<MessageBusOptions>>()?.Value?.Outbox ?? new OutboxOptions();
	}

	/// <summary>
	/// 通过已配置的传输器将多播消息发布给所有已注册的订阅者。
	/// </summary>
	/// <typeparam name="TMessage">要发布的消息类型。</typeparam>
	/// <param name="message">要发布的消息实例。</param>
	/// <param name="behavior">用于为此发布操作配置管道行为的可选委托。</param>
	/// <param name="options">发布选项，包括通道名称和消息标识符。</param>
	/// <param name="cancellationToken">用于取消操作的取消令牌。</param>
	/// <returns>表示异步发布操作的任务。</returns>
	/// <exception cref="MessageTypeException">当消息类型未归类为多播类型时抛出。</exception>
	/// <exception cref="MessageTransportException">当已配置的传输器未注册时抛出。</exception>
	/// <remarks>
	/// 此方法验证消息类型，创建带有追踪标识符的路由消息，可选择性地通过管道处理消息，
	/// 并将其并行发布到所有确定的传输器。
	/// </remarks>
	public async Task PublishAsync<TMessage>(TMessage message, PublishOptions options, Action<IPipeline<IMessageEnvelope<TMessage>, Unit>>? behavior, CancellationToken cancellationToken = default)
	{
		options ??= new PublishOptions();

		ArgumentNullException.ThrowIfNull(message);
		var messageType = message.GetType();
		var channel = GetChannel(messageType, options);
		if (!_configurator.Convention.IsMulticast(channel, messageType))
		{
			throw new MessageTypeException(Resources.IDS_MESSAGE_TYPE_NOT_MULTICAST);
		}

		var context = _requestAccessor?.Context;
		var messageId = options.MessageId ?? ObjectId.NewGuid(GuidType.SequentialAsString).ToString();
		var requestTraceId = context?.TraceIdentifier ?? options.RequestTraceId ?? ObjectId.NewGuid(GuidType.SequentialAsString).ToString("N");

		var pack = new RoutedMessage<TMessage, Unit>(message, channel, messageId, null, null)
		{
			RequestTraceId = requestTraceId,
		};

		ApplyRequestContext(pack, context);

		options.MetadataSetter?.Invoke(pack.Metadata);
		ApplyDeliveryProperties(pack, options);

		var transports = _dispatcher.Determine(channel, messageType).ToArray();

		using var activity = BusTelemetry.StartActivity("bus.publish", pack);
		var startTimestamp = Stopwatch.GetTimestamp();
		BusTelemetry.Published.Add(1, BusTelemetry.Tags(channel, messageType));

		// 当全局开关启用（或单条消息显式指定）发件箱时，先将消息写入发件箱存储，再分发到各传输通道。
		var useOutbox = options.UseOutbox ?? _outboxOptions.Enabled;
		if (useOutbox)
		{
			if (_outboxStore == null)
			{
				throw new MessagePersistentException(string.Format(Resources.IDS_OUTBOX_STORE_NOT_REGISTERED, message.GetType().FullName));
			}

			if (!_outboxStore.Insert(pack, transports))
			{
				throw new MessagePersistentException(string.Format(Resources.IDS_OUTBOX_MESSAGE_ALREADY_EXISTS, pack.MessageId));
			}
		}

		await PublishCoreAsync(transports, pack, behavior, useOutbox, channel, messageType, options.Delay, startTimestamp, activity, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// 执行实际的分发并记录耗时与失败指标。单传输器走直接调用，多传输器才并行。
	/// </summary>
	private async Task PublishCoreAsync<TMessage>(IReadOnlyList<string> transports, RoutedMessage<TMessage> pack, Action<IPipeline<IMessageEnvelope<TMessage>, Unit>>? behavior, bool useOutbox, string channel, Type messageType, long delay, long startTimestamp, Activity? activity, CancellationToken cancellationToken)
	{
		try
		{
			await DelayDispatchAsync(delay, cancellationToken).ConfigureAwait(false);

			async ValueTask PublishToTransportAsync(string name, CancellationToken token)
			{
				await RunWithPipelineAsync(pack, behavior, async (transport, p) =>
				{
					// 必须等待并传播传输异常：ContinueWith 会无视前序任务的故障，
					// 使发件箱把发送失败误记为成功并停止重试。
					await transport.PublishAsync(p, token).ConfigureAwait(false);
					return Unit.Value;
				}, name, useOutbox).ConfigureAwait(false);
			}

			// 单个传输器的 Parallel.ForEachAsync 固定开销约 2µs，远大于直接调用；
			// 只有多传输器时才值得并行。
			if (transports.Count == 1)
			{
				await PublishToTransportAsync(transports[0], cancellationToken).ConfigureAwait(false);
			}
			else
			{
				await Parallel.ForEachAsync(transports, cancellationToken, PublishToTransportAsync).ConfigureAwait(false);
			}
		}
		catch (Exception exception)
		{
			BusTelemetry.Failed.Add(1, BusTelemetry.Tags(channel, messageType));
			activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
			throw;
		}
		finally
		{
			BusTelemetry.Duration.Record(Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, BusTelemetry.Tags(channel, messageType));
		}
	}

	/// <summary>
	/// 通过已配置的传输器将单播消息或请求发送给单个处理程序。
	/// </summary>
	/// <typeparam name="TMessage">要发送的消息类型。</typeparam>
	/// <typeparam name="TResult">期望从消息处理程序返回的结果类型。</typeparam>
	/// <param name="message">要发送的消息实例。</param>
	/// <param name="callback">用于异步接收结果或错误的可选响应式 Subject。</param>
	/// <param name="behavior">用于为此发送操作配置管道行为的可选委托。</param>
	/// <param name="options">发送选项，包括通道名称、消息标识符和关联 ID。</param>
	/// <param name="cancellationToken">用于取消操作的取消令牌。</param>
	/// <returns>表示异步发送操作的任务。</returns>
	/// <exception cref="MessageTypeException">当消息类型未归类为单播或请求类型时抛出。</exception>
	/// <exception cref="MessageTransportException">当已配置的传输器未注册时抛出。</exception>
	/// <remarks>
	/// 此方法验证消息类型，创建带有关联追踪的路由消息，可选择性地通过管道处理消息，
	/// 并将其发送到第一个确定的传输器。结果或异常通过回调 Subject 进行传播（如果已提供）。
	/// </remarks>
	public async Task SendAsync<TMessage, TResult>(TMessage message, Subject<TResult>? callback, SendOptions? options, Action<IPipeline<IMessageEnvelope<TMessage>, TResult>>? behavior, CancellationToken cancellationToken = default)
	{
		options ??= new SendOptions();

		ArgumentNullException.ThrowIfNull(message);
		var messageType = message.GetType();
		var channel = GetChannel(messageType, options);
		if (!_configurator.Convention.IsUnicast(channel, messageType))
		{
			throw new MessageTypeException(Resources.IDS_MESSAGE_TYPE_NOT_UNICAST);
		}

		var context = _requestAccessor?.Context;
		var messageId = options.MessageId ?? ObjectId.NewGuid(GuidType.SequentialAsString).ToString();
		var correlationId = options.CorrelationId ?? ObjectId.NewGuid(GuidType.SequentialAsString).ToString();
		var requestTraceId = context?.TraceIdentifier ?? options.RequestTraceId ?? ObjectId.NewGuid(GuidType.SequentialAsString).ToString("N");

		var pack = new RoutedMessage<TMessage, TResult>(message, channel, messageId, correlationId, null)
		{
			RequestTraceId = requestTraceId,
		};

		ApplyRequestContext(pack, context);

		options.MetadataSetter?.Invoke(pack.Metadata);
		ApplyDeliveryProperties(pack, options);

		var transports = _dispatcher.Determine(channel, messageType);

		var transportName = transports.First();

		using var activity = BusTelemetry.StartActivity("bus.send", pack, transportName);
		var startTimestamp = Stopwatch.GetTimestamp();
		BusTelemetry.Sent.Add(1, BusTelemetry.Tags(channel, messageType, transportName));

		var terminalEventRaised = false;

		// SendOptions.Timeout 此前完全未生效：显式设置时应约束整个发送过程。
		using var timeoutSource = options.Timeout > 0 ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken) : null;
		if (timeoutSource != null)
		{
			timeoutSource.CancelAfter(TimeSpan.FromMilliseconds(options.Timeout));
		}

		var operationToken = timeoutSource?.Token ?? cancellationToken;

		try
		{
			await DelayDispatchAsync(options.Delay, operationToken).ConfigureAwait(false);

			var result = await RunWithPipelineAsync(pack, behavior, (transport, envelope) => transport.SendAsync<TMessage, TResult>(envelope, operationToken), transportName);
			callback?.OnNext(result);
		}
		catch (OperationCanceledException) when (timeoutSource != null && !cancellationToken.IsCancellationRequested)
		{
			BusTelemetry.Failed.Add(1, BusTelemetry.Tags(channel, messageType, transportName));
			activity?.SetStatus(ActivityStatusCode.Error, string.Format(Resources.IDS_CALL_TIMEOUT, options.Timeout));
			throw new TimeoutException(string.Format(Resources.IDS_CALL_TIMEOUT, options.Timeout));
		}
		catch (Exception exception)
		{
			BusTelemetry.Failed.Add(1, BusTelemetry.Tags(channel, messageType, transportName));
			activity?.SetStatus(ActivityStatusCode.Error, exception.Message);

			if (callback != null)
			{
				// OnError 已经是该订阅序列的终结事件，finally 中不能再发 OnCompleted。
				terminalEventRaised = true;
				callback.OnError(exception);
			}
			else
			{
				throw;
			}
		}
		finally
		{
			BusTelemetry.Duration.Record(Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, BusTelemetry.Tags(channel, messageType, transportName));

			if (!terminalEventRaised)
			{
				callback?.OnCompleted();
			}
		}
	}

	/// <summary>
	/// 执行请求-响应调用并直接返回结果。
	/// </summary>
	/// <typeparam name="TResponse">期望从请求处理程序返回的结果类型。</typeparam>
	/// <typeparam name="TRequest">请求消息的类型。</typeparam>
	/// <param name="message">实现了 <see cref="IRequest{TResult}"/> 的请求消息。</param>
	/// <param name="behavior">用于为此调用操作配置管道行为的可选委托。</param>
	/// <param name="options">调用选项，包括通道名称、消息标识符和关联 ID。</param>
	/// <param name="cancellationToken">用于取消操作的取消令牌。</param>
	/// <returns>表示异步操作的任务，包含来自处理程序的结果。</returns>
	/// <exception cref="MessageTypeException">当消息类型未归类为请求类型时抛出。</exception>
	/// <exception cref="MessageTransportException">当已配置的传输器未注册时抛出。</exception>
	/// <remarks>
	/// 此方法类似于 <see cref="SendAsync{TMessage, TResult}"/>，但直接返回结果而非使用回调机制。
	/// 验证请求类型，创建路由消息，可选择性地通过管道处理，并将其发送到第一个确定的传输器。
	/// </remarks>
	public Task<TResponse> CallAsync<TRequest, TResponse>(TRequest message, CallOptions options, Action<IPipeline<IMessageEnvelope<TRequest>, TResponse>>? behavior, CancellationToken cancellationToken = default)
	{
		options ??= new CallOptions();

		ArgumentNullException.ThrowIfNull(message);
		var messageType = message.GetType();
		var channel = GetChannel(messageType, options);
		if (!_configurator.Convention.IsRequest(channel, messageType))
		{
			throw new MessageTypeException(Resources.IDS_MESSAGE_TYPE_NOT_REQUEST);
		}

		return CallAsyncCore(message, channel, messageType, options, behavior, cancellationToken);
	}

	/// <summary>
	/// 使用指定的选项和管道行为调用实现了 <see cref="IRequest{TResult}"/> 的请求处理程序并返回结果。
	/// </summary>
	/// <typeparam name="TResult">期望从请求处理程序返回的结果类型。</typeparam>
	/// <param name="request">实现了 <see cref="IRequest{TResult}"/> 的请求消息。</param>
	/// <param name="options">调用选项，包括通道名称、消息标识符和关联 ID。</param>
	/// <param name="behavior">用于为此调用操作配置管道行为的可选委托。</param>
	/// <param name="cancellationToken">用于取消操作的取消令牌。</param>
	/// <returns>表示异步操作的任务，包含来自处理程序的结果。</returns>
	/// <exception cref="MessageTypeException">当消息类型未归类为请求类型时抛出。</exception>
	/// <exception cref="MessageTransportException">当已配置的传输器未注册时抛出。</exception>
	public Task<TResult> CallAsync<TResult>(IRequest<TResult> request, CallOptions options, Action<IPipeline<IMessageEnvelope<IRequest<TResult>>, TResult>>? behavior, CancellationToken cancellationToken = default)
	{
		options ??= new CallOptions();
		var messageType = request.GetType();
		var channel = GetChannel(messageType, options);
		if (!_configurator.Convention.IsRequest(channel, messageType))
		{
			throw new MessageTypeException(Resources.IDS_MESSAGE_TYPE_NOT_REQUEST);
		}

		return CallAsyncCore<IRequest<TResult>, TResult>(request, channel, messageType, options, behavior, cancellationToken);
	}

	/// <summary>
	/// 直接调用指定的处理程序委托，并传入服务提供程序和取消令牌。
	/// </summary>
	/// <typeparam name="TResult">期望从请求处理程序返回的结果类型。</typeparam>
	/// <param name="handler">用于处理请求的委托。</param>
	/// <param name="cancellationToken">用于取消调用操作的令牌。</param>
	/// <returns>表示异步调用操作的任务，包含返回的结果。</returns>
	/// <exception cref="OperationCanceledException">当 <paramref name="cancellationToken"/> 被取消时抛出。</exception>
	public async Task<TResult> CallAsync<TResult>(Func<IServiceProvider, Task<TResult>> handler, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(handler);
		return await handler(_provider).WaitAsync(cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// 请求-响应调用的共享内部实现：构造路由消息、确定传输器并通过管道执行调用，
	/// 并应用 <see cref="ExtendableOptions.Timeout"/> 指定的超时约束。
	/// </summary>
	/// <typeparam name="TRequest">请求消息的类型。</typeparam>
	/// <typeparam name="TResponse">响应的类型。</typeparam>
	/// <param name="message">请求消息。</param>
	/// <param name="channel">目标通道名称。</param>
	/// <param name="messageType">请求消息的运行时类型。</param>
	/// <param name="options">调用选项。</param>
	/// <param name="behavior">用于为此调用操作配置管道行为的可选委托。</param>
	/// <param name="cancellationToken">用于取消操作的取消令牌。</param>
	/// <returns>表示异步操作的任务，包含来自处理程序的结果。</returns>
	/// <exception cref="MessageTransportException">当已配置的传输器未注册时抛出。</exception>
	/// <exception cref="TimeoutException">当调用在限定时间内未完成时抛出。</exception>
	private async Task<TResponse> CallAsyncCore<TRequest, TResponse>(TRequest message, string channel, Type messageType, CallOptions options, Action<IPipeline<IMessageEnvelope<TRequest>, TResponse>>? behavior, CancellationToken cancellationToken)
	{
		var context = _requestAccessor?.Context;
		var messageId = options.MessageId ?? ObjectId.NewGuid(GuidType.SequentialAsString).ToString();
		var correlationId = options.CorrelationId ?? ObjectId.NewGuid(GuidType.SequentialAsString).ToString();
		var requestTraceId = context?.TraceIdentifier ?? options.RequestTraceId ?? ObjectId.NewGuid(GuidType.SequentialAsString).ToString("N");

		var pack = new RoutedMessage<TRequest>(message, channel, messageId, correlationId, null)
		{
			RequestTraceId = requestTraceId,
		};

		ApplyRequestContext(pack, context);

		options.MetadataSetter?.Invoke(pack.Metadata);
		ApplyDeliveryProperties(pack, options);

		var transports = _dispatcher.Determine(channel, messageType);
		var transportName = transports.First();

		using var activity = BusTelemetry.StartActivity("bus.call", pack, transportName);
		var startTimestamp = Stopwatch.GetTimestamp();
		BusTelemetry.Called.Add(1, BusTelemetry.Tags(channel, messageType, transportName));

		// 请求-应答必须有超时：否则丢失的回复会让调用永久挂起并占住通道与回复队列。
		// 显式 Timeout > 0 时使用该值，否则使用默认值。
		var callTimeout = options.Timeout > 0 ? TimeSpan.FromMilliseconds(options.Timeout) : DefaultCallTimeout;
		using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeoutSource.CancelAfter(callTimeout);

		// 超时令牌必须传给传输器本身，而不只是取消 WaitAsync 的等待；
		// 否则超时后底层调用仍会继续执行并占用连接、作用域等资源。
		var operationToken = timeoutSource.Token;
		Task<TResponse>? callTask = null;

		try
		{
			if (options.Delay > 0)
			{
				await DelayDispatchAsync(options.Delay, operationToken).ConfigureAwait(false);
			}

			callTask = RunWithPipelineAsync(pack, behavior, (transport, envelope) => transport.CallAsync<TRequest, TResponse>(envelope, operationToken), transportName);
			return await callTask.WaitAsync(operationToken).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			ObserveAbandonedCall(callTask);
			BusTelemetry.Failed.Add(1, BusTelemetry.Tags(channel, messageType, transportName));
			activity?.SetStatus(ActivityStatusCode.Error, string.Format(Resources.IDS_CALL_TIMEOUT, (int)callTimeout.TotalMilliseconds));
			throw new TimeoutException(string.Format(Resources.IDS_CALL_TIMEOUT, (int)callTimeout.TotalMilliseconds));
		}
		catch (Exception exception)
		{
			BusTelemetry.Failed.Add(1, BusTelemetry.Tags(channel, messageType, transportName));
			activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
			throw;
		}
		finally
		{
			BusTelemetry.Duration.Record(Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, BusTelemetry.Tags(channel, messageType, transportName));
		}
	}

	/// <summary>
	/// 观察超时后仍在执行的调用任务，避免其异常成为未观察异常。
	/// </summary>
	private static void ObserveAbandonedCall(Task? task)
	{
		if (task == null)
		{
			return;
		}

		_ = task.ContinueWith(static completed => _ = completed.Exception,
		                      CancellationToken.None,
		                      TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
		                      TaskScheduler.Default);
	}

	/// <summary>
	/// 把调用方请求上下文中的授权信息与用户主体写入消息信封。
	/// </summary>
	/// <param name="message">消息信封。</param>
	/// <param name="context">当前请求上下文；无请求作用域时为 <c>null</c>。</param>
	/// <remarks>
	/// 仅写入实际存在的值：信封上的 <see cref="IMessageEnvelope.Authorization"/> 与
	/// <see cref="IMessageEnvelope.User"/> 在接口中声明为非空，但请求作用域外没有这些信息，
	/// 未提供时保持信封默认值而不是写入空对象。
	/// </remarks>
	private void ApplyRequestContext<TMessage>(RoutedMessage<TMessage> message, RequestContext? context)
	{
		if (context == null)
		{
			return;
		}

		if (context.Authorization != null)
		{
			message.Authorization = context.Authorization;
		}

		if (context.User != null)
		{
			message.User = context.User;
		}

		// 租户与用户标识写入信封元数据，供 Outbox/Inbox 与跨进程消费端重建租户作用域。
		var tenantId = AmbientExecutionContext.Current?.TenantId ?? context.TenantId;
		if (!string.IsNullOrEmpty(tenantId))
		{
			message.Metadata[MessageMetadataKeys.TenantId] = tenantId;
		}

		var ambient = AmbientExecutionContext.Current;
		if (!string.IsNullOrEmpty(ambient?.ActorTenantId))
		{
			message.Metadata[MessageMetadataKeys.ActorTenantId] = ambient.ActorTenantId;
		}

		if (!string.IsNullOrEmpty(ambient?.TargetTenantId))
		{
			message.Metadata[MessageMetadataKeys.TargetTenantId] = ambient.TargetTenantId;
		}

		if (ambient?.IsCrossTenant == true)
		{
			message.Metadata[MessageMetadataKeys.IsCrossTenant] = true;
			if (!string.IsNullOrWhiteSpace(ambient.CrossTenantReason))
			{
				message.Metadata[MessageMetadataKeys.CrossTenantReason] = ambient.CrossTenantReason;
			}
		}

		var userId = AmbientExecutionContext.Current?.UserId ?? context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
		if (!string.IsNullOrEmpty(userId))
		{
			message.Metadata[MessageMetadataKeys.UserId] = userId;
		}

		// W3C 跟踪上下文写入信封，跨进程消费端据此延续链路。
		_provider.GetService<ITelemetryPropagator>()?.Inject(message.Metadata);
	}

	/// <summary>
	/// 把发送侧的投递属性（目标队列、优先级）写入消息元数据，供传输器消费。
	/// </summary>
	/// <param name="message">消息信封。</param>
	/// <param name="options">发送选项。</param>
	/// <remarks>
	/// 在 <see cref="ExtendableOptions.MetadataSetter"/> **之后**执行，
	/// 使显式设置的类型化选项优先于通用元数据写入。
	/// 未设置的属性不会被写入，以免用空值覆盖用户在元数据里自行放置的同名键。
	/// </remarks>
	private static void ApplyDeliveryProperties(IMessageEnvelope message, ExtendableOptions options)
	{
		if (!string.IsNullOrWhiteSpace(options.Queue))
		{
			message.SetQueue(options.Queue);
		}

		if (options.Priority > 0)
		{
			message.SetPriority(options.Priority);
		}
	}

	/// <summary>
	/// 按 <see cref="ExtendableOptions.Delay"/> 指定的毫秒数延迟分发。
	/// </summary>
	/// <param name="delay">延迟毫秒数；小于等于 0 表示不延迟。</param>
	/// <param name="cancellationToken">用于取消等待的令牌。</param>
	/// <remarks>
	/// 延迟发生在**分发之前**，与传输器无关，因此对所有内置传输一致生效。
	/// <para>
	/// 注意：这是**进程内**延迟，消息在被真正投递前一直留在内存中；
	/// 进程在延迟期间退出会导致该消息丢失。需要持久化的延迟投递应依赖传输器自身的能力
	/// （例如 RabbitMQ 的消息 TTL + 死信路由）或启用发件箱。
	/// </para>
	/// </remarks>
	/// <exception cref="ArgumentOutOfRangeException">当延迟超出 <see cref="Task.Delay(TimeSpan, CancellationToken)"/> 支持的范围时抛出。</exception>
	private static async Task DelayDispatchAsync(long delay, CancellationToken cancellationToken)
	{
		if (delay <= 0)
		{
			return;
		}

		// Task.Delay 仅支持 uint.MaxValue - 1 毫秒（约 49.7 天）；显式校验以给出清晰错误，
		// 而不是让框架抛出难以理解的参数异常。
		if (delay > MaxDelayMilliseconds)
		{
			throw new ArgumentOutOfRangeException(nameof(delay), delay, string.Format(Resources.IDS_DELAY_TOO_LARGE, MaxDelayMilliseconds));
		}

		await Task.Delay(TimeSpan.FromMilliseconds(delay), cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// 分发延迟的上限（毫秒），与 <see cref="Task.Delay(TimeSpan, CancellationToken)"/> 的限制一致。
	/// </summary>
	private const long MaxDelayMilliseconds = uint.MaxValue - 1;

	/// <summary>
	/// 通过管道执行消息处理流程
	/// </summary>
	/// <remarks>
	/// 配置管道行为（日志记录和类型匹配），然后解析指定的传输器并调用后续委托完成实际的传输操作。
	/// </remarks>
	/// <typeparam name="TMessage">消息类型。</typeparam>
	/// <typeparam name="TResult">结果类型。</typeparam>
	/// <param name="pack">路由消息包。</param>
	/// <param name="behavior">用于配置管道的可选委托。</param>
	/// <param name="next">执行实际传输操作的委托。</param>
	/// <param name="transportName">要使用的传输器名称。</param>
	/// <param name="useOutbox">是否对当前传输应用发件箱（Outbox）行为。</param>
	/// <returns>表示异步管道处理操作的任务，包含处理结果。</returns>
	private Task<TResult> RunWithPipelineAsync<TMessage, TResult>(RoutedMessage<TMessage> pack, Action<IPipeline<IMessageEnvelope<TMessage>, TResult>>? behavior, Func<ITransporter, IMessageEnvelope<TMessage>, Task<TResult>> next, string transportName, bool useOutbox = false)
	{
		var pipeline = _provider.GetRequiredService<IPipeline<IMessageEnvelope<TMessage>, TResult>>();

		var logger = _provider.GetService<ILogger<MessageBus>>();
		if (logger?.IsEnabled(LogLevel.Debug) == true)
		{
			pipeline.Use(typeof(OutgoingLoggingBehavior<TMessage, TResult>), transportName, logger);
		}

		if (useOutbox)
		{
			pipeline.Use(typeof(OutgoingOutboxBehavior<TMessage, TResult>), transportName);
		}

		pipeline.UseOf(Check.EnsureNotNull<object>(pack.Payload, () => new InvalidOperationException(Resources.IDS_MESSAGE_PAYLOAD_CANNOT_BE_NULL)).GetType(), true);

		behavior?.Invoke(pipeline);

		return pipeline.RunAsync(pack, async (message) =>
		{
			var transport = _transporters.GetOrAdd(transportName, name =>
			{
				var service = _provider.GetKeyedService<ITransporter>(name);
				return Check.EnsureNotNull(service, () => new MessageTransportException(string.Format(Resources.IDS_TRANSPORT_NOT_REGISTERED, name)));
			});
			return await next(transport, message);
		});
	}

	/// <summary>
	/// 根据选项和消息类型获取通道名称，优先使用选项中指定的通道，否则使用默认消息通道。
	/// </summary>
	/// <param name="messageType">消息类型。</param>
	/// <param name="options">消息选项。</param>
	/// <returns>通道名称。</returns>
	private string GetChannel(Type messageType, ExtendableOptions options)
	{
		if (!string.IsNullOrEmpty(options.Channel))
		{
			return options.Channel;
		}

		var selector = _configurator.ChannelResolver ?? MessageChannelResolver.Default.GetOrAddChannel;

		var channel = selector(messageType);

		return !string.IsNullOrWhiteSpace(channel) ? channel : throw new MessageDeliverException(string.Format(Resources.IDS_CHANNEL_NAME_REQUIRED, messageType.FullName));
	}
}