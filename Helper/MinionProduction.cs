#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace Coflnet.Sky.Core;

/// <summary>Expected drops while the island is unloaded. Speed affects harvests, not item cooldowns.</summary>
public static class MinionProduction
{
    private static readonly Dictionary<string, string> Smelted = new()
    {
        ["IRON_ORE"] = "IRON_INGOT", ["GOLD_ORE"] = "GOLD_INGOT", ["CACTUS"] = "INK_SACK:2",
        ["SAND"] = "GLASS", ["COBBLESTONE"] = "STONE", ["CLAY_BALL"] = "CLAY_BRICK",
        ["LOG"] = "COAL", ["LOG:1"] = "COAL", ["LOG:2"] = "COAL", ["LOG:3"] = "COAL", ["LOG_2"] = "COAL", ["LOG_2:1"] = "COAL"
    };

    /// <summary>Include transformations as well as additions when looking up prices and compacted forms.</summary>
    public static IEnumerable<string> ExtraOutputs => Smelted.Values.Concat([
        "FRENCH_FRIES", "WOLF_TOOTH", "TARANTULA_WEB", "FLINT", "EGG", "SULPHUR_ORE", "CORRUPTED_FRAGMENT", "DIAMOND", "POTATO_ITEM", "PURPLE_CANDY", "RED_GIFT",
        "RAW_SOULFLOW", "LUSH_BERBERIS", "JACOBS_TICKET", "WILD_ROSE"
    ]).Distinct();

    /// <summary>Inferno fuels multiply the action rate after normal speed boosts. The last part of the ID is the distillate.</summary>
    public static (int Speed, string Tag, double Amount)? InfernoFuel(string? fuel)
    {
        if (fuel?.Split('_', 3) is not ["INFERNO", var grade, var tag])
            return null;
        var speed = grade switch { "FUEL" => 11, "HEAVY" => 16, "HYPERGOLIC" => 21, _ => 0 };
        var amount = tag switch
        {
            "CRUDE_GABAGOOL" or "BLAZE_ROD" => 1,
            "MAGMA_CREAM" => 2,
            "NETHER_STALK" => 5,
            "GLOWSTONE_DUST" => 2.5,
            _ => 0
        };
        return speed > 0 && amount > 0 ? (speed, tag, amount) : null;
    }

    /// <summary>Amounts per harvest before fuel multipliers, including the average contribution of cooldown drops.</summary>
    public static Dictionary<string, double> PerHarvest(IEnumerable<(string Tag, double Amount)> products,
        string name, int tier, string? fuel, IReadOnlyCollection<string> upgrades, double seconds, double outputMultiplier)
    {
        var drops = new Dictionary<string, double>();
        void Add(string tag, double amount) => drops[tag] = drops.GetValueOrDefault(tag) + amount;

        var smelt = upgrades.Contains("AUTO_SMELTER") || upgrades.Contains("DWARVEN_COMPACTOR");
        foreach (var (tag, amount) in products)
            Add(smelt ? Smelted.GetValueOrDefault(tag, tag) : tag, amount);

        var forced = fuel switch
        {
            "DAYSWITCH" => "DOUBLE_PLANT",
            "NIGHTSWITCH" => "MOONFLOWER",
            "THORNY_VINES" => "WILD_ROSE",
            _ => null
        };
        if (forced != null)
            drops = new() { [forced] = drops.Values.Sum() };
        if (upgrades.Contains("FLINT_SHOVEL") && drops.Remove("GRAVEL", out var gravel))
            Add("FLINT", gravel);
        if (upgrades.Contains("HUNTER_KNIFE") && drops.Remove("POTATO_ITEM", out var potatoes))
            Add("FRENCH_FRIES", potatoes);
        if (upgrades.Contains("ENCHANTED_EGG"))
            Add("EGG", 1);
        if (upgrades.Contains("ENCHANTED_SHEARS"))
            drops["WOOL"] = 2;
        if (upgrades.Contains("CORRUPT_SOIL"))
        {
            Add("SULPHUR_ORE", 1);
            Add("CORRUPTED_FRAGMENT", 1);
        }

        // All spreading rolls use the same pre-spreading count, including offline mob bonuses.
        // Inferno spreading gets one roll, even when the distillate replaces the base drop with several items.
        var count = name == "Inferno Minion" ? 1 : drops.Values.Sum();
        if (name == "Inferno Minion" && InfernoFuel(fuel) is { } inferno && drops.ContainsKey("CRUDE_GABAGOOL"))
        {
            drops["CRUDE_GABAGOOL"] *= 0.2;
            Add(inferno.Tag, 0.8 * inferno.Amount);
            if (inferno.Speed == 21)
            {
                Add("CHILI_PEPPER", 1d / 136);
                Add("INFERNO_VERTEX", 1d / 5950);
                Add("INFERNO_APEX", (tier >= 10 ? 2d : 1d) / 1309091);
                Add("REAPER_PEPPER", 1d / 458182);
                Add("GABAGOOL_THE_FISH", 1d / 3927273);
            }
        }
        if (upgrades.Any(u => u is "SOULFLOW_ENGINE" or "LESSER_SOULFLOW_ENGINE" or "LAZULIAN_BRAIN"))
            foreach (var tag in drops.Keys)
                drops[tag] *= 0.5;

        foreach (var upgrade in upgrades)
            switch (upgrade)
            {
                case "DIAMOND_SPREADING": Add("DIAMOND", count * 0.1); break;
                case "POTATO_SPREADING": Add("POTATO_ITEM", count * 0.05); break;
                case "SLEEPY_HOLLOW": Add("PURPLE_CANDY", count * 0.00015); break;
                case "KRAMPUS_HELMET": Add("RED_GIFT", count * 0.000045); break;
                // Soulflow benefits from output fuels. Fixed timers cancel the later fuel multiplier.
                case "SOULFLOW_ENGINE": Add("RAW_SOULFLOW", seconds / 105 * (name == "Voidling Minion" ? 1 + tier * 0.03 : 1)); break;
                case "LESSER_SOULFLOW_ENGINE": Add("RAW_SOULFLOW", seconds / 185); break;
                case "BERBERIS_FUEL_INJECTOR": Add("LUSH_BERBERIS", seconds / 300 / outputMultiplier); break;
                case "SUPER_JACOB_SYSTEM": Add("JACOBS_TICKET", seconds / 10800 / outputMultiplier); break;
            }
        return drops;
    }
}
