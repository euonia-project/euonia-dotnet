using System.Linq.Expressions;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MongoDB.Driver.Linq;

namespace Nerosoft.Euonia.Repository.Mongo;

/// <summary>
/// 用于为 MongoDB 实现仓储模式的类。
/// </summary>
/// <typeparam name="TContext">MongoDB 数据上下文的类型。</typeparam>
/// <typeparam name="TEntity">实体的类型。</typeparam>
/// <typeparam name="TKey">实体键的类型。</typeparam>
public class MongoRepository<TContext, TEntity, TKey> : Repository<TContext, TEntity, TKey>
	where TKey : IEquatable<TKey>
	where TEntity : class, IEntity<TKey>
	where TContext : MongoDbContext, IRepositoryContext
{
	/// <summary>
	/// 使用上下文初始化 <see cref="MongoRepository{TContext, TEntity, TKey}"/> 的新实例。
	/// </summary>
	/// <param name="provider">用于获取 MongoDB 数据上下文的上下文提供程序。</param>
	public MongoRepository(IContextProvider provider)
		: base(provider)
	{
	}

	/// <inheritdoc />
	protected override void Dispose(bool disposing)
	{
		// 忽略。
	}

	/// <inheritdoc />
	public override IQueryable<TEntity> Queryable()
	{
		IQueryable<TEntity> query = Context.Collection<TEntity>().AsQueryable();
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
		var query = Context.Collection<TEntity>().AsQueryable();
		if (handle != null)
		{
			query = handle(query);
		}

		return query.Where(predicate);
	}

	/// <inheritdoc />
	public override async Task<TEntity?> GetAsync(TKey key, CancellationToken cancellationToken = default)
	{
		var id = MongoDB.Bson.ObjectId.Parse(key.ToString());
		return await Context.FindAsync<TEntity>(id, cancellationToken);
	}

	/// <inheritdoc />
	public override Task<TEntity?> GetAsync(TKey key, bool tracking, CancellationToken cancellationToken = default)
	{
		return GetAsync(key, tracking, [], cancellationToken);
	}

	/// <inheritdoc />
	public override Task<TEntity?> GetAsync(TKey key, bool tracking, string[] includeProperties, CancellationToken cancellationToken = default)
	{
		return GetAsync(t => t.Id.Equals(key), query => query, cancellationToken);
	}

	/// <inheritdoc />
	public override async Task<TEntity?> GetAsync(Expression<Func<TEntity, bool>> predicate, Func<IQueryable<TEntity>, IQueryable<TEntity>>? handle, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(predicate);
		var options = new FindOptions<TEntity> { Limit = 1 };
		var query = await Context.FindAsync(predicate, options, cancellationToken);
		return await query.FirstOrDefaultAsync(cancellationToken);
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
	public override async Task<int> CountAsync(Expression<Func<TEntity, bool>> predicate, Func<IQueryable<TEntity>, IQueryable<TEntity>>? handle, CancellationToken cancellationToken = default)
	{
		var result = await Context.Collection<TEntity>().CountDocumentsAsync(predicate, null, cancellationToken);
		return (int)result;
	}

	/// <inheritdoc />
	public override async Task<long> LongCountAsync(Expression<Func<TEntity, bool>> predicate, Func<IQueryable<TEntity>, IQueryable<TEntity>>? handle, CancellationToken cancellationToken = default)
	{
		var result = await Context.Collection<TEntity>().CountDocumentsAsync(predicate, null, cancellationToken);
		return result;
	}

	/// <inheritdoc />
	public override Task<bool> AnyAsync(Expression<Func<TEntity, bool>> predicate, Func<IQueryable<TEntity>, IQueryable<TEntity>>? handle, CancellationToken cancellationToken = default)
	{
		return BuildQuery(predicate, handle).AnyAsync(predicate, cancellationToken);
	}

	/// <inheritdoc />
	public override async Task<bool> AllAsync(Expression<Func<TEntity, bool>> predicate, Func<IQueryable<TEntity>, IQueryable<TEntity>>? handle, CancellationToken cancellationToken = default)
	{
		// All(p) ≡ !Any(!p)。此前的实现返回 !Any(p)，语义完全相反：
		// 只要**不存在**满足谓词的实体就返回 true，即断言的成立恰好依赖于反例。
		var negation = Expression.Lambda<Func<TEntity, bool>>(Expression.Not(predicate.Body), predicate.Parameters);
		var anyCounterExample = await BuildQuery(negation, handle).AnyAsync(cancellationToken).ConfigureAwait(false);
		return !anyCounterExample;
	}

	/// <inheritdoc />
	public override async Task<TEntity> InsertAsync(TEntity entity, bool autoSave = true, CancellationToken cancellationToken = default)
	{
		var document = await Context.InsertAsync(entity, cancellationToken);
		//var id = document["_id"];
		var result = BsonSerializer.Deserialize<TEntity>(document);
		return result;
	}

	/// <inheritdoc />
	public override async Task InsertAsync(IEnumerable<TEntity> entities, bool autoSave = true, CancellationToken cancellationToken = default)
	{
		await Context.InsertAsync(entities, cancellationToken);
	}

	/// <inheritdoc />
	public override async Task UpdateAsync(TEntity entity, bool autoSave = true, CancellationToken cancellationToken = default)
	{
		await Context.UpdateAsync(MongoDB.Bson.ObjectId.Parse(entity.Id.ToString()), entity, cancellationToken);
	}

	/// <inheritdoc />
	public override async Task UpdateAsync(IEnumerable<TEntity> entities, bool autoSave = true, CancellationToken cancellationToken = default)
	{
		await Context.UpdateAsync(entities, t => t.Id, cancellationToken);
	}

	/// <inheritdoc />
	public override async Task DeleteAsync(TEntity entity, bool autoSave = true, CancellationToken cancellationToken = default)
	{
		await Context.DeleteAsync<TEntity>(MongoDB.Bson.ObjectId.Parse(entity.Id.ToString()), cancellationToken);
	}

	/// <inheritdoc />
	public override async Task DeleteAsync(IEnumerable<TEntity> entities, bool autoSave = true, CancellationToken cancellationToken = default)
	{
		var keys = entities.Select(t => t.Id);
		await Context.DeleteAsync<TEntity>(t => keys.Contains(t.Id), cancellationToken);
	}
}