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
	public async Task Get_ReturnsCopy_NotInternalBuffer()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cache = provider.GetRequiredService<IEntityCacheProvider>();
		await cache.SetAsync("key", [1, 2, 3], new EntityCacheEntryOptions(), cancellationToken);

		var first = await cache.GetAsync("key", cancellationToken);
		first![0] = 9;
		var second = await cache.GetAsync("key", cancellationToken);

		Assert.Equal(new byte[] { 1, 2, 3 }, second);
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
	public async Task Get_PinnedEntry_SurvivesCapacityCompaction()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider(options => options.MaxEntries = 1);
		var cache = provider.GetRequiredService<IEntityCacheProvider>();

		await cache.SetAsync("pinned", [1], new EntityCacheEntryOptions
		{
			Properties =
			{
				["never-evict"] = true
			}
		}, cancellationToken);
		await cache.SetAsync("regular", [2], new EntityCacheEntryOptions(), cancellationToken);

		Assert.NotNull(await cache.GetAsync("pinned", cancellationToken));
		Assert.Null(await cache.GetAsync("regular", cancellationToken));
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
