using System;
using System.Collections.Generic;
using NLog;
using NLog.Targets;

namespace InventoryKamera.ui
{
    /// <summary>A rendered log entry: when it was logged, its severity, and the text.</summary>
    public sealed class UiLogEntry
    {
        /// <summary>Width of the level column (INFO, WARN, ERROR...), right-padded.</summary>
        public const int LevelTagWidth = 5;

        internal UiLogEntry(long sequence, LogLevel level, DateTime timestamp, string message, bool isReset = false)
        {
            Sequence = sequence;
            Level = level;
            Timestamp = timestamp;
            Message = message;
            IsReset = isReset;
            Text = isReset ? string.Empty : FormatText(timestamp, level, message);
        }

        public long Sequence { get; }

        /// <summary>Null for the reset entry that clears the display.</summary>
        public LogLevel Level { get; }

        public DateTime Timestamp { get; }

        /// <summary>The formatted message including any exception.</summary>
        public string Message { get; }

        /// <summary>The complete line, time and level included, as shown and copied.</summary>
        public string Text { get; }

        public bool IsReset { get; }
        public bool IsError => !IsReset && Level.Ordinal >= LogLevel.Error.Ordinal;

        /// <summary>Uppercase level name, padded so the message starts in the same column for every level.</summary>
        public static string LevelTag(LogLevel level)
        {
            return level.Name.ToUpperInvariant().PadRight(LevelTagWidth);
        }

        public static int LineCount(string message)
        {
            int lines = 1;
            for (int i = 0; i < message.Length; i++)
                if (message[i] == '\n') lines++;
            return lines;
        }

        private static string FormatText(DateTime timestamp, LogLevel level, string message)
        {
            string prefix = TimestampText(timestamp) + "  " + LevelTag(level) + "  ";
            return prefix + message.Replace("\n", "\n" + new string(' ', prefix.Length));
        }

        internal static string TimestampText(DateTime timestamp)
        {
            return timestamp.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Buffers recent entries before a window exists. Subscribe replays that
    /// buffer and registers for future entries in one lock, preserving ordering
    /// without a gap between taking a snapshot and subscribing.
    /// </summary>
    [Target("UiLog")]
    public sealed class UiLogTarget : TargetWithLayout
    {
        public const int MaximumEntryCount = 2000;
        public const int MaximumTextLength = 500000;
        private const int MaximumEntryLength = 16384;

        private static readonly object Sync = new object();
        private static readonly LinkedList<UiLogEntry> Buffer = new LinkedList<UiLogEntry>();
        private static readonly List<Subscription> Subscribers = new List<Subscription>();
        private static int bufferedCharacters;
        private static long nextSequence;

        /// <summary>Raised for every rendered log line, on the logging thread.</summary>
        public static event Action<LogLevel, string> LineLogged;

        /// <summary>Returns a copy of the buffered lines, oldest first.</summary>
        public static IList<string> Snapshot()
        {
            lock (Sync)
            {
                var lines = new List<string>(Buffer.Count);
                foreach (var entry in Buffer)
                    lines.Add(entry.Text);
                return lines;
            }
        }

        public static IList<UiLogEntry> SnapshotEntries()
        {
            lock (Sync)
                return new List<UiLogEntry>(Buffer);
        }

        /// <summary>
        /// Replays the snapshot, then follows live entries until disposed.
        /// The callback runs on logging threads under the buffer lock; it must
        /// only enqueue work and must never synchronously invoke the UI thread.
        /// IsReset entries signal that the in-memory logs were cleared.
        /// </summary>
        public static IDisposable Subscribe(Action<UiLogEntry> callback)
        {
            if (callback == null)
                throw new ArgumentNullException(nameof(callback));

            lock (Sync)
            {
                var subscription = new Subscription(callback);
                foreach (var entry in Buffer)
                    subscription.Deliver(entry);
                Subscribers.Add(subscription);
                return subscription;
            }
        }

        /// <summary>Clears only the in-memory display; file logs are retained.</summary>
        public static void ClearBuffer()
        {
            lock (Sync)
            {
                Buffer.Clear();
                bufferedCharacters = 0;
                var reset = new UiLogEntry(++nextSequence, null, default(DateTime), string.Empty, true);
                foreach (var subscriber in Subscribers)
                    subscriber.Deliver(reset);
            }
        }

        protected override void Write(LogEventInfo logEvent)
        {
            // Time and level travel as fields: the window renders them in its own
            // style instead of parsing them back out of a formatted line.
            string message = RenderLogEvent(Layout, logEvent).Replace("\r\n", "\n").Replace('\r', '\n');
            if (message.Length > MaximumEntryLength)
                message = message.Substring(0, MaximumEntryLength) + " … [entry truncated; see log file]";

            UiLogEntry entry = AppendEntry(logEvent.Level, logEvent.TimeStamp, message);

            LineLogged?.Invoke(logEvent.Level, entry.Text);
        }

        // The shared buffer state is static; mutating it from this instance
        // override is routed through this static helper. The sequence is taken
        // under the same lock as the insert, so it follows the buffer order.
        private static UiLogEntry AppendEntry(LogLevel level, DateTime timestamp, string message)
        {
            lock (Sync)
            {
                var entry = new UiLogEntry(++nextSequence, level, timestamp, message);
                Buffer.AddLast(entry);
                bufferedCharacters += entry.Text.Length;
                while (Buffer.Count > MaximumEntryCount || bufferedCharacters > MaximumTextLength)
                {
                    bufferedCharacters -= Buffer.First.Value.Text.Length;
                    Buffer.RemoveFirst();
                }
                foreach (var subscriber in Subscribers)
                    subscriber.Deliver(entry);
                return entry;
            }
        }

        private sealed class Subscription : IDisposable
        {
            private readonly Action<UiLogEntry> callback;

            public Subscription(Action<UiLogEntry> callback)
            {
                this.callback = callback;
            }

            public void Deliver(UiLogEntry entry)
            {
                // A display subscriber must never stop the scanner's logging.
                try { callback(entry); }
                catch (Exception) { /* Intentionally ignored: subscriber failures must not break logging. */ }
            }

            public void Dispose()
            {
                lock (Sync)
                    Subscribers.Remove(this);
            }
        }
    }
}
