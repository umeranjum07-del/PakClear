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
            var screenWidth = SystemParameters.PrimaryScreenWidth;
            var screenHeight = SystemParameters.PrimaryScreenHeight;

            // Kiosk on Left Half
            var kiosk = new KioskShellWindow
            {
                Width = screenWidth * 0.48,
                Height = screenHeight * 0.90,
                Left = 10,
                Top = 40
            };
            kiosk.Show();

            // Officer Console on Right Half
            var console = new OfficerConsoleWindow
            {
                Width = screenWidth * 0.50,
                Height = screenHeight * 0.90,
                Left = screenWidth * 0.49,
                Top = 40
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