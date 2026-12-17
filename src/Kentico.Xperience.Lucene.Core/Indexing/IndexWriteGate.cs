using System.Collections.Concurrent;

namespace Kentico.Xperience.Lucene.Core.Indexing;

/// <summary>
/// Lets one thread of this process at a time change the generations of an index: reset it, write to it, or publish
/// it.
/// </summary>
/// <remarks>
/// Without it, a write could pick the unpublished generation just before a publish renames it, and then create the
/// old folder again; or a reset could replace the generation a rebuild is about to publish. The gate covers one
/// process only. Servers that share one index folder are not coordinated.
/// </remarks>
internal static class IndexWriteGate
{
    private static readonly ConcurrentDictionary<string, object> gates = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> processingGates = new(StringComparer.OrdinalIgnoreCase);


    /// <summary>
    /// Lets one task processor run of this process at a time map and write a batch of items of the index, so a run
    /// can't write a document it mapped before another run wrote a newer change of the same item.
    /// </summary>
    /// <remarks>
    /// Held for one batch of one index, not for a whole run, so a long replay does not hold up other runs for long.
    /// It is a different lock than <see cref="Run{T}"/>, which the writes inside take.
    /// </remarks>
    internal static async Task RunProcessingAsync(LuceneIndex index, Func<Task> action, CancellationToken cancellationToken)
    {
        var gate = processingGates.GetOrAdd(Key(index), _ => new SemaphoreSlim(1, 1));

        await gate.WaitAsync(cancellationToken);
        try
        {
            await action();
        }
        finally
        {
            gate.Release();
        }
    }


    internal static T Run<T>(LuceneIndex index, Func<T> action)
    {
        lock (GetGate(index))
        {
            return action();
        }
    }


    internal static void Run(LuceneIndex index, Action action)
    {
        lock (GetGate(index))
        {
            action();
        }
    }


    /// <summary>
    /// Runs <paramref name="action"/> in the gate of the index stored at <paramref name="indexStoragePathRoot"/>. The
    /// gate is reentrant, so a thread that already holds it can call this.
    /// </summary>
    internal static void Run(string indexStoragePathRoot, Action action)
    {
        lock (gates.GetOrAdd(Key(indexStoragePathRoot), _ => new object()))
        {
            action();
        }
    }


    private static object GetGate(LuceneIndex index) => gates.GetOrAdd(Key(index), _ => new object());


    private static string Key(LuceneIndex index) => Key(index.StorageContext.IndexStoragePathRoot);


    private static string Key(string indexStoragePathRoot) => indexStoragePathRoot.Replace('\\', '/').TrimEnd('/');
}
