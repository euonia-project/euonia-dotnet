namespace Nerosoft.Euonia.Caching.Tests;

/// <summary>
/// 针对 <see cref="Nerosoft.Euonia.Caching.Memory.MemoryCacheService"/> 的测试。
/// </summary>
public class MemoryCacheServiceTest
{
	private readonly ICacheService _service;

	/// <summary>
	/// 注入待测缓存服务。
	/// </summary>
	public MemoryCacheServiceTest(ICacheService service)
	{
		_service = service;
	}

	/// <summary>
	/// 验证 <c>GetOrAdd</c> 仅首次执行工厂并缓存结果，后续调用直接返回缓存值。
	/// </summary>
	[Fact]
	public void TestGetOrAdd_ShouldReturnValueAndCacheIt()
	{
		var key = nameof(TestGetOrAdd_ShouldReturnValueAndCacheIt);
		var factoryCalls = 0;

		var first = _service.GetOrAdd(key, () =>
		{
			Interlocked.Increment(ref factoryCalls);
			return "value-1";
		});

		var second = _service.GetOrAdd(key, () =>
		{
			Interlocked.Increment(ref factoryCalls);
			return "value-2";
		});

		Assert.Equal("value-1", first);
		Assert.Equal("value-1", second);
		Assert.Equal(1, factoryCalls);
	}

	/// <summary>
	/// 验证 <c>AddOrUpdate</c> 会覆盖已有值并返回更新后的值。
	/// </summary>
	[Fact]
	public void TestAddOrUpdate_ShouldUpdateExistingValue()
	{
		var key = nameof(TestAddOrUpdate_ShouldUpdateExistingValue);

		_service.AddOrUpdate(key, "old-value");
		var updated = _service.AddOrUpdate(key, "new-value");

		Assert.Equal("new-value", updated);
		Assert.Equal("new-value", _service.Get<string>(key));
	}

	/// <summary>
	/// 验证 <c>TryGet</c> 对已存在的键返回 <c>true</c> 与缓存值。
	/// </summary>
	[Fact]
	public void TestTryGet_ShouldReturnCachedValue()
	{
		var key = nameof(TestTryGet_ShouldReturnCachedValue);

		_service.AddOrUpdate(key, "cached-value");

		var found = _service.TryGet<string>(key, out var value);

		Assert.True(found);
		Assert.Equal("cached-value", value);
	}

	/// <summary>
	/// 验证键不存在时 <c>TryGet</c> 返回 <c>false</c>，输出值为 <c>null</c>。
	/// </summary>
	[Fact]
	public void TestTryGet_ShouldReturnFalse_WhenKeyDoesNotExist()
	{
		var found = _service.TryGet<string>(nameof(TestTryGet_ShouldReturnFalse_WhenKeyDoesNotExist), out var value);

		Assert.False(found);
		Assert.Null(value);
	}

	/// <summary>
	/// 验证 <c>Remove</c> 删除条目并返回 <c>true</c>，之后无法再读取该条目。
	/// </summary>
	[Fact]
	public void TestRemove_ShouldRemoveValue()
	{
		var key = nameof(TestRemove_ShouldRemoveValue);

		_service.AddOrUpdate(key, "to-remove");

		var removed = _service.Remove<string>(key);

		Assert.True(removed);
		Assert.False(_service.TryGet<string>(key, out _));
	}

	/// <summary>
	/// 验证异步 <c>TryGetAsync</c> 返回存在标志与缓存值。
	/// </summary>
	[Fact]
	public async Task TestTryGetAsync_ShouldReturnValueAndFlag()
	{
		var key = nameof(TestTryGetAsync_ShouldReturnValueAndFlag);

		_service.AddOrUpdate(key, "async-value");

		var (found, value) = await _service.TryGetAsync<string>(key, TestContext.Current.CancellationToken);

		Assert.True(found);
		Assert.Equal("async-value", value);
	}

	/// <summary>
	/// 验证并发 <c>GetOrAddAsync</c> 在缓存写入完成前到达的调用共享同一次工厂执行，不会在飞行结束与缓存写入之间重复执行。
	/// </summary>
	[Fact]
	public async Task TestGetOrAddAsync_ConcurrentCallers_ExecuteFactoryOnce()
	{
		var key = nameof(TestGetOrAddAsync_ConcurrentCallers_ExecuteFactoryOnce);
		var factoryCalls = 0;

		var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => _service.GetOrAddAsync(key, async () =>
		{
			Interlocked.Increment(ref factoryCalls);
			await Task.Delay(20, TestContext.Current.CancellationToken);
			return "shared-value";
		}, cancellationToken: TestContext.Current.CancellationToken)));

		Assert.All(results, value => Assert.Equal("shared-value", value));
		Assert.Equal(1, factoryCalls);
	}

	/// <summary>
	/// 验证异步 <c>GetOrAddAsync</c> 仅执行一次工厂并缓存结果。
	/// </summary>
	[Fact]
	public async Task TestGetOrAddAsync_ShouldCacheValue()
	{
		var key = nameof(TestGetOrAddAsync_ShouldCacheValue);
		var factoryCalls = 0;

		var first = await _service.GetOrAddAsync(key, async () =>
		{
			Interlocked.Increment(ref factoryCalls);
			await Task.Yield();
			return "async-value";
		}, cancellationToken: TestContext.Current.CancellationToken);

		var second = await _service.GetOrAddAsync(key, async () =>
		{
			Interlocked.Increment(ref factoryCalls);
			await Task.Yield();
			return "another-value";
		}, cancellationToken: TestContext.Current.CancellationToken);

		Assert.Equal("async-value", first);
		Assert.Equal("async-value", second);
		Assert.Equal(1, factoryCalls);
	}

	/// <summary>
	/// 验证异步 <c>AddOrUpdateAsync</c> 写入并返回新值，且可同步读回。
	/// </summary>
	[Fact]
	public async Task TestAddOrUpdateAsync_ShouldUpdateValue()
	{
		var key = nameof(TestAddOrUpdateAsync_ShouldUpdateValue);

		var updated = await _service.AddOrUpdateAsync(key, async () =>
		{
			await Task.Yield();
			return "updated-value";
		}, cancellationToken: TestContext.Current.CancellationToken);

		Assert.Equal("updated-value", updated);
		Assert.Equal("updated-value", _service.Get<string>(key));
	}

	/// <summary>
	/// 验证带超时的 <c>GetOrAdd</c> 条目在超时后被移除。
	/// </summary>
	[Fact]
	public async Task TestGetOrAdd_ShouldExpireAfterTimeout()
	{
		var key = nameof(TestGetOrAdd_ShouldExpireAfterTimeout);

		_service.GetOrAdd(key, () => "expiring-value", TimeSpan.FromMilliseconds(300));

		Assert.True(_service.TryGet<string>(key, out _));

		var expired = false;
		var deadline = DateTime.UtcNow.AddSeconds(5);
		while (DateTime.UtcNow < deadline)
		{
			if (!_service.TryGet<string>(key, out _))
			{
				expired = true;
				break;
			}

			await Task.Delay(50, TestContext.Current.CancellationToken);
		}

		Assert.True(expired, "The cache item should have expired after the configured timeout.");
	}

	/// <summary>
	/// 验证已过绝对过期时间的条目不会被重新写入后“复活”（TTL 不能因缓存提升/重写而重新计时）。
	/// </summary>
	[Fact]
	public void TestAddOrUpdate_WithAbsoluteItemAlreadyExpired_ShouldNotBeServed()
	{
		var key = nameof(TestAddOrUpdate_WithAbsoluteItemAlreadyExpired_ShouldNotBeServed);

		// 模拟从下层句柄提升上来的条目：绝对过期模式，但创建时间已超过超时时间。
		var item = new CacheItem<string>(key, "expired-value", CacheExpirationMode.Absolute, TimeSpan.FromMilliseconds(200))
			.WithCreated(DateTime.UtcNow.AddSeconds(-1));

		_service.AddOrUpdate(item);

		Assert.False(_service.TryGet<string>(key, out _), "An item past its absolute expiration must not be served again.");
	}

	/// <summary>
	/// 验证滑动过期条目在被持续访问时不会过期（读取本身必须刷新滑动窗口）。
	/// </summary>
	[Fact]
	public async Task TestTryGet_WithSlidingExpiration_ShouldRefreshOnAccess()
	{
		var key = nameof(TestTryGet_WithSlidingExpiration_ShouldRefreshOnAccess);

		_service.AddOrUpdate(new CacheItem<string>(key, "sliding-value", CacheExpirationMode.Sliding, TimeSpan.FromSeconds(1)));

		var deadline = DateTime.UtcNow.AddSeconds(2.5);
		while (DateTime.UtcNow < deadline)
		{
			Assert.True(_service.TryGet<string>(key, out _), "A sliding item must stay alive while it keeps being accessed.");
			await Task.Delay(300, TestContext.Current.CancellationToken);
		}
	}
}
