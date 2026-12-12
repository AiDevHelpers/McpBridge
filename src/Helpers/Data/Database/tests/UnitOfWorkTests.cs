using AiDevHelpers.Data.Common;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

using Xunit;

namespace AiDevHelpers.Data.Database.Tests;

public sealed class UnitOfWorkTests : IDisposable
{
    private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "uow-" + Guid.NewGuid().ToString("N"));
    private readonly CountingContextFactory _factory;
    private readonly UnitOfWork _uow;

    public UnitOfWorkTests()
    {
        _ = Directory.CreateDirectory(_dir);
        DbContextOptions<AiDevDbContext> options = new DbContextOptionsBuilder<AiDevDbContext>()
            .UseSqlite($"Data Source={Path.Combine(_dir, "test.db")}")
            .Options;
        using (AiDevDbContext setup = new(options))
        {
            setup.Database.EnsureCreated();
        }

        _factory = new CountingContextFactory(options);
        _uow = new UnitOfWork(_factory, new WriteGate(TimeSpan.FromSeconds(5)), NullLogger<UnitOfWork>.Instance);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // Test cleanup only; a locked file is left for the OS to reclaim.
        }
    }

    [Fact]
    public async Task ExecuteAsync_commits_and_returns_the_work_result()
    {
        int result = await _uow.ExecuteAsync((ctx, _) =>
        {
            ((AiDevDbContext)ctx).Probes.Add(new StorageProbe { Value = "a" });
            return Task.FromResult(7);
        });

        Assert.Equal(7, result);
        Assert.Equal(1, await CountRowsAsync());
    }

    [Fact]
    public async Task ExecuteAsync_rolls_back_and_rethrows_when_work_fails()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _uow.ExecuteAsync<int>((ctx, _) =>
        {
            ((AiDevDbContext)ctx).Probes.Add(new StorageProbe { Value = "a" });
            throw new InvalidOperationException("boom");
        }));

        Assert.Equal(0, await CountRowsAsync());
    }

    [Fact]
    public async Task Nested_ExecuteAsync_joins_the_ambient_context_and_opens_no_second_connection()
    {
        _factory.Created = 0;

        await _uow.ExecuteAsync(async (outer, _) =>
        {
            await _uow.ExecuteAsync((inner, _) =>
            {
                Assert.Same(outer, inner);
                ((AiDevDbContext)inner).Probes.Add(new StorageProbe { Value = "nested" });
                return Task.FromResult(0);
            });
            return 0;
        });

        Assert.Equal(1, _factory.Created);
        Assert.Equal(1, await CountRowsAsync());
    }

    [Fact]
    public async Task Queue_timeout_fails_a_second_writer_before_sqlite_busy_timeout()
    {
        UnitOfWork uow = new(_factory, new WriteGate(TimeSpan.FromMilliseconds(100)), NullLogger<UnitOfWork>.Instance);
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<int> first = uow.ExecuteAsync(async (_, _) =>
        {
            await hold.Task;
            return 1;
        });

        Task<int> second = Task.Run(() => uow.ExecuteAsync((_, _) => Task.FromResult(2)));
        _ = await Assert.ThrowsAsync<DataQueueTimeoutException>(() => second);

        hold.SetResult();
        Assert.Equal(1, await first);
    }

    [Fact]
    public async Task ReadAsync_completes_while_a_write_is_held()
    {
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<int> write = _uow.ExecuteAsync(async (_, _) =>
        {
            await hold.Task;
            return 0;
        });

        int count = await _uow.ReadAsync((_, ct) => CountRowsAsync(ct));

        Assert.Equal(0, count);
        hold.SetResult();
        _ = await write;
    }

    [Fact]
    public async Task ExecuteWithoutTransactionAsync_throws_inside_a_unit_of_work()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _uow.ExecuteAsync(async (_, _) =>
        {
            await _uow.ExecuteWithoutTransactionAsync(_ => Task.CompletedTask);
            return 0;
        }));
    }

    [Fact]
    public async Task ExecuteWithoutTransactionAsync_runs_outside_a_transaction()
    {
        bool ran = false;

        await _uow.ExecuteWithoutTransactionAsync(_ =>
        {
            ran = true;
            return Task.CompletedTask;
        });

        Assert.True(ran);
    }

    private async Task<int> CountRowsAsync(CancellationToken ct = default)
    {
        await using AiDevDbContext db = _factory.CreateDbContext();
        return await db.Probes.CountAsync(ct);
    }
}

