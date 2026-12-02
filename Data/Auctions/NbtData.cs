using fNbt;
using fNbt.Tags;
using MessagePack;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;

namespace Coflnet.Sky.Core
{
    [MessagePackObject]
    public class NbtData
    {
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [IgnoreMember]
        [JsonIgnore]
        public int Id { get; set; }

        [Key(0)]
        [JsonIgnore]
        [System.ComponentModel.DataAnnotations.MaxLength(1000)]
        [System.Text.Json.Serialization.JsonIgnore]
        public byte[] data { get; set; }

        public void SetData(string data)
        {
            this.data = NBT.Extra(data);
        }

        public void SetData(NbtCompound data)
        {
            this.data = NBT.Extra(data);
        }

        public NbtFile Content()
        {
            return NBT.File(data, NbtCompression.None);
        }

        public NbtCompound Root()
        {
            return Content().RootTag;
        }

        [IgnoreMember]
        [NotMapped]
        public Dictionary<string, object> Data
        {
            get
            {
                return AsDictonary(Root());
            }
        }

        public static Dictionary<string, object> AsDictonary(NbtCompound top)
        {
            return AsDictonary(top, new NbtListTextAllowance());
        }

        private static Dictionary<string, object> AsDictonary(NbtCompound top, NbtListTextAllowance listText)
        {
            if(top == null)
                return null;
            var dict = new Dictionary<string, object>();
            foreach (var item in top)
            {
                switch (item.TagType)
                {
                    case NbtTagType.Byte:
                        dict.Add(item.Name, item.ByteValue);
                        break;
                    case NbtTagType.ByteArray:
                        dict.Add(item.Name, item.ByteArrayValue);
                        break;
                    case NbtTagType.Compound:
                        dict.Add(item.Name, AsDictonary(top.Get<NbtCompound>(item.Name), listText));
                        break;
                    case NbtTagType.Double:
                        dict.Add(item.Name, item.DoubleValue);
                        break;
                    case NbtTagType.Float:
                        dict.Add(item.Name, item.FloatValue);
                        break;
                    case NbtTagType.Int:
                        dict.Add(item.Name, item.IntValue);
                        break;
                    case NbtTagType.IntArray:
                        dict.Add(item.Name, item.IntArrayValue);
                        break;
                    case NbtTagType.Long:
                        dict.Add(item.Name, item.LongValue);
                        break;
                    case NbtTagType.Short:
                        dict.Add(item.Name, item.ShortValue);
                        break;
                    case NbtTagType.String:
                        dict.Add(item.Name, item.StringValue);
                        break;
                    case NbtTagType.List:
                        dict.Add(item.Name,top.Get<NbtList>(item.Name).Select<NbtTag,object>(i=> {
                            var child = i as NbtCompound;
                            if(child != null)
                                return AsDictonary(child, listText);
                            if(i is NbtString s)
                                return s.StringValue;
                            if(i is NbtList nested)
                                return listText.Text(nested);
                            // return default string representation
                            return i.ToString();
                        }).OrderBy(i=>i.ToString()).ToList());
                        break;
                    default:
                        dict.Add(item.Name, item.ToString());
                        break;
                }
            }
            return dict;// top.ToDictionary(e=>e.Name,e=>(int)e.TagType == 10 ? e.ToString() : e.StringValue);
        }

        public NbtData() { }

        public NbtData(string data)
        {
            SetData(data);
        }
        public NbtData(NbtCompound data)
        {
            SetData(data);
        }
    }

    /// <summary>
    /// Text of lists nested in lists. <see cref="NbtTag.ToString()"/> indents by nesting depth, so it is only used while the
    /// estimated indented text of all nested lists of one <see cref="NbtData.AsDictonary(NbtCompound)"/> call stays within
    /// <see cref="IndentedChars"/>, deeper or more nested lists print without indentation.
    /// </summary>
    internal sealed class NbtListTextAllowance
    {
        public const int IndentedChars = 2048;
        private const int LineOverhead = 40;
        private int remaining = IndentedChars;
        private readonly int indentLength = NbtTag.DefaultIndentString.Length;

        public string Text(NbtList list)
        {
            var cost = Estimate(list, 0, remaining);
            if (cost >= 0)
            {
                remaining -= cost;
                return list.ToString();
            }
            remaining = 0;
            return list.ToString("");
        }

        /// <summary>Upper estimate of the indented text, -1 as soon as it passes the limit.</summary>
        private int Estimate(NbtTag tag, int level, int limit)
        {
            var cost = 2 * level * indentLength + LineOverhead + (tag.Name?.Length ?? 0);
            if (tag is NbtString text)
                cost += text.Value.Length;
            if (cost > limit)
                return -1;
            if (tag is not (NbtList or NbtCompound))
                return cost;
            foreach (var child in (IEnumerable<NbtTag>)tag)
            {
                var childCost = Estimate(child, level + 1, limit - cost);
                if (childCost < 0)
                    return -1;
                cost += childCost;
            }
            return cost;
        }
    }
}
