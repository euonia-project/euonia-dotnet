using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Modularity;

namespace System;

/// <summary>
/// 延迟解析的服务提供程序；此分部类提供按服务键解析服务的成员。
/// </summary>
public partial class LazyServiceProvider
{
    /// <inheritdoc />
    public virtual T? GetKeyedService<T>(object serviceKey) => (T?)GetKeyedService(typeof(T), serviceKey);

    /// <inheritdoc />
    public virtual object? GetKeyedService(Type serviceType, object serviceKey)
    {
        Check.EnsureNotNull(serviceType, nameof(serviceType));

        return Resolve(
            new ServiceIdentifier(serviceKey, serviceType),
            ResolutionMode.KeyedService,
            () => ServiceProvider.GetKeyedService(serviceType, serviceKey));
    }

    /// <inheritdoc />
    public virtual T GetRequiredKeyedService<T>(object serviceKey) => (T)GetRequiredKeyedService(typeof(T), serviceKey);

    /// <inheritdoc />
    public virtual object GetRequiredKeyedService(Type serviceType, object serviceKey)
    {
        Check.EnsureNotNull(serviceType, nameof(serviceType));

        return Check.EnsureNotNull(Resolve(
            new ServiceIdentifier(serviceKey, serviceType),
            ResolutionMode.KeyedService,
            () => ServiceProvider.GetRequiredKeyedService(serviceType, serviceKey)), () => new InvalidOperationException($"无法解析必需键化服务 {serviceType}。"));
    }

    /// <inheritdoc />
    public virtual T GetKeyedService<T>(object serviceKey, T defaultValue)
    {
        return (T)GetKeyedService(typeof(T), serviceKey, Check.EnsureNotNull((object?)defaultValue, nameof(defaultValue)));
    }

    /// <inheritdoc />
    public virtual T GetKeyedService<T>(object serviceKey, Func<IServiceProvider, T> factory)
    {
        Check.EnsureNotNull(factory, nameof(factory));

        return (T)GetKeyedService(
            typeof(T),
            serviceKey,
            provider => Check.EnsureNotNull(
                (object?)factory(provider),
                () => new InvalidOperationException("键化服务工厂返回了 null。")));
    }

    /// <inheritdoc />
    public virtual object GetKeyedService(Type serviceType, object serviceKey, Func<IServiceProvider, object> factory)
    {
        Check.EnsureNotNull(serviceType, nameof(serviceType));
        Check.EnsureNotNull(factory, nameof(factory));

        return Check.EnsureNotNull(Resolve(
            new ServiceIdentifier(serviceKey, serviceType),
            ResolutionMode.KeyedFactory,
            () => factory(ServiceProvider)), () => new InvalidOperationException($"键化服务工厂为 {serviceType} 返回了 null。"));
    }

    /// <inheritdoc />
    public virtual object GetKeyedService(Type serviceType, object serviceKey, object defaultValue)
    {
        Check.EnsureNotNull(serviceType, nameof(serviceType));

        return Resolve(
            new ServiceIdentifier(serviceKey, serviceType),
            ResolutionMode.KeyedFallback,
            () => ServiceProvider.GetKeyedService(serviceType, serviceKey) ?? defaultValue) ?? defaultValue;
    }
}
