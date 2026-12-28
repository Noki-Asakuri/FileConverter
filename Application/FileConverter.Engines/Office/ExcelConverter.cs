// <copyright file="ExcelConverter.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;

    using FileConverter.ConversionJobs;

    internal sealed class ExcelConverter : OfficeConverter
    {
        // Value of XlFixedFormatType.
        private const int TypePdf = 0;

        private readonly PdfPageCounter pageCounter;
        private dynamic application;
        private dynamic document;

        public ExcelConverter(ConversionPreset preset, IConverterFactory factory, EngineOptions options) : base(preset, factory, OfficeApplication.Excel)
        {
            this.pageCounter = new PdfPageCounter(options);
        }

        protected override int CountPages(string inputPath)
        {
            // Excel can't tell reliably how many pages will be printed (hidden or empty sheets, charts...).
            return this.pageCounter.Count(this.ExportToTemporaryPdf(inputPath));
        }

        protected override void ExportToPdf(string inputPath, string pdfPath)
        {
            // Keep the application first, to be able to quit it if one of the settings is refused.
            this.application = OfficeInterop.CreateApplication(OfficeApplication.Excel);
            this.application.Visible = false;
            this.application.DisplayAlerts = false;
            this.document = this.application.Workbooks.Open(inputPath, Type.Missing, true); // Read only.
            this.document.Activate();
            this.document.ExportAsFixedFormat(TypePdf, pdfPath);
        }

        protected override void CloseApplication()
        {
            if (this.application == null)
            {
                return;
            }

            OfficeInterop.Try("close the Excel document", () => this.document?.Close(false));
            OfficeInterop.Try("quit Excel", () => this.application.Quit());
            this.document = null;
            OfficeInterop.Release(this.application);
            this.application = null;
        }
    }
}
