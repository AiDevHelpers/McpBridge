namespace AiDevHelpers.Data.Common;

/// <summary>Marker for the ambient write context a unit of work hands to its work delegate.</summary>
public interface IUnitOfWorkContext;

/// <summary>
///     Entry points for database work. Writes go through <see cref="ExecuteAsync{T}" />, reads through
///     <see cref="ReadAsync{T}" />. Implementations live in Data/Database.
/// </summary>
public interface IUnitOfWork
{
    /// <summary>One context, one transaction, one write gate. Nested calls join the ambient context.</summary>
    Task<T> ExecuteAsync<T>(Func<IUnitOfWorkContext, CancellationToken, Task<T>> work, CancellationToken ct = default);

    /// <summary>No transaction and no write gate. Inside a write it sees the ambient context.</summary>
    Task<T> ReadAsync<T>(Func<IUnitOfWorkContext, CancellationToken, Task<T>> read, CancellationToken ct = default);

    /// <summary>For statements SQLite refuses inside a transaction (VACUUM, wal_checkpoint). Not allowed inside a unit of work.</summary>
    Task ExecuteWithoutTransactionAsync(Func<CancellationToken, Task> work, CancellationToken ct = default);
}

