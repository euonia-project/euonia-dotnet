using System.Diagnostics;
using Nerosoft.Euonia.Caching.Internal;
using StackExchange.Redis;

namespace Nerosoft.Euonia.Caching.Redis;

/// <summary>
/// 基于 Redis 发布/订阅通道的缓存背板实现。
/// <para>
/// 当发生键变更、缓存清空、区域清空或键移除操作时，使用 Redis 发布/订阅向 redis 服务器发送消息。
/// 所有使用相同配置的缓存管理器都会订阅同一通道，并可以响应这些消息，
/// 以保持其他缓存句柄与“主”缓存同步。
/// </para>
/// </summary>
/// <remarks>
/// 缓存管理器必须至少配置一个缓存句柄，并将 <see cref="CacheHandleConfiguration.IsBackplaneSource"/> 设置为 <c>true</c>。
/// 通常这是 redis 缓存句柄（如果已配置）。它应当是分布式且最底层的缓存句柄。
/// </remarks>
public sealed class RedisCacheBackplane : CacheBackplane
{
    private const int HARD_LIMIT = 50000;
    private readonly RedisChannel _channelName;
    private readonly byte[] _identifier;
    private readonly RedisConnectionManager _connection;
    private readonly Timer _timer;
    private readonly HashSet<BackplaneMessage> _messages = new();
    private readonly object _messageLock = new();
    private int _skippedMessages;
    private int _sending;
    private readonly CancellationTokenSource _source = new();
    private bool _loggedLimitWarningOnce;

    /// <summary>
    /// 初始化 <see cref="RedisCacheBackplane"/> 类的新实例。
    /// </summary>
    /// <param name="configuration">缓存管理器配置。</param>
    /// <param name="connectionString">用于建立 Redis 连接的连接字符串；当该配置键尚无已注册配置时使用。</param>
    public RedisCacheBackplane(CacheManagerConfiguration configuration, string connectionString)
        : base(configuration)
    {
        Check.EnsureNotNull(configuration, nameof(configuration));
        _channelName = new RedisChannel(configuration.BackplaneChannelName ?? "CacheManagerBackplane", RedisChannel.PatternMode.Auto);
        _identifier = Encoding.UTF8.GetBytes(Guid.NewGuid().ToString());

        var configurationKey = Check.EnsureNotNull(
            ConfigurationKey,
            () => new InvalidOperationException(Resources.IDS_REDIS_BACKPLANE_CONFIG_KEY_MISSING));
        var cfg = RedisConfigurations.GetConfiguration(configurationKey, connectionString);
        _connection = new RedisConnectionManager(cfg);

        RetryHelper.Retry(Subscribe, configuration.RetryTimeout, configuration.MaxRetries);

        // 额外添加基于计时器的消息发送调用（若没有消息，则不应有任何操作，
        // 但在极其罕见的竞态条件下，如果 SendMessages 仅通过 "NotifyXyz" 触发，消息可能未被发送
        _timer = new Timer(SendMessages, true, 1000, 1000);
    }

    /// <summary>
    /// 通知其他缓存客户端某个缓存键已变更。
    /// </summary>
    /// <param name="key">键。</param>
    /// <param name="action">缓存操作。</param>
    public override void NotifyChange(string key, CacheItemChangedEventAction action)
    {
        PublishMessage(BackplaneMessage.ForChanged(_identifier, key, action));
    }

    /// <summary>
    /// 通知其他缓存客户端某个缓存键已变更。
    /// </summary>
    /// <param name="key">键。</param>
    /// <param name="region">区域。</param>
    /// <param name="action">缓存操作。</param>
    public override void NotifyChange(string key, string region, CacheItemChangedEventAction action)
    {
        PublishMessage(BackplaneMessage.ForChanged(_identifier, key, region, action));
    }

    /// <summary>
    /// 通知其他缓存客户端缓存已清空。
    /// </summary>
    public override void NotifyClear()
    {
        PublishMessage(BackplaneMessage.ForClear(_identifier));
    }

    /// <summary>
    /// 通知其他缓存客户端某个缓存区域已清空。
    /// </summary>
    /// <param name="region">区域。</param>
    public override void NotifyClearRegion(string region)
    {
        PublishMessage(BackplaneMessage.ForClearRegion(_identifier, region));
    }

    /// <summary>
    /// 通知其他缓存客户端某个缓存键已被移除。
    /// </summary>
    /// <param name="key">键。</param>
    public override void NotifyRemove(string key)
    {
        PublishMessage(BackplaneMessage.ForRemoved(_identifier, key));
    }

    /// <summary>
    /// 通知其他缓存客户端某个缓存键已被移除。
    /// </summary>
    /// <param name="key">键。</param>
    /// <param name="region">区域。</param>
    public override void NotifyRemove(string key, string region)
    {
        PublishMessage(BackplaneMessage.ForRemoved(_identifier, key, region));
    }

    /// <summary>
    /// 通知其他缓存客户端按前缀移除缓存项。
    /// </summary>
    /// <param name="prefix">键前缀。</param>
    public override void NotifyRemoveByPrefix(string prefix)
    {
        PublishMessage(BackplaneMessage.ForRemovedByPrefix(_identifier, prefix));
    }

    /// <summary>
    /// 释放非托管资源，并可选地释放托管资源。
    /// </summary>
    /// <param name="managed">
    /// 若要同时释放托管和非托管资源，则为 <c>true</c>；若仅释放非托管资源，则为 <c>false</c>。
    /// </param>
    protected override void Dispose(bool managed)
    {
        if (managed)
        {
            try
            {
                _source.Cancel();
                _connection.Subscriber.Unsubscribe(_channelName);
                _timer.Dispose();
            }
            catch
            {
                // 忽略。
            }
        }

        base.Dispose(managed);
    }

    private void Publish(byte[] message)
    {
        _connection.Subscriber.Publish(_channelName, message);
    }

    private void PublishMessage(BackplaneMessage message)
    {
        lock (_messageLock)
        {
            if (message.Action == BackplaneAction.Clear)
            {
                Interlocked.Exchange(ref _skippedMessages, _messages.Count);
                _messages.Clear();
            }

            if (_messages.Count > HARD_LIMIT)
            {
                if (!_loggedLimitWarningOnce)
                {
                    _loggedLimitWarningOnce = true;
                }
            }
            else if (!_messages.Add(message))
            {
                Interlocked.Increment(ref _skippedMessages);
            }

            SendMessages(null);
        }
    }

    private void SendMessages(object? state)
    {
        lock (_messageLock)
        {
            if (_messages.Count == 0)
            {
                return;
            }
        }

        if (Interlocked.CompareExchange(ref _sending, 1, 0) != 0)
        {
            return;
        }

        // 显式观察后台发送任务：内部异常已记录，且 finally 一定会复位 _sending，
        // 避免异常路径让 _sending 永久保持为 1、后续发送全部被跳过。
        _ = SendMessagesCoreAsync();
    }

    private async Task SendMessagesCoreAsync()
    {
        try
        {
            await Task.Delay(10).ConfigureAwait(false);

            byte[]? msgs = null;
            BackplaneMessage[]? snapshot = null;
            lock (_messageLock)
            {
                if (_messages.Count > 0)
                {
                    // 发送前快照本次要发送的集合：序列化与 Publish 之间新加入的消息
                    // 不能被发送成功后的清理一并移除，否则会永久丢失。
                    snapshot = _messages.ToArray();
                    msgs = BackplaneMessage.Serialize(snapshot);
                }
            }

            if (msgs == null || snapshot == null)
            {
                return;
            }

            try
            {
                Publish(msgs);
                Interlocked.Increment(ref SentChunks);
                lock (_messageLock)
                {
                    Interlocked.Add(ref MessagesSent, snapshot.Length);
                    _skippedMessages = 0;

                    // 仅移除本次已成功发送的条目；Publish 期间加入的新消息保留到下一轮发送。
                    _messages.ExceptWith(snapshot);

                    // 重置日志限制器，因为刚刚发送了内容
                    _loggedLimitWarningOnce = false;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex, "Error occurred sending backplane messages.");
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex, "Error occurred sending backplane messages.");
        }
        finally
        {
            Volatile.Write(ref _sending, 0);
        }
    }

    private void Subscribe()
    {
        _connection.Subscriber.Subscribe(
            _channelName,
            (_, msg) =>
            {
                try
                {
                    var messageBytes = Check.EnsureNotNull((byte[]?)msg, () => new InvalidOperationException(Resources.IDS_BACKPLANE_MESSAGE_CONTENT_REQUIRED));
                    var messages = BackplaneMessage.Deserialize(messageBytes, _identifier);

                    if (!messages.Any())
                    {
                        // 没有发往此实例的消息
                        return;
                    }

                    // 现在反序列化全部消息（惰性可枚举）
                    var fullMessages = messages.ToArray();
                    Interlocked.Add(ref MessagesReceived, fullMessages.Length);

                    foreach (var message in fullMessages)
                    {
                        switch (message.Action)
                        {
                            case BackplaneAction.Clear:
                                TriggerCleared();
                                break;

                            case BackplaneAction.ClearRegion:
                                TriggerClearedRegion(Check.EnsureNotNull(message.Region, () => new InvalidOperationException(Resources.IDS_BACKPLANE_MESSAGE_MISSING_REGION)));
                                break;

                            case BackplaneAction.Changed:
                                if (message.Key is not { } changedKey)
                                    throw new InvalidOperationException(Resources.IDS_BACKPLANE_MESSAGE_MISSING_KEY);
                                if (string.IsNullOrWhiteSpace(message.Region))
                                    TriggerChanged(changedKey, message.ChangeAction);
                                else
                                    TriggerChanged(changedKey, message.Region, message.ChangeAction);
                                break;

                            case BackplaneAction.Removed:
                                if (message.Key is not { } removedKey)
                                    throw new InvalidOperationException(Resources.IDS_BACKPLANE_MESSAGE_MISSING_KEY);
                                if (string.IsNullOrWhiteSpace(message.Region))
                                    TriggerRemoved(removedKey);
                                else
                                    TriggerRemoved(removedKey, message.Region);
                                break;

                            case BackplaneAction.RemoveByPrefix:
                                TriggerRemovedByPrefix(Check.EnsureNotNull(message.Key, () => new InvalidOperationException(Resources.IDS_BACKPLANE_MESSAGE_MISSING_KEY)));
                                break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex, "Error reading backplane message(s)");
                }
            },
            CommandFlags.FireAndForget);
    }
}
