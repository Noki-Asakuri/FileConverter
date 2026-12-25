// <copyright file="ConversionService.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Services
{
    using System;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.Threading;

    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.DependencyInjection;

    using FileConverter.ConversionJobs;
    using FileConverter.Diagnostics;

    public class ConversionService : ObservableObject, IConversionService
    {
        private readonly List<ConversionJob> conversionJobs = new List<ConversionJob>();

        private readonly int numberOfConversionThread = 1;
        private readonly int numberOfImageConversionThread = 1;
        private readonly int numberOfHeavyConversionThread = 1;

        private ISettingsService settingsService;
        private Thread conversionQueueThread;
        private Thread[] jobThreads = new Thread[0];

        public ConversionService(ISettingsService settingsService) : this(settingsService, Environment.ProcessorCount)
        {
        }

        /// <remarks>Not public because it is only called directly by the tests.</remarks>
        internal ConversionService(ISettingsService settingsService, int processorCount)
        {
            if (settingsService == null)
            {
                throw new ArgumentNullException(nameof(settingsService));
            }

            this.settingsService = settingsService;

            this.ConversionJobs = this.conversionJobs.AsReadOnly();

            this.numberOfConversionThread = this.settingsService.Settings.MaximumNumberOfSimultaneousConversions;
            Debug.Log($"Maximum number of conversion threads: {this.numberOfConversionThread}");

            this.numberOfImageConversionThread = this.numberOfConversionThread;
            this.numberOfHeavyConversionThread = this.numberOfConversionThread;
            if (this.numberOfConversionThread <= 0)
            {
                this.numberOfConversionThread = System.Math.Min(16, System.Math.Max(2, processorCount / 2));
                this.numberOfImageConversionThread = System.Math.Min(6, this.numberOfConversionThread);
                this.numberOfHeavyConversionThread = 2;
                Debug.Log($"The number of processors on this computer is {processorCount}. Set the number of conversion threads to {this.numberOfConversionThread} ({this.numberOfImageConversionThread} for the images, {this.numberOfHeavyConversionThread} for the heavy conversions).");
            }
        }

        public event System.EventHandler<ConversionJobsTerminatedEventArgs> ConversionJobsTerminated;

        public ReadOnlyCollection<ConversionJob> ConversionJobs
        {
            get;
            private set;
        }

        public void RegisterConversionJob(ConversionJob conversionJob)
        {
            this.conversionJobs.Add(conversionJob);
            this.OnPropertyChanged(nameof(this.ConversionJobs));
        }

        public void ConvertFilesAsync()
        {
            this.conversionQueueThread = Helpers.InstantiateThread("ConversionQueueThread", this.ConvertFiles);
            this.conversionQueueThread.Start();
        }

        public void WaitForConversions()
        {
            this.conversionQueueThread?.Join();

            // A canceled or failed job is finished for the queue, but its thread can still be running.
            foreach (Thread jobThread in this.jobThreads)
            {
                jobThread?.Join();
            }
        }

        private void ConvertFiles()
        {
            // Prepare conversions.
            for (int index = 0; index < this.ConversionJobs.Count; index++)
            {
                this.ConversionJobs[index].PrepareConversion();
            }

            System.Collections.Specialized.StringCollection files = new System.Collections.Specialized.StringCollection();
            // Convert!
            this.jobThreads = new Thread[this.numberOfConversionThread];
            while (true)
            {
                // Compute conversion flags.
                ConversionFlags conversionFlags = ConversionFlags.None;
                bool allJobAreFinished = true;
                bool jobStarted = false;
                int imageJobCount = 0;
                int heavyJobCount = 0;
                for (int jobIndex = 0; jobIndex < this.conversionJobs.Count; jobIndex++)
                {
                    ConversionJob conversionJob = this.conversionJobs[jobIndex];
                    allJobAreFinished &= !(conversionJob.State == ConversionState.Ready || conversionJob.State == ConversionState.InProgress);

                    if (conversionJob.State == ConversionState.InProgress)
                    {
                        conversionFlags |= conversionJob.StateFlags;
                        imageJobCount += conversionJob.Category == ConversionJobCategory.Image ? 1 : 0;
                        heavyJobCount += conversionJob.Category == ConversionJobCategory.Heavy ? 1 : 0;
                    }
                }

                if (allJobAreFinished)
                {
                    break;
                }

                // Start job if possible.
                for (int jobIndex = 0; jobIndex < this.conversionJobs.Count; jobIndex++)
                {
                    ConversionJob conversionJob = this.conversionJobs[jobIndex];
                    if (conversionJob.State == ConversionState.Ready &&
                        conversionJob.CanStartConversion(conversionFlags) &&
                        (conversionJob.Category != ConversionJobCategory.Image || imageJobCount < this.numberOfImageConversionThread) &&
                        (conversionJob.Category != ConversionJobCategory.Heavy || heavyJobCount < this.numberOfHeavyConversionThread))
                    {
                        // Find a thread to execute the job.
                        Thread jobThread = null;
                        for (int threadIndex = 0; threadIndex < this.jobThreads.Length; threadIndex++)
                        {
                            Thread thread = this.jobThreads[threadIndex];
                            if (thread == null || !thread.IsAlive)
                            {
                                jobThread = Helpers.InstantiateThread(conversionJob.GetType().Name, this.ExecuteConversionJob);
                                this.jobThreads[threadIndex] = jobThread;
                                break;
                            }
                        }

                        if (jobThread != null)
                        {
                            jobThread.Start(conversionJob);

                            while (conversionJob.State == ConversionState.Ready)
                            {
                                // Wait the launch of the conversion thread before launching any other thread.
                                Thread.Sleep(1);
                            }

                            jobStarted = true;
                        }

                        if (!files.Contains(conversionJob.OutputFilePath))
                        {
                            files.Add(conversionJob.OutputFilePath);
                        }

                        break;
                    }
                }

                if (!jobStarted)
                {
                    Thread.Sleep(20);
                }
            }

            // Copy the output files to the clipboard
            if (this.settingsService.Settings.CopyFilesInClipboardAfterConversion && files.Count > 0)
            {
                Thread clipboardThread = Helpers.InstantiateThread("CopyFilesToClipboardThread", this.CopyFilesToClipboard);
                clipboardThread.SetApartmentState(ApartmentState.STA);
                clipboardThread.Start(files);
            }

            bool allConversionsSucceed = true;
            for (int index = 0; index < this.conversionJobs.Count; index++)
            {
                allConversionsSucceed &= this.conversionJobs[index].State == ConversionState.Done;
            }

            if (this.ConversionJobsTerminated != null)
            {
                this.ConversionJobsTerminated.Invoke(this, new ConversionJobsTerminatedEventArgs(allConversionsSucceed));
            }
        }

        private void ExecuteConversionJob(object parameter)
        {
            ConversionJob conversionJob = parameter as ConversionJob;
            if (conversionJob == null)
            {
                throw new System.ArgumentException("The parameter must be a conversion job.", nameof(parameter));
            }

            if (conversionJob.State != ConversionState.Ready)
            {
                Debug.LogError("Fail to execute conversion job.");
                return;
            }

            try
            {
                conversionJob.StartConversion();
            }
            catch (Exception exception)
            {
                Debug.LogError($"Failure during conversion: {exception}");
            }
        }

        private void CopyFilesToClipboard(object _filePaths)
        {
            try
            {
                System.Collections.Specialized.StringCollection FilePaths = _filePaths as System.Collections.Specialized.StringCollection;
                System.Windows.Forms.Clipboard.SetFileDropList(FilePaths);
                Debug.Log("Output files copied to the clipboard:");
                for (int index = 0; index < FilePaths.Count; index++)
                {
                    Debug.Log($"  {FilePaths[index]}");
                }
            }
            catch (Exception exception)
            {
                Debug.Log("Can't copy files to the clipboard.");
                Debug.Log($"An exception has been thrown: {exception}.");
            }
        }
    }
}
