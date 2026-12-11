using Autodesk.Revit.DB;
using System;

namespace Delete_Duplicates.Services
{
    /// <summary>
    /// Helper service to detect whether an element contains meaningful curve/arc geometry
    /// and to extract its model-space geometry signature.
    /// </summary>
    public static class CurveGeometryDetector
    {
        /// <summary>
        /// Determines whether a Revit element contains meaningful curve or arc geometry
        /// (e.g. LocationCurve MEP elements, or curved lighting fixtures/equipment).
        /// </summary>
        public static bool ContainsMeaningfulCurveGeometry(Element element)
        {
            if (element == null) return false;

            // 1. Direct LocationCurve elements (Ducts, Pipes, Conduits, Cable Trays)
            if (element.Location is LocationCurve lc && lc.Curve != null)
            {
                return true;
            }

            // 2. Extract model-space geometry to check for curves/solids/meshes
            try
            {
                var sig = GeometrySignatureBuilder.Extract(element);
                return sig.HasGeometry;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Builds the complete model-space geometry signature for a Revit element.
        /// </summary>
        public static ElementGeometrySignature BuildGeometrySignature(Element element)
        {
            return GeometrySignatureBuilder.Extract(element);
        }
    }
}
