// <copyright file="ThemeManager.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter
{
    using System;
    using System.Runtime.InteropServices;
    using System.Windows;
    using System.Windows.Interop;
    using System.Windows.Media;

    using Microsoft.Win32;

    /// <summary>
    /// Load the colors of the theme in the application resources, and apply them to the title bar of the windows.
    /// </summary>
    public static class ThemeManager
    {
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_CAPTION_COLOR = 35;
        private const int DWMWA_COLOR_DEFAULT = -1;

        private static ApplicationTheme theme = ApplicationTheme.System;
        private static ResourceDictionary colors;
        private static string colorsName;

        public static ApplicationTheme Theme
        {
            get => ThemeManager.theme;

            set
            {
                ThemeManager.theme = value;
                ThemeManager.Refresh();
            }
        }

        private static bool IsSystemDark
        {
            get
            {
                try
                {
                    // The value doesn't exist before Windows 10.
                    object value = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
                    return value is int useLightTheme && useLightTheme == 0;
                }
                catch (Exception exception)
                {
                    Diagnostics.Debug.Log($"Can't read the theme of Windows: {exception.Message}");
                    return false;
                }
            }
        }

        public static void Initialize(ApplicationTheme theme)
        {
            ThemeManager.Theme = theme;
            SystemEvents.UserPreferenceChanged += ThemeManager.SystemEvents_UserPreferenceChanged;
        }

        /// <summary>
        /// Use the theme for the title bar of the window. Must be called before showing the window.
        /// </summary>
        public static void RegisterWindow(Window window)
        {
            window.SourceInitialized += (sender, args) => ThemeManager.UpdateTitleBar(window);
        }

        private static void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs args)
        {
            if (args.Category == UserPreferenceCategory.General || args.Category == UserPreferenceCategory.Color || args.Category == UserPreferenceCategory.Accessibility)
            {
                // Let WPF update its system parameters first.
                System.Windows.Application.Current?.Dispatcher.BeginInvoke((Action)ThemeManager.Refresh);
            }
        }

        private static void Refresh()
        {
            string name;
            if (SystemParameters.HighContrast)
            {
                name = "HighContrast";
            }
            else if (ThemeManager.theme == ApplicationTheme.Dark || (ThemeManager.theme == ApplicationTheme.System && ThemeManager.IsSystemDark))
            {
                name = "Dark";
            }
            else
            {
                name = "Light";
            }

            // There are several high contrast themes: their colors can change.
            if (name == ThemeManager.colorsName && name != "HighContrast")
            {
                return;
            }

            System.Windows.Application application = System.Windows.Application.Current;
            ResourceDictionary newColors = new ResourceDictionary { Source = new Uri($"/FileConverter;component/Views/Resources/Themes/{name}.xaml", UriKind.Relative) };

            // The last dictionary has the priority. Add the new colors before removing the previous ones: they are never missing.
            application.Resources.MergedDictionaries.Add(newColors);
            if (ThemeManager.colors != null)
            {
                application.Resources.MergedDictionaries.Remove(ThemeManager.colors);
            }

            ThemeManager.colors = newColors;
            ThemeManager.colorsName = name;

            foreach (Window window in application.Windows)
            {
                ThemeManager.UpdateTitleBar(window);
            }
        }

        private static void UpdateTitleBar(Window window)
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            // These calls fail without consequences on the versions of Windows that don't support them.
            int isDark = ThemeManager.colorsName == "Dark" ? 1 : 0;
            if (DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref isDark, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref isDark, sizeof(int));
            }

            int captionColor = DWMWA_COLOR_DEFAULT;
            if (ThemeManager.colorsName != "HighContrast" && window.TryFindResource("WindowBackgroundBrush") is SolidColorBrush background)
            {
                captionColor = background.Color.R | (background.Color.G << 8) | (background.Color.B << 16);
            }

            DwmSetWindowAttribute(handle, DWMWA_CAPTION_COLOR, ref captionColor, sizeof(int));
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    }
}
