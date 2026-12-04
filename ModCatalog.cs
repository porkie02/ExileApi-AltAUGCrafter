using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ExileCore;
using ExileCore.PoEMemory.MemoryObjects;

namespace AltAugCrafter
{
    public class ModTier
    {
        public string Key;          // e.g. "IncreasedLife7" (== ItemMod.RawName)
        public string Name;         // affix name, e.g. "Rotund"
        public int MinLevel;        // required item level
        public string Ranges;       // e.g. "80-89"
        public int TierNumber;      // 1 = best
    }

    public class ModGroupEntry
    {
        public string Group;
        public bool IsPrefix;
        public string Label;
        public List<ModTier> Tiers = new List<ModTier>(); // sorted best -> worst
    }

    /// <summary>
    /// Builds the list of all item prefixes / suffixes from the game's Mods.dat in memory.
    /// Uses reflection for the record fields so it works with different ExileApi forks.
    /// </summary>
    public static class ModCatalog
    {
        private const BindingFlags Flags =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.IgnoreCase;

        public static List<ModGroupEntry> Build(GameController gc, Entity item, bool onlyRollable, out string error)
        {
            error = null;
            var result = new List<ModGroupEntry>();

            var modsDat = Get(gc.Files, "Mods");
            var records = AsEnumerable(Get(modsDat, "records", "Records", "DictionaryRecords"));
            if (records == null)
            {
                error = "Could not read Mods.dat from ExileApi (unknown field name in this version).";
                return result;
            }

            HashSet<string> itemTags = null;
            LastItemTags = "";
            if (onlyRollable && item != null)
                itemTags = GetItemTags(gc, item);

            var tiersByGroup = new Dictionary<(string, bool), List<ModTier>>();

            foreach (var raw in records)
            {
                var rec = raw is DictionaryEntry de ? de.Value : raw;
                if (rec == null) continue;

                var affix = Get(rec, "AffixType")?.ToString();
                bool isPrefix = affix == "Prefix";
                if (!isPrefix && affix != "Suffix") continue;

                var domain = Get(rec, "Domain")?.ToString();
                if (domain != null && domain != "Item" && domain != "1") continue;

                var key = Get(rec, "Key")?.ToString();
                var group = Get(rec, "Group")?.ToString();
                if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(group)) continue;

                if (!IsNaturalRoll(rec, key)) continue;
                if (itemTags != null && !CanSpawn(rec, itemTags)) continue;

                var tier = new ModTier
                {
                    Key = key,
                    Name = Get(rec, "UserFriendlyName", "Name")?.ToString() ?? "",
                    MinLevel = ToInt(Get(rec, "MinLevel", "Level")),
                    Ranges = FormatRanges(Get(rec, "StatRange", "StatRanges"))
                };

                var gk = (group, isPrefix);
                if (!tiersByGroup.TryGetValue(gk, out var list))
                    tiersByGroup[gk] = list = new List<ModTier>();
                if (list.All(t => t.Key != key)) list.Add(tier);

                // Remember stat names of one record per group for the label.
                if (!_groupStats.ContainsKey(gk))
                    _groupStats[gk] = FormatStatNames(Get(rec, "StatNames", "Stats"));
            }

            foreach (var kv in tiersByGroup)
            {
                var tiers = kv.Value.OrderByDescending(t => t.MinLevel).ThenByDescending(t => t.Key).ToList();
                for (int i = 0; i < tiers.Count; i++) tiers[i].TierNumber = i + 1;

                _groupStats.TryGetValue(kv.Key, out var stats);
                result.Add(new ModGroupEntry
                {
                    Group = kv.Key.Item1,
                    IsPrefix = kv.Key.Item2,
                    Tiers = tiers,
                    Label = string.IsNullOrEmpty(stats)
                        ? $"{kv.Key.Item1}  ({tiers.Count} tiers)"
                        : $"{kv.Key.Item1}  -  {stats}  ({tiers.Count} tiers)"
                });
            }

            if (result.Count == 0 && error == null)
                error = onlyRollable
                    ? "No mods found for this item base. Untick 'Only mods that can roll on the target item' to list everything."
                    : "No mods found.";

            return result.OrderBy(g => g.Group).ToList();
        }

        private static readonly Dictionary<(string, bool), string> _groupStats = new Dictionary<(string, bool), string>();

        // PoE spawn rule: the mod's spawn tags are checked in order and the first tag the item has
        // decides the weight; "default" is always last. ExileApi's dictionary doesn't reliably keep
        // that order, so: if any of the item's specific tags is listed, use the best of those weights;
        // otherwise fall back to the "default" weight.
        private static bool CanSpawn(object rec, HashSet<string> itemTags)
        {
            var chances = Get(rec, "TagChances", "SpawnWeights") as IDictionary;
            if (chances == null || chances.Count == 0) return true; // can't tell -> don't hide it

            int? specific = null, fallback = null;
            foreach (DictionaryEntry e in chances)
            {
                var tag = e.Key?.ToString();
                if (tag == null || !itemTags.Contains(tag)) continue;

                int w = ToInt(e.Value);
                if (tag.Equals("default", StringComparison.OrdinalIgnoreCase)) fallback = w;
                else specific = Math.Max(specific ?? 0, w);
            }

            if (specific.HasValue) return specific.Value > 0;
            return (fallback ?? 0) > 0;
        }

        public static string LastItemTags = "";

        // Mods that share a group with normal rolls but can't come from alts/augs.
        private static readonly System.Text.RegularExpressions.Regex SpecialKey =
            new System.Text.RegularExpressions.Regex(
                "^(Essence|Delve|Incursion|Master|Einhar|Synthesis|Synthesised|Veiled|Unveiled|Corrupted|" +
                "Harvest|Bestiary|Jun|Betrayal|Ritual|Expedition|Heist|Eldritch|Necropolis|Crafted|Abyss|Weapontree)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static readonly string[] InfluenceTags =
            { "shaper", "elder", "crusader", "eyrie", "basilisk", "adjudicator", "redeemer", "hunter", "warlord", "conqueror" };

        /// <summary>
        /// True for mods that can spawn naturally on a magic item without influence:
        /// at least one positive spawn weight on a non-influence tag, and not a special
        /// (essence / bench / delve / veiled ...) mod.
        /// </summary>
        private static bool IsNaturalRoll(object rec, string key)
        {
            if (SpecialKey.IsMatch(key)) return false;

            var chances = Get(rec, "TagChances", "SpawnWeights") as IDictionary;
            if (chances == null || chances.Count == 0) return true; // can't tell -> keep

            foreach (DictionaryEntry e in chances)
            {
                var tag = e.Key?.ToString() ?? "";
                if (ToInt(e.Value) <= 0) continue;
                if (InfluenceTags.Any(t => tag.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                return true;
            }
            return false;
        }

        private static HashSet<string> GetItemTags(GameController gc, Entity item)
        {
            var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "default" };
            try
            {
                var bit = Get(gc.Files, "BaseItemTypes");
                var translate = bit?.GetType().GetMethod("Translate", new[] { typeof(string) });
                var baseType = translate?.Invoke(bit, new object[] { item.Path });

                foreach (var name in new[] { "Tags", "MoreTagsFromPath" })
                    if (AsEnumerable(Get(baseType, name)) is IEnumerable list)
                        foreach (var t in list)
                            if (t != null) tags.Add(t.ToString());
            }
            catch { /* fall back to "default" only */ }
            LastItemTags = string.Join(", ", tags.OrderBy(t => t));
            return tags;
        }

        private static string FormatRanges(object ranges)
        {
            var parts = new List<string>();
            if (AsEnumerable(ranges) is IEnumerable list)
                foreach (var r in list)
                {
                    if (r == null) continue;
                    int min = ToInt(Get(r, "Min", "X")), max = ToInt(Get(r, "Max", "Y"));
                    if (min == 0 && max == 0) continue;
                    parts.Add(min == max ? $"{min}" : $"{min}-{max}");
                }
            return string.Join(", ", parts);
        }

        private static string FormatStatNames(object stats)
        {
            var parts = new List<string>();
            if (AsEnumerable(stats) is IEnumerable list)
                foreach (var s in list)
                {
                    var k = Get(s, "Key")?.ToString();
                    if (!string.IsNullOrEmpty(k)) parts.Add(k);
                }
            return string.Join(", ", parts);
        }

        private static IEnumerable AsEnumerable(object o)
        {
            if (o == null || o is string) return null;
            if (o is IDictionary d) return d.Values;
            return o as IEnumerable;
        }

        private static int ToInt(object o)
        {
            try { return o == null ? 0 : Convert.ToInt32(o); } catch { return 0; }
        }

        public static object Get(object o, params string[] names)
        {
            if (o == null) return null;
            var t = o.GetType();
            foreach (var n in names)
            {
                var p = t.GetProperty(n, Flags);
                if (p != null && p.GetIndexParameters().Length == 0)
                {
                    try { return p.GetValue(o); } catch { }
                }
                var f = t.GetField(n, Flags);
                if (f != null)
                {
                    try { return f.GetValue(o); } catch { }
                }
            }
            return null;
        }
    }
}
