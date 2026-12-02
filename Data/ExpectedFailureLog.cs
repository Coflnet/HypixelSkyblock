using System;
using System.Collections.Concurrent;

namespace Coflnet.Sky.Core;

/// <summary>
/// Console log for failures that callers can cause on purpose (malformed names, pet info, ...).
/// Prints only the exception type and a truncated message, never a stack trace, and at most
/// <see cref="MaxEntriesPerWindow"/> entries per category and window. The next window starts with the suppressed count.
/// Categories must be fixed constants, never caller data.
/// </summary>
public sealed class ExpectedFailureLog
{
    public const int MaxEntriesPerWindow = 10;
    public const int MaxDetailLength = 200;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    public const string SkullUrl = "skull_url";
    public const string ItemName = "item_name";
    public const string PetId = "pet_id";
    public const string UnwrapJson = "unwrap_json";
    public const string Reforge = "reforge";
    public const string Enchantment = "enchantment";
    public const string UnknownId = "unknown_id";
    public const string Book = "book";
    public const string LeanParse = "lean_parse";
    public const string Flatten = "flatten";
    public const string FlatNbt = "flat_nbt";
    public const string ShardName = "shard_name";

    public static ExpectedFailureLog Shared { get; } = new();

    private sealed class Category
    {
        public bool Started;
        public long WindowStart;
        public int Entries;
        public int Suppressed;
    }

    private readonly ConcurrentDictionary<string, Category> categories = new();
    private readonly Func<long> clockMilliseconds;
    private readonly Action<string> write;

    /// <param name="clockMilliseconds">Monotonic clock in milliseconds, defaults to the system tick count</param>
    /// <param name="write">Sink for a line, defaults to the console</param>
    public ExpectedFailureLog(Func<long> clockMilliseconds = null, Action<string> write = null)
    {
        this.clockMilliseconds = clockMilliseconds ?? (() => Environment.TickCount64);
        this.write = write ?? (line => Console.WriteLine(line));
    }

    /// <summary>Logs the exception type, its truncated message and the optional truncated detail, unless the category is over its limit.</summary>
    public void Log(string category, Exception exception, Func<string> detail = null)
    {
        if (!TryEnter(category))
            return;
        var line = $"{category}: {exception.GetType().Name}: {Truncate(exception.Message)}";
        write(detail == null ? line : $"{line} ({Truncate(detail())})");
    }

    /// <summary>Logs a message without exception. The message is only built when the entry is not suppressed.</summary>
    public void Log(string category, Func<string> message)
    {
        if (!TryEnter(category))
            return;
        write($"{category}: {Truncate(message())}");
    }

    /// <summary>True if an entry may be logged now, counts it as suppressed otherwise.</summary>
    public bool TryEnter(string category)
    {
        var state = categories.GetOrAdd(category, _ => new Category());
        string summary = null;
        bool allowed;
        lock (state)
        {
            var now = clockMilliseconds();
            if (!state.Started || now - state.WindowStart >= Window.TotalMilliseconds)
            {
                if (state.Suppressed > 0)
                    summary = $"{category}: {state.Suppressed} further failures suppressed in the previous {Window.TotalSeconds:0} seconds";
                state.Started = true;
                state.WindowStart = now;
                state.Entries = 0;
                state.Suppressed = 0;
            }
            allowed = state.Entries < MaxEntriesPerWindow;
            if (allowed)
                state.Entries++;
            else
                state.Suppressed++;
        }
        if (summary != null)
            write(summary);
        return allowed;
    }

    private static string Truncate(string value)
    {
        if (value == null || value.Length <= MaxDetailLength)
            return value;
        return string.Concat(value.AsSpan(0, MaxDetailLength), "...(", (value.Length - MaxDetailLength).ToString(), " more chars)");
    }
}
