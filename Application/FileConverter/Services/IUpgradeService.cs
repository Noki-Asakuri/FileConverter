// <copyright file="IUpgradeService.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Services
{
    using System.Threading.Tasks;

    public interface IUpgradeService
    {
        event System.EventHandler<UpgradeVersionDescription> NewVersionAvailable;

        UpgradeVersionDescription UpgradeVersionDescription
        {
            get;
        }

        /// <summary>
        /// Check for upgrade, at most once a day. Failures are only logged.
        /// </summary>
        Task<UpgradeVersionDescription> CheckForUpgrade();

        /// <summary>
        /// Check for upgrade, even if it has already been done today.
        /// </summary>
        /// <returns>The available upgrade, or null when the application is up to date.</returns>
        /// <exception cref="System.Exception">The latest version can't be retrieved.</exception>
        Task<UpgradeVersionDescription> CheckForUpgradeNow();

        Task<string> DownloadChangeLog();

        Task StartUpgrade();

        void CancelUpgrade();
    }
}
