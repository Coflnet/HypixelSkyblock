using System;
using System.Linq;
using Coflnet.Sky.Core;
using fNbt;
using fNbt.Tags;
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
    [TestCase("marshy", "MARSHROOM", 25_000)]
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

    private static NbtCompound ItemWithExtra(params NbtTag[] extraTags)
    {
        var extra = new NbtCompound("ExtraAttributes");
        foreach (var tag in extraTags)
            extra.Add(tag);
        return new NbtCompound("root") { new NbtCompound("tag") { extra } };
    }

    [Test]
    public void MarshyModifierParsesToReforge()
    {
        var item = ItemWithExtra(new NbtString("modifier", "marshy"));
        Assert.That(NBT.GetReforge(item), Is.EqualTo(ItemReferences.Reforge.marshy));
    }

    [TestCase(1), TestCase(2), TestCase(3), TestCase(4), TestCase(5), TestCase(6), TestCase(7)]
    public void LootingBookUsesCurrentProductId(int level)
    {
        var name = $"Looting {Roman.To(level)}";
        var book = new NbtCompound
        {
            new NbtString("id", "minecraft:enchanted_book"),
            new NbtCompound("tag") { new NbtCompound("display") { new NbtString("Name", name) } }
        };
        var auction = new SaveAuction();
        NBT.FillFromTag(auction, book, true);
        Assert.That(auction.Tag, Is.EqualTo($"ENCHANTMENT_LOOTING_NEW_{level}"));
        Assert.That(NBT.GetEnchantTagCandidate(name), Is.EqualTo(auction.Tag));
        Assert.That(NBT.GetEnchantTagCandidate($"looting {level}"), Is.EqualTo(auction.Tag));
        Assert.That(NBT.GetEnchantmentDisplayName("LOOTING_NEW"), Is.EqualTo("Looting"));
    }

    [Test]
    public void LootingNewAndButcherEnchantsAreKnown()
    {
        var item = ItemWithExtra(new NbtCompound("enchantments")
        {
            new NbtInt("looting_new", 5),
            new NbtInt("butcher", 6),
        });
        var enchants = NBT.Enchantments(item);
        Assert.That(enchants.Select(e => e.Type), Is.EquivalentTo(
            new[] { Enchantment.EnchantmentType.looting_new, Enchantment.EnchantmentType.butcher }));
    }

    /// <summary>
    /// pristine and prismatic share the value 103, so ToString picks one of them depending on the
    /// enum's size: appending butcher switched it from prismatic to pristine. Bazaar and auction tags
    /// are built from ToString, and Hypixel's id is ENCHANTMENT_PRISTINE_*; an append that flips
    /// it back must fail here.
    /// </summary>
    [Test]
    public void PrismaticAliasPrintsAsTheBazaarName()
    {
        Assert.That(Enchantment.EnchantmentType.prismatic.ToString(), Is.EqualTo("pristine"));
    }
}
