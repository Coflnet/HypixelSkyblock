using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Coflnet.Sky.Core;
using fNbt;
using fNbt.Tags;
using NUnit.Framework;

namespace Tests;

public class NbtLoggingTests
{
    private const int UnknownEnchantments = 1000;
    private ActivitySource source;
    private ActivityListener listener;
    private TextWriter originalOut;

    [SetUp]
    public void Setup()
    {
        source = new ActivitySource("NbtLoggingTests");
        listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "NbtLoggingTests",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData
        };
        ActivitySource.AddActivityListener(listener);
        originalOut = Console.Out;
        Console.SetOut(TextWriter.Null);
    }

    [TearDown]
    public void TearDown()
    {
        Console.SetOut(originalOut);
        listener.Dispose();
        source.Dispose();
    }

    private static long EventTextLength(Activity activity) =>
        activity.Events.Sum(e => e.Tags.Sum(t => (t.Value as string)?.Length ?? 0));

    private static NbtCompound ItemWithEnchantments(int count)
    {
        var enchantments = new NbtCompound("enchantments");
        for (var i = 0; i < count; i++)
            enchantments.Add(new NbtInt("not_a_real_enchantment_" + i, 1));
        return Item(new NbtCompound("ExtraAttributes") { new NbtString("id", "STICK"), enchantments });
    }

    private static NbtCompound Item(NbtCompound extra) => new()
    {
        new NbtString("id", "minecraft:stick"), new NbtByte("Count", 1),
        new NbtCompound("tag") { extra, new NbtCompound("display") { new NbtString("Name", "item") } }
    };

    private static string Encode(NbtCompound item)
    {
        var file = new NbtFile(new NbtCompound("") { new NbtList("i", new[] { item }) });
        return Convert.ToBase64String(file.SaveToBuffer(NbtCompression.GZip));
    }

    [Test]
    public void ManyUnknownEnchantmentsAreLoggedOnceWithoutTheTree()
    {
        var item = ItemWithEnchantments(UnknownEnchantments);
        var console = new StringWriter();
        Console.SetOut(console);
        using var activity = source.StartActivity("test");
        var before = GC.GetAllocatedBytesForCurrentThread();

        NBT.FillFromTag(new SaveAuction(), item, false);

        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(8_000_000));
        Assert.That(EventTextLength(activity), Is.LessThan(2_000));
        Assert.That(console.ToString().Length, Is.LessThan(2_000));
    }

    [Test]
    public void UnknownEnchantmentsStillBecomeEnchantments()
    {
        var auction = new SaveAuction();

        NBT.FillFromTag(auction, ItemWithEnchantments(50), false);

        Assert.That(auction.Enchantments, Has.Count.EqualTo(50));
    }

    [Test]
    public void FillDetailsWithManyUnknownEnchantmentsLimitsLogging()
    {
        var encoded = Encode(ItemWithEnchantments(UnknownEnchantments));
        using var activity = source.StartActivity("test");
        var before = GC.GetAllocatedBytesForCurrentThread();

        NBT.FillDetails(new SaveAuction(), encoded);

        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(8_000_000));
        Assert.That(EventTextLength(activity), Is.LessThan(2_000));
    }

    [Test]
    public void PetWithoutPetInfoDoesNotSerializeTheTreeForItsLog()
    {
        var filler = new NbtCompound("filler");
        for (var i = 0; i < 20_000; i++)
            filler.Add(new NbtString("key" + i, "value value value value " + i));
        var extra = new NbtCompound("ExtraAttributes") { new NbtString("id", "PET"), filler };
        using var activity = source.StartActivity("test");
        var before = GC.GetAllocatedBytesForCurrentThread();

        var id = NBT.ItemIdFromExtra(extra);

        Assert.That(id, Is.EqualTo("PET_unkown"));
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(500_000));
        Assert.That(EventTextLength(activity), Is.LessThan(2_000));
    }

    [Test]
    public void LoggerKeepsLargeDiagnosticMessagesComplete()
    {
        using var activity = source.StartActivity("test");
        var report = new string('x', 100_000);

        dev.Logger.Instance.Error(report);

        Assert.That(activity.Events.Single().Tags.First().Value, Is.EqualTo(report));
    }

    [Test]
    public void LoggerCapsMessageLength()
    {
        using var activity = source.StartActivity("test");

        dev.Logger.Instance.Error(new string('x', 2_000_000));

        var text = (string)activity.Events.Single().Tags.First().Value;
        Assert.That(text.Length, Is.LessThan(dev.Logger.MaxMessageLength + 100));
        Assert.That(text, Does.Contain("truncated"));
    }

    [Test]
    public void LoggerCapsMessageLengthOnTheConsole()
    {
        var console = new StringWriter();
        Console.SetOut(console);

        dev.Logger.Instance.Info(new string('x', 2_000_000));

        Assert.That(console.ToString().Length, Is.LessThan(dev.Logger.MaxMessageLength + 200));
    }

    [Test]
    public void LoggerCapsTheTotalTextPerActivity()
    {
        using var activity = source.StartActivity("test");

        for (var i = 0; i < 6; i++)
            dev.Logger.Instance.Info(new string('x', 400_000));

        Assert.That(EventTextLength(activity), Is.LessThan(dev.Logger.MaxActivityChars + 1_000));
        Assert.That(activity.Events.Count(e => ((string)e.Tags.First().Value).Contains("log limited")), Is.EqualTo(1));
        Assert.That(activity.Events.Count(), Is.LessThanOrEqualTo(5));
    }

    [Test]
    public void LoggerCapsEventsPerActivityAcrossThreadsAndKeepsTheErrorTag()
    {
        using var activity = source.StartActivity("test");

        Parallel.For(0, 2000, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => dev.Logger.Instance.Error("message " + i));

        Assert.That(activity.Events.Count(), Is.EqualTo(dev.Logger.MaxActivityEvents + 1));
        Assert.That(activity.Events.Count(e => ((string)e.Tags.First().Value).Contains("limited")), Is.EqualTo(1));
        Assert.That(activity.GetTagItem("error"), Is.EqualTo(true));
    }

    [Test]
    public void EventCapIsPerActivity()
    {
        using var first = source.StartActivity("first");
        for (var i = 0; i < 300; i++)
            dev.Logger.Instance.Info("a");
        using var second = source.StartActivity("second");

        dev.Logger.Instance.Info("b");

        Assert.That(second.Events.Count(), Is.EqualTo(1));
    }

    [Test]
    public void LoggingWithoutActivityStillWorks()
    {
        Assert.DoesNotThrow(() => dev.Logger.Instance.Error(new Exception("x"), "no activity"));
    }
}
