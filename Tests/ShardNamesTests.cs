using Coflnet.Sky.Core;
using NUnit.Framework;

namespace Tests;

public class ShardNamesTests
{
    [TestCase("Chocobun", "CHOCOBUN")]
    [TestCase("Flora", "FLORA")]
    [TestCase("Folf", "FOLF")]
    [TestCase("Packmaster", "PACKMASTER")]
    [TestCase("Packrat", "PACKRAT_SKULL")]
    public void MapsShardNameToTag(string name, string tag)
    {
        Assert.That(Constants.ShardNames[name], Is.EqualTo(tag));
    }
}
