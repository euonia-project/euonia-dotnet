using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Repository;
using Nerosoft.Euonia.Repository.EfCore;

namespace Nerosoft.Euonia.Repository.Tests;

public class EntityQueryCacheTests
{
	[Fact]
	public async Task CommandInterceptor_CachesQueryResult_AndSaveChangesInvalidates()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken);

		var first = await fixture.Context.Set<CacheRecord>()
		                          .AsNoTracking()
		                          .OrderBy(x => x.Name)
		                          .ToListAsync(cancellationToken);

		Assert.Single(first);
		Assert.Equal("original", first[0].Name);
		Assert.Equal(12.5m, first[0].Amount);
		Assert.True(first[0].Enabled);
		Assert.Equal(new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc), first[0].CreatedAt);
		Assert.Equal(CacheStatus.Active, first[0].Status);
		Assert.Equal([1, 2, 3], first[0].Payload);
		Assert.Null(first[0].OptionalAt);
		Assert.Equal(new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.FromHours(8)), first[0].Offset);

		// 绕过 EF 直接修改数据库：查询缓存应仍然命中，返回旧值。
		await fixture.ExecuteRawAsync("UPDATE CacheRecords SET Name = 'changed';", cancellationToken);

		var second = await fixture.Context.Set<CacheRecord>()
		                           .AsNoTracking()
		                           .OrderBy(x => x.Name)
		                           .ToListAsync(cancellationToken);

		Assert.Equal("original", second[0].Name);
		Assert.Equal(12.5m, second[0].Amount);
		Assert.True(second[0].Enabled);
		Assert.Equal(new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc), second[0].CreatedAt);
		// 缓存命中的结果必须与直接读库的类型化值一致（replay reader 的转换路径）。
		Assert.Equal(first[0].Status, second[0].Status);
		Assert.Equal(first[0].Payload, second[0].Payload);
		Assert.Equal(first[0].OptionalAt, second[0].OptionalAt);
		Assert.Equal(first[0].Offset, second[0].Offset);
		Assert.Equal(CacheStatus.Active, second[0].Status);
		Assert.Equal([1, 2, 3], second[0].Payload);
		Assert.Null(second[0].OptionalAt);
		Assert.Equal(new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.FromHours(8)), second[0].Offset);

		// 通过 Context 写入后查询缓存版本递增，下一次查询读取新值。
		fixture.Context.Add(new CacheRecord { Id = Guid.NewGuid(), Name = "second" });
		await fixture.Context.SaveChangesAsync(cancellationToken);

		var third = await fixture.Context.Set<CacheRecord>()
		                          .AsNoTracking()
		                          .OrderBy(x => x.Name)
		                          .ToListAsync(cancellationToken);

		Assert.Equal(2, third.Count);
		Assert.Contains(third, x => x.Name == "changed");
	}

	[Fact]
	public async Task TransparentQueryCache_RefillsOnMiss_AfterInvalidation()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken);

		var first = await fixture.Context.Set<CacheRecord>()
		                          .AsNoTracking()
		                          .Where(x => x.Name != "none")
		                          .OrderBy(x => x.Name)
		                          .ToListAsync(cancellationToken);

		Assert.Single(first);

		await fixture.ExecuteRawAsync("UPDATE CacheRecords SET Name = 'changed';", cancellationToken);

		var second = await fixture.Context.Set<CacheRecord>()
		                           .AsNoTracking()
		                           .Where(x => x.Name != "none")
		                           .OrderBy(x => x.Name)
		                           .ToListAsync(cancellationToken);

		Assert.Equal("original", second[0].Name);

		fixture.Context.Add(new CacheRecord { Id = Guid.NewGuid(), Name = "second" });
		await fixture.Context.SaveChangesAsync(cancellationToken);

		var third = await fixture.Context.Set<CacheRecord>()
		                          .AsNoTracking()
		                          .Where(x => x.Name != "none")
		                          .OrderBy(x => x.Name)
		                          .ToListAsync(cancellationToken);

		Assert.Equal(2, third.Count);
		Assert.Contains(third, x => x.Name == "changed");
	}

	[Fact]
	public async Task RowLimitExceeded_DoesNotCachePartialResult()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken, options => options.QueryCacheMaxRows = 1);

		fixture.Context.Add(new CacheRecord { Id = Guid.NewGuid(), Name = "second" });
		await fixture.Context.SaveChangesAsync(cancellationToken);

		var first = await fixture.Context.Set<CacheRecord>().AsNoTracking().OrderBy(x => x.Name).ToListAsync(cancellationToken);
		Assert.Equal(2, first.Count);

		await fixture.ExecuteRawAsync("UPDATE CacheRecords SET Name = 'changed';", cancellationToken);

		var second = await fixture.Context.Set<CacheRecord>().AsNoTracking().OrderBy(x => x.Name).ToListAsync(cancellationToken);
		Assert.All(second, x => Assert.Equal("changed", x.Name));
	}

	[Fact]
	public async Task NoCache_Extension_BypassesCache()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken);

		_ = await fixture.Context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken);
		await fixture.ExecuteRawAsync("UPDATE CacheRecords SET Name = 'changed';", cancellationToken);

		var fresh = await fixture.Context.Set<CacheRecord>()
		                        .AsNoTracking()
		                        .NoCache()
		                        .ToListAsync(cancellationToken);

		Assert.Equal("changed", fresh[0].Name);
	}

	[Fact]
	public async Task UnmarkedEntity_IsNotCached()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken);

		var first = await fixture.Context.Set<PlainRecord>().AsNoTracking().ToListAsync(cancellationToken);
		Assert.Equal("original", first[0].Name);

		await fixture.ExecuteRawAsync("UPDATE PlainRecords SET Name = 'changed';", cancellationToken);

		var second = await fixture.Context.Set<PlainRecord>().AsNoTracking().ToListAsync(cancellationToken);
		Assert.Equal("changed", second[0].Name);
	}

	[Fact]
	public async Task ExplicitQueryCacheKey_SeparatesDifferentParameterValues()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken);

		fixture.Context.Add(new CacheRecord { Id = Guid.NewGuid(), Name = "other" });
		await fixture.Context.SaveChangesAsync(cancellationToken);

		var name = "original";
		var first = await fixture.Context.Set<CacheRecord>()
		                          .AsNoTracking()
		                          .Where(x => x.Name == name)
		                          .ToListAsync(cancellationToken);

		Assert.Single(first);
		Assert.Equal("original", first[0].Name);

		name = "other";
		var second = await fixture.Context.Set<CacheRecord>()
		                           .AsNoTracking()
		                           .Where(x => x.Name == name)
		                           .ToListAsync(cancellationToken);

		Assert.Single(second);
		Assert.Equal("other", second[0].Name);
	}

	[Fact]
	public async Task PolicyOverride_WithOnlyTtl_DoesNotEnableFilteredOutType()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken, options =>
		{
			options.EntityFilter = type => type != typeof(CacheRecord);
			options.EntityPolicies[typeof(CacheRecord)] = new EntityCachePolicyOverride
			{
				AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1)
			};
		});

		_ = await fixture.Context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken);
		await fixture.ExecuteRawAsync("UPDATE CacheRecords SET Name = 'changed';", cancellationToken);

		var second = await fixture.Context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken);
		Assert.Equal("changed", second[0].Name);
	}

	[Fact]
	public async Task EntityFilter_CanEnableCachingWithoutEntityMarker()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken, options =>
		{
			options.EntityFilter = type => type == typeof(PlainRecord);
		});

		var first = await fixture.Context.Set<PlainRecord>().AsNoTracking().ToListAsync(cancellationToken);
		Assert.Equal("original", first[0].Name);

		await fixture.ExecuteRawAsync("UPDATE PlainRecords SET Name = 'changed';", cancellationToken);

		var second = await fixture.Context.Set<PlainRecord>().AsNoTracking().ToListAsync(cancellationToken);
		Assert.Equal("original", second[0].Name);
	}

	[Fact]
	public async Task PlainDbContext_IsCachedWithoutDataContextBase()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var connection = new SqliteConnection("DataSource=:memory:");
		await connection.OpenAsync(cancellationToken);

		await using var services = new ServiceCollection()
		                           .AddLogging()
		                           .AddLocalEntityCache(options =>
                           {
                               options.KeyPrefix = "plain:";
                               options.QueryCacheScope = _ => "plain-scope";
                           })
		                           .BuildServiceProvider();

		var cacheManager = services.GetRequiredService<IEntityCacheManager>();
		var options = new DbContextOptionsBuilder<PlainCacheContext>()
		              .UseSqlite(connection)
		              .UseEntityCache(cacheManager)
		              .Options;

		await using var context = new PlainCacheContext(options);
		await context.Database.EnsureCreatedAsync(cancellationToken);
		context.Add(new CacheRecord
		{
			Id = Guid.NewGuid(),
			Name = "original",
			Amount = 12.5m,
			Enabled = true,
			CreatedAt = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc),
			Status = CacheStatus.Active,
			Payload = [1, 2, 3],
			Offset = new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.FromHours(8))
		});
		await context.SaveChangesAsync(cancellationToken);

		var first = await context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken);
		Assert.Equal("original", first[0].Name);

		await using (var command = connection.CreateCommand())
		{
			command.CommandText = "UPDATE CacheRecords SET Name = 'changed';";
			await command.ExecuteNonQueryAsync(cancellationToken);
		}

		var second = await context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken);
		Assert.Equal("original", second[0].Name);

		context.Add(new CacheRecord { Id = Guid.NewGuid(), Name = "second" });
		await context.SaveChangesAsync(cancellationToken);

		var third = await context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken);
		Assert.Equal(2, third.Count);
		Assert.Contains(third, x => x.Name == "changed");
	}

	[Fact]
	public async Task RequireQueryCacheScope_WithoutScope_DoesNotCache()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken, options =>
		{
			options.RequireQueryCacheScope = true;
			options.QueryCacheScope = null;
		});

		var first = await fixture.Context.Set<CacheRecord>().AsNoTracking().OrderBy(x => x.Name).ToListAsync(cancellationToken);
		Assert.Single(first);

		await fixture.ExecuteRawAsync("UPDATE CacheRecords SET Name = 'changed';", cancellationToken);

		var second = await fixture.Context.Set<CacheRecord>().AsNoTracking().OrderBy(x => x.Name).ToListAsync(cancellationToken);
		Assert.Equal("changed", second[0].Name);
	}

	private sealed class Fixture : IAsyncDisposable
	{
		private readonly SqliteConnection _connection;
		private readonly ServiceProvider _services;

		private Fixture(SqliteConnection connection, ServiceProvider services, CacheTestContext context)
		{
			_connection = connection;
			_services = services;
			Context = context;
		}

		public CacheTestContext Context { get; }

		public static async Task<Fixture> CreateAsync(CancellationToken cancellationToken, Action<EntityCacheOptions>? configure = null)
		{
			var connection = new SqliteConnection("DataSource=:memory:");
			await connection.OpenAsync(cancellationToken);

			var services = new ServiceCollection();
			services.AddLogging();
			services.AddLocalEntityCache(options =>
			{
				options.KeyPrefix = "test:";
				options.QueryCacheExpiration = TimeSpan.FromMinutes(5);
				options.QueryCacheScope = _ => "test-scope";
				configure?.Invoke(options);
			});

			var provider = services.BuildServiceProvider();
			var cacheManager = provider.GetRequiredService<IEntityCacheManager>();

			var options = new DbContextOptionsBuilder<CacheTestContext>()
			              .UseSqlite(connection)
			              .UseEntityCache(cacheManager)
			              .Options;

			var context = new CacheTestContext(options);
			await context.Database.EnsureCreatedAsync(cancellationToken);

			context.Add(new CacheRecord
			{
				Id = Guid.NewGuid(),
				Name = "original",
				Amount = 12.5m,
				Enabled = true,
				CreatedAt = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc),
				Status = CacheStatus.Active,
				Payload = [1, 2, 3],
				Offset = new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.FromHours(8))
			});
			context.Add(new PlainRecord { Id = Guid.NewGuid(), Name = "original" });
			await context.SaveChangesAsync(cancellationToken);

			return new Fixture(connection, provider, context);
		}

		/// <summary>
		/// 绕过 EF 的写入（不触发缓存失效），用于验证查询缓存命中。
		/// </summary>
		public async Task ExecuteRawAsync(string sql, CancellationToken cancellationToken)
		{
			await using var command = _connection.CreateCommand();
			command.CommandText = sql;
			await command.ExecuteNonQueryAsync(cancellationToken);
		}

		public async ValueTask DisposeAsync()
		{
			await Context.DisposeAsync();
			await _services.DisposeAsync();
			await _connection.DisposeAsync();
		}
	}

	private sealed class CacheTestContext(DbContextOptions<CacheTestContext> options)
		: DataContextBase<CacheTestContext>(options)
	{
		protected override bool AutoSetEntryValues => false;

		protected override void OnModelCreating(ModelBuilder modelBuilder)
		{
			modelBuilder.Entity<CacheRecord>(builder =>
			{
				builder.HasKey(x => x.Id);
				builder.ToTable("CacheRecords");
			});
			modelBuilder.Entity<PlainRecord>(builder =>
			{
				builder.HasKey(x => x.Id);
				builder.ToTable("PlainRecords");
			});
			base.OnModelCreating(modelBuilder);
		}
	}

	private sealed class CacheRecord : IEntity<Guid>, IEntityCache
	{
		public Guid Id { get; set; }

		public string Name { get; set; } = string.Empty;

		public decimal Amount { get; set; }

		public bool Enabled { get; set; }

		public DateTime CreatedAt { get; set; }

		public CacheStatus Status { get; set; }

		public byte[]? Payload { get; set; }

		public DateTime? OptionalAt { get; set; }

		public DateTimeOffset Offset { get; set; }

		public object[] GetKeys() => [Id];
	}

	private enum CacheStatus
	{
		None,
		Active
	}

	private sealed class PlainRecord : IEntity<Guid>
	{
		public Guid Id { get; set; }

		public string Name { get; set; } = string.Empty;

		public object[] GetKeys() => [Id];
	}

	private sealed class PlainCacheContext(DbContextOptions<PlainCacheContext> options) : DbContext(options)
	{
		protected override void OnModelCreating(ModelBuilder modelBuilder)
		{
			modelBuilder.Entity<CacheRecord>(builder =>
			{
				builder.HasKey(x => x.Id);
				builder.ToTable("CacheRecords");
			});
			base.OnModelCreating(modelBuilder);
		}
	}
}
