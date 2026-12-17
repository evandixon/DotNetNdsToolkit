using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkyEditor.IO.FileSystem;
using SkyEditor.NdsToolkit.Subtypes;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace SkyEditor.NdsToolkit.Tests
{
    [TestClass]
    public class NdsFileSystemTests
    {
        public const string TestCategory = "NDS FileSystem";

        private static async Task<byte[]> CreateMinimalNdsRomBytesAsync()
        {
            var sourceDir = Path.Combine(Path.GetTempPath(), "SkyEditor.NdsToolkit.Tests", Guid.NewGuid().ToString());
            Directory.CreateDirectory(Path.Combine(sourceDir, "data", "sub"));
            Directory.CreateDirectory(Path.Combine(sourceDir, "overlay"));
            try
            {
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "header.bin"), new byte[NdsHeader.HeaderLength]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "arm9.bin"), new byte[0x20]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "arm7.bin"), new byte[0x20]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "y9.bin"), new byte[32]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "y7.bin"), []);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "banner.bin"), new byte[0x840]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "overlay", "overlay_0000.bin"), [0, 1, 2, 3]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "data", "sub", "test.bin"), [1, 2, 3, 4]);

                using var rom = NdsRom.LoadFromDirectory(sourceDir);
                var memFs = new InMemoryFileSystem();
                await rom.Save("/test.nds", memFs);
                return memFs.ReadAllBytes("/test.nds");
            }
            finally
            {
                TryDeleteDirectory(sourceDir);
            }
        }

        [TestMethod]
        [TestCategory(TestCategory)]
        public async Task GetFilesAndDirectories_AfterModifyingDataFile_ReturnsNoDuplicatesAndUsesForwardSlashes()
        {
            var romBytes = await CreateMinimalNdsRomBytesAsync();
            var tempDir = Path.Combine(Path.GetTempPath(), "SkyEditor.NdsToolkit.Tests", Guid.NewGuid().ToString());
            Directory.CreateDirectory(tempDir);
            try
            {
                using var rom = await NdsRom.LoadFromFile(romBytes);
                var fs = new NdsFileSystem(rom, tempDir, PhysicalFileSystem.Instance, disposeVirtualPath: false);

                using (var stream = fs.OpenFileWriteOnly("/data/sub/test.bin"))
                {
                    stream.SetLength(0);
                    stream.Write([5, 6, 7, 8]);
                }

                using (var stream = fs.OpenFileWriteOnly("/data/sub/added.bin"))
                {
                    stream.Write([9, 10]);
                }

                var files = fs.GetFiles("/", "*", topDirectoryOnly: false);
                Assert.IsFalse(files.Any(f => f.Contains('\\')), "Paths should not contain backslashes.");
                Assert.AreEqual(files.Length, files.Distinct().Count(), "GetFiles should not return duplicate entries.");
                CollectionAssert.Contains(files, "/data/sub/test.bin");
                CollectionAssert.Contains(files, "/data/sub/added.bin");

                var dirs = fs.GetDirectories("/data", topDirectoryOnly: false);
                Assert.IsFalse(dirs.Any(d => d.Contains('\\')), "Directory paths should not contain backslashes.");
                Assert.AreEqual(dirs.Length, dirs.Distinct().Count(), "GetDirectories should not return duplicate entries.");
                CollectionAssert.Contains(dirs, "/data/sub");

                // Round-trip save and reload should also have no duplicates
                var memFs = new InMemoryFileSystem();
                await rom.Save("/patched.nds", memFs);
                using var reloaded = await NdsRom.LoadFromFile(memFs.ReadAllBytes("/patched.nds"));
                var reloadedFiles = reloaded.FileSystem.GetFiles("/", "*", topDirectoryOnly: false);
                Assert.AreEqual(reloadedFiles.Length, reloadedFiles.Distinct().Count(), "Reloaded ROM should not have duplicate files.");
            }
            finally
            {
                TryDeleteDirectory(tempDir);
            }
        }

        [TestMethod]
        [TestCategory(TestCategory)]
        public async Task GetFiles_Overlay_ReturnsNormalizedForwardSlashPaths()
        {
            var romBytes = await CreateMinimalNdsRomBytesAsync();
            using var rom = await NdsRom.LoadFromFile(romBytes);

            using (var stream = rom.FileSystem.OpenFileWriteOnly("/overlay/overlay_0000.bin"))
            {
                stream.Write([1, 2, 3]);
            }

            using (var stream = rom.FileSystem.OpenFileWriteOnly("/overlay7/overlay_0001.bin"))
            {
                stream.Write([4, 5, 6]);
            }

            var overlay9 = rom.FileSystem.GetFiles("/overlay", "*", topDirectoryOnly: true);
            CollectionAssert.Contains(overlay9, "/overlay/overlay_0000.bin");
            Assert.IsFalse(overlay9.Any(p => p.Contains('\\')));

            var overlay7 = rom.FileSystem.GetFiles("/overlay7", "*", topDirectoryOnly: true);
            CollectionAssert.Contains(overlay7, "/overlay7/overlay_0001.bin");
            Assert.IsFalse(overlay7.Any(p => p.Contains('\\')));
        }

        [TestMethod]
        [TestCategory(TestCategory)]
        public async Task LoadFromDirectory_GetFileLengthAndOpenFileWriteOnlyHeader_SucceedsAndSaves()
        {
            var sourceDir = Path.Combine(Path.GetTempPath(), "SkyEditor.NdsToolkit.Tests", Guid.NewGuid().ToString());
            Directory.CreateDirectory(Path.Combine(sourceDir, "data", "sub"));
            Directory.CreateDirectory(Path.Combine(sourceDir, "overlay"));
            try
            {
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "header.bin"), new byte[NdsHeader.HeaderLength]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "arm9.bin"), new byte[0x20]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "arm7.bin"), new byte[0x20]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "y9.bin"), new byte[32]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "y7.bin"), []);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "banner.bin"), new byte[0x840]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "overlay", "overlay_0000.bin"), [0, 1, 2, 3]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "data", "sub", "test.bin"), [1, 2, 3, 4]);

                using var rom = NdsRom.LoadFromDirectory(sourceDir);
                Assert.AreEqual(4, rom.FileSystem.GetFileLength("/data/sub/test.bin"));

                using (var stream = rom.FileSystem.OpenFileWriteOnly("/header.bin"))
                {
                    var bytes = new byte[NdsHeader.HeaderLength];
                    bytes[0] = (byte)'T';
                    stream.SetLength(0);
                    stream.Write(bytes);
                }

                var memFs = new InMemoryFileSystem();
                await rom.Save("/rebuilt.nds", memFs);
                using var reloaded = await NdsRom.LoadFromFile(memFs.ReadAllBytes("/rebuilt.nds"));
                Assert.AreEqual('T', reloaded.Header!.GameTitle[0]);
            }
            finally
            {
                TryDeleteDirectory(sourceDir);
            }
        }

        [TestMethod]
        [TestCategory(TestCategory)]
        public void NdsRomOptions_Defaults_AreExpected()
        {
            var options = new NdsRomOptions();
            Assert.AreEqual("data", options.DataPath);
            Assert.AreEqual(OverlayNumbering.OverlayId, options.OverlayNumbering);
        }

        [TestMethod]
        [TestCategory(TestCategory)]
        public async Task OverlayNumbering_UsesOverlayIdByDefaultAndFileIdWhenConfigured()
        {
            var sourceDir = Path.Combine(Path.GetTempPath(), "SkyEditor.NdsToolkit.Tests", Guid.NewGuid().ToString());
            Directory.CreateDirectory(Path.Combine(sourceDir, "data"));
            Directory.CreateDirectory(Path.Combine(sourceDir, "overlay"));
            try
            {
                var overlay0Bytes = new byte[] { 0x10, 0x11, 0x12, 0x13 };
                var overlay1Bytes = new byte[] { 0x20, 0x21, 0x22, 0x23 };

                // Overlay 0 has OverlayID=0, FileID=0; Overlay 1 has OverlayID=1, FileID=1
                // In Save(), overlay9[entry.OverlayID] = entry and overlay9Alloc[entry.FileID] = data
                // To test OverlayID != FileID, set OverlayID=0, FileID=1 on entry 0, and OverlayID=1, FileID=0 on entry 1
                var entry0 = new OverlayTableEntry
                {
                    OverlayID = 0,
                    RamAddress = 0x02000000,
                    RamSize = overlay0Bytes.Length,
                    FileID = 1
                };
                var entry1 = new OverlayTableEntry
                {
                    OverlayID = 1,
                    RamAddress = 0x02001000,
                    RamSize = overlay1Bytes.Length,
                    FileID = 0
                };
                var y9 = entry0.GetBytes().Concat(new byte[4])
                    .Concat(entry1.GetBytes()).Concat(new byte[4])
                    .ToArray();

                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "header.bin"), new byte[NdsHeader.HeaderLength]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "arm9.bin"), new byte[0x20]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "arm7.bin"), new byte[0x20]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "y9.bin"), y9);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "y7.bin"), []);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "banner.bin"), new byte[0x840]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "overlay", "overlay_0000.bin"), overlay0Bytes);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "overlay", "overlay_0001.bin"), overlay1Bytes);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "data", "test.bin"), [1, 2, 3]);

                var memFs = new InMemoryFileSystem();
                using (var buildRom = NdsRom.LoadFromDirectory(sourceDir))
                {
                    await buildRom.Save("/test.nds", memFs);
                }
                var romBytes = memFs.ReadAllBytes("/test.nds");

                // Default: OverlayId
                using (var romByOverlayId = await NdsRom.LoadFromFile(romBytes))
                {
                    Assert.AreEqual(OverlayNumbering.OverlayId, romByOverlayId.Options.OverlayNumbering);
                    var files = romByOverlayId.FileSystem.GetFiles("/overlay", "*", true);
                    CollectionAssert.AreEquivalent(new[] { "/overlay/overlay_0000.bin", "/overlay/overlay_0001.bin" }, files);
                    CollectionAssert.AreEqual(overlay0Bytes, romByOverlayId.FileSystem.ReadAllBytes("/overlay/overlay_0000.bin"));
                    CollectionAssert.AreEqual(overlay1Bytes, romByOverlayId.FileSystem.ReadAllBytes("/overlay/overlay_0001.bin"));
                }

                // FileId
                using (var romByFileId = await NdsRom.LoadFromFile(romBytes, new NdsRomOptions { OverlayNumbering = OverlayNumbering.FileId }))
                {
                    var files = romByFileId.FileSystem.GetFiles("/overlay", "*", true);
                    CollectionAssert.AreEquivalent(new[] { "/overlay/overlay_0000.bin", "/overlay/overlay_0001.bin" }, files);
                    CollectionAssert.AreEqual(overlay1Bytes, romByFileId.FileSystem.ReadAllBytes("/overlay/overlay_0000.bin"));
                    CollectionAssert.AreEqual(overlay0Bytes, romByFileId.FileSystem.ReadAllBytes("/overlay/overlay_0001.bin"));
                }
            }
            finally
            {
                TryDeleteDirectory(sourceDir);
            }
        }

        [TestMethod]
        [TestCategory(TestCategory)]
        public async Task DataPathOption_UsesConfiguredDataDirectory()
        {
            var romBytes = await CreateMinimalNdsRomBytesAsync();
            var options = new NdsRomOptions { DataPath = "customdata" };
            using var rom = await NdsRom.LoadFromFile(romBytes, options);

            Assert.IsTrue(rom.FileSystem.DirectoryExists("/customdata"));
            Assert.IsTrue(rom.FileSystem.FileExists("/customdata/sub/test.bin"));
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4 }, rom.FileSystem.ReadAllBytes("/customdata/sub/test.bin"));
            var files = rom.FileSystem.GetFiles("/", "*", topDirectoryOnly: false);
            CollectionAssert.Contains(files, "/customdata/sub/test.bin");
            CollectionAssert.DoesNotContain(files, "/data/sub/test.bin");

            var sourceDir = Path.Combine(Path.GetTempPath(), "SkyEditor.NdsToolkit.Tests", Guid.NewGuid().ToString());
            Directory.CreateDirectory(Path.Combine(sourceDir, "customdata", "sub"));
            Directory.CreateDirectory(Path.Combine(sourceDir, "overlay"));
            try
            {
                var entry0 = new OverlayTableEntry { OverlayID = 0, RamAddress = 0x02000000, RamSize = 4, FileID = 0 };
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "header.bin"), new byte[NdsHeader.HeaderLength]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "arm9.bin"), new byte[0x20]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "arm7.bin"), new byte[0x20]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "y9.bin"), entry0.GetBytes().Concat(new byte[4]).ToArray());
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "y7.bin"), []);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "banner.bin"), new byte[0x840]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "overlay", "overlay_0000.bin"), [0, 1, 2, 3]);
                await File.WriteAllBytesAsync(Path.Combine(sourceDir, "customdata", "sub", "test.bin"), [1, 2, 3, 4]);

                using var dirRom = NdsRom.LoadFromDirectory(sourceDir, options);
                var memFs = new InMemoryFileSystem();
                await dirRom.Save("/custom.nds", memFs);
                using var reloaded = await NdsRom.LoadFromFile(memFs.ReadAllBytes("/custom.nds"));
                Assert.IsTrue(reloaded.FileSystem.FileExists("/data/sub/test.bin"));
            }
            finally
            {
                TryDeleteDirectory(sourceDir);
            }
        }

        [TestMethod]
        [TestCategory(TestCategory)]
        public async Task FileSystemDataPath_IsUsedWhenOptionsNotProvided()
        {
            var romBytes = await CreateMinimalNdsRomBytesAsync();
            using var rom = await NdsRom.LoadFromFile(romBytes);
            Assert.IsNull(rom.FileSystem.DataPath);

            rom.FileSystem.DataPath = "legacydata";
            Assert.IsTrue(rom.FileSystem.DirectoryExists("/legacydata"));
            Assert.IsTrue(rom.FileSystem.FileExists("/legacydata/sub/test.bin"));
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4 }, rom.FileSystem.ReadAllBytes("/legacydata/sub/test.bin"));
        }

        private static void TryDeleteDirectory(string path)
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (IOException)
            {
                // Ignore transient file locks on temp cleanup
            }
        }
    }
}
