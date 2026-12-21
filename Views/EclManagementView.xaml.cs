using System;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PakClear.Models;
using PakClear.Services.Ecl;
using PakClear.ViewModels;

namespace PakClear.Views
{
    /// <summary>ECL watchlist section of the FIA Officer Console (Supervisor / Admin only).</summary>
    public partial class EclManagementView : UserControl
    {
        private EclManagementViewModel? ViewModel => DataContext as EclManagementViewModel;

        public EclManagementView()
        {
            InitializeComponent();
        }

        private Window? Owner => Window.GetWindow(this);

        private async void ImportCsv_Click(object sender, RoutedEventArgs e)
        {
            EclManagementViewModel? vm = ViewModel;
            if (vm == null) return;

            var dialog = new OpenFileDialog
            {
                Title = "Select ECL CSV file",
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*"
            };

            bool? picked = Owner != null ? dialog.ShowDialog(Owner) : dialog.ShowDialog();
            if (picked != true) return;

            EclImportSummary summary = await vm.ImportCsvAsync(dialog.FileName);
            ShowMessage(summary.ToText(), "CSV import",
                summary.Errors.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
        }

        private async void Remove_Click(object sender, RoutedEventArgs e)
        {
            EclManagementViewModel? vm = ViewModel;
            EclWatchlistEntry? selected = vm?.SelectedEntry;
            if (vm == null || selected == null) return;

            MessageBoxResult answer = ShowQuestion(
                $"Remove {selected.PassportNumber} ({selected.FullName}) from the active watchlist?\n\nThe record is kept and can be restored later. The change is logged against your badge.",
                "Remove from watchlist");

            if (answer == MessageBoxResult.Yes)
            {
                await vm.RemoveSelectedAsync();
            }
        }

        private async void Restore_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel == null) return;
            await ViewModel.RestoreSelectedAsync();
        }

        private void ExportBenchmark_Click(object sender, RoutedEventArgs e)
        {
            EclManagementViewModel? vm = ViewModel;
            if (vm == null) return;

            if (!vm.HasBenchmarkResults)
            {
                ShowMessage("Run the benchmark first.", "Export CSV", MessageBoxImage.Information);
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = "Save benchmark results",
                Filter = "CSV files (*.csv)|*.csv",
                FileName = "ecl_benchmark.csv"
            };

            bool? picked = Owner != null ? dialog.ShowDialog(Owner) : dialog.ShowDialog();
            if (picked != true) return;

            try
            {
                vm.ExportBenchmarkCsv(dialog.FileName);
                ShowMessage("Saved: " + dialog.FileName, "Export CSV", MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ShowMessage("Could not save the file: " + ex.Message, "Export CSV", MessageBoxImage.Warning);
            }
        }

        private void ExportChangeLog_Click(object sender, RoutedEventArgs e)
        {
            EclManagementViewModel? vm = ViewModel;
            if (vm == null) return;

            if (!vm.HasChangeLog)
            {
                ShowMessage("There are no change log entries to export yet.", "Export CSV", MessageBoxImage.Information);
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = "Save ECL change log",
                Filter = "CSV files (*.csv)|*.csv",
                FileName = "ecl_change_log.csv"
            };

            bool? picked = Owner != null ? dialog.ShowDialog(Owner) : dialog.ShowDialog();
            if (picked != true) return;

            try
            {
                vm.ExportChangeLogCsv(dialog.FileName);
                ShowMessage("Saved: " + dialog.FileName, "Export CSV", MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ShowMessage("Could not save the file: " + ex.Message, "Export CSV", MessageBoxImage.Warning);
            }
        }

        private void ShowMessage(string text, string caption, MessageBoxImage icon)
        {
            if (Owner != null) MessageBox.Show(Owner, text, caption, MessageBoxButton.OK, icon);
            else MessageBox.Show(text, caption, MessageBoxButton.OK, icon);
        }

        private MessageBoxResult ShowQuestion(string text, string caption)
        {
            return Owner != null
                ? MessageBox.Show(Owner, text, caption, MessageBoxButton.YesNo, MessageBoxImage.Question)
                : MessageBox.Show(text, caption, MessageBoxButton.YesNo, MessageBoxImage.Question);
        }
    }
}
