using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PakClear.Services.Camera;
using PakClear.ViewModels;

namespace PakClear.Views
{
    public partial class OfficerConsoleWindow : Window
    {
        private readonly ConsoleCameraBridge _cameraBridge = new();
        private bool _isFullScreen;

        public OfficerConsoleWindow() : this(isStandaloneMode: false)
        {
        }

        public OfficerConsoleWindow(bool isStandaloneMode)
        {
            InitializeComponent();

            if (isStandaloneMode)
            {
                Width = 1450;
                Title = "PakClear — FIA Officer Console (Standalone Test Mode)";
            }

            // Keep the console inside the visible screen and open it maximised.
            // (A fixed 820 px height is taller than many laptop screens, which pushed the
            //  title bar off-screen so the window could not be moved or resized.)
            var workArea = SystemParameters.WorkArea;
            MinWidth = 960;
            MinHeight = 600;
            Width = Math.Min(Width, workArea.Width);
            Height = Math.Min(Height, workArea.Height);
            WindowState = WindowState.Maximized;

            // F11 switches fullscreen on/off (same as the Kiosk).
            PreviewKeyDown += OnPreviewKeyDown;

            if (DataContext is OfficerConsoleViewModel vm)
            {
                vm.IsStandaloneMode = isStandaloneMode;
            }

            Loaded += (_, _) => _cameraBridge.Start();
            Closed += OnWindowClosed;
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.F11) return;

            _isFullScreen = !_isFullScreen;
            WindowStyle = _isFullScreen ? WindowStyle.None : WindowStyle.SingleBorderWindow;
            WindowState = WindowState.Normal;
            WindowState = WindowState.Maximized;
            e.Handled = true;
        }

        private void OnWindowClosed(object? sender, EventArgs e)
        {
            _cameraBridge.Stop();
            if (DataContext is OfficerConsoleViewModel vm)
            {
                vm.Cleanup();
            }
        }
    }

    /// <summary>
    /// Attached property helper so WPF PasswordBox can bind cleanly to a ViewModel string property (MVVM).
    /// </summary>
    public static class PasswordBoxHelper
    {
        public static readonly DependencyProperty BindPasswordProperty =
            DependencyProperty.RegisterAttached(
                "BindPassword",
                typeof(bool),
                typeof(PasswordBoxHelper),
                new PropertyMetadata(false, OnBindPasswordChanged));

        public static readonly DependencyProperty BoundPasswordProperty =
            DependencyProperty.RegisterAttached(
                "BoundPassword",
                typeof(string),
                typeof(PasswordBoxHelper),
                new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnBoundPasswordChanged));

        private static readonly DependencyProperty IsUpdatingProperty =
            DependencyProperty.RegisterAttached(
                "IsUpdating",
                typeof(bool),
                typeof(PasswordBoxHelper),
                new PropertyMetadata(false));

        public static bool GetBindPassword(DependencyObject dp) => (bool)dp.GetValue(BindPasswordProperty);
        public static void SetBindPassword(DependencyObject dp, bool value) => dp.SetValue(BindPasswordProperty, value);

        public static string GetBoundPassword(DependencyObject dp) => (string)dp.GetValue(BoundPasswordProperty);
        public static void SetBoundPassword(DependencyObject dp, string value) => dp.SetValue(BoundPasswordProperty, value);

        private static bool GetIsUpdating(DependencyObject dp) => (bool)dp.GetValue(IsUpdatingProperty);
        private static void SetIsUpdating(DependencyObject dp, bool value) => dp.SetValue(IsUpdatingProperty, value);

        private static void OnBindPasswordChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not PasswordBox passwordBox) return;

            if ((bool)e.OldValue)
                passwordBox.PasswordChanged -= HandlePasswordChanged;

            if ((bool)e.NewValue)
                passwordBox.PasswordChanged += HandlePasswordChanged;
        }

        private static void OnBoundPasswordChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not PasswordBox passwordBox) return;

            passwordBox.PasswordChanged -= HandlePasswordChanged;

            if (!GetIsUpdating(passwordBox))
            {
                passwordBox.Password = e.NewValue as string ?? string.Empty;
            }

            passwordBox.PasswordChanged += HandlePasswordChanged;
        }

        private static void HandlePasswordChanged(object sender, RoutedEventArgs e)
        {
            if (sender is not PasswordBox passwordBox) return;

            SetIsUpdating(passwordBox, true);
            SetBoundPassword(passwordBox, passwordBox.Password);
            SetIsUpdating(passwordBox, false);
        }
    }
}