using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace InventoryKamera.ui
{
    /// <summary>
    /// The divider between the scanner and the log. Its grip is dragged to give either
    /// side more room, moved with the arrow keys, and double-clicked to give the log most
    /// of the window and then to bring the scanner back. Neither panel keeps a fixed size,
    /// so both take their share when the window is resized.
    /// </summary>
    internal sealed class LogSplitter : SplitContainer
    {
        private readonly GripHandle grip;
        private bool placing;

        // The scanner's share of the room when the log does not have most of it.
        private double scannerShare = 0.72;

        public LogSplitter()
        {
            Orientation = Orientation.Horizontal;
            FixedPanel = FixedPanel.None;
            // The grip takes the pointer, and it moves the divider itself.
            IsSplitterFixed = true;
            grip = new GripHandle(this);
            Move += (sender, e) => PlaceGrip();
            Resize += (sender, e) => PlaceGrip();
            SplitterMoved += (sender, e) => PlaceGrip();
            VisibleChanged += (sender, e) => PlaceGrip();
        }

        /// <summary>The handle on the divider: what the pointer drags and the keyboard moves.</summary>
        public Control Grip => grip;

        /// <summary>True when the log has most of the window.</summary>
        public bool IsExpanded => !Panel2Collapsed && SplitterDistance <= ExpandedDistance;

        // Where the divider sits when the log has most of the window: the scanner keeps
        // its minimum, or a fifth of the room.
        private int ExpandedDistance => Math.Max(Panel1MinSize, Room / 5);

        // The height the two panels share, the divider left out.
        private int Room => Math.Max(0, Height - SplitterWidth);

        /// <summary>The most the log can be given, in pixels.</summary>
        public int LargestPanel2Height => Math.Max(0, Room - Panel1MinSize);

        /// <summary>Gives the log most of the window, or gives the scanner its share back.</summary>
        public void ToggleExpanded()
        {
            if (Panel2Collapsed || Room <= 0) return;
            if (IsExpanded)
            {
                SetDistance((int)Math.Round(Room * scannerShare));
                return;
            }
            scannerShare = (double)Panel1.Height / Room;
            SetDistance(ExpandedDistance);
        }

        /// <summary>Moves the divider so the log is the given height, as far as the minimums of the panels allow.</summary>
        public void SetPanel2Height(int height)
        {
            SetDistance(Room - height);
        }

        private void SetDistance(int distance)
        {
            SplitterDistance = Math.Max(Panel1MinSize, Math.Min(Room - Panel2MinSize, distance));
        }

        // A SplitContainer keeps no child beside its two panels, so the grip belongs to
        // its parent: it is kept over the divider and in front of everything else there.
        private void PlaceGrip()
        {
            if (placing || grip == null) return;
            Control parent = Parent;
            if (parent == null || !IsHandleCreated || IsDisposed)
            {
                grip.Visible = false;
                return;
            }
            placing = true;
            try
            {
                if (grip.Parent != parent)
                {
                    parent.Controls.Add(grip);
                    // After the scanner and the log in the tab order, and in front whenever the parent lays itself out.
                    grip.TabIndex = TabIndex + 1;
                    parent.Layout += (sender, e) => PlaceGrip();
                }
                if (parent.Controls.GetChildIndex(grip) != 0) grip.BringToFront();
                grip.Bounds = parent.RectangleToClient(RectangleToScreen(SplitterRectangle));
                grip.Visible = Visible && !Panel2Collapsed;
            }
            finally
            {
                placing = false;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            PlaceGrip();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (grip != null) grip.Visible = false;
            base.OnHandleDestroyed(e);
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            PlaceGrip();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && grip != null && !grip.IsDisposed)
            {
                if (grip.Parent != null) grip.Parent.Controls.Remove(grip);
                grip.Dispose();
            }
            base.Dispose(disposing);
        }

        /// <summary>The handle on the divider, kept over it by its owner.</summary>
        private sealed class GripHandle : Control
        {
            private static readonly Color RestColor = Color.FromArgb(176, 183, 196);
            private static readonly Color HotColor = Color.FromArgb(96, 108, 128);
            private static readonly Color HeldColor = Color.FromArgb(15, 108, 189);
            private static readonly Color LineColor = Color.FromArgb(214, 218, 224);

            private readonly LogSplitter owner;
            private bool hot;
            private bool dragging;
            private int dragFromY;
            private int dragFromDistance;

            public GripHandle(LogSplitter owner)
            {
                this.owner = owner;
                SetStyle(CommandFace.DrawnHere, true);
                Cursor = Cursors.HSplit;
                TabStop = true;
                AccessibleRole = AccessibleRole.Grip;
                AccessibleName = "Log divider";
                AccessibleDescription =
                    "Drag to give the log or the scanner more room. The arrow keys move it, " +
                    "and a double click gives the log most of the window.";
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                hot = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                hot = false;
                Invalidate();
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                Focus();
                dragFromY = PointToScreen(e.Location).Y;
                dragFromDistance = owner.SplitterDistance;
                dragging = true;
                Invalidate();
            }

            // The drag follows the pointer while the grip holds the capture, wherever the pointer is.
            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (dragging)
                    owner.SetDistance(dragFromDistance + PointToScreen(e.Location).Y - dragFromY);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (e.Button != MouseButtons.Left) return;
                EndDrag();
            }

            // The capture leaves when the button is released elsewhere or the window loses the pointer.
            protected override void OnMouseCaptureChanged(EventArgs e)
            {
                base.OnMouseCaptureChanged(e);
                if (!Capture) EndDrag();
            }

            private void EndDrag()
            {
                if (!dragging) return;
                dragging = false;
                Invalidate();
            }

            protected override void OnMouseDoubleClick(MouseEventArgs e)
            {
                base.OnMouseDoubleClick(e);
                owner.ToggleExpanded();
            }

            // The keys of the grip are its own, not a dialog's.
            protected override bool IsInputKey(Keys keyData)
            {
                switch (keyData & Keys.KeyCode)
                {
                    case Keys.Up:
                    case Keys.Down:
                    case Keys.Prior:
                    case Keys.Next:
                    case Keys.Home:
                    case Keys.End:
                        return true;
                    default:
                        return base.IsInputKey(keyData);
                }
            }

            // Up gives the log more room, Down gives the scanner more; a page at a time
            // with Page Up and Page Down, all the way with Home and End.
            protected override void OnKeyDown(KeyEventArgs e)
            {
                int step = e.KeyCode == Keys.Prior || e.KeyCode == Keys.Next ? UiScale.Px(80) : UiScale.Px(8);
                switch (e.KeyCode)
                {
                    case Keys.Up:
                    case Keys.Prior:
                        owner.SetDistance(owner.SplitterDistance - step);
                        break;
                    case Keys.Down:
                    case Keys.Next:
                        owner.SetDistance(owner.SplitterDistance + step);
                        break;
                    case Keys.Home:
                        owner.SetDistance(0);
                        break;
                    case Keys.End:
                        owner.SetDistance(owner.Room);
                        break;
                    case Keys.Enter:
                    case Keys.Space:
                        owner.ToggleExpanded();
                        break;
                    default:
                        base.OnKeyDown(e);
                        return;
                }
                e.Handled = true;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                var face = ClientRectangle;
                var ground = Parent == null ? SystemColors.Control : Parent.BackColor;
                g.Clear(ground);
                int middle = face.Top + face.Height / 2;
                Color ink = dragging ? HeldColor : hot ? HotColor : RestColor;
                // A hairline across the whole width says where the room is divided, and the
                // knob in the middle of it that it can be taken.
                using (var pen = new Pen(LineColor)) g.DrawLine(pen, face.Left, middle, face.Right, middle);
                int knobWidth = Math.Min(UiScale.Px(48), face.Width / 2);
                int knobHeight = Math.Min(UiScale.Px(5), face.Height - 2);
                if (knobWidth > 2 && knobHeight > 1)
                {
                    var knob = new Rectangle(face.Left + (face.Width - knobWidth) / 2, middle - knobHeight / 2, knobWidth, knobHeight);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var way = FilterBox.RoundRect(knob, knobHeight / 2))
                    using (var brush = new SolidBrush(ink)) g.FillPath(brush, way);
                    g.SmoothingMode = SmoothingMode.None;
                }
                if (Focused && ShowFocusCues)
                    ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(face, -UiScale.Px(3), -1), ink, ground);
            }
        }
    }
}
