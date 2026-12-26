using AutoMapper;
using Newtonsoft.Json;

namespace Nerosoft.Euonia.Mapping;

/// <summary>
/// 用于将 JSON 格式的 <see cref="string"/> 转换为 <typeparamref name="T"/> 类型的转换器。
/// </summary>
/// <typeparam name="T">反序列化的目标类型。</typeparam>
public class JsonValueConverter<T> : IValueConverter<string, T>
{
	/// <inheritdoc />
	public T Convert(string sourceMember, ResolutionContext context)
	{
		ArgumentException.ThrowIfNullOrEmpty(sourceMember);

		T? result;
		try
		{
			result = JsonConvert.DeserializeObject<T>(sourceMember);
		}
		catch (Exception ex)
		{
			throw new InvalidOperationException($"无法将 JSON 字符串反序列化为 {typeof(T).FullName}。", ex);
		}

		if (result is null)
		{
			throw new InvalidOperationException($"无法将 JSON 字符串反序列化为 {typeof(T).FullName}。");
		}

		return result;
	}
}
