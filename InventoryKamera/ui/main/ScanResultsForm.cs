using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using InventoryKamera.Properties;
using InventoryKamera.ui;

namespace InventoryKamera
{
    /// <summary>
    /// Lists what a scan found in a window of its own. It works on a copy taken between
    /// scans: the scanner appends to its lists from worker threads while it runs.
    /// </summary>
    internal sealed class ScanResultsForm : Form
    {
        private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
        private static readonly Color FrameColor = Color.FromArgb(205, 209, 216);
        private static readonly Color TitleColor = Color.FromArgb(40, 44, 52);
        private const string NothingNote = "Nothing has been scanned yet.";
        private const string ScanningNote = "Scanning: the results appear here when the scan finishes.";

        private readonly ToolTip tips = new ToolTip { AutoPopDelay = 30000, InitialDelay = 400, ReshowDelay = 100, ShowAlways = true };
        private readonly FilterBox filter = new FilterBox();
        // Up only while a scan read from a file is on show.
        private readonly FlowLayoutPanel sourceBar;
        private readonly Label sourceText;
        private readonly FlowLayoutPanel toolbar;
        private readonly FlowLayoutPanel types;
        private readonly ResultTree tree = new ResultTree();
        private readonly Label empty;
        private readonly TextBox details;
        private readonly SplitContainer split;
        private readonly CheckBox detailsToggle;
        private readonly Label status;
        private readonly Label detailsHint;
        private readonly ContextMenuStrip menu;
        private string outputDirectory;
        // Top-level groups the reader folded away with the "Show" boxes.
        private readonly HashSet<string> hidden = new HashSet<string>(StringComparer.Ordinal);
        // The scan in memory, as of the end of the last one, and the one on show: that, or a saved one.
        private ScanSnapshot live = ScanSnapshot.Nothing(NothingNote);
        private ScanSnapshot loaded;
        // The one on show, which is the scan in memory until a saved one is opened. Set by the constructor.
        private ScanSnapshot snapshot;
        private IList<ResultView> views = new ResultView[0];
        private int detailsHeight = UiScale.Px(150);
        private bool detailsPlaced;
        private bool sizingFilter;

        public ScanResultsForm()
        {
            snapshot = live;
            Text = "Scan Results";
            Font = new Font("Segoe UI", 9F);
            BackColor = Color.FromArgb(240, 240, 240);
            FormBorderStyle = FormBorderStyle.Sizable;
            ShowInTaskbar = false;
            MinimizeBox = true;
            MaximizeBox = true;
            MinimumSize = new Size(UiScale.Px(560), UiScale.Px(400));
            ClientSize = new Size(UiScale.Px(920), UiScale.Px(600));
            StartPosition = FormStartPosition.CenterParent;
            KeyPreview = true;

            var root = new TableLayoutPanel
            {
                Name = "ResultsLayout", Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6,
                Margin = Padding.Empty, Padding = new Padding(UiScale.Px(12), UiScale.Px(10), UiScale.Px(12), UiScale.Px(10)), TabStop = false
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, UiScale.Px(8)));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            sourceBar = new FlowLayoutPanel
            {
                Name = "ResultsSource", Dock = DockStyle.Fill, AutoSize = true, WrapContents = true,
                BackColor = Color.FromArgb(232, 240, 250), Margin = new Padding(0, 0, 0, UiScale.Px(8)),
                Padding = new Padding(UiScale.Px(8), UiScale.Px(5), UiScale.Px(8), UiScale.Px(5)), TabStop = false, Visible = false
            };
            sourceBar.Controls.Add(new Label
            {
                Name = "SourceTitle", Text = "Saved scan", AutoSize = true, Font = new Font(Font.FontFamily, 9F, FontStyle.Bold),
                ForeColor = TitleColor, Margin = new Padding(0, 0, UiScale.Px(6), 0)
            });
            sourceText = new Label { Name = "SourceText", AutoSize = true, Margin = new Padding(0, 0, UiScale.Px(10), 0) };
            var back = new LinkLabel
            {
                Name = "BackToScanLink", Text = "Back to the current scan", AutoSize = true, TabStop = true, Margin = new Padding(0, 0, 0, 0)
            };
            back.LinkClicked += (sender, args) => ShowScan();
            sourceBar.Controls.Add(sourceText);
            sourceBar.Controls.Add(back);
            root.Controls.Add(sourceBar, 0, 0);

            // Both bars wrap onto another line when the window is narrow.
            toolbar = Flow("ResultsToolbar");
            toolbar.Controls.Add(filter);
            toolbar.Controls.Add(Command("ExpandAllButton", "Expand all", (sender, args) => tree.SetAll(true),
                "Unfold every line shown."));
            toolbar.Controls.Add(Command("CollapseAllButton", "Collapse all", (sender, args) => tree.SetAll(false),
                "Fold every line, leaving only the groups."));
            toolbar.Controls.Add(Command("CopyListButton", "Copy list", (sender, args) => CopyList(),
                "Copy the lines shown to the clipboard as a table, ready to paste into a spreadsheet."));
            detailsToggle = new CheckBox
            {
                Name = "DetailsToggle", Text = "Details", Appearance = Appearance.Button, AutoSize = true, Checked = true,
                Margin = new Padding(0, 0, UiScale.Px(8), UiScale.Px(8)), TabIndex = 4, AccessibleName = "Show details"
            };
            detailsToggle.CheckedChanged += (sender, args) =>
            {
                split.Panel2Collapsed = !detailsToggle.Checked;
                if (detailsToggle.Checked) SetDetailsHeight();
            };
            toolbar.Controls.Add(detailsToggle);
            // Last, so that the bars wrap onto two lines and not three when the window is narrow.
            toolbar.Controls.Add(Command("OpenScanButton", "Open scan…", (sender, args) => OpenSaved(),
                "Open a scan that was saved in the output folder. They are listed by their time and size."));
            toolbar.ClientSizeChanged += (sender, args) => SizeFilter();
            root.Controls.Add(toolbar, 0, 1);

            types = Flow("ResultTypes");
            root.Controls.Add(types, 0, 2);

            split = new SplitContainer
            {
                Name = "ResultsSplit", Dock = DockStyle.Fill, Orientation = Orientation.Horizontal,
                FixedPanel = FixedPanel.Panel2, SplitterWidth = UiScale.Px(6),
                Panel1MinSize = UiScale.Px(90), Panel2MinSize = UiScale.Px(70), BackColor = BackColor
            };
            // Only a drag by the reader: the first layout also moves the splitter.
            split.SplitterMoved += (sender, args) => { if (detailsPlaced) detailsHeight = split.Panel2.Height; };
            var surface = new Panel
            {
                Name = "ResultsSurface", Dock = DockStyle.Fill, BackColor = Color.White,
                Padding = new Padding(1), Margin = Padding.Empty
            };
            surface.Paint += (sender, args) =>
            {
                using (var pen = new Pen(FrameColor)) args.Graphics.DrawRectangle(pen, 0, 0, surface.Width - 1, surface.Height - 1);
            };
            tree.Dock = DockStyle.Fill;
            tree.AfterSelect += (sender, args) => UpdateDetails();
            tree.CopyPressed += (sender, args) => CopySelection();
            empty = new Label
            {
                Name = "ResultsEmpty", Dock = DockStyle.Fill, AutoSize = false, BackColor = Color.White,
                ForeColor = SystemColors.GrayText, TextAlign = ContentAlignment.MiddleCenter, Text = snapshot.Note
            };
            surface.Controls.Add(tree);
            surface.Controls.Add(empty);
            // In front of the tree, which shows nothing when the label is up.
            empty.BringToFront();
            split.Panel1.Controls.Add(surface);

            var detailsLayout = new TableLayoutPanel
            {
                Name = "DetailsLayout", Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty,
                Padding = new Padding(0, UiScale.Px(4), 0, 0), TabStop = false
            };
            detailsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            detailsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            detailsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var detailsTitle = new Label
            {
                Name = "DetailsTitle", Text = "Details", AutoSize = true, Font = new Font(Font.FontFamily, 9.75F, FontStyle.Bold),
                ForeColor = TitleColor, Margin = new Padding(UiScale.Px(2), 0, UiScale.Px(8), UiScale.Px(3))
            };
            detailsHint = new Label
            {
                Name = "DetailsHint", Text = "everything the scanner read for the line selected above", AutoSize = true,
                ForeColor = SystemColors.GrayText, Margin = new Padding(0, 0, 0, UiScale.Px(3))
            };
            var detailsHead = Flow("DetailsHead");
            detailsHead.Controls.Add(detailsTitle);
            detailsHead.Controls.Add(detailsHint);
            detailsLayout.Controls.Add(detailsHead, 0, 0);
            details = new TextBox
            {
                Name = "DetailsText", Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None,
                // One line of the record per line; a single-line box drops the breaks.
                Multiline = true, WordWrap = true, ScrollBars = ScrollBars.Vertical, Margin = Padding.Empty, TabIndex = 1,
                AccessibleName = "Details of the selected line"
            };
            var detailsSurface = new Panel
            {
                Name = "DetailsSurface", Dock = DockStyle.Fill, BackColor = Color.White,
                Padding = new Padding(UiScale.Px(8), UiScale.Px(5), UiScale.Px(4), UiScale.Px(4)), Margin = Padding.Empty
            };
            detailsSurface.Paint += (sender, args) =>
            {
                using (var pen = new Pen(FrameColor)) args.Graphics.DrawRectangle(pen, 0, 0, detailsSurface.Width - 1, detailsSurface.Height - 1);
            };
            detailsSurface.Controls.Add(details);
            detailsLayout.Controls.Add(detailsSurface, 0, 1);
            split.Panel2.Controls.Add(detailsLayout);
            root.Controls.Add(split, 0, 4);

            status = new Label
            {
                Name = "ResultsStatus", Dock = DockStyle.Fill, AutoSize = true, AutoEllipsis = true,
                ForeColor = SystemColors.GrayText, Margin = new Padding(UiScale.Px(2), UiScale.Px(5), 0, 0)
            };
            root.Controls.Add(status, 0, 5);
            Controls.Add(root);

            menu = new ContextMenuStrip { Name = "ResultsMenu" };
            menu.Items.Add(MenuItem("CopyDetailsItem", "Copy details", "Copy everything read for the selected line.", (sender, args) => CopySelection()));
            menu.Items.Add(MenuItem("CopyListItem", "Copy list", "Copy the lines shown as a table.", (sender, args) => CopyList()));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(MenuItem("ExpandAllItem", "Expand all", "Unfold every line shown.", (sender, args) => tree.SetAll(true)));
            menu.Items.Add(MenuItem("CollapseAllItem", "Collapse all", "Fold every line, leaving only the groups.", (sender, args) => tree.SetAll(false)));
            tree.ContextMenuStrip = menu;

            filter.Applied += (sender, args) => Apply();
            tree.KeyDown += (sender, args) =>
            {
                if (args.KeyCode == Keys.Escape && filter.HasFilter) { args.Handled = true; filter.Clear(); }
            };
            tips.SetToolTip(filter, "Shows only the lines that contain every word typed here. Names, sets, stats and the character an item is on are searched.\nEnter applies at once. Esc clears.");
            tips.SetToolTip(tree, "Click a line to see everything the scanner read for it.\nRight-click to copy. Ctrl+C copies the details of the selected line.");
            tips.SetToolTip(details, "Everything the scanner read for the line selected above.");
            tips.SetToolTip(detailsToggle, "Show or hide what was read for the selected line.");
            RestoreWindowBounds();
        }

        private static FlowLayoutPanel Flow(string name)
        {
            return new FlowLayoutPanel
            {
                Name = name, Dock = DockStyle.Fill, AutoSize = true, WrapContents = true,
                Margin = Padding.Empty, Padding = Padding.Empty, TabStop = false
            };
        }

        private Button Command(string name, string text, EventHandler onClick, string tip)
        {
            var button = new Button
            {
                Name = name, Text = text, AutoSize = true, MinimumSize = new Size(UiScale.Px(84), UiScale.Px(27)),
                Margin = new Padding(0, 0, UiScale.Px(8), UiScale.Px(8)), TabIndex = toolbar.Controls.Count, AccessibleName = text
            };
            button.Click += onClick;
            tips.SetToolTip(button, tip);
            return button;
        }

        private ToolStripMenuItem MenuItem(string name, string text, string tip, EventHandler onClick)
        {
            var item = new ToolStripMenuItem(text) { Name = name, ToolTipText = tip };
            item.Click += onClick;
            return item;
        }

        /// <summary>Where the exports are written. The scans saved there can be opened here.</summary>
        public string OutputDirectory
        {
            get { return outputDirectory; }
            set { outputDirectory = value; }
        }

        /// <summary>Shows a copy of the scanned data, or the given note while a scan is running.</summary>
        public void SetSnapshot(ScanSnapshot value)
        {
            live = value ?? ScanSnapshot.Nothing(ScanningNote);
            // A saved scan stays on show until the reader returns to the scan in memory.
            if (loaded == null) Present(live);
        }

        /// <summary>
        /// Shows a scan that was read from a saved file. It stays on show, whatever the scanner
        /// does meanwhile, until the reader returns to the scan in memory.
        /// </summary>
        public void ShowSaved(ScanSnapshot value)
        {
            loaded = value;
            Present(value);
        }

        private void ShowScan()
        {
            loaded = null;
            Present(live);
        }

        // Puts a snapshot on show: the scan in memory, or one read from a file.
        private void Present(ScanSnapshot value)
        {
            snapshot = value;
            bool saved = value.Source != null;
            sourceText.Text = saved
                ? value.Source + (value.SourceNote ?? string.Empty) + "   ·   saved " + value.CapturedAt.ToString("g", CultureInfo.CurrentCulture)
                : string.Empty;
            sourceBar.Visible = saved;
            detailsHint.Text = saved
                ? "everything the export holds for the line selected above"
                : "everything the scanner read for the line selected above";
            Text = saved ? "Scan Results — " + value.Source : "Scan Results";
            BuildTypes();
            // Before the window is shown there is nothing to draw into; OnShown applies it.
            if (IsHandleCreated) Apply();
        }

        private void OpenSaved()
        {
            using (var picker = new SavedScanForm(outputDirectory) { Icon = Icon })
            {
                if (picker.ShowDialog(this) != DialogResult.OK || picker.Snapshot == null) return;
                ShowSaved(picker.Snapshot);
            }
        }

        private void BuildTypes()
        {
            types.SuspendLayout();
            // Removed by hand: Clear would leave the boxes alive.
            while (types.Controls.Count > 0)
            {
                var old = types.Controls[0];
                types.Controls.RemoveAt(0);
                old.Dispose();
            }
            var caption = new Label
            {
                Text = "Show:", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(UiScale.Px(2), UiScale.Px(5), UiScale.Px(6), 0)
            };
            types.Controls.Add(caption);
            foreach (var root in snapshot.Roots)
            {
                var box = new CheckBox
                {
                    Name = "Show" + root.Children.Count + root.Name.Replace(' ', '_'), Text = root.Name, AutoSize = true,
                    Checked = !hidden.Contains(root.Name), TabIndex = types.Controls.Count,
                    AccessibleName = "Show " + root.Name.ToLowerInvariant()
                };
                box.CheckedChanged += (sender, args) =>
                {
                    if (box.Checked) hidden.Remove(root.Name);
                    else hidden.Add(root.Name);
                    Apply();
                };
                tips.SetToolTip(box, "Show or hide the " + root.Name.ToLowerInvariant() + " group.");
                types.Controls.Add(box);
            }
            types.ResumeLayout(true);
        }

        private void Apply()
        {
            views = snapshot.Select(filter.Filter, hidden);
            tree.Show(views);
            bool filtered = filter.HasFilter;
            string note = filtered && snapshot.RecordCount > 0
                ? "No line matches \"" + filter.Filter + "\"."
                : snapshot.Note ?? (hidden.Count > 0 && tree.Nodes.Count == 0 ? "Every type is hidden by the Show boxes." : string.Empty);
            // Nothing is in memory yet: the saved scans are the thing to show.
            if (ReferenceEquals(snapshot, live) && snapshot.RecordCount == 0 && snapshot.Note == NothingNote)
                note = NothingNote + Environment.NewLine + "Open scan… shows a scan that was saved in the output folder.";
            empty.Text = note;
            empty.Visible = tree.Nodes.Count == 0;
            if (tree.Nodes.Count > 0 && tree.Selected == null)
            {
                tree.SelectedNode = FirstRecord(tree.Nodes);
                // Selecting scrolls to the record; the list is still read from the top.
                tree.TopNode = tree.Nodes[0];
            }
            UpdateStatus();
            UpdateDetails();
        }

        private static TreeNode FirstRecord(TreeNodeCollection nodes)
        {
            foreach (TreeNode node in nodes)
            {
                var view = node.Tag as ResultView;
                // A line waiting to be unfolded holds a stand-in without a view.
                if (view == null) continue;
                if (!view.Node.IsGroup) return node;
                var deeper = FirstRecord(node.Nodes);
                if (deeper != null) return deeper;
            }
            return null;
        }

        private void UpdateStatus()
        {
            if (snapshot.RecordCount == 0)
            {
                status.Text = string.Empty;
                return;
            }
            int shown = views.Sum(view => view.Records);
            var text = new StringBuilder();
            if (filter.HasFilter) text.Append(shown.ToString("N0", CultureInfo.InvariantCulture)).Append(" of ").Append(snapshot.RecordCount.ToString("N0", CultureInfo.InvariantCulture)).Append(" records match");
            else text.Append(shown.ToString("N0", CultureInfo.InvariantCulture)).Append(shown == 1 ? " record" : " records");
            if (snapshot.Roots.Any(root => hidden.Contains(root.Name))) text.Append(" · some types hidden");
            // A saved scan says when it was saved, the one in memory when it was last read.
            bool saved = snapshot.Source != null;
            text.Append(saved ? " · saved " : " · as of ").Append(snapshot.CapturedAt.ToString(saved ? "g" : "HH:mm",
                saved ? CultureInfo.CurrentCulture : CultureInfo.InvariantCulture));
            status.Text = text.ToString();
        }

        private void UpdateDetails()
        {
            var view = tree.Selected;
            details.Text = view == null ? string.Empty : string.Join(Environment.NewLine, view.Node.Details);
        }

        private void CopySelection()
        {
            var view = tree.Selected;
            if (view != null) SetClipboard(string.Join(Environment.NewLine, view.Node.Details));
        }

        private void CopyList()
        {
            SetClipboard(ScanSnapshot.ToDelimited(views, "\t"));
        }

        private static void SetClipboard(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try { Clipboard.SetText(text); }
            catch (System.Runtime.InteropServices.ExternalException ex) { Logger.Warn(ex, "Could not copy scan results to the clipboard"); }
        }

        private void SizeFilter()
        {
            if (sizingFilter) return;
            sizingFilter = true;
            try
            {
                // The filter takes the room the buttons leave on its line, or the whole line
                // when that is too little and the buttons wrap below it.
                int others = toolbar.Controls.OfType<Control>().Where(control => control != filter).Sum(control => control.Width + control.Margin.Horizontal);
                int full = toolbar.ClientSize.Width - filter.Margin.Horizontal;
                int wanted = full - others;
                int width = wanted >= UiScale.Px(220) ? Math.Min(wanted, UiScale.Px(480)) : Math.Max(UiScale.Px(160), full);
                if (width != filter.Width) filter.Width = width;
            }
            finally { sizingFilter = false; }
        }

        private void SetDetailsHeight()
        {
            if (split.Panel2Collapsed || split.Height <= split.SplitterWidth + split.Panel1MinSize + split.Panel2MinSize) return;
            int wanted = Math.Min(Math.Max(detailsHeight, split.Panel2MinSize), split.Height - split.SplitterWidth - split.Panel1MinSize);
            int distance = split.Height - split.SplitterWidth - wanted;
            if (distance != split.SplitterDistance) split.SplitterDistance = distance;
            detailsPlaced = true;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            SetDetailsHeight();
            Apply();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Control && e.KeyCode == Keys.F) { e.Handled = true; e.SuppressKeyPress = true; filter.FocusFilter(); }
        }

        // The size and place of the window are kept between runs.
        private void RestoreWindowBounds()
        {
            var parts = (Properties.Settings.Default.ResultsWindowBounds ?? string.Empty).Split(',');
            int left, top, width, height;
            if (parts.Length != 4 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out left) ||
                !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out top) ||
                !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out width) ||
                !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out height))
                return;
            width = Math.Max(width, MinimumSize.Width);
            height = Math.Max(height, MinimumSize.Height);
            // A monitor that was switched off, or a changed arrangement, must not leave the window out of reach.
            var corner = new Rectangle(left, top, UiScale.Px(80), UiScale.Px(60));
            if (!Screen.AllScreens.Any(screen => screen.WorkingArea.IntersectsWith(corner))) return;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(left, top, width, height);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (WindowState != FormWindowState.Normal || !IsHandleCreated) return;
            var bounds = RestoreBounds;
            Properties.Settings.Default.ResultsWindowBounds = bounds.Left.ToString(CultureInfo.InvariantCulture) + "," +
                bounds.Top.ToString(CultureInfo.InvariantCulture) + "," + bounds.Width.ToString(CultureInfo.InvariantCulture) + "," +
                bounds.Height.ToString(CultureInfo.InvariantCulture);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                tips.Dispose();
                menu.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
