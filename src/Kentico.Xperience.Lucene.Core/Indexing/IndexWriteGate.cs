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


    private static object GetGate(LuceneIndex index) =>
        gates.GetOrAdd(index.StorageContext.IndexStoragePathRoot.Replace('\\', '/').TrimEnd('/'), _ => new object());
}
