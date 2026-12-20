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
    /// </summary>
    internal sealed class LogView : RichTextBox
    {
        private const int WM_MOUSEWHEEL = 0x20A;
        private const int WM_SETREDRAW = 0x000B;
        private const int EM_LINESCROLL = 0x00B6;
        private const int EM_GETFIRSTVISIBLELINE = 0x00CE;
        private const int EM_GETSCROLLPOS = 0x04DD;
        private const int EM_SETSCROLLPOS = 0x04DE;

        private readonly HoverWheel hoverWheel;
        private int lineHeight;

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
        /// Raised after scrolling, the mouse wheel or keys moved the view, so a
        /// follower can tell whether the last line is still in sight.
        /// </summary>
        public event EventHandler ViewChanged;

        /// <summary>Raised when the view was made larger or smaller.</summary>
        public event EventHandler ViewResized;

        /// <summary>True when the last line is fully visible: the view cannot scroll further down.</summary>
        public bool IsPinnedToBottom
        {
            get
            {
                if (!IsHandleCreated || TextLength == 0 || ClientSize.Height <= 0) return true;
                // Cheap test first: line counts are exact, and a last line farther down
                // than a view holds needs no position lookup.
                int lastLine = GetLineFromCharIndex(TextLength - 1);
                int firstVisible = (int)SendMessage(Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero);
                if (lastLine - firstVisible > ClientSize.Height / LineHeight + 1) return false;
                return LastLineTop + LineHeight <= ClientSize.Height + 2;
            }
        }

        /// <summary>The top-left corner of the text shown, in pixels.</summary>
        public Point ScrollOrigin
        {
            get
            {
                var origin = new Point();
                SendMessage(Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref origin);
                return origin;
            }
            set
            {
                SetOrigin(value);
                // RichEdit takes a position past the last line and fills the view with blank
                // space. Only a view clearly past the end is moved: a few pixels are rounding.
                if (value.Y <= 0 || TextLength == 0 || ClientSize.Height <= 0) return;
                if (ClientSize.Height - LastLineTop > 3 * LineHeight)
                    ScrollToEnd();
            }
        }

        // The plain scroll. ScrollToEnd goes through this one, so the check in the
        // ScrollOrigin setter can never call back into itself.
        private void SetOrigin(Point origin)
        {
            SendMessage(Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref origin);
        }

        /// <summary>Scrolls until the last line rests on the bottom edge. The selection is kept.</summary>
        public void ScrollToEnd()
        {
            if (TextLength == 0 || ClientSize.Height <= 0) return;
            int start = SelectionStart;
            int length = SelectionLength;
            int x = ScrollOrigin.X;
            Point end = ScrollOrigin;
            // RichEdit's own caret scrolling leaves a line partly, or wholly, under the
            // bottom edge, so the position is measured instead. A line out of sight is
            // only estimated, hence a second pass once it has come into view.
            for (int pass = 0; pass < 4; pass++)
            {
                Point origin = ScrollOrigin;
                int hidden = LastLineTop + LineHeight - ClientSize.Height;
                if (hidden == 0 || (origin.Y == 0 && hidden < 0)) break;
                end = new Point(x, Math.Max(0, origin.Y + hidden));
                SetOrigin(end);
            }
            if (length > 0)
            {
                Select(start, length);
                // Selecting reveals the caret: the end goes back in front of it.
                SetOrigin(end);
            }
        }

        // Client Y of the last line's top. Exact while the line is on screen.
        private int LastLineTop
        {
            get { return GetPositionFromCharIndex(GetFirstCharIndexFromLine(GetLineFromCharIndex(TextLength - 1))).Y; }
        }

        /// <summary>Puts the horizontal scroll back where it was, leaving the vertical one alone.</summary>
        public void RestoreHorizontal(int x)
        {
            Point origin = ScrollOrigin;
            if (origin.X != x) SetOrigin(new Point(x, origin.Y));
        }

        /// <summary>Deletes the given number of characters from the start of the text.</summary>
        public void RemoveFromStart(int length)
        {
            // A read-only control quietly ignores replaced text, so it is editable for the moment.
            ReadOnly = false;
            Select(0, length);
            SelectedText = string.Empty;
            ReadOnly = true;
        }

        /// <summary>Remembers the first visible line, so it can be found again after the text changes.</summary>
        public LogBookmark GetBookmark()
        {
            if (!IsHandleCreated || TextLength == 0 || ClientSize.Height <= 0) return null;
            int lineStart = GetFirstCharIndexFromLine(
                (int)SendMessage(Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero));
            if (lineStart < 0) return null;
            return new LogBookmark(GetPositionFromCharIndex(lineStart).Y, lineStart);
        }

        /// <summary>Scrolls so the line that held the bookmark is the first visible one again, at its former offset.</summary>
        public void RestoreBookmark(LogBookmark bookmark, int character)
        {
            if (bookmark == null || TextLength == 0) return;
            int line = GetLineFromCharIndex(Math.Max(0, Math.Min(character, TextLength - 1)));
            Point origin = ScrollOrigin;
            // The position of a line out of sight is only an estimate, while line counts are exact:
            // start from the top and scroll whole lines.
            SetOrigin(new Point(origin.X, 0));
            SendMessage(Handle, EM_LINESCROLL, IntPtr.Zero, new IntPtr(line));
            origin = ScrollOrigin;
            // Through the setter: a line near the end would otherwise leave blank space below it.
            ScrollOrigin = new Point(origin.X, origin.Y + bookmark.Top);
        }

        // Repaints are held off while a batch of lines is inserted, so the view never
        // shows the half-finished text or the scroll jump in the middle of it.
        public void BeginUpdate()
        {
            if (IsHandleCreated) SendMessage(Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        }

        public void EndUpdate()
        {
            if (!IsHandleCreated) return;
            SendMessage(Handle, WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            lineHeight = 0;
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

        protected override void OnVScroll(EventArgs e)
        {
            base.OnVScroll(e);
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnHScroll(EventArgs e)
        {
            base.OnHScroll(e);
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            // Ctrl+wheel zooms the text without changing the font, so lines grew or shrank.
            if ((Control.ModifierKeys & Keys.Control) != 0) lineHeight = 0;
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            ViewResized?.Invoke(this, EventArgs.Empty);
        }

        // One font and size throughout, so two lines next to each other give the height of all.
        private int LineHeight
        {
            get
            {
                if (lineHeight == 0)
                {
                    int line = GetLineFromCharIndex(GetCharIndexFromPosition(Point.Empty));
                    int start = GetFirstCharIndexFromLine(line);
                    int next = GetFirstCharIndexFromLine(line + 1);
                    lineHeight = next >= 0 ? GetPositionFromCharIndex(next).Y - GetPositionFromCharIndex(start).Y : Font.Height;
                }
                return lineHeight;
            }
        }

        // Windows posts the mouse wheel to the focused control, or to a tooltip under
        // the pointer, never to the window merely being hovered. Route it here while
        // the pointer is over the view, so reading the log never needs a click first.
        private sealed class HoverWheel : IMessageFilter
        {
            private readonly LogView view;

            public HoverWheel(LogView view)
            {
                this.view = view;
            }

            public bool PreFilterMessage(ref Message message)
            {
                if (message.Msg != WM_MOUSEWHEEL || message.HWnd == view.Handle || view.IsDisposed) return false;
                if (!view.Visible || !view.RectangleToScreen(view.ClientRectangle).Contains(Cursor.Position)) return false;
                SendMessage(view.Handle, WM_MOUSEWHEEL, message.WParam, message.LParam);
                return true;
            }
        }

        [DllImport("user32.dll", EntryPoint = "SendMessage")]
        private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "SendMessage")]
        private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, ref Point lParam);
    }
}
