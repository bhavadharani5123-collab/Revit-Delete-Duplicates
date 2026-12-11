using Autodesk.Revit.DB;
using Delete_Duplicates.Models;

namespace Delete_Duplicates.Services
{
    /// <summary>
    /// Single Responsibility: knows only how to build a DuplicatePair
    /// from two confirmed duplicate Revit elements.
    /// </summary>
    public interface IPairBuilder
    {
        DuplicatePair Build(Element original, Element duplicate, string category, bool reversed);
    }
}
