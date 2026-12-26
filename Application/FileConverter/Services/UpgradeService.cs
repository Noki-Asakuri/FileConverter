// <copyright file="UpgradeService.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Services
{
    using System;
    using System.IO;
    using System.Net;
    using System.Security.Cryptography;
    using System.Threading.Tasks;
    using System.Xml;
    using System.Xml.Serialization;

    using CommunityToolkit.Mvvm.ComponentModel;

    using FileConverter.Diagnostics;

    public class UpgradeService : ObservableObject, IUpgradeService
    {
        // The version.xml file of this branch is updated by .github/scripts/publish.sh once the release is published.
        private const string BaseURI = "https://raw.githubusercontent.com/Noki-Asakuri/FileConverter/integration/";

        private const string InstallerFolderPrefix = "FileConverter-Upgrade-";

        private const string InstallerFileName = "FileConverter-setup.msi";

        private static readonly TimeSpan VersionDownloadTimeout = TimeSpan.FromSeconds(30);

        private readonly object downloadProgressLock = new object();

        private UpgradeVersionDescription upgradeVersionDescription;

        // The web client of the current transfer, null when there is none.
        private WebClient installerWebClient;

        // Kept open from the check of the installer until the application exits, so that nothing can change the file before it runs.
        private FileStream checkedInstaller;

        public UpgradeService()
        {
            this.UpgradeVersionDescription = new UpgradeVersionDescription();
        }

        public event EventHandler<UpgradeVersionDescription> NewVersionAvailable;

        public UpgradeVersionDescription UpgradeVersionDescription
        {
            get => this.upgradeVersionDescription;
            private set
            {
                this.upgradeVersionDescription = value;
                this.OnPropertyChanged();
            }
        }
        
        public async Task<UpgradeVersionDescription> CheckForUpgrade()
        {
            try
            {
#if !DEBUG
                long fileTime = Registry.GetValue<long>(Registry.Keys.LastUpdateCheckDate);
                DateTime lastUpdateDateTime = DateTime.FromFileTime(fileTime);

                TimeSpan durationSinceLastUpdate = DateTime.Now.Subtract(lastUpdateDateTime);
                if (durationSinceLastUpdate <= new TimeSpan(1, 0, 0, 0))
                {
                    return null;
                }
#endif

                return await this.CheckForUpgradeNow();
            }
            catch (Exception exception)
            {
                Debug.Log($"Failed to check upgrade: {exception.Message}.");
                return null;
            }
        }

        public async Task<UpgradeVersionDescription> CheckForUpgradeNow()
        {
            UpgradeVersionDescription versionDescription = await this.DownloadLatestVersionDescription();

            Registry.SetValue(Registry.Keys.LastUpdateCheckDate, DateTime.Now.ToFileTime());

            // Keep the description of an upgrade already started: it contains the state of its download.
            UpgradeVersionDescription current = this.UpgradeVersionDescription;
            if (current.NeedToUpgrade || current.InstallerDownloadInProgress)
            {
                return current;
            }

            if (versionDescription.LatestVersion <= Application.ApplicationVersion)
            {
                return null;
            }

            // The change log can already be displayed in the settings.
            versionDescription.ChangeLog = current.ChangeLog;
            this.UpgradeVersionDescription = versionDescription;

            this.NewVersionAvailable?.Invoke(this, versionDescription);
            return versionDescription;
        }

        public async Task<string> DownloadChangeLog()
        {
            if (this.UpgradeVersionDescription == null)
            {
                throw new ArgumentNullException(nameof(this.UpgradeVersionDescription));
            }

            this.UpgradeVersionDescription.ChangeLog = Properties.Resources.DownloadingChangeLog;

            Uri uri = new Uri(UpgradeService.BaseURI + "CHANGELOG.md");
            try
            {
                // The settings and the upgrade window can both download the change log: a web client doesn't support concurrent operations.
                using (WebClient client = new WebClient())
                using (Stream stream = await client.OpenReadTaskAsync(uri))
                using (StreamReader reader = new StreamReader(stream))
                {
                    string changeLog = await reader.ReadToEndAsync();

                    // A check can have replaced the description in the meantime.
                    this.UpgradeVersionDescription.ChangeLog = changeLog;
                }
            }
            catch (Exception)
            {
                Debug.LogError("Error while retrieving change log.");
                return null;
            }

            return this.UpgradeVersionDescription.ChangeLog;
        }

        public async Task StartUpgrade()
        {
            if (this.UpgradeVersionDescription == null)
            {
                Debug.Log("Can't start upgrade because no check upgrade have been done.");
                return;
            }

            try
            {
                this.UpgradeVersionDescription.NeedToUpgrade = true;
                await this.DownloadInstaller();
            }
            catch (Exception exception)
            {
                Debug.Log($"Failed to download upgrade: {exception.Message}.");
            }
        }

        public void CancelUpgrade()
        {
            if (this.UpgradeVersionDescription == null)
            {
                Debug.Log("Can't cancel upgrade because there is no upgrade in progress.");
                return;
            }

            Debug.Log("Cancel application upgrade.");
            this.UpgradeVersionDescription.NeedToUpgrade = false;
        }

        private async Task<UpgradeVersionDescription> DownloadLatestVersionDescription()
        {
#if BUILD32
            Uri uri = new Uri(UpgradeService.BaseURI + "version (x86).xml");
#else
            Uri uri = new Uri(UpgradeService.BaseURI + "version.xml");
#endif

            byte[] content;
            using (WebClient client = new WebClient())
            {
                // The asynchronous requests have no timeout, and look for the address of the server before returning: don't block the main thread.
                Task<byte[]> download = Task.Run(() => client.DownloadDataTaskAsync(uri));
                if (await Task.WhenAny(download, Task.Delay(UpgradeService.VersionDownloadTimeout)) != download)
                {
                    // Cancelling can wait for the end of the search of the proxy.
                    _ = Task.Run(() => client.CancelAsync());
                    throw new TimeoutException("The server doesn't answer.");
                }

                content = await download;
            }

            XmlRootAttribute xmlRoot = new XmlRootAttribute
            {
                ElementName = "Version"
            };

            XmlSerializer serializer = new XmlSerializer(typeof(UpgradeVersionDescription), xmlRoot);

            XmlReaderSettings xmlReaderSettings = new XmlReaderSettings
            {
                IgnoreWhitespace = true,
                IgnoreComments = true
            };

            using (XmlReader xmlReader = XmlReader.Create(new MemoryStream(content), xmlReaderSettings))
            {
                UpgradeVersionDescription description = (UpgradeVersionDescription)serializer.Deserialize(xmlReader);
                if (description == null || description.LatestVersion == default(FileConverter.Version))
                {
                    throw new InvalidDataException("The latest version is missing.");
                }

                return description;
            }
        }

        private async Task DownloadInstaller()
        {
            if (this.UpgradeVersionDescription == null)
            {
                throw new ArgumentNullException(nameof(this.UpgradeVersionDescription));
            }

            if (this.UpgradeVersionDescription.InstallerDownloadInProgress)
            {
                throw new Exception("The installer download is currently in progress.");
            }

            // Use a new folder for each download: another instance of the application can download the same upgrade.
            string installerFolder = Path.Combine(Path.GetTempPath(), UpgradeService.InstallerFolderPrefix + Path.GetRandomFileName());
            string installerPath = Path.Combine(installerFolder, UpgradeService.InstallerFileName);

            this.UpgradeVersionDescription.InstallerPath = installerPath;
            this.UpgradeVersionDescription.InstallerDownloadInProgress = true;
            this.UpgradeVersionDescription.InstallerDownloadProgress = 0;

            // Source: https://stackoverflow.com/questions/2859790/the-request-was-aborted-could-not-create-ssl-tls-secure-channel#2904963
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;

            // Download from the thread pool: at exit, the application blocks the main thread until the end of the download, so
            // nothing here should need the main thread to complete.
            await Task.Run(() => this.DownloadInstallerFile(installerFolder, installerPath));
        }

        private async Task DownloadInstallerFile(string installerFolder, string installerPath)
        {
            try
            {
                this.checkedInstaller?.Dispose();
                this.checkedInstaller = null;
                UpgradeService.DeleteOldInstallers();
                Directory.CreateDirectory(installerFolder);

                // Don't share the web client with the change log download, it doesn't support concurrent operations.
                using (WebClient client = new WebClient())
                {
                    client.DownloadProgressChanged += this.WebClient_DownloadProgressChanged;
                    this.SetInstallerWebClient(client);
                    try
                    {
                        await client.DownloadFileTaskAsync(new Uri(this.UpgradeVersionDescription.InstallerURL), installerPath);
                    }
                    finally
                    {
                        this.SetInstallerWebClient(null);
                    }
                }

                this.checkedInstaller = this.OpenCheckedInstaller(installerPath);

                this.UpgradeVersionDescription.InstallerDownloadProgress = 100;
            }
            catch (Exception exception)
            {
                this.UpgradeVersionDescription.NeedToUpgrade = false;
                this.UpgradeVersionDescription.InstallerDownloadProgress = 0;
                Debug.Log(exception.ToString());
                UpgradeService.DeleteInstaller(installerFolder);
                Debug.LogError(exception is InvalidDataException ?
                    "The downloaded File Converter upgrade is not the expected file, so it will not be installed. Try again later." :
                    "Failed to download the new File Converter upgrade. You should try again or download it manually.");
            }
            finally
            {
                this.UpgradeVersionDescription.InstallerDownloadInProgress = false;
            }
        }

        private FileStream OpenCheckedInstaller(string installerPath)
        {
            // Other processes can read the file, like the Windows installer, but they can't write, rename or delete it.
            FileStream stream = new FileStream(installerPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                string hash;
                using (SHA256 sha256 = SHA256.Create())
                {
                    hash = BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", string.Empty);
                }

                // A missing hash is an error too: publish.sh always writes it.
                string expectedHash = this.UpgradeVersionDescription.InstallerSHA256?.Trim();
                if (!string.Equals(hash, expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"The SHA-256 of the installer is {hash} instead of '{expectedHash}'.");
                }

                return stream;
            }
            catch (Exception)
            {
                stream.Dispose();
                throw;
            }
        }

        private static void DeleteOldInstallers()
        {
            try
            {
                foreach (DirectoryInfo folder in new DirectoryInfo(Path.GetTempPath()).GetDirectories(UpgradeService.InstallerFolderPrefix + "*"))
                {
                    // A recent one can belong to another instance of the application, or to an upgrade being installed.
                    if (folder.CreationTimeUtc < DateTime.UtcNow.AddDays(-1))
                    {
                        UpgradeService.DeleteInstaller(folder.FullName);
                    }
                }
            }
            catch (Exception exception)
            {
                Debug.Log($"Failed to look for old installers: {exception.Message}.");
            }
        }

        private static void DeleteInstaller(string installerFolder)
        {
            try
            {
                // Never delete recursively: only the installer is expected in this folder.
                if (Directory.Exists(installerFolder))
                {
                    File.Delete(Path.Combine(installerFolder, UpgradeService.InstallerFileName));
                    Directory.Delete(installerFolder);
                }
            }
            catch (Exception exception)
            {
                // For example when an antivirus is reading the file.
                Debug.Log($"Failed to delete the downloaded installer: {exception.Message}.");
            }
        }

        private void SetInstallerWebClient(WebClient client)
        {
            lock (this.downloadProgressLock)
            {
                this.installerWebClient = client;
            }
        }

        private void WebClient_DownloadProgressChanged(object sender, DownloadProgressChangedEventArgs eventArgs)
        {
            // Events are raised from the thread pool, a late one should not override a more recent progress or the result.
            lock (this.downloadProgressLock)
            {
                if (sender != null && sender == this.installerWebClient &&
                    eventArgs.ProgressPercentage > this.UpgradeVersionDescription.InstallerDownloadProgress)
                {
                    this.UpgradeVersionDescription.InstallerDownloadProgress = eventArgs.ProgressPercentage;
                }
            }
        }
    }
}
