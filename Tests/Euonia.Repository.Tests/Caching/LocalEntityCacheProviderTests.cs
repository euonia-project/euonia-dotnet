using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Repository;

namespace Nerosoft.Euonia.Repository.Tests.Caching;

public class LocalEntityCacheProviderTests
{
	private static ServiceProvider CreateProvider(Action<LocalEntityCacheOptions>? configure = null)
	{
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddLocalEntityCache(memoryConfigure: configure);
		return services.BuildServiceProvider();
	}

	[Fact]
	public async Task Get_AfterAbsoluteExpiration_ReturnsNull()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cache = provider.GetRequiredService<IEntityCacheProvider>();
		await cache.SetAsync("key", [1], new EntityCacheEntryOptions
		{
			AbsoluteExpirationRelativeToNow = TimeSpan.FromMilliseconds(200)
		}, cancellationToken);

		Assert.NotNull(await cache.GetAsync("key", cancellationToken));

		await Task.Delay(TimeSpan.FromMilliseconds(600), cancellationToken);

		Assert.Null(await cache.GetAsync("key", cancellationToken));
	}

	[Fact]
	public async Task Set_WhenCapacityExceeded_EvictsLeastRecentlyUsed()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider(options => options.MaxEntries = 10);
		var cache = provider.GetRequiredService<IEntityCacheProvider>();

		for (var index = 0; index < 10; index++)
		{
			await cache.SetAsync($"key-{index}", [1], new EntityCacheEntryOptions(), cancellationToken);
		}

		// 刷新 key-0，使其成为最近使用项。
		Assert.NotNull(await cache.GetAsync("key-0", cancellationToken));

		await cache.SetAsync("key-10", [1], new EntityCacheEntryOptions(), cancellationToken);

		Assert.NotNull(await cache.GetAsync("key-0", cancellationToken));
		Assert.NotNull(await cache.GetAsync("key-10", cancellationToken));
		Assert.Null(await cache.GetAsync("key-1", cancellationToken));
	}

	[Fact]
	public async Task Remove_DeletesEntry()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cache = provider.GetRequiredService<IEntityCacheProvider>();
		await cache.SetAsync("key", [1], new EntityCacheEntryOptions(), cancellationToken);

		await cache.RemoveAsync("key", cancellationToken);

		Assert.Null(await cache.GetAsync("key", cancellationToken));
	}

	[Fact]
	public void Get_WithCanceledToken_Throws()
	{
		using var provider = CreateProvider();
		var cache = provider.GetRequiredService<IEntityCacheProvider>();
		using var source = new CancellationTokenSource();
		source.Cancel();

		Assert.Throws<OperationCanceledException>(() => cache.Get("key", source.Token));
	}
}
