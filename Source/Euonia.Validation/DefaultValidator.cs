using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace Nerosoft.Euonia.Validation;

/// <summary>
/// 默认验证器。
/// </summary>
public class DefaultValidator : IValidator
{
	private readonly IServiceScopeFactory _scopeFactory;

	/// <summary>
	/// 初始化 <see cref="DefaultValidator"/> 类的新实例。
	/// </summary>
	/// <param name="provider">用于解析 FluentValidation 验证器的服务提供程序。</param>
	public DefaultValidator(IServiceProvider provider)
		: this(provider.GetRequiredService<IServiceScopeFactory>())
	{
	}

	/// <summary>
	/// 使用作用域工厂初始化 <see cref="DefaultValidator"/>，避免持有根服务提供程序。
	/// </summary>
	/// <param name="scopeFactory">每次验证时用于创建独立作用域的工厂。</param>
	internal DefaultValidator(IServiceScopeFactory scopeFactory)
	{
		_scopeFactory = scopeFactory;
	}

	/// <summary>
	/// 验证给定的项。
	/// </summary>
	/// <typeparam name="T">要验证的对象的类型。</typeparam>
	/// <param name="item">要验证的实例。</param>
	/// <exception cref="ValidationException">找到对应的 FluentValidation 验证器且验证失败时抛出，包含各字段的错误信息。</exception>
	public void Validate<T>(T item) where T : class
	{
		using var scope = _scopeFactory.CreateScope();
		var validator = scope.ServiceProvider.GetService<IValidator<T>>();
		var result = validator?.Validate(item);
		if (result == null)
		{
			return;
		}

		if (result.IsValid)
		{
			return;
		}

		var errors = result.Errors.Select(error => new ValidationResult(error.PropertyName, error.ErrorMessage));
		throw new ValidationException(string.Empty, errors);
	}

	/// <summary>
	/// 异步验证给定的项。
	/// </summary>
	/// <typeparam name="T">要验证的对象的类型。</typeparam>
	/// <param name="item">要验证的实例。</param>
	/// <returns>表示异步验证过程的任务。</returns>
	/// <exception cref="ValidationException">找到对应的 FluentValidation 验证器且验证失败时抛出，包含各字段的错误信息。</exception>
	public async Task ValidateAsync<T>(T item) where T : class
	{
		using var scope = _scopeFactory.CreateScope();
		var validator = scope.ServiceProvider.GetService<IValidator<T>>();

		if (validator == null)
		{
			return;
		}

		// 直接 await，避免 ContinueWith + Result 把原始异常包成 AggregateException。
		var result = await validator.ValidateAsync(item).ConfigureAwait(false);
		if (result.IsValid)
		{
			return;
		}

		var errors = result.Errors.Select(error => new ValidationResult(error.PropertyName, error.ErrorMessage));
		throw new ValidationException(string.Empty, errors);
	}
}