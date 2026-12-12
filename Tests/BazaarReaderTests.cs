using System;
using System.Linq;
using Confluent.Kafka;
using dev;
using MessagePack;
using NUnit.Framework;

namespace Coflnet.Sky.Core.Tests;

public class BazaarReaderTests
{
    [TestCase(MessagePackCompression.None)]
    [TestCase(MessagePackCompression.Lz4BlockArray)]
    public void ReadsRetainedAndCompressedSnapshots(MessagePackCompression compression)
    {
        var item = new ProductInfo
        {
            ProductId = "ENCHANTED_OBSIDIAN",
            BuySummery = [new BuyOrder { Amount = 1234, Orders = 3, PricePerUnit = 16777217.1 }],
            SellSummary = [new SellOrder { Amount = 2345, Orders = 4, PricePerUnit = 245.1 }]
        };
        var snapshot = new BazaarPull { Products = Enumerable.Repeat(item, 100).ToList(), Timestamp = DateTime.UtcNow };
        var bytes = MessagePackSerializer.Serialize(snapshot, MessagePackSerializerOptions.Standard.WithCompression(compression));
        var restored = SerializerFactory.GetDeserializer<BazaarPull>().Deserialize(bytes, false, SerializationContext.Empty);
        Assert.That(MessagePackSerializer.Serialize(restored), Is.EqualTo(MessagePackSerializer.Serialize(snapshot)));
    }
}
