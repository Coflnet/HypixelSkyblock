using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Coflnet.Sky.Core;
using NUnit.Framework;
using Enchant = Coflnet.Sky.Core.Enchantment.EnchantmentType;

namespace Tests;

public class MappingCenterTests
{
    [Test]
    public async Task HistoricalTurboSevenIncludesBothGourdsAndPreviousBook()
    {
        var date = new DateTime(2026, 12, 1);
        var prices = new Dictionary<string, long>
        {
            ["ENCHANTMENT_TURBO_ROSE_5"] = 100_000,
            ["TURBO_GOURD"] = 400_000,
            ["ENCHANTED_TURBO_GOURD"] = 1_600_000
        };
        var mapping = new MappingCenter(null, tag => Task.FromResult<Dictionary<DateTime, long>>(
            prices.TryGetValue(tag, out var price) ? new() { [date] = price } : new()));
        var auction = new SaveAuction
        {
            Tag = "ROSE_HOE",
            Enchantments = [new(Enchant.turbo_rose, 7)]
        };
        await mapping.SetIngredientsFor(auction.Tag, []);

        var columns = await mapping.GetColumnsForAuction(auction, date);

        Assert.That(columns, Does.Contain(("!enchturbo_rose:7", 2_100_000L)));
    }
}
