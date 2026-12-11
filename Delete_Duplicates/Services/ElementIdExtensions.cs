using System;
using System.Reflection;
using Autodesk.Revit.DB;

namespace Autodesk.Revit.DB
{
    /// <summary>
    /// Extension methods for ElementId to support multi-version compilation and runtime compatibility (Revit 2021 - 2026).
    /// </summary>
    public static class ElementIdExtensions
    {
        private static readonly PropertyInfo? ValueProperty = typeof(ElementId).GetProperty("Value", BindingFlags.Public | BindingFlags.Instance);
        private static readonly PropertyInfo? IntegerValueProperty = typeof(ElementId).GetProperty("IntegerValue", BindingFlags.Public | BindingFlags.Instance);
        private static readonly ConstructorInfo? LongCtor = typeof(ElementId).GetConstructor(new[] { typeof(long) });
        private static readonly ConstructorInfo? IntCtor = typeof(ElementId).GetConstructor(new[] { typeof(int) });

        /// <summary>
        /// Gets the underlying integer/long value of the ElementId in a version-agnostic way.
        /// Compatible with Revit 2021-2023 (IntegerValue) and Revit 2024-2026 (Value).
        /// </summary>
        public static long GetIdValue(this ElementId? id)
        {
            if (id == null) return -1;

            if (ValueProperty != null)
            {
                var val = ValueProperty.GetValue(id);
                if (val is long l) return l;
                if (val is int i) return i;
            }

            if (IntegerValueProperty != null)
            {
                var val = IntegerValueProperty.GetValue(id);
                if (val is int i) return i;
                if (val is long l) return l;
            }

            return -1;
        }

        /// <summary>
        /// Creates an ElementId from a long value in a version-agnostic way.
        /// </summary>
        public static ElementId CreateElementId(long idValue)
        {
            if (LongCtor != null)
            {
                if (LongCtor.Invoke(new object[] { idValue }) is ElementId eid)
                    return eid;
            }

            if (IntCtor != null)
            {
                if (IntCtor.Invoke(new object[] { (int)idValue }) is ElementId eid)
                    return eid;
            }

            return ElementId.InvalidElementId;
        }

        private static readonly MethodInfo? GetDependentElementsMethod = typeof(Element).GetMethod("GetDependentElements", new[] { typeof(ElementFilter) });

        /// <summary>
        /// Version-safe retrieval of dependent elements across Revit 2021-2026.
        /// </summary>
        public static IList<ElementId> GetDependentElementIds(this Element? element, ElementFilter? filter = null)
        {
            if (element == null) return Array.Empty<ElementId>();
            try
            {
                if (GetDependentElementsMethod != null)
                {
                    var result = GetDependentElementsMethod.Invoke(element, new object?[] { filter });
                    if (result is IList<ElementId> list) return list;
                }
            }
            catch { }
            return Array.Empty<ElementId>();
        }
    }
}
