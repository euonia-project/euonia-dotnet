namespace Nerosoft.Euonia.Application;

/// <summary>
/// 读取 <see cref="Castle.DynamicProxy.IInvocation.ReturnValue"/> 的异步任务值。
/// </summary>
/// <remarks>
/// 调用 <see cref="Castle.DynamicProxy.IInvocation.Proceed"/> 之后，任务方法的返回值按契约是
/// <see cref="Task"/>/<see cref="ValueTask"/> 或其泛型形式；这里用模式匹配同时完成非空与类型校验。
/// </remarks>
internal static class InvocationReturnValue
{
	private static string MissingTaskMessage => Resources.IDS_INVOCATION_RETURN_VALUE_TASK_REQUIRED;

	public static Task AsTask(object? value)
	{
		return value is Task task ? task : throw new InvalidOperationException(MissingTaskMessage);
	}

	public static Task<T> AsTask<T>(object? value)
	{
		return value is Task<T> task ? task : throw new InvalidOperationException(MissingTaskMessage);
	}

	public static ValueTask AsValueTask(object? value)
	{
		return value is ValueTask valueTask ? valueTask : throw new InvalidOperationException(MissingTaskMessage);
	}

	public static Task AsTask(object? value, bool isValueTask)
	{
		return isValueTask ? AsValueTask(value).AsTask() : AsTask(value);
	}

	public static Task<T> AsTask<T>(object? value, bool isValueTask)
	{
		return isValueTask
			? value is ValueTask<T> valueTask ? valueTask.AsTask() : throw new InvalidOperationException(MissingTaskMessage)
			: AsTask<T>(value);
	}
}
