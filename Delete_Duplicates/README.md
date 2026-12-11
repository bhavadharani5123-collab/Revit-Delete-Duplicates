# Delete Duplicates — Revit Plugin

## Project Structure

```
Delete_Duplicates/
│
├── Application.cs                        ← IExternalApplication (ribbon registration)
│
├── Commands/
│   └── StartupCommand.cs                 ← IExternalCommand entry point
│
├── Models/
│   └── DuplicateModels.cs                ← DuplicatePair, CategoryFilter, LogMessage, etc.
│
├── ViewModels/
│   └── DuplicateScannerViewModel.cs      ← Full MVVM ViewModel (all business logic)
│
├── Views/
│   ├── DuplicateScannerWindow.xaml       ← WPF UI (matches the mockup exactly)
│   └── DuplicateScannerWindow.xaml.cs    ← Code-behind (minimal — wires ViewModel)
│
├── Services/
│   ├── DuplicateScanner.cs               ← Core Revit scanning logic (MEP element comparison)
│   └── DeleteService.cs                  ← Safe-delete checks + transaction-wrapped deletion
│
├── Converters/
│   └── ValueConverters.cs                ← All IValueConverter implementations
│
└── Helpers/
    └── RelayCommand.cs                   ← MVVM ICommand implementation
```

## Architecture

### MVVM pattern
- **ViewModel** owns all state and commands. The View binds to it via DataContext.
- **Services** (`DuplicateScanner`, `DeleteService`) are pure Revit-API classes, created by the ViewModel on demand and injected with the active `Document`.
- **Models** are plain data classes implementing `INotifyPropertyChanged`.

### Scanning Flow
1. User clicks **Scan for duplicates** → `ScanCommand` → `DuplicateScannerViewModel.StartScan()`
2. `DuplicateScanner.Scan()` runs on a background `Task` with a `CancellationToken`.
3. Progress reported via `IProgress<(int, int, LogMessage)>` → UI thread updates.
4. Pairs collected in `ObservableCollection<DuplicatePair>` → DataGrid.

### Duplicate Detection Algorithm
For **MEP curve elements** (Pipes, Ducts, Conduits, Cable Trays):
1. Fast bounding-box overlap check.
2. Endpoint comparison within tolerance (Strict/Default/Loose mm thresholds).
3. Same-type check (`ElementId` of type).
4. Same-system check (piping/duct system parameter).
5. Reversed direction flagged (start↔end swapped).

For **point elements** (Equipment, Fittings):
1. LocationPoint proximity within tolerance.
2. Same-type check.

### Safe Delete Checks
Before deletion, `DeleteService.RunSafeChecks()` verifies:
- No hosted families on the duplicate.
- Connectors preserved (original has ≥ connectors than duplicate).
- System continuity (not isolated element).
- Hanger/support detection (warns, doesn't block).

### Transaction
All deletions are wrapped in a named Revit transaction:  
`"Delete Duplicate MEP Elements"` — undoable for ~30 minutes via Revit's undo stack.

## Adding to .csproj

Ensure your `.csproj` references:
```xml
<ItemGroup>
  <Reference Include="RevitAPI">
    <HintPath>C:\Program Files\Autodesk\Revit 202X\RevitAPI.dll</HintPath>
    <Private>False</Private>
  </Reference>
  <Reference Include="RevitAPIUI">
    <HintPath>C:\Program Files\Autodesk\Revit 202X\RevitAPIUI.dll</HintPath>
    <Private>False</Private>
  </Reference>
</ItemGroup>

<!-- Add all .cs files; the XAML window as a Page -->
<ItemGroup>
  <Page Include="Views\DuplicateScannerWindow.xaml">
    <SubType>Designer</SubType>
    <Generator>MSBuild:Compile</Generator>
  </Page>
</ItemGroup>
```

## Installation & Uninstallation

### 1-Click Install
- Double-click **`Install.bat`** (or run `.\Install.ps1` in PowerShell).
- The script automatically detects installed Revit versions (2021–2026), compiles any missing targets, and deploys the add-in manifest (`.addin`) and required DLLs to `%APPDATA%\Autodesk\Revit\Addins\<Version>\`.

### Installation Options (PowerShell)
```powershell
# Standard install (Current User)
.\Install.ps1

# Force build release configurations and install
.\Install.ps1 -Build

# Install for all users (requires Administrator privileges)
.\Install.ps1 -AllUsers

# Target specific Revit versions
.\Install.ps1 -RevitVersions 2024,2025

# Uninstall from all versions
.\Install.ps1 -Uninstall
```

### 1-Click Uninstall
- Double-click **`Uninstall.bat`**.

