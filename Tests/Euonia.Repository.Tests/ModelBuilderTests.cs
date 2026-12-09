using MongoDB.Bson.Serialization;
using Nerosoft.Euonia.Repository.Mongo;

namespace Nerosoft.Euonia.Repository.Tests;

/// <summary>
/// 针对 <see cref="ModelBuilder"/> 的 BSON 类映射注册行为测试。
/// </summary>
public class ModelBuilderTests
{
	/// <summary>
	/// 类型已被驱动或其他上下文注册类映射时，带显式键配置的 profile 必须快速失败，
	/// 不能静默跳过键/生成器等映射。
	/// </summary>
	[Fact]
	public void For_WhenClassMapAlreadyRegisteredWithExplicitProfile_Throws()
	{
		BsonClassMap.RegisterClassMap<PreMappedModel>(map => map.AutoMap());

		var builder = new ModelBuilder
		{
			OnConfigure = static (_, _) => { },
		};

		var exception = Assert.Throws<InvalidOperationException>(() =>
			builder.For<PreMappedModel>(profile => profile.HasKey(model => model.Id)));

		Assert.Contains("already registered", exception.Message, StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	/// 用于验证重复类映射注册行为的模型。
	/// </summary>
	private sealed class PreMappedModel
	{
		/// <summary>
		/// 获取或设置模型主键。
		/// </summary>
		public Guid Id { get; set; }
	}
}
