using System;
using PakClear.Views.Kiosk;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using PakClear.Database;
using PakClear.Views;

namespace PakClear.ViewModels
{
    public class LauncherViewModel : ViewModelBase
    {
        private string _dbStatus = "Checking SQL Server 2022...";
        public string DbStatus { get => _dbStatus; set => SetProperty(ref _dbStatus, value); }

        private string _dbStatusColor = "#F59E0B"; // Amber
        public string DbStatusColor { get => _dbStatusColor; set => SetProperty(ref _dbStatusColor, value); }

        public ICommand LaunchKioskCommand { get; }
        public ICommand LaunchOfficerConsoleCommand { get; }
        public ICommand LaunchDualWindowCommand { get; }
        public ICommand LaunchManifestModuleCommand { get; }
        public ICommand LaunchStandaloneConsoleCommand { get; }
        public ICommand TestConnectionCommand { get; }

        public LauncherViewModel()
        {
            LaunchKioskCommand = new RelayCommand(LaunchKiosk);
            LaunchOfficerConsoleCommand = new RelayCommand(LaunchOfficerConsole);
            LaunchDualWindowCommand = new RelayCommand(LaunchDualWindow);
            LaunchManifestModuleCommand = new RelayCommand(param => LaunchManifestModule(param as string));
            LaunchStandaloneConsoleCommand = new RelayCommand(LaunchStandaloneConsole);
            TestConnectionCommand = new RelayCommand(async () => await CheckDatabaseAsync());

            _ = CheckDatabaseAsync();
        }

        private async Task CheckDatabaseAsync()
        {
            DbStatus = "Connecting to (localdb)\\MSSQLLocalDB [PakClearDB]...";
            DbStatusColor = "#F59E0B";

            bool ok = await DatabaseConnection.TestConnectionAsync();
            if (ok)
            {
                DbStatus = "Connected to SQL Server 2022 (PakClearDB Active) ✓";
                DbStatusColor = "#10B981"; // Emerald Green
            }
            else
            {
                DbStatus = "SQL Server Offline (Using In-Memory Fallback Seed Engine) ⚠";
                DbStatusColor = "#EF4444"; // Red
            }
        }

        public void LaunchKiosk()
        {
            var kiosk = new KioskShellWindow();
            kiosk.Show();
        }

        public void LaunchOfficerConsole()
        {
            var console = new OfficerConsoleWindow();
            console.Show();
        }

        public void LaunchDualWindow()
        {
            Rect area = SystemParameters.WorkArea;
            double gap = 8;
            double halfWidth = (area.Width - gap * 3) / 2;
            double height = area.Height - gap * 2;

            // Kiosk on the left half
            var kiosk = new KioskShellWindow
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                WindowState = WindowState.Normal,
                Width = halfWidth,
                Height = height,
                Left = area.Left + gap,
                Top = area.Top + gap
            };
            kiosk.Show();

            // Officer Console on the right half (normal, not maximised, so both stay visible)
            var console = new OfficerConsoleWindow
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                WindowState = WindowState.Normal,
                Width = halfWidth,
                Height = height,
                Left = area.Left + gap * 2 + halfWidth,
                Top = area.Top + gap
            };
            console.Show();
        }

        public void LaunchStandaloneConsole()
        {
            var console = new OfficerConsoleWindow(isStandaloneMode: true);
            console.Show();
        }

        public void LaunchManifestModule(string? initialTab = null)
        {
            var vm = new ManifestManagementViewModel();
            if (!string.IsNullOrWhiteSpace(initialTab) &&
                Enum.TryParse<ModuleDTab>(initialTab, ignoreCase: true, out var tab))
            {
                vm.ActiveTab = tab;
            }

            var manifestWindow = new ManifestManagementWindow(vm);
            manifestWindow.Show();
        }
    }
}