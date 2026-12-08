using System;
using Coflnet.Sky.Core;
using NUnit.Framework;

namespace Tests;

public class Reforge028Tests
{
    [TestCase("oxidizing", "OXIDIZING_SUBSTANCE", 25_000)]
    [TestCase("lively", "LIVING_ALLOY", 25_000)]
    [TestCase("slimy", "SLIMERALD", 25_000)]
    [TestCase("polished", "CROSSGUARD_POLISH", 100_000)]
    [TestCase("knowledgeable", "WATERMENS_ENCYCLOPEDIA", 100_000)]
    [TestCase("tangled", "GORDIAN_KNOT", 100_000)]
    [TestCase("slippery", "BLADE_OIL", 100_000)]
    public void NewReforgeMapsToStoneAndFlatCost(string modifier, string stone, int cost)
    {
        Assert.That(Enum.TryParse<ItemReferences.Reforge>(modifier, true, out var reforge), Is.True);
        Assert.That(ItemReferences.reforges, Does.Contain(modifier));
        var mapper = new PropertyMapper();
        foreach (var tier in new[] { Tier.UNCOMMON, Tier.RARE, Tier.LEGENDARY, Tier.MYTHIC })
            Assert.That(mapper.GetReforgeCost(reforge, tier), Is.EqualTo((stone, cost)), tier.ToString());
    }

    [Test]
    public void ButcherEnchantParses()
    {
        Assert.That(Enum.TryParse<Enchantment.EnchantmentType>("butcher", true, out _), Is.True);
    }

    [Test]
    public void ExistingReforgeNumbersUnchanged()
    {
        Assert.That((int)ItemReferences.Reforge.majestic, Is.EqualTo((int)ItemReferences.Reforge.sticky + 1));
        Assert.That((int)ItemReferences.Reforge.oxidizing, Is.EqualTo((int)ItemReferences.Reforge.majestic + 1));
    }
}
