using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace InventoryKamera.ui
{
    // The horizontal scroll bar of the list, read while it is painted.
    [StructLayout(LayoutKind.Sequential)]
    internal struct ScrollInfo
    {
        public int cbSize, fMask, nMin, nMax, nPage, nPos, nTrackPos;
    }

    internal static class NativeMethods
    {
        [DllImport("user32.dll")]
        internal static extern bool GetScrollInfo(IntPtr handle, int bar, ref ScrollInfo info);
    }

    /// <summary>
    /// The lines of a scan as a tree: the name on the left, muted facts on the right, and
    /// stars or an element mark in between. Lines that do not match the filter are left
    /// out before they reach the control.
    /// </summary>
    internal sealed class ResultTree : TreeView
    {
        private static readonly Color TextColor = Color.FromArgb(34, 39, 46);
        private static readonly Color HeadingColor = Color.FromArgb(40, 44, 52);
        private static readonly Color MutedColor = Color.FromArgb(112, 120, 134);
        private static readonly Color FlagColor = Color.FromArgb(176, 34, 34);
        private static readonly Color GuideColor = Color.FromArgb(222, 226, 232);
        private static readonly Color GlyphColor = Color.FromArgb(122, 130, 144);
        private static readonly Color SectionColor = Color.FromArgb(246, 247, 249);
        private static readonly Color HoverColor = Color.FromArgb(236, 243, 251);
        private static readonly Color SelectionColor = Color.FromArgb(0, 120, 215);
        private static readonly Color InactiveSelectionColor = Color.FromArgb(228, 231, 236);
        private static readonly Color HitBackColor = Color.FromArgb(255, 228, 112);
        private static readonly Color HitTextColor = Color.FromArgb(74, 52, 0);

        private static readonly Dictionary<int, Color> RarityColors = new Dictionary<int, Color>
        {
            [1] = Color.FromArgb(128, 132, 138),
            [2] = Color.FromArgb(74, 131, 43),
            [3] = Color.FromArgb(44, 114, 222),
            [4] = Color.FromArgb(162, 86, 225),
            [5] = Color.FromArgb(201, 163, 106)
        };

        private static readonly Dictionary<string, Color> ElementColors = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase)
        {
            ["Pyro"] = Color.FromArgb(239, 102, 62),
            ["Hydro"] = Color.FromArgb(72, 152, 240),
            ["Dendro"] = Color.FromArgb(120, 180, 60),
            ["Electro"] = Color.FromArgb(160, 110, 220),
            ["Anemo"] = Color.FromArgb(60, 190, 170),
            ["Cryo"] = Color.FromArgb(150, 200, 240),
            ["Geo"] = Color.FromArgb(222, 170, 60)
        };

        // Made once: every line of the list is painted with these.
        private static readonly Brush SelectionBrush = new SolidBrush(SelectionColor);
        private static readonly Brush InactiveSelectionBrush = new SolidBrush(InactiveSelectionColor);
        private static readonly Brush HoverBrush = new SolidBrush(HoverColor);
        private static readonly Brush SectionBrush = new SolidBrush(SectionColor);
        private static readonly Brush HitBrush = new SolidBrush(HitBackColor);
        private static readonly Brush GlyphBrush = new SolidBrush(GlyphColor);
        private static readonly Pen GuidePen = new Pen(GuideColor);

        private const TextFormatFlags MeasureFlags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        private const TextFormatFlags DrawFlags = MeasureFlags | TextFormatFlags.VerticalCenter;

        private readonly Font headingFont;
        private TreeNode hoverNode;
        // Where the text of a top-level line begins, before any horizontal scrolling.
        private int labelOrigin;

        public ResultTree()
        {
            DrawMode = TreeViewDrawMode.OwnerDrawAll;
            // Root lines leave a column before the top lines, where their fold marks go.
            ShowLines = false;
            ShowRootLines = true;
            // The control still places its own expand buttons under the ones drawn here,
            // so a click there folds and unfolds a line.
            ShowPlusMinus = true;
            HideSelection = false;
            HotTracking = false;
            ShowNodeToolTips = true;
            Scrollable = true;
            BorderStyle = BorderStyle.None;
            BackColor = Color.White;
            DoubleBuffered = true;
            Font = new Font("Segoe UI", 9F);
            ItemHeight = UiScale.Px(24);
            Indent = UiScale.Px(20);
            AccessibleName = "Scanned items";
            AccessibleDescription = "Everything the scan found, grouped by type. Type in the filter box to narrow it.";
            headingFont = new Font(Font, FontStyle.Bold);
        }

        /// <summary>Raised when the user presses Ctrl+C to copy the selected line.</summary>
        public event EventHandler CopyPressed;

        // How much of each line is put into the control.
        private enum Depth
        {
            /// <summary>What starts unfolded is filled in; the rest waits to be unfolded.</summary>
            Normal,
            All,
            None
        }

        private IList<ResultView> shown = new ResultView[0];

        /// <summary>Replaces the lines shown.</summary>
        public void Show(IList<ResultView> views)
        {
            shown = views;
            Fill(Depth.Normal);
        }

        /// <summary>Folds or unfolds every line shown.</summary>
        public void SetAll(bool expanded)
        {
            // Folded and unfolded through a fresh copy: doing it line by line costs
            // the control a pass over the whole list for each line.
            Fill(expanded ? Depth.All : Depth.None);
        }

        // The control lays out every line it holds, and thousands cost it a second.
        // A folded line therefore goes in with one stand-in in place of its lines,
        // which are put in when it is unfolded.
        private void Fill(Depth depth)
        {
            var built = new List<TreeNode>();
            foreach (var view in shown) built.Add(Build(view, depth, 0));
            BeginUpdate();
            try
            {
                SelectedNode = null;
                hoverNode = null;
                Nodes.Clear();
                foreach (var line in built) Nodes.Add(line);
            }
            finally { EndUpdate(); }
            labelOrigin = (Nodes.Count > 0 ? Nodes[0].Bounds.Left : Indent) + ScrolledRight();
        }

        private TreeNode Build(ResultView view, Depth depth, int level)
        {
            var node = view.Node;
            var line = new TreeNode(node.Name)
            {
                Tag = view,
                ToolTipText = node.IsGroup ? null : node.Name + (node.Meta.Length == 0 ? string.Empty : "   " + node.Meta)
            };
            if (view.Children.Count == 0) return line;
            bool filled = depth == Depth.All || (depth == Depth.Normal && (level == 0 || view.IsExpandedByDefault));
            if (!filled)
            {
                // The stand-in has no view, which tells it apart from a line.
                line.Nodes.Add(new TreeNode());
                return line;
            }
            foreach (var child in view.Children) line.Nodes.Add(Build(child, depth, level + 1));
            // Unfolded before it is part of the control, so the control gets it in that state.
            if (depth == Depth.All || view.IsExpandedByDefault || level == 0) line.Expand();
            return line;
        }

        protected override void OnBeforeExpand(TreeViewCancelEventArgs e)
        {
            base.OnBeforeExpand(e);
            var view = e.Node?.Tag as ResultView;
            if (view == null || e.Node.Nodes.Count != 1 || e.Node.Nodes[0].Tag != null) return;
            e.Node.Nodes.Clear();
            foreach (var child in view.Children) e.Node.Nodes.Add(Build(child, Depth.Normal, e.Node.Level + 1));
        }

        // Read from the scroll bar rather than from the control, so it is safe while painting.
        private int ScrolledRight()
        {
            if (!IsHandleCreated) return 0;
            var info = new ScrollInfo { cbSize = Marshal.SizeOf(typeof(ScrollInfo)), fMask = 4 };
            return NativeMethods.GetScrollInfo(Handle, 0, ref info) ? info.nPos : 0;
        }

        public ResultView Selected => SelectedNode?.Tag as ResultView;

        protected override void OnDrawNode(DrawTreeNodeEventArgs e)
        {
            var view = e.Node?.Tag as ResultView;
            if (view == null)
            {
                e.DrawDefault = true;
                return;
            }
            Draw(e.Graphics, view, e.Node, e.Bounds, e.State);
        }

        private void Draw(Graphics g, ResultView view, TreeNode line, Rectangle row, TreeNodeStates state)
        {
            var node = view.Node;
            int width = ClientSize.Width;
            // The rectangle that comes with the event is the whole line, from the left edge.
            // Where the text begins is worked out from the line's level: asking the line
            // itself, in the middle of a repaint, can stall the control.
            int top = row.Top;
            row = new Rectangle(0, top, width, ItemHeight);
            g.SetClip(row, CombineMode.Intersect);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            bool selected = (state & TreeNodeStates.Selected) != 0;
            bool active = selected && Focused;
            Color text = TextColor, muted = node.Flagged ? FlagColor : MutedColor;
            if (active)
            {
                g.FillRectangle(SelectionBrush, row);
                text = Color.White;
                muted = Color.FromArgb(214, 230, 250);
            }
            else if (selected)
            {
                g.FillRectangle(InactiveSelectionBrush, row);
            }
            else if (line == hoverNode)
            {
                g.FillRectangle(HoverBrush, row);
            }
            else if (line.Parent == null && node.IsGroup)
            {
                g.FillRectangle(SectionBrush, row);
            }

            int slack = UiScale.Px(4);
            int left = labelOrigin + Indent * line.Level - ScrolledRight();
            int middle = top + ItemHeight / 2;
            if (!selected) DrawGuides(g, line, left, top, row.Bottom, middle);
            if (line.Nodes.Count > 0)
            {
                int x = left - Indent / 2, r = UiScale.Px(5);
                PointF[] points = line.IsExpanded
                    ? new[] { new PointF(x - r, middle - r / 2), new PointF(x + r, middle - r / 2), new PointF(x, middle + r / 2) }
                    : new[] { new PointF(x - r / 2, middle - r), new PointF(x - r / 2, middle + r), new PointF(x + r / 2, middle) };
                g.FillPolygon(active ? Brushes.White : GlyphBrush, points);
            }

            // The facts keep to the right edge, so the name gives way when the window is narrow.
            int right = width - UiScale.Px(12);
            int stars = ScanSnapshot.StarCount(node.Meta);
            string starText = stars == 0 ? null : node.Meta.Substring(0, stars);
            string facts = node.Meta.Substring(stars);
            // Measured apart, as they are drawn apart: the stars come from another font, and a
            // measurement of the whole string leaves the text after them too little room.
            int starWidth = starText == null ? 0 : Measure(g, starText, Font);
            int factWidth = facts.Length == 0 ? 0 : Measure(g, facts, Font);
            int textLeft = left + slack / 2;
            if (!node.IsGroup && node.Element != null)
            {
                int diameter = UiScale.Px(8);
                using (var brush = new SolidBrush(ElementColor(node.Element)))
                    g.FillEllipse(brush, textLeft, middle - diameter / 2, diameter, diameter);
                textLeft += diameter + UiScale.Px(7);
            }
            bool heading = node.IsGroup && line.Parent == null;
            Font font = heading ? headingFont : Font;
            int room = right - textLeft - (starWidth + factWidth == 0 ? 0 : starWidth + factWidth + UiScale.Px(16));
            if (room < UiScale.Px(24)) room = UiScale.Px(24);

            // Too narrow for the whole name: the facts stay and the name is cut short.
            // The found term is underlaid in yellow when the whole name fits.
            int at = view.Hit == null || selected ? -1 : node.Name.IndexOf(view.Hit, StringComparison.OrdinalIgnoreCase);
            if (at < 0 || Measure(g, node.Name, font) > room)
            {
                TextRenderer.DrawText(g, node.Name, font, new Rectangle(textLeft, top, room, ItemHeight),
                    heading && !selected ? HeadingColor : text, DrawFlags | TextFormatFlags.EndEllipsis);
            }
            else
            {
                string before = node.Name.Substring(0, at);
                string hit = node.Name.Substring(at, view.Hit.Length);
                int first = Measure(g, before, font);
                int second = Measure(g, before + hit, font);
                // A little slack on the right of each part, so no letter of a part is clipped.
                Draw(g, before, font, new Rectangle(textLeft, top, first + slack, ItemHeight), text);
                g.FillRectangle(HitBrush, textLeft + first - UiScale.Px(1), middle - UiScale.Px(9), second - first + UiScale.Px(2), UiScale.Px(18));
                Draw(g, hit, font, new Rectangle(textLeft + first, top, second - first + slack, ItemHeight), HitTextColor);
                Draw(g, node.Name.Substring(at + view.Hit.Length), font,
                    new Rectangle(textLeft + second, top, Math.Max(0, room - second), ItemHeight), text);
            }

            if (starWidth + factWidth > 0)
            {
                int x = right - starWidth - factWidth;
                if (starText != null)
                {
                    Draw(g, starText, Font, new Rectangle(x, top, starWidth + slack, ItemHeight), RarityColor(node.Rarity));
                    x += starWidth;
                }
                Draw(g, facts, Font, new Rectangle(x, top, Math.Max(0, right - x) + slack, ItemHeight), muted);
            }
        }

        // Elbow to the line of the parent, then a guide under each level above that
        // still has more lines below this one.
        private void DrawGuides(Graphics g, TreeNode node, int left, int top, int bottom, int middle)
        {
            var pen = GuidePen;
            if (node.Parent != null)
            {
                int x = left - Indent - Indent / 2;
                g.DrawLine(pen, x, top, x, node.NextNode != null ? bottom : middle);
                g.DrawLine(pen, x, middle, node.Nodes.Count > 0 ? left - Indent / 2 : left - UiScale.Px(6), middle);
            }
            int distance = 2;
            for (var ancestor = node.Parent; ancestor != null; ancestor = ancestor.Parent, distance++)
            {
                if (ancestor.NextNode == null) continue;
                int x = left - distance * Indent - Indent / 2;
                g.DrawLine(pen, x, top, x, bottom);
            }
        }

        private static int Measure(Graphics g, string text, Font font)
        {
            return TextRenderer.MeasureText(g, text, font, new Size(int.MaxValue, int.MaxValue), MeasureFlags).Width;
        }

        private static void Draw(Graphics g, string text, Font font, Rectangle bounds, Color color)
        {
            TextRenderer.DrawText(g, text, font, bounds, color, DrawFlags);
        }

        private static Color ElementColor(string element)
        {
            Color color;
            return ElementColors.TryGetValue(element, out color) ? color : MutedColor;
        }

        private static Color RarityColor(int rarity)
        {
            Color color;
            return RarityColors.TryGetValue(rarity, out color) ? color : MutedColor;
        }

        protected override void OnClientSizeChanged(EventArgs e)
        {
            base.OnClientSizeChanged(e);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var node = GetNodeAt(e.X, e.Y);
            if (node == hoverNode) return;
            var previous = hoverNode;
            hoverNode = node;
            InvalidateLine(previous);
            InvalidateLine(node);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            var previous = hoverNode;
            hoverNode = null;
            InvalidateLine(previous);
        }

        private void InvalidateLine(TreeNode node)
        {
            if (node == null || node.TreeView != this) return;
            // The whole list: a line's place is not asked for while the control handles the mouse.
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Control && e.KeyCode == Keys.C && SelectedNode != null)
            {
                e.Handled = true;
                CopyPressed?.Invoke(this, EventArgs.Empty);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) headingFont?.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>A search box with a magnifier, a hint and a clear mark.</summary>
    internal sealed class FilterBox : Panel
    {
        private const int EM_SETCUEBANNER = 0x1501;
        private static readonly Color FrameColor = Color.FromArgb(205, 209, 216);
        private static readonly Color FocusColor = Color.FromArgb(0, 120, 215);
        private static readonly Color GlyphColor = Color.FromArgb(150, 158, 170);

        private readonly TextBox box;
        private readonly Label clear;
        private readonly Timer debounce;

        public FilterBox()
        {
            Size = new Size(UiScale.Px(320), UiScale.Px(28));
            BackColor = Color.White;
            Font = new Font("Segoe UI", 9F);
            Padding = new Padding(UiScale.Px(30), 0, UiScale.Px(26), 0);
            Margin = new Padding(0, 0, UiScale.Px(8), UiScale.Px(8));
            box = new TextBox
            {
                BorderStyle = BorderStyle.None,
                Font = Font,
                AutoSize = false,
                Text = string.Empty,
                AccessibleName = "Filter scanned items",
                AccessibleDescription = "Shows only the lines that contain every word typed here.",
                TabIndex = 0
            };
            box.HandleCreated += (sender, args) => SendMessage(box.Handle, EM_SETCUEBANNER, new IntPtr(1), "Filter by name, set, stat, character…");
            box.GotFocus += (sender, args) => Invalidate();
            box.LostFocus += (sender, args) => Invalidate();
            box.KeyDown += BoxKeyDown;
            box.TextChanged += (sender, args) =>
            {
                clear.Visible = box.TextLength > 0;
                debounce.Stop();
                debounce.Start();
            };
            clear = new Label
            {
                Text = "×",
                Dock = DockStyle.None,
                AutoSize = false,
                Size = new Size(UiScale.Px(22), UiScale.Px(22)),
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 12F),
                ForeColor = Color.Gray,
                Cursor = Cursors.Hand,
                Visible = false,
                TabStop = false,
                AccessibleName = "Clear the filter"
            };
            clear.MouseEnter += (sender, args) => clear.ForeColor = Color.FromArgb(34, 39, 46);
            clear.MouseLeave += (sender, args) => clear.ForeColor = Color.Gray;
            clear.Click += (sender, args) =>
            {
                box.Clear();
                Apply();
                box.Focus();
            };
            debounce = new Timer { Interval = 200 };
            debounce.Tick += (sender, args) => Apply();
            Controls.Add(box);
            Controls.Add(clear);
        }

        /// <summary>Raised when the filter is to be applied: as it is typed, and at once on Enter.</summary>
        public event EventHandler Applied;

        public string Filter => box.Text.Trim();

        public bool HasFilter => box.TextLength > 0;

        public void FocusFilter()
        {
            box.Focus();
            box.SelectAll();
        }

        /// <summary>Empties the box and applies that at once.</summary>
        public void Clear()
        {
            box.Clear();
            Apply();
        }

        private void Apply()
        {
            debounce.Stop();
            Applied?.Invoke(this, EventArgs.Empty);
        }

        private void BoxKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { e.Handled = true; e.SuppressKeyPress = true; Apply(); }
            else if (e.KeyCode == Keys.Escape && box.TextLength > 0)
            {
                e.Handled = true; e.SuppressKeyPress = true;
                box.Clear();
                Apply();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // Also reached while the box is still being made.
            if (box == null || clear == null) return;
            // A single-line text box keeps the height of its font, so it is centered by hand.
            int left = Math.Min(Padding.Left, Math.Max(0, Width / 3));
            int right = Math.Min(Padding.Right, Math.Max(0, Width / 3));
            box.SetBounds(left, Math.Max(0, (Height - box.Height) / 2), Math.Max(0, Width - left - right), box.Height);
            clear.Location = new Point(Width - right, Math.Max(0, (Height - clear.Height) / 2));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (box == null) return;
            var g = e.Graphics;
            using (var frame = new Pen(box.Focused ? FocusColor : FrameColor))
                g.DrawRectangle(frame, 0, 0, Width - 1, Height - 1);
            if (Width < Padding.Left + Padding.Right) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int middle = Height / 2;
            using (var pen = new Pen(box.Focused ? FocusColor : GlyphColor, UiScale.Px(1.4F)))
            {
                g.DrawEllipse(pen, UiScale.Px(8), middle - UiScale.Px(7), UiScale.Px(9), UiScale.Px(9));
                g.DrawLine(pen, UiScale.Px(17), middle + UiScale.Px(2), UiScale.Px(21), middle + UiScale.Px(6));
            }
        }

        [DllImport("user32.dll", EntryPoint = "SendMessage", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, string lParam);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                debounce.Dispose();
                Font?.Dispose();
                clear?.Font?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
