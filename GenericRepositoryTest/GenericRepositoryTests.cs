using GenericFramework.Extensions;
using GenericFramework.GenericRepository;
using GenericFramework.UnitOfWork;
using GenericRepositoryTest;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.Intrinsics.X86;
using System.Threading.Channels;
using System.Threading.Tasks;
using Xunit;

public class GenericRepositoryTests : IAsyncLifetime
{
    private TestDbContext _context;
    private UnitOfWork _unitOfWork;
    private IGenericRepository<TestEntity> _repository;
    private readonly ILoggerFactory _loggerFactory;

    public GenericRepositoryTests()
    {
        _loggerFactory = LoggerFactory.Create(builder => builder.AddConsole());
    }

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        _context = new TestDbContext(options);
        _unitOfWork = new UnitOfWork(_context, _loggerFactory);
        _repository = _unitOfWork.GetRepository<TestEntity>();

        // Seed the database with 10000 records
        var entities = new List<TestEntity>();
        for (int i = 1; i <= 10000; i++)
        {
            entities.Add(new TestEntity
            {
                Id = i,
                Name = $"Test Entity {i}",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
        }

        await _repository.BulkInsertAsync(entities);
        await _unitOfWork.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _context.DisposeAsync();
    }

    // Tests will go here
    [Fact]
    public async Task GetByIdAsync_WhenEntityExists_ReturnsEntity()
    {
        // Arrange
        var id = 1;

        // Act
        var result = await _repository.GetByIdAsync(id);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(id, result.Id);
    }

    [Fact]
    public async Task GetAllAsync_ReturnsAllEntities()
    {
        // Act
        var result = await _repository.GetAllAsync();

        // Assert
        Assert.Equal(10000, result.Count);
    }

    [Fact]
    public async Task CountAsync_ReturnsTotalCount()
    {
        // Act
        var result = await _repository.CountAsync();

        // Assert
        Assert.Equal(10000, result);
    }

    [Fact]
    public async Task ExistsAsync_WhenEntityExists_ReturnsTrue()
    {
        // Arrange
        var id = 1;

        // Act
        var result = await _repository.ExistsAsync(id);

        // Assert
        Assert.True(result);
    }

    [Fact]
    public async Task FirstOrDefaultAsync_WhenEntityExists_ReturnsEntity()
    {
        // Arrange
        var id = 1;

        // Act
        var result = await _repository.FirstOrDefaultAsync(x => x.Id == id);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(id, result.Id);
    }

    [Fact]
    public async Task SingleOrDefaultAsync_WhenEntityExists_ReturnsEntity()
    {
        // Arrange
        var id = 1;

        // Act
        var result = await _repository.SingleOrDefaultAsync(x => x.Id == id);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(id, result.Id);
    }

    [Fact]
    public void GetMany_WithPredicate_ReturnsFilteredEntities()
    {
        // Arrange
        var id = 1;

        // Act
        var result = _repository.GetMany(x => x.Id == id).ToList();

        // Assert
        Assert.Single(result);
        Assert.Equal(id, result[0].Id);
    }

    [Fact]
    public async Task Insert_AddsEntity()
    {
        // Arrange
        var entity = new TestEntity { Id = 10001, Name = "New Entity", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };

        // Act
        _repository.Insert(entity);
        await _unitOfWork.SaveChangesAsync();

        // Assert
        var result = await _repository.GetByIdAsync(10001);
        Assert.NotNull(result);
        Assert.Equal("New Entity", result.Name);
    }

    //Similarly, we can write tests for Update, Delete, etc

    [Fact]
    public async Task ExecuteDeleteAsync_DeletesEntities()
    {
        // Arrange
        var id = 1;

        // Act
        await _repository.ExecuteDeleteAsync(x => x.Id == id);
        await _unitOfWork.SaveChangesAsync();

        // Assert
        var result = await _repository.GetByIdAsync(id);
        Assert.Null(result);
    }

    [Fact]
    public async Task ExecuteUpdateAsync_UpdatesEntities()
    {
        // Arrange
        var id = 1;
        var newName = "Updated";

        // Act
        await _repository.ExecuteUpdateAsync(
            x => x.Id == id,
            s => s.SetProperty(e => e.Name, newName));
        await _unitOfWork.SaveChangesAsync();

        // Assert
        var result = await _repository.GetByIdAsync(id);
        Assert.Equal(newName, result.Name);
    }

    [Fact]
    public async Task MaxAsync_ReturnsMaxId()
    {
        // Act
        var result = await _repository.MaxAsync(x => x.Id);

        // Assert
        Assert.Equal(10000, result);
    }

    [Fact]
    public async Task MinAsync_ReturnsMinId()
    {
        // Act
        var result = await _repository.MinAsync(x => x.Id);

        // Assert
        Assert.Equal(1, result);
    }

    //Since we are using in-memory and no real includes, we can test the method without actual includes.
    [Fact]
    public void GetWithInclude_ReturnsFilteredEntities()
    {
        // Arrange
        var id = 1;

        // Act
        var result = _repository.GetWithInclude(x => x.Id == id).ToList();

        // Assert
        Assert.Single(result);
        Assert.Equal(id, result[0].Id);
    }

    [Fact]
    public void Query_WithFilterAndSelector_ReturnsProjectedEntities()
    {
        // Arrange
        var id = 1;

        // Act
        var result = _repository.Query(
            x => x.Id == id,
            x => x.Name).ToList();

        // Assert
        Assert.Single(result);
        Assert.Equal("Test Entity 1", result[0]);
    }

    [Fact]
    public async Task UpsertAsync_WhenEntityDoesNotExist_InsertsEntity()
    {
        // Arrange
        var entity = new TestEntity { Id = 10001, Name = "New Entity", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };

        // Act
        await _repository.UpsertAsync(entity, x => x.Id == 10001);
        await _unitOfWork.SaveChangesAsync();

        // Assert
        var result = await _repository.GetByIdAsync(10001);
        Assert.NotNull(result);
        Assert.Equal("New Entity", result.Name);
    }

    [Fact]
    public async Task UpsertAsync_WhenEntityExists_UpdatesEntity()
    {
        // Arrange
        var entity = new TestEntity { Id = 1, Name = "Updated Entity", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };

        // Act
        await _repository.UpsertAsync(entity, x => x.Id == 1);
        await _unitOfWork.SaveChangesAsync();

        // Assert
        var result = await _repository.GetByIdAsync(1);
        Assert.NotNull(result);
        Assert.Equal("Updated Entity", result.Name);
    }

    //We already used it in the setup, but we can test the count.
    [Fact]
    public async Task BulkInsertAsync_InsertsLargeNumberOfEntities()
    {
        // Arrange
        var entities = new List<TestEntity>();
        for (int i = 10001; i <= 20000; i++)
        {
            entities.Add(new TestEntity
            {
                Id = i,
                Name = $"Test Entity {i}",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
        }

        // Act
        await _repository.BulkInsertAsync(entities);
        await _unitOfWork.SaveChangesAsync();

        // Assert
        var count = await _repository.CountAsync();
        Assert.Equal(20000, count);
    }

    //For BulkUpdateAsync (the one with expression and setPropertyCalls):
    [Fact]
    public async Task BulkUpdateAsync_UpdatesLargeNumberOfEntities()
    {
        // Arrange
        var newName = "Updated";

        // Act
        await _repository.BulkUpdateAsync(
            x => x.Id <= 5000,
            s => s.SetProperty(e => e.Name, newName),
            batchSize: 1000);
        await _unitOfWork.SaveChangesAsync();

        // Assert
        var count = await _repository.CountAsync(x => x.Name == newName);
        Assert.Equal(5000, count);
    }

    [Fact]
    public async Task BulkDeleteAsync_DeletesLargeNumberOfEntities()
    {
        // Arrange
        // Act
        await _repository.BulkDeleteAsync(x => x.Id <= 5000, batchSize: 1000);
        await _unitOfWork.SaveChangesAsync();

        // Assert
        var count = await _repository.CountAsync();
        Assert.Equal(7000, count);
    }

    [Fact]
    public async Task StreamAllAsync_ReturnsAllEntities()
    {
        // Arrange
        var count = 0;

        // Act
        await foreach (var entity in _repository.StreamAllAsync())
        {
            count++;
        }

        // Assert
        Assert.Equal(10000, count);
    }

    [Fact]
    public async Task StreamWhereAsync_ReturnsFilteredEntities()
    {
        // Arrange
        var count = 0;

        // Act
        await foreach (var entity in _repository.StreamWhereAsync(x => x.Id <= 5000))
        {
            count++;
        }

        // Assert
        Assert.Equal(5000, count);
    }

    [Fact]
    public async Task ProcessInParallelAsync_ProcessesEntitiesInParallel()
    {
        // Arrange
        var results = new ConcurrentBag<int>();

        // Act
        var result = await _repository.ProcessInParallelAsync(
            x => x.Id <= 5000,
            entity => entity.Id,
            maxDegreeOfParallelism: 4,
            batchSize: 1000);

        // Assert
        Assert.Equal(5000, result.Count);
    }

    [Fact]
    public async Task ProcessInChunksAsync_ProcessesChunks()
    {
        // Arrange
        var chunkCount = 0;
        var totalProcessed = 0;

        // Act
        await _repository.ProcessInChunksAsync(
            x => x.Id <= 5000,
            chunk =>
            {
                chunkCount++;
                totalProcessed += chunk.Count;
                return Task.CompletedTask;
            },
            chunkSize: 1000);

        // Assert
        Assert.Equal(5, chunkCount);
        Assert.Equal(5000, totalProcessed);
    }

    [Fact]
    public async Task LongCountAsync_ReturnsLongCount()
    {
        // Act
        var result = await _repository.LongCountAsync();

        // Assert
        Assert.Equal(10000L, result);
    }

    //Now, for the extension methods:
    [Fact]
    public void Paginate_ReturnsPagedResults()
    {
        // Arrange
        var query = _repository.GetMany(x => x.Id <= 100);

        // Act
        var result = query.Paginate(2, 10).ToList();

        // Assert
        Assert.Equal(10, result.Count);
        // The second page should have ids 11 to 20
        Assert.Equal(11, result[0].Id);
    }
    [Fact]
    public void WhereIf_WhenConditionIsTrue_AppliesFilter()
    {
        // Arrange
        var condition = true;

        // Act
        var result = _repository.GetMany(x => x.Id <= 100).WhereIf(condition, x => x.Id > 50).ToList();

        // Assert
        Assert.All(result, x => Assert.True(x.Id > 50 && x.Id <= 100));
    }
    [Fact]
    public void OrderByDynamic_OrdersByProperty()
    {
        // Arrange
        var query = _repository.GetMany(x => x.Id <= 100);

        // Act
        var result = query.OrderByDynamic("Id", descending: true).ToList();

        // Assert
        Assert.Equal(100, result[0].Id);
    }

    //For BulkInsertWithProgressAsync:
    //We can test the progress reporting, but note that the method in the extension uses BulkInsertAsync which we already tested.
    //We can test the progress by capturing the progress reports.
    [Fact]
    public async Task BulkInsertWithProgressAsync_ReportsProgress()
    {
        // Arrange
        var entities = new List<TestEntity>();
        for (int i = 10001; i <= 11000; i++)
        {
            entities.Add(new TestEntity { Id = i, Name = $"Entity {i}" });
        }
        var progress = new Progress<int>();
        var progressReports = new List<int>();
        progress.ProgressChanged += (sender, value) => progressReports.Add(value);

        // Act
        await _repository.BulkInsertWithProgressAsync(entities, progress, batchSize: 500);

        // Assert
        // We expect two progress reports: 500 and 1000 (if batchSize is 500, then 500 and 1000)
        Assert.Equal(2, progressReports.Count);
        Assert.Equal(500, progressReports[0]);
        Assert.Equal(1000, progressReports[1]);
    }

    [Fact]
    public async Task SelectAsync_ProjectsEntities()
    {
        // Arrange
        var count = 0;

        // Act
        await foreach (var name in _repository.SelectAsync(x => x.Id <= 100, x => x.Name, batchSize: 10))
        {
            count++;
            Assert.StartsWith("Test Entity", name);
        }

        // Assert
        Assert.Equal(100, count);
    }

    [Fact]
    public async Task GetBatchAsync_ReturnsBatchWithContinuation()
    {
        // Arrange
        var batchSize = 100;

        // Act
        var firstBatch = await _repository.GetBatchAsync(x => x.Id <= 1000, batchSize: batchSize);
        var secondBatch = await _repository.GetBatchAsync(x => x.Id <= 1000, firstBatch.ContinuationToken, batchSize);

        // Assert
        Assert.Equal(batchSize, firstBatch.Items.Count);
        Assert.True(firstBatch.HasMore);
        Assert.Equal(batchSize, secondBatch.Items.Count);
        // The first batch should have the first 100, the second batch the next 100
        Assert.Equal(1, firstBatch.Items[0].Id);
        Assert.Equal(101, secondBatch.Items[0].Id);
    }

    [Fact]
    public async Task EfficientAnyAsync_WhenEntityExists_ReturnsTrue()
    {
        // Act
        var result = await _repository.EfficientAnyAsync(x => x.Id == 1);

        // Assert
        Assert.True(result);
    }
    // This covers most of the methods.We also need to test the UnitOfWork transaction methods.
    //We can write tests for BeginTransactionAsync, CommitTransactionAsync, and RollbackTransactionAsync.
    //But note: InMemory database does not support transactions. So we can test the methods without actual database transactions, but we can test the behavior of the unit of work.
    //We can test that CommitTransactionAsync saves changes and RollbackTransactionAsync does not.
    //We can use a real database for transaction tests, but for the purpose of this test, we'll skip the transaction tests with InMemory.
    //Alternatively, we can test the unit of work without the transaction:
    [Fact]
    public async Task SaveChangesAsync_SavesChanges()
    {
        // Arrange
        var entity = new TestEntity { Id = 10001, Name = "New Entity" };

        // Act
        _repository.Insert(entity);
        await _unitOfWork.SaveChangesAsync();

        // Assert
        var result = await _repository.GetByIdAsync(10001);
        Assert.NotNull(result);
    }
}