using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;

namespace InventoryKamera.Tests
{
    /// <summary>Offline lookup generation checks. No game input or cache writes.</summary>
    internal static class ArtifactDatabaseTests
    {
        private static int passed, failed;

        private static int Main(string[] args)
        {
            string sourceDirectory = null, captureDirectory = null, pageDirectory = null;
            int? lastPageSelectedRow = null;
            for (int index = 0; index < args.Length; index++)
            {
                if (index + 1 >= args.Length ||
                    (args[index] != "--source-directory" && args[index] != "--capture-directory"
                    && args[index] != "--page-capture-directory" && args[index] != "--last-page-selected-row"))
                {
                    Console.Error.WriteLine("Usage: ArtifactDatabaseTests.exe [--source-directory <saved source JSON directory>] [--capture-directory <saved artifact captures>] [--page-capture-directory <saved inventory page frames> --last-page-selected-row <row>]");
                    return 2;
                }
                if (args[index] == "--source-directory") sourceDirectory = args[++index];
                else if (args[index] == "--capture-directory") captureDirectory = args[++index];
                else if (args[index] == "--page-capture-directory") pageDirectory = args[++index];
                else lastPageSelectedRow = int.Parse(args[++index]);
            }
            if (captureDirectory != null && sourceDirectory == null)
            {
                Console.Error.WriteLine("Capture replay requires --source-directory to build an isolated lookup in memory.");
                return 2;
            }
            Run("Five-slot sets and circlet-only Prayer preserve the lookup schema", ValidLookup);
            Run("Disabled sets do not require names or pieces", DisabledSets);
            Run("Incomplete or ambiguous sets reject the entire generation", InvalidSources);
            Run("An artifact EXP material is known from its title although it is missing from the material tables", EnhancementMaterialTitle);
            Run("A page the scroll could not move a whole page is told by the card still selected", PageOverlap);
            if (sourceDirectory != null)
                Run("Saved 7.3 sources and optional artifact-name capture replay", () => SourceReplay(sourceDirectory, captureDirectory));
            if (pageDirectory != null)
                Run("Saved inventory pages: rows captured already are found, and only where the scroll fell short",
                    () => PageCaptureReplay(pageDirectory, lastPageSelectedRow));
            Console.WriteLine("Artifact database regressions: {0} passed, {1} failed.", passed, failed);
            return failed == 0 ? 0 : 1;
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

        private sealed class Fixture
        {
            public JArray Sets = new JArray();
            public JArray Affixes = new JArray();
            public JArray Pieces = new JArray();
            public Dictionary<string, string> Text = new Dictionary<string, string>();
            public JObject Build() => DatabaseManager.BuildArtifactLookup(Sets, Affixes, Pieces, Text);
        }

        private static Fixture CreateFixture()
        {
            var fixture = new Fixture();
            fixture.Sets.Add(new JObject { ["setId"] = 10001, ["equipAffixId"] = 210001,
                ["containsList"] = new JArray(101, 102, 103, 104, 105) });
            fixture.Sets.Add(new JObject { ["setId"] = 15009, ["equipAffixId"] = 215009,
                ["containsList"] = new JArray(201) });
            fixture.Affixes.Add(new JObject { ["id"] = 210001, ["nameTextMapHash"] = 1 });
            fixture.Affixes.Add(new JObject { ["id"] = 210001, ["level"] = 1, ["nameTextMapHash"] = 1 });
            fixture.Affixes.Add(new JObject { ["id"] = 215009, ["nameTextMapHash"] = 2 });
            fixture.Text.Add("1", "Known Set");
            fixture.Text.Add("2", "Prayers for Illumination");
            string[] slots = { "EQUIP_BRACER", "EQUIP_NECKLACE", "EQUIP_SHOES", "EQUIP_RING", "EQUIP_DRESS" };
            string[] names = { "Known Flower", "Known Plume", "Known Sands", "Known Goblet", "Known Circlet" };
            for (int index = 0; index < slots.Length; index++)
            {
                int id = 101 + index;
                fixture.Pieces.Add(new JObject { ["id"] = id, ["setId"] = 10001,
                    ["equipType"] = slots[index], ["nameTextMapHash"] = id });
                fixture.Text.Add(id.ToString(), names[index]);
            }
            fixture.Pieces.Add(new JObject { ["id"] = 201, ["setId"] = 15009,
                ["equipType"] = "EQUIP_DRESS", ["nameTextMapHash"] = 201 });
            fixture.Text.Add("201", "Illumination Crown");
            return fixture;
        }

        private static void ValidLookup()
        {
            JObject lookup = CreateFixture().Build();
            Equal(2, lookup.Count, "Enabled set count");
            JObject set = (JObject)lookup["knownset"];
            Equal("Known Set", (string)set["setName"], "Display name");
            Equal("KnownSet", (string)set["GOOD"], "GOOD set key");
            Equal("knownset", (string)set["normalizedName"], "Normalized set key");
            var pieces = (JObject)set["artifacts"];
            string[] slots = { "flower", "plume", "sands", "goblet", "circlet" };
            Check(pieces.Properties().Select(property => property.Name).OrderBy(value => value)
                .SequenceEqual(slots.OrderBy(value => value)), "All five slots must be mapped by equipType.");
            Equal("Known Flower", (string)pieces["flower"]["artifactName"], "Flower display name");
            Equal("KnownFlower", (string)pieces["flower"]["GOOD"], "Flower GOOD key");
            Equal("knownflower", (string)pieces["flower"]["normalizedName"], "Flower OCR key");
            var prayer = (JObject)lookup["prayersforillumination"]["artifacts"];
            Equal(1, prayer.Count, "Prayer piece count");
            Equal("Illumination Crown", (string)prayer["circlet"]["artifactName"], "Prayer circlet");
        }

        private static void DisabledSets()
        {
            Fixture fixture = CreateFixture();
            foreach (int id in new[] { 15000, 15004, 15012 })
                fixture.Sets.Add(new JObject { ["setId"] = id, ["disableFilter"] = 1 });
            Equal(2, fixture.Build().Count, "Disabled sets and the unnamed template must be excluded without source references.");
        }

        private static void InvalidSources()
        {
            Reject("Missing set name", fixture => fixture.Text.Remove("1"));
            Reject("Missing affix", fixture => fixture.Affixes.RemoveAt(2));
            Reject("Missing piece", fixture => fixture.Pieces.RemoveAt(0));
            Reject("Missing piece name", fixture => fixture.Text.Remove("101"));
            Reject("Unknown slot", fixture => fixture.Pieces[0]["equipType"] = "EQUIP_UNKNOWN");
            Reject("Duplicate slot", fixture => fixture.Pieces[0]["equipType"] = "EQUIP_NECKLACE");
            Reject("Wrong set ID", fixture => fixture.Pieces[0]["setId"] = 15009);
            Reject("Incomplete five-slot set", fixture => ((JArray)fixture.Sets[0]["containsList"]).RemoveAt(0));
            Reject("Ambiguous affix names", fixture =>
            {
                fixture.Text.Add("3", "Conflicting Set");
                fixture.Affixes.Add(new JObject { ["id"] = 210001, ["nameTextMapHash"] = 3 });
            });
            Reject("Duplicate normalized set name", fixture => fixture.Text["2"] = "Known-Set");
            Reject("Ambiguous piece names across sets", fixture => fixture.Text["201"] = "Known Flower");
        }

        private static void Reject(string name, Action<Fixture> mutation)
        {
            Fixture fixture = CreateFixture();
            mutation(fixture);
            try { fixture.Build(); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException(name + " must throw InvalidDataException rather than return a partial lookup.");
        }

        private static void SourceReplay(string sourceDirectory, string captureDirectory)
        {
            var sets = ReadArray(sourceDirectory, "ReliquarySetExcelConfigData.json");
            var affixes = ReadArray(sourceDirectory, "EquipAffixExcelConfigData.json");
            var pieces = ReadArray(sourceDirectory, "ReliquaryExcelConfigData.json");
            // Read the saved legacy codex too; generation must not need any of its
            // display names or slot IDs to discover the new sets.
            Check(ReadArray(sourceDirectory, "ReliquaryCodexExcelConfigData.json").Count > 0, "Saved codex fixture is empty.");
            var text = JObject.Parse(File.ReadAllText(Path.Combine(sourceDirectory, "TextMap_MediumEN.json")))
                .Properties().ToDictionary(property => property.Name, property => (string)property.Value);
            JObject lookup = DatabaseManager.BuildArtifactLookup(sets, affixes, pieces, text);
            Equal(65, lookup.Count, "Saved source enabled set count");
            Equal(309, lookup.Properties().Sum(property => ((JObject)property.Value["artifacts"]).Count), "Saved source piece coverage");
            AssertSet(lookup, "scarletproof", "ScarletProof", "Scarlet Proof",
                "Honor to Your Devotion", "Glory to Your Legacy", "Time Gifted Unto You",
                "Chalice of Your Blood and Sorrow", "Testament to Your Faith");
            AssertSet(lookup, "heartofthefurnace", "HeartOfTheFurnace", "Heart of the Furnace",
                "Foundryman's Conjecture", "Foundryman's Observation", "Foundryman's Calculus",
                "Foundryman's Magnanimity", "Foundryman's Legacy");
            // Released in 7.3 together with Anastasya and Danica.
            AssertSet(lookup, "epochaladvent", "EpochalAdvent", "Epochal Advent",
                "Blossom of Grace", "Pinion of Ordained Duty", "Sundial of the Everfaithful",
                "Chalice of Steadfastness", "Crown of Righteousness");
            AssertSet(lookup, "empyreansojourn", "EmpyreanSojourn", "Empyrean Sojourn",
                "Blossom of the Ephemeral Dawn", "Plume of the Crystal Rill", "Sundial of the Lingering Hours",
                "Goblet of Vernal Splendor", "Circlet of the Sunlit Firmament");
            Console.WriteLine("Saved source coverage: {0} enabled sets, {1} pieces, the 7.1 and 7.3 sets complete.", lookup.Count,
                lookup.Properties().Sum(property => ((JObject)property.Value["artifacts"]).Count));
            if (captureDirectory != null) ReplayNames(lookup, captureDirectory);
        }

        private static JArray ReadArray(string directory, string filename) =>
            JArray.Parse(File.ReadAllText(Path.Combine(directory, filename)));

        private static void AssertSet(JObject lookup, string key, string good, string display, params string[] names)
        {
            JObject set = (JObject)lookup[key];
            Check(set != null, "Missing new set " + key);
            Equal(good, (string)set["GOOD"], "New set GOOD key");
            Equal(display, (string)set["setName"], "New set display name");
            var pieces = (JObject)set["artifacts"];
            Equal(5, pieces.Count, "New set full piece count");
            string[] slots = { "flower", "plume", "sands", "goblet", "circlet" };
            for (int index = 0; index < slots.Length; index++)
                Equal(names[index], (string)pieces[slots[index]]["artifactName"], "New set " + slots[index] + " name");
        }

        private static void ReplayNames(JObject lookup, string captureDirectory)
        {
            var scanName = typeof(ArtifactScraper).GetMethod("ScanArtifactSet", BindingFlags.NonPublic | BindingFlags.Static);
            Check(scanName != null, "Artifact name recognizer was not found.");
            Dictionary<string, JObject> previous = GenshinProcesor.Artifacts;
            try
            {
                GenshinProcesor.Artifacts = lookup.Properties().ToDictionary(property => property.Name, property => (JObject)property.Value);
                int recognized = 0;
                for (int number = 246; number <= 257; number++)
                {
                    string path = Path.Combine(captureDirectory, "artifact" + number, "name", "name.png");
                    Check(File.Exists(path), "Missing saved artifact-name capture " + number);
                    // The recognizer applies gamma to its input. Keep the saved
                    // capture unchanged and give it a disposable bitmap clone.
                    using (var source = new Bitmap(path))
                    using (var crop = (Bitmap)source.Clone())
                    {
                        string actual = (string)scanName.Invoke(null, new object[] { crop });
                        string expected = number == 246 || number == 250 ? "HeartOfTheFurnace" : "ScarletProof";
                        Equal(expected, actual, "Saved artifact " + number + " OCR set");
                        recognized++;
                    }
                }
                Equal(12, recognized, "Saved artifact-name replay count");
                Console.WriteLine("Saved capture replay: {0} artifact-name crops recognized (246–257).", recognized);
            }
            finally { GenshinProcesor.Artifacts = previous; }
        }

        private static void EnhancementMaterialTitle()
        {
            // The capture leaves a card out when its level cannot be read and its title names an
            // enhancement material. Sanctifying Essence and Unction are not in the material tables,
            // where the weapon ores are, so the title alone has to name them.
            Equal("sanctifyingessence", GenshinProcesor.FindClosestEnhancementMaterial("sanctifyingessence"),
                "The 4-star artifact EXP material that ended a scan as an unreadable artifact");
            Equal("sanctifyingunction", GenshinProcesor.FindClosestEnhancementMaterial("sanctifyingunction"),
                "The 3-star artifact EXP material");
            Equal("mysticenhancementore", GenshinProcesor.FindClosestEnhancementMaterial("mysticenhancementore"),
                "A weapon ore stays recognized through the material tables");
            Equal("", GenshinProcesor.FindClosestEnhancementMaterial("noblesseoblige"), "An artifact set is not an enhancement material");
            Equal("", GenshinProcesor.FindClosestEnhancementMaterial(""), "An unreadable title is no enhancement material");
        }

        /// <summary>
        /// The counter above an inventory names more items than the list shows (2514 against
        /// 2466 for the artifacts of 2026-12-23). Near the end a scroll then moves the grid by
        /// less than a page, and the page shows rows that were captured already: the card the
        /// game still has selected is the last of them. It carries a white frame, as does the
        /// card under the pointer, which rests on the last cell of the page until the next click.
        /// </summary>
        private static void PageOverlap()
        {
            // 8 by 4 cells, as the artifact grid at 1080p: 126 by 154 px, on the game's blurred ground.
            using (var page = new Bitmap(1400, 900))
            {
                using (var g = Graphics.FromImage(page))
                using (var card = new SolidBrush(Color.FromArgb(200, 130, 50)))
                {
                    g.Clear(Color.FromArgb(70, 90, 110));
                    foreach (Rectangle cell in Grid()) g.FillRectangle(card, cell);
                }
                List<Rectangle> cells = Grid();
                foreach (Rectangle cell in cells)
                    Check(!InventoryScraper.HasWhiteFrame(page, cell), "A plain card carries no frame: " + cell);
                Equal(-1, InventoryScraper.SelectedRow(page, cells, 8), "A page after a whole-page scroll has no row captured already");

                // The pointer's card, in the last cell: lit the same way, and no row captured already.
                DrawFrame(page, cells[31]);
                Check(InventoryScraper.HasWhiteFrame(page, cells[31]), "The card under the pointer carries the frame");
                Equal(-1, InventoryScraper.SelectedRow(page, cells, 8), "The pointer's card in the last row is not a selected card");

                // The card still selected from the page before: three rows to skip.
                DrawFrame(page, cells[23]);
                Equal(2, InventoryScraper.SelectedRow(page, cells, 8), "The selected card names the last row captured already");
                Check(!InventoryScraper.HasWhiteFrame(page, cells[15]), "and the plain card above it is not taken for it");

                // A frame has its three sides: white along two is something else.
                using (var g = Graphics.FromImage(page))
                {
                    g.FillRectangle(Brushes.White, cells[8].Left - 7, cells[8].Top - 7, 3, cells[8].Height + 14);
                    g.FillRectangle(Brushes.White, cells[8].Left - 7, cells[8].Top - 7, cells[8].Width + 12, 3);
                }
                Check(!InventoryScraper.HasWhiteFrame(page, cells[8]), "White along two sides of a card is no frame");

                // A white region lying over the grid is no frame either.
                using (var g = Graphics.FromImage(page))
                    g.FillRectangle(Brushes.White, cells[14].Left - 30, cells[14].Top - 30, cells[15].Right - cells[14].Left + 60, cells[14].Height + 60);
                Check(!InventoryScraper.HasWhiteFrame(page, cells[15]), "A white region over the grid has no frame in it");

                // A grid that could not scroll shows the cards it showed: half of them agreeing is
                // enough, as a tooltip may cover the rest.
                Color[][] before = InventoryScraper.SampleCells(page, cells);
                Check(!InventoryScraper.SameCells(null, before), "A first page has nothing to be the same as");
                Check(InventoryScraper.SameCells(before, before), "A grid against itself did not move");
                using (var turned = new Bitmap(page))
                {
                    using (var g = Graphics.FromImage(turned))
                    using (var other = new SolidBrush(Color.FromArgb(90, 60, 160)))
                        for (int cell = 0; cell < 20; cell++) g.FillRectangle(other, cells[cell]);
                    Check(!InventoryScraper.SameCells(before, InventoryScraper.SampleCells(turned, cells)), "A page turned shows other cards");
                }
                using (var covered = new Bitmap(page))
                {
                    using (var g = Graphics.FromImage(covered))
                    {
                        g.FillRectangle(Brushes.White, cells[0].Left - 30, cells[0].Top - 30, cells[0].Width + 60, cells[0].Height + 60);
                        g.FillRectangle(Brushes.White, cells[9].Left - 30, cells[9].Top - 30, cells[9].Width + 60, cells[9].Height + 60);
                    }
                    Check(InventoryScraper.SameCells(before, InventoryScraper.SampleCells(covered, cells)), "A tooltip over two cards does not turn a page");
                }
            }
        }

        private static List<Rectangle> Grid()
        {
            var cells = new List<Rectangle>();
            for (int row = 0; row < 4; row++)
                for (int column = 0; column < 8; column++)
                    cells.Add(new Rectangle(120 + column * 147, 185 + row * 178, 126, 154));
            return cells;
        }

        // The frame the game draws: a white line a few pixels outside the cell the grid detection drew.
        private static void DrawFrame(Bitmap page, Rectangle cell)
        {
            using (var g = Graphics.FromImage(page))
            {
                g.FillRectangle(Brushes.White, cell.Left - 7, cell.Top - 7, 3, cell.Height + 14);
                g.FillRectangle(Brushes.White, cell.Left - 7, cell.Top - 7, cell.Width + 12, 3);
                g.FillRectangle(Brushes.White, cell.Right - 4, cell.Top - 7, 3, cell.Height + 14);
            }
        }

        // The frames a scan saved, with the cells its grid detection drew in green. Every page but
        // the last follows a whole-page scroll, so no row was captured already on it. The last
        // page is the one the scroll fell short on, where it did.
        private static void PageCaptureReplay(string directory, int? lastPageSelectedRow)
        {
            var frames = Directory.EnumerateFiles(directory, "ArtifactsInventory*_8x4 - weight 0.png")
                .OrderBy(path => int.Parse(Path.GetFileName(path).Split(new[] { "Inventory", "_" }, StringSplitOptions.None)[1])).ToList();
            Check(frames.Count > 1, "Saved artifact pages were found in " + directory);
            Color[][] previous = null;
            // From the second page on, the pointer rests on the last cell and lights its card the
            // same way. On saved frames the drawn grid lies over that card's frame, so the frames
            // recognized there are counted, not asked for.
            int pointerFrames = 0;
            for (int index = 0; index < frames.Count; index++)
            {
                string name = Path.GetFileName(frames[index]);
                using (var frame = new Bitmap(frames[index]))
                {
                    List<Rectangle> cells = OutlinedCells(frame);
                    Equal(32, cells.Count, name + " shows the cells the detection drew");
                    Color[][] current = InventoryScraper.SampleCells(frame, cells);
                    int selected = InventoryScraper.SelectedRow(frame, cells, 8);
                    bool moved = !InventoryScraper.SameCells(previous, current);
                    previous = current;
                    Console.WriteLine("  REPLAY {0}: card still selected in row {1}{2}", name, selected, moved ? "" : ", the grid did not move");
                    Check(moved, "The scroll moved the grid before " + name);
                    if (index < frames.Count - 1)
                        Equal(-1, selected, "After a whole-page scroll no row was captured already: " + name);
                    else if (lastPageSelectedRow.HasValue)
                        Equal(lastPageSelectedRow.Value, selected, "The card still selected on the last page is in row");
                    if (index > 0 && InventoryScraper.HasWhiteFrame(frame, cells[31])) pointerFrames++;
                }
            }
            Console.WriteLine("  REPLAY {0} pages; the pointer's frame recognized under the drawn grid on {1}", frames.Count, pointerFrames);
        }

        // The cells the grid detection drew on a saved frame, in green, row by row.
        private static List<Rectangle> OutlinedCells(Bitmap frame)
        {
            bool Green(int x, int y)
            {
                Color color = frame.GetPixel(x, y);
                return color.G > 90 && color.G < 170 && color.R < 50 && color.B < 50;
            }
            var drawnRows = new List<int>();
            var drawnColumns = new List<int>();
            for (int y = 0; y < frame.Height; y++)
            {
                int green = 0;
                for (int x = 0; x < frame.Width; x += 2) if (Green(x, y)) green++;
                if (green > 300) drawnRows.Add(y);
            }
            for (int x = 0; x < frame.Width; x++)
            {
                int green = 0;
                for (int y = 0; y < frame.Height; y += 2) if (Green(x, y)) green++;
                if (green > 150) drawnColumns.Add(x);
            }
            List<int> rows = Lines(drawnRows), columns = Lines(drawnColumns);
            Check(rows.Count == 8 && columns.Count == 16, "The detection drew four rows and eight columns ("
                + rows.Count / 2 + ", " + columns.Count / 2 + ").");
            var cells = new List<Rectangle>();
            for (int row = 0; row < 4; row++)
                for (int column = 0; column < 8; column++)
                    cells.Add(new Rectangle(columns[2 * column], rows[2 * row], columns[2 * column + 1] - columns[2 * column],
                        rows[2 * row + 1] - rows[2 * row]));
            return cells;
        }

        // Neighbouring pixels of one drawn line give the line's place.
        private static List<int> Lines(List<int> pixels)
        {
            var lines = new List<int>();
            int sum = 0, count = 0, last = -100;
            foreach (int pixel in pixels)
            {
                if (pixel - last > 4 && count > 0)
                {
                    lines.Add(sum / count);
                    sum = 0;
                    count = 0;
                }
                sum += pixel;
                count++;
                last = pixel;
            }
            if (count > 0) lines.Add(sum / count);
            return lines;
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
    }
}
