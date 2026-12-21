using System.Windows;

namespace PakClear.Views
{
    public partial class LauncherWindow : Window
    {
        public LauncherWindow()
        {
            InitializeComponent();
            WindowFit.ToWorkArea(this);
        }
    }
}
