using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nerosoft.Euonia.Modularity;
using Nerosoft.Euonia.Tenancy;

namespace Nerosoft.Euonia.Hosting;

/// <summary>
/// 解析、校验并安装租户作用域。
/// </summary>
internal sealed class TenancyMiddleware
{
	private readonly RequestDelegate _next;

	public TenancyMiddleware(RequestDelegate next)
	{
		_next = next;
	}

	public async Task InvokeAsync(
		HttpContext context,
		ITenantResolver resolver,
		ITenantAccessValidator validator,
		ITenantScopeFactory scopeFactory,
		IRequestContextAccessor requestContextAccessor,
		IOptionsMonitor<MultiTenancyOptions> optionsAccessor,
		ILogger<TenancyMiddleware> logger)
	{
		var options = optionsAccessor.CurrentValue;

		if (IsExcluded(context, options))
		{
			await _next(context);
			return;
		}

		// 携带了非法租户头却按“无租户”继续会绕过隔离，必须显式拒绝。
		var rawHeaderValues = context.Request.Headers[options.HeaderName]
		                             .Where(value => !string.IsNullOrWhiteSpace(value))
		                             .Distinct(StringComparer.Ordinal)
		                             .ToArray();
		var rawHeader = rawHeaderValues.FirstOrDefault();
		if (rawHeaderValues.Length > 1)
		{
			context.Items[TenantHttpKeys.Failure] = TenantFailureCodes.Conflict;
			await TenantErrorWriter.WriteAsync(context, StatusCodes.Status400BadRequest, TenantFailureCodes.Conflict, Resources.IDS_TENANT_HEADER_CONFLICT);
			return;
		}

		if (!string.IsNullOrEmpty(rawHeader) && !TenantIdValidator.IsValid(rawHeader))
		{
			context.Items[TenantHttpKeys.Failure] = TenantFailureCodes.Invalid;
			await TenantErrorWriter.WriteAsync(context, StatusCodes.Status400BadRequest, TenantFailureCodes.Invalid, Resources.IDS_TENANT_IDENTIFIER_INVALID);
			return;
		}

		var resolveContext = TenantResolveContextFactory.FromHttpContext(context, options);
		var result = await resolver.ResolveAsync(resolveContext, context.RequestAborted);

		if (!result.Succeeded)
		{
			// 可选租户：没有候选值时继续，不安装租户作用域。
			if (result.FailureCode == null && !options.RequireTenant)
			{
				await _next(context);
				return;
			}

			await WriteFailureAsync(context, result, options, logger);
			return;
		}

		var tenant = result.Tenant;
		if (!await validator.CanAccessAsync(context.User, tenant, context.RequestAborted))
		{
			context.Items[TenantHttpKeys.Failure] = TenantFailureCodes.Forbidden;
			context.Items[TenantHttpKeys.Candidates] = result.Candidates;
			await TenantErrorWriter.WriteAsync(context, options.ExposeTenantExistence ? StatusCodes.Status403Forbidden : StatusCodes.Status404NotFound, TenantFailureCodes.Forbidden, Resources.IDS_TENANT_ACCESS_DENIED);
			return;
		}

		ITenantScope scope;
		try
		{
			scope = scopeFactory.Begin(tenant);
		}
		catch (TenantScopeConflictException)
		{
			// 外层已存在不同租户作用域（例如消息管道内再走 HTTP）：映射为冲突而不是 500。
			context.Items[TenantHttpKeys.Failure] = TenantFailureCodes.Conflict;
			await TenantErrorWriter.WriteAsync(context, StatusCodes.Status409Conflict, TenantFailureCodes.Conflict, Resources.IDS_TENANT_SCOPE_CONFLICT);
			return;
		}

		using var _ = scope;
		context.Items[TenantHttpKeys.Context] = scope.Context;
		context.Items[TenantHttpKeys.Candidates] = result.Candidates;

		var requestContext = requestContextAccessor.Context;
		if (requestContext != null)
		{
			requestContext.TenantId = tenant.Id;
		}

		if (options.EmitResponseHeader)
		{
			context.Response.Headers[options.HeaderName] = tenant.Id;
		}

		await _next(context);
	}

	private static bool IsExcluded(HttpContext context, MultiTenancyOptions options)
	{
		var path = context.Request.Path.Value ?? string.Empty;
		foreach (var excluded in options.ExcludedPaths)
		{
			if (string.IsNullOrWhiteSpace(excluded))
			{
				continue;
			}

			// 规范化尾斜杠后按路径段边界匹配：/api 不应排除 /apix 或 /api-docs。
			var normalized = excluded.TrimEnd('/');
			if (normalized.Length == 0)
			{
				normalized = "/";
			}

			if (path.Equals(normalized, StringComparison.OrdinalIgnoreCase)
			    || path.StartsWith(normalized + "/", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}

		return false;
	}

	private static Task WriteFailureAsync(HttpContext context, TenantResolutionResult result, MultiTenancyOptions options, ILogger logger)
	{
		context.Items[TenantHttpKeys.Failure] = result.FailureCode;
		context.Items[TenantHttpKeys.Candidates] = result.Candidates;

		var (status, message) = result.FailureCode switch
		{
			TenantFailureCodes.Required => (StatusCodes.Status400BadRequest, Resources.IDS_TENANT_REQUIRED),
			TenantFailureCodes.Invalid => (StatusCodes.Status400BadRequest, Resources.IDS_TENANT_IDENTIFIER_INVALID),
			TenantFailureCodes.Conflict => (StatusCodes.Status400BadRequest, Resources.IDS_TENANT_RESOLUTION_CONFLICT),
			TenantFailureCodes.NotFound => (StatusCodes.Status404NotFound, Resources.IDS_TENANT_NOT_FOUND),
			TenantFailureCodes.Suspended or TenantFailureCodes.Archived => options.ExposeTenantExistence
				? (StatusCodes.Status403Forbidden, Resources.IDS_TENANT_NOT_ACTIVE)
				: (StatusCodes.Status404NotFound, Resources.IDS_TENANT_NOT_FOUND),
			TenantFailureCodes.Forbidden => options.ExposeTenantExistence
				? (StatusCodes.Status403Forbidden, Resources.IDS_TENANT_ACCESS_DENIED)
				: (StatusCodes.Status404NotFound, Resources.IDS_TENANT_NOT_FOUND),
			TenantFailureCodes.StoreUnavailable => (StatusCodes.Status503ServiceUnavailable, Resources.IDS_TENANT_STORE_UNAVAILABLE),
			_ => (StatusCodes.Status400BadRequest, Resources.IDS_TENANT_UNRESOLVED),
		};

		logger.LogDebug("Tenant resolution failed with {FailureCode} for {Path}.", result.FailureCode, context.Request.Path);

		return TenantErrorWriter.WriteAsync(context, status, result.FailureCode ?? TenantFailureCodes.Required, message);
	}
}
