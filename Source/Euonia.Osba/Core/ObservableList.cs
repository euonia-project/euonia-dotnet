using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 表示一个对象集合，当项被添加、移除或整个列表被刷新时通知侦听器动态更改，
/// 并提供集合或其项繁忙状态更改的通知。
/// </summary>
/// <remarks>
/// ObservableList{T} 通过提供对子对象更改和繁忙状态通知的额外支持来扩展 ObservableCollection{T}。
/// 这使得它适用于 UI 元素需要与底层数据保持同步并感知长时间运行操作的数据绑定场景。
/// 该集合可以在批量更新期间抑制更改通知，以提高性能并避免不必要的 UI 刷新。
/// 它还传播子项的属性和繁忙状态更改，实现更细粒度的更改跟踪。
/// 元素的插入、移除、替换和清空都会正确地附加或分离子项的事件钩子，
/// 确保被移出集合的元素不再引发通知，也不会泄漏对集合的引用。
/// </remarks>
/// <typeparam name="TItem">可观察列表中包含的元素类型。</typeparam>
public class ObservableList<TItem> : ObservableCollection<TItem>, INotifyBusy, IChildGraphNode, IObjectGraphNode
{
	/// <summary>
	/// 初始化 ObservableList 的新实例，该实例为空且具有默认的初始容量。
	/// </summary>
	public ObservableList()
	{
	}

	/// <summary>
	/// 使用指定的集合初始化 ObservableList 的新实例，并为每个项附加事件处理程序以监视其更改。
	/// </summary>
	/// <param name="collection">用于初始化列表的集合。</param>
	/// <remarks>
	/// 集合只会被枚举一次：先物化为列表再填充基类，随后为列表中的每个项附加事件钩子，
	/// 避免对一次性/惰性枚举集合重复枚举导致子项钩子丢失。
	/// </remarks>
	public ObservableList(IEnumerable<TItem> collection)
		: base(Materialize(collection))
	{
		foreach (var item in Items)
		{
			AddEventHooks(item);
		}
	}

	/// <summary>
	/// 记录已附加事件钩子的项及其在集合中的实例数（按引用计数）。
	/// </summary>
	/// <remarks>
	/// 同一实例可以被多次加入集合（<c>list.Add(x); list.Add(x);</c>）。
	/// 若只维护去重集合，从其中一个索引移除该实例就会整体退订——另一个索引上的同
	/// 一实例将<b>静默丢失钩子</b>（其后续变更不再触发 ChildChanged/BusyChanged）。
	/// 因此这里按「引用 → 出现次数」计数：0→1 订阅、1→0 退订，中间增减均不动事件。
	/// 计数器用引用相等比较（<see cref="ReferenceEqualityComparer{TItem}"/>），与去重语义一致。
	/// </remarks>
	private readonly Dictionary<object, int> _hookedItems = new(new ReferenceEqualityComparer<object>());

	/// <summary>
	/// 父对象链接；集合作为另一对象的属性时，集合变化与元素变化都要通知父对象。
	/// </summary>
	private readonly List<ChildGraphLink> _parentLinks = [];

	/// <summary>
	/// 父对象 + 父对象上持有本集合的属性。
	/// </summary>
	private sealed record ChildGraphLink(ObjectBase Parent, IPropertyInfo Property);

	/// <inheritdoc />
	public void AddParent(ObjectBase parent, IPropertyInfo property)
	{
		if (parent == null)
		{
			return;
		}

		if (_parentLinks.Any(link => ReferenceEquals(link.Parent, parent) && ReferenceEquals(link.Property, property)))
		{
			return;
		}

		_parentLinks.Add(new ChildGraphLink(parent, property));

		foreach (var item in Items)
		{
			AttachItemToParent(item, parent, property);
		}
	}

	/// <summary>
	/// 获取当前元素中可作为对象图节点的直接子项快照。
	/// </summary>
	/// <returns>按集合索引升序排列的子项；路径片段形如 <c>[0]</c>。</returns>
	/// <remarks>
	/// 只有实现了 <see cref="IObjectGraphNode"/> 的元素才参与图遍历（业务对象默认满足）。
	/// 原始类型等非图节点会被跳过，但后续元素的索引仍保持其在集合中的真实下标。
	/// </remarks>
	public IReadOnlyList<ObjectGraphChild> GetGraphChildren()
	{
		List<ObjectGraphChild>? children = null;
		for (var index = 0; index < Items.Count; index++)
		{
			var item = Items[index];
			if (item is not IObjectGraphNode)
			{
				continue;
			}

			(children ??= new List<ObjectGraphChild>()).Add(new ObjectGraphChild(item, $"[{index}]"));
		}

		return children == null ? Array.Empty<ObjectGraphChild>() : children;
	}

	/// <inheritdoc />
	public void RemoveParent(ObjectBase parent, IPropertyInfo property)
	{
		if (parent == null)
		{
			return;
		}

		for (var index = _parentLinks.Count - 1; index >= 0; index--)
		{
			var link = _parentLinks[index];
			if (ReferenceEquals(link.Parent, parent) && ReferenceEquals(link.Property, property))
			{
				_parentLinks.RemoveAt(index);
				break;
			}
		}

		foreach (var item in Items)
		{
			DetachItemFromParent(item, parent, property);
		}
	}

	/// <summary>
	/// 把元素挂到父对象上；元素本身是对象或嵌套容器时递归处理。
	/// </summary>
	private static void AttachItemToParent(TItem item, ObjectBase parent, IPropertyInfo property)
	{
		switch (item)
		{
			case ObjectBase child:
				child.AddParent(parent, property);
				break;
			case IChildGraphNode node:
				node.AddParent(parent, property);
				break;
		}
	}

	/// <summary>
	/// 从父对象上摘下元素。
	/// </summary>
	private static void DetachItemFromParent(TItem item, ObjectBase parent, IPropertyInfo property)
	{
		switch (item)
		{
			case ObjectBase child:
				child.RemoveParent(parent, property);
				break;
			case IChildGraphNode node:
				node.RemoveParent(parent, property);
				break;
		}
	}

	/// <summary>
	/// 集合内容变化时通知所有父对象。
	/// </summary>
	private void NotifyParents()
	{
		foreach (var link in _parentLinks)
		{
			link.Parent.NotifyChildChanged(link.Property);
		}
	}
	/// <summary>
	/// 将集合物化为列表，确保只枚举一次。
	/// </summary>
	/// <param name="collection">要物化的集合。</param>
	/// <returns>物化后的列表。</returns>
	private static List<TItem> Materialize(IEnumerable<TItem> collection)
	{
		ArgumentNullException.ThrowIfNull(collection);
		return collection.ToList();
	}

	/// <summary>
	/// 当集合中的子对象被更改时发生，通过事件参数提供有关更改的详细信息。
	/// </summary>
	/// <remarks>订阅此事件可在子对象被更新、移除或以其他方式修改时收到通知。
	/// 关联的 ObjectChangedEventArgs 实例包含有关特定更改的信息，例如受影响的对象和更改类型。
	/// 事件处理程序应检查事件参数以确定更改的性质并做出相应响应。</remarks>
	/// <remarks>
	/// 采用字段式事件（编译器生成 <c>Interlocked.CompareExchange</c> 循环）：
	/// 手写 <c>Delegate.Combine/Remove</c> 的读-改-写不是原子的，并发订阅/退订会静默丢失处理器。
	/// </remarks>
	public event EventHandler<ObjectChangedEventArgs>? ChildChanged;

	/// <summary>
	/// 获取或设置一个值，指示列表在其内容被修改时是否引发更改通知事件。
	/// </summary>
	/// <remarks>当设置为 <see langword="true"/> 时，列表会通知订阅者添加、移除或更新等更改。
	/// 这通常用于支持用户界面元素需要与底层数据保持同步的数据绑定场景。
	/// 将此属性设置为 <see langword="false"/> 会抑制这些通知，这可以在进行批量更新时提高性能。</remarks>
	public bool RaiseListChangedEvents { get; set; } = true;

	#region BusyChanged

	/// <summary>
	/// 指示对象繁忙状态已改变的事件。
	/// </summary>
	/// <remarks>
	/// 字段式事件：订阅/退订由编译器生成的 <c>Interlocked.CompareExchange</c> 循环保证原子，
	/// 并发订阅不会静默丢失处理器。
	/// </remarks>
	public event BusyChangedEventHandler? BusyChanged;

	/// <summary>
	/// 重写此方法以在 IsBusy 属性改变时收到通知。
	/// </summary>
	/// <param name="args">事件参数。</param>
	protected virtual void OnBusyChanged(BusyChangedEventArgs args)
	{
		BusyChanged?.Invoke(this, args);
	}

	/// <summary>
	/// 为特定属性引发 BusyChanged 事件。
	/// </summary>
	/// <param name="propertyName">属性名称。</param>
	/// <param name="busy">新的繁忙值。</param>
	protected void OnBusyChanged(string propertyName, bool busy)
	{
		OnBusyChanged(new BusyChangedEventArgs(propertyName, busy));
	}

	/// <summary>
	/// 获取一个值，指示实例当前是否正在执行长时间运行或后台操作。
	/// </summary>
	/// <remarks>使用此属性确定对象是否正在执行操作。这对于管理用户界面状态很有用，
	/// 例如在操作进行中禁用控件或显示进度指示器。</remarks>
	public virtual bool IsBusy => false;

	/// <summary>
	/// 获取一个值，指示当前实例是否正忙于处理任务。
	/// </summary>
	/// <remarks>此属性反映 IsBusy 属性的状态，提供一种便捷的方式来检查实例当前是否正在执行操作。</remarks>
	public virtual bool IsSelfBusy => IsBusy;

	#endregion

	/// <summary>
	/// 从集合中移除指定索引处的项，并分离任何关联的事件处理程序。
	/// </summary>
	/// <remarks>重写基础实现，以确保在删除项之前正确移除事件处理程序。
	/// 如果指定的索引超出范围，则抛出异常。</remarks>
	/// <param name="index">要从集合中移除的项的从零开始的索引。</param>
	protected override void RemoveItem(int index)
	{
		RemoveEventHooks(this[index]);
		base.RemoveItem(index);
	}

	/// <summary>
	/// 在给定索引处将指定项插入集合，并向该项附加事件处理程序。
	/// </summary>
	/// <remarks>此方法重写基础实现，以确保在插入后向项添加事件挂钩。
	/// 这允许集合响应由该项引发的事件。</remarks>
	/// <param name="index">应将项插入集合的从零开始的索引。</param>
	/// <param name="item">要插入并附加事件挂钩的项。</param>
	protected override void InsertItem(int index, TItem item)
	{
		base.InsertItem(index, item);
		AddEventHooks(item);
	}

	/// <summary>
	/// 替换集合中指定索引处的项，将事件钩子从旧项转移到新项。
	/// </summary>
	/// <remarks>此方法重写基础实现，以确保在替换项时先分离旧项的事件钩子，
	/// 再向新项附加事件钩子。旧项被移出集合后不再引发通知，也不会泄漏对集合的引用。
	/// 如果旧项和新项是同一个实例，钩子会被重新附加，保持订阅一次。</remarks>
	/// <param name="index">要替换项的从零开始的索引。</param>
	/// <param name="item">指定索引处的新值。</param>
	protected override void SetItem(int index, TItem item)
	{
		RemoveEventHooks(this[index]);
		base.SetItem(index, item);
		AddEventHooks(item);
	}

	/// <summary>
	/// 移除集合中的所有项，并分离所有已附加的事件处理程序。
	/// </summary>
	/// <remarks>此方法重写基础实现，因为基类 ClearItems 会直接清空内部列表，
	/// 不会逐个调用 RemoveItem。若不在此处分离钩子，被移除的元素将泄漏对集合的引用，
	/// 且其后续变化仍会误触发 ChildChanged 事件。</remarks>
	protected override void ClearItems()
	{
		foreach (var item in Items)
		{
			RemoveEventHooks(item);
		}

		base.ClearItems();
	}

	/// <summary>
	/// 在集合被修改时引发集合更改事件（如果启用了列表更改通知）。
	/// </summary>
	/// <remarks>重写基础实现，根据 RaiseListChangedEvents 属性的值有条件地引发集合更改通知。
	/// 如果 RaiseListChangedEvents 为 <see langword="true"/>，则引发基础事件；否则不发送任何通知。</remarks>
	/// <param name="e">包含集合中发生的更改信息的对象。</param>
	protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
	{
		if (RaiseListChangedEvents)
		{
			base.OnCollectionChanged(e);
			NotifyParents();
		}
	}

	/// <summary>
	/// 在集合的 Count 或 Item[] 属性值更改时引发 PropertyChanged 事件（如果启用了列表更改通知）。
	/// </summary>
	/// <remarks>重写基础实现，根据 RaiseListChangedEvents 属性的值有条件地引发属性更改通知，
	/// 与 OnCollectionChanged 保持一致。这使得抑制期间（例如批量更新）不会触发任何数据绑定刷新。</remarks>
	/// <param name="e">包含属性更改信息的对象。</param>
	protected override void OnPropertyChanged(PropertyChangedEventArgs e)
	{
		if (RaiseListChangedEvents)
		{
			base.OnPropertyChanged(e);
		}
	}

	/// <summary>
	/// 从项中移除事件挂钩。
	/// </summary>
	/// <param name="item">要移除事件挂钩的项。</param>
	/// <remarks>
	/// 按引用计数退订：只有该实例的最后一个引用被移出集合时才真正解除事件订阅。
	/// </remarks>
	protected virtual void RemoveEventHooks(TItem item)
	{
		if (item == null)
		{
			return;
		}

		if (!_hookedItems.TryGetValue(item, out var count))
		{
			return;
		}

		if (count > 1)
		{
			_hookedItems[item] = count - 1;
			return;
		}

		_hookedItems.Remove(item);

		if (item is INotifyBusy busy)
		{
			busy.BusyChanged -= OnItemBusyChanged;
		}

		if (item is INotifyPropertyChanged notifyPropertyChanged)
		{
			notifyPropertyChanged.PropertyChanged -= OnItemPropertyChanged;
		}

		foreach (var link in _parentLinks)
		{
			DetachItemFromParent(item, link.Parent, link.Property);
		}
	}

	/// <summary>
	/// 向指定项添加事件处理程序，以监视其繁忙状态和属性值的更改。
	/// </summary>
	/// <remarks>如果项实现 INotifyBusy，此方法订阅 BusyChanged 事件；如果项实现 INotifyPropertyChanged，
	/// 则订阅 PropertyChanged 事件。这些订阅使系统能够响应项状态或属性的更改。
	/// 同一实例的重复添加只在首个引用进入集合时订阅一次（按引用计数）。</remarks>
	/// <param name="item">要添加事件处理程序的项。此参数不能为 <c>null</c>；如果为 <c>null</c>，则不附加任何处理程序。</param>
	protected virtual void AddEventHooks(TItem item)
	{
		if (item == null)
		{
			return;
		}

		if (!_hookedItems.TryAdd(item, 1))
		{
			_hookedItems[item]++;
			return;
		}

		if (item is INotifyBusy notifyBusy)
		{
			notifyBusy.BusyChanged += OnItemBusyChanged;
		}

		if (item is INotifyPropertyChanged notifyPropertyChanged)
		{
			notifyPropertyChanged.PropertyChanged += OnItemPropertyChanged;
		}

		foreach (var link in _parentLinks)
		{
			AttachItemToParent(item, link.Parent, link.Property);
		}
	}

	/// <summary>
	/// 向集合添加一系列项，并在添加完成后引发一次
	/// <see cref="System.Collections.Specialized.NotifyCollectionChangedAction.Reset"/> 通知。
	/// </summary>
	/// <remarks>
	/// 添加过程中会抑制单个项的更改通知，全部添加完成后统一引发一次 Reset
	/// 及 Count/Item[] 属性更改，避免为每个项触发一次通知。
	/// </remarks>
	/// <param name="items">要添加的项。</param>
	/// <exception cref="ArgumentNullException">当 <paramref name="items"/> 为 <c>null</c> 时抛出。</exception>
	public void AddRange(IEnumerable<TItem> items)
	{
		ArgumentNullException.ThrowIfNull(items);

		using (SuppressListChangedEvents)
		{
			foreach (var item in items)
			{
				Add(item);
			}
		}

		OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
		OnPropertyChanged(new PropertyChangedEventArgs("Count"));
		OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
	}

	private void RaiseChildChanged(object? childObject, PropertyChangedEventArgs propertyChangedArgs, NotifyCollectionChangedEventArgs? collectionChangedArgs)
	{
		if (childObject is null)
		{
			return;
		}

		var args = new ObjectChangedEventArgs(childObject, propertyChangedArgs, collectionChangedArgs);
		OnChildChanged(args);
	}

	/// <summary>
	/// 引发通知订阅者子对象已更改的事件。
	/// </summary>
	/// <remarks>在派生类中重写此方法以在子对象更改时提供自定义处理。
	/// 确保适当管理事件订阅者以防止内存泄漏。</remarks>
	/// <param name="args">包含子对象更改信息的 <see cref="ObjectChangedEventArgs"/> 实例。</param>
	protected virtual void OnChildChanged(ObjectChangedEventArgs args)
	{
		ChildChanged?.Invoke(this, args);
	}

	#region Event Subscriptions

	private void OnItemBusyChanged(object sender, BusyChangedEventArgs e)
	{
		OnBusyChanged(e);
	}

	private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		RaiseChildChanged(sender, e, null);
	}

	#endregion

	/// <summary>
	/// 使用此对象在整段代码块中抑制 ListChangedEvents。
	/// 可以针对同一对象进行多层级嵌套。
	/// </summary>
	public IDisposable SuppressListChangedEvents => new SuppressListChangedEventsClass<TItem>(this);

	/// <summary>
	/// <![CDATA[为 ObservableList<T> 实例提供临时抑制更改通知的机制。]]>
	/// </summary>
	/// <remarks>
	/// <![CDATA[
	/// 使用此类可防止 ObservableList<T> 在执行多次更新时引发更改通知。
	/// 当实例被释放时，更改通知会自动恢复。这对于在批量操作期间提高性能并避免对数据绑定控件进行不必要的更新很有用。
	/// ]]>
	/// </remarks>
	/// <typeparam name="TList">可观察列表中包含的元素类型。</typeparam>
	private class SuppressListChangedEventsClass<TList> : IDisposable
	{
		private readonly ObservableList<TList> _listObject;
		private readonly bool _initialRaiseListChangedEvents;

		public SuppressListChangedEventsClass(ObservableList<TList> listObject)
		{
			_listObject = listObject;
			_initialRaiseListChangedEvents = listObject.RaiseListChangedEvents;
			listObject.RaiseListChangedEvents = false;
		}

		public void Dispose()
		{
			_listObject.RaiseListChangedEvents = _initialRaiseListChangedEvents;
		}
	}

	/// <summary>
	/// 基于引用相等性的比较器，用于按对象身份去重已经挂接事件钩子的项。
	/// </summary>
	private sealed class ReferenceEqualityComparer<T> : IEqualityComparer<T>
	{
		public bool Equals(T? x, T? y)
		{
			return ReferenceEquals(x, y);
		}

		public int GetHashCode(T obj)
		{
			return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
		}
	}
}
