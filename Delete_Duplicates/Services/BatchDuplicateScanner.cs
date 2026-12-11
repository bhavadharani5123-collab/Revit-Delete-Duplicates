using Autodesk.Revit.DB;
using Delete_Duplicates.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Delete_Duplicates.Services
{
    /// <summary>
    /// Implements high-performance two-stage duplicate detection.
    ///
    /// Staged Pipeline:
    ///   Stage 1: Multi-category Filter & Collection
    ///   Stage 2: O(1) in-memory Spatial + Type Hash Bucketing (lightweight metadata)
    ///   Stage 3: Candidate Verification (exact geometry, arc midpoints/sweep, lines, solids)
    ///            Only candidate buckets with 2+ elements undergo exact geometry comparison.
    ///
    /// Rules:
    ///   - Same category + same type + compatible location + equivalent geometry → DUPLICATE
    ///   - Same insertion XYZ but different curve/arc geometry → NOT DUPLICATE
    ///   - Geometry unavailable / incomplete → FALSE (never assume duplicate)
    ///   - KeepId is deterministic (lowest ElementId) and never placed in delete list
    ///   - Single representative KeepId per duplicate group (no transitive chains)
    /// </summary>
    public sealed class BatchDuplicateScanner : IScanStrategy
    {
        private readonly IElementCollector _collector;
        private readonly ISignatureBuilder _signatureBuilder;
        private readonly IPairBuilder _builder;
        private double _toleranceFt = 1.0 / 304.8; // 1 mm default

        public BatchDuplicateScanner(
            IElementCollector collector,
            ISignatureBuilder signatureBuilder,
            IPairBuilder builder)
        {
            _collector = collector ?? throw new ArgumentNullException(nameof(collector));
            _signatureBuilder = signatureBuilder ?? throw new ArgumentNullException(nameof(signatureBuilder));
            _builder = builder ?? throw new ArgumentNullException(nameof(builder));
        }

        public void SetTolerance(ToleranceMode mode)
        {
            _toleranceFt = mode switch
            {
                ToleranceMode.Strict  => 0.0,
                ToleranceMode.Default => 1.0 / 304.8,  // 1 mm
                ToleranceMode.Loose   => 5.0 / 304.8,  // 5 mm
                _                     => 1.0 / 304.8
            };
        }

        public void SetTolerance(double toleranceInFeet)
        {
            _toleranceFt = Math.Max(toleranceInFeet, 1e-5);
        }

        public List<DuplicatePair> Scan(
            IEnumerable<ElementId> categoryIds,
            ScanScope scope,
            IProgress<ScanProgressReport>? progress,
            CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return new List<DuplicatePair>();

            GeometrySignatureBuilder.ClearCache();

            var elements = _collector.Collect(categoryIds, scope);
            int total = elements.Count;
            Report(progress, 0, total, "Category filtering completed", LogMessageType.Info, isMilestone: true);
            Report(progress, 0, total, $"{total:N0} elements collected", LogMessageType.Info, isMilestone: true);

            return ScanElements(elements, total, progress, ct);
        }

        public List<DuplicatePair> Scan(
            IEnumerable<string> categories,
            ScanScope scope,
            IProgress<ScanProgressReport>? progress,
            CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return new List<DuplicatePair>();

            GeometrySignatureBuilder.ClearCache();

            var elements = _collector.Collect(categories, scope);
            int total = elements.Count;
            Report(progress, 0, total, "Category filtering completed", LogMessageType.Info, isMilestone: true);
            Report(progress, 0, total, $"{total:N0} elements collected", LogMessageType.Info, isMilestone: true);

            return ScanElements(elements, total, progress, ct);
        }

        private List<DuplicatePair> ScanElements(
            IReadOnlyList<Element> elements,
            int total,
            IProgress<ScanProgressReport>? progress,
            CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return new List<DuplicatePair>();

            // -----------------------------------------------------------------
            // Stage 1 & 2 – Ultra-fast O(1) spatial bucketing in a single pass
            // -----------------------------------------------------------------
            var buckets = new Dictionary<string, List<ElementSnapshot>>(capacity: elements.Count);
            for (int idx = 0; idx < elements.Count; idx++)
            {
                if (ct.IsCancellationRequested) return new List<DuplicatePair>();

                var element = elements[idx];
                var snap = ElementSnapshot.FromElement(element, _toleranceFt);
                string key = snap.BuildKey();
                if (!buckets.TryGetValue(key, out var bucket))
                {
                    bucket = new List<ElementSnapshot>(2);
                    buckets[key] = bucket;
                }
                bucket.Add(snap);

                if ((idx + 1) % 1000 == 0)
                {
                    Report(progress, idx + 1, total, $"Indexed {idx + 1:N0}/{total:N0} elements…", LogMessageType.Info);
                }
            }

            var candidateBuckets = buckets.Values.Where(b => b.Count >= 2).ToList();
            Report(progress, total, total, "Spatial indexing completed", LogMessageType.Info, isMilestone: true);
            Report(progress, total, total, "Candidate validation started", LogMessageType.Info, isMilestone: true);

            if (ct.IsCancellationRequested) return new List<DuplicatePair>();

            // -----------------------------------------------------------------
            // Stage 3 – Exact candidate validation
            // -----------------------------------------------------------------
            var globallyAssignedDeleteIds = new HashSet<long>();
            var globallyAssignedKeepIds   = new HashSet<long>();
            var seenPairs                 = new HashSet<string>();
            var results                   = new List<DuplicatePair>();
            int processed = 0;

            foreach (var bucket in candidateBuckets)
            {
                if (ct.IsCancellationRequested) return results;

                // Order snapshots by Element Id for deterministic original element (Lowest ID = KEEP)
                var ordered = bucket
                    .OrderBy(s => s.ElementReference.Id.GetIdValue())
                    .ToList();

                for (int i = 0; i < ordered.Count; i++)
                {
                    var origSnap = ordered[i];
                    long origId = origSnap.ElementReference.Id.GetIdValue();

                    // An element that is already assigned as DELETE can NEVER be a KEEP element
                    if (globallyAssignedDeleteIds.Contains(origId)) continue;

                    for (int j = i + 1; j < ordered.Count; j++)
                    {
                        var dupSnap = ordered[j];
                        long dupId = dupSnap.ElementReference.Id.GetIdValue();

                        // If already assigned as DELETE, skip
                        if (globallyAssignedDeleteIds.Contains(dupId)) continue;
                        if (origId == dupId) continue;

                        string pairKey = $"{origId}_{dupId}";
                        if (seenPairs.Contains(pairKey)) continue;

                        if (IsTrueDuplicate(origSnap.ElementReference, dupSnap.ElementReference, out bool reversed, out string _))
                        {
                            var pair = _builder.Build(origSnap.ElementReference, dupSnap.ElementReference,
                                bucket[0].CategoryName, reversed);

                            results.Add(pair);
                            seenPairs.Add(pairKey);
                            globallyAssignedDeleteIds.Add(dupId);
                            globallyAssignedKeepIds.Add(origId);
                        }
                    }
                }

                processed++;
                if (processed % 100 == 0 || processed == candidateBuckets.Count)
                {
                    Report(progress, total, total,
                        $"Verified {processed}/{candidateBuckets.Count} groups – {results.Count} duplicates found…",
                        LogMessageType.Info);
                }
            }

            Report(progress, total, total, "Geometry validation completed", LogMessageType.Info, isMilestone: true);
            Report(progress, total, total, $"{results.Count:N0} duplicate pairs found", LogMessageType.Info, isMilestone: true);

            return results;
        }

        /// <summary>
        /// Exact duplicate decision using GeometryDuplicateValidator.
        /// </summary>
        private bool IsTrueDuplicate(
            Element a,
            Element b,
            out bool reversedDirection,
            out string mismatchReason)
        {
            reversedDirection = false;
            mismatchReason = string.Empty;

            if (a == null || b == null)
            {
                mismatchReason = "One or both elements are null";
                return false;
            }

            if (a.Id.GetIdValue() == b.Id.GetIdValue())
            {
                mismatchReason = "Self comparison (identical ElementId)";
                return false;
            }

            // Curve endpoints check for Ducts, Pipes, Conduits, Cable Trays
            if (a.Location is LocationCurve lc1 && b.Location is LocationCurve lc2)
            {
                if (lc1.Curve == null || lc2.Curve == null)
                {
                    mismatchReason = "Null LocationCurve";
                    return false;
                }

                var s1 = lc1.Curve.GetEndPoint(0);
                var e1 = lc1.Curve.GetEndPoint(1);
                var s2 = lc2.Curve.GetEndPoint(0);
                var e2 = lc2.Curve.GetEndPoint(1);

                double tol = _toleranceFt;
                bool sameDir    = s1.DistanceTo(s2) <= tol && e1.DistanceTo(e2) <= tol;
                bool reverseDir = s1.DistanceTo(e2) <= tol && e1.DistanceTo(s2) <= tol;

                if (!sameDir && !reverseDir)
                {
                    mismatchReason = "Curve endpoints do not match within tolerance";
                    return false;
                }

                reversedDirection = reverseDir;
            }

            // Delegate full 3D geometry validation to GeometryDuplicateValidator
            return GeometryDuplicateValidator.AreDuplicates(a, b, a.Document, out mismatchReason);
        }

        private static void Report(
            IProgress<ScanProgressReport>? progress,
            int scanned,
            int total,
            string message,
            LogMessageType type,
            bool isMilestone = false)
        {
            string timestamp = DateTime.Now.ToString("HH:mm:ss.fff");
            string text;
            if (isMilestone)
            {
                text = $"[{timestamp}] {message}";
            }
            else
            {
                string symbol = type switch
                {
                    LogMessageType.Success => "✓",
                    LogMessageType.Warning => "[WARN]",
                    _                      => "→"
                };
                text = $"[{timestamp}] {symbol} {message}";
            }

            progress?.Report(new ScanProgressReport(
                scanned,
                total,
                new LogMessage { Text = text, Type = type }
            ));
        }
    }
}
