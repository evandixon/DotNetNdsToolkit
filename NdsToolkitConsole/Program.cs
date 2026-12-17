using SkyEditor.IO.FileSystem;
using SkyEditor.NdsToolkit;
using System;
using System.IO;
using System.IO.Compression;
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
                await file.Unpack(dir);
            }
            else if (Directory.Exists(filename))
            {
                using var file = NdsRom.LoadFromDirectory(filename, options);
                await file.Save(dir);
            }
        }
    }
}