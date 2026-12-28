using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 表示一个字典，当添加、移除或更新项时提供更改通知，并支持在批量操作期间抑制更改事件。
/// </summary>
/// <remarks>
/// ObservableDictionary{TKey, TValue} 扩展了标准 Dictionary{TKey, TValue}，在其内容更改时引发事件，
/// 使其适用于数据绑定或跟踪集合更改等场景。在批量更新期间可以临时抑制更改通知以优化性能。
/// 该类还实现繁忙状态通知，以指示长时间运行的操作正在进行中。
/// 索引器、Add、TryAdd、Remove、Remove{key, value} 和 Clear 等修改操作都会引发更改通知。
/// 注意：由于 Dictionary{TKey, TValue} 的成员不可重写，通知仅在通过
/// ObservableDictionary{TKey, TValue} 类型的引用执行修改时引发；若通过基类
/// Dictionary{TKey, TValue} 引用执行修改，则不会引发通知。
/// </remarks>
/// <typeparam name="TKey">字典中键的类型。</typeparam>
/// <typeparam name="TValue">字典中值的类型。</typeparam>
public class ObservableDictionary<TKey, TValue> : Dictionary<TKey, TValue>, INotifyBusy, IChildGraphNode, IObjectGraphNode
	where TKey : notnull
{
	/// <summary>
	/// 获取或设置一个值，指示 ObservableDictionary 在子项被修改时是否应引发更改通知。
	/// </summary>
	public bool RaiseItemChangedEvents { get; set; } = true;

	/// <summary>
	/// 父对象链接；字典作为另一对象的属性时，字典变化与值变化都要通知父对象。
	/// </summary>
	private readonly List<ChildGraphLink> _parentLinks = [];

	/// <summary>
	/// 父对象 + 父对象上持有本字典的属性。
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

		foreach (var value in Values)
		{
			AttachValue(value, parent, property);
		}
	}

	/// <summary>
	/// 获取当前值中可作为对象图节点的直接子项快照。
	/// </summary>
	/// <returns>按字典枚举顺序排列的子项；路径片段形如 <c>[key]</c>。</returns>
	/// <remarks>
	/// 只有实现了 <see cref="IObjectGraphNode"/> 的值才参与图遍历（业务对象默认满足）。
	/// 键按不变文化格式化到路径片段中，仅用于错误定位，不用于反解析。
	/// </remarks>
	public IReadOnlyList<ObjectGraphChild> GetGraphChildren()
	{
		List<ObjectGraphChild>? children = null;
		foreach (var pair in this)
		{
			if (pair.Value is not IObjectGraphNode)
			{
				continue;
			}

			var key = Convert.ToString(pair.Key, CultureInfo.InvariantCulture) ?? string.Empty;
			(children ??= new List<ObjectGraphChild>()).Add(new ObjectGraphChild(pair.Value, $"[{key}]"));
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

		foreach (var value in Values)
		{
			DetachValue(value, parent, property);
		}
	}

	/// <summary>
	/// 把值挂到父对象上；值本身是对象或嵌套容器时递归处理。
	/// </summary>
	private static void AttachValue(TValue value, ObjectBase parent, IPropertyInfo property)
	{
		switch (value)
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
	/// 从父对象上摘下值。
	/// </summary>
	private static void DetachValue(TValue? value, ObjectBase parent, IPropertyInfo property)
	{
		switch (value)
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
	/// 判断值是否仍被其他键引用；同一实例放在多个键下时不能提前解链。
	/// </summary>
	private bool ContainsValueReference(TValue? value)
	{
		foreach (var candidate in Values)
		{
			if (ReferenceEquals(candidate, value))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// 字典内容变化时通知所有父对象。
	/// </summary>
	private void NotifyParents()
	{
		foreach (var link in _parentLinks)
		{
			link.Parent.NotifyChildChanged(link.Property);
		}
	}

	/// <summary>
	/// 当字典中的项被添加、移除或更新时发生。
	/// </summary>
	/// <remarks>附加到此事件的处理程序会在 DictionaryChangedEventArgs 参数中接收受影响的键、
	/// 更改类型以及旧值和新值。当 RaiseItemChangedEvents 为 <see langword="false"/> 时（例如在抑制批量操作期间），不会引发此事件。</remarks>
	/// <remarks>
	/// 字段式事件：订阅/退订由编译器生成的 <c>Interlocked.CompareExchange</c> 循环保证原子，
	/// 并发订阅不会静默丢失处理器。
	/// </remarks>
	public event DictionaryChangedEventHandler<TKey, TValue>? ItemChanged;

	/// <summary>
	/// 引发 ItemChanged 事件。
	/// </summary>
	/// <remarks>当 RaiseItemChangedEvents 为 <see langword="false"/> 时不引发事件。
	/// 派生类可以重写此方法以拦截或自定义更改通知。</remarks>
	/// <param name="key">受更改影响的键。</param>
	/// <param name="action">发生的更改类型。</param>
	/// <param name="oldValue">更改前与键关联的值。</param>
	/// <param name="newValue">更改后与键关联的值。</param>
	protected virtual void OnItemChanged(TKey? key, DictionaryChangedAction action, TValue? oldValue, TValue? newValue)
	{
		if (RaiseItemChangedEvents)
		{
			ItemChanged?.Invoke(this, new DictionaryChangedEventArgs<TKey, TValue>(key, action, oldValue, newValue));
		}

		// 父对象脏状态与 UI 通知是两件事：即使调用方抑制了 ItemChanged，父对象仍应知道字典变了。
		NotifyParents();
	}

	#region BusyChanged

	/// <summary>
	/// 指示对象繁忙状态已改变的事件。
	/// </summary>
	/// <remarks>
	/// 字段式事件：订阅/退订由编译器生成的 <c>Interlocked.CompareExchange</c> 循环保证原子。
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

	#region Overriding

	/// <summary>
	/// 获取或设置与指定键关联的值。
	/// </summary>
	/// <remarks>如果设置的值与现有值不同，则引发 Update 更改事件；如果键不存在，则添加新条目并引发 Add 事件。
	/// 如果新旧值相同，则不引发任何事件。</remarks>
	/// <param name="key">要获取或设置其值的键。</param>
	/// <returns>与指定键关联的值。</returns>
	public new TValue this[TKey key]
	{
		get => base[key];
		set
		{
			DictionaryChangedEventArgs<TKey, TValue> eventArgs;

			if (TryGetValue(key, out var oldValue))
			{
				if (EqualityComparer<TValue>.Default.Equals(oldValue, value))
				{
					return; // No change, so don't raise event
				}

				eventArgs = new DictionaryChangedEventArgs<TKey, TValue>(key, DictionaryChangedAction.Update, oldValue, value);
			}
			else
			{
				eventArgs = new DictionaryChangedEventArgs<TKey, TValue>(key, DictionaryChangedAction.Add, default, value);
			}

			var replaced = eventArgs.Action == DictionaryChangedAction.Update;
			base[key] = value;

			foreach (var link in _parentLinks)
			{
				if (replaced && !ContainsValueReference(eventArgs.OldValue))
				{
					DetachValue(eventArgs.OldValue, link.Parent, link.Property);
				}

				AttachValue(value, link.Parent, link.Property);
			}

			OnItemChanged(eventArgs.Key, eventArgs.Action, eventArgs.OldValue, eventArgs.NewValue);
		}
	}

	/// <summary>
	/// 向字典中添加指定的键和值，并在添加后引发项更改事件。
	/// </summary>
	/// <remarks>如果已存在相同键的元素，则抛出异常，且不引发任何事件。</remarks>
	/// <param name="key">要添加元素的键。不能为 <c>null</c>。</param>
	/// <param name="value">要添加元素的值。如果字典允许 <c>null</c> 值，则可以为 <c>null</c>。</param>
	public new void Add(TKey key, TValue value)
	{
		base.Add(key, value);

		foreach (var link in _parentLinks)
		{
			AttachValue(value, link.Parent, link.Property);
		}

		OnItemChanged(key, DictionaryChangedAction.Add, default, value);
	}

	/// <summary>
	/// 尝试向字典中添加指定的键和值（如果该键尚不存在），并在添加后引发项更改事件。
	/// </summary>
	/// <remarks>如果键已存在，则不执行任何操作并返回 <see langword="false"/>；
	/// 否则添加条目、引发 Add 事件并返回 <see langword="true"/>。</remarks>
	/// <param name="key">要添加元素的键。不能为 <c>null</c>。</param>
	/// <param name="value">要添加元素的值。如果字典允许 <c>null</c> 值，则可以为 <c>null</c>。</param>
	/// <returns>如果键尚不存在且成功添加元素，则为 <see langword="true"/>；否则为 <see langword="false"/>。</returns>
	public new bool TryAdd(TKey key, TValue value)
	{
		if (!base.TryAdd(key, value))
		{
			return false;
		}

		foreach (var link in _parentLinks)
		{
			AttachValue(value, link.Parent, link.Property);
		}

		OnItemChanged(key, DictionaryChangedAction.Add, default, value);
		return true;
	}

	/// <summary>
	/// 从字典中移除具有指定键的元素。
	/// </summary>
	/// <remarks>如果成功移除元素，则引发 Remove 更改事件；如果键不存在，则返回 <see langword="false"/> 且不引发事件。</remarks>
	/// <param name="key">要移除元素的键。</param>
	/// <returns>如果成功找到并移除元素，则为 <c>true</c>；否则为 <c>false</c>。</returns>
	public new bool Remove(TKey key)
	{
		var result = base.Remove(key, out var value);
		if (result)
		{
			if (!ContainsValueReference(value))
			{
				foreach (var link in _parentLinks)
				{
					DetachValue(value, link.Parent, link.Property);
				}
			}

			OnItemChanged(key, DictionaryChangedAction.Remove, value, default);
		}

		return result;
	}

	/// <summary>
	/// 从字典中移除具有指定键的元素，并返回被移除元素的值。
	/// </summary>
	/// <remarks>如果成功移除元素，则引发 Remove 更改事件；如果键不存在，则返回 <see langword="false"/> 且不引发事件。</remarks>
	/// <param name="key">要移除元素的键。</param>
	/// <param name="value">当此方法返回时，如果找到并移除了该键，则包含被移除元素的值；否则包含 TValue 类型的默认值。</param>
	/// <returns>如果成功找到并移除元素，则为 <c>true</c>；否则为 <c>false</c>。</returns>
	public new bool Remove(TKey key, [MaybeNullWhen(false)] out TValue value)
	{
		var result = base.Remove(key, out value);
		if (result)
		{
			if (!ContainsValueReference(value))
			{
				foreach (var link in _parentLinks)
				{
					DetachValue(value, link.Parent, link.Property);
				}
			}

			OnItemChanged(key, DictionaryChangedAction.Remove, value, default);
		}

		return result;
	}

	/// <summary>
	/// 从字典中移除所有键和值，并引发 Clear 更改事件。
	/// </summary>
	/// <remarks>如果字典为空，则不引发任何事件。</remarks>
	public new void Clear()
	{
		if (Count == 0)
		{
			return;
		}

		foreach (var value in Values)
		{
			foreach (var link in _parentLinks)
			{
				DetachValue(value, link.Parent, link.Property);
			}
		}

		base.Clear();
		OnItemChanged(default, DictionaryChangedAction.Clear, default, default);
	}

	/// <summary>
	/// 如果指定的键尚不存在，则使用指定的值生成新条目，并在添加后引发 Add 更改事件。
	/// </summary>
	/// <remarks>
	/// 如果键已存在，则返回现有值且不引发任何事件；否则添加新条目、引发 Add 事件并返回新生成的值。
	/// </remarks>
	/// <param name="key">要检索或添加其值的键。不能为 <c>null</c>。</param>
	/// <param name="value">键不存在时要添加的值。</param>
	/// <returns>与键关联的现有值，或新添加的值。</returns>
	public TValue GetOrAdd(TKey key, TValue value)
	{
		return GetOrAdd(key, _ => value);
	}

	/// <summary>
	/// 如果指定的键尚不存在，则使用指定工厂生成新条目，并在添加后引发 Add 更改事件。
	/// </summary>
	/// <remarks>
	/// 如果键已存在，则返回现有值且不引发任何事件；否则通过工厂生成值、添加新条目、引发 Add 事件并返回。
	/// 当另一个并发线程先完成了添加时，返回该线程已添加的值。
	/// </remarks>
	/// <param name="key">要检索或添加其值的键。不能为 <c>null</c>。</param>
	/// <param name="valueFactory">为不存在的键生成值的工厂。不能为 <c>null</c>。</param>
	/// <returns>与键关联的现有值，或新生成并添加的值。</returns>
	public TValue GetOrAdd(TKey key, Func<TKey, TValue> valueFactory)
	{
		ArgumentNullException.ThrowIfNull(valueFactory);

		if (TryGetValue(key, out var existing))
		{
			return existing;
		}

		var value = valueFactory(key);
		if (TryAdd(key, value))
		{
			return value;
		}

		return this[key];
	}

	#endregion

	/// <summary>
	/// 使用此对象在整段代码块中抑制 ItemChangedEvents。
	/// 可以针对同一对象进行多层级嵌套。
	/// </summary>
	public IDisposable SuppressItemChangedEvents => new SuppressItemChangedEventsClass(this);

	/// <summary>
	/// <![CDATA[为 ObservableDictionary<TKey, TValue> 实例提供临时抑制更改通知的机制。]]>
	/// </summary>
	/// <remarks>
	/// <![CDATA[
	/// 使用此类可防止 ObservableDictionary<TKey, TValue> 在执行多次更新时引发更改通知。
	/// 当实例被释放时，更改通知会自动恢复。这对于在批量操作期间提高性能并避免对数据绑定控件进行不必要的更新很有用。
	/// ]]>
	/// </remarks>
	private class SuppressItemChangedEventsClass : IDisposable
	{
		private readonly ObservableDictionary<TKey, TValue> _listObject;
		private readonly bool _initialRaiseItemChangedEvents;

		public SuppressItemChangedEventsClass(ObservableDictionary<TKey, TValue> listObject)
		{
			_listObject = listObject;
			_initialRaiseItemChangedEvents = listObject.RaiseItemChangedEvents;
			listObject.RaiseItemChangedEvents = false;
		}

		public void Dispose()
		{
			_listObject.RaiseItemChangedEvents = _initialRaiseItemChangedEvents;
		}
	}
}
