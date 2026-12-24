using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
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
        private static readonly Color TitleColor = Color.FromArgb(40, 44, 46);
        private static readonly Color MutedColor = Color.FromArgb(112, 120, 134);
        private static readonly Color ShapeColor = Color.FromArgb(96, 110, 138);
        private static readonly Color AccentColor = Color.FromArgb(15, 108, 189);
        private const string NothingNote = "Nothing has been scanned yet.";
        private const string ScanningNote = "Scanning: the results appear here when the scan finishes.";
        // The longest word taken for the label of a line of the details. Beyond it, the line is a sentence.
        private const int LongestLabel = 30;

        private readonly ToolTip tips = new ToolTip { AutoPopDelay = 30000, InitialDelay = 400, ReshowDelay = 100, ShowAlways = true };
        private readonly FilterBox filter = new FilterBox();
        // Up only while a scan read from a file is on show.
        private readonly FlowLayoutPanel sourceBar;
        private readonly Label sourceText;
        private readonly FlowLayoutPanel toolbar;
        private readonly FlowLayoutPanel types;
        private readonly ResultTree tree = new ResultTree();
        private readonly Label empty;
        // What was read for the line selected in the list, a label and a value to a row.
        private readonly DetailList details;
        // Only its height is used, to make the rows of the details taller than one line of text.
        private readonly ImageList detailRows = new ImageList { ImageSize = new Size(1, UiScale.Px(22)), ColorDepth = ColorDepth.Depth32Bit };
        private readonly Label detailsTitle;
        private readonly SplitContainer split;
        private readonly CheckBox detailsToggle;
        private readonly Label status;
        private readonly Label detailsHint;
        private readonly ContextMenuStrip menu;
        // The shape drawn before the title of the details: that of the line selected in the list.
        private IconKind detailsShape;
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
            BackColor = Color.FromArgb(243, 245, 247);
            FormBorderStyle = FormBorderStyle.Sizable;
            ShowInTaskbar = false;
            MinimizeBox = true;
            MaximizeBox = true;
            // Wide enough for the filter, the five commands and the groups on their lines.
            MinimumSize = new Size(UiScale.Px(600), UiScale.Px(400));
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
                // Sized by hand: with no text, a label left to size itself leaves no room for its picture.
                Name = "SourceIcon", AutoSize = false, Size = new Size(UiScale.Px(16), UiScale.Px(16)),
                Image = Glyph.Bitmap(IconKind.FolderOpen, UiScale.Px(16), AccentColor),
                Margin = new Padding(0, UiScale.Px(1), UiScale.Px(6), 0), TabStop = false
            });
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
            toolbar.Controls.Add(Command("ExpandAllButton", "Expand all", IconKind.AnglesDown, (sender, args) => tree.SetAll(true),
                "Unfold every line shown."));
            toolbar.Controls.Add(Command("CollapseAllButton", "Collapse all", IconKind.AnglesUp, (sender, args) => tree.SetAll(false),
                "Fold every line, leaving only the groups."));
            toolbar.Controls.Add(Command("CopyListButton", "Copy list", IconKind.Copy, (sender, args) => CopyList(),
                "Copy the lines shown to the clipboard as a table, ready to paste into a spreadsheet."));
            // A box that looks like the commands and stays pressed while the details are shown.
            detailsToggle = Chip("DetailsToggle", "Details", IconKind.TableList, "Show or hide what was read for the selected line.");
            detailsToggle.CheckedChanged += (sender, args) =>
            {
                PlaceDetails();
                if (detailsToggle.Checked) SetDetailsHeight();
            };
            toolbar.Controls.Add(detailsToggle);
            // Last, so that the bars wrap onto two lines and not three when the window is narrow.
            toolbar.Controls.Add(Command("OpenScanButton", "Open scan…", IconKind.FolderOpen, (sender, args) => OpenSaved(),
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
            tree.Dock = DockStyle.Fill;
            tree.AfterSelect += (sender, args) => UpdateDetails();
            tree.CopyPressed += (sender, args) => CopySelection();
            empty = new Label
            {
                Name = "ResultsEmpty", Dock = DockStyle.Fill, AutoSize = false, BackColor = Color.White,
                ForeColor = MutedColor, TextAlign = ContentAlignment.MiddleCenter, Text = snapshot.Note
            };
            var surface = Sheet("ResultsSurface", tree);
            surface.Controls.Add(empty);
            split.Panel1.Controls.Add(surface);
            // In front of the tree, which shows nothing when the label is up.
            empty.BringToFront();

            var detailsLayout = new TableLayoutPanel
            {
                Name = "DetailsLayout", Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty,
                Padding = new Padding(0, UiScale.Px(4), 0, 0), TabStop = false
            };
            detailsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            detailsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            detailsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            detailsTitle = new Label
            {
                Name = "DetailsTitle", Text = "Details", AutoSize = true, Font = new Font(Font.FontFamily, 9.75F, FontStyle.Bold),
                ForeColor = TitleColor, Margin = new Padding(UiScale.Px(22), 0, UiScale.Px(10), UiScale.Px(3))
            };
            detailsHint = new Label
            {
                Name = "DetailsHint", Text = "everything the scanner read for the line selected above", AutoSize = true,
                ForeColor = MutedColor, Margin = new Padding(0, 0, 0, UiScale.Px(3))
            };
            var detailsHead = Flow("DetailsHead");
            // The shape of the selected line is drawn in the room left before its name.
            detailsHead.Paint += (sender, args) =>
            {
                if (detailsShape == IconKind.None) return;
                int size = UiScale.Px(15);
                int top = detailsTitle.Top + (detailsTitle.Height - size) / 2;
                Glyph.Draw(args.Graphics, detailsShape, new Rectangle(UiScale.Px(3), top, size, size), ResultTree.ColorOf(detailsShape));
            };
            detailsHead.Controls.Add(detailsTitle);
            detailsHead.Controls.Add(detailsHint);
            detailsLayout.Controls.Add(detailsHead, 0, 0);
            details = new DetailList
            {
                Name = "DetailsText", Dock = DockStyle.Fill, View = View.Details, HeaderStyle = ColumnHeaderStyle.None,
                BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = TitleColor,
                FullRowSelect = true, MultiSelect = false, ShowItemToolTips = true, SmallImageList = detailRows,
                Margin = Padding.Empty, TabIndex = 1, AccessibleName = "Details of the selected line"
            };
            // Without a heading: what was read, then what it was.
            details.Columns.Add("What");
            details.Columns.Add("Value");
            details.Fitting += SizeDetailColumns;
            details.KeyDown += (sender, args) =>
            {
                if (args.Control && args.KeyCode == Keys.C && details.SelectedItems.Count > 0) { args.Handled = true; CopySelection(); }
            };
            split.Panel2.Controls.Add(detailsLayout);
            detailsLayout.Controls.Add(Sheet("DetailsSurface", details), 0, 1);
            root.Controls.Add(split, 0, 4);

            status = new Label
            {
                Name = "ResultsStatus", Dock = DockStyle.Fill, AutoSize = true, AutoEllipsis = true,
                ForeColor = MutedColor, Margin = new Padding(UiScale.Px(2), UiScale.Px(5), 0, 0)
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
            tips.SetToolTip(details, "Everything the scanner read for the line selected above. A line that is cut short shows whole in its own tip.");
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

        // A white sheet with a thin frame around it, holding the list or the details.
        private static Panel Sheet(string name, Control content)
        {
            var sheet = new Panel { Name = name, Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(1), Margin = Padding.Empty };
            sheet.Paint += (sender, args) =>
            {
                using (var pen = new Pen(FrameColor)) args.Graphics.DrawRectangle(pen, 0, 0, sheet.Width - 1, sheet.Height - 1);
            };
            sheet.Controls.Add(content);
            return sheet;
        }

        private Button Command(string name, string text, IconKind shape, EventHandler onClick, string tip)
        {
            var button = new CommandButton
            {
                Name = name, Text = text, ForeColor = TitleColor,
                // Sized to the room of its shape and its name, so that neither has slack to drift in.
                AutoSize = false, MinimumSize = new Size(UiScale.Px(84), UiScale.Px(28)), Size = new Size(RoomFor(text, shape, UiScale.Px(16), UiScale.Px(10)), UiScale.Px(28)),
                Padding = RoomForShape(shape, UiScale.Px(16), UiScale.Px(10)), Shape = new Emblem(shape, UiScale.Px(16), ShapeColor),
                Margin = new Padding(0, 0, UiScale.Px(8), UiScale.Px(8)), TabIndex = toolbar.Controls.Count, AccessibleName = text
            };
            button.Click += onClick;
            tips.SetToolTip(button, tip);
            return button;
        }

        private CheckBox Chip(string name, string text, IconKind shape, string tip)
        {
            var box = new CommandBox
            {
                Name = name, Text = text, Checked = true, ForeColor = TitleColor,
                AutoSize = false, MinimumSize = new Size(UiScale.Px(76), UiScale.Px(28)), Size = new Size(RoomFor(text, shape, UiScale.Px(16), UiScale.Px(9)), UiScale.Px(28)),
                Padding = RoomForShape(shape, UiScale.Px(16), UiScale.Px(9)), Shape = new Emblem(shape, UiScale.Px(16), ShapeColor),
                Margin = new Padding(0, 0, UiScale.Px(8), UiScale.Px(8)), TabIndex = toolbar.Controls.Count, AccessibleName = text
            };
            tips.SetToolTip(box, tip);
            return box;
        }

        // The room a command keeps around its shape and its name: the strokes of the shape
        // begin near the left edge, the name follows them, and a given room is kept on the right.
        private static Padding RoomForShape(IconKind shape, int size, int after)
        {
            return new Padding(Emblem.RoomBefore(shape, size), 0, after, 0);
        }

        // How wide a command must be to hold its shape and its name, in that room.
        private int RoomFor(string text, IconKind shape, int size, int after)
        {
            int letters = TextRenderer.MeasureText(text, Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
            return RoomForShape(shape, size, after).Horizontal + letters;
        }

        private ToolStripMenuItem MenuItem(string name, string text, string tip, EventHandler onClick)
        {
            var item = new ToolStripMenuItem(text) { Name = name, ToolTipText = tip };
            item.Click += onClick;
            return item;
        }

        /// <summary>Where the exports are written. The scans saved there can be opened here.</summary>
        public string OutputDirectory { get; set; }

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
            using (var picker = new SavedScanForm(OutputDirectory) { Icon = Icon })
            {
                if (picker.ShowDialog(this) != DialogResult.OK || picker.Snapshot == null) return;
                ShowSaved(picker.Snapshot);
            }
        }

        // A box for each group. It stays pressed, and its shape keeps its colour, while the group is shown.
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
                Text = "Show:", AutoSize = true, ForeColor = MutedColor, Margin = new Padding(UiScale.Px(2), UiScale.Px(6), UiScale.Px(6), 0)
            };
            types.Controls.Add(caption);
            foreach (var root in snapshot.Roots)
            {
                IconKind shape = ResultTree.IconFor(root, false);
                bool shown = !hidden.Contains(root.Name);
                var box = new CommandBox
                {
                    Name = "Show" + root.Children.Count + root.Name.Replace(' ', '_'), Text = root.Name, ForeColor = TitleColor,
                    AutoSize = false, Size = new Size(RoomFor(root.Name, shape, UiScale.Px(14), UiScale.Px(11)), UiScale.Px(26)),
                    Padding = RoomForShape(shape, UiScale.Px(14), UiScale.Px(11)),
                    // The shape keeps the colour of its group while the group is shown.
                    Shape = new Emblem(shape, UiScale.Px(14), shown ? ResultTree.ColorOf(shape) : MutedColor),
                    Checked = shown, TabIndex = types.Controls.Count,
                    AccessibleName = "Show " + root.Name.ToLowerInvariant()
                };
                box.CheckedChanged += (sender, args) =>
                {
                    box.Shape.Color = box.Checked ? ResultTree.ColorOf(shape) : MutedColor;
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
                : snapshot.Note ?? HiddenNote();
            // Nothing is in memory yet: the saved scans are the thing to show.
            if (ReferenceEquals(snapshot, live) && snapshot.RecordCount == 0 && snapshot.Note == NothingNote)
                note = NothingNote + Environment.NewLine + "Open scan… shows a scan that was saved in the output folder.";
            empty.Text = note;
            empty.Visible = tree.Nodes.Count == 0;
            // With nothing to read, the note has the whole window.
            PlaceDetails();
            SetDetailsHeight();
            if (tree.Nodes.Count > 0 && tree.Selected == null)
            {
                tree.SelectedNode = FirstRecord(tree.Nodes);
                // Selecting scrolls to the record; the list is still read from the top.
                tree.TopNode = tree.Nodes[0];
            }
            UpdateStatus();
            UpdateDetails();
        }

        // The note when nothing shows because every type is folded away by the Show boxes.
        private string HiddenNote()
        {
            return hidden.Count > 0 && tree.Nodes.Count == 0 ? "Every type is hidden by the Show boxes." : string.Empty;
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
            detailsShape = view == null ? IconKind.None : ResultTree.IconFor(view.Node, false);
            detailsTitle.Text = view == null ? "Details" : view.Node.Name;
            var head = detailsTitle.Parent;
            head?.Invalidate();
            details.BeginUpdate();
            details.Items.Clear();
            if (view != null)
                foreach (string line in view.Node.Details) details.Items.Add(DetailRow(line));
            details.EndUpdate();
            SizeDetailColumns(details.ClientSize.Width);
        }

        // A line of the details is "label: value". One that is a sentence goes whole into the
        // second column, under the values.
        private ListViewItem DetailRow(string line)
        {
            string label = null, value = line;
            int colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (colon > 0 && colon <= LongestLabel && !line.StartsWith(" ", StringComparison.Ordinal))
            {
                label = line.Substring(0, colon);
                value = line.Substring(colon + 2);
            }
            var row = new ListViewItem(new[] { label ?? string.Empty, value }) { UseItemStyleForSubItems = false, ToolTipText = line };
            row.SubItems[0].ForeColor = MutedColor;
            return row;
        }

        // The first column is as wide as its longest label, within bounds, and the second takes
        // the rest of the width the list is about to have.
        private void SizeDetailColumns(int width)
        {
            if (width <= 0 || details.Columns.Count < 2) return;
            int widest = 0;
            foreach (ListViewItem row in details.Items) widest = Math.Max(widest, TextRenderer.MeasureText(row.Text, details.Font).Width);
            // Room is left for the bar of up and down, which comes and goes with the number of rows.
            int room = width - SystemInformation.VerticalScrollBarWidth - UiScale.Px(6);
            int label = Math.Min(Math.Max(widest + UiScale.Px(18), UiScale.Px(110)), Math.Max(UiScale.Px(110), room * 2 / 5));
            details.Columns[0].Width = label;
            details.Columns[1].Width = Math.Max(UiScale.Px(60), room - label);
        }

        // The details are shown when asked for, and when there is a line to read.
        private void PlaceDetails()
        {
            split.Panel2Collapsed = !detailsToggle.Checked || empty.Visible;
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

        // The details as a table of two columns that always fit its width, so that it scrolls
        // up and down only.
        private sealed class DetailList : ListView
        {
            private const int WmWindowPosChanged = 0x0047;

            // Where a window is being placed, as Windows hands it to the control.
            [StructLayout(LayoutKind.Sequential)]
            private struct WindowPos
            {
                public IntPtr Handle, InsertAfter;
                public int X, Y, Width, Height, Flags;
            }

            // Raised with the width the list is about to have.
            public event Action<int> Fitting;

            protected override void WndProc(ref Message m)
            {
                // The control works out its scroll bars as soon as it is placed at a new size,
                // before it is told that size. Fitted to the new width beforehand, the columns
                // never are wider than the list: fitted after, a bar is left over from before.
                if (m.Msg == WmWindowPosChanged)
                    Fitting?.Invoke(((WindowPos)Marshal.PtrToStructure(m.LParam, typeof(WindowPos))).Width);
                base.WndProc(ref m);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                tips.Dispose();
                menu.Dispose();
                detailRows.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
