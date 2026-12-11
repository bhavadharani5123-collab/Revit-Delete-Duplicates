using Autodesk.Revit.DB;
using Delete_Duplicates.Models;
using System;

namespace Delete_Duplicates.Services
{
    /// <summary>
    /// Builds a DuplicatePair from two confirmed duplicate Revit elements.
    /// Single Responsibility: geometry extraction and DTO population only.
    /// </summary>
    public sealed class DuplicatePairBuilder : IPairBuilder
    {
        public DuplicatePair Build(Element original, Element duplicate, string category, bool reversed)
        {
            string system  = GetSystemName(original);
            string startXYZ = "", endXYZ = "", wxh = "", length = "", level = "";

            Element geomElement = original;
            if (original is InsulationLiningBase insulation)
            {
                ElementId hostId = insulation.HostElementId;
                if (hostId != null && hostId != ElementId.InvalidElementId)
                {
                    var host = original.Document.GetElement(hostId);
                    if (host != null)
                    {
                        geomElement = host;
                        if (system == "—") system = GetSystemName(host);
                    }
                }
            }

            if (geomElement.Location is LocationCurve lc)
            {
                const double toM = 304.8;
                var s = lc.Curve.GetEndPoint(0);
                var e = lc.Curve.GetEndPoint(1);
                startXYZ = $"{s.X * toM / 1000:F1}, {s.Y * toM / 1000:F1}, {s.Z * toM / 1000:F1}";
                endXYZ   = $"{e.X * toM / 1000:F1}, {e.Y * toM / 1000:F1}, {e.Z * toM / 1000:F1}";
                length   = $"{lc.Curve.Length * toM:N0}mm";
                wxh      = GetSizeString(original);
            }
            else if (geomElement.Location is LocationPoint lp)
            {
                const double toM = 304.8;
                var p = lp.Point;
                startXYZ = $"{p.X * toM / 1000:F1}, {p.Y * toM / 1000:F1}, {p.Z * toM / 1000:F1}";
                wxh      = GetSizeString(original);
            }

            level = GetLevelOffset(geomElement);

            // ─── Family Detection Logic ───
            string familyClassification;
            if (original is FamilyInstance)
            {
                familyClassification = "Loaded Family";
            }
            else if (original is InsulationLiningBase)
            {
                familyClassification = "Insulation";
            }
            else
            {
                familyClassification = "System Family";
            }

            // Family Type Logic
            string familyType = original.Name;
            var typeElement = original.Document.GetElement(original.GetTypeId());
            if (typeElement != null)
            {
                if (original is FamilyInstance fi && fi.Symbol != null)
                {
                    familyType = $"{fi.Symbol.Family.Name}: {fi.Symbol.Name}";
                }
                else
                {
                    familyType = typeElement.Name;
                }
            }

            // Level name
            string levelName = original.Document.GetElement(geomElement.LevelId)?.Name ?? "—";

            // Distance Difference
            double dist = 0.0;
            if (original.Location is LocationPoint lpO && duplicate.Location is LocationPoint lpD)
            {
                dist = lpO.Point.DistanceTo(lpD.Point) * 304.8;
            }
            else if (original.Location is LocationCurve lcO && duplicate.Location is LocationCurve lcD && lcO.Curve != null && lcD.Curve != null)
            {
                var sO = lcO.Curve.GetEndPoint(0);
                var eO = lcO.Curve.GetEndPoint(1);
                var sD = lcD.Curve.GetEndPoint(0);
                var eD = lcD.Curve.GetEndPoint(1);
                double dDirect = Math.Max(sO.DistanceTo(sD), eO.DistanceTo(eD));
                double dRev = Math.Max(sO.DistanceTo(eD), eO.DistanceTo(sD));
                dist = Math.Min(dDirect, dRev) * 304.8;
            }
            string distDiff = dist > 0.05 ? $"{dist:F1} mm" : "0 mm";

            return new DuplicatePair
            {
                OriginalId          = $"#{original.Id.GetIdValue()}",
                DuplicateId         = $"#{duplicate.Id.GetIdValue()}",
                Category            = category,
                SystemName          = system,
                System              = system,
                StartXYZ            = startXYZ,
                EndXYZ              = endXYZ,
                WidthHeight         = wxh,
                Length              = length,
                LevelOffset         = level,
                IsDirectionReversed = reversed,

                FamilyType           = familyType,
                FamilyClassification = familyClassification,
                Level                = levelName,
                DistanceDifference   = distDiff,
                DeleteStatus         = "Delete"
            };
        }

        private static string GetSystemName(Element e)
        {
            try
            {
                var pipeSysParam = e.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM);
                if (pipeSysParam != null)
                {
                    string val = pipeSysParam.AsValueString();
                    if (!string.IsNullOrEmpty(val)) return val;
                }
            }
            catch { }

            try
            {
                var ductSysParam = e.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM);
                if (ductSysParam != null)
                {
                    string val = ductSysParam.AsValueString();
                    if (!string.IsNullOrEmpty(val)) return val;
                }
            }
            catch { }

            try
            {
                var elecParam = e.get_Parameter(BuiltInParameter.RBS_ELEC_CIRCUIT_NAME);
                if (elecParam != null)
                {
                    string val = elecParam.AsString();
                    if (!string.IsNullOrEmpty(val)) return val;
                }
            }
            catch { }

            return "—";
        }

        private static string GetSizeString(Element e)
        {
            if (e is InsulationLiningBase insulation)
            {
                try
                {
                    double thk = insulation.Thickness;
                    if (thk > 0) return $"Thk: {thk * 304.8:N0}mm";
                }
                catch { }

                var pThk = FindParameter(e, "Insulation Thickness")
                        ?? FindParameter(e, "Thickness");
                if (pThk != null && pThk.HasValue)
                    return $"Thk: {pThk.AsValueString()}";
            }

            var w = e.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM);
            var h = e.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM);
            if (w != null && h != null && w.HasValue && h.HasValue)
                return $"{w.AsDouble() * 304.8:N0} × {h.AsDouble() * 304.8:N0}mm";

            var d = e.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)
                 ?? e.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM);
            if (d != null && d.HasValue)
                return $"Ø {d.AsDouble() * 304.8:N0}mm";

            return "—";
        }

        private static Parameter? FindParameter(Element e, string name)
        {
            try
            {
                foreach (Parameter p in e.Parameters)
                {
                    if (string.Equals(p.Definition?.Name, name, StringComparison.OrdinalIgnoreCase))
                        return p;
                }
            }
            catch { }
            return null;
        }

        private static string GetLevelOffset(Element e)
        {
            string lvl    = e.get_Parameter(BuiltInParameter.FAMILY_LEVEL_PARAM)?.AsValueString() ?? "—";
            var    offset = e.get_Parameter(BuiltInParameter.INSTANCE_ELEVATION_PARAM)
                         ?? e.get_Parameter(BuiltInParameter.RBS_OFFSET_PARAM);
            string off    = offset != null && offset.HasValue ? $"+{offset.AsDouble() * 304.8:N0}mm" : "";
            return $"{lvl} / {off}";
        }
    }
}

