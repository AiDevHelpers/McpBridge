using System.Diagnostics;

using AiDevHelpers.Data.Common;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace AiDevHelpers.Data.Database;

/// <summary>
///     Unit of work over <see cref="AiDevDbContext" />. Writes take the write gate, open one context and one
///     transaction. A write started inside another write joins the outer context.
/// </summary>
public sealed class UnitOfWork(IDbContextFactory<AiDevDbContext> factory, WriteGate gate, ILogger<UnitOfWork> logger)
    : IUnitOfWork
{
    private static readonly TimeSpan SlowWork = TimeSpan.FromSeconds(1);

    // Ambient context of the write running on this logical flow. Set only inside a Task.Run copy (see
    // ExecuteAsync), so it never leaks into the caller's context.
    private static readonly AsyncLocal<AmbientBox?> Ambient = new();

    private sealed class AmbientBox(AiDevDbContext context)
    {
        public AiDevDbContext Context { get; } = context;
    }

    public Task<T> ExecuteAsync<T>(Func<IUnitOfWorkContext, CancellationToken, Task<T>> work, CancellationToken ct = default)
    {
        AmbientBox? outer = Ambient.Value;
        if (outer is not null)
        {
            return work(outer.Context, ct);
        }

        return Task.Run(() => WriteAsync(work, ct), ct);
    }

    public async Task<T> ReadAsync<T>(Func<IUnitOfWorkContext, CancellationToken, Task<T>> read, CancellationToken ct = default)
    {
        AmbientBox? outer = Ambient.Value;
        if (outer is not null)
        {
            return await read(outer.Context, ct);
        }

        await using AiDevDbContext db = factory.CreateDbContext();
        return await read(db, ct);
    }

    public async Task ExecuteWithoutTransactionAsync(Func<CancellationToken, Task> work, CancellationToken ct = default)
    {
        if (Ambient.Value is not null)
        {
            throw new InvalidOperationException("ExecuteWithoutTransactionAsync cannot run inside a unit of work.");
        }

        using IDisposable gateHold = await gate.EnterAsync(ct);
        await work(ct);
    }

    private async Task<T> WriteAsync<T>(Func<IUnitOfWorkContext, CancellationToken, Task<T>> work, CancellationToken ct)
    {
        using IDisposable gateHold = await gate.EnterAsync(ct);
        await using AiDevDbContext db = factory.CreateDbContext();
        await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(ct);
        Stopwatch begin = Stopwatch.StartNew();
        logger.LogDebug("Write transaction began");
        Ambient.Value = new AmbientBox(db);
        try
        {
            T result = await work(db, ct);
            TimeSpan workTime = begin.Elapsed;
            if (workTime > SlowWork)
            {
                logger.LogWarning("Write work took {Ms} ms", (long)workTime.TotalMilliseconds);
            }

            _ = await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            logger.LogDebug("Write transaction committed after {Ms} ms", (long)begin.Elapsed.TotalMilliseconds);
            return result;
        }
        catch (Exception ex)
        {
            logger.LogError("Write transaction rolled back: {Type}: {Message}", ex.GetType().Name, ex.Message);
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
        finally
        {
            Ambient.Value = null;
        }
    }
}

