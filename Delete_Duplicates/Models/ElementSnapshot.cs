using Autodesk.Revit.DB;
using Delete_Duplicates.Services;
using System;

namespace Delete_Duplicates.Models
{
    /// <summary>
    /// Lightweight snapshot of a Revit element used for duplicate detection without further API calls.
    /// CategoryName uses the ACTUAL Revit category name — never a renamed or merged alias.
    /// </summary>
    public class ElementSnapshot
    {
        private static readonly SpatialSignatureBuilder _signer = new();

        public Element ElementReference { get; private set; }

        /// <summary>
        /// The actual Revit category name (e.g. "Lighting Fixtures", "Mechanical Equipment").
        /// Used directly for DuplicatePair.Category — never renamed or merged.
        /// </summary>
        public string CategoryName { get; private set; }
        public double Tolerance { get; private set; }

        private ElementSnapshot(Element element, string categoryName, double tolerance)
        {
            ElementReference = element;
            CategoryName = categoryName;
            Tolerance = tolerance;
        }

        public static ElementSnapshot FromElement(Element element, double defaultTolerance)
        {
            if (element == null) throw new ArgumentNullException(nameof(element));

            // FIX 1: Use the actual Revit category name — never rename or merge categories.
            // "Mechanical Equipment" stays "Mechanical Equipment", not "Equipment".
            // "Pipe Fittings" stays "Pipe Fittings", not "Pipe Fitting".
            // This is the single source of truth for category identity in the scanner.
            string catName = element.Category?.Name ?? "Other";
            return new ElementSnapshot(element, catName, defaultTolerance);
        }

        /// <summary>
        /// Generates a deterministic key for grouping potential duplicates.
        /// Uses the comprehensive SpatialSignatureBuilder supporting points, curves, insulations,
        /// orientations, and arc geometry (to differentiate upper/lower arc segments).
        /// </summary>
        public string BuildKey()
        {
            try
            {
                string? spatialKey = _signer.BuildKey(ElementReference, Tolerance);
                if (!string.IsNullOrEmpty(spatialKey))
                {
                    return $"{CategoryName}_{spatialKey}";
                }
            }
            catch { }

            return $"{CategoryName}_Id_{ElementReference.Id.GetIdValue()}";
        }
    }
}
