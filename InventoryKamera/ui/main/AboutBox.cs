using System;
using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using InventoryKamera.ui;
using Microsoft.Win32;

namespace InventoryKamera
{
    /// <summary>The version, where the project lives and where to ask for help.</summary>
    internal sealed class AboutBox : Form
    {
        private static readonly Color MutedColor = Color.FromArgb(110, 118, 132);
        private static readonly Color TextColor = Color.FromArgb(34, 39, 46);
        // What is said for a version the program cannot find out.
        private const string Unknown = "unknown";

        private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

        private readonly ToolTip tips = new ToolTip { AutoPopDelay = 15000, InitialDelay = 400, ReshowDelay = 100, ShowAlways = true };
        private readonly string details;

        public AboutBox(Form owner)
        {
            Text = "About Inventory Kamera";
            Font = new Font("Segoe UI", 9F);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.White;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            ClientSize = new Size(UiScale.Px(580), UiScale.Px(420));

            var version = Assembly.GetExecutingAssembly().GetName().Version;
            string release = version == null ? Unknown : version.Major + "." + version.Minor + "." + version.Build;
            string build = version != null && version.Revision > 0 ? version.Revision.ToString(CultureInfo.InvariantCulture) : "none";
            string gameData = GameDataVersion();
            string runtime = FrameworkVersion();
            string windows = WindowsVersion();
            details = "Inventory Kamera " + release + " (build " + build + ") · Windows " + windows + " · .NET Framework " + runtime +
                " · game data " + gameData;

            var root = new TableLayoutPanel
            {
                Name = "AboutLayout", Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 8,
                Padding = new Padding(UiScale.Px(24), UiScale.Px(24), UiScale.Px(24), UiScale.Px(16)), Margin = Padding.Empty, TabStop = false
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, UiScale.Px(96)));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 8; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var picture = new PictureBox
            {
                Name = "AboutIcon", SizeMode = PictureBoxSizeMode.CenterImage, Anchor = AnchorStyles.Top,
                Size = new Size(UiScale.Px(64), UiScale.Px(64)), Margin = new Padding(UiScale.Px(12), UiScale.Px(6), UiScale.Px(20), 0),
                AccessibleName = "Inventory Kamera icon"
            };
            using (var large = new Icon(owner != null && owner.Icon != null ? owner.Icon : SystemIcons.Application, UiScale.Px(64), UiScale.Px(64)))
                picture.Image = large.ToBitmap();
            root.Controls.Add(picture, 0, 0);
            root.SetRowSpan(picture, 2);

            root.Controls.Add(MakeLabel("AboutTitle", "Inventory Kamera", new Font(Font.FontFamily, 15.75F, FontStyle.Bold), TextColor,
                new Padding(UiScale.Px(3), UiScale.Px(4), 0, 0)), 1, 0);
            root.Controls.Add(MakeLabel("AboutVersion", "Version " + release, Font, MutedColor, new Padding(UiScale.Px(3), 0, 0, UiScale.Px(10))), 1, 1);
            root.Controls.Add(Wrap("AboutDescription",
                "A fan-made Genshin Impact inventory scanner for Windows. It reads characters, weapons, artifacts and materials with OCR " +
                "and exports them in the GOOD JSON format, ready for Genshin Optimizer and other tools. Achievements are scanned as well. " +
                "A community continuation of Andrewthe13th's Inventory Kamera.", Font, TextColor, 440), 1, 2);

            var facts = new TableLayoutPanel
            {
                Name = "AboutFacts", AutoSize = true, ColumnCount = 2, RowCount = 4, Margin = new Padding(UiScale.Px(3), UiScale.Px(6), 0, 0), TabStop = false
            };
            facts.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            facts.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            AddFact(Font, facts, 0, "Build", build);
            AddFact(Font, facts, 1, "Game data", gameData);
            AddFact(Font, facts, 2, ".NET Framework", runtime);
            AddFact(Font, facts, 3, "Windows", windows);
            root.Controls.Add(facts, 1, 3);

            var links = new FlowLayoutPanel
            {
                Name = "AboutLinks", AutoSize = true, WrapContents = false, Margin = new Padding(UiScale.Px(3), UiScale.Px(12), 0, UiScale.Px(12)), TabStop = false
            };
            AddLink(links, "GitHub", "The project on GitHub: source code, guides and discussions.", WebLink.Project);
            AddLink(links, "Releases", "The latest release to download.", WebLink.Releases);
            AddLink(links, "Report an issue", "Open a new issue on GitHub.", WebLink.NewIssue);
            AddLink(links, "Documentation", "The guides in the repository: scanning, data updates and releases.", WebLink.Documentation);
            AddLink(links, "License (MIT)", "The MIT license this program is distributed under.", WebLink.License);
            root.Controls.Add(links, 1, 4);

            root.Controls.Add(Wrap("AboutDisclaimer",
                "Not affiliated with or endorsed by HoYoverse. Genshin Impact™ and related properties belong to © Cognosphere Pte. Ltd. and miHoYo.",
                new Font(Font.FontFamily, 8.25F), MutedColor, 440), 1, 5);
            // The licence of the icons asks that they be credited where the program is described.
            var credit = Wrap("AboutIconCredit",
                "Icons: Font Awesome Free 6, Copyright 2024 Fonticons, Inc., under the Creative Commons Attribution 4.0 International License " +
                "(CC BY 4.0, creativecommons.org/licenses/by/4.0/).",
                new Font(Font.FontFamily, 8.25F), MutedColor, 440);
            credit.Margin = new Padding(0, UiScale.Px(6), 0, 0);
            root.Controls.Add(credit, 1, 6);

            var bottom = new TableLayoutPanel
            {
                Name = "AboutBottom", AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, TabStop = false
            };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var copy = new Button
            {
                Name = "CopyDetailsButton", Text = "Copy version details", AutoSize = true,
                MinimumSize = new Size(UiScale.Px(150), UiScale.Px(28)), Margin = new Padding(UiScale.Px(3), UiScale.Px(12), UiScale.Px(8), 0),
                TabIndex = 6, AccessibleName = "Copy version details"
            };
            copy.Click += (sender, args) => CopyDetails();
            tips.SetToolTip(copy, "Copy the version, build and game data, to paste into a bug report.");
            bottom.Controls.Add(copy, 0, 0);
            var ok = new Button
            {
                Name = "AboutOkButton", Text = "OK", AutoSize = true, MinimumSize = new Size(UiScale.Px(84), UiScale.Px(28)),
                Anchor = AnchorStyles.Right, Margin = new Padding(UiScale.Px(3), UiScale.Px(12), 0, 0), TabIndex = 7
            };
            ok.Click += (sender, args) => Close();
            bottom.Controls.Add(ok, 1, 0);
            root.Controls.Add(bottom, 0, 7);
            root.SetColumnSpan(bottom, 2);

            Controls.Add(root);
            AcceptButton = ok;
            CancelButton = ok;
        }

        private static Label MakeLabel(string name, string text, Font font, Color color, Padding margin)
        {
            return new Label { Name = name, Text = text, Font = font, ForeColor = color, AutoSize = true, Margin = margin, TabStop = false };
        }

        // A label that breaks its lines instead of running off the window.
        private static Label Wrap(string name, string text, Font font, Color color, int width)
        {
            var label = MakeLabel(name, text, font, color, Padding.Empty);
            label.MaximumSize = new Size(UiScale.Px(width), 0);
            return label;
        }

        private static void AddFact(Font font, TableLayoutPanel facts, int row, string name, string value)
        {
            string key = name.Replace(" ", string.Empty).Replace(".", string.Empty);
            facts.Controls.Add(MakeLabel("About" + key + "Label", name, font, MutedColor, new Padding(UiScale.Px(3), 0, UiScale.Px(18), 0)), 0, row);
            facts.Controls.Add(MakeLabel("About" + key + "Value", value, font, TextColor, Padding.Empty), 1, row);
        }

        private void AddLink(FlowLayoutPanel links, string text, string tip, string url)
        {
            var link = new LinkLabel
            {
                Name = "About" + text.Replace(" ", string.Empty).Replace("(", string.Empty).Replace(")", string.Empty) + "Link",
                Text = text, AutoSize = true, LinkBehavior = LinkBehavior.HoverUnderline, LinkColor = Color.Blue,
                Margin = new Padding(UiScale.Px(3), 0, UiScale.Px(18), 0), Tag = url, TabIndex = links.Controls.Count + 1
            };
            link.LinkClicked += (sender, args) => WebLink.Open(this, url);
            tips.SetToolTip(link, tip);
            links.Controls.Add(link);
        }

        private void CopyDetails()
        {
            try { Clipboard.SetText(details); }
            catch (ExternalException ex) { Logger.Warn(ex, "Could not copy the version details to the clipboard"); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OsVersionInfoEx
        {
            public int Size;
            public int Major, Minor, Build, Platform;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string CsdVersion;
            public ushort ServicePackMajor, ServicePackMinor, SuiteMask;
            public byte ProductType, Reserved;
        }

        [DllImport("ntdll.dll", CharSet = CharSet.Unicode)]
        private static extern int RtlGetVersion(ref OsVersionInfoEx version);

        // Environment.Version of the OS reports 6.2 to a program whose manifest does not
        // name the newer Windows versions. This asks the system itself.
        private static string WindowsVersion()
        {
            try
            {
                var version = new OsVersionInfoEx { Size = Marshal.SizeOf(typeof(OsVersionInfoEx)) };
                return RtlGetVersion(ref version) == 0 ? version.Major + "." + version.Minor + "." + version.Build : Unknown;
            }
            catch { return Unknown; }
        }

        private static string GameDataVersion()
        {
            try
            {
                var version = new DatabaseManager().LocalVersion;
                return version.Major == 0 && version.Minor == 0 ? "not installed" : version.ToString(2);
            }
            catch { return "not installed"; }
        }

        // The release number of the installed 4.x framework, which Environment.Version does not tell.
        private static string FrameworkVersion()
        {
            try
            {
                var release = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full", "Release", null) as int?;
                if (!release.HasValue) return "4.7.2 or newer";
                if (release >= 533320) return "4.8.1";
                if (release >= 528040) return "4.8";
                if (release >= 461808) return "4.7.2";
                if (release >= 461308) return "4.7.1";
                if (release >= 460798) return "4.7";
                return "4.6";
            }
            catch { return Unknown; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tips.Dispose();
            base.Dispose(disposing);
        }
    }
}
