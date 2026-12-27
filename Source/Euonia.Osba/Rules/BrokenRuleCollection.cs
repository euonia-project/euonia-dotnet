using System.Collections.ObjectModel;

namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 当前违规规则的集合。
/// </summary>
public class BrokenRuleCollection : ObservableCollection<BrokenRule>
{
	/// <summary>
	/// 用于保护集合访问的锁对象。
	/// </summary>
	private readonly object _lockObject = new();

	// 计数可能被并发读取（IsValid）与并发更新（规则回调）：使用原子访问，避免丢失更新与陈旧读取。
	private int _errorCount;
	private int _warningCount;
	private int _informationCount;

	/// <summary>
	/// 获取集合中严重级别为 Error 的违规规则数量。
	/// </summary>
	public int ErrorCount => Volatile.Read(ref _errorCount);

    /// <summary>
    /// 获取集合中严重级别为 Warning 的违规规则数量。
    /// </summary>
    public int WarningCount => Volatile.Read(ref _warningCount);

    /// <summary>
    /// 获取集合中严重级别为 Information 的违规规则数量。
    /// </summary>
    public int InformationCount => Volatile.Read(ref _informationCount);

    /// <summary>
    /// 移除所有先前的结果。
    /// </summary>
    internal void ClearRules()
    {
        lock (_lockObject)
        {
            // 计数由 ClearItems 覆写维护
            Clear();
        }
    }
	
	/// <summary>
	/// 移除给定属性的先前结果。
	/// </summary>
	/// <param name="property">属性信息。</param>
    internal void ClearRules(IPropertyInfo? property)
    {
        ClearRules(property?.Name);
    }
	
	/// <summary>
	/// 移除给定属性名称的先前结果。
	/// </summary>
	/// <param name="propertyName">属性名称。</param>
    private void ClearRules(string? propertyName)
    {
        lock (_lockObject)
        {
            var count = Count;
            for (var index = 0; index < count;)
            {
                var rule = this[index];
                if (rule.Property != propertyName)
                {
                    index++;
                }
                else
                {
	                RemoveItem(index);
	                count--;
                }
            }
        }
    }

	/// <summary>
	/// 将给定属性名称的结果添加到集合中。
	/// </summary>
	/// <param name="results">规则结果集合。</param>
	/// <param name="propertyName">属性名称。</param>
    internal void Add(IEnumerable<RuleResult> results, string? propertyName)
    {
        lock (_lockObject)
        {
            foreach (var result in results)
            {
                if (result.Success)
                {
                    continue;
                }

                var rule = new BrokenRule
                {
                    Description = result.Description ?? string.Empty,
                    Severity = result.Severity,
                    Property = propertyName
                };

                Add(rule);
            }
        }
    }

    #region Counting

    /// <summary>
    /// 在指定索引处插入违规规则，并更新对应严重级别的计数。
    /// </summary>
    /// <param name="index">插入位置。</param>
    /// <param name="item">要插入的违规规则。</param>
    /// <remarks>
    /// 计数由覆写 <see cref="ObservableCollection{T}.InsertItem"/> /
    /// <see cref="ObservableCollection{T}.RemoveItem"/> / <see cref="ObservableCollection{T}.SetItem"/> /
    /// <see cref="ObservableCollection{T}.ClearItems"/> 维护，因此<b>无论从哪条口子改动集合</b>
    /// （含外部直接调用的 <see cref="Collection{T}.Clear"/> / <see cref="Collection{T}.Remove"/>、
    /// 索引器赋值）计数都跟着走。计数与集合一旦脱节，
    /// <c>IsValid</c>（取自 <see cref="ErrorCount"/>）就会与集合内容长期不一致。
    /// </remarks>
    protected override void InsertItem(int index, BrokenRule item)
    {
        base.InsertItem(index, item);
        CountOne(item.Severity, 1);
    }

    /// <inheritdoc cref="InsertItem"/>
    protected override void RemoveItem(int index)
    {
        CountOne(this[index].Severity, -1);
        base.RemoveItem(index);
    }

    /// <inheritdoc cref="InsertItem"/>
    protected override void SetItem(int index, BrokenRule item)
    {
        CountOne(this[index].Severity, -1);
        base.SetItem(index, item);
        CountOne(item.Severity, 1);
    }

    /// <inheritdoc cref="InsertItem"/>
    protected override void ClearItems()
    {
        base.ClearItems();
        Interlocked.Exchange(ref _errorCount, 0);
        Interlocked.Exchange(ref _warningCount, 0);
        Interlocked.Exchange(ref _informationCount, 0);
    }

    /// <summary>
    /// 按严重级别更新计数。
    /// </summary>
    /// <param name="severity">严重级别。</param>
    /// <param name="one">计数的增量（1 或 -1）。</param>
    /// <remarks>
    /// 没有对应计数的严重级别（<see cref="RuleSeverity.Success"/> 表示未违规）直接忽略：
    /// 本方法在规则完成的回调里被调用，抛出会中断整轮检查。
    /// </remarks>
    private void CountOne(RuleSeverity severity, int one)
    {
        switch (severity)
        {
            case RuleSeverity.Error:
                Interlocked.Add(ref _errorCount, one);
                break;
            case RuleSeverity.Warning:
                Interlocked.Add(ref _warningCount, one);
                break;
            case RuleSeverity.Information:
                Interlocked.Add(ref _informationCount, one);
                break;
            case RuleSeverity.Success:
            default:
                break;
        }
    }

    #endregion
}