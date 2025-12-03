using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Data;
using System.Linq.Expressions;
using System.Reflection;

namespace GenericFramework.GenericRepository;

public class GenericRepository<T> : IGenericRepository<T> where T : class
{
    private readonly DbContext _context;
    private readonly DbSet<T> _entities;
    private const int DefaultBatchSize = 1000;
    private readonly ILogger<GenericRepository<T>> _logger;
    private const int MaxRetryCount = 3;

    public GenericRepository(DbContext context, ILogger<GenericRepository<T>> logger)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _entities = context.Set<T>();
        _logger = logger;
    }

    public DbSet<T> Entities => _entities;
    public virtual IQueryable<T> Entity => _entities.AsQueryable();

    public virtual async Task<bool> ExistsAsync(object primaryKey, CancellationToken cancellationToken = default)
    {
        return await _entities.FindAsync(new object[] { primaryKey }, cancellationToken) != null;
    }

    public virtual async Task<IReadOnlyList<T>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await _entities.AsNoTracking().ToListAsync(cancellationToken);
    }

    public virtual async Task<T?> GetByIdAsync(object id, CancellationToken cancellationToken = default)
    {
        return await _entities.FindAsync(new object[] { id }, cancellationToken);
    }

    public virtual IQueryable<T> GetMany(Expression<Func<T, bool>> where)
    {
        return Entity.AsNoTracking().Where(where);
    }

    public virtual async Task<T?> FirstOrDefaultAsync(
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default)
    {
        return await Entity.AsNoTracking().FirstOrDefaultAsync(predicate, cancellationToken);
    }

    public virtual async Task<T?> SingleOrDefaultAsync(
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default)
    {
        return await Entity.AsNoTracking().SingleOrDefaultAsync(predicate, cancellationToken);
    }

    public virtual async Task<int> CountAsync(
        Expression<Func<T, bool>>? predicate = null,
        CancellationToken cancellationToken = default)
    {
        return predicate != null
            ? await Entity.CountAsync(predicate, cancellationToken)
            : await Entity.CountAsync(cancellationToken);
    }

    public virtual async Task<bool> AnyAsync(
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default)
    {
        return await Entity.AnyAsync(predicate, cancellationToken);
    }

    public virtual void Insert(T entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        _entities.Add(entity);
    }

    public virtual void InsertRange(IEnumerable<T> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        _entities.AddRange(entities);
    }

    public virtual async Task InsertRangeAsync(
        IEnumerable<T> entities,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entities);
        await _entities.AddRangeAsync(entities, cancellationToken);
    }

    public virtual void Update(T entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        _entities.Attach(entity);
        _context.Entry(entity).State = EntityState.Modified;
    }

    public virtual void UpdateRange(IEnumerable<T> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        _entities.UpdateRange(entities);
    }

    public virtual void Delete(T entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        if (_context.Entry(entity).State == EntityState.Detached)
        {
            _entities.Attach(entity);
        }
        _entities.Remove(entity);
    }

    public virtual void DeleteRange(IEnumerable<T> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        _entities.RemoveRange(entities);
    }

    public virtual void Delete(Expression<Func<T, bool>> where)
    {
        ArgumentNullException.ThrowIfNull(where);

        var entitiesToDelete = _entities.Where(where).AsEnumerable();
        _entities.RemoveRange(entitiesToDelete);
    }

    public virtual async Task<int> ExecuteDeleteAsync(
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        // For InMemory database, use a different approach
        if (_context.Database.ProviderName == "Microsoft.EntityFrameworkCore.InMemory")
        {
            return await HandleInMemoryBulkDeleteAsync(predicate, 1000, cancellationToken);
        }
        return await _entities.Where(predicate).ExecuteDeleteAsync(cancellationToken);
    }

    public virtual async Task<int> ExecuteUpdateAsync(
        Expression<Func<T, bool>> predicate,
        Expression<Func<SetPropertyCalls<T>, SetPropertyCalls<T>>> setPropertyCalls,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(setPropertyCalls);

        // For InMemory database, use a different approach
        if (_context.Database.ProviderName == "Microsoft.EntityFrameworkCore.InMemory")
        {
            return await HandleInMemoryBulkDeleteAsync(predicate, 1000, cancellationToken);
        }

        return await _entities.Where(predicate).ExecuteUpdateAsync(setPropertyCalls, cancellationToken);
    }

    public virtual async Task<TResult?> MaxAsync<TResult>(
        Expression<Func<T, TResult>> selector,
        CancellationToken cancellationToken = default)
    {
        return await Entity.AsNoTracking().MaxAsync(selector, cancellationToken);
    }

    public virtual async Task<TResult?> MinAsync<TResult>(
        Expression<Func<T, TResult>> selector,
        CancellationToken cancellationToken = default)
    {
        return await Entity.AsNoTracking().MinAsync(selector, cancellationToken);
    }

    public virtual IQueryable<T> GetWithInclude(
        Expression<Func<T, bool>> predicate,
        params Expression<Func<T, object>>[] includes)
    {
        ArgumentNullException.ThrowIfNull(predicate);

        IQueryable<T> query = _entities;

        if (includes is { Length: > 0 })
        {
            query = includes.Aggregate(query, (current, include) => current.Include(include));
        }

        return query.Where(predicate).AsNoTracking();
    }

    public virtual IQueryable<TResult> Query<TResult>(
        Expression<Func<T, bool>> filter,
        Expression<Func<T, TResult>> selector,
        Func<IQueryable<T>, IQueryable<TResult>>? join = null)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(selector);

        var query = _entities.Where(filter);
        return join != null ? join(query) : query.Select(selector);
    }

    public virtual async Task UpsertAsync(
    T entity,
    Expression<Func<T, bool>> predicate,
    CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(predicate);

        var now = DateTime.UtcNow;
        var entityType = _context.Model.FindEntityType(typeof(T))
            ?? throw new InvalidOperationException($"Entity type {typeof(T).Name} not found in the current DbContext model");

        var createdAt = typeof(T).GetProperty("CreatedAt");
        var updatedAt = typeof(T).GetProperty("UpdatedAt");
        var idProperty = typeof(T).GetProperty("Id");

        var concurrentProps = entityType.GetProperties()
            .Where(p => p.IsConcurrencyToken)
            .Select(p => p.Name)
            .ToHashSet();

        // Find existing entity
        var existingEntity = await _entities.FirstOrDefaultAsync(predicate, cancellationToken);

        if (existingEntity != null)
        {
            // CRITICAL: Detach the existing entity to avoid tracking conflicts
            var existingEntry = _context.Entry(existingEntity);
            existingEntry.State = EntityState.Detached;

            // Now attach the new entity and mark it as modified
            _entities.Attach(entity);
            var entry = _context.Entry(entity);
            entry.State = EntityState.Modified;

            // Set UpdatedAt timestamp
            if (updatedAt != null)
            {
                updatedAt.SetValue(entity, now);
                entry.Property(updatedAt.Name).IsModified = true;
            }

            // Don't modify CreatedAt or concurrency tokens on update
            if (createdAt != null)
                entry.Property(createdAt.Name).IsModified = false;

            foreach (var propName in concurrentProps)
            {
                entry.Property(propName).IsModified = false;
            }
        }
        else
        {
            // Insert new entity
            if (createdAt != null)
                createdAt.SetValue(entity, now);

            if (updatedAt != null)
                updatedAt.SetValue(entity, now);

            await _entities.AddAsync(entity, cancellationToken);
        }

        // Save immediately to avoid tracking issues in subsequent operations
        //await _context.SaveChangesAsync(cancellationToken);
    }

    // NEW: Bulk operations for millions of records
    public virtual async Task<int> BulkInsertAsync(
        IEnumerable<T> entities,
        int batchSize = DefaultBatchSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entities);

        var count = 0;
        var batch = new List<T>(batchSize);

        foreach (var entity in entities)
        {
            batch.Add(entity);
            count++;

            if (batch.Count >= batchSize)
            {
                await _entities.AddRangeAsync(batch, cancellationToken);
                //await _context.SaveChangesAsync(cancellationToken);
                //_context.ChangeTracker.Clear();
                batch.Clear();
            }
        }

        // Insert remaining entities
        if (batch.Count > 0)
        {
            await _entities.AddRangeAsync(batch, cancellationToken);

            // Need to add the below code when we are calling BulkInsertAsync  Method after that will call context.Commitaync(); and _context.ChangeTracker.Clear();

            //await _context.SaveChangesAsync(cancellationToken);
            //_context.ChangeTracker.Clear();
        }

        return count;
    }

    #region
    // Bulk upsert with progress tracking
    //var result = await repository.BulkUpsertAsync(
    //    millionsOfRecords,
    //    batchSize: 5000,
    //    duplicateHandling: DuplicateHandling.Update,
    //    enableProgressTracking: true
    //);

    //// Bulk update specific properties only
    //var updateResult = await repository.BulkUpdateAsync(
    //    entitiesToUpdate,
    //    x => x.Id,  // Key selector
    //    x => x.Name, x => x.ModifiedDate  // Properties to update
    //);
    public virtual async Task<BulkOperationResult> BulkUpsertAsync(
        IEnumerable<T> entities,
        int batchSize = DefaultBatchSize,
        CancellationToken cancellationToken = default,
        DuplicateHandling duplicateHandling = DuplicateHandling.Skip,
        bool enableProgressTracking = false)
    {
        ArgumentNullException.ThrowIfNull(entities);

        var result = new BulkOperationResult();
        var strategy = _context.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);

            try
            {
                var batches = entities.Chunk(batchSize);
                var totalBatches = enableProgressTracking ? batches.Count() : -1;
                var currentBatch = 0;

                foreach (var batch in batches)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (enableProgressTracking)
                    {
                        currentBatch++;
                        _logger.LogInformation("Processing batch {CurrentBatch}/{TotalBatches}",
                            currentBatch, totalBatches);
                    }

                    var batchResult = await ProcessBatchAsync(
                        batch, duplicateHandling, cancellationToken);

                    result.Merge(batchResult);
                }

                await transaction.CommitAsync(cancellationToken);
                _logger.LogInformation("Bulk upsert completed: {Inserted} inserted, {Updated} updated, {Skipped} skipped",
                    result.Inserted, result.Updated, result.Skipped);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await transaction.RollbackAsync(cancellationToken);
                _context.ChangeTracker.Clear();

                _logger.LogError(ex, "Bulk upsert failed after processing {Inserted} records", result.Inserted);
                throw new RepositoryException($"Bulk upsert failed. Processed: {result.Inserted} records", ex);
            }
        });

        return result;
    }

    public virtual async Task<BulkOperationResult> BulkUpdateAsync(
        IEnumerable<T> entities,
        Expression<Func<T, object>> keySelector,
        Expression<Func<T, object>>[] updateProperties,
        int batchSize = DefaultBatchSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(keySelector);

        var result = new BulkOperationResult();
        var strategy = _context.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);

            try
            {
                var batches = entities.Chunk(batchSize);
                var keyPropertyNames = GetPropertyNames(keySelector);
                var updatePropertyNames = updateProperties.SelectMany(GetPropertyNames).Distinct().ToList();

                foreach (var batch in batches)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var batchResult = await UpdateBatchAsync(
                        batch, keyPropertyNames, updatePropertyNames, cancellationToken);

                    result.Merge(batchResult);
                }

                await transaction.CommitAsync(cancellationToken);
                _logger.LogInformation("Bulk update completed: {Updated} updated", result.Updated);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await transaction.RollbackAsync(cancellationToken);
                _context.ChangeTracker.Clear();

                _logger.LogError(ex, "Bulk update failed after processing {Updated} records", result.Updated);
                throw new RepositoryException($"Bulk update failed. Processed: {result.Updated} records", ex);
            }
        });

        return result;
    }

    private async Task<BulkOperationResult> ProcessBatchAsync(
        IEnumerable<T> batch,
        DuplicateHandling duplicateHandling,
        CancellationToken cancellationToken)
    {
        var result = new BulkOperationResult();
        var batchList = batch as IList<T> ?? batch.ToList();

        if (!batchList.Any()) return result;

        var keyProperties = GetPrimaryKeyProperties();
        if (keyProperties.Count == 0)
        {
            // No primary key - treat all as new records
            await _entities.AddRangeAsync(batchList, cancellationToken);
            await SaveChangesWithRetryAsync(cancellationToken);
            result.Inserted += batchList.Count;
            _context.ChangeTracker.Clear();
            return result;
        }

        var existingEntities = await FindExistingEntitiesAsync(batchList, keyProperties, cancellationToken);
        var existingKeys = new HashSet<string>(
            existingEntities.Select(e => GetEntityKey(e, keyProperties)));

        var (toInsert, toUpdate, toSkip) = CategorizeEntities(
            batchList, existingKeys, keyProperties, duplicateHandling);

        if (toInsert.Any())
        {
            await _entities.AddRangeAsync(toInsert, cancellationToken);
            result.Inserted += toInsert.Count;
        }

        if (toUpdate.Any())
        {
            _entities.UpdateRange(toUpdate);
            result.Updated += toUpdate.Count;
        }

        result.Skipped += toSkip.Count;

        if (toInsert.Any() || toUpdate.Any())
        {
            await SaveChangesWithRetryAsync(cancellationToken);
        }

        _context.ChangeTracker.Clear();
        return result;
    }

    private async Task<BulkOperationResult> UpdateBatchAsync(
        IEnumerable<T> batch,
        IReadOnlyList<string> keyPropertyNames,  // Changed from keyProperties to keyPropertyNames
        IReadOnlyList<string> updatePropertyNames,
        CancellationToken cancellationToken)
    {
        var result = new BulkOperationResult();
        var batchList = batch as IList<T> ?? batch.ToList();

        if (!batchList.Any()) return result;

        // Convert property names to EF Core properties
        var keyProperties = GetPropertiesFromNames(keyPropertyNames);
        if (keyProperties.Count == 0)
        {
            _logger.LogWarning("No valid key properties found for update operation");
            return result;
        }

        var existingEntities = await FindExistingEntitiesAsync(batchList, keyProperties, cancellationToken);
        var existingMap = existingEntities.ToDictionary(e => GetEntityKey(e, keyProperties));

        var toUpdate = new List<T>();

        foreach (var entity in batchList)
        {
            var key = GetEntityKey(entity, keyProperties);
            if (existingMap.TryGetValue(key, out var existing))
            {
                UpdateEntityProperties(existing, entity, updatePropertyNames);
                toUpdate.Add(existing);
            }
        }

        if (toUpdate.Any())
        {
            _entities.UpdateRange(toUpdate);
            await SaveChangesWithRetryAsync(cancellationToken);
            result.Updated += toUpdate.Count;
            _context.ChangeTracker.Clear();
        }

        return result;
    }

    private (List<T> toInsert, List<T> toUpdate, List<T> toSkip) CategorizeEntities(
        IList<T> batch,
        HashSet<string> existingKeys,
        IReadOnlyList<IProperty> keyProperties,
        DuplicateHandling duplicateHandling)
    {
        var toInsert = new List<T>();
        var toUpdate = new List<T>();
        var toSkip = new List<T>();

        foreach (var entity in batch)
        {
            var key = GetEntityKey(entity, keyProperties);
            var exists = existingKeys.Contains(key);

            if (!exists)
            {
                toInsert.Add(entity);
            }
            else
            {
                switch (duplicateHandling)
                {
                    case DuplicateHandling.Skip:
                        toSkip.Add(entity);
                        break;
                    case DuplicateHandling.Update:
                        toUpdate.Add(entity);
                        break;
                    case DuplicateHandling.Throw:
                        throw new RepositoryException($"Duplicate entity found with key: {key}");
                }
            }
        }

        return (toInsert, toUpdate, toSkip);
    }

    private async Task<List<T>> FindExistingEntitiesAsync(
        IList<T> batch,
        IReadOnlyList<IProperty> keyProperties,
        CancellationToken cancellationToken)
    {
        var keys = batch.Select(e => GetEntityKeyValues(e, keyProperties)).ToList();
        return await QueryEntitiesByKeys(keys, keyProperties, cancellationToken);
    }

    private async Task<List<T>> QueryEntitiesByKeys(
        List<object[]> keys,
        IReadOnlyList<IProperty> keyProperties,
        CancellationToken cancellationToken)
    {
        if (!keys.Any()) return new List<T>();

        var parameter = Expression.Parameter(typeof(T), "e");

        var orExpressions = new List<Expression>();

        foreach (var keyValues in keys)
        {
            var andExpressions = new List<Expression>();

            for (int i = 0; i < keyProperties.Count; i++)
            {
                var property = keyProperties[i];
                var value = keyValues[i];

                var propertyAccess = Expression.Property(parameter, property.Name);
                var constant = Expression.Constant(value);
                var equalsExpression = Expression.Equal(propertyAccess, constant);
                andExpressions.Add(equalsExpression);
            }

            var andExpression = andExpressions.Aggregate(Expression.AndAlso);
            orExpressions.Add(andExpression);
        }

        var orExpression = orExpressions.Aggregate(Expression.OrElse);
        var lambda = Expression.Lambda<Func<T, bool>>(orExpression, parameter);

        return await _entities.AsNoTracking().Where(lambda).ToListAsync(cancellationToken);
    }

    private IReadOnlyList<IProperty> GetPrimaryKeyProperties()
    {
        var entityType = _context.Model.FindEntityType(typeof(T));
        return entityType?.FindPrimaryKey()?.Properties ?? Array.Empty<IProperty>();
    }

    private IReadOnlyList<IProperty> GetPropertiesFromNames(IReadOnlyList<string> propertyNames)
    {
        var entityType = _context.Model.FindEntityType(typeof(T));
        var properties = new List<IProperty>();

        foreach (var propertyName in propertyNames)
        {
            var property = entityType?.FindProperty(propertyName);
            if (property != null)
            {
                properties.Add(property);
            }
        }

        return properties;
    }

    private string GetEntityKey(T entity, IReadOnlyList<IProperty> keyProperties)
    {
        var keyValues = keyProperties.Select(p =>
            p.GetGetter().GetClrValue(entity)?.ToString() ?? "NULL");
        return string.Join("|", keyValues);
    }

    private object[] GetEntityKeyValues(T entity, IReadOnlyList<IProperty> keyProperties)
    {
        return keyProperties.Select(p => p.GetGetter().GetClrValue(entity)).ToArray();
    }

    private static List<string> GetPropertyNames(Expression<Func<T, object>> expression)
    {
        if (expression.Body is MemberExpression memberExpression)
        {
            return new List<string> { memberExpression.Member.Name };
        }

        if (expression.Body is NewExpression newExpression)
        {
            return newExpression.Members?.Select(m => m.Name).ToList() ?? new List<string>();
        }

        if (expression.Body is UnaryExpression unaryExpression &&
            unaryExpression.Operand is MemberExpression operandMember)
        {
            return new List<string> { operandMember.Member.Name };
        }

        throw new ArgumentException("Invalid expression type");
    }

    private static void UpdateEntityProperties(T existing, T updated, IReadOnlyList<string> properties)
    {
        var entityType = typeof(T);
        foreach (var propertyName in properties)
        {
            var property = entityType.GetProperty(propertyName);
            if (property != null && property.CanWrite)
            {
                var newValue = property.GetValue(updated);
                property.SetValue(existing, newValue);
            }
        }
    }

    private async Task SaveChangesWithRetryAsync(CancellationToken cancellationToken)
    {
        var retryCount = 0;

        while (true)
        {
            try
            {
                await _context.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (DbUpdateException ex) when (IsTransientException(ex) && retryCount < MaxRetryCount)
            {
                retryCount++;
                var delay = TimeSpan.FromMilliseconds(100 * Math.Pow(2, retryCount));

                _logger.LogWarning(ex,
                    "Transient error on save. Retry {RetryCount}/{MaxRetries} after {Delay}ms",
                    retryCount, MaxRetryCount, delay.TotalMilliseconds);

                await Task.Delay(delay, cancellationToken);
                ResetChangeTracker();
            }
        }
    }

    private void ResetChangeTracker()
    {
        foreach (var entry in _context.ChangeTracker.Entries())
        {
            entry.State = EntityState.Detached;
        }
    }

    private bool IsTransientException(DbUpdateException ex)
    {
        return ex.InnerException is SqlException sqlEx && sqlEx.Number switch
        {
            1205 => true, // Deadlock
            -2 => true,   // Timeout
            701 => true,  // Out of memory
            1204 => true, // Lock error
            8624 => true, // Query timeout
            _ => false
        };
    }


public class BulkOperationResult
{
    public int Inserted { get; set; }
    public int Updated { get; set; }
    public int Skipped { get; set; }
    public int TotalProcessed => Inserted + Updated + Skipped;

    public void Merge(BulkOperationResult other)
    {
        Inserted += other.Inserted;
        Updated += other.Updated;
        Skipped += other.Skipped;
    }
}

public enum DuplicateHandling
{
    Skip,   // Ignore duplicates, insert only new records
    Update, // Update existing records (upsert)
    Throw   // Throw exception if duplicates found
}

public class RepositoryException : Exception
{
    public RepositoryException(string message) : base(message) { }
    public RepositoryException(string message, Exception innerException) : base(message, innerException) { }
}
    #endregion
    public virtual async Task<int> BulkUpdateAsync(
        Expression<Func<T, bool>> predicate,
        Expression<Func<SetPropertyCalls<T>, SetPropertyCalls<T>>> setPropertyCalls,
        int batchSize = DefaultBatchSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(setPropertyCalls);
        // For InMemory database, use a different approach
        if (_context.Database.ProviderName == "Microsoft.EntityFrameworkCore.InMemory")
        {
            return await HandleInMemoryBulkDeleteAsync(predicate, batchSize, cancellationToken);
        }
        var totalUpdated = 0;
        var hasMore = true;
        var skip = 0;

        while (hasMore && !cancellationToken.IsCancellationRequested)
        {
            var batchIds = await _entities
                .Where(predicate)
                .OrderBy(x => EF.Property<object>(x, GetPrimaryKeyName()))
                .Skip(skip)
                .Take(batchSize)
                .Select(x => EF.Property<object>(x, GetPrimaryKeyName()))
                .ToListAsync(cancellationToken);

            if (batchIds.Count == 0)
            {
                hasMore = false;
                continue;
            }

            var batchPredicate = CreateBatchPredicate(batchIds);
            var updated = await _entities
                .Where(batchPredicate)
                .ExecuteUpdateAsync(setPropertyCalls, cancellationToken);

            totalUpdated += updated;
            skip += batchSize;

            if (updated < batchSize)
                hasMore = false;
        }

        return totalUpdated;
    }

    public virtual async Task<int> BulkDeleteAsync(
        Expression<Func<T, bool>> predicate,
        int batchSize = DefaultBatchSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);

        // For InMemory database, use a different approach
        if (_context.Database.ProviderName == "Microsoft.EntityFrameworkCore.InMemory")
        {
            return await HandleInMemoryBulkDeleteAsync(predicate, batchSize, cancellationToken);
        }

        var totalDeleted = 0;
        var hasMore = true;
        var skip = 0;

        while (hasMore && !cancellationToken.IsCancellationRequested)
        {
            var batchIds = await _entities
                .Where(predicate)
                .OrderBy(x => EF.Property<object>(x, GetPrimaryKeyName()))
                .Skip(skip)
                .Take(batchSize)
                .Select(x => EF.Property<object>(x, GetPrimaryKeyName()))
                .ToListAsync(cancellationToken);

            if (batchIds.Count == 0)
            {
                hasMore = false;
                continue;
            }

            var batchPredicate = CreateBatchPredicate(batchIds);
            var deleted = await _entities
                .Where(batchPredicate)
                .ExecuteDeleteAsync(cancellationToken);

            totalDeleted += deleted;
            skip += batchSize;

            if (deleted < batchSize)
                hasMore = false;
        }

        return totalDeleted;
    }
    private async Task<int> HandleInMemoryBulkDeleteAsync(
    Expression<Func<T, bool>> predicate,
    int batchSize,
    CancellationToken cancellationToken)
    {
        var totalDeleted = 0;
        var hasMore = true;
        var skip = 0;

        while (hasMore && !cancellationToken.IsCancellationRequested)
        {
            var batchEntities = await _entities
                .Where(predicate)
                .OrderBy(x => EF.Property<object>(x, GetPrimaryKeyName()))
                .Skip(skip)
                .Take(batchSize)
                .ToListAsync(cancellationToken);

            if (batchEntities.Count == 0)
            {
                hasMore = false;
                continue;
            }

            // For InMemory, delete entities directly
            _entities.RemoveRange(batchEntities);
            await _context.SaveChangesAsync(cancellationToken);

            totalDeleted += batchEntities.Count;
            skip += batchSize;

            if (batchEntities.Count < batchSize)
                hasMore = false;
        }

        return totalDeleted;
    }

    // NEW: Streaming for large datasets
    public virtual async IAsyncEnumerable<T> StreamAllAsync(
    [System.Runtime.CompilerServices.EnumeratorCancellation]
    CancellationToken cancellationToken = default)
    {
        // Check if the database provider supports relational operations
        if (_context.Database.IsRelational())
        {
            // Use fast, direct SQL for relational providers (SQL Server, PostgreSQL, etc.)
            await using var command = _context.Database.GetDbConnection().CreateCommand();
            command.CommandText = $"SELECT * FROM {GetTableName()}";

            await _context.Database.OpenConnectionAsync(cancellationToken);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                var entity = MapReaderToEntity(reader);
                if (entity != null)
                    yield return entity;
            }
        }
        else
        {
            // Fallback to standard EF Core for InMemory and other non-relational providers
            await foreach (var entity in _entities.AsNoTracking().AsAsyncEnumerable().WithCancellation(cancellationToken))
            {
                yield return entity;
            }
        }
    }

    public virtual async IAsyncEnumerable<T> StreamWhereAsync(
    Expression<Func<T, bool>> predicate,
    int batchSize = DefaultBatchSize,
    [System.Runtime.CompilerServices.EnumeratorCancellation]
    CancellationToken cancellationToken = default)
    {
        if (!_context.Database.IsRelational())
        {
            // Fallback for non-relational providers
            await foreach (var entity in _entities.Where(predicate).AsNoTracking().AsAsyncEnumerable().WithCancellation(cancellationToken))
            {
                yield return entity;
            }
            yield break;
        }

        // Original relational implementation...
        var skip = 0;
        var hasMore = true;
        while (hasMore && !cancellationToken.IsCancellationRequested)
        {
            var batch = await _entities
                .Where(predicate)
                .OrderBy(x => EF.Property<object>(x, GetPrimaryKeyName()))
                .Skip(skip)
                .Take(batchSize)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            foreach (var entity in batch)
            {
                yield return entity;
            }

            if (batch.Count < batchSize)
                hasMore = false;

            skip += batchSize;
        }
    }

    // NEW: Parallel processing for large datasets
    public virtual async Task<IReadOnlyList<TResult>> ProcessInParallelAsync<TResult>(
        Expression<Func<T, bool>> predicate,
        Func<T, TResult> processor,
        int maxDegreeOfParallelism = 4,
        int batchSize = DefaultBatchSize,
        CancellationToken cancellationToken = default)
    {
        var results = new ConcurrentBag<TResult>();
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = maxDegreeOfParallelism,
            CancellationToken = cancellationToken
        };

        await Parallel.ForEachAsync(
            StreamWhereAsync(predicate, batchSize, cancellationToken),
            options,
            async (entity, token) =>
            {
                var result = processor(entity);
                results.Add(result);
            });

        return results.ToList();
    }

    // NEW: Chunked processing for memory efficiency
    public virtual async Task ProcessInChunksAsync(
        Expression<Func<T, bool>> predicate,
        Func<List<T>, Task> chunkProcessor,
        int chunkSize = DefaultBatchSize,
        CancellationToken cancellationToken = default)
    {
        var skip = 0;
        var hasMore = true;

        while (hasMore && !cancellationToken.IsCancellationRequested)
        {
            var chunk = await _entities
                .Where(predicate)
                .OrderBy(x => EF.Property<object>(x, GetPrimaryKeyName()))
                .Skip(skip)
                .Take(chunkSize)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            if (chunk.Count == 0)
            {
                hasMore = false;
                continue;
            }

            await chunkProcessor(chunk);
            skip += chunkSize;

            if (chunk.Count < chunkSize)
                hasMore = false;
        }
    }

    // NEW: Efficient count for large datasets
    public virtual async Task<long> LongCountAsync(
        Expression<Func<T, bool>>? predicate = null,
        CancellationToken cancellationToken = default)
    {
        return predicate != null
            ? await _entities.LongCountAsync(predicate, cancellationToken)
            : await _entities.LongCountAsync(cancellationToken);
    }

    // Helper methods
    private string GetPrimaryKeyName()
    {
        var entityType = _context.Model.FindEntityType(typeof(T));
        var primaryKey = entityType?.FindPrimaryKey();
        return primaryKey?.Properties.First().Name ?? "Id";
    }

    private Expression<Func<T, bool>> CreateBatchPredicate(List<object> ids)
    {
        if (ids == null || !ids.Any())
            return x => false;

        var parameter = Expression.Parameter(typeof(T), "x");
        var property = Expression.Property(parameter, GetPrimaryKeyName());
        var primaryKeyType = property.Type;

        // Build OR expression: x => x.Id == id1 || x.Id == id2 || ...
        Expression? finalExpression = null;

        foreach (var id in ids)
        {
            var convertedId = Convert.ChangeType(id, primaryKeyType);
            var constant = Expression.Constant(convertedId);
            var equalsExpression = Expression.Equal(property, constant);

            finalExpression = finalExpression == null
                ? equalsExpression
                : Expression.OrElse(finalExpression, equalsExpression);
        }

        return Expression.Lambda<Func<T, bool>>(finalExpression ?? Expression.Constant(false), parameter);
    }

    private string GetTableName()
    {
        var entityType = _context.Model.FindEntityType(typeof(T));
        return entityType?.GetTableName() ?? typeof(T).Name + "s";
    }

    private T? MapReaderToEntity(System.Data.Common.DbDataReader reader)
    {
        // Simplified mapping - in production, you might want a more robust solution
        try
        {
            var entity = Activator.CreateInstance<T>();
            for (int i = 0; i < reader.FieldCount; i++)
            {
                var prop = typeof(T).GetProperty(reader.GetName(i));
                if (prop != null && !reader.IsDBNull(i))
                {
                    var value = reader.GetValue(i);
                    prop.SetValue(entity, value);
                }
            }
            return entity;
        }
        catch
        {
            return null;
        }
    }
}