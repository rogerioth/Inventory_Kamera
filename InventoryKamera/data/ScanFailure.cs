using System;

namespace InventoryKamera
{
    /// <summary>
    /// A part of the scan that failed. Its items are missing from the export, which the end of
    /// the scan and the Scan Results window say.
    /// </summary>
    public sealed class ScanFailure
    {
        public ScanFailure(string part, string reason)
        {
            Part = part;
            Reason = reason;
        }

        /// <summary>The part, named as the Scan Results window names its group.</summary>
        public string Part { get; }

        /// <summary>Why it failed, as the log says it.</summary>
        public string Reason { get; }

        public override string ToString()
        {
            return Part + ": " + Reason;
        }
    }
}
