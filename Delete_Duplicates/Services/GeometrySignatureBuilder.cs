using Autodesk.Revit.DB;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Delete_Duplicates.Services
{
    public enum GeometryMatchResult
    {
        Same,
        Different,
        Unknown
    }

    /// <summary>
    /// Captures full geometric definition of an Arc in model space.
    /// </summary>
    public sealed class ArcSignature
    {
        public XYZ Center { get; set; } = XYZ.Zero;
        public double Radius { get; set; }
        public XYZ StartPoint { get; set; } = XYZ.Zero;
        public XYZ EndPoint { get; set; } = XYZ.Zero;
        public XYZ MidPoint { get; set; } = XYZ.Zero;
        public XYZ Normal { get; set; } = XYZ.BasisZ;
        public double StartAngle { get; set; }
        public double EndAngle { get; set; }
        public double SweepAngle { get; set; }
        public double Length { get; set; }

        public bool Matches(ArcSignature other, double posTol, double angleTol, out string mismatchReason)
        {
            if (Center.DistanceTo(other.Center) > posTol)
            {
                mismatchReason = $"Arc center differs (dist={Center.DistanceTo(other.Center) * 304.8:F1}mm > tol={posTol * 304.8:F1}mm)";
                return false;
            }

            if (Math.Abs(Radius - other.Radius) > posTol)
            {
                mismatchReason = $"Arc radius differs ({Radius * 304.8:F1}mm vs {other.Radius * 304.8:F1}mm)";
                return false;
            }

            if (Math.Abs(Length - other.Length) > posTol)
            {
                mismatchReason = $"Arc length differs ({Length * 304.8:F1}mm vs {other.Length * 304.8:F1}mm)";
                return false;
            }

            if (Math.Abs(SweepAngle - other.SweepAngle) > angleTol)
            {
                mismatchReason = $"Arc sweep angle differs ({SweepAngle * 180.0 / Math.PI:F1}° vs {other.SweepAngle * 180.0 / Math.PI:F1}°)";
                return false;
            }

            // Normal check (direct or flipped)
            double normDist = Normal.DistanceTo(other.Normal);
            double normOppDist = Normal.DistanceTo(-other.Normal);
            if (normDist > 0.08 && normOppDist > 0.08)
            {
                mismatchReason = $"Arc normal orientation differs ({Normal} vs {other.Normal})";
                return false;
            }

            // Endpoints comparison (direct or reversed)
            bool direct = StartPoint.DistanceTo(other.StartPoint) <= posTol && EndPoint.DistanceTo(other.EndPoint) <= posTol;
            bool reversed = StartPoint.DistanceTo(other.EndPoint) <= posTol && EndPoint.DistanceTo(other.StartPoint) <= posTol;
            if (!direct && !reversed)
            {
                mismatchReason = $"Arc endpoints differ (StartA={Fmt(StartPoint)}, EndA={Fmt(EndPoint)} vs StartB={Fmt(other.StartPoint)}, EndB={Fmt(other.EndPoint)})";
                return false;
            }

            // Critical: MidPoint in 3D world coordinates MUST match.
            // This prevents opposite semicircles (sharing diameter endpoints) from matching.
            if (MidPoint.DistanceTo(other.MidPoint) > posTol)
            {
                mismatchReason = $"Arc arc-span differs (upper vs lower semicircle or different quadrant; midpoint dist={MidPoint.DistanceTo(other.MidPoint) * 304.8:F1}mm)";
                return false;
            }

            mismatchReason = string.Empty;
            return true;
        }

        private static string Fmt(XYZ p) => $"({p.X * 304.8:F0},{p.Y * 304.8:F0},{p.Z * 304.8:F0})";
    }

    /// <summary>
    /// Captures full geometric definition of a straight Line in model space.
    /// </summary>
    public sealed class LineSignature
    {
        public XYZ StartPoint { get; set; } = XYZ.Zero;
        public XYZ EndPoint { get; set; } = XYZ.Zero;
        public XYZ MidPoint { get; set; } = XYZ.Zero;
        public XYZ Direction { get; set; } = XYZ.BasisX;
        public double Length { get; set; }

        public bool Matches(LineSignature other, double posTol, out string mismatchReason)
        {
            if (Math.Abs(Length - other.Length) > posTol)
            {
                mismatchReason = $"Line length differs ({Length * 304.8:F1}mm vs {other.Length * 304.8:F1}mm)";
                return false;
            }

            bool direct = StartPoint.DistanceTo(other.StartPoint) <= posTol && EndPoint.DistanceTo(other.EndPoint) <= posTol;
            bool reversed = StartPoint.DistanceTo(other.EndPoint) <= posTol && EndPoint.DistanceTo(other.StartPoint) <= posTol;
            if (!direct && !reversed)
            {
                mismatchReason = "Line endpoints differ";
                return false;
            }

            if (MidPoint.DistanceTo(other.MidPoint) > posTol)
            {
                mismatchReason = "Line midpoint differs";
                return false;
            }

            mismatchReason = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// Captures full geometric definition of a PolyLine in model space.
    /// </summary>
    public sealed class PolyLineSignature
    {
        public List<XYZ> Vertices { get; } = new();
        public int SegmentCount => Math.Max(0, Vertices.Count - 1);
        public double TotalLength { get; set; }

        public bool Matches(PolyLineSignature other, double posTol, out string mismatchReason)
        {
            if (Vertices.Count != other.Vertices.Count)
            {
                mismatchReason = $"PolyLine vertex count differs ({Vertices.Count} vs {other.Vertices.Count})";
                return false;
            }

            if (Math.Abs(TotalLength - other.TotalLength) > posTol)
            {
                mismatchReason = $"PolyLine length differs ({TotalLength * 304.8:F1}mm vs {other.TotalLength * 304.8:F1}mm)";
                return false;
            }

            bool direct = true;
            for (int i = 0; i < Vertices.Count; i++)
            {
                if (Vertices[i].DistanceTo(other.Vertices[i]) > posTol)
                {
                    direct = false;
                    break;
                }
            }

            if (direct)
            {
                mismatchReason = string.Empty;
                return true;
            }

            bool reversed = true;
            int n = Vertices.Count;
            for (int i = 0; i < n; i++)
            {
                if (Vertices[i].DistanceTo(other.Vertices[n - 1 - i]) > posTol)
                {
                    reversed = false;
                    break;
                }
            }

            if (reversed)
            {
                mismatchReason = string.Empty;
                return true;
            }

            mismatchReason = "PolyLine vertices do not match in forward or reverse order";
            return false;
        }
    }

    /// <summary>
    /// Captures general Spline / Hermite / NurbSpline curve in model space.
    /// </summary>
    public sealed class SplineSignature
    {
        public string CurveType { get; set; } = "Spline";
        public XYZ StartPoint { get; set; } = XYZ.Zero;
        public XYZ EndPoint { get; set; } = XYZ.Zero;
        public double Length { get; set; }
        public List<XYZ> TessellatedPoints { get; } = new();

        public bool Matches(SplineSignature other, double posTol, out string mismatchReason)
        {
            if (Math.Abs(Length - other.Length) > posTol)
            {
                mismatchReason = $"Spline length differs ({Length * 304.8:F1}mm vs {other.Length * 304.8:F1}mm)";
                return false;
            }

            if (TessellatedPoints.Count != other.TessellatedPoints.Count)
            {
                mismatchReason = $"Spline sample count differs ({TessellatedPoints.Count} vs {other.TessellatedPoints.Count})";
                return false;
            }

            for (int i = 0; i < TessellatedPoints.Count; i++)
            {
                if (TessellatedPoints[i].DistanceTo(other.TessellatedPoints[i]) > posTol)
                {
                    mismatchReason = $"Spline shape differs at sample point #{i}";
                    return false;
                }
            }

            mismatchReason = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// Captures Solid geometry characteristics in model space.
    /// </summary>
    public sealed class SolidSignature
    {
        public XYZ Centroid { get; set; } = XYZ.Zero;
        public double Volume { get; set; }
        public XYZ BoundingBoxMin { get; set; } = XYZ.Zero;
        public XYZ BoundingBoxMax { get; set; } = XYZ.Zero;
        public int FaceCount { get; set; }
        public int EdgeCount { get; set; }

        public bool Matches(SolidSignature other, double posTol, out string mismatchReason)
        {
            if (Math.Abs(Volume - other.Volume) > Math.Max(posTol * 0.01, 1e-5))
            {
                mismatchReason = $"Solid volume differs ({Volume:F4} vs {other.Volume:F4})";
                return false;
            }

            if (Centroid.DistanceTo(other.Centroid) > posTol)
            {
                mismatchReason = $"Solid centroid differs (dist={Centroid.DistanceTo(other.Centroid) * 304.8:F1}mm)";
                return false;
            }

            if (BoundingBoxMin.DistanceTo(other.BoundingBoxMin) > posTol ||
                BoundingBoxMax.DistanceTo(other.BoundingBoxMax) > posTol)
            {
                mismatchReason = "Solid bounding box limits differ";
                return false;
            }

            if (FaceCount != other.FaceCount)
            {
                mismatchReason = $"Solid face count differs ({FaceCount} vs {other.FaceCount})";
                return false;
            }

            mismatchReason = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// Captures Mesh geometry characteristics in model space.
    /// </summary>
    public sealed class MeshSignature
    {
        public XYZ Centroid { get; set; } = XYZ.Zero;
        public int VertexCount { get; set; }
        public int TriangleCount { get; set; }
        public List<XYZ> Vertices { get; } = new();

        public bool Matches(MeshSignature other, double posTol, out string mismatchReason)
        {
            if (VertexCount != other.VertexCount)
            {
                mismatchReason = $"Mesh vertex count differs ({VertexCount} vs {other.VertexCount})";
                return false;
            }

            if (Centroid.DistanceTo(other.Centroid) > posTol)
            {
                mismatchReason = "Mesh centroid differs";
                return false;
            }

            mismatchReason = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// Complete model-space geometric signature of a Revit Element.
    /// </summary>
    public sealed class ElementGeometrySignature
    {
        public List<ArcSignature> Arcs { get; } = new();
        public List<LineSignature> Lines { get; } = new();
        public List<PolyLineSignature> PolyLines { get; } = new();
        public List<SplineSignature> Splines { get; } = new();
        public List<SolidSignature> Solids { get; } = new();
        public List<MeshSignature> Meshes { get; } = new();

        public bool HasGeometry => Arcs.Count > 0 || Lines.Count > 0 || PolyLines.Count > 0 || Splines.Count > 0 || Solids.Count > 0 || Meshes.Count > 0;
        public bool HasCurves => Arcs.Count > 0 || Lines.Count > 0 || PolyLines.Count > 0 || Splines.Count > 0;
        public bool HasSolids => Solids.Count > 0;
        public bool HasMeshes => Meshes.Count > 0;
    }

    /// <summary>
    /// Extracts exact model-space geometry recursively applying all transforms and
    /// evaluates geometric equivalence with high precision.
    /// </summary>
    public static class GeometrySignatureBuilder
    {
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, ElementGeometrySignature> _cache = new();

        /// <summary>
        /// Clears the geometry signature cache before starting a new scan.
        /// </summary>
        public static void ClearCache()
        {
            _cache.Clear();
        }

        public static ElementGeometrySignature Extract(Element element)
        {
            if (element == null) return new ElementGeometrySignature();
            long id = element.Id.GetIdValue();
            return _cache.GetOrAdd(id, _ => ExtractInternal(element));
        }

        private static ElementGeometrySignature ExtractInternal(Element element)
        {
            var signature = new ElementGeometrySignature();
            if (element == null) return signature;

            // 1. Unified extraction pass with Fine detail and non-visible objects (captures solids + curves in 1 call)
            try
            {
                var opt = new Options
                {
                    DetailLevel = ViewDetailLevel.Fine,
                    ComputeReferences = false,
                    IncludeNonVisibleObjects = true
                };

                var geom = element.get_Geometry(opt);
                if (geom != null)
                {
                    ExtractGeometryRecursive(geom, Transform.Identity, signature);
                }
            }
            catch { }

            // 2. Fast fallback to Coarse detail level if no geometry found
            if (!signature.HasGeometry)
            {
                try
                {
                    var optCoarse = new Options
                    {
                        DetailLevel = ViewDetailLevel.Coarse,
                        IncludeNonVisibleObjects = true
                    };
                    var geom = element.get_Geometry(optCoarse);
                    if (geom != null)
                    {
                        ExtractGeometryRecursive(geom, Transform.Identity, signature);
                    }
                }
                catch { }
            }

            // 3. Fast fallback to subcomponents if parent has no direct geometry (e.g. nested shared tapelights)
            if (!signature.HasGeometry && element is FamilyInstance fiParent)
            {
                try
                {
                    var subIds = fiParent.GetSubComponentIds();
                    if (subIds != null && subIds.Count > 0)
                    {
                        foreach (var subId in subIds)
                        {
                            var subElem = element.Document.GetElement(subId);
                            if (subElem != null)
                            {
                                var subSig = ExtractInternal(subElem);
                                signature.Arcs.AddRange(subSig.Arcs);
                                signature.Lines.AddRange(subSig.Lines);
                                signature.PolyLines.AddRange(subSig.PolyLines);
                                signature.Splines.AddRange(subSig.Splines);
                                signature.Solids.AddRange(subSig.Solids);
                                signature.Meshes.AddRange(subSig.Meshes);
                            }
                        }
                    }
                }
                catch { }
            }

            return signature;
        }

        private static void ExtractGeometryRecursive(
            GeometryElement geomElem,
            Transform currentTransform,
            ElementGeometrySignature sig)
        {
            if (geomElem == null) return;

            foreach (GeometryObject obj in geomElem)
            {
                if (obj is GeometryInstance gi)
                {
                    Transform nextTransform = currentTransform.Multiply(gi.Transform);
                    int countBefore = sig.Arcs.Count + sig.Lines.Count + sig.PolyLines.Count + sig.Splines.Count + sig.Solids.Count + sig.Meshes.Count;

                    try
                    {
                        var instGeom = gi.GetInstanceGeometry();
                        if (instGeom != null)
                        {
                            ExtractGeometryRecursive(instGeom, currentTransform, sig);
                        }
                    }
                    catch { }

                    int countAfter = sig.Arcs.Count + sig.Lines.Count + sig.PolyLines.Count + sig.Splines.Count + sig.Solids.Count + sig.Meshes.Count;
                    if (countAfter == countBefore)
                    {
                        try
                        {
                            var symbolGeom = gi.GetSymbolGeometry();
                            if (symbolGeom != null)
                            {
                                ExtractGeometryRecursive(symbolGeom, nextTransform, sig);
                            }
                        }
                        catch { }
                    }
                }
                else if (obj is Solid solid && !solid.Faces.IsEmpty)
                {
                    if (solid.Volume > 1e-6)
                    {
                        try
                        {
                            XYZ centroid = currentTransform.OfPoint(solid.ComputeCentroid());
                            var bbox = solid.GetBoundingBox();
                            XYZ bMin = bbox != null ? currentTransform.OfPoint(bbox.Min) : centroid;
                            XYZ bMax = bbox != null ? currentTransform.OfPoint(bbox.Max) : centroid;

                            sig.Solids.Add(new SolidSignature
                            {
                                Centroid = centroid,
                                Volume = solid.Volume,
                                BoundingBoxMin = bMin,
                                BoundingBoxMax = bMax,
                                FaceCount = solid.Faces.Size,
                                EdgeCount = solid.Edges.Size
                            });
                        }
                        catch { }
                    }
                    else
                    {
                        foreach (Edge edge in solid.Edges)
                        {
                            try
                            {
                                var crv = edge.AsCurve();
                                if (crv != null)
                                {
                                    ProcessCurve(crv, currentTransform, sig);
                                }
                            }
                            catch { }
                        }
                    }
                }
                else if (obj is Curve curve)
                {
                    ProcessCurve(curve, currentTransform, sig);
                }
                else if (obj is PolyLine polyLine)
                {
                    ProcessPolyLine(polyLine, currentTransform, sig);
                }
                else if (obj is Mesh mesh)
                {
                    ProcessMesh(mesh, currentTransform, sig);
                }
            }
        }

        private static void ProcessPolyLine(PolyLine polyLine, Transform transform, ElementGeometrySignature sig)
        {
            try
            {
                var coords = polyLine.GetCoordinates();
                if (coords == null || coords.Count < 2) return;

                var polySig = new PolyLineSignature();
                double totalLen = 0;

                for (int i = 0; i < coords.Count; i++)
                {
                    XYZ pt = transform.OfPoint(coords[i]);
                    polySig.Vertices.Add(pt);
                    if (i > 0)
                    {
                        totalLen += pt.DistanceTo(polySig.Vertices[i - 1]);
                    }
                }

                polySig.TotalLength = totalLen;
                sig.PolyLines.Add(polySig);

                // Also add line segments
                for (int i = 0; i < polySig.Vertices.Count - 1; i++)
                {
                    XYZ p0 = polySig.Vertices[i];
                    XYZ p1 = polySig.Vertices[i + 1];
                    double len = p0.DistanceTo(p1);
                    if (len > 1e-5)
                    {
                        sig.Lines.Add(new LineSignature
                        {
                            StartPoint = p0,
                            EndPoint = p1,
                            MidPoint = (p0 + p1) * 0.5,
                            Direction = (p1 - p0).Normalize(),
                            Length = len
                        });
                    }
                }
            }
            catch { }
        }

        private static void ProcessMesh(Mesh mesh, Transform transform, ElementGeometrySignature sig)
        {
            try
            {
                int count = mesh.Vertices.Count;
                if (count == 0) return;

                var meshSig = new MeshSignature
                {
                    VertexCount = count,
                    TriangleCount = mesh.NumTriangles
                };

                XYZ sum = XYZ.Zero;
                for (int i = 0; i < count; i++)
                {
                    XYZ v = transform.OfPoint(mesh.Vertices[i]);
                    meshSig.Vertices.Add(v);
                    sum += v;
                }

                meshSig.Centroid = sum / count;
                sig.Meshes.Add(meshSig);
            }
            catch { }
        }

        private static void ProcessCurve(Curve curve, Transform transform, ElementGeometrySignature sig)
        {
            try
            {
                Curve transformedCurve;
                try
                {
                    transformedCurve = curve.CreateTransformed(transform);
                }
                catch
                {
                    transformedCurve = curve;
                }

                if (transformedCurve is Arc arc)
                {
                    XYZ center = arc.Center;
                    XYZ p0 = arc.GetEndPoint(0);
                    XYZ p1 = arc.GetEndPoint(1);
                    XYZ midPt = arc.Evaluate(0.5, true);
                    XYZ normal = arc.Normal.GetLength() > 1e-9 ? arc.Normal.Normalize() : XYZ.BasisZ;

                    double startAngle = GetAngleAroundCenter(center, p0);
                    double endAngle = GetAngleAroundCenter(center, p1);
                    double sweepAngle = Math.Abs(arc.GetEndParameter(1) - arc.GetEndParameter(0));

                    sig.Arcs.Add(new ArcSignature
                    {
                        Center = center,
                        Radius = arc.Radius,
                        StartPoint = p0,
                        EndPoint = p1,
                        MidPoint = midPt,
                        Normal = normal,
                        StartAngle = startAngle,
                        EndAngle = endAngle,
                        SweepAngle = sweepAngle,
                        Length = arc.Length
                    });
                }
                else if (transformedCurve is Line line)
                {
                    XYZ p0 = line.GetEndPoint(0);
                    XYZ p1 = line.GetEndPoint(1);
                    XYZ dir = (p1 - p0).GetLength() > 1e-9 ? (p1 - p0).Normalize() : XYZ.BasisX;

                    sig.Lines.Add(new LineSignature
                    {
                        StartPoint = p0,
                        EndPoint = p1,
                        MidPoint = (p0 + p1) * 0.5,
                        Direction = dir,
                        Length = line.Length
                    });
                }
                else
                {
                    // Generic Spline / Hermite / NurbSpline
                    var splineSig = new SplineSignature
                    {
                        CurveType = transformedCurve.GetType().Name,
                        StartPoint = transformedCurve.GetEndPoint(0),
                        EndPoint = transformedCurve.GetEndPoint(1),
                        Length = transformedCurve.Length
                    };

                    try
                    {
                        var pts = transformedCurve.Tessellate();
                        if (pts != null)
                        {
                            foreach (var pt in pts)
                            {
                                splineSig.TessellatedPoints.Add(pt);
                            }
                        }
                    }
                    catch { }

                    sig.Splines.Add(splineSig);
                }
            }
            catch { }
        }

        private static double GetAngleAroundCenter(XYZ center, XYZ point)
        {
            double x = point.X - center.X;
            double y = point.Y - center.Y;
            double angle = Math.Atan2(y, x);
            if (angle < 0) angle += Math.PI * 2.0;
            return angle;
        }

        /// <summary>
        /// Compares two element geometry signatures for geometric equivalence.
        /// Returns Same, Different, or Unknown (if both signatures have no geometry).
        /// </summary>
        public static GeometryMatchResult AreEquivalent(
            ElementGeometrySignature a,
            ElementGeometrySignature b,
            double posTolerance,
            double angleTolerance,
            out string mismatchReason)
        {
            if (a == null || b == null || (!a.HasGeometry && !b.HasGeometry))
            {
                mismatchReason = "Geometry is unavailable on one or both elements";
                return GeometryMatchResult.Unknown;
            }

            if (a.HasGeometry != b.HasGeometry)
            {
                mismatchReason = "One element has extractable geometry while the other does not";
                return GeometryMatchResult.Different;
            }

            // 1. Compare Arcs
            if (a.Arcs.Count != b.Arcs.Count)
            {
                mismatchReason = $"Arc count differs ({a.Arcs.Count} vs {b.Arcs.Count})";
                return GeometryMatchResult.Different;
            }

            if (a.Arcs.Count > 0)
            {
                var unmatchedB = new List<ArcSignature>(b.Arcs);
                foreach (var arcA in a.Arcs)
                {
                    int matchIdx = -1;
                    string lastReason = "";

                    for (int i = 0; i < unmatchedB.Count; i++)
                    {
                        if (arcA.Matches(unmatchedB[i], posTolerance, angleTolerance, out lastReason))
                        {
                            matchIdx = i;
                            break;
                        }
                    }

                    if (matchIdx < 0)
                    {
                        mismatchReason = $"Arc geometry mismatch: {lastReason}";
                        return GeometryMatchResult.Different;
                    }

                    unmatchedB.RemoveAt(matchIdx);
                }
            }

            // 2. Compare Lines
            if (a.Lines.Count != b.Lines.Count)
            {
                mismatchReason = $"Line count differs ({a.Lines.Count} vs {b.Lines.Count})";
                return GeometryMatchResult.Different;
            }

            if (a.Lines.Count > 0)
            {
                var unmatchedB = new List<LineSignature>(b.Lines);
                foreach (var lineA in a.Lines)
                {
                    int matchIdx = -1;
                    string lastReason = "";

                    for (int i = 0; i < unmatchedB.Count; i++)
                    {
                        if (lineA.Matches(unmatchedB[i], posTolerance, out lastReason))
                        {
                            matchIdx = i;
                            break;
                        }
                    }

                    if (matchIdx < 0)
                    {
                        mismatchReason = $"Line geometry mismatch: {lastReason}";
                        return GeometryMatchResult.Different;
                    }

                    unmatchedB.RemoveAt(matchIdx);
                }
            }

            // 3. Compare PolyLines
            if (a.PolyLines.Count != b.PolyLines.Count)
            {
                mismatchReason = $"PolyLine count differs ({a.PolyLines.Count} vs {b.PolyLines.Count})";
                return GeometryMatchResult.Different;
            }

            if (a.PolyLines.Count > 0)
            {
                var unmatchedB = new List<PolyLineSignature>(b.PolyLines);
                foreach (var polyA in a.PolyLines)
                {
                    int matchIdx = -1;
                    string lastReason = "";

                    for (int i = 0; i < unmatchedB.Count; i++)
                    {
                        if (polyA.Matches(unmatchedB[i], posTolerance, out lastReason))
                        {
                            matchIdx = i;
                            break;
                        }
                    }

                    if (matchIdx < 0)
                    {
                        mismatchReason = $"PolyLine geometry mismatch: {lastReason}";
                        return GeometryMatchResult.Different;
                    }

                    unmatchedB.RemoveAt(matchIdx);
                }
            }

            // 4. Compare Splines
            if (a.Splines.Count != b.Splines.Count)
            {
                mismatchReason = $"Spline count differs ({a.Splines.Count} vs {b.Splines.Count})";
                return GeometryMatchResult.Different;
            }

            if (a.Splines.Count > 0)
            {
                var unmatchedB = new List<SplineSignature>(b.Splines);
                foreach (var splineA in a.Splines)
                {
                    int matchIdx = -1;
                    string lastReason = "";

                    for (int i = 0; i < unmatchedB.Count; i++)
                    {
                        if (splineA.Matches(unmatchedB[i], posTolerance, out lastReason))
                        {
                            matchIdx = i;
                            break;
                        }
                    }

                    if (matchIdx < 0)
                    {
                        mismatchReason = $"Spline geometry mismatch: {lastReason}";
                        return GeometryMatchResult.Different;
                    }

                    unmatchedB.RemoveAt(matchIdx);
                }
            }

            // 5. Compare Solids
            if (a.Solids.Count != b.Solids.Count)
            {
                mismatchReason = $"Solid count differs ({a.Solids.Count} vs {b.Solids.Count})";
                return GeometryMatchResult.Different;
            }

            if (a.Solids.Count > 0)
            {
                var unmatchedB = new List<SolidSignature>(b.Solids);
                foreach (var solidA in a.Solids)
                {
                    int matchIdx = -1;
                    string lastReason = "";

                    for (int i = 0; i < unmatchedB.Count; i++)
                    {
                        if (solidA.Matches(unmatchedB[i], posTolerance, out lastReason))
                        {
                            matchIdx = i;
                            break;
                        }
                    }

                    if (matchIdx < 0)
                    {
                        mismatchReason = $"Solid geometry mismatch: {lastReason}";
                        return GeometryMatchResult.Different;
                    }

                    unmatchedB.RemoveAt(matchIdx);
                }
            }

            // 6. Compare Meshes
            if (a.Meshes.Count != b.Meshes.Count)
            {
                mismatchReason = $"Mesh count differs ({a.Meshes.Count} vs {b.Meshes.Count})";
                return GeometryMatchResult.Different;
            }

            if (a.Meshes.Count > 0)
            {
                var unmatchedB = new List<MeshSignature>(b.Meshes);
                foreach (var meshA in a.Meshes)
                {
                    int matchIdx = -1;
                    string lastReason = "";

                    for (int i = 0; i < unmatchedB.Count; i++)
                    {
                        if (meshA.Matches(unmatchedB[i], posTolerance, out lastReason))
                        {
                            matchIdx = i;
                            break;
                        }
                    }

                    if (matchIdx < 0)
                    {
                        mismatchReason = $"Mesh geometry mismatch: {lastReason}";
                        return GeometryMatchResult.Different;
                    }

                    unmatchedB.RemoveAt(matchIdx);
                }
            }

            mismatchReason = string.Empty;
            return GeometryMatchResult.Same;
        }
    }
}
