using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Coflnet.Sky.Core;
using fNbt;
using fNbt.Tags;
using NUnit.Framework;

namespace Tests;

public class ExpectedFailureLogTests
{
    private long now;
    private List<string> lines;
    private ExpectedFailureLog log;

    [SetUp]
    public void Setup()
    {
        now = 0;
        lines = new();
        log = new ExpectedFailureLog(() => Interlocked_Read(), line => { lock (lines) lines.Add(line); });
    }

    private long Interlocked_Read() => System.Threading.Volatile.Read(ref now);

    private static Exception Thrown()
    {
        try { throw new InvalidOperationException("boom " + new string('x', 1000)); }
        catch (Exception e) { return e; }
    }

    [Test]
    public void LogsOnlyTheTypeAndATruncatedMessageWithoutTheStackTrace()
    {
        log.Log("cat", Thrown(), () => new string('d', 1000));

        Assert.That(lines, Has.Count.EqualTo(1));
        Assert.That(lines[0], Does.StartWith("cat: InvalidOperationException: boom"));
        Assert.That(lines[0], Does.Not.Contain(" at "));
        Assert.That(lines[0].Length, Is.LessThan(600));
    }

    [Test]
    public void LimitsEntriesPerCategoryAndWindow()
    {
        for (var i = 0; i < 50; i++)
            log.Log("cat", Thrown());

        Assert.That(lines, Has.Count.EqualTo(ExpectedFailureLog.MaxEntriesPerWindow));
    }

    [Test]
    public void NextWindowStartsWithTheSuppressedCount()
    {
        for (var i = 0; i < 25; i++)
            log.Log("cat", Thrown());
        now += (long)ExpectedFailureLog.Window.TotalMilliseconds;

        log.Log("cat", Thrown());

        Assert.That(lines, Has.Count.EqualTo(ExpectedFailureLog.MaxEntriesPerWindow + 2));
        Assert.That(lines[10], Does.Contain("15 further failures suppressed"));
    }

    [Test]
    public void CategoriesAreLimitedSeparately()
    {
        for (var i = 0; i < 30; i++)
        {
            log.Log("a", Thrown());
            log.Log("b", Thrown());
        }

        Assert.That(lines.Count(l => l.StartsWith("a:")), Is.EqualTo(10));
        Assert.That(lines.Count(l => l.StartsWith("b:")), Is.EqualTo(10));
    }

    [Test]
    public void DetailIsNotBuiltWhileSuppressed()
    {
        var built = 0;
        for (var i = 0; i < 100; i++)
            log.Log("cat", Thrown(), () => { built++; return "d"; });
        for (var i = 0; i < 100; i++)
            log.Log("msg", () => { built++; return "m"; });

        Assert.That(built, Is.EqualTo(20));
    }

    [Test]
    public void ConcurrentLoggingStaysWithinTheLimit()
    {
        Parallel.For(0, 8000, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ => log.Log("cat", Thrown()));

        Assert.That(lines, Has.Count.EqualTo(ExpectedFailureLog.MaxEntriesPerWindow));
    }

    private static NbtCompound BadItem(int i) => new()
    {
        new NbtString("id", "minecraft:stick"), new NbtByte("Count", 1),
        new NbtCompound("tag")
        {
            new NbtCompound("ExtraAttributes") { new NbtString("id", "PET"), new NbtString("petInfo", "x"), new NbtString("modifier", "zz") },
            new NbtCompound("display") { new NbtString("Name", "{x") }
        }
    };

    [Test]
    public void ThousandsOfFailingItemsPrintALimitedAmountOfConsoleText()
    {
        var original = Console.Out;
        var console = new StringWriter();
        Console.SetOut(console);
        try
        {
            foreach (var item in Enumerable.Range(0, 2000).Select(BadItem))
                NBT.FillFromTag(new SaveAuction(), item, true);
        }
        finally
        {
            Console.SetOut(original);
        }

        // 2000 items printed 22,000 lines and 14.8M characters before
        Assert.That(console.ToString().Length, Is.LessThan(30_000));
        Assert.That(console.ToString().Split('\n').Length, Is.LessThan(150));
        Assert.That(console.ToString(), Does.Not.Contain("   at "));
    }
}
