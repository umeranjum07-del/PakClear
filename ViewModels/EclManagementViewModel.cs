using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Input;
using PakClear.Models;
using PakClear.Services.Ecl;

namespace PakClear.ViewModels
{
    public class BenchmarkRowView
    {
        public int N { get; init; }
        public string NLabel => N.ToString("N0", CultureInfo.InvariantCulture) + " records";
        public double HashMicros { get; init; }
        public double LinearMicros { get; init; }
        public int HashLookups { get; init; }
        public int LinearLookups { get; init; }
        public double Speedup { get; init; }
        public string HashLabel => FormatMicros(HashMicros);
        public string LinearLabel => FormatMicros(LinearMicros);
        public string SpeedupLabel => Speedup >= 10 ? $"x{Speedup:N0}" : $"x{Speedup:N1}";
        public double HashBarWidth { get; set; }
        public double LinearBarWidth { get; set; }

        private static string FormatMicros(double us) => us >= 1000 ? $"{us / 1000:N2} ms" : $"{us:N2} us";
    }

    public class EclChangeLogRow
    {
        public string WhenText { get; init; } = string.Empty;
        public string ChangedBy { get; init; } = string.Empty;
        public string ActionText { get; init; } = string.Empty;
        public string PassportNumber { get; init; } = string.Empty;
        public string FullName { get; init; } = string.Empty;
    }

    /// <summary>
    /// ECL (Exit Control List) management, hosted inside the FIA Officer Console.
    /// Only created for Supervisor / Admin sessions; every change is logged against the signed-in officer's badge.
    /// </summary>
    public class EclManagementViewModel : ViewModelBase
    {
        private readonly string _changedBy;
        private CancellationTokenSource? _benchmarkCts;

        private readonly ObservableCollection<EclWatchlistEntry> _all = new();
        public ICollectionView EntriesView { get; }

        public string[] RestrictionLevels => EclValidator.RestrictionLevels;
        public string[] AgencySuggestions { get; } = { "NAB", "FIA-HQ", "Interpol", "Supreme Court", "Anti-Narcotics Force", "Ministry of Interior" };

        public string SignedInAs => _changedBy;

        // ------------------------------------------------------------ list state
        private string _searchText = string.Empty;
        public string SearchText
        {
            get => _searchText;
            set
            {
                if (SetProperty(ref _searchText, value)) EntriesView.Refresh();
            }
        }

        private bool _showInactive;
        public bool ShowInactive
        {
            get => _showInactive;
            set
            {
                if (SetProperty(ref _showInactive, value)) EntriesView.Refresh();
            }
        }

        private EclWatchlistEntry? _selectedEntry;
        public EclWatchlistEntry? SelectedEntry
        {
            get => _selectedEntry;
            set
            {
                if (SetProperty(ref _selectedEntry, value))
                {
                    OnPropertyChanged(nameof(HasSelection));
                    OnPropertyChanged(nameof(SelectedIsActive));
                    OnPropertyChanged(nameof(SelectedIsInactive));
                }
            }
        }

        public bool HasSelection => _selectedEntry != null;
        public bool SelectedIsActive => _selectedEntry is { IsActive: true };
        public bool SelectedIsInactive => _selectedEntry is { IsActive: false };

        private string _statusMessage = "Loading watchlist...";
        public string StatusMessage { get => _statusMessage; set => SetProperty(ref _statusMessage, value); }

        private bool _isDatabaseOnline = true;
        public bool IsDatabaseOnline { get => _isDatabaseOnline; set => SetProperty(ref _isDatabaseOnline, value); }

        private string _countsText = string.Empty;
        public string CountsText { get => _countsText; set => SetProperty(ref _countsText, value); }

        // ------------------------------------------------------------ change log
        public ObservableCollection<EclChangeLogRow> ChangeLogRows { get; } = new();

        // ------------------------------------------------------------ editor
        private bool _isEditorOpen;
        public bool IsEditorOpen { get => _isEditorOpen; set => SetProperty(ref _isEditorOpen, value); }

        private bool _isNewEntry;
        public bool IsNewEntry
        {
            get => _isNewEntry;
            set
            {
                if (SetProperty(ref _isNewEntry, value)) OnPropertyChanged(nameof(EditorTitle));
            }
        }

        public string EditorTitle => IsNewEntry ? "Add watchlist entry" : "Edit watchlist entry";

        private int _editingId;

        private string _editPassport = string.Empty;
        public string EditPassport { get => _editPassport; set => SetProperty(ref _editPassport, value); }

        private string _editCnic = string.Empty;
        public string EditCnic { get => _editCnic; set => SetProperty(ref _editCnic, value); }

        private string _editFullName = string.Empty;
        public string EditFullName { get => _editFullName; set => SetProperty(ref _editFullName, value); }

        private string _editOffense = string.Empty;
        public string EditOffense { get => _editOffense; set => SetProperty(ref _editOffense, value); }

        private string _editAgency = string.Empty;
        public string EditAgency { get => _editAgency; set => SetProperty(ref _editAgency, value); }

        private string _editFir = string.Empty;
        public string EditFir { get => _editFir; set => SetProperty(ref _editFir, value); }

        private string _editRestriction = "OFFLOAD_AND_DETAIN";
        public string EditRestriction { get => _editRestriction; set => SetProperty(ref _editRestriction, value); }

        private string _editNotes = string.Empty;
        public string EditNotes { get => _editNotes; set => SetProperty(ref _editNotes, value); }

        private string _formError = string.Empty;
        public string FormError { get => _formError; set => SetProperty(ref _formError, value); }

        // ------------------------------------------------------------ benchmark
        public ObservableCollection<BenchmarkRowView> BenchmarkRows { get; } = new();

        private bool _isBenchmarkRunning;
        public bool IsBenchmarkRunning
        {
            get => _isBenchmarkRunning;
            set
            {
                if (SetProperty(ref _isBenchmarkRunning, value)) OnPropertyChanged(nameof(CanRunBenchmark));
            }
        }

        public bool CanRunBenchmark => !_isBenchmarkRunning;

        private int _benchmarkPercent;
        public int BenchmarkPercent { get => _benchmarkPercent; set => SetProperty(ref _benchmarkPercent, value); }

        private string _benchmarkStatus = "Press Run benchmark to compare the hash table with a linear scan.";
        public string BenchmarkStatus { get => _benchmarkStatus; set => SetProperty(ref _benchmarkStatus, value); }

        public bool HasBenchmarkResults => BenchmarkRows.Count > 0;

        // ------------------------------------------------------------ commands
        public ICommand AddCommand { get; }
        public ICommand EditCommand { get; }
        public ICommand SaveCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand RefreshCommand { get; }
        public ICommand RunBenchmarkCommand { get; }

        public EclManagementViewModel(string changedBy)
        {
            string badge = string.IsNullOrWhiteSpace(changedBy) ? "UNKNOWN" : changedBy.Trim();
            _changedBy = badge.Length > 50 ? badge.Substring(0, 50) : badge;

            EntriesView = CollectionViewSource.GetDefaultView(_all);
            EntriesView.Filter = FilterEntry;

            AddCommand = new RelayCommand(BeginAdd);
            EditCommand = new RelayCommand(BeginEdit, () => HasSelection);
            SaveCommand = new RelayCommand(async () => await SaveAsync());
            CancelCommand = new RelayCommand(CloseEditor);
            RefreshCommand = new RelayCommand(async () => await LoadAsync());
            RunBenchmarkCommand = new RelayCommand(async () => await RunBenchmarkAsync(), () => CanRunBenchmark);

            _ = LoadAsync();
        }

        /// <summary>Called when the officer logs out or the console closes: stops a running benchmark.</summary>
        public void CancelBackgroundWork()
        {
            try { _benchmarkCts?.Cancel(); } catch (ObjectDisposedException) { }
        }

        private bool FilterEntry(object item)
        {
            if (item is not EclWatchlistEntry e) return false;
            if (!ShowInactive && !e.IsActive) return false;

            string q = SearchText.Trim();
            if (q.Length == 0) return true;

            return e.PassportNumber.Contains(q, StringComparison.OrdinalIgnoreCase)
                || (e.CNIC ?? string.Empty).Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.FullName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.IssuingAgency.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.OffenseCategory.Contains(q, StringComparison.OrdinalIgnoreCase);
        }

        public async Task LoadAsync()
        {
            var (online, entries) = await EclRepository.GetAllAsync();
            IsDatabaseOnline = online;

            int? keepId = SelectedEntry?.WatchlistID;
            _all.Clear();
            foreach (EclWatchlistEntry e in entries) _all.Add(e);
            EntriesView.Refresh();

            if (keepId.HasValue)
                SelectedEntry = _all.FirstOrDefault(x => x.WatchlistID == keepId.Value);

            int active = _all.Count(x => x.IsActive);
            CountsText = $"{active} active, {_all.Count - active} removed";
            StatusMessage = online
                ? $"{active} active watchlist entries."
                : "Database is offline. Start SQL Server LocalDB and press Refresh.";

            await LoadChangeLogAsync();
        }

        private async Task LoadChangeLogAsync()
        {
            var entries = await EclRepository.GetChangeLogAsync();
            ChangeLogRows.Clear();
            foreach (EclChangeLogEntry c in entries)
            {
                DateTime local = DateTime.SpecifyKind(c.ChangedAtUtc, DateTimeKind.Utc).ToLocalTime();
                ChangeLogRows.Add(new EclChangeLogRow
                {
                    WhenText = local.ToString("dd MMM yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                    ChangedBy = c.ChangedBy,
                    ActionText = FriendlyAction(c.ChangeType),
                    PassportNumber = c.PassportNumber,
                    FullName = c.FullName
                });
            }
        }

        private static string FriendlyAction(string changeType) => changeType switch
        {
            "ADD" => "Added",
            "EDIT" => "Edited",
            "REMOVE" => "Removed",
            "RESTORE" => "Restored",
            "IMPORT" => "Imported (CSV)",
            _ => changeType
        };

        // ------------------------------------------------------------ editing
        private void BeginAdd()
        {
            _editingId = 0;
            IsNewEntry = true;
            EditPassport = string.Empty;
            EditCnic = string.Empty;
            EditFullName = string.Empty;
            EditOffense = string.Empty;
            EditAgency = string.Empty;
            EditFir = string.Empty;
            EditRestriction = "OFFLOAD_AND_DETAIN";
            EditNotes = string.Empty;
            FormError = string.Empty;
            IsEditorOpen = true;
        }

        private void BeginEdit()
        {
            EclWatchlistEntry? e = SelectedEntry;
            if (e == null) return;

            _editingId = e.WatchlistID;
            IsNewEntry = false;
            EditPassport = e.PassportNumber;
            EditCnic = e.CNIC ?? string.Empty;
            EditFullName = e.FullName;
            EditOffense = e.OffenseCategory;
            EditAgency = e.IssuingAgency;
            EditFir = e.FirReference;
            EditRestriction = e.RestrictionLevel;
            EditNotes = e.ReasonNotes ?? string.Empty;
            FormError = string.Empty;
            IsEditorOpen = true;
        }

        private void CloseEditor()
        {
            IsEditorOpen = false;
            FormError = string.Empty;
        }

        private async Task SaveAsync()
        {
            var entry = new EclWatchlistEntry
            {
                WatchlistID = _editingId,
                PassportNumber = EditPassport,
                CNIC = EditCnic,
                FullName = EditFullName,
                OffenseCategory = EditOffense,
                IssuingAgency = EditAgency,
                FirReference = EditFir,
                RestrictionLevel = EditRestriction,
                ReasonNotes = EditNotes
            };

            string? problem = EclValidator.Validate(entry);
            if (problem != null)
            {
                FormError = problem;
                return;
            }

            EclResult result = IsNewEntry
                ? await EclRepository.InsertAsync(entry, _changedBy)
                : await EclRepository.UpdateAsync(entry, _changedBy);

            if (!result.Success)
            {
                FormError = result.Error ?? "Save failed.";
                return;
            }

            bool wasNew = IsNewEntry;
            CloseEditor();
            await LoadAsync();
            StatusMessage = wasNew
                ? $"Added {entry.PassportNumber} to the watchlist."
                : $"Updated {entry.PassportNumber}.";
            EclChangeNotifier.NotifyChanged();
        }

        public async Task RemoveSelectedAsync()
        {
            EclWatchlistEntry? e = SelectedEntry;
            if (e == null) return;

            EclResult result = await EclRepository.SetActiveAsync(e.WatchlistID, false, _changedBy);
            if (!result.Success)
            {
                StatusMessage = result.Error ?? "Remove failed.";
                return;
            }

            await LoadAsync();
            StatusMessage = $"Removed {e.PassportNumber} (kept in the change log).";
            EclChangeNotifier.NotifyChanged();
        }

        public async Task RestoreSelectedAsync()
        {
            EclWatchlistEntry? e = SelectedEntry;
            if (e == null) return;

            EclResult result = await EclRepository.SetActiveAsync(e.WatchlistID, true, _changedBy);
            if (!result.Success)
            {
                StatusMessage = result.Error ?? "Restore failed.";
                return;
            }

            await LoadAsync();
            StatusMessage = $"Restored {e.PassportNumber}.";
            EclChangeNotifier.NotifyChanged();
        }

        public async Task<EclImportSummary> ImportCsvAsync(string path)
        {
            EclImportSummary summary;
            try
            {
                summary = await EclCsvImporter.ImportAsync(path, _changedBy);
            }
            catch (Exception ex)
            {
                summary = new EclImportSummary();
                summary.Errors.Add("Could not import: " + ex.Message);
            }

            await LoadAsync();
            StatusMessage = $"Import finished: {summary.Added} added, {summary.Skipped} skipped, {summary.Errors.Count} errors.";
            if (summary.Added > 0) EclChangeNotifier.NotifyChanged();
            return summary;
        }

        // ------------------------------------------------------------ benchmark
        private async Task RunBenchmarkAsync()
        {
            _benchmarkCts?.Cancel();
            _benchmarkCts = new CancellationTokenSource();
            CancellationToken token = _benchmarkCts.Token;

            IsBenchmarkRunning = true;
            BenchmarkRows.Clear();
            OnPropertyChanged(nameof(HasBenchmarkResults));
            BenchmarkPercent = 0;

            var progress = new Progress<(int Percent, string Text)>(p =>
            {
                BenchmarkPercent = p.Percent;
                BenchmarkStatus = p.Text;
            });

            try
            {
                var results = await EclBenchmarkService.RunAsync(progress, token);

                double maxMicros = results.Max(r => Math.Max(r.HashMicros, r.LinearMicros));
                double Scale(double us) => 280.0 * Math.Log10(1 + us * 100) / Math.Log10(1 + maxMicros * 100);

                foreach (BenchmarkResult r in results)
                {
                    BenchmarkRows.Add(new BenchmarkRowView
                    {
                        N = r.N,
                        HashMicros = r.HashMicros,
                        LinearMicros = r.LinearMicros,
                        HashLookups = r.HashLookups,
                        LinearLookups = r.LinearLookups,
                        Speedup = r.Speedup,
                        HashBarWidth = Math.Max(4, Scale(r.HashMicros)),
                        LinearBarWidth = Math.Max(4, Scale(r.LinearMicros))
                    });
                }

                BenchmarkStatus = "Done. Average time per lookup, 50% existing and 50% missing passports.";
            }
            catch (OperationCanceledException)
            {
                BenchmarkStatus = "Benchmark cancelled.";
            }
            catch (Exception ex)
            {
                BenchmarkStatus = "Benchmark failed: " + ex.Message;
            }
            finally
            {
                IsBenchmarkRunning = false;
                BenchmarkPercent = 100;
                OnPropertyChanged(nameof(HasBenchmarkResults));
            }
        }

        public void ExportBenchmarkCsv(string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Records,HashAvgMicroseconds,LinearAvgMicroseconds,HashLookups,LinearLookups,Speedup");
            foreach (BenchmarkRowView r in BenchmarkRows)
            {
                sb.AppendLine(string.Join(",",
                    r.N.ToString(CultureInfo.InvariantCulture),
                    r.HashMicros.ToString("F4", CultureInfo.InvariantCulture),
                    r.LinearMicros.ToString("F4", CultureInfo.InvariantCulture),
                    r.HashLookups.ToString(CultureInfo.InvariantCulture),
                    r.LinearLookups.ToString(CultureInfo.InvariantCulture),
                    r.Speedup.ToString("F1", CultureInfo.InvariantCulture)));
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        public bool HasChangeLog => ChangeLogRows.Count > 0;

        public void ExportChangeLogCsv(string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine("When,OfficerBadge,Action,Passport,FullName");
            foreach (EclChangeLogRow r in ChangeLogRows)
            {
                sb.AppendLine(string.Join(",",
                    CsvCell(r.WhenText), CsvCell(r.ChangedBy), CsvCell(r.ActionText),
                    CsvCell(r.PassportNumber), CsvCell(r.FullName)));
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static string CsvCell(string? value) => "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";
    }
}
