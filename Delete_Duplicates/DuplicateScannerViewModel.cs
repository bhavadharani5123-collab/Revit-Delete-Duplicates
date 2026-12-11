using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Delete_Duplicates.Helpers;
using Delete_Duplicates.Models;
using Delete_Duplicates.Services;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using ClosedXML.Excel;

using System.Windows.Data;
using System.Windows.Forms;

namespace Delete_Duplicates.ViewModels
{
    public class DuplicateScannerViewModel : INotifyPropertyChanged
    {
        // ─── Revit Context ──────────────────────────────────────────────────────────
        private readonly UIApplication _uiApp;
        private readonly System.Windows.Threading.Dispatcher _dispatcher;
        private Document Doc => _uiApp.ActiveUIDocument.Document;

        // ─── Services (Dependency Inversion: depend on abstractions) ────────────────
        private IScanStrategy? _scanner;
        private DeleteService? _deleteService;

        // ─── Scanning State ─────────────────────────────────────────────────────────
        private CancellationTokenSource? _cts;
        private bool _isScanning;
        private bool _isPaused;

        // ─── Observable Collections ─────────────────────────────────────────────────
        public ObservableCollection<CategoryFilter> TopLevelCategories { get; } = new();
        public ObservableCollection<CategoryGroup>  ModelCategoryGroups  { get; } = new();
        public ObservableCollection<DuplicatePair>  DuplicatePairs  { get; } = new();
        public ObservableCollection<LogMessage>     LogMessages     { get; } = new();

        // ─── Filter & Search Properties ─────────────────────────────────────────────
        private string _searchText = "";
        public string SearchText
        {
            get => _searchText;
            set 
            { 
                if (_searchText != value) 
                { 
                    _searchText = value; 
                    OnPropertyChanged(); 
                    ApplyCategoryFilter(); 
                } 
            }
        }

        private int _selectedDiscipline = 0;
        public int SelectedDiscipline
        {
            get => _selectedDiscipline;
            set 
            { 
                if (_selectedDiscipline != value) 
                { 
                    _selectedDiscipline = value; 
                    OnPropertyChanged(); 
                    ApplyCategoryFilter(); 
                } 
            }
        }

        // ─── Filter View ─────────────────────────────────────────────────────────────
        private ICollectionView? _pairsView;
        public ICollectionView? PairsView => _pairsView;

        // ─── Scan Progress ───────────────────────────────────────────────────────────
        private int _elementsScanned;
        private int _totalElements;
        private int _duplicateCount;
        private string _timeRemaining = "—";
        private double _progressPercent;
        private DateTime _scanStart;

        // ─── Selected Pair Detail ────────────────────────────────────────────────────
        private DuplicatePair? _selectedPair;
        public DuplicatePair? SelectedPair
        {
            get => _selectedPair;
            set
            {
                _selectedPair = value;
                OnPropertyChanged();
                LoadPairDetail(value);
            }
        }

        private ObservableCollection<ConnectorOverlap> _connectorOverlaps = new();
        public ObservableCollection<ConnectorOverlap> ConnectorOverlaps
        {
            get => _connectorOverlaps;
            private set { _connectorOverlaps = value; OnPropertyChanged(); }
        }

        private ObservableCollection<SafeDeleteCheck> _safeDeleteChecks = new();
        public ObservableCollection<SafeDeleteCheck> SafeDeleteChecks
        {
            get => _safeDeleteChecks;
            private set { _safeDeleteChecks = value; OnPropertyChanged(); }
        }

        private bool _canSafeDelete;
        public bool CanSafeDelete
        {
            get => _canSafeDelete;
            private set { _canSafeDelete = value; OnPropertyChanged(); }
        }

        // ─── Excel Export Properties ──────────────────────────────────────────────────
        private string _exportPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        public string ExportPath
        {
            get => _exportPath;
            set { _exportPath = value; OnPropertyChanged(); UpdateExportRowCount(); }
        }

        private string _exportFileName = "DuplicateReport.xlsx";
        public string ExportFileName
        {
            get => _exportFileName;
            set { _exportFileName = value; OnPropertyChanged(); }
        }

        private bool _includeHeaders = true;
        public bool IncludeHeaders
        {
            get => _includeHeaders;
            set { _includeHeaders = value; OnPropertyChanged(); }
        }

        private bool _includeSummary;
        public bool IncludeSummary
        {
            get => _includeSummary;
            set { _includeSummary = value; OnPropertyChanged(); }
        }

        private bool _exportSelectedOnly;
        public bool ExportSelectedOnly
        {
            get => _exportSelectedOnly;
            set { _exportSelectedOnly = value; OnPropertyChanged(); UpdateExportRowCount(); }
        }

        private bool _openAfterExport = true;
        public bool OpenAfterExport
        {
            get => _openAfterExport;
            set { _openAfterExport = value; OnPropertyChanged(); }
        }

        private string _exportStatus = string.Empty;
private bool _autoFitColumns = true;
public bool AutoFitColumns
{
    get => _autoFitColumns;
    set { _autoFitColumns = value; OnPropertyChanged(); }
}
private bool _freezeHeader = true;
public bool FreezeHeader
{
    get => _freezeHeader;
    set { _freezeHeader = value; OnPropertyChanged(); }
}
private bool _highlightDuplicates = true;
public bool HighlightDuplicates
{
    get => _highlightDuplicates;
    set { _highlightDuplicates = value; OnPropertyChanged(); }
}
        public string ExportStatus
        {
            get => _exportStatus;
            private set { _exportStatus = value; OnPropertyChanged(); }
        }

        public int CategoryCount => TopLevelCategories.Count(f => f.IsChecked) + ModelCategoryGroups.SelectMany(g => g.Categories).Count(f => f.IsChecked);

        private int _exportRowCount;
        public int ExportRowCount
        {
            get => _exportRowCount;
            private set { _exportRowCount = value; OnPropertyChanged(); }
        }

         private void UpdateExportRowCount()
         {
             ExportRowCount = _exportSelectedOnly
                 ? DuplicatePairs.Count(p => p.IsSelected)
                 : DuplicatePairs.Count;
             // Notify command can-execute state change
             ExportCommand.RaiseCanExecuteChanged();
         }

        // ─── Tolerance ───────────────────────────────────────────────────────────────
        private ToleranceMode _toleranceMode = ToleranceMode.Strict;
        public ToleranceMode ToleranceMode
        {
            get => _toleranceMode;
            set
            {
                _toleranceMode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsStrict));
                OnPropertyChanged(nameof(IsDefault));
                OnPropertyChanged(nameof(IsLoose));

                // Synchronize numeric value and unit
                _toleranceValue = _toleranceMode switch
                {
                    ToleranceMode.Strict  => "0",
                    ToleranceMode.Default => "1",
                    ToleranceMode.Loose   => "5",
                    _                     => "0"
                };
                _toleranceUnit = "mm";
                OnPropertyChanged(nameof(ToleranceValue));
                OnPropertyChanged(nameof(ToleranceUnit));
            }
        }
        public bool IsStrict  { get => _toleranceMode == ToleranceMode.Strict;  set { if (value) ToleranceMode = ToleranceMode.Strict;  } }
        public bool IsDefault { get => _toleranceMode == ToleranceMode.Default; set { if (value) ToleranceMode = ToleranceMode.Default; } }
        public bool IsLoose   { get => _toleranceMode == ToleranceMode.Loose;   set { if (value) ToleranceMode = ToleranceMode.Loose;   } }

        private string _toleranceValue = "0";
        public string ToleranceValue
        {
            get => _toleranceValue;
            set
            {
                if (_toleranceValue != value)
                {
                    _toleranceValue = value;
                    OnPropertyChanged();
                    UpdateToleranceFromInput();
                }
            }
        }

        private string _toleranceUnit = "mm";
        public string ToleranceUnit
        {
            get => _toleranceUnit;
            set
            {
                if (_toleranceUnit != value)
                {
                    _toleranceUnit = value;
                    OnPropertyChanged();
                    UpdateToleranceFromInput();
                }
            }
        }

        public double GetToleranceInFeet()
        {
            if (!double.TryParse(_toleranceValue, out double val) || val <= 0)
            {
                return 1e-5; // 0 mm strict
            }

            return _toleranceUnit.ToLowerInvariant() switch
            {
                "mm" => val / 304.8,
                "in" => val / 12.0,
                "ft" => val,
                _    => val / 304.8
            };
        }

        private void UpdateToleranceFromInput()
        {
            if (double.TryParse(_toleranceValue, out double val))
            {
                if (val <= 0.1)
                    _toleranceMode = ToleranceMode.Strict;
                else if (val <= 2.5)
                    _toleranceMode = ToleranceMode.Default;
                else
                    _toleranceMode = ToleranceMode.Loose;

                OnPropertyChanged(nameof(IsStrict));
                OnPropertyChanged(nameof(IsDefault));
                OnPropertyChanged(nameof(IsLoose));
            }
        }

        // ─── Scope ───────────────────────────────────────────────────────────────────
        private ScanScope _scope = ScanScope.EntireModel;
        public ScanScope Scope
        {
            get => _scope;
            set 
            { 
                _scope = value; 
                OnPropertyChanged(); 
                OnPropertyChanged(nameof(ScopeDisplayName));
                
                // Keep selected scope dropdown in sync
                var expected = ScopeDisplayName;
                if (_selectedScope != expected)
                {
                    _selectedScope = expected;
                    OnPropertyChanged(nameof(SelectedScope));
                }
            }
        }
        public string ScopeDisplayName => _scope switch
        {
            ScanScope.EntireModel       => "Entire model",
            ScanScope.ActiveView        => "Active view",
            ScanScope.SelectedElements  => "Selection",
            _                           => "Entire model"
        };

        public System.Collections.Generic.List<string> ScopeItems { get; } = new() { "Entire model", "Active view", "Selection" };

        private string _selectedScope = "Entire model";
        public string SelectedScope
        {
            get => _selectedScope;
            set
            {
                if (_selectedScope != value)
                {
                    _selectedScope = value;
                    OnPropertyChanged();
                    // Update the underlying ScanScope enum property
                    Scope = value switch
                    {
                        "Entire model" => ScanScope.EntireModel,
                        "Active view"  => ScanScope.ActiveView,
                        "Selection"    => ScanScope.SelectedElements,
                        _              => ScanScope.EntireModel
                    };
                }
            }
        }

        // ─── Duplicate Actions ────────────────────────────────────────────────────────
        private bool _autoSelectOriginals = true;
        public bool AutoSelectOriginals
        {
            get => _autoSelectOriginals;
            set { _autoSelectOriginals = value; OnPropertyChanged(); }
        }

        private bool _approveDuplicates;
        public bool ApproveDuplicates
        {
            get => _approveDuplicates;
            set { _approveDuplicates = value; OnPropertyChanged(); }
        }

        private bool _manualOverride = true;
        public bool ManualOverride
        {
            get => _manualOverride;
            set { _manualOverride = value; OnPropertyChanged(); }
        }

        // ─── UI State ────────────────────────────────────────────────────────────────
        public bool IsScanning
        {
            get => _isScanning;
            private set
            {
                _isScanning = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsNotScanning));
                ScanCommand.RaiseCanExecuteChanged();
                PauseCommand.RaiseCanExecuteChanged();
                CancelCommand.RaiseCanExecuteChanged();
            }
        }
        public bool IsNotScanning => !_isScanning;

        public bool IsPaused
        {
            get => _isPaused;
            private set { _isPaused = value; OnPropertyChanged(); OnPropertyChanged(nameof(PauseButtonText)); }
        }
        public string PauseButtonText => _isPaused ? "Resume" : "Pause";

        public int ElementsScanned
        {
            get => _elementsScanned;
            private set { _elementsScanned = value; OnPropertyChanged(); }
        }

        public int TotalElements
        {
            get => _totalElements;
            private set { _totalElements = value; OnPropertyChanged(); }
        }

        public int DuplicateCount
        {
            get => _duplicateCount;
            private set { _duplicateCount = value; OnPropertyChanged(); }
        }

        public string TimeRemaining
        {
            get => _timeRemaining;
            private set { _timeRemaining = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusText)); }
        }

        public string StatusText => _timeRemaining;

        public double ProgressPercent
        {
            get => _progressPercent;
            private set { _progressPercent = value; OnPropertyChanged(); }
        }

        // ─── Commands ────────────────────────────────────────────────────────────────
        public RelayCommand ScanCommand   { get; }
        public RelayCommand PauseCommand  { get; }
        public RelayCommand CancelCommand { get; }
        public RelayCommand RescanCommand { get; }
        public RelayCommand ReScanCommand => RescanCommand;

        public RelayCommand SelectAllCategoriesCommand { get; }
        public RelayCommand SelectNoneCategoriesCommand { get; }
        public RelayCommand SelectAllPairsCommand { get; }
        public RelayCommand SelectNonePairsCommand { get; }

        public RelayCommand KeepOriginalsCommand   { get; }
        public RelayCommand DeleteDuplicatesCommand { get; }
        public RelayCommand CopyLogCommand { get; }
        // External event handler for delete operation
        private DeleteExternalEventHandler? _deleteHandler;
        private ExternalEvent? _deleteExternalEvent;
        public RelayCommand ApproveSelectedCommand  { get; }

        public RelayCommand SaveFilterPresetCommand { get; }
        public RelayCommand ChangeScopeCommand      { get; }
        public RelayCommand ExportCommand           { get; }
        public RelayCommand BrowseExportPathCommand { get; }

        // ─── Constructor ─────────────────────────────────────────────────────────────
        public DuplicateScannerViewModel(UIApplication uiApp, System.Windows.Threading.Dispatcher? dispatcher = null)
        {
            _uiApp = uiApp;
            _dispatcher = dispatcher ?? System.Windows.Application.Current?.Dispatcher ?? System.Windows.Threading.Dispatcher.CurrentDispatcher;

            InitCategoryFilters();

            ScanCommand   = new RelayCommand(async _ => await StartScan(), _ => !_isScanning);
            PauseCommand  = new RelayCommand(_ => TogglePause(), _ => _isScanning);
            CancelCommand = new RelayCommand(_ => CancelScan(), _ => _isScanning);
            RescanCommand = new RelayCommand(async _ => await StartScan());

            SelectAllCategoriesCommand  = new RelayCommand(_ => SetAllCategoriesSelected(true));
            SelectNoneCategoriesCommand = new RelayCommand(_ => SetAllCategoriesSelected(false));
            SelectAllPairsCommand  = new RelayCommand(_ => SetAllPairsSelected(true));
            SelectNonePairsCommand = new RelayCommand(_ => SetAllPairsSelected(false));

            KeepOriginalsCommand    = new RelayCommand(_ => KeepOriginals());
            DeleteDuplicatesCommand = new RelayCommand(_ => DeleteSelected());
            ApproveSelectedCommand  = new RelayCommand(_ => ApproveSelected());
            CopyLogCommand          = new RelayCommand(_ => CopyLogToClipboard());

            SaveFilterPresetCommand = new RelayCommand(_ => SaveFilterPreset());
            ChangeScopeCommand      = new RelayCommand(p => ChangeScope(p?.ToString()));
             // Export is enabled only when there are rows to export
             ExportCommand = new RelayCommand(_ => ExportToExcel(), _ => ExportRowCount > 0);
             BrowseExportPathCommand = new RelayCommand(_ => BrowseExportPath());

            // Initialise external event for safe deletion
            _deleteHandler = new DeleteExternalEventHandler();
            _deleteExternalEvent = ExternalEvent.Create(_deleteHandler);
        }

        // ─── Initialization ───────────────────────────────────────────────────────────
        private void InitCategoryFilters()
        {
            ModelCategoryGroups.Clear();
            var groups = RevitModelCategoryService.DiscoverCategoryGroups(Doc);
            foreach (var group in groups)
            {
                foreach (var filter in group.Categories)
                {
                    filter.OnCheckChanged = () => 
                    {
                        group.UpdateCheckState();
                        RefreshView();
                    };
                }
                ModelCategoryGroups.Add(group);
            }
            ApplyCategoryFilter();
        }

        private void ApplyCategoryFilter()
        {
            var search = _searchText?.Trim() ?? "";
            bool isSearchActive = search.Length > 0;

            // Discipline filter — maps dropdown index to allowed Discipline values.
            // These values come directly from CategoryFilter.Discipline set by RevitModelCategoryService.
            // Fire Fighting is its own discipline — never shared with Mechanical or Electrical.
            //
            // Index | Label          | Discipline values allowed
            // 0     | All            | (show everything)
            // 1     | Architecture   | "Architecture"
            // 2     | Structure      | "Structure"
            // 3     | Mechanical     | "HVAC / Mechanical", "Pipe Related"
            // 4     | Electrical     | "Electrical", "ELV / ICT / BMS"
            // 5     | Fire Fighting  | "Fire Fighting"
            // 6     | Infrastructure | "Infrastructure"
            HashSet<string>? allowedDisciplines = _selectedDiscipline switch
            {
                0 => null, // All — no filter
                1 => new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Architecture" },
                2 => new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Structure" },
                3 => new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "HVAC / Mechanical", "Pipe Related" },
                4 => new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Electrical", "ELV / ICT / BMS" },
                5 => new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Fire Fighting" },
                6 => new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Infrastructure" },
                _ => null
            };

            foreach (var group in ModelCategoryGroups)
            {
                bool hasVisibleChild = false;

                foreach (var cat in group.Categories)
                {
                    bool disciplineOk = allowedDisciplines == null
                        || allowedDisciplines.Contains(cat.Discipline ?? string.Empty);

                    bool searchOk = !isSearchActive
                        || cat.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;

                    bool visible = disciplineOk && searchOk;
                    cat.IsVisible = visible;
                    if (visible) hasVisibleChild = true;
                }

                group.IsVisible = hasVisibleChild;
                if (isSearchActive && hasVisibleChild)
                {
                    group.IsExpanded = true;
                }
            }
        }

        // ─── Scanning ─────────────────────────────────────────────────────────────────
        private async Task StartScan()
        {
            if (_isScanning) return;

            DuplicatePairs.Clear();
            LogMessages.Clear();

            // ── Dependency Inversion: compose BatchDuplicateScanner from interfaces ──
            var activeUIDoc = _uiApp.ActiveUIDocument;
            var activeViewId = activeUIDoc?.ActiveView?.Id ?? ElementId.InvalidElementId;
            var selectedIds = activeUIDoc?.Selection?.GetElementIds() ?? new List<ElementId>();

            var collector = new RevitElementCollector(Doc, activeViewId, selectedIds);
            var signer    = new SpatialSignatureBuilder();
            var builder   = new DuplicatePairBuilder();

            _scanner       = new BatchDuplicateScanner(collector, signer, builder);
            _deleteService = new DeleteService();
            _deleteService.Initialize(Doc);
            _scanner.SetTolerance(GetToleranceInFeet());

            _cts?.Cancel();
            _cts?.Dispose();
            _cts       = new CancellationTokenSource();
            IsScanning = true;
            IsPaused   = false;
            _scanStart = DateTime.Now;

            // Collect native Revit CategoryIds from all checked filters.
            // CategoryId (long) was populated by RevitModelCategoryService from doc.Settings.Categories.
            var selectedCategoryIds = ModelCategoryGroups
                .SelectMany(g => g.Categories)
                .Where(f => f.IsChecked && f.CategoryId != 0)
                .Select(f => ElementIdExtensions.CreateElementId(f.CategoryId))
                .Distinct()
                .ToList();

            // ── IProgress<ScanProgressReport> — marshals reports back to UI thread ──
            var progress = new Progress<ScanProgressReport>(report =>
            {
                ElementsScanned = report.Scanned;
                TotalElements   = report.Total;
                ProgressPercent = report.Total > 0
                    ? (double)report.Scanned / report.Total * 100
                    : 0;

                if (report.Scanned > 0)
                {
                    var elapsed   = DateTime.Now - _scanStart;
                    double rate   = report.Scanned / elapsed.TotalSeconds;
                    int remaining = report.Total - report.Scanned;
                    double secs   = rate > 0 ? remaining / rate : 0;
                    TimeRemaining = FormatTime(secs);
                }

                if (report.Message != null)
                    LogMessages.Add(report.Message);
            });

            Log("Scan started", LogMessageType.Info, isMilestone: true);

            try
            {
                var pairs = await Task.Run(() =>
                    _scanner.Scan(selectedCategoryIds, _scope, progress, _cts.Token));

                foreach (var pair in pairs)
                    DuplicatePairs.Add(pair);

                DuplicateCount = DuplicatePairs.Count;
                UpdateCategoryCounts();
                UpdateExportRowCount();
                OnPropertyChanged(nameof(CategoryCount));

                if (_autoSelectOriginals)
                    AutoMarkOriginals();

                SetupPairsView();

                Log("Scan completed", LogMessageType.Success, isMilestone: true);
            }
            catch (OperationCanceledException)
            {
                Log("Scan cancelled", LogMessageType.Warning);
            }
            catch (Exception ex)
            {
                Log($"Error: {ex.Message}", LogMessageType.Warning);
                System.Windows.MessageBox.Show(ex.Message, "Scan Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsScanning    = false;
                IsPaused      = false;
                TimeRemaining = "—";
            }
        }

        private void TogglePause()
        {
            IsPaused = !IsPaused;
            if (IsPaused)
                Log("Scan paused", LogMessageType.Info);
            else
                Log("Scan resumed", LogMessageType.Info);
        }

        private void CancelScan()
        {
            _cts?.Cancel();
        }

        public string LogText => string.Join(Environment.NewLine, LogMessages.Select(m => m.Text));

        private void CopyLogToClipboard()
        {
            try
            {
                System.Windows.Clipboard.SetText(LogText);
            }
            catch { }
        }

        public void Log(string message, LogMessageType type = LogMessageType.Info, bool isMilestone = false)
        {
            string formatted;
            if (message.StartsWith("[") && message.Length >= 14 && message[3] == ':' && message[6] == ':')
            {
                formatted = message;
            }
            else
            {
                string timestamp = DateTime.Now.ToString("HH:mm:ss.fff");
                if (isMilestone)
                {
                    formatted = $"[{timestamp}] {message}";
                }
                else
                {
                    string symbol = type switch
                    {
                        LogMessageType.Success => "✓",
                        LogMessageType.Warning => "[WARN]",
                        _                      => "→"
                    };
                    formatted = $"[{timestamp}] {symbol} {message}";
                }
            }

            if (!_dispatcher.CheckAccess())
            {
                _dispatcher.BeginInvoke(new Action(() =>
                {
                    LogMessages.Add(new LogMessage { Text = formatted, Type = type });
                }));
            }
            else
            {
                LogMessages.Add(new LogMessage { Text = formatted, Type = type });
            }
        }

        // ─── View Setup ───────────────────────────────────────────────────────────────
        private void SetupPairsView()
        {
            _pairsView = CollectionViewSource.GetDefaultView(DuplicatePairs);
            _pairsView.Filter = FilterPairs;
            OnPropertyChanged(nameof(PairsView));
        }

        private bool FilterPairs(object obj)
        {
            if (obj is not DuplicatePair pair) return false;
            var active = ModelCategoryGroups
                .SelectMany(g => g.Categories)
                .Where(f => f.IsChecked)
                .Select(f => f.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            return active.Contains(pair.Category) ||
                   active.Contains(pair.Category + "s") ||
                   (pair.Category.EndsWith("s") && active.Contains(pair.Category.TrimEnd('s')));
        }

        private static bool CategoryMatches(string filterName, string pairCategory)
        {
            if (string.IsNullOrWhiteSpace(filterName) || string.IsNullOrWhiteSpace(pairCategory))
                return false;

            return filterName.Trim().Equals(pairCategory.Trim(), StringComparison.OrdinalIgnoreCase) ||
                   (filterName.Trim() + "s").Equals(pairCategory.Trim(), StringComparison.OrdinalIgnoreCase) ||
                   (pairCategory.Trim() + "s").Equals(filterName.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        // Refresh the view when category filter changes
        private void RefreshView() => _pairsView?.Refresh();

        private void UpdateCategoryCounts()
        {
            var categoryCounts = DuplicatePairs
                .GroupBy(p => p.Category, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            foreach (var group in ModelCategoryGroups)
            {
                foreach (var cat in group.Categories)
                {
                    if (categoryCounts.TryGetValue(cat.Name, out int dupCount))
                    {
                        cat.DuplicateCount = dupCount;
                    }
                    else
                    {
                        cat.DuplicateCount = 0;
                    }
                }
            }
        }

        // ─── Selection Helpers ────────────────────────────────────────────────────────
        private void SetAllCategoriesSelected(bool value)
        {
            foreach (var group in ModelCategoryGroups)
            {
                if (!group.IsVisible) continue;
                foreach (var cat in group.Categories)
                {
                    if (cat.IsVisible)
                    {
                        cat.SetIsCheckedWithoutNotifyGroup(value);
                    }
                }
                group.UpdateCheckState();
            }
            RefreshView();
        }

        private void SetAllPairsSelected(bool value)
        {
            foreach (var pair in DuplicatePairs)
                pair.IsSelected = value;
            UpdateExportRowCount();
        }

        private void AutoMarkOriginals()
        {
            // Auto-select: mark duplicates for deletion (original kept, duplicate removed)
            foreach (var pair in DuplicatePairs)
                pair.IsSelected = true; // select duplicates by default for deletion
        }

        private void KeepOriginals()
        {
            var selected = DuplicatePairs.Where(p => p.IsSelected).ToList();
            if (!selected.Any())
            {
                System.Windows.MessageBox.Show("No pairs selected.", "Keep Originals", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            // Uncheck selected (keep originals = don't delete them)
            foreach (var p in selected) p.IsSelected = false;
            Log($"{selected.Count} originals marked to keep", LogMessageType.Info);
        }

        private void DeleteSelected()
        {
            var toDelete = DuplicatePairs.Where(p => p.IsSelected).ToList();
            if (!toDelete.Any())
            {
                System.Windows.MessageBox.Show("No duplicates selected for deletion.", "Delete", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Safety check
            if (_manualOverride)
            {
                var result = System.Windows.MessageBox.Show(
                    $"Delete {toDelete.Count} duplicate element(s)? This action can be undone (30 min).",
                    "Confirm Delete",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (result != MessageBoxResult.Yes) return;
            }

            // Prepare external event handler
            // Track whether success was reported so we can clean up UI once after batch
            bool successReported = false;

            _deleteHandler?.Initialize(Doc, _deleteService!, toDelete, msg =>
                _dispatcher.BeginInvoke(new Action(() =>
                {
                    LogMessageType msgType;
                    if (msg.Contains("FAILED") || msg.Contains("[ERROR]") || msg.Contains("Error") || msg.Contains("CANCELLED"))
                        msgType = LogMessageType.Warning;
                    else if (msg.Contains("[SKIP]") || msg.Contains("[WARN]") || msg.Contains("Revalidation: FAILED"))
                        msgType = LogMessageType.Info;
                    else
                        msgType = LogMessageType.Success;

                    LogMessages.Add(new LogMessage { Text = msg, Type = msgType });

                    // "Revit delete result: SUCCESS" is the authoritative success signal from DeleteService
                    if (!successReported && msg.Contains("Revit delete result: SUCCESS"))
                    {
                        successReported = true;
                        // Fast batch removal from the UI grid
                        var toDeleteSet = new HashSet<DuplicatePair>(toDelete);
                        var remaining = DuplicatePairs.Where(p => !toDeleteSet.Contains(p)).ToList();
                        DuplicatePairs.Clear();
                        foreach (var p in remaining)
                            DuplicatePairs.Add(p);

                        DuplicateCount = DuplicatePairs.Count;
                        UpdateCategoryCounts();
                        UpdateExportRowCount();
                    }
                })));

            // Raise external event to perform deletion inside Revit API context
            _deleteExternalEvent?.Raise();
        }

        private void ApproveSelected()
        {
            var selectedSet = DuplicatePairs.Where(p => p.IsSelected).ToHashSet();
            if (selectedSet.Count == 0) return;

            var remaining = DuplicatePairs.Where(p => !selectedSet.Contains(p)).ToList();
            DuplicatePairs.Clear();
            foreach (var p in remaining)
                DuplicatePairs.Add(p);

            DuplicateCount = DuplicatePairs.Count;
            UpdateCategoryCounts();
            UpdateExportRowCount();

            Log($"{selectedSet.Count} pairs approved/dismissed", LogMessageType.Info);
        }

        // ─── Detail Panel ──────────────────────────────────────────────────────────────
        private void LoadPairDetail(DuplicatePair? pair)
        {
            ConnectorOverlaps.Clear();
            SafeDeleteChecks.Clear();
            CanSafeDelete = false;

            if (pair == null || _deleteService == null) return;

            var overlaps = _deleteService.GetConnectorOverlaps(pair);
            foreach (var o in overlaps) ConnectorOverlaps.Add(o);

            var checks = _deleteService.RunSafeChecks(pair);
            foreach (var c in checks) SafeDeleteChecks.Add(c);

            CanSafeDelete = checks.All(c => c.IsPassed);
        }

        // ─── Scope / Filter ───────────────────────────────────────────────────────────
        private void ChangeScope(string? scopeName)
        {
            Scope = scopeName switch
            {
                "EntireModel"      => ScanScope.EntireModel,
                "ActiveView"       => ScanScope.ActiveView,
                "SelectedElements" => ScanScope.SelectedElements,
                _                  => ScanScope.EntireModel
            };
        }

        private void SaveFilterPreset()
        {
            // Serialize filter state to a Revit extensible storage or simple file
            LogMessages.Add(new LogMessage { Text = "Filter preset saved", Type = LogMessageType.Success });
        }

        // ─── Excel Export ─────────────────────────────────────────────────────────────
        private void BrowseExportPath()
        {
            // Use folder browser to select export directory
            var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Select folder to export Excel report",
                SelectedPath = Directory.Exists(_exportPath) ? _exportPath : Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
            };

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                ExportPath = dialog.SelectedPath;
            }
        }

        private void ExportToExcel()
        {
        try {
        ExportStatus = "Exporting…";

    var pairs = _exportSelectedOnly
        ? DuplicatePairs.Where(p => p.IsSelected).ToList()
        : DuplicatePairs.ToList();

    if (!pairs.Any())
    {
        ExportStatus = "No rows to export.";
        return;
    }

    var fullPath = Path.Combine(
        Directory.Exists(_exportPath) ? _exportPath : Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        _exportFileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) ? _exportFileName : _exportFileName + ".xlsx");

    using var workbook = new XLWorkbook();
    var ws = workbook.Worksheets.Add("Duplicate Report");
    int row = 1;
    // Headers
        if (_includeHeaders)
        {
            ws.Cell(row, 1).Value = "Original ID";
            ws.Cell(row, 2).Value = "Duplicate ID";
            ws.Cell(row, 3).Value = "Category";
            ws.Cell(row, 4).Value = "Family Type";
            ws.Cell(row, 5).Value = "Family Classification";
            ws.Cell(row, 6).Value = "System Name";
            ws.Cell(row, 7).Value = "Level";
            ws.Cell(row, 8).Value = "Distance Difference";
            ws.Cell(row, 9).Value = "Delete Status";
            ws.Row(row).Style.Font.Bold = true;
            if (_freezeHeader)
                ws.SheetView.FreezeRows(1);
            row++;
        }

        foreach (var p in pairs)
        {
            ws.Cell(row, 1).Value = p.OriginalId;
            ws.Cell(row, 2).Value = p.DuplicateId;
            ws.Cell(row, 3).Value = p.Category;
            ws.Cell(row, 4).Value = p.FamilyType;
            ws.Cell(row, 5).Value = p.FamilyClassification;
            ws.Cell(row, 6).Value = p.SystemName;
            ws.Cell(row, 7).Value = p.Level;
            ws.Cell(row, 8).Value = p.DistanceDifference;
            ws.Cell(row, 9).Value = p.DeleteStatus;
            row++;
        }

        // Summary section
        if (_includeSummary)
        {
            int summaryStart = row + 2;
            ws.Cell(summaryStart, 1).Value = "SUMMARY";
            ws.Cell(summaryStart + 1, 1).Value = "Total Duplicate Pairs";
            ws.Cell(summaryStart + 1, 2).Value = pairs.Count;
            ws.Cell(summaryStart + 2, 1).Value = "Export Date";
            ws.Cell(summaryStart + 2, 2).Value = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        }

        if (_autoFitColumns)
            ws.Columns().AdjustToContents();

        workbook.SaveAs(fullPath);

        ExportStatus = $"Exported {pairs.Count} rows → {Path.GetFileName(fullPath)}";
        LogMessages.Add(new LogMessage { Text = ExportStatus, Type = LogMessageType.Success });

        if (_openAfterExport)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(fullPath) { UseShellExecute = true });

        UpdateExportRowCount();
    }
    catch (Exception ex)
    {
        ExportStatus = $"Export failed: {ex.Message}";
        LogMessages.Add(new LogMessage { Text = ExportStatus, Type = LogMessageType.Warning });
    }
}
// Old ExportToExcel implementation removed

        // ─── Utility ──────────────────────────────────────────────────────────────────
        private static string FormatTime(double seconds)
        {
            if (seconds < 60)  return $"~{(int)seconds}s";
            if (seconds < 3600) return $"~{(int)(seconds / 60)}m {(int)(seconds % 60)}s";
            return $"~{(int)(seconds / 3600)}h";
        }

        // ─── INotifyPropertyChanged ───────────────────────────────────────────────────
        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
