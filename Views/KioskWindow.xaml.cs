using System;
using System.Windows;
using System.Windows.Media.Imaging;
using PakClear.Services.Camera;
using PakClear.ViewModels;

namespace PakClear.Views
{
    public partial class KioskWindow : Window
    {
        public KioskWindow()
        {
            InitializeComponent();

            // Window ko screen ke work area (taskbar ke baghair) ke andar rakhta hai,
            // taake title bar hamesha nazar aaye.
            WindowFit.ToWorkArea(this);

            Loaded += OnLoaded;
            Closed += OnClosed;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            CameraService.Instance.FrameReady -= OnCameraFrameReady;
            CameraService.Instance.FrameReady += OnCameraFrameReady;
            CameraService.Instance.CameraError -= OnCameraError;
            CameraService.Instance.CameraError += OnCameraError;
            CameraService.Instance.Start(new KioskIdleMode());
        }

        private void OnClosed(object? sender, EventArgs e)
        {
            CameraService.Instance.FrameReady -= OnCameraFrameReady;
            CameraService.Instance.CameraError -= OnCameraError;
            CameraService.Instance.Stop();
        }

        private void OnCameraFrameReady(BitmapSource frame)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (DataContext is KioskViewModel vm)
                {
                    vm.CameraFrame = frame;
                }
            });
        }

        private void OnCameraError(string error)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (DataContext is KioskViewModel vm)
                {
                    vm.StatusMessage = error;
                }
            });
        }
    }
}
