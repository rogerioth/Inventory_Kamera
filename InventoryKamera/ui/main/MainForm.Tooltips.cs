using System;
using System.Windows.Forms;

namespace InventoryKamera
{
    public partial class MainForm
    {
        private const string TravelerNameTip =
            "The name you gave the Traveler (the main character) in game. The scanner needs it to attach the\n" +
            "right weapon and artifacts to the Traveler.\n" +
            "Leave it empty and the scanner reads the name from the character screen.";

        private const string WandererNameTip =
            "The custom name you chose for the Wanderer in game, if you renamed him.\n" +
            "It is used the same way as the Traveler's name.";

        private const string PhaseProgressTip =
            "Progress of the current scan step, named in the caption below the bar.\n" +
            "It counts what the scanner has looked at, such as weapon cards against the game's inventory total.\n" +
            "Results can keep arriving after the bar is full, because reading the text finishes in the background.";

        private const string LogExpandTip =
            "Give the log most of the window, to read it at length. The divider keeps the height it gives.";

        private const string LogRestoreTip =
            "Give the scanner its share of the window back.";

        private ToolTip tips;

        // One tooltip explains each control on the window. The scan pills are the
        // exception: their live counts are described by scanCounterHelp.
        private void InitializeTooltips()
        {
            tips = new ToolTip(components)
            {
                AutoPopDelay = 30000,
                InitialDelay = 400,
                ReshowDelay = 100,
                ShowAlways = true
            };

            // Scan
            Tip(StartScan_Button,
                "Start scanning Genshin Impact.\n" +
                "Leave the game on the Paimon menu (Esc), in English, in a windowed 16:9 or 16:10 view.\n" +
                "Don't touch the mouse or keyboard while it runs. Press Enter to stop at any time.");
            Tip(ProgramStatus_Label,
                "What the scanner is doing: Ready, Scanning <step>, Finished, or Stopped.\n" +
                "Red means the scan was stopped or failed. The log below has the details.");
            Tip(ScannerCancelInstructions_Label,
                "Enter stops a running scan immediately, even while another window is focused.\n" +
                "Whatever was collected so far can still be exported.");
            Tip(scanActivity, "Moves while a scan is running and fills up when it has finished.");
            Tip(scanPhaseProgress, PhaseProgressTip);
            Tip(scanPhaseCaption, PhaseProgressTip);
            Tip(Navigation_Label,
                "The last piece of the game screen the scanner captured to find its way around the menus.\n" +
                "It shows things like the inventory counter ('2450/2700'), the Mora balance, or the area used\n" +
                "to read the Traveler's name. Some captures are enlarged or color-inverted: the scanner\n" +
                "prepares them before reading the text.");
            Tip(Navigation_Image, tips.GetToolTip(Navigation_Label));

            // Preview
            Tip(WeaponArtifact_Label,
                "The item the scanner looked at last: a screenshot from the game and what it recognized in it.\n" +
                "Weapons and artifacts share this space. Achievements take it over during an achievement scan.");
            Tip(GearPictureBox,
                "Live screenshot of what the scanner is reading, exactly as captured from the game.\n" +
                "Weapons and artifacts: the item's detail card, the panel on the right of the inventory.\n" +
                "Achievements: the row being read.\n" +
                "It changes item by item during a scan and stays blank when nothing is being read.");
            Tip(ArtifactOutput_TextBox,
                "What the scanner recognized in the image on the left.\n" +
                "Weapons: ID, name, rarity, level (a + means ascended), refinement and lock.\n" +
                "Artifacts: ID, slot, set, rarity, level, main stat and substats.\n" +
                "Achievements: title, description, status and primogem reward.\n" +
                "'Needs review' marks a row the scanner could not read with confidence.");
            Tip(Character_Label, "Details of the character, or the material, the scanner is reading right now.");
            Tip(CharacterName_PictureBox,
                "The character's name and element, cropped from the top of the character screen.\n" +
                "While materials are scanned, this shows the item's name plate instead.");
            Tip(CharacterLevel_PictureBox,
                "The character's level ('90/90'), enlarged and contrast-enhanced so the text is easier to read.\n" +
                "While materials are scanned, this shows the item's quantity instead.");
            Tip(CharacterTalent1_PictureBox,
                "The level of the character's Normal Attack talent, as captured from the Talent screen.\n" +
                "The recognized number is listed in the text on the right.");
            Tip(CharacterTalent2_PictureBox,
                "The level of the character's Elemental Skill talent, as captured from the Talent screen.\n" +
                "The recognized number is listed in the text on the right.");
            Tip(CharacterTalent3_PictureBox,
                "The level of the character's Elemental Burst talent, as captured from the Talent screen.\n" +
                "The recognized number is listed in the text on the right.");
            Tip(CharacterOutput_TextBox,
                "What the scanner recognized about the character on the left: name and element, level,\n" +
                "constellation and talent levels.\n" +
                "While materials are scanned, it lists each material with its quantity and the Mora balance.");

            // Scan Items
            Tip(Weapons_CheckBox,
                "Scan the weapons in your inventory: type, level, ascension, refinement and lock of each one.");
            Tip(Artifacts_Checkbox,
                "Scan the artifacts in your inventory: set, slot, rarity, level, main stat and substats\n" +
                "of each one.");
            Tip(Characters_CheckBox,
                "Scan the character screen of every character: level, constellation, talents, and the\n" +
                "weapon and artifacts equipped.");
            Tip(CharDevItems_CheckBox,
                "Scan the 'Character Development Items' tab of the inventory and count each item,\n" +
                "such as EXP books and talent books.");
            Tip(Materials_CheckBox, "Scan the 'Materials' tab of the inventory and count each material.");
            Tip(achievementsCheckBox,
                "Scan every achievement category and export the completed ones for Paimon.moe, Seelie and\n" +
                "AkashaScanner. This takes a while: turn the other items off to scan achievements alone.");

            // Filters
            Tip(FilterCaption("Min. rarity"), "Ignore weapons and artifacts with fewer stars than this.");
            Tip(FilterCaption("Min. level"), "Ignore weapons and artifacts below this level.");
            Tip(FilterCaption("Equip"), "Keep track of which character has each item equipped.");
            Tip(FilterCaption("Weapons"), "These settings apply to weapons.");
            Tip(FilterCaption("Artifacts"), "These settings apply to artifacts.");
            Tip(WeaponRarityControl, "Weapons with fewer stars are skipped.");
            Tip(MinimumWeaponLevelControl, "Weapons below this level are skipped.");
            Tip(ArtifactRarityControl, "Artifacts with fewer stars are skipped.");
            Tip(numericUpDown1, "Artifacts below this level are skipped.");
            Tip(EquipWeaponsCheckBox,
                "Checked: the export says which character has each weapon equipped, so Genshin Optimizer\n" +
                "shows it on that character.\n" +
                "Unchecked: all weapons are exported as unequipped.");
            Tip(EquipArtifactsCheckBox,
                "Checked: the export says which character has each artifact equipped, so Genshin Optimizer\n" +
                "shows it on that character.\n" +
                "Unchecked: all artifacts are exported as unequipped.");

            // Names. The text grows a warning line when the name collides with a character.
            Tip(label1, TravelerNameTip);
            Tip(travelerNameTextBox, TravelerNameTip);
            Tip(label4, WandererNameTip);
            Tip(wandererNameTextBox, WandererNameTip);
            ValidateCustomName(travelerNameTextBox, EventArgs.Empty);
            ValidateCustomName(wandererNameTextBox, EventArgs.Empty);

            // Scanner
            Tip(Language_Label,
                "Language of the game's text. Only English is supported, because the text recognition\n" +
                "is trained on the English game.");
            Tip(Language_ComboBox, tips.GetToolTip(Language_Label));
            Tip(ScannerDelay_Label,
                "How long the scanner waits after each click or scroll before reading the screen.\n" +
                "Fast waits half the usual time, Slower the usual time, Slow half again as long.\n" +
                "Use Slow if items are skipped or read incorrectly.");
            Tip(ScannerDelay_TrackBar, tips.GetToolTip(ScannerDelay_Label));
            Tip(FastScannerDelay_Label, tips.GetToolTip(ScannerDelay_Label));
            Tip(MidScannerDelay_Label, tips.GetToolTip(ScannerDelay_Label));
            Tip(SlowScannerDelay_Label, tips.GetToolTip(ScannerDelay_Label));

            // Output
            Tip(FileLocation_Label,
                "Folder where the scan's JSON file is saved.\n" +
                "By default a 'GenshinData' folder next to the program.");
            Tip(OutputPath_TextBox, tips.GetToolTip(FileLocation_Label));
            Tip(FileSelectButton, "Choose another folder for the scan files.");
            Tip(button1, "Open the folder with the scan files in Windows Explorer.");
            Tip(viewResultsButton, ScanResultsTip);
            ManualExportButton.TextChanged += (sender, e) => UpdateExportButtonTip();
            UpdateExportButtonTip();

            // Footer links
            Tip(Github_Label, "The project on GitHub: documentation, source code and guides.");
            Tip(Releases_Label, "Download the latest version.");
            Tip(IssuesPage_Label,
                "Report a bug or ask for help on GitHub.\n" +
                "Attaching the 'logging' folder is the most useful thing you can include.");

            // Log panel
            Tip(showLogsToggle, "Show or hide the log of what the scanner is doing. It opens by itself when an error occurs.");
            Tip(logTitle, "The scanner's log: each step it performs, with warnings and errors marked in color.");
            Tip(logShowLabel, "Choose which kinds of messages are listed.");
            Tip(logInfoFilter, "Show information messages: each step the scanner performs.");
            Tip(logWarningFilter, "Show warnings: something unusual that the scanner worked around.");
            Tip(logErrorFilter, "Show errors: failures that need a look. A new error opens this panel automatically.");
            Tip(logAutoScroll,
                "Keep the newest lines in view. Scroll up to read earlier lines: following pauses until you\n" +
                "scroll back to the bottom or click the 'new lines' button.");
            Tip(logSummary, "Number of lines shown, and how many of them are warnings or errors.");
            Tip(logCopyButton, "Copy the lines shown to the clipboard, for a bug report.\nYou can also select text in the log and press Ctrl+C.");
            Tip(logClearButton, "Clear this view. The log files in the 'logging' folder are kept.");
            Tip(logFolderButton,
                "Open the folder with the complete log files.\n" +
                "Attach it when reporting a problem.");
            Tip(logExpandButton, LogExpandTip);
            Tip(logHideButton, "Hide the log. 'Show Logs' above it brings it back, and so does a new error.");
            Tip(logSplit.Grip,
                "Drag to give the log or the scanner more room. The log keeps its share when the window is resized.\n" +
                "Double-click to give the log most of the window, and again to bring the scanner back.\n" +
                "With the keyboard: the arrow keys move the divider, Home and End go all the way.");
            Tip(logText,
                "What the scanner is doing, newest line last. Time, message type (INFO, WARN, ERROR) and text;\n" +
                "warnings are amber and errors red.\n" +
                "The wheel scrolls it without a click; Shift and the wheel scroll sideways. Ctrl and the wheel change the text size.\n" +
                "Select text to copy it, or press Ctrl+A for all of it. Right-click for more: wrap long lines, copy, clear.");
            Tip(logNewLines, "Jump to the newest lines.");
            logContextMenu.Items[0].ToolTipText = "Copy the selected text, or everything shown when nothing is selected.";
            logContextMenu.Items[1].ToolTipText = "Select all the text shown.";
            logWrapItem.ToolTipText = "Break lines wider than the view, instead of scrolling sideways to read their ends.";
            logContextMenu.Items[5].ToolTipText = "Clear this view. The log files on disk are kept.";

            // Menu
            Quit_MenuItem.ToolTipText = "Close Inventory Kamera.";
            inventoryToolStripMenuItem.ToolTipText = "The key that opens the inventory in game.";
            inventoryToolStripTextBox.ToolTipText =
                "The key that opens the inventory in game. Click here and press the key if you have rebound it.";
            characterScreenToolStripMenuItem.ToolTipText = "The key that opens the character screen in game.";
            characterToolStripTextBox.ToolTipText =
                "The key that opens the character screen in game. Click here and press the key if you have rebound it.";
            characterSlot1KeyToolStripMenuItem.ToolTipText =
                "The key that switches to the first character of your party.\n" +
                "The scanner presses it to return to a known character when counting the roster.";
            slot1StripTextBox.ToolTipText = characterSlot1KeyToolStripMenuItem.ToolTipText;
            DatabaseUpdateMenuItem.ToolTipText =
                "Download the game data for the newest Genshin version: the names the scanner matches\n" +
                "against what it reads. Offered automatically after a game update.";
            openExportFolderMenuItem.ToolTipText = "Open the folder with the scan files in Windows Explorer.";
            updateExecutablesToolStripMenuItem.ToolTipText =
                "Choose which programs count as Genshin Impact. The scanner looks for a window of one of\n" +
                "them when a scan starts.\n" +
                "Use it if the game runs under another name and the scan reports 'Cannot find Genshin Impact process'.";
            ToolStripItem[] catalog = menuStrip1.Items.Find("UpdateAchievementCatalogMenuItem", true);
            if (catalog.Length > 0)
                catalog[0].ToolTipText =
                    "Download the current achievement list from Paimon.moe, used to recognize achievements\n" +
                    "and their rewards.";
        }

        private void Tip(Control control, string text)
        {
            if (control != null)
                tips.SetToolTip(control, text);
        }

        // The filter grid is built without names; find its captions by their text.
        private Label FilterCaption(string text)
        {
            foreach (Control control in WeaponRarityControl.Parent.Controls)
                if (control.Text == text) return control as Label;
            return null;
        }

        private void UpdateExportButtonTip()
        {
            if (tips == null) return;
            tips.SetToolTip(ManualExportButton, ManualExportButton.Text == "Export Scan Files"
                ? "Save the achievement report and the inventory file to the export folder.\n" +
                  "Available after a scan."
                : "Copy the scanned inventory to the clipboard and open the Genshin Optimizer website.\n" +
                  "Paste it there under Settings, then Import.\n" +
                  "Available after a scan.");
        }

        private void UpdateCustomNameTip(TextBox box, bool taken)
        {
            if (tips == null) return;
            string text = tips.GetToolTip(box);
            const string marker = "\n\n";
            int warning = text.IndexOf(marker, StringComparison.Ordinal);
            if (warning >= 0) text = text.Substring(0, warning);
            if (taken)
                text += marker + "'" + box.Text + "' is also the name of an existing character.\n" +
                    "Items may be equipped to the wrong one.";
            tips.SetToolTip(box, text);
        }
    }
}
