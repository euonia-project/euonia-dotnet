using System.Diagnostics;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Nerosoft.Euonia.Linq;

namespace Nerosoft.Euonia.Repository.EfCore;

/// <inheritdoc />
public class EfCoreRepository<TContext, TEntity, TKey> : Repository<TContext, TEntity, TKey>
	where TKey : IEquatable<TKey>
	where TEntity : class, IEntity<TKey>
	where TContext : DbContext, IRepositoryContext
{
	/// <summary>
	/// 初始化 <see cref="EfCoreRepository{TContext, TEntity, TKey}"/> 类的新实例。
	/// </summary>
	/// <param name="provider">用于获取仓储上下文的上下文提供程序。</param>
	public EfCoreRepository(IContextProvider provider)
		: base(provider)
	{
	}

	/// <inheritdoc />
	protected override void Dispose(bool disposing)
	{
		//Context?.Dispose();
	}

	/// <summary>
	/// 获取指定实体类型的可查询集合。
	/// </summary>
	/// <typeparam name="T">要查询的实体类型。</typeparam>
	/// <returns>针对 <typeparamref name="T"/> 的查询对象。</returns>
	public IQueryable<T> SetOf<T>()
		where T : class
	{
		return Context.SetOf<T>();
	}

	/// <summary>
	/// 按主键集合查找实体，并投影为键值对字典。
	/// </summary>
	/// <param name="ids">要查找的主键集合。</param>
	/// <param name="selector">将实体投影为键值对的表达式。</param>
	/// <param name="cancellationToken">用于取消操作的令牌。</param>
	/// <returns>主键到投影值的字典；<paramref name="ids"/> 为空时返回空字典。</returns>
	public virtual async Task<Dictionary<TKey, string>> LookupAsync(IEnumerable<TKey> ids, Expression<Func<TEntity, KeyValuePair<TKey, string>>> selector, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(ids);
		ArgumentNullException.ThrowIfNull(selector);

		var array = ids as TKey[] ?? [.. ids];
		if (array.Length == 0)
		{
			return [];
		}

		var predicate = PredicateBuilder.PropertyInRange<TEntity, TKey>(nameof(IEntity<TKey>.Id), array);
		var items = await Context.Set<TEntity>()
		                         .AsNoTracking()
		                         .Where(predicate)
		                         .Select(selector)
		                         .ToListAsync(cancellationToken)
		                         .ConfigureAwait(false);

		return items.ToDictionary(item => item.Key, item => item.Value);
	}

	/// <inheritdoc />
	public override IQueryable<TEntity> Queryable()
	{
		var query = Context.Set<TEntity>().AsQueryable();
		if (Actions.Count > 0)
		{
			query = Actions.Aggregate(query, (current, action) => action(current));
		}

		return query;
	}

	/// <inheritdoc />
	public override IQueryable<TEntity> BuildQuery(Expression<Func<TEntity, bool>> predicate, Func<IQueryable<TEntity>, IQueryable<TEntity>>? handle)
	{
		ArgumentNullException.ThrowIfNull(predicate);
		var query = Context.Set<TEntity>().AsQueryable();
		if (handle != null)
		{
			query = handle(query);
		}

		query = query.Where(predicate);
		var sql = query.ToQueryString();
		Debug.WriteLine(sql);

		return query;
	}

	/// <summary>
	/// 通过应用跟踪行为和包含路径，为仓储构建基础查询。
	/// </summary>
	/// <param name="query">要修改的基础可查询对象。</param>
	/// <param name="tracking">若为 <c>true</c>，返回的查询将通过 <see cref="Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AsTracking{TEntity}(IQueryable{TEntity})"/> 启用变更跟踪；否则应用 <see cref="Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AsNoTracking{TEntity}(IQueryable{TEntity})"/>。</param>
	/// <param name="properties">要包含的导航属性名称数组。每个元素都会传递给 <see cref="Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.Include{TEntity}(IQueryable{TEntity}, string)"/>。</param>
	/// <returns>已应用跟踪与包含设置的组合后的 <see cref="IQueryable{TEntity}"/>。</returns>
	protected virtual IQueryable<TEntity> BuildQuery(IQueryable<TEntity> query, bool tracking, string[] properties)
	{
		query = tracking ? query.AsTracking() : query.AsNoTracking();

		if (properties is { Length: > 0 })
		{
			query = properties.Aggregate(query, (current, property) => current.Include(property));
		}

		var sql = query.ToQueryString();
		Debug.WriteLine(sql);

		return query;
	}

	/// <inheritdoc />
	public override async Task<TEntity?> GetAsync(TKey key, CancellationToken cancellationToken = default)
	{
		var activity = RepositoryTelemetry.Start("SELECT", typeof(TEntity).Name);
		var stopwatch = Stopwatch.StartNew();
		var success = false;
		try
		{
			var entity = await GetCoreAsync(key, cancellationToken).ConfigureAwait(false);
			success = true;
			return entity;
		}
		finally
		{
			RepositoryTelemetry.Complete(activity, "SELECT", success, stopwatch);
		}
	}

	/// <inheritdoc/>
	public override Task<TEntity?> GetAsync(TKey key, bool tracking, CancellationToken cancellationToken = default)
	{
		return GetAsync(key, tracking, [], cancellationToken);
	}

	/// <inheritdoc/>
	public override Task<TEntity?> GetAsync(TKey key, bool tracking, string[] includeProperties, CancellationToken cancellationToken = default)
	{
		var predicate = PredicateBuilder.PropertyEqual<TEntity, TKey>(nameof(IEntity<>.Id), key);

		return GetAsync(predicate, query => BuildQuery(query, tracking, includeProperties), cancellationToken);
	}

	private async Task<TEntity?> GetCoreAsync(TKey key, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(key);
		// Context.FindAsync 会绕过全局查询过滤器（墓碑/租户），导致按主键仍可读到已软删除
		// 或其它租户的数据；改用带过滤器的查询，与 GetAsync(predicate) 路径保持一致。
		var predicate = PredicateBuilder.PropertyEqual<TEntity, TKey>(nameof(IEntity<>.Id), key);
		return await BuildQuery(predicate, null).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public override Task<TEntity?> GetAsync(Expression<Func<TEntity, bool>> predicate, Func<IQueryable<TEntity>, IQueryable<TEntity>>? handle, CancellationToken cancellationToken = default)
	{
		return BuildQuery(predicate, handle).FirstOrDefaultAsync(predicate, cancellationToken);
	}

	/// <inheritdoc />
	public override Task<List<TEntity>> FindAsync(Expression<Func<TEntity, bool>> predicate, Func<IQueryable<TEntity>, IQueryable<TEntity>>? handle, CancellationToken cancellationToken = default)
	{
		return BuildQuery(predicate, handle).ToListAsync(cancellationToken);
	}

	/// <inheritdoc />
	public override Task<List<TEntity>> FindAsync(Expression<Func<TEntity, bool>> predicate, Func<IQueryable<TEntity>, IQueryable<TEntity>>? handle, int offset, int count, CancellationToken cancellationToken = default)
	{
		return BuildQuery(predicate, handle).Skip(offset).Take(count).ToListAsync(cancellationToken);
	}

	/// <inheritdoc />
	public override Task<int> CountAsync(Expression<Func<TEntity, bool>> predicate, Func<IQueryable<TEntity>, IQueryable<TEntity>>? handle, CancellationToken cancellationToken = default)
	{
		return BuildQuery(predicate, handle).CountAsync(predicate, cancellationToken);
	}

	/// <inheritdoc />
	public override Task<long> LongCountAsync(Expression<Func<TEntity, bool>> predicate, Func<IQueryable<TEntity>, IQueryable<TEntity>>? handle, CancellationToken cancellationToken = default)
	{
		return BuildQuery(predicate, handle).LongCountAsync(predicate, cancellationToken);
	}

	/// <inheritdoc />
	public override Task<bool> AnyAsync(Expression<Func<TEntity, bool>> predicate, Func<IQueryable<TEntity>, IQueryable<TEntity>>? handle, CancellationToken cancellationToken = default)
	{
		// BuildQuery 已经应用了 Where(predicate)，此处不能再叠加一次：
		// Where(p).Any(p) 虽然等价，但会产生冗余的 SQL 条件。
		return BuildQuery(predicate, handle).AnyAsync(cancellationToken);
	}

	/// <inheritdoc />
	public override async Task<bool> AllAsync(Expression<Func<TEntity, bool>> predicate, Func<IQueryable<TEntity>, IQueryable<TEntity>>? handle, CancellationToken cancellationToken = default)
	{
		// 此前写作 BuildQuery(predicate, handle).AllAsync(predicate)，即 Where(p).All(p)，
		// 翻译为 SQL 是 NOT EXISTS(... WHERE p AND NOT p)，**恒为 true**，断言完全失效。
		// All(p) ≡ !Any(!p)：应针对取反后的谓词查找反例。
		var negation = Expression.Lambda<Func<TEntity, bool>>(Expression.Not(predicate.Body), predicate.Parameters);
		var anyCounterExample = await BuildQuery(negation, handle).AnyAsync(cancellationToken).ConfigureAwait(false);
		return !anyCounterExample;
	}

	/// <inheritdoc />
	public override async Task<TEntity> InsertAsync(TEntity entity, bool autoSave = true, CancellationToken cancellationToken = default)
	{
		var activity = RepositoryTelemetry.Start("INSERT", typeof(TEntity).Name);
		var stopwatch = Stopwatch.StartNew();
		var success = false;

		try
		{
			ArgumentNullException.ThrowIfNull(entity);
			var entry = await Context.AddAsync(entity, cancellationToken);
			if (autoSave)
			{
				await SaveChangesAsync(cancellationToken);
			}

			success = true;
			return entry.Entity;
		}
		finally
		{
			RepositoryTelemetry.Complete(activity, "INSERT", success, stopwatch);
		}
	}

	/// <inheritdoc />
	public override async Task InsertAsync(IEnumerable<TEntity> entities, bool autoSave = true, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(entities);
		await Context.AddRangeAsync(entities, cancellationToken);
		if (autoSave)
		{
			await SaveChangesAsync(cancellationToken);
		}
	}

	/// <inheritdoc />
	public override async Task UpdateAsync(TEntity entity, bool autoSave = true, CancellationToken cancellationToken = default)
	{
		var activity = RepositoryTelemetry.Start("UPDATE", typeof(TEntity).Name);
		var stopwatch = Stopwatch.StartNew();
		var success = false;

		try
		{
			ArgumentNullException.ThrowIfNull(entity);
			MarkForUpdate(entity);
			if (autoSave)
			{
				await SaveChangesAsync(cancellationToken);
			}

			success = true;
		}
		finally
		{
			RepositoryTelemetry.Complete(activity, "UPDATE", success, stopwatch);
		}
	}

	/// <inheritdoc />
	public override async Task UpdateAsync(IEnumerable<TEntity> entities, bool autoSave = true, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(entities);
		foreach (var entity in entities)
		{
			ArgumentNullException.ThrowIfNull(entity);
			MarkForUpdate(entity);
		}

		if (autoSave)
		{
			await SaveChangesAsync(cancellationToken);
		}
	}

	/// <summary>
	/// 为更新登记实体，避免把分离实体的未加载列写回数据库。
	/// </summary>
	/// <param name="entity">待更新实体。</param>
	/// <remarks>
	/// <see cref="DbContext.Update{TEntity}(TEntity)"/> 会把所有标量列标记为 Modified：分离的部分实体中
	/// 未加载的列仍是 CLR 默认值，保存时会把数据库中的真实值覆盖为默认值。
	/// 已跟踪实体沿用 EF 自身的变更跟踪（只写真正修改过的列）；分离实体先附加，再仅把非默认值的
	/// 标量属性标记为修改。代价是无法通过本方法把某列显式改回默认值。
	/// </remarks>
	private void MarkForUpdate(TEntity entity)
	{
		var entry = Context.Entry(entity);

		// 已跟踪实体：EF 已记录真实改动，再调用 Update 反而会把全部列标记为 Modified。
		if (entry.State != EntityState.Detached)
		{
			return;
		}

		Context.Attach(entity);

		foreach (var property in entry.Properties)
		{
			// 主键不参与 UPDATE；并发令牌与数据库生成列由 EF 维护，不能当作普通列写入。
			if (property.Metadata.IsPrimaryKey()
			    || property.Metadata.IsConcurrencyToken
			    || property.Metadata.ValueGenerated != ValueGenerated.Never)
			{
				continue;
			}

			// 未加载列在分离实体上表现为 CLR 默认值，跳过以免用默认值覆盖数据库中的真实值。
			if (IsDefaultValue(property.CurrentValue, property.Metadata.ClrType))
			{
				continue;
			}

			property.IsModified = true;
		}
	}

	/// <summary>
	/// 判断值是否为指定类型的 CLR 默认值。
	/// </summary>
	/// <param name="value">当前值。</param>
	/// <param name="type">属性类型。</param>
	/// <returns>值等于该类型的默认值时为 <see langword="true"/>。</returns>
	private static bool IsDefaultValue(object? value, Type type)
	{
		if (value is null)
		{
			return true;
		}

		// 字符串属性的默认值既可能是 null，也可能是 string.Empty；两者都不应覆盖数据库中的真实值。
		if (value is string text)
		{
			return text.Length == 0;
		}

		if (!type.IsValueType)
		{
			return false;
		}

		return value.Equals(Activator.CreateInstance(type));
	}

	/// <inheritdoc />
	public override async Task DeleteAsync(TEntity entity, bool autoSave = true, CancellationToken cancellationToken = default)
	{
		var activity = RepositoryTelemetry.Start("DELETE", typeof(TEntity).Name);
		var stopwatch = Stopwatch.StartNew();
		var success = false;

		try
		{
			ArgumentNullException.ThrowIfNull(entity);
			var _ = Context.Remove(entity);
			if (autoSave)
			{
				await SaveChangesAsync(cancellationToken);
			}

			success = true;
		}
		finally
		{
			RepositoryTelemetry.Complete(activity, "DELETE", success, stopwatch);
		}
	}

	/// <inheritdoc />
	public override async Task DeleteAsync(IEnumerable<TEntity> entities, bool autoSave = true, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(entities);
		Context.RemoveRange(entities);
		if (autoSave)
		{
			await SaveChangesAsync(cancellationToken);
		}
	}
}