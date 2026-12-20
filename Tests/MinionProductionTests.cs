using System.Collections.Generic;
using Coflnet.Sky.Core;
using NUnit.Framework;

namespace Tests;

public class MinionProductionTests
{
    [TestCase("DIAMOND_SPREADING", "DIAMOND", 0.1)]
    [TestCase("POTATO_SPREADING", "POTATO_ITEM", 0.05)]
    [TestCase("KRAMPUS_HELMET", "RED_GIFT", 0.000045)]
    [TestCase("SLEEPY_HOLLOW", "PURPLE_CANDY", 0.00015)]
    public void SpreadingIncludesOfflineMobDropsInEitherSlot(string item, string product, double chance)
    {
        foreach (var upgrades in new[] { new[] { item, "CORRUPT_SOIL" }, new[] { "CORRUPT_SOIL", item } })
        {
            var drops = MinionProduction.PerHarvest([("SLIME_BALL", 1.8)], "Slime Minion", 11, null, upgrades, 20, 1);
            Assert.That(drops[product], Is.EqualTo(3.8 * chance).Within(1e-10));
            Assert.That(drops["SULPHUR_ORE"], Is.EqualTo(1));
            Assert.That(drops["CORRUPTED_FRAGMENT"], Is.EqualTo(1));
        }
    }

    [TestCase("DAYSWITCH", "DOUBLE_PLANT")]
    [TestCase("NIGHTSWITCH", "MOONFLOWER")]
    public void SunflowerFuelOnlyProducesItsTarget(string fuel, string tag)
    {
        var drops = MinionProduction.PerHarvest([("DOUBLE_PLANT", 1), ("MOONFLOWER", 1)], "Sunflower Minion", 11, fuel, [], 20, 1);
        Assert.That(drops, Is.EqualTo(new Dictionary<string, double> { [tag] = 2 }));
    }

    [TestCase("IRON_ORE", "AUTO_SMELTER", "IRON_INGOT")]
    [TestCase("GOLD_ORE", "DWARVEN_COMPACTOR", "GOLD_INGOT")]
    [TestCase("POTATO_ITEM", "HUNTER_KNIFE", "FRENCH_FRIES")]
    [TestCase("GRAVEL", "FLINT_SHOVEL", "FLINT")]
    [TestCase("LOG:3", "AUTO_SMELTER", "COAL")]
    public void ConversionReplacesTheInput(string raw, string upgrade, string product)
    {
        var drops = MinionProduction.PerHarvest([(raw, 3)], "", 1, null, [upgrade], 20, 1);
        Assert.That(drops, Is.EqualTo(new Dictionary<string, double> { [product] = 3 }));
        Assert.That(MinionProduction.ExtraOutputs, Does.Contain(product));
    }

    [TestCase("AUTO_SMELTER", "Iron Minion", true)]
    [TestCase("AUTO_SMELTER", "Diamond Minion", false)]
    [TestCase("DWARVEN_COMPACTOR", "Diamond Minion", true)]
    public void UpgradeEligibilityReflectsSmeltingSupport(string upgrade, string minion, bool applies)
    {
        Assert.That(MinionSetupData.Upgrade(upgrade).Applies(minion, "Mining"), Is.EqualTo(applies));
    }

    [Test]
    public void VoidlingBonusOnlyAppliesToFullEngine()
    {
        var full = MinionProduction.PerHarvest([("OBSIDIAN", 2.5)], "Voidling Minion", 10, null, ["SOULFLOW_ENGINE"], 105, 1);
        var lesser = MinionProduction.PerHarvest([("OBSIDIAN", 2.5)], "Voidling Minion", 10, null, ["LESSER_SOULFLOW_ENGINE"], 185, 1);
        Assert.That(full["RAW_SOULFLOW"], Is.EqualTo(1.3));
        Assert.That(lesser["RAW_SOULFLOW"], Is.EqualTo(1));
        Assert.That(full["OBSIDIAN"], Is.EqualTo(1.25));
    }

    [TestCase(9, 1)]
    [TestCase(10, 2)]
    public void HypergolicInfernoDistillateAndDrops(int tier, double apexRolls)
    {
        const string fuel = "INFERNO_HYPERGOLIC_NETHER_STALK";
        var drops = MinionProduction.PerHarvest([("CRUDE_GABAGOOL", 1)], "Inferno Minion", tier, fuel, ["DIAMOND_SPREADING"], 20, 1);
        Assert.That(MinionProduction.InfernoFuel("INFERNO_FUEL_BLOCK"), Is.Null);
        Assert.That(MinionProduction.InfernoFuel(fuel)?.Speed, Is.EqualTo(21));
        Assert.That(drops["CRUDE_GABAGOOL"], Is.EqualTo(0.2));
        Assert.That(drops["NETHER_STALK"], Is.EqualTo(4));
        Assert.That(drops["DIAMOND"], Is.EqualTo(0.1));
        Assert.That(drops["CHILI_PEPPER"], Is.EqualTo(1d / 136));
        Assert.That(drops["INFERNO_APEX"], Is.EqualTo(apexRolls / 1309091));
    }

    [Test]
    public void BrainKeepsOfflineSpreadingRolls()
    {
        var drops = MinionProduction.PerHarvest([("SNOW_BALL", 4)], "Snow Minion", 11, null,
            ["DIAMOND_SPREADING", "LAZULIAN_BRAIN"], 13, 1);
        Assert.That(drops["DIAMOND"], Is.EqualTo(0.4));
        Assert.That(drops["SNOW_BALL"], Is.EqualTo(2));
    }

    [TestCase("SUPER_JACOB_SYSTEM", "JACOBS_TICKET", 10800)]
    [TestCase("BERBERIS_FUEL_INJECTOR", "LUSH_BERBERIS", 300)]
    public void TimedProductsIgnoreSpeedAndCatalysts(string item, string product, int seconds)
    {
        var drops = MinionProduction.PerHarvest([("WHEAT", 1)], "Wheat Minion", 1, "CATALYST", [item], 25, 3);
        Assert.That(drops[product] * 3 / 25, Is.EqualTo(1d / seconds).Within(1e-12));
    }
}
