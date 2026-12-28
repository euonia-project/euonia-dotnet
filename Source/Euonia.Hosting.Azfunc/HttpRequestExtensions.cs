using System.Diagnostics.CodeAnalysis;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Nerosoft.Euonia.Hosting.Azfunc;

/// <summary>
/// HTTP 函数请求的绑定辅助方法：按与 Webapi（MVC）一致的来源与命名规则读取
/// 路由、查询、请求头与 JSON 请求体参数。
/// </summary>
/// <remarks>
/// <para>
/// Azure Functions 原生绑定不支持枚举、复杂类型查询模型、重命名参数等 MVC 语义，
/// 因此函数统一接收 <see cref="HttpRequest"/>，再通过本类取值；解析失败按 MVC 的模型绑定失败处理为
/// HTTP 400（<see cref="HttpStatusException"/>），非 JSON 请求体的 <see cref="ReadBodyAsync{T}(HttpRequest)"/>
/// 返回 HTTP 415。
/// </para>
/// <para>
/// 标量解析规则与 <c>Euonia.Endpoint.Http</c> 的参数绑定保持一致：数字与日期使用不变文化，
/// <see cref="DateTime"/> 使用 <see cref="DateTimeStyles.RoundtripKind"/> 保留 UTC / 本地 / 未指定种类。
/// </para>
/// </remarks>
public static class HttpRequestExtensions
{
	/// <summary>
	/// 可写属性映射缓存：避免每次 <see cref="QueryModel{T}(HttpRequest)"/> 调用都反射扫描类型。
	/// </summary>
	private static readonly ConcurrentDictionary<Type, PropertyInfo[]> ModelProperties = new();

	/// <summary>
	/// 读取可选的查询参数。
	/// </summary>
	/// <typeparam name="T">目标类型。</typeparam>
	/// <param name="request">当前 HTTP 请求。</param>
	/// <param name="name">参数名。</param>
	/// <returns>参数值；参数缺失或为空时返回 <c>null</c>（值类型为目标类型的默认值）。</returns>
	/// <exception cref="HttpStatusException">参数值无法解析为目标类型时抛出 400。</exception>
	public static T? QueryValue<T>(this HttpRequest request, string name)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentException.ThrowIfNullOrWhiteSpace(name);

		return request.Query.TryGetValue(name, out var raw) && !IsEmpty(raw)
			       ? ParseRequired<T>(raw.ToString(), name)
			       : default;
	}

	/// <summary>
	/// 读取查询参数，缺失或为空时返回指定默认值。
	/// </summary>
	/// <typeparam name="T">目标类型。</typeparam>
	/// <param name="request">当前 HTTP 请求。</param>
	/// <param name="name">参数名。</param>
	/// <param name="defaultValue">参数缺失或为空时的默认值。</param>
	/// <returns>参数值或默认值。</returns>
	/// <exception cref="HttpStatusException">参数值无法解析为目标类型时抛出 400。</exception>
	public static T QueryValue<T>(this HttpRequest request, string name, T defaultValue)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentException.ThrowIfNullOrWhiteSpace(name);

		if (!request.Query.TryGetValue(name, out var raw) || IsEmpty(raw))
		{
			return defaultValue;
		}

		return ParseRequired<T>(raw.ToString(), name);
	}

	/// <summary>
	/// 读取必填的查询参数。
	/// </summary>
	/// <typeparam name="T">目标类型。</typeparam>
	/// <param name="request">当前 HTTP 请求。</param>
	/// <param name="name">参数名。</param>
	/// <returns>参数值。</returns>
	/// <exception cref="HttpStatusException">参数缺失、为空或格式无效时抛出 400。</exception>
	public static T QueryRequired<T>(this HttpRequest request, string name)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentException.ThrowIfNullOrWhiteSpace(name);

		if (!request.Query.TryGetValue(name, out var raw) || IsEmpty(raw))
		{
			throw new HttpStatusException(HttpStatusCode.BadRequest, string.Format(Resources.IDS_REQUIRED_QUERY_PARAMETER_MISSING, name));
		}

		return ParseRequired<T>(raw.ToString(), name);
	}

	/// <summary>
	/// 读取重复出现的查询参数（多值）。
	/// </summary>
	/// <typeparam name="T">元素类型。</typeparam>
	/// <param name="request">当前 HTTP 请求。</param>
	/// <param name="name">参数名。</param>
	/// <returns>解析后的集合；参数不存在时返回 <c>null</c>。</returns>
	/// <exception cref="HttpStatusException">任一值无法解析为 <typeparamref name="T"/> 时抛出 400。</exception>
	/// <remarks>
	/// 与 MVC 一致：既支持重复键（<c>roles=1&amp;roles=2</c>），也支持逗号分隔（<c>roles=1,2</c>）。
	/// </remarks>
	public static List<T>? QueryValues<T>(this HttpRequest request, string name)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentException.ThrowIfNullOrWhiteSpace(name);

		if (!request.Query.TryGetValue(name, out var values) || values.Count == 0)
		{
			return null;
		}

		return values
		       .SelectMany(value => (value ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		       .Select(value => ParseRequired<T>(value, name))
		       .ToList();
	}

	/// <summary>
	/// 以查询字符串绑定复杂类型（等价于 MVC 的 <c>[FromQuery]</c> 模型绑定）。
	/// </summary>
	/// <typeparam name="T">模型类型，需有公共无参构造函数。</typeparam>
	/// <param name="request">当前 HTTP 请求。</param>
	/// <returns>按属性名（不区分大小写）绑定的模型；缺失或为空的属性保留默认值。</returns>
	/// <exception cref="HttpStatusException">属性值无法解析为该属性类型时抛出 400。</exception>
	/// <remarks>
	/// 只绑定顶层公共可写属性，不处理嵌套复杂类型、数据注解校验与特性重命名。
	/// </remarks>
	public static T QueryModel<T>(this HttpRequest request)
		where T : new()
	{
		ArgumentNullException.ThrowIfNull(request);

		var model = new T();
		var properties = ModelProperties.GetOrAdd(
			typeof(T),
			static type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
			                   .Where(property => property.CanWrite)
			                   .ToArray());

		foreach (var property in properties)
		{
			var name = property.Name;
			if (!request.Query.TryGetValue(name, out var raw) || IsEmpty(raw))
			{
				continue;
			}

			try
			{
				property.SetValue(model, ParseRequired(property.PropertyType, raw.ToString(), name));
			}
			catch (HttpStatusException)
			{
				throw;
			}
			catch (Exception)
			{
				throw new HttpStatusException(HttpStatusCode.BadRequest, string.Format(Resources.IDS_PARAMETER_VALUE_INVALID, name, raw));
			}
		}

		return model;
	}

	/// <summary>
	/// 读取必填的路由参数。
	/// </summary>
	/// <typeparam name="T">目标类型。</typeparam>
	/// <param name="request">当前 HTTP 请求。</param>
	/// <param name="name">路由参数名。</param>
	/// <returns>参数值。</returns>
	/// <exception cref="HttpStatusException">参数缺失或格式无效时抛出 400。</exception>
	public static T RouteValue<T>(this HttpRequest request, string name)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentException.ThrowIfNullOrWhiteSpace(name);

		if (!request.RouteValues.TryGetValue(name, out var raw) || raw is null)
		{
			throw new HttpStatusException(HttpStatusCode.BadRequest, string.Format(Resources.IDS_REQUIRED_ROUTE_PARAMETER_MISSING, name));
		}

		return ParseRequired<T>(raw.ToString(), name);
	}

	/// <summary>
	/// 读取可选的请求头。
	/// </summary>
	/// <param name="request">当前 HTTP 请求。</param>
	/// <param name="name">请求头名称（不区分大小写）。</param>
	/// <returns>请求头的原始值；不存在时返回 <c>null</c>。</returns>
	public static string? HeaderValue(this HttpRequest request, string name)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentException.ThrowIfNullOrWhiteSpace(name);

		return request.Headers.TryGetValue(name, out var value) ? value.ToString() : null;
	}

	/// <summary>
	/// 读取 JSON 请求体。
	/// </summary>
	/// <typeparam name="T">请求体类型。</typeparam>
	/// <param name="request">当前 HTTP 请求。</param>
	/// <returns>反序列化后的请求体；请求体为空且 <typeparamref name="T"/> 为可空值类型（<see cref="Nullable{T}"/>）时返回默认值。</returns>
	/// <exception cref="HttpStatusException">
	/// 请求内容类型不是 JSON 时抛出 415；请求体为空（且类型不可空）、格式无效或反序列化为 <c>null</c> 时抛出 400。
	/// </exception>
	/// <remarks>
	/// 空请求体包括显式长度为 0 与分块传输（chunked）的空 body。反序列化使用 MVC 配置的
	/// <see cref="JsonOptions"/>，未注册 MVC 时回退到 Web 默认选项。
	/// </remarks>
	public static async Task<T> ReadBodyAsync<T>(this HttpRequest request)
	{
		ArgumentNullException.ThrowIfNull(request);

		var nullable = Nullable.GetUnderlyingType(typeof(T)) is not null;

		if (request.ContentLength == 0)
		{
			return EmptyBody<T>(nullable)!;
		}

		var contentType = request.ContentType;
		if (!string.IsNullOrEmpty(contentType) && !contentType.Contains("json", StringComparison.OrdinalIgnoreCase))
		{
			throw new HttpStatusException(HttpStatusCode.UnsupportedMediaType, string.Format(Resources.IDS_UNSUPPORTED_CONTENT_TYPE_JSON_REQUIRED, contentType));
		}

		try
		{
			T? body;
			if (request.ContentLength is null)
			{
				// 分块传输没有长度：先缓冲以识别空 body，使可空类型的空 body 语义与定长请求一致。
				using var buffer = new MemoryStream();
				await request.Body.CopyToAsync(buffer, request.HttpContext.RequestAborted).ConfigureAwait(false);
				if (buffer.Length == 0)
				{
					return EmptyBody<T>(nullable)!;
				}

				buffer.Position = 0;
				body = await JsonSerializer.DeserializeAsync<T>(buffer, GetJsonOptions(request), request.HttpContext.RequestAborted).ConfigureAwait(false);
			}
			else
			{
				body = await JsonSerializer.DeserializeAsync<T>(request.Body, GetJsonOptions(request), request.HttpContext.RequestAborted).ConfigureAwait(false);
			}

			return body is null ? EmptyBody<T>(nullable)! : body;
		}
		catch (JsonException exception)
		{
			throw new HttpStatusException(HttpStatusCode.BadRequest, string.Format(Resources.IDS_REQUEST_BODY_INVALID, exception.Message));
		}
	}

	/// <summary>
	/// 读取原始请求体文本（用于 Base64 上传等非 JSON 载荷）。
	/// </summary>
	/// <param name="request">当前 HTTP 请求。</param>
	/// <returns>请求体文本。</returns>
	public static async Task<string> ReadBodyTextAsync(this HttpRequest request)
	{
		ArgumentNullException.ThrowIfNull(request);

		using var reader = new StreamReader(request.Body);
		return await reader.ReadToEndAsync(request.HttpContext.RequestAborted).ConfigureAwait(false);
	}

	[return: MaybeNull]
	private static T EmptyBody<T>(bool nullable)
	{
		if (nullable)
		{
			return default;
		}

		throw new HttpStatusException(HttpStatusCode.BadRequest, Resources.IDS_REQUEST_BODY_REQUIRED);
	}

	private static bool IsEmpty(StringValues values)
	{
		return values.Count == 0 || string.IsNullOrEmpty(values.ToString());
	}

	/// <summary>
	/// 获取与 MVC 一致的 JSON 序列化选项。
	/// </summary>
	/// <param name="request">当前 HTTP 请求。</param>
	/// <returns>MVC 配置的选项；未注册 MVC 时使用 Web 默认值。</returns>
	private static JsonSerializerOptions GetJsonOptions(HttpRequest request)
	{
		var options = request.HttpContext.RequestServices?.GetService<IOptions<JsonOptions>>();
		return options?.Value.JsonSerializerOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
	}

	/// <summary>
	/// 解析必填值，失败时抛出 400。
	/// </summary>
	private static T ParseRequired<T>(string? raw, string name)
	{
		if (TryParse<T>(raw, out var value))
		{
			return value;
		}

		throw InvalidValue(name, raw);
	}

	/// <summary>
	/// 解析指定类型的必填值，失败时抛出 400。
	/// </summary>
	private static object? ParseRequired(Type type, string? raw, string name)
	{
		if (TryParse(type, raw, out var value))
		{
			return value;
		}

		throw InvalidValue(name, raw);
	}

	private static HttpStatusException InvalidValue(string name, string? raw)
	{
		return new HttpStatusException(HttpStatusCode.BadRequest, string.Format(Resources.IDS_PARAMETER_VALUE_INVALID, name, raw));
	}

	/// <summary>
	/// 解析目标类型的必填值。
	/// </summary>
	private static bool TryParse<T>(string? raw, [MaybeNullWhen(false)] out T value)
	{
		if (TryParse(typeof(T), raw, out var parsed) && parsed is T result)
		{
			value = result;
			return true;
		}

		value = default;
		return false;
	}

	/// <summary>
	/// 按 MVC 常用规则解析基础类型、可空类型、枚举、GUID、日期与字符串。
	/// </summary>
	private static bool TryParse(Type targetType, string? raw, out object? value)
	{
		value = null;

		if (raw is null)
		{
			return false;
		}

		var type = Nullable.GetUnderlyingType(targetType) ?? targetType;

		if (type == typeof(string))
		{
			value = raw;
			return true;
		}

		if (type == typeof(object))
		{
			value = raw;
			return true;
		}

		if (type == typeof(char))
		{
			if (raw.Length != 1)
			{
				return false;
			}

			value = raw[0];
			return true;
		}

		if (type == typeof(bool))
		{
			if (bool.TryParse(raw, out var boolean))
			{
				value = boolean;
				return true;
			}

			if (raw is "1" or "0")
			{
				value = raw == "1";
				return true;
			}

			return false;
		}

		if (type.IsEnum)
		{
			if (Enum.TryParse(type, raw, ignoreCase: true, out var enumValue))
			{
				value = enumValue;
				return true;
			}

			return false;
		}

		if (type == typeof(Guid))
		{
			if (Guid.TryParse(raw, out var guid))
			{
				value = guid;
				return true;
			}

			return false;
		}

		if (type == typeof(DateTime))
		{
			if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dateTime))
			{
				value = dateTime;
				return true;
			}

			return false;
		}

		if (type == typeof(DateTimeOffset))
		{
			if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateTimeOffset))
			{
				value = dateTimeOffset;
				return true;
			}

			return false;
		}

		if (type == typeof(DateOnly))
		{
			if (DateOnly.TryParse(raw, CultureInfo.InvariantCulture, out var dateOnly))
			{
				value = dateOnly;
				return true;
			}

			return false;
		}

		if (type == typeof(TimeOnly))
		{
			if (TimeOnly.TryParse(raw, CultureInfo.InvariantCulture, out var timeOnly))
			{
				value = timeOnly;
				return true;
			}

			return false;
		}

		if (type == typeof(TimeSpan))
		{
			if (TimeSpan.TryParse(raw, CultureInfo.InvariantCulture, out var timeSpan))
			{
				value = timeSpan;
				return true;
			}

			return false;
		}

		if (type == typeof(Uri))
		{
			if (Uri.TryCreate(raw, UriKind.RelativeOrAbsolute, out var uri))
			{
				value = uri;
				return true;
			}

			return false;
		}

		if (IsNumericType(type))
		{
			try
			{
				value = Convert.ChangeType(raw, type, CultureInfo.InvariantCulture);
				return true;
			}
			catch (Exception exception) when (exception is FormatException or InvalidCastException or OverflowException)
			{
				return false;
			}
		}

		return TryConvert(type, raw, out value);
	}

	private static bool IsNumericType(Type type)
	{
		return type == typeof(byte) || type == typeof(sbyte)
		       || type == typeof(short) || type == typeof(ushort)
		       || type == typeof(int) || type == typeof(uint)
		       || type == typeof(long) || type == typeof(ulong)
		       || type == typeof(float) || type == typeof(double)
		       || type == typeof(decimal);
	}

	/// <summary>
	/// 使用类型转换器解析其余类型。
	/// </summary>
	private static bool TryConvert(Type type, string raw, out object? value)
	{
		value = null;

		try
		{
			var converter = TypeDescriptor.GetConverter(type);
			if (!converter.CanConvertFrom(typeof(string)))
			{
				return false;
			}

			var converted = converter.ConvertFromInvariantString(raw);
			if (converted is null)
			{
				return false;
			}

			value = converted;
			return true;
		}
		catch (Exception exception) when (exception is FormatException or NotSupportedException or OverflowException or InvalidCastException or ArgumentException)
		{
			return false;
		}
	}
}
