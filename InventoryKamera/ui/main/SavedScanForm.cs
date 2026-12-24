using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using InventoryKamera.ui;

namespace InventoryKamera
{
    /// <summary>
    /// Lists the scans saved in the output folder, the newest first, and says what the
    /// selected one holds before it is opened.
    /// </summary>
    internal sealed class SavedScanForm : Form
    {
        private static readonly string[] HeaderText = { "Saved", "Size", "Contents", "File" };
        private static readonly Color TitleColor = Color.FromArgb(40, 44, 52);

        private readonly ToolTip tips = new ToolTip { AutoPopDelay = 30000, InitialDelay = 400, ReshowDelay = 100, ShowAlways = true };
        // What has been read, so that a line picked again opens at once.
        private readonly Dictionary<SavedScan, ScanSnapshot> read = new Dictionary<SavedScan, ScanSnapshot>();
        private readonly ListView list = new ListView();
        private readonly ColumnHeader savedColumn = new ColumnHeader();
        private readonly ColumnHeader sizeColumn = new ColumnHeader();
        private readonly ColumnHeader contentsColumn = new ColumnHeader();
        private readonly ColumnHeader fileColumn = new ColumnHeader();
        private readonly TableLayoutPanel root;
        private readonly Label folderLabel;
        private readonly LinkLabel openFolderLink;
        private readonly Label counts;
        private readonly Label where;
        private readonly Label empty;
        private readonly Button openButton;
        private string folder;
        // The line whose scan is being read, and a number that says whether it is still the one picked.
        private SavedScan previewed;
        private int picking;
        private int sortColumn = -1;
        private bool descending;

        /// <summary>The scan that was chosen, read and made into lines.</summary>
        public ScanSnapshot Snapshot { get; private set; }

        /// <summary>The folder to list: the output folder of the main window.</summary>
        public string Folder
        {
            get { return folder; }
            set
            {
                folder = value;
                folderLabel.Text = value ?? string.Empty;
            }
        }

        public SavedScanForm(string folder)
        {
            this.folder = folder;
            Text = "Open a saved scan";
            Font = new Font("Segoe UI", 9F);
            BackColor = Color.FromArgb(240, 240, 240);
            FormBorderStyle = FormBorderStyle.Sizable;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MinimumSize = new Size(UiScale.Px(640), UiScale.Px(340));
            ClientSize = new Size(UiScale.Px(800), UiScale.Px(440));
            StartPosition = FormStartPosition.CenterParent;

            root = new TableLayoutPanel
            {
                Name = "SavedScansLayout", Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5,
                Margin = Padding.Empty, Padding = new Padding(UiScale.Px(12), UiScale.Px(10), UiScale.Px(12), UiScale.Px(10)), TabStop = false
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, UiScale.Px(8)));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var head = Flow("SavedScansHead");
            head.Controls.Add(new Label
            {
                Text = "Saved scans in", AutoSize = true, Margin = new Padding(UiScale.Px(2), 0, UiScale.Px(6), 0)
            });
            folderLabel = new Label
            {
                Name = "SavedScansFolder", Text = folder ?? string.Empty, AutoSize = false, AutoEllipsis = true,
                Width = UiScale.Px(360), Margin = new Padding(0, 0, UiScale.Px(8), 0)
            };
            folderLabel.Height = folderLabel.PreferredHeight;
            head.Controls.Add(folderLabel);
            openFolderLink = new LinkLabel
            {
                Name = "OpenFolderLink", Text = "Open folder", AutoSize = true, TabStop = true, Margin = new Padding(0, 0, UiScale.Px(8), 0)
            };
            openFolderLink.LinkClicked += (sender, args) => WebLink.Open(this, folder);
            head.Controls.Add(openFolderLink);
            var refresh = new Button
            {
                Name = "RefreshButton", Text = "Refresh", AutoSize = true, MinimumSize = new Size(UiScale.Px(84), UiScale.Px(27)),
                Margin = new Padding(0, 0, 0, 0), TabIndex = 1, AccessibleName = "Refresh the list of saved scans"
            };
            refresh.Click += (sender, args) => { read.Clear(); Fill(true); };
            tips.SetToolTip(refresh, "Read the folder again.");
            head.Controls.Add(refresh);
            root.Controls.Add(head, 0, 0);

            // A panel holds the list, so that a note can stand over it when there is nothing to list.
            var surface = new Panel { Name = "SavedScansSurface", Dock = DockStyle.Fill, Margin = Padding.Empty, TabStop = false };
            list.Name = "SavedScansList";
            list.View = View.Details;
            list.FullRowSelect = true;
            list.MultiSelect = false;
            list.HideSelection = false;
            // Each line says its files when the pointer rests on it.
            list.ShowItemToolTips = true;
            list.Dock = DockStyle.Fill;
            list.BorderStyle = BorderStyle.FixedSingle;
            list.BackColor = Color.White;
            list.TabStop = true;
            list.TabIndex = 0;
            list.AccessibleName = "Saved scans";
            savedColumn.Text = HeaderText[0];
            savedColumn.Width = UiScale.Px(150);
            sizeColumn.Text = HeaderText[1];
            sizeColumn.Width = UiScale.Px(90);
            sizeColumn.TextAlign = HorizontalAlignment.Right;
            contentsColumn.Text = HeaderText[2];
            contentsColumn.Width = UiScale.Px(170);
            fileColumn.Text = HeaderText[3];
            fileColumn.Width = UiScale.Px(300);
            list.Columns.AddRange(new[] { savedColumn, sizeColumn, contentsColumn, fileColumn });
            list.SelectedIndexChanged += (sender, args) => _ = Preview(Picked);
            // A double-click, or Enter on a line, opens it.
            list.ItemActivate += (sender, args) => Open();
            list.ColumnClick += (sender, args) => Order(args.Column);
            empty = new Label
            {
                Name = "SavedScansEmpty", Dock = DockStyle.Fill, AutoSize = false, BackColor = Color.White,
                ForeColor = SystemColors.GrayText, TextAlign = ContentAlignment.MiddleCenter
            };
            surface.Controls.Add(list);
            surface.Controls.Add(empty);
            empty.BringToFront();
            root.Controls.Add(surface, 0, 2);
            tips.SetToolTip(list, "Pick a scan to see what it holds. Double-click, or press Enter, to open it.\nClick a column heading to sort by it.");

            var summary = Flow("SavedScansSummary");
            counts = new Label
            {
                Name = "SavedScansCounts", AutoSize = true, ForeColor = TitleColor, Margin = new Padding(UiScale.Px(2), 0, 0, UiScale.Px(2))
            };
            where = new Label
            {
                Name = "SavedScansPath", AutoSize = false, AutoEllipsis = true, ForeColor = SystemColors.GrayText,
                Width = UiScale.Px(740), Margin = new Padding(UiScale.Px(2), 0, 0, UiScale.Px(6))
            };
            where.Height = where.PreferredHeight;
            summary.Controls.Add(counts);
            summary.Controls.Add(where);
            root.Controls.Add(summary, 0, 3);

            var buttons = new FlowLayoutPanel
            {
                Name = "SavedScansButtons", Dock = DockStyle.Fill, AutoSize = true, WrapContents = false,
                FlowDirection = FlowDirection.RightToLeft, Margin = Padding.Empty, Padding = Padding.Empty, TabStop = false
            };
            var cancel = new Button
            {
                Name = "CancelButton", Text = "Cancel", AutoSize = true, MinimumSize = new Size(UiScale.Px(84), UiScale.Px(27)),
                Margin = new Padding(0, UiScale.Px(6), 0, 0), TabIndex = 3, DialogResult = DialogResult.Cancel, AccessibleName = "Cancel"
            };
            openButton = new Button
            {
                Name = "OpenButton", Text = "Open", AutoSize = true, MinimumSize = new Size(UiScale.Px(84), UiScale.Px(27)),
                Margin = new Padding(0, UiScale.Px(6), UiScale.Px(8), 0), TabIndex = 2, Enabled = false, AccessibleName = "Open the selected scan"
            };
            openButton.Click += (sender, args) => Open();
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(openButton);
            AcceptButton = openButton;
            CancelButton = cancel;
            root.Controls.Add(buttons, 0, 4);
            Controls.Add(root);
            Fit();
        }

        private static FlowLayoutPanel Flow(string name)
        {
            return new FlowLayoutPanel
            {
                Name = name, Dock = DockStyle.Fill, AutoSize = true, WrapContents = true,
                Margin = Padding.Empty, Padding = Padding.Empty, TabStop = false
            };
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Cursor previous = Cursor.Current;
            try
            {
                // A folder on a drive that is slow to answer keeps the reader waiting here, not before the window is up.
                Cursor.Current = Cursors.WaitCursor;
                Fill(false);
            }
            finally { Cursor.Current = previous; }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Fit();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tips.Dispose();
            base.Dispose(disposing);
        }

        // The scan on the selected line, if there is one.
        private SavedScan Picked => list.SelectedItems.Count > 0 ? list.SelectedItems[0].Tag as SavedScan : null;

        private ListViewItem Row(SavedScan scan)
        {
            return new ListViewItem(new[]
            {
                scan.SavedAt.ToString("g", CultureInfo.CurrentCulture), SavedScan.DescribeSize(scan.Size), scan.Contents, scan.Title
            })
            { Tag = scan, ToolTipText = Paths(scan) + (scan.Partial ? "\nThe achievement scan was stopped before its end." : string.Empty) };
        }

        // The files of a scan on one line.
        private static string Paths(SavedScan scan)
        {
            return string.Join("   +   ", new[] { scan.InventoryPath, scan.AchievementPath }.Where(path => path != null));
        }

        // Lists the folder again. The line that was selected stays selected when its scan is still there.
        private void Fill(bool keepSelection)
        {
            SavedScan before = keepSelection ? Picked : null;
            IList<SavedScan> scans = SavedScans.List(folder);
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                foreach (SavedScan scan in scans) list.Items.Add(Row(scan));
            }
            finally { list.EndUpdate(); }
            ResetOrder();
            bool exists = !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder);
            if (scans.Count > 0)
                empty.Text = null;
            else if (exists)
                empty.Text = "There are no saved scans in this folder yet." + Environment.NewLine +
                    "A scan is saved there by File → Export Scanned Data.";
            else
                empty.Text = "This folder does not exist:" + Environment.NewLine + folder + Environment.NewLine +
                    Environment.NewLine + "It is the output folder of the main window. A scan is saved there by File → Export Scanned Data.";
            empty.Visible = scans.Count == 0;
            tips.SetToolTip(folderLabel, folder);
            openFolderLink.Enabled = exists;
            if (list.Items.Count == 0)
            {
                _ = Preview(null);
                return;
            }
            ListViewItem again = before == null ? null : list.Items.OfType<ListViewItem>().FirstOrDefault(item => Same(item.Tag as SavedScan, before));
            (again ?? list.Items[0]).Selected = true;
        }

        private static bool Same(SavedScan a, SavedScan b)
        {
            return a != null && b != null && a.InventoryPath == b.InventoryPath && a.AchievementPath == b.AchievementPath;
        }

        // Reads the picked scan in the background and says what it holds. A line picked while an
        // earlier one is still being read is the one that counts.
        private async Task Preview(SavedScan scan)
        {
            if (ReferenceEquals(scan, previewed)) return;
            previewed = scan;
            int pick = ++picking;
            openButton.Enabled = false;
            if (scan == null)
            {
                counts.Text = string.Empty;
                where.Text = string.Empty;
                return;
            }
            ScanSnapshot ready;
            if (read.TryGetValue(scan, out ready))
            {
                Describe(scan, ready, null);
                return;
            }
            counts.Text = "Reading " + scan.Title + "…";
            where.Text = Paths(scan);
            try
            {
                ScanSnapshot taken = await Task.Run(() => SavedScans.Load(scan));
                if (pick != picking || IsDisposed) return;
                read[scan] = taken;
                Describe(scan, taken, null);
            }
            catch (Exception ex)
            {
                if (pick != picking || IsDisposed) return;
                Describe(scan, null, ex.GetBaseException().Message);
            }
        }

        private void Describe(SavedScan scan, ScanSnapshot snapshot, string problem)
        {
            where.Text = Paths(scan);
            tips.SetToolTip(where, Paths(scan));
            if (snapshot == null)
            {
                counts.Text = "This scan could not be read: " + problem;
                return;
            }
            counts.Text = snapshot.RecordCount == 0
                ? "This scan holds no records."
                : string.Join(" · ", snapshot.Roots.Select(root => root.Name + ": " + root.RecordCount.ToString("N0", CultureInfo.CurrentCulture)));
            openButton.Enabled = true;
        }

        // Closes with the scan that was picked, if it has been read.
        private void Open()
        {
            ScanSnapshot snapshot;
            SavedScan scan = Picked;
            if (scan == null || !read.TryGetValue(scan, out snapshot)) return;
            Snapshot = snapshot;
            DialogResult = DialogResult.OK;
        }

        private void Order(int column)
        {
            // Time and size are the most useful from the top down; words from the top up.
            descending = column == sortColumn ? !descending : column <= 1;
            sortColumn = column;
            list.ListViewItemSorter = new RowOrder(column, descending);
            for (int i = 0; i < HeaderText.Length; i++)
                list.Columns[i].Text = HeaderText[i] + (i == column ? Arrow(descending) : string.Empty);
        }

        // The arrow after the heading of the sorted column, pointing the way it sorts.
        private static string Arrow(bool down)
        {
            return down ? " ▼" : " ▲";
        }

        // Newest first, as the folder was listed, with no heading marked.
        private void ResetOrder()
        {
            sortColumn = -1;
            list.ListViewItemSorter = null;
            for (int i = 0; i < HeaderText.Length; i++) list.Columns[i].Text = HeaderText[i];
        }

        private sealed class RowOrder : IComparer
        {
            private readonly int column;
            private readonly bool down;

            public RowOrder(int column, bool down)
            {
                this.column = column;
                this.down = down;
            }

            public int Compare(object x, object y)
            {
                int order = CompareRows((ListViewItem)x, (ListViewItem)y);
                return down ? -order : order;
            }

            private int CompareRows(ListViewItem x, ListViewItem y)
            {
                var a = x.Tag as SavedScan;
                var b = y.Tag as SavedScan;
                if (a == null || b == null) return 0;
                switch (column)
                {
                    case 1: return a.Size.CompareTo(b.Size);
                    case 2: return string.Compare(a.Contents, b.Contents, StringComparison.OrdinalIgnoreCase);
                    case 3: return string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
                    default: return a.SavedAt.CompareTo(b.SavedAt);
                }
            }
        }

        // The folder, the path and the file column take the room the window has.
        private void Fit()
        {
            if (root == null || folderLabel == null || openFolderLink == null || where == null) return;
            int room = Math.Max(UiScale.Px(200), root.ClientSize.Width - UiScale.Px(4));
            // The folder is as wide as its name, up to the room the link and the button leave it.
            int named = TextRenderer.MeasureText(folderLabel.Text ?? string.Empty, Font, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + UiScale.Px(8);
            folderLabel.Width = Math.Max(UiScale.Px(160), Math.Min(named, room - openFolderLink.Width - UiScale.Px(280)));
            where.Width = room;
            fileColumn.Width = Math.Max(UiScale.Px(200), list.ClientSize.Width - savedColumn.Width - sizeColumn.Width - contentsColumn.Width);
        }
    }
}
