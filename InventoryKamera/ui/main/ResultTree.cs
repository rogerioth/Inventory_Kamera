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

        [DllImport("user32.dll")]
        internal static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);
    }

    /// <summary>
    /// The lines of a scan as a tree: a shape, the name, and the facts on the right. The whole
    /// line answers the pointer, as it does in a file list. Lines that do not match the filter
    /// are left out before they reach the control.
    /// </summary>
    internal sealed class ResultTree : TreeView
    {
        private const string NotRecognized = "Not recognized";

        private const int TvmSetExtendedStyle = 0x1100 + 44;
        private const int TvsExDoubleBuffer = 0x0004;
        private const int WmLButtonDown = 0x0201;
        private const int WmLButtonDoubleClick = 0x0203;
        private const int WmRButtonDown = 0x0204;
        private const int WmKeyDown = 0x0100;
        private const int WmHScroll = 0x0114;
        private const int WmVScroll = 0x0115;
        private const int WmMouseWheel = 0x020A;

        private static readonly Color TextColor = Color.FromArgb(34, 39, 46);
        private static readonly Color MutedColor = Color.FromArgb(112, 120, 134);
        private static readonly Color FlagColor = Color.FromArgb(176, 34, 34);
        private static readonly Color GuideColor = Color.FromArgb(222, 226, 232);
        private static readonly Color MarkColor = Color.FromArgb(122, 130, 144);
        private static readonly Color SectionColor = Color.FromArgb(246, 247, 249);
        private static readonly Color SectionLineColor = Color.FromArgb(228, 231, 236);
        private static readonly Color HoverColor = Color.FromArgb(240, 244, 249);
        private static readonly Color SelectionColor = Color.FromArgb(214, 232, 249);
        private static readonly Color SelectionBarColor = Color.FromArgb(15, 108, 189);
        private static readonly Color InactiveSelectionColor = Color.FromArgb(229, 232, 237);
        private static readonly Color HitBackColor = Color.FromArgb(255, 222, 96);
        private static readonly Color HitTextColor = Color.FromArgb(74, 52, 0);
        private static readonly Color ShapeColor = Color.FromArgb(96, 110, 138);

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
            ["Cryo"] = Color.FromArgb(120, 190, 235),
            ["Geo"] = Color.FromArgb(222, 170, 60)
        };

        private static readonly Dictionary<string, IconKind> ElementShapes = new Dictionary<string, IconKind>(StringComparer.OrdinalIgnoreCase)
        {
            ["Pyro"] = IconKind.Fire,
            ["Hydro"] = IconKind.Droplet,
            ["Dendro"] = IconKind.Leaf,
            ["Electro"] = IconKind.Bolt,
            ["Anemo"] = IconKind.Wind,
            ["Cryo"] = IconKind.Snowflake,
            ["Geo"] = IconKind.Mountain
        };

        // The facts of a line end with this when the item is locked; the lock is drawn instead.
        private const string LockedText = " · locked";

        // Made once: every line of the list is painted with these.
        private static readonly Brush HoverBrush = new SolidBrush(HoverColor);
        private static readonly Brush SelectionBrush = new SolidBrush(SelectionColor);
        private static readonly Brush SelectionBarBrush = new SolidBrush(SelectionBarColor);
        private static readonly Brush InactiveSelectionBrush = new SolidBrush(InactiveSelectionColor);
        private static readonly Brush SectionBrush = new SolidBrush(SectionColor);
        private static readonly Brush SectionLineBrush = new SolidBrush(SectionLineColor);
        private static readonly Brush HitBrush = new SolidBrush(HitBackColor);
        private static readonly Pen GuidePen = new Pen(GuideColor) { DashStyle = DashStyle.Dot };

        private const TextFormatFlags MeasureFlags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        private const TextFormatFlags DrawFlags = MeasureFlags | TextFormatFlags.VerticalCenter;

        private readonly Font headingFont;
        private readonly Pen markPen;
        private TreeNode hoverNode;
        // The top of the line the pointer is on, kept so that the line can be repainted alone.
        private int hoverTop = -1;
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
            // The control's own test of where the pointer is then names a line anywhere
            // across it, not only over its name.
            FullRowSelect = true;
            HideSelection = false;
            HotTracking = false;
            ShowNodeToolTips = true;
            Scrollable = true;
            BorderStyle = BorderStyle.None;
            BackColor = Color.White;
            Font = new Font("Segoe UI", 9F);
            ItemHeight = UiScale.Px(26);
            Indent = UiScale.Px(22);
            AccessibleName = "Scanned items";
            AccessibleDescription = "Everything the scan found, grouped by type. Type in the filter box to narrow it.";
            headingFont = new Font(Font, FontStyle.Bold);
            markPen = new Pen(MarkColor, UiScale.Px(1.6F)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        }

        /// <summary>Raised when the user presses Ctrl+C to copy the selected line.</summary>
        public event EventHandler CopyPressed;

        /// <summary>The line the pointer rests on, if any.</summary>
        internal TreeNode HoverNode => hoverNode;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // The control draws into a picture first and shows that whole: without this, every
            // repaint wipes the list clean on the screen before drawing it back.
            NativeMethods.SendMessage(Handle, TvmSetExtendedStyle, new IntPtr(TvsExDoubleBuffer), new IntPtr(TvsExDoubleBuffer));
        }

        // The shape drawn before a line: one for each group, one for each kind of item, the
        // element for a character, a folder for a group inside a group.
        internal static IconKind IconFor(ResultNode node, bool expanded)
        {
            if (node.Flagged) return IconKind.Warning;
            if (node.IsGroup)
            {
                switch (node.Name)
                {
                    case "Characters": return IconKind.UserGroup;
                    case "Weapons": return IconKind.Khanda;
                    case "Artifacts": return IconKind.HatWizard;
                    case "Materials": return IconKind.Gem;
                    case "Character Development Items": return IconKind.Book;
                    case "Achievements": return IconKind.Trophy;
                    case NotRecognized: return IconKind.Warning;
                    default: return expanded ? IconKind.FolderOpen : IconKind.Folder;
                }
            }
            switch (node.Kind)
            {
                case ResultKind.Character: return ElementShape(node.Element);
                case ResultKind.Weapon: return IconKind.Khanda;
                case ResultKind.Artifact: return IconKind.HatWizard;
                case ResultKind.Material: return IconKind.Gem;
                case ResultKind.DevelopmentItem: return IconKind.Book;
                case ResultKind.Achievement: return IconKind.Award;
                case ResultKind.Unresolved: return IconKind.Warning;
                default: return IconKind.None;
            }
        }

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
                hoverTop = -1;
                // Every line is a new one: what was open in the old ones is not found again.
                openLines.Clear();
                Nodes.Clear();
                foreach (var line in built) Nodes.Add(line);
            }
            finally { EndUpdate(); }
            labelOrigin = (Nodes.Count > 0 ? Nodes[0].Bounds.Left : Indent) + ScrolledRight();
        }

        // The tip of a line: its name and its facts. A group has none.
        private static string TipOf(ResultNode node)
        {
            if (node.IsGroup) return null;
            return node.Name + (node.Meta.Length == 0 ? string.Empty : "   " + node.Meta);
        }

        private TreeNode Build(ResultView view, Depth depth, int level)
        {
            var node = view.Node;
            var line = new TreeNode(node.Name)
            {
                Tag = view,
                ToolTipText = TipOf(node)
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
            if (depth == Depth.All || view.IsExpandedByDefault || level == 0)
            {
                line.Expand();
                openLines.Add(line);
            }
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

        // Which lines are meant to be open. The control on its own forgets that for the lines
        // below one as soon as that one is folded, and opens it with them all folded: when a
        // line is opened, those below it that are meant to be open are opened again.
        private readonly HashSet<TreeNode> openLines = new HashSet<TreeNode>();
        // The line the reader is folding, from the moment they do until what they did is handled.
        private TreeNode folding;

        protected override void OnAfterExpand(TreeViewEventArgs e)
        {
            base.OnAfterExpand(e);
            if (e.Node == null) return;
            openLines.Add(e.Node);
            Reopen(e.Node);
        }

        protected override void OnAfterCollapse(TreeViewEventArgs e)
        {
            base.OnAfterCollapse(e);
            // Folding a line folds every open line below it first, each with a notice of its own.
            // Only the line the reader folded is meant to stay folded: the others wait to be
            // opened with it. A line folded with no reader behind it is taken as meant.
            if (e.Node != null && (folding == null || e.Node == folding)) openLines.Remove(e.Node);
        }

        // Opens the lines below one that are meant to be open. One under a line still folded is
        // opened all the same: it shows when that line is.
        private void Reopen(TreeNode line)
        {
            foreach (TreeNode child in line.Nodes)
            {
                // A stand-in stands for lines not put in yet, none of which was ever open.
                if (child.Tag == null) continue;
                // Opening one opens what is meant to be open below it, in its turn.
                if (openLines.Contains(child)) child.Expand();
                else Reopen(child);
            }
        }

        // Read from the scroll bar rather than from the control, so it is safe while painting.
        private int ScrolledRight()
        {
            if (!IsHandleCreated) return 0;
            var info = new ScrollInfo { cbSize = Marshal.SizeOf(typeof(ScrollInfo)), fMask = 4 };
            return NativeMethods.GetScrollInfo(Handle, 0, ref info) ? info.nPos : 0;
        }

        public ResultView Selected => SelectedNode?.Tag as ResultView;

        #region The pointer

        // A click, a double-click and a right-click all go by the line under the pointer,
        // wherever across it that is. The control itself goes by the name alone.
        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WmLButtonDown:
                {
                    Point point = Place(m.LParam);
                    // A click on a fold mark folds that line, and only that one, by the reader's will.
                    var on = HitTest(point);
                    TreeNode folded = on.Location == TreeViewHitTestLocations.PlusMinus ? on.Node : null;
                    if (folded != null) folding = folded;
                    base.WndProc(ref m);
                    // Cleared only when set here: messages the control sends itself while it
                    // handles the click come through here too, in the middle of the folding.
                    if (folded != null) folding = null;
                    Pick(point);
                    return;
                }
                case WmLButtonDoubleClick:
                    // Answered here, not by the control: it would change a line a second time
                    // when the first of the two clicks had already done it.
                    m.Result = IntPtr.Zero;
                    Twice(Place(m.LParam));
                    return;
                case WmRButtonDown:
                    Pick(Place(m.LParam));
                    base.WndProc(ref m);
                    return;
            }
            // Left folds the selected line, and only that one, by the reader's will.
            bool left = m.Msg == WmKeyDown && m.WParam.ToInt32() == (int)Keys.Left && SelectedNode != null;
            if (left) folding = SelectedNode;
            base.WndProc(ref m);
            if (left) folding = null;
            // After the list moved under the pointer, the line it is on is another one.
            if (m.Msg == WmKeyDown || m.Msg == WmMouseWheel || m.Msg == WmVScroll || m.Msg == WmHScroll)
            {
                hoverNode = null;
                hoverTop = -1;
                Point now = PointToClient(Cursor.Position);
                bool inside = ClientRectangle.Contains(now);
                Hover(inside ? LineAt(now) : null, now.Y);
            }
        }

        private static Point Place(IntPtr where)
        {
            long packed = where.ToInt64();
            return new Point((short)(packed & 0xFFFF), (short)((packed >> 16) & 0xFFFF));
        }

        // The line at a point, over its name or anywhere to the right of it.
        private TreeNode LineAt(Point point)
        {
            TreeNode line = HitTest(point).Node;
            if (line != null) return line;
            // Not found across the line: looked for along the names.
            for (TreeNode visible = TopNode; visible != null; visible = visible.NextVisibleNode)
            {
                if (visible.Bounds.Bottom > point.Y) return visible.Bounds.Top <= point.Y ? visible : null;
            }
            return null;
        }

        private void Pick(Point point)
        {
            TreeNode line = LineAt(point);
            // A stand-in for lines not unfolded yet is not a line to pick.
            if (line != null && line.Tag != null && SelectedNode != line) SelectedNode = line;
        }

        // A double-click on a line with lines below it folds or unfolds it. On the fold mark,
        // the first click has already done it.
        private void Twice(Point point)
        {
            TreeViewHitTestInfo hit = HitTest(point);
            TreeNode line = hit.Node ?? LineAt(point);
            if (line == null) return;
            var twice = new MouseEventArgs(MouseButtons.Left, 2, point.X, point.Y, 0);
            bool open = line.IsExpanded;
            // Told of the second click, the control changes the line itself, and folds every open
            // line below it first: it is told here which line is the reader's.
            folding = line;
            base.OnMouseDown(twice);
            base.OnDoubleClick(EventArgs.Empty);
            base.OnMouseDoubleClick(twice);
            folding = null;
            // Changed by the control, or not one to change: not changed again here.
            if (line.Nodes.Count == 0 || hit.Location == TreeViewHitTestLocations.PlusMinus || line.IsExpanded != open) return;
            folding = line;
            line.Toggle();
            folding = null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Hover(LineAt(e.Location), e.Y);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            Hover(null, -1);
        }

        // The line the pointer is on is repainted when it changes, and only the lines that change:
        // repainting the whole list for every move of the pointer is what made it blink.
        private void Hover(TreeNode line, int y)
        {
            if (line == hoverNode) return;
            if (hoverNode != null && hoverTop >= 0) Invalidate(new Rectangle(0, hoverTop, ClientSize.Width, ItemHeight));
            hoverNode = line;
            hoverTop = line == null ? -1 : y - y % ItemHeight;
            if (line != null) Invalidate(new Rectangle(0, hoverTop, ClientSize.Width, ItemHeight));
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

        #endregion

        #region Drawing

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

        private void Draw(Graphics g, ResultView view, TreeNode line, Rectangle bounds, TreeNodeStates state)
        {
            // The rectangle that comes with the event is the whole line, from the left edge.
            // Where the text begins is worked out from the line's level: asking the line
            // itself, in the middle of a repaint, can stall the control.
            var geometry = new Geometry(new Rectangle(0, bounds.Top, ClientSize.Width, ItemHeight), labelOrigin + Indent * line.Level - ScrolledRight());
            g.SetClip(geometry.Row, CombineMode.Intersect);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            bool selected = (state & TreeNodeStates.Selected) != 0;
            var node = view.Node;
            PaintGround(g, geometry, line, selected, IsHeading(node, line));
            PaintMark(g, geometry, line, selected);

            var facts = new Facts(g, node, Font);
            PaintName(g, geometry, view, line, facts, selected);
            PaintShape(g, geometry, node, line);
            PaintFacts(g, geometry, node, line, facts, selected);
        }

        // Where a line is drawn: its row across the list, where its shape begins, the line's
        // middle, and the edge its facts end at.
        private struct Geometry
        {
            public readonly Rectangle Row;
            public readonly int Left, Middle, Right;

            public Geometry(Rectangle row, int left)
            {
                Row = row;
                Left = left;
                Middle = row.Top + row.Height / 2;
                // The facts keep to the right edge, so the name gives way when the window is narrow.
                Right = row.Width - UiScale.Px(12);
            }

            /// <summary>Where the name begins, after the shape.</summary>
            public int NameLeft => Left + UiScale.Px(15) + UiScale.Px(7);
        }

        // The facts of a line, kept to its right edge: the stars of its rarity, its words, and the
        // lock of a locked item. Measured apart, as they are drawn apart: a measurement that took
        // the stars for letters leaves the text after them the wrong room.
        private struct Facts
        {
            public readonly int Stars, StarHeight, StarWidth, TextWidth, LockWidth, Gap, Width;
            public readonly string Text;

            public Facts(Graphics g, ResultNode node, Font font)
            {
                bool locked = node.Meta.EndsWith(LockedText, StringComparison.Ordinal);
                Stars = ScanSnapshot.StarCount(node.Meta);
                // The stars are shapes, and the mark that parted them from the rest is drawn as a gap.
                string words = node.Meta.Substring(Stars);
                if (Stars > 0 && words.StartsWith(" · ", StringComparison.Ordinal)) words = words.Substring(3);
                // A locked item says so with a lock rather than with the word.
                Text = locked ? words.Substring(0, words.Length - LockedText.Length) : words;
                StarHeight = UiScale.Px(11);
                StarWidth = Stars == 0 ? 0 : (int)Math.Ceiling(Glyph.StarsWidth(Stars, StarHeight));
                TextWidth = Text.Length == 0 ? 0 : Measure(g, Text, font);
                LockWidth = locked ? UiScale.Px(11) : 0;
                Gap = UiScale.Px(7);
                Width = StarWidth + TextWidth + LockWidth + (Stars > 0 && TextWidth + LockWidth > 0 || LockWidth > 0 && TextWidth > 0 ? Gap : 0);
            }
        }

        // A group at the top of the list.
        private static bool IsHeading(ResultNode node, TreeNode line)
        {
            return node.IsGroup && line.Parent == null;
        }

        // A heading is in bold.
        private Font FontOf(ResultNode node, TreeNode line)
        {
            return IsHeading(node, line) ? headingFont : Font;
        }

        // The colour of the facts: muted, and still less on a selected line, unless they are a problem.
        private static Color MutedOf(ResultNode node, bool selected)
        {
            if (selected) return node.Flagged ? FlagColor : Color.FromArgb(84, 96, 114);
            return node.Flagged ? FlagColor : MutedColor;
        }

        // What lies under a line: its selection, the pointer resting on it, or the band of a heading.
        private void PaintGround(Graphics g, Geometry geometry, TreeNode line, bool selected, bool heading)
        {
            if (selected)
            {
                g.FillRectangle(Focused ? SelectionBrush : InactiveSelectionBrush, geometry.Row);
                if (Focused) g.FillRectangle(SelectionBarBrush, 0, geometry.Row.Top, UiScale.Px(3), ItemHeight);
            }
            else if (line == hoverNode)
            {
                g.FillRectangle(HoverBrush, geometry.Row);
            }
            else if (heading)
            {
                g.FillRectangle(SectionBrush, geometry.Row);
                g.FillRectangle(SectionLineBrush, 0, geometry.Row.Bottom - 1, geometry.Row.Width, 1);
            }
        }

        // The guides from the lines above, and the mark that folds a line or unfolds it.
        private void PaintMark(Graphics g, Geometry geometry, TreeNode line, bool selected)
        {
            // The guides are single pixels: drawn sharp, they stay a hairline rather than fading
            // into two half-covered rows of pixels.
            g.SmoothingMode = SmoothingMode.None;
            if (!selected) DrawGuides(g, line, geometry.Left, geometry.Row.Top, geometry.Row.Bottom, geometry.Middle);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool active = selected && Focused;
            if (line.Nodes.Count > 0) DrawMark(g, geometry.Left - Indent / 2, geometry.Middle, line.IsExpanded, active ? SelectionBarColor : MarkColor);
        }

        // The name of the line. Too narrow for the whole name: the facts stay and the name is cut
        // short. The found term is underlaid in yellow when the whole name fits.
        private void PaintName(Graphics g, Geometry geometry, ResultView view, TreeNode line, Facts facts, bool selected)
        {
            var node = view.Node;
            Font font = FontOf(node, line);
            int room = geometry.Right - geometry.NameLeft - (facts.Width == 0 ? 0 : facts.Width + UiScale.Px(16));
            if (room < UiScale.Px(24)) room = UiScale.Px(24);

            int at = view.Hit == null || selected ? -1 : node.Name.IndexOf(view.Hit, StringComparison.OrdinalIgnoreCase);
            if (at < 0 || Measure(g, node.Name, font) > room)
            {
                Draw(g, node.Name, font, new Rectangle(geometry.NameLeft, geometry.Row.Top, room, ItemHeight), TextColor, TextFormatFlags.EndEllipsis);
                return;
            }
            string before = node.Name.Substring(0, at);
            string hit = node.Name.Substring(at, view.Hit.Length);
            int first = Measure(g, before, font);
            int second = Measure(g, before + hit, font);
            // A little slack on the right of each part, so no letter of a part is clipped.
            int slack = UiScale.Px(4);
            Draw(g, before, font, new Rectangle(geometry.NameLeft, geometry.Row.Top, first + slack, ItemHeight), TextColor);
            g.FillRectangle(HitBrush, geometry.NameLeft + first - UiScale.Px(1), geometry.Middle - UiScale.Px(9), second - first + UiScale.Px(2), UiScale.Px(18));
            Draw(g, hit, font, new Rectangle(geometry.NameLeft + first, geometry.Row.Top, second - first + slack, ItemHeight), HitTextColor);
            Draw(g, node.Name.Substring(at + view.Hit.Length), font,
                new Rectangle(geometry.NameLeft + second, geometry.Row.Top, Math.Max(0, room - second), ItemHeight), TextColor);
        }

        private static void PaintShape(Graphics g, Geometry geometry, ResultNode node, TreeNode line)
        {
            int shapeSize = UiScale.Px(15);
            IconKind shape = IconFor(node, line.IsExpanded);
            // Drawn last, over the name if the two meet.
            Glyph.Draw(g, shape, new Rectangle(geometry.Left, geometry.Middle - shapeSize / 2 - UiScale.Px(1), shapeSize, shapeSize), ColorOf(shape));
        }

        private void PaintFacts(Graphics g, Geometry geometry, ResultNode node, TreeNode line, Facts facts, bool selected)
        {
            if (facts.Width == 0) return;
            int x = geometry.Right - facts.Width;
            if (facts.Stars > 0)
            {
                Glyph.DrawStars(g, facts.Stars, x, geometry.Middle, facts.StarHeight, RarityColor(node.Rarity));
                x += facts.StarWidth + (facts.TextWidth + facts.LockWidth > 0 ? facts.Gap : 0);
            }
            if (facts.TextWidth > 0)
            {
                Draw(g, facts.Text, FontOf(node, line), new Rectangle(x, geometry.Row.Top, facts.TextWidth + UiScale.Px(4), ItemHeight), MutedOf(node, selected));
                x += facts.TextWidth + (facts.LockWidth > 0 ? facts.Gap : 0);
            }
            // A locked item says so with a lock rather than with the word.
            if (facts.LockWidth > 0) Glyph.Draw(g, IconKind.Lock, new Rectangle(x, geometry.Middle - UiScale.Px(5), facts.LockWidth, UiScale.Px(11)), MutedOf(node, selected));
        }

        // The colour each shape is drawn in: the element's own, a colour for a kind of item,
        // the mark of a warning, or the ink of the list for the rest.
        internal static Color ColorOf(IconKind shape)
        {
            switch (shape)
            {
                case IconKind.Fire: return ElementColors["Pyro"];
                case IconKind.Droplet: return ElementColors["Hydro"];
                case IconKind.Leaf: return ElementColors["Dendro"];
                case IconKind.Bolt: return ElementColors["Electro"];
                case IconKind.Wind: return ElementColors["Anemo"];
                case IconKind.Snowflake: return ElementColors["Cryo"];
                case IconKind.Mountain: return ElementColors["Geo"];
                case IconKind.HatWizard: return Color.FromArgb(139, 111, 192);
                case IconKind.Gem: return Color.FromArgb(58, 158, 120);
                case IconKind.Book: return Color.FromArgb(56, 138, 176);
                case IconKind.Trophy:
                case IconKind.Award: return Color.FromArgb(201, 154, 46);
                case IconKind.Warning: return FlagColor;
                default: return ShapeColor;
            }
        }

        // A small chevron: down for a line that is open, to the right for one that is closed.
        private void DrawMark(Graphics g, int x, int middle, bool expanded, Color color)
        {
            int r = UiScale.Px(3);
            markPen.Color = color;
            if (expanded)
            {
                g.DrawLine(markPen, x - r, middle - UiScale.Px(2), x, middle + UiScale.Px(1));
                g.DrawLine(markPen, x, middle + UiScale.Px(1), x + r, middle - UiScale.Px(2));
            }
            else
            {
                g.DrawLine(markPen, x - UiScale.Px(1), middle - r, x + UiScale.Px(2), middle);
                g.DrawLine(markPen, x + UiScale.Px(2), middle, x - UiScale.Px(1), middle + r);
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
                g.DrawLine(pen, x, middle, node.Nodes.Count > 0 ? left - Indent / 2 + UiScale.Px(6) : left - UiScale.Px(8), middle);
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

        private static void Draw(Graphics g, string text, Font font, Rectangle bounds, Color color, TextFormatFlags more = 0)
        {
            TextRenderer.DrawText(g, text, font, bounds, color, DrawFlags | more);
        }

        private static IconKind ElementShape(string element)
        {
            IconKind shape;
            return element != null && ElementShapes.TryGetValue(element, out shape) ? shape : IconKind.User;
        }

        private static Color RarityColor(int rarity)
        {
            Color color;
            return RarityColors.TryGetValue(rarity, out color) ? color : MutedColor;
        }

        #endregion

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                headingFont?.Dispose();
                markPen?.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>A search box with a magnifier, a hint and a clear mark.</summary>
    internal sealed class FilterBox : Panel
    {
        private const int EM_SETCUEBANNER = 0x1501;
        private static readonly Color FrameColor = Color.FromArgb(205, 209, 216);
        private static readonly Color FocusColor = Color.FromArgb(15, 108, 189);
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

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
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
            // A rounded frame, as the commands beside it have.
            using (var frame = new Pen(box.Focused ? FocusColor : FrameColor))
            {
                var edge = new Rectangle(0, 0, Width - 1, Height - 1);
                using (var way = RoundRect(edge, UiScale.Px(3))) g.DrawPath(frame, way);
            }
            if (Width < Padding.Left + Padding.Right) return;
            int middle = Height / 2;
            Glyph.Draw(g, IconKind.Search, new Rectangle(UiScale.Px(8), middle - UiScale.Px(7), UiScale.Px(14), UiScale.Px(14)), box.Focused ? FocusColor : GlyphColor);
        }

        // The frame drawn around a box with rounded corners.
        internal static GraphicsPath RoundRect(Rectangle box, int radius)
        {
            var way = new GraphicsPath();
            int d = radius * 2;
            way.AddArc(box.Left, box.Top, d, d, 180, 90);
            way.AddArc(box.Right - d, box.Top, d, d, 270, 90);
            way.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
            way.AddArc(box.Left, box.Bottom - d, d, d, 90, 90);
            way.CloseFigure();
            return way;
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
