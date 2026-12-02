using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Coflnet.Sky.Core;
using fNbt;
using fNbt.Tags;
using NUnit.Framework;

namespace Tests;

public class NbtLimitsTests
{
    private const byte End = 0, ByteTag = 1, IntTag = 3, ByteArrayTag = 7, ListTag = 9, CompoundTag = 10, IntArrayTag = 11, LongArrayTag = 12;
    private const long MaxAllocatedByRejection = 10_000_000;

    // ---- byte builders ----

    private static byte[] Gz(byte[] data)
    {
        using var output = new MemoryStream();
        using (var gz = new GZipStream(output, CompressionLevel.Optimal, true))
            gz.Write(data);
        return output.ToArray();
    }

    private static byte[] ZLib(byte[] data)
    {
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.Optimal, true))
            z.Write(data);
        return output.ToArray();
    }

    private static void Int(List<byte> b, int value)
    {
        b.Add((byte)(value >> 24)); b.Add((byte)(value >> 16)); b.Add((byte)(value >> 8)); b.Add((byte)value);
    }

    private static void Name(List<byte> b, string name)
    {
        var utf8 = Encoding.UTF8.GetBytes(name);
        b.Add((byte)(utf8.Length >> 8)); b.Add((byte)utf8.Length); b.AddRange(utf8);
    }

    private static List<byte> Root()
    {
        var b = new List<byte> { CompoundTag };
        Name(b, "");
        return b;
    }

    private static byte[] Finish(List<byte> b)
    {
        b.Add(End);
        return b.ToArray();
    }

    /// <summary>root { a: &lt;type&gt;[declaredLength] followed by actualBytes zero bytes }</summary>
    private static byte[] ArrayWithLength(byte type, int declaredLength, int actualBytes = 0)
    {
        var b = Root();
        b.Add(type); Name(b, "a"); Int(b, declaredLength);
        b.AddRange(new byte[actualBytes]);
        return Finish(b);
    }

    private static byte[] ListWithCount(byte elementType, int declaredCount, int actualBytes = 0)
    {
        var b = Root();
        b.Add(ListTag); Name(b, "a"); b.Add(elementType); Int(b, declaredCount);
        b.AddRange(new byte[actualBytes]);
        return Finish(b);
    }

    private static byte[] BytePayloadOfSize(int totalSize)
    {
        const int overhead = 3 + 1 + 3 + 4 + 1;
        return ArrayWithLength(ByteArrayTag, totalSize - overhead, totalSize - overhead);
    }

    private static byte[] NestedCompounds(int levels)
    {
        var b = Root();
        for (var i = 1; i < levels; i++)
        {
            b.Add(CompoundTag); Name(b, "a");
        }
        b.AddRange(new byte[levels]);
        return b.ToArray();
    }

    /// <summary>Compound at depth 1, then nesting lists so that the innermost (empty) list has the given depth.</summary>
    private static byte[] NestedLists(int innermostDepth)
    {
        var b = Root();
        b.Add(ListTag); Name(b, "a");
        for (var i = 3; i <= innermostDepth; i++)
        {
            b.Add(ListTag); Int(b, 1);
        }
        b.Add(End); Int(b, 0);
        b.Add(End);
        return b.ToArray();
    }

    private static byte[] ListOfEmptyCompounds(int count)
    {
        var b = Root();
        b.Add(ListTag); Name(b, "a"); b.Add(CompoundTag); Int(b, count);
        b.AddRange(new byte[count]);
        return Finish(b);
    }

    private static byte[] ListOfBytes(int count) => ListWithCount(ByteTag, count, count);

    private static void AssertRejected(Action decode, string slug)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var ex = Assert.Throws<CoflnetException>(() => decode());
        Assert.That(ex.Slug, Is.EqualTo(slug));
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(MaxAllocatedByRejection));
    }

    private static void AssertTooLarge(byte[] uncompressed) => AssertRejected(() => NBT.File(Gz(uncompressed)), "nbt_too_large");

    private static void AssertInvalid(byte[] uncompressed) => AssertRejected(() => NBT.File(Gz(uncompressed)), "invalid_nbt");

    // ---- inflate limit ----

    [Test]
    public void PayloadAtByteLimitIsAccepted()
    {
        Assert.That(NBT.File(Gz(BytePayloadOfSize(NbtReadBudget.MaxBytesPerPayload))).RootTag, Is.Not.Null);
    }

    [Test]
    public void InflatingPastByteLimitIsRejected()
    {
        AssertTooLarge(BytePayloadOfSize(NbtReadBudget.MaxBytesPerPayload + 1));
    }

    [TestCase(NbtCompression.None)]
    [TestCase(NbtCompression.AutoDetect)]
    public void UncompressedInputOverByteLimitIsRejected(NbtCompression compression)
    {
        var data = BytePayloadOfSize(NbtReadBudget.MaxBytesPerPayload + 1);
        AssertRejected(() => NBT.File(data, compression), "nbt_too_large");
    }

    [Test]
    public void ZLibInputOverByteLimitIsRejected()
    {
        var data = ZLib(BytePayloadOfSize(NbtReadBudget.MaxBytesPerPayload + 1));
        AssertRejected(() => NBT.File(data, NbtCompression.ZLib), "nbt_too_large");
    }

    // ---- depth ----

    [Test]
    public void CompoundsNestedToMaxDepthAreAccepted()
    {
        Assert.That(NBT.File(Gz(NestedCompounds(NbtReadBudget.MaxDepth))).RootTag, Is.Not.Null);
    }

    [Test]
    public void CompoundsNestedBeyondMaxDepthAreRejected()
    {
        AssertTooLarge(NestedCompounds(NbtReadBudget.MaxDepth + 1));
    }

    [Test]
    public void ListsNestedToMaxDepthAreAccepted()
    {
        Assert.That(NBT.File(Gz(NestedLists(NbtReadBudget.MaxDepth))).RootTag, Is.Not.Null);
    }

    [Test]
    public void ListsNestedBeyondMaxDepthAreRejected()
    {
        AssertTooLarge(NestedLists(NbtReadBudget.MaxDepth + 1));
    }

    [Test]
    public void ExtremelyDeepCompoundsAreRejectedWithoutRecursing()
    {
        AssertTooLarge(NestedCompounds(200_000));
    }

    [Test]
    public void ExtremelyDeepListsAreRejectedWithoutRecursing()
    {
        AssertTooLarge(NestedLists(200_000));
    }

    // ---- forged lengths ----

    [TestCase(ByteArrayTag)]
    [TestCase(IntArrayTag)]
    [TestCase(LongArrayTag)]
    public void ArrayLengthLargerThanDataIsRejectedWithoutAllocating(byte type)
    {
        AssertInvalid(ArrayWithLength(type, 400_000_000));
    }

    [TestCase(ByteArrayTag)]
    [TestCase(IntArrayTag)]
    [TestCase(LongArrayTag)]
    public void NegativeArrayLengthIsRejected(byte type)
    {
        AssertInvalid(ArrayWithLength(type, -1));
        AssertInvalid(ArrayWithLength(type, int.MinValue));
    }

    [Test]
    public void ArrayLengthOverflowingLongMultiplicationIsRejected()
    {
        AssertInvalid(ArrayWithLength(LongArrayTag, int.MaxValue));
    }

    [Test]
    public void StringLongerThanDataIsRejected()
    {
        var b = Root();
        b.Add(8); Name(b, "a"); b.Add(0x7f); b.Add(0xff); b.AddRange(new byte[10]);
        AssertInvalid(Finish(b));
    }

    [Test]
    public void NegativeStringLengthIsRejected()
    {
        var b = Root();
        b.Add(8); Name(b, "a"); b.Add(0xff); b.Add(0xff);
        AssertInvalid(Finish(b));
    }

    [Test]
    public void StringLengthAbove32767IsNegativeAndRejectedLikeFNbt()
    {
        var b = Root();
        b.Add(8); Name(b, "a"); b.Add(0x80); b.Add(0x00); b.AddRange(new byte[40_000]);
        AssertInvalid(Finish(b));
    }

    [Test]
    public void NegativeListCountIsRejected()
    {
        AssertInvalid(ListWithCount(CompoundTag, -5));
    }

    [TestCase(ByteTag)]
    [TestCase(CompoundTag)]
    [TestCase(ListTag)]
    public void ListCountLargerThanTagBudgetIsRejectedBeforeLooping(byte elementType)
    {
        AssertTooLarge(ListWithCount(elementType, 400_000_000));
    }

    [Test]
    public void StringListCountLargerThanDataIsRejected()
    {
        AssertInvalid(ListWithCount(8, 90_000));
    }

    [Test]
    public void NonEmptyListOfEndTagsIsRejected()
    {
        AssertInvalid(ListWithCount(End, 3));
    }

    [Test]
    public void UnknownTagTypeIsRejected()
    {
        var b = Root();
        b.Add(13); Name(b, "a");
        AssertInvalid(Finish(b));
    }

    [Test]
    public void UnknownListTypeIsRejected()
    {
        AssertInvalid(ListWithCount(13, 0));
    }

    [Test]
    public void RootThatIsNotACompoundIsRejected()
    {
        AssertInvalid(new byte[] { ListTag, 0, 0, 0, 0, 0, 0, 0 });
    }

    [Test]
    public void TruncatedDataIsRejected()
    {
        var data = ListOfBytes(100);
        AssertInvalid(data[..^20]);
    }

    [Test]
    public void EmptyInputIsRejectedAsInvalid()
    {
        AssertRejected(() => NBT.File(new byte[0]), "invalid_nbt");
    }

    [Test]
    public void GarbageInputIsRejectedAsInvalid()
    {
        AssertRejected(() => NBT.File(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }), "invalid_nbt");
        AssertRejected(() => NBT.File(new byte[] { 1, 2, 3, 4 }, NbtCompression.AutoDetect), "invalid_nbt");
    }

    [Test]
    public void NullInputGivesEmptyFile()
    {
        Assert.That(NBT.File(null).RootTag.Count, Is.EqualTo(0));
    }

    // ---- tag count ----

    [Test]
    public void ListOfEmptyCompoundsAtTagLimitIsAcceptedAndOneMoreIsRejected()
    {
        const int fixedTags = 2; // root and the list
        Assert.That(NBT.File(Gz(ListOfEmptyCompounds(NbtReadBudget.MaxTagsPerPayload - fixedTags))).RootTag, Is.Not.Null);
        AssertTooLarge(ListOfEmptyCompounds(NbtReadBudget.MaxTagsPerPayload - fixedTags + 1));
    }

    [Test]
    public void ListOfPrimitivesCountsEveryElement()
    {
        const int fixedTags = 2;
        Assert.That(NBT.File(Gz(ListOfBytes(NbtReadBudget.MaxTagsPerPayload - fixedTags))).RootTag, Is.Not.Null);
        AssertTooLarge(ListOfBytes(NbtReadBudget.MaxTagsPerPayload - fixedTags + 1));
    }

    [Test]
    public void ManyNamedEntriesAreCountedAgainstTheLimit()
    {
        var b = Root();
        for (var i = 0; i <= NbtReadBudget.MaxTagsPerPayload; i++)
        {
            b.Add(ByteTag); Name(b, "k" + i); b.Add(1);
        }
        AssertTooLarge(Finish(b));
    }

    // ---- shared budget ----

    [Test]
    public void SharedBudgetRunsOutAcrossPayloadsThatAreEachWithinTheirLimits()
    {
        var payload = Gz(ListOfBytes(98)); // 100 tags
        var budget = new NbtReadBudget(NbtReadBudget.MaxBytesPerPayload, 250);

        NBT.File(payload, budget);
        NBT.File(payload, budget);
        var ex = Assert.Throws<CoflnetException>(() => NBT.File(payload, budget));

        Assert.That(ex.Slug, Is.EqualTo("nbt_too_large"));
        Assert.That(budget.RemainingTags, Is.EqualTo(50));
    }

    [Test]
    public void SharedBudgetCountsDecompressedBytes()
    {
        var raw = ListOfBytes(100);
        var budget = new NbtReadBudget(raw.Length * 2 + 10, 1_000_000);

        NBT.File(Gz(raw), budget);
        NBT.File(raw, budget, NbtCompression.None);
        var ex = Assert.Throws<CoflnetException>(() => NBT.File(Gz(raw), budget));

        Assert.That(ex.Slug, Is.EqualTo("nbt_too_large"));
    }

    [Test]
    public void SharedBudgetStillAppliesThePerPayloadLimits()
    {
        var budget = new NbtReadBudget(long.MaxValue, long.MaxValue);
        Assert.Throws<CoflnetException>(() => NBT.File(Gz(BytePayloadOfSize(NbtReadBudget.MaxBytesPerPayload + 1)), budget));
        Assert.Throws<CoflnetException>(() => NBT.File(Gz(ListOfBytes(NbtReadBudget.MaxTagsPerPayload)), budget));
    }

    // ---- FillDetails ----

    private const string TooLarge = "nbt_too_large", Invalid = "invalid_nbt";

    /// <summary>Item in root list "i" whose tag.ExtraAttributes ends with whatever <paramref name="inject"/> adds, so the lean path clones it.</summary>
    private static byte[] ItemWithExtra(Action<List<byte>> inject)
    {
        var b = Root();
        b.Add(ListTag); Name(b, "i"); b.Add(CompoundTag); Int(b, 1);
        b.Add(8); Name(b, "id"); Name(b, "minecraft:stick");
        b.Add(CompoundTag); Name(b, "tag");
        b.Add(CompoundTag); Name(b, "ExtraAttributes");
        inject(b);
        b.Add(End); b.Add(End); b.Add(End); // ExtraAttributes, tag, item
        return Finish(b);
    }

    private static IEnumerable<TestCaseData> Bombs()
    {
        yield return new TestCaseData(BytePayloadOfSize(NbtReadBudget.MaxBytesPerPayload + 1), TooLarge).SetName("InflateBomb");
        yield return new TestCaseData(NestedCompounds(200_000), TooLarge).SetName("DeepCompounds");
        yield return new TestCaseData(NestedLists(200_000), TooLarge).SetName("DeepLists");
        yield return new TestCaseData(ArrayWithLength(IntArrayTag, 400_000_000), Invalid).SetName("ForgedIntArray");
        yield return new TestCaseData(ListOfEmptyCompounds(NbtReadBudget.MaxTagsPerPayload), TooLarge).SetName("TooManyTags");
        yield return new TestCaseData(ItemWithExtra(b => DeepCompoundsInside(b, 200_000)), TooLarge).SetName("ExtraDeepCompounds");
        yield return new TestCaseData(ItemWithExtra(b => DeepListsInside(b, 200_000)), TooLarge).SetName("ExtraDeepLists");
        yield return new TestCaseData(ItemWithExtra(b => { b.Add(IntArrayTag); Name(b, "a"); Int(b, 400_000_000); }), Invalid).SetName("ExtraForgedIntArrayLength");
        yield return new TestCaseData(ItemWithExtra(b => { b.Add(LongArrayTag); Name(b, "a"); Int(b, 50_000_000); }), Invalid).SetName("ExtraForgedLongArrayLength");
        yield return new TestCaseData(ItemWithExtra(b => { b.Add(ListTag); Name(b, "a"); b.Add(ByteTag); Int(b, NbtReadBudget.MaxTagsPerPayload); b.AddRange(new byte[NbtReadBudget.MaxTagsPerPayload]); }), TooLarge).SetName("ExtraTooManyTags");
    }

    private static void DeepCompoundsInside(List<byte> b, int levels)
    {
        for (var i = 0; i < levels; i++) { b.Add(CompoundTag); Name(b, "a"); }
        b.AddRange(new byte[levels]);
    }

    private static void DeepListsInside(List<byte> b, int levels)
    {
        b.Add(ListTag); Name(b, "a");
        for (var i = 1; i < levels; i++) { b.Add(ListTag); Int(b, 1); }
        b.Add(End); Int(b, 0);
    }

    [TestCaseSource(nameof(Bombs))]
    public void FillDetailsRejectsBombsInsteadOfFallingBackToTheFullParse(byte[] uncompressed, string slug)
    {
        var item = Convert.ToBase64String(Gz(uncompressed));
        var before = GC.GetAllocatedBytesForCurrentThread();

        var ex = Assert.Throws<CoflnetException>(() => NBT.FillDetails(new SaveAuction(), item));

        Assert.That(ex.Slug, Is.EqualTo(slug));
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(MaxAllocatedByRejection + NbtReadBudget.MaxBytesPerPayload));
    }

    [Test]
    public void DuplicateKeysAreInvalidNbtForFile()
    {
        var b = Root();
        b.Add(ByteTag); Name(b, "a"); b.Add(1);
        b.Add(ByteTag); Name(b, "a"); b.Add(2);
        AssertInvalid(Finish(b));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DuplicateKeysAreInvalidNbtForFillDetails(bool insideItem)
    {
        Action<List<byte>> duplicates = b => { b.Add(ByteTag); Name(b, "a"); b.Add(1); b.Add(ByteTag); Name(b, "a"); b.Add(2); };
        var root = Root();
        duplicates(root);
        var data = insideItem ? ItemWithExtra(duplicates) : Finish(root);

        var ex = Assert.Throws<CoflnetException>(() => NBT.FillDetails(new SaveAuction(), Convert.ToBase64String(Gz(data))));

        Assert.That(ex.Slug, Is.EqualTo(Invalid));
    }

    [Test]
    public void FillDetailsLeanPathStillReadsRealItems()
    {
        var auction = new SaveAuction();

        var item = NBT.FillDetails(auction, NbtSamples.SmallItem);

        Assert.That(item, Is.Not.Null);
        Assert.That(item.Get<NbtString>("id") != null || item.Get<NbtShort>("id") != null || item.Count > 0);
        Assert.That(auction.NbtData, Is.Not.Null);
    }

    [Test]
    public void FillDetailsFallsBackToTheFullParseForUnusualLayouts()
    {
        var b = Root();
        b.Add(IntTag); Name(b, "x"); Int(b, 5);
        b.Add(8); Name(b, "id"); Name(b, "minecraft:stick");
        var item = Convert.ToBase64String(Gz(Finish(b)));

        var result = NBT.FillDetails(new SaveAuction(), item);

        Assert.That(result.Get<NbtInt>("x").Value, Is.EqualTo(5));
    }

    // ---- parity with raw fNbt ----

    private static NbtCompound AllTagTypes()
    {
        var root = new NbtCompound("")
        {
            new NbtByte("byte", 7), new NbtShort("short", -300), new NbtInt("int", 123456), new NbtLong("long", long.MinValue),
            new NbtFloat("float", 1.5f), new NbtDouble("double", -2.25),
            new NbtByteArray("bytes", new byte[] { 1, 2, 3 }), new NbtByteArray("noBytes", new byte[0]),
            new NbtString("string", "hello"), new NbtString("empty", ""), new NbtString("unicode", "ünï ✓ \U0001F600 §aGreen"),
            new NbtIntArray("ints", new[] { 1, -2 }), new NbtLongArray("longs", new long[] { 1, long.MaxValue }),
            new NbtList("endList", NbtTagType.End), new NbtList("emptyInts", NbtTagType.Int), new NbtList("emptyCompounds", NbtTagType.Compound),
            new NbtList("bytes2", new NbtTag[] { new NbtByte(1), new NbtByte(2) }),
            new NbtList("strings", new NbtTag[] { new NbtString("a"), new NbtString("") }),
            new NbtList("lists", new NbtTag[] { new NbtList(NbtTagType.Int), new NbtList(new NbtTag[] { new NbtInt(4) }) }),
            new NbtList("compounds", new NbtTag[] { new NbtCompound { new NbtInt("n", 1) }, new NbtCompound() }),
            new NbtList("intArrays", new NbtTag[] { new NbtIntArray(new[] { 9 }) }),
            new NbtCompound("nested") { new NbtCompound("deeper") { new NbtString("s", "x") } },
            new NbtCompound("emptyCompound")
        };
        return root;
    }

    private static string Tree(NbtFile file) => file.RootTag.ToString();

    private static string RawTree(byte[] data, NbtCompression compression)
    {
        var raw = new NbtFile();
        raw.LoadFromBuffer(data, 0, data.Length, compression);
        return Tree(raw);
    }

    private static IEnumerable<TestCaseData> Encodings(byte[] uncompressed)
    {
        yield return new TestCaseData(uncompressed, NbtCompression.None);
        yield return new TestCaseData(uncompressed, NbtCompression.AutoDetect);
        yield return new TestCaseData(Gz(uncompressed), NbtCompression.GZip);
        yield return new TestCaseData(Gz(uncompressed), NbtCompression.AutoDetect);
        yield return new TestCaseData(ZLib(uncompressed), NbtCompression.ZLib);
        yield return new TestCaseData(ZLib(uncompressed), NbtCompression.AutoDetect);
    }

    private static byte[] AllTagTypesBytes(bool trailing)
    {
        var bytes = new NbtFile(AllTagTypes()).SaveToBuffer(NbtCompression.None);
        return trailing ? [.. bytes, 0xde, 0xad, 0xbe, 0xef] : bytes;
    }

    private static IEnumerable<TestCaseData> AllTypesEncodings() => Encodings(AllTagTypesBytes(false));

    private static IEnumerable<TestCaseData> AllTypesWithTrailingBytesEncodings() => Encodings(AllTagTypesBytes(true));

    [TestCaseSource(nameof(AllTypesEncodings))]
    public void DecodesAllTagTypesLikeFNbt(byte[] data, NbtCompression compression)
    {
        Assert.That(Tree(NBT.File(data, compression)), Is.EqualTo(RawTree(data, compression)));
    }

    [TestCaseSource(nameof(AllTypesWithTrailingBytesEncodings))]
    public void ToleratesTrailingBytesLikeFNbt(byte[] data, NbtCompression compression)
    {
        Assert.That(Tree(NBT.File(data, compression)), Is.EqualTo(RawTree(data, compression)));
    }

    [Test]
    public void DecodesAllTagTypesWithTheOriginalValues()
    {
        var decoded = NBT.File(Gz(AllTagTypesBytes(false)));

        Assert.That(decoded.RootTag.Get<NbtString>("unicode").Value, Is.EqualTo("ünï ✓ \U0001F600 §aGreen"));
        Assert.That(decoded.RootTag.Get<NbtList>("endList").ListType, Is.EqualTo(NbtTagType.End));
        Assert.That(decoded.RootTag.Get<NbtLong>("long").Value, Is.EqualTo(long.MinValue));
    }

    [TestCase(NbtSamples.SmallItem)]
    [TestCase(NbtSamples.LargeInventory)]
    public void DecodesRealSamplesLikeFNbt(string base64)
    {
        var data = Convert.FromBase64String(base64);
        Assert.That(Tree(NBT.File(data)), Is.EqualTo(RawTree(data, NbtCompression.GZip)));
    }

    [Test]
    public void LargestRealSampleFitsIntoTheDefaultBudget()
    {
        var budget = new NbtReadBudget();

        NBT.File(Convert.FromBase64String(NbtSamples.LargeInventory), budget);

        Assert.That(budget.RemainingBytes, Is.GreaterThan(NbtReadBudget.MaxBytesPerPayload / 2));
        Assert.That(budget.RemainingTags, Is.GreaterThan(NbtReadBudget.MaxTagsPerPayload / 2));
    }
}
