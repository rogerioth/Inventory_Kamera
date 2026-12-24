using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace InventoryKamera
{
    /// <summary>What a line of the Scan Results window shows.</summary>
    public enum ResultKind
    {
        Group,
        Character,
        Weapon,
        Artifact,
        Material,
        DevelopmentItem,
        Achievement,
        Unresolved
    }

    /// <summary>
    /// One line of the Scan Results window. Lines are built in a single pass while no
    /// scan is running, because the scanner appends to its lists from worker threads.
    /// </summary>
    public sealed class ResultNode
    {
        private int recordCount = -1;

        internal ResultNode(ResultKind kind, string name, string meta, string search, IEnumerable<string> details = null,
            ResultMarks marks = null)
        {
            Kind = kind;
            Name = name ?? string.Empty;
            Meta = meta ?? string.Empty;
            Search = (search ?? string.Empty).ToLowerInvariant();
            Details = details == null ? new string[0] : details.ToArray();
            if (marks == null) marks = new ResultMarks();
            Counted = marks.Counted;
            Rarity = marks.Rarity;
            Element = marks.Element;
            Flagged = marks.Flagged;
            Collapsed = marks.Collapsed;
        }

        public ResultKind Kind { get; }

        /// <summary>Text on the left of the line.</summary>
        public string Name { get; }

        /// <summary>Muted facts on the right of the line. Leading ★ are drawn in the rarity colour.</summary>
        public string Meta { get; internal set; }

        /// <summary>Lower-cased text the filter is matched against.</summary>
        public string Search { get; }

        /// <summary>Label and value lines for the details pane.</summary>
        public IReadOnlyList<string> Details { get; }

        /// <summary>Counts as one record, rather than being a heading or a repeat of one shown elsewhere.</summary>
        public bool Counted { get; }

        public int Rarity { get; }

        public string Element { get; }

        /// <summary>True when the facts are a problem, such as a row the scanner could not read.</summary>
        public bool Flagged { get; }

        /// <summary>True when the line starts folded, although it has children.</summary>
        public bool Collapsed { get; }

        public List<ResultNode> Children { get; } = new List<ResultNode>();

        /// <summary>Records at or below this line.</summary>
        public int RecordCount
        {
            get
            {
                if (recordCount < 0)
                {
                    recordCount = Counted ? 1 : 0;
                    foreach (var child in Children) recordCount += child.RecordCount;
                }
                return recordCount;
            }
        }

        public bool IsGroup => Kind == ResultKind.Group;
    }

    /// <summary>
    /// The optional facts of a line, bundled because they go together. Leaving them out
    /// makes an ordinary line: counted, no rarity or element, not flagged, unfolded.
    /// </summary>
    internal sealed class ResultMarks
    {
        /// <summary>Counts as one record, rather than being a heading or a repeat of one shown elsewhere.</summary>
        public bool Counted { get; set; } = true;

        public int Rarity { get; set; }

        public string Element { get; set; }

        /// <summary>True when the facts are a problem, such as a row the scanner could not read.</summary>
        public bool Flagged { get; set; }

        /// <summary>True when the line starts folded, although it has children.</summary>
        public bool Collapsed { get; set; }
    }

    /// <summary>A line as shown under the current filter.</summary>
    public sealed class ResultView
    {
        internal ResultView(ResultNode node, string hit, int records, bool open, List<ResultView> children)
        {
            Node = node;
            Hit = hit;
            Records = records;
            Open = open;
            Children = children;
        }

        public ResultNode Node { get; }

        /// <summary>Filter term found in the name, or null.</summary>
        public string Hit { get; }

        /// <summary>Records shown at or below this line.</summary>
        public int Records { get; }

        /// <summary>True when a line below matched the filter, so this one should be unfolded.</summary>
        public bool Open { get; }

        public IList<ResultView> Children { get; }

        public bool IsExpandedByDefault => Open || (!Node.Collapsed && Children.Count > 0);
    }

    /// <summary>
    /// What the lines are made of. The scanner's own objects are put into it, and so is a
    /// saved export read back from disk: a file is then shown the way the scan in memory is.
    /// </summary>
    internal sealed class ScanFacts
    {
        public List<CharacterFacts> Characters { get; } = new List<CharacterFacts>();
        public List<WeaponFacts> Weapons { get; } = new List<WeaponFacts>();
        public List<ArtifactFacts> Artifacts { get; } = new List<ArtifactFacts>();
        public HashSet<Material> Materials { get; } = new HashSet<Material>();
        public HashSet<Material> DevMaterials { get; } = new HashSet<Material>();
        public AchievementScanResult Achievements { get; set; }
        public AchievementCatalog Catalog { get; set; }
        public List<ScanFailure> Failures { get; } = new List<ScanFailure>();
    }

    internal sealed class CharacterFacts
    {
        public string Key { get; set; }
        /// <summary>As the lookup tables name it, in lower case. Null when it was not recognized.</summary>
        public string Element { get; set; }
        public int Level { get; set; }
        public bool Ascended { get; set; }
        public int Constellation { get; set; }
        /// <summary>Talent levels; 0 where none was read.</summary>
        public int Auto { get; set; }
        public int Skill { get; set; }
        public int Burst { get; set; }
        public WeaponFacts Weapon { get; set; }
        /// <summary>The pieces worn, in slot order.</summary>
        public List<ArtifactFacts> Artifacts { get; } = new List<ArtifactFacts>();
    }

    internal sealed class WeaponFacts
    {
        public string Key { get; set; }
        public int Level { get; set; }
        public bool Ascended { get; set; }
        public int Ascension { get; set; }
        public int Refinement { get; set; }
        public bool Lock { get; set; }
        public string Equipped { get; set; }
        /// <summary>Zero when unknown: GOOD keeps no rarity for a weapon.</summary>
        public int Rarity { get; set; }
        public int Id { get; set; }
    }

    internal sealed class ArtifactFacts
    {
        public string SetKey { get; set; }
        public string Slot { get; set; }
        public int Rarity { get; set; }
        public string MainStat { get; set; }
        public int Level { get; set; }
        public List<Artifact.SubStat> SubStats { get; set; } = new List<Artifact.SubStat>();
        /// <summary>Slots Genshin 6.0 shows that are not live stats yet.</summary>
        public List<Artifact.SubStat> Unactivated { get; set; } = new List<Artifact.SubStat>();
        public string Equipped { get; set; }
        public bool Lock { get; set; }
        public int Id { get; set; }
    }

    /// <summary>
    /// Everything the Scan Results window lists: the scanned data at one moment, or a
    /// saved export read back.
    /// </summary>
    public sealed class ScanSnapshot
    {
        private static readonly string[] NoTerms = new string[0];

        // Said for a fact that could not be matched to the lookup tables.
        private const string NotRecognized = "not recognized";

        private ScanSnapshot(IList<ResultNode> roots, DateTime capturedAt, string note, string source, string sourceNote)
        {
            Roots = roots;
            CapturedAt = capturedAt;
            Note = note;
            Source = source;
            SourceNote = sourceNote;
            RecordCount = roots.Sum(root => root.RecordCount);
        }

        public IList<ResultNode> Roots { get; }

        public DateTime CapturedAt { get; }

        /// <summary>Records in the whole snapshot, whatever the filter shows.</summary>
        public int RecordCount { get; }

        /// <summary>Said in place of the list when there is nothing to show.</summary>
        public string Note { get; }

        /// <summary>The file a saved scan was read from. Null for the scan in memory.</summary>
        public string Source { get; }

        /// <summary>What else that file came with, such as "+ achievements".</summary>
        public string SourceNote { get; }

        public bool IsSaved => Source != null;

        public static ScanSnapshot Nothing(string note)
        {
            return new ScanSnapshot(new List<ResultNode>(), DateTime.Now, note, null, null);
        }

        /// <summary>
        /// Copies what was scanned into lines for the window. Call it only while no scan
        /// is running: the scanner's lists are not safe to read mid-scan.
        /// </summary>
        public static ScanSnapshot Capture(InventoryKamera data, DateTime capturedAt)
        {
            if (data == null) return new ScanSnapshot(new List<ResultNode>(), capturedAt, "Nothing has been scanned yet.", null, null);
            return FromFacts(FactsOf(data), capturedAt, null, null);
        }

        /// <summary>Makes the lines out of facts.</summary>
        internal static ScanSnapshot FromFacts(ScanFacts facts, DateTime capturedAt, string source, string sourceNote)
        {
            var roots = new List<ResultNode>();
            Add(roots, BuildCharacters(facts.Characters), "character", "characters");
            Add(roots, BuildWeapons(facts.Weapons), "weapon", "weapons");
            Add(roots, BuildArtifacts(facts.Artifacts), "artifact", "artifacts");
            Add(roots, BuildMaterials("Materials", "materials", facts.Materials, ResultKind.Material), "material", "materials");
            Add(roots, BuildMaterials("Character Development Items", "character development items dev items", facts.DevMaterials, ResultKind.DevelopmentItem), "item", "items");
            Add(roots, BuildAchievements(facts.Achievements, facts.Catalog), "achievement", "achievements");
            AddFailures(roots, facts.Failures);
            string note = null;
            if (roots.Count == 0) note = source == null ? "Nothing has been scanned yet." : "This saved scan holds no records.";
            return new ScanSnapshot(roots, capturedAt, note, source, sourceNote);
        }

        // The scanner's objects, put into what the lines are made of.
        private static ScanFacts FactsOf(InventoryKamera data)
        {
            var facts = new ScanFacts { Achievements = data.Achievements, Catalog = data.AchievementCatalog };
            facts.Failures.AddRange(data.ScanFailures);
            AddCharacters(facts, data.Characters);
            AddInventory(facts, data.Inventory);
            return facts;
        }

        // A part that failed is missing from the export. Its group says so first, on a flagged line.
        private static void AddFailures(List<ResultNode> roots, List<ScanFailure> failures)
        {
            foreach (var failure in failures)
            {
                ResultNode group = roots.FirstOrDefault(root => root.Name == failure.Part);
                if (group == null)
                {
                    group = new ResultNode(ResultKind.Group, failure.Part, "not scanned", failure.Part.ToLowerInvariant(),
                        marks: new ResultMarks { Counted = false });
                    roots.Insert(BeforeAchievements(roots), group);
                }
                group.Children.Insert(0, FailureNode(failure));
            }
        }

        private static int BeforeAchievements(List<ResultNode> roots)
        {
            int index = roots.FindIndex(root => root.Name == "Achievements");
            return index < 0 ? roots.Count : index;
        }

        private static ResultNode FailureNode(ScanFailure failure)
        {
            var details = new[]
            {
                "Part: " + failure.Part,
                "Problem: " + failure.Reason,
                "Effect: these items are missing from the export"
            };
            return new ResultNode(ResultKind.Unresolved, "Not scanned", null, failure.Part.ToLowerInvariant() + " not scanned failed error " + failure.Reason.ToLowerInvariant(),
                details, marks: new ResultMarks { Counted = false, Flagged = true });
        }

        private static void AddCharacters(ScanFacts facts, IEnumerable<Character> characters)
        {
            if (characters == null) return;
            foreach (var character in characters)
            {
                if (character == null) continue;
                facts.Characters.Add(Facts(character));
            }
        }

        // A talent the scanner could not read stays at zero.
        private static int Talent(Dictionary<string, int> talents, string key)
        {
            int level;
            return talents != null && talents.TryGetValue(key, out level) ? level : 0;
        }

        private static void AddInventory(ScanFacts facts, Inventory inventory)
        {
            if (inventory == null) return;
            if (inventory.Weapons != null) facts.Weapons.AddRange(inventory.Weapons.Where(w => w != null).Select(Facts));
            if (inventory.Artifacts != null) facts.Artifacts.AddRange(inventory.Artifacts.Where(a => a != null).Select(Facts));
            if (inventory.Materials != null) facts.Materials.UnionWith(inventory.Materials.Where(m => m.name != null));
            if (inventory.DevMaterials != null) facts.DevMaterials.UnionWith(inventory.DevMaterials.Where(m => m.name != null));
        }

        private static CharacterFacts Facts(Character character)
        {
            var entry = new CharacterFacts
            {
                Key = character.NameGOOD, Element = character.Element, Level = character.Level, Ascended = character.Ascended,
                Constellation = character.Constellation,
                Auto = Talent(character.Talents, "auto"), Skill = Talent(character.Talents, "skill"),
                Burst = Talent(character.Talents, "burst")
            };
            if (character.Weapon != null) entry.Weapon = Facts(character.Weapon);
            if (character.Artifacts != null)
                entry.Artifacts.AddRange(character.Artifacts.Values.Where(a => a != null)
                    .OrderBy(a => SlotIndex(a.GearSlot)).ThenBy(a => a.GearSlot, StringComparer.Ordinal).Select(Facts));
            return entry;
        }

        private static WeaponFacts Facts(Weapon weapon)
        {
            return new WeaponFacts
            {
                Key = weapon.Name, Level = weapon.Level, Ascended = weapon.Ascended, Ascension = weapon.AscensionLevel,
                Refinement = weapon.RefinementLevel, Lock = weapon.Lock, Equipped = weapon.EquippedCharacter,
                Rarity = Math.Max(weapon.Rarity, 0), Id = weapon.Id
            };
        }

        private static ArtifactFacts Facts(Artifact artifact)
        {
            return new ArtifactFacts
            {
                SetKey = artifact.SetName, Slot = artifact.GearSlot, Rarity = artifact.Rarity, MainStat = artifact.MainStat,
                Level = artifact.Level, SubStats = artifact.SubStats ?? new List<Artifact.SubStat>(),
                Unactivated = artifact.UnactivatedSubstats ?? new List<Artifact.SubStat>(),
                Equipped = artifact.EquippedCharacter, Lock = artifact.Lock, Id = artifact.Id
            };
        }

        private static void Add(List<ResultNode> roots, ResultNode node, string singular, string plural)
        {
            if (node == null || node.Children.Count == 0) return;
            int count = node.RecordCount;
            // Achievements say how many are complete, which says more than how many lines there are.
            if (string.IsNullOrEmpty(node.Meta))
                node.Meta = count.ToString("N0", CultureInfo.InvariantCulture) + " " + (count == 1 ? singular : plural);
            roots.Add(node);
        }

        public static string[] SplitTerms(string query)
        {
            // Searches are kept in lower case, so the terms are too.
            if (string.IsNullOrWhiteSpace(query)) return NoTerms;
            return query.ToLowerInvariant().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>
        /// Keeps the lines that match every term of the filter, together with the lines
        /// above them. A heading that matches itself is shown whole.
        /// </summary>
        public IList<ResultView> Select(string query, ISet<string> hiddenGroups)
        {
            string[] terms = SplitTerms(query);
            var views = new List<ResultView>();
            foreach (var root in Roots)
            {
                if (hiddenGroups != null && hiddenGroups.Contains(root.Name)) continue;
                var view = Select(root, terms);
                if (view != null) views.Add(view);
            }
            return views;
        }

        public static int CountRecords(IList<ResultView> views)
        {
            return views.Sum(view => view.Records);
        }

        private static ResultView Select(ResultNode node, string[] terms)
        {
            bool whole = terms.Length == 0 || terms.All(term => node.Search.IndexOf(term, StringComparison.Ordinal) >= 0);
            // A line the filter names is shown with everything below it.
            string[] inner = whole ? NoTerms : terms;
            var children = new List<ResultView>();
            // Shown only as a heading over matching lines, a record is not counted itself.
            int records = whole && node.Counted ? 1 : 0;
            bool open = false;
            foreach (var child in node.Children)
            {
                var view = Select(child, inner);
                if (view == null) continue;
                children.Add(view);
                records += view.Records;
                open |= view.Hit != null || view.Open;
            }
            // Nothing here and nothing below matched.
            if (!whole && children.Count == 0) return null;

            string hit = null;
            if (terms.Length != 0)
                hit = terms.FirstOrDefault(term => node.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
            return new ResultView(node, hit, records, open, children);
        }

        /// <summary>One line per record shown, for the clipboard or a spreadsheet.</summary>
        public static string ToDelimited(IList<ResultView> views, string separator, string group = null)
        {
            var text = new StringBuilder();
            AppendRows(text, views, separator, group);
            return text.ToString();
        }

        private static void AppendRows(StringBuilder text, IList<ResultView> views, string separator, string group)
        {
            foreach (var view in views)
            {
                var node = view.Node;
                string heading = node.IsGroup ? node.Name : group;
                if (!node.IsGroup)
                {
                    text.Append(node.Kind).Append(separator)
                        .Append(node.Name).Append(separator)
                        .Append(StarsToText(node.Meta)).Append(separator)
                        .Append(group).AppendLine();
                }
                AppendRows(text, view.Children, separator, heading);
            }
        }

        private static string StarsToText(string meta)
        {
            int stars = StarCount(meta);
            if (stars == 0) return meta;
            return stars + "-star" + meta.Substring(stars);
        }

        public static int StarCount(string text)
        {
            int count = 0;
            while (count < text.Length && text[count] == '★') count++;
            return count;
        }

        #region Building the lines

        private static ResultNode BuildCharacters(List<CharacterFacts> characters)
        {
            if (characters == null || characters.Count == 0) return null;
            var group = new ResultNode(ResultKind.Group, "Characters", null, "characters", marks: new ResultMarks { Counted = false });
            foreach (var character in characters.OrderBy(c => CharacterTitle(c.Key), StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.Key, StringComparer.Ordinal))
                group.Children.Add(CharacterNode(character));
            return group;
        }

        private static ResultNode CharacterNode(CharacterFacts character)
        {
            string name = CharacterTitle(character.Key);
            string element = string.IsNullOrWhiteSpace(character.Element) ? null : char.ToUpperInvariant(character.Element[0]) + character.Element.Substring(1);
            var meta = new StringBuilder("Lv. ").Append(character.Level).Append(" · C").Append(character.Constellation);
            string talents = Talents(character);
            if (talents != null) meta.Append(" · Talents ").Append(talents);
            var search = new StringBuilder(name).Append(' ').Append(element);
            var details = new List<string>
            {
                "Name: " + name,
                "Key: " + character.Key,
                "Element: " + (element ?? NotRecognized),
                "Level: " + character.Level + (character.Ascended ? " (ascended)" : string.Empty),
                "Ascension: " + AscensionMath.AscensionOf(character.Level, character.Ascended, maxLevel: 100),
                "Constellation: C" + character.Constellation,
                "Talents: " + (talents ?? NotRecognized) + "  (Normal Attack · Elemental Skill · Elemental Burst)",
                "Custom name: " + CustomName(character.Key)
            };

            // The details are copied when the line is made, so the equipment goes in first.
            var gear = new List<ResultNode>();
            if (character.Weapon != null)
            {
                gear.Add(WeaponNode(character.Weapon, false, false, name));
                details.Add("Weapon: " + WeaponLine(character.Weapon));
            }
            foreach (var artifact in character.Artifacts)
            {
                gear.Add(ArtifactNode(artifact, false, false, name));
                details.Add(SlotLabel(artifact.Slot) + ": " + ArtifactLine(artifact));
            }
            var node = new ResultNode(ResultKind.Character, name, meta.ToString(), search.ToString(), details, marks: new ResultMarks { Element = element });
            node.Children.AddRange(gear);
            return node;
        }

        // The Traveler is stored as "Traveler" plus the element that was scanned.
        private static string CharacterTitle(string key)
        {
            string name = key ?? string.Empty;
            if (name.Length > 8 && name.StartsWith("Traveler", StringComparison.OrdinalIgnoreCase))
            {
                string element;
                if (GenshinProcesor.Elements.TryGetValue(name.Substring(8).ToLowerInvariant(), out element)) return "Traveler (" + element + ")";
            }
            return Humanize(name);
        }

        private static string CustomName(string characterKey)
        {
            if (string.IsNullOrEmpty(characterKey) || GenshinProcesor.Characters == null) return "none";
            string key = characterKey.ToLowerInvariant();
            // Every element of the Traveler shares the one entry and the one custom name.
            if (key.StartsWith("traveler", StringComparison.Ordinal)) key = "traveler";
            JObject entry;
            if (!GenshinProcesor.Characters.TryGetValue(key, out entry) || entry == null) return "none";
            var custom = (string)entry["CustomName"];
            return string.IsNullOrWhiteSpace(custom) ? "none" : custom;
        }

        private static string Talents(CharacterFacts character)
        {
            var parts = new[] { character.Auto, character.Skill, character.Burst }.Where(level => level > 0)
                .Select(level => level.ToString(CultureInfo.InvariantCulture)).ToList();
            return parts.Count == 0 ? null : string.Join(" / ", parts);
        }

        private static ResultNode BuildWeapons(List<WeaponFacts> weapons)
        {
            if (weapons == null || weapons.Count == 0) return null;
            var group = new ResultNode(ResultKind.Group, "Weapons", null, "weapons", marks: new ResultMarks { Counted = false });
            foreach (var weapon in weapons.OrderBy(w => Humanize(w.Key), StringComparer.OrdinalIgnoreCase).ThenByDescending(w => w.Rarity).ThenByDescending(w => w.Level))
                group.Children.Add(WeaponNode(weapon, true, true));
            return group;
        }

        // context: the character a line sits under, so a filter on that character finds it.
        private static ResultNode WeaponNode(WeaponFacts weapon, bool owner, bool counted, string context = null)
        {
            string name = Humanize(weapon.Key);
            // The stars lead only when the rarity is known, as it is not in a saved export.
            var meta = new StringBuilder();
            if (weapon.Rarity > 0) meta.Append(Stars(weapon.Rarity)).Append(" · ");
            meta.Append("Lv. ").Append(weapon.Level);
            if (weapon.Refinement > 1 || weapon.Rarity > 2) meta.Append(" · R").Append(weapon.Refinement);
            if (owner && !string.IsNullOrWhiteSpace(weapon.Equipped)) meta.Append(" · ").Append(CharacterTitle(weapon.Equipped));
            if (weapon.Lock) meta.Append(" · locked");
            var search = new StringBuilder(name).Append(" level ").Append(weapon.Level);
            if (weapon.Rarity > 0) search.Append(' ').Append(weapon.Rarity).Append(" star");
            if (owner && !string.IsNullOrWhiteSpace(weapon.Equipped)) search.Append(' ').Append(CharacterTitle(weapon.Equipped));
            if (context != null) search.Append(' ').Append(context);
            var details = new List<string>
            {
                "Name: " + name,
                "Key: " + weapon.Key,
                "Rarity: " + RarityText(weapon.Rarity),
                "Level: " + weapon.Level + (weapon.Ascended ? " (ascended)" : string.Empty),
                "Ascension: " + weapon.Ascension,
                "Refinement: R" + weapon.Refinement,
                "Locked: " + YesNo(weapon.Lock),
                "Equipped by: " + (string.IsNullOrWhiteSpace(weapon.Equipped) ? "nobody" : CharacterTitle(weapon.Equipped))
            };
            return new ResultNode(ResultKind.Weapon, name, meta.ToString(), search.ToString(), details, new ResultMarks { Counted = counted, Rarity = weapon.Rarity });
        }

        private static string WeaponLine(WeaponFacts weapon)
        {
            return Humanize(weapon.Key) + " (" + (weapon.Rarity > 0 ? Stars(weapon.Rarity) + ", " : string.Empty) +
                "Lv. " + weapon.Level + ", R" + weapon.Refinement + ")";
        }

        private static ResultNode BuildArtifacts(List<ArtifactFacts> artifacts)
        {
            if (artifacts == null || artifacts.Count == 0) return null;
            var group = new ResultNode(ResultKind.Group, "Artifacts", null, "artifacts", marks: new ResultMarks { Counted = false });
            foreach (var set in artifacts.GroupBy(a => a.SetKey ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => SetName(g.Key), StringComparer.OrdinalIgnoreCase))
            {
                // A long list opens with its sets folded; a short one shows the pieces at once.
                var setNode = new ResultNode(ResultKind.Group, SetName(set.Key), null, SetName(set.Key) + " " + set.Key,
                    marks: new ResultMarks { Counted = false, Collapsed = artifacts.Count > 60 });
                foreach (var artifact in set.OrderBy(a => SlotIndex(a.Slot)).ThenByDescending(a => a.Level).ThenBy(a => a.Id))
                    setNode.Children.Add(ArtifactNode(artifact, true, true));
                group.Children.Add(setNode);
            }
            return group;
        }

        private static ResultNode ArtifactNode(ArtifactFacts artifact, bool owner, bool counted, string context = null)
        {
            string set = SetName(artifact.SetKey);
            string piece = PieceName(artifact.SetKey, artifact.Slot);
            string slot = SlotLabel(artifact.Slot);
            var meta = new StringBuilder();
            if (artifact.Rarity > 0) meta.Append(Stars(artifact.Rarity)).Append(" · ");
            meta.Append("Lv. ").Append(artifact.Level);
            if (!string.IsNullOrEmpty(slot)) meta.Append(" · ").Append(slot);
            if (owner && !string.IsNullOrWhiteSpace(artifact.Equipped)) meta.Append(" · ").Append(CharacterTitle(artifact.Equipped));
            if (artifact.Lock) meta.Append(" · locked");
            var search = new StringBuilder(piece).Append(' ').Append(set).Append(' ').Append(slot).Append(" level ").Append(artifact.Level);
            if (artifact.Rarity > 0) search.Append(' ').Append(artifact.Rarity).Append(" star");
            var details = new List<string>
            {
                "Set: " + set,
                "Piece: " + piece,
                "Slot: " + slot,
                "Rarity: " + RarityText(artifact.Rarity),
                "Level: " + artifact.Level,
                "Main stat: " + StatText(artifact.MainStat, null),
                "Substats: " + Substats(artifact),
                "Equipped by: " + (string.IsNullOrWhiteSpace(artifact.Equipped) ? "nobody" : CharacterTitle(artifact.Equipped)),
                "Locked: " + YesNo(artifact.Lock)
            };
            foreach (string stat in (artifact.SubStats ?? Enumerable.Empty<Artifact.SubStat>()).Where(s => !string.IsNullOrWhiteSpace(s.Stat))
                .Select(s => s.Stat))
                search.Append(' ').Append(StatLabel(stat)).Append(' ').Append(stat);
            if (owner && !string.IsNullOrWhiteSpace(artifact.Equipped)) search.Append(' ').Append(CharacterTitle(artifact.Equipped));
            if (context != null) search.Append(' ').Append(context);
            return new ResultNode(ResultKind.Artifact, piece, meta.ToString(), search.ToString(), details, new ResultMarks { Counted = counted, Rarity = artifact.Rarity });
        }

        private static string ArtifactLine(ArtifactFacts artifact)
        {
            return PieceName(artifact.SetKey, artifact.Slot) + " — " + SetName(artifact.SetKey) + " (" +
                (artifact.Rarity > 0 ? Stars(artifact.Rarity) + ", " : string.Empty) + "Lv. " + artifact.Level + ")";
        }

        private static string Substats(ArtifactFacts artifact)
        {
            var stats = (artifact.SubStats ?? new List<Artifact.SubStat>()).Where(s => !string.IsNullOrWhiteSpace(s.Stat)).ToList();
            if (stats.Count == 0) return "none";
            var parts = stats.Select(s => StatText(s.Stat, s.Value));
            var pending = (artifact.Unactivated ?? new List<Artifact.SubStat>())
                .Where(s => !string.IsNullOrWhiteSpace(s.Stat)).Select(s => StatText(s.Stat, s.Value) + " (not activated)").ToList();
            return string.Join(", ", parts.Concat(pending));
        }

        private static ResultNode BuildMaterials(string title, string search, IEnumerable<Material> materials, ResultKind kind)
        {
            if (materials == null) return null;
            var group = new ResultNode(ResultKind.Group, title, null, search, marks: new ResultMarks { Counted = false });
            foreach (var material in materials.OrderBy(m => Humanize(m.name), StringComparer.OrdinalIgnoreCase).ThenBy(m => m.name, StringComparer.Ordinal))
            {
                string name = Humanize(material.name);
                group.Children.Add(new ResultNode(kind, name, "× " + material.count.ToString("N0", CultureInfo.InvariantCulture),
                    name + " " + material.name,
                    new[] { "Name: " + name, "Key: " + material.name, "Count: " + material.count.ToString("N0", CultureInfo.InvariantCulture) }));
            }
            return group;
        }

        private static ResultNode BuildAchievements(AchievementScanResult result, AchievementCatalog catalog)
        {
            if (result == null || !result.HasData) return null;
            var categories = CategoriesOf(catalog);
            var familyById = FamiliesById(categories);
            var familyByTier = FamiliesByTier(categories);
            // The row with the most completed tiers stands for a family.
            var rowByFamily = RowsByFamily(result.Observations);
            var completed = result.Completed ?? new Dictionary<int, int>();
            var loose = new List<int>();
            var done = CompletedTiers(familyByTier, completed, loose);

            string meta = completed.Count.ToString("N0", CultureInfo.InvariantCulture) + " completed";
            if (result.Cancelled) meta += " · stopped";
            else if (!result.Complete) meta += " · incomplete";
            var group = new ResultNode(ResultKind.Group, "Achievements", meta, "achievements", AchievementDetails(result),
                marks: new ResultMarks { Counted = false });
            ResultNode unread = UnreadCategoriesNode(result, catalog);
            if (unread != null) group.Children.Add(unread);
            AddCategorySets(group, categories, done, familyById, result, rowByFamily);
            AddLooseIds(group, loose);
            AddUnresolvedRows(group, result.Observations, categories);
            return group;
        }

        // A category that was not read to its end may be missing achievements. One flagged line says which.
        // A scan saved without its report has no coverage to judge, so it is not marked.
        private static ResultNode UnreadCategoriesNode(AchievementScanResult result, AchievementCatalog catalog)
        {
            if (catalog == null || result.Cancelled || result.Complete || result.Categories == null
                || result.Categories.Count == 0) return null;
            var unread = result.FindUnreadCategories(catalog);
            if (unread.Count == 0) return null;
            var lines = new List<string>
            {
                "Problem: " + unread.Count + " of " + catalog.Categories.Count + " categories were not read to a verified end",
                "Effect: their achievements may be missing from the export"
            };
            foreach (var category in unread)
            {
                lines.Add("  " + category.Name + ": " + UnreadReason(result, category));
            }
            return new ResultNode(ResultKind.Unresolved, "Not read completely",
                unread.Count.ToString(CultureInfo.InvariantCulture) + (unread.Count == 1 ? " category" : " categories"),
                "not read completely achievements categories", lines.ToArray(),
                marks: new ResultMarks { Counted = false, Flagged = true });
        }

        private static string UnreadReason(AchievementScanResult result, AchievementCategory category)
        {
            var scan = (result.Categories ?? Enumerable.Empty<AchievementCategoryScan>())
                .FirstOrDefault(c => c != null && c.CategoryId == category.Id);
            if (scan == null) return "not visited";
            if (scan.Issues.Count == 0) return "the bottom of the list was not verified";
            return string.Join("; ", scan.Issues);
        }

        private static IEnumerable<AchievementCategory> CategoriesOf(AchievementCatalog catalog)
        {
            return catalog == null ? Enumerable.Empty<AchievementCategory>() : catalog.Categories ?? Enumerable.Empty<AchievementCategory>();
        }

        private static Dictionary<int, AchievementFamily> FamiliesById(IEnumerable<AchievementCategory> categories)
        {
            var familyById = new Dictionary<int, AchievementFamily>();
            foreach (var category in categories)
                foreach (var family in category.Families ?? Enumerable.Empty<AchievementFamily>())
                    familyById[family.Id] = family;
            return familyById;
        }

        private static Dictionary<int, AchievementFamily> FamiliesByTier(IEnumerable<AchievementCategory> categories)
        {
            var familyByTier = new Dictionary<int, AchievementFamily>();
            foreach (var category in categories)
                foreach (var family in category.Families ?? Enumerable.Empty<AchievementFamily>())
                    foreach (var tier in family.Tiers ?? Enumerable.Empty<AchievementDefinition>()) familyByTier[tier.Id] = family;
            return familyByTier;
        }

        // The row with the most completed tiers stands for a family.
        private static Dictionary<int, AchievementObservation> RowsByFamily(IEnumerable<AchievementObservation> observations)
        {
            var rowByFamily = new Dictionary<int, AchievementObservation>();
            foreach (var row in observations ?? Enumerable.Empty<AchievementObservation>())
            {
                if (row == null || !row.FamilyId.HasValue || !string.IsNullOrEmpty(row.Error)) continue;
                AchievementObservation known;
                if (!rowByFamily.TryGetValue(row.FamilyId.Value, out known) || Length(row.CompletedIds) > Length(known.CompletedIds))
                    rowByFamily[row.FamilyId.Value] = row;
            }
            return rowByFamily;
        }

        // Puts each completed tier ID with its family's tiers; IDs the catalog does not describe stay loose.
        private static Dictionary<int, List<AchievementDefinition>> CompletedTiers(Dictionary<int, AchievementFamily> familyByTier,
            Dictionary<int, int> completed, List<int> loose)
        {
            var done = new Dictionary<int, List<AchievementDefinition>>();
            foreach (int id in completed.Select(pair => pair.Key))
            {
                AchievementFamily family;
                if (!familyByTier.TryGetValue(id, out family)) { loose.Add(id); continue; }
                List<AchievementDefinition> tiers;
                if (!done.TryGetValue(family.Id, out tiers)) done[family.Id] = tiers = new List<AchievementDefinition>();
                var tier = family.Tiers.FirstOrDefault(t => t.Id == id);
                if (tier != null) tiers.Add(tier);
            }
            return done;
        }

        private static void AddCategorySets(ResultNode group, IEnumerable<AchievementCategory> categories,
            Dictionary<int, List<AchievementDefinition>> done, Dictionary<int, AchievementFamily> familyById,
            AchievementScanResult result, Dictionary<int, AchievementObservation> rowByFamily)
        {
            foreach (var category in categories)
            {
                var nodes = done.Where(pair => familyById[pair.Key].CategoryId == category.Id)
                    .OrderBy(pair => familyById[pair.Key].Name, StringComparer.OrdinalIgnoreCase)
                    .Select(pair => AchievementNode(category, familyById[pair.Key], pair.Value, rowByFamily)).ToList();
                if (nodes.Count == 0) continue;
                var scan = (result.Categories ?? Enumerable.Empty<AchievementCategoryScan>()).FirstOrDefault(c => c != null && c.CategoryId == category.Id);
                var set = new ResultNode(ResultKind.Group, category.Name, nodes.Count.ToString(CultureInfo.InvariantCulture),
                    category.Name, CategoryDetails(category, scan, nodes.Count),
                    marks: new ResultMarks { Counted = false, Collapsed = true });
                set.Children.AddRange(nodes);
                group.Children.Add(set);
            }
        }

        private static void AddLooseIds(ResultNode group, List<int> loose)
        {
            if (loose.Count == 0) return;
            var set = new ResultNode(ResultKind.Group, "Completed achievement IDs", loose.Count.ToString(CultureInfo.InvariantCulture),
                "ids", new[] { "The achievement catalog does not describe these IDs, so only the IDs can be listed." },
                marks: new ResultMarks { Counted = false });
            foreach (int id in loose.OrderBy(id => id))
                set.Children.Add(new ResultNode(ResultKind.Achievement, "Achievement #" + id, "Completed", "achievement " + id,
                    new[] { "Achievement ID: " + id }));
            group.Children.Add(set);
        }

        private static void AddUnresolvedRows(ResultNode group, IEnumerable<AchievementObservation> observations,
            IEnumerable<AchievementCategory> categories)
        {
            var unread = (observations ?? Enumerable.Empty<AchievementObservation>())
                .Where(o => o != null && !string.IsNullOrEmpty(o.Error)).ToList();
            if (unread.Count == 0) return;
            var set = new ResultNode(ResultKind.Group, "Not recognized", unread.Count + (unread.Count == 1 ? " row" : " rows"),
                NotRecognized, new[] { "Rows the scanner read but could not match to an achievement. Their completion is not in the export." },
                marks: new ResultMarks { Counted = false, Collapsed = true });
            foreach (var row in unread.OrderBy(o => o.CategoryId).ThenBy(o => o.Page).ThenBy(o => o.Top))
                set.Children.Add(UnresolvedNode(row, categories));
            group.Children.Add(set);
        }

        // Named apart from Enumerable.Count, which a method of that name would hide.
        private static int Length(List<int> list) => list == null ? 0 : list.Count;

        private static string CategoryName(int id, IEnumerable<AchievementCategory> categories)
        {
            var category = categories.FirstOrDefault(c => c.Id == id);
            return category == null ? "Category " + id : category.Name;
        }

        private static ResultNode AchievementNode(AchievementCategory category, AchievementFamily family, List<AchievementDefinition> tiers,
            Dictionary<int, AchievementObservation> rows)
        {
            tiers.Sort((a, b) => a.TierIndex.CompareTo(b.TierIndex));
            var allTiers = family.Tiers ?? new List<AchievementDefinition>();
            AchievementObservation row;
            rows.TryGetValue(family.Id, out row);
            string date = row == null ? null : row.CompletionDate;
            int total = allTiers.Count;
            var meta = new StringBuilder(total > 1 ? tiers.Count + "/" + total : "Completed");
            if (!string.IsNullOrWhiteSpace(date)) meta.Append(" · ").Append(date);
            var details = new List<string>
            {
                "Category: " + category.Name,
                "Tiers completed: " + tiers.Count + " of " + total,
                "Completed on: " + (string.IsNullOrWhiteSpace(date) ? "not shown" : date),
                "Primogems: " + tiers.Sum(t => t.Reward).ToString(CultureInfo.InvariantCulture) + " of " +
                    allTiers.Sum(t => t.Reward).ToString(CultureInfo.InvariantCulture),
                "Achievement ID: " + family.Id
            };
            var search = new StringBuilder(family.Name).Append(' ').Append(category.Name).Append(' ').Append(date);
            foreach (var tier in allTiers)
            {
                bool isDone = tiers.Contains(tier);
                details.Insert(5, (isDone ? "  ✓ " : "  ○ ") + tier.Name + " — " + tier.Description + " (" + tier.Reward + " primogems)");
                if (isDone) search.Append(' ').Append(tier.Description);
            }
            if (row != null)
            {
                details.Add("Read on screen: \"" + row.Title + "\"" + (string.IsNullOrWhiteSpace(row.Description) ? string.Empty : " — \"" + row.Description + "\""));
                details.Add("Progress shown: " + (string.IsNullOrWhiteSpace(row.Progress) ? "none" : row.Progress));
            }
            return new ResultNode(ResultKind.Achievement, family.Name, meta.ToString(), search.ToString(), details);
        }

        private static ResultNode UnresolvedNode(AchievementObservation row, IEnumerable<AchievementCategory> categories)
        {
            string title = string.IsNullOrWhiteSpace(row.Title) ? "(untitled row)" : row.Title;
            string meta = CategoryName(row.CategoryId, categories) + " · page " + row.Page;
            var details = new List<string>
            {
                "Title read: " + title,
                "Description read: " + (string.IsNullOrWhiteSpace(row.Description) ? "none" : row.Description),
                "Progress shown: " + (string.IsNullOrWhiteSpace(row.Progress) ? "none" : row.Progress),
                "Completion date read: " + (string.IsNullOrWhiteSpace(row.CompletionDate) ? "none" : row.CompletionDate),
                "Reward read: " + (row.Reward.HasValue ? row.Reward.Value + " primogems" : "none"),
                "Category: " + CategoryName(row.CategoryId, categories),
                "Page: " + row.Page,
                "Problem: " + row.Error
            };
            return new ResultNode(ResultKind.Unresolved, title, meta, title + " " + row.Description + " " + row.Error, details,
                marks: new ResultMarks { Counted = false, Flagged = true });
        }

        private static string[] AchievementDetails(AchievementScanResult result)
        {
            var lines = new List<string>
            {
                "Completed achievements: " + (result.Completed == null ? 0 : result.Completed.Count).ToString("N0", CultureInfo.InvariantCulture),
                "Counter read in game: " + (result.ExpectedCompleted.HasValue ? result.ExpectedCompleted.Value.ToString(CultureInfo.InvariantCulture) : "not read") +
                    (result.FinalExpectedCompleted.HasValue ? " at the start, " + result.FinalExpectedCompleted.Value.ToString(CultureInfo.InvariantCulture) + " at the end" : string.Empty),
                "Scan: " + ScanOutcome(result),
                "Started: " + result.StartedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) +
                    (result.FinishedAt == DateTime.MinValue ? string.Empty : "   Finished: " + result.FinishedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))
            };
            foreach (var category in result.Categories ?? Enumerable.Empty<AchievementCategoryScan>())
                lines.Add("  " + category.Name + ": " + category.Pages + (category.Pages == 1 ? " page" : " pages") +
                    (category.ReachedBottom ? string.Empty : " — did not reach the bottom"));
            foreach (string issue in result.Issues ?? Enumerable.Empty<string>())
                lines.Add("Issue: " + issue);
            return lines.ToArray();
        }

        // How the scan ended, as the details say it.
        private static string ScanOutcome(AchievementScanResult result)
        {
            if (result.Cancelled) return "stopped early";
            return result.Complete ? "complete" : "incomplete";
        }

        private static string[] CategoryDetails(AchievementCategory category, AchievementCategoryScan scan, int shown)
        {
            var lines = new List<string> { "Category: " + category.Name, "Completed achievements: " + shown };
            if (scan != null)
            {
                lines.Add("Pages read: " + scan.Pages + (scan.ReachedBottom ? " — reached the bottom" : " — did not reach the bottom"));
                foreach (string issue in scan.Issues ?? Enumerable.Empty<string>()) lines.Add("Issue: " + issue);
            }
            return lines.ToArray();
        }

        #endregion

        #region Text

        private static readonly HashSet<string> LowercaseWords = new HashSet<string>(StringComparer.Ordinal)
            { "of", "the", "and", "in", "at", "to", "for", "from", "on", "with", "a", "an" };

        /// <summary>
        /// Turns a GOOD key such as "StaffOfHoma" into "Staff of Homa". An upper-case letter
        /// that follows an upper-case letter and precedes a lower-case one starts a word,
        /// so "ATeaspoonOfTranscendence" reads "A Teaspoon of Transcendence".
        /// </summary>
        public static string Humanize(string key)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;
            var words = new List<string>();
            var word = new StringBuilder();
            for (int i = 0; i < key.Length; i++)
            {
                char c = key[i];
                bool starts = i > 0 && char.IsUpper(c) && (char.IsLower(key[i - 1]) || (i + 1 < key.Length && char.IsLower(key[i + 1])));
                if (starts)
                {
                    words.Add(word.ToString());
                    word.Length = 0;
                }
                word.Append(c);
            }
            words.Add(word.ToString());
            for (int i = 1; i < words.Count; i++)
                if (LowercaseWords.Contains(words[i].ToLowerInvariant())) words[i] = words[i].ToLowerInvariant();
            return string.Join(" ", words);
        }

        private static string SetName(string key)
        {
            JObject entry;
            if (!string.IsNullOrEmpty(key) && GenshinProcesor.Artifacts != null && GenshinProcesor.Artifacts.TryGetValue(key.ToLowerInvariant(), out entry) && entry != null)
            {
                var name = (string)entry["setName"];
                if (!string.IsNullOrWhiteSpace(name)) return name;
            }
            return Humanize(key);
        }

        private static string PieceName(string set, string slot)
        {
            JObject entry;
            if (!string.IsNullOrEmpty(set) && !string.IsNullOrEmpty(slot) && GenshinProcesor.Artifacts != null &&
                GenshinProcesor.Artifacts.TryGetValue(set.ToLowerInvariant(), out entry) && entry != null)
            {
                var piece = (entry["artifacts"] as JObject)?.Properties()
                    .FirstOrDefault(property => string.Equals(property.Name, slot, StringComparison.OrdinalIgnoreCase))
                    ?.Value?["artifactName"];
                if (piece != null && !string.IsNullOrWhiteSpace((string)piece)) return (string)piece;
            }
            return SetName(set);
        }

        public static string SlotLabel(string slot)
        {
            if (string.IsNullOrEmpty(slot)) return "unknown slot";
            return char.ToUpperInvariant(slot[0]) + slot.Substring(1).ToLowerInvariant();
        }

        private static int SlotIndex(string slot)
        {
            int index = GenshinProcesor.gearSlots.FindIndex(s => string.Equals(s, slot, StringComparison.OrdinalIgnoreCase));
            return index < 0 ? GenshinProcesor.gearSlots.Count : index;
        }

        private static string Stars(int rarity)
        {
            return rarity <= 0 ? string.Empty : new string('★', Math.Min(rarity, 5));
        }

        // GOOD keeps an artifact's rarity but not a weapon's.
        private static string RarityText(int rarity)
        {
            return rarity > 0 ? Stars(rarity) + " (" + rarity + "-star)" : "unknown (not kept in the export)";
        }

        private static string YesNo(bool value) => value ? "yes" : "no";

        /// <summary>A stat key such as "critRate_" becomes "CRIT Rate"; a value is added with its unit.</summary>
        public static string StatText(string key, decimal? value)
        {
            string label = StatLabel(key);
            if (!value.HasValue) return label;
            return label + " +" + value.Value.ToString(IsPercent(key) ? "0.0#" : "0.##", CultureInfo.InvariantCulture) + (IsPercent(key) ? "%" : string.Empty);
        }

        public static string StatLabel(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return NotRecognized;
            switch (key)
            {
                case "hp": return "HP";
                case "atk": return "ATK";
                case "def": return "DEF";
                case "hp_": return "HP%";
                case "atk_": return "ATK%";
                case "def_": return "DEF%";
                case "enerRech_": return "Energy Recharge";
                case "eleMas": return "Elemental Mastery";
                case "heal_": return "Healing Bonus";
                case "critRate_": return "CRIT Rate";
                case "critDMG_": return "CRIT DMG";
                case "physical_dmg_": return "Physical DMG Bonus";
            }
            if (key.EndsWith("_dmg_", StringComparison.Ordinal))
                return (GenshinProcesor.Elements.TryGetValue(key.Substring(0, key.Length - 5), out var element) ? element : key) + " DMG Bonus";
            return key.TrimEnd('_').Replace("_", " ");
        }

        private static bool IsPercent(string key) => key != null && key.EndsWith("_", StringComparison.Ordinal);

        #endregion
    }
}
