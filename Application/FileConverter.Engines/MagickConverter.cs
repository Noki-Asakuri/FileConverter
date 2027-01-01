// <copyright file="MagickConverter.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;

    using FileConverter.ConversionJobs;
    using FileConverter.Diagnostics;

    using ImageMagick;

    using Keys = FileConverter.ConversionPreset.ConversionSettingKeys;

    /// <summary>
    /// Converts the images, and the pages of the pdf documents, with ImageMagick.
    /// </summary>
    internal sealed class MagickConverter : IConverter
    {
        private const float PdfOutputDpi = 200f;
        private const float MinimumPdfDpi = 72f;
        private const float MaximumPdfDpi = 600f;

        private static readonly int PdfWorkerCount = Math.Min(4, Environment.ProcessorCount);
        private static readonly SemaphoreSlim PdfWorkers = new SemaphoreSlim(PdfWorkerCount);

        private readonly ConversionPreset preset;
        private readonly PdfPageCounter pageCounter;
        private readonly PdfRenderer renderer;
        private readonly bool isPdf;
        private readonly bool isIntermediate;
        private int pageCount;

        /// <param name="preset">The preset.</param>
        /// <param name="options">The programs to use.</param>
        /// <param name="inputPath">The file to convert.</param>
        /// <param name="isIntermediate">True if the output is only read by another converter, then deleted.</param>
        public MagickConverter(ConversionPreset preset, EngineOptions options, string inputPath, bool isIntermediate = false)
        {
            this.preset = preset;
            this.pageCounter = new PdfPageCounter(options);
            this.renderer = new PdfRenderer(options);
            this.isIntermediate = isIntermediate;
            this.isPdf = Formats.GetExtension(inputPath) == "pdf";
        }

        public ConversionJobCategory Category => ConversionJobCategory.Image;

        public bool CanCancel => true;

        public bool IsPreparationSlow => this.isPdf;

        public bool CanRemoveInput => true;

        public int CountOutputFiles(string inputPath)
        {
            if (!this.isPdf)
            {
                return 1;
            }

            this.pageCount = this.pageCounter.Count(inputPath);
            return this.pageCount;
        }

        public void Convert(ConversionContext context)
        {
            context.Progress.StartStep(1);
            if (this.isPdf)
            {
                this.ConvertPdf(context);
            }
            else
            {
                this.ConvertImage(context);
            }
        }

        public void Dispose()
        {
        }

        private static MagickReadSettings CreateReadSettings(string extension)
        {
            MagickReadSettings settings = new MagickReadSettings();
            switch (extension)
            {
                // These ones are not recognized, or interpreted as a TIFF image.
                case "avif":
                    settings.Format = MagickFormat.Avif;
                    break;

                case "cr2":
                    settings.Format = MagickFormat.Cr2;
                    break;

                case "dng":
                    settings.Format = MagickFormat.Dng;
                    break;

                case "gif":
                    // Get the first frame of the gif for conversion.
                    settings.FrameIndex = 0;
                    break;
            }

            return settings;
        }

        private void ConvertImage(ConversionContext context)
        {
            string extension = Formats.GetExtension(context.InputPath);
            MagickReadSettings settings = CreateReadSettings(extension);
            MagickGeometry scaledSize = extension is "jpg" or "jpeg" ? this.ReduceJpeg(context.InputPath, settings) : null;
            using (MagickImage image = new MagickImage(context.InputPath, settings))
            {
                Debug.Log($"Load image {context.InputPath} succeed.");
                this.Scale(image, scaledSize);
                this.TransformAndWrite(image, context.OutputPath, context, progress => context.Progress.Report(progress, string.Empty));
            }
        }

        /// <summary>
        /// A jpeg image can be decoded at a reduced size (1/2, 1/4 or 1/8), a lot faster than decoding all the pixels to scale them down.
        /// </summary>
        /// <returns>The final size, or null if the image is not reduced.</returns>
        private MagickGeometry ReduceJpeg(string path, MagickReadSettings settings)
        {
            float scale = this.preset.GetSettingsValue<float>(Keys.ImageScale);
            if (scale <= 0f || scale > 0.5f)
            {
                return null;
            }

            MagickImageInfo info = new MagickImageInfo(path);
            uint width = (uint)Math.Max(1, Math.Floor((info.Width * scale) + 0.5));
            uint height = (uint)Math.Max(1, Math.Floor((info.Height * scale) + 0.5));
            settings.SetDefine(MagickFormat.Jpeg, "size", $"{width}x{height}");
            return new MagickGeometry(width, height) { IgnoreAspectRatio = true };
        }

        private void Scale(MagickImage image, MagickGeometry scaledSize)
        {
            if (scaledSize != null)
            {
                image.Scale(scaledSize);
                return;
            }

            // The outputs without this setting (pdf) are not scaled.
            float scale = this.preset.IsRelevantSetting(Keys.ImageScale) ? this.preset.GetSettingsValue<float>(Keys.ImageScale) : 1f;
            if (Math.Abs(scale - 1f) >= 0.005f)
            {
                image.Scale(new Percentage(scale * 100f));
            }
        }

        private void ConvertPdf(ConversionContext context)
        {
            // The scale is applied by the resolution.
            float dpi = Math.Clamp(this.preset.GetSettingsValue<float>(Keys.DocumentDpi), MinimumPdfDpi, MaximumPdfDpi);
            float scale = this.preset.GetSettingsValue<float>(Keys.ImageScale);
            dpi *= Math.Abs(scale - 1f) >= 0.005f ? scale : 1f;
            Debug.Log($"Density: {dpi}dpi.");

            if (this.pageCount == 0)
            {
                // The document comes from another converter, that has chosen the output files.
                context.Progress.SetStatus(Properties.Resources.ConversionStateReadDocument);
                this.pageCount = this.pageCounter.Count(context.InputPath);
            }

            if (this.pageCount > context.OutputPaths.Count)
            {
                // Some pages would overwrite each other.
                throw new ConversionException($"The document has {this.pageCount} pages but {context.OutputPaths.Count} were expected.");
            }

            context.Progress.SetStatus(Properties.Resources.ConversionStateConversion);
            context.Progress.Report(0f, string.Format(Properties.Resources.ProgressPages, 0, this.pageCount));

            PdfBatches batches = PdfBatches.Create(dpi, this.pageCount, PdfWorkerCount);
            int nextPageIndex = 0;
            int convertedPageCount = 0;
            Exception firstException = null;
            object batchLock = new object();
            DirectoryInfo folder = Directory.CreateTempSubdirectory("FileConverter-");
            string pdfPath = null;

            void OnPageConverted()
            {
                lock (batchLock)
                {
                    convertedPageCount++;
                    context.Progress.SetOutputIndex(convertedPageCount);
                    context.Progress.Report(convertedPageCount / (float)this.pageCount, string.Format(Properties.Resources.ProgressPages, convertedPageCount, this.pageCount));
                }
            }

            void ConvertBatches()
            {
                while (true)
                {
                    // The workers are shared between all the conversions.
                    PdfWorkers.Wait();
                    try
                    {
                        int firstPageIndex;
                        lock (batchLock)
                        {
                            if (firstException != null || context.CancellationToken.IsCancellationRequested || nextPageIndex >= this.pageCount)
                            {
                                return;
                            }

                            firstPageIndex = nextPageIndex;
                            nextPageIndex += batches.Size;
                        }

                        this.ConvertPages(context, pdfPath, folder.FullName, dpi, firstPageIndex, Math.Min(batches.Size, this.pageCount - firstPageIndex), OnPageConverted);
                    }
                    catch (Exception exception)
                    {
                        Debug.Log(exception.ToString());
                        lock (batchLock)
                        {
                            firstException ??= exception;
                        }
                    }
                    finally
                    {
                        PdfWorkers.Release();
                    }
                }
            }

            try
            {
                pdfPath = PdfRenderer.MakeReadable(context.InputPath, folder.FullName);
                Thread[] threads = Enumerable.Range(0, batches.WorkerCount).Select(_ => new Thread(ConvertBatches) { Name = "PdfPagesThread" }).ToArray();
                Array.ForEach(threads, thread => thread.Start());
                Array.ForEach(threads, thread => thread.Join());
            }
            finally
            {
                try
                {
                    folder.Delete(true);
                }
                catch (Exception exception)
                {
                    Debug.Log($"Can't delete the temporary folder '{folder.FullName}': {exception.Message}");
                }
            }

            context.CancellationToken.ThrowIfCancellationRequested();
            if (firstException != null)
            {
                throw new ConversionException(firstException.Message);
            }
        }

        private void ConvertPages(ConversionContext context, string pdfPath, string folder, float dpi, int firstPageIndex, int count, Action onPageConverted)
        {
            string[] pages = this.renderer.Render(pdfPath, dpi, firstPageIndex, count, folder, context.CancellationToken);
            for (int index = 0; index < count && !context.CancellationToken.IsCancellationRequested; index++)
            {
                Debug.Log($"Write page {firstPageIndex + index + 1}/{this.pageCount}.");
                using (MagickImage image = new MagickImage(pages[index]))
                {
                    // The rendered pages don't contain their resolution.
                    image.Density = new Density(dpi);
                    this.TransformAndWrite(image, context.OutputPaths[firstPageIndex + index], context, onProgress: null);
                }

                // They are big: don't wait for the end of the document.
                File.Delete(pages[index]);
                onPageConverted();
            }
        }

        private void TransformAndWrite(MagickImage image, string outputPath, ConversionContext context, Action<float> onProgress)
        {
            image.Progress += (sender, eventArgs) =>
            {
                eventArgs.Cancel = context.CancellationToken.IsCancellationRequested;
                onProgress?.Invoke((float)eventArgs.Progress.ToDouble() / 100f);
            };

            float rotation = this.preset.GetSettingsValue<float>(Keys.ImageRotation);
            if (Math.Abs(rotation) >= 0.05f)
            {
                // ImageMagick rotates clockwise for positive angles, the app expects counter-clockwise like the videos.
                image.Rotate(-rotation);
            }

            if (this.preset.GetSettingsValue<bool>(Keys.ImageClampSizePowerOf2))
            {
                uint size = 2;
                while (size * 2 <= Math.Min(image.Width, image.Height))
                {
                    size *= 2;
                }

                Debug.Log($"Clamp size to the nearest power of 2 size (from {image.Width}x{image.Height} to {size}x{size}).");
                image.Scale(size, size);
            }

            uint maximumSize = this.preset.GetSettingsValue<uint>(Keys.ImageMaximumSize);
            if (maximumSize > 0)
            {
                image.Scale(Math.Min(image.Width, maximumSize), Math.Min(image.Height, maximumSize));
            }

            switch (this.preset.OutputType)
            {
                case OutputType.Avif:
                    // Twice as fast as the default speed, for almost the same quality and size.
                    image.Settings.SetDefine(MagickFormat.Heic, "speed", "7");
                    image.Quality = this.preset.GetSettingsValue<uint>(Keys.ImageQuality);
                    break;

                case OutputType.Jpg:
                case OutputType.Webp:
                    image.Quality = this.preset.GetSettingsValue<uint>(Keys.ImageQuality);
                    break;

                case OutputType.Png:
                    // http://stackoverflow.com/questions/27267073/imagemagick-lossless-max-compression-for-png
                    // It is slow for a small gain with the pages of a document. It is lossless in both cases.
                    image.Quality = this.isIntermediate ? 15u : this.isPdf ? 75u : 95u;
                    break;

                case OutputType.Pdf:
                    image.Density = new Density(PdfOutputDpi);
                    break;

                default:
                    throw new ConversionException(string.Format(Properties.Resources.ErrorUnsupportedOutputFormat, this.preset.OutputType));
            }

            Debug.Log($"Convert image (output: {outputPath}).");
            image.Write(outputPath);
        }
    }

    /// <summary>
    /// How the pages of a document are shared between the threads, rather than rendering the whole document before writing the first image.
    /// </summary>
    internal sealed record PdfBatches(int Size, int WorkerCount)
    {
        private const float HighDpi = 300f;
        private const int MaximumSize = 4;

        public static PdfBatches Create(float dpi, int pageCount, int maximumWorkerCount)
        {
            // The disk space used by a rendered page depends on the square of the resolution: render less pages at once when it is high.
            float highDpiFactor = Math.Max(1f, (dpi * dpi) / (HighDpi * HighDpi));
            int maximumSize = Math.Max(1, (int)(MaximumSize / highDpiFactor));
            int size = Math.Max(1, Math.Min(maximumSize, pageCount / maximumWorkerCount));
            return new PdfBatches(size, Math.Min(maximumWorkerCount, (pageCount + size - 1) / size));
        }
    }
}
