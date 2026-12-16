using System.Linq;
using Coflnet.Sky.Core;
using NUnit.Framework;
using Enchant = Coflnet.Sky.Core.Enchantment.EnchantmentType;

namespace Tests;

public class PropertyMapperTests
{
    [TestCase(Enchant.efficiency, 6, "SIL_EX")]
    [TestCase(Enchant.critical, 7, "POINTY_EYE")]
    [TestCase(Enchant.smite, 7, "SEVERED_HAND")]
    [TestCase(Enchant.bane_of_arthropods, 7, "ENSNARED_SNAIL")]
    [TestCase(Enchant.butcher, 7, "NATURE_SPIRIT")]
    [TestCase(Enchant.ender_slayer, 7, "ENDSTONE_IDOL")]
    [TestCase(Enchant.venomous, 7, "FATEFUL_STINGER")]
    [TestCase(Enchant.scavenger, 6, "GOLDEN_BOUNTY")]
    [TestCase(Enchant.pesterminator, 6, "PESTHUNTING_GUIDE")]
    [TestCase(Enchant.luck_of_the_sea, 7, "GOLD_BOTTLE_CAP")]
    [TestCase(Enchant.piscary, 7, "TROUBLED_BUBBLE")]
    [TestCase(Enchant.frail, 7, "SEVERED_PINCER")]
    [TestCase(Enchant.spiked_hook, 7, "OCTOPUS_TENDRIL")]
    [TestCase(Enchant.charm, 6, "CHAIN_END_TIMES")]
    [TestCase(Enchant.thorns, 4, "PRICKLY_CREEPER")]
    [TestCase(Enchant.scuba, 6, "VIBRANT_CORAL")]
    [TestCase(Enchant.forest_pledge, 6, "WATER_HYACINTH")]
    [TestCase(Enchant.stealth, 6, "DISTANT_ECHO")]
    [TestCase(Enchant.karma, 6, "FORESTS_FAVOR")]
    [TestCase(Enchant.turbo_wheat, 6, "TURBO_GOURD")]
    public void EndcapAddsUpgradeToPreviousBook(Enchant type, byte level, string upgrade)
    {
        var enchant = new Enchantment(type, level);
        Assert.That(PropertyMapper.EnchantUpgradeItem(enchant), Is.EqualTo(upgrade));
        var prefix = $"ENCHANTMENT_{type.ToString().ToUpperInvariant()}_";
        var value = new PropertyMapper().EnchantValue(enchant, null, new()
        {
            [prefix + level] = 0,
            [prefix + (level - 1)] = 123_456,
            [upgrade] = 765_432
        }, null);

        Assert.That(value, Is.EqualTo(888_888));
    }

    [Test]
    public void EfficiencyTenUsesFiveSilexFromTableLevel()
    {
        var value = new PropertyMapper().EnchantValue(new(Enchant.efficiency, 10), null,
            new() { ["SIL_EX"] = 3_000_000 }, null);
        Assert.That(value, Is.EqualTo(15_000_000));
    }

    [Test]
    public void TurboSevenIncludesBothGourds()
    {
        var value = new PropertyMapper().EnchantValue(new(Enchant.turbo_rose, 7), null, new()
        {
            ["ENCHANTMENT_TURBO_ROSE_1"] = 100,
            ["TURBO_GOURD"] = 400_000,
            ["ENCHANTED_TURBO_GOURD"] = 1_600_000
        }, null);

        Assert.That(value, Is.EqualTo(2_001_600));
    }

    [Test]
    public void ButcherSixIsFirstPaidBook()
    {
        Assert.That(Constants.MaxEnchantmentTableLevel[Enchant.butcher], Is.EqualTo(5));
        var value = new PropertyMapper().EnchantValue(new(Enchant.butcher, 6), null,
            new() { ["ENCHANTMENT_BUTCHER_6"] = 118_291 }, null);
        Assert.That(value, Is.EqualTo(118_291));
    }

    [Test]
    public void UnverifiedLevelDoesNotReuseEndcap()
    {
        var enchant = new Enchantment(Enchant.smite, 8);
        Assert.That(PropertyMapper.EnchantUpgradeItem(enchant), Is.Null);
        var value = new PropertyMapper().EnchantValue(enchant, null,
            new() { ["ENCHANTMENT_SMITE_6"] = 50_000, ["SEVERED_HAND"] = 7_000_000 }, null);
        Assert.That(value, Is.EqualTo(-1));
    }

    [Test]
    public void MissingEndcapDoesNotScaleLevelOneOrUseFixedEstimate()
    {
        var mapper = new PropertyMapper();
        Assert.That(mapper.EnchantValue(new(Enchant.ender_slayer, 7), null, new(), null), Is.EqualTo(-1));
        Assert.That(mapper.EnchantValue(new(Enchant.charm, 6), null,
            new() { ["ENCHANTMENT_CHARM_1"] = 100_000, ["CHAIN_END_TIMES"] = 0 }, null), Is.EqualTo(-1));
    }

    [TestCase("8", "9", 1, 0)]
    [TestCase("8", "10", 2, 0)]
    [TestCase("9", "12", 1, 2)]
    [TestCase("14", "15", 0, 1)]
    [TestCase("", "1", 1, 0)]
    [TestCase("", "10", 10, 0)]
    public void MapsPotatoBookIngredients(string baseValue, string value, int hotCount, int fumingCount)
    {
        var mapper = new PropertyMapper();
        var expected = Enumerable.Repeat("HOT_POTATO_BOOK", hotCount)
            .Concat(Enumerable.Repeat("FUMING_POTATO_BOOK", fumingCount));

        Assert.That(mapper.TryGetIngredients("HYPERION", "hpc", value, baseValue, out var ingredients), Is.True);
        Assert.That(ingredients, Is.EquivalentTo(expected));
    }

    [TestCase("10", "10")]
    [TestCase("10", "9")]
    public void NoPotatoBookIngredientsWhenCountDoesNotIncrease(string baseValue, string value)
    {
        var mapper = new PropertyMapper();

        Assert.That(mapper.TryGetIngredients("HYPERION", "hpc", value, baseValue, out var ingredients), Is.False);
        Assert.That(ingredients, Is.Null);
    }

    [Test]
    public void MapsOneTransmissionTuner()
    {
        var mapper = new PropertyMapper();

        Assert.That(mapper.TryGetIngredients("ASPECT_OF_THE_VOID", "tuned_transmission", "3", "2", out var ingredients), Is.True);
        Assert.That(ingredients, Is.EqualTo(new[] { "TRANSMISSION_TUNER" }));
    }
}
