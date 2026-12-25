// <copyright file="InputExtension.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ViewModels
{
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.DependencyInjection;

    using FileConverter.ConversionJobs;

    public class InputExtension : ObservableObject
    {
        private string name;
        private bool isAvailable;
        private string toolTip;

        public InputExtension(string name)
        {
            this.Name = name;

            ConversionJob_Office.ApplicationName officeApplication = Helpers.GetOfficeApplicationCompatibleWithExtension(name);

            this.IsAvailable = officeApplication == ConversionJob_Office.ApplicationName.None || Helpers.IsMicrosoftOfficeApplicationAvailable(officeApplication);
            if (!this.IsAvailable)
            {                switch (officeApplication)
                {
                    case ConversionJob_Office.ApplicationName.Word:
                        this.ToolTip = Properties.Resources.ErrorMicrosoftWordIsNotAvailable;
                        break;

                    case ConversionJob_Office.ApplicationName.PowerPoint:
                        this.ToolTip = Properties.Resources.ErrorMicrosoftPowerPointIsNotAvailable;
                        break;

                    case ConversionJob_Office.ApplicationName.Excel:
                        this.ToolTip = Properties.Resources.ErrorMicrosoftExcelIsNotAvailable;
                        break;
                }
            }
        }

        public string Name
        {
            get => this.name;

            set
            {
                this.name = value;
                this.OnPropertyChanged();
            }
        }

        /// <summary>
        /// Gets a value indicating whether the application needed to convert this type of file is installed.
        /// </summary>
        public bool IsAvailable
        {
            get => this.isAvailable;

            private set
            {
                this.isAvailable = value;
                this.OnPropertyChanged();
            }
        }
        public string ToolTip
        {
            get => this.toolTip;

            set
            {
                this.toolTip = value;
                this.OnPropertyChanged();
            }
        }

        public bool IsChecked
        {
            get
            {
                SettingsViewModel settingsViewModel = Ioc.Default.GetRequiredService<SettingsViewModel>();
                PresetNode selectedPreset = settingsViewModel.SelectedPreset;
                if (selectedPreset == null)
                {
                    return false;
                }

                return selectedPreset.Preset.InputTypes.Contains(this.name.ToLowerInvariant());
            }

            set
            {
                SettingsViewModel settingsViewModel = Ioc.Default.GetRequiredService<SettingsViewModel>();
                PresetNode selectedPreset = settingsViewModel.SelectedPreset;

                if (value)
                {
                    selectedPreset?.Preset.AddInputType(this.name.ToLowerInvariant());
                }
                else
                {
                    selectedPreset?.Preset.RemoveInputType(this.name.ToLowerInvariant());
                }

                this.OnPropertyChanged(nameof(this.IsChecked));
            }
        }

        internal void OnCategoryChanged()
        {
            this.OnPropertyChanged(nameof(this.IsChecked));
        }
    }
}