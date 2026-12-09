using Nerosoft.Euonia.Reflection;

namespace Nerosoft.Euonia.Core.Tests.Reflection;

/// <summary>
/// 针对 <see cref="PropertyAccessorCache{T}"/> 静态初始化的回归测试。
/// </summary>
public class PropertyAccessorCacheTests
{
	/// <summary>
	/// 类型包含索引器时不得让静态构造失败；普通属性仍应可正常获取。
	/// </summary>
	[Fact]
	public void Get_TypeWithIndexer_DoesNotFailTypeInitialization()
	{
		var expression = PropertyAccessorCache<IndexedModel>.Get(nameof(IndexedModel.Name));

		Assert.NotNull(expression);
		Assert.Null(PropertyAccessorCache<IndexedModel>.Get("Item"));
	}

	/// <summary>
	/// 同时包含普通属性与索引器的测试模型。
	/// </summary>
	private sealed class IndexedModel
	{
		/// <summary>
		/// 获取或设置普通属性。
		/// </summary>
		public string Name { get; set; } = string.Empty;

		/// <summary>
		/// 获取或设置索引器值。
		/// </summary>
		/// <param name="index">索引。</param>
		/// <returns>索引位置的值。</returns>
		public int this[int index]
		{
			get => index;
			set { }
		}
	}
}
