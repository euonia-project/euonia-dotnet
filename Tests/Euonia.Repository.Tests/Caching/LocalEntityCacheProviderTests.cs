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
	public async Task Get_WithSlidingExpiration_RefreshesOnAccess()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cache = provider.GetRequiredService<IEntityCacheProvider>();
		await cache.SetAsync("key", [1], new EntityCacheEntryOptions
		{
			SlidingExpiration = TimeSpan.FromSeconds(1)
		}, cancellationToken);

		await Task.Delay(TimeSpan.FromMilliseconds(300), cancellationToken);
		Assert.NotNull(await cache.GetAsync("key", cancellationToken));

		await Task.Delay(TimeSpan.FromMilliseconds(300), cancellationToken);
		Assert.NotNull(await cache.GetAsync("key", cancellationToken));

		await Task.Delay(TimeSpan.FromMilliseconds(1500), cancellationToken);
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
	public async Task Set_WhenCapacityExceededWithFifo_EvictsOldestWritten()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider(options =>
		{
			options.MaxEntries = 10;
			options.EvictionPolicy = "FIFO";
		});
		var cache = provider.GetRequiredService<IEntityCacheProvider>();

		for (var index = 0; index < 10; index++)
		{
			await cache.SetAsync($"key-{index}", [1], new EntityCacheEntryOptions(), cancellationToken);
		}

		// FIFO 忽略访问时间：key-0 虽刚被访问，仍因最早写入而被淘汰。
		Assert.NotNull(await cache.GetAsync("key-0", cancellationToken));

		await cache.SetAsync("key-10", [1], new EntityCacheEntryOptions(), cancellationToken);

		Assert.Null(await cache.GetAsync("key-0", cancellationToken));
		Assert.NotNull(await cache.GetAsync("key-10", cancellationToken));
	}

	[Fact]
	public async Task Set_WithUnlimitedCapacity_KeepsAllEntries()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider(options => options.MaxEntries = 0);
		var cache = provider.GetRequiredService<IEntityCacheProvider>();

		for (var index = 0; index < 20; index++)
		{
			await cache.SetAsync($"key-{index}", [1], new EntityCacheEntryOptions(), cancellationToken);
		}

		for (var index = 0; index < 20; index++)
		{
			Assert.NotNull(await cache.GetAsync($"key-{index}", cancellationToken));
		}
	}

	[Fact]
	public async Task Set_WithInvalidCompactionRatio_StillWorks()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider(options =>
		{
			options.MaxEntries = 5;
			options.CompactionRatio = 2;
		});
		var cache = provider.GetRequiredService<IEntityCacheProvider>();

		for (var index = 0; index < 10; index++)
		{
			await cache.SetAsync($"key-{index}", [1], new EntityCacheEntryOptions(), cancellationToken);
		}

		Assert.NotNull(await cache.GetAsync("key-9", cancellationToken));
	}

	[Fact]
	public async Task Set_WithNonPositiveAbsoluteExpiration_DoesNotCreateImmortalEntry()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cache = provider.GetRequiredService<IEntityCacheProvider>();

		await cache.SetAsync("zero", [1], new EntityCacheEntryOptions
		{
			AbsoluteExpirationRelativeToNow = TimeSpan.Zero
		}, cancellationToken);
		await cache.SetAsync("negative", [1], new EntityCacheEntryOptions
		{
			AbsoluteExpirationRelativeToNow = TimeSpan.FromMilliseconds(-1)
		}, cancellationToken);

		Assert.Null(await cache.GetAsync("zero", cancellationToken));
		Assert.Null(await cache.GetAsync("negative", cancellationToken));
	}

	[Fact]
	public async Task Get_WithAbsoluteAndSlidingExpiration_ExpiresAtAbsolute()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cache = provider.GetRequiredService<IEntityCacheProvider>();
		await cache.SetAsync("key", [1], new EntityCacheEntryOptions
		{
			AbsoluteExpirationRelativeToNow = TimeSpan.FromMilliseconds(200),
			SlidingExpiration = TimeSpan.FromSeconds(10)
		}, cancellationToken);

		Assert.NotNull(await cache.GetAsync("key", cancellationToken));

		await Task.Delay(TimeSpan.FromMilliseconds(600), cancellationToken);

		Assert.Null(await cache.GetAsync("key", cancellationToken));
	}

	[Fact]
	public void ParallelOperations_DoNotThrow()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider(options => options.MaxEntries = 32);
		var cache = provider.GetRequiredService<IEntityCacheProvider>();
		var errors = new System.Collections.Concurrent.ConcurrentBag<Exception>();

		Parallel.For(0, 5000, index =>
		{
			try
			{
				switch (index % 3)
				{
					case 0:
						cache.Set($"key-{index % 100}", [1], new EntityCacheEntryOptions(), cancellationToken);
						break;
					case 1:
						_ = cache.Get($"key-{index % 100}", cancellationToken);
						break;
					default:
						cache.Remove($"key-{index % 100}", cancellationToken);
						break;
				}
			}
			catch (Exception exception)
			{
				errors.Add(exception);
			}
		});

		Assert.Empty(errors);
	}

	[Fact]
	public void SyncApi_SetGetRemove_RoundTrips()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cache = provider.GetRequiredService<IEntityCacheProvider>();

		cache.Set("key", [1, 2], new EntityCacheEntryOptions(), cancellationToken);
		Assert.Equal(new byte[] { 1, 2 }, cache.Get("key", cancellationToken));

		cache.Remove("key", cancellationToken);
		Assert.Null(cache.Get("key", cancellationToken));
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

#pragma warning disable xUnit1051 // 取消令牌必须是已取消的令牌，不能使用测试令牌。
		Assert.Throws<OperationCanceledException>(() => cache.Get("key", source.Token));
#pragma warning restore xUnit1051
	}

	[Fact]
	public void Set_WithCanceledToken_Throws()
	{
		using var provider = CreateProvider();
		var cache = provider.GetRequiredService<IEntityCacheProvider>();
		using var source = new CancellationTokenSource();
		source.Cancel();

#pragma warning disable xUnit1051 // 取消令牌必须是已取消的令牌，不能使用测试令牌。
		Assert.Throws<OperationCanceledException>(() => cache.Set("key", [1], new EntityCacheEntryOptions(), source.Token));
#pragma warning restore xUnit1051
	}

	[Fact]
	public void Remove_WithCanceledToken_Throws()
	{
		using var provider = CreateProvider();
		var cache = provider.GetRequiredService<IEntityCacheProvider>();
		using var source = new CancellationTokenSource();
		source.Cancel();

#pragma warning disable xUnit1051 // 取消令牌必须是已取消的令牌，不能使用测试令牌。
		Assert.Throws<OperationCanceledException>(() => cache.Remove("key", source.Token));
#pragma warning restore xUnit1051
	}

	[Fact]
	public void Set_WithNullValue_Throws()
	{
		using var provider = CreateProvider();
		var cache = provider.GetRequiredService<IEntityCacheProvider>();

		Assert.Throws<ArgumentNullException>(() => cache.Set("key", null!, new EntityCacheEntryOptions(), TestContext.Current.CancellationToken));
	}

	[Fact]
	public void Get_WithWhitespaceKey_Throws()
	{
		using var provider = CreateProvider();
		var cache = provider.GetRequiredService<IEntityCacheProvider>();

		Assert.Throws<ArgumentException>(() => cache.Get(" ", TestContext.Current.CancellationToken));
	}
}
