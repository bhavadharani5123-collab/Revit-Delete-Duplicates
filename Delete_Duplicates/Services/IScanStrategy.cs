using Autodesk.Revit.DB;
using Delete_Duplicates.Models;
using System;
using System.Collections.Generic;
using System.Threading;

namespace Delete_Duplicates.Services
{
    /// <summary>
    /// IScanStrategy — Open/Closed Principle.
    /// New scan algorithms (GPU, cloud, etc.) can be added without
    /// modifying the ViewModel or any existing strategy.
    /// </summary>
    public interface IScanStrategy
    {
        /// <summary>Sets the coordinate tolerance used for duplicate detection.</summary>
        void SetTolerance(ToleranceMode mode);
        void SetTolerance(double toleranceFeet);

        /// <summary>Runs the scan using native Revit ElementIds for selected categories.</summary>
        List<DuplicatePair> Scan(
            IEnumerable<ElementId>       categoryIds,
            ScanScope                    scope,
            IProgress<ScanProgressReport>? progress,
            CancellationToken            ct);

        /// <summary>Runs the scan and returns all found duplicate pairs.</summary>
        List<DuplicatePair> Scan(
            IEnumerable<string>          categories,
            ScanScope                    scope,
            IProgress<ScanProgressReport>? progress,
            CancellationToken            ct);
    }
}
