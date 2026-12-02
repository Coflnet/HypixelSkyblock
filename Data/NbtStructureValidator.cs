using System;
using System.Buffers.Binary;

namespace Coflnet.Sky.Core;

/// <summary>
/// Walks uncompressed NBT bytes without recursion and without allocating tags, so declared lengths,
/// nesting and tag counts can be rejected before fNbt (which recurses and allocates from declared lengths) sees them.
/// It accepts exactly what fNbt 0.6.5 accepts structurally: a root compound, tag types 0-12, signed 16 bit
/// string lengths, empty lists of any type and trailing bytes after the root.
/// </summary>
public static class NbtStructureValidator
{
    /// <summary>Throws <see cref="CoflnetException"/> (nbt_too_large / invalid_nbt) and charges the tags to the budget on success.</summary>
    public static void Validate(ReadOnlySpan<byte> data, NbtReadBudget budget)
    {
        Span<long> left = stackalloc long[NbtReadBudget.MaxDepth];
        Span<byte> elementTypes = stackalloc byte[NbtReadBudget.MaxDepth];
        var walker = new Walker(data, budget.TagLimit, left, elementTypes);
        budget.ChargeTags(walker.Run());
    }

    private ref struct Walker
    {
        private const byte End = 0, Byte = 1, Short = 2, Int = 3, Long = 4, Float = 5, Double = 6,
            ByteArray = 7, String = 8, List = 9, Compound = 10, IntArray = 11, LongArray = 12;
        private const long CompoundFrame = -1;

        private readonly ReadOnlySpan<byte> data;
        private readonly int tagLimit;
        private readonly Span<long> left;
        private readonly Span<byte> elementTypes;
        private int pos;
        private int tags;
        private int depth;

        public Walker(ReadOnlySpan<byte> data, int tagLimit, Span<long> left, Span<byte> elementTypes)
        {
            this.data = data;
            this.tagLimit = tagLimit;
            this.left = left;
            this.elementTypes = elementTypes;
            pos = 0;
            tags = 0;
            depth = 0;
        }

        public int Run()
        {
            if (data.Length == 0 || data[0] != Compound)
                throw NbtReadBudget.Invalid();
            pos = 1;
            SkipString();
            CountTags(1);
            OpenCompound();
            while (depth > 0)
                Step();
            return tags;
        }

        private void Step()
        {
            if (left[depth - 1] == CompoundFrame)
                StepCompound();
            else
                StepList();
        }

        private void StepCompound()
        {
            var type = ReadByte();
            if (type == End)
            {
                depth--;
                return;
            }
            if (type > LongArray)
                throw NbtReadBudget.Invalid();
            SkipString();
            ReadValue(type);
        }

        private void StepList()
        {
            if (left[depth - 1] == 0)
            {
                depth--;
                return;
            }
            left[depth - 1]--;
            ReadValue(elementTypes[depth - 1]);
        }

        private void ReadValue(byte type)
        {
            CountTags(1);
            switch (type)
            {
                case Byte: Advance(1); break;
                case Short: Advance(2); break;
                case Int:
                case Float: Advance(4); break;
                case Long:
                case Double: Advance(8); break;
                case ByteArray: SkipArray(1); break;
                case IntArray: SkipArray(4); break;
                case LongArray: SkipArray(8); break;
                case String: SkipString(); break;
                case List: ReadList(); break;
                case Compound: OpenCompound(); break;
                default: throw NbtReadBudget.Invalid();
            }
        }

        private void OpenCompound()
        {
            Push(CompoundFrame, End);
        }

        private void ReadList()
        {
            var type = ReadByte();
            if (type > LongArray)
                throw NbtReadBudget.Invalid();
            var count = ReadInt32();
            if (count < 0)
                throw NbtReadBudget.Invalid();
            if (depth >= NbtReadBudget.MaxDepth)
                throw NbtReadBudget.TooLarge();
            if (count == 0)
                return;
            if (type == End)
                throw NbtReadBudget.Invalid();
            // before any per-element work: fNbt allocates an object per element
            if (count > tagLimit - tags)
                throw NbtReadBudget.TooLarge();
            var fixedSize = FixedSize(type);
            if (fixedSize > 0)
            {
                Advance((long)count * fixedSize);
                tags += count;
                return;
            }
            if ((long)count * MinSize(type) > data.Length - pos)
                throw NbtReadBudget.Invalid();
            Push(count, type);
        }

        private void Push(long frameLeft, byte elementType)
        {
            if (depth >= NbtReadBudget.MaxDepth)
                throw NbtReadBudget.TooLarge();
            left[depth] = frameLeft;
            elementTypes[depth] = elementType;
            depth++;
        }

        private static int FixedSize(byte type) => type switch
        {
            Byte => 1,
            Short => 2,
            Int or Float => 4,
            Long or Double => 8,
            _ => 0
        };

        private static int MinSize(byte type) => type switch
        {
            String => 2,
            ByteArray or IntArray or LongArray => 4,
            List => 5,
            _ => 1
        };

        private void CountTags(int count)
        {
            if (count > tagLimit - tags)
                throw NbtReadBudget.TooLarge();
            tags += count;
        }

        private byte ReadByte()
        {
            Advance(1);
            return data[pos - 1];
        }

        private int ReadInt32()
        {
            Advance(4);
            return BinaryPrimitives.ReadInt32BigEndian(data.Slice(pos - 4, 4));
        }

        private void SkipString()
        {
            Advance(2);
            var length = BinaryPrimitives.ReadInt16BigEndian(data.Slice(pos - 2, 2));
            if (length < 0)
                throw NbtReadBudget.Invalid();
            Advance(length);
        }

        private void SkipArray(int elementSize)
        {
            var length = ReadInt32();
            if (length < 0)
                throw NbtReadBudget.Invalid();
            Advance((long)length * elementSize);
        }

        private void Advance(long count)
        {
            if (count > data.Length - pos)
                throw NbtReadBudget.Invalid();
            pos += (int)count;
        }
    }
}
