namespace AiDevHelpers.Data.Common;

/// <summary>Read side of a repository. Never tracks changes; used outside a unit of work.</summary>
public interface IReadRepository<T>
    where T : class
{
    Task<IReadOnlyList<T>> ListAsync(CancellationToken ct = default);
}

/// <summary>Write side of a repository. Used only inside <see cref="IUnitOfWork.ExecuteAsync{T}" />.</summary>
public interface IWriteRepository<T>
    where T : class
{
    void Add(T entity);

    void Remove(T entity);
}

