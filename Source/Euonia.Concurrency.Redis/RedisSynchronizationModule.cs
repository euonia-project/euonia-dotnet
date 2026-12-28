using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nerosoft.Euonia.Modularity;
using StackExchange.Redis;

namespace Nerosoft.Euonia.Concurrency.Redis;

/// <summary>
/// Redis 同步模块，从配置读取连接串与超时参数，并注册 <see cref="RedisSynchronizationFactory"/> 单例。
/// </summary>
internal class RedisSynchronizationModule : ModuleContextBase
{
    /// <inheritdoc />
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.TryAddSingleton(provider =>
        {
            var configuration = provider.GetRequiredService<IConfiguration>();
            var connectionString = Check.EnsureNotNull(
                configuration.GetValue<string>("RedisSynchronization:ConnectionString"),
                () => new InvalidOperationException(Resources.IDS_CONNECTION_STRING_NOT_CONFIGURED));
            var connection = ConnectionMultiplexer.Connect(connectionString);
            var database = configuration.GetValue("RedisSynchronization:Database", -1);
            var expiry = configuration.GetValue<TimeSpan?>("RedisSynchronization:Expiry");
            var cadence = configuration.GetValue<TimeSpan?>("RedisSynchronization:ExtensionCadence");
            var validityTime = configuration.GetValue<TimeSpan?>("RedisSynchronization:MinValidityTime");
            var minTimeout = configuration.GetValue("RedisSynchronization:MinBusyWaitSleepTime", TimeSpan.FromMilliseconds(10));
            var maxTimeout = configuration.GetValue("RedisSynchronization:MaxBusyWaitSleepTime", TimeSpan.FromSeconds(0.8));

            return new RedisSynchronizationFactory(connection.GetDatabase(database), builder =>
            {
                if (expiry is { } expiryValue) builder.Expiry(expiryValue);
                if (cadence is { } cadenceValue) builder.ExtensionCadence(cadenceValue);
                if (validityTime is { } validityValue) builder.MinValidityTime(validityValue);
                builder.BusyWaitSleepTime(minTimeout, maxTimeout);
            });
        });
    }
}

/// <summary>
/// <see cref="RedisLockModule"/> 类包含用于配置 Redis 锁的方法。
/// </summary>
[DependsOn(typeof(RedisSynchronizationModule))]
public class RedisLockModule : ModuleContextBase
{
    /// <inheritdoc />
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.AddSingleton<ILockFactory>(provider => provider.GetRequiredService<RedisSynchronizationFactory>());
    }
}

/// <summary>
/// <see cref="RedisSemaphoreModule"/> 类包含用于配置 Redis 信号量的方法。
/// </summary>
[DependsOn(typeof(RedisSynchronizationModule))]
public class RedisSemaphoreModule : ModuleContextBase
{
    /// <inheritdoc />
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.AddSingleton<ISemaphoreFactory>(provider => provider.GetRequiredService<RedisSynchronizationFactory>());
    }
}