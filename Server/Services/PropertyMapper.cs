using System;
using System.Collections.Generic;
using System.Linq;
using Enchant = Coflnet.Sky.Core.Enchantment.EnchantmentType;

namespace Coflnet.Sky.Core;
/// <summary>
/// Maps properties to items to be able to get their cost
/// </summary>
public class PropertyMapper
{
    private const string UseCount = "use_count_the-count";
    private Dictionary<(string, string), (List<string> needed, string previousLevel)> propertyToItem = new()
        {
            { ("upgrade_level", "10"), (new(){"FIFTH_MASTER_STAR"}, "9")},
            { ("upgrade_level", "9"), (new(){"FOURTH_MASTER_STAR"}, "8")},
            { ("upgrade_level", "8"), (new(){"THIRD_MASTER_STAR"}, "7")},
            { ("upgrade_level", "7"), (new(){"SECOND_MASTER_STAR"}, "6")},
            { ("upgrade_level", "6"), (new(){"FIRST_MASTER_STAR"}, string.Empty)},
            { ("rarity_upgrades", "1"), (new(){"RECOMBOBULATOR_3000"}, string.Empty)},
            { ("ethermerge", "1"), (new(){"ETHERWARP_CONDUIT", "ETHERWARP_MERGER"}, string.Empty)},
            { ("artOfPeaceApplied", "1"), (new(){"THE_ART_OF_PEACE"}, string.Empty)},
            { ("art_of_war_count", "1"), (new(){"THE_ART_OF_WAR"}, string.Empty)},
            { ("divan_powder_coating", "1"), (["DIVAN_POWDER_COATING"], string.Empty)},
            { ("wood_singularity_count", "1"), (new(){"WOOD_SINGULARITY"}, string.Empty)},
            { ("jalapeno_count", "1"), (new(){"JALAPENO_BOOK"}, string.Empty) },
            { ("stats_book", "*"), (new(){"BOOK_OF_STATS"}, string.Empty) },
            { ("tuned_transmission", "*"), (new(){"TRANSMISSION_TUNER"}, UseCount) },
            { ("mana_disintegrator_count", "*"), (new(){"MANA_DISINTEGRATOR"}, UseCount) },
            { ("polarvoid", "*"), (new(){"POLARVOID_BOOK"}, UseCount) },
            { ("bookworm_books", "*"), (new(){"BOOKWORM_BOOK"}, UseCount) },
            {("hpc", "15"), (new(){"FUMING_POTATO_BOOK"}, "14") },
            {("hpc", "14"), (new(){"FUMING_POTATO_BOOK"}, "13") },
            {("hpc", "13"), (new(){"FUMING_POTATO_BOOK"}, "12") },
            {("hpc", "12"), (new(){"FUMING_POTATO_BOOK"}, "11") },
            {("hpc", "11"), (new(){"FUMING_POTATO_BOOK"}, "10") },
            {("hpc", "*"), (new(){"HOT_POTATO_BOOK"}, UseCount)},
            {("hotpc", "1"), (new(){"FUMING_POTATO_BOOK","FUMING_POTATO_BOOK","FUMING_POTATO_BOOK","FUMING_POTATO_BOOK"}, "0.1") },
            // 0 is > 10 (including one or more fummings)
            {("hotpc", "0.1"), (new(){"FUMING_POTATO_BOOK"}, "0")},
            {("hotpc", "0"), (new(){"HOT_POTATO_BOOK","HOT_POTATO_BOOK","HOT_POTATO_BOOK","HOT_POTATO_BOOK","HOT_POTATO_BOOK","HOT_POTATO_BOOK","HOT_POTATO_BOOK","HOT_POTATO_BOOK","HOT_POTATO_BOOK","HOT_POTATO_BOOK"}, String.Empty)},
            {("farming_for_dummies_count", "*"), (new(){"FARMING_FOR_DUMMIES"}, UseCount)}
        };
    private HashSet<string> ContainsItemId = new HashSet<string>(NBT.KeysWithItem)
    {
    };

    private string[] CrisonArmor = new string[] { "CRIMSON", "TERROR", "AURORA", "FERVOR", "HOLLOW" };

    public bool TryGetIngredients(string itemTag, string property, string value, string baseValue, out List<string> ingredients)
    {
        if (ContainsItemId.Contains(property) && value != string.Empty)
        {
            ingredients = new() { value.Trim('"') };
            return true;
        }
        if (property == "upgrade_level" && CrisonArmor.Contains(itemTag.Split("_").Reverse().Skip(1).FirstOrDefault("none")))
        {
            ingredients = [];
            return false;
        }
        if (property.StartsWith("RUNE_"))
        {
            // either exact level match for music rune from sniper, general match for the rune or unique rune prefix ommited when parsing
            ingredients = new() { $"{property}_{value}" };
            var level = int.Parse(value);
            var requiredCount = (int)Math.Pow(3.5, level - 1);
            if (new string[] { "RUNE_GOLDEN_CARPET", "RUNE_BARK_TUNES", "RUNE_MEOW_MUSIC", "RUNE_PRIMAL_FEAR", "RUNE_GRAND_FREEZING", "RUNE_SPELLBOUND", "RUNE_GRAND_SEARING" }.Contains(property))
                requiredCount = 1;
            ingredients.AddRange(Enumerable.Repeat(property, requiredCount));
            ingredients.AddRange(Enumerable.Repeat("UNIQUE_" + property, 1)); // unique runes from firesales always have level 3
            return true;
        }
        if (property == "ability_scroll")
        {
            ingredients = value.Split(' ', ',').Except(baseValue?.Split(' ') ?? new string[0]).ToList();
            return true;
        }
        if (property == "talisman_enrichment")
        {
            if (value == "yes") // set by sniper to group "any", returning highest volume enrichment
                ingredients = new() { "TALISMAN_ENRICHMENT_FEROCITY" };
            else if (string.IsNullOrEmpty(baseValue))
                ingredients = new() { "TALISMAN_ENRICHMENT_" + value.ToUpper() };
            else
                // was swapped
                ingredients = new() { "TALISMAN_ENRICHMENT_SWAPPER" };
            return true;
        }
        if (propertyToItem.TryGetValue((property, value), out var result))
        {
            ingredients = MapIngredients(itemTag, property, value, baseValue, result);
            return true;
        }

        if (propertyToItem.TryGetValue((property, "*"), out var singleItem) && string.IsNullOrEmpty(baseValue))
        {
            ingredients = new(singleItem.needed);
            if (int.TryParse(value, out var count) && count > 1 && singleItem.previousLevel == UseCount)
            {
                ingredients = new(Enumerable.Repeat(singleItem.needed, count).SelectMany(x => x));
                return true;
            }
            return true;
        }

        if (singleItem.previousLevel == UseCount)
        {
            int.TryParse(baseValue, out var baseCount);
            if (int.TryParse(value, out var count) && count - baseCount > 0)
            {
                ingredients = new(Enumerable.Repeat(singleItem.needed, count - baseCount).SelectMany(x => x));
                return true;
            }
        }
        if (!propertyToItem.TryGetValue((property, value), out result))
        {
            ingredients = null;
            return false;
        }
        ingredients = MapIngredients(itemTag, property, value, baseValue, result);
        return true;

        List<string> MapIngredients(string tag, string property, string value, string baseValue, (List<string> needed, string previousLevel) result)
        {
            List<string> ingredients = new(result.needed);
            if (baseValue != string.Empty
                            && result.previousLevel != baseValue
                            && result.previousLevel != value // safeguard break recurision
                            && TryGetIngredients(tag, property, result.previousLevel, baseValue, out var previousLevelIngredients))
                ingredients.AddRange(previousLevelIngredients);
            return ingredients;
        }
    }

    public Dictionary<ItemReferences.Reforge, (string, int)> ReforgeCosts { get; set; } = new(){
            { ItemReferences.Reforge.ambered, ("AMBER_MATERIAL",300000)},
            { ItemReferences.Reforge.blessed, ("BLESSED_FRUIT",10000)},
            { ItemReferences.Reforge.bulky, ("BULKY_STONE",300000)},
            { ItemReferences.Reforge.waxed, ("BLAZE_WAX",150000)},
            { ItemReferences.Reforge.candied, ("CANDY_CORN",300000)},
            { ItemReferences.Reforge.submerged, ("DEEP_SEA_ORB",750000)},
            { ItemReferences.Reforge.fleet, ("DIAMONITE",250000)},
            { ItemReferences.Reforge.dirty, ("DIRT_BOTTLE",50000)},
            { ItemReferences.Reforge.Fabled, ("DRAGON_CLAW",1000000)},
            { ItemReferences.Reforge.Renowned, ("DRAGON_HORN",1000000)},
            { ItemReferences.Reforge.Spiked, ("DRAGON_SCALE",600000)},
            { ItemReferences.Reforge.Perfect, ("DIAMOND_ATOM",600000)},
            //{ ItemReferences.Reforge.hyper, ("ENDSTONE_GEODE",100000)},
            { ItemReferences.Reforge.coldfusion, ("ENTROPY_SUPPRESSOR",1000000)},
            { ItemReferences.Reforge.Giant, ("GIANT_TOOTH",1000000)},
            { ItemReferences.Reforge.bountiful, ("GOLDEN_BALL",300000)},
            { ItemReferences.Reforge.stiff, ("HARDENED_WOOD",75000)},
            { ItemReferences.Reforge.heated, ("HOT_STUFF",300000)},
            //{ ItemReferences.Reforge.Jerry, ("JERRY_STONE",0)},
            { ItemReferences.Reforge.jaded, ("JADERALD",300000)},
            //{ ItemReferences.Reforge.Chomp, ("KUUDRA_MANDIBLE",300000)},
            { ItemReferences.Reforge.Magnetic, ("LAPIS_CRYSTAL",5000)},
            { ItemReferences.Reforge.Silky, ("LUXURIOUS_SPOOL",5000)},
            { ItemReferences.Reforge.lucky, ("LUCKY_DICE",300000)},
            { ItemReferences.Reforge.Gilded, ("MIDAS_JEWEL",5000000)},
            { ItemReferences.Reforge.fortified, ("METEOR_SHARD",150000)},
            { ItemReferences.Reforge.moil, ("MOIL_LOG",50000)},
            { ItemReferences.Reforge.cubic, ("MOLTEN_CUBE",75000)},
            { ItemReferences.Reforge.Necrotic, ("NECROMANCER_BROOCH",300000)},
            { ItemReferences.Reforge.fruitful, ("ONYX",2500)},
            { ItemReferences.Reforge.Precise, ("OPTICAL_LENS",600000)},
            { ItemReferences.Reforge.stellar, ("PETRIFIED_STARFALL",400000)},
            { ItemReferences.Reforge.ancient, ("PRECURSOR_GEAR",50000)},
            { ItemReferences.Reforge.undead, ("PREMIUM_FLESH",150000)},
            { ItemReferences.Reforge.mithraic, ("PURE_MITHRIL",250000)},
            { ItemReferences.Reforge.pitchin, ("PITCHIN_KOI",120000)},
            { ItemReferences.Reforge.Reinforced, ("RARE_DIAMOND",50000)},
            { ItemReferences.Reforge.ridiculous, ("RED_NOSE",150000)},
            { ItemReferences.Reforge.Loving, ("RED_SCARF",600000)},
            { ItemReferences.Reforge.Refined, ("REFINED_AMBER",10000)},
            { ItemReferences.Reforge.Auspicious, ("ROCK_GEMSTONE",300000)},
            { ItemReferences.Reforge.empowered, ("SADAN_BROOCH",1000000)},
            { ItemReferences.Reforge.Spiritual, ("SPIRIT_DECOY",1000000)},
            { ItemReferences.Reforge.suspicious, ("SUSPICIOUS_VIAL",1000000)},
            { ItemReferences.Reforge.strengthened, ("SEARING_STONE",150000)},
            { ItemReferences.Reforge.glistening, ("SHINY_PRISM",150000)}, // wrong in neu
            { ItemReferences.Reforge.toil, ("TOIL_LOG",10000)},
            { ItemReferences.Reforge.aote_stone, ("AOTE_STONE",5000000)},
            { ItemReferences.Reforge.withered, ("WITHER_BLOOD",50000)},
            { ItemReferences.Reforge.headstrong, ("SALMON_OPAL",250000)},
            { ItemReferences.Reforge.mossy, ("OVERGROWN_GRASS",300000)},
            { ItemReferences.Reforge.rooted, ("BURROWING_SPORES",300000)},
            { ItemReferences.Reforge.festive, ("FROZEN_BAUBLE", 400000)},
            { ItemReferences.Reforge.snowy, ("TERRY_SNOWGLOBE", 200000)},
            { ItemReferences.Reforge.chomp, ("KUUDRA_MANDIBLE", 300000)},
            { ItemReferences.Reforge.fanged, ("FULL_JAW_FANGING_KIT", 100000)},
            { ItemReferences.Reforge.blood_soaked, ("PRESUMED_GALLON_OF_RED_PAINT", 150000)},
            { ItemReferences.Reforge.Fang_tastic_chocolate_chip, ("CHOCOLATE_CHIP", 0)},
            { ItemReferences.Reforge.bubba_blister, ("BUBBA_BLISTER", 0)},
            { ItemReferences.Reforge.blood_shot, ("SHRIVELED_CORNEA", 1_000_000)},
        };

    public (string, int) GetReforgeCost(ItemReferences.Reforge reforge, Tier tier = Tier.LEGENDARY)
    {
        if (NeuReforgeLookup.TryGetValue(reforge, out var neucost))
            return (neucost.itemTag, neucost.Item1.GetValueOrDefault(tier));
        var cost = ReforgeCosts.GetValueOrDefault(reforge);
        if (cost == default)
            return (string.Empty, 0);
        if (tier > Tier.LEGENDARY)
            return (cost.Item1, cost.Item2 * 2);
        if (tier < Tier.LEGENDARY)
            return (cost.Item1, cost.Item2 / 2);
        return (cost.Item1, cost.Item2);
    }

    /// <summary>
    /// Stones added in SkyBlock 0.28 with a flat apply cost (same for every rarity, source: wiki infobox).
    /// Overwritten by <see cref="LoadNeuConstants"/> once the NEU repo contains them.
    /// </summary>
    public Dictionary<ItemReferences.Reforge, (Dictionary<Tier, int>, string itemTag)> NeuReforgeLookup = CreateFlatCostReforges();

    private static Dictionary<ItemReferences.Reforge, (Dictionary<Tier, int>, string itemTag)> CreateFlatCostReforges()
    {
        var flatCosts = new (ItemReferences.Reforge reforge, string tag, int cost)[]
        {
            (ItemReferences.Reforge.oxidizing, "OXIDIZING_SUBSTANCE", 25_000),
            (ItemReferences.Reforge.lively, "LIVING_ALLOY", 25_000),
            (ItemReferences.Reforge.slimy, "SLIMERALD", 25_000),
            (ItemReferences.Reforge.polished, "CROSSGUARD_POLISH", 100_000),
            (ItemReferences.Reforge.knowledgeable, "WATERMENS_ENCYCLOPEDIA", 100_000),
            (ItemReferences.Reforge.tangled, "GORDIAN_KNOT", 100_000),
            (ItemReferences.Reforge.slippery, "BLADE_OIL", 100_000),
            (ItemReferences.Reforge.marshy, "MARSHROOM", 25_000),
        };
        return flatCosts.ToDictionary(r => r.reforge,
            r => (Enum.GetValues<Tier>().Distinct().ToDictionary(t => t, _ => r.cost), r.tag));
    }

    public async System.Threading.Tasks.Task LoadNeuConstants()
    {
        var json = await System.IO.File.ReadAllTextAsync("NEU-REPO/constants/reforgestones.json");
        var reforgeCosts = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, ReforgeElement>>(json);
        foreach (var reforge in reforgeCosts)
        {
            var costs = new Dictionary<Tier, int>();
            foreach (var cost in reforge.Value.reforgeCosts)
            {
                var tier = Enum.Parse<Tier>(cost.Key.Replace(" ", "_"), true);
                costs.Add(tier, cost.Value);
            }
            if (!Enum.TryParse<ItemReferences.Reforge>(reforge.Value.internalName.Replace("-", "_"), true, out var reforgeEnum))
                if (!Enum.TryParse<ItemReferences.Reforge>(reforge.Value.reforgeName.Replace("-", "_").Replace("'", ""), true, out reforgeEnum))
                {
                    Console.WriteLine($"Could not parse reforge {reforge.Value.internalName} or {reforge.Value.reforgeName}");
                    continue;
                }
            NeuReforgeLookup[reforgeEnum] = (costs, reforge.Key);
        }
    }

    public class ReforgeElement
    {
        public string reforgeName;
        public string internalName;
        public Dictionary<string, int> reforgeCosts;
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="gem">The gem to investigate</param>
    /// <param name="flat">auction flat nbt data to search in</param>
    /// <returns></returns>
    public string GetCorrectGemType(KeyValuePair<string, string> gem, Dictionary<string, string> flat)
    {
        var type = gem.Key.Split("_")[0];
        if (type == "UNIVERSAL" || type == "COMBAT" || type == "DEFENSIVE"
            || type == "MINING" || type == "OFFENSIVE" || type == "CHISEL")
            type = flat.Where(f => f.Key == gem.Key + "_gem").FirstOrDefault().Value;
        if (type == "quality")
            type = flat.Where(f => f.Key.EndsWith("_gem")).FirstOrDefault().Value;
        return type;
    }

    public string GetItemKeyForGem(KeyValuePair<string, string> gem, Dictionary<string, string> flat)
    {
        var type = GetCorrectGemType(gem, flat);
        return $"{gem.Value}_{type}_GEM";
    }
    public enum Behaviour
    {
        Linear,
        Exp,
        Flag,
        Item // single item required
    }
    public class AttributeDef
    {
        public Behaviour Behaviour;
        public long Max;

        public AttributeDef(Behaviour behaviour, long max)
        {
            Behaviour = behaviour;
            Max = max;
        }
    }
    private Dictionary<(string item, string attr), AttributeDef> AttribDefinitions = new()
    {
        {(String.Empty, "exp"), new AttributeDef(Behaviour.Exp, 25353230)}
    };

    public bool TryGetDefinition(string item, string attr, out AttributeDef def)
    {
        if (AttribDefinitions.TryGetValue((item, attr), out def))
            return true;
        return AttribDefinitions.TryGetValue((String.Empty, attr), out def);
    }

    /// <summary>Returns the item needed to reach this enchantment level from the previous level, or null if unmapped.</summary>
    public static string EnchantUpgradeItem(Enchantment enchant) => (enchant.Type, enchant.Level) switch
    {
        (Enchant.efficiency, >= 6 and <= 10) => "SIL_EX", // https://hypixelskyblock.minecraft.wiki/w/Silex
        (Enchant.critical, 7) => "POINTY_EYE", // https://hypixelskyblock.minecraft.wiki/w/Pointy_Eye
        (Enchant.smite, 7) => "SEVERED_HAND", // https://hypixelskyblock.minecraft.wiki/w/Severed_Hand
        (Enchant.bane_of_arthropods, 7) => "ENSNARED_SNAIL", // https://hypixelskyblock.minecraft.wiki/w/Ensnared_Snail
        (Enchant.butcher, 7) => "NATURE_SPIRIT", // https://hypixelskyblock.minecraft.wiki/w/Nature_Spirit
        (Enchant.ender_slayer, 7) => "ENDSTONE_IDOL", // https://hypixelskyblock.minecraft.wiki/w/End_Stone_Idol
        (Enchant.venomous, 7) => "FATEFUL_STINGER", // https://hypixelskyblock.minecraft.wiki/w/Fateful_Stinger
        (Enchant.scavenger, 6) => "GOLDEN_BOUNTY", // https://hypixelskyblock.minecraft.wiki/w/Golden_Bounty
        (Enchant.pesterminator, 6) => "PESTHUNTING_GUIDE", // https://hypixelskyblock.minecraft.wiki/w/A_Beginner%27s_Guide_to_Pesthunting
        (Enchant.luck_of_the_sea, 7) => "GOLD_BOTTLE_CAP", // https://hypixelskyblock.minecraft.wiki/w/Gold_Bottle_Cap
        (Enchant.piscary, 7) => "TROUBLED_BUBBLE", // https://hypixelskyblock.minecraft.wiki/w/Troubled_Bubble
        (Enchant.frail, 7) => "SEVERED_PINCER", // https://hypixelskyblock.minecraft.wiki/w/Severed_Pincer
        (Enchant.spiked_hook, 7) => "OCTOPUS_TENDRIL", // https://hypixelskyblock.minecraft.wiki/w/Octopus_Tendril
        (Enchant.charm, 6) => "CHAIN_END_TIMES", // https://hypixelskyblock.minecraft.wiki/w/Chain_of_the_End_Times
        (Enchant.thorns, 4) => "PRICKLY_CREEPER", // https://hypixelskyblock.minecraft.wiki/w/Prickly_Creeper
        (Enchant.scuba, 6) => "VIBRANT_CORAL", // https://hypixelskyblock.minecraft.wiki/w/Vibrant_Coral
        (Enchant.forest_pledge, 6) => "WATER_HYACINTH", // https://hypixelskyblock.minecraft.wiki/w/Water_Hyacinth
        (Enchant.stealth, 6) => "DISTANT_ECHO", // https://hypixelskyblock.minecraft.wiki/w/Distant_Echo
        (Enchant.karma, 6) => "FORESTS_FAVOR", // https://hypixelskyblock.minecraft.wiki/w/Forest%27s_Favor
        // https://hypixelskyblock.minecraft.wiki/w/Turbo-Crop
        (_, 6) when enchant.Type.ToString().StartsWith("turbo_", StringComparison.Ordinal) => "TURBO_GOURD",
        (_, 7) when enchant.Type.ToString().StartsWith("turbo_", StringComparison.Ordinal) => "ENCHANTED_TURBO_GOURD",
        _ => null
    };

    internal static string EnchantBookPrefix(Enchant type) => type == Enchant.ultimate_duplex
        ? "ENCHANTMENT_ULTIMATE_REITERATE_"
        : $"ENCHANTMENT_{type.ToString().ToUpperInvariant()}_";

    public long EnchantValue(Enchantment enchant, Dictionary<string, string> flatNbt, Dictionary<string, double> bazaarPrices, string itemTag)
    {
        var prefix = EnchantBookPrefix(enchant.Type);
        var key = prefix + enchant.Level;
        var lvl1Key = prefix + "1";
        if (bazaarPrices.TryGetValue(key, out var matchingPrice) && matchingPrice > 0 && matchingPrice < 500_000_000
            && (!bazaarPrices.TryGetValue(lvl1Key, out var lvl1Price) || lvl1Price <= matchingPrice)
        )
            return (long)matchingPrice;
        if (EnchantUpgradeItem(enchant) is string endcap)
        {
            var price = bazaarPrices.GetValueOrDefault(endcap);
            if (!(price is > 0 and < 500_000_000))
                return -1;
            var previous = new Enchantment(enchant.Type, (byte)(enchant.Level - 1));
            // Count the upgrade alone when the previous book has no known price.
            var book = EnchantValue(previous, flatNbt, bazaarPrices, itemTag);
            return (long)price + Math.Max(0, book);
        }
        else
        {
            var lvl5Key = prefix + "5";
            if (enchant.Level > 7 && bazaarPrices.TryGetValue(lvl5Key, out var lvl5Price) && lvl5Price > 0)
            {
                // try to scale from lvl 5
                if (!Constants.EnchantToAttribute.TryGetValue(enchant.Type, out _))
                    return (long)(lvl5Price * Math.Pow(2, enchant.Level - 5));
            }
            // from lvl 1 ench
            if (bazaarPrices.TryGetValue(lvl1Key, out lvl1Price) && lvl1Price > 0)
            {
                if (Constants.EnchantToAttribute.TryGetValue(enchant.Type, out (string attrName, double factor, int max) attrData))
                {
                    if (itemTag == "FUNGI_CUTTER" && enchant.Type == Enchantment.EnchantmentType.cultivating) // worth more on fungi cutter
                        attrData.factor = 0.3;
                    if (flatNbt == null)
                        return (long)(lvl1Price + attrData.factor * attrData.max * enchant.Level / 10);
                    var stringValue = flatNbt.GetValueOrDefault(attrData.attrName) ?? "0";
                    return (long)(lvl1Price + Math.Min(float.Parse(stringValue), attrData.max) * attrData.factor);
                }
                else
                    return (long)(lvl1Price * Math.Pow(2, enchant.Level - 1));
            }
        }
        return -1;
    }

    private static HashSet<string> IgnoreWise10 = new(){
        "AMETHYST_GAUNTLET",
        "DEMONLORD_GAUNTLET",
        "ENDER_GAUNTLET",
        "GAUNTLET_OF_CONTAGION",
        "GEMSTONE_GAUNTLET",
        "GLOWSTONE_GAUNTLET",
        "MAGMA_LORD_GAUNTLET",
        "MITHRIL_GAUNTLET",
        "TITANIUM_GAUNTLET",
        "VANQUISHED_GLOWSTONE_GAUNTLET",
        "AMBER_POLISHED_DRILL_ENGINE",
        "DIVAN_DRILL",
        "DRILL_ENGINE",
        "GEMSTONE_DRILL_1",
        "GEMSTONE_DRILL_2",
        "GEMSTONE_DRILL_3",
        "GEMSTONE_DRILL_4",
        "MITHRIL_DRILL_1",
        "MITHRIL_DRILL_2",
        "MITHRIL_DRILL_ENGINE",
        "RUBY_POLISHED_DRILL_ENGINE",
        "SAPPHIRE_POLISHED_DRILL_ENGINE",
        "TITANIUM_DRILL_1",
        "TITANIUM_DRILL_2",
        "TITANIUM_DRILL_3",
        "TITANIUM_DRILL_4",
        "TITANIUM_DRILL_ENGINE"
    };

    private static HashSet<string> DivanPieces = new() {
        "DIVAN_ALLOY",
        "DIVAN_BOOTS",
        "DIVAN_CHESTPLATE",
        "DIVAN_DRILL",
        "DIVAN_FRAGMENT",
        "DIVAN_HELMET",
        "DIVAN_LEGGINGS",
        "DIVAN_PENDANT",
        "DIVAN_POWDER_COATING",
    };
    private static HashSet<string> Katana = new() {
        "ATOMSPLIT_KATANA",
        "VOIDEDGE_KATANA",
        "VOIDWALKER_KATANA",
        "VORPAL_KATANA"
    };
    private static HashSet<string> Promising = new() {
        "PROMISING_AXE",
        "PROMISING_HOE",
        "PROMISING_PICKAXE",
        "PROMISING_SPADE"
    };

    public IEnumerable<(Enchantment.EnchantmentType, int level)> IrrelevantOn(string itemTag)
    {
        if (itemTag == null)
            yield break;
        if (IgnoreWise10.Contains(itemTag))
            yield return (Enchantment.EnchantmentType.ultimate_wise, 10);
        if (DivanPieces.Contains(itemTag))
        {
            yield return (Enchantment.EnchantmentType.ultimate_legion, 10);
            yield return (Enchantment.EnchantmentType.ultimate_wisdom, 10);
        }
        if (!Katana.Contains(itemTag))
            yield return (Enchantment.EnchantmentType.ender_slayer, 6);
        if (itemTag == "STONK_PICKAXE")
            yield return (Enchantment.EnchantmentType.efficiency, 6);
        if (Promising.Contains(itemTag))
            yield return (Enchantment.EnchantmentType.efficiency, 10);
    }
}
