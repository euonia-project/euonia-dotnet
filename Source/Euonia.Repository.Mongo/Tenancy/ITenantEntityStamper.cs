namespace Nerosoft.Euonia.Repository.Mongo;

/// <summary>
/// 由租户感知的 Mongo 上下文实现，供写入路径在序列化前校验并打标租户。
/// </summary>
internal interface ITenantEntityStamper
{
	/// <summary>
	/// 校验实体租户并写入当前租户标识；实体不是租户实体时不做处理。
	/// </summary>
	/// <param name="entity">待写入实体。</param>
	/// <exception cref="Nerosoft.Euonia.Tenancy.TenantRequiredException">缺少租户时抛出。</exception>
	/// <exception cref="Nerosoft.Euonia.Tenancy.CrossTenantOperationException">实体租户与当前作用域不一致时抛出。</exception>
	void StampTenant(object entity);
}
