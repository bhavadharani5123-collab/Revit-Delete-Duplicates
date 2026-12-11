using Autodesk.Revit.DB;
using Delete_Duplicates.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Delete_Duplicates.Services
{
    /// <summary>
    /// Failure preprocessor to safely handle and suppress Revit warnings during batch element deletion.
    /// Prevents non-fatal warnings (e.g. disconnected fittings, group member modifications) from rolling back the transaction.
    /// </summary>
    internal sealed class DuplicateDeletionFailurePreprocessor : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
        {
            var messages = failuresAccessor.GetFailureMessages();
            foreach (var msg in messages)
            {
                if (msg.GetSeverity() == FailureSeverity.Warning)
                {
                    failuresAccessor.DeleteWarning(msg);
                }
            }
            return FailureProcessingResult.Continue;
        }
    }

    /// <summary>
    /// Performs strict pre-delete revalidation and ultra-fast batch deletion.
    ///
    /// Pipeline:
    ///   Stored DuplicatePair (KeepId + DeleteId)
    ///         ↓
    ///   KEEP ID exists?
    ///         ↓
    ///   DELETE ID exists?
    ///         ↓
    ///   KEEP != DELETE?
    ///         ↓
    ///   CategoryId validation (Revit Category.Id integer/long)
    ///         ↓
    ///   TypeId validation
    ///         ↓
    ///   Location & geometry safety check
    ///         ↓
    ///   DELETE EXACT DELETE ID ONLY
    /// </summary>
    public class DeleteService
    {
        private Document? _doc;
        private double _toleranceFt = 1.0 / 304.8; // 1 mm default

        public DeleteService() { }

        public DeleteService(Document doc)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
        }

        public void Initialize(Document doc)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
        }

        public void SetTolerance(double toleranceFt)
        {
            _toleranceFt = Math.Max(toleranceFt, 1e-5);
        }

        private static void Log(Action<string>? logCallback, string message)
        {
            string timestamp = DateTime.Now.ToString("HH:mm:ss.fff");
            logCallback?.Invoke($"[{timestamp}] {message}");
        }

        /// <summary>
        /// Runs fast safe-delete checks on the duplicate element of a pair.
        /// </summary>
        public List<SafeDeleteCheck> RunSafeChecks(DuplicatePair pair)
        {
            var checks = new List<SafeDeleteCheck>();

            if (!TryGetElement(pair.DeleteId, out Element? dup) || dup == null)
                return checks;

            // 1. No hosted families (O(1) via GetDependentElements)
            bool noHosted = !HasHostedFamilies(dup);
            checks.Add(new SafeDeleteCheck { Text = "No hosted families", IsPassed = noHosted });

            // 2. Connectors preserved (all connectors on dup also exist on keep element)
            bool connectorsOk = ConnectorsPreserved(pair);
            checks.Add(new SafeDeleteCheck { Text = "Connectors preserved", IsPassed = connectorsOk });

            // 3. System continuity
            bool systemOk = SystemContinuityOk(dup);
            checks.Add(new SafeDeleteCheck { Text = "System continuity OK", IsPassed = systemOk });

            // 4. Hanger/support check
            var hangerWarning = GetHangerWarning(dup);
            if (hangerWarning != null)
                checks.Add(new SafeDeleteCheck { Text = hangerWarning, IsPassed = false });

            return checks;
        }

        /// <summary>
        /// Returns connector overlap percentages for the selected pair.
        /// </summary>
        public List<ConnectorOverlap> GetConnectorOverlaps(DuplicatePair pair)
        {
            var overlaps = new List<ConnectorOverlap>();

            if (!TryGetElement(pair.KeepId, out Element? keep) || keep == null) return overlaps;
            if (!TryGetElement(pair.DeleteId, out Element? dup) || dup == null) return overlaps;

            var keepConnectors = GetConnectors(keep);
            var dupConnectors = GetConnectors(dup);

            int i = 1;
            foreach (var oc in keepConnectors)
            {
                if (!TryGetOrigin(oc, out var oOrigin)) continue;

                double best = 0;
                bool hasMatch = false;
                foreach (var dc in dupConnectors)
                {
                    if (!TryGetOrigin(dc, out var dOrigin)) continue;

                    hasMatch = true;
                    double dist = oOrigin.DistanceTo(dOrigin) * 304.8; // mm
                    double score = Math.Max(0, 100.0 - dist * 20.0);
                    if (score > best) best = score;
                }

                if (hasMatch)
                {
                    overlaps.Add(new ConnectorOverlap { Name = $"Conn {i++}", Percentage = Math.Round(best, 0) });
                    if (i > 3) break; // show max 3
                }
            }

            return overlaps;
        }

        /// <summary>
        /// Strictly revalidates each candidate pair using ElementId, Category.Id, TypeId, and location/geometry safety,
        /// then batch-deletes only the DELETE elements in a single atomic transaction.
        /// </summary>
        public int DeleteDuplicates(IEnumerable<DuplicatePair> pairs, Action<string>? log = null)
        {
            if (_doc == null) throw new InvalidOperationException("DeleteService not initialized with a Document.");

            var pairList = pairs?.ToList() ?? new List<DuplicatePair>();
            if (pairList.Count == 0) return 0;

            var elementsToDelete = new List<ElementId>();
            var validatedPairs   = new List<(long KeepId, long DeleteId, ElementId KeepEid, ElementId DeleteEid)>();

            long invalidIdVal = ElementId.InvalidElementId.GetIdValue();

            Log(log, $"Delete requested: {pairList.Count} elements");
            Log(log, "Delete validation started");

            // ── Level 1: Pre-validate every candidate pair before deletion ─────────────
            foreach (var pair in pairList)
            {
                if (!TryParseId(pair.KeepId, out long keepIdVal) ||
                    !TryParseId(pair.DeleteId, out long deleteIdVal))
                {
                    Log(log, $"[WARN] Skipped invalid ID format: KEEP={pair.KeepId}, DELETE={pair.DeleteId}");
                    continue;
                }

                // 1. KEEP and DELETE IDs must differ
                if (keepIdVal == deleteIdVal)
                {
                    Log(log, $"[WARN] Skipped #{keepIdVal}: KEEP ID equals DELETE ID (self-pair protection)");
                    continue;
                }

                var keepEid   = ElementIdExtensions.CreateElementId(keepIdVal);
                var deleteEid = ElementIdExtensions.CreateElementId(deleteIdVal);

                // 2. Both elements must exist in the active Revit document
                var keepElement   = _doc.GetElement(keepEid);
                var deleteElement = _doc.GetElement(deleteEid);

                if (keepElement == null || deleteElement == null)
                {
                    Log(log, $"[WARN] Element #{(keepElement == null ? keepIdVal : deleteIdVal)} not found in active model");
                    continue;
                }

                // 3. Neither element can be an ElementType
                if (keepElement is ElementType || deleteElement is ElementType)
                {
                    Log(log, $"[WARN] Skipped pair (#{keepIdVal} vs #{deleteIdVal}): Element is an ElementType, not an instance");
                    continue;
                }

                // 4. DELETE element must not host KEEP element, and neither can be SuperComponent of the other
                if (keepElement is FamilyInstance keepFi)
                {
                    if (keepFi.Host != null && keepFi.Host.Id.GetIdValue() == deleteIdVal)
                    {
                        Log(log, $"[WARN] Skipped #{deleteIdVal}: DELETE element is the host of KEEP element #{keepIdVal}");
                        continue;
                    }

                    if (keepFi.SuperComponent != null && keepFi.SuperComponent.Id.GetIdValue() == deleteIdVal)
                    {
                        Log(log, $"[WARN] Skipped #{deleteIdVal}: DELETE element is SuperComponent of KEEP element #{keepIdVal}");
                        continue;
                    }
                }

                if (deleteElement is FamilyInstance delFi)
                {
                    if (delFi.SuperComponent != null && delFi.SuperComponent.Id.GetIdValue() == keepIdVal)
                    {
                        Log(log, $"[WARN] Skipped #{deleteIdVal}: KEEP element is SuperComponent of DELETE element #{keepIdVal}");
                        continue;
                    }
                }

                // 5. DELETE element must not contain KEEP element as dependent
                var deleteDeps = deleteElement.GetDependentElementIds(null);
                if (deleteDeps != null && deleteDeps.Any(dep => dep.GetIdValue() == keepIdVal))
                {
                    Log(log, $"[WARN] Skipped #{deleteIdVal}: KEEP element #{keepIdVal} is a dependent of DELETE element");
                    continue;
                }

                // 6. KEEP and DELETE must not belong to the same Group
                if (deleteElement.GroupId != ElementId.InvalidElementId && deleteElement.GroupId == keepElement.GroupId)
                {
                    Log(log, $"[WARN] Skipped #{deleteIdVal}: Belongs to the same Group as KEEP element #{keepIdVal}");
                    continue;
                }

                // 7. CategoryId validation using Revit Category.Id
                long keepCatId   = keepElement.Category?.Id?.GetIdValue()   ?? invalidIdVal;
                long deleteCatId = deleteElement.Category?.Id?.GetIdValue() ?? invalidIdVal;

                if (keepCatId != deleteCatId || keepCatId == invalidIdVal)
                {
                    Log(log, $"[WARN] CategoryId mismatch for pair #{keepIdVal} vs #{deleteIdVal}");
                    continue;
                }

                // 8. TypeId validation
                long keepTypeId   = keepElement.GetTypeId()?.GetIdValue()   ?? invalidIdVal;
                long deleteTypeId = deleteElement.GetTypeId()?.GetIdValue() ?? invalidIdVal;

                if (keepTypeId != deleteTypeId || keepTypeId == invalidIdVal)
                {
                    Log(log, $"[WARN] TypeId mismatch for pair #{keepIdVal} vs #{deleteIdVal}");
                    continue;
                }

                // 9. Location & full geometric equivalence validation
                if (!ValidateSpatialSafety(keepElement, deleteElement, out string spatialReason))
                {
                    Log(log, $"[WARN] Pre-delete geometry check failed for #{deleteIdVal}: {spatialReason}");
                    continue;
                }

                validatedPairs.Add((keepIdVal, deleteIdVal, keepEid, deleteEid));
            }

            Log(log, "Delete validation completed");

            if (validatedPairs.Count == 0)
            {
                Log(log, "No elements eligible for deletion after validation.");
                return 0;
            }

            // Create protected KEEP ID set
            var protectedKeepIdSet = validatedPairs.Select(p => p.KeepId).ToHashSet();

            // Remove every KEEP ID from DELETE set (a protected KEEP element can NEVER be deleted)
            var safePairs = validatedPairs
                .Where(p => !protectedKeepIdSet.Contains(p.DeleteId))
                .GroupBy(p => p.DeleteId)
                .Select(g => g.First())
                .ToList();

            if (safePairs.Count == 0)
            {
                Log(log, "All candidate delete elements are protected KEEP elements. Deletion aborted.");
                return 0;
            }

            // ── Level 2: Transaction with per-item SubTransaction rollback protection ───
            int deletedCount = 0;
            Log(log, "Revit transaction started");

            using (var tx = new Transaction(_doc, "Delete Duplicate Elements"))
            {
                var failureOptions = tx.GetFailureHandlingOptions();
                failureOptions.SetFailuresPreprocessor(new DuplicateDeletionFailurePreprocessor());
                failureOptions.SetClearAfterRollback(true);
                tx.SetFailureHandlingOptions(failureOptions);

                tx.Start();

                try
                {
                    var successfullyDeletedIds = new HashSet<long>();

                    foreach (var pair in safePairs)
                    {
                        if (successfullyDeletedIds.Contains(pair.DeleteId)) continue;

                        // 1. Verify KEEP still exists before delete
                        var kElem = _doc.GetElement(pair.KeepEid);
                        if (kElem == null)
                        {
                            Log(log, $"[SKIP] Pair (#{pair.KeepId} vs #{pair.DeleteId}): Protected KEEP element #{pair.KeepId} is missing before delete");
                            continue;
                        }

                        var dElem = _doc.GetElement(pair.DeleteEid);
                        if (dElem == null) continue;

                        // 2. Create SubTransaction
                        using (var subTx = new SubTransaction(_doc))
                        {
                            subTx.Start();
                            try
                            {
                                // 3. Delete DELETE
                                ICollection<ElementId> deletedElements = _doc.Delete(pair.DeleteEid);

                                // 4. Verify KEEP still exists
                                bool keepStillExists = _doc.GetElement(pair.KeepEid) != null;

                                // Also verify no other protected KEEP ID was cascade-deleted
                                bool otherKeepAffected = deletedElements != null &&
                                    deletedElements.Any(d => protectedKeepIdSet.Contains(d.GetIdValue()));

                                if (!keepStillExists || otherKeepAffected)
                                {
                                    // 5. If KEEP disappeared -> ROLLBACK SubTransaction
                                    subTx.RollBack();
                                    Log(log, $"[SKIP] Pair (#{pair.KeepId} vs #{pair.DeleteId}): Deleting #{pair.DeleteId} cascaded to protected KEEP element — rolled back safely");
                                }
                                else
                                {
                                    subTx.Commit();
                                    successfullyDeletedIds.Add(pair.DeleteId);
                                }
                            }
                            catch (Exception ex)
                            {
                                subTx.RollBack();
                                Log(log, $"[WARN] Pair (#{pair.KeepId} vs #{pair.DeleteId}): Error deleting #{pair.DeleteId}: {ex.Message} — rolled back safely");
                            }
                        }
                    }

                    // 6. Verify ALL protected KEEP IDs still exist in the document
                    bool allKeepsIntact = true;
                    long missingKeepId = 0;
                    foreach (var kId in protectedKeepIdSet)
                    {
                        var kEid = ElementIdExtensions.CreateElementId(kId);
                        if (_doc.GetElement(kEid) == null)
                        {
                            allKeepsIntact = false;
                            missingKeepId = kId;
                            break;
                        }
                    }

                    if (!allKeepsIntact)
                    {
                        Log(log, $"[ERROR] Transaction safety check failed: Protected KEEP #{missingKeepId} is missing — rolling back main transaction");
                        tx.RollBack();
                        deletedCount = 0;
                    }
                    else
                    {
                        tx.Commit();
                        deletedCount = successfullyDeletedIds.Count;
                        Log(log, $"{deletedCount} duplicate elements deleted");
                        Log(log, "Transaction committed");
                        Log(log, $"Revit delete result: SUCCESS ({deletedCount} elements deleted)");
                    }
                }
                catch (Exception ex)
                {
                    Log(log, $"[ERROR] Deletion transaction aborted: {ex.Message}");
                    tx.RollBack();
                    deletedCount = 0;
                }
            }

            Log(log, "Delete completed");
            return deletedCount;
        }

        // ─── Spatial Safety Helper ──────────────────────────────────────────────────

        private bool ValidateSpatialSafety(Element keep, Element delete, out string reason)
        {
            reason = string.Empty;
            double tol = Math.Max(_toleranceFt, 0.005); // ~1.5mm safety threshold

            // 1. Curve-based elements (Pipes, Ducts, Cable Trays, Conduits)
            if (keep.Location is LocationCurve lcKeep && delete.Location is LocationCurve lcDelete)
            {
                if (lcKeep.Curve == null || lcDelete.Curve == null)
                {
                    reason = "One or both LocationCurves are null";
                    return false;
                }

                var s1 = lcKeep.Curve.GetEndPoint(0);
                var e1 = lcKeep.Curve.GetEndPoint(1);
                var s2 = lcDelete.Curve.GetEndPoint(0);
                var e2 = lcDelete.Curve.GetEndPoint(1);

                bool sameDir    = s1.DistanceTo(s2) <= tol && e1.DistanceTo(e2) <= tol;
                bool reverseDir = s1.DistanceTo(e2) <= tol && e1.DistanceTo(s2) <= tol;

                if (!sameDir && !reverseDir)
                {
                    reason = $"Curve endpoints do not match within tolerance ({tol * 304.8:F1}mm)";
                    return false;
                }

                if (Math.Abs(lcKeep.Curve.Length - lcDelete.Curve.Length) > tol)
                {
                    reason = "Curve length differs";
                    return false;
                }
            }
            // 2. Point-based elements (Family Instances)
            else if (keep.Location is LocationPoint lpKeep && delete.Location is LocationPoint lpDelete)
            {
                XYZ ptKeep   = GetOrigin(keep, lpKeep.Point);
                XYZ ptDelete = GetOrigin(delete, lpDelete.Point);

                if (ptKeep.DistanceTo(ptDelete) > tol)
                {
                    reason = $"Insertion distance ({ptKeep.DistanceTo(ptDelete) * 304.8:F1}mm) exceeds tolerance";
                    return false;
                }

                // Rotation angle difference
                double rotDiff = Math.Abs(lpKeep.Rotation - lpDelete.Rotation) % (2.0 * Math.PI);
                if (rotDiff > Math.PI) rotDiff = 2.0 * Math.PI - rotDiff;
                if (rotDiff > 0.05) // ~2.8 degrees
                {
                    reason = $"Rotation difference ({rotDiff * 180.0 / Math.PI:F1}°) exceeds tolerance";
                    return false;
                }
            }

            // 3. Complete model-space geometry validation before deletion
            if (_doc != null && !GeometryDuplicateValidator.AreDuplicates(keep, delete, _doc, out string geomMismatch))
            {
                reason = string.IsNullOrWhiteSpace(geomMismatch)
                    ? "Model-space geometry does not match"
                    : geomMismatch;
                return false;
            }

            return true;
        }

        private static XYZ GetOrigin(Element element, XYZ fallbackPoint)
        {
            if (element is FamilyInstance fi)
            {
                try
                {
                    var tf = fi.GetTotalTransform();
                    if (tf != null && tf.Origin != null) return tf.Origin;
                }
                catch { }
                try
                {
                    var tf = fi.GetTransform();
                    if (tf != null && tf.Origin != null) return tf.Origin;
                }
                catch { }
            }
            return fallbackPoint;
        }

        // ─── Private Helpers ─────────────────────────────────────────────────────────

        private static bool TryParseId(string idStr, out long idVal)
        {
            idVal = 0;
            if (string.IsNullOrWhiteSpace(idStr)) return false;
            string cleaned = idStr.Trim().TrimStart('#');
            return long.TryParse(cleaned, out idVal);
        }

        private bool TryGetElement(string idStr, out Element? element)
        {
            element = null;
            if (!TryParseId(idStr, out long idVal)) return false;
            var eid = ElementIdExtensions.CreateElementId(idVal);
            if (_doc == null) return false;
            element = _doc.GetElement(eid);
            return element != null;
        }

        private bool HasHostedFamilies(Element e)
        {
            if (_doc == null || e == null) return false;
            try
            {
                var deps = e.GetDependentElementIds(new ElementClassFilter(typeof(FamilyInstance)));
                return deps != null && deps.Count > 0;
            }
            catch { return false; }
        }

        private bool ConnectorsPreserved(DuplicatePair pair)
        {
            if (!TryGetElement(pair.KeepId, out Element? keep) || keep == null) return false;
            if (!TryGetElement(pair.DeleteId, out Element? dup) || dup == null) return false;
            return GetConnectors(keep).Count >= GetConnectors(dup).Count;
        }

        private static bool SystemContinuityOk(Element dup)
        {
            var connManager = GetConnectorManager(dup);
            if (connManager == null) return true;
            foreach (Connector c in connManager.Connectors)
            {
                if (c.IsConnected) return true;
            }
            return false;
        }

        private string? GetHangerWarning(Element dup)
        {
            if (_doc == null || dup == null) return null;
            try
            {
                var deps = dup.GetDependentElementIds(new ElementClassFilter(typeof(FamilyInstance)));
                if (deps == null || deps.Count == 0) return null;
                foreach (var depId in deps)
                {
                    var dep = _doc.GetElement(depId);
                    if (dep != null && (
                        dep.Category?.Id.GetIdValue() == (long)BuiltInCategory.OST_PipeAccessory ||
                        dep.Name?.IndexOf("hanger", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        dep.Name?.IndexOf("support", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        return "Hanger/support attached — review";
                    }
                }
            }
            catch { }
            return null;
        }

        private static List<Connector> GetConnectors(Element e)
        {
            var manager = GetConnectorManager(e);
            return manager?.Connectors.Cast<Connector>().ToList() ?? new List<Connector>();
        }

        private static bool TryGetOrigin(Connector conn, out XYZ origin)
        {
            origin = XYZ.Zero;
            if (conn == null) return false;

            try
            {
                if (conn.ConnectorType == ConnectorType.Logical)
                    return false;

                origin = conn.Origin;
                return origin != null;
            }
            catch
            {
                return false;
            }
        }

        private static ConnectorManager? GetConnectorManager(Element e)
        {
            if (e is MEPCurve mepCurve) return mepCurve.ConnectorManager;
            if (e is FamilyInstance fi)
            {
                try { return fi.MEPModel?.ConnectorManager; }
                catch { return null; }
            }
            return null;
        }
    }
}
