namespace Nerosoft.Euonia.Core.Tests.Extensions;

/// <summary>
/// 针对 <see cref="InvalidOperationException"/> 检查方法的测试。
/// </summary>
public class ExtensionsExceptionTests
{
	[Fact]
	public void ThrowIfNull_WhenReferenceIsNull_ThrowsInvalidOperationException()
	{
		string? value = null;

		var exception = Assert.Throws<InvalidOperationException>(() => InvalidOperationException.ThrowIfNull(value, "值不能为 null。"));

		Assert.Equal("值不能为 null。", exception.Message);
	}

	[Fact]
	public void ThrowIfNull_WhenReferenceIsNotNull_DoesNotThrow()
	{
		const string value = "value";

		InvalidOperationException.ThrowIfNull(value, "值不能为 null。");
	}

	[Fact]
	public void ThrowIfNull_WhenNullableStructHasNoValue_ThrowsInvalidOperationException()
	{
		long? value = null;

		var exception = Assert.Throws<InvalidOperationException>(() => InvalidOperationException.ThrowIfNull(value, "值不能为 null。"));

		Assert.Equal("值不能为 null。", exception.Message);
	}

	[Fact]
	public void ThrowIfNull_WhenNullableStructHasValue_DoesNotThrow()
	{
		long? value = 42;

		InvalidOperationException.ThrowIfNull(value, "值不能为 null。");
	}

	[Fact]
	public void ThrowIf_WhenConditionIsTrue_ThrowsInvalidOperationException()
	{
		var exception = Assert.Throws<InvalidOperationException>(() => InvalidOperationException.ThrowIf(true, "条件不成立。"));

		Assert.Equal("条件不成立。", exception.Message);
	}

	[Fact]
	public void ThrowIf_WhenConditionIsFalse_DoesNotThrow()
	{
		InvalidOperationException.ThrowIf(false, "条件不成立。");
	}

	[Fact]
	public void ThrowIf_OnArgumentException_ThrowsArgumentException()
	{
		var exception = Assert.Throws<ArgumentException>(() => ArgumentException.ThrowIf(true, "参数无效。"));

		Assert.Equal("参数无效。", exception.Message);
	}

	[Fact]
	public void ThrowIf_WithFactory_UsesConfiguredException()
	{
		var exception = Assert.Throws<NotSupportedException>(() => NotSupportedException.ThrowIf(true, () => new NotSupportedException("不支持该操作。")));

		Assert.Equal("不支持该操作。", exception.Message);
	}
}
