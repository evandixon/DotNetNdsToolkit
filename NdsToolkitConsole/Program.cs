using SkyEditor.NdsToolkit;
using SkyEditor.Utilities.AsyncFor;
using System;
using System.IO;
using System.Threading.Tasks;

namespace NdsToolkitConsole
{
    class Program
    {
        private static void PrintUsage()
        {
            Console.WriteLine("Usage: NdsToolkitConsole <Input> <Output> [--datapath [data]] [--overlay-numbering [OverlayId|FileId]]");
            Console.WriteLine("Input can be a file or a directory, as long as the output is the other");
        }
        static async Task Main(string[] args)
        {
            if (args.Length < 2)
            {
                PrintUsage();
                return;
            }

            var filename = args[0];
            var dir = args[1];
            var options = new NdsRomOptions();

            if (!Path.IsPathRooted(filename))
            {
                filename = Path.Combine(Directory.GetCurrentDirectory(), filename);
            }

            if (!Path.IsPathRooted(dir))
            {
                dir = Path.Combine(Directory.GetCurrentDirectory(), dir);
            }

            for (int i = 2; i < args.Length; i += 1)
            {
                switch (args[i])
                {
                    case "--datapath":
                        if (i < args.Length - 1 && !string.IsNullOrEmpty(args[i + 1]))
                        {
                            options.DataPath = args[++i];
                        }
                        break;
                    case "--overlay-numbering":
                    case "--overlaynumbering":
                        if (i < args.Length - 1)
                        {
                            if (Enum.TryParse<OverlayNumbering>(args[++i], ignoreCase: true, out var overlayNumbering))
                            {
                                options.OverlayNumbering = overlayNumbering;
                            }
                            else
                            {
                                Console.WriteLine($"Invalid overlay numbering: {args[i]}");
                                PrintUsage();
                                return;
                            }
                        }
                        break;
                }
            }

            if (File.Exists(filename))
            {
                using var file = await NdsRom.LoadFromFile(filename, options);
                await RunWithProgress("Extracting", token => file.Unpack(dir, token));
            }
            else if (Directory.Exists(filename))
            {
                using var file = NdsRom.LoadFromDirectory(filename, options);
                await RunWithProgress("Building", token => file.Save(dir, token));
            }
        }

        private static async Task RunWithProgress(string operationLabel, Func<ProgressReportToken, Task> action)
        {
            var token = new ProgressReportToken();
            var consoleLock = new object();
            string lastLine = null;
            int lastLength = 0;
            bool hasWrittenOutput = false;
            bool hasWrittenNewLine = false;

            void RenderProgress(bool forceNewLine = false)
            {
                lock (consoleLock)
                {
                    var progress = Math.Clamp(token.Progress, 0f, 1f);
                    var percent = (int)Math.Round(progress * 100);
                    var message = string.IsNullOrWhiteSpace(token.Message) ? operationLabel : token.Message;

                    string line;
                    if (token.IsIndeterminate && !token.IsCompleted)
                    {
                        line = $"{message}...";
                    }
                    else
                    {
                        const int barWidth = 20;
                        var filled = (int)Math.Round(progress * barWidth);
                        var bar = new string('#', filled) + new string('-', barWidth - filled);
                        line = $"[{bar}] {percent,3}% {message}";
                    }

                    if (line != lastLine)
                    {
                        lastLine = line;
                        hasWrittenOutput = true;
                        if (Console.IsOutputRedirected)
                        {
                            Console.WriteLine(line);
                        }
                        else
                        {
                            var padded = line.Length < lastLength ? line.PadRight(lastLength) : line;
                            lastLength = Math.Max(lastLength, line.Length);
                            Console.Write($"\r{padded}");
                        }
                    }

                    if (forceNewLine && hasWrittenOutput && !hasWrittenNewLine && !Console.IsOutputRedirected)
                    {
                        Console.WriteLine();
                        hasWrittenNewLine = true;
                    }
                }
            }

            token.ProgressChanged += (_, _) => RenderProgress();
            token.Completed += (_, _) => RenderProgress(forceNewLine: true);

            try
            {
                await action(token);
            }
            finally
            {
                lock (consoleLock)
                {
                    if (hasWrittenOutput && !hasWrittenNewLine && !Console.IsOutputRedirected)
                    {
                        Console.WriteLine();
                        hasWrittenNewLine = true;
                    }
                }
            }
        }
    }
}