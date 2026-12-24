using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using WindowsInput.Native;

namespace InventoryKamera
{
    /// <summary>The keys, captures and focus that entering the inventory needs; the game supplies them.</summary>
    internal interface IInventoryNavigationInput
    {
        Bitmap Capture();
        bool Refocus(out string reason);
        void PressKey(VirtualKeyCode key);
        void Wait(int milliseconds);
    }

    /// <summary>The screen was not recognized, or Windows would not focus the game: no key was sent into it.</summary>
    internal sealed class InventoryNavigationException : InvalidOperationException
    {
        public string Context { get; }
        public string EvidencePath { get; }

        public InventoryNavigationException(string context, string evidencePath, string reason)
            : base("The inventory could not be opened during " + context + ": " + reason
                + (evidencePath == null ? string.Empty : " Evidence: " + evidencePath))
        {
            Context = context;
            EvidencePath = evidencePath;
        }
    }

    /// <summary>
    /// Entry into the inventory. A scan starts from whatever screen the player left the game on,
    /// so the screen is read before a key is sent: the Paimon menu is closed, the world needs
    /// nothing, and any other screen is left with a bounded number of Escape presses. A screen
    /// that stays unrecognized, or a game window Windows will not bring to the front, ends the
    /// entry with an exception: keys are never sent into a screen that was not recognized.
    /// </summary>
    internal sealed class InventoryNavigation
    {
        private const int MaximumEntryEscapes = 3;
        private const int MaximumPageAttempts = 3;
        private const int PageRetryWait = 650;

        private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

        private readonly IInventoryNavigationInput input;
        private readonly Func<Bitmap, CharacterScreenRecognition> readScreen;
        private Bitmap lastFrame;

        public InventoryNavigation(IInventoryNavigationInput navigationInput = null,
            Func<Bitmap, CharacterScreenRecognition> recognizer = null)
        {
            input = navigationInput ?? new NativeInput();
            readScreen = recognizer ?? CharacterScreenRecognizer.Read;
        }

        /// <summary>
        /// Opens the inventory, selects its page and reads the item count. The count is what
        /// proves the page is on screen: while it cannot be read, the page is entered again.
        /// </summary>
        /// <exception cref="FormatException">The page's item count could not be read on the last attempt.</exception>
        /// <exception cref="InventoryNavigationException">The inventory could not be entered.</exception>
        public int OpenPage(string context, Action selectPage, Func<int> readCount)
        {
            for (int attempt = 1; attempt < MaximumPageAttempts; attempt++)
            {
                try
                {
                    return EnterPage(context, attempt, selectPage, readCount);
                }
                catch (FormatException ex)
                {
                    Logger.Warn(ex, "The inventory page is not on screen during {0} (attempt {1} of {2}); entering it again",
                        context, attempt, MaximumPageAttempts);
                    input.Wait(PageRetryWait);
                }
            }
            // The last attempt: a page whose count still cannot be read fails the part of the scan.
            return EnterPage(context, MaximumPageAttempts, selectPage, readCount);
        }

        private int EnterPage(string context, int attempt, Action selectPage, Func<int> readCount)
        {
            OpenInventory(context + ", page attempt " + attempt);
            selectPage();
            return readCount();
        }

        /// <summary>Opens the inventory from the screen the game is on.</summary>
        /// <exception cref="InventoryNavigationException">The inventory could not be entered.</exception>
        public void OpenInventory(string context)
        {
            try
            {
                OpenInventoryOnce(context);
            }
            finally
            {
                lastFrame?.Dispose();
                lastFrame = null;
            }
        }

        private void OpenInventoryOnce(string context)
        {
            if (!input.Refocus(out string reason))
                throw Failure(context, null, "the game window could not be brought to the front ("
                    + reason.TrimEnd('.') + "). Leave the game on the Paimon menu and start the scan again.");

            CharacterScreenRecognition current = Read(context + " before entry");
            for (int escapes = 0; escapes < MaximumEntryEscapes && !IsEntryScreen(current.State); escapes++)
            {
                // One Escape leaves one screen: an inventory or menu page that is open, a character page, a detail over it.
                Logger.Info("The game is on {0} during {1}; one Escape to reach the Paimon menu or the world",
                    current.State == CharacterScreenState.Unknown ? "an unrecognized screen" : "the " + current.State + " screen", context);
                input.PressKey(Navigation.escapeKey);
                current = Read(context + " after Escape " + (escapes + 1));
            }

            if (!IsEntryScreen(current.State))
                throw Failure(context, current, "the game is on a screen that is neither the Paimon menu nor the world, and "
                    + MaximumEntryEscapes + " Escape presses did not reach one. Leave the game on the Paimon menu and start the scan again.");

            if (current.State == CharacterScreenState.PaimonMenu)
            {
                Logger.Debug("Closing the Paimon menu during {0}", context);
                input.PressKey(Navigation.escapeKey);
            }
            else
                Logger.Info("Opening the inventory from the world during {0}: the game was not on the Paimon menu", context);
            input.PressKey(Navigation.inventoryKey);
        }

        private static bool IsEntryScreen(CharacterScreenState state)
        {
            return state == CharacterScreenState.PaimonMenu || state == CharacterScreenState.Gameplay;
        }

        // The frame of a screen that was not recognized is kept for the evidence of a failure.
        private CharacterScreenRecognition Read(string context)
        {
            Bitmap frame = input.Capture();
            try
            {
                CharacterScreenRecognition current = readScreen(frame)
                    ?? new CharacterScreenRecognition { State = CharacterScreenState.Unknown, Evidence = "The recognizer returned no state." };
                Logger.Debug("Screen during {0}: {1}; {2}", context, current.State, current.Evidence);
                if (current.State == CharacterScreenState.Unknown)
                {
                    lastFrame?.Dispose();
                    lastFrame = frame;
                }
                else
                    frame.Dispose();
                return current;
            }
            catch
            {
                frame.Dispose();
                throw;
            }
        }

        private InventoryNavigationException Failure(string context, CharacterScreenRecognition current, string reason)
        {
            string path = lastFrame == null ? null : SaveEvidence(context, current);
            Logger.Warn("Inventory entry blocked during {0}: {1}; observed {2}; recognition {3}; evidence {4}", context, reason,
                current?.State ?? CharacterScreenState.Unknown, current?.Evidence ?? "unavailable", path ?? "unavailable");
            return new InventoryNavigationException(context, path, reason);
        }

        private string SaveEvidence(string context, CharacterScreenRecognition current)
        {
            try
            {
                string directory = Path.GetFullPath(Path.Combine("logging", "inventory"));
                Directory.CreateDirectory(directory);
                string name = Regex.Replace(context ?? "unknown", "[^A-Za-z0-9_-]", "_", RegexOptions.None, RegexTimeouts.RegexTimeout);
                if (name.Length > 90) name = name.Substring(0, 90);
                string path = Path.Combine(directory, DateTime.UtcNow.ToString("yyyyMMdd_HHmmssfff", CultureInfo.InvariantCulture)
                    + "_" + name + "_" + current.State + ".png");
                lastFrame.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                return path;
            }
            catch (ThreadAbortException) { throw; }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Could not save inventory navigation evidence");
                return null;
            }
        }

        private sealed class NativeInput : IInventoryNavigationInput
        {
            public Bitmap Capture()
            {
                return Navigation.CaptureWindow();
            }

            public bool Refocus(out string reason)
            {
                return Navigation.TryRefocusGame(out reason);
            }

            public void PressKey(VirtualKeyCode key)
            {
                Navigation.sim.Keyboard.KeyPress(key);
                Navigation.SystemWait(Navigation.Speed.UI);
            }

            public void Wait(int milliseconds)
            {
                Navigation.Wait(milliseconds);
            }
        }
    }
}
