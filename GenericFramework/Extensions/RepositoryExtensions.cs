using GenericFramework.GenericRepository;
using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;

namespace GenericFramework.Extensions;

public static class RepositoryExtensions
{
    public static IQueryable<T> Paginate<T>(
        this IQueryable<T> query,
        int pageNumber,
        int pageSize)
    {
        if (pageNumber < 1) pageNumber = 1;
        if (pageSize < 1) pageSize = 10;

        return query
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize);
    }

    public static IQueryable<T> AsNoTrackingWithIdentityResolution<T>(this IQueryable<T> query)
        where T : class
    {
        return query.AsNoTrackingWithIdentityResolution();
    }

    public static IQueryable<T> TagWithQueryName<T>(this IQueryable<T> query, string queryName)
    {
        return query.TagWith($"Query: {queryName}");
    }

    public static async Task<IReadOnlyList<T>> ToListReadOnlyAsync<T>(
        this IQueryable<T> query,
        CancellationToken cancellationToken = default)
    {
        return await query.ToListAsync(cancellationToken);
    }

    public static IQueryable<T> WhereIf<T>(
        this IQueryable<T> query,
        bool condition,
        Expression<Func<T, bool>> predicate)
    {
        return condition ? query.Where(predicate) : query;
    }

    public static IQueryable<T> OrderByDynamic<T>(
        this IQueryable<T> query,
        string sortColumn,
        bool descending = false)
    {
        var parameter = Expression.Parameter(typeof(T), "x");
        var property = Expression.Property(parameter, sortColumn);
        var lambda = Expression.Lambda(property, parameter);

        string methodName = descending ? "OrderByDescending" : "OrderBy";

        var methodCallExpression = Expression.Call(
            typeof(Queryable),
            methodName,
            new Type[] { typeof(T), property.Type },
            query.Expression,
            Expression.Quote(lambda));

        return query.Provider.CreateQuery<T>(methodCallExpression);
    }
    // NEW: Efficient bulk operations with progress reporting
    public static async Task<int> BulkInsertWithProgressAsync<T>(
        this IGenericRepository<T> repository,
        IEnumerable<T> entities,
        IProgress<int> progress,
        int batchSize = 1000,
        CancellationToken cancellationToken = default) where T : class
    {
        var totalProcessed = 0;
        var batch = new List<T>(batchSize);

        foreach (var entity in entities)
        {
            batch.Add(entity);
            totalProcessed++;

            if (batch.Count >= batchSize)
            {
                await repository.BulkInsertAsync(batch, batchSize, cancellationToken);
                progress.Report(totalProcessed);
                batch.Clear();
            }
        }

        if (batch.Count > 0)
        {
            await repository.BulkInsertAsync(batch, batchSize, cancellationToken);
            progress.Report(totalProcessed);
        }

        return totalProcessed;
    }

    // NEW: Memory-efficient projection for large datasets
    public static async IAsyncEnumerable<TResult> SelectAsync<T, TResult>(
        this IGenericRepository<T> repository,
        Expression<Func<T, bool>> predicate,
        Expression<Func<T, TResult>> selector,
        int batchSize = 1000,
        [System.Runtime.CompilerServices.EnumeratorCancellation]
        CancellationToken cancellationToken = default) where T : class
    {
        await foreach (var entity in repository.StreamWhereAsync(predicate, batchSize, cancellationToken))
        {
            var compiledSelector = selector.Compile();
            yield return compiledSelector(entity);
        }
    }

    // NEW: Batch processing with continuation token
    public static async Task<BatchResult<T>> GetBatchAsync<T>(
        this IGenericRepository<T> repository,
        Expression<Func<T, bool>> predicate,
        string? continuationToken = null,
        int batchSize = 1000,
        CancellationToken cancellationToken = default) where T : class
    {
        var query = repository.GetMany(predicate);

        if (!string.IsNullOrEmpty(continuationToken))
        {
            var lastId = Convert.ChangeType(continuationToken, typeof(T).GetProperty("Id")?.PropertyType ?? typeof(int));
            query = query.Where(x => EF.Property<object>(x, "Id").ToString().CompareTo(continuationToken) > 0);
        }

        var results = await query
            .OrderBy(x => EF.Property<object>(x, "Id"))
            .Take(batchSize + 1) // Take one extra to check if there's more
            .ToListAsync(cancellationToken);

        var hasMore = results.Count > batchSize;
        if (hasMore)
        {
            results.RemoveAt(results.Count - 1); // Remove the extra item
        }

        var newContinuationToken = hasMore ?
            EF.Property<object>(results.Last(), "Id").ToString() :
            null;

        return new BatchResult<T>(results, newContinuationToken, hasMore);
    }

    // NEW: Efficient exists check for large tables
    public static async Task<bool> EfficientAnyAsync<T>(
        this IGenericRepository<T> repository,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default) where T : class
    {
        return await repository.GetMany(predicate)
            .Select(x => 1)
            .Take(1)
            .AnyAsync(cancellationToken);
    }

    public record BatchResult<T>(IReadOnlyList<T> Items, string? ContinuationToken, bool HasMore);
}
