using AiDevHelpers.Data.Common;

using Xunit;

namespace AiDevHelpers.Data.Common.Tests;

public sealed class FakeUnitOfWorkTests
{
    [Fact]
    public async Task ExecuteAsync_passes_a_context_and_returns_the_work_result()
    {
        IUnitOfWork uow = new FakeUnitOfWork();

        int value = await uow.ExecuteAsync((ctx, _) => Task.FromResult(ctx is FakeContext ? 42 : 0));

        Assert.Equal(42, value);
    }

    [Fact]
    public async Task ReadAsync_runs_without_a_context()
    {
        IUnitOfWork uow = new FakeUnitOfWork();

        string text = await uow.ReadAsync((_, _) => Task.FromResult("ok"));

        Assert.Equal("ok", text);
    }

    [Fact]
    public async Task ExecuteWithoutTransactionAsync_runs_the_work()
    {
        IUnitOfWork uow = new FakeUnitOfWork();
        bool ran = false;

        await uow.ExecuteWithoutTransactionAsync(_ =>
        {
            ran = true;
            return Task.CompletedTask;
        });

        Assert.True(ran);
    }

    private sealed class FakeContext : IUnitOfWorkContext;

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public Task<T> ExecuteAsync<T>(Func<IUnitOfWorkContext, CancellationToken, Task<T>> work, CancellationToken ct = default) =>
            work(new FakeContext(), ct);

        public Task<T> ReadAsync<T>(Func<IUnitOfWorkContext, CancellationToken, Task<T>> read, CancellationToken ct = default) =>
            read(new FakeContext(), ct);

        public Task ExecuteWithoutTransactionAsync(Func<CancellationToken, Task> work, CancellationToken ct = default) =>
            work(ct);
    }
}

