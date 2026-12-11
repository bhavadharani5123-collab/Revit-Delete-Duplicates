using Autodesk.Revit.DB;
using System;
using System.Collections.Generic;

namespace Delete_Duplicates.Services
{
    /// <summary>
    /// Test suite verifying the 10 critical duplicate detection geometry rules:
    /// 1. Same arc geometry => TRUE
    /// 2. Different arc start angle => FALSE
    /// 3. Different arc end angle => FALSE
    /// 4. Upper semicircle vs lower semicircle => FALSE
    /// 5. Same center/radius but different sweep => FALSE
    /// 6. Same bounding box but different geometry => FALSE
    /// 7. Same centroid but different geometry => FALSE
    /// 8. Identical straight lines => TRUE
    /// 9. Different line endpoints => FALSE
    /// 10. Geometry unavailable => FALSE
    /// </summary>
    public static class GeometryDuplicateValidatorTests
    {
        private const double PosTol = 1.0 / 304.8; // 1 mm (~0.00328 ft)
        private const double AngleTol = 0.01; // ~0.57°

        public static bool RunAllTests(out List<string> log)
        {
            log = new List<string>();
            bool allPassed = true;

            allPassed &= Test1_SameArcGeometry(log);
            allPassed &= Test2_DifferentArcStartAngle(log);
            allPassed &= Test3_DifferentArcEndAngle(log);
            allPassed &= Test4_UpperVsLowerSemicircle(log);
            allPassed &= Test5_SameCenterRadiusDifferentSweep(log);
            allPassed &= Test6_SameBoundingBoxDifferentGeometry(log);
            allPassed &= Test7_SameCentroidDifferentGeometry(log);
            allPassed &= Test8_IdenticalStraightLines(log);
            allPassed &= Test9_DifferentLineEndpoints(log);
            allPassed &= Test10_GeometryUnavailable(log);

            log.Add(allPassed ? "=== ALL 10 TESTS PASSED ===" : "=== SOME TESTS FAILED ===");
            return allPassed;
        }

        // 1. Same arc geometry => TRUE
        private static bool Test1_SameArcGeometry(List<string> log)
        {
            var sigA = new ElementGeometrySignature();
            sigA.Arcs.Add(CreateArc(XYZ.Zero, 5.0, 0, Math.PI, XYZ.BasisZ));

            var sigB = new ElementGeometrySignature();
            sigB.Arcs.Add(CreateArc(XYZ.Zero, 5.0, 0, Math.PI, XYZ.BasisZ));

            var result = GeometrySignatureBuilder.AreEquivalent(sigA, sigB, PosTol, AngleTol, out string reason);
            bool passed = result == GeometryMatchResult.Same;
            log.Add($"[Test 1] Same arc geometry => Expected Same, Actual={result} (Passed={passed})");
            return passed;
        }

        // 2. Different arc start angle => FALSE
        private static bool Test2_DifferentArcStartAngle(List<string> log)
        {
            var sigA = new ElementGeometrySignature();
            sigA.Arcs.Add(CreateArc(XYZ.Zero, 5.0, 0, Math.PI, XYZ.BasisZ));

            var sigB = new ElementGeometrySignature();
            sigB.Arcs.Add(CreateArc(XYZ.Zero, 5.0, Math.PI / 4, Math.PI, XYZ.BasisZ));

            var result = GeometrySignatureBuilder.AreEquivalent(sigA, sigB, PosTol, AngleTol, out string reason);
            bool passed = result == GeometryMatchResult.Different;
            log.Add($"[Test 2] Different arc start angle => Expected Different, Actual={result} (Passed={passed}) [Reason: {reason}]");
            return passed;
        }

        // 3. Different arc end angle => FALSE
        private static bool Test3_DifferentArcEndAngle(List<string> log)
        {
            var sigA = new ElementGeometrySignature();
            sigA.Arcs.Add(CreateArc(XYZ.Zero, 5.0, 0, Math.PI, XYZ.BasisZ));

            var sigB = new ElementGeometrySignature();
            sigB.Arcs.Add(CreateArc(XYZ.Zero, 5.0, 0, Math.PI * 0.75, XYZ.BasisZ));

            var result = GeometrySignatureBuilder.AreEquivalent(sigA, sigB, PosTol, AngleTol, out string reason);
            bool passed = result == GeometryMatchResult.Different;
            log.Add($"[Test 3] Different arc end angle => Expected Different, Actual={result} (Passed={passed}) [Reason: {reason}]");
            return passed;
        }

        // 4. Upper semicircle vs lower semicircle => FALSE (Primary Bug Scenario)
        private static bool Test4_UpperVsLowerSemicircle(List<string> log)
        {
            // Upper semicircle: from angle 0 to PI (Y >= 0), Center=(0,0,0), Radius=5
            var sigUpper = new ElementGeometrySignature();
            sigUpper.Arcs.Add(new ArcSignature
            {
                Center = XYZ.Zero,
                Radius = 5.0,
                StartPoint = new XYZ(5, 0, 0),
                EndPoint = new XYZ(-5, 0, 0),
                MidPoint = new XYZ(0, 5, 0), // Midpoint at upper Y
                Normal = XYZ.BasisZ,
                StartAngle = 0,
                EndAngle = Math.PI,
                SweepAngle = Math.PI,
                Length = Math.PI * 5.0
            });

            // Lower semicircle: from angle PI to 2*PI (Y <= 0), Center=(0,0,0), Radius=5
            var sigLower = new ElementGeometrySignature();
            sigLower.Arcs.Add(new ArcSignature
            {
                Center = XYZ.Zero,
                Radius = 5.0,
                StartPoint = new XYZ(-5, 0, 0),
                EndPoint = new XYZ(5, 0, 0),
                MidPoint = new XYZ(0, -5, 0), // Midpoint at lower Y
                Normal = XYZ.BasisZ,
                StartAngle = Math.PI,
                EndAngle = Math.PI * 2.0,
                SweepAngle = Math.PI,
                Length = Math.PI * 5.0
            });

            var result = GeometrySignatureBuilder.AreEquivalent(sigUpper, sigLower, PosTol, AngleTol, out string reason);
            bool passed = result == GeometryMatchResult.Different;
            log.Add($"[Test 4 - Critical] Upper vs Lower semicircle => Expected Different, Actual={result} (Passed={passed}) [Reason: {reason}]");
            return passed;
        }

        // 5. Same center/radius but different sweep => FALSE
        private static bool Test5_SameCenterRadiusDifferentSweep(List<string> log)
        {
            var sigA = new ElementGeometrySignature();
            sigA.Arcs.Add(CreateArc(XYZ.Zero, 5.0, 0, Math.PI / 2, XYZ.BasisZ)); // 90 deg quarter circle

            var sigB = new ElementGeometrySignature();
            sigB.Arcs.Add(CreateArc(XYZ.Zero, 5.0, 0, Math.PI, XYZ.BasisZ)); // 180 deg semicircle

            var result = GeometrySignatureBuilder.AreEquivalent(sigA, sigB, PosTol, AngleTol, out string reason);
            bool passed = result == GeometryMatchResult.Different;
            log.Add($"[Test 5] Same center/radius different sweep => Expected Different, Actual={result} (Passed={passed}) [Reason: {reason}]");
            return passed;
        }

        // 6. Same bounding box but different geometry => FALSE
        private static bool Test6_SameBoundingBoxDifferentGeometry(List<string> log)
        {
            // Box spanning (-5,-5,0) to (5,5,0)
            // A has full circle, B has diagonal crossed lines
            var sigA = new ElementGeometrySignature();
            sigA.Arcs.Add(CreateArc(XYZ.Zero, 5.0, 0, Math.PI * 2, XYZ.BasisZ));

            var sigB = new ElementGeometrySignature();
            sigB.Lines.Add(new LineSignature
            {
                StartPoint = new XYZ(-5, -5, 0),
                EndPoint = new XYZ(5, 5, 0),
                MidPoint = XYZ.Zero,
                Direction = new XYZ(1, 1, 0).Normalize(),
                Length = 10 * Math.Sqrt(2)
            });

            var result = GeometrySignatureBuilder.AreEquivalent(sigA, sigB, PosTol, AngleTol, out string reason);
            bool passed = result == GeometryMatchResult.Different;
            log.Add($"[Test 6] Same bbox different geometry => Expected Different, Actual={result} (Passed={passed}) [Reason: {reason}]");
            return passed;
        }

        // 7. Same centroid but different geometry => FALSE
        private static bool Test7_SameCentroidDifferentGeometry(List<string> log)
        {
            // Both centered at (0,0,0), but A is a Solid (sphere volume=100) and B is a Solid (box volume=200)
            var sigA = new ElementGeometrySignature();
            sigA.Solids.Add(new SolidSignature
            {
                Centroid = XYZ.Zero,
                Volume = 100.0,
                FaceCount = 6,
                EdgeCount = 12
            });

            var sigB = new ElementGeometrySignature();
            sigB.Solids.Add(new SolidSignature
            {
                Centroid = XYZ.Zero,
                Volume = 200.0,
                FaceCount = 6,
                EdgeCount = 12
            });

            var result = GeometrySignatureBuilder.AreEquivalent(sigA, sigB, PosTol, AngleTol, out string reason);
            bool passed = result == GeometryMatchResult.Different;
            log.Add($"[Test 7] Same centroid different volume/geometry => Expected Different, Actual={result} (Passed={passed}) [Reason: {reason}]");
            return passed;
        }

        // 8. Identical straight lines => TRUE
        private static bool Test8_IdenticalStraightLines(List<string> log)
        {
            var sigA = new ElementGeometrySignature();
            sigA.Lines.Add(new LineSignature
            {
                StartPoint = new XYZ(0, 0, 0),
                EndPoint = new XYZ(10, 0, 0),
                MidPoint = new XYZ(5, 0, 0),
                Direction = XYZ.BasisX,
                Length = 10.0
            });

            var sigB = new ElementGeometrySignature();
            sigB.Lines.Add(new LineSignature
            {
                StartPoint = new XYZ(0, 0, 0),
                EndPoint = new XYZ(10, 0, 0),
                MidPoint = new XYZ(5, 0, 0),
                Direction = XYZ.BasisX,
                Length = 10.0
            });

            var result = GeometrySignatureBuilder.AreEquivalent(sigA, sigB, PosTol, AngleTol, out string reason);
            bool passed = result == GeometryMatchResult.Same;
            log.Add($"[Test 8] Identical straight lines => Expected Same, Actual={result} (Passed={passed})");
            return passed;
        }

        // 9. Different line endpoints => FALSE
        private static bool Test9_DifferentLineEndpoints(List<string> log)
        {
            var sigA = new ElementGeometrySignature();
            sigA.Lines.Add(new LineSignature
            {
                StartPoint = new XYZ(0, 0, 0),
                EndPoint = new XYZ(10, 0, 0),
                MidPoint = new XYZ(5, 0, 0),
                Direction = XYZ.BasisX,
                Length = 10.0
            });

            var sigB = new ElementGeometrySignature();
            sigB.Lines.Add(new LineSignature
            {
                StartPoint = new XYZ(0, 0, 0),
                EndPoint = new XYZ(0, 10, 0),
                MidPoint = new XYZ(0, 5, 0),
                Direction = XYZ.BasisY,
                Length = 10.0
            });

            var result = GeometrySignatureBuilder.AreEquivalent(sigA, sigB, PosTol, AngleTol, out string reason);
            bool passed = result == GeometryMatchResult.Different;
            log.Add($"[Test 9] Different line endpoints => Expected Different, Actual={result} (Passed={passed}) [Reason: {reason}]");
            return passed;
        }

        // 10. Geometry unavailable => Unknown / FALSE
        private static bool Test10_GeometryUnavailable(List<string> log)
        {
            var sigA = new ElementGeometrySignature();
            var sigB = new ElementGeometrySignature();

            var result = GeometrySignatureBuilder.AreEquivalent(sigA, sigB, PosTol, AngleTol, out string reason);
            bool passed = result == GeometryMatchResult.Unknown;
            log.Add($"[Test 10] Geometry unavailable on both => Expected Unknown, Actual={result} (Passed={passed}) [Reason: {reason}]");
            return passed;
        }

        private static ArcSignature CreateArc(XYZ center, double radius, double startAngle, double endAngle, XYZ normal)
        {
            double sweep = Math.Abs(endAngle - startAngle);
            XYZ p0 = center + new XYZ(radius * Math.Cos(startAngle), radius * Math.Sin(startAngle), 0);
            XYZ p1 = center + new XYZ(radius * Math.Cos(endAngle), radius * Math.Sin(endAngle), 0);
            double midAngle = (startAngle + endAngle) * 0.5;
            XYZ mid = center + new XYZ(radius * Math.Cos(midAngle), radius * Math.Sin(midAngle), 0);

            return new ArcSignature
            {
                Center = center,
                Radius = radius,
                StartPoint = p0,
                EndPoint = p1,
                MidPoint = mid,
                Normal = normal,
                StartAngle = startAngle,
                EndAngle = endAngle,
                SweepAngle = sweep,
                Length = sweep * radius
            };
        }
    }
}
