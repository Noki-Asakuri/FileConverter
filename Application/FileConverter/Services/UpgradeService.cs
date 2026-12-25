// <copyright file="UpgradeService.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Services
{
    using System;
    using System.IO;
    using System.Net;
    using System.Security.Cryptography;
    using System.Text.RegularExpressions;
    using System.Threading.Tasks;
    using System.Xml;
    using System.Xml.Serialization;

    using CommunityToolkit.Mvvm.ComponentModel;

    using FileConverter.Annotations;
    using FileConverter.Diagnostics;

    public class UpgradeService : ObservableObject, IUpgradeService
    {
        // The version.xml file of this branch is updated by .github/scripts/publish.sh once the release is published.
        private const string BaseURI = "https://raw.githubusercontent.com/Noki-Asakuri/FileConverter/integration/";

        [NotNull]
        private readonly WebClient webClient = new WebClient();

        private readonly object downloadProgressLock = new object();

        private UpgradeVersionDescription upgradeVersionDescription;

        private bool installerTransferInProgress;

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
            Task<UpgradeVersionDescription> task = null;
            try
            {
#if DEBUG
                task = this.DownloadLatestVersionDescription();
#else
                long fileTime = Registry.GetValue<long>(Registry.Keys.LastUpdateCheckDate);
                DateTime lastUpdateDateTime = DateTime.FromFileTime(fileTime);

                TimeSpan durationSinceLastUpdate = DateTime.Now.Subtract(lastUpdateDateTime);
                if (durationSinceLastUpdate > new TimeSpan(1, 0, 0, 0))
                {
                    task = this.DownloadLatestVersionDescription();
                }
#endif
            }
            catch (Exception exception)
            {
                Diagnostics.Debug.Log($"Failed to check upgrade: {exception.Message}.");
            }

            if (task == null)
            {
                return null;
            }

            UpgradeVersionDescription versionDescription = await task;

            if (versionDescription == null)
            {
                return null;
            }

            Registry.SetValue(Registry.Keys.LastUpdateCheckDate, DateTime.Now.ToFileTime());

            if (versionDescription.LatestVersion <= Application.ApplicationVersion)
            {
                return null;
            }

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
                Task<Stream> openReadTaskAsync = this.webClient.OpenReadTaskAsync(uri);
                if (openReadTaskAsync == null)
                {
                    return null;
                }

                Stream stream = await openReadTaskAsync;
                using (StreamReader reader = new StreamReader(stream))
                {
                    this.UpgradeVersionDescription.ChangeLog = reader.ReadToEnd();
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

            UpgradeVersionDescription description = null;
            try
            {
                Stream stream = await this.webClient.OpenReadTaskAsync(uri);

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

                using (XmlReader xmlReader = XmlReader.Create(stream, xmlReaderSettings))
                {
                    description = (UpgradeVersionDescription)serializer.Deserialize(xmlReader);
                }
            }
            catch (Exception)
            {
                Debug.Log("Error while retrieving change log.");
                return null;
            }

            return description;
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

            Uri uri = new Uri(this.UpgradeVersionDescription.InstallerURL);

            string fileName = "FileConverter-setup.msi";
            Regex retrieveFileNameRegex = new Regex("/([^/]*)");
            MatchCollection matchCollection = retrieveFileNameRegex.Matches(this.UpgradeVersionDescription.InstallerURL);
            if (matchCollection.Count > 0)
            {
                Match match = matchCollection[matchCollection.Count - 1];
                if (match.Groups.Count > 1)
                {
                    fileName = match.Groups[1].Value;
                }
            }

            // Use a new folder for each download: another instance of the application can download the same upgrade.
            string installerFolder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FileConverter-" + System.IO.Path.GetRandomFileName());
            string installerPath = System.IO.Path.Combine(installerFolder, fileName);

            this.UpgradeVersionDescription.InstallerPath = installerPath;
            this.UpgradeVersionDescription.InstallerDownloadInProgress = true;
            this.UpgradeVersionDescription.InstallerDownloadProgress = 0;

            // Source: https://stackoverflow.com/questions/2859790/the-request-was-aborted-could-not-create-ssl-tls-secure-channel#2904963
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;

            // Download from the thread pool: at exit, the application blocks the main thread until the end of the download, so
            // nothing here should need the main thread to complete.
            await Task.Run(() => this.DownloadInstallerFile(uri, installerPath));
        }

        private async Task DownloadInstallerFile(Uri uri, string installerPath)
        {
            try
            {
                this.checkedInstaller?.Dispose();
                this.checkedInstaller = null;
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(installerPath));

                this.SetInstallerTransferInProgress(true);
                try
                {
                    // Don't share the web client with the change log download, it doesn't support concurrent operations.
                    using (WebClient installerWebClient = new WebClient())
                    {
                        installerWebClient.DownloadProgressChanged += this.WebClient_DownloadProgressChanged;
                        await installerWebClient.DownloadFileTaskAsync(uri, installerPath);
                    }
                }
                finally
                {
                    this.SetInstallerTransferInProgress(false);
                }

                this.checkedInstaller = this.OpenCheckedInstaller(installerPath);

                this.UpgradeVersionDescription.InstallerDownloadProgress = 100;
            }
            catch (Exception exception)
            {
                this.UpgradeVersionDescription.NeedToUpgrade = false;
                this.UpgradeVersionDescription.InstallerDownloadProgress = 0;
                Debug.Log(exception.ToString());
                UpgradeService.DeleteInstallerFolder(installerPath);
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

        private static void DeleteInstallerFolder(string installerPath)
        {
            try
            {
                Directory.Delete(System.IO.Path.GetDirectoryName(installerPath), recursive: true);
            }
            catch (Exception exception)
            {
                // For example when an antivirus is reading the file.
                Debug.Log($"Failed to delete the downloaded installer: {exception.Message}.");
            }
        }

        private void SetInstallerTransferInProgress(bool inProgress)
        {
            lock (this.downloadProgressLock)
            {
                this.installerTransferInProgress = inProgress;
            }
        }

        private void WebClient_DownloadProgressChanged(object sender, DownloadProgressChangedEventArgs eventArgs)
        {
            // Events are raised from the thread pool, a late one should not override a more recent progress or the result.
            lock (this.downloadProgressLock)
            {
                if (this.installerTransferInProgress &&
                    eventArgs.ProgressPercentage > this.UpgradeVersionDescription.InstallerDownloadProgress)
                {
                    this.UpgradeVersionDescription.InstallerDownloadProgress = eventArgs.ProgressPercentage;
                }
            }
        }
    }
}
