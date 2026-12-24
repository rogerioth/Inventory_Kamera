using InventoryKamera.ui;
using NLog;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace InventoryKamera
{
    public partial class MainForm
    {
        // Log surface, 8 pt monospace. Timestamps recede, the level carries the
        // color, and the message stays dark. Color table: 1 message, 2 time,
        // 3 info, 4 warning, 5 error, 6 white (text on an error chip),
        // 7 error chip fill, 8 warning chip fill. A chip is the level with a
        // space on each side, colored with \highlight, the background RichEdit keeps.
        private const string LogRtfHeader =
            "{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0\\fmodern Consolas;}}" +
            "{\\colortbl;\\red34\\green39\\blue46;\\red152\\green160\\blue172;\\red84\\green116\\blue156;" +
            "\\red176\\green98\\blue8;\\red188\\green40\\blue40;\\red255\\green255\\blue255;" +
            "\\red188\\green40\\blue40;\\red253\\green236\\blue214;}";

        // Continuation lines sit under the start of the message, past time and level.
        private static readonly string LogContinuationIndent =
            new string(' ', 8 + 2 + UiLogEntry.LevelTagWidth + 2);

        private const int LogRefreshInterval = 100;

        // The head is cut in blocks, so the text a reader looks at rarely shifts.
        private const int LogTrimChunk = 200;
        private const int LogTrimChunkCharacters = 50000;

        // The log panel's height, in the 96-dpi pixels the window is laid out in, when
        // none was kept from an earlier run.
        private const int DefaultLogPanelHeight = 220;

        private readonly object logQueueLock = new object();
        // Fully qualified: this namespace has a Queue<T> of its own.
        private readonly System.Collections.Generic.Queue<UiLogEntry> pendingLogEntries =
            new System.Collections.Generic.Queue<UiLogEntry>();
        private readonly List<ShownLogEntry> logEntries = new List<ShownLogEntry>();
        private int pendingLogCharacters;
        private int shownLogCharacters;

        // What the view holds: its text length, and the lines a reader can see.
        // The length is kept here because asking the control for it walks the text.
        private int logTextLength;
        private int visibleLogLines, visibleLogWarnings, visibleLogErrors;
        private bool pendingLogReset;
        private bool pendingLogError;
        private bool logPanelDisposed;
        private bool updatingLogFilters;
        private bool logWindowExpanded;
        private bool logPinned = true;
        private int unseenLogLines, unseenLogErrors;
        private int savedLogPanelHeight = DefaultLogPanelHeight;
        private IDisposable logSubscription;
        private System.Windows.Forms.Timer logRefreshTimer;
        private LogSplitter logSplit;
        private CheckBox showLogsToggle;
        private CheckBox logInfoFilter;
        private CheckBox logWarningFilter;
        private CheckBox logErrorFilter;
        private CheckBox logAutoScroll;
        private Label logTitle;
        private Label logShowLabel;
        private Label logSummary;
        private Button logCopyButton;
        private Button logClearButton;
        private Button logFolderButton;
        private Button logExpandButton;
        private Button logHideButton;
        private Panel logSurface;
        private LogView logText;
        private PillButton logNewLines;
        private ContextMenuStrip logContextMenu;
        private ToolStripMenuItem logWrapItem;
        // The reader's place while the panel is hidden, and whether they were following the newest line.
        private LogAnchor logHiddenAnchor;
        private bool logHiddenFollow = true;

        /// <summary>A retained entry and where its text starts in the view; -1 while a filter hides it.</summary>
        private sealed class ShownLogEntry
        {
            public readonly UiLogEntry Entry;
            public readonly int Lines;
            public int Offset = -1;

            public ShownLogEntry(UiLogEntry entry)
            {
                Entry = entry;
                Lines = UiLogEntry.LineCount(entry.Message);
            }
        }

        /// <summary>The entry and line a reader had at the top of the view.</summary>
        private sealed class LogAnchor
        {
            public long Sequence;
            public int Line;
            public int Top;
        }

        private void InitializeLogPanel(LogSplitter split, CheckBox toggle)
        {
            logSplit = split;
            showLogsToggle = toggle;
            split.Panel2Collapsed = true;
            split.Panel2MinSize = Math.Max(120, split.Panel2MinSize);
            savedLogPanelHeight = LayoutPixels(Properties.Settings.Default.LogPanelHeight);

            var panel = new Panel
            {
                Name = "LogPanel",
                Dock = DockStyle.Fill,
                BackColor = BackColor,
                Padding = new Padding(12, 2, 12, 8),
                Margin = Padding.Empty
            };

            logTitle = new Label
            {
                Name = "LogTitle",
                Text = "Log",
                AutoSize = true,
                Font = new Font(Font.FontFamily, 9.75F, FontStyle.Bold),
                ForeColor = Color.FromArgb(40, 44, 52),
                Margin = new Padding(0, 4, 14, 0)
            };
            logShowLabel = new Label
            {
                Name = "LogShowLabel",
                Text = "Show:",
                AutoSize = true,
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(0, 6, 6, 0)
            };
            logInfoFilter = CreateLogCheckbox("Info", true);
            logWarningFilter = CreateLogCheckbox("Warnings", true);
            logErrorFilter = CreateLogCheckbox("Errors", true);
            logAutoScroll = CreateLogCheckbox("Auto-scroll", true);
            logAutoScroll.Margin = new Padding(14, 4, 4, 0);
            var filters = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = false,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                TabStop = false
            };
            filters.Controls.Add(logTitle);
            filters.Controls.Add(logShowLabel);
            foreach (var filter in new[] { logInfoFilter, logWarningFilter, logErrorFilter, logAutoScroll })
                filters.Controls.Add(filter);

            logSummary = new Label
            {
                Name = "LogSummary",
                AutoSize = false,
                AutoEllipsis = true,
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                Size = new Size(120, 21),
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(12, 0, 12, 0)
            };

            logFolderButton = CreateLogButton("Open log folder", OpenLogFolder);
            logClearButton = CreateLogButton("Clear", (sender, e) => ResetScanLogs());
            logCopyButton = CreateLogButton("Copy", CopyVisibleLogs);
            logExpandButton = CreateLogButton("Expand", (sender, e) => ToggleLogExpanded());
            logHideButton = CreateLogButton("Hide", (sender, e) => showLogsToggle.Checked = false);
            var actions = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = false,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                TabStop = false
            };
            // The row fills from the right, so the first added stands last.
            actions.Controls.Add(logHideButton);
            actions.Controls.Add(logExpandButton);
            actions.Controls.Add(logFolderButton);
            actions.Controls.Add(logClearButton);
            actions.Controls.Add(logCopyButton);

            var header = new TableLayoutPanel
            {
                Name = "LogHeader",
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 3,
                Margin = new Padding(0, 0, 0, 6),
                Padding = Padding.Empty,
                TabStop = false
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.Controls.Add(filters, 0, 0);
            header.Controls.Add(logSummary, 1, 0);
            header.Controls.Add(actions, 2, 0);

            // A white surface inside a hairline frame; the text view itself has no border.
            logText = new LogView
            {
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                BackColor = Color.White,
                Font = new Font("Consolas", 8F),
                ForeColor = Color.FromArgb(34, 39, 46)
            };
            logText.ViewChanged += (sender, e) => RefreshLogFollowState();
            logText.ViewResized += LogViewResized;
            logNewLines = new PillButton
            {
                Name = "LogNewLines",
                Visible = false,
                BackColor = Color.FromArgb(52, 64, 84),
                ForeColor = Color.White,
                Font = new Font(Font.FontFamily, 8.5F, FontStyle.Bold),
                Padding = new Padding(12, 5, 12, 5)
            };
            logNewLines.Click += (sender, e) =>
            {
                logText.ScrollToEnd();
                RefreshLogFollowState();
            };
            logSurface = new Panel
            {
                Name = "LogSurface",
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                Padding = new Padding(10, 5, 1, 1),
                Margin = Padding.Empty
            };
            logSurface.Controls.Add(logText);
            logSurface.Controls.Add(logNewLines);
            logNewLines.BringToFront();
            logSurface.Resize += (sender, e) => PlaceLogNewLines();
            var frame = new Panel
            {
                Name = "LogFrame",
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(205, 209, 216),
                Padding = new Padding(1),
                Margin = Padding.Empty
            };
            frame.Controls.Add(logSurface);

            logContextMenu = new ContextMenuStrip(components) { ShowItemToolTips = true };
            logContextMenu.Items.Add("Copy", null, (sender, e) => CopyLogSelection());
            logContextMenu.Items.Add("Select all", null, (sender, e) => logText.SelectAll());
            logContextMenu.Items.Add(new ToolStripSeparator());
            logWrapItem = new ToolStripMenuItem("Wrap long lines") { CheckOnClick = true };
            logWrapItem.CheckedChanged += (sender, e) => SetLogWrap(logWrapItem.Checked);
            logContextMenu.Items.Add(logWrapItem);
            logContextMenu.Items.Add(new ToolStripSeparator());
            logContextMenu.Items.Add("Clear view", null, (sender, e) => ResetScanLogs());
            logText.ContextMenuStrip = logContextMenu;
            logWrapItem.Checked = Properties.Settings.Default.LogWrapLines;

            panel.Controls.Add(frame);
            panel.Controls.Add(header);
            split.Panel2.Controls.Add(panel);

            logInfoFilter.CheckedChanged += LogFilterChanged;
            logWarningFilter.CheckedChanged += LogFilterChanged;
            logErrorFilter.CheckedChanged += LogFilterChanged;
            logAutoScroll.CheckedChanged += (sender, e) =>
            {
                if (logAutoScroll.Checked)
                    logText.ScrollToEnd();
                RefreshLogFollowState();
            };
            toggle.CheckedChanged += ShowLogsChanged;
            // The divider keeps the height it gives the log, for the next time the panel opens.
            split.SplitterMoved += (sender, e) => LogDividerMoved();

            // Subscription replay and live delivery share one ordered queue.
            // Logging threads never touch controls or post one message per line.
            logSubscription = UiLogTarget.Subscribe(QueueLogEntry);
            logRefreshTimer = new System.Windows.Forms.Timer(components) { Interval = LogRefreshInterval };
            logRefreshTimer.Tick += (sender, e) =>
            {
                DrainLogQueue();
                RefreshLogFollowState();
            };
            logRefreshTimer.Start();
            DrainLogQueue();
            UpdateLogSummary();
        }

        private static CheckBox CreateLogCheckbox(string text, bool isChecked)
        {
            return new CheckBox
            {
                Text = text,
                AutoSize = true,
                Checked = isChecked,
                Margin = new Padding(0, 4, 10, 0),
                UseVisualStyleBackColor = true
            };
        }

        private Button CreateLogButton(string text, EventHandler click)
        {
            var button = new Button
            {
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(8, 1, 8, 1),
                Margin = new Padding(6, 2, 0, 0),
                UseVisualStyleBackColor = true
            };
            button.Click += click;
            return button;
        }

        private void QueueLogEntry(UiLogEntry entry)
        {
            lock (logQueueLock)
            {
                if (logPanelDisposed)
                    return;
                if (entry.IsReset)
                {
                    pendingLogEntries.Clear();
                    pendingLogCharacters = 0;
                    pendingLogReset = true;
                    pendingLogError = false;
                    return;
                }

                pendingLogEntries.Enqueue(entry);
                pendingLogCharacters += entry.Text.Length;
                pendingLogError |= entry.IsError;
                while (pendingLogEntries.Count > UiLogTarget.MaximumEntryCount ||
                       pendingLogCharacters > UiLogTarget.MaximumTextLength)
                    pendingLogCharacters -= pendingLogEntries.Dequeue().Text.Length;
            }
        }

        private void DrainLogQueue()
        {
            if (logPanelDisposed || logText == null || logText.IsDisposed)
                return;

            UiLogEntry[] entries;
            bool reset;
            bool error;
            lock (logQueueLock)
            {
                if (!pendingLogReset && pendingLogEntries.Count == 0)
                    return;
                entries = pendingLogEntries.ToArray();
                pendingLogEntries.Clear();
                pendingLogCharacters = 0;
                reset = pendingLogReset;
                error = pendingLogError;
                pendingLogReset = false;
                pendingLogError = false;
            }

            OpenLogPanelOnError(error);

            bool visible = !logSplit.Panel2Collapsed;
            LogAnchor anchor = null;
            Point viewport = Point.Empty;
            int selectionStart = 0;
            int selectionLength = 0;
            bool follow = false;
            if (visible)
            {
                // Only a view resting on the last line follows it. A reader who scrolled
                // up keeps their place and is told what arrived by the "new lines" cue.
                follow = logAutoScroll.Checked && logText.IsAtEnd;
                anchor = CaptureLogAnchor(logText.GetBookmark());
                viewport = logText.Viewport;
                selectionStart = logText.SelectionStart;
                selectionLength = logText.SelectionLength;
                logText.BeginUpdate();
            }
            try
            {
                if (reset)
                    ClearLogEntries();

                int newLines = 0;
                int newErrors = 0;
                AppendLogEntries(entries, ref newLines, ref newErrors);
                bool trimmed = TrimLogEntries(ref selectionStart, ref selectionLength);

                if (visible)
                {
                    unseenLogLines += newLines;
                    unseenLogErrors += newErrors;
                    // Selecting, which every insertion does, brings the caret into view.
                    // The reader's place is put back after it, last, and the caret with it.
                    SelectLogText(selectionStart, selectionLength);
                    RestoreLogScrollAfterBatch(follow, trimmed, anchor, viewport);
                    logText.ParkCaret();
                }
            }
            finally
            {
                if (visible)
                    logText.EndUpdate();
            }
            UpdateLogSummary();
            if (visible)
                RefreshLogFollowState();
        }

        // An error is always shown: it switches its filter on and opens a hidden panel, on the error itself.
        private void OpenLogPanelOnError(bool error)
        {
            if (error)
            {
                updatingLogFilters = true;
                logErrorFilter.Checked = true;
                updatingLogFilters = false;
                if (logSplit.Panel2Collapsed)
                {
                    logHiddenFollow = true;
                    // From the start of its line, whatever column the reader had scrolled to.
                    logText.ScrollToLineStarts();
                    showLogsToggle.Checked = true;
                }
            }
        }

        // Where the view lands after a batch: a follower rides the end, a view
        // that lost lines above is reanchored, and the rest keeps its scroll.
        private void RestoreLogScrollAfterBatch(bool follow, bool trimmed, LogAnchor anchor, Point viewport)
        {
            if (follow)
            {
                logText.ScrollToEnd();
                unseenLogLines = unseenLogErrors = 0;
            }
            else if (trimmed)
            {
                // Lines above left the view: find the same line again.
                RestoreLogAnchor(anchor);
            }
            else
                // The column is the reader's own, wherever a caret went meanwhile.
                logText.Viewport = new Point(logText.ReaderColumn, viewport.Y);
        }

        private void ClearLogEntries()
        {
            logEntries.Clear();
            shownLogCharacters = 0;
            visibleLogLines = visibleLogWarnings = visibleLogErrors = 0;
            unseenLogLines = unseenLogErrors = 0;
            logTextLength = 0;
            logText.ClearText();
        }

        // Appends one batch to the view with a single insertion. Entries hidden
        // by a filter are kept, so the filter can bring them back.
        private void AppendLogEntries(UiLogEntry[] entries, ref int newLines, ref int newErrors)
        {
            var rtf = new StringBuilder();
            int offset = logTextLength;
            foreach (var entry in entries)
            {
                var shown = new ShownLogEntry(entry);
                logEntries.Add(shown);
                shownLogCharacters += entry.Text.Length;
                if (!IsLogEntryVisible(entry))
                    continue;

                if (rtf.Length == 0)
                    rtf.Append(LogRtfHeader);
                if (offset > 0)
                {
                    rtf.Append("\\par ");
                    offset++;
                }
                AppendLogEntryRtf(rtf, entry);
                shown.Offset = offset;
                offset += entry.Text.Length;

                visibleLogLines += shown.Lines;
                newLines += shown.Lines;
                if (entry.IsError)
                {
                    visibleLogErrors++;
                    newErrors++;
                }
                else if (entry.Level.Ordinal >= LogLevel.Warn.Ordinal)
                    visibleLogWarnings++;
            }
            if (rtf.Length == 0)
                return;

            rtf.Append('}');
            logText.InsertRtf(rtf.ToString(), logTextLength);
            logTextLength = offset;
        }

        // Cuts the oldest block once the retained log outgrows the buffer limits.
        // Returns whether anything left the view.
        private bool TrimLogEntries(ref int selectionStart, ref int selectionLength)
        {
            int count = logEntries.Count;
            int characters = shownLogCharacters;
            int firstKept = OldestKeptIndex(count, ref characters);
            if (firstKept == 0)
                return false;

            int removed = FirstVisibleOffset(count, firstKept);
            RemoveTrimmedLogText(removed, ref selectionStart, ref selectionLength);
            RetireTrimmedLogEntries(firstKept);
            logEntries.RemoveRange(0, firstKept);
            shownLogCharacters = characters;
            ShiftShownLogOffsets(removed);
            return removed > 0;
        }

        // Walks the oldest entries to find where the block that leaves ends; at
        // least one entry always stays.
        private int OldestKeptIndex(int count, ref int characters)
        {
            int firstKept = 0;
            while (firstKept < count - 1 &&
                   (count - firstKept > UiLogTarget.MaximumEntryCount - LogTrimChunk ||
                    characters > UiLogTarget.MaximumTextLength - LogTrimChunkCharacters))
            {
                characters -= logEntries[firstKept].Entry.Text.Length;
                firstKept++;
            }
            return firstKept;
        }

        // The first entry that stays and is visible tells how much text leaves the view.
        private int FirstVisibleOffset(int count, int firstKept)
        {
            int removed = logTextLength;
            for (int i = firstKept; i < count; i++)
            {
                if (logEntries[i].Offset < 0) continue;
                removed = logEntries[i].Offset;
                break;
            }
            return removed;
        }

        private void RemoveTrimmedLogText(int removed, ref int selectionStart, ref int selectionLength)
        {
            if (removed > 0)
            {
                logText.RemoveFromStart(removed);
                logTextLength -= removed;
                if (selectionStart >= removed)
                    selectionStart -= removed;
                else
                {
                    selectionLength = Math.Max(0, selectionLength - (removed - selectionStart));
                    selectionStart = 0;
                }
            }
        }

        // The lines and errors the retired block carried leave the summary counts.
        private void RetireTrimmedLogEntries(int firstKept)
        {
            for (int i = 0; i < firstKept; i++)
            {
                if (logEntries[i].Offset < 0) continue;
                visibleLogLines -= logEntries[i].Lines;
                if (logEntries[i].Entry.IsError) visibleLogErrors--;
                else if (logEntries[i].Entry.Level.Ordinal >= LogLevel.Warn.Ordinal) visibleLogWarnings--;
            }
        }

        // The entries that stay slide up by the text that left the view.
        private void ShiftShownLogOffsets(int removed)
        {
            foreach (var shown in logEntries)
                if (shown.Offset >= 0)
                    shown.Offset -= removed;
        }

        // A filter changes which lines exist, so the text is rendered again.
        // The line at the top stays where it was unless the view follows the end.
        private void RenderLogEntries()
        {
            if (logPanelDisposed || logText == null || logText.IsDisposed || logSplit.Panel2Collapsed)
                return;
            RenderLogEntries(logAutoScroll.Checked && logText.IsAtEnd, CaptureLogAnchor(logText.GetBookmark()));
        }

        // Where the view was is passed in: the caller asks before the view is touched.
        private void RenderLogEntries(bool follow, LogAnchor anchor)
        {
            if (logPanelDisposed || logText == null || logText.IsDisposed || logSplit.Panel2Collapsed)
                return;

            int selectionStart = logText.SelectionStart;
            int selectionLength = logText.SelectionLength;
            logText.BeginUpdate();
            try
            {
                var rtf = new StringBuilder(LogRtfHeader);
                int offset = 0;
                visibleLogLines = visibleLogWarnings = visibleLogErrors = 0;
                foreach (var shown in logEntries)
                {
                    if (!IsLogEntryVisible(shown.Entry))
                    {
                        shown.Offset = -1;
                        continue;
                    }
                    if (offset > 0)
                    {
                        rtf.Append("\\par ");
                        offset++;
                    }
                    AppendLogEntryRtf(rtf, shown.Entry);
                    shown.Offset = offset;
                    offset += shown.Entry.Text.Length;
                    visibleLogLines += shown.Lines;
                    if (shown.Entry.IsError) visibleLogErrors++;
                    else if (shown.Entry.Level.Ordinal >= LogLevel.Warn.Ordinal) visibleLogWarnings++;
                }
                rtf.Append('}');
                logText.SetRtf(rtf.ToString());
                logTextLength = offset;

                SelectLogText(selectionStart, selectionLength);
                if (follow)
                {
                    logText.ScrollToEnd();
                    unseenLogLines = unseenLogErrors = 0;
                }
                else
                {
                    // The lines above thinned out: find the same line again.
                    RestoreLogAnchor(anchor);
                }
                logText.ParkCaret();
            }
            finally
            {
                logText.EndUpdate();
            }
            UpdateLogSummary();
        }

        private void SelectLogText(int start, int length)
        {
            if (length <= 0 || logTextLength == 0) return;
            start = Math.Max(0, Math.Min(start, logTextLength));
            logText.SelectRange(start, Math.Max(0, Math.Min(length, logTextLength - start)));
        }

        private LogAnchor CaptureLogAnchor(LogBookmark bookmark)
        {
            if (bookmark == null)
                return null;
            for (int i = logEntries.Count - 1; i >= 0; i--)
            {
                var shown = logEntries[i];
                if (shown.Offset < 0 || shown.Offset > bookmark.Character) continue;
                return new LogAnchor
                {
                    Sequence = shown.Entry.Sequence,
                    Line = LogLineWithin(shown.Entry, bookmark.Character - shown.Offset),
                    Top = bookmark.Top
                };
            }
            return null;
        }

        private void RestoreLogAnchor(LogAnchor anchor)
        {
            if (anchor == null) return;
            logText.RestoreBookmark(new LogBookmark(anchor.Top, 0), LogAnchorCharacter(anchor));
        }

        // The character the anchored line starts at now, or that of the next line shown.
        private int LogAnchorCharacter(LogAnchor anchor)
        {
            if (anchor == null || logTextLength == 0) return 0;
            int i = 0;
            while (i < logEntries.Count && logEntries[i].Entry.Sequence < anchor.Sequence) i++;
            // An anchor that was filtered out or trimmed hands its place to the next line shown.
            while (i < logEntries.Count && logEntries[i].Offset < 0) i++;
            int character;
            if (i < logEntries.Count)
            {
                int line = logEntries[i].Entry.Sequence == anchor.Sequence ? anchor.Line : 0;
                character = logEntries[i].Offset + LogLineStart(logEntries[i].Entry, line);
            }
            else
                character = logTextLength - 1;
            return character;
        }

        // Both count in the shown line, whose continuation lines carry the indent.
        private static int LogLineWithin(UiLogEntry entry, int character)
        {
            int line = 0;
            for (int i = 0; i < character && i < entry.Text.Length; i++)
                if (entry.Text[i] == '\n') line++;
            return line;
        }

        private static int LogLineStart(UiLogEntry entry, int line)
        {
            int index = 0;
            while (line > 0 && index >= 0)
            {
                index = entry.Text.IndexOf('\n', index);
                if (index >= 0) index += 1 + LogContinuationIndent.Length;
                line--;
            }
            return index < 0 ? entry.Text.Length : index;
        }

        private static void AppendLogEntryRtf(StringBuilder rtf, UiLogEntry entry)
        {
            rtf.Append("\\pard\\f0\\fs16\\cf2 ").Append(UiLogEntry.TimestampText(entry.Timestamp));
            // A chip is one space wider on each side than the level it holds.
            string tag = UiLogEntry.LevelTag(entry.Level);
            if (entry.IsError)
                rtf.Append(" {\\highlight7\\cf6\\b  ").Append(tag).Append(" } \\cf1 ");
            else if (entry.Level.Ordinal >= LogLevel.Warn.Ordinal)
                rtf.Append(" {\\highlight8\\cf4\\b  ").Append(tag).Append(" } \\cf1 ");
            else
                rtf.Append("  \\cf3\\b ").Append(tag).Append("  \\b0\\cf1 ");
            AppendLogRtfText(rtf, entry.Message);
        }

        private static void AppendLogRtfText(StringBuilder rtf, string text)
        {
            foreach (char character in text)
            {
                switch (character)
                {
                    case '\\': case '{': case '}': rtf.Append('\\').Append(character); break;
                    case '\n': rtf.Append("\\line ").Append(LogContinuationIndent); break;
                    case '\t': rtf.Append("\\tab "); break;
                    default:
                        if (character > 127)
                            rtf.Append("\\u").Append((short)character).Append('?');
                        else if (!char.IsControl(character))
                            rtf.Append(character);
                        break;
                }
            }
        }

        // Scrolling, the wheel and keys only move the view: a reader who leaves the
        // last line is never pulled back until they return to it.
        private void RefreshLogFollowState()
        {
            if (logPanelDisposed || logText == null || logText.IsDisposed || logSplit.Panel2Collapsed)
                return;
            logPinned = logText.IsAtEnd;
            if (logPinned)
                unseenLogLines = unseenLogErrors = 0;
            UpdateLogNewLines();
        }

        // A panel made taller or shorter keeps the newest line in sight for a follower.
        private void LogViewResized(object sender, EventArgs e)
        {
            if (logPanelDisposed || logText == null || logText.IsDisposed || logSplit.Panel2Collapsed)
                return;
            if (!logAutoScroll.Checked || !logPinned)
            {
                RefreshLogFollowState();
                return;
            }
            // The view has its new size now, but RichEdit has not laid the lines out
            // for it yet: the end is found a moment later, when the first line of
            // the new layout is in its place.
            logText.ScrollToEndLater();
        }

        private void ShowLogsChanged(object sender, EventArgs e)
        {
            if (showLogsToggle.Checked)
            {
                // The window grows once, so the log gets its room without taking any from
                // the scanner. A window already as large as the screen gives the log its share.
                if (!logWindowExpanded && WindowState == FormWindowState.Normal)
                {
                    var workArea = Screen.FromControl(this).WorkingArea;
                    Height += Math.Max(0, Math.Min(LayoutPixels(210), workArea.Bottom - Bottom));
                    logWindowExpanded = true;
                }
                // The divider reports the height it finds as the panel opens, which would
                // be kept instead of the one that was: the wanted one is taken first.
                int wantedHeight = savedLogPanelHeight;
                // RichEdit brings the caret into view when the view is shown again, so the
                // caret is put on the line the reader will want: the end for a follower,
                // the line they were reading otherwise.
                logText.PlaceCaret(logHiddenFollow ? Math.Max(0, logTextLength - 1) : LogAnchorCharacter(logHiddenAnchor));
                logSplit.Panel2Collapsed = false;
                logSplit.SetPanel2Height(wantedHeight);
                SettleLogPlace();
            }
            else
            {
                if (!logSplit.Panel2Collapsed)
                {
                    RememberLogPanelHeight();
                    logHiddenFollow = logPinned;
                    logHiddenAnchor = CaptureLogAnchor(logText.GetBookmark());
                }
                logSplit.Panel2Collapsed = true;
            }
        }

        // The place the reader had while the panel was hidden: the newest line for a follower, their own line otherwise.
        private void SettleLogPlace()
        {
            if (logPanelDisposed || logText == null || logText.IsDisposed || logSplit.Panel2Collapsed)
                return;
            if (logHiddenFollow)
            {
                if (logAutoScroll.Checked)
                {
                    logText.ScrollToEnd();
                    // RichEdit lays the lines out for the size the panel took a moment
                    // after it is shown: the end is found again then.
                    logText.ScrollToEndLater();
                }
            }
            else
                RestoreLogAnchor(logHiddenAnchor);
            // The caret goes with the view, so a later look at it changes nothing.
            logText.ParkCaret();
            RefreshLogFollowState();
        }

        private void LogDividerMoved()
        {
            if (logPanelDisposed) return;
            RememberLogPanelHeight();
            UpdateLogExpandButton();
        }

        // The height the divider gave the log is kept for the next time the panel opens.
        private void RememberLogPanelHeight()
        {
            if (logSplit.Panel2Collapsed) return;
            savedLogPanelHeight = logSplit.Panel2.Height;
            Properties.Settings.Default.LogPanelHeight = (int)Math.Round(savedLogPanelHeight / layoutScale);
        }

        private void ToggleLogExpanded()
        {
            if (logPanelDisposed || logSplit.Panel2Collapsed) return;
            logSplit.ToggleExpanded();
        }

        private void UpdateLogExpandButton()
        {
            if (logExpandButton == null) return;
            bool expanded = logSplit.IsExpanded;
            logExpandButton.Text = expanded ? "Restore" : "Expand";
            if (tips != null) tips.SetToolTip(logExpandButton, expanded ? LogRestoreTip : LogExpandTip);
        }

        private void SetLogWrap(bool wrap)
        {
            Properties.Settings.Default.LogWrapLines = wrap;
            if (logText == null || logText.IsDisposed || logText.WordWrap == wrap) return;
            // The view is made anew for the other wrap, and shows the top of the text: where it was is asked first.
            bool follow = logAutoScroll.Checked && logText.IsAtEnd;
            LogAnchor anchor = CaptureLogAnchor(logText.GetBookmark());
            logText.WordWrap = wrap;
            RenderLogEntries(follow, anchor);
        }

        private void LogFilterChanged(object sender, EventArgs e)
        {
            if (!updatingLogFilters)
                RenderLogEntries();
        }

        private bool IsLogEntryVisible(UiLogEntry entry)
        {
            if (entry.Level.Ordinal >= LogLevel.Error.Ordinal)
                return logErrorFilter.Checked;
            if (entry.Level.Ordinal >= LogLevel.Warn.Ordinal)
                return logWarningFilter.Checked;
            return logInfoFilter.Checked;
        }

        // The cue appears once new lines collect below the view, and leaves when
        // the reader returns to the end.
        private void UpdateLogNewLines()
        {
            bool show = unseenLogLines > 0 && !logPinned;
            if (logNewLines.Visible == show && !show) return;
            string text = "↓ " + unseenLogLines + (unseenLogLines == 1 ? " new line" : " new lines");
            if (unseenLogErrors > 0)
                text += "  ·  " + unseenLogErrors + (unseenLogErrors == 1 ? " error" : " errors");
            logNewLines.Text = text;
            logNewLines.BackColor = unseenLogErrors > 0 ? Color.FromArgb(176, 34, 34) : Color.FromArgb(52, 64, 84);
            logNewLines.Visible = show;
            PlaceLogNewLines();
        }

        private void PlaceLogNewLines()
        {
            logNewLines.Left = Math.Max(0, (logSurface.ClientSize.Width - logNewLines.Width) / 2);
            logNewLines.Top = Math.Max(0, logSurface.ClientSize.Height - logNewLines.Height - 10);
        }

        private void UpdateLogSummary()
        {
            if (logSummary == null) return;
            if (visibleLogLines == 0)
            {
                logSummary.Text = "No messages";
                return;
            }
            var text = new StringBuilder();
            text.Append(visibleLogLines.ToString("N0")).Append(visibleLogLines == 1 ? " line" : " lines");
            if (visibleLogWarnings > 0)
                text.Append("  ·  ").Append(visibleLogWarnings.ToString("N0")).Append(visibleLogWarnings == 1 ? " warning" : " warnings");
            if (visibleLogErrors > 0)
                text.Append("  ·  ").Append(visibleLogErrors.ToString("N0")).Append(visibleLogErrors == 1 ? " error" : " errors");
            logSummary.Text = text.ToString();
        }

        private void CopyVisibleLogs(object sender, EventArgs e)
        {
            DrainLogQueue();
            CopyLogText(logText.Text);
        }

        private void CopyLogSelection()
        {
            string selected = logText.SelectedText;
            CopyLogText(selected.Length > 0 ? selected : logText.Text);
        }

        private static void CopyLogText(string text)
        {
            if (string.IsNullOrEmpty(text))
                return;
            text = text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
            try { Clipboard.SetText(text); }
            catch (ExternalException ex) { Logger.Warn(ex, "Could not copy logs to the clipboard"); }
        }

        private void OpenLogFolder(object sender, EventArgs e)
        {
            try
            {
                string directory = Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "logging"));
                Directory.CreateDirectory(directory);
                Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
            }
            catch (Exception ex) { Logger.Error(ex, "[FAILURE] Could not open the log folder"); }
        }

        private void ResetScanLogs()
        {
            UiLogTarget.ClearBuffer();
            DrainLogQueue();
        }

        private void DisposeLogPanel()
        {
            if (logSplit != null) RememberLogPanelHeight();
            lock (logQueueLock)
            {
                logPanelDisposed = true;
                pendingLogEntries.Clear();
                pendingLogCharacters = 0;
            }
            logSubscription?.Dispose();
            logSubscription = null;
            logRefreshTimer?.Stop();
            logRefreshTimer?.Dispose();
            logRefreshTimer = null;
        }
    }

    /// <summary>A flat button with rounded ends: the "new lines" cue over the log.</summary>
    internal sealed class PillButton : Button
    {
        public PillButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            using (var path = new System.Drawing.Drawing2D.GraphicsPath())
            {
                path.AddArc(0, 0, Height, Height, 90, 180);
                path.AddArc(Width - Height, 0, Height, Height, 270, 180);
                path.CloseFigure();
                Region = new Region(path);
            }
        }
    }
}
