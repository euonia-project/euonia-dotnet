using Microsoft.Extensions.DependencyInjection;

namespace Nerosoft.Euonia.Validation;

/// <summary>
/// 默认验证器工厂。
/// </summary>
public class DefaultValidatorFactory : IValidatorFactory
{
    private readonly IServiceScopeFactory _scopeFactory;

    /// <summary>
    /// 初始化 <see cref="DefaultValidatorFactory"/> 类的新实例。
    /// </summary>
    /// <param name="serviceProvider">用于取得作用域工厂的服务提供程序；工厂本身不持有根容器。</param>
    public DefaultValidatorFactory(IServiceProvider serviceProvider)
    {
        _scopeFactory = serviceProvider.GetRequiredService<IServiceScopeFactory>();
    }

    /// <summary>
    /// 创建新的验证器。
    /// </summary>
    /// <returns>新的 <see cref="IValidator"/> 实例。</returns>
    public IValidator Create()
    {
        return new DefaultValidator(_scopeFactory);
    }
}