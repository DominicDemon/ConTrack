using System.Collections.Concurrent;
using ContractManagement.Application.Features.Internal.Scans;

namespace ContractManagement.Tests.Application.Support;

/// <summary>The files of a test, by storage key.</summary>
public sealed class MemoryFileStore : IFileStore
{
    public ConcurrentDictionary<string, byte[]> Files { get; } = new();

    public Task SaveAsync(string storageKey, byte[] content, CancellationToken cancellationToken = default)
    {
        Files[storageKey] = content;
        return Task.CompletedTask;
    }

    public Task<byte[]?> ReadAsync(string storageKey, CancellationToken cancellationToken = default) =>
        Task.FromResult(Files.GetValueOrDefault(storageKey));

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        Files.TryRemove(storageKey, out _);
        return Task.CompletedTask;
    }
}
