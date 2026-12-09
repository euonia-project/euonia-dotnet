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
		Assert.Equal(first[0].Small, second[0].Small);
		Assert.Equal(first[0].Big, second[0].Big);
		Assert.Equal(first[0].Ratio, second[0].Ratio);
		Assert.Equal(first[0].Score, second[0].Score);
		Assert.Equal(first[0].Duration, second[0].Duration);
		Assert.Equal(first[0].Day, second[0].Day);
		Assert.Equal(first[0].Moment, second[0].Moment);
		Assert.Equal(first[0].Code, second[0].Code);
		Assert.Equal(first[0].OptionalNumber, second[0].OptionalNumber);
		Assert.Equal(first[0].Flag, second[0].Flag);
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

	[Fact]
	public async Task QueryInsideTransaction_IsNotCached()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken);

		await using (var transaction = await fixture.Context.Database.BeginTransactionAsync(cancellationToken))
		{
			_ = await fixture.Context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken);
			await transaction.RollbackAsync(cancellationToken);
		}

		await fixture.ExecuteRawAsync("UPDATE CacheRecords SET Name = 'changed';", cancellationToken);

		var second = await fixture.Context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken);
		Assert.Equal("changed", second[0].Name);
	}

	[Fact]
	public async Task SaveChangesInTransaction_Commit_InvalidatesQueryCache()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken);

		// 预热查询缓存。
		Assert.Single(await fixture.Context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken));

		await using (var transaction = await fixture.Context.Database.BeginTransactionAsync(cancellationToken))
		{
			fixture.Context.Add(new CacheRecord { Id = Guid.NewGuid(), Name = "second" });
			await fixture.Context.SaveChangesAsync(cancellationToken);
			await transaction.CommitAsync(cancellationToken);
		}

		Assert.Equal(2, (await fixture.Context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken)).Count);
	}

	[Fact]
	public async Task SaveChanges_ModifyAndDelete_InvalidatesQueryCache()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken);

		// 预热查询缓存。
		_ = await fixture.Context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken);

		var tracked = await fixture.Context.Set<CacheRecord>().SingleAsync(cancellationToken);
		tracked.Name = "modified";
		await fixture.Context.SaveChangesAsync(cancellationToken);

		var afterUpdate = await fixture.Context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken);
		Assert.Equal("modified", afterUpdate[0].Name);

		fixture.Context.Remove(tracked);
		await fixture.Context.SaveChangesAsync(cancellationToken);

		Assert.Empty(await fixture.Context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken));
	}

	[Fact]
	public async Task SaveChanges_WithNoChanges_DoesNotThrow()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken);

		Assert.Equal(0, await fixture.Context.SaveChangesAsync(cancellationToken));
	}

	[Fact]
	public async Task EmptyResult_IsCached()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken);
		var query = fixture.Context.Set<CacheRecord>().AsNoTracking().Where(x => x.Name == "missing");

		Assert.Empty(await query.ToListAsync(cancellationToken));

		await fixture.ExecuteRawAsync("UPDATE CacheRecords SET Name = 'missing';", cancellationToken);

		Assert.Empty(await query.ToListAsync(cancellationToken));
	}

	[Fact]
	public async Task QueryExceedingMaxRows_IsNotCached()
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
	public async Task ContainsListParameter_SeparatesDifferentValues()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken);
		var second = new CacheRecord { Id = Guid.NewGuid(), Name = "second" };
		fixture.Context.Add(second);
		await fixture.Context.SaveChangesAsync(cancellationToken);
		var firstId = (await fixture.Context.Set<CacheRecord>().AsNoTracking().SingleAsync(x => x.Name == "original", cancellationToken)).Id;

		var ids = new[] { firstId };
		var firstResult = await fixture.Context.Set<CacheRecord>().AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(cancellationToken);

		ids = [second.Id];
		var secondResult = await fixture.Context.Set<CacheRecord>().AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(cancellationToken);

		Assert.Equal(firstId, Assert.Single(firstResult).Id);
		Assert.Equal(second.Id, Assert.Single(secondResult).Id);
	}

	[Fact]
	public async Task RawSqlWithLeadingComment_IsCached()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken);
		const string sql = "/* leading comment */ SELECT Name AS Value FROM CacheRecords";

		Assert.Single(await fixture.Context.Database.SqlQueryRaw<string>(sql).ToListAsync(cancellationToken));

		await fixture.ExecuteRawAsync("UPDATE CacheRecords SET Name = 'changed';", cancellationToken);

		Assert.Equal("original", Assert.Single(await fixture.Context.Database.SqlQueryRaw<string>(sql).ToListAsync(cancellationToken)));
	}

	[Fact]
	public async Task NonDeterministicRawSql_IsNotCached()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken);
		const string sql = "SELECT Name || random() AS Value FROM CacheRecords";

		var first = Assert.Single(await fixture.Context.Database.SqlQueryRaw<string>(sql).ToListAsync(cancellationToken));
		var second = Assert.Single(await fixture.Context.Database.SqlQueryRaw<string>(sql).ToListAsync(cancellationToken));

		Assert.NotEqual(first, second);
	}

	[Fact]
	public async Task WithCteQuery_IsCached()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken);
		const string sql = "WITH cte AS (SELECT Name FROM CacheRecords) SELECT Name AS Value FROM cte";

		Assert.Single(await fixture.Context.Database.SqlQueryRaw<string>(sql).ToListAsync(cancellationToken));

		await fixture.ExecuteRawAsync("UPDATE CacheRecords SET Name = 'changed';", cancellationToken);

		Assert.Equal("original", Assert.Single(await fixture.Context.Database.SqlQueryRaw<string>(sql).ToListAsync(cancellationToken)));
	}

	[Fact]
	public async Task WithCteWrite_InvalidatesQueryCache()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken);
		_ = await fixture.Context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken);

		await fixture.Context.Database.ExecuteSqlRawAsync(
			"WITH cte AS (SELECT Id FROM CacheRecords) UPDATE CacheRecords SET Name = 'cte-changed' WHERE Id IN (SELECT Id FROM cte)",
			cancellationToken);

		Assert.Equal("cte-changed", (await fixture.Context.Set<CacheRecord>().AsNoTracking().SingleAsync(cancellationToken)).Name);
	}

	[Fact]
	public async Task ReadOnlyTransaction_Commit_Completes()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken);

		await using (var transaction = await fixture.Context.Database.BeginTransactionAsync(cancellationToken))
		{
			_ = await fixture.Context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken);
			await transaction.CommitAsync(cancellationToken);
		}

		Assert.Single(await fixture.Context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken));
	}

	[Fact]
	public async Task QueryCache_AfterExpiration_Refetches()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken, options => options.QueryCacheExpiration = TimeSpan.FromMilliseconds(100));

		Assert.Equal(TimeSpan.FromMilliseconds(100), fixture.Services.GetRequiredService<IEntityCacheManager>().ResolveQueryExpiration([typeof(CacheRecord)]));

		Assert.Single(await fixture.Context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken));

		await fixture.ExecuteRawAsync("UPDATE CacheRecords SET Name = 'changed';", cancellationToken);
		await Task.Delay(TimeSpan.FromMilliseconds(400), cancellationToken);

		Assert.Equal("changed", Assert.Single(await fixture.Context.Set<CacheRecord>().AsNoTracking().NoCache().ToListAsync(cancellationToken)).Name);
		Assert.Equal("changed", Assert.Single(await fixture.Context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken)).Name);
	}

	[Fact]
	public async Task SaveChanges_AfterFailure_NextSuccessfulSaveInvalidatesCache()
	{
		var cancellationToken = TestContext.Current.CancellationToken;
		await using var fixture = await Fixture.CreateAsync(cancellationToken);
		var record = await fixture.Context.Set<CacheRecord>().SingleAsync(cancellationToken);

		// 预热查询缓存。
		_ = await fixture.Context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken);

		var invalid = new CacheRecord { Id = Guid.NewGuid(), Name = null! };
		fixture.Context.Add(invalid);
		await Assert.ThrowsAsync<DbUpdateException>(() => fixture.Context.SaveChangesAsync(cancellationToken));
		fixture.Context.Entry(invalid).State = EntityState.Detached;

		record.Name = "after-failure";
		await fixture.Context.SaveChangesAsync(cancellationToken);

		Assert.Equal("after-failure", Assert.Single(await fixture.Context.Set<CacheRecord>().AsNoTracking().ToListAsync(cancellationToken)).Name);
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

		public ServiceProvider Services => _services;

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
				Offset = new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.FromHours(8)),
				Small = 7,
				Big = 1234567890123,
				Ratio = 1.5f,
				Score = 2.25d,
				Duration = TimeSpan.FromMinutes(3),
				Day = new DateOnly(2024, 1, 2),
				Moment = new TimeOnly(3, 4, 5),
				Code = 'X',
				OptionalNumber = 42,
				Flag = 5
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

		public short Small { get; set; }

		public long Big { get; set; }

		public float Ratio { get; set; }

		public double Score { get; set; }

		public TimeSpan Duration { get; set; }

		public DateOnly Day { get; set; }

		public TimeOnly Moment { get; set; }

		public char Code { get; set; }

		public int? OptionalNumber { get; set; }

		public byte Flag { get; set; }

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
