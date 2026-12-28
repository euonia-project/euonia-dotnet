using Nerosoft.Euonia.Validation;

namespace Nerosoft.Euonia.Osba;

/// <summary>
/// 表示支持异步保存、更新和删除操作，同时管理其状态和验证的可编辑对象。
/// </summary>
/// <remarks>
/// 此类实现 ISavable 和 ISavable{T} 接口，在对象被保存时提供基于事件的通知。
/// 它包含用于创建、更新和删除对象的可扩展方法，可以重写这些方法以自定义持久化行为。
/// 保存前会执行验证，如果对象无效则抛出 ValidationException。
/// 订阅者可以处理 Saved 事件以响应保存完成。</remarks>
/// <typeparam name="T">可编辑对象的类型，必须继承自 EditableObject{T}。</typeparam>
public abstract class EditableObject<T> : ObservableObject<T>, ISavable, ISavable<T>
	where T : EditableObject<T>
{
	/// <summary>
	/// 对象被保存后引发的事件。
	/// </summary>
	public event EventHandler<SavedEventArgs> Saved
	{
		add
		{
			Events.AddEventHandler(value);
			Interlocked.Increment(ref _savedSubscribers);
		}
		remove
		{
			Events.RemoveEventHandler(value);
			Interlocked.Decrement(ref _savedSubscribers);
		}
	}

	/// <summary>
	/// <see cref="Saved"/> 的订阅者数量；为 0 时保存路径不构造事件参数。
	/// </summary>
	private int _savedSubscribers;

	/// <summary>
	/// 获取保存当前对象时使用的对象图校验策略。
	/// </summary>
	/// <remarks>
	/// 默认读取 <see cref="OsbaOptions.GraphValidationMode"/>（默认 <see cref="ObjectGraphValidationMode.SelfOnly"/>），
	/// 保持 Osba 原有语义：保存只校验当前对象自身。
	/// 聚合根如需在保存前同时校验其子对象，可重写为 <see cref="ObjectGraphValidationMode.ChangedGraph"/> 或
	/// <see cref="ObjectGraphValidationMode.ReachableGraph"/>；类型覆写优先于全局设置。
	/// 子对象图校验只决定“是否允许保存”，不会替当前对象自动保存子对象。
	/// </remarks>
	protected internal virtual ObjectGraphValidationMode GraphValidationMode => GetOsbaOptions().GraphValidationMode;

	/// <summary>
	/// 当对象已被保存时调用。
	/// </summary>
	/// <param name="newObject">新保存的对象实例；如果保存失败则为 <see langword="null"/>。</param>
	/// <param name="error">保存操作期间发生的异常；如果成功则为 <see langword="null"/>。</param>
	/// <param name="userState">与保存操作关联的可选用户定义状态信息。</param>
	protected virtual void OnSaved(T newObject, Exception? error, object? userState)
	{
		var args = new SavedEventArgs(newObject, error, userState);
		Events.HandleEvent(this, args, nameof(Saved));
	}

	/// <summary>
	/// 完成保存操作，并使用新保存的对象引发 <see cref="Saved"/> 事件。
	/// </summary>
	/// <param name="newObject">新保存的对象实例。</param>
	void ISavable<T>.SaveComplete(T newObject)
	{
		OnSaved(newObject, null, null);
	}

	/// <summary>
	/// 完成保存操作，并使用新保存的对象引发 <see cref="Saved"/> 事件。
	/// </summary>
	/// <param name="newObject">新保存的对象实例。</param>
	void ISavable.SaveComplete(object newObject)
	{
		OnSaved((T)newObject, null, null);
	}

	/// <summary>
	/// 异步保存对象。
	/// </summary>
	/// <param name="forceUpdate">
	/// 如果为 <see langword="true"/>，即使对象状态为 <see cref="ObjectEditState.None"/>，也会将对象标记为已更改，
	/// 强制执行更新操作；否则，如果对象未更改，则不执行任何操作。
	/// </param>
	/// <param name="cancellationToken">用于监视取消请求的令牌。</param>
	/// <returns>
	/// 表示异步保存操作的任务。任务结果包含已保存的对象实例。
	/// </returns>
	public async Task<T> SaveAsync(bool forceUpdate = false, CancellationToken cancellationToken = default)
	{
		return await SaveAsync(forceUpdate, null, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// 异步保存对象（显式接口实现）。
	/// </summary>
	/// <param name="forceUpdate">
	/// 如果为 <see langword="true"/>，即使对象状态为 <see cref="ObjectEditState.None"/>，也会将对象标记为已更改，
	/// 强制执行更新操作；否则，如果对象未更改，则不执行任何操作。
	/// </param>
	/// <param name="cancellationToken">用于监视取消请求的令牌。</param>
	/// <returns>
	/// 表示异步保存操作的任务。任务结果包含已保存的对象实例。
	/// </returns>
	async Task<object> ISavable.SaveAsync(bool forceUpdate, CancellationToken cancellationToken)
	{
		return await SaveAsync(forceUpdate, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// 保存对象。
	/// </summary>
	/// <param name="forceUpdate">
	/// 如果为 <see langword="true"/>，即使对象状态为 <see cref="ObjectEditState.None"/>，也会将对象标记为已更改，
	/// 强制执行更新操作；否则，如果对象状态为 <see cref="ObjectEditState.None"/> 且没有已更改的属性，则不执行任何操作。
	/// </param>
	/// <param name="userState">与保存操作关联的用户定义状态信息。</param>
	/// <param name="cancellationToken">用于监视取消请求的令牌。</param>
	/// <returns>表示异步保存操作的任务，包含保存后的对象实例。</returns>
	/// <exception cref="ValidationException">当对象无效且无法保存时抛出。</exception>
	/// <exception cref="ObjectGraphValidationException">
	/// 启用 <see cref="GraphValidationMode"/> 的图校验后，根或后代存在 Error 级业务违规时抛出。
	/// </exception>
	/// <exception cref="ObjectGraphDepthExceededException">
	/// 启用图校验且遍历因配置的最大深度被截断时抛出；它不是业务规则违规。
	/// </exception>
	/// <exception cref="InvalidOperationException">
	/// 未接入 <see cref="BusinessContext"/>，或图校验命中未接线/配置非法的节点时抛出。
	/// </exception>
	protected virtual async Task<T> SaveAsync(bool forceUpdate, object? userState, CancellationToken cancellationToken = default)
	{
		var graphValidationMode = GraphValidationMode;
		if (graphValidationMode is not (ObjectGraphValidationMode.SelfOnly
		    or ObjectGraphValidationMode.ChangedGraph
		    or ObjectGraphValidationMode.ReachableGraph))
		{
			throw new ArgumentOutOfRangeException(nameof(GraphValidationMode), graphValidationMode, Resources.IDS_UNKNOWN_GRAPH_VALIDATION_MODE);
		}

		if (State == ObjectEditState.None)
		{
			if (forceUpdate || HasChangedProperties)
			{
				MarkAsChanged();
			}
			else
			{
				// 根对象未变更时通常无需保存；但启用图校验后，即使不调用工厂也必须先确认整图合法。
				if (graphValidationMode != ObjectGraphValidationMode.SelfOnly)
				{
					await ValidateForSaveAsync(graphValidationMode, cancellationToken).ConfigureAwait(false);
				}

				// 对象未更改且无未保存的属性修改，无需执行保存
				return (T)this;
			}
		}

		if (!IsDeleted || CheckObjectRulesOnDelete)
		{
			await ValidateForSaveAsync(graphValidationMode, cancellationToken).ConfigureAwait(false);
		}

		// 未接线时明确报错，而不是让 NullReferenceException 从 GetRequiredService 里冒出来：
		// 后者既没有「哪个对象、哪个操作」的信息，也与工厂边界（ObjectAuthorization）的口径不一致。
		if (BusinessContext == null)
		{
			throw new InvalidOperationException(string.Format(
				Resources.IDS_OBJECT_CONTEXT_MISSING,
				GetType().Name,
				ScopeOperationMap.Resolve(this)));
		}

		await OnSavingAsync(cancellationToken).ConfigureAwait(false);

		MarkAsBusy();
		try
		{
			// BusinessContext.ObjectFactory 会缓存解析结果；这里不必每次走 DI。
			var result = await BusinessContext.ObjectFactory.SaveAsync((T)this, cancellationToken).ConfigureAwait(false);

			// 保存成功后把对象复位为干净状态，使下一次 SaveAsync 不会重复执行 Delete。
			// 工厂返回不同实例时不动 this，交给调用方使用返回值。
			if (ReferenceEquals(result, this))
			{
				MarkAsClean();
			}

			await OnSavedAsync(result, cancellationToken).ConfigureAwait(false);

			// 无订阅者时不构造 SavedEventArgs、也不走弱事件管理器。
			if (Volatile.Read(ref _savedSubscribers) > 0)
			{
				OnSaved(result, null, userState);
			}

			return result;
		}
		finally
		{
			MarkAsIdle();
		}
	}

	/// <summary>
	/// 按当前保存路径校验对象：默认只走既有单对象规则；启用图策略时统一执行完整图校验并聚合错误。
	/// </summary>
	private Task ValidateForSaveAsync(ObjectGraphValidationMode mode, CancellationToken cancellationToken)
	{
		if (mode == ObjectGraphValidationMode.SelfOnly)
		{
			// 与操作执行路径共用的强制点：先属性级（该类型把检查推迟到这里时），再对象级；
			// 有 Error 级违规则抛 ValidationException。检查被挂起时不给结论也不抛出。
			return EnsureRulesAsync(Resources.IDS_OBJECT_NOT_VALID_FOR_SAVE, cancellationToken);
		}

		return ObjectGraphValidator.EnsureSaveGraphValidAsync(
			this,
			mode,
			Resources.IDS_OBJECT_GRAPH_NOT_VALID_FOR_SAVE,
			cancellationToken);
	}

	/// <summary>
	/// 创建新的可编辑对象。
	/// </summary>
	/// <param name="cancellationToken">用于监视取消请求的令牌。</param>
	/// <returns>表示异步创建操作的任务。</returns>
	protected internal virtual Task CreateAsync(CancellationToken cancellationToken = default)
	{
		return Task.CompletedTask;
	}

	/// <summary>
	/// 指示对象已被保存（插入）。
	/// </summary>
	/// <param name="cancellationToken">用于监视取消请求的令牌。</param>
	/// <returns>表示异步插入操作的任务。</returns>
	protected internal virtual Task InsertAsync(CancellationToken cancellationToken = default)
	{
		return Task.CompletedTask;
	}

	/// <summary>
	/// 更新对象。
	/// </summary>
	/// <param name="cancellationToken">用于监视取消请求的令牌。</param>
	/// <returns>表示异步更新操作的任务。</returns>
	protected internal virtual Task UpdateAsync(CancellationToken cancellationToken = default)
	{
		return Task.CompletedTask;
	}

	/// <summary>
	/// 删除对象。
	/// </summary>
	/// <param name="cancellationToken">用于监视取消请求的令牌。</param>
	/// <returns>表示异步删除操作的任务。</returns>
	protected internal virtual Task DeleteAsync(CancellationToken cancellationToken = default)
	{
		return Task.CompletedTask;
	}
}
