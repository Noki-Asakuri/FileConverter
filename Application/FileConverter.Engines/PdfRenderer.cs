// <copyright file="PdfRenderer.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;
    using System.ComponentModel;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;

    using FileConverter.ConversionJobs;

    using Debug = FileConverter.Diagnostics.Debug;

    /// <summary>
    /// Renders the pages of the pdf documents with Ghostscript, on a white background.
    /// </summary>
    /// <remarks>
    /// ImageMagick can do it, but it uses compressed images with a transparent background: it is a lot slower, and the text is jagged in the
    /// formats without transparency.
    /// </remarks>
    internal sealed class PdfRenderer
    {
        private readonly EngineOptions options;

        public PdfRenderer(EngineOptions options)
        {
            this.options = options;
        }

        /// <summary>
        /// Render some pages in uncompressed images.
        /// </summary>
        /// <returns>The path of each page, in the folder.</returns>
        public string[] Render(string pdfPath, float dpi, int firstPageIndex, int count, string folder, CancellationToken cancellationToken)
        {
            ProcessStartInfo startInfo = new ProcessStartInfo(this.options.GhostscriptPath)
            {
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            // The same rendering options as ImageMagick. Ghostscript replaces %d by the number of the image, from 1.
            string[] arguments =
            {
                "-q", "-dBATCH", "-dNOPAUSE", "-dSAFER", "-sDEVICE=ppmraw",
                "-dMaxBitmap=500000000", "-dAlignToPixels=0", "-dGridFitTT=2", "-dTextAlphaBits=4", "-dGraphicsAlphaBits=4",
                string.Create(CultureInfo.InvariantCulture, $"-r{dpi}"),
                $"-dFirstPage={firstPageIndex + 1}",
                $"-dLastPage={firstPageIndex + count}",
                $"-sOutputFile={Path.Combine(folder.Replace("%", "%%"), "%d.ppm")}",
                pdfPath,
            };
            Array.ForEach(arguments, startInfo.ArgumentList.Add);

            using (Process process = Process.Start(startInfo))
            using (cancellationToken.Register(() => Kill(process)))
            {
                Task<string> output = process.StandardOutput.ReadToEndAsync();
                string errors = process.StandardError.ReadToEnd();
                process.WaitForExit();
                cancellationToken.ThrowIfCancellationRequested();

                string[] pages = Enumerable.Range(1, count).Select(number => Path.Combine(folder, $"{number}.ppm")).ToArray();
                if (process.ExitCode != 0 || !pages.All(File.Exists))
                {
                    Debug.Log($"Ghostscript exit code: {process.ExitCode}, output: {output.Result}{errors}");
                    throw new ConversionException($"Can't read the pages {firstPageIndex + 1} to {firstPageIndex + count} of the document.");
                }

                return pages;
            }
        }

        private static void Kill(Process process)
        {
            try
            {
                process.Kill();
            }
            catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception)
            {
                // It has just ended.
                Debug.Log($"Can't stop Ghostscript: {exception.Message}");
            }
        }
    }
}
