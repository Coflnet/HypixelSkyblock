using System.Linq;
using Coflnet.Sky.Core;
using NUnit.Framework;

namespace Tests;

public class PropertyMapperTests
{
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
