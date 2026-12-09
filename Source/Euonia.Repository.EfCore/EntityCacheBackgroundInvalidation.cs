namespace Nerosoft.Euonia.Repository.EfCore;

/// <summary>
/// 在同步拦截器路径中安全地调度缓存失效，避免阻塞同步 API。
/// </summary>
internal static class EntityCacheBackgroundInvalidation
{
	public static void Queue(Func<Task> operation)
	{
		_ = Task.Run(async () =>
		{
			try
			{
				await operation().ConfigureAwait(false);
			}
			catch
			{
				// 后台失效失败不应影响业务；缓存会由 TTL/后续失效兜底。
			}
		});
	}
}
