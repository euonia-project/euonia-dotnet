using System.Collections.Concurrent;

namespace Nerosoft.Euonia.Tenancy;

/// <summary>
/// 内存租户存储，适用于测试与示例。
/// </summary>
public sealed class InMemoryTenantStore : ITenantStore
{
	private readonly ConcurrentDictionary<string, ITenantInfo> _byId = new(StringComparer.Ordinal);
	private readonly ConcurrentDictionary<string, ITenantInfo> _byIdentifier = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// 使用租户集合初始化 <see cref="InMemoryTenantStore"/> 的新实例。
	/// </summary>
	/// <param name="tenants">初始租户集合。</param>
	public InMemoryTenantStore(IEnumerable<ITenantInfo>? tenants = null)
	{
		if (tenants == null)
		{
			return;
		}

		foreach (var tenant in tenants)
		{
			Add(tenant);
		}
	}

	/// <summary>
	/// 添加或替换租户。
	/// </summary>
	/// <param name="tenant">租户信息。</param>
	public void Add(ITenantInfo tenant)
	{
		ArgumentNullException.ThrowIfNull(tenant);
		TenantIdValidator.Validate(tenant.Id);

		// 同一 Id 的租户标识可能被替换：先移除旧标识映射，避免过期 Identifier 继续命中该租户。
		if (_byId.TryGetValue(tenant.Id, out var existing)
		    && !string.IsNullOrWhiteSpace(existing.Identifier)
		    && !string.Equals(existing.Identifier, tenant.Identifier, StringComparison.OrdinalIgnoreCase))
		{
			RemoveIdentifierMapping(existing);
		}

		_byId[tenant.Id] = tenant;
		if (!string.IsNullOrWhiteSpace(tenant.Identifier))
		{
			_byIdentifier[tenant.Identifier] = tenant;
		}
	}

	/// <summary>
	/// 移除租户。
	/// </summary>
	/// <param name="tenantId">租户标识。</param>
	/// <returns>移除成功时为 <see langword="true"/>。</returns>
	public bool Remove(string tenantId)
	{
		if (!_byId.TryRemove(tenantId, out var tenant))
		{
			return false;
		}

		if (!string.IsNullOrWhiteSpace(tenant.Identifier))
		{
			RemoveIdentifierMapping(tenant);
		}

		return true;
	}

	/// <summary>
	/// 仅当标识映射仍指向指定租户时才移除；多个租户共享同一 Identifier 时，
	/// 不能因为移除其中一个而删除当前实际生效的映射。
	/// </summary>
	/// <param name="tenant">要移除映射的租户。</param>
	private void RemoveIdentifierMapping(ITenantInfo tenant)
	{
		if (string.IsNullOrWhiteSpace(tenant.Identifier))
		{
			return;
		}

		// 仅当映射仍指向该租户实例时才删除；ConcurrentDictionary 的键+值删除是原子的，
		// 避免检查与删除之间映射被共享同一 Identifier 的其他租户替换。
		if (_byIdentifier.TryGetValue(tenant.Identifier, out var mapped)
		    && ReferenceEquals(mapped, tenant))
		{
			((ICollection<KeyValuePair<string, ITenantInfo>>)_byIdentifier)
				.Remove(new KeyValuePair<string, ITenantInfo>(tenant.Identifier, tenant));
		}
	}

	/// <inheritdoc />
	public ValueTask<ITenantInfo?> FindByIdAsync(string tenantId, CancellationToken cancellationToken = default)
	{
		_byId.TryGetValue(tenantId, out var tenant);
		return ValueTask.FromResult(tenant);
	}

	/// <inheritdoc />
	public ValueTask<ITenantInfo?> FindByIdentifierAsync(string identifier, CancellationToken cancellationToken = default)
	{
		_byIdentifier.TryGetValue(identifier, out var tenant);
		return ValueTask.FromResult(tenant);
	}

	/// <inheritdoc />
	public ValueTask<IReadOnlyList<ITenantInfo>> ListAsync(CancellationToken cancellationToken = default)
	{
		return ValueTask.FromResult<IReadOnlyList<ITenantInfo>>(_byId.Values.ToArray());
	}

	/// <inheritdoc />
	public ValueTask<bool> IsActiveAsync(string tenantId, CancellationToken cancellationToken = default)
	{
		return ValueTask.FromResult(_byId.TryGetValue(tenantId, out var tenant) && tenant.Status == TenantStatus.Active);
	}
}
