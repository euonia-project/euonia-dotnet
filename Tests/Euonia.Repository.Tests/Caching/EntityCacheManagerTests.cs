using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Repository;

namespace Nerosoft.Euonia.Repository.Tests.Caching;

public class EntityCacheManagerTests
{
	private static ServiceProvider CreateProvider(Action<EntityCacheOptions>? configure = null)
	{
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddLocalEntityCache(options =>
		{
			options.KeyPrefix = "test:";
			options.QueryCacheScope = _ => "test-scope";
			configure?.Invoke(options);
		});

		return services.BuildServiceProvider();
	}

	[Fact]
	public void IsEnabledFor_MarkerEntity_ReturnsTrue()
	{
		using var provider = CreateProvider();

		Assert.True(provider.GetRequiredService<IEntityCacheManager>().IsEnabledFor<MarkedEntity>());
	}

	[Fact]
	public void IsEnabledFor_PartialEntityPolicy_DoesNotDisableEntity()
	{
		using var provider = CreateProvider(options =>
		{
			options.EntityPolicies[typeof(MarkedEntity)] = new EntityCachePolicyOverride
			{
				AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1)
			};
		});

		Assert.True(provider.GetRequiredService<IEntityCacheManager>().IsEnabledFor<MarkedEntity>());
	}

	[Fact]
	public void IsEnabledFor_FilterFalseWithPartialPolicy_RemainsDisabled()
	{
		using var provider = CreateProvider(options =>
		{
			options.EntityFilter = type => type == typeof(PlainEntity) ? false : null;
			options.EntityPolicies[typeof(PlainEntity)] = new EntityCachePolicyOverride
			{
				AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1)
			};
		});

		Assert.False(provider.GetRequiredService<IEntityCacheManager>().IsEnabledFor<PlainEntity>());
	}

	[Fact]
	public void IsEnabledFor_DisabledAttribute_OverridesFilterTrue()
	{
		using var provider = CreateProvider(options =>
		{
			options.EntityFilter = _ => true;
		});

		Assert.False(provider.GetRequiredService<IEntityCacheManager>().IsEnabledFor<DisabledByAttribute>());
	}

	[Fact]
	public void IsEnabledFor_EnabledAttribute_OverridesFilterFalse()
	{
		using var provider = CreateProvider(options =>
		{
			options.EntityFilter = _ => false;
		});

		Assert.True(provider.GetRequiredService<IEntityCacheManager>().IsEnabledFor<EnabledByAttribute>());
	}

	[Fact]
	public void IsEnabledFor_GlobalDisabled_ReturnsFalse()
	{
		using var provider = CreateProvider(options => options.Enabled = false);

		Assert.False(provider.GetRequiredService<IEntityCacheManager>().IsEnabledFor<MarkedEntity>());
	}

	[Fact]
	public async Task GetAsync_AfterSetWithCurrentVersion_ReturnsEntity()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var id = Guid.NewGuid();

		var version = await cacheManager.GetEntityVersionAsync(typeof(MarkedEntity), cancellationToken);
		Assert.NotNull(version);

		await cacheManager.SetAsync(id, new MarkedEntity { Id = id, Name = "cached" }, version!, cancellationToken);

		var loaded = await cacheManager.GetAsync<MarkedEntity, Guid>(id, cancellationToken);

		Assert.NotNull(loaded);
		Assert.Equal(id, loaded!.Id);
		Assert.Equal("cached", loaded.Name);
	}

	[Fact]
	public async Task GetAsync_AfterInvalidate_ReturnsNull()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var id = Guid.NewGuid();
		var version = await cacheManager.GetEntityVersionAsync(typeof(MarkedEntity), cancellationToken);

		await cacheManager.SetAsync(id, new MarkedEntity { Id = id, Name = "cached" }, version!, cancellationToken);
		await cacheManager.InvalidateEntitiesByTypeAsync(typeof(MarkedEntity), cancellationToken);

		Assert.Null(await cacheManager.GetAsync<MarkedEntity, Guid>(id, cancellationToken));
	}

	[Fact]
	public async Task SetAsync_WithStaleVersion_DoesNotPolluteNewGeneration()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var id = Guid.NewGuid();

		var staleVersion = await cacheManager.GetEntityVersionAsync(typeof(MarkedEntity), cancellationToken);
		await cacheManager.InvalidateEntitiesByTypeAsync(typeof(MarkedEntity), cancellationToken);

		await cacheManager.SetAsync(id, new MarkedEntity { Id = id, Name = "stale" }, staleVersion!, cancellationToken);

		Assert.Null(await cacheManager.GetAsync<MarkedEntity, Guid>(id, cancellationToken));
	}

	[Fact]
	public async Task RemoveByEntityAsync_Proxy_UsesDeclaredEntityType()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddEntityCacheProvider<RecordingEntityCacheProvider>(options =>
		{
			options.Enabled = true;
			options.KeyPrefix = "test:";
		});
		using var provider = services.BuildServiceProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var recorder = (RecordingEntityCacheProvider)provider.GetRequiredService<IEntityCacheProvider>();
		var id = Guid.NewGuid();

		await cacheManager.RemoveByEntityAsync(new MarkedEntityProxy { Id = id, Name = "proxy" }, cancellationToken);
		await cacheManager.RemoveByEntityAsync(new MarkedEntity { Id = id, Name = "declared" }, typeof(MarkedEntity), cancellationToken);

		var keys = recorder.RemovedKeys.ToArray();
		Assert.Equal(2, keys.Length);
		Assert.Equal(keys[0], keys[1]);
	}

	[Fact]
	public async Task RemoveByEntityAsync_Null_CompletesWithoutThrowing()
	{
		using var provider = CreateProvider();

		await provider.GetRequiredService<IEntityCacheManager>().RemoveByEntityAsync(null!, TestContext.Current.CancellationToken);
	}

	private class MarkedEntity : IEntity<Guid>, IEntityCache
	{
		public Guid Id { get; set; }

		public string Name { get; set; } = string.Empty;

		public object[] GetKeys() => [Id];
	}

	private sealed class MarkedEntityProxy : MarkedEntity
	{
	}

	private sealed class PlainEntity : IEntity<Guid>
	{
		public Guid Id { get; set; }

		public object[] GetKeys() => [Id];
	}

	[EntityCache(false)]
	private sealed class DisabledByAttribute : IEntity<Guid>
	{
		public Guid Id { get; set; }

		public object[] GetKeys() => [Id];
	}

	[EntityCache]
	private sealed class EnabledByAttribute : IEntity<Guid>
	{
		public Guid Id { get; set; }

		public object[] GetKeys() => [Id];
	}

	private sealed class RecordingEntityCacheProvider : IEntityCacheProvider
	{
		public ConcurrentQueue<string> RemovedKeys { get; } = new();

		public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken = default)
		{
			var value = key.Contains("entity-version", StringComparison.Ordinal)
				? Encoding.UTF8.GetBytes("fixed-version")
				: null;
			return Task.FromResult<byte[]?>(value);
		}

		public Task SetAsync(string key, byte[] value, EntityCacheEntryOptions options, CancellationToken cancellationToken = default)
		{
			return Task.CompletedTask;
		}

		public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
		{
			RemovedKeys.Enqueue(key);
			return Task.CompletedTask;
		}
	}
}
