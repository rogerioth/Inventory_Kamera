using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace InventoryKamera.ui
{
    /// <summary>The first line a reader sees, so the same line can be brought back after the text changed.</summary>
    public sealed class LogBookmark
    {
        internal LogBookmark(int top, int character)
        {
            Top = top;
            Character = character;
        }

        /// <summary>Client Y of that line: negative when it is partly scrolled out.</summary>
        public int Top { get; }

        /// <summary>Character index of the first character of that line.</summary>
        public int Character { get; }
    }

    /// <summary>
    /// The read-only text surface of the log panel. Lines are appended in place
    /// instead of re-rendering the document, and these helpers keep a chosen line
    /// on screen while text is added, removed or replaced.
    /// RichEdit is asked for lines and places by message: none of it walks the
    /// text, which a full buffer made slow enough to stall the window.
    /// </summary>
    internal sealed class LogView : RichTextBox
    {
        private const int WM_SIZE = 0x0005;
        private const int WM_SETREDRAW = 0x000B;
        private const int WM_MOUSEWHEEL = 0x20A;
        private const int WheelDelta = 120;
        private const int SB_HORZ = 0;
        private const int EM_GETLINECOUNT = 0x00BA;
        private const int EM_LINEINDEX = 0x00BB;
        private const int EM_GETFIRSTVISIBLELINE = 0x00CE;
        private const int EM_POSFROMCHAR = 0x00D6;
        private const int EM_EXLINEFROMCHAR = 0x0436;
        private const int EM_GETSCROLLPOS = 0x04DD;
        private const int EM_SETSCROLLPOS = 0x04DE;

        private readonly HoverWheel hoverWheel;
        private int lineHeight;

        // RichEdit reports a scroll made here as it reports one by the reader. The count
        // marks the ones to keep quiet, and the column the reader chose is kept apart from them.
        private int scrolling;
        private int readerColumn;

        // What a wheel with a finer turn than a notch has left of the last one.
        private int wheelRemainder;
        private bool updateHeld;
        private bool scrollToEndPosted;

        public LogView()
        {
            BorderStyle = BorderStyle.None;
            ReadOnly = true;
            DetectUrls = false;
            WordWrap = false;
            ScrollBars = RichTextBoxScrollBars.Both;
            HideSelection = false;
            AccessibleName = "Scan logs";
            AccessibleDescription =
                "What the scanner is doing, newest line last. Scroll to read earlier lines; select text to copy it.";
            hoverWheel = new HoverWheel(this);
        }

        /// <summary>
        /// Raised after the reader moved the view, by scrolling, the wheel or keys, so a
        /// follower can tell whether the last line is still in sight.
        /// </summary>
        public event EventHandler ViewChanged;

        /// <summary>Raised when the view was made larger or smaller.</summary>
        public event EventHandler ViewResized;

        /// <summary>
        /// True when the view rests on the newest line, as a follower leaves it: that line is on
        /// the bottom edge, or the whole text is in sight from its first line.
        /// </summary>
        public bool IsAtEnd
        {
            get
            {
                if (!IsHandleCreated) return true;
                int lines = LineCount;
                int height = ClientSize.Height;
                if (lines == 0 || height <= 0) return true;
                int first = FirstVisibleLine;
                // Lines are counted first: a last line far below the view needs no place.
                if (lines - first > height / LineHeight + 2) return false;
                // The whole text is in sight from its first line: the newest line is nowhere
                // else. A scan begins by clearing the log, so a view is like this, with room
                // under the last line, until the log has grown past the bottom of the view.
                if (first == 0 && LastLineBottom <= height) return true;
                // Room left under the last line. RichEdit shows blank space there after the
                // view grew, and leaves it: that is a reader's place to keep, not the end to follow.
                int below = height - LastLineBottom;
                return below <= 1 && (below > -LineHeight || Viewport.Y <= 0);
            }
        }

        /// <summary>The number of lines the text is shown in.</summary>
        public int LineCount => IsHandleCreated
            ? (int)SendMessage(Handle, EM_GETLINECOUNT, IntPtr.Zero, IntPtr.Zero)
            : 0;

        /// <summary>The first line at least partly in sight, counting from zero.</summary>
        public int FirstVisibleLine => IsHandleCreated
            ? (int)SendMessage(Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero)
            : 0;

        /// <summary>How far the reader scrolled to the right, in pixels: where lines are read from.</summary>
        public int ReaderColumn => readerColumn;

        /// <summary>The top-left corner of the text shown, in pixels.</summary>
        public Point Viewport
        {
            get
            {
                var origin = new Point();
                if (IsHandleCreated) SendMessage(Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref origin);
                return origin;
            }
            set
            {
                if (IsHandleCreated) MoveTo(value);
            }
        }

        /// <summary>Scrolls until the last line rests on the bottom edge, at the reader's column.</summary>
        public void ScrollToEnd()
        {
            if (!IsHandleCreated || LineCount == 0) return;
            int height = ClientSize.Height;
            if (height <= 0) return;
            // The place of the last line is measured, not counted: RichEdit leaves a line
            // partly under the bottom edge when it shows the end for a caret.
            int hidden = LastLineBottom - height;
            if (hidden == 0 && Viewport.X == readerColumn) return;
            MoveTo(new Point(readerColumn, Math.Max(0, Viewport.Y + hidden)));
            // A line that was out of sight is measured exactly once it is in it.
            hidden = LastLineBottom - height;
            if (hidden != 0) MoveTo(new Point(readerColumn, Math.Max(0, Viewport.Y + hidden)));
        }

        /// <summary>
        /// Scrolls to the end once the view has been laid out for the size it just took:
        /// while it is being resized, RichEdit has no place to give its last line.
        /// </summary>
        public void ScrollToEndLater()
        {
            if (!IsHandleCreated || scrollToEndPosted || IsDisposed) return;
            scrollToEndPosted = true;
            try
            {
                BeginInvoke(new MethodInvoker(() =>
                {
                    scrollToEndPosted = false;
                    ScrollToEnd();
                    ViewChanged?.Invoke(this, EventArgs.Empty);
                }));
            }
            catch (InvalidOperationException)
            {
                // The handle went before the message was taken: nothing is shown to scroll.
                scrollToEndPosted = false;
            }
        }

        /// <summary>Moves the view to where the lines begin, sideways: the column a follower reads from then on.</summary>
        public void ScrollToLineStarts()
        {
            readerColumn = 0;
            if (IsHandleCreated) MoveTo(new Point(0, Viewport.Y));
        }

        /// <summary>Remembers the first visible line, so it can be found again after the text changes.</summary>
        public LogBookmark GetBookmark()
        {
            if (!IsHandleCreated || LineCount == 0 || ClientSize.Height <= 0) return null;
            int first = FirstVisibleLine;
            int start = LineStart(first);
            if (start < 0) return null;
            return new LogBookmark(TopOfLine(first), start);
        }

        /// <summary>Puts the bookmarked line back where it was on screen, at the reader's column.</summary>
        public void RestoreBookmark(LogBookmark bookmark, int character)
        {
            if (bookmark == null || !IsHandleCreated || LineCount == 0) return;
            int line = (int)SendMessage(Handle, EM_EXLINEFROMCHAR, IntPtr.Zero, new IntPtr(Math.Max(0, character)));
            // The line's distance from the top of the view is measured wherever it is, out of
            // sight or not, and the view is moved by it in one step: scrolling by whole lines
            // would glide there, through the text that was cut.
            MoveTo(new Point(readerColumn, Math.Max(0, Viewport.Y + TopOfLine(line) - bookmark.Top)));
        }

        /// <summary>Inserts formatted text at a character, which for the log is the end of the document.</summary>
        public void InsertRtf(string rtf, int character)
        {
            Quiet(() =>
            {
                Select(character, 0);
                SelectedRtf = rtf;
            });
        }

        /// <summary>Deletes the given number of characters from the start of the text.</summary>
        public void RemoveFromStart(int length)
        {
            Quiet(() =>
            {
                // A read-only control quietly ignores replaced text, so it is editable for the moment.
                ReadOnly = false;
                Select(0, length);
                SelectedText = string.Empty;
                ReadOnly = true;
            });
        }

        /// <summary>Replaces the whole document, as a filter needs.</summary>
        public void SetRtf(string rtf)
        {
            Quiet(() => Rtf = rtf);
        }

        /// <summary>Empties the view.</summary>
        public void ClearText()
        {
            Quiet(() => Clear());
        }

        /// <summary>Selects a range, as the reader had it, without the selection choosing the view.</summary>
        public void SelectRange(int start, int length)
        {
            if (length > 0) Quiet(() => Select(start, length));
        }

        /// <summary>
        /// Puts the caret on a character. RichEdit scrolls to show it when it does, without
        /// reporting that as a scroll: the caller sets the view again afterwards.
        /// </summary>
        public void PlaceCaret(int character)
        {
            Quiet(() => Select(character, 0));
        }

        // RichEdit brings the caret into view whenever it lays the text out, right away or
        // later, in its own time, and sideways too. With the caret on a whole line in
        // sight, at a column in sight, that scroll changes nothing. A selection the
        // reader made is left where it is.
        public void ParkCaret()
        {
            if (!IsHandleCreated || ClientSize.Height <= 2 * LineHeight || SelectionLength > 0) return;
            var caret = new Point();
            SendMessage(Handle, EM_POSFROMCHAR, ref caret, new IntPtr(Math.Max(0, SelectionStart)));
            if (caret.Y >= 0 && caret.Y + LineHeight <= ClientSize.Height && caret.X >= 0 && caret.X < ClientSize.Width) return;
            // The middle of the first whole line in sight, a little in from its left edge.
            int first = FirstVisibleLine;
            int top = TopOfLine(first);
            if (top < 0)
            {
                first++;
                top += LineHeight;
            }
            int character = GetCharIndexFromPosition(new Point(LineHeight, top + LineHeight / 2));
            Quiet(() => Select(character, 0));
        }

        // Repaints are held off while a batch of lines is inserted, so the view never
        // shows the half-finished text or the scroll jump in the middle of it.
        public void BeginUpdate()
        {
            if (!IsHandleCreated) return;
            updateHeld = true;
            SendMessage(Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        }

        public void EndUpdate()
        {
            if (!IsHandleCreated || !updateHeld) return;
            updateHeld = false;
            Quiet(() => SendMessage(Handle, WM_SETREDRAW, new IntPtr(1), IntPtr.Zero));
            Invalidate();
        }

        // The plain scroll. ScrollToEnd goes through this one, so nothing it checks can call back into it.
        private void MoveTo(Point origin)
        {
            Quiet(() => SendMessage(Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref origin));
        }

        // Runs an edit or a scroll without RichEdit's report of it passing for the reader's own.
        private void Quiet(Action action)
        {
            scrolling++;
            try { action(); }
            finally { scrolling--; }
        }

        // The bottom of the last line, in client pixels. RichEdit places a line out of
        // sight as exactly as one on screen, so nothing is scrolled into view to be measured.
        private int LastLineBottom
        {
            get
            {
                int lines = LineCount;
                int top = TopOfLine(lines - 1);
                return top + (lines > 1 ? top - TopOfLine(lines - 2) : LineHeight);
            }
        }

        private int TopOfLine(int line)
        {
            var place = new Point();
            SendMessage(Handle, EM_POSFROMCHAR, ref place, new IntPtr(LineStart(line)));
            return place.Y;
        }

        private int LineStart(int line)
        {
            return (int)SendMessage(Handle, EM_LINEINDEX, new IntPtr(line), IntPtr.Zero);
        }

        // One font and size throughout, so two lines next to each other give the height of all.
        private int LineHeight
        {
            get
            {
                if (lineHeight <= 0)
                {
                    lineHeight = LineCount > 1 ? TopOfLine(1) - TopOfLine(0) : Font.Height;
                    if (lineHeight <= 0) lineHeight = 1;
                }
                return lineHeight;
            }
        }

        // How far the lines reach to the right of the view: the scrollbar's own
        // account of them, which RichEdit keeps current as the view changes size.
        private int Rightmost()
        {
            var info = new SCROLLINFO { cbSize = Marshal.SizeOf(typeof(SCROLLINFO)), fMask = 0x17 };
            GetScrollInfo(Handle, SB_HORZ, ref info);
            return info.nMax + 1 - info.nPage;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SCROLLINFO
        {
            public int cbSize;
            public int fMask;
            public int nMin;
            public int nMax;
            public int nPage;
            public int nPos;
            public int nTrackPos;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            lineHeight = 0;
            readerColumn = 0;
            wheelRemainder = 0;
            updateHeld = false;
            Application.AddMessageFilter(hoverWheel);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            Application.RemoveMessageFilter(hoverWheel);
            base.OnHandleDestroyed(e);
        }

        protected override void OnFontChanged(EventArgs e)
        {
            lineHeight = 0;
            base.OnFontChanged(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEWHEEL)
            {
                // Ctrl held, RichEdit zooms the text, which leaves it its own.
                bool zoom = (Control.ModifierKeys & Keys.Control) != 0;
                if (!zoom && MoveByWheel(ref m, (Control.ModifierKeys & Keys.Shift) != 0)) return;
                base.WndProc(ref m);
                if (zoom) lineHeight = 0;
                ViewChanged?.Invoke(this, EventArgs.Empty);
                return;
            }
            if (m.Msg != WM_SIZE)
            {
                base.WndProc(ref m);
                return;
            }
            // The layout RichEdit makes for a new size can show the caret's place. That is a
            // scroll made for it, not by the reader, who keeps the column they chose.
            scrolling++;
            try { base.WndProc(ref m); }
            finally { scrolling--; }
        }

        // RichEdit glides after a wheel notch, two lines a tick, and when the notches come
        // faster than it glides it loses count of them: ten went 34 lines, forty went 212,
        // and stopped short of the end. The view is moved the distance asked for, at once,
        // sideways with Shift held, which RichEdit does not do by itself.
        private bool MoveByWheel(ref Message m, bool sideways)
        {
            if (!IsHandleCreated) return false;
            int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
            wheelRemainder += delta;
            int notches = wheelRemainder / WheelDelta;
            wheelRemainder -= notches * WheelDelta;
            if (notches != 0)
            {
                // One screen at a time is asked for as a negative count.
                int lines = SystemInformation.MouseWheelScrollLines;
                if (lines < 0) lines = Math.Max(1, ClientSize.Height / LineHeight - 1);
                if (lines > 0)
                {
                    int distance = notches * lines * LineHeight;
                    Point from = Viewport;
                    if (sideways)
                    {
                        // As far as the lines reach, and no further into blank space.
                        readerColumn = Math.Max(0, Math.Min(Rightmost(), from.X - distance));
                        MoveTo(new Point(readerColumn, from.Y));
                    }
                    else
                    {
                        // The view stops where the newest line rests on the bottom edge.
                        int lowest = Math.Max(0, from.Y + LastLineBottom - ClientSize.Height);
                        MoveTo(new Point(readerColumn, Math.Max(0, Math.Min(lowest, from.Y - distance))));
                    }
                }
            }
            var place = PointToClient(new Point(m.LParam.ToInt32()));
            base.OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, place.X, place.Y, delta));
            m.Result = IntPtr.Zero;
            ViewChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            ViewResized?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnVScroll(EventArgs e)
        {
            base.OnVScroll(e);
            if (scrolling != 0) return;
            // The arrows of the scrollbar bring the next line to the top, and stop with
            // part of the last line cut when the view is not a whole number of lines:
            // that is the end. A whole line below is one the reader went up by. RichEdit
            // lines its rows up when it scrolls sideways too, and reports that first:
            // the column it just moved to stays, whatever was noted before.
            if (IsHandleCreated && ClientSize.Height > 0 && LineCount > 0)
            {
                int bottom = LastLineBottom;
                if (bottom > ClientSize.Height && bottom < ClientSize.Height + LineHeight)
                {
                    MoveTo(new Point(Viewport.X, Math.Max(0, Viewport.Y + bottom - ClientSize.Height)));
                    int hidden = LastLineBottom - ClientSize.Height;
                    if (hidden != 0) MoveTo(new Point(Viewport.X, Math.Max(0, Viewport.Y + hidden)));
                }
            }
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnHScroll(EventArgs e)
        {
            base.OnHScroll(e);
            if (scrolling != 0) return;
            readerColumn = Viewport.X;
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            // RichEdit of this version has no select-all of its own.
            if (e.Control && e.KeyCode == Keys.A)
            {
                SelectAll();
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        // Windows posts the mouse wheel to the window with the focus, or to a tooltip
        // under the pointer, never to the window merely being hovered. Route it here
        // while the pointer is over the view, so reading the log needs no click first.
        private sealed class HoverWheel : IMessageFilter
        {
            private readonly LogView view;

            public HoverWheel(LogView view)
            {
                this.view = view;
            }

            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg != WM_MOUSEWHEEL || m.HWnd == view.Handle || view.IsDisposed) return false;
                if (!view.Visible || !view.RectangleToScreen(view.ClientRectangle).Contains(Cursor.Position)) return false;
                SendMessage(view.Handle, WM_MOUSEWHEEL, m.WParam, m.LParam);
                return true;
            }
        }

        [DllImport("user32.dll", EntryPoint = "SendMessage")]
        private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "SendMessage")]
        private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, ref Point lParam);

        [DllImport("user32.dll", EntryPoint = "SendMessage")]
        private static extern IntPtr SendMessage(IntPtr handle, int message, ref Point wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool GetScrollInfo(IntPtr handle, int bar, ref SCROLLINFO info);
    }
}
