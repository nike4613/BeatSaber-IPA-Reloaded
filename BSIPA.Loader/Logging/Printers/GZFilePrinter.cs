#nullable enable
using Ionic.Zlib;
using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace BSIPA.Logging.Printers
{
    /// <summary>
    /// A <see cref="LogPrinter"/> abstract class that provides the utilities to write to a GZip file.
    /// </summary>
    public abstract class GZFilePrinter : LogPrinter, IDisposable
    {
        [DllImport("Kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateHardLink(
            string lpFileName,
            string lpExistingFileName,
            IntPtr lpSecurityAttributes
        );

        private const RegexOptions reOptions = RegexOptions.Compiled;

        internal static Regex removeControlCodes = new("\x1b\\[\\d+m", reOptions);

        private FileInfo? fileInfo;

        /// <summary>
        /// The <see cref="StreamWriter"/> that writes to the GZip file.
        /// </summary>
        /// <value>the writer to the underlying filestream</value>
        protected StreamWriter? FileWriter;

        private FileStream? fstream;

        /// <summary>
        /// Gets the <see cref="FileInfo"/> for the file to write to.
        /// </summary>
        /// <returns>the file to write to</returns>
        protected abstract FileInfo GetFileInfo();

        private const string latestFormat = "_latest{0}";

        [MemberNotNull(nameof(fileInfo))]
        private void InitLog()
        {
            try
            {
                if (fileInfo == null)
                { // first init
                    var targetFile = GetFileInfo();
                    var ext = targetFile.Extension;

                    var symlink = new FileInfo(Path.Combine(targetFile.DirectoryName ?? throw new InvalidOperationException(), string.Format(latestFormat, ext)));
                    try
                    {
                        if (symlink.Exists) symlink.Delete();
                    }
                    catch
                    {
                        symlink = null;
                    }

                    foreach (var file in targetFile.Directory.EnumerateFiles("*.log", SearchOption.TopDirectoryOnly))
                    {
                        if (file.FullName == targetFile.FullName) continue;
                        if (file.Extension == ".gz") continue;

                        CompressOldLog(file);
                    }

                    targetFile = CreateLogFile(targetFile);

                    if (symlink != null)
                    {
                        try
                        {
                            if (!CreateHardLink(symlink.FullName, targetFile.FullName, IntPtr.Zero))
                            {
                                var error = Marshal.GetLastWin32Error();
                                Logger.Default.Error($"Hardlink creation failed ({error})");
                            }
                        }
                        catch (Exception e)
                        {
                            Logger.Default.Error("Error creating latest hardlink!");
                            Logger.Default.Error(e);
                        }
                    }

                    fileInfo = targetFile;
                }
            }
            catch (Exception e)
            {
                Logger.Default.Error("Error initializing log!");
                Logger.Default.Error(e);
                throw;
            }
        }

        private static FileInfo CreateLogFile(FileInfo targetFile)
        {
            var directory = targetFile.DirectoryName!;
            var name = Path.GetFileNameWithoutExtension(targetFile.Name);
            var extension = targetFile.Extension;

            var file = targetFile;
            for (var i = 1; ; i++)
            {
                try
                {
                    file.Open(FileMode.CreateNew).Close();
                    return file;
                }
                catch (IOException) when (i <= 10)
                {
                    file = new FileInfo(Path.Combine(directory, $"{name}.{i}{extension}"));
                }
            }
        }

        private static async void CompressOldLog(FileInfo file)
        {
            try
            {
                Logger.Default.Debug($"Compressing log file {file}");

                var newFile = new FileInfo(file.FullName + ".gz");

                using (var istream = file.OpenRead())
                using (var ostream = newFile.Create())
                using (var gz = new GZipStream(ostream, CompressionMode.Compress, CompressionLevel.BestCompression, false))
                    await istream.CopyToAsync(gz).ConfigureAwait(false);

                file.Delete();
            }
            catch (Exception e)
            {
                Logger.Default.Error("Error compressing old log file:");
                Logger.Default.Error(e);
            }
        }

        /// <summary>
        /// Called at the start of any print session.
        /// </summary>
        public sealed override void StartPrint()
        {
            InitLog();

            fstream = fileInfo.Open(FileMode.Append, FileAccess.Write);
            FileWriter = new StreamWriter(fstream, new UTF8Encoding(false));
        }

        /// <summary>
        /// Called at the end of any print session.
        /// </summary>
        public sealed override void EndPrint()
        {
            FileWriter?.Flush();
            fstream?.Flush();
            FileWriter?.Dispose();
            fstream?.Dispose();
            FileWriter = null;
            fstream = null;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Disposes the file printer.
        /// </summary>
        /// <param name="disposing">does nothing</param>
        protected virtual void Dispose(bool disposing)
        {
            if (disposing)
            {
                FileWriter?.Flush();
                fstream?.Flush();
                FileWriter?.Close();
                fstream?.Close();
                FileWriter?.Dispose();
                fstream?.Dispose();
            }
        }
    }
}