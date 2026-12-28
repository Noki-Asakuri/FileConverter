// <copyright file="Languages.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;

    public static class Languages
    {
        /// <summary>
        /// Get the cultures that have a translation next to the application.
        /// </summary>
        public static IEnumerable<CultureInfo> GetSupportedCultures()
        {
            string resources = typeof(Languages).Assembly.GetName().Name + ".resources.dll";
            foreach (CultureInfo culture in CultureInfo.GetCultures(CultureTypes.AllCultures))
            {
                if (!string.IsNullOrEmpty(culture.Name) && File.Exists(Path.Combine(AppContext.BaseDirectory, culture.Name, resources)))
                {
                    yield return culture;
                }
            }
        }

        /// <summary>
        /// Use a language in the current thread and in the ones that will be created.
        /// </summary>
        public static void Activate(CultureInfo culture)
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.DefaultThreadCurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
        }
    }
}
