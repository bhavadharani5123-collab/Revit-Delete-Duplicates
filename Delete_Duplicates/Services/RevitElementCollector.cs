using Autodesk.Revit.DB;
using Delete_Duplicates.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Delete_Duplicates.Services
{
    /// <summary>
    /// Collects real Model Category elements from Revit using native ElementIds or exact category names.
    /// Eliminates fuzzy matching.
    /// </summary>
    public sealed class RevitElementCollector : IElementCollector
    {
        private readonly Document _doc;
        private readonly ElementId _activeViewId;
        private readonly ICollection<ElementId> _selectedIds;

        public RevitElementCollector(Document doc, ElementId activeViewId, ICollection<ElementId> selectedIds)
        {
            _doc = doc;
            _activeViewId = activeViewId;
            _selectedIds = selectedIds ?? new List<ElementId>();
        }

        public IReadOnlyList<Element> Collect(IEnumerable<ElementId> categoryIds, ScanScope scope)
        {
            var catIdList = categoryIds?.Where(id => id != null && id != ElementId.InvalidElementId).ToList() 
                            ?? new List<ElementId>();
            if (catIdList.Count == 0) return new List<Element>();

            var filter = new ElementMulticategoryFilter(catIdList);

                return (scope == ScanScope.SelectedElements
                    ? new FilteredElementCollector(_doc, _selectedIds).WherePasses(filter)
                    : ((scope == ScanScope.EntireModel || _activeViewId == ElementId.InvalidElementId)
                        ? new FilteredElementCollector(_doc).WherePasses(filter)
                        : new FilteredElementCollector(_doc, _activeViewId).WherePasses(filter)))
                    .WhereElementIsNotElementType()
                    .ToElements()
                    .GroupBy(e => e.Id.GetIdValue())
                    .Select(g => g.First())
                    .ToList();
        }

        public IReadOnlyList<Element> Collect(IEnumerable<string> categories, ScanScope scope)
        {
            var elementIds = new List<ElementId>();
            foreach (var name in categories)
            {
                if (string.IsNullOrWhiteSpace(name)) continue;

                if (long.TryParse(name, out long idVal))
                {
                    elementIds.Add(ElementIdExtensions.CreateElementId(idVal));
                    continue;
                }

                if (_doc != null)
                {
                    try
                    {
                        var cat = _doc.Settings.Categories.get_Item(name);
                        if (cat != null)
                        {
                            elementIds.Add(cat.Id);
                            continue;
                        }
                    }
                    catch { }
                }
            }

            return Collect(elementIds, scope);
        }
    }
}
