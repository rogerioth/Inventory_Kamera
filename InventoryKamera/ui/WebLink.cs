using System;
using System.Diagnostics;
using System.Windows.Forms;

namespace InventoryKamera.ui
{
    /// <summary>The places the windows send the reader to, and the way to open them.</summary>
    internal static class WebLink
    {
        public const string Project = "https://github.com/rogerioth/Inventory_Kamera/";
        public const string Releases = "https://github.com/rogerioth/Inventory_Kamera/releases/latest";
        public const string Issues = "https://github.com/rogerioth/Inventory_Kamera/issues";
        public const string NewIssue = "https://github.com/rogerioth/Inventory_Kamera/issues/new/choose";
        public const string Documentation = "https://github.com/rogerioth/Inventory_Kamera/tree/master/docs";
        public const string QuickStart = "https://github.com/rogerioth/Inventory_Kamera#quick-start";
        public const string License = "https://github.com/rogerioth/Inventory_Kamera/blob/master/LICENSE";

        private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

        public static void Open(IWin32Window owner, string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Could not open {0}", url);
                MessageBox.Show(owner, "The link could not be opened:\n" + url + "\n\n" + ex.Message,
                    "Inventory Kamera", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
