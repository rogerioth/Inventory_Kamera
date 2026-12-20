using System;
using System.Drawing;

namespace InventoryKamera.ui
{
    /// <summary>
    /// Converts the 96-dpi pixels the windows are laid out in to screen pixels. Windows
    /// built in code do not go through the designer's scaling, so they scale their own
    /// measurements with this.
    /// </summary>
    internal static class UiScale
    {
        public static float Factor { get; } = Measure();

        public static int Px(int value)
        {
            return (int)Math.Round(value * Factor);
        }

        public static float Px(float value)
        {
            return value * Factor;
        }

        private static float Measure()
        {
            try
            {
                // The screen's dots per inch, which is the system one for this DPI-aware process.
                using (var graphics = Graphics.FromHwnd(IntPtr.Zero))
                    return graphics.DpiX > 0 ? graphics.DpiX / 96F : 1F;
            }
            catch
            {
                return 1F;
            }
        }
    }
}
