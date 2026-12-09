using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Validation;

namespace Nerosoft.Euonia.Application.Tests.Validation;

/// <summary>
/// 验证默认验证器工厂在根容器下仍能为 Scoped 依赖创建独立作用域。
/// </summary>
public class ScopedValidatorFactoryTests
{
	/// <summary>
	/// 注册为作用域/瞬态的验证器依赖 Scoped 服务时，不得被根作用域捕获或跨请求共享。
	/// </summary>
	[Fact]
	public void Create_ValidatorWithScopedDependency_UsesFreshScopePerValidation()
	{
		var services = new ServiceCollection();
		services.AddSingleton<DependencyTracker>();
		services.AddScoped<ScopedDependency>();
		services.AddValidator([typeof(ScopedModelValidator)]);

		using var provider = services.BuildServiceProvider(new ServiceProviderOptions
		{
			ValidateScopes = true,
			ValidateOnBuild = true,
		});

		var factory = provider.GetRequiredService<Nerosoft.Euonia.Validation.IValidatorFactory>();
		var model = new ScopedModel { Name = "valid" };

		factory.Create().Validate(model);
		factory.Create().Validate(model);

		var tracker = provider.GetRequiredService<DependencyTracker>();
		Assert.Equal(2, tracker.Ids.Count);
		Assert.Equal(2, tracker.Ids.Distinct().Count());
	}

	/// <summary>
	/// 记录验证器每次构造时拿到的 Scoped 依赖实例。
	/// </summary>
	private sealed class DependencyTracker
	{
		/// <summary>
		/// 获取已观察到的依赖实例标识。
		/// </summary>
		public List<Guid> Ids { get; } = [];
	}

	/// <summary>
	/// 每次作用域唯一的依赖服务。
	/// </summary>
	private sealed class ScopedDependency
	{
		/// <summary>
		/// 获取实例标识。
		/// </summary>
		public Guid Id { get; } = Guid.NewGuid();
	}

	/// <summary>
	/// 被测模型。
	/// </summary>
	private sealed class ScopedModel
	{
		/// <summary>
		/// 获取或设置名称。
		/// </summary>
		public string Name { get; set; } = string.Empty;
	}

	/// <summary>
	/// 依赖 Scoped 服务的 FluentValidation 验证器。
	/// </summary>
	private sealed class ScopedModelValidator : FluentValidation.AbstractValidator<ScopedModel>
	{
		/// <summary>
		/// 初始化验证器并记录本次解析到的 Scoped 依赖实例。
		/// </summary>
		/// <param name="dependency">当前作用域内的依赖服务。</param>
		/// <param name="tracker">实例标识收集器。</param>
		public ScopedModelValidator(ScopedDependency dependency, DependencyTracker tracker)
		{
			tracker.Ids.Add(dependency.Id);
			RuleFor(model => model.Name).NotEmpty();
		}
	}
}
