using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using WindowsInput.Native;

namespace InventoryKamera.Tests
{
    /// <summary>Offline traces of the inventory entry, and an optional replay of saved frames. No game input.</summary>
    internal static class InventoryNavigationTests
    {
        private static int passed, failed;

        private static int Main(string[] args)
        {
            string paimon = null, inventory = null;
            for (int index = 0; index < args.Length; ++index)
            {
                if (index + 1 >= args.Length || (args[index] != "--paimon-screenshot" && args[index] != "--inventory-screenshot"))
                {
                    Console.Error.WriteLine("Usage: InventoryNavigationTests.exe [--paimon-screenshot <saved Paimon menu>] [--inventory-screenshot <saved inventory page>]");
                    return 2;
                }
                if (args[index] == "--paimon-screenshot") paimon = args[++index];
                else inventory = args[++index];
            }
            Run("From the Paimon menu, Escape then the inventory key opens the inventory", FromThePaimonMenu);
            Run("From the world, the inventory key is pressed without an Escape first", FromTheWorld);
            Run("An open inventory or another page is left with Escape presses until a known screen is read", FromAnotherScreen);
            Run("A screen that stays unrecognized stops the entry before the inventory key", UnrecognizedScreen);
            Run("A game window that cannot be focused is sent no key and is not captured", UnfocusedGame);
            Run("A page whose item count cannot be read is entered again", PageRetried);
            Run("A page that never opens fails with the item count's own message after the last attempt", PageNeverOpens);
            Run("A screen that cannot be entered ends the page at once", EntryFailureEndsPage);
            Run("A failed part is a flagged line of its group and counts as no record", FailuresInTheResults);
            Run("A scan without failures shows no such line", NoFailuresInTheResults);
            if (paimon != null)
                Run("A saved Paimon menu is recognized, then closed before the inventory key", () => Replay(paimon, CharacterScreenState.PaimonMenu));
            if (inventory != null)
                Run("A saved inventory page is not mistaken for the Paimon menu or the world", () => Replay(inventory, CharacterScreenState.Unknown));
            Console.WriteLine("Inventory navigation regressions: {0} passed, {1} failed.", passed, failed);
            return failed == 0 ? 0 : 1;
        }

        private static void Run(string description, Action action)
        {
            try { action(); ++passed; Console.WriteLine("PASS " + description); }
            catch (Exception exception)
            {
                ++failed;
                Console.Error.WriteLine("FAIL " + description + ": " + exception.GetBaseException().Message);
            }
        }

        private static void FromThePaimonMenu()
        {
            var game = new FakeInput(CharacterScreenState.PaimonMenu, CharacterScreenState.Gameplay);
            new InventoryNavigation(game, game.Read).OpenInventory("test");
            Keys(game, Navigation.escapeKey, Navigation.inventoryKey);
            Equal(1, game.Refocuses, "The game is focused once before the entry.");
            Equal(1, game.Captures, "The screen is read once, before the entry; the page's item count is what proves the inventory opened.");
        }

        // The screen a scan starts from when the player did not leave the game on the Paimon menu.
        // Pressing Escape there opens the menu, which does not answer the inventory key.
        private static void FromTheWorld()
        {
            var game = new FakeInput(CharacterScreenState.Gameplay);
            new InventoryNavigation(game, game.Read).OpenInventory("test");
            Keys(game, Navigation.inventoryKey);
            Equal(1, game.Captures, "A recognized world needs one capture.");
        }

        private static void FromAnotherScreen()
        {
            var game = new FakeInput(CharacterScreenState.Unknown, CharacterScreenState.PaimonMenu, CharacterScreenState.Gameplay);
            new InventoryNavigation(game, game.Read).OpenInventory("test");
            Keys(game, Navigation.escapeKey, Navigation.escapeKey, Navigation.inventoryKey);
            // An open inventory closes to the world directly.
            var direct = new FakeInput(CharacterScreenState.Attributes, CharacterScreenState.Gameplay);
            new InventoryNavigation(direct, direct.Read).OpenInventory("test");
            Keys(direct, Navigation.escapeKey, Navigation.inventoryKey);
        }

        private static void UnrecognizedScreen()
        {
            var game = new FakeInput(CharacterScreenState.Unknown);
            try
            {
                new InventoryNavigation(game, game.Read).OpenInventory("weapon inventory scan, test");
                throw new InvalidOperationException("An unrecognized screen must end the entry.");
            }
            catch (InventoryNavigationException exception)
            {
                Check(exception.Message.Contains("weapon inventory scan, test"), "The failure names where it happened: " + exception.Message);
                Check(exception.Message.Contains("Paimon menu"), "The failure says what to do: " + exception.Message);
            }
            Keys(game, Navigation.escapeKey, Navigation.escapeKey, Navigation.escapeKey);
            Equal(4, game.Captures, "One capture before the entry and one after each of three Escape presses.");
        }

        private static void UnfocusedGame()
        {
            var game = new FakeInput(CharacterScreenState.PaimonMenu) { FocusAvailable = false };
            try
            {
                new InventoryNavigation(game, game.Read).OpenInventory("test");
                throw new InvalidOperationException("A game window that cannot be focused must end the entry.");
            }
            catch (InventoryNavigationException exception)
            {
                Check(exception.Message.Contains("Windows did not focus the game window"), "The failure says why: " + exception.Message);
            }
            Keys(game);
            Equal(0, game.Captures, "Nothing is captured of a window that is not in front.");
        }

        private static void PageRetried()
        {
            // The menu does not answer the inventory key, so each attempt finds it again.
            var game = new FakeInput(CharacterScreenState.PaimonMenu, CharacterScreenState.PaimonMenu, CharacterScreenState.PaimonMenu);
            int selected = 0;
            Func<int> readCount = () =>
            {
                if (++selected < 3) throw new FormatException("Unable to locate Weapons item count.");
                return 878;
            };
            int count = new InventoryNavigation(game, game.Read).OpenPage("weapon inventory scan", () => { }, readCount);
            Equal(878, count, "The count of the attempt on which the page opened.");
            Equal(3, selected, "The page is selected and read again until its count reads.");
            Keys(game, Navigation.escapeKey, Navigation.inventoryKey, Navigation.escapeKey, Navigation.inventoryKey, Navigation.escapeKey, Navigation.inventoryKey);
            Equal(2, game.Waits.Count, "A pause precedes each new attempt.");
        }

        private static void PageNeverOpens()
        {
            var game = new FakeInput(CharacterScreenState.PaimonMenu, CharacterScreenState.Gameplay);
            int selected = 0;
            Func<int> readCount = () => { ++selected; throw new FormatException("Unable to locate Weapons item count."); };
            try
            {
                new InventoryNavigation(game, game.Read).OpenPage("weapon inventory scan", () => { }, readCount);
                throw new InvalidOperationException("A page that never opens must fail.");
            }
            catch (FormatException exception) { Equal("Unable to locate Weapons item count.", exception.Message, "The last attempt's own failure is what the scan reports."); }
            Equal(3, selected, "A bounded number of attempts.");
        }

        private static void EntryFailureEndsPage()
        {
            var game = new FakeInput(CharacterScreenState.Unknown);
            int selected = 0;
            try
            {
                new InventoryNavigation(game, game.Read).OpenPage("material inventory scan", () => ++selected, () => 0);
                throw new InvalidOperationException("A screen that cannot be entered must fail the page.");
            }
            catch (InventoryNavigationException) { }
            Equal(0, selected, "Nothing is selected on a screen that was not recognized.");
        }

        // The scan of a player whose weapon inventory could not be read: the weapons are the
        // ones the characters had equipped, and the results say that the inventory is missing.
        private static void FailuresInTheResults()
        {
            var facts = new ScanFacts { Failures = { new ScanFailure("Weapons", "Unable to locate Weapons item count."), new ScanFailure("Materials", "x") } };
            facts.Weapons.Add(new WeaponFacts { Key = "StaffOfHoma", Level = 90, Ascension = 6, Refinement = 1, Rarity = 5, Equipped = "HuTao" });
            ScanSnapshot snapshot = ScanSnapshot.FromFacts(facts, new DateTime(2026, 12, 21, 19, 34, 0), null, null);
            ResultNode weapons = snapshot.Roots.Single(root => root.Name == "Weapons");
            Equal(2, weapons.Children.Count, "The equipped weapon and the line that says the inventory is missing.");
            ResultNode flagged = weapons.Children[0];
            Check(flagged.Flagged && !flagged.Counted && flagged.Kind == ResultKind.Unresolved, "The line is flagged and counts as no record.");
            Equal("Not scanned", flagged.Name, "The line's name.");
            Check(flagged.Details.Any(line => line.Contains("Unable to locate Weapons item count.")), "The line holds the reason: " + string.Join(" | ", flagged.Details));
            Equal(1, weapons.RecordCount, "Only the equipped weapon is a record.");
            Equal(1, snapshot.RecordCount, "The snapshot counts records only.");
            // A part with nothing at all still gets its group, in its place before the achievements.
            facts.Achievements = null;
            facts.Failures.RemoveAt(0);
            ScanSnapshot empty = ScanSnapshot.FromFacts(facts, DateTime.Now, null, null);
            ResultNode materials = empty.Roots.Single(root => root.Name == "Materials");
            Equal(1, materials.Children.Count, "A failed part without items has only the line that says so.");
            Equal(0, materials.RecordCount, "It holds no record.");
        }

        private static void NoFailuresInTheResults()
        {
            var facts = new ScanFacts();
            facts.Weapons.Add(new WeaponFacts { Key = "StaffOfHoma", Level = 90, Ascension = 6, Refinement = 1, Rarity = 5 });
            ScanSnapshot snapshot = ScanSnapshot.FromFacts(facts, DateTime.Now, null, null);
            Check(!snapshot.Roots.Any(root => root.Children.Any(child => child.Kind == ResultKind.Unresolved)), "A scan without failures shows no flagged line.");
        }

        // A frame a real scan saved, read by the real recognizer; what follows is scripted.
        private static void Replay(string path, CharacterScreenState expected)
        {
            using (var frame = new Bitmap(path))
            {
                CharacterScreenRecognition result = CharacterScreenRecognizer.Read(frame);
                Equal(expected, result.State, Path.GetFileName(path) + ": " + result.Evidence);
            }
            var game = new FakeInput(CharacterScreenState.PaimonMenu, CharacterScreenState.Gameplay)
            {
                FirstRead = real =>
                {
                    using (var again = new Bitmap(path)) return CharacterScreenRecognizer.Read(again);
                }
            };
            new InventoryNavigation(game, game.Read).OpenInventory("replay " + Path.GetFileName(path));
            Equal(expected, game.Observed[0], "The entry reads the saved frame first.");
            if (expected == CharacterScreenState.PaimonMenu)
                Keys(game, Navigation.escapeKey, Navigation.inventoryKey);
            else
                Keys(game, Navigation.escapeKey, Navigation.escapeKey, Navigation.inventoryKey);
        }

        private static void Keys(FakeInput game, params VirtualKeyCode[] expected)
        {
            Equal(string.Join(",", expected.Select(key => key.ToString())), string.Join(",", game.Keys.Select(key => key.ToString())),
                "The keys sent, in order.");
        }

        private sealed class FakeInput : IInventoryNavigationInput
        {
            private readonly List<CharacterScreenState> screens;
            private int next;
            internal readonly List<VirtualKeyCode> Keys = new List<VirtualKeyCode>();
            internal readonly List<int> Waits = new List<int>();
            internal readonly List<CharacterScreenState> Observed = new List<CharacterScreenState>();
            internal Func<Bitmap, CharacterScreenRecognition> FirstRead;
            internal bool FocusAvailable = true;
            internal int Captures, Refocuses;

            internal FakeInput(params CharacterScreenState[] recognized)
            {
                screens = recognized.ToList();
            }

            public Bitmap Capture() { ++Captures; return new Bitmap(1280, 720); }
            public bool Refocus(out string reason)
            {
                ++Refocuses;
                reason = FocusAvailable ? null : "Windows did not focus the game window.";
                return FocusAvailable;
            }
            public void PressKey(VirtualKeyCode key) { Keys.Add(key); }
            public void Wait(int milliseconds) { Waits.Add(milliseconds); }

            // What each capture recognizes; the last screen stays until the entry moves on.
            internal CharacterScreenRecognition Read(Bitmap frame)
            {
                CharacterScreenState state;
                if (Captures == 1 && FirstRead != null)
                {
                    CharacterScreenRecognition real = FirstRead(frame);
                    Observed.Add(real.State);
                    return real;
                }
                if (next < screens.Count - 1) state = screens[next++];
                else state = screens[screens.Count - 1];
                Observed.Add(state);
                return new CharacterScreenRecognition { State = state, Evidence = "fake " + state };
            }
        }

        private static void Check(bool condition, string description) { if (!condition) throw new InvalidOperationException(description); }
        private static void Equal(object expected, object actual, string description)
        {
            if (!Equals(expected, actual)) throw new InvalidOperationException(description + ": expected " + (expected ?? "unknown") + ", actual " + (actual ?? "unknown"));
        }
    }
}
