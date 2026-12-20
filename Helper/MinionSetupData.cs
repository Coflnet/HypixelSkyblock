#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Coflnet.Sky.Core;

/// <summary>
/// A minion fuel. <see cref="DurationHours"/> is null for fuels that never run out.
/// </summary>
/// <param name="Tag">Item tag</param>
/// <param name="Name">Display name</param>
/// <param name="SpeedBoost">Fraction added to the speed while it burns (0.25 is +25%)</param>
/// <param name="OutputMultiplier">Multiplier of the resources per harvest while it burns</param>
/// <param name="DurationHours">How long one item burns, null when permanent</param>
/// <param name="Suggest">Whether the evaluator offers it (otherwise it is only understood when worn)</param>
/// <param name="BonusType">Minion type (the "type" of minion_data.json) that gets <paramref name="BonusSpeed"/> on top</param>
/// <param name="BonusSpeed">Extra speed fraction for minions of <paramref name="BonusType"/></param>
/// <param name="OnlyFor">Minion name for an exclusive fuel, null for a universal fuel.</param>
/// <param name="Approximate">The boost is only partly true (a day-only fuel counted all day): a setup wearing it lists it in <c>unknownItems</c> so the figure is marked</param>
public record MinionFuelEffect(string Tag, string Name, double SpeedBoost, double OutputMultiplier, double? DurationHours,
    bool Suggest = true, string? BonusType = null, double BonusSpeed = 0, bool Approximate = false, string? OnlyFor = null)
{
    public bool Permanent => DurationHours == null;

    /// <summary>The speed fraction while burning in a minion of <paramref name="minionType"/>.</summary>
    public double SpeedFor(string minionType)
        => SpeedBoost + (BonusType != null && string.Equals(BonusType, minionType, StringComparison.OrdinalIgnoreCase) ? BonusSpeed : 0);
}

/// <summary>Effects and purchase eligibility of one upgrade slot. Drop changes are applied in MinionProduction.</summary>
public record MinionUpgradeEffect(string Tag, string Name, double SpeedBoost = 0, MinionCompactionKind Compaction = MinionCompactionKind.None,
    bool Suggest = true, bool UnknownOutput = false)
{
    public bool Stackable => Tag is "MINION_EXPANDER" or "FLYCATCHER_UPGRADE";

    public bool Applies(string name, string type) => Tag switch
    {
        "BERBERIS_FUEL_INJECTOR" or "SUPER_JACOB_SYSTEM" => type == "Farming",
        "COMPACTOR" => name is "Coal Minion" or "Copper Minion" or "Iron Minion" or "Gold Minion" or "Diamond Minion"
            or "Emerald Minion" or "Redstone Minion" or "Lapis Minion" or "Melon Minion" or "Mushroom Minion" or "Slime Minion"
            or "Glowstone Minion" or "Quartz Minion" or "Snow Minion" or "Ice Minion" or "Clay Minion",
        "AUTO_SMELTER" => name is "Iron Minion" or "Gold Minion" or "Cactus Minion" or "Sand Minion" or "Cobblestone Minion"
            or "Clay Minion" or "Oak Minion" or "Spruce Minion" or "Birch Minion" or "Jungle Minion" or "Acacia Minion" or "Dark Oak Minion",
        "ENCHANTED_EGG" => name == "Chicken Minion",
        "ENCHANTED_SHEARS" => name == "Sheep Minion",
        "FLINT_SHOVEL" => name == "Gravel Minion",
        "HUNTER_KNIFE" => name == "Potato Minion",
        "SLAYER_PROMOTION" => type == "Slayer",
        "CORRUPT_SOIL" => type is "Combat" or "Slayer" || name is "Cow Minion" or "Pig Minion" or "Chicken Minion"
            or "Sheep Minion" or "Rabbit Minion" or "Copper Minion" or "Cod Minion" or "Squid Minion" or "Salmon Minion"
            or "Pufferfish Minion" or "Tropical Fish Minion",
        _ => true
    };
}

/// <summary>How an upgrade stretches the storage.</summary>
public enum MinionCompactionKind
{
    None,
    /// <summary>Vanilla storage blocks, 9 (or 4) items per block.</summary>
    Blocks,
    /// <summary>Enchanted forms, the ratios the crafting recipes give.</summary>
    Enchanted
}

/// <summary>A hopper: sells the overflow of a full minion at a share of the npc value.</summary>
/// <param name="Tag">Item tag</param>
/// <param name="Name">Display name</param>
/// <param name="NpcShare">Share of the npc value paid for the overflow</param>
public record MinionShippingEffect(string Tag, string Name, double NpcShare);

/// <summary>Offline mechanics shared by setup valuation and collection reminders.
/// See https://hypixelskyblock.minecraft.wiki/w/Minion_Upgrades and /Minion_Fuel.</summary>
public static class MinionSetupData
{
    /// <summary>Confirmed in game (SkyUserState, 2026-12): Redstone IX with an Enchanted Lava Bucket shows 16.8 s = 21 s / 1.25.</summary>
    public const string ConfirmedFuel = "ENCHANTED_LAVA_BUCKET";

    public static readonly IReadOnlyList<MinionFuelEffect> Fuels =
    [
        new("COAL", "Coal", 0.05, 1, 0.5),
        new("CHARCOAL", "Charcoal", 0.05, 1, 0.5),
        new("DAYSWITCH", "Dayswitch", 0.20, 1, null, OnlyFor: "Sunflower Minion"),
        new("NIGHTSWITCH", "Nightswitch", 0.20, 1, null, OnlyFor: "Sunflower Minion"),
        new("THORNY_VINES", "Thorny Vines", 0.20, 1, null, OnlyFor: "Flower Minion"),
        new("COAL_BLOCK", "Block of Coal", 0.05, 1, 5),
        new("ENCHANTED_BREAD", "Enchanted Bread", 0.05, 1, 12),
        new("ENCHANTED_COAL", "Enchanted Coal", 0.10, 1, 24),
        new("ENCHANTED_CHARCOAL", "Enchanted Charcoal", 0.20, 1, 36),
        // day only, the share of the day is not guessed
        new("SOLAR_PANEL", "Solar Panel", 0.25, 1, null, Suggest: false, Approximate: true),
        new("ENCHANTED_LAVA_BUCKET", "Enchanted Lava Bucket", 0.25, 1, null),
        new("MAGMA_BUCKET", "Magma Bucket", 0.30, 1, null),
        new("PLASMA_BUCKET", "Plasma Bucket", 0.35, 1, null),
        new("EVERBURNING_FLAME", "Everburning Flame", 0.35, 1, null, BonusType: "Combat", BonusSpeed: 0.05),
        new("HAMSTER_WHEEL", "Hamster Wheel", 0.50, 1, 24),
        new("FOUL_FLESH", "Foul Flesh", 0.90, 1, 5),
        new("CHEESE_FUEL", "Tasty Cheese", 0, 2, 1),
        new("CATALYST", "Catalyst", 0, 3, 3),
        new("HYPER_CATALYST", "Hyper Catalyst", 0, 4, 6),
    ];

    public static readonly IReadOnlyList<MinionUpgradeEffect> Upgrades =
    [
        new("COMPACTOR", "Compactor", Compaction: MinionCompactionKind.Blocks),
        new("SUPER_COMPACTOR_3000", "Super Compactor 3000", Compaction: MinionCompactionKind.Enchanted),
        new("DWARVEN_COMPACTOR", "Dwarven Super Compactor", Compaction: MinionCompactionKind.Enchanted),
        new("AUTO_SMELTER", "Auto Smelter"),
        new("FLINT_SHOVEL", "Flint Shovel"),
        new("ENCHANTED_EGG", "Enchanted Egg"),
        new("ENCHANTED_SHEARS", "Enchanted Shears"),
        new("CORRUPT_SOIL", "Corrupt Soil"),
        new("DIAMOND_SPREADING", "Diamond Spreading"),
        new("MINION_EXPANDER", "Minion Expander", SpeedBoost: 0.05),
        new("BERBERIS_FUEL_INJECTOR", "Berberis Fuel Injector", SpeedBoost: 0.15),
        // Profile limits, progression requirements or non-coin goals are not known to the evaluator.
        new("FLYCATCHER_UPGRADE", "Flycatcher", SpeedBoost: 0.20, Suggest: false),
        new("POTATO_SPREADING", "Potato Spreading", Suggest: false),
        new("SLEEPY_HOLLOW", "Sleepy Hollow", Suggest: false),
        new("KRAMPUS_HELMET", "Krampus Helmet", Suggest: false),
        new("SUPER_JACOB_SYSTEM", "Super Jacob Entertainment System", Suggest: false),
        new("SOULFLOW_ENGINE", "Soulflow Engine", Suggest: false),
        new("LESSER_SOULFLOW_ENGINE", "Lesser Soulflow Engine", Suggest: false),
        new("LAZULIAN_BRAIN", "Lazulian Brain", Suggest: false),
        // No verified drop rate for promotion, or market item for French Fries.
        new("SLAYER_PROMOTION", "Slayer Promotion", Suggest: false, UnknownOutput: true),
        new("HUNTER_KNIFE", "Hunter Knife", Suggest: false, UnknownOutput: true),
    ];

    public static readonly IReadOnlyList<MinionShippingEffect> Hoppers =
    [
        new("BUDGET_HOPPER", "Golden Hopper", 0.5),
        new("ENCHANTED_HOPPER", "Enchanted Golden Hopper", 0.7),
    ];

    /// <summary>Vanilla storage blocks the plain Compactor folds products into: items per block.</summary>
    public static readonly IReadOnlyDictionary<string, int> BlockForms = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["COAL"] = 9, ["COPPER_INGOT"] = 9, ["IRON_INGOT"] = 9, ["GOLD_INGOT"] = 9, ["DIAMOND"] = 9, ["EMERALD"] = 9, ["REDSTONE"] = 9, ["INK_SACK:4"] = 9,
        ["SLIME_BALL"] = 9, ["MELON"] = 9, ["RED_MUSHROOM"] = 9, ["BROWN_MUSHROOM"] = 9, ["ICE"] = 9,
        ["SNOW_BALL"] = 4, ["CLAY_BALL"] = 4, ["QUARTZ"] = 4, ["GLOWSTONE_DUST"] = 4,
    };

    private static readonly Dictionary<string, MinionFuelEffect> FuelByTag = Fuels.ToDictionary(f => f.Tag, StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, MinionUpgradeEffect> UpgradeByTag = Upgrades.ToDictionary(u => u.Tag, StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, MinionShippingEffect> HopperByTag = Hoppers.ToDictionary(h => h.Tag, StringComparer.OrdinalIgnoreCase);

    /// <summary>Inferno setups need fuel costs and island bonuses the price evaluator cannot verify.</summary>
    public static bool IsInfernoFuel(string? tag) => tag != null && tag.StartsWith("INFERNO_", StringComparison.OrdinalIgnoreCase);

    public static MinionFuelEffect? Fuel(string? tag) => tag != null && FuelByTag.TryGetValue(tag, out var fuel) ? fuel : null;

    public static MinionUpgradeEffect? Upgrade(string? tag) => tag != null && UpgradeByTag.TryGetValue(tag, out var upgrade) ? upgrade : null;

    public static MinionShippingEffect? Hopper(string? tag) => tag != null && HopperByTag.TryGetValue(tag, out var hopper) ? hopper : null;

}
