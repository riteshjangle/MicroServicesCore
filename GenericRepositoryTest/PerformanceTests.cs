using GenericFramework.Extensions;
using GenericFramework.GenericRepository;
using GenericFramework.UnitOfWork;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;
using Xunit;

namespace GenericFramework.Tests
{
    public class TestEntity
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public bool IsActive { get; set; } = true;
        public int CategoryId { get; set; }
        public string Status { get; set; } = "Pending";
    }

    public class TestDbContext : DbContext
    {
        public TestDbContext(DbContextOptions<TestDbContext> options) : base(options) { }

        public DbSet<TestEntity> TestEntities { get; set; } = null!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<TestEntity>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Name).HasMaxLength(255);
                entity.Property(e => e.Description).HasMaxLength(1000);
                entity.Property(e => e.Amount).HasColumnType("decimal(18,2)");
                entity.Property(e => e.Status).HasMaxLength(50);

                entity.HasIndex(e => e.CategoryId);
                entity.HasIndex(e => e.IsActive);
                entity.HasIndex(e => e.Status);
            });
        }
    }

    public class PerformanceTests : IAsyncLifetime
    {
        private readonly TestDbContext _context;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IGenericRepository<TestEntity> _repository;
        private readonly List<TestEntity> _testData;
        private const int LARGE_DATASET_SIZE = 100000; // Simulate millions with 100K for practical testing
        private const int BATCH_SIZE = 5000;
        private readonly Stopwatch _stopwatch;

        public PerformanceTests()
        {
            // Setup in-memory database
            var serviceProvider = new ServiceCollection()
                .AddEntityFrameworkInMemoryDatabase()
                .BuildServiceProvider();

            var options = new DbContextOptionsBuilder<TestDbContext>()
                .UseInMemoryDatabase($"TestDb_{Guid.NewGuid()}")
                .UseInternalServiceProvider(serviceProvider)
                .Options;

            _context = new TestDbContext(options);

            var loggerFactory = LoggerFactory.Create(builder => builder.AddConsole());
            _unitOfWork = new GenericFramework.UnitOfWork.UnitOfWork(_context, loggerFactory);
            _repository = _unitOfWork.GetRepository<TestEntity>();

            _testData = new List<TestEntity>();
            _stopwatch = new Stopwatch();
        }

        public async Task InitializeAsync()
        {
            await GenerateTestDataAsync();
            await Console.Out.WriteLineAsync($"Generated {_testData.Count} test entities for performance testing");
        }

        public Task DisposeAsync()
        {
            _context?.Dispose();
            return Task.CompletedTask;
        }

        private async Task GenerateTestDataAsync()
        {
            var random = new Random();
            for (int i = 1; i <= LARGE_DATASET_SIZE; i++)
            {
                _testData.Add(new TestEntity
                {
                    Id = i,
                    Name = $"Entity_{i}",
                    Description = $"Test description for entity {i}",
                    Amount = random.Next(100, 10000),
                    CreatedAt = DateTime.UtcNow.AddDays(-random.Next(1, 365)),
                    UpdatedAt = DateTime.UtcNow,
                    IsActive = i % 10 != 0, // 90% active
                    CategoryId = random.Next(1, 10),
                    Status = random.Next(0, 3) switch { 0 => "Pending", 1 => "Approved", _ => "Rejected" }
                });

                // Batch insert to avoid memory issues
                if (i % BATCH_SIZE == 0)
                {
                    await _repository.BulkInsertAsync(_testData.Skip(i - BATCH_SIZE).Take(BATCH_SIZE));
                    await _unitOfWork.SaveChangesAsync();
                    await Console.Out.WriteLineAsync($"Inserted batch up to {i} entities");
                }
            }

            // Insert remaining entities
            var remaining = _testData.Count % BATCH_SIZE;
            if (remaining > 0)
            {
                await _repository.BulkInsertAsync(_testData.TakeLast(remaining));
                await _unitOfWork.SaveChangesAsync();
            }
        }

        [Fact]
        public async Task Test_GetAllAsync_Performance()
        {
            _stopwatch.Restart();
            var result = await _repository.GetAllAsync();
            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"GetAllAsync took {_stopwatch.ElapsedMilliseconds}ms for {result.Count} entities");

            Assert.NotNull(result);
            Assert.InRange(_stopwatch.ElapsedMilliseconds, 0, 5000); // Should complete within 5 seconds
        }

        [Fact]
        public async Task Test_GetByIdAsync_Performance()
        {
            _stopwatch.Restart();
            var entity = await _repository.GetByIdAsync(50000);
            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"GetByIdAsync took {_stopwatch.ElapsedMilliseconds}ms");

            Assert.NotNull(entity);
            Assert.Equal(50000, entity.Id);
        }

        [Fact]
        public async Task Test_FirstOrDefaultAsync_Performance()
        {
            _stopwatch.Restart();
            var entity = await _repository.FirstOrDefaultAsync(x => x.CategoryId == 5 && x.IsActive);
            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"FirstOrDefaultAsync took {_stopwatch.ElapsedMilliseconds}ms");

            Assert.NotNull(entity);
            Assert.Equal(5, entity.CategoryId);
        }

        [Fact]
        public async Task Test_CountAsync_Performance()
        {
            _stopwatch.Restart();
            var count = await _repository.CountAsync(x => x.IsActive);
            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"CountAsync took {_stopwatch.ElapsedMilliseconds}ms - Active entities: {count}");

            Assert.True(count > 0);
        }

        [Fact]
        public async Task Test_LongCountAsync_Performance()
        {
            _stopwatch.Restart();
            var count = await _repository.LongCountAsync();
            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"LongCountAsync took {_stopwatch.ElapsedMilliseconds}ms - Total entities: {count}");

            Assert.Equal(LARGE_DATASET_SIZE, count);
        }

        [Fact]
        public async Task Test_AnyAsync_Performance()
        {
            _stopwatch.Restart();
            var exists = await _repository.AnyAsync(x => x.Amount > 5000);
            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"AnyAsync took {_stopwatch.ElapsedMilliseconds}ms - Exists: {exists}");

            Assert.True(exists);
        }

        [Fact]
        public async Task Test_MaxAsync_MinAsync_Performance()
        {
            _stopwatch.Restart();
            var maxAmount = await _repository.MaxAsync(x => x.Amount);
            var minAmount = await _repository.MinAsync(x => x.Amount);
            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"MaxAsync/MinAsync took {_stopwatch.ElapsedMilliseconds}ms - Max: {maxAmount}, Min: {minAmount}");

            Assert.True(maxAmount > minAmount);
        }

        [Fact]
        public async Task Test_GetWithInclude_Performance()
        {
            _stopwatch.Restart();
            var entities = _repository.GetWithInclude(
                x => x.CategoryId == 3 && x.Status == "Approved"
            ).Take(100).ToList();
            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"GetWithInclude took {_stopwatch.ElapsedMilliseconds}ms - Found: {entities.Count} entities");

            Assert.All(entities, e => Assert.Equal(3, e.CategoryId));
            Assert.All(entities, e => Assert.Equal("Approved", e.Status));
        }

        [Fact]
        public async Task Test_BulkInsertAsync_Performance()
        {
            var newEntities = new List<TestEntity>();
            for (int i = LARGE_DATASET_SIZE + 1; i <= LARGE_DATASET_SIZE + 10000; i++)
            {
                newEntities.Add(new TestEntity
                {
                    Id = i,
                    Name = $"New_Entity_{i}",
                    Description = $"New test entity {i}",
                    Amount = 1000,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow,
                    IsActive = true,
                    CategoryId = 1,
                    Status = "Pending"
                });
            }

            _stopwatch.Restart();
            var insertedCount = await _repository.BulkInsertAsync(newEntities, batchSize: 1000);
            await _unitOfWork.SaveChangesAsync();
            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"BulkInsertAsync took {_stopwatch.ElapsedMilliseconds}ms - Inserted: {insertedCount} entities");

            Assert.Equal(10000, insertedCount);
        }

        [Fact]
        public async Task Test_BulkUpdateAsync_Performance()
        {
            _stopwatch.Restart();
            var updatedCount = await _repository.BulkUpdateAsync(
                predicate: x => x.CategoryId == 2 && x.IsActive,
                setPropertyCalls: calls => calls
                    .SetProperty(x => x.Status, "Processed")
                    .SetProperty(x => x.UpdatedAt, DateTime.UtcNow),
                batchSize: 2000
            );
            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"BulkUpdateAsync took {_stopwatch.ElapsedMilliseconds}ms - Updated: {updatedCount} entities");

            Assert.True(updatedCount > 0);
        }

        [Fact]
        public async Task Test_BulkDeleteAsync_Performance()
        {
            // First create some entities to delete
            var entitiesToDelete = new List<TestEntity>();
            for (int i = LARGE_DATASET_SIZE + 10001; i <= LARGE_DATASET_SIZE + 11000; i++)
            {
                entitiesToDelete.Add(new TestEntity
                {
                    Id = i,
                    Name = $"ToDelete_{i}",
                    Description = $"Entity to delete {i}",
                    Amount = 500,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow,
                    IsActive = true,
                    CategoryId = 99,
                    Status = "ToDelete"
                });
            }

            await _repository.BulkInsertAsync(entitiesToDelete);
            await _unitOfWork.SaveChangesAsync();

            _stopwatch.Restart();
            var deletedCount = await _repository.BulkDeleteAsync(
                predicate: x => x.CategoryId == 99,
                batchSize: 1000
            );
            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"BulkDeleteAsync took {_stopwatch.ElapsedMilliseconds}ms - Deleted: {deletedCount} entities");

            Assert.Equal(1000, deletedCount);
        }

        [Fact]
        public async Task Test_ExecuteUpdateAsync_Performance()
        {
            _stopwatch.Restart();
            var updatedCount = await _repository.ExecuteUpdateAsync(
                predicate: x => x.Status == "Pending" && x.CreatedAt < DateTime.UtcNow.AddDays(-30),
                setPropertyCalls: calls => calls
                    .SetProperty(x => x.Status, "Expired")
                    .SetProperty(x => x.UpdatedAt, DateTime.UtcNow)
            );
            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"ExecuteUpdateAsync took {_stopwatch.ElapsedMilliseconds}ms - Updated: {updatedCount} entities");

            Assert.True(updatedCount >= 0);
        }

        [Fact]
        public async Task Test_ExecuteDeleteAsync_Performance()
        {
            // Create test entities to delete
            var tempEntities = new List<TestEntity>();
            for (int i = LARGE_DATASET_SIZE + 11001; i <= LARGE_DATASET_SIZE + 11100; i++)
            {
                tempEntities.Add(new TestEntity
                {
                    Id = i,
                    Name = $"Temp_{i}",
                    Description = $"Temporary entity {i}",
                    Amount = 100,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow,
                    IsActive = true,
                    CategoryId = 88,
                    Status = "Temporary"
                });
            }

            await _repository.BulkInsertAsync(tempEntities);
            await _unitOfWork.SaveChangesAsync();

            _stopwatch.Restart();
            var deletedCount = await _repository.ExecuteDeleteAsync(x => x.CategoryId == 88);
            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"ExecuteDeleteAsync took {_stopwatch.ElapsedMilliseconds}ms - Deleted: {deletedCount} entities");

            Assert.Equal(100, deletedCount);
        }

        [Fact]
        public async Task Test_StreamAllAsync_Performance()
        {
            var counter = 0;
            _stopwatch.Restart();

            await foreach (var entity in _repository.StreamAllAsync())
            {
                counter++;
                if (counter % 10000 == 0)
                {
                    await Console.Out.WriteLineAsync($"Streamed {counter} entities...");
                }
            }

            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"StreamAllAsync took {_stopwatch.ElapsedMilliseconds}ms - Total: {counter} entities");

            Assert.Equal(LARGE_DATASET_SIZE, counter);
        }

        [Fact]
        public async Task Test_StreamWhereAsync_Performance()
        {
            var counter = 0;
            _stopwatch.Restart();

            await foreach (var entity in _repository.StreamWhereAsync(
                x => x.IsActive && x.Amount > 1000,
                batchSize: 2000))
            {
                counter++;
                // Process entity if needed
            }

            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"StreamWhereAsync took {_stopwatch.ElapsedMilliseconds}ms - Processed: {counter} entities");

            Assert.True(counter > 0);
        }

        [Fact]
        public async Task Test_ProcessInParallelAsync_Performance()
        {
            _stopwatch.Restart();
            var results = await _repository.ProcessInParallelAsync(
                predicate: x => x.CategoryId.In(1, 2, 3) && x.IsActive,
                processor: entity => new { entity.Id, ProcessedAmount = entity.Amount * 1.1m },
                maxDegreeOfParallelism: 8,
                batchSize: 3000
            );
            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"ProcessInParallelAsync took {_stopwatch.ElapsedMilliseconds}ms - Processed: {results.Count} entities");

            Assert.True(results.Count > 0);
            Assert.All(results, r => Assert.True(r.ProcessedAmount > 0));
        }

        [Fact]
        public async Task Test_ProcessInChunksAsync_Performance()
        {
            var totalProcessed = 0;
            _stopwatch.Restart();

            await _repository.ProcessInChunksAsync(
                predicate: x => x.Status == "Approved",
                chunkProcessor: async chunk =>
                {
                    totalProcessed += chunk.Count;
                    // Simulate processing
                    await Task.Delay(1);
                },
                chunkSize: 2500
            );

            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"ProcessInChunksAsync took {_stopwatch.ElapsedMilliseconds}ms - Processed: {totalProcessed} entities");

            Assert.True(totalProcessed > 0);
        }

        [Fact]
        public async Task Test_UpsertAsync_Performance()
        {
            var newEntity = new TestEntity
            {
                Id = LARGE_DATASET_SIZE + 20000,
                Name = "Upsert_Test",
                Description = "Test entity for upsert",
                Amount = 999,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
                IsActive = true,
                CategoryId = 7,
                Status = "Upserted"
            };

            _stopwatch.Restart();
            await _repository.UpsertAsync(newEntity, x => x.Id == newEntity.Id);
            await _unitOfWork.SaveChangesAsync();
            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"UpsertAsync (insert) took {_stopwatch.ElapsedMilliseconds}ms");

            // Test update
            newEntity.Amount = 1111;
            newEntity.Status = "Updated";

            _stopwatch.Restart();
            await _repository.UpsertAsync(newEntity, x => x.Id == newEntity.Id);
            await _unitOfWork.SaveChangesAsync();
            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"UpsertAsync (update) took {_stopwatch.ElapsedMilliseconds}ms");

            var retrieved = await _repository.GetByIdAsync(newEntity.Id);
            Assert.NotNull(retrieved);
            Assert.Equal(1111, retrieved.Amount);
            Assert.Equal("Updated", retrieved.Status);
        }

        [Fact]
        public async Task Test_RepositoryExtensions_Performance()
        {
            // Test Paginate
            var pagedResult = await _repository.GetMany(x => x.IsActive)
                .Paginate(2, 50)
                .ToListReadOnlyAsync();

            Assert.Equal(50, pagedResult.Count);

            // Test WhereIf
            var filteredQuery = _repository.GetMany(x => x.Amount > 0)
                .WhereIf(true, x => x.CategoryId == 1)
                .WhereIf(false, x => x.Status == "Invalid");

            var filteredResult = await filteredQuery.Take(10).ToListAsync();
            Assert.All(filteredResult, e => Assert.Equal(1, e.CategoryId));

            // Test OrderByDynamic
            var orderedQuery = _repository.GetMany(x => x.IsActive)
                .OrderByDynamic("Amount", descending: true)
                .Take(10);

            var orderedResult = await orderedQuery.ToListAsync();
            Assert.True(orderedResult.Count > 0);

            // Test EfficientAnyAsync
            var exists = await _repository.EfficientAnyAsync(x => x.Amount > 10000);
            Assert.True(exists);
        }

        [Fact]
        public async Task Test_Transaction_Performance()
        {
            _stopwatch.Restart();

            using var transaction = await _unitOfWork.BeginTransactionAsync();
            try
            {
                // Perform multiple operations
                await _repository.ExecuteUpdateAsync(
                    x => x.CategoryId == 4,
                    calls => calls.SetProperty(x => x.Status, "InTransaction")
                );

                var newEntity = new TestEntity
                {
                    Id = LARGE_DATASET_SIZE + 30000,
                    Name = "Transaction_Test",
                    Amount = 500,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow,
                    IsActive = true,
                    CategoryId = 4,
                    Status = "Transaction"
                };
                _repository.Insert(newEntity);

                await _unitOfWork.CommitTransactionAsync(transaction);
            }
            catch
            {
                await _unitOfWork.RollbackTransactionAsync(transaction);
                throw;
            }

            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"Transaction operations took {_stopwatch.ElapsedMilliseconds}ms");

            var entity = await _repository.GetByIdAsync(LARGE_DATASET_SIZE + 30000);
            Assert.NotNull(entity);
        }

        [Fact]
        public async Task Test_Query_Method_Performance()
        {
            _stopwatch.Restart();

            // The issue is that the join function needs to return IQueryable<TResult>
            // but we're returning IQueryable<T>. We need to apply the selector in the join.
            var result = _repository.Query(
                filter: x => x.IsActive && x.Amount > 500,
                selector: x => new { x.Id, x.Name, x.Amount },
                join: query => query.OrderBy(x => x.Amount)
                                   .Take(1000)
                                   .Select(x => new { x.Id, x.Name, x.Amount })
            ).ToList();

            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"Query method took {_stopwatch.ElapsedMilliseconds}ms - Results: {result.Count}");

            Assert.True(result.Count > 0);
            Assert.All(result, r => Assert.True(r.Amount > 500));
        }
        [Fact]
        public async Task Test_Query_Method_Performance1()
        {
            _stopwatch.Restart();

            // Define the selector expression separately to avoid duplication
            Expression<Func<TestEntity, QueryResult>> selector = x => new QueryResult
            {
                Id = x.Id,
                Name = x.Name,
                Amount = x.Amount
            };

            var result = _repository.Query<QueryResult>(
                filter: x => x.IsActive && x.Amount > 500,
                selector: selector,
                join: query => query.OrderBy(x => x.Amount)
                                   .Take(1000)
                                   .Select(selector) // This converts IQueryable<T> to IQueryable<TResult>
            ).ToList();

            _stopwatch.Stop();

            await Console.Out.WriteLineAsync($"Query method took {_stopwatch.ElapsedMilliseconds}ms - Results: {result.Count}");

            Assert.True(result.Count > 0);
            Assert.All(result, r => Assert.True(r.Amount > 500));
        }

        // Helper class for the projection result
        public class QueryResult
        {
            public int Id { get; set; }
            public string Name { get; set; } = string.Empty;
            public decimal Amount { get; set; }
        }
    }

    // Extension method for IN clause simulation
    public static class QueryableExtensions
    {
        public static IQueryable<T> Where<T>(this IQueryable<T> query, Expression<Func<T, bool>> predicate)
        {
            return System.Linq.Queryable.Where(query, predicate);
        }

        public static bool In<T>(this T item, params T[] items)
        {
            return items.Contains(item);
        }
    }
}