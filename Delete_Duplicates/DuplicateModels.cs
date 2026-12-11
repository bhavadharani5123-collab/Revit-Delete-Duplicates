using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Linq;
using System;

namespace Delete_Duplicates.Models
{
    public class DuplicatePair : INotifyPropertyChanged
    {
        private bool _isSelected;

        public bool IsSelected
        {
            get => _isSelected;
            set { _isSelected = value; OnPropertyChanged(); }
        }

        private string _keepId = "";
        private string _deleteId = "";

        /// <summary>
        /// ID of the element to KEEP (Protected, never deleted).
        /// </summary>
        public string KeepId
        {
            get => _keepId;
            set
            {
                _keepId = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(OriginalId));
            }
        }

        /// <summary>
        /// ID of the element to DELETE.
        /// </summary>
        public string DeleteId
        {
            get => _deleteId;
            set
            {
                _deleteId = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DuplicateId));
            }
        }

        /// <summary>
        /// Legacy alias for KeepId.
        /// </summary>
        public string OriginalId
        {
            get => _keepId;
            set
            {
                _keepId = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(KeepId));
            }
        }

        /// <summary>
        /// Legacy alias for DeleteId.
        /// </summary>
        public string DuplicateId
        {
            get => _deleteId;
            set
            {
                _deleteId = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DeleteId));
            }
        }

        public string Category { get; set; } = "";
        public string SystemName { get; set; } = "";

        // Extended signature data for the detail panel
        public string StartXYZ { get; set; } = "";
        public string EndXYZ { get; set; } = "";
        public string WidthHeight { get; set; } = "";
        public string Length { get; set; } = "";
        public string System { get; set; } = "";
        public string LevelOffset { get; set; } = "";
        public bool IsDirectionReversed { get; set; }

        // Grid display properties
        public string FamilyType { get; set; } = "";
        public string FamilyClassification { get; set; } = "";
        public string Level { get; set; } = "";
        public string DistanceDifference { get; set; } = "";
        public string DeleteStatus { get; set; } = "";

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class CategoryFilter : INotifyPropertyChanged
    {
        private bool _isChecked;
        private int _elementCount = -1; // -1 = not yet fetched (lazy)
        private int _duplicateCount;

        public string Name { get; set; } = "";
        public Autodesk.Revit.DB.BuiltInCategory BuiltInCategory { get; set; }
        public long CategoryId { get; set; }
        public string Discipline { get; set; } = "";

        /// <summary>
        /// Actual Revit elements available in the model.
        /// -1 means not yet fetched (populated lazily via PopulateElementCounts).
        /// </summary>
        public int ElementCount
        {
            get => _elementCount;
            set { _elementCount = value; OnPropertyChanged(); }
        }

        /// <summary>
        /// Confirmed duplicate elements found after the last scan.
        /// </summary>
        public int DuplicateCount
        {
            get => _duplicateCount;
            set { _duplicateCount = value; OnPropertyChanged(); }
        }

        private bool _isVisible = true;
        public bool IsVisible
        {
            get => _isVisible;
            set { _isVisible = value; OnPropertyChanged(); }
        }

        public Action? OnCheckChanged;

        public bool IsChecked
        {
            get => _isChecked;
            set 
            { 
                if (_isChecked != value)
                {
                    _isChecked = value; 
                    OnPropertyChanged(); 
                    OnCheckChanged?.Invoke();
                }
            }
        }

        public void SetIsCheckedWithoutNotifyGroup(bool value)
        {
            if (_isChecked != value)
            {
                _isChecked = value; 
                OnPropertyChanged(nameof(IsChecked));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class CategoryGroup : INotifyPropertyChanged
    {
        public string Name { get; set; } = "";

        /// <summary>
        /// Number of checked (selected) subcategories in this group.
        /// </summary>
        public int SelectedCount => Categories.Count(c => c.IsChecked);

        private bool _isVisible = true;
        public bool IsVisible
        {
            get => _isVisible;
            set { _isVisible = value; OnPropertyChanged(); }
        }

        private bool _isExpanded = false;
        public bool IsExpanded
        {
            get => _isExpanded;
            set { _isExpanded = value; OnPropertyChanged(); }
        }

        public System.Collections.ObjectModel.ObservableCollection<CategoryFilter> Categories { get; } = new();

        private bool? _isChecked = false;
        public bool? IsChecked
        {
            get => _isChecked;
            set
            {
                if (_isChecked != value)
                {
                    _isChecked = value;
                    OnPropertyChanged();

                    if (value.HasValue)
                    {
                        foreach (var cat in Categories)
                        {
                            // Avoid feedback loop
                            cat.SetIsCheckedWithoutNotifyGroup(value.Value);
                        }
                    }
                    OnPropertyChanged(nameof(SelectedCount));
                }
            }
        }

        public void UpdateCheckState()
        {
            if (Categories.Count == 0) return;
            bool allChecked = Categories.All(c => c.IsChecked);
            bool noneChecked = Categories.All(c => !c.IsChecked);

            bool? newState = null;
            if (allChecked) newState = true;
            else if (noneChecked) newState = false;

            if (_isChecked != newState)
            {
                _isChecked = newState;
                OnPropertyChanged(nameof(IsChecked));
            }
            OnPropertyChanged(nameof(SelectedCount));
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class LogMessage
    {
        public string Text { get; set; } = "";
        public LogMessageType Type { get; set; }
    }

    public enum LogMessageType
    {
        Success,
        Warning,
        Info
    }

    public class ConnectorOverlap : INotifyPropertyChanged
    {
        public string Name { get; set; } = "";
        public double Percentage { get; set; }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class SafeDeleteCheck : INotifyPropertyChanged
    {
        public string Text { get; set; } = "";
        public bool IsPassed { get; set; }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public enum ToleranceMode
    {
        Strict,
        Default,
        Loose
    }

    public enum ScanScope
    {
        EntireModel,
        ActiveView,
        SelectedElements
    }
}
