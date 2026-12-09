using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Nerosoft.Euonia.Repository;

namespace Nerosoft.Euonia.Repository.Tests.Caching;

public class EntityCachePrimitivesTests
{
	private static IEntityCacheSerializer CreateSerializer()
	{
		return new ServiceCollection()
		       .AddEntityCache()
		       .BuildServiceProvider()
		       .GetRequiredService<IEntityCacheSerializer>();
	}

	private static IEntityCacheValueTransformer? CreateCompressionTransformer()
	{
		var provider = new ServiceCollection()
		               .AddLocalEntityCache(memoryConfigure: options => options.EnableCompression = true)
		               .BuildServiceProvider();
		return provider.GetRequiredService<IOptions<EntityCacheOptions>>().Value.ValueTransformer;
	}

	[Fact]
	public void Serializer_RoundTripsEntity()
	{
		var serializer = CreateSerializer();
		var entity = new SerializedEntity { Id = Guid.NewGuid(), Name = "value", Count = 3 };

		var deserialized = serializer.Deserialize<SerializedEntity>(serializer.Serialize(entity));

		Assert.NotNull(deserialized);
		Assert.Equal(entity.Id, deserialized!.Id);
		Assert.Equal(entity.Name, deserialized.Name);
		Assert.Equal(entity.Count, deserialized.Count);
	}

	[Fact]
	public void Serializer_EmptyPayload_ReturnsDefault()
	{
		var serializer = CreateSerializer();

		Assert.Null(serializer.Deserialize<SerializedEntity>([]));
	}

	[Fact]
	public void CompressionTransformer_RoundTripsPayload()
	{
		var transformer = CreateCompressionTransformer();
		Assert.NotNull(transformer);
		byte[] payload = [1, 2, 3, 4, 5];

		Assert.Equal(payload, transformer!.Decode(transformer.Encode(payload)));
	}

	[Fact]
	public void CompressionTransformer_EmptyPayload_ReturnsInput()
	{
		var transformer = CreateCompressionTransformer();
		Assert.NotNull(transformer);

		Assert.Empty(transformer!.Encode([]));
		Assert.Empty(transformer.Decode([]));
	}

	private sealed class SerializedEntity
	{
		public Guid Id { get; set; }

		public string Name { get; set; } = string.Empty;

		public int Count { get; set; }
	}
}
