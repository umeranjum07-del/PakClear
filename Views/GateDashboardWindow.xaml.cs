using System.Windows;
using PakClear.ViewModels;

namespace PakClear.Views
{
    public partial class GateDashboardWindow : Window
    {
        public GateDashboardWindow() : this(new ManifestManagementViewModel())
        {
        }

        public GateDashboardWindow(ManifestManagementViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
        }
    }
}
