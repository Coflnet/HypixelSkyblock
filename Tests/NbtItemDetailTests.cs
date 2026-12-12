using System.Linq;
using Coflnet.Sky.Core;
using fNbt.Tags;
using NUnit.Framework;

namespace Tests;

public class NbtItemDetailTests
{
    [Test]
    public void ReadsByteAndIntEnchantmentLevels()
    {
        var enchantments = new NbtCompound("enchantments")
        {
            new NbtByte("sharpness", 5),
            new NbtInt("smite", 6)
        };
        var item = new NbtCompound
        {
            new NbtCompound("tag") { new NbtCompound("ExtraAttributes") { enchantments } }
        };

        var levels = NBT.Enchantments(item).ToDictionary(e => e.Type, e => e.Level);

        Assert.That(levels[Enchantment.EnchantmentType.sharpness], Is.EqualTo(5));
        Assert.That(levels[Enchantment.EnchantmentType.smite], Is.EqualTo(6));
    }

    [TestCase(null, "RUNE_")]
    [TestCase("blood", "RUNE_blood")]
    public void RuneIdHandlesEmptyRuneMap(string runeType, string expected)
    {
        var runes = new NbtCompound("runes");
        if (runeType != null)
            runes.Add(new NbtInt(runeType, 1));
        var extra = new NbtCompound("ExtraAttributes") { new NbtString("id", "RUNE"), runes };

        Assert.That(NBT.ItemIdFromExtra(extra), Is.EqualTo(expected));
    }
}
