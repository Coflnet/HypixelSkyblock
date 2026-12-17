using System;
using System.Collections.Concurrent;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Coflnet.Sky.Commands.MC;
using dev;
using fNbt;
using fNbt.Tags;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Coflnet.Sky.Core
{
    public interface INBT
    {
        short GetKeyId(string name);
        int GetValueId(short key, string value);
        NBTLookup[] CreateLookup(string auctionTag, Dictionary<string, object> data, List<KeyValuePair<string, object>> flatList = null);
        NBTLookup[] CreateLookup(SaveAuction auction);
        long GetItemIdForSkin(string name);
    }

    public partial class NBT : INBT
    {
        private ItemDetails itemDetails;

        public NBT(ItemDetails itemDetails)
        {
            this.itemDetails = itemDetails;
        }
        public bool CanWriteToDb { get; set; } = false;

        public static string SkullUrl(string data)
        {
            var f = File(Convert.FromBase64String(data));
            return SkullUrl(f);
        }



        private static string SkullUrl(NbtFile file)
        {
            return SkullUrl(file.RootTag.Get<NbtList>("i")
                    .Get<NbtCompound>(0));
        }

        public static string SkullUrl(NbtCompound root)
        {
            string base64 = null;
            try
            {
                base64 = root
                    .Get<NbtCompound>("tag")
                    ?.Get<NbtCompound>("SkullOwner")
                    ?.Get<NbtCompound>("Properties")
                    ?.Get<NbtList>("textures")
                    ?.Get<NbtCompound>(0)
                    ?.Get<NbtString>("Value")?.StringValue
                    ?? root.Get<NbtCompound>("components")
                    ?.Get<NbtCompound>("minecraft:profile")
                    ?.Get<NbtList>("properties")
                    ?.Get<NbtCompound>(0)
                    ?.Get<NbtString>("value")?.StringValue;

            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                ExpectedFailureLog.Shared.Log(ExpectedFailureLog.SkullUrl, e, () => Describe(root));
            }
            if (string.IsNullOrEmpty(base64))
                return null;

            //Console.WriteLine(base64);
            base64 = base64.Replace('-', '+');
            base64 = base64.Replace('_', '/');

            string json = null;
            try
            {
                json = Encoding.UTF8.GetString(Convert.FromBase64String(base64.Trim()));
            }
            catch (Exception)
            {
                // somethimes the "==" is missing idk why
                try
                {
                    json = Encoding.UTF8.GetString(Convert.FromBase64String(base64.Trim() + "="));
                }
                catch (Exception)
                {
                    ExpectedFailureLog.Shared.Log(ExpectedFailureLog.SkullUrl, () => "invalid base64 " + base64);

                    json = Encoding.UTF8.GetString(Convert.FromBase64String(base64.TrimEnd('=') + "=="));
                }
                ExpectedFailureLog.Shared.Log(ExpectedFailureLog.SkullUrl, () => "skull url json " + json);

                //return null;
            }

            dynamic result = JsonConvert.DeserializeObject(json);
            return result.textures.SKIN.url;
        }

        public static NbtCompound FillDetails(SaveAuction auction, string itemBytes, bool includeTier = false)
        {
            var raw = Convert.FromBase64String(itemBytes);
            // inflate and validate once, outside the try below: a limit breach must propagate and
            // must not be retried by the full-parse fallback
            var budget = new NbtReadBudget();
            using var payload = NbtDecompressor.Inflate(raw, NbtCompression.GZip, budget);
            NbtStructureValidator.Validate(payload.Span, budget);
            // Fast path: stream only the subtrees FillFromTag reads (id, Count, tag.ExtraAttributes,
            // tag.display.{Name,color,Lore?}, components.*), skipping Lore(when !tier)/SkullOwner/Damage/etc.
            // ~17% faster and ~2.3x less allocation vs a full fNbt parse (verified byte-identical over 15k
            // live auctions incl. NbtData.data, FlatenedNBT and GetLore of the return). Any parse surprise or
            // unusual layout falls back to the full parse below, so behaviour can never regress.
            // INVARIANT: the returned tree only contains Lore when includeTier==true; the only caller that reads
            // GetLore off the return (HotkeyCommand) always passes includeTier: true.
            NbtCompound f = null;
            try
            {
                f = ReadTrimmedItem(payload.Buffer, payload.Length, includeTier);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                ExpectedFailureLog.Shared.Log(ExpectedFailureLog.LeanParse, e, () => "falling back to full parse");
                f = null;
            }
            if (f == null)
            {
                var root = LoadValidated(payload).RootTag;
                f = root?.Get<NbtList>("i")?.Get<NbtCompound>(0) ?? root;
            }
            FillFromTag(auction, f, includeTier);
            return f;
        }

        // ---- lean streaming reader: materializes only the item subtrees FillFromTag consumes ----
        private enum LeanCtx { Item, Tag, Display, Components }

        /// <summary>
        /// Streams an <see cref="NbtReader"/> over the validated, uncompressed <paramref name="buf"/>, reconstructing a
        /// trimmed item compound containing exactly the tags <see cref="FillFromTag"/> reads. Returns null for
        /// unusual layouts (no "i" list) so the caller can full-parse for guaranteed parity.
        /// </summary>
        private static NbtCompound ReadTrimmedItem(byte[] buf, int len, bool tier)
        {
            // NbtReader reads byte-by-byte, so it streams over in-memory bytes instead of the GZipStream (~50% faster)
            using var dec = new MemoryStream(buf, 0, len, writable: false);
            var r = new NbtReader(dec, true);
            if (!r.ReadToFollowing()) return null;      // root compound (depth 1)
            if (!r.ReadToFollowing()) return null;      // first child of root
            if (r.TagName == "i" && r.TagType == NbtTagType.List)
            {
                if (!r.ReadToFollowing()) return null;  // first list element (item compound, depth 3)
                if (r.TagType != NbtTagType.Compound) return null;
                return ReadFiltered(r, LeanCtx.Item, tier);
            }
            return null; // unusual layout -> caller full-parses
        }

        // reader positioned ON a compound tag; returns a filtered clone, leaves reader past the subtree.
        private static NbtCompound ReadFiltered(NbtReader r, LeanCtx ctx, bool tier)
        {
            var outc = new NbtCompound(r.TagName ?? "");
            int baseDepth = r.Depth;
            if (!r.ReadToFollowing()) return outc; // enter first child
            while (r.Depth > baseDepth)
            {
                switch (LeanDecide(ctx, r.TagName, tier))
                {
                    case 0: r.ReadToNextSibling(); break;                        // skip this child + its subtree
                    case 1: LeanAddFull(r, outc); break;                          // clone whole subtree
                    case 2: outc.Add(ReadFiltered(r, LeanCtx.Tag, tier)); break;
                    case 3: outc.Add(ReadFiltered(r, LeanCtx.Display, tier)); break;
                    case 4: outc.Add(ReadFiltered(r, LeanCtx.Components, tier)); break;
                }
            }
            return outc;
        }

        // 0=skip 1=full-clone 2=recurse tag 3=recurse display 4=recurse components
        private static int LeanDecide(LeanCtx ctx, string n, bool tier)
        {
            switch (ctx)
            {
                case LeanCtx.Item:
                    if (n == "id" || n == "Count" || n == "count") return 1;
                    if (n == "tag") return 2;
                    if (n == "components") return 4;
                    return 0;
                case LeanCtx.Tag:
                    if (n == "ExtraAttributes") return 1;
                    if (n == "display") return 3;
                    return 0;
                case LeanCtx.Display:
                    if (n == "Name" || n == "color") return 1;
                    if (n == "Lore") return tier ? 1 : 0;
                    return 0;
                case LeanCtx.Components:
                    if (n == "minecraft:custom_data" || n == "minecraft:custom_name"
                        || n == "minecraft:dyed_color" || n == "bazaarutils:custom_size") return 1;
                    if (n == "minecraft:lore") return tier ? 1 : 0;
                    return 0;
            }
            return 0;
        }

        private static void LeanAddFull(NbtReader r, NbtCompound outc)
        {
            switch (r.TagType)
            {
                case NbtTagType.Compound: outc.Add(LeanCloneCompound(r)); break;
                case NbtTagType.List: outc.Add(LeanCloneList(r)); break;
                default: outc.Add(r.ReadAsTag()); break;
            }
        }
        private static NbtCompound LeanCloneCompound(NbtReader r)
        {
            var comp = new NbtCompound(r.TagName ?? "");
            int d = r.Depth;
            if (!r.ReadToFollowing()) return comp;
            while (r.Depth > d) LeanCloneChild(r, t => comp.Add(t));
            return comp;
        }
        private static NbtList LeanCloneList(NbtReader r)
        {
            // preserve element type so empty lists round-trip (fNbt rejects an empty Unknown-typed list)
            var list = new NbtList(r.TagName ?? "", r.ListType);
            int d = r.Depth;
            if (!r.ReadToFollowing()) return list;
            while (r.Depth > d) LeanCloneChild(r, t => { t.Name = null; list.Add(t); });
            return list;
        }
        private static void LeanCloneChild(NbtReader r, Action<NbtTag> add)
        {
            switch (r.TagType)
            {
                case NbtTagType.Compound: add(LeanCloneCompound(r)); break;
                case NbtTagType.List: add(LeanCloneList(r)); break;
                default: add(r.ReadAsTag()); break;
            }
        }

        public static void FillFromTag(SaveAuction auction, NbtCompound f, bool includeTier)
        {
            auction.Tag = ItemID(f).Truncate(40);

            auction.Enchantments = Enchantments(f);
            var name = GetName(f);
            if (string.IsNullOrEmpty(auction.Tag))
                TryAssignTagForBazaarBooks(auction, name, f);
            if (auction.Tag == "ENCHANTED_BOOK" && auction.Enchantments.Count == 1)
            {
                auction.Tag = "ENCHANTMENT_" + auction.Enchantments.First().Type.ToString().ToUpper() + '_' + auction.Enchantments.First().Level;
            }
            auction.AnvilUses = AnvilUses(f);
            auction.Count = Count(f);
            auction.ItemCreatedAt = GetDateTime(f);
            auction.Reforge = GetReforge(f);
            if (auction.Context == null)
                auction.Context = new();
            auction.Context["itemUuid"] = Uuid(f);
            if (includeTier)
            {
                foreach (var line in GetLore(f).Reverse())
                {
                    if (GetAndAssignTier(auction, line))
                        break;
                }
            }
            if (auction.Tier <= Tier.UNKNOWN)
                auction.Tier = TierFromNameColor(name);
            if (auction.Context != null)
                auction.Context["cname"] = name;
            if (auction.ItemName == null)
                auction.ItemName = name;
            if ((f?.TryGet<NbtTag>("id", out var result) ?? false) && (
                result.TagType == NbtTagType.Short && result.ShortValue >= 298 && result.ShortValue <= 301
                || result.TagType == NbtTagType.String && result.StringValue.StartsWith("minecraft:leather_")))
            {
                var intColor = GetColor(f);
                var extra = GetExtraTag(f);
                // to rrr:ggg:bbb
                if (!extra.Contains("color"))
                {
                    var converted = $"{intColor >> 16 & 0xFF}:{intColor >> 8 & 0xFF}:{intColor & 0xFF}";
                    extra.Add(new NbtString("color", converted));
                    extra.Add(new NbtByte("cc", 1)); // "copied color"
                }
            }
            // Build the reduced ExtraAttributes tree once, serialize it for NbtData, AND flatten it straight into
            // the auction here — skipping the serialize->reparse round-trip the FlatenedNBT getter would otherwise
            // do on first read (verified byte-identical over 10k+ live auctions; ~16% faster NBT path for readers).
            var reducedExtra = ExtraTree(f);
            auction.NbtData = new NbtData() { data = reducedExtra == null ? null : Bytes(reducedExtra) };
            if (reducedExtra != null)
            {
                try
                {
                    auction.SetFlattenedNbt(FlattenNbtData(NbtData.AsDictonary(reducedExtra)));
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    // leave _flatenedNBT unset so the getter falls back to the lazy reparse path
                    ExpectedFailureLog.Shared.Log(ExpectedFailureLog.Flatten, e, () => "eager flatten failed, falling back to lazy");
                }
            }
        }

        private static Tier TierFromNameColor(string name)
        {
            var stripped = name?.Replace("§f", "");
            if (stripped == null || stripped.Length < 2)
                return Tier.UNKNOWN;
            return stripped.Substring(0, 2) switch
            {
                "§c" => Tier.SPECIAL, // god potions don't have it in lore, also they start with two §f
                "§4" => Tier.ULTIMATE, // skins are sometimes missing the tag
                "§b" => Tier.DIVINE, // drills have issue to find tier (and the fact that tiers have been renamed)
                _ => Tier.UNKNOWN
            };
        }

        private static string Uuid(NbtCompound f)
        {
            var tag = GetExtraTag(f);
            if (tag == null)
                return null;
            if (!tag.Contains("uuid"))
                return null;
            return tag.Get<NbtString>("uuid").StringValue;
        }

        private static void TryAssignTagForBazaarBooks(SaveAuction auction, string name, NbtCompound f)
        {
            var mcId = f?.Get<NbtString>("id").StringValue;
            if (mcId != "minecraft:enchanted_book")
            {
                return;
            }
            if (name == null)
                return;
            if (name == "§9Stacking Enchants")
                return; // does not have a real enchantment
            if (name.StartsWith("§a§aBuy §e") || name.StartsWith("BUY_") || name.StartsWith("SELL_"))
                return;
            if (name == "§aEnchanted Book")
                return; // nothing to parse
            if (!string.IsNullOrEmpty(name))
            {
                try
                {
                    // try to get enchantment for bazaar
                    // first clear potential buy or sell order prefix
                    name = Regex.Replace(name, "§[0-9a-fklmnor]|SELL |BUY |'", "");
                    var lastSpace = name.LastIndexOf(' ');
                    if (lastSpace < 0)
                        return; // has no level
                    var levelString = name.Substring(lastSpace + 1).Split('-').First();
                    if (!int.TryParse(levelString, out int level))
                        if (lastSpace < 0)
                        {
                            level = 1;
                            lastSpace = name.Length + 2;
                        }
                        else if (Regex.IsMatch(levelString, @"[IVXLCDM]+$"))
                            level = Roman.From(levelString);
                        else
                            return; // not a number at the end must be some other book
                    var readname = name.Substring(0, lastSpace).Trim().Replace(' ', '_').Replace('-', '_');
                    var enchantName = RenameEnchant(readname);
                    if (!Enum.TryParse<Enchantment.EnchantmentType>(enchantName, true, out Enchantment.EnchantmentType enchant))
                        if (!Enum.TryParse<Enchantment.EnchantmentType>("ultimate_" + enchantName, true, out enchant))
                            ExpectedFailureLog.Shared.Log(ExpectedFailureLog.Book, () => "unknown enchant " + enchantName);
                    auction.Tag = "ENCHANTMENT_" + enchant.ToString().ToUpper() + '_' + level;
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    ExpectedFailureLog.Shared.Log(ExpectedFailureLog.Book, e, () => "parsing book " + Describe(f));
                }
            }
        }

        public static bool GetAndAssignTier(SaveAuction auction, string lastLine)
        {
            if (TryFindTierInString(lastLine, out Tier tier))
            {
                auction.Tier = tier;
                return true;
            }
            return false;
        }

        public static bool TryFindTierInString(string lastLine, out Tier tier)
        {
            tier = Tier.UNKNOWN;
            if (lastLine == null)
                return false;
            foreach (var item in TierNames)
            {
                if (lastLine.Contains(item.Key))
                {
                    tier = item.Value;
                    return true;
                }
            }
            return false;
        }

        static readonly ConcurrentBag<string> ValidKeys = new ConcurrentBag<string>()
        {
            "effect",
            "cake_owner",
            "dungeon_skill_req",
            "backpack_color",
            "potion",
            "potion_type",
            "party_hat_color",
            "initiator_player",
            "drill_part_engine",
            "drill_part_fuel_tank",
            "drill_part_upgrade_module",
            "captured_player",
            "potion_name",
            "dungeon_paper_id",
            "leaderboard_player",
            "event",
            "mob_id",
            "entity_required",
            // "last_potion_ingredient",
            "talisman_enrichment",
            "repelling_color",
            "fungi_cutter_mode",
            "builder's_wand_data",
            "jumbo_backpack_data",
            "greater_backpack_data",
            "medium_backpack_data",
            "large_backpack_data",
            "small_backpack_data",
            "spray",
            "new_year_cake_bag_data",

            "ability_scroll",
            "mixins",
            "UNIVERSAL_0",
            "UNIVERSAL_0_gem",
            "JADE_0",
            "JADE_1",
            "JADE_2",
            "TOPAZ_0",
            "AMBER_0",
            "AMBER_1",
            "AMBER_2",
            "RUBY_0",
            "AMETHYST_0",
            "AMETHYST_1",
            "AMETHYST_2",
            "SAPPHIRE_0",
            "JASPER_0",
            "RUBY_1",
            "RUBY_2",
            "RUBY_3",
            "RUBY_4",

            "COMBAT_0", // rarity of gem
            "COMBAT_0_gem", // type of gem
            "COMBAT_1", // rarity of gem
            "COMBAT_1_gem", // type of gem
            "DEFENSIVE_0", // rarity of gem
            "DEFENSIVE_0_gem", // type of gem
            "UNIVERSAL_0", // rarity of gem
            "UNIVERSAL_0_gem", // type of gem
            "MINING_0",
            "MINING_0_gem",
            "unlocked_slots",

            "hideRightClick" // looks like it is always false
        };

        static readonly HashSet<string> IgnoreIndexing = new()
        {
            "uniqueId", // unimportant id
            "noMove",
            "petSoulbound",
        };

        /// <summary>
        /// Gzipped inventory blobs, every value is unique so indexing them only bloats the value table
        /// </summary>
        static readonly HashSet<string> BlobKeys = new()
        {
            "builder's_wand_data",
            "builder's_ruler_data",
            "new_year_cake_bag_data",
            "frosty_the_snow_blaster_data",
            "frosty_the_snow_cannon_data",
            "greater_backpack_data",
            "jumbo_backpack_data",
            "large_backpack_data",
            "medium_backpack_data",
            "small_backpack_data",
        };

        internal static IEnumerable<KeyValuePair<string, object>> WithoutBlobKeys(IEnumerable<KeyValuePair<string, object>> flatList)
            => flatList.Where(attr => !BlobKeys.Contains(attr.Key));

        internal static readonly ConcurrentBag<string> KeysWithItem = new ConcurrentBag<string>()
        {
            "heldItem",
            "personal_compact_0",
            "personal_compact_1",
            "personal_compact_2",
            "personal_compact_3",
            "personal_compact_4",
            "personal_compact_5",
            "personal_compact_6",
            "personal_compact_7",
            "personal_compact_8",
            "personal_compact_9",
            "personal_compact_10",
            "personal_compact_11",
            "personal_compactor_0",
            "personal_compactor_1",
            "personal_compactor_2",
            "personal_compactor_3",
            "personal_compactor_4",
            "personal_compactor_5",
            "personal_compactor_6",
            "personal_deletor_0",
            "personal_deletor_1",
            "personal_deletor_2",
            "personal_deletor_3",
            "personal_deletor_4",
            "personal_deletor_5",
            "personal_deletor_6",
            "personal_deletor_7",
            "personal_deletor_8",
            "personal_deletor_9",
            "last_potion_ingredient",
            "power_ability_scroll",
            "skin",
            "dye_item",
            "drill_part_engine",
            "drill_part_fuel_tank",
            "drill_part_upgrade_module",
            "engine.id",
            "fuel_tank.id",
            "upgrade_module.id",
            "hook.part",
            "line.part",
            "sinker.part",
        };

        public NBTLookup[] CreateLookup(SaveAuction auction)
        {
            if (auction.NbtData == null)
                return Array.Empty<NBTLookup>();
            var data = auction.NbtData.Data;
            if (data == null || data.Keys.Count == 0)
                return Array.Empty<NBTLookup>();

            List<KeyValuePair<string, object>> flatList = FlattenNbtData(data);
            return CreateLookup(auction.Tag, data, flatList);
        }

        public NBTLookup[] CreateLookup(string auctionTag, Dictionary<string, object> data, List<KeyValuePair<string, object>> flatList = null)
        {
            var indexable = WithoutBlobKeys(flatList ?? FlattenNbtData(data));
            return indexable.Select(attr =>
            {
                var key = attr.Key;
                if (TryAs<short>(attr, out NBTLookup res))
                    return res;
                if (TryAs<int>(attr, out res))
                    return res;
                if (TryAs<byte>(attr, out res))
                    return res;
                if (TryAs<long>(attr, out res))
                    return res;
                if (TryAs<float>(attr, out res))
                    return res;
                if (TryAs<double>(attr, out res))
                    return res;

                if (key == "uid" || key == "uuid" || key == "heldItemUuid" || key.EndsWith(".uuid"))
                    return new NBTLookup(GetKeyId(key), UidToLong(attr));
                if (key == "spawnedFor" || key == "bossId")
                    return new NBTLookup(GetKeyId(key), UidToLong(attr));
                if ((key == "hideInfo" || key == "active") && !((bool)attr.Value))
                    return null; // always false
                if (key == "tier" || key == "type") // both already save on auctions table
                    return null;
                if (key == "skin" && data.ContainsKey("petInfo")) // pet skins are prefixed
                    return new NBTLookup(GetKeyId(key), GetItemIdForSkin(attr.Value as string));
                if (KeysWithItem.Contains(key))
                    return new NBTLookup(GetKeyId(key), itemDetails.GetItemIdForTag(attr.Value as string));
                if (ValidKeys.Contains(key))
                {
                    var keyId = GetKeyId(key);
                    if (!(attr.Value is string value))
                        value = JsonConvert.SerializeObject(attr.Value);
                    if (key == "cake_owner")
                        value = value.Replace("ዞ", "H"); // fix hypixel admin rank
                    return new NBTLookup(keyId, GetValueId(keyId, value));
                }
                if (key == "color")
                {
                    ColorFiller.Add(auctionTag, attr.Value as string);
                    return new NBTLookup(GetKeyId(key), GetColor(attr));
                }
                if (IgnoreIndexing.Contains(key))
                    return null;
                ExpectedFailureLog.Shared.Log(ExpectedFailureLog.UnknownId, () => $"{key} of type {attr.Value?.GetType().Name}");
                // just save it as strings

                var lookupKey = GetKeyId(key);
                return new NBTLookup(lookupKey, GetValueId(lookupKey, JsonConvert.SerializeObject(attr.Value)));
            }).Where(a => a != null).ToArray();
        }

        public long GetItemIdForSkin(string name)
        {
            var id = itemDetails.GetItemIdForTag("PET_SKIN_" + name, false);
            if (id == 0)
                id = itemDetails.GetItemIdForTag(name);
            return id;
        }

        public static bool IsPet(string tag)
        {
            return tag != null && tag.StartsWith("PET_") && !tag.StartsWith("PET_SKIN") && !tag.StartsWith("PET_ITEM") && tag != "PET_CAKE";
        }

        private static object FromJson(object requestObject)
        {
            switch (requestObject)
            {
                case JObject jObject: // objects become Dictionary<string,object>
                    return ((IEnumerable<KeyValuePair<string, JToken>>)jObject).ToDictionary(j => j.Key, j => FromJson(j.Value));
                case JArray jArray: // arrays become List<object>
                    return jArray.Select(FromJson).ToList();
                case JValue jValue: // values just become the value
                    return jValue.Value;
                default: // no special handling
                    return requestObject;
            }
        }


        public static Dictionary<string, object> FromDeserializedJson(Dictionary<string, object> requestObject)
        {
            return requestObject.ToDictionary(kv => kv.Key, kv => FromJson(kv.Value));
        }

        public static List<KeyValuePair<string, object>> FlattenNbtData(Dictionary<string, object> data)
        {
            Func<Dictionary<string, object>, IEnumerable<KeyValuePair<string, object>>> flatten = null;

            flatten = dict => dict.SelectMany(kv =>
            {
                if (kv.Value is Dictionary<string, object>)
                    return flatten((Dictionary<string, object>)kv.Value);
                if (kv.Value is Newtonsoft.Json.Linq.JObject obj)
                {
                    var res = new Dictionary<string, object>();
                    foreach (var item in obj)
                    {
                        res[item.Key] = item.Value;
                    }
                    return flatten(res);
                }
                return new List<KeyValuePair<string, object>>() { kv };
            });

            var allowance = new FlatTextAllowance();
            try
            {
                UnwrapList(data, "effects");
                UnwrapSouls(data, allowance);
                UnwarpStringArray(data, "ability_scroll", allowance);
                UnwarpStringArray(data, "mixins", allowance);
                UnwarpStringArray(data, "unlocked_slots", allowance);
                data.Remove("vinyls"); // keyed by random uuid, would create a new nbt key per vinyl
                UnwrapJson(data, "petInfo");
                if (data.ContainsKey("petInfo"))
                    if (data["petInfo"] is Dictionary<string, object> petInfo && petInfo.ContainsKey("extraData"))
                    {
                        var extra = AsStringDictionary(petInfo["extraData"]);
                        if (extra != null)
                        {
                            foreach (var item in extra)
                            {
                                if (TryToInt64(item.Value is JValue jv ? jv.Value : item.Value, out var number))
                                    data[item.Key] = number;
                            }
                        }
                        petInfo.Remove("extraData");
                    }
                UnwrapRodPart(data, "sinker");
                UnwrapRodPart(data, "line");
                UnwrapRodPart(data, "hook");
                DenestNestedIdentifiers(data, "fuel_tank");
                DenestNestedIdentifiers(data, "engine");
                DenestNestedIdentifiers(data, "upgrade_module");
                if (data.TryGetValue("gems", out object gems))
                {
                    var type = gems.GetType();
                    if (gems is not Dictionary<string, object> dict)
                    {
                        if (gems is JObject jObject)
                        {
                            dict = jObject.ToObject<Dictionary<string, object>>();
                        }
                        else
                            dict = new();
                    }

                    var keys = dict?.Keys;
                    if (keys != null)
                    {
                        foreach (var item in keys.ToList())
                        {
                            var m = MyRegex().Match(item);
                            if (!m.Success)
                                continue;
                            if (!int.TryParse(m.Groups[1].Value, out int idx) || idx < 0 || idx >= 20)
                                continue;

                                    var gemInfoObj = dict[item];
                                    if (gemInfoObj is string)
                                        continue;

                                    // gemInfo can be a JObject, a Dictionary<string, object> or a JValue.
                                    if (gemInfoObj is JObject gemJObject)
                                    {
                                        data[item] = gemJObject["quality"];
                                        data[item + ".uuid"] = gemJObject["uuid"];
                                        gemJObject.Remove("uuid");
                                    }
                                    else if (gemInfoObj is Dictionary<string, object> gemDict)
                                    {
                                        if (gemDict.TryGetValue("quality", out var q))
                                            data[item] = q;
                                        if (gemDict.TryGetValue("uuid", out var u))
                                        {
                                            data[item + ".uuid"] = u;
                                            gemDict.Remove("uuid");
                                        }
                                    }
                                    else
                                    {
                                        // unknown token type (e.g. JValue) - try to treat as simple value
                                        continue;
                                    }
                            dict.Remove(item);
                            if (gems is JObject ob)
                            {
                                ob.Remove(item);
                            }
                        }
                    }

                }
                if (data.TryGetValue("runes", out object runesObj) && runesObj is Dictionary<string, object> runes)
                {
                    foreach (var item in runes.Keys.ToList())
                    {
                        data["RUNE_" + item] = runes[item];
                        runes.Remove(item);
                    }
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                ExpectedFailureLog.Shared.Log(ExpectedFailureLog.Flatten, e, () => $"flattening nbt data with {data.Count} keys");
                throw;
            }

            var flatList = flatten(data).ToList();
            return flatList;
        }

        private static bool TryToInt64(object value, out long number)
        {
            number = 0;
            if (value == null)
                return false;
            try
            {
                number = Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
                return true;
            }
            catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException)
            {
                return false;
            }
        }

        private static void DenestNestedIdentifiers(Dictionary<string, object> data, string key)
        {
            if (!data.TryGetValue(key, out var nestedValue))
                return;

            if (nestedValue is Dictionary<string, object> dict)
            {
                DenestNestedIdentifierDictionary(data, key, dict);
                return;
            }

            if (nestedValue is JObject jObject)
            {
                foreach (var nestedKey in new[] { "id", "uuid" })
                {
                    if (!jObject.TryGetValue(nestedKey, out var token))
                        continue;

                    data[$"{key}.{nestedKey}"] = token;
                    jObject.Remove(nestedKey);
                }
            }
        }

        private static void DenestNestedIdentifierDictionary(Dictionary<string, object> data, string key, Dictionary<string, object> dict)
        {
            foreach (var nestedKey in new[] { "id", "uuid" })
            {
                if (!dict.TryGetValue(nestedKey, out var value))
                    continue;

                data[$"{key}.{nestedKey}"] = value;
                dict.Remove(nestedKey);
            }
        }

        private static void UnwrapRodPart(Dictionary<string, object> data, string part)
        {
            if (data.TryGetValue(part, out object sinker))
            {
                if (sinker is not Dictionary<string, object> dict)
                {
                    if (sinker is JObject jObject)
                    {
                        dict = jObject.ToObject<Dictionary<string, object>>();
                    }
                    else
                        dict = new();
                }
                if (dict.TryGetValue("uuid", out object uuid))
                {
                    data[part + ".uuid"] = uuid;
                    data[part + ".part"] = dict["part"];
                    data.Remove(part);
                }
            }
        }

        private static void UnwarpStringArray(Dictionary<string, object> data, string stringArrayKey, FlatTextAllowance allowance)
        {
            if (!data.TryGetValue(stringArrayKey, out object abilityScroll))
                return;
            if (abilityScroll is JArray jArray)
            {
                data[stringArrayKey] = String.Join(" ", jArray.Select(a => allowance.Text(a)));
            }
            else if (AsObjectList(abilityScroll) is List<object> scrollList)
            {
                var list = scrollList
                    .Select(o => allowance.Text(o))
                    .Select(s => s.Replace("TAG_String: ", "")
                    .Replace("\"", ""))
                    .OrderBy(a => a);
                data[stringArrayKey] = String.Join(" ", list);
            }
        }

        private static void UnwrapList(Dictionary<string, object> data, string name)
        {

            if (data.ContainsKey(name))
            {
                foreach (var item in AsObjectList(data[name]) ?? new List<object>())
                {
                    var kv = AsStringDictionary(item);
                    if (kv == null)
                        continue;
                    foreach (var keys in kv)
                    {
                        data[keys.Key] = keys.Value;
                    }
                }
                data.Remove(name);
            }
        }

        private static void UnwrapSouls(Dictionary<string, object> data, FlatTextAllowance allowance)
        {

            if (!data.ContainsKey("necromancer_souls"))
                return;

            foreach (var item in AsObjectList(data["necromancer_souls"]) ?? new List<object>())
            {
                var kv = AsStringDictionary(item);
                if (kv == null)
                    continue;
                foreach (var keys in kv)
                {
                    var soul = allowance.Text(keys.Value);
                    if (data.ContainsKey(soul))
                        data[soul] = Convert.ToInt32(data[soul]) + 1;
                    else
                        data[soul] = 1;
                }
            }
            data.Remove("necromancer_souls");

        }

        /// <summary>Longest petInfo json that is parsed into tokens, real ones are a few hundred characters.</summary>
        public const int MaxParsedPetInfoLength = 4096;

        private static void UnwrapJson(Dictionary<string, object> data, string key)
        {
            try
            {
                if (!data.TryGetValue(key, out var content) || content == null)
                    return;
                // content may already be a parsed dictionary (calling ToString() on it would yield
                // the type name, not json) or a json string that still needs deserializing
                Dictionary<string, object> innterData;
                if (content is string json)
                {
                    // parsed json becomes one JToken per value, long strings stay raw
                    if (json.Length > MaxParsedPetInfoLength)
                        return;
                    innterData = JsonConvert.DeserializeObject<Dictionary<string, object>>(json);
                }
                else
                    innterData = AsStringDictionary(content);
                if (innterData == null)
                    return;
                if (ReferenceEquals(innterData, content))
                    innterData = new Dictionary<string, object>(innterData);
                innterData.Remove("uuid");
                data[key] = innterData;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                ExpectedFailureLog.Shared.Log(ExpectedFailureLog.UnwrapJson, e, () => $"unwrapping {key} which is {data[key]?.GetType().Name}");
            }
        }

        /// <summary>
        /// Converts list-like values (List, object[], JArray, any non string IEnumerable) to a List&lt;object&gt;
        /// with nested containers normalized, null if the value is not list-like
        /// </summary>
        private static List<object> AsObjectList(object value)
        {
            switch (value)
            {
                case null:
                case string:
                case byte[]:
                case IDictionary:
                case JObject:
                    return null;
                case JArray jArray:
                    return jArray.Select(t => NormalizeNested(t is JValue jv ? jv.Value : t)).ToList();
                case JToken: // a single token (JValue) also implements IEnumerable, it is not a list
                    return null;
                case IEnumerable enumerable:
                    return enumerable.Cast<object>().Select(NormalizeNested).ToList();
                default:
                    return null;
            }
        }

        /// <summary>
        /// Converts dictionary-like values (IDictionary&lt;string,object&gt;, JObject, any IDictionary such as
        /// Dictionary&lt;object,object&gt; from messagepack) to a Dictionary&lt;string,object&gt;, null otherwise
        /// </summary>
        private static Dictionary<string, object> AsStringDictionary(object value)
        {
            switch (value)
            {
                case Dictionary<string, object> same:
                    return same;
                case IDictionary<string, object> generic:
                    return new Dictionary<string, object>(generic);
                case JObject jObject:
                    return jObject.ToObject<Dictionary<string, object>>();
                case IDictionary dictionary:
                    var result = new Dictionary<string, object>();
                    foreach (DictionaryEntry entry in dictionary)
                        result[entry.Key?.ToString() ?? ""] = NormalizeNested(entry.Value);
                    return result;
                default:
                    return null;
            }
        }

        private static object NormalizeNested(object value)
        {
            if (value is Dictionary<string, object> || value is JObject || value is JValue)
                return value;
            if (value is IDictionary || value is IDictionary<string, object>)
                return AsStringDictionary(value);
            return (value is string || value is byte[]) ? value : (object)AsObjectList(value) ?? value;
        }

        private bool TryAs<T>(KeyValuePair<string, object> attr, out NBTLookup value) where T : IComparable, IConvertible, IFormattable
        {
            value = null;
            if (!(attr.Value is T))
                return false;
            value = new NBTLookup(GetKeyId(attr.Key), Convert.ToInt64(attr.Value));
            return true;
        }

        public static long GetColor(KeyValuePair<string, object> attr)
        {
            var fullColor = (attr.Value as string);
            return GetColor(fullColor);
        }

        private const int MaxColorCacheSize = 50_000;
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> colorCache = new();

        /// <summary>
        /// Parses a colour string (r:g:b or numeric parts), memoised because the same few colours repeat heavily.
        /// </summary>
        public static long GetColor(string fullColor)
        {
            if (fullColor == null)
                return ParseColor(fullColor); // keeps the original NullReferenceException behaviour
            if (colorCache.TryGetValue(fullColor, out var cached))
                return cached;
            var result = ParseColor(fullColor);
            if (colorCache.Count >= MaxColorCacheSize)
                colorCache.Clear();
            colorCache[fullColor] = result;
            return result;
        }

        private static long ParseColor(string fullColor)
        {
            var parts = fullColor.Split(':');
            int result = 0;
            foreach (var item in parts)
            {
                if (!string.IsNullOrEmpty(item))
                    result += int.Parse(item);
                result = result << 8;
            }
            return result;
        }

        private static long UidToLong(KeyValuePair<string, object> attr)
        {
            var hexNum = attr.Value as string;
            return UidToLong(hexNum);
        }

        public static long UidToLong(string hexNum)
        {
            if (hexNum.Length > 16)
                hexNum = hexNum.Substring(24);
            try
            {
                return Convert.ToInt64(hexNum, 16);

            }
            catch (Exception)
            {
                throw new InvalidUuidException(hexNum);
            }
        }

        private static ConcurrentDictionary<string, short> Cache = new ConcurrentDictionary<string, short>();

        public short GetKeyId(string name)
        {
            return GetLookupKey(name);
        }
        public short GetLookupKey(string name)
        {
            lock (Cache)
            {
                if (Cache.Count == 0)
                    using (var context = new HypixelContext())
                    {
                        foreach (var item in context.NBTKeys)
                        {
                            Cache.TryAdd(item.Slug, item.Id);
                        }
                    }
            }
            if (Cache.TryGetValue(name, out short id))
                return id;

            return Cache.AddOrUpdate(name, k =>
            {
                using var context = new HypixelContext();
                id = context.NBTKeys.Where(k => k.Slug == name).Select(k => k.Id).FirstOrDefault();
                if (id != 0 || !CanWriteToDb)
                    return id;
                try
                {
                    var key = new NBTKey() { Slug = k };
                    context.NBTKeys.Add(key);
                    context.SaveChanges();
                    return key.Id;
                }
                catch (Exception e)
                {
                    Logger.Instance.Error(e, $"saving new nbtKey {Truncate(name)}");
                    return -1;
                }
            }, (K, v) => v);
        }
        private static ConcurrentDictionary<(short, string), int> ValueCache = new ConcurrentDictionary<(short, string), int>();
        private static readonly Dictionary<string, Tier> TierNames = new Dictionary<string, Tier>()
        {
            { "LEGENDARY", Tier.LEGENDARY },
            { "UNCOMMON", Tier.UNCOMMON },
            { "COMMON", Tier.COMMON },
            { "RARE", Tier.RARE },
            { "EPIC", Tier.EPIC },
            { "MYTHIC", Tier.MYTHIC },
            { "VERY SPECIAL", Tier.VERY_SPECIAL },
            { "SPECIAL", Tier.SPECIAL },
            { "UNKNOWN", Tier.UNKNOWN },
            { "DIVINE", Tier.DIVINE },
            { "ULTIMATE", Tier.ULTIMATE },
            { "SUPREME", Tier.DIVINE },
        };

        public NBT()
        {
        }

        public int GetValueId(short key, string value)
        {
            /*if (ValueCache.TryGetValue((key, value), out int id))
                return id;

            using (var context = new HypixelContext())
            {
                var item = context.NBTValues.Where(v => v.KeyId == key && v.Value == value).FirstOrDefault();
                if (item != null)
                    return item.Id;
            }*/

            return ValueCache.GetOrAdd((key, value), k =>
            {
                using var context = new HypixelContext();
                var id = context.NBTValues.Where(v => v.KeyId == key && v.Value == value).Select(v => v.Id).FirstOrDefault();
                if (id != 0 || !CanWriteToDb)
                    return id;
                try
                {
                    NBTValue key = AddNewValueToDb(k, context);
                    return key.Id;
                }
                catch (Exception e)
                {
                    Logger.Instance.Error(e, $"saving new nbtValue {Truncate(value)} for key {key}");
                    return -1;
                }
            });
        }

        protected virtual NBTValue AddNewValueToDb((short, string) k, HypixelContext context)
        {
            var key = new NBTValue() { Value = k.Item2, KeyId = k.Item1 };
            context.NBTValues.Add(key);
            context.SaveChanges();
            return key;
        }

        public static ItemReferences.Reforge GetReforge(NbtCompound f)
        {
            var extra = GetExtraTag(f);
            if (extra == null || !extra.TryGet<NbtString>("modifier", out NbtString modifier))
            {
                return 0;
            }
            if (Enum.TryParse(modifier.StringValue, true, out ItemReferences.Reforge reforge))
            {
                return reforge;
            }
            ExpectedFailureLog.Shared.Log(ExpectedFailureLog.Reforge, () => $"reforge {modifier.StringValue} not found");
            return ItemReferences.Reforge.Unknown;
        }

        public static IEnumerable<string> GetLore(NbtCompound rootTag)
        {
            var loreLines = rootTag
            ?.Get<NbtCompound>("tag")
            ?.Get<NbtCompound>("display")
            ?.Get<NbtList>("Lore")
            ?? rootTag?.Get<NbtCompound>("components")
            ?.Get<NbtList>("minecraft:lore");

            if (loreLines == null)
                yield break;

            foreach (var item in loreLines)
            {
                if (item.TagType == NbtTagType.String && item.StringValue.StartsWith("{\""))
                    if (item.StringValue.StartsWith("{\"extra\":[\""))
                        yield break;
                    else
                        yield return JsonConvert.DeserializeObject<TextLine>(item.StringValue).To1_08();
                else if (item.TagType == NbtTagType.Compound) // 1.21.5 format
                {
                    StringBuilder builder = ConvertTextCompound(item);
                    yield return builder.ToString();
                }
                else
                    yield return item.StringValue;
            }
        }

        private static StringBuilder ConvertTextCompound(NbtTag item)
        {
            var builder = new StringBuilder();
            if ((item as NbtCompound).TryGet<NbtString>("text", out NbtString text))
                builder.Append(text.StringValue);
            if ((item as NbtCompound).TryGet<NbtList>("extra", out NbtList extraList))
            {
                foreach (var extraItem in extraList)
                {
                    if (extraItem.TagType == NbtTagType.String)
                        builder.Append(extraItem.StringValue);
                    if (extraItem.TagType == NbtTagType.Compound && (extraItem as NbtCompound).TryGet<NbtString>("color", out NbtString color))
                        builder.Append(TextLine.GetColorCode(color.StringValue));
                    if (extraItem.TagType == NbtTagType.Compound && (extraItem as NbtCompound).TryGet<NbtByte>("bold", out NbtByte isBold) && isBold.ByteValue == 1)
                        builder.Append("§l");
                    if (extraItem.TagType == NbtTagType.Compound && (extraItem as NbtCompound).TryGet<NbtByte>("italic", out NbtByte isItalic) && isItalic.ByteValue == 1)
                        builder.Append("§o");
                    if (extraItem.TagType == NbtTagType.Compound && (extraItem as NbtCompound).TryGet<NbtByte>("underlined", out NbtByte isUnderlined) && isUnderlined.ByteValue == 1)
                        builder.Append("§n");
                    if (extraItem.TagType == NbtTagType.Compound && (extraItem as NbtCompound).TryGet<NbtByte>("strikethrough", out NbtByte isStrikethrough) && isStrikethrough.ByteValue == 1)
                        builder.Append("§m");
                    if (extraItem.TagType == NbtTagType.Compound && (extraItem as NbtCompound).TryGet<NbtByte>("obfuscated", out NbtByte isObfuscated) && isObfuscated.ByteValue == 1)
                        builder.Append("§k");
                    if (extraItem.TagType == NbtTagType.Compound && (extraItem as NbtCompound).TryGet<NbtString>("text", out NbtString extraText))
                        builder.Append(extraText.StringValue);
                }
            }

            return builder;
        }

        public static int? GetColor(NbtCompound compound)
        {
            return compound
                ?.Get<NbtCompound>("tag")
                ?.Get<NbtCompound>("display")
                ?.Get<NbtInt>("color")?.IntValue
                ?? compound
                ?.Get<NbtCompound>("components")
                ?.Get<NbtInt>("minecraft:dyed_color")?.IntValue;
        }
        public static string GetName(NbtCompound rootTag)
        {
            return rootTag
            ?.Get<NbtCompound>("tag")
            ?.Get<NbtCompound>("display")
            ?.Get<NbtString>("Name")
            ?.StringValue
            ?? Get121Name(rootTag);

            static string Get121Name(NbtCompound rootTag)
            {
                var components = rootTag.Get<NbtCompound>("components");
                if (components == null)
                    return null;
                if (components.TryGet("minecraft:custom_name", out var nameelem) && nameelem.TagType == NbtTagType.Compound)
                {
                    if (components.TryGet<NbtString>("bazaarutils:custom_size", out var bazaarUtils))
                        return "BazaarUtils " + bazaarUtils.StringValue; // bazaar utils does not have any json formatting 
                    return NBT.ConvertTextCompound(nameelem as NbtCompound).ToString();
                }
                if (!components.TryGet<NbtString>("minecraft:custom_name", out var nbtString))
                {
                    return null;
                }
                var value = nbtString.StringValue;
                if (value == null)
                    return null;
                if (value.StartsWith("{\"extra\":[\""))
                    return "";
                if (!value.StartsWith('{'))
                    return value; // assume its a litteral string
                try
                {
                    return JsonConvert.DeserializeObject<TextLine>(value).To1_08();
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    ExpectedFailureLog.Shared.Log(ExpectedFailureLog.ItemName, e, () => $"parsing name {value} in {Describe(rootTag)}");
                    return "!unavailable";
                }
            }
        }

        public static DateTime GetDateTime(NbtCompound file)
        {
            var extra = GetExtraTag(file);
            if (extra == null || !extra.TryGet("timestamp", out var timestamp))
            {
                return new DateTime();
            }

            if (timestamp is NbtString nbtString && DateTime.TryParseExact(
                    nbtString.StringValue,
                    new String[] { "M/d/yy h:mm tt", "M/d/yy h:mm" },
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime result))
            {
                return result;
            }
            else if (timestamp is NbtLong nbtLong)
            {
                return DateTimeOffset.FromUnixTimeMilliseconds(nbtLong.LongValue).DateTime;
            }

            return new DateTime();
        }

        public static byte AnvilUses(NbtCompound data)
        {
            var extra = GetExtraTag(data);
            if (extra == null || !extra.TryGet<NbtInt>("anvil_uses", out NbtInt anvilUses))
            {
                return 0;
            }

            return (byte)(anvilUses.IntValue < 100 ? anvilUses.IntValue : 100);
        }

        public static short HotPotatoCount(NbtCompound data)
        {
            var extra = GetExtraTag(data);
            if (!extra.TryGet<NbtCompound>("hot_potato_count", out NbtCompound hotPotatoCount))
            {
                return 0;
            }

            return hotPotatoCount.ShortValue;
        }

        public static int Count(NbtCompound rootTag)
        {
            return rootTag
                ?.Get<NbtByte>("Count")?.ByteValue
                ?? rootTag
                ?.Get<NbtInt>("count")?.IntValue ?? 0;
        }

        public static NbtCompound GetExtraTag(NbtCompound rootTag)
        {
            return rootTag
                ?.Get<NbtCompound>("tag")
                ?.Get<NbtCompound>("ExtraAttributes")
                ?? rootTag.Get<NbtCompound>("components")? // 1.21 position
                .Get<NbtCompound>("minecraft:custom_data");
        }

        public static Dictionary<string, byte> GetEnchants(NbtCompound data)
        {
            var extra = GetExtraTag(data);
            if (extra == null || !extra.TryGet<NbtCompound>("enchantments", out NbtCompound elements))
            {
                return null;
            }
            return elements.ToDictionary(e => e.Name, e => (byte)Math.Min(e.IntValue, 127));
        }

        /// <summary>
        /// Enchant keys that use the current in-game (display) name mapped back to the
        /// internal <see cref="Enchantment.EnchantmentType"/> enum name. Covers both raw NBT
        /// enchantment keys and display names parsed from bazaar book item names (lookups are
        /// case-insensitive).
        /// </summary>
        private static readonly Dictionary<string, string> RenamedEnchants = new(StringComparer.OrdinalIgnoreCase)
        {
            { "pyroclasm", "magmarizer" },
            { "Drain", "syphon" },
            { "Looting", "looting_new" },
            { "Woodsplitter", "arcane" },
            { "Gravity", "dragon_hunter" },
            { "Dragon_Tracer", "aiming" },
            { "Prismatic", "pristine" },
            { "Duplex", "ultimate_reiterate" },
            { "Bobbin'_Time", "ultimate_bobbin_time" },
            { "Strong_Vitality", "strong_mana" },
            { "Hardened_Vitality", "hardened_mana" },
            { "Vivacious_Vitality", "ferocious_mana" },
            { "Vampiric_Vitality", "mana_vampire" },
            { "Turbo_Cocoa", "TURBO_COCO" },
            { "Turbo_Cacti", "TURBO_CACTUS" },
        };

        /// <summary>
        /// Maps an enchantment key that uses the current in-game (display) name to the internal
        /// <see cref="Enchantment.EnchantmentType"/> enum name, or returns <paramref name="key"/>
        /// unchanged when no rename applies. Lookups are case-insensitive.
        /// </summary>
        public static string RenameEnchant(string key)
            => RenamedEnchants.TryGetValue(key, out var mapped) ? mapped : key;

        // A stored "looting" key identifies the legacy enchantment, unlike the menu label "Looting".
        public static string RenameNbtEnchant(string key) => key == "looting" ? key : RenameEnchant(key);

        [GeneratedRegex(@"^(.+?)\s+([IVXLC]+|[0-9]{1,2})$")]
        private static partial Regex EnchantNameAndLevel();

        /// <summary>Build a candidate product ID for an item search, subject to a catalog match.</summary>
        public static string GetEnchantTagCandidate(string term)
        {
            var match = EnchantNameAndLevel().Match(term?.Trim().ToUpperInvariant() ?? "");
            if (!match.Success)
                return null;
            var suffix = match.Groups[2].Value;
            var level = Roman.From(suffix);
            if (level <= 0 || (!char.IsDigit(suffix[0]) && Roman.To(level) != suffix))
                return null;
            var name = string.Join("_", match.Groups[1].Value.Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries));
            return name.Length == 0 ? null : $"ENCHANTMENT_{RenameEnchant(name).ToUpperInvariant()}_{level}";
        }

        /// <summary>
        /// Returns the display name for an internal enchantment key, applying current renames.
        /// </summary>
        public static string GetEnchantmentDisplayName(string key)
        {
            var renamed = RenamedEnchants.FirstOrDefault(pair =>
                pair.Value.Equals(key, StringComparison.OrdinalIgnoreCase)).Key;
            var displayKey = renamed ?? key;
            if (renamed == null
                && displayKey.StartsWith("ultimate_", StringComparison.OrdinalIgnoreCase)
                && !displayKey.Equals("ultimate_jerry", StringComparison.OrdinalIgnoreCase)
                && !displayKey.Equals("ultimate_wise", StringComparison.OrdinalIgnoreCase))
                displayKey = displayKey.Substring("ultimate_".Length);
            return ItemDetails.TagToName(displayKey.ToLower());
        }

        public static List<Enchantment> Enchantments(NbtCompound data)
        {
            var extra = GetExtraTag(data);
            if (extra == null || !extra.TryGet<NbtCompound>("enchantments", out NbtCompound elements))
            {
                return new List<Enchantment>();
            }

            var result = new List<Enchantment>();
            var unknown = new List<string>();
            var unknownCount = 0;

            foreach (var rawName in elements.Names)
            {
                var item = RenameNbtEnchant(rawName);
                if (!Enum.TryParse(item, true, out Enchantment.EnchantmentType type))
                {
                    if (Constants.AttributeKeys.Contains(item))
                    {
                        // skip attributes
                        continue;
                    }
                    if (!Enum.TryParse("ultimate_" + item, true, out type))
                    {
                        unknownCount++;
                        if (unknown.Count < MaxLoggedNames)
                            unknown.Add(Truncate(item, 40));
                    }
                }
                var level = elements[rawName].IntValue;
                result.Add(new Enchantment(type, (byte)level));
            }
            LogUnknownEnchantments(unknown, unknownCount, elements.Count);

            return result;
        }

        private static void LogUnknownEnchantments(List<string> firstNames, int unknownCount, int total)
        {
            if (unknownCount == 0)
                return;
            ExpectedFailureLog.Shared.Log(ExpectedFailureLog.Enchantment, () => $"did not find {unknownCount} of {total} enchantments, first: {string.Join(", ", firstNames)}");
        }

        private const int MaxLoggedNames = 5;
        private const int MaxLoggedChars = 100;

        private static string Truncate(string value, int max = MaxLoggedChars)
        {
            if (value == null || value.Length <= max)
                return value;
            return string.Concat(value.AsSpan(0, max), "...(", (value.Length - max).ToString(), " more chars)");
        }

        /// <summary>Short description of a tag for logs: name, type and entry count, never its content.</summary>
        private static string Describe(NbtTag tag)
        {
            if (tag == null)
                return "null";
            var count = tag is NbtCompound c ? c.Count : tag is NbtList l ? l.Count : -1;
            return $"{tag.TagType} '{Truncate(tag.Name, 40)}'{(count >= 0 ? $" with {count} entries" : "")}";
        }

        public static string ItemID(string input)
        {
            var f = File(Convert.FromBase64String(input));

            return ItemID(f.RootTag);
        }

        public static string ItemID(NbtCompound file)
        {
            var nbt = GetExtraTag(file);
            return ItemIdFromExtra(nbt);

        }

        public static string ItemIdFromExtra(NbtCompound nbt)
        {
            var id = nbt?.Get<NbtString>("id")?.StringValue;

            if (id == "PET")
            {
                id = GetPetId(nbt, id);
            }
            else if (id == "POTION")
            {
                if (nbt.TryGet<NbtString>("potion", out NbtString potionTag))
                    id += $"_{potionTag.StringValue}";

            }
            else if (id?.EndsWith("RUNE") ?? false)
            {
                var tag = nbt.Get<NbtCompound>("runes");
                var runeType = tag?.Tags?.FirstOrDefault()?.Name;
                id += $"_{runeType}";
            }
            else if (id == "ABICASE")
            {
                if (nbt.TryGet<NbtString>("model", out NbtString model))
                    id += $"_{model.StringValue}";
            }

            return id;
        }

        private static string GetPetId(NbtCompound nbt, string id)
        {
            try
            {
                if (nbt.TryGet("petInfo", out NbtTag petInfo) && petInfo.TagType == NbtTagType.String)
                {
                    PetInfo info = JsonConvert.DeserializeObject<PetInfo>(petInfo.StringValue);
                    var petType = info.Type;
                    id += $"_{petType}";
                    return id;
                }
                var compound = nbt.Get<NbtCompound>("petInfo");
                var type = compound.Get<NbtString>("type");
                id += $"_{type.StringValue}";
                ExpectedFailureLog.Shared.Log(ExpectedFailureLog.PetId, () => "pet type extracted " + type.StringValue);
                return id;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                ExpectedFailureLog.Shared.Log(ExpectedFailureLog.PetId, e, () => $"could not get itemId from nbt {Describe(nbt)} id {id}");
                return "PET_unkown";
            }
        }

        public static byte[] Extra(string input)
        {
            var f = File(Convert.FromBase64String(input));

            return Extra(f.RootTag);
        }

        public static NbtCompound GetReducedExtra(NbtCompound file)
        {
            var tag = GetExtraTag(file);
            if (tag == null)
                return null;

            tag.Remove("enchantments");
            tag.Remove("id");
            tag.Remove("originTag");

            if (tag.Contains("uuid"))
            {
                var uuid = tag.Get<NbtString>("uuid");
                tag.Add(new NbtString("uid", uuid.StringValue.Substring(24)));
            }

            return tag;

        }

        public static byte[] Extra(NbtCompound file)
        {
            var tag = ExtraTree(file);
            if (tag == null)
                return null;

            return Bytes(tag);
        }

        /// <summary>
        /// The reduced ExtraAttributes tree that <see cref="Extra"/> serializes. Exposed so callers that
        /// already hold the parsed tree can flatten it directly instead of serializing then re-parsing.
        /// Note: mutates <paramref name="file"/>'s ExtraAttributes subtree (same as the old Extra path did).
        /// </summary>
        public static NbtCompound ExtraTree(NbtCompound file)
        {
            var tag = GetReducedExtra(file);
            if (tag == null)
                return null;

            tag.Remove("modifier");
            tag.Remove("hotPotatoBonus");
            tag.Remove("originTag");
            tag.Remove("timestamp");
            tag.Remove("anvil_uses");

            if (tag.Contains("hot_potato_count"))
            {
                // rename to be smaler
                var count = tag.Get<NbtInt>("hot_potato_count");
                count.Name = "hpc";
            }

            tag.Name = "";

            return tag;
        }

        public static string Pretty(string input)
        {
            return File(Convert.FromBase64String(input)).ToString();
        }

        /// <summary>
        /// Decodes NBT with the per-payload limits of <see cref="NbtReadBudget"/>.
        /// Throws <see cref="CoflnetException"/> (nbt_too_large, invalid_nbt) for payloads that exceed them or are malformed.
        /// </summary>
        public static NbtFile File(byte[] input, NbtCompression compression = NbtCompression.GZip)
        {
            return File(input, new NbtReadBudget(), compression);
        }

        /// <summary>Decodes NBT and charges it to <paramref name="budget"/>, which can be shared across several decodes.</summary>
        public static NbtFile File(byte[] input, NbtReadBudget budget, NbtCompression compression = NbtCompression.GZip)
        {
            ArgumentNullException.ThrowIfNull(budget);
            if (input == null)
                return new NbtFile();
            using var payload = NbtDecompressor.Inflate(input, compression, budget);
            NbtStructureValidator.Validate(payload.Span, budget);
            return LoadValidated(payload);
        }

        private static NbtFile LoadValidated(NbtPayload payload)
        {
            var buffer = payload.Buffer;
            var length = payload.Length;
            var f = new NbtFile();
            try
            {
                f.LoadFromBuffer(buffer, 0, length, NbtCompression.None);
            }
            catch (Exception e) when (e is ArgumentException or NbtFormatException or EndOfStreamException)
            {
                // fNbt rejects what the structure check cannot see, e.g. duplicate keys in a compound
                ExpectedFailureLog.Shared.Log(ExpectedFailureLog.LeanParse, e, () => "fNbt rejected validated nbt");
                throw NbtReadBudget.Invalid();
            }
            return f;
        }

        public static byte[] Bytes(NbtFile file)
        {
            var outStream = new MemoryStream();
            file.SaveToStream(outStream, NbtCompression.None);
            return outStream.ToArray();
        }
        public static byte[] Bytes(NbtCompound root)
        {
            var file = new NbtFile(root);
            using var outStream = new MemoryStream();
            file.SaveToStream(outStream, NbtCompression.None);
            return outStream.ToArray();
        }

        [GeneratedRegex(@"_(\d{1,2})$")]
        private static partial Regex MyRegex();
    }

    public class TextElement
    {
        public string Text { get; set; }
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public string Color { get; set; }
    }
    public class TextLine
    {
        private static Dictionary<string, string> colorList;
        public static string GetColorCode(string color)
        {
            if (colorList.TryGetValue(color.ToLower(), out var code))
                return code;
            return String.Empty;
        }
        static TextLine()
        {
            colorList = typeof(McColorCodes)
              .GetFields(BindingFlags.Public | BindingFlags.Static)
              .Where(f => f.FieldType == typeof(string))
              .ToDictionary(f => f.Name.ToLower(),
                            f => (string)f.GetValue(null));
        }
        public List<TextElement> Extra { get; set; }

        public string To1_08()
        {
            if (Extra == null)
                return string.Empty;
            return string.Join("", Extra.Select(e => $"{(e.Bold ? McColorCodes.BOLD : String.Empty)}{(e.Italic ? McColorCodes.ITALIC : String.Empty)}{(e.Color != null && colorList.TryGetValue(e.Color, out var c) ? c : String.Empty)}{e.Text}"));
        }
    }
}
