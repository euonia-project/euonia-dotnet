namespace Nerosoft.Euonia.Endpoint.Grpc;

/// <summary>
/// 描述一个 gRPC 方法与对应应用服务方法的授权元数据映射。
/// </summary>
public sealed class GrpcMethodAuthorizationDescriptor
{
	/// <summary>
	/// 初始化 <see cref="GrpcMethodAuthorizationDescriptor"/> 的新实例。
	/// </summary>
	/// <param name="methodPath">gRPC 方法完整路径，例如 <c>/Order/Get</c>。</param>
	/// <param name="serviceType">应用服务接口类型。</param>
	/// <param name="methodName">应用服务方法名称。</param>
	/// <param name="parameterTypes">
	/// 应用服务方法的参数类型顺序；用于在同名重载中精确定位授权特性。为 <c>null</c> 时仅支持唯一方法名。
	/// </param>
	public GrpcMethodAuthorizationDescriptor(string methodPath, Type serviceType, string methodName, IReadOnlyList<Type>? parameterTypes = null)
	{
		MethodPath = methodPath;
		ServiceType = serviceType;
		MethodName = methodName;
		ParameterTypes = parameterTypes;
	}

	/// <summary>
	/// 获取 gRPC 方法完整路径。
	/// </summary>
	public string MethodPath { get; }

	/// <summary>
	/// 获取应用服务接口类型。
	/// </summary>
	public Type ServiceType { get; }

	/// <summary>
	/// 获取应用服务方法名称。
	/// </summary>
	public string MethodName { get; }

	/// <summary>
	/// 获取应用服务方法的参数类型顺序；为 <c>null</c> 时表示未指定，仅支持唯一方法名。
	/// </summary>
	public IReadOnlyList<Type>? ParameterTypes { get; }
}
