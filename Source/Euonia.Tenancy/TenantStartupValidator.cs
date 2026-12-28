using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Nerosoft.Euonia.Tenancy;

/// <summary>
/// 启动期校验多租户配置；失败时快速终止宿主。
/// </summary>
/// <remarks>
/// 只做可静态判定的检查；租户模型扫描由 EF 适配层在首次创建上下文时完成。
/// </remarks>
public sealed class TenantStartupValidator : IHostedService
{
	private readonly IServiceProvider _services;
	private readonly IOptions<MultiTenancyOptions> _options;

	/// <summary>
	/// 初始化 <see cref="TenantStartupValidator"/> 的新实例。
	/// </summary>
	/// <param name="services">服务提供程序。</param>
	/// <param name="options">多租户选项。</param>
	public TenantStartupValidator(IServiceProvider services, IOptions<MultiTenancyOptions> options)
	{
		_services = services;
		_options = options;
	}

	/// <inheritdoc />
	public Task StartAsync(CancellationToken cancellationToken)
	{
		var options = _options.Value;
		if (!options.Enabled)
		{
			return Task.CompletedTask;
		}

		if (_services.GetService<ITenantStore>() == null)
		{
			throw new ConfigurationException(
				Resources.IDS_TENANT_STORE_NOT_REGISTERED);
		}

		if (!string.IsNullOrWhiteSpace(options.DefaultTenantId)
		    && !TenantIdValidator.IsValidIdentifier(options.DefaultTenantId))
		{
			throw new ConfigurationException(Resources.IDS_DEFAULT_TENANT_ID_NOT_VALID);
		}

		if (options.CrossTenantRoles.Any(string.IsNullOrWhiteSpace))
		{
			throw new ConfigurationException(Resources.IDS_CROSS_TENANT_ROLE_EMPTY);
		}

		if (options.DefaultIsolation == TenantIsolation.DatabasePerTenant
		    && string.IsNullOrWhiteSpace(options.ConnectionStringTemplate))
		{
			throw new ConfigurationException(
				Resources.IDS_DATABASE_PER_TENANT_CONNECTION_REQUIRED);
		}

		return Task.CompletedTask;
	}

	/// <inheritdoc />
	public Task StopAsync(CancellationToken cancellationToken)
	{
		return Task.CompletedTask;
	}
}
