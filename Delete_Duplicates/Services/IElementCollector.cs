using Autodesk.Revit.DB;
using Delete_Duplicates.Models;
using System.Collections.Generic;

namespace Delete_Duplicates.Services
{
    /// <summary>
    /// Single Responsibility: knows only how to collect elements from Revit.
    /// Interface Segregation: callers see Collect with native ElementId category IDs.
    /// </summary>
    public interface IElementCollector
    {
        IReadOnlyList<Element> Collect(IEnumerable<ElementId> categoryIds, ScanScope scope);
        IReadOnlyList<Element> Collect(IEnumerable<string> categories, ScanScope scope);
    }
}
