using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using InventoryKamera.Properties;
using InventoryKamera.ui;

namespace InventoryKamera
{
    public partial class MainForm
    {
        private const string ScanResultsTip =
            "Open a window that lists everything the last scan found: characters with their weapon and artifacts, weapons, artifacts by set, materials and achievements. Type to filter it, or open a scan that was saved before.";
        private const string StartScanTip = "Start scanning with the items and filters chosen on the window. Leave the game on the Paimon menu.";
        private const string StopScanTip = "Stop the scan that is running. Enter stops it from anywhere.";

        private ScanResultsForm scanResultsForm;
        private Button viewResultsButton;
        private ToolStripMenuItem scanToggleMenuItem;
        private ToolStripMenuItem exportMenuItem;
        private ToolStripMenuItem checkUpdatesMenuItem;

        // The designer holds the File and Options menus. Their items are arranged here,
        // and View, Scan and Help are added, in the order a reader looks for them.
        private void InitializeMenus()
        {
            var file = fileToolStripMenuItem;
            var options = keysToolStripMenuItem;

            exportMenuItem = MenuItem("ExportMenuItem", "&Export Scanned Data…",
                "Save what the last scan found, or copy it for Genshin Optimizer.",
                (sender, args) => { if (ManualExportButton.Enabled) ManualExportButton.PerformClick(); });
            var openLogFolder = MenuItem("OpenLogFolderMenuItem", "Open &Log Folder",
                "Open the folder with the scan logs and captured screenshots in Windows Explorer.", OpenLogFolder);
            file.DropDownItems.Clear();
            file.DropDownItems.Add(exportMenuItem);
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(openExportFolderMenuItem);
            file.DropDownItems.Add(openLogFolder);
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(Quit_MenuItem);

            // The keys are of another kind than the updates and the folder, so they get a line between.
            options.DropDownItems.Insert(3, new ToolStripSeparator());
            var catalog = options.DropDownItems.Find("UpdateAchievementCatalogMenuItem", true);
            int executables = options.DropDownItems.IndexOf(updateExecutablesToolStripMenuItem);
            if (catalog.Length > 0 && executables >= 0)
            {
                options.DropDownItems.Remove(catalog[0]);
                options.DropDownItems.Insert(executables, catalog[0]);
            }
            options.DropDownItems.Add(new ToolStripSeparator());
            options.DropDownItems.Add(MenuItem("OpenSettingsFolderMenuItem", "Open &Settings Folder",
                "Open the folder that keeps your settings. Its settings.json can be kept as a backup, or removed to start over.",
                (sender, args) => OpenSettingsFolder()));

            var view = new ToolStripMenuItem("&View") { Name = "ViewMenu" };
            view.DropDownItems.Add(MenuItem("ScanResultsMenuItem", "Scan &Results…", Keys.Control | Keys.R, ScanResultsTip,
                (sender, args) => ShowScanResults()));
            var scanLog = new ToolStripMenuItem("Scan &Log")
            {
                Name = "ScanLogMenuItem", CheckOnClick = true, ShortcutKeys = Keys.Control | Keys.L,
                ToolTipText = "Show the log of the scan under the controls, or hide it."
            };
            scanLog.CheckedChanged += (sender, args) =>
            {
                if (showLogsToggle.Checked != scanLog.Checked) showLogsToggle.Checked = scanLog.Checked;
            };
            showLogsToggle.CheckedChanged += (sender, args) =>
            {
                if (scanLog.Checked != showLogsToggle.Checked) scanLog.Checked = showLogsToggle.Checked;
            };
            view.DropDownItems.Add(scanLog);
            var alwaysOnTop = new ToolStripMenuItem("&Always on Top")
            {
                Name = "AlwaysOnTopMenuItem", CheckOnClick = true, Checked = Properties.Settings.Default.AlwaysOnTop,
                ToolTipText = "Keep this window in front of the game and every other window."
            };
            alwaysOnTop.CheckedChanged += (sender, args) =>
            {
                TopMost = alwaysOnTop.Checked;
                Properties.Settings.Default.AlwaysOnTop = alwaysOnTop.Checked;
            };
            TopMost = alwaysOnTop.Checked;
            view.DropDownItems.Add(alwaysOnTop);

            var scan = new ToolStripMenuItem("&Scan") { Name = "ScanMenu" };
            scanToggleMenuItem = MenuItem("ScanToggleMenuItem", "&Start Scan", Keys.F5, StartScanTip, ToggleScan);
            scan.DropDownItems.Add(scanToggleMenuItem);

            var help = new ToolStripMenuItem("&Help") { Name = "HelpMenu" };
            help.DropDownItems.Add(MenuItem("QuickStartMenuItem", "&Quick Start", Keys.F1,
                "The first steps, in the README: what to pick, where to leave the game, how to export.",
                (sender, args) => WebLink.Open(this, WebLink.QuickStart)));
            help.DropDownItems.Add(MenuItem("DocumentationMenuItem", "&Documentation",
                "The guides in the repository: scanning, lookup tables, data updates and releases.",
                (sender, args) => WebLink.Open(this, WebLink.Documentation)));
            help.DropDownItems.Add(MenuItem("ReportIssueMenuItem", "&Report an Issue",
                "Open a new issue on GitHub. A zip of the logging folder is the most useful thing to attach.",
                (sender, args) => WebLink.Open(this, WebLink.NewIssue)));
            help.DropDownItems.Add(new ToolStripSeparator());
            checkUpdatesMenuItem = MenuItem("CheckUpdatesMenuItem", "&Check for Updates…",
                "Ask GitHub whether a newer release of Inventory Kamera is out.", CheckForUpdates);
            help.DropDownItems.Add(checkUpdatesMenuItem);
            help.DropDownItems.Add(new ToolStripSeparator());
            help.DropDownItems.Add(MenuItem("AboutMenuItem", "&About Inventory Kamera",
                "The version, the game data it uses, and where to find the project.", ShowAbout));

            menuStrip1.Items.Insert(1, view);
            menuStrip1.Items.Insert(2, scan);
            menuStrip1.Items.Add(help);
            ScanStateChanged();
        }

        private static ToolStripMenuItem MenuItem(string name, string text, string tip, EventHandler onClick)
        {
            var item = new ToolStripMenuItem(text) { Name = name, ToolTipText = tip };
            item.Click += onClick;
            return item;
        }

        private static ToolStripMenuItem MenuItem(string name, string text, Keys shortcut, string tip, EventHandler onClick)
        {
            var item = MenuItem(name, text, tip, onClick);
            item.ShortcutKeys = shortcut;
            return item;
        }

        private void ToggleScan(object sender, EventArgs e)
        {
            if (running) StopRunningScan();
            else StartScan_Button.PerformClick();
        }

        private void ShowAbout(object sender, EventArgs e)
        {
            using (var about = new AboutBox(this)) about.ShowDialog(this);
        }

        private static void OpenSettingsFolder()
        {
            try
            {
                string directory = JsonUserSettingsProvider.SettingsDirectory;
                Directory.CreateDirectory(directory);
                Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
            }
            catch (Exception ex) { Logger.Error(ex, "[FAILURE] Could not open the settings folder"); }
        }

        // Asks GitHub again. The check made at startup only speaks when it finds an update.
        private async void CheckForUpdates(object sender, EventArgs e)
        {
            checkUpdatesMenuItem.Enabled = false;
            try { await CheckForKameraUpdatesAsync(true); }
            finally { checkUpdatesMenuItem.Enabled = true; }
        }

        #region Scan Results window

        // Where the exports are written: the folder typed into the window, or the one it falls back to.
        private string OutputDirectory => string.IsNullOrWhiteSpace(OutputPath_TextBox.Text)
            ? Path.Combine(Directory.GetCurrentDirectory(), "GenshinData")
            : OutputPath_TextBox.Text;

        private void ShowScanResults()
        {
            if (scanResultsForm == null || scanResultsForm.IsDisposed)
                scanResultsForm = new ScanResultsForm { Icon = Icon };
            // Read each time: the folder on the window may have changed since the window was last opened.
            scanResultsForm.OutputDirectory = OutputDirectory;
            RefreshScanResults();
            // Show(owner) refuses a window that is up already: that one is brought to the front instead.
            if (!scanResultsForm.Visible) scanResultsForm.Show(this);
            if (scanResultsForm.WindowState == FormWindowState.Minimized) scanResultsForm.WindowState = FormWindowState.Normal;
            scanResultsForm.Activate();
        }

        // On the UI thread, whenever a scan starts or ends.
        private void ScanStateChanged()
        {
            bool busy = running;
            scanToggleMenuItem.Text = busy ? "&Stop Scan" : "&Start Scan";
            scanToggleMenuItem.ToolTipText = busy ? StopScanTip : StartScanTip;
            exportMenuItem.Enabled = !busy && data != null && data.HasData;
            RefreshScanResults();
        }

        private void RefreshScanResults()
        {
            if (scanResultsForm == null || scanResultsForm.IsDisposed) return;
            // The scanner appends to its lists from worker threads, so they are read only between scans.
            scanResultsForm.SetSnapshot(running || data == null ? null : ScanSnapshot.Capture(data, DateTime.Now));
        }

        #endregion
    }
}
