using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace InventoryKamera.Tests
{
    /// <summary>
    /// Offline checks for the lookup updater. The default checks run the production updater with
    /// synthetic upstream documents; --source-directory replays a saved game-data dump and verifies
    /// that the tables it writes contain, and the scanner recognizes, the content released in 7.3.
    /// No network, game input or application cache writes.
    /// </summary>
    internal static class LookupUpdateTests
    {
        private const string UpstreamBase = "https://gitlab.com/Dimbreath/animegamedata2/-/raw/main/";
        private static int passed, failed;

        private static int Main(string[] args)
        {
            var options = new Dictionary<string, string>
            {
                ["--source-directory"] = null, ["--previous-source-directory"] = null,
                ["--version"] = null, ["--previous-version"] = null
            };
            for (int index = 0; index < args.Length; index++)
            {
                if (index + 1 >= args.Length || !options.ContainsKey(args[index]))
                {
                    Console.Error.WriteLine("Usage: LookupUpdateTests.exe [--source-directory <saved game-data dump>] "
                        + "[--previous-source-directory <older dump>] [--version <x.y.z>] [--previous-version <x.y.z>]");
                    return 2;
                }
                options[args[index]] = args[++index];
            }
            if (options["--previous-source-directory"] != null && options["--source-directory"] == null)
            {
                Console.Error.WriteLine("An incremental replay needs --source-directory for the newer dump.");
                return 2;
            }
            string source = options["--source-directory"];
            string previous = options["--previous-source-directory"];
            string version = options["--version"] ?? "7.3.0";
            string previousVersion = options["--previous-version"] ?? "7.2.0";

            // The production downloader is restored afterwards so a failed run cannot leak the offline reader.
            Func<string, string> download = DatabaseManager.DownloadText;
            string work = Path.Combine(Path.GetTempPath(), "InventoryKamera-LookupUpdateTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                Run("A lookup directory without a trailing separator keeps every table inside it", () => TrailingSeparator(work));
                Run("Empty upstream documents never publish tables or advance the version", () => EmptyDocuments(work));
                Run("A failed download preserves the previous tables and version", () => FailedDownload(work));
                if (source != null)
                {
                    Run("Saved sources generate the 7.3 release tables through the production updater",
                        () => ReleaseTables(work, source, version));
                    Run("7.3 constellation orders match the talents upstream names", () => ConstellationOrders(work, source));
                    Run("Startup repair restores release sets removed from the artifact table", () => ArtifactRepair(work, source));
                    Run("The scanner recognizes Anastasya, Danica, their weapons and the new sets", () => Recognition(work));
                }
                if (previous != null)
                {
                    Run("An incremental update keeps earlier entries and adds the 7.3 release content",
                        () => Incremental(work, previous, previousVersion, source, version));
                }
                Console.WriteLine("Lookup updater regressions: {0} passed, {1} failed.", passed, failed);
                return failed == 0 ? 0 : 1;
            }
            finally
            {
                DatabaseManager.DownloadText = download;
                try { Directory.Delete(work, true); }
                catch (IOException) { /* Only harness output lives here; the temp directory is abandoned. */ }
            }
        }

        private static void Run(string name, Action action)
        {
            try { action(); passed++; Console.WriteLine("PASS " + name); }
            catch (Exception exception)
            {
                failed++;
                Console.Error.WriteLine("FAIL " + name + ": " + exception.GetBaseException().Message);
            }
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new InvalidOperationException(message + ": expected " + expected + ", actual " + actual + ".");
        }

        // A text map without entries and empty excel tables: well-formed, but not a game-data dump.
        private static string SyntheticDocuments(string url) => url == UpstreamBase + "TextMap/TextMap_MediumEN.json" ? "{}" : "[]";

        // A saved dump keeps upstream's ExcelBinOutput/ and TextMap/ folders or is a flat directory.
        private static string SavedPath(string directory, string relative)
        {
            string path = Path.Combine(directory, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) path = Path.Combine(directory, Path.GetFileName(relative));
            Check(File.Exists(path), "The saved game-data dump is missing " + relative);
            return path;
        }

        private static Func<string, string> SavedDocuments(string directory) =>
            url => File.ReadAllText(SavedPath(directory, url.Substring(UpstreamBase.Length)));

        // Runs the production updater against a lookup directory the way the UI does once
        // UpdateAvailable() has reported a newer remote version.
        private static DatabaseManager Update(string lists, Func<string, string> documents, string remoteVersion, out UpdateStatus status)
        {
            var manager = new DatabaseManager { ListsDir = lists };
            manager.RemoteVersion = new Version(remoteVersion);
            DatabaseManager.DownloadText = documents;
            status = manager.UpdateGameData();
            return manager;
        }

        private static JObject Table(string lists, string name) => JObject.Parse(File.ReadAllText(Path.Combine(lists, name)));

        private static void TrailingSeparator(string work)
        {
            string parent = Directory.CreateDirectory(Path.Combine(work, "separator")).FullName;
            string lists = Path.Combine(parent, "lists");
            UpdateStatus status;
            Update(lists, SyntheticDocuments, "7.3.0", out status);
            Equal(UpdateStatus.Fail, status, "Synthetic documents are rejected");
            string[] stray = Directory.GetFiles(parent);
            Check(stray.Length == 0, "Nothing may be written beside the lookup directory; found " + string.Join(", ", stray.Select(Path.GetFileName)));
            Check(File.Exists(Path.Combine(lists, "weapons.json")) && File.Exists(Path.Combine(lists, "materials.json")),
                "The tables the update opens belong inside the lookup directory");
        }

        private static void EmptyDocuments(string work)
        {
            string lists = Path.Combine(work, "empty");
            UpdateStatus status;
            Update(lists, SyntheticDocuments, "7.3.0", out status);
            Equal(UpdateStatus.Fail, status, "Empty upstream documents must fail the update");
            Check(!File.Exists(Path.Combine(lists, "characters.json")) && !File.Exists(Path.Combine(lists, "artifacts.json")),
                "No partial character or artifact table is published");
            Check(!File.Exists(Path.Combine(lists, "version.txt")), "A failed update must not write version.txt");
        }

        private static void FailedDownload(string work)
        {
            string lists = Directory.CreateDirectory(Path.Combine(work, "failed")).FullName;
            var previous = new Dictionary<string, string>
            {
                ["characters.json"] = @"{""albedo"":{""GOOD"":""Albedo"",""ConstellationName"":[""Princeps Cretaceus""],"
                    + @"""ConstellationOrder"":[""skill"",""burst""],""Element"":[""geo""],""WeaponType"":0}}",
                ["weapons.json"] = @"{""dullblade"":""DullBlade""}",
                ["artifacts.json"] = @"{""adventurer"":{""setName"":""Adventurer""}}",
                ["materials.json"] = @"{""mora"":""Mora""}",
                ["version.txt"] = "7.2.0"
            };
            foreach (var table in previous) File.WriteAllText(Path.Combine(lists, table.Key), table.Value);
            Func<string, string> interrupted = url => url.EndsWith("ReliquarySetExcelConfigData.json", StringComparison.Ordinal)
                ? throw new WebException("The offline harness has no network.")
                : SyntheticDocuments(url);
            UpdateStatus status;
            Update(lists, interrupted, "7.3.0", out status);
            Equal(UpdateStatus.Fail, status, "An interrupted download must fail the update");
            foreach (var table in previous)
                Equal(table.Value, File.ReadAllText(Path.Combine(lists, table.Key)), table.Key + " is left untouched");
        }

        // Generates the tables from a saved dump into <work>\<name> and returns the lookup directory.
        private static string Generate(string work, string name, string directory, string version)
        {
            string lists = Path.Combine(work, name);
            UpdateStatus status;
            DatabaseManager manager = Update(lists, SavedDocuments(directory), version, out status);
            Equal(UpdateStatus.Success, status, "The production updater must accept the saved dump");
            Equal(version, File.ReadAllText(Path.Combine(lists, "version.txt")).Trim(), "version.txt receives the remote version");
            Check(!manager.ArtifactUpdateRequired && !manager.TravelerUpdateRequired, "A fresh update must leave consistent cache metadata");
            return lists;
        }

        private static void ReleaseTables(string work, string directory, string version)
        {
            string lists = Generate(work, "generated", directory, version);
            AssertReleaseContent(lists);
            Console.WriteLine("  Generated {0} characters, {1} weapons, {2} artifact sets and {3} materials for game data {4}.",
                Table(lists, "characters.json").Count, Table(lists, "weapons.json").Count, Table(lists, "artifacts.json").Count,
                Table(lists, "materials.json").Count, version);
        }

        // Content released in game data 7.3. Every later dump must keep generating it.
        private static void AssertReleaseContent(string lists)
        {
            var characters = Table(lists, "characters.json");
            AssertCharacter(characters, "anastasya", "cryo", WeaponType.Bow, "Autocratrix Anastasis");
            AssertCharacter(characters, "danica", "electro", WeaponType.Claymore, "Orcinus Orca");
            var weapons = Table(lists, "weapons.json");
            foreach (var weapon in new Dictionary<string, string>
                { ["silverdawn"] = "Silverdawn", ["torrentsofspring"] = "TorrentsOfSpring",
                  ["blazinglionfang"] = "BlazingLionfang", ["starsealededict"] = "StarsealedEdict" })
                Equal(weapon.Value, (string)weapons[weapon.Key], "7.3 weapon " + weapon.Key);
            var artifacts = Table(lists, "artifacts.json");
            foreach (string set in new[] { "epochaladvent", "empyreansojourn" })
            {
                Check(artifacts[set] != null, "artifacts.json is missing the 7.3 set " + set);
                Equal(5, ((JObject)artifacts[set]["artifacts"]).Count, "7.3 artifact set " + set + " pieces");
            }
        }

        private static void AssertCharacter(JObject characters, string key, string element, WeaponType weapon, string constellation)
        {
            Check(characters[key] is JObject, "characters.json is missing " + key);
            var character = (JObject)characters[key];
            Equal(char.ToUpperInvariant(key[0]) + key.Substring(1), (string)character["GOOD"], key + " GOOD name");
            Equal(element, (string)character["Element"].Single(), key + " element");
            Equal((int)weapon, (int)character["WeaponType"], key + " weapon type");
            Equal(constellation, (string)character["ConstellationName"].Single(), key + " constellation");
        }

        // C3 and C5 of both characters name the talent they raise, so the stored order is
        // compared with those named talents rather than with the generator's own classification.
        private static void ConstellationOrders(string work, string directory)
        {
            var text = JObject.Parse(File.ReadAllText(SavedPath(directory, "TextMap/TextMap_MediumEN.json")))
                .Properties().ToDictionary(property => property.Name, property => (string)property.Value);
            var talents = JArray.Parse(File.ReadAllText(SavedPath(directory, "ExcelBinOutput/AvatarTalentExcelConfigData.json")));
            var skills = JArray.Parse(File.ReadAllText(SavedPath(directory, "ExcelBinOutput/AvatarSkillExcelConfigData.json")));
            var characters = Table(Path.Combine(work, "generated"), "characters.json");
            foreach (string[] expected in new[] { new[] { "Anastasya", "To the New World", "Polestar's Divine Judgment" },
                new[] { "Danica", "Rite to Cleanse the World", "Scouring Anchor" } })
            {
                var order = (JArray)characters[expected[0].ToLowerInvariant()]["ConstellationOrder"];
                Equal("burst", (string)order[0], expected[0] + " C3 raises the Elemental Burst " + expected[1]);
                Equal("skill", (string)order[1], expected[0] + " C5 raises the Elemental Skill " + expected[2]);
                var constellation = talents.Where(row => ((string)row["icon"])?.Contains(expected[0]) == true).ToList();
                Equal(6, constellation.Count, expected[0] + " constellation entries");
                Equal(expected[1], LinkedTalent(constellation[2], skills, text), expected[0] + " C3 linked talent");
                Equal(expected[2], LinkedTalent(constellation[4], skills, text), expected[0] + " C5 linked talent");
            }
        }

        private static string LinkedTalent(JToken constellation, JArray skills, Dictionary<string, string> text)
        {
            string description = text[(string)constellation["descTextMapHash"]];
            var link = Regex.Match(description, @"\{LINK#S(\d+)\}");
            Check(link.Success, "The constellation description must link the talent it raises: " + description);
            int skillId = int.Parse(link.Groups[1].Value);
            return text[(string)skills.Single(skill => (int)skill["id"] == skillId)["nameTextMapHash"]];
        }

        private static void ArtifactRepair(string work, string directory)
        {
            string lists = Path.Combine(work, "generated");
            string tablePath = Path.Combine(lists, "artifacts.json");
            var table = Table(lists, "artifacts.json");
            table.Remove("epochaladvent");
            table.Remove("empyreansojourn");
            File.WriteAllText(tablePath, table.ToString(Formatting.None));
            var manager = new DatabaseManager { ListsDir = lists };
            Check(manager.ArtifactUpdateRequired, "A table changed outside the updater must require the startup repair");
            DatabaseManager.DownloadText = SavedDocuments(directory);
            Equal(UpdateStatus.Success, manager.UpdateArtifactData(), "Startup repair of the artifact table");
            Check(!manager.ArtifactUpdateRequired, "The repair rewrites the artifact metadata");
            AssertReleaseContent(lists);
        }

        private static void Incremental(string work, string previous, string previousVersion, string source, string version)
        {
            string lists = Generate(work, "incremental", previous, previousVersion);
            var characters = Table(lists, "characters.json");
            var weapons = Table(lists, "weapons.json");
            int sets = Table(lists, "artifacts.json").Count;
            // The Traveler entry is rebuilt from source on every update and may legitimately change.
            var retained = characters.Properties().Where(property => (string)property.Value["GOOD"] != "Traveler").ToList();
            UpdateStatus status;
            Update(lists, SavedDocuments(source), version, out status);
            Equal(UpdateStatus.Success, status, "Incremental update status");
            Equal(version, File.ReadAllText(Path.Combine(lists, "version.txt")).Trim(), "The incremental update advances version.txt");
            var updatedCharacters = Table(lists, "characters.json");
            var updatedWeapons = Table(lists, "weapons.json");
            foreach (var character in retained)
                Check(JToken.DeepEquals(character.Value, updatedCharacters[character.Name]), "The existing character " + character.Name + " is preserved");
            foreach (var weapon in weapons.Properties())
                Equal((string)weapon.Value, (string)updatedWeapons[weapon.Name], "The existing weapon " + weapon.Name + " is preserved");
            Check(updatedCharacters.Count > characters.Count, "The incremental update adds the new characters");
            Check(Table(lists, "artifacts.json").Count > sets, "The incremental update adds the new artifact sets");
            AssertReleaseContent(lists);
        }

        private static void Recognition(string work)
        {
            var manager = new DatabaseManager { ListsDir = Path.Combine(work, "generated") };
            var previous = (GenshinProcesor.Characters, GenshinProcesor.Artifacts, GenshinProcesor.Weapons);
            try
            {
                GenshinProcesor.Characters = manager.LoadCharacters();
                GenshinProcesor.Artifacts = manager.LoadArtifacts();
                GenshinProcesor.Weapons = manager.LoadWeapons();
                ResolvesHeader("Cryo / Anastasya", "Anastasya", "Cryo");
                ResolvesHeader("Electro / Danica", "Danica", "Electro");
                string name, element, rawName;
                Check(!CharacterScraper.TryResolveCharacterHeader("Cryo / Danica", false, out name, out element, out rawName),
                    "An element that is not Danica's must not identify her");
                Equal("Anastasya", GenshinProcesor.FindClosestCharacterName("anastasya"), "Equipped-character name on a card");
                Equal("Danica", GenshinProcesor.FindClosestCharacterName("danica"), "Equipped-character name on a card");
                Check(new Weapon("Silverdawn", 90, false, 1, false, "Anastasya", 1, 5).IsValid(), "Anastasya's Silverdawn passes weapon validation");
                Check(new Artifact("EmpyreanSojourn", 5, 20, "flower", GenshinProcesor.Stats["hp"],
                    new List<Artifact.SubStat>(), new List<Artifact.SubStat>(), "Danica", 2).IsValid(), "Danica's artifact passes artifact validation");
                AssertValidCharacter("Anastasya", "Cryo", WeaponType.Bow);
                AssertValidCharacter("Danica", "Electro", WeaponType.Claymore);
                foreach (string set in new[] { "epochaladvent", "empyreansojourn" })
                {
                    string good = (string)GenshinProcesor.Artifacts[set]["GOOD"];
                    Check(GenshinProcesor.IsValidSetName(good), "Set name " + good + " is valid");
                    foreach (var piece in ((JObject)GenshinProcesor.Artifacts[set]["artifacts"]).Values())
                        Equal(good, GenshinProcesor.FindClosestArtifactSetFromArtifactName((string)piece["normalizedName"]),
                            "Artifact name " + (string)piece["normalizedName"]);
                }
            }
            finally
            {
                GenshinProcesor.Characters = previous.Item1;
                GenshinProcesor.Artifacts = previous.Item2;
                GenshinProcesor.Weapons = previous.Item3;
            }
        }

        private static void ResolvesHeader(string text, string expectedName, string expectedElement)
        {
            string name, element, rawName;
            Check(CharacterScraper.TryResolveCharacterHeader(text, false, out name, out element, out rawName),
                "Character header '" + text + "' must resolve; raw '" + rawName + "'");
            Equal(expectedName, name, "Character header '" + text + "' canonical name");
            Equal(expectedElement, element, "Character header '" + text + "' element");
        }

        private static void AssertValidCharacter(string name, string element, WeaponType weapon)
        {
            var character = new Character { NameGOOD = name, Element = element, Level = 90, Constellation = 6,
                Talents = new Dictionary<string, int> { ["auto"] = 10, ["skill"] = 8, ["burst"] = 8 } };
            Check(character.IsValid(), name + " passes character validation");
            Equal(weapon, character.WeaponType, name + " exports the scanned weapon type");
        }
    }
}
