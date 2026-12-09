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

	private static ServiceProvider CreateRecordingProvider(Action<EntityCacheOptions>? configure = null)
	{
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddEntityCacheProvider<RecordingEntityCacheProvider>(options =>
		{
			options.Enabled = true;
			options.KeyPrefix = "test:";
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
	public async Task GetEntityVersionAsync_DisabledEntity_ReturnsNull()
	{
		using var provider = CreateProvider();

		Assert.Null(await provider.GetRequiredService<IEntityCacheManager>()
		                        .GetEntityVersionAsync(typeof(PlainEntity), TestContext.Current.CancellationToken));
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
	public async Task SetByEntityAsync_RoundTripsThroughGetAsync()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var entity = new MarkedEntity { Id = Guid.NewGuid(), Name = "by-entity" };
		var version = await cacheManager.GetEntityVersionAsync(typeof(MarkedEntity), cancellationToken);

		await cacheManager.SetByEntityAsync(entity, version!, cancellationToken);

		Assert.Equal("by-entity", (await cacheManager.GetAsync<MarkedEntity, Guid>(entity.Id, cancellationToken))?.Name);
	}

	[Fact]
	public async Task SetAsync_NonGeneric_RoundTripsThroughGetAsync()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var entity = new MarkedEntity { Id = Guid.NewGuid(), Name = "non-generic" };
		var version = await cacheManager.GetEntityVersionAsync(typeof(MarkedEntity), cancellationToken);

		await cacheManager.SetAsync(typeof(MarkedEntity), typeof(Guid), entity.Id, entity, version!, cancellationToken);

		Assert.Equal("non-generic", (await cacheManager.GetAsync<MarkedEntity, Guid>(entity.Id, cancellationToken))?.Name);
	}

	[Fact]
	public async Task SetAsync_UsesKeyFactoryGroupAndProtector()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateRecordingProvider(options =>
		{
			options.GroupResolver = _ => "grp";
			options.KeyFactory = context => $"custom:{context.Group}:{context.Key}";
			options.KeyProtector = new PrefixingKeyProtector();
		});
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var recorder = (RecordingEntityCacheProvider)provider.GetRequiredService<IEntityCacheProvider>();
		var id = Guid.NewGuid();
		var version = await cacheManager.GetEntityVersionAsync(typeof(MarkedEntity), cancellationToken);

		await cacheManager.SetAsync(id, new MarkedEntity { Id = id, Name = "keyed" }, version!, cancellationToken);

		var entityKey = Assert.Single(recorder.SetKeys, x => x.Contains("custom:grp:", StringComparison.Ordinal));
		Assert.StartsWith("protected:", entityKey, StringComparison.Ordinal);
	}

	[Fact]
	public async Task RemoveAsync_ByKey_RemovesEntry()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var id = Guid.NewGuid();
		var version = await cacheManager.GetEntityVersionAsync(typeof(MarkedEntity), cancellationToken);
		await cacheManager.SetAsync(id, new MarkedEntity { Id = id, Name = "remove" }, version!, cancellationToken);

		await cacheManager.RemoveAsync<MarkedEntity, Guid>(id, cancellationToken);

		Assert.Null(await cacheManager.GetAsync<MarkedEntity, Guid>(id, cancellationToken));
	}

	[Fact]
	public async Task RemoveAsync_ByTypeAndKey_RemovesEntry()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var id = Guid.NewGuid();
		var version = await cacheManager.GetEntityVersionAsync(typeof(MarkedEntity), cancellationToken);
		await cacheManager.SetAsync(id, new MarkedEntity { Id = id, Name = "remove" }, version!, cancellationToken);

		await cacheManager.RemoveAsync(typeof(MarkedEntity), typeof(Guid), id, cancellationToken);

		Assert.Null(await cacheManager.GetAsync<MarkedEntity, Guid>(id, cancellationToken));
	}

	[Fact]
	public async Task RemoveByEntityAsync_RemovesEntry()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var entity = new MarkedEntity { Id = Guid.NewGuid(), Name = "remove" };
		var version = await cacheManager.GetEntityVersionAsync(typeof(MarkedEntity), cancellationToken);
		await cacheManager.SetAsync(entity.Id, entity, version!, cancellationToken);

		await cacheManager.RemoveByEntityAsync(entity, cancellationToken);

		Assert.Null(await cacheManager.GetAsync<MarkedEntity, Guid>(entity.Id, cancellationToken));
	}

	[Fact]
	public async Task RemoveByEntityAsync_Proxy_UsesDeclaredEntityType()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateRecordingProvider();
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
	public async Task EntityOperations_WhenEntityDisabled_AreNoOps()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var id = Guid.NewGuid();

		await cacheManager.SetAsync(id, new PlainEntity { Id = id }, "any-version", cancellationToken);
		await cacheManager.RemoveAsync<PlainEntity, Guid>(id, cancellationToken);
		await cacheManager.InvalidateEntitiesByTypeAsync(typeof(PlainEntity), cancellationToken);

		Assert.Null(await cacheManager.GetAsync<PlainEntity, Guid>(id, cancellationToken));
	}

	[Fact]
	public async Task EntityOperations_WithoutProvider_AreNoOps()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = new ServiceCollection()
		                     .AddEntityCache(options => options.Enabled = true)
		                     .BuildServiceProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var id = Guid.NewGuid();

		Assert.False(cacheManager.IsEnabled);
		await cacheManager.SetAsync(id, new MarkedEntity { Id = id }, "version", cancellationToken);
		await cacheManager.InvalidateQueriesByEntityTypesAsync([typeof(MarkedEntity)], cancellationToken);

		Assert.Null(await cacheManager.GetAsync<MarkedEntity, Guid>(id, cancellationToken));
	}

	[Fact]
	public async Task QueryPayload_SetGetRemove_WithVersion()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var version = await cacheManager.GetQueryVersionAsync(cancellationToken);
		Assert.NotNull(version);

		await cacheManager.SetQueryPayloadAsync("query", [1, 2, 3], version!, null, cancellationToken);

		Assert.Equal(new byte[] { 1, 2, 3 }, await cacheManager.GetQueryPayloadAsync("query", cancellationToken));

		var (payload, readVersion) = await cacheManager.GetQueryPayloadWithVersionAsync("query", cancellationToken);
		Assert.Equal(version, readVersion);
		Assert.Equal(new byte[] { 1, 2, 3 }, payload);

		await cacheManager.RemoveQueryAsync("query", cancellationToken);
		Assert.Null(await cacheManager.GetQueryPayloadAsync("query", cancellationToken));
	}

	[Fact]
	public async Task QueryPayload_AfterInvalidation_IsUnreachable()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var version = await cacheManager.GetQueryVersionAsync(cancellationToken);
		await cacheManager.SetQueryPayloadAsync("query", [1], version!, null, cancellationToken);

		await cacheManager.InvalidateQueriesByEntityTypesAsync([typeof(MarkedEntity)], cancellationToken);

		Assert.Null(await cacheManager.GetQueryPayloadAsync("query", cancellationToken));
	}

	[Fact]
	public void QueryPayload_SyncApi_RoundTrips()
	{
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var (_, version) = cacheManager.GetQueryPayloadWithVersion("sync");
		Assert.NotNull(version);

		cacheManager.SetQueryPayload("sync", [4, 5], version!);

		Assert.Equal(new byte[] { 4, 5 }, cacheManager.GetQueryPayloadWithVersion("sync").Payload);
	}

	[Fact]
	public async Task GetOrSetQueryAsync_MissThenHit_InvokesFactoryOnce()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var calls = 0;

		var first = await cacheManager.GetOrSetQueryAsync("key", [typeof(MarkedEntity)], _ =>
		{
			calls++;
			return Task.FromResult("value");
		}, null, cancellationToken);
		var second = await cacheManager.GetOrSetQueryAsync("key", [typeof(MarkedEntity)], _ =>
		{
			calls++;
			return Task.FromResult("other");
		}, null, cancellationToken);

		Assert.Equal("value", first);
		Assert.Equal("value", second);
		Assert.Equal(1, calls);
	}

	[Fact]
	public async Task GetOrSetQueryAsync_WhenDisabled_InvokesFactoryEveryTime()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = new ServiceCollection()
		                     .AddEntityCache(options => options.Enabled = true)
		                     .BuildServiceProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var calls = 0;

		await cacheManager.GetOrSetQueryAsync("key", [], _ =>
		{
			calls++;
			return Task.FromResult("value");
		}, null, cancellationToken);
		await cacheManager.GetOrSetQueryAsync("key", [], _ =>
		{
			calls++;
			return Task.FromResult("value");
		}, null, cancellationToken);

		Assert.Equal(2, calls);
	}

	[Fact]
	public void ResolveQueryExpiration_UsesShortestEnabledPolicy()
	{
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();

		Assert.Equal(TimeSpan.FromSeconds(30), cacheManager.ResolveQueryExpiration([typeof(ExpiringEntity), typeof(MarkedEntity)]));
	}

	[Fact]
	public void ResolveQueryExpiration_IgnoresDisabledTypes()
	{
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();

		Assert.Equal(TimeSpan.FromMinutes(5), cacheManager.ResolveQueryExpiration([typeof(PlainEntity)]));
		Assert.Equal(TimeSpan.FromMinutes(5), cacheManager.ResolveQueryExpiration([]));
	}

	[Fact]
	public void ResolveQueryScope_Configured_ReturnsScope()
	{
		using var provider = CreateProvider();

		Assert.Equal("test-scope", provider.GetRequiredService<IEntityCacheManager>().ResolveQueryScope(new object()));
	}

	[Fact]
	public void ResolveQueryScope_WhenResolverThrows_ReturnsNull()
	{
		using var provider = CreateProvider(options => options.QueryCacheScope = _ => throw new InvalidOperationException());

		Assert.Null(provider.GetRequiredService<IEntityCacheManager>().ResolveQueryScope(new object()));
	}

	[Fact]
	public void ResolveQueryScope_NullContext_ReturnsNull()
	{
		using var provider = CreateProvider();

		Assert.Null(provider.GetRequiredService<IEntityCacheManager>().ResolveQueryScope(null!));
	}

	[Fact]
	public async Task ProviderFailures_DoNotBreakCacheOperations()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddEntityCacheProvider<ThrowingEntityCacheProvider>(options => options.Enabled = true);
		using var provider = services.BuildServiceProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var id = Guid.NewGuid();

		Assert.Null(await cacheManager.GetAsync<MarkedEntity, Guid>(id, cancellationToken));
		await cacheManager.SetAsync(id, new MarkedEntity { Id = id }, "version", cancellationToken);
		await cacheManager.RemoveAsync<MarkedEntity, Guid>(id, cancellationToken);
		await cacheManager.InvalidateQueriesByEntityTypesAsync([typeof(MarkedEntity)], cancellationToken);

		Assert.Null(await cacheManager.GetQueryPayloadAsync("query", cancellationToken));
		await cacheManager.SetQueryPayloadAsync("query", [1], "version", null, cancellationToken);
		await cacheManager.RemoveQueryAsync("query", cancellationToken);

		Assert.Equal("value", await cacheManager.GetOrSetQueryAsync("query", [typeof(MarkedEntity)], _ => Task.FromResult("value"), null, cancellationToken));
	}

	[Fact]
	public async Task CorruptVersionToken_IsReplaced()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddEntityCacheProvider<CorruptVersionEntityCacheProvider>(options => options.Enabled = true);
		using var provider = services.BuildServiceProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();

		var version = await cacheManager.GetEntityVersionAsync(typeof(MarkedEntity), cancellationToken);

		Assert.NotNull(version);
		Assert.DoesNotContain(" ", version, StringComparison.Ordinal);
	}

	[Fact]
	public async Task SetByEntityAsync_WithWhitespaceVersion_IsNoOp()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var entity = new MarkedEntity { Id = Guid.NewGuid(), Name = "ignored" };

		await cacheManager.SetByEntityAsync(entity, " ", cancellationToken);

		Assert.Null(await cacheManager.GetAsync<MarkedEntity, Guid>(entity.Id, cancellationToken));
	}

	[Fact]
	public async Task EntityOperations_WithNullKey_AreNoOps()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();

		Assert.Null(await cacheManager.GetAsync<StringKeyedEntity, string>(null!, cancellationToken));
		await cacheManager.RemoveAsync<StringKeyedEntity, string>(null!, cancellationToken);
	}

	[Fact]
	public async Task EntityOperations_WithNullPrefixAndSeparator_RoundTrip()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider(options =>
		{
			options.KeyPrefix = null!;
			options.KeySeparator = null!;
		});
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var id = Guid.NewGuid();
		var version = await cacheManager.GetEntityVersionAsync(typeof(MarkedEntity), cancellationToken);

		await cacheManager.SetAsync(id, new MarkedEntity { Id = id, Name = "fallback" }, version!, cancellationToken);

		Assert.Equal("fallback", (await cacheManager.GetAsync<MarkedEntity, Guid>(id, cancellationToken))?.Name);
	}

	[Fact]
	public void ResolveQueryExpiration_UsesEntityPolicyOverride()
	{
		using var provider = CreateProvider(options =>
		{
			options.EntityPolicies[typeof(MarkedEntity)] = new EntityCachePolicyOverride
			{
				AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(10)
			};
		});
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();

		Assert.Equal(TimeSpan.FromSeconds(10), cacheManager.ResolveQueryExpiration([typeof(MarkedEntity)]));
	}

	[Fact]
	public async Task EntityOperations_WhenKeyFactoryThrows_DoNotThrow()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider(options => options.KeyFactory = _ => throw new InvalidOperationException("key"));
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var id = Guid.NewGuid();
		var version = await cacheManager.GetEntityVersionAsync(typeof(MarkedEntity), cancellationToken);

		Assert.Null(await cacheManager.GetAsync<MarkedEntity, Guid>(id, cancellationToken));
		await cacheManager.SetAsync(id, new MarkedEntity { Id = id }, version!, cancellationToken);
		await cacheManager.RemoveAsync<MarkedEntity, Guid>(id, cancellationToken);
	}

	[Fact]
	public async Task EntityOperations_WhenKeyProtectorThrows_DoNotThrow()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider(options => options.KeyProtector = new ThrowingKeyProtector());
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var id = Guid.NewGuid();
		var version = await cacheManager.GetEntityVersionAsync(typeof(MarkedEntity), cancellationToken);

		Assert.Null(await cacheManager.GetAsync<MarkedEntity, Guid>(id, cancellationToken));
		await cacheManager.SetAsync(id, new MarkedEntity { Id = id }, version!, cancellationToken);
		await cacheManager.RemoveAsync<MarkedEntity, Guid>(id, cancellationToken);
	}

	[Fact]
	public async Task GetOrSetQueryAsync_WhenFactoryThrows_DoesNotCacheFailure()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var attempts = 0;

		await Assert.ThrowsAsync<InvalidOperationException>(() => cacheManager.GetOrSetQueryAsync<string>("key", [], _ =>
		{
			attempts++;
			throw new InvalidOperationException("boom");
		}, null, cancellationToken));

		var value = await cacheManager.GetOrSetQueryAsync("key", [], _ =>
		{
			attempts++;
			return Task.FromResult("ok");
		}, null, cancellationToken);

		Assert.Equal("ok", value);
		Assert.Equal(2, attempts);
	}

	[Fact]
	public async Task GetOrSetQueryAsync_WithCorruptedPayload_FallsBackToFactory()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var version = await cacheManager.GetQueryVersionAsync(cancellationToken);
		await cacheManager.SetQueryPayloadAsync("key", [0xFF, 0x00], version!, null, cancellationToken);

		Assert.Equal(42, await cacheManager.GetOrSetQueryAsync("key", [], _ => Task.FromResult(42), null, cancellationToken));
	}

	[Fact]
	public async Task GetAsync_WithCorruptedEntityPayload_ReturnsNull()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddEntityCacheProvider<MutableEntityCacheProvider>(options => options.Enabled = true);
		using var provider = services.BuildServiceProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var cache = (MutableEntityCacheProvider)provider.GetRequiredService<IEntityCacheProvider>();
		var entity = new MarkedEntity { Id = Guid.NewGuid(), Name = "valid" };
		var version = await cacheManager.GetEntityVersionAsync(typeof(MarkedEntity), cancellationToken);
		await cacheManager.SetAsync(entity.Id, entity, version!, cancellationToken);
		Assert.NotNull(await cacheManager.GetAsync<MarkedEntity, Guid>(entity.Id, cancellationToken));

		var entityKey = Assert.Single(cache.Keys, x => !x.Contains("entity-version", StringComparison.Ordinal));
		cache.Put(entityKey, [0xFF, 0xFE]);

		Assert.Null(await cacheManager.GetAsync<MarkedEntity, Guid>(entity.Id, cancellationToken));
	}

	[Fact]
	public async Task GetEntityVersionAsync_AfterVersionKeyEviction_MissesOldEntries()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddEntityCacheProvider<MutableEntityCacheProvider>(options => options.Enabled = true);
		using var provider = services.BuildServiceProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var cache = (MutableEntityCacheProvider)provider.GetRequiredService<IEntityCacheProvider>();
		var id = Guid.NewGuid();

		var firstVersion = await cacheManager.GetEntityVersionAsync(typeof(MarkedEntity), cancellationToken);
		await cacheManager.SetAsync(id, new MarkedEntity { Id = id, Name = "old" }, firstVersion!, cancellationToken);
		Assert.NotNull(await cacheManager.GetAsync<MarkedEntity, Guid>(id, cancellationToken));

		// 模拟版本键被 provider 淘汰。
		foreach (var key in cache.Keys.Where(x => x.Contains("entity-version", StringComparison.Ordinal)).ToArray())
		{
			cache.Remove(key);
		}

		var secondVersion = await cacheManager.GetEntityVersionAsync(typeof(MarkedEntity), cancellationToken);

		Assert.NotNull(secondVersion);
		Assert.NotEqual(firstVersion, secondVersion);
		Assert.Null(await cacheManager.GetAsync<MarkedEntity, Guid>(id, cancellationToken));
	}

	[Fact]
	public async Task SetAsync_WithCyclicEntity_DoesNotThrow()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var entity = new CyclicEntity { Id = Guid.NewGuid() };
		entity.Parent = entity;
		var version = await cacheManager.GetEntityVersionAsync(typeof(CyclicEntity), cancellationToken);

		await cacheManager.SetAsync(entity.Id, entity, version!, cancellationToken);

		Assert.Null(await cacheManager.GetAsync<CyclicEntity, Guid>(entity.Id, cancellationToken));
	}

	[Fact]
	public async Task QueryPayload_AfterExpiration_ReturnsNull()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		using var provider = CreateProvider(options => options.QueryCacheExpiration = TimeSpan.FromMilliseconds(100));
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();
		var version = await cacheManager.GetQueryVersionAsync(cancellationToken);
		await cacheManager.SetQueryPayloadAsync("query", [1], version!, null, cancellationToken);

		Assert.NotNull(await cacheManager.GetQueryPayloadAsync("query", cancellationToken));

		await Task.Delay(TimeSpan.FromMilliseconds(400), cancellationToken);

		Assert.Null(await cacheManager.GetQueryPayloadAsync("query", cancellationToken));
	}

	[Fact]
	public void Options_ExposeExpectedValues()
	{
		using var provider = CreateProvider();
		var cacheManager = provider.GetRequiredService<IEntityCacheManager>();

		Assert.True(cacheManager.IsEnabled);
		Assert.True(cacheManager.RequireQueryCacheScope);
		Assert.Equal(1000, cacheManager.QueryCacheMaxRows);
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

	private sealed class StringKeyedEntity : IEntity<string>, IEntityCache
	{
		public string Id { get; set; } = string.Empty;

		public object[] GetKeys() => [Id];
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

	[EntityCache(AbsoluteExpirationSeconds = 30)]
	private sealed class ExpiringEntity : IEntity<Guid>
	{
		public Guid Id { get; set; }

		public object[] GetKeys() => [Id];
	}

	private sealed class PrefixingKeyProtector : IEntityCacheKeyProtector
	{
		public string Protect(string rawKey) => "protected:" + rawKey;
	}

	private sealed class ThrowingKeyProtector : IEntityCacheKeyProtector
	{
		public string Protect(string rawKey) => throw new InvalidOperationException("protect");
	}

	private sealed class CyclicEntity : IEntity<Guid>, IEntityCache
	{
		public Guid Id { get; set; }

		public CyclicEntity? Parent { get; set; }

		public object[] GetKeys() => [Id];
	}

	private sealed class MutableEntityCacheProvider : IEntityCacheProvider
	{
		private readonly ConcurrentDictionary<string, byte[]> _values = new(StringComparer.Ordinal);

		public IReadOnlyCollection<string> Keys => _values.Keys.ToArray();

		public void Put(string key, byte[] value) => _values[key] = value;

		public void Remove(string key) => _values.TryRemove(key, out _);

		public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken = default)
		{
			return Task.FromResult(_values.TryGetValue(key, out var value) ? value : null);
		}

		public Task SetAsync(string key, byte[] value, EntityCacheEntryOptions options, CancellationToken cancellationToken = default)
		{
			_values[key] = value;
			return Task.CompletedTask;
		}

		public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
		{
			_values.TryRemove(key, out _);
			return Task.CompletedTask;
		}
	}

	private sealed class ThrowingEntityCacheProvider : IEntityCacheProvider
	{
		public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken = default)
		{
			if (key.Contains("version", StringComparison.Ordinal))
			{
				return Task.FromResult<byte[]?>(Encoding.UTF8.GetBytes("token"));
			}

			throw new InvalidOperationException("get failed");
		}

		public Task SetAsync(string key, byte[] value, EntityCacheEntryOptions options, CancellationToken cancellationToken = default)
		{
			throw new InvalidOperationException("set failed");
		}

		public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
		{
			throw new InvalidOperationException("remove failed");
		}
	}

	private sealed class CorruptVersionEntityCacheProvider : IEntityCacheProvider
	{
		public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken = default)
		{
			return Task.FromResult<byte[]?>(Encoding.UTF8.GetBytes("   "));
		}

		public Task SetAsync(string key, byte[] value, EntityCacheEntryOptions options, CancellationToken cancellationToken = default)
		{
			return Task.CompletedTask;
		}

		public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
		{
			return Task.CompletedTask;
		}
	}

	private sealed class RecordingEntityCacheProvider : IEntityCacheProvider
	{
		public ConcurrentQueue<string> RemovedKeys { get; } = new();

		public ConcurrentQueue<string> SetKeys { get; } = new();

		public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken = default)
		{
			var value = key.Contains("entity-version", StringComparison.Ordinal)
				? Encoding.UTF8.GetBytes("fixed-version")
				: null;
			return Task.FromResult<byte[]?>(value);
		}

		public Task SetAsync(string key, byte[] value, EntityCacheEntryOptions options, CancellationToken cancellationToken = default)
		{
			SetKeys.Enqueue(key);
			return Task.CompletedTask;
		}

		public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
		{
			RemovedKeys.Enqueue(key);
			return Task.CompletedTask;
		}
	}
}
