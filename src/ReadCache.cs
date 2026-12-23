namespace NuGetDesktop;

// One budget across all feeds. Each authenticated catalog has its own key namespace.
internal sealed class ReadCache(int capacity = 512, long budget = 24 * 1024 * 1024)
{
    readonly Dictionary<object, (object Value, long Expires, long Cost)> entries = [];
    readonly Queue<object> order = [];
    long bytes;

    internal async Task<T> Read<T>(object key, int seconds, Func<Task<T>> load, Func<T, long> size, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (entries)
        {
            if (entries.TryGetValue(key, out var item) && item.Expires > Environment.TickCount64)
                return (T)item.Value;
        }
        var result = await load().ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var cost = size(result);
        if (cost > budget / 2) return result;
        lock (entries)
        {
            if (entries.TryGetValue(key, out var previous)) bytes -= previous.Cost;
            else order.Enqueue(key);
            entries[key] = (result!, Environment.TickCount64 + seconds * 1000L, cost);
            bytes += cost;
            while (entries.Count > capacity || bytes > budget)
            {
                if (entries.Remove(order.Dequeue(), out var old)) bytes -= old.Cost;
            }
        }
        return result;
    }
}
