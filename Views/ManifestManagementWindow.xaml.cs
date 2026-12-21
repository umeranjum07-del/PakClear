using System.Windows;
using Microsoft.Win32;
using PakClear.ViewModels;

namespace PakClear.Views
{
    public partial class ManifestManagementWindow : Window
    {
        public ManifestManagementWindow() : this(new ManifestManagementViewModel())
        {
        }

        public ManifestManagementWindow(ManifestManagementViewModel viewModel)
        {
            InitializeComponent();
            WindowFit.ToWorkArea(this);
            DataContext = viewModel;
        }

        private void BrowseAndScanBoardingPass_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Select Boarding Pass Image",
                Filter = "Image Files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All Files (*.*)|*.*"
            };

            if (dialog.ShowDialog(this) == true && DataContext is ManifestManagementViewModel vm)
            {
                vm.OcrImagePath = dialog.FileName;
                if (vm.ScanBoardingPassFileCommand.CanExecute(dialog.FileName))
                {
                    vm.ScanBoardingPassFileCommand.Execute(dialog.FileName);
                }
            }
        }
    }
}
