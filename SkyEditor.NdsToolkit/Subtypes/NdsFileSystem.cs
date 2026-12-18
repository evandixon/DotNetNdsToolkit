using SkyEditor.IO.FileSystem;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SkyEditor.NdsToolkit.Subtypes
{
    public class NdsFileSystem : IFileSystem, IDisposable
    {
        internal const string FntFilename = "fnt.bin";
        internal const string FatFilename = "fat.bin";
        internal const string Arm9iFilename = "arm9i.bin";
        internal const string Arm9iExtraFilename = "arm9i_extra.bin";
        internal const string Arm7iFilename = "arm7i.bin";
        internal const string TwlAreaHeaderFilename = "twl_area_header.bin";
        internal const string DsiSectorHashtableFilename = "dsi_sector_hashtable.bin";
        internal const string DsiBlockHashtableFilename = "dsi_block_hashtable.bin";
        internal const string HeaderExtraFilename = "header_extra.bin";
        internal const string BannerExtraFilename = "banner_extra.bin";
        internal const string TrailingDataFilename = "trailingdata.bin";
        internal const string SaveDataFilename = "savedata.bin";
        internal const string ToolkitMetadataFilename = "SkyEditor.NdsToolkit.json";

        public NdsFileSystem(NdsRom rom, string virtualPath, IFileSystem virtualFileSystem, bool disposeVirtualPath, NdsRomOptions? options = null)
        {
            this.rom = rom ?? throw new ArgumentNullException(nameof(rom));
            this.virtualPath = virtualPath ?? throw new ArgumentNullException(nameof(virtualPath));
            this.virtualFileSystem = virtualFileSystem ?? throw new ArgumentNullException(nameof(virtualFileSystem));
            this.disposeVirtualPath = disposeVirtualPath;
            this.options = options ?? rom.Options;
        }

        protected readonly NdsRom rom;

        /// <summary>
        /// Options controlling how the ROM file system is exposed.
        /// </summary>
        protected readonly NdsRomOptions options;

        /// <summary>
        /// The I/O provider used for the virtual file system (aka the staging area used to store changes that have not been saved)
        /// </summary>
        protected readonly IFileSystem? virtualFileSystem;

        /// <summary>
        /// Path in the current I/O provider where temporary files are stored
        /// </summary>
        protected readonly string virtualPath;

        /// <summary>
        /// Whether or not to delete <see cref="VirtualPath"/> on delete
        /// </summary>
        protected bool disposeVirtualPath;

        /// <summary>
        /// Keeps track of files that have been logically deleted
        /// </summary>
        protected List<string> BlacklistedPaths { get; } = [];

        /// <summary>
        /// Path where the NitroFS files live. Useful when compatibility with external ROM extractors is needed.
        /// Leave this alone if you're using exclusively this library.
        /// </summary>
        public string? DataPath { get; set; }

        internal string EffectiveDataPath => DataPath ?? options.DataPath;

        internal int GetOverlayNumber(OverlayTableEntry entry) => options.OverlayNumbering switch
        {
            OverlayNumbering.FileId => entry.FileID,
            _ => entry.OverlayID
        };

        public string WorkingDirectory
        {
            get
            {
                var path = new StringBuilder();
                foreach (var item in _workingDirectoryParts)
                {
                    if (!string.IsNullOrEmpty(item))
                    {
                        path.Append("/");
                        path.Append(item);
                    }
                }
                path.Append("/");
                return path.ToString();
            }
            set
            {
                _workingDirectoryParts = GetPathParts(value);
            }
        }

        private string[] _workingDirectoryParts = [];

        protected string[] GetPathParts(string path)
        {
            var parts = new List<string>();

            path = path.Replace('\\', '/');
            if (!path.StartsWith("/") && !(_workingDirectoryParts.Length == 1 && _workingDirectoryParts[0] == string.Empty))
            {
                parts.AddRange(_workingDirectoryParts);
            }

            foreach (var item in path.TrimStart('/').Split('/'))
            {
                switch (item)
                {
                    case "":
                    case ".":
                        break;
                    case "..":
                        parts.RemoveAt(parts.Count - 1);
                        break;
                    default:
                        parts.Add(item);
                        break;
                }
            }
            if (parts.Count == 0)
            {
                parts.Add(string.Empty);
            }
            return parts.ToArray();
        }

        public void ResetWorkingDirectory()
        {
            this.WorkingDirectory = "/";
        }

        private string FixPath(string path)
        {
            var fixedPath = path.Replace('\\', '/');

            // Apply working directory
            if (fixedPath.StartsWith("/"))
            {
                return fixedPath;
            }
            else
            {
                return Path.Combine(this.WorkingDirectory, fixedPath).Replace('\\', '/');
            }
        }

        private string GetVirtualPath(string path)
        {
            return (virtualPath.TrimEnd('/', '\\') + "/" + path.TrimStart('/')).Replace('\\', '/');
        }

        private FileAllocationEntry? GetFATEntry(string path)
        {
            if (rom.Header == null || rom.RawData == null)
            {
                return null;
            }

            var parts = GetPathParts(path);
            var partLower = parts[0].ToLower();
            switch (partLower)
            {
                case "overlay":
                    return GetOverlayFATEntry(parts, rom.Arm9OverlayTable);
                case "overlay7":
                    return GetOverlayFATEntry(parts, rom.Arm7OverlayTable);
                case "arm7.bin":
                    return new FileAllocationEntry(rom.Header.Arm7RomOffset, rom.Header.Arm7RomOffset + rom.Header.Arm7Size);
                case "arm9.bin":
                    if (rom.CheckNeedsArm9Footer())
                    {
                        return new FileAllocationEntry(rom.Header.Arm9RomOffset, rom.Header.Arm9RomOffset + rom.Header.Arm9Size + 0xC);
                    }
                    else
                    {
                        return new FileAllocationEntry(rom.Header.Arm9RomOffset, rom.Header.Arm9RomOffset + rom.Header.Arm9Size);
                    }
                case "header.bin":
                    return new FileAllocationEntry(0, rom.Header.IsDsi ? NdsHeader.DsiHeaderLength : NdsHeader.HeaderLength);
                case "banner.bin":
                    return new FileAllocationEntry(rom.Header.IconOffset, rom.Header.IconOffset + rom.Header.IconLength);
                case "y7.bin":
                    return new FileAllocationEntry(rom.Header.FileArm7OverlayOffset, rom.Header.FileArm7OverlayOffset + rom.Header.FileArm7OverlaySize);
                case "y9.bin":
                    return new FileAllocationEntry(rom.Header.FileArm9OverlayOffset, rom.Header.FileArm9OverlayOffset + rom.Header.FileArm9OverlaySize);
                case Arm9iFilename:
                    if (rom.Header.IsDsi && rom.Header.Arm9iRomOffset > 0 && rom.Header.Arm9iSize > 0 && (long)rom.Header.Arm9iRomOffset + rom.Header.Arm9iSize <= rom.RawData.Length)
                    {
                        return new FileAllocationEntry(rom.Header.Arm9iRomOffset, rom.Header.Arm9iRomOffset + rom.Header.Arm9iSize);
                    }
                    return null;
                case Arm9iExtraFilename:
                    if (HasArm9iExtra())
                    {
                        return new FileAllocationEntry(rom.Header.Arm9iRomOffset + rom.Header.Arm9iSize, rom.Header.Arm7iRomOffset);
                    }
                    return null;
                case Arm7iFilename:
                    if (rom.Header.IsDsi && rom.Header.Arm7iRomOffset > 0 && rom.Header.Arm7iSize > 0 && (long)rom.Header.Arm7iRomOffset + rom.Header.Arm7iSize <= rom.RawData.Length)
                    {
                        return new FileAllocationEntry(rom.Header.Arm7iRomOffset, rom.Header.Arm7iRomOffset + rom.Header.Arm7iSize);
                    }
                    return null;
                case TwlAreaHeaderFilename:
                    if (HasTwlAreaHeader())
                    {
                        return new FileAllocationEntry(rom.Header.Arm9iRomOffset - 0x3000, rom.Header.Arm9iRomOffset);
                    }
                    return null;
                case DsiSectorHashtableFilename:
                    if (rom.Header.IsDsi && rom.Header.DigestSectorHashtableOffset > 0 && rom.Header.DigestSectorHashtableSize > 0 && (long)rom.Header.DigestSectorHashtableOffset + rom.Header.DigestSectorHashtableSize <= rom.RawData.Length)
                    {
                        return new FileAllocationEntry(rom.Header.DigestSectorHashtableOffset, rom.Header.DigestSectorHashtableOffset + rom.Header.DigestSectorHashtableSize);
                    }
                    return null;
                case DsiBlockHashtableFilename:
                    if (rom.Header.IsDsi && rom.Header.DigestBlockHashtableOffset > 0 && rom.Header.DigestBlockHashtableSize > 0 && (long)rom.Header.DigestBlockHashtableOffset + rom.Header.DigestBlockHashtableSize <= rom.RawData.Length)
                    {
                        return new FileAllocationEntry(rom.Header.DigestBlockHashtableOffset, rom.Header.DigestBlockHashtableOffset + rom.Header.DigestBlockHashtableSize);
                    }
                    return null;
                case FntFilename:
                    return new FileAllocationEntry(rom.Header.FilenameTableOffset, rom.Header.FilenameTableOffset + rom.Header.FilenameTableSize);
                case FatFilename:
                    return new FileAllocationEntry(rom.Header.FileAllocationTableOffset, rom.Header.FileAllocationTableOffset + rom.Header.FileAllocationTableSize);
                case HeaderExtraFilename:
                    if (HasNonZeroHeaderExtra())
                    {
                        return new FileAllocationEntry(NdsHeader.HeaderLength, rom.Header.Arm9RomOffset);
                    }
                    return null;
                case BannerExtraFilename:
                    if (HasNonDefaultBannerExtra())
                    {
                        var bannerEnd = rom.Header.IconOffset + rom.Header.IconLength;
                        return new FileAllocationEntry(bannerEnd, bannerEnd + NdsRom.CalculatePaddingSize(rom.Header.IconLength));
                    }
                    return null;
                case TrailingDataFilename:
                    var trailingRange = GetTrailingDataRange();
                    if (trailingRange.HasValue)
                    {
                        return new FileAllocationEntry(trailingRange.Value.Offset, trailingRange.Value.Offset + trailingRange.Value.Length);
                    }
                    return null;
                case SaveDataFilename:
                    var saveDataRange = GetSaveDataRange();
                    if (saveDataRange.HasValue)
                    {
                        return new FileAllocationEntry(saveDataRange.Value.Offset, saveDataRange.Value.Offset + saveDataRange.Value.Length);
                    }
                    return null;
                default:
                    if (parts[0].Equals(EffectiveDataPath, StringComparison.CurrentCultureIgnoreCase))
                    {
                        var currentEntry = rom.FNT;
                        for (int i = 1; i < parts.Length; i += 1)
                        {
                            currentEntry = currentEntry?.Children.FirstOrDefault(x => x.Name.Equals(parts[i], StringComparison.CurrentCultureIgnoreCase));
                        }
                        if (currentEntry != null && !currentEntry.IsDirectory)
                        {
                            return rom.FAT[currentEntry.FileIndex];
                        }
                    }
                    break;
            }

            return null;
        }

        private static bool IsToolkitMetadataPath(string path)
        {
            return path.Replace('\\', '/').TrimStart('/').Equals(ToolkitMetadataFilename, StringComparison.OrdinalIgnoreCase);
        }

        private NdsToolkitMetadata BuildToolkitMetadata()
        {
            var header = rom.Header!;
            var rawData = rom.RawData!;
            var sectionPadding = DetectSectionPadding(header);
            var postArm7Padding = DetectPostArm7Padding(header, sectionPadding);
            var overlayCount = rom.Arm9OverlayTable.Count + rom.Arm7OverlayTable.Count;
            var overlayPadding = DetectFatPadding(0, overlayCount, sectionPadding);
            var lastOverlayPadding = DetectLastOverlayPadding(overlayCount, header.Arm7RomOffset, overlayPadding);
            var filePadding = DetectFatPadding(overlayCount, rom.FAT.Count, 0xFF);
            var sectionAlignment = DetectSectionAlignment(header);
            var overlayAlignment = DetectFatAlignment(0, overlayCount);
            var fileAlignment = DetectFatAlignment(overlayCount, rom.FAT.Count);

            var bannerEnd = header.IconOffset + header.IconLength;
            var bannerPadLength = NdsRom.CalculatePaddingSize(header.IconLength);
            var nextNitroFile = rom.FAT.Skip(overlayCount).Where(x => x.Length > 0 && x.Offset >= bannerEnd).OrderBy(x => x.Offset).FirstOrDefault();
            if (nextNitroFile.Length > 0)
            {
                bannerPadLength = nextNitroFile.Offset - bannerEnd;
            }

            var dataEnd = GetRomDataEndOffset(header);
            var expectedCartSize = (long)(Math.Pow(2, header.DeviceCapacity) * 128 * 1024);
            var isTrimmed = rawData.Length < expectedCartSize || rawData.Length <= dataEnd;
            var trailingPaddingByte = (byte)0xFF;
            var trailingPaddingLength = 0;

            if (rawData.Length > dataEnd && dataEnd > 0)
            {
                if (isTrimmed)
                {
                    var extraLen = (int)(rawData.Length - dataEnd);
                    if (extraLen <= 4096)
                    {
                        var extraBytes = rawData.ReadArray(dataEnd, extraLen);
                        if (extraBytes.All(b => b == extraBytes[0]))
                        {
                            trailingPaddingLength = extraLen;
                            trailingPaddingByte = extraBytes[0];
                        }
                    }
                }
                else
                {
                    var lastByte = rawData.ReadByte(rawData.Length - 1);
                    if (lastByte == 0xFF || lastByte == 0x00)
                    {
                        trailingPaddingByte = lastByte;
                    }
                }
            }

            var baseHeaderLen = header.IsDsi ? NdsHeader.DsiHeaderLength : NdsHeader.HeaderLength;

            return new NdsToolkitMetadata
            {
                SectionPadding = sectionPadding,
                PostArm7Padding = postArm7Padding != sectionPadding ? postArm7Padding : (byte?)null,
                OverlayPadding = overlayPadding,
                LastOverlayPadding = lastOverlayPadding != overlayPadding ? lastOverlayPadding : (byte?)null,
                FilePadding = filePadding,
                SectionAlignment = sectionAlignment,
                OverlayAlignment = overlayAlignment,
                FileAlignment = fileAlignment,
                HeaderPaddingLength = Math.Max(0, header.Arm9RomOffset - baseHeaderLen),
                BannerPaddingLength = bannerPadLength,
                IsTrimmed = isTrimmed,
                TrailingPaddingByte = trailingPaddingByte,
                TrailingPaddingLength = trailingPaddingLength
            };
        }

        private long GetRomDataEndOffset(NdsHeader header)
        {
            var rawData = rom.RawData!;
            var dataEnd = rom.FAT.Select(x => (long)x.EndAddress).DefaultIfEmpty(0).Max();

            if (header.IsDsi)
            {
                if (header.DigestBlockHashtableOffset > 0 && header.DigestBlockHashtableSize > 0)
                {
                    var blkEnd = (long)header.DigestBlockHashtableOffset + header.DigestBlockHashtableSize;
                    var paddedBlkEnd = blkEnd + NdsRom.CalculatePaddingSize((int)blkEnd);
                    if (paddedBlkEnd <= rawData.Length && paddedBlkEnd > dataEnd)
                    {
                        dataEnd = paddedBlkEnd;
                    }
                }

                if (header.Arm9iRomOffset > 0 && header.Arm9iSize > 0)
                {
                    var arm9iEnd = (long)header.Arm9iRomOffset + header.Arm9iSize;
                    if (arm9iEnd <= rawData.Length && arm9iEnd > dataEnd)
                    {
                        dataEnd = arm9iEnd;
                    }
                }

                if (header.Arm7iRomOffset > 0 && header.Arm7iSize > 0)
                {
                    var arm7iEnd = (long)header.Arm7iRomOffset + header.Arm7iSize;
                    if (arm7iEnd <= rawData.Length && arm7iEnd > dataEnd)
                    {
                        dataEnd = arm7iEnd;
                    }
                }
            }

            return dataEnd;
        }

        private (int Offset, int Length)? GetSaveDataRange()
        {
            if (rom.Header == null || rom.RawData == null || rom.Header.IsDsi || rom.Header.NandStartOfRwArea == 0)
            {
                return null;
            }

            var header = rom.Header;
            var rawData = rom.RawData;
            var maxFatEnd = rom.FAT.Select(x => (long)x.EndAddress).DefaultIfEmpty(0).Max();
            if (rawData.Length <= maxFatEnd || maxFatEnd <= 0 || maxFatEnd > int.MaxValue)
            {
                return null;
            }

            var expectedCartSize = (long)(Math.Pow(2, header.DeviceCapacity) * 128 * 1024);
            if (rawData.Length < expectedCartSize)
            {
                return null;
            }

            var trailingPaddingByte = rawData.ReadByte(rawData.Length - 1);
            const int chunkSize = 65536;
            long lastNonPad = -1;

            for (long pos = maxFatEnd; pos < rawData.Length; pos += chunkSize)
            {
                var len = (int)Math.Min(chunkSize, rawData.Length - pos);
                var chunk = rawData.ReadArray(pos, len);
                for (int i = len - 1; i >= 0; i -= 1)
                {
                    if (chunk[i] != trailingPaddingByte)
                    {
                        lastNonPad = pos + i;
                        break;
                    }
                }
            }

            if (lastNonPad >= maxFatEnd && lastNonPad + 1 <= int.MaxValue)
            {
                return ((int)maxFatEnd, (int)(lastNonPad - maxFatEnd + 1));
            }

            return null;
        }

        private (int Offset, int Length)? GetTrailingDataRange()
        {
            if (rom.Header == null || rom.RawData == null)
            {
                return null;
            }

            var header = rom.Header;
            var rawData = rom.RawData;
            if (!header.IsDsi && header.NandStartOfRwArea > 0)
            {
                return null;
            }

            var dataEnd = GetRomDataEndOffset(header);
            if (rawData.Length <= dataEnd || dataEnd <= 0 || dataEnd > int.MaxValue)
            {
                return null;
            }

            var expectedCartSize = (long)(Math.Pow(2, header.DeviceCapacity) * 128 * 1024);
            var isTrimmed = rawData.Length < expectedCartSize;
            if (isTrimmed)
            {
                var extraLen = (int)(rawData.Length - dataEnd);
                if (extraLen <= 4096)
                {
                    var extraBytes = rawData.ReadArray(dataEnd, extraLen);
                    if (!extraBytes.All(b => b == extraBytes[0]))
                    {
                        return ((int)dataEnd, extraLen);
                    }
                }
                return null;
            }

            var lastByte = rawData.ReadByte(rawData.Length - 1);
            var padByte = (lastByte == 0xFF || lastByte == 0x00) ? lastByte : (byte)0xFF;
            const int chunkSize = 65536;
            long lastNonPad = -1;

            for (long pos = dataEnd; pos < rawData.Length; pos += chunkSize)
            {
                var len = (int)Math.Min(chunkSize, rawData.Length - pos);
                var chunk = rawData.ReadArray(pos, len);
                for (int i = len - 1; i >= 0; i -= 1)
                {
                    if (chunk[i] != padByte)
                    {
                        lastNonPad = pos + i;
                        break;
                    }
                }
            }

            if (lastNonPad >= dataEnd && lastNonPad + 1 <= int.MaxValue)
            {
                return ((int)dataEnd, (int)(lastNonPad - dataEnd + 1));
            }

            return null;
        }

        private byte DetectPostArm7Padding(NdsHeader header, byte fallback)
        {
            var arm7End = header.Arm7RomOffset + header.Arm7Size;
            var nextOffset = header.FileArm7OverlaySize > 0 ? header.FileArm7OverlayOffset : header.FilenameTableOffset;
            if (nextOffset > arm7End)
            {
                return rom.RawData!.ReadByte(arm7End);
            }

            return fallback;
        }

        private byte DetectLastOverlayPadding(int overlayCount, int arm7Offset, byte fallback)
        {
            if (overlayCount <= 0)
            {
                return fallback;
            }

            var lastEnd = rom.FAT
                .Take(overlayCount)
                .Where(x => x.Length > 0)
                .Select(x => x.EndAddress)
                .DefaultIfEmpty(0)
                .Max();

            if (lastEnd > 0 && arm7Offset > lastEnd)
            {
                return rom.RawData!.ReadByte(lastEnd);
            }

            return fallback;
        }

        private static int DetectSectionAlignment(NdsHeader header)
        {
            int[] offsets =
            {
                header.FileArm9OverlayOffset,
                header.Arm7RomOffset,
                header.FileArm7OverlayOffset,
                header.FilenameTableOffset,
                header.FileAllocationTableOffset
            };
            foreach (var offset in offsets)
            {
                if (offset > 0 && (offset % 0x200) != 0)
                {
                    return 4;
                }
            }
            return 0x200;
        }

        private byte DetectSectionPadding(NdsHeader header)
        {
            var rawData = rom.RawData!;
            var arm9End = header.Arm9RomOffset + header.Arm9Size + (rom.CheckNeedsArm9Footer() ? 0xC : 0);
            if (header.FileArm9OverlayOffset > arm9End)
            {
                return rawData.ReadByte(arm9End);
            }

            var arm7End = header.Arm7RomOffset + header.Arm7Size;
            if (header.FilenameTableOffset > arm7End)
            {
                return rawData.ReadByte(arm7End);
            }

            return 0xFF;
        }

        private int DetectFatAlignment(int startIndex, int endIndexExclusive)
        {
            var entries = rom.FAT
                .Skip(startIndex)
                .Take(Math.Max(0, endIndexExclusive - startIndex))
                .Where(x => x.Length > 0);

            foreach (var entry in entries)
            {
                if ((entry.Offset % 0x200) != 0)
                {
                    return 4;
                }
            }
            return 0x200;
        }

        private byte DetectFatPadding(int startIndex, int endIndexExclusive, byte fallback, int? nextSectionOffset = null)
        {
            var rawData = rom.RawData!;
            var entries = rom.FAT
                .Skip(startIndex)
                .Take(Math.Max(0, endIndexExclusive - startIndex))
                .Where(x => x.Length > 0)
                .OrderBy(x => x.Offset)
                .ToList();

            for (int i = 0; i < entries.Count - 1; i += 1)
            {
                var endAddr = entries[i].EndAddress;
                if (entries[i + 1].Offset > endAddr && (endAddr % 0x200) != 0)
                {
                    return rawData.ReadByte(endAddr);
                }
            }

            if (nextSectionOffset.HasValue && entries.Count > 0)
            {
                var lastEnd = entries[entries.Count - 1].EndAddress;
                if (nextSectionOffset.Value > lastEnd)
                {
                    return rawData.ReadByte(lastEnd);
                }
            }

            return fallback;
        }

        private bool HasArm9iExtra()
        {
            if (rom.Header == null || rom.RawData == null || !rom.Header.IsDsi)
            {
                return false;
            }

            var arm9iEnd = rom.Header.Arm9iRomOffset + rom.Header.Arm9iSize;
            var arm7iOff = rom.Header.Arm7iRomOffset;
            if (rom.Header.Arm9iRomOffset <= 0 || arm7iOff <= arm9iEnd || arm7iOff > rom.RawData.Length)
            {
                return false;
            }

            var bytes = rom.RawData.ReadArray(arm9iEnd, arm7iOff - arm9iEnd);
            return bytes.Any(b => b != 0xFF);
        }

        private bool HasTwlAreaHeader()
        {
            if (rom.Header == null || rom.RawData == null || !rom.Header.IsDsi)
            {
                return false;
            }

            var arm9iOff = rom.Header.Arm9iRomOffset;
            if (arm9iOff < 0x3000 || arm9iOff > rom.RawData.Length)
            {
                return false;
            }

            var bytes = rom.RawData.ReadArray(arm9iOff - 0x3000, 0x3000);
            return bytes.Any(b => b != 0xFF);
        }

        private bool HasNonZeroHeaderExtra()
        {
            if (rom.Header == null || rom.RawData == null)
            {
                return false;
            }

            var baseHeaderLen = rom.Header.IsDsi ? NdsHeader.DsiHeaderLength : NdsHeader.HeaderLength;
            if (rom.Header.Arm9RomOffset <= baseHeaderLen)
            {
                return false;
            }

            var extraLen = rom.Header.Arm9RomOffset - baseHeaderLen;
            var extraBytes = rom.RawData.ReadArray(baseHeaderLen, extraLen);
            return extraBytes.Any(b => b != 0);
        }

        private bool HasNonDefaultBannerExtra()
        {
            if (rom.Header == null || rom.RawData == null)
            {
                return false;
            }

            var bannerPadLen = NdsRom.CalculatePaddingSize(rom.Header.IconLength);
            if (bannerPadLen <= 0)
            {
                return false;
            }

            var bannerPadBytes = rom.RawData.ReadArray(rom.Header.IconOffset + rom.Header.IconLength, bannerPadLen);
            return bannerPadBytes.Any(b => b != 0xFF);
        }

        private FileAllocationEntry? GetOverlayFATEntry(string[] parts, IReadOnlyList<OverlayTableEntry> overlayTable)
        {
            if (parts.Length > 1 && parts[1].Length >= 12 && int.TryParse(parts[1].Substring(8, 4), out int index))
            {
                OverlayTableEntry entry = overlayTable.FirstOrDefault(x => GetOverlayNumber(x) == index);
                if (entry != default)
                {
                    return rom.FAT[entry.FileID];
                }
            }
            return null;
        }

        private FileAllocationEntry GetRequiredFATEntry(string path)
        {
            var entry = GetFATEntry(path);
            if (!entry.HasValue)
            {
                throw new FileNotFoundException(string.Format(Properties.Resources.ErrorRomFileNotFound, path), path);
            }
            return entry.Value;
        }

        public long GetFileLength(string filename)
        {
            var virtualPath = GetVirtualPath(filename);
            if (virtualFileSystem != null && virtualFileSystem.FileExists(virtualPath))
            {
                return virtualFileSystem.GetFileLength(virtualPath);
            }

            if (IsToolkitMetadataPath(filename) && rom.Header != null && rom.RawData != null)
            {
                return BuildToolkitMetadata().ToJsonBytes().Length;
            }

            return GetRequiredFATEntry(filename).Length;
        }

        public bool FileExists(string filename)
        {
            return (virtualFileSystem != null && virtualFileSystem.FileExists(GetVirtualPath(filename)))
                || (IsToolkitMetadataPath(filename) && rom.Header != null && rom.RawData != null)
                || GetFATEntry(filename).HasValue;
        }

        private bool DirectoryExists(string[] parts)
        {
            if (parts.Length == 1)
            {
                switch (parts[0].ToLower())
                {
                    case "overlay":
                        return true;
                    case "overlay7":
                        return true;
                    default:
                        return parts[0].Equals(EffectiveDataPath, StringComparison.CurrentCultureIgnoreCase);
                }
            }
            else if (parts.Length == 0)
            {
                throw new ArgumentException("Argument cannot be empty", nameof(parts));
            }
            else
            {
                if (parts[0].Equals(EffectiveDataPath, StringComparison.CurrentCultureIgnoreCase))
                {
                    var currentEntry = rom.FNT;
                    for (int i = 1; i < parts.Length; i += 1)
                    {
                        var currentPartLower = parts[i].ToLower();
                        currentEntry = currentEntry?.Children.FirstOrDefault(x => x.Name.ToLower() == currentPartLower);
                    }
                    return (currentEntry?.IsDirectory).HasValue;
                }
                else
                {
                    return false;
                }
            }
        }

        public bool DirectoryExists(string path)
        {
            return !BlacklistedPaths.Contains(FixPath(path))
                    &&
                    ((virtualFileSystem != null && virtualFileSystem.DirectoryExists(GetVirtualPath(path)))
                        || DirectoryExists(GetPathParts(path))
                    );
        }

        public void CreateDirectory(string path)
        {
            var fixedPath = FixPath(path);
            if (BlacklistedPaths.Contains(fixedPath))
            {
                BlacklistedPaths.Remove(fixedPath);
            }

            if (!this.DirectoryExists(fixedPath))
            {
                virtualFileSystem?.CreateDirectory(GetVirtualPath(fixedPath));
            }
        }

        private IEnumerable<string> GetFilesFromNode(string pathBase, FilenameTable currentTable, Regex searchPatternRegex, bool topDirectoryOnly)
        {
            var output = new List<string>();
            foreach (var item in currentTable.Children.Where(x => !x.IsDirectory))
            {
                if (searchPatternRegex.IsMatch(item.Name))
                {
                    output.Add(pathBase + "/" + item.Name);
                }
            }
            if (!topDirectoryOnly)
            {
                foreach (var item in currentTable.Children.Where(x => x.IsDirectory))
                {
                    output.AddRange(GetFilesFromNode(pathBase + "/" + item.Name, item, searchPatternRegex, topDirectoryOnly));
                }
            }
            return output;
        }

        public string[] GetFiles(string path, string searchPattern, bool topDirectoryOnly)
        {
            var output = new List<string>();
            var parts = GetPathParts(path);
            var searchPatternRegex = new Regex(GetFileSearchRegex(searchPattern), RegexOptions.Compiled | RegexOptions.IgnoreCase);
            switch (parts[0].ToLower())
            {
                case "":
                    output.Add("/arm7.bin");
                    output.Add("/arm9.bin");
                    output.Add("/header.bin");
                    output.Add("/banner.bin");
                    output.Add("/y7.bin");
                    output.Add("/y9.bin");
                    output.Add("/" + FntFilename);
                    output.Add("/" + FatFilename);
                    if (rom.Header != null && rom.RawData != null)
                    {
                        output.Add("/" + ToolkitMetadataFilename);
                    }
                    if (HasNonZeroHeaderExtra())
                    {
                        output.Add("/" + HeaderExtraFilename);
                    }
                    if (HasNonDefaultBannerExtra())
                    {
                        output.Add("/" + BannerExtraFilename);
                    }
                    if (GetTrailingDataRange().HasValue)
                    {
                        output.Add("/" + TrailingDataFilename);
                    }
                    if (GetSaveDataRange().HasValue)
                    {
                        output.Add("/" + SaveDataFilename);
                    }
                    if (GetFATEntry("/" + Arm9iFilename).HasValue)
                    {
                        output.Add("/" + Arm9iFilename);
                    }
                    if (HasArm9iExtra())
                    {
                        output.Add("/" + Arm9iExtraFilename);
                    }
                    if (GetFATEntry("/" + Arm7iFilename).HasValue)
                    {
                        output.Add("/" + Arm7iFilename);
                    }
                    if (HasTwlAreaHeader())
                    {
                        output.Add("/" + TwlAreaHeaderFilename);
                    }
                    if (GetFATEntry("/" + DsiSectorHashtableFilename).HasValue)
                    {
                        output.Add("/" + DsiSectorHashtableFilename);
                    }
                    if (GetFATEntry("/" + DsiBlockHashtableFilename).HasValue)
                    {
                        output.Add("/" + DsiBlockHashtableFilename);
                    }
                    if (!topDirectoryOnly)
                    {
                        output.AddRange(this.GetFiles("/overlay", searchPattern, topDirectoryOnly));
                        output.AddRange(this.GetFiles("/overlay7", searchPattern, topDirectoryOnly));
                        output.AddRange(this.GetFiles("/" + EffectiveDataPath, searchPattern, topDirectoryOnly));
                    }
                    return output.ToArray();
                case "overlay":
                    // Original files
                    for (int i = 0; i < rom.Arm9OverlayTable.Count; i += 1)
                    {
                        var overlayPath = $"/overlay/overlay_{GetOverlayNumber(rom.Arm9OverlayTable[i]).ToString().PadLeft(4, '0')}.bin";
                        if (searchPatternRegex.IsMatch(Path.GetFileName(overlayPath)))
                        {
                            if (!BlacklistedPaths.Contains(overlayPath))
                            {
                                output.Add(overlayPath);
                            }
                        }
                    }

                    // Apply shadowed files
                    var virtualPath9 = GetVirtualPath(parts[0].ToLower());
                    if (virtualFileSystem != null && virtualFileSystem.DirectoryExists(virtualPath9))
                    {
                        foreach (var item in virtualFileSystem.GetFiles(virtualPath9, "overlay_*.bin", true))
                        {
                            if (searchPatternRegex.IsMatch(Path.GetFileName(item)))
                            {
                                var overlayPath = "/" + GetRelativePath(this.virtualPath, item);
                                if (!BlacklistedPaths.Contains(overlayPath) && !output.Contains(overlayPath))
                                {
                                    output.Add(overlayPath);
                                }
                            }
                        }
                    }
                    return output.ToArray();
                case "overlay7":
                    // Original files
                    for (int i = 0; i < rom.Arm7OverlayTable.Count; i += 1)
                    {
                        var overlayPath = $"/overlay7/overlay_{GetOverlayNumber(rom.Arm7OverlayTable[i]).ToString().PadLeft(4, '0')}.bin";
                        if (searchPatternRegex.IsMatch(Path.GetFileName(overlayPath)))
                        {
                            if (!BlacklistedPaths.Contains(overlayPath))
                            {
                                output.Add(overlayPath);
                            }
                        }
                    }

                    // Apply shadowed files
                    var virtualPath7 = GetVirtualPath(parts[0].ToLower());
                    if (virtualFileSystem != null && virtualFileSystem.DirectoryExists(virtualPath7))
                    {
                        foreach (var item in virtualFileSystem.GetFiles(virtualPath7, "overlay_*.bin", true))
                        {
                            if (searchPatternRegex.IsMatch(Path.GetFileName(item)))
                            {
                                var overlayPath = "/" + GetRelativePath(this.virtualPath, item);
                                if (!BlacklistedPaths.Contains(overlayPath) && !output.Contains(overlayPath))
                                {
                                    output.Add(overlayPath);
                                }
                            }
                        }
                    }
                    return output.ToArray();
                default:
                    if (parts[0].Equals(EffectiveDataPath, StringComparison.CurrentCultureIgnoreCase))
                    {
                        // Get the desired directory
                        var currentEntry = rom.FNT;
                        var pathBase = new StringBuilder();
                        pathBase.Append("/" + EffectiveDataPath);
                        for (int i = 1; i < parts.Length; i += 1)
                        {
                            var partLower = parts[i].ToLower();
                            currentEntry = currentEntry?.Children.Where(x => x.Name.ToLower() == partLower && x.IsDirectory).FirstOrDefault();
                            if (currentEntry == null)
                            {
                                break;
                            }
                            else
                            {
                                pathBase.Append($"/{currentEntry.Name}");
                            }
                        }

                        // Get the files
                        if (currentEntry != null && currentEntry.IsDirectory)
                        {
                            output.AddRange(GetFilesFromNode(pathBase.ToString(), currentEntry, searchPatternRegex, topDirectoryOnly));
                        }

                        // Apply shadowed files
                        var virtualPathData = GetVirtualPath(path);
                        if (virtualFileSystem != null && virtualFileSystem.DirectoryExists(virtualPathData))
                        {
                            foreach (var item in virtualFileSystem.GetFiles(virtualPathData, searchPattern, topDirectoryOnly))
                            {
                                var filePath = "/" + GetRelativePath(virtualPath, item);
                                if (!output.Contains(filePath))
                                {
                                    output.Add(filePath);
                                }
                            }
                        }
                    }
                    else
                    {
                        throw new FileNotFoundException(string.Format(Properties.Resources.ErrorRomFileNotFound, path), path);
                    }
                    break;
            }
            return output.ToArray();
        }

        public string[] GetDirectories(string path, bool topDirectoryOnly)
        {
            var output = new List<string>();
            var parts = GetPathParts(path);
            switch (parts[0].ToLower())
            {
                case "":
                    output.Add("/" + EffectiveDataPath);
                    output.Add("/overlay");
                    output.Add("/overlay7");
                    break;
                case "overlay":
                case "overlay7":
                    // Overlays have no child directories
                    break;
                default:
                    if (parts[0].Equals(EffectiveDataPath, StringComparison.CurrentCultureIgnoreCase))
                    {
                        var currentEntry = rom.FNT;
                        for (int i = 1; i < parts.Length; i += 1)
                        {
                            var partLower = parts[i].ToLower();
                            currentEntry = currentEntry?.Children.Where(x => x.Name.ToLower() == partLower && x.IsDirectory).FirstOrDefault();
                        }

                        if (currentEntry != null && currentEntry.IsDirectory)
                        {
                            var normalizedPath = path.TrimEnd('/');
                            output.AddRange(currentEntry.Children.Where(x => x.IsDirectory).Select(x => normalizedPath + "/" + x.Name));
                        }

                        // Apply shadowed files
                        var virtualPathData = GetVirtualPath(path);
                        if (virtualFileSystem != null && virtualFileSystem.DirectoryExists(virtualPathData))
                        {
                            foreach (var item in virtualFileSystem.GetDirectories(virtualPathData, topDirectoryOnly))
                            {
                                var filePath = "/" + GetRelativePath(virtualPath, item);
                                if (!output.Contains(filePath))
                                {
                                    output.Add(filePath);
                                }
                            }
                        }
                    }
                    else
                    {
                        throw new FileNotFoundException(string.Format(Properties.Resources.ErrorRomFileNotFound, path), path);
                    }
                    break;
            }
            if (!topDirectoryOnly)
            {
                foreach (var item in output.ToArray())
                {
                    output.AddRange(this.GetDirectories(item, topDirectoryOnly));
                }
            }
            return output.ToArray();
        }

        public byte[] ReadAllBytes(string filename)
        {
            var fixedPath = FixPath(filename);
            if (BlacklistedPaths.Contains(fixedPath))
            {
                throw new FileNotFoundException(string.Format(Properties.Resources.ErrorRomFileNotFound, filename), filename);
            }
            else
            {
                var virtualPath = GetVirtualPath(fixedPath);
                if (virtualFileSystem != null && virtualFileSystem.FileExists(virtualPath))
                {
                    return virtualFileSystem.ReadAllBytes(virtualPath);
                }
                else if (IsToolkitMetadataPath(fixedPath) && rom.Header != null && rom.RawData != null)
                {
                    return BuildToolkitMetadata().ToJsonBytes();
                }
                else
                {
                    var entry = GetRequiredFATEntry(filename);
                    if (rom.RawData == null)
                    {
                        throw new InvalidOperationException("ROM must be loaded from file to read a FAT entry");
                    }
                    return rom.RawData.ReadArray(entry.Offset, entry.Length);
                }
            }
        }

        public void CopyFile(string sourceFilename, string destinationFilename)
        {
            this.WriteAllBytes(destinationFilename, this.ReadAllBytes(sourceFilename));
        }

        public void DeleteFile(string filename)
        {
            var fixedPath = FixPath(filename);
            if (!BlacklistedPaths.Contains(fixedPath))
            {
                BlacklistedPaths.Add(fixedPath);
            }

            var virtualPath = GetVirtualPath(filename);
            if (virtualFileSystem != null && virtualFileSystem.FileExists(virtualPath))
            {
                virtualFileSystem.DeleteFile(virtualPath);
            }
        }

        public void DeleteDirectory(string path)
        {
            var fixedPath = FixPath(path);
            if (!BlacklistedPaths.Contains(fixedPath))
            {
                BlacklistedPaths.Add(fixedPath);
            }

            var virtualPath = GetVirtualPath(path);
            if (virtualFileSystem != null && virtualFileSystem.FileExists(virtualPath))
            {
                virtualFileSystem.DeleteFile(virtualPath);
            }
        }

        public string GetTempFilename()
        {
            var path = "/temp/files/" + Guid.NewGuid().ToString();
            this.WriteAllBytes(path, []);
            return path;
        }

        public string GetTempDirectory()
        {
            var path = "/temp/dirs/" + Guid.NewGuid().ToString();
            this.CreateDirectory(path);
            return path;
        }

        public Stream OpenFile(string filename)
        {
            return OpenVirtualFile(filename);
        }

        public Stream OpenFileReadOnly(string filename)
        {
            if (virtualFileSystem != null)
            {
                var virtualPath = GetVirtualPath(filename);
                if (virtualFileSystem.FileExists(virtualPath))
                {
                    return virtualFileSystem.OpenFileReadOnly(virtualPath);
                }
            }

            return new MemoryStream(this.ReadAllBytes(filename));
        }

        public Stream OpenFileWriteOnly(string filename)
        {
            return OpenVirtualFile(filename);
        }

        private Stream OpenVirtualFile(string filename)
        {
            if (virtualFileSystem == null)
            {
                throw new NotSupportedException("Cannot open a file as a stream without an IO provider.");
            }

            var virtualPath = GetVirtualPath(filename);
            var virtualDirectory = Path.GetDirectoryName(virtualPath);
            if (string.IsNullOrEmpty(virtualDirectory))
            {
                throw new InvalidOperationException($"Could not get directory for virtual path '{virtualPath}'");
            }
            if (!virtualFileSystem.DirectoryExists(virtualDirectory))
            {
                virtualFileSystem.CreateDirectory(virtualDirectory);
            }

            var existsInVirtual = virtualFileSystem.FileExists(virtualPath);
            var file = virtualFileSystem.OpenFile(virtualPath);
            if (!existsInVirtual)
            {
                var entry = GetFATEntry(filename);
                if (entry != null)
                {
                    if (rom.RawData == null)
                    {
                        throw new InvalidOperationException("ROM must be loaded from file to read a FAT entry");
                    }
                    var data = rom.RawData.ReadArray(entry.Value.Offset, entry.Value.Length);
#if NET10_0_OR_GREATER
                    file.Write(data);
#else
                    file.Write(data, 0, data.Length);
#endif
                    file.Position = 0;
                }
            }

            return file;
        }

        /// <summary>
        /// Gets a regular expression for the given search pattern for use with <see cref="GetFiles(string, string, bool)"/>.  Do not provide asterisks.
        /// </summary>
        private static StringBuilder GetFileSearchRegexQuestionMarkOnly(string searchPattern)
        {
            var parts = searchPattern.Split('?');
            var regexString = new StringBuilder();
            foreach (var item in parts)
            {
                regexString.Append(Regex.Escape(item));
                if (item != parts[parts.Length - 1])
                {
                    regexString.Append(".?");
                }
            }
            return regexString;
        }

        /// <summary>
        /// Gets a regular expression for the given search pattern for use with <see cref="GetFiles(string, string, bool)"/>.
        /// </summary>
        /// <param name="searchPattern"></param>
        /// <returns></returns>
        private static string GetFileSearchRegex(string searchPattern)
        {
            var asteriskParts = searchPattern.Split('*');
            var regexString = new StringBuilder();

            foreach (var part in asteriskParts)
            {
                if (string.IsNullOrEmpty(part))
                {
                    // Asterisk
                    regexString.Append(".*");
                }
                else
                {
                    regexString.Append(GetFileSearchRegexQuestionMarkOnly(part));
                }
            }

            return regexString.ToString();
        }

        private static string GetRelativePath(string relativeTo, string path)
        {
#if NET10_0_OR_GREATER
            return Path.GetRelativePath(relativeTo, path).Replace('\\', '/');
#else
            relativeTo = Path.GetFullPath(relativeTo);
            path = Path.GetFullPath(path);
            var fromUri = new Uri(relativeTo.EndsWith(Path.DirectorySeparatorChar.ToString())
                ? relativeTo
                : relativeTo + Path.DirectorySeparatorChar);
            var toUri = new Uri(path);
            var relativeUri = fromUri.MakeRelativeUri(toUri);
            return Uri.UnescapeDataString(relativeUri.ToString())
                .Replace('\\', '/');
#endif
        }

        public virtual void Dispose()
        {
            if (virtualFileSystem != null && disposeVirtualPath && virtualFileSystem.DirectoryExists(virtualPath))
            {
                virtualFileSystem.DeleteDirectory(virtualPath);
            }
        }
    }
}
