using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using System.Linq.Expressions;

namespace GenericFramework.GenericRepository;

public interface IGenericRepository<T> where T : class
{
    IQueryable<T> Entity { get; }
    DbSet<T> Entities { get; }

    Task<bool> ExistsAsync(object primaryKey, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<T>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<T?> GetByIdAsync(object id, CancellationToken cancellationToken = default);
    Task<T?> FirstOrDefaultAsync(Expression<Func<T, bool>> predicate, CancellationToken cancellationToken = default);
    Task<T?> SingleOrDefaultAsync(Expression<Func<T, bool>> predicate, CancellationToken cancellationToken = default);
    IQueryable<T> GetMany(Expression<Func<T, bool>> where);
    Task<int> CountAsync(Expression<Func<T, bool>>? predicate = null, CancellationToken cancellationToken = default);
    Task<bool> AnyAsync(Expression<Func<T, bool>> predicate, CancellationToken cancellationToken = default);

    void Insert(T entity);
    void InsertRange(IEnumerable<T> entities);
    Task InsertRangeAsync(IEnumerable<T> entities, CancellationToken cancellationToken = default);
    void Update(T entity);
    void UpdateRange(IEnumerable<T> entities);
    void Delete(T entity);
    void DeleteRange(IEnumerable<T> entities);
    void Delete(Expression<Func<T, bool>> where);

    Task<TResult?> MaxAsync<TResult>(Expression<Func<T, TResult>> selector, CancellationToken cancellationToken = default);
    Task<TResult?> MinAsync<TResult>(Expression<Func<T, TResult>> selector, CancellationToken cancellationToken = default);

    IQueryable<T> GetWithInclude(Expression<Func<T, bool>> predicate, params Expression<Func<T, object>>[] includes);
    IQueryable<TResult> Query<TResult>(
        Expression<Func<T, bool>> filter,
        Expression<Func<T, TResult>> selector,
        Func<IQueryable<T>, IQueryable<TResult>>? join = null);

    Task UpsertAsync(T entity, Expression<Func<T, bool>> predicate, CancellationToken cancellationToken = default);
    Task<int> ExecuteDeleteAsync(Expression<Func<T, bool>> predicate, CancellationToken cancellationToken = default);
    Task<int> ExecuteUpdateAsync(
        Expression<Func<T, bool>> predicate,
        Expression<Func<SetPropertyCalls<T>, SetPropertyCalls<T>>> setPropertyCalls,
        CancellationToken cancellationToken = default);

    // New bulk operations
    Task<int> BulkInsertAsync(IEnumerable<T> entities, int batchSize = 1000, CancellationToken cancellationToken = default);
    Task<int> BulkUpdateAsync(
        Expression<Func<T, bool>> predicate,
        Expression<Func<SetPropertyCalls<T>, SetPropertyCalls<T>>> setPropertyCalls,
        int batchSize = 1000,
        CancellationToken cancellationToken = default);
    Task<int> BulkDeleteAsync(Expression<Func<T, bool>> predicate, int batchSize = 1000, CancellationToken cancellationToken = default);

    // Streaming
    IAsyncEnumerable<T> StreamAllAsync(CancellationToken cancellationToken = default);
    IAsyncEnumerable<T> StreamWhereAsync(Expression<Func<T, bool>> predicate, int batchSize = 1000, CancellationToken cancellationToken = default);

    // Parallel processing
    Task<IReadOnlyList<TResult>> ProcessInParallelAsync<TResult>(
        Expression<Func<T, bool>> predicate,
        Func<T, TResult> processor,
        int maxDegreeOfParallelism = 4,
        int batchSize = 1000,
        CancellationToken cancellationToken = default);

    // Chunked processing
    Task ProcessInChunksAsync(
        Expression<Func<T, bool>> predicate,
        Func<List<T>, Task> chunkProcessor,
        int chunkSize = 1000,
        CancellationToken cancellationToken = default);

    // Efficient counting
    Task<long> LongCountAsync(Expression<Func<T, bool>>? predicate = null, CancellationToken cancellationToken = default);
}