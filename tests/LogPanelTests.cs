using System;
using System.Collections;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using InventoryKamera.Properties;
using InventoryKamera.ui;
using InventoryKamera.ui.main;
using NLog;
using NLog.Config;

namespace InventoryKamera.Tests
{
    /// <summary>
    /// The log panel of the real main window, in a desktop session: following the newest line,
    /// keeping a reader's place, the wheel and the divider. The lines come from NLog. No game
    /// is read, no input is sent to the system, and no setting is saved.
    /// </summary>
    internal static class LogPanelTests
    {
        // The log panel's height, in 96-dpi pixels, the window is told to open with.
        private const int KeptHeight = 240;

        private const int WM_KEYDOWN = 0x100;
        private const int WM_KEYUP = 0x101;
        private const int WM_HSCROLL = 0x0114;
        private const int WM_MOUSEWHEEL = 0x20A;
        private const int SB_LINELEFT = 0;
        private const int SB_LINERIGHT = 1;
        private const int EM_LINEINDEX = 0x00BB;
        private const int EM_POSFROMCHAR = 0x00D6;

        private static int passed, failed;

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "SendMessage")]
        private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, ref Point lParam);

        [DllImport("user32.dll", EntryPoint = "SendMessage")]
        private static extern IntPtr SendMessage(IntPtr handle, int message, ref Point wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool GetKeyboardState(byte[] state);

        [DllImport("user32.dll")]
        private static extern bool SetKeyboardState(byte[] state);

        private static Logger logger;
        private static MainForm main;
        private static LogSplitter split;
        private static LogView view;
        private static int lineNumber;

        [STAThread]
        private static int Main()
        {
            // Only the window's own target: these lines go to the panel, not to a log file.
            var config = new LoggingConfiguration();
            config.AddRule(LogLevel.Info, LogLevel.Fatal, new UiLogTarget { Name = "panel", Layout = "${message:withexception=true}" });
            LogManager.Configuration = config;
            logger = LogManager.GetLogger("tests");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Run("A view resting on the newest line knows it, and keeps the reader's column and place", ViewAlone);
            Run("Asking whether the view is at its end does not walk through the text", ViewStaysCheap);
            Run("The main window opens", OpenMainForm);
            if (main != null)
            {
                Run("The panel opens on the newest line at the height it keeps, and follows what arrives", OpensFollowing);
                Run("A reader who left the end keeps their line, and follows again once back at the end", ReaderKeepsPlace);
                Run("Hidden and shown again, the panel keeps its height, and the reader their place or the newest line", HiddenAndShown);
                Run("The grip and the window give the log more room, and a follower stays at the end", DividerAndWindow);
                Run("The keyboard and a double click move the divider", DividerByKeys);
                Run("A head that was cut does not move the line being read", CutHead);
                Run("A log cleared and shorter than the view is followed as it grows past its bottom", ShortLogFollows);
                Run("Wrapped lines keep a follower at the end", Wrapped);
                Run("An error opens a hidden panel on itself, from the start of its line", ErrorOpensHidden);
                // Disposed, not closed: closing the window saves its settings.
                main.Dispose();
            }
            // The settings provider made its folder when the window read the kept height.
            string settingsDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LogPanelTests");
            try { Directory.Delete(settingsDirectory, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            Console.WriteLine("Log panel regressions: {0} passed, {1} failed.", passed, failed);
            return failed == 0 ? 0 : 1;
        }

        private static void Run(string description, Action action)
        {
            try { action(); ++passed; Console.WriteLine("PASS " + description); }
            catch (Exception exception)
            {
                ++failed;
                Console.Error.WriteLine("FAIL " + description + ": " + exception.GetBaseException().Message);
            }
        }

        private static void Check(bool condition, string description) { if (!condition) throw new InvalidOperationException(description); }

        private static void Equal(object expected, object actual, string description)
        {
            if (!Equals(expected, actual)) throw new InvalidOperationException(description + ": expected " + (expected ?? "unknown") + ", actual " + (actual ?? "unknown"));
        }

        // Sizes in pixels, laid out at the screen's scale: the last pixel of a rounding may differ.
        private static void Near(int expected, int actual, string description)
        {
            if (Math.Abs(expected - actual) > 2) throw new InvalidOperationException(description + ": expected about " + expected + ", actual " + actual);
        }

        // A view of its own, on its own form.
        private static void ViewAlone()
        {
            using (var form = new Form { ClientSize = new Size(700, 500), StartPosition = FormStartPosition.Manual, Location = new Point(40, 40), ShowInTaskbar = false })
            using (var own = new LogView { Dock = DockStyle.Fill })
            {
                form.Controls.Add(own);
                form.Show();
                Pump(150);
                // Lines wider than the view, so it can scroll sideways.
                own.SetRtf(Rtf(400, 400));
                Pump(100);
                int lineHeight = LineHeight(own);
                int height = own.ClientSize.Height;
                int changes = 0;
                own.ViewChanged += (sender, e) => changes++;

                own.ScrollToEnd();
                Check(own.IsAtEnd, "A view on the newest line is at the end.");
                Equal(height, Top(own, own.LineCount - 1) + lineHeight, "The newest line rests on the bottom edge.");
                own.Viewport = new Point(0, own.Viewport.Y - lineHeight);
                Check(!own.IsAtEnd, "One line above the end, the view does not follow.");
                Equal(0, changes, "A scroll made for the log does not pass for the reader's own.");
                own.ScrollToEnd();

                // The reader's scroll: the arrows of the scrollbar, one notch at a time,
                // while the view rests on the end. RichEdit lines its rows up when it
                // scrolls sideways, which would report the end lost before the column moved.
                for (int notch = 0; notch < 20; notch++) SendMessage(own.Handle, WM_HSCROLL, new IntPtr(SB_LINERIGHT), IntPtr.Zero);
                Pump(50);
                int column = own.Viewport.X;
                Check(column > 0, "The arrows scroll sideways.");
                Check(own.IsAtEnd, "and the view still rests on the end.");
                own.ScrollToEnd();
                Equal(column, own.Viewport.X, "Scrolling to the end keeps the reader's column.");
                for (int notch = 0; notch < 400 && own.Viewport.X > 0; notch++) SendMessage(own.Handle, WM_HSCROLL, new IntPtr(SB_LINELEFT), IntPtr.Zero);
                Pump(50);
                Equal(0, own.Viewport.X, "and back at the start of the lines.");

                // The wheel: the lines the system asks for, at once.
                int lines = SystemInformation.MouseWheelScrollLines;
                if (lines == 0) throw new InvalidOperationException("The wheel is set to scroll no lines on this desktop.");
                if (lines < 0) lines = Math.Max(1, height / lineHeight - 1);
                int atEnd = own.Viewport.Y;
                Wheel(own, 1);
                Equal(atEnd - lines * lineHeight, own.Viewport.Y, "One notch up moves the view the lines the system asks for, at once.");
                Wheel(own, -200);
                Check(own.IsAtEnd, "Notches down beyond the end land on the end.");
                Equal(atEnd, own.Viewport.Y, "and no further.");
                Wheel(own, 400);
                Equal(0, own.Viewport.Y, "Notches up beyond the start land on the first line.");
                Wheel(own, -200);
                WithShift(() => Wheel(own, -2));
                Equal(2 * lines * lineHeight, own.Viewport.X, "With Shift held, a notch moves the view sideways by as much.");
                Equal(atEnd, own.Viewport.Y, "and not at all down.");
                WithShift(() => Wheel(own, -2000));
                int rightmost = own.Viewport.X;
                Check(rightmost > 2 * lines * lineHeight, "Many notches go as far as the lines go (" + rightmost + " px).");
                WithShift(() => Wheel(own, 2000));
                Equal(0, own.Viewport.X, "and back.");
                Equal(atEnd, own.Viewport.Y, "Still at the end, where it was.");

                // A place kept across lines that arrive and lines that are cut: the first
                // line in sight is a partly cut one, as a reader's often is.
                own.Viewport = new Point(0, 100 * lineHeight - 6);
                var bookmark = own.GetBookmark();
                string kept = LineText(own, own.FirstVisibleLine);
                Check(bookmark.Top < 0, "The first line in sight is a partly cut one (" + bookmark.Top + " px).");
                own.InsertRtf(Rtf(30, 80), own.TextLength);
                own.RestoreBookmark(bookmark, bookmark.Character);
                Equal(kept, LineText(own, own.FirstVisibleLine), "Lines that arrived leave the bookmarked line where it was.");
                Equal(bookmark.Top, Top(own, own.FirstVisibleLine), "at the same height on screen.");
                int cut = LineStart(own, 40);
                own.RemoveFromStart(cut);
                own.RestoreBookmark(bookmark, bookmark.Character - cut);
                Equal(kept, LineText(own, own.FirstVisibleLine), "Lines cut from the head leave the bookmarked line where it was.");
                Equal(bookmark.Top, Top(own, own.FirstVisibleLine), "at the same height on screen too.");
            }
        }

        // A full buffer: lines are placed by message, so the place of the last line costs
        // no walk through the text, as it did when WinForms was asked for it.
        private static void ViewStaysCheap()
        {
            using (var form = new Form { ClientSize = new Size(700, 500), StartPosition = FormStartPosition.Manual, Location = new Point(40, 40), ShowInTaskbar = false })
            using (var own = new LogView { Dock = DockStyle.Fill })
            {
                form.Controls.Add(own);
                form.Show();
                Pump(150);
                own.SetRtf(Rtf(1000, 400));
                Pump(100);
                Check(own.TextLength > 400000, "The buffer holds 400,000 characters at least (" + own.TextLength + ").");
                var watch = Stopwatch.StartNew();
                for (int round = 0; round < 200; round++)
                {
                    own.ScrollToEnd();
                    if (!own.IsAtEnd) throw new InvalidOperationException("The view left the end.");
                }
                double each = watch.Elapsed.TotalMilliseconds / 200;
                Check(each < 1, "Staying at the end costs under a millisecond a time, not a walk through the text: " + each.ToString("F3") + " ms.");
            }
        }

        private static void OpenMainForm()
        {
            Settings.Default.LogPanelHeight = KeptHeight;
            Settings.Default.LogWrapLines = false;
            main = new MainForm();
            // The shown handler looks for updates online; these checks are offline.
            main.Shown -= (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), main, typeof(MainForm).GetMethod("MainForm_Shown", BindingFlags.Instance | BindingFlags.NonPublic));
            main.StartPosition = FormStartPosition.Manual;
            main.Location = new Point(20, 10);
            main.Show();
            Pump(400);
            split = Member<LogSplitter>(main, "logSplit");
            view = Member<LogView>(main, "logText");
            Check(split.Panel2Collapsed, "The panel starts hidden.");
        }

        private static void OpensFollowing()
        {
            Log(120);
            Toggle(true);
            int opened = split.Panel2.Height;
            Console.WriteLine("      the panel opens " + opened + " px tall, of " + split.LargestPanel2Height + " it could have");
            Near(Math.Min(UiScale.Px(KeptHeight), split.LargestPanel2Height), opened, "The panel opens at the height it keeps");
            Check(RestsOnNewest(view), "The newest line is on screen, at the start of its line.");
            Log(40);
            Drain();
            Check(RestsOnNewest(view), "The newest line that arrived is on screen too.");
            Equal(opened, split.Panel2.Height, "A batch leaves the panel its height.");
        }

        private static void ReaderKeepsPlace()
        {
            Wheel(view, 3);
            string reading = LineText(view, view.FirstVisibleLine);
            Check(!view.IsAtEnd, "A reader who turned the wheel up is not following.");
            Log(25);
            Drain();
            Equal(reading, LineText(view, view.FirstVisibleLine), "Lines that arrive leave the first line the reader sees where it was.");
            Check(Member<Button>(main, "logNewLines").Visible, "The cue tells what arrived.");
            Wheel(view, -200);
            Check(RestsOnNewest(view), "Back at the end with the wheel, the view follows again.");
            Check(!Member<Button>(main, "logNewLines").Visible, "and the cue is gone.");
        }

        private static void HiddenAndShown()
        {
            Wheel(view, 12);
            string reading = LineText(view, view.FirstVisibleLine);
            int height = split.Panel2.Height;
            Toggle(false);
            Log(20);
            Toggle(true);
            Equal(height, split.Panel2.Height, "The panel comes back at its height.");
            Equal(reading, LineText(view, view.FirstVisibleLine), "and the line being read is still at the top.");
            Check(!view.IsAtEnd, "It does not start following by itself.");
            Wheel(view, -200);
            Toggle(false);
            Log(20);
            Toggle(true);
            Equal(height, split.Panel2.Height, "A follower gets the panel back at its height too.");
            Check(RestsOnNewest(view), "and is shown the newest line among those that arrived while it was hidden.");
        }

        private static void DividerAndWindow()
        {
            int before = split.Panel2.Height;
            Drag(-60);
            int dragged = split.Panel2.Height;
            Check(dragged > before + 40, "Dragging the grip up gives the log more room (" + before + " -> " + dragged + ").");
            Check(RestsOnNewest(view), "A follower is still at the end.");
            Near(dragged, Member<int>(main, "savedLogPanelHeight"), "The height is kept for the next time the panel opens.");
            int formHeight = main.Height;
            // As short as it goes before it is made taller. Windows keeps a window close to the
            // height of the screen, and on a screen as small as the build machine's this one
            // already reaches the bottom of its working area: shorter, there is room to grow.
            main.Height = main.MinimumSize.Height;
            Pump(300);
            int shortest = split.Height;
            int room = shortest - split.SplitterWidth;
            int logHeight = split.Panel2.Height;
            main.Height += 200;
            Pump(300);
            // What reached the divider, which is less than 200 on that small screen.
            int added = split.Height - shortest;
            Console.WriteLine("      of 200 pixels asked for, " + added + " reached the divider, and the log took " + (split.Panel2.Height - logHeight) + " of its " + logHeight);
            Check(added >= 100, "The window grew by " + added + " pixels, enough to show how the room is shared.");
            // Neither panel is fixed, so the log keeps its share of the room.
            Near(logHeight + logHeight * added / room, split.Panel2.Height,
                "A taller window gives the log its share of what was added (" + logHeight + " -> " + split.Panel2.Height + ", of " + added + ")");
            Check(RestsOnNewest(view), "and a follower is still at the end.");
            main.Height = formHeight;
            Pump(300);
            Near(dragged, split.Panel2.Height, "Back at its height, the window leaves the log at its height");
            Drag(60);
            Near(before, split.Panel2.Height, "Dragging the grip down gives the scanner its room back");
        }

        private static void DividerByKeys()
        {
            Control grip = split.Grip;
            int before = split.Panel2.Height;
            Key(grip, Keys.Up);
            Equal(before + UiScale.Px(8), split.Panel2.Height, "Up gives the log a step.");
            Key(grip, Keys.Down);
            Equal(before, split.Panel2.Height, "Down takes it back.");
            Key(grip, Keys.Home);
            Equal(split.LargestPanel2Height, split.Panel2.Height, "Home gives the log all but the scanner's minimum.");
            Check(RestsOnNewest(view), "A follower is still at the end.");
            Key(grip, Keys.End);
            Equal(split.Panel2MinSize, split.Panel2.Height, "End leaves the log its minimum.");
            Check(view.ClientSize.Height > 2 * LineHeight(view), "with lines still visible.");
            Key(grip, Keys.Up);
            before = split.Panel2.Height;
            DoubleClick(grip);
            Check(split.IsExpanded && split.Panel2.Height > before + 100, "A double click gives the log most of the window (" + before + " -> " + split.Panel2.Height + ").");
            Check(RestsOnNewest(view), "A follower is still at the end.");
            DoubleClick(grip);
            Near(before, split.Panel2.Height, "A second double click brings the log back to its height.");
            Check(RestsOnNewest(view), "still at the end.");
        }

        // Lines long enough to pass the buffer's limit by a little, so that only the
        // oldest lines leave it: a reader a few screens up from the end keeps their line.
        private static void CutHead()
        {
            Log(300);
            Drain();
            Wheel(view, -400);
            Wheel(view, 30);
            string reading = LineText(view, view.FirstVisibleLine);
            string first = LineText(view, 0);
            int entries = Entries;
            Log(168, 2500);
            Drain();
            Pump(200);
            Equal(reading, LineText(view, view.FirstVisibleLine), "The line being read is still at the top after the head was cut.");
            Check(first != LineText(view, 0), "The head was cut (" + entries + " -> " + Entries + " entries).");
            Wheel(view, -400);
            Check(RestsOnNewest(view), "The end is still reached, among the long lines.");
        }

        // A scan begins by clearing the log. What follows is shorter than the view, with
        // room under the last line, until it has grown past the bottom of the view: the
        // newest line is in sight all along, so the view keeps following it.
        private static void ShortLogFollows()
        {
            Call(main, "ResetScanLogs");
            Log(2);
            Drain();
            Check(RestsOnNewest(view), "A log shorter than the view is at its end, from its first line.");
            Check(!Member<Button>(main, "logNewLines").Visible, "and needs no cue for lines that are in sight.");
            int fit = view.ClientSize.Height / LineHeight(view);
            Check(fit >= 5, "The view shows a number of lines (" + fit + ").");
            // One line at a time, so the log passes the bottom of the view exactly, and then
            // by a whole line: neither may leave the view at the top of the text.
            for (int lines = 2; lines < fit + 4; lines++)
            {
                Log(1);
                Drain();
                Check(RestsOnNewest(view), "A log of " + (lines + 1) + " lines is still followed (" + fit + " fit).");
            }
        }

        private static void Wrapped()
        {
            var item = Member<ToolStripMenuItem>(main, "logWrapItem");
            item.PerformClick();
            Pump(400);
            Check(view.WordWrap && RestsOnNewest(view), "Wrapped, a follower is still at the end.");
            item.PerformClick();
            Pump(400);
            Check(!view.WordWrap && RestsOnNewest(view), "Unwrapped, too.");
        }

        // An error opens a hidden panel on itself: from the start of its line, wherever the
        // reader had scrolled to sideways among the ends of long lines.
        private static void ErrorOpensHidden()
        {
            Wheel(view, -400);
            Drain();
            WithShift(() => Wheel(view, -4));
            Check(view.Viewport.X > 0, "The reader is among the ends of the long lines.");
            Toggle(false);
            Log(2, 40, LogLevel.Error);
            Pump(400);
            Check(!split.Panel2Collapsed, "An error opens the hidden panel.");
            Equal(0, view.Viewport.X, "from the start of its line.");
            Check(RestsOnNewest(view), "with the error on screen, the newest line.");
        }

        // The newest line rests on the bottom edge of the view, at the start of its line:
        // or the whole text is in sight from its first line.
        private static bool RestsOnNewest(LogView view)
        {
            int bottom = Top(view, view.LineCount - 1) + LineHeight(view);
            return view.IsAtEnd && view.Viewport.X == 0 && (view.Viewport.Y == 0 || Math.Abs(view.ClientSize.Height - bottom) <= 1);
        }

        private static string Rtf(int count, int width)
        {
            var text = new StringBuilder("{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0\\fmodern Consolas;}}\\f0\\fs16 ");
            for (int line = 0; line < count; line++)
                text.Append("Panel line ").Append(line.ToString("D4")).Append(' ').Append('x', width).Append("\\par\r\n");
            return text.Append('}').ToString();
        }

        private static int Top(LogView view, int line)
        {
            var place = new Point();
            SendMessage(view.Handle, EM_POSFROMCHAR, ref place, new IntPtr(LineStart(view, line)));
            return place.Y;
        }

        private static int LineStart(LogView view, int line)
        {
            return (int)SendMessage(view.Handle, EM_LINEINDEX, new IntPtr(line), IntPtr.Zero);
        }

        private static int LineHeight(LogView view)
        {
            return Top(view, 1) - Top(view, 0);
        }

        private static string LineText(LogView view, int line)
        {
            int start = LineStart(view, line);
            return start < 0 ? "<none>" : view.Text.Substring(start, Math.Min(40, view.TextLength - start));
        }

        // Messages are pumped as the loop of a real window would, without starting one.
        private static void Pump(int milliseconds)
        {
            int until = Environment.TickCount + milliseconds;
            while (Environment.TickCount < until)
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }
            Application.DoEvents();
        }

        // Notches of the wheel: turned away from the reader (negative) the view goes down.
        private static void Wheel(LogView view, int notches)
        {
            for (int notch = 0; notch < Math.Abs(notches); notch++)
                SendMessage(view.Handle, WM_MOUSEWHEEL, new IntPtr((notches > 0 ? 120 : -120) << 16), IntPtr.Zero);
            Pump(50);
        }

        // With Shift held in the keyboard state of this thread, as a real key press leaves it.
        private static void WithShift(Action action)
        {
            var state = new byte[256];
            GetKeyboardState(state);
            byte shift = state[0x10];
            state[0x10] = 0x80;
            SetKeyboardState(state);
            try { action(); }
            finally
            {
                state[0x10] = shift;
                SetKeyboardState(state);
            }
        }

        private static void Key(Control control, Keys key)
        {
            SendMessage(control.Handle, WM_KEYDOWN, new IntPtr((int)key), IntPtr.Zero);
            SendMessage(control.Handle, WM_KEYUP, new IntPtr((int)key), IntPtr.Zero);
            Pump(80);
        }

        // The grip's own handlers, as a pointer drives them.
        private static void Drag(int pixels)
        {
            Control grip = split.Grip;
            int x = grip.Width / 2, y = grip.Height / 2;
            Call(grip, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
            Call(grip, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, x, y + pixels, 0));
            Call(grip, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, x, y + pixels, 0));
            Pump(100);
        }

        private static void DoubleClick(Control grip)
        {
            Call(grip, "OnMouseDoubleClick", new MouseEventArgs(MouseButtons.Left, 2, grip.Width / 2, grip.Height / 2, 0));
            Pump(150);
        }

        private static void Call(object target, string name, params object[] arguments)
        {
            MethodInfo method = target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (method == null) throw new MissingMethodException(target.GetType().Name, name);
            method.Invoke(target, arguments);
        }

        private static T Member<T>(object target, string name)
        {
            var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null) throw new MissingFieldException(target.GetType().Name, name);
            return (T)field.GetValue(target);
        }

        private static int Entries { get { return Member<ICollection>(main, "logEntries").Count; } }

        private static void Log(int count, int width = 60, LogLevel level = null)
        {
            for (int line = 0; line < count; line++)
                logger.Log(level ?? LogLevel.Info, "Line " + (++lineNumber).ToString("D4") + " " + new string('x', width));
        }

        private static void Drain()
        {
            Call(main, "DrainLogQueue");
            Pump(80);
        }

        private static void Toggle(bool show)
        {
            Member<CheckBox>(main, "showLogsToggle").Checked = show;
            Pump(350);
        }
    }
}
