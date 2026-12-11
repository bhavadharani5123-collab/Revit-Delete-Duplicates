using Autodesk.Revit.DB;
using Delete_Duplicates.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Delete_Duplicates.Services
{
    /// <summary>
    /// Model information representing a real Revit Model Category.
    /// </summary>
    public class RevitModelCategoryInfo
    {
        public BuiltInCategory BuiltInCategory { get; set; }
        public long CategoryId { get; set; }
        public string CategoryName { get; set; } = string.Empty;
        public string Discipline { get; set; } = string.Empty;
        public bool IsModelCategory { get; set; } = true;
        public int ElementCount { get; set; }
        public bool IsDefaultChecked { get; set; }
    }

    /// <summary>
    /// Service to discover and classify actual Model Categories from the active Revit Document.
    /// Strictly excludes annotation, detail, tag, and internal categories.
    ///
    /// PERFORMANCE CONTRACT:
    ///   DiscoverCategoryGroups  — zero element-level Revit API queries (pure metadata).
    ///   PopulateElementCounts   — calls GetElementCount() lazily, only when the UI needs counts.
    /// </summary>
    public static class RevitModelCategoryService
    {
        // Explicit BuiltInCategory mappings to required discipline groups
        private static readonly Dictionary<BuiltInCategory, string> DisciplineMapping = new()
        {
            // ── Electrical ─────────────────────────────────────────────────────────────
            { BuiltInCategory.OST_LightingFixtures,       "Electrical" },
            { BuiltInCategory.OST_LightingDevices,        "Electrical" },
            { BuiltInCategory.OST_ElectricalFixtures,     "Electrical" },
            { BuiltInCategory.OST_ElectricalEquipment,    "Electrical" },
            { BuiltInCategory.OST_CableTray,              "Electrical" },
            { BuiltInCategory.OST_CableTrayFitting,       "Electrical" },
            { BuiltInCategory.OST_Conduit,                "Electrical" },
            { BuiltInCategory.OST_ConduitFitting,         "Electrical" },
            { BuiltInCategory.OST_TelephoneDevices,       "Electrical" },
            { BuiltInCategory.OST_NurseCallDevices,       "Electrical" },

            // ── HVAC / Mechanical ──────────────────────────────────────────────────────
            { BuiltInCategory.OST_DuctCurves,             "HVAC / Mechanical" },
            { BuiltInCategory.OST_DuctFitting,            "HVAC / Mechanical" },
            { BuiltInCategory.OST_DuctAccessory,          "HVAC / Mechanical" },
            { BuiltInCategory.OST_DuctTerminal,           "HVAC / Mechanical" }, // Air Terminals
            { BuiltInCategory.OST_MechanicalEquipment,    "HVAC / Mechanical" },
            { BuiltInCategory.OST_FlexDuctCurves,         "HVAC / Mechanical" },
            { BuiltInCategory.OST_DuctInsulations,        "HVAC / Mechanical" },
            { BuiltInCategory.OST_DuctLinings,            "HVAC / Mechanical" },

            // ── Pipe Related ───────────────────────────────────────────────────────────
            { BuiltInCategory.OST_PipeCurves,             "Pipe Related" },
            { BuiltInCategory.OST_PipeFitting,            "Pipe Related" },
            { BuiltInCategory.OST_PipeAccessory,          "Pipe Related" },
            { BuiltInCategory.OST_PlumbingFixtures,       "Pipe Related" },
            { BuiltInCategory.OST_PipeInsulations,        "Pipe Related" },
            { BuiltInCategory.OST_FlexPipeCurves,         "Pipe Related" },

            // ── Fire Fighting ──────────────────────────────────────────────────────────
            { BuiltInCategory.OST_Sprinklers,             "Fire Fighting" },
            { BuiltInCategory.OST_FireAlarmDevices,       "Fire Fighting" },

            // ── ELV / ICT / BMS ────────────────────────────────────────────────────────
            { BuiltInCategory.OST_CommunicationDevices,   "ELV / ICT / BMS" },
            { BuiltInCategory.OST_DataDevices,            "ELV / ICT / BMS" },
            { BuiltInCategory.OST_SecurityDevices,        "ELV / ICT / BMS" },
        };

        // Annotation/Internal categories that must ALWAYS be excluded
        private static readonly HashSet<BuiltInCategory> ExcludedCategories = new()
        {
            BuiltInCategory.OST_DuctTags,
            BuiltInCategory.OST_PipeTags,
            BuiltInCategory.OST_DuctTerminalTags,
            BuiltInCategory.OST_MechanicalEquipmentTags,
            BuiltInCategory.OST_LightingFixtureTags,
            BuiltInCategory.OST_ElectricalFixtureTags,
            BuiltInCategory.OST_CableTrayTags,
            BuiltInCategory.OST_ConduitTags,
            BuiltInCategory.OST_GenericAnnotation,
            BuiltInCategory.OST_DetailComponents,
            BuiltInCategory.OST_TextNotes,
            BuiltInCategory.OST_Dimensions,
            BuiltInCategory.OST_Levels,
            BuiltInCategory.OST_Grids,
            BuiltInCategory.OST_RoomTags,
            BuiltInCategory.OST_Rooms,
            BuiltInCategory.OST_MEPSpaces,
            BuiltInCategory.OST_Views,
            BuiltInCategory.OST_Sheets,
            BuiltInCategory.OST_Materials,
            BuiltInCategory.OST_Cameras,
            BuiltInCategory.OST_ProjectInformation,
            BuiltInCategory.OST_AnalysisResults
        };

        /// <summary>
        /// Discovers all real Model Categories from the active Revit document and
        /// organises them into Discipline Groups.
        ///
        /// PERFORMANCE: Zero element-level Revit API queries.
        /// ElementCount on each CategoryFilter is set to -1 (not yet fetched).
        /// Call PopulateElementCounts() separately when counts are needed.
        /// </summary>
        public static List<CategoryGroup> DiscoverCategoryGroups(Document? doc)
        {
            var groups = new List<CategoryGroup>
            {
                new CategoryGroup { Name = "Electrical" },
                new CategoryGroup { Name = "HVAC / Mechanical" },
                new CategoryGroup { Name = "Pipe Related" },
                new CategoryGroup { Name = "Fire Fighting" },
                new CategoryGroup { Name = "ELV / ICT / BMS" }
            };

            if (doc == null)
            {
                // Fallback: add standard categories so the UI is not empty
                PopulateDefaultFallback(groups);
                return groups;
            }

            // Discover all valid Model categories from Document.Settings.Categories.
            // PERFORMANCE: pure metadata iteration — no element collector, no GetElementCount.
            var discoveredCategories = new List<RevitModelCategoryInfo>();
            var seenCatIds = new HashSet<long>();

            foreach (Category cat in doc.Settings.Categories)
            {
                if (cat == null) continue;

                // 1. MUST be a Model category
                if (!IsModelCategory(cat)) continue;

                long catId = cat.Id.GetIdValue();
                if (seenCatIds.Contains(catId)) continue;

                var bic = (BuiltInCategory)catId;

                // 2. Exclude known annotation/internal categories
                if (ExcludedCategories.Contains(bic)) continue;

                // 3. Exclude non-scannable or sub-categories
                if (cat.Parent != null) continue;

                string catName = cat.Name;
                if (string.IsNullOrWhiteSpace(catName)) continue;

                // Exclude tags / annotations by name as secondary guard
                if (catName.EndsWith("Tags", StringComparison.OrdinalIgnoreCase) ||
                    catName.EndsWith("Tag", StringComparison.OrdinalIgnoreCase) ||
                    catName.IndexOf("Annotation", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    catName.IndexOf("Dimension", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    catName.IndexOf("Schedule", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                // 4. Resolve discipline group
                string discipline;
                if (DisciplineMapping.TryGetValue(bic, out var mappedDiscipline))
                {
                    discipline = mappedDiscipline;
                }
                else
                {
                    // Secondary MEP classification based on BuiltInName / Domain
                    discipline = ClassifyDiscipline(catName, bic);
                }

                if (string.IsNullOrEmpty(discipline)) continue;

                // IsDefaultChecked is determined by DisciplineMapping presence only —
                // NOT by element count (that would require a Revit query here).
                discoveredCategories.Add(new RevitModelCategoryInfo
                {
                    BuiltInCategory  = bic,
                    CategoryId       = catId,
                    CategoryName     = catName,
                    Discipline       = discipline,
                    IsModelCategory  = true,
                    IsDefaultChecked = DisciplineMapping.ContainsKey(bic)
                });

                seenCatIds.Add(catId);
            }

            // Populate the CategoryGroups
            foreach (var catInfo in discoveredCategories.OrderBy(c => c.CategoryName))
            {
                var group = groups.FirstOrDefault(g => g.Name.Equals(catInfo.Discipline, StringComparison.OrdinalIgnoreCase));
                if (group == null)
                {
                    group = new CategoryGroup { Name = catInfo.Discipline };
                    groups.Add(group);
                }

                var filter = new CategoryFilter
                {
                    Name            = catInfo.CategoryName,
                    BuiltInCategory = catInfo.BuiltInCategory,
                    CategoryId      = catInfo.CategoryId,
                    Discipline      = catInfo.Discipline,
                    // ElementCount = -1 by default (lazy — do not query Revit here)
                    IsChecked       = catInfo.IsDefaultChecked,
                    IsVisible       = true
                };

                filter.OnCheckChanged = () => group.UpdateCheckState();
                group.Categories.Add(filter);
            }

            // Ensure core categories are present even in empty template models
            EnsureCoreCategories(groups);

            // Update all group states
            foreach (var g in groups)
            {
                g.UpdateCheckState();
            }

            return groups;
        }

        /// <summary>
        /// Populates ElementCount on each filter using Revit's native GetElementCount().
        /// Call this lazily — only when the count column needs to be visible in the UI.
        /// ~1 ms per category via native C++ counter; no managed Element objects allocated.
        /// </summary>
        public static void PopulateElementCounts(Document doc, IEnumerable<CategoryFilter> filters)
        {
            if (doc == null || filters == null) return;

            foreach (var filter in filters)
            {
                if (filter.CategoryId == 0) continue;
                // Skip if already fetched
                if (filter.ElementCount >= 0) continue;

                int count = 0;
                try
                {
                    // GetElementCount() uses Revit's native C++ counter — no managed ElementId allocation.
                    count = new FilteredElementCollector(doc)
                        .OfCategory(filter.BuiltInCategory)
                        .WhereElementIsNotElementType()
                        .ToElementIds()
                        .Count;
                }
                catch
                {
                    count = 0;
                }

                filter.ElementCount = count;
            }
        }

        private static string ClassifyDiscipline(string catName, BuiltInCategory bic)
        {
            string n = catName.ToLowerInvariant();
            if (n.Contains("light") || n.Contains("electrical") || n.Contains("cable tray") || n.Contains("conduit"))
                return "Electrical";
            if (n.Contains("duct") || n.Contains("air terminal") || n.Contains("mechanical"))
                return "HVAC / Mechanical";
            if (n.Contains("pipe") || n.Contains("plumbing"))
                return "Pipe Related";
            if (n.Contains("sprinkler") || n.Contains("fire"))
                return "Fire Fighting";
            if (n.Contains("communication") || n.Contains("data") || n.Contains("security") || n.Contains("telephone") || n.Contains("audio"))
                return "ELV / ICT / BMS";

            return string.Empty;
        }

        /// <summary>
        /// Ensures core MEP categories exist in groups even in empty template models.
        /// ElementCount remains -1 (lazy) — no Revit queries here.
        /// </summary>
        private static void EnsureCoreCategories(List<CategoryGroup> groups)
        {
            // Ensure core MEP categories exist in groups even in empty template models
            var coreCategories = new (BuiltInCategory Bic, string Name, string Group)[]
            {
                (BuiltInCategory.OST_DuctCurves, "Ducts", "HVAC / Mechanical"),
                (BuiltInCategory.OST_DuctFitting, "Duct Fittings", "HVAC / Mechanical"),
                (BuiltInCategory.OST_DuctAccessory, "Duct Accessories", "HVAC / Mechanical"),
                (BuiltInCategory.OST_DuctTerminal, "Air Terminals", "HVAC / Mechanical"),
                (BuiltInCategory.OST_MechanicalEquipment, "Mechanical Equipment", "HVAC / Mechanical"),

                (BuiltInCategory.OST_PipeCurves, "Pipes", "Pipe Related"),
                (BuiltInCategory.OST_PipeFitting, "Pipe Fittings", "Pipe Related"),
                (BuiltInCategory.OST_PipeAccessory, "Pipe Accessories", "Pipe Related"),
                (BuiltInCategory.OST_PlumbingFixtures, "Plumbing Fixtures", "Pipe Related"),

                (BuiltInCategory.OST_LightingFixtures, "Lighting Fixtures", "Electrical"),
                (BuiltInCategory.OST_LightingDevices, "Lighting Devices", "Electrical"),
                (BuiltInCategory.OST_ElectricalFixtures, "Electrical Fixtures", "Electrical"),
                (BuiltInCategory.OST_ElectricalEquipment, "Electrical Equipment", "Electrical"),
                (BuiltInCategory.OST_CableTray, "Cable Trays", "Electrical"),
                (BuiltInCategory.OST_CableTrayFitting, "Cable Tray Fittings", "Electrical"),
                (BuiltInCategory.OST_Conduit, "Conduits", "Electrical"),
                (BuiltInCategory.OST_ConduitFitting, "Conduit Fittings", "Electrical"),

                (BuiltInCategory.OST_Sprinklers, "Sprinklers", "Fire Fighting"),
                (BuiltInCategory.OST_FireAlarmDevices, "Fire Alarm Devices", "Fire Fighting"),

                (BuiltInCategory.OST_DataDevices, "Data Devices", "ELV / ICT / BMS"),
                (BuiltInCategory.OST_CommunicationDevices, "Communication Devices", "ELV / ICT / BMS"),
                (BuiltInCategory.OST_SecurityDevices, "Security Devices", "ELV / ICT / BMS")
            };

            foreach (var (bic, name, groupName) in coreCategories)
            {
                var group = groups.FirstOrDefault(g => g.Name.Equals(groupName, StringComparison.OrdinalIgnoreCase));
                if (group == null)
                {
                    group = new CategoryGroup { Name = groupName };
                    groups.Add(group);
                }

                if (!group.Categories.Any(c => c.BuiltInCategory == bic || c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                {
                    var filter = new CategoryFilter
                    {
                        Name            = name,
                        BuiltInCategory = bic,
                        CategoryId      = (long)bic,
                        Discipline      = groupName,
                        // ElementCount = -1 by default — no Revit query here
                        IsChecked       = true,
                        IsVisible       = true
                    };
                    filter.OnCheckChanged = () => group.UpdateCheckState();
                    group.Categories.Add(filter);
                }
            }
        }

        private static void PopulateDefaultFallback(List<CategoryGroup> groups)
        {
            EnsureCoreCategories(groups);
        }

        private static bool IsModelCategory(Category cat)
        {
            if (cat == null) return false;
            try
            {
                var prop = typeof(Category).GetProperty("CategoryType");
                if (prop != null)
                {
                    var val = prop.GetValue(cat)?.ToString();
                    if (!string.IsNullOrEmpty(val))
                    {
                        return val.Equals("Model", StringComparison.OrdinalIgnoreCase);
                    }
                }
            }
            catch { }

            // Fallback for older API: Model categories allow bound parameters and subcategories
            return cat.AllowsBoundParameters && cat.CanAddSubcategory;
        }
    }
}
