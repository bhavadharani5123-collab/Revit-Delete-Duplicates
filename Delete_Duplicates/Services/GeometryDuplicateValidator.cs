using Autodesk.Revit.DB;
using System;
using System.Globalization;

namespace Delete_Duplicates.Services
{
    /// <summary>
    /// Performs the final geometry and orientation validation that two Revit elements
    /// are genuinely geometrically equivalent.
    ///
    /// IMPORTANT:
    /// Same family/type/location is only a candidate.
    /// This validator decides whether they are actually duplicates.
    /// Conservative Safety Rule: If geometry cannot be extracted or is ambiguous, return FALSE.
    /// </summary>
    public static class GeometryDuplicateValidator
    {
        private const double PointToleranceFt = 1.0 / 304.8; // 1 mm
        private const double AngleToleranceRad = 0.01; // ~0.57°

        public static bool AreDuplicates(Element a, Element b, Document doc)
        {
            return AreDuplicates(a, b, doc, out _);
        }

        public static bool AreDuplicates(
            Element a,
            Element b,
            Document doc,
            out string mismatchReason)
        {
            mismatchReason = string.Empty;

            if (a == null || b == null)
            {
                mismatchReason = "One or both elements are null";
                return false;
            }

            if (a.Id.GetIdValue() == b.Id.GetIdValue())
            {
                mismatchReason = "Elements have identical ElementId (self-comparison)";
                return false;
            }

            // ------------------------------------------------------------
            // 1. Category must match
            // ------------------------------------------------------------
            if (a.Category?.Id.GetIdValue() != b.Category?.Id.GetIdValue())
            {
                mismatchReason = $"Category mismatch: {a.Category?.Name} vs {b.Category?.Name}";
                return false;
            }

            // ------------------------------------------------------------
            // 2. Family + Type must match
            // ------------------------------------------------------------
            if (a.GetTypeId().GetIdValue() != b.GetTypeId().GetIdValue())
            {
                mismatchReason = "TypeId mismatch";
                return false;
            }

            string typeA = GetTypeName(a);
            string typeB = GetTypeName(b);

            if (!string.Equals(typeA, typeB, StringComparison.OrdinalIgnoreCase))
            {
                mismatchReason = $"Type name mismatch: '{typeA}' vs '{typeB}'";
                return false;
            }

            // ------------------------------------------------------------
            // 3. Fast-Path for Curve-Based Elements (Ducts, Pipes, Cable Trays, Conduits)
            // ------------------------------------------------------------
            if (a.Location is LocationCurve lcA && b.Location is LocationCurve lcB)
            {
                if (lcA.Curve == null || lcB.Curve == null)
                {
                    mismatchReason = "Null LocationCurve";
                    return false;
                }

                var sA = lcA.Curve.GetEndPoint(0);
                var eA = lcA.Curve.GetEndPoint(1);
                var sB = lcB.Curve.GetEndPoint(0);
                var eB = lcB.Curve.GetEndPoint(1);

                double tol = PointToleranceFt;
                bool sameDir = sA.DistanceTo(sB) <= tol && eA.DistanceTo(eB) <= tol;
                bool revDir  = sA.DistanceTo(eB) <= tol && eA.DistanceTo(sB) <= tol;

                if (!sameDir && !revDir)
                {
                    mismatchReason = "Curve endpoints do not match within tolerance";
                    return false;
                }

                if (Math.Abs(lcA.Curve.Length - lcB.Curve.Length) > tol)
                {
                    mismatchReason = "Curve length differs";
                    return false;
                }

                // ── Straight line MEP elements: endpoint + type already uniquely determine duplicate ──
                // FamilyInstances (e.g. line-based fixtures, generic models) must NEVER bypass full geometry validation.
                if (lcA.Curve is Line && lcB.Curve is Line && !(a is FamilyInstance) && !(b is FamilyInstance))
                {
                    mismatchReason = string.Empty;
                    return true;
                }

                // ── Arc: full property comparison ─────────────────────────────────────────
                // Prevents upper-half / lower-half cove-light false-duplicate problem.
                if (lcA.Curve is Arc arcA && lcB.Curve is Arc arcB)
                {
                    // 1. Center
                    if (arcA.Center.DistanceTo(arcB.Center) > tol)
                    {
                        mismatchReason = "Arc centers differ";
                        return false;
                    }
                    // 2. Radius
                    if (Math.Abs(arcA.Radius - arcB.Radius) > tol)
                    {
                        mismatchReason = "Arc radius differs";
                        return false;
                    }
                    // 3. Endpoints comparison (allow direct: A.Start ≈ B.Start && A.End ≈ B.End OR reversed: A.Start ≈ B.End && A.End ≈ B.Start)
                    var sA_arc = arcA.GetEndPoint(0);
                    var eA_arc = arcA.GetEndPoint(1);
                    var sB_arc = arcB.GetEndPoint(0);
                    var eB_arc = arcB.GetEndPoint(1);

                    bool directEnd = sA_arc.DistanceTo(sB_arc) <= tol && eA_arc.DistanceTo(eB_arc) <= tol;
                    bool revEnd    = sA_arc.DistanceTo(eB_arc) <= tol && eA_arc.DistanceTo(sB_arc) <= tol;

                    if (!directEnd && !revEnd)
                    {
                        mismatchReason = "Arc endpoints differ";
                        return false;
                    }
                    // 4. Midpoint (distinguishes upper vs lower semicircle with same endpoints)
                    var midA = arcA.Evaluate(0.5, true);
                    var midB = arcB.Evaluate(0.5, true);
                    if (midA.DistanceTo(midB) > tol)
                    {
                        mismatchReason = "Arc midpoint differs (e.g. upper vs lower semicircle)";
                        return false;
                    }
                    // 5. Normal (plane of the arc)
                    XYZ? normA = SafeNormalizeXYZ(arcA.Normal);
                    XYZ? normB = SafeNormalizeXYZ(arcB.Normal);
                    if (normA != null && normB != null)
                    {
                        double normDist = normA.DistanceTo(normB);
                        double normOppDist = normA.DistanceTo(-normB);
                        if (normDist > 0.08 && normOppDist > 0.08)
                        {
                            mismatchReason = "Arc normal differs";
                            return false;
                        }
                    }
                    // 6. Length
                    if (Math.Abs(arcA.Length - arcB.Length) > tol)
                    {
                        mismatchReason = "Arc length differs";
                        return false;
                    }
                    // 7. Sweep angle
                    double sweepA = Math.Abs(arcA.GetEndParameter(1) - arcA.GetEndParameter(0));
                    double sweepB = Math.Abs(arcB.GetEndParameter(1) - arcB.GetEndParameter(0));
                    if (Math.Abs(sweepA - sweepB) > AngleToleranceRad)
                    {
                        mismatchReason = "Arc sweep angle differs";
                        return false;
                    }

                    mismatchReason = string.Empty;
                    return true;
                }

                // Other curve types (Ellipse, NurbSpline, etc.): fall through to geometry extraction
            }

            // ------------------------------------------------------------
            // 4. Insertion Location must match
            // ------------------------------------------------------------
            if (!SameLocation(a, b, out double locDist))
            {
                mismatchReason = $"Insertion point distance ({locDist * 304.8:F1}mm) exceeds tolerance";
                return false;
            }

            // ------------------------------------------------------------
            // 5. Orientation must match (Rotation, Facing, Hand, Mirrored)
            // ------------------------------------------------------------
            if (!SameOrientation(a, b, out string orientReason))
            {
                mismatchReason = orientReason;
                return false;
            }

            // ------------------------------------------------------------
            // 5.5 World-Space Bounding Box Check (Native Revit BBox)
            //     Catches upper vs lower semicircles, offsets, and different extents
            // ------------------------------------------------------------
            var bboxA = a.get_BoundingBox(null);
            var bboxB = b.get_BoundingBox(null);
            if (bboxA != null && bboxB != null)
            {
                XYZ centerA = (bboxA.Min + bboxA.Max) * 0.5;
                XYZ centerB = (bboxB.Min + bboxB.Max) * 0.5;
                if (centerA.DistanceTo(centerB) > PointToleranceFt)
                {
                    mismatchReason = $"World-space bounding box center differs ({centerA.DistanceTo(centerB) * 304.8:F1}mm)";
                    return false;
                }

                if (bboxA.Min.DistanceTo(bboxB.Min) > PointToleranceFt || bboxA.Max.DistanceTo(bboxB.Max) > PointToleranceFt)
                {
                    mismatchReason = "World-space bounding box extents differ";
                    return false;
                }
            }

            // ------------------------------------------------------------
            // 6. Geometry extraction & full signature validation
            //    Every FamilyInstance (and other non-LocationCurve elements)
            //    MUST undergo complete geometry comparison.
            //    HasGeometry?
            //      ├── NO  → false (NOT PROVEN DUPLICATE → DO NOT DELETE. Never fall back to true.)
            //      └── YES → Compare complete signatures
            //                  ├── Equivalent → true
            //                  └── Different  → false
            // ------------------------------------------------------------
            var sigA = GeometrySignatureBuilder.Extract(a);
            var sigB = GeometrySignatureBuilder.Extract(b);

            // Conservative Safety Rule: If geometry cannot be extracted on either element,
            // NOT PROVEN DUPLICATE → DO NOT DELETE.
            if (!sigA.HasGeometry || !sigB.HasGeometry)
            {
                mismatchReason = "Geometry is unavailable or incomplete on one or both instances (Not proven duplicate)";
                return false;
            }

            var matchResult = GeometrySignatureBuilder.AreEquivalent(
                sigA,
                sigB,
                PointToleranceFt,
                AngleToleranceRad,
                out string geomReason);

            if (matchResult != GeometryMatchResult.Same)
            {
                mismatchReason = string.IsNullOrWhiteSpace(geomReason)
                    ? "Model-space geometry does not match (Not proven duplicate)"
                    : geomReason;
                return false;
            }

            mismatchReason = string.Empty;
            return true;
        }

        // ================================================================
        // LOCATION
        // ================================================================

        private static bool SameLocation(Element a, Element b, out double distance)
        {
            distance = double.MaxValue;
            XYZ? pa = GetLocationPoint(a);
            XYZ? pb = GetLocationPoint(b);

            if (pa == null || pb == null)
                return false;

            distance = pa.DistanceTo(pb);
            return distance <= PointToleranceFt;
        }

        private static XYZ? GetLocationPoint(Element element)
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

            if (element.Location is LocationPoint lp)
                return lp.Point;

            if (element.Location is LocationCurve lc && lc.Curve != null)
                return lc.Curve.Evaluate(0.5, true);

            return null;
        }

        // ================================================================
        // ORIENTATION
        // ================================================================

        private static bool SameOrientation(Element a, Element b, out string reason)
        {
            reason = string.Empty;

            if (a is FamilyInstance fa && b is FamilyInstance fb)
            {
                // Rotation
                double rotationA = GetRotation(fa);
                double rotationB = GetRotation(fb);

                if (!SameAngle(rotationA, rotationB))
                {
                    reason = $"Rotation differs: {rotationA * 180.0 / Math.PI:F1}° vs {rotationB * 180.0 / Math.PI:F1}°";
                    return false;
                }

                // Facing direction
                XYZ? facingA = SafeNormalize(fa.FacingOrientation);
                XYZ? facingB = SafeNormalize(fb.FacingOrientation);

                if (facingA != null && facingB != null)
                {
                    if (!SameDirection(facingA, facingB))
                    {
                        reason = "Facing orientation differs";
                        return false;
                    }
                }

                // Hand direction
                XYZ? handA = SafeNormalize(fa.HandOrientation);
                XYZ? handB = SafeNormalize(fb.HandOrientation);

                if (handA != null && handB != null)
                {
                    if (!SameDirection(handA, handB))
                    {
                        reason = "Hand orientation differs";
                        return false;
                    }
                }

                // Mirrored state
                if (fa.Mirrored != fb.Mirrored)
                {
                    reason = $"Mirrored state differs ({fa.Mirrored} vs {fb.Mirrored})";
                    return false;
                }
            }

            return true;
        }

        private static double GetRotation(FamilyInstance instance)
        {
            if (instance.Location is LocationPoint lp)
                return NormalizeAngle(lp.Rotation);

            return 0;
        }

        private static bool SameAngle(double a, double b)
        {
            double difference = Math.Abs(
                NormalizeAngle(a) -
                NormalizeAngle(b));

            if (difference > Math.PI)
                difference = 2 * Math.PI - difference;

            return difference <= AngleToleranceRad;
        }

        private static bool SameDirection(XYZ a, XYZ b)
        {
            double dot = a.DotProduct(b);
            return Math.Abs(1.0 - dot) <= 0.001;
        }

        private static XYZ? SafeNormalize(XYZ? vector)
        {
            if (vector == null || vector.GetLength() < 1e-9)
                return null;

            return vector.Normalize();
        }

        // Alias used in arc-normal comparison
        private static XYZ? SafeNormalizeXYZ(XYZ? vector) => SafeNormalize(vector);

        private static double NormalizeAngle(double angle)
        {
            while (angle < 0)
                angle += Math.PI * 2;

            while (angle >= Math.PI * 2)
                angle -= Math.PI * 2;

            return angle;
        }

        // ================================================================
        // TYPE
        // ================================================================

        private static string GetTypeName(Element element)
        {
            try
            {
                if (element is FamilyInstance fi && fi.Symbol != null)
                {
                    return $"{fi.Symbol.Family?.Name ?? ""}:{fi.Symbol.Name}";
                }

                ElementType? type =
                    element.Document.GetElement(
                        element.GetTypeId()) as ElementType;

                return type?.Name ?? element.Name ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
