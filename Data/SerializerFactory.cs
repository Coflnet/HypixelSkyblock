using System;
using Confluent.Kafka;
using MessagePack;

namespace Coflnet.Sky.Core
{
    public class SerializerFactory
    {
        public static IDeserializer<T> GetDeserializer<T>()
        {
            return new MsgPackDeserializer<T>();
        }

        public static ISerializer<T> GetSerializer<T>()
        {
            if (typeof(T) == typeof(Ignore))
                return new IgnoreSerializer<T>();
            return new MsgPackSerializer<T>();
        }

        public class IgnoreSerializer<T> : ISerializer<T>
        {
            public byte[] Serialize(T data, SerializationContext context)
            {
                return Array.Empty<byte>();
            }
        }
    }

    public class MsgPackDeserializer<T> : IDeserializer<T>
    {
        // Compressed readers also accept the uncompressed snapshots retained in Kafka.
        private static readonly MessagePackSerializerOptions BazaarOptions = typeof(T) == typeof(dev.BazaarPull)
            ? MessagePackSerializerOptions.Standard.WithCompression(MessagePackCompression.Lz4BlockArray)
                .WithSecurity(MessagePackSecurity.UntrustedData.WithMaximumDecompressedSize(4 * 1024 * 1024))
            : null;

        public T Deserialize(ReadOnlySpan<byte> data, bool isNull, SerializationContext context)
        {
            return MessagePackSerializer.Deserialize<T>(data.ToArray(), BazaarOptions);
        }
    }

    public class MsgPackSerializer<T> : ISerializer<T>
    {
        public byte[] Serialize(T data, SerializationContext context)
        {
            return MessagePack.MessagePackSerializer.Serialize(data);
        }
    }
}