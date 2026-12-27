using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Modularity;

namespace System;

/// <summary>
/// <see cref="ILazyServiceProvider"/> 的实现。
/// </summary>
/// <remarks>
/// 服务实例在首次访问时解析，并按服务标识（服务类型及可选服务键）缓存，后续请求返回同一实例。
/// 缓存使用 <see cref="LazyThreadSafetyMode.ExecutionAndPublication"/>，保证并发访问只创建一次实例。
/// </remarks>
public partial class LazyServiceProvider : ILazyServiceProvider
{
    /// <summary>
    /// 解析方式：同一服务类型在不同重载下的语义不同（普通解析 / 带默认值 / 自定义工厂 / 键化），
    /// 必须参与缓存键，否则先调用的重载会污染后续重载的结果。
    /// </summary>
    private enum ResolutionMode
    {
        Service,
        KeyedService,
        Fallback,
        KeyedFallback,
        Factory,
        KeyedFactory
    }

    private readonly ConcurrentDictionary<(ServiceIdentifier Identifier, ResolutionMode Mode), Lazy<object?>> _cachedServices = new();

    /// <summary>
    /// 获取服务提供程序实例。
    /// </summary>
    private IServiceProvider ServiceProvider { get; }

    /// <summary>
    /// 初始化 <see cref="LazyServiceProvider"/> 类的新实例。
    /// </summary>
    /// <param name="serviceProvider">用于解析服务的服务提供程序。</param>
    /// <exception cref="ArgumentNullException">当 <paramref name="serviceProvider"/> 为 <see langword="null"/> 时抛出。</exception>
    public LazyServiceProvider(IServiceProvider serviceProvider)
    {
        ServiceProvider = Check.EnsureNotNull(serviceProvider, nameof(serviceProvider));
    }

    /// <inheritdoc />
    public virtual T GetRequiredService<T>() => (T)GetRequiredService(typeof(T));

    /// <inheritdoc />
    public virtual object GetRequiredService(Type serviceType)
    {
        Check.EnsureNotNull(serviceType, nameof(serviceType));

        return Check.EnsureNotNull(Resolve(
            new ServiceIdentifier(serviceType),
            ResolutionMode.Service,
            () => ServiceProvider.GetRequiredService(serviceType)), () => new InvalidOperationException($"无法解析必需服务 {serviceType}。"));
    }

    /// <inheritdoc />
    public virtual T? GetService<T>() => (T?)GetService(typeof(T));

    /// <inheritdoc />
    public virtual object? GetService(Type serviceType)
    {
        Check.EnsureNotNull(serviceType, nameof(serviceType));

        return Resolve(
            new ServiceIdentifier(serviceType),
            ResolutionMode.Service,
            () => ServiceProvider.GetService(serviceType));
    }

    /// <inheritdoc />
    public virtual T GetService<T>(T defaultValue) => (T)GetService(typeof(T), Check.EnsureNotNull((object?)defaultValue, nameof(defaultValue)));

    /// <inheritdoc />
    public virtual object GetService(Type serviceType, object defaultValue)
    {
        Check.EnsureNotNull(serviceType, nameof(serviceType));

        return Resolve(
            new ServiceIdentifier(serviceType),
            ResolutionMode.Fallback,
            () => ServiceProvider.GetService(serviceType) ?? defaultValue) ?? defaultValue;
    }

    /// <inheritdoc />
    public virtual T GetService<T>(Func<IServiceProvider, object> factory) => (T)GetService(typeof(T), factory);

    /// <inheritdoc />
    public virtual object GetService(Type serviceType, Func<IServiceProvider, object> factory)
    {
        Check.EnsureNotNull(serviceType, nameof(serviceType));
        Check.EnsureNotNull(factory, nameof(factory));

        return Check.EnsureNotNull(Resolve(
            new ServiceIdentifier(serviceType),
            ResolutionMode.Factory,
            () => factory(ServiceProvider)), () => new InvalidOperationException($"服务工厂为 {serviceType} 返回了 null。"));
    }

    private object? Resolve(ServiceIdentifier identifier, ResolutionMode mode, Func<object?> factory)
    {
        var key = (identifier, mode);
        var lazy = _cachedServices.GetOrAdd(
            key,
            _ => new Lazy<object?>(factory, LazyThreadSafetyMode.ExecutionAndPublication));

        try
        {
            var value = lazy.Value;
            if (value is null)
            {
                // 不缓存 null：否则一次“未注册”的探测会让后续 GetRequiredService 永远拿到 null。
                _cachedServices.TryRemove(new KeyValuePair<(ServiceIdentifier, ResolutionMode), Lazy<object?>>(key, lazy));
            }

            return value;
        }
        catch
        {
            // 不缓存失败的解析：Lazy 会永久保留异常，一次瞬时故障会让该服务在提供程序生命周期内不可用。
            _cachedServices.TryRemove(new KeyValuePair<(ServiceIdentifier, ResolutionMode), Lazy<object?>>(key, lazy));
            throw;
        }
    }
}
