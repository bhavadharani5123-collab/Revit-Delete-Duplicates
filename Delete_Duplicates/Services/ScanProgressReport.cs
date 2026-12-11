using Delete_Duplicates.Models;

namespace Delete_Duplicates.Services
{
    /// <summary>
    /// Immutable progress snapshot reported from the scanner to the UI.
    /// </summary>
    public sealed class ScanProgressReport
    {
        public int        Scanned { get; }
        public int        Total   { get; }
        public LogMessage? Message { get; }

        public ScanProgressReport(int scanned, int total, LogMessage? message = null)
        {
            Scanned = scanned;
            Total   = total;
            Message = message;
        }
    }
}
