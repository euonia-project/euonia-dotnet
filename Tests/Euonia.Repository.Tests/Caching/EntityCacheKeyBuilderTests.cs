using Microsoft.Extensions.DependencyInjection;
using Nerosoft.Euonia.Repository;

namespace Nerosoft.Euonia.Repository.Tests.Caching;

public class EntityCacheKeyBuilderTests
{
	private static IEntityCacheKeyBuilder CreateBuilder()
	{
		using var provider = new ServiceCollection()
		                     .AddEntityCache()
		                     .BuildServiceProvider();
		return provider.GetRequiredService<IEntityCacheKeyBuilder>();
	}

	private static EntityCacheKeyContext CreateContext(object key, Type? keyType = null, string? group = null)
	{
		return new EntityCacheKeyContext(typeof(KeyEntity), keyType ?? key.GetType(), key)
		{
			Prefix = "test:",
			Group = group,
			Separator = ":"
		};
	}

	[Fact]
	public void Build_SameInput_ReturnsSameKey()
	{
		var builder = CreateBuilder();
		var key = Guid.NewGuid();

		var first = builder.Build(CreateContext(key));
		var second = builder.Build(CreateContext(key));

		Assert.Equal(first, second);
	}

	[Fact]
	public void Build_DifferentKeyTypes_ReturnsDifferentKeys()
	{
		var builder = CreateBuilder();

		var withInt = builder.Build(CreateContext(1, typeof(int)));
		var withLong = builder.Build(CreateContext(1L, typeof(long)));

		Assert.NotEqual(withInt, withLong);
	}

	[Fact]
	public void Build_ByteArrayKeys_UseContentInsteadOfTypeName()
	{
		var builder = CreateBuilder();

		var first = builder.Build(CreateContext(new byte[] { 1, 2 }));
		var second = builder.Build(CreateContext(new byte[] { 1, 3 }));

		Assert.NotEqual(first, second);
	}

	[Fact]
	public void Build_DateTimeKeys_PreserveSubSecondTicks()
	{
		var builder = CreateBuilder();
		var value = new DateTime(2024, 1, 2, 3, 4, 5, 100, DateTimeKind.Utc);

		var first = builder.Build(CreateContext(value));
		var second = builder.Build(CreateContext(value.AddTicks(1)));

		Assert.NotEqual(first, second);
	}

	[Fact]
	public void Build_GroupAndKeyContainingSeparator_DoNotCollide()
	{
		var builder = CreateBuilder();

		var left = builder.Build(CreateContext("b:c", group: "a"));
		var right = builder.Build(CreateContext("c", group: "a:b"));

		Assert.NotEqual(left, right);
	}

	[Fact]
	public void Build_DifferentEntityTypes_ReturnsDifferentKeys()
	{
		var builder = CreateBuilder();
		var key = Guid.NewGuid();

		var first = builder.Build(new EntityCacheKeyContext(typeof(KeyEntity), typeof(Guid), key));
		var second = builder.Build(new EntityCacheKeyContext(typeof(OtherKeyEntity), typeof(Guid), key));

		Assert.NotEqual(first, second);
	}

	private sealed class KeyEntity : IEntity<Guid>
	{
		public Guid Id { get; set; }

		public object[] GetKeys() => [Id];
	}

	private sealed class OtherKeyEntity : IEntity<Guid>
	{
		public Guid Id { get; set; }

		public object[] GetKeys() => [Id];
	}
}
