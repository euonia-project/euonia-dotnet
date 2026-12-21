using Nerosoft.Euonia.Threading;

namespace Nerosoft.Euonia.Core.Tests.Threading;

/// <summary>
/// 针对 <see cref="StatefulMutex.InvalidateState"/> 并发推进的回归测试。
/// </summary>
public class StatefulMutexTests
{
	/// <summary>
	/// 并发推进状态时每次推进都应得到唯一的新状态，不能基于同一旧状态推进而丢失变化。
	/// </summary>
	[Fact]
	public async Task InvalidateState_Concurrent_ProducesUniqueStates()
	{
		using var mutex = new StatefulMutex();
		const int count = 2000;

		var states = await Task.WhenAll(Enumerable.Range(0, count).Select(_ => Task.Run(mutex.InvalidateState)));

		Assert.Equal(count, new HashSet<State>(states).Count);
		Assert.Contains(mutex.State, states);
	}
}
