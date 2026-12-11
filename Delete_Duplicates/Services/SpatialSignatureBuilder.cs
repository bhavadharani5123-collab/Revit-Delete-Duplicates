using Autodesk.Revit.DB;
using System;

namespace Delete_Duplicates.Services
{
    /// <summary>
    /// Ultra-fast spatial hashing service. Generates a stable bucket key for grouping duplicate candidates.
    /// Operates in pure O(1) microsecond time per element using only lightweight metadata (Category, Type, Location, Rotation).
    /// CRITICAL PERFORMANCE RULE: Never calls get_Geometry() or extracts heavy geometry during key building.
    /// Full geometry validation is deferred exclusively to candidate pairs in Stage 2.
    /// </summary>
    public sealed class SpatialSignatureBuilder : ISignatureBuilder
    {
        public string? BuildKey(Element element, double toleranceFt)
        {
            if (element == null) return null;

            long catId = element.Category?.Id.GetIdValue() ?? 0;
            long typeId = element.GetTypeId().GetIdValue();
            double grid = Math.Max(toleranceFt, 0.00328); // ~1mm grid for stable bucket grouping

            // 1. Insulation Elements (Duct / Pipe Insulation)
            if (element is InsulationLiningBase insulation)
            {
                ElementId hostId = insulation.HostElementId;
                if (hostId != null && hostId != ElementId.InvalidElementId)
                {
                    Element host = element.Document.GetElement(hostId);
                    if (host != null)
                    {
                        string? hostKey = BuildKey(host, toleranceFt);
                        if (hostKey != null)
                        {
                            return $"INS_{catId}_{typeId}_{hostKey}";
                        }
                    }
                }
            }

            // 2. Curve-Based Elements (Ducts, Pipes, Cable Trays, Conduits)
            if (element.Location is LocationCurve lc && lc.Curve != null)
            {
                var sPt = lc.Curve.GetEndPoint(0);
                var ePt = lc.Curve.GetEndPoint(1);
                var mPt = lc.Curve.Evaluate(0.5, true);

                var (sx, sy, sz) = Snap(sPt, grid);
                var (ex, ey, ez) = Snap(ePt, grid);
                var (mx, my, mz) = Snap(mPt, grid);

                // Sort endpoints so direction does not affect bucket key
                bool flip = (sx > ex) || (sx == ex && sy > ey) || (sx == ex && sy == ey && sz > ez);

                return flip
                    ? $"C_{catId}_{typeId}_{ex}_{ey}_{ez}_{sx}_{sy}_{sz}_{mx}_{my}_{mz}"
                    : $"C_{catId}_{typeId}_{sx}_{sy}_{sz}_{ex}_{ey}_{ez}_{mx}_{my}_{mz}";
            }

            // 3. Point-Based Elements (Family Instances, Equipment, Fixtures, Fittings)
            if (element.Location is LocationPoint lp)
            {
                XYZ pt = GetFastOrigin(element, lp.Point);
                var (px, py, pz) = Snap(pt, grid);
                return $"P_{catId}_{typeId}_{px}_{py}_{pz}";
            }

            return null;
        }

        private static XYZ GetFastOrigin(Element element, XYZ fallbackPoint)
        {
            if (element is FamilyInstance fi)
            {
                try
                {
                    var transform = fi.GetTransform();
                    if (transform != null && transform.Origin != null)
                    {
                        return transform.Origin;
                    }
                }
                catch { }
            }
            return fallbackPoint;
        }

        private static (long x, long y, long z) Snap(XYZ pt, double grid)
        {
            return (
                (long)Math.Round(pt.X / grid),
                (long)Math.Round(pt.Y / grid),
                (long)Math.Round(pt.Z / grid)
            );
        }
    }
}
