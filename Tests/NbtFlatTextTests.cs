using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Coflnet.Sky.Core;
using fNbt;
using fNbt.Tags;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Tests;

public class NbtFlatTextTests
{
    private CultureInfo originalCulture;

    [SetUp]
    public void Setup()
    {
        originalCulture = CultureInfo.CurrentCulture;
    }

    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentCulture = originalCulture;
    }

    private static string Nested(int depth) => string.Concat(Enumerable.Repeat("[", depth)) + "0,0,0" + string.Concat(Enumerable.Repeat("]", depth));

    private static JArray NestedArray(int depth) => JArray.Parse(Nested(depth));

    private static JObject Pet(int padding = 0) => JObject.Parse(
        "{\"type\":\"DRAGON\",\"active\":false,\"exp\":1.2E7,\"tier\":\"LEGENDARY\",\"hideInfo\":false,\"candyUsed\":0,\"heldItem\":\"PET_ITEM_X\",\"skin\":null,\"uuid\":\"a6bb\"" +
        (padding > 0 ? ",\"pad\":[" + string.Join(",", Enumerable.Range(0, padding)) + "]" : "") + "}");

    // ---- same text as ToString() while it fits ----

    private static IEnumerable<TestCaseData> Scalars()
    {
        yield return new TestCaseData(5);
        yield return new TestCaseData(1.5);
        yield return new TestCaseData(1234567.891f);
        yield return new TestCaseData("text");
        yield return new TestCaseData(true);
        yield return new TestCaseData(long.MinValue);
        yield return new TestCaseData(new JValue(2.5));
        yield return new TestCaseData(new JValue("x"));
        yield return new TestCaseData(new JValue((object)null));
        yield return new TestCaseData(new DateTime(2024, 5, 6, 7, 8, 9));
    }

    [TestCaseSource(nameof(Scalars))]
    public void ScalarsGiveTheSameTextAsToString(object value)
    {
        foreach (var culture in new[] { "en-US", "de-DE", "fr-FR" })
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            Assert.That(new FlatTextAllowance().Text(value), Is.EqualTo(value.ToString()));
        }
    }

    [Test]
    public void NullStillThrowsLikeToString()
    {
        Assert.Throws<NullReferenceException>(() => new FlatTextAllowance().Text(null));
    }

    [Test]
    public void SmallContainersKeepTheIndentedText()
    {
        var allowance = new FlatTextAllowance();
        foreach (var token in new JToken[] { Pet(), new JArray(1, 2, "x"), new JObject(), new JArray(), JObject.Parse("{\"a\":{\"b\":[1,{\"c\":null}]}}") })
            Assert.That(allowance.Text(token), Is.EqualTo(token.ToString()));
    }

    [Test]
    public void JoinedListsGiveTheSameTextAsStringJoin()
    {
        var list = new List<object> { 1, "a", null, 2.5, new JValue("v"), new JArray(1, 2), Pet(), true };

        Assert.That(new FlatTextAllowance().Join(",", list), Is.EqualTo(string.Join(",", list)));
    }

    [Test]
    public void ContainersJustUnderTheAllowanceKeepTheIndentedText()
    {
        var array = new JArray();
        while (new JArray(array.Append(0)).ToString().Length < FlatTextAllowance.IndentedChars - 6)
            array.Add(0);
        Assert.That(array.ToString().Length, Is.InRange(FlatTextAllowance.IndentedChars - 12, FlatTextAllowance.IndentedChars));

        Assert.That(new FlatTextAllowance().Text(array), Is.EqualTo(array.ToString()));
    }

    // ---- limits ----

    [Test]
    public void ContainerOverTheAllowanceIsCompactJsonOfTheSameContent()
    {
        var token = NestedArray(62);
        var wide = new JArray(Enumerable.Range(0, 3000));

        foreach (var container in new JToken[] { token, wide })
        {
            var text = new FlatTextAllowance().Text(container);

            Assert.That(text, Is.EqualTo(container.ToString(Newtonsoft.Json.Formatting.None)));
            Assert.That(JToken.DeepEquals(JToken.Parse(text), container));
        }
    }

    [Test]
    public void DeepContainerNeitherBuildsTheIndentedTextNorKeepsIt()
    {
        var token = JToken.Parse(Nested(62) .Replace("0,0,0", string.Join(",", Enumerable.Repeat("0", 8000))));
        new FlatTextAllowance().Text(token); // warm up
        var before = GC.GetAllocatedBytesForCurrentThread();

        var text = new FlatTextAllowance().Text(token);

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(text.Length, Is.LessThan(20_000));
        Assert.That(allocated, Is.LessThan(500_000), "the indented text of this token is about 2 million characters");
    }

    [Test]
    public void AllowanceIsSharedByAllContainersOfAnItem()
    {
        var allowance = new FlatTextAllowance();
        var texts = Enumerable.Range(0, 200).Select(_ => allowance.Text(Pet())).ToList();

        var indented = texts.Where(t => t.Contains('\n')).ToList();

        Assert.That(indented.Sum(t => t.Length), Is.LessThanOrEqualTo(FlatTextAllowance.IndentedChars));
        Assert.That(indented, Is.Not.Empty);
        Assert.That(texts.Skip(indented.Count), Has.All.EqualTo(Pet().ToString(Newtonsoft.Json.Formatting.None)));
    }

    [Test]
    public void ContainersInsideJoinedListsAreLimitedToo()
    {
        var list = Enumerable.Range(0, 100).Select(_ => (object)NestedArray(20)).ToList();
        var allowance = new FlatTextAllowance();
        allowance.Join(",", list); // warm up
        var before = GC.GetAllocatedBytesForCurrentThread();

        var text = new FlatTextAllowance().Join(",", list);

        Assert.That(text.Length, Is.LessThan(10_000), "indented this is about 100 * 1000 characters");
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(300_000));
    }

    private static Dictionary<string, string> SetFlattened(List<KeyValuePair<string, object>> values)
    {
        var auction = new SaveAuction();
        auction.SetFlattenedNbt(values);
        return auction.FlatenedNBT;
    }

    [Test]
    public void SetFlattenedNbtLimitsTheTextOfPetsWithDeepJson()
    {
        // a petInfo like json from InventoryParser / the nbt flattening: 125 values of depth 62
        var values = Enumerable.Range(0, 125).Select(i => new KeyValuePair<string, object>("a" + i, (object)NestedArray(62))).ToList();
        SetFlattened(values); // warm up
        var before = GC.GetAllocatedBytesForCurrentThread();

        var flat = SetFlattened(values);

        Assert.That(flat.Values.Sum(v => v.Length), Is.LessThan(20_000), "indented the values are about 8,000 characters each");
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(1_500_000));
    }

    [Test]
    public void SetFlattenedNbtKeepsTheTextOfNormalValues()
    {
        var pet = Pet();
        var values = new List<KeyValuePair<string, object>>
        {
            new("a", 1), new("b", "text"), new("c", pet), new("d", new List<object> { 1, "x", new JArray(1, 2) }), new("e", new byte[] { 1, 2 }), new("f", 2.5)
        };

        var flat = SetFlattened(values);

        Assert.That(flat["a"], Is.EqualTo("1"));
        Assert.That(flat["c"], Is.EqualTo(pet.ToString()));
        Assert.That(flat["d"], Is.EqualTo(string.Join(",", new List<object> { 1, "x", new JArray(1, 2) })));
        Assert.That(flat["e"], Is.EqualTo("AQI="));
        Assert.That(flat["f"], Is.EqualTo(2.5.ToString()));
    }

    [Test]
    public void FlatteningPetInfoJsonKeepsTheNormalValuesAndLimitsDeepOnes()
    {
        var deep = "{\"type\":\"DRAGON\",\"exp\":5,\"a\":" + Nested(62) + "}";
        var data = new Dictionary<string, object> { ["petInfo"] = deep };

        var flat = SetFlattened(NBT.FlattenNbtData(data));

        Assert.That(flat["type"], Is.EqualTo("DRAGON"));
        Assert.That(flat["exp"], Is.EqualTo("5"));
        Assert.That(flat["a"].Length, Is.LessThan(2_000));
    }

    [Test]
    public void PetInfoAtTheParseLimitIsParsedAndAboveItStaysRaw()
    {
        const string Base = "{\"type\":\"DRAGON\",\"exp\":5,\"pad\":\"\"}";
        string Json(int length) => Base.Replace("\"pad\":\"\"", "\"pad\":\"" + new string('p', length - Base.Length) + "\"");
        var parsed = Json(NBT.MaxParsedPetInfoLength);
        var raw = Json(NBT.MaxParsedPetInfoLength + 1);
        Assert.That(parsed.Length, Is.EqualTo(NBT.MaxParsedPetInfoLength));

        var parsedFlat = SetFlattened(NBT.FlattenNbtData(new Dictionary<string, object> { ["petInfo"] = parsed }));
        var rawFlat = SetFlattened(NBT.FlattenNbtData(new Dictionary<string, object> { ["petInfo"] = raw }));

        Assert.That(parsedFlat["type"], Is.EqualTo("DRAGON"));
        Assert.That(parsedFlat.ContainsKey("petInfo"), Is.False);
        Assert.That(rawFlat["petInfo"], Is.EqualTo(raw));
        Assert.That(rawFlat.ContainsKey("type"), Is.False);
    }

    private sealed class OutOfMemoryDictionary : IDictionary
    {
        public object this[object key] { get => null; set { } }
        public ICollection Keys => throw new OutOfMemoryException();
        public ICollection Values => throw new OutOfMemoryException();
        public bool IsReadOnly => true;
        public bool IsFixedSize => true;
        public int Count => 1;
        public object SyncRoot => this;
        public bool IsSynchronized => false;
        public void Add(object key, object value) { }
        public void Clear() { }
        public bool Contains(object key) => false;
        public void CopyTo(Array array, int index) { }
        public IDictionaryEnumerator GetEnumerator() => throw new OutOfMemoryException();
        public void Remove(object key) { }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class FailingDictionary : IDictionary
    {
        public object this[object key] { get => null; set { } }
        public ICollection Keys => throw new InvalidOperationException();
        public ICollection Values => throw new InvalidOperationException();
        public bool IsReadOnly => true;
        public bool IsFixedSize => true;
        public int Count => 1;
        public object SyncRoot => this;
        public bool IsSynchronized => false;
        public void Add(object key, object value) { }
        public void Clear() { }
        public bool Contains(object key) => false;
        public void CopyTo(Array array, int index) { }
        public IDictionaryEnumerator GetEnumerator() => throw new InvalidOperationException();
        public void Remove(object key) { }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Test]
    public void OutOfMemoryWhileUnwrappingPetInfoIsNotSwallowed()
    {
        Assert.Throws<OutOfMemoryException>(() => NBT.FlattenNbtData(new Dictionary<string, object> { ["petInfo"] = new OutOfMemoryDictionary() }));
    }

    [Test]
    public void OtherFailuresWhileUnwrappingPetInfoAreStillSwallowed()
    {
        Assert.DoesNotThrow(() => NBT.FlattenNbtData(new Dictionary<string, object> { ["petInfo"] = new FailingDictionary() }));
    }

    // ---- lists nested in lists (AsDictonary) ----

    private static NbtList NestedList(int depth)
    {
        var list = new NbtList(NbtTagType.Int) { new NbtInt(1) };
        for (var i = 1; i < depth; i++)
            list = new NbtList(new NbtTag[] { list }, NbtTagType.List);
        return list;
    }

    private static string FirstText(NbtList nested)
    {
        var compound = new NbtCompound("") { new NbtList("outer", new NbtTag[] { nested }, NbtTagType.List) };
        return (string)((List<object>)NbtData.AsDictonary(compound)["outer"]).Single();
    }

    [Test]
    public void SmallNestedListsKeepTheNormalText()
    {
        foreach (var depth in new[] { 1, 2, 3 })
        {
            var nested = NestedList(depth);
            Assert.That(FirstText(nested), Is.EqualTo(nested.ToString()));
        }
    }

    [Test]
    public void DeepNestedListsAreLimited()
    {
        var nested = NestedList(100);
        var before = GC.GetAllocatedBytesForCurrentThread();

        var text = FirstText(nested);

        Assert.That(text.Length, Is.LessThan(8_000), "indented this is about 11,000 characters");
        Assert.That(text.Length, Is.LessThan(nested.ToString().Length));
        Assert.That(text, Does.Contain("TAG_Int: 1"));
    }

    [Test]
    public void ManyNestedListsInOneCallShareTheAllowance()
    {
        var outer = new NbtList("outer", NbtTagType.List);
        for (var i = 0; i < 300; i++)
            outer.Add(NestedList(8));
        var compound = new NbtCompound("") { outer };
        var expected = outer.Sum(l => l.ToString().Length);

        var texts = ((List<object>)NbtData.AsDictonary(compound)["outer"]).Cast<string>().ToList();

        Assert.That(texts.Count, Is.EqualTo(300));
        Assert.That(texts.Sum(t => t.Length), Is.LessThan(expected * 3 / 4));
    }
}
