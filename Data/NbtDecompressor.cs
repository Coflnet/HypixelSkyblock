using System;
using System.Buffers;
using System.IO;
using System.IO.Compression;
using fNbt;

namespace Coflnet.Sky.Core;

/// <summary>Decompressed NBT bytes, possibly in a pooled buffer. Dispose returns the buffer exactly once.</summary>
public sealed class NbtPayload : IDisposable
{
    private byte[] buffer;
    private readonly bool pooled;

    internal NbtPayload(byte[] buffer, int length, bool pooled)
    {
        this.buffer = buffer;
        Length = length;
        this.pooled = pooled;
    }

    public int Length { get; }
    public byte[] Buffer => buffer ?? throw new ObjectDisposedException(nameof(NbtPayload));
    public ReadOnlySpan<byte> Span => Buffer.AsSpan(0, Length);

    public void Dispose()
    {
        var toReturn = buffer;
        buffer = null;
        if (pooled && toReturn != null)
            ArrayPool<byte>.Shared.Return(toReturn);
    }
}

/// <summary>Inflates NBT while enforcing the byte limit of an <see cref="NbtReadBudget"/> during reading.</summary>
public static class NbtDecompressor
{
    private const int InitialBufferSize = 16384;
    private const byte CompoundTag = 10;
    private const byte GZipFirstByte = 0x1f;
    private const byte ZLibFirstByte = 0x78;

    public static NbtPayload Inflate(byte[] input, NbtCompression compression, NbtReadBudget budget)
    {
        var limit = budget.ByteLimit;
        if (input.Length == 0)
            throw NbtReadBudget.Invalid();
        if (compression == NbtCompression.AutoDetect)
            compression = Detect(input[0]);
        var payload = compression == NbtCompression.None
            ? Uncompressed(input, limit)
            : InflateStream(input, compression, limit);
        budget.ChargeBytes(payload.Length);
        return payload;
    }

    private static NbtCompression Detect(byte first) => first switch
    {
        CompoundTag => NbtCompression.None,
        GZipFirstByte => NbtCompression.GZip,
        ZLibFirstByte => NbtCompression.ZLib,
        _ => throw NbtReadBudget.Invalid()
    };

    private static NbtPayload Uncompressed(byte[] input, int limit)
    {
        if (input.Length > limit)
            throw NbtReadBudget.TooLarge();
        return new NbtPayload(input, input.Length, pooled: false);
    }

    private static NbtPayload InflateStream(byte[] input, NbtCompression compression, int limit)
    {
        var offset = 0;
        if (compression == NbtCompression.ZLib)
        {
            // fNbt checks the first byte and ignores the second and the checksum
            if (input[0] != ZLibFirstByte || input.Length < 2)
                throw NbtReadBudget.Invalid();
            offset = 2;
        }
        using var source = new MemoryStream(input, offset, input.Length - offset, writable: false);
        using Stream inflater = compression == NbtCompression.GZip
            ? new GZipStream(source, CompressionMode.Decompress)
            : new DeflateStream(source, CompressionMode.Decompress);
        return ReadLimited(inflater, limit);
    }

    private static NbtPayload ReadLimited(Stream inflater, int limit)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(Math.Max(1, Math.Min(InitialBufferSize, limit)));
        var length = 0;
        try
        {
            while (true)
            {
                if (length == limit)
                {
                    EnsureEndOfStream(inflater);
                    break;
                }
                if (length == buffer.Length)
                    buffer = Grow(buffer, length, limit);
                var read = inflater.Read(buffer, length, Math.Min(buffer.Length, limit) - length);
                if (read == 0)
                    break;
                length += read;
            }
            return new NbtPayload(buffer, length, pooled: true);
        }
        catch (InvalidDataException)
        {
            ArrayPool<byte>.Shared.Return(buffer);
            throw NbtReadBudget.Invalid();
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(buffer);
            throw;
        }
    }

    private static void EnsureEndOfStream(Stream inflater)
    {
        Span<byte> probe = stackalloc byte[1];
        if (inflater.Read(probe) > 0)
            throw NbtReadBudget.TooLarge();
    }

    /// <summary>Doubles the buffer, never requesting more than the limit.</summary>
    private static byte[] Grow(byte[] buffer, int length, int limit)
    {
        var bigger = ArrayPool<byte>.Shared.Rent((int)Math.Min((long)buffer.Length * 2, limit));
        Buffer.BlockCopy(buffer, 0, bigger, 0, length);
        ArrayPool<byte>.Shared.Return(buffer);
        return bigger;
    }
}
