using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace InventoryKamera
{
    /// <summary>A scan that was exported to the output folder.</summary>
    public sealed class SavedScan
    {
        internal SavedScan(DateTime savedAt, string inventoryPath, string achievementPath, bool partial, long size)
        {
            SavedAt = savedAt;
            InventoryPath = inventoryPath;
            AchievementPath = achievementPath;
            Partial = partial;
            Size = size;
        }

        /// <summary>When it was saved, as its file name says.</summary>
        public DateTime SavedAt { get; }

        /// <summary>The inventory export (GOOD). Null when the scan saved none.</summary>
        public string InventoryPath { get; }

        /// <summary>The file that holds the achievements. Null when the scan saved none.</summary>
        public string AchievementPath { get; }

        /// <summary>True when the achievement scan was stopped before its end.</summary>
        public bool Partial { get; }

        /// <summary>Bytes on disk, the files together.</summary>
        public long Size { get; }

        public string Folder => Path.GetDirectoryName(InventoryPath ?? AchievementPath);

        /// <summary>The file name a reader would know the scan by.</summary>
        public string Title => Path.GetFileName(InventoryPath ?? AchievementPath);

        /// <summary>What else was saved with the inventory file.</summary>
        public string SourceNote => InventoryPath != null && AchievementPath != null ? " + achievements" : null;

        public string Contents
        {
            get
            {
                if (InventoryPath == null) return "Achievements";
                if (AchievementPath == null) return "Inventory";
                return "Inventory + achievements";
            }
        }

        public override string ToString()
        {
            return SavedAt.ToString("g", CultureInfo.CurrentCulture) + "  " + Title;
        }

        public static string DescribeSize(long bytes)
        {
            if (bytes < 1024) return bytes.ToString("0", CultureInfo.InvariantCulture) + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024d).ToString("0.#", CultureInfo.InvariantCulture) + " KB";
            return (bytes / (1024d * 1024)).ToString("0.##", CultureInfo.InvariantCulture) + " MB";
        }
    }

    /// <summary>The scans saved in the output folder, as the Export command leaves them.</summary>
    public static class SavedScans
    {
        private const string ReportPrefix = "kamera_achievements_report_";
        private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

        // The names Good.WriteToJSON and AchievementExport.Write give their files. Of the four
        // achievement files, the report says the most; paimon.moe's is kept for older exports.
        private static readonly Regex InventoryName = new Regex(@"^genshinData_GOOD_(\d{4}_\d{2}_\d{2}_\d{2}_\d{2})\.json$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeouts.RegexTimeout);
        private static readonly Regex AchievementName = new Regex(@"^(kamera_achievements_report_|paimon-moe_achievements_)(\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2})(_partial)?(?:_\d+)?\.json$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeouts.RegexTimeout);

        /// <summary>
        /// The scans in the folder, the newest first: an empty list when there are none,
        /// or when there is no such folder.
        /// </summary>
        public static IList<SavedScan> List(string directory)
        {
            var scans = new List<SavedScan>();
            if (string.IsNullOrWhiteSpace(directory)) return scans;
            string full;
            List<string> files;
            try
            {
                full = Path.GetFullPath(directory);
                files = Directory.EnumerateFiles(full, "*.json").ToList();
            }
            catch (Exception)
            {
                // No such folder, or a drive that is not there.
                return scans;
            }

            var inventory = new List<SavedScan>();
            // Keyed by what follows the prefix, which is the same for the files of one export.
            var achievements = new Dictionary<string, SavedScan>(StringComparer.Ordinal);
            Collect(files, inventory, achievements);
            return Pair(inventory, achievements).OrderByDescending(s => s.SavedAt).ThenBy(s => s.Title, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Sorts the file names into the inventory exports and the achievement files of each export.
        private static void Collect(List<string> files, List<SavedScan> inventory, Dictionary<string, SavedScan> achievements)
        {
            foreach (string path in files)
            {
                string name = Path.GetFileName(path);
                Match match = InventoryName.Match(name);
                DateTime time;
                if (match.Success && TryTime(match.Groups[1].Value, "yyyy_MM_dd_HH_mm", out time))
                {
                    inventory.Add(new SavedScan(time, path, null, false, Length(path)));
                    continue;
                }
                match = AchievementName.Match(name);
                if (!match.Success || !TryTime(match.Groups[2].Value, "yyyy-MM-dd_HH-mm-ss", out time)) continue;
                bool report = match.Groups[1].Value.StartsWith("kamera", StringComparison.OrdinalIgnoreCase);
                string key = name.Substring(match.Groups[1].Value.Length);
                SavedScan known;
                if (!achievements.TryGetValue(key, out known) || report)
                    achievements[key] = new SavedScan(time, null, path, match.Groups[3].Success, Length(path));
            }
        }

        // The achievements are written a moment before the inventory, so files whose names
        // lie within a minute of each other are one scan.
        private static List<SavedScan> Pair(List<SavedScan> inventory, Dictionary<string, SavedScan> achievements)
        {
            var scans = new List<SavedScan>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (SavedScan scan in inventory.OrderBy(s => s.SavedAt))
            {
                SavedScan partner = Closest(scan, achievements, used);
                if (partner == null)
                {
                    scans.Add(scan);
                    continue;
                }
                used.Add(partner.AchievementPath);
                scans.Add(new SavedScan(scan.SavedAt, scan.InventoryPath, partner.AchievementPath, partner.Partial, scan.Size + partner.Size));
            }
            scans.AddRange(achievements.Values.Where(a => !used.Contains(a.AchievementPath)));
            return scans;
        }

        // The nearest achievement file still free, or null when none lies within a minute.
        private static SavedScan Closest(SavedScan scan, Dictionary<string, SavedScan> achievements, HashSet<string> used)
        {
            return achievements.Values
                .Where(a => !used.Contains(a.AchievementPath) && Math.Abs((a.SavedAt - scan.SavedAt).TotalSeconds) <= 60)
                .OrderBy(a => Math.Abs((a.SavedAt - scan.SavedAt).TotalSeconds))
                .FirstOrDefault();
        }

        /// <summary>
        /// Reads a saved scan back into lines for the window. Throws when a file cannot be read.
        /// </summary>
        public static ScanSnapshot Load(SavedScan scan)
        {
            var facts = new ScanFacts();
            if (scan.InventoryPath != null) ReadInventory(scan.InventoryPath, facts);
            if (scan.AchievementPath != null) ReadAchievements(scan.AchievementPath, scan.Partial, facts);
            return ScanSnapshot.FromFacts(facts, scan.SavedAt, scan.Title, scan.SourceNote);
        }

        private static void ReadInventory(string path, ScanFacts facts)
        {
            var good = ReadObject(path);
            if (!string.Equals((string)good["format"], "GOOD", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Path.GetFileName(path) + " is not a GOOD export.");

            var characters = new Dictionary<string, CharacterFacts>(StringComparer.OrdinalIgnoreCase);
            ReadCharacters(good["characters"], characters, facts);
            ReadWeapons(good["weapons"], characters, facts);
            ReadArtifacts(good["artifacts"], characters, facts);
            ReadMaterials(good["materials"], facts);
        }

        private static void ReadCharacters(JToken token, Dictionary<string, CharacterFacts> characters, ScanFacts facts)
        {
            foreach (JObject entry in Objects(token))
            {
                string key = Text(entry["key"]);
                if (string.IsNullOrWhiteSpace(key)) continue;
                var character = new CharacterFacts
                {
                    Key = key, Element = ElementOf(key), Level = Number(entry["level"]), Constellation = Number(entry["constellation"])
                };
                character.Ascended = AscensionMath.AscendedAt(character.Level, Number(entry["ascension"]), 100);
                JObject talents = entry["talent"] as JObject;
                character.Auto = Number(talents?["auto"]);
                character.Skill = Number(talents?["skill"]);
                character.Burst = Number(talents?["burst"]);
                characters[key] = character;
                facts.Characters.Add(character);
            }
        }

        private static void ReadWeapons(JToken token, Dictionary<string, CharacterFacts> characters, ScanFacts facts)
        {
            foreach (JObject entry in Objects(token))
            {
                var weapon = new WeaponFacts
                {
                    Key = Text(entry["key"]), Level = Number(entry["level"]), Refinement = Number(entry["refinement"]),
                    Lock = Flag(entry["lock"]), Equipped = Text(entry["location"]), Id = Number(entry["id"])
                };
                if (string.IsNullOrWhiteSpace(weapon.Key)) continue;
                weapon.Ascended = AscensionMath.AscendedAt(weapon.Level, Number(entry["ascension"]), 90);
                weapon.Ascension = Number(entry["ascension"]);
                if (weapon.Ascension <= 0) weapon.Ascension = AscensionMath.AscensionOf(weapon.Level, false, 90);
                // What a character wears is in the lists too, with the character as its location.
                CharacterFacts owner;
                if (!string.IsNullOrWhiteSpace(weapon.Equipped) && characters.TryGetValue(weapon.Equipped, out owner) && owner.Weapon == null)
                    owner.Weapon = weapon;
                facts.Weapons.Add(weapon);
            }
        }

        private static void ReadArtifacts(JToken token, Dictionary<string, CharacterFacts> characters, ScanFacts facts)
        {
            foreach (JObject entry in Objects(token))
            {
                var artifact = new ArtifactFacts
                {
                    SetKey = Text(entry["setKey"]), Slot = Text(entry["slotKey"]), Rarity = Number(entry["rarity"]),
                    MainStat = Text(entry["mainStatKey"]), Level = Number(entry["level"]), Equipped = Text(entry["location"]),
                    Lock = Flag(entry["lock"]), Id = Number(entry["id"]), SubStats = Stats(entry["substats"]),
                    Unactivated = Stats(entry["unactivatedSubstats"])
                };
                if (string.IsNullOrWhiteSpace(artifact.SetKey)) continue;
                facts.Artifacts.Add(artifact);
                CharacterFacts owner;
                if (string.IsNullOrWhiteSpace(artifact.Equipped) || !characters.TryGetValue(artifact.Equipped, out owner)) continue;
                if (!owner.Artifacts.Any(worn => string.Equals(worn.Slot, artifact.Slot, StringComparison.OrdinalIgnoreCase)))
                    owner.Artifacts.Add(artifact);
            }
        }

        // The export keeps one list for the materials and the development items together, so
        // they are shown together.
        private static void ReadMaterials(JToken token, ScanFacts facts)
        {
            var materials = token as JObject;
            if (materials == null) return;
            foreach (var property in materials.Properties())
            {
                if (string.IsNullOrWhiteSpace(property.Name)) continue;
                facts.Materials.Add(new Material(property.Name, Number(property.Value)));
            }
        }

        private static List<Artifact.SubStat> Stats(JToken array)
        {
            var stats = new List<Artifact.SubStat>();
            foreach (JObject entry in Objects(array))
            {
                string key = Text(entry["key"]);
                if (string.IsNullOrWhiteSpace(key)) continue;
                stats.Add(new Artifact.SubStat { Stat = key, Value = Amount(entry["value"]) });
            }
            return stats;
        }

        private static void ReadAchievements(string path, bool partial, ScanFacts facts)
        {
            var json = ReadObject(path);
            if (Path.GetFileName(path).StartsWith(ReportPrefix, StringComparison.OrdinalIgnoreCase))
                ReadReport(path, json, facts);
            else
                ReadByCategory(path, partial, json, facts);
            // The names come from the catalog, which is read from the lookup tables.
            try { facts.Catalog = AchievementCatalog.Load(); }
            catch (Exception ex) { Logger.Warn(ex, "The achievement catalog could not be loaded for a saved scan"); }
        }

        private static void ReadReport(string path, JObject json, ScanFacts facts)
        {
            facts.Achievements = json["scan"]?.ToObject<AchievementScanResult>();
            if (facts.Achievements == null) throw new InvalidDataException(Path.GetFileName(path) + " holds no scan.");
        }

        // paimon.moe's file lists each completed achievement under its category, and nothing else.
        private static void ReadByCategory(string path, bool partial, JObject json, ScanFacts facts)
        {
            var byCategory = json["achievement"] as JObject;
            if (byCategory == null) throw new InvalidDataException(Path.GetFileName(path) + " holds no achievements.");
            var result = new AchievementScanResult { Complete = !partial };
            foreach (var category in byCategory.Properties())
                foreach (JProperty achievement in category.Value.OfType<JProperty>())
                    if (achievement.Value.Type == JTokenType.Boolean && (bool)achievement.Value)
                        result.Completed[Number(achievement.Name)] = Number(category.Name);
            facts.Achievements = result;
        }

        // The element as the lookup tables name it. The Traveler is saved as "Traveler" plus it.
        private static string ElementOf(string key)
        {
            if (key.StartsWith("Traveler", StringComparison.OrdinalIgnoreCase) && key.Length > 8) return key.Substring(8).ToLowerInvariant();
            JObject entry;
            if (GenshinProcesor.Characters != null && GenshinProcesor.Characters.TryGetValue(key.ToLowerInvariant(), out entry) && entry != null)
            {
                string element = (string)(entry["Element"] as JArray)?.FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(element)) return element.ToLowerInvariant();
            }
            return null;
        }

        // The folder is the app's own, but any file can end up there: every value is read leniently.
        private static JObject ReadObject(string path)
        {
            using (var reader = new JsonTextReader(new StreamReader(path)) { MaxDepth = 64 })
                return JObject.Load(reader);
        }

        private static IEnumerable<JObject> Objects(JToken token)
        {
            var items = token as JArray;
            if (items != null) return items.OfType<JObject>();
            var one = token as JObject;
            return one == null ? Enumerable.Empty<JObject>() : new[] { one };
        }

        private static string Text(JToken token) => token == null || token.Type == JTokenType.Null ? null : (string)token;

        private static int Number(JToken token) => token == null || token.Type == JTokenType.Null ? 0 : (int)token;

        private static decimal Amount(JToken token) => token == null || token.Type == JTokenType.Null ? 0 : (decimal)token;

        private static bool Flag(JToken token) => token != null && token.Type != JTokenType.Null && (bool)token;

        private static bool TryTime(string text, string format, out DateTime time)
        {
            return DateTime.TryParseExact(text, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
        }

        private static long Length(string path)
        {
            try { return new FileInfo(path).Length; }
            catch (Exception) { return 0; }
        }
    }
}
