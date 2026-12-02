using System;

namespace Coflnet.Sky.Core;

/// <summary>
/// Limits for decoding untrusted NBT. One instance can be passed to several decodes to cap their total.
/// Every single payload is additionally held to <see cref="MaxBytesPerPayload"/> and <see cref="MaxTagsPerPayload"/>.
/// Not thread-safe: use one budget per request/thread.
/// </summary>
public sealed class NbtReadBudget
{
    public const int MaxBytesPerPayload = 4 * 1024 * 1024;
    public const int MaxTagsPerPayload = 100_000;
    public const int MaxDepth = 128;
    /// <summary>Item slots (entries of the root list "i", empty slots included) one inventory payload may have.</summary>
    public const int MaxItemsPerPayload = 2_000;

    public long RemainingBytes { get; private set; }
    public long RemainingTags { get; private set; }
    public long RemainingItems { get; private set; }

    /// <summary>Budget for a single payload with the per-payload limits.</summary>
    public NbtReadBudget() : this(MaxBytesPerPayload, MaxTagsPerPayload, MaxItemsPerPayload)
    {
    }

    /// <summary>Budget with byte and tag totals shared by all payloads decoded with this instance, items are only limited per payload.</summary>
    public NbtReadBudget(long totalBytes, long totalTags) : this(totalBytes, totalTags, long.MaxValue)
    {
    }

    /// <summary>Budget with totals shared by all payloads decoded with this instance.</summary>
    public NbtReadBudget(long totalBytes, long totalTags, long totalItems)
    {
        RemainingBytes = Math.Max(0, totalBytes);
        RemainingTags = Math.Max(0, totalTags);
        RemainingItems = Math.Max(0, totalItems);
    }

    /// <summary>
    /// Charges the number of item slots of one inventory. Throws nbt_too_large above <see cref="MaxItemsPerPayload"/>
    /// or when the shared total is used up, a negative count throws <see cref="ArgumentOutOfRangeException"/>. Call before doing any per-item work.
    /// </summary>
    public void ChargeItems(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count > MaxItemsPerPayload || count > RemainingItems)
            throw TooLarge();
        RemainingItems -= count;
    }

    /// <summary>Most decompressed bytes the next payload may have.</summary>
    internal int ByteLimit => (int)Math.Min(RemainingBytes, MaxBytesPerPayload);

    /// <summary>Most tags the next payload may have.</summary>
    internal int TagLimit => (int)Math.Min(RemainingTags, MaxTagsPerPayload);

    internal void ChargeBytes(int bytes) => RemainingBytes -= bytes;

    internal void ChargeTags(int tags) => RemainingTags -= tags;

    /// <summary>
    /// Charges objects derived from decoded tags (for example the flattened entries of an item) to the tag allowance.
    /// Throws nbt_too_large when fewer tags remain.
    /// </summary>
    public void ChargeDerivedTags(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count > RemainingTags)
            throw TooLarge();
        RemainingTags -= count;
    }

    internal static CoflnetException TooLarge() =>
        new("nbt_too_large", "The NBT data exceeds the allowed size, tag count or nesting depth");

    internal static CoflnetException Invalid() =>
        new("invalid_nbt", "The NBT data is malformed");
}
