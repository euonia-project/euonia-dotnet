using System.Collections.Concurrent;

namespace System;

/// <summary>
/// 任意类的单例设计模式实现。
/// </summary>
/// <typeparam name="T">单例类型。</typeparam>
public class Singleton<T> where T : class
{
    private static readonly ConcurrentDictionary<Type, Lazy<T>> _container = new();

    /// <summary>
    /// 获取或设置单例实例。
    /// </summary>
    /// <exception cref="InvalidOperationException">尚未设置实例时（getter）抛出。</exception>
    public static T Instance
    {
        get => Check.EnsureNotNull(_container.TryGetValue(typeof(T), out var lazy) ? lazy.Value : null, () => new InvalidOperationException(string.Format(Nerosoft.Euonia.Core.Properties.Resources.IDS_SINGLETON_INSTANCE_NOT_SET, typeof(T))));
        set => _container[typeof(T)] = new Lazy<T>(() => value);
    }

    /// <summary>
    /// 获取指定类型 <typeparamref name="T"/> 的单例实例。
    /// </summary>
    /// <param name="factory">如果实例不存在，则用于创建新实例的工厂函数。</param>
    /// <returns>类型 <typeparamref name="T"/> 的单例实例。</returns>
    /// <remarks>工厂最多执行一次：并发调用者共享同一个 <see cref="Lazy{T}"/>。</remarks>
    public static T Get(Func<T> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return _container.GetOrAdd(typeof(T), _ => new Lazy<T>(factory, LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }
}