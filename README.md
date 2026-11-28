# Desktop Search

A fast, lightweight local file search application for Windows built with **.NET 11 (`net11.0-windows`) WPF**.  
Inspired by **Voidtools Everything** for instant filename/metadata search and **Google Desktop** for its floating desktop search widget—scoped strictly to your local computer files.

---

## Key Features

- **Sub-Millisecond In-Memory Search**: Keeps indexed filenames and metadata in memory for instant as-you-type filtering and relevance ranking.
- **Compressed Binary Index Persistence**: Persists the index to `%LocalAppData%\DesktopSearch\index.bin` using a versioned binary format (`DSIX` v1) with parent-relative path reconstruction, `BrotliStream` compression, CRC32 integrity checks, and atomic file replacement.
- **Floating Desktop Search Widget**: Frameless, draggable search bar summoned from anywhere with **`Ctrl+Space`** (configurable), featuring an instant top-10 dropdown, Always-on-Top pin toggle, and keyboard navigation.
- **Main Search Window & System Tray**: Starts quietly in the Windows system tray; open the full search window on demand with quick filter pills (`All`, `Files`, `Folders`, `Documents`, `Images`, `Code`), sortable columns, and a collapsible **Advanced Search** panel.
- **Include / Exclude Rules**: Configure included folders/drives, excluded folders (`C:\Windows`, `C:\ProgramData`, `AppData`), wildcard patterns (`*\node_modules`, `*\node_modules\*`, `*\.git\*`, `*.tmp`), hidden/system toggles, and automatic exclusion of dot-folders (`.claude`, `.conda`, `.copilot`, etc.) in your user profile.
- **Automatic & Manual Re-Indexing**: Real-time `FileSystemWatcher` monitoring with `System.Threading.Channels` debouncing automatically updates the index and status bar count as files are created, modified, renamed, or deleted, plus a manual **Re-index** button with live progress and cancellation.

---

## Solution Structure

```text
DesktopSearch/
├── DesktopSearch.slnx                 # Solution file
├── DesktopSearch.Core/                # Core indexing, persistence, and search library
│   ├── Indexing/
│   │   ├── FileChangeMonitor.cs       # Debounced FileSystemWatcher monitor
│   │   ├── FileSystemScanner.cs       # Parallel directory scanner with subtree pruning
│   │   ├── IndexEngine.cs             # Thread-safe in-memory index store
│   │   └── PathFilter.cs              # Include/exclude folder & wildcard rule evaluator
│   ├── Models/
│   │   ├── IndexedEntry.cs            # File/folder metadata record & progress models
│   │   ├── IndexSettings.cs           # Persisted user settings & default exclusions
│   │   └── SearchQuery.cs             # Unified query AST for quick & advanced search
│   ├── Search/
│   │   ├── QueryParser.cs             # Everything-style syntax parser
│   │   └── SearchMatcher.cs           # Metadata filter, span matcher, and scorer
│   └── Storage/
│       └── BinaryIndexSerializer.cs   # Brotli + CRC32 binary index serializer
├── DesktopSearch/                     # WPF desktop application
│   ├── Resources/app.ico              # Multi-size application & tray icon
│   ├── Services/                      # AppCoordinator, TrayIconService, GlobalHotkeyService, IconCacheService
│   ├── Themes/AppTheme.xaml           # Indigo/Slate theme, styles, and vector icons
│   ├── ViewModels/                    # MainViewModel, SearchResultItemViewModel
│   ├── Views/                         # SearchWidgetWindow, SettingsWindow
│   ├── App.xaml / App.xaml.cs         # Startup & tray lifecycle
│   └── MainWindow.xaml / .cs          # Main search window
└── DesktopSearch.Tests/               # xUnit unit & integration tests
    ├── BinaryIndexSerializerTests.cs
    ├── IndexEngineAndMonitorTests.cs
    ├── PathFilterTests.cs
    └── QueryParserTests.cs
```

---

## Prerequisites

- **Windows 10 / 11**
- **[.NET 11 SDK](https://dotnet.microsoft.com/download)** (`11.0.100` or later)

---

## How to Compile and Run

### 1. Restore NuGet Packages
```powershell
dotnet restore DesktopSearch.slnx
```

### 2. Build the Solution
```powershell
dotnet build DesktopSearch.slnx
```

### 3. Run the Application
```powershell
dotnet run --project DesktopSearch
```

> **Note:** On startup, Desktop Search runs quietly in the **Windows System Tray** (both the Main Window and Desktop Widget are hidden by default). Press **`Ctrl+Space`** to open the floating search widget or double-click the tray icon to open the main window.

### 4. Run Automated Tests
```powershell
dotnet test DesktopSearch.Tests
```

---

## Usage Guide

### Desktop Search Widget (`Ctrl+Space`)
| Action | Shortcut |
| :--- | :--- |
| Summon / Focus Widget | `Ctrl+Space` (configurable in Settings) |
| Navigate Results | `Up` / `Down` |
| Open Selected File / Folder | `Enter` or Double-Click (collapses dropdown) |
| Open Containing Folder | `Ctrl+Enter` |
| Open Full Results in Main Window | `Shift+Enter` or click **↗** |
| Clear Query / Close Dropdown | `Esc` |

### Quick Search Syntax
You can combine spaces, boolean operators, wildcards, and inline prefixes in both the Widget and Main Window:

| Syntax | Example | Description |
| :--- | :--- | :--- |
| Space (`AND`) | `report 2026` | Matches items containing both `report` and `2026` |
| Pipe (`OR`) | `*.png \| *.jpg` | Matches either `.png` or `.jpg` files |
| Negation (`!` or `-`) | `invoice !draft` | Matches `invoice` excluding `draft` |
| Exact Phrase | `"annual report"` | Matches the exact phrase |
| Wildcards | `budget_*.xlsx` | Standard `*` and `?` wildcard matching |
| Extensions | `ext:pdf;docx` | Filters by one or more extensions |
| File Size | `size:>10mb`, `size:1mb..5mb` | Filters by size (`b`, `kb`, `mb`, `gb`) |
| Date Modified | `dm:today`, `dm:thisweek`, `dm:>2026-01-01` | Filters by modified date (`dc:` for created date) |
| Path Match | `path:projects` | Matches against the full path instead of filename only |
| Type Filter | `file:` or `folder:` | Restricts results to files only or folders only |
| Regex | `regex:^log_\d+\.txt$` | Matches using regular expressions |

### Main Window & Settings
- **Default Empty State**: No files or folders are shown in the main results list until you enter a query or select a filter, while the bottom status bar displays live indexing progress and total indexed item count.
- **Advanced Filters**: Click **Filters** in the top bar to filter by extensions, min/max size, modified date range/presets, scope folder, match case, whole word, or regex.
- **Settings**: Open **Settings** from the main toolbar or tray menu to manage **Included Folders**, **Excluded Folders**, **Excluded Wildcard Patterns**, **User Profile dot-folder exclusion**, **Global Hotkey**, and **Startup Widget** behavior.
- **Data Storage**: Configuration and the binary index snapshot are stored in:
  - `%LocalAppData%\DesktopSearch\settings.json`
  - `%LocalAppData%\DesktopSearch\index.bin`
