using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;
using Nerosoft.Euonia.Repository.Mongo;

namespace Nerosoft.Euonia.Repository.Tests;

/// <summary>
/// 针对 Mongo 上下文注册与无键数据库解析行为的测试。
/// </summary>
public class MongoServiceRegistrationTests
{
	/// <summary>
	/// 只注册一个上下文时，无键 <see cref="IMongoDatabase"/> 仍可兼容解析。
	/// </summary>
	[Fact]
	public void SingleContext_ResolvesKeylessDatabase()
	{
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddMongoDbContext<SingleContext>(options => options.UseConnection("mongodb://localhost:27017").UseDatabase("single"));

		using var provider = services.BuildServiceProvider();
		var database = provider.GetRequiredService<IMongoDatabase>();

		Assert.Equal("single", database.DatabaseNamespace.DatabaseName);
	}

	/// <summary>
	/// 注册多个上下文后，无键 <see cref="IMongoDatabase"/> 是歧义的，必须明确失败而不是静默采用最后注册者。
	/// </summary>
	[Fact]
	public void MultipleContexts_KeylessDatabaseIsAmbiguous()
	{
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddMongoDbContext<FirstContext>(options => options.UseConnection("mongodb://localhost:27017").UseDatabase("first"));
		services.AddMongoDbContext<SecondContext>(options => options.UseConnection("mongodb://localhost:27017").UseDatabase("second"));

		using var provider = services.BuildServiceProvider();
		var exception = Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IMongoDatabase>());

		Assert.Contains("ambiguous", exception.Message, StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	/// 单上下文测试类型。
	/// </summary>
	private sealed class SingleContext : DataContextBase<SingleContext>
	{
		public SingleContext(IMongoDatabase database)
			: base(database, NullLoggerFactory.Instance)
		{
		}

		protected override bool EnabledPublishEvents => false;
	}

	/// <summary>
	/// 多上下文测试类型之一。
	/// </summary>
	private sealed class FirstContext : DataContextBase<FirstContext>
	{
		public FirstContext(IMongoDatabase database)
			: base(database, NullLoggerFactory.Instance)
		{
		}

		protected override bool EnabledPublishEvents => false;
	}

	/// <summary>
	/// 多上下文测试类型之二。
	/// </summary>
	private sealed class SecondContext : DataContextBase<SecondContext>
	{
		public SecondContext(IMongoDatabase database)
			: base(database, NullLoggerFactory.Instance)
		{
		}

		protected override bool EnabledPublishEvents => false;
	}
}
