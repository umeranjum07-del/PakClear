using System;
using System.Windows;

namespace PakClear.Views
{
    /// <summary>
    /// Keeps a window fully inside the visible desktop area (screen minus taskbar), so its title bar can
    /// always be reached on small laptop screens, and centres it there.
    /// </summary>
    public static class WindowFit
    {
        public static void ToWorkArea(Window window, double maxFraction = 0.96)
        {
            Rect area = SystemParameters.WorkArea;
            double maxWidth = Math.Floor(area.Width * maxFraction);
            double maxHeight = Math.Floor(area.Height * maxFraction);

            if (window.MinWidth > maxWidth) window.MinWidth = maxWidth;
            if (window.MinHeight > maxHeight) window.MinHeight = maxHeight;
            if (double.IsNaN(window.Width) || window.Width > maxWidth) window.Width = maxWidth;
            if (double.IsNaN(window.Height) || window.Height > maxHeight) window.Height = maxHeight;

            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = area.Left + (area.Width - window.Width) / 2;
            window.Top = area.Top + (area.Height - window.Height) / 2;
        }
    }
}
