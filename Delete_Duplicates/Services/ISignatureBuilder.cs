using Autodesk.Revit.DB;

namespace Delete_Duplicates.Services
{
    /// <summary>
    /// Single Responsibility: converts an element's geometry into a
    /// deterministic spatial hash key for O(1) bucket lookup.
    /// </summary>
    public interface ISignatureBuilder
    {
        /// <returns>A string key, or null if the element has no spatial location.</returns>
        string? BuildKey(Element element, double toleranceFt);
    }
}
