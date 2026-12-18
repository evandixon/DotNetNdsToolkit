using SkyEditor.IO.Binary;
using SkyEditor.IO.FileSystem;
using SkyEditor.NdsToolkit.Subtypes;
using SkyEditor.Utilities.AsyncFor;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Range = SkyEditor.NdsToolkit.Subtypes.Range;

namespace SkyEditor.NdsToolkit
{
    /// <summary>
    /// A ROM for the Nintendo DS.
    /// Use <see cref="LoadFromFile(IReadOnlyBinaryDataAccessor)"/> or <see cref="LoadFromDirectory(string, IFileSystem)"/> to create an instance.
    /// Use <see cref="NdsRom.FileSystem"/> to interact with the files inside, <see cref="NdsRom.Unpack(string)"/> to extract files, or <see cref="NdsRom.Save(string)"/> to build a new ROM from any changes that have been made.
    /// </summary>
    public class NdsRom : IDisposable
    {
        /// <summary>
        /// Loads a ROM from a file
        /// </summary>
        /// <param name="data">The raw data of the ROM. Create a <see cref="BinaryFile"/> containing your data if you're unsure what to provide.</param>
        /// <param name="disposeData">Whether to dispose <paramref name="data"/> when the <see cref="NdsRom"/> is disposed.</param>
        /// <param name="options">Optional settings for loading and interacting with the ROM.</param>
        public static async Task<NdsRom> LoadFromFile(IReadOnlyBinaryDataAccessor data, bool disposeData = false, NdsRomOptions? options = null)
        {
            var virtualFileSystem = PhysicalFileSystem.Instance;
            var virtualPath = Path.Combine(Path.GetTempPath(), "SkyEditor.IO.NDS", Guid.NewGuid().ToString());

            var rom = new NdsRom(data, disposeData, virtualPath, virtualFileSystem, true, options);

            await rom.LoadRomHeader().ConfigureAwait(false);

            return rom;
        }

        /// <summary>
        /// Loads a ROM from a file
        /// </summary>
        /// <param name="filename">Path to the file to load</param>
        /// <param name="fileSystem">File system containing the file to load. Use <see cref="LoadFromDirectory(string, NdsRomOptions?)"/> instead if you want your OS's file system.</param>
        /// <param name="options">Optional settings for loading and interacting with the ROM.</param>
        public static async Task<NdsRom> LoadFromFile(string filename, IFileSystem fileSystem, NdsRomOptions? options = null)
        {
            var binaryFile = new BinaryFile(filename, fileSystem);
            return await LoadFromFile(binaryFile, disposeData: true, options).ConfigureAwait(false);
        }

        /// <summary>
        /// Loads a ROM from a file
        /// </summary>
        /// <param name="filename">Path to the file to load</param>
        /// <param name="options">Optional settings for loading and interacting with the ROM.</param>
        public static async Task<NdsRom> LoadFromFile(string filename, NdsRomOptions? options = null)
        {
            return await LoadFromFile(filename, PhysicalFileSystem.Instance, options).ConfigureAwait(false);
        }

        /// <summary>
        /// Loads a ROM from a file
        /// </summary>
        /// <param name="rawData">The raw binary data that was in the file to load</param>
        /// <param name="options">Optional settings for loading and interacting with the ROM.</param>
        public static async Task<NdsRom> LoadFromFile(byte[] rawData, NdsRomOptions? options = null)
        {
            var binaryFile = new BinaryFile(rawData);
            return await LoadFromFile(binaryFile, true, options).ConfigureAwait(false);
        }

        /// <summary>
        /// Loads a ROM from a file
        /// </summary>
        /// <param name="rawData">The raw binary data that was in the file to load</param>
        /// <param name="options">Optional settings for loading and interacting with the ROM.</param>
        public static async Task<NdsRom> LoadFromFile(Memory<byte> rawData, NdsRomOptions? options = null)
        {
            var binaryFile = new BinaryFile(rawData);
            return await LoadFromFile(binaryFile, true, options).ConfigureAwait(false);
        }

        /// <summary>
        /// Loads a ROM from a file
        /// </summary>
        /// <param name="rawData">A stream containing the data to load</param>
        /// <param name="disposeData">Whether to dispose <paramref name="rawData"/> when the <see cref="NdsRom"/> is disposed.</param>
        /// <param name="options">Optional settings for loading and interacting with the ROM.</param>
        public static async Task<NdsRom> LoadFromFile(Stream rawData, bool disposeData = false, NdsRomOptions? options = null)
        {
            var binaryFile = new BinaryFile(rawData);
            return await LoadFromFile(binaryFile, disposeData, options).ConfigureAwait(false);
        }

        /// <summary>
        /// Loads a ROM from a file
        /// </summary>
        /// <param name="rawData">A memory mapped file containing the data to load.</param>
        /// <param name="fileLength">Length of <paramref name="rawData"/>, in bytes.</param>
        /// <param name="disposeData">Whether to dispose <paramref name="rawData"/> when the <see cref="NdsRom"/> is disposed.</param>
        /// <param name="options">Optional settings for loading and interacting with the ROM.</param>
        public static async Task<NdsRom> LoadFromFile(MemoryMappedFile rawData, int fileLength, bool disposeData = false, NdsRomOptions? options = null)
        {
            var binaryFile = new BinaryFile(rawData, fileLength);
            return await LoadFromFile(binaryFile, disposeData, options).ConfigureAwait(false);
        }

        /// <summary>
        /// Loads a ROM from an already-extracted ROM.
        /// </summary>
        /// <param name="directory">Directory containing the extracted files</param>
        /// <param name="fileSystem">File system containing <paramref name="directory"/>. If you want your OS's file system, use <see cref="LoadFromDirectory(string, NdsRomOptions?)"/> instead.</param>
        /// <param name="options">Optional settings for loading and interacting with the ROM.</param>
        public static NdsRom LoadFromDirectory(string directory, IFileSystem fileSystem, NdsRomOptions? options = null)
        {
            var rom = new NdsRom(null, false, directory, fileSystem, false, options);
            if (rom.FileSystem.FileExists("/header.bin"))
            {
                rom.Header = new NdsHeader(new BinaryFile(rom.FileSystem.ReadAllBytes("/header.bin")));
            }
            return rom;
        }

        /// <summary>
        /// Loads a ROM from an already-extracted ROM.
        /// </summary>
        /// <param name="directory">Directory containing the extracted files</param>
        /// <param name="options">Optional settings for loading and interacting with the ROM.</param>
        public static NdsRom LoadFromDirectory(string directory, NdsRomOptions? options = null)
        {
            return LoadFromDirectory(directory, PhysicalFileSystem.Instance, options);
        }

        /// <summary>
        /// Performs basic analysis to determine whether the provided data is likely a Nintendo DS ROM.
        /// </summary>
        public static async Task<bool> IsOfType(IReadOnlyBinaryDataAccessor data)
        {
            return data.Length > 0x15D && await data.ReadByteAsync(0x15C) == 0x56 && await data.ReadByteAsync(0x15D) == 0xCF;
        }

        protected NdsRom(IReadOnlyBinaryDataAccessor? data, bool disposeData, string virtualPath, IFileSystem virtualFileSystem, bool disposeVirtualPath, NdsRomOptions? options = null)
        {
            RawData = data;
            this.disposeData = disposeData;
            this.disposeVirtualPath = disposeVirtualPath;
            Options = options ?? new NdsRomOptions();
            FileSystem = new NdsFileSystem(this, virtualPath, virtualFileSystem, disposeVirtualPath, Options);
        }

        private readonly bool disposeData;
        private readonly bool disposeVirtualPath;

        /// <summary>
        /// Options used when loading and interacting with the ROM.
        /// </summary>
        public NdsRomOptions Options { get; }

        /// <summary>
        /// The underlying data
        /// </summary>
        public IReadOnlyBinaryDataAccessor? RawData { get; protected set; }

        /// <summary>
        /// The raw ROM header
        /// </summary>
        public NdsHeader? Header { get; protected set; }

        /// <summary>
        /// The raw ARM 9 overlay table.
        /// If you're looking for ARM 9 overlay data, use <see cref="FileSystem"/> and browse files in "/overlay".
        /// </summary>
        public IReadOnlyList<OverlayTableEntry> Arm9OverlayTable { get; protected set; } = [];

        /// <summary>
        /// The raw ARM 7 overlay table.
        /// If you're looking for ARM 9 overlay data, use <see cref="FileSystem"/> and browse files in "/overlay7".
        /// </summary>
        public IReadOnlyList<OverlayTableEntry> Arm7OverlayTable { get; protected set; } = [];

        /// <summary>
        /// The raw file allocation table.
        /// If you're looking for the files themselves, use <see cref="FileSystem"/> and browse files in "/data".
        /// </summary>
        public IReadOnlyList<FileAllocationEntry> FAT { get; protected set; } = [];

        /// <summary>
        /// The raw filename table.
        /// If you're looking for the files themselves, use <see cref="FileSystem"/> and browse files in "/data".
        /// </summary>
        public FilenameTable? FNT { get; protected set; }

        /// <summary>
        /// A developer-friendly way of interacting with the ROM file system.
        /// Changes made here will be reflected when the ROM is saved with <see cref="Save(string)"/>.
        /// </summary>
        public NdsFileSystem FileSystem { get; protected set; }

        /// <summary>
        /// Extracts the files contained within the ROM.
        /// </summary>
        /// <param name="targetDir">Directory in the given I/O provider (<paramref name="provider"/>) to store the extracted files</param>
        /// <param name="provider">The file system to contain the extracted files. Use <see cref="Unpack(string)"/> if you want your OS's file system.</param>
        public async Task Unpack(string targetDir, IFileSystem provider, ProgressReportToken? progressReportToken = null)
        {
            // Get the files
            var files = FileSystem.GetFiles("/", "*", false);

            // Set progress
            var totalFileCount = files.Length;
            var extractedFileCount = 0;
            if (progressReportToken != null)
            {
                progressReportToken.IsIndeterminate = false;
                progressReportToken.IsCompleted = false;
            }

            // Ensure directory exists
            if (!provider.DirectoryExists(targetDir))
            {
                provider.CreateDirectory(targetDir);
            }

            // Extract the files
            var extractionTasks = new List<Task>();
            foreach (var item in files)
            {
                var currentItem = item;
                var currentTask = Task.Run(() =>
                {
                    var dest = (targetDir.TrimEnd('/', '\\') + "/" + currentItem.TrimStart('/')).Replace('\\', '/');
                    var lastSlash = dest.LastIndexOf('/');
                    var destDirectoryName = lastSlash > 0 ? dest.Substring(0, lastSlash) : "/";
                    if (string.IsNullOrEmpty(destDirectoryName))
                    {
                        throw new InvalidOperationException($"Could not get directory name of file '{dest}'");
                    }
                    if (!provider.DirectoryExists(destDirectoryName))
                    {
                        lock (_unpackDirectoryCreateLock)
                        {
                            if (!provider.DirectoryExists(destDirectoryName))
                            {
                                provider.CreateDirectory(destDirectoryName);
                            }
                        }
                    }
                    provider.WriteAllBytes(dest, FileSystem.ReadAllBytes(currentItem));
                    Interlocked.Increment(ref extractedFileCount);
                    if (progressReportToken != null)
                    {
                        progressReportToken.Progress = extractedFileCount / totalFileCount;
                    }
                });

                extractionTasks.Add(currentTask);
            }
            await Task.WhenAll(extractionTasks);
        }
        private readonly object _unpackDirectoryCreateLock = new();

        /// <summary>
        /// Extracts the files contained within the ROM.
        /// </summary>
        /// <param name="targetDir">Directory to store the extracted files</param>
        public async Task Unpack(string targetDir)
        {
            await Unpack(targetDir, PhysicalFileSystem.Instance).ConfigureAwait(false);
        }

        /// <summary>
        /// Builds a new ROM based on current ROM data and any changes made with <see cref="FileSystem"/>.
        /// </summary>
        /// <param name="filename">Filename of the new ROM</param>
        /// <param name="provider">The file system to contain the new ROM. Use <see cref="Save(string, ProgressReportToken?)"/> if you want your OS's file system.</param>
        /// <param name="progressReportToken">Optional token for reporting save progress.</param>
        public async Task Save(string filename, IFileSystem provider, ProgressReportToken? progressReportToken = null)
        {
            if (progressReportToken != null)
            {
                progressReportToken.IsIndeterminate = false;
                progressReportToken.IsCompleted = false;
                progressReportToken.Progress = 0;
                progressReportToken.Message = "Reading ROM files...";
            }
            var overlay9Alloc = new ConcurrentDictionary<int, byte[]>();
            var overlay7Alloc = new ConcurrentDictionary<int, byte[]>();
            var filesAlloc = new ConcurrentDictionary<int, byte[]>();
            var fileNames = new ConcurrentDictionary<string, int>(); // File names of nitrofs (excluding overlays, so not all entries in filesAlloc have a name)
            var overlay9 = new ConcurrentDictionary<int, OverlayTableEntry>(); // Key = index in table, value = the entry
            var overlay7 = new ConcurrentDictionary<int, OverlayTableEntry>(); // Key = index in table, value = the entry
            var fat = new List<byte>();

            int nextFileOffset = 0;

            // Identify files
            var headerData = new BinaryFile(FileSystem.ReadAllBytes("/header.bin"));
            var header = new NdsHeader(headerData);
            var arm9Bin = FileSystem.ReadAllBytes("/arm9.bin");
            var arm7Bin = FileSystem.ReadAllBytes("/arm7.bin");
            var banner = FileSystem.ReadAllBytes("/banner.bin");
            // - Identify ARM9 overlays
            var overlay9Raw = FileSystem.ReadAllBytes("/y9.bin");
            var arm9For = new AsyncFor();
            await arm9For.RunFor(i =>
            {
                var entry = new OverlayTableEntry(overlay9Raw, i);
                var overlayPath = $"/overlay/overlay_{FileSystem.GetOverlayNumber(entry).ToString().PadLeft(4, '0')}.bin";
                if (FileSystem.FileExists(overlayPath))
                {
                    overlay9Alloc[entry.FileID] = FileSystem.ReadAllBytes(overlayPath);
                }
                overlay9[entry.OverlayID] = entry;
            }, 0, overlay9Raw.Length - 1, 32);

            // - Identify ARM7 overlays
            var overlay7Raw = FileSystem.ReadAllBytes("/y7.bin");
            var arm7For = new AsyncFor();
            await arm7For.RunFor(i =>
            {
                var entry = new OverlayTableEntry(overlay7Raw, i);
                var overlayPath = $"/overlay7/overlay_{FileSystem.GetOverlayNumber(entry).ToString().PadLeft(4, '0')}.bin";
                if (FileSystem.FileExists(overlayPath))
                {
                    var data = FileSystem.ReadAllBytes(overlayPath);
                    overlay7Alloc[entry.FileID] = data;
                }
                overlay7[entry.OverlayID] = entry;
            }, 0, overlay7Raw.Length - 1, 32);

            // - Nitrofs
            var toolkitMetadata = LoadToolkitMetadata();
            var originalFntOrder = await LoadOriginalFntOrderAsync().ConfigureAwait(false);
            var originalFat = LoadOriginalFat();
            var maxOverlayFileId = Math.Max(
                overlay9Alloc.Keys.Count > 0 ? overlay9Alloc.Keys.Max() : -1,
                overlay7Alloc.Keys.Count > 0 ? overlay7Alloc.Keys.Max() : -1);
            var firstNitroFileId = maxOverlayFileId + 1;
            var files = OrderNitroFsFiles(FileSystem.GetFiles($"/{FileSystem.EffectiveDataPath}", "*", false), originalFntOrder);
            var filesRead = 0;
            var filesFor = new AsyncFor();
            await filesFor.RunFor(i =>
            {
                var data = FileSystem.ReadAllBytes(files[i]);
                var fileID = i + firstNitroFileId;
                filesAlloc[fileID] = data;
                fileNames[files[i]] = fileID;

                if (progressReportToken != null && files.Length > 0)
                {
                    var count = Interlocked.Increment(ref filesRead);
                    progressReportToken.Progress = 0.05f + 0.40f * ((float)count / files.Length);
                }

            }, 0, files.Length - 1);
            // - FNT
            var fntSection = EncodeFNT($"/{FileSystem.EffectiveDataPath}", fileNames, originalFntOrder);
            if (progressReportToken != null)
            {
                progressReportToken.Progress = 0.50f;
                progressReportToken.Message = "Building ROM...";
            }

            // Calculate total file size
            var totalFileSize = 0x4000; // Header size
            // - Banner
            totalFileSize += header.IconLength;
            // - Arm7 + Arm9 + Padding
            totalFileSize += arm9Bin.Length + arm7Bin.Length + CalculatePaddingSize(arm9Bin.Length) + CalculatePaddingSize(arm7Bin.Length);
            // - Arm9 Overlay (files + overlay table + fat)
            totalFileSize += overlay9Alloc.Values.Select(x => x.Length + CalculatePaddingSize(x.Length) + 32 + 8).Sum(); // File + padding + overlay table entry + fat entry
            // - Arm7 Overlay (files + overlay table + fat)
            totalFileSize += overlay7Alloc.Values.Select(x => x.Length + CalculatePaddingSize(x.Length) + 32 + 8).Sum(); // File + padding + overlay table entry + fat entry
            // - Nitrofs  (files + fat)
            totalFileSize += filesAlloc.Values.Select(x => x.Length + CalculatePaddingSize(x.Length) + 8).Sum(); // File + padding + fat entry
            // - FNT
            totalFileSize += fntSection.Count;

            // Set file size
            // Cartridge size = 128KB * (2 ^ DeviceCapacity)
            // Log Base 2 (Cartridge size / 128KB) = DeviceCapacity
            var deviceCapacity = (byte)Math.Ceiling(Math.Log(Math.Ceiling((double)totalFileSize / (128 * 1024)), 2));
            header.DeviceCapacity = Math.Max(header.DeviceCapacity, deviceCapacity);

            var newData = new BinaryFile(new byte[(long)(Math.Pow(2, header.DeviceCapacity) * 128 * 1024)]);

            // Header: always at 0x00
            // Note: Will rewrite header later to fix file references
            var headerBytes = headerData.ReadArray();
            await newData.WriteAsync(0, headerBytes);
            if (FileSystem.FileExists($"/{NdsFileSystem.HeaderExtraFilename}"))
            {
                await newData.WriteAsync(headerBytes.Length, FileSystem.ReadAllBytes($"/{NdsFileSystem.HeaderExtraFilename}"));
            }

            // ARM9 Binary: always at 0x4000 (or HeaderLength + HeaderPaddingLength)
            header.Arm9RomOffset = headerBytes.Length + toolkitMetadata.HeaderPaddingLength;
            if (arm9Bin.Length >= 0xC && BitConverter.ToUInt32(arm9Bin, arm9Bin.Length - 0xC) == 0xDEC00621)
            {
                header.Arm9Size = arm9Bin.Length - 0xC;
            }
            else
            {
                header.Arm9Size = arm9Bin.Length;
            }
            var arm9End = header.Arm9RomOffset + arm9Bin.Length;
            await newData.WriteAsync(header.Arm9RomOffset, arm9Bin);
            nextFileOffset = arm9End + await WritePadding(newData, arm9End, arm9Bin.Length, blockSize: toolkitMetadata.SectionAlignment, paddingByte: toolkitMetadata.SectionPadding);

            // ARM9 Overlay Table
            // - Write the table
            var overlay9Length = 0;
            header.FileArm9OverlayOffset = nextFileOffset;
            for (int i = 0; i < overlay9.Count; i += 1)
            {
                var bytes = overlay9[i].GetBytes();
                await newData.WriteAsync(header.FileArm9OverlayOffset + 32 * i, bytes);
                overlay9Length += 32;
            }
            header.FileArm9OverlaySize = overlay9Length;
            var overlay9End = header.FileArm9OverlayOffset + overlay9Length;
            nextFileOffset = overlay9End + await WritePadding(newData, overlay9End, overlay9Length, blockSize: toolkitMetadata.SectionAlignment, paddingByte: toolkitMetadata.SectionPadding);

            // - Write ARM9 Overlay Files
            if (overlay9Alloc.Any())
            {
                var overlay9WriteOrder = GetOverlayWriteOrder(overlay9Raw, overlay9Alloc);
                nextFileOffset = await WriteFATFiles(newData, overlay9Alloc, 0, nextFileOffset, fat, overlay9WriteOrder, toolkitMetadata.OverlayPadding, blockSize: toolkitMetadata.OverlayAlignment, padLastFile: true, lastFileBlockSize: 0x200, lastFilePaddingByte: toolkitMetadata.LastOverlayPadding);
            }
            else
            {
                header.FileArm9OverlayOffset = 0;
            }

            var postArm7SectionPadding = toolkitMetadata.PostArm7Padding ?? toolkitMetadata.SectionPadding;

            // ARM7 Binary
            header.Arm7RomOffset = nextFileOffset;
            header.Arm7Size = arm7Bin.Length;
            var arm7End = header.Arm7RomOffset + arm7Bin.Length;
            await newData.WriteAsync(header.Arm7RomOffset, arm7Bin);
            nextFileOffset = arm7End + await WritePadding(newData, arm7End, arm7Bin.Length, blockSize: toolkitMetadata.SectionAlignment, paddingByte: postArm7SectionPadding);

            // ARM7 Overlay Table
            // - Write the table
            var overlay7Length = 0;
            header.FileArm7OverlayOffset = nextFileOffset;
            for (int i = 0; i < overlay7.Count; i += 1)
            {
                var bytes = overlay7[i].GetBytes();
                await newData.WriteAsync(header.FileArm7OverlayOffset + 32 * i, bytes);
                overlay7Length += bytes.Length;
            }
            header.FileArm7OverlaySize = overlay7Length;

            // - Write ARM7 Overlay Files
            if (overlay7Alloc.Any())
            {
                var overlay7WriteOrder = GetOverlayWriteOrder(overlay7Raw, overlay7Alloc);
                nextFileOffset = await WriteFATFiles(newData, overlay7Alloc, overlay7Alloc.Keys.Min(), nextFileOffset, fat, overlay7WriteOrder, toolkitMetadata.OverlayPadding, blockSize: toolkitMetadata.OverlayAlignment, padLastFile: true);
            }
            else
            {
                header.FileArm7OverlayOffset = 0;
            }

            // Write FNT
            header.FilenameTableOffset = nextFileOffset;
            var fntData = fntSection.ToArray();
            header.FilenameTableSize = fntData.Length;
            await newData.WriteAsync(nextFileOffset, fntData);
            nextFileOffset += fntSection.Count + await WritePadding(newData, nextFileOffset + fntSection.Count, fntSection.Count, blockSize: toolkitMetadata.SectionAlignment, paddingByte: postArm7SectionPadding);

            // Write dummy fat, since it's still being made
            // -- Calculate total fat size (fat already contains overlays, just need to add nitrofs files)
            header.FileAllocationTableSize = fat.Count + filesAlloc.Keys.Count * 8;
            header.FileAllocationTableOffset = nextFileOffset;
            await newData.WriteAsync(header.FileAllocationTableOffset, new byte[header.FileAllocationTableSize]);
            nextFileOffset += header.FileAllocationTableSize + await WritePadding(newData, header.FileAllocationTableOffset + header.FileAllocationTableSize, header.FileAllocationTableSize, blockSize: 0x200, paddingByte: postArm7SectionPadding);

            // Write banner            
            header.IconOffset = nextFileOffset;
            await newData.WriteAsync(header.IconOffset, banner);
            int bannerPadLength;
            if (FileSystem.FileExists($"/{NdsFileSystem.BannerExtraFilename}"))
            {
                var bannerExtra = FileSystem.ReadAllBytes($"/{NdsFileSystem.BannerExtraFilename}");
                await newData.WriteAsync(header.IconOffset + header.IconLength, bannerExtra);
                bannerPadLength = bannerExtra.Length;
            }
            else if (toolkitMetadata.BannerPaddingLength >= 0)
            {
                bannerPadLength = toolkitMetadata.BannerPaddingLength;
                await WriteFixedLengthPadding(newData, header.IconOffset + header.IconLength, bannerPadLength, toolkitMetadata.FilePadding);
            }
            else
            {
                bannerPadLength = await WritePadding(newData, header.IconOffset + header.IconLength, header.IconLength, paddingByte: toolkitMetadata.FilePadding);
            }
            nextFileOffset += header.IconLength + bannerPadLength;

            // Write Files
            if (filesAlloc.Any())
            {
                var totalWriteFiles = filesAlloc.Count;
                var writtenFiles = 0;
                var fileWriteOrder = GetNitroFsWriteOrder(filesAlloc.Keys, originalFat);
                nextFileOffset = await WriteFATFiles(newData, filesAlloc, filesAlloc.Keys.Min(), nextFileOffset, fat, fileWriteOrder, toolkitMetadata.FilePadding, blockSize: toolkitMetadata.FileAlignment, padLastFile: false, onFileWritten: () =>
                {
                    if (progressReportToken != null && totalWriteFiles > 0)
                    {
                        writtenFiles++;
                        progressReportToken.Progress = 0.50f + 0.40f * ((float)writtenFiles / totalWriteFiles);
                    }
                });
            }

            // Write the actual fat
            await newData.WriteAsync(header.FileAllocationTableOffset, fat.ToArray());

            // Write the updated header
            await newData.WriteAsync(0, headerData.ReadArray());

            if (progressReportToken != null)
            {
                progressReportToken.Progress = 0.90f;
                progressReportToken.Message = "Writing ROM file...";
            }

            var outputLength = nextFileOffset;
            if (header.IsDsi && FileSystem.FileExists($"/{NdsFileSystem.DsiSectorHashtableFilename}"))
            {
                outputLength += await WritePadding(newData, outputLength, outputLength, blockSize: 0x400, paddingByte: toolkitMetadata.FilePadding);
                var sectorHash = FileSystem.ReadAllBytes($"/{NdsFileSystem.DsiSectorHashtableFilename}");
                await newData.WriteAsync(outputLength, sectorHash);
                outputLength += sectorHash.Length;
                outputLength += await WritePadding(newData, outputLength, outputLength, paddingByte: toolkitMetadata.FilePadding);

                if (FileSystem.FileExists($"/{NdsFileSystem.DsiBlockHashtableFilename}"))
                {
                    var blockHash = FileSystem.ReadAllBytes($"/{NdsFileSystem.DsiBlockHashtableFilename}");
                    await newData.WriteAsync(outputLength, blockHash);
                    outputLength += blockHash.Length;
                    outputLength += await WritePadding(newData, outputLength, outputLength, paddingByte: toolkitMetadata.FilePadding);
                }
            }

            if (FileSystem.FileExists($"/{NdsFileSystem.SaveDataFilename}"))
            {
                var saveData = FileSystem.ReadAllBytes($"/{NdsFileSystem.SaveDataFilename}");
                await newData.WriteAsync(outputLength, saveData);
                outputLength += saveData.Length;
            }

            // Write DSi TWL region (arm9i, arm7i, twl_area_header) if present
            if (header.IsDsi && header.Arm9iRomOffset > 0 && FileSystem.FileExists($"/{NdsFileSystem.Arm9iFilename}"))
            {
                var twlStart = header.Arm9iRomOffset >= 0x3000 ? header.Arm9iRomOffset - 0x3000 : header.Arm9iRomOffset;
                if (twlStart > outputLength)
                {
                    await WriteFixedLengthPadding(newData, outputLength, twlStart - outputLength, toolkitMetadata.FilePadding);
                    outputLength = twlStart;
                }

                if (FileSystem.FileExists($"/{NdsFileSystem.TwlAreaHeaderFilename}") && header.Arm9iRomOffset >= 0x3000)
                {
                    var twlHeader = FileSystem.ReadAllBytes($"/{NdsFileSystem.TwlAreaHeaderFilename}");
                    await newData.WriteAsync(header.Arm9iRomOffset - 0x3000, twlHeader);
                }

                var arm9i = FileSystem.ReadAllBytes($"/{NdsFileSystem.Arm9iFilename}");
                await newData.WriteAsync(header.Arm9iRomOffset, arm9i);
                var twlEnd = header.Arm9iRomOffset + arm9i.Length;

                if (header.Arm7iRomOffset > 0 && FileSystem.FileExists($"/{NdsFileSystem.Arm7iFilename}"))
                {
                    if (FileSystem.FileExists($"/{NdsFileSystem.Arm9iExtraFilename}"))
                    {
                        await newData.WriteAsync(twlEnd, FileSystem.ReadAllBytes($"/{NdsFileSystem.Arm9iExtraFilename}"));
                    }
                    else if (header.Arm7iRomOffset > twlEnd)
                    {
                        await WriteFixedLengthPadding(newData, twlEnd, header.Arm7iRomOffset - twlEnd, toolkitMetadata.FilePadding);
                    }
                    var arm7i = FileSystem.ReadAllBytes($"/{NdsFileSystem.Arm7iFilename}");
                    await newData.WriteAsync(header.Arm7iRomOffset, arm7i);
                    twlEnd = Math.Max(twlEnd, header.Arm7iRomOffset + arm7i.Length);
                }

                if (twlEnd > outputLength)
                {
                    outputLength = twlEnd;
                }
            }

            if (FileSystem.FileExists($"/{NdsFileSystem.TrailingDataFilename}"))
            {
                var trailingData = FileSystem.ReadAllBytes($"/{NdsFileSystem.TrailingDataFilename}");
                await newData.WriteAsync(outputLength, trailingData);
                outputLength += trailingData.Length;
            }
            else if (toolkitMetadata.IsTrimmed && toolkitMetadata.TrailingPaddingLength > 0)
            {
                await WriteFixedLengthPadding(newData, outputLength, toolkitMetadata.TrailingPaddingLength, toolkitMetadata.TrailingPaddingByte);
                outputLength += toolkitMetadata.TrailingPaddingLength;
            }

            if (!toolkitMetadata.IsTrimmed)
            {
                var fullCartLength = (int)(Math.Pow(2, header.DeviceCapacity) * 128 * 1024);
                if (fullCartLength > outputLength)
                {
                    await WriteFixedLengthPadding(newData, outputLength, fullCartLength - outputLength, toolkitMetadata.TrailingPaddingByte);
                    outputLength = fullCartLength;
                }
            }

            provider.WriteAllBytes(filename, await newData.ReadArrayAsync(0, outputLength));

            if (progressReportToken != null)
            {
                progressReportToken.Progress = 1.0f;
                progressReportToken.IsCompleted = true;
            }
        }

        /// <summary>
        /// Builds a new ROM based on current ROM data and any changes made with <see cref="FileSystem"/>.
        /// </summary>
        /// <param name="filename">Filename of the new ROM</param>
        /// <param name="progressReportToken">Optional token for reporting save progress.</param>
        public async Task Save(string filename, ProgressReportToken? progressReportToken = null)
        {
            await Save(filename, PhysicalFileSystem.Instance, progressReportToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Analyzes the layout of the sections of the ROM
        /// </summary>
        public LayoutAnalysisReport AnalyzeLayout(bool showPadding = false)
        {
            if (Header == null)
            {
                throw new InvalidOperationException("ROM must be loaded from file to analyze layout");
            }

            var report = new LayoutAnalysisReport();

            // Header
            report.Ranges.Add(new Range { Start = 0, Length = NdsHeader.HeaderLength }, Properties.Resources.NdsRom_Analysis_HeaderSection);

            // Icon
            report.Ranges.Add(new Range { Start = Header.IconOffset, Length = Header.IconLength }, Properties.Resources.NdsRom_Analysis_IconSection);

            // ARM9 binary
            var arm9Length = Header.Arm9Size;
            if (CheckNeedsArm9Footer())
            {
                arm9Length += 0xC;
            }
            report.Ranges.Add(new Range { Start = Header.Arm9RomOffset, Length = arm9Length }, Properties.Resources.NdsRom_Analysis_ARM9Section);

            // ARM7 binary
            report.Ranges.Add(new Range { Start = Header.Arm7RomOffset, Length = Header.Arm7Size }, Properties.Resources.NdsRom_Analysis_ARM7Section);

            // ARM9 overlay table
            report.Ranges.Add(new Range { Start = Header.FileArm9OverlayOffset, Length = Header.FileArm9OverlaySize }, Properties.Resources.NdsRom_Analysis_ARM9OverlaySection);

            // ARM7 overlay table
            report.Ranges.Add(new Range { Start = Header.FileArm7OverlayOffset, Length = Header.FileArm7OverlaySize }, Properties.Resources.NdsRom_Analysis_ARM7OverlaySection);

            // FNT
            report.Ranges.Add(new Range { Start = Header.FilenameTableOffset, Length = Header.FilenameTableSize }, Properties.Resources.NdsRom_Analysis_FNTSection);

            // FAT
            report.Ranges.Add(new Range { Start = Header.FileAllocationTableOffset, Length = Header.FileAllocationTableSize }, Properties.Resources.NdsRom_Analysis_FATSection);

            // Files (includes overlay files)
            if (showPadding)
            {
                foreach (var item in FAT)
                {
                    report.Ranges.Add(new Range { Start = item.Offset, Length = item.Length }, Properties.Resources.NdsRom_Analysis_FileSection);
                }
            }
            else
            {
                report.Ranges.Add(new Range { Start = FAT.Min(x => x.Offset), Length = FAT.Max(x => x.EndAddress) }, Properties.Resources.NdsRom_Analysis_FileSection);
            }

            return report;
        }

        /// <summary>
        /// Reads
        /// </summary>
        private async Task LoadRomHeader()
        {
            if (RawData == null)
            {
                throw new InvalidOperationException("ROM must have been loaded from file to load its header");
            }

            Header = new NdsHeader(RawData.Slice(0, (int)Math.Min(RawData.Length, NdsHeader.DsiHeaderLength)));

            var loadingTasks = new List<Task>();

            // Load Arm9 Overlays
            var arm9overlayTask = Task.Run(async () => Arm9OverlayTable = await ParseArm9OverlayTable());
            loadingTasks.Add(arm9overlayTask);

            // Load Arm7 Overlays
            var arm7overlayTask = Task.Run(async () => Arm7OverlayTable = await ParseArm7OverlayTable());
            loadingTasks.Add(arm7overlayTask);

            // Load FAT
            var fatTask = Task.Run(async () => FAT = await ParseFAT());
            loadingTasks.Add(fatTask);

            // Load FNT
            var fntTask = Task.Run(async () => FNT = await ParseFNT());
            loadingTasks.Add(fntTask);

            // Wait for all loading
            await Task.WhenAll(loadingTasks).ConfigureAwait(false);
        }

        private async Task<List<OverlayTableEntry>> ParseArm9OverlayTable()
        {
            if (Header == null)
            {
                throw new InvalidOperationException("Header must be loaded to parse Arm 9 Overlay Table");
            }
            if (RawData == null)
            {
                throw new InvalidOperationException("ROM must have been loaded from file to parse Arm 9 Overlay Table");
            }

            var output = new List<OverlayTableEntry>();
            for (int i = Header.FileArm9OverlayOffset; i < Header.FileArm9OverlayOffset + Header.FileArm9OverlaySize; i += 32)
            {
                output.Add(new OverlayTableEntry(await RawData.ReadArrayAsync(i, 32)));
            }
            return output;
        }

        private async Task<List<OverlayTableEntry>> ParseArm7OverlayTable()
        {
            if (Header == null)
            {
                throw new InvalidOperationException("Header must be loaded to parse Arm 7 Overlay Table");
            }
            if (RawData == null)
            {
                throw new InvalidOperationException("ROM must have been loaded from file to parse Arm 7 Overlay Table");
            }

            var output = new List<OverlayTableEntry>();
            for (int i = Header.FileArm7OverlayOffset; i < Header.FileArm7OverlayOffset + Header.FileArm7OverlaySize; i += 32)
            {
                output.Add(new OverlayTableEntry(await RawData.ReadArrayAsync(i, 32)));
            }
            return output;
        }

        private async Task<List<FileAllocationEntry>> ParseFAT()
        {
            if (Header == null)
            {
                throw new InvalidOperationException("Header must be loaded to parse FAT Table");
            }
            if (RawData == null)
            {
                throw new InvalidOperationException("ROM must have been loaded from file to parse FAT Table");
            }

            var output = new List<FileAllocationEntry>();
            for (int i = Header.FileAllocationTableOffset; i < Header.FileAllocationTableOffset + Header.FileAllocationTableSize; i += 8)
            {
                output.Add(new FileAllocationEntry(await RawData.ReadInt32Async(i), await RawData.ReadInt32Async(i + 4)));
            }
            return output;
        }

        private async Task<FilenameTable> ParseFNT()
        {
            if (Header == null)
            {
                throw new InvalidOperationException("Header must be loaded to parse FNT Table");
            }
            if (RawData == null)
            {
                throw new InvalidOperationException("ROM must have been loaded from file to parse FNT Table");
            }

            return await ParseFNT(RawData, Header.FilenameTableOffset).ConfigureAwait(false);
        }

        private async Task<FilenameTable> ParseFNT(IReadOnlyBinaryDataAccessor data, int fntOffset)
        {
            // Read the raw structures
            var root = new DirectoryMainTable(await data.ReadArrayAsync(fntOffset, 8));
            var rootDirectories = new List<DirectoryMainTable>();

            // - In the root directory only, ParentDir means the number of directories
            for (int i = 1; i < root.ParentDir; i += 1)
            {
                var offset = fntOffset + i * 8;
                rootDirectories.Add(new DirectoryMainTable(await data.ReadArrayAsync(offset, 8)));
            }

            // Build the filename table
            var output = new FilenameTable
            {
                Name = "data"
            };
            await BuildFNTFromROM(data, fntOffset, output, root, rootDirectories);
            return output;
        }

        private async Task<List<FNTSubTable>> ReadFNTSubTable(IReadOnlyBinaryDataAccessor data, int fntOffset, uint rootSubTableOffset, ushort parentFileID)
        {
            var subTables = new List<FNTSubTable>();
            var offset = rootSubTableOffset + fntOffset;
            var length = await data.ReadByteAsync(offset);
            while (length > 0)
            {
                if (length > 128)
                {
                    // Directory
                    var name = await data.ReadNullTerminatedStringAsync(offset + 1, length & 0x7F, Encoding.ASCII);
                    var subDirID = await data.ReadUInt16Async(offset + 1 + (length & 0x7F));
                    subTables.Add(new FNTSubTable { Length = length, Name = name, SubDirectoryID = subDirID });
                    offset += (length & 0x7F) + 1 + 2;
                }
                else if (length < 128)
                {
                    // File
                    var name = await data.ReadNullTerminatedStringAsync(offset + 1, length, Encoding.ASCII);
                    subTables.Add(new FNTSubTable { Length = length, Name = name, ParentFileID = parentFileID });
                    parentFileID += 1;
                    offset += length + 1;
                }
                else
                {
                    throw new FormatException($"Subtable length of 0x80 is not supported and likely invalid.  Root subtable offset: {rootSubTableOffset}");
                }

                length = await data.ReadByteAsync(offset);
            }
            return subTables;
        }

        private async Task BuildFNTFromROM(IReadOnlyBinaryDataAccessor data, int fntOffset, FilenameTable parentFNT, DirectoryMainTable root, List<DirectoryMainTable> directories)
        {
            foreach (var item in await ReadFNTSubTable(data, fntOffset, root.SubTableOffset, root.FirstSubTableFileID))
            {
                var child = new FilenameTable { Name = item.Name };
                parentFNT.Children.Add(child);
                if (item.Length > 128)
                {
                    // Directory
                    await BuildFNTFromROM(data, fntOffset, child, directories[(item.SubDirectoryID & 0x0FFF) - 1], directories);
                }
                else
                {
                    // File
                    child.FileIndex = item.ParentFileID;
                }
            }
        }

        /// <summary>
        /// Builds a filename table from current files, including the shadow directory
        /// </summary>
        /// <param name="path">Path of the node from which to build the FNT</param>
        /// <param name="filenames">Dictionary matching paths to file indexes.</param>
        private FilenameTable BuildCurrentFNTChild(string path, IDictionary<string, int> filenames, ref UInt16 directoryCount, ref int fileCount, FntOrderIndex? fntOrder = null)
        {
            var table = new FilenameTable
            {
                Name = Path.GetFileName(path)
            };

            if (FileSystem.FileExists(path))
            {
                table.FileIndex = filenames[path];
                fileCount += 1;
            }
            else // Assume directory exists
            {
                table.DirectoryID = (UInt16)(directoryCount | 0xF000);
                directoryCount += 1;
                var subDirs = FileSystem.GetDirectories(path, true);
                var subFiles = FileSystem.GetFiles(path, "*", true);
                if (fntOrder != null && fntOrder.HasEntries)
                {
                    subDirs = subDirs.OrderBy(d => fntOrder.GetDirectoryOrderIndex(d)).ToArray();
                    subFiles = subFiles.OrderBy(f => fntOrder.GetFileOrderIndex(f)).ToArray();
                }
                foreach (var item in subDirs)
                {
                    table.Children.Add(BuildCurrentFNTChild(item, filenames, ref directoryCount, ref fileCount, fntOrder));
                }
                foreach (var item in subFiles)
                {
                    var child = new FilenameTable
                    {
                        Name = Path.GetFileName(item),
                        FileIndex = filenames[item]
                    };

                    table.Children.Add(child);
                    fileCount += 1;
                }
            }
            return table;
        }

        private int? GetFirstFNTFileID(FilenameTable table)
        {
            var firstFileID = table.Children.FirstOrDefault(x => !x.IsDirectory)?.FileIndex;
            if (firstFileID.HasValue)
            {
                return firstFileID;
            }
            else
            {
                foreach (var item in table.Children)
                {
                    firstFileID = GetFirstFNTFileID(item);
                    if (firstFileID.HasValue)
                    {
                        return firstFileID;
                    }
                    // Otherwise, keep looking
                }

                // Couldn't find a file
                return null;
            }
        }

        /// <summary>
        /// Gets the binary representation of the given filename table
        /// </summary>
        protected List<byte> EncodeFNT(string path, IDictionary<string, int> filenames)
        {
            return EncodeFNT(path, filenames, null);
        }

        private List<byte> EncodeFNT(string path, IDictionary<string, int> filenames, FntOrderIndex? fntOrder)
        {
            // Generate the FNT
            UInt16 directoryCount = 0;
            int fileCount = 0;
            var table = BuildCurrentFNTChild(path, filenames, ref directoryCount, ref fileCount, fntOrder);

            // Encode the FNT
            var numberTablesWritten = 0;
            var nextSubDirOffset = (directoryCount) * 8;
            var tables = new List<byte>(nextSubDirOffset);
            var subTables = new List<byte>();
            
            numberTablesWritten += 1;

            // Write children
            // Parent dir is directoryCount because of special behavior in the root node.
            WriteFNTDirectory(tables, subTables, table, directoryCount, ref nextSubDirOffset);

            // Concat tables
            tables.AddRange(subTables);

            return tables;
        }

        private void WriteFNTDirectory(List<byte> tables, List<byte> subTables, FilenameTable table, UInt16 parentDir, ref int nextSubDirOffset)
        {
            // Current directory info
            tables.AddRange(BitConverter.GetBytes(nextSubDirOffset));
            tables.AddRange(BitConverter.GetBytes((UInt16)(GetFirstFNTFileID(table) ?? -1)));
            tables.AddRange(BitConverter.GetBytes((UInt16)parentDir));

            // Write children info
            foreach (var item in table.Children.Where(x => !x.IsDirectory))
            {
                byte filenameLength = (byte)(Math.Min(item.Name.Length, 127));
                subTables.Add(filenameLength);
                subTables.AddRange(Encoding.ASCII.GetBytes(item.Name).Take(127));
                nextSubDirOffset += filenameLength + 1;
            }

            foreach (var item in table.Children.Where(x => x.IsDirectory))
            {
                byte filenameLength = (byte)(Math.Min(item.Name.Length, 127));
                subTables.Add((byte)(filenameLength | 0x80)); // Set the directory flag
                subTables.AddRange(Encoding.ASCII.GetBytes(item.Name).Take(127));
                nextSubDirOffset += filenameLength + 1;

                subTables.AddRange(BitConverter.GetBytes((UInt16)(item.DirectoryID))); // Sub-directory ID
                nextSubDirOffset += 2;
            }

            subTables.Add(0);
            nextSubDirOffset += 1;

            // Write childrens' children
            foreach (var item in table.Children.Where(x => x.IsDirectory))
            {
                WriteFNTDirectory(tables, subTables, item, table.DirectoryID, ref nextSubDirOffset);
            }
        }

        /// <summary>
        /// Determines whether or not an additional 0xC of the ARM9 binary is needed
        /// </summary>
        public bool CheckNeedsArm9Footer()
        {
            if (Header == null)
            {
                throw new InvalidOperationException("Header must be loaded to analyze ARM 9 footer requirement");
            }
            if (RawData == null)
            {
                throw new InvalidOperationException("ROM must have been loaded from file to analyze ARM 9 footer requirement");
            }

            return RawData.ReadUInt32(Header.Arm9RomOffset + Header.Arm9Size) == 0xDEC00621;
        }


        /// <summary>
        /// Calculates the padding size of a file
        /// </summary>
        /// <param name="fileLength">Length of the file</param>
        /// <param name="blockSize">Length of the block</param>
        /// <returns>Size of the padding</returns>
        internal static int CalculatePaddingSize(int fileLength, int blockSize = 0x200)
        {
            int paddingLength = blockSize - (fileLength % blockSize);
            if (paddingLength == blockSize)
            {
                paddingLength = 0;
            }
            return paddingLength;
        }

        /// <summary>
        /// Writes padding for the file
        /// </summary>
        /// <param name="index">The offset at which to write padding</param>
        /// <param name="fileLength">Length of the file to pad</param>
        /// <param name="blockSize">The current block size. Defaults to 0x200</param>
        /// <param name="paddingByte">The byte value used for padding. Defaults to 0xFF</param>
        /// <returns>The length in bytes of the padding written</returns>
        private async Task<int> WritePadding(IWriteOnlyBinaryDataAccessor data, long index, int fileLength, int blockSize = 0x200, byte paddingByte = 0xFF)
        {
            var paddingLength = CalculatePaddingSize((int)index, blockSize);
            return await WriteFixedLengthPadding(data, index, paddingLength, paddingByte).ConfigureAwait(false);
        }

        private static async Task<int> WriteFixedLengthPadding(IWriteOnlyBinaryDataAccessor data, long index, int paddingLength, byte paddingByte = 0xFF)
        {
            if (paddingLength <= 0)
            {
                return 0;
            }
            var padding = new byte[paddingLength];
            if (paddingByte != 0)
            {
#if NET10_0_OR_GREATER
                Array.Fill<byte>(padding, paddingByte);
#else
                for (int i = 0; i < paddingLength; i++)
                {
                    padding[i] = paddingByte;
                }
#endif
            }
            await data.WriteAsync(index, padding);
            return paddingLength;
        }

        /// <summary>
        /// Writes files to the ROM and updates the given raw FAT
        /// </summary>
        /// <param name="filesAlloc">Data to be written</param>
        /// <param name="nextFileOffset">Offset to write the data to</param>
        /// <param name="fat">The raw file allocation table. This will be updated as files are written</param>
        /// <returns>The updated next file offset</returns>
        private async Task<int> WriteFATFiles(
            IWriteOnlyBinaryDataAccessor data,
            ConcurrentDictionary<int, byte[]> filesAlloc,
            int fileIdStart,
            int nextFileOffset,
            List<byte> fat,
            IReadOnlyList<int>? writeOrder = null,
            byte paddingByte = 0xFF,
            int blockSize = 0x200,
            bool padLastFile = true,
            int? lastFileBlockSize = null,
            byte? lastFilePaddingByte = null,
            Action? onFileWritten = null)
        {
            var maxFileId = filesAlloc.Keys.Max();
            var orderedIds = new List<int>(filesAlloc.Count);
            if (writeOrder != null)
            {
                var seen = new HashSet<int>();
                foreach (var id in writeOrder)
                {
                    if (filesAlloc.ContainsKey(id) && seen.Add(id))
                    {
                        orderedIds.Add(id);
                    }
                }
                for (int i = fileIdStart; i <= maxFileId; i += 1)
                {
                    if (filesAlloc.ContainsKey(i) && seen.Add(i))
                    {
                        orderedIds.Add(i);
                    }
                }
            }
            else
            {
                for (int i = fileIdStart; i <= maxFileId; i += 1)
                {
                    if (filesAlloc.ContainsKey(i))
                    {
                        orderedIds.Add(i);
                    }
                }
            }

            var writtenRanges = new Dictionary<int, (int Start, int End)>(orderedIds.Count);
            for (int idx = 0; idx < orderedIds.Count; idx += 1)
            {
                var id = orderedIds[idx];
                var fileData = filesAlloc[id];

                await data.WriteAsync(nextFileOffset, fileData);
                var startOffset = nextFileOffset;
                var endOffset = nextFileOffset + fileData.Length;
                writtenRanges[id] = (startOffset, endOffset);

                var isLast = idx == orderedIds.Count - 1;
                var effectiveBlockSize = isLast && lastFileBlockSize.HasValue ? lastFileBlockSize.Value : blockSize;
                var effectivePaddingByte = isLast && lastFilePaddingByte.HasValue ? lastFilePaddingByte.Value : paddingByte;
                var paddingLength = (!isLast || padLastFile)
                    ? await WritePadding(data, endOffset, fileData.Length, blockSize: effectiveBlockSize, paddingByte: effectivePaddingByte)
                    : 0;

                nextFileOffset = endOffset + paddingLength;
                onFileWritten?.Invoke();
            }

            for (int i = fileIdStart; i <= maxFileId; i += 1)
            {
                if (writtenRanges.TryGetValue(i, out var range))
                {
                    fat.AddRange(BitConverter.GetBytes(range.Start));
                    fat.AddRange(BitConverter.GetBytes(range.End));
                }
                else
                {
                    fat.AddRange(Enumerable.Repeat<byte>(0, 8));
                }
            }
            return nextFileOffset;
        }

        private NdsToolkitMetadata LoadToolkitMetadata()
        {
            var metadataPath = $"/{NdsFileSystem.ToolkitMetadataFilename}";
            if (!FileSystem.FileExists(metadataPath))
            {
                return new NdsToolkitMetadata();
            }

            return NdsToolkitMetadata.FromJsonBytes(FileSystem.ReadAllBytes(metadataPath));
        }

        private async Task<FntOrderIndex?> LoadOriginalFntOrderAsync()
        {
            var fntPath = $"/{NdsFileSystem.FntFilename}";
            if (!FileSystem.FileExists(fntPath))
            {
                return null;
            }

            using var fntData = new BinaryFile(FileSystem.ReadAllBytes(fntPath));
            var fntTable = await ParseFNT(fntData, 0).ConfigureAwait(false);
            var orderIndex = new FntOrderIndex();
            CollectFntOrder(fntTable, "/" + FileSystem.EffectiveDataPath, orderIndex);
            return orderIndex;
        }

        private static void CollectFntOrder(FilenameTable node, string currentPath, FntOrderIndex orderIndex)
        {
            foreach (var child in node.Children)
            {
                var childPath = currentPath + "/" + child.Name;
                if (child.IsDirectory)
                {
                    orderIndex.AddDirectory(childPath);
                    CollectFntOrder(child, childPath, orderIndex);
                }
                else
                {
                    orderIndex.AddFile(childPath);
                }
            }
        }

        private List<FileAllocationEntry>? LoadOriginalFat()
        {
            var fatPath = $"/{NdsFileSystem.FatFilename}";
            if (!FileSystem.FileExists(fatPath))
            {
                return null;
            }

            var fatBytes = FileSystem.ReadAllBytes(fatPath);
            var entries = new List<FileAllocationEntry>(fatBytes.Length / 8);
            for (int i = 0; i + 7 < fatBytes.Length; i += 8)
            {
                entries.Add(new FileAllocationEntry(BitConverter.ToInt32(fatBytes, i), BitConverter.ToInt32(fatBytes, i + 4)));
            }
            return entries;
        }

        private static string[] OrderNitroFsFiles(string[] files, FntOrderIndex? fntOrder)
        {
            if (fntOrder == null || !fntOrder.HasEntries)
            {
                return files;
            }

            return files
                .Select((path, originalIndex) => (Path: path, OrderIndex: fntOrder.GetFileOrderIndex(path), OriginalIndex: originalIndex))
                .OrderBy(x => x.OrderIndex)
                .ThenBy(x => x.OriginalIndex)
                .Select(x => x.Path)
                .ToArray();
        }

        private static List<int> GetOverlayWriteOrder(byte[] overlayTableRaw, ConcurrentDictionary<int, byte[]> alloc)
        {
            var order = new List<int>(overlayTableRaw.Length / 32);
            for (int i = 0; i < overlayTableRaw.Length; i += 32)
            {
                var entry = new OverlayTableEntry(overlayTableRaw, i);
                if (alloc.ContainsKey(entry.FileID))
                {
                    order.Add(entry.FileID);
                }
            }
            return order;
        }

        private static List<int>? GetNitroFsWriteOrder(IEnumerable<int> fileIds, List<FileAllocationEntry>? originalFat)
        {
            if (originalFat == null || originalFat.Count == 0)
            {
                return null;
            }

            return fileIds
                .OrderBy(id => id < originalFat.Count ? originalFat[id].Offset : int.MaxValue)
                .ThenBy(id => id < originalFat.Count ? originalFat[id].Length : int.MaxValue)
                .ThenBy(id => id)
                .ToList();
        }

        private sealed class FntOrderIndex
        {
            private int _nextIndex;
            private readonly Dictionary<string, int> _fileIndexMap = new Dictionary<string, int>(StringComparer.Ordinal);
            private readonly Dictionary<string, int> _dirIndexMap = new Dictionary<string, int>(StringComparer.Ordinal);

            public bool HasEntries => _nextIndex > 0;

            public void AddDirectory(string dirPath)
            {
                if (!_dirIndexMap.ContainsKey(dirPath))
                {
                    _dirIndexMap[dirPath] = _nextIndex++;
                }
            }

            public void AddFile(string filePath)
            {
                var index = _nextIndex++;
                if (!_fileIndexMap.ContainsKey(filePath))
                {
                    _fileIndexMap[filePath] = index;
                }

                // Ensure ancestor directories have an order even if empty/new
                var slash = filePath.LastIndexOf('/');
                while (slash > 0)
                {
                    var dir = filePath.Substring(0, slash);
                    if (!_dirIndexMap.ContainsKey(dir))
                    {
                        _dirIndexMap[dir] = index;
                    }
                    slash = dir.LastIndexOf('/');
                }
            }

            public int GetFileOrderIndex(string path)
            {
                return _fileIndexMap.TryGetValue(path, out var index) ? index : int.MaxValue;
            }

            public int GetDirectoryOrderIndex(string dirPath)
            {
                return _dirIndexMap.TryGetValue(dirPath, out var index) ? index : int.MaxValue;
            }
        }

        public virtual void Dispose()
        {            
            if (disposeData && RawData is IDisposable rawDataDisposable)
            {
                rawDataDisposable.Dispose();
            }
            if (disposeVirtualPath)
            {
                FileSystem.Dispose();
            }
        }
    }
}
