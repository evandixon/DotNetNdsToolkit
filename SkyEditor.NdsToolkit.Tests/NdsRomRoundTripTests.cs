using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkyEditor.IO.FileSystem;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace SkyEditor.NdsToolkit.Tests
{
    [TestClass]
    public class NdsRomRoundTripTests
    {
        public static IEnumerable<object[]> GetTestRomPaths()
        {
            if (!Directory.Exists("Resources"))
            {
                yield break;
            }
            foreach (var file in Directory.GetFiles("Resources", "*.nds").OrderBy(x => x))
            {
                yield return [file];
            }
        }

        [TestMethod]
        [TestCategory(NdsRomTests.TestCategory)]
        [DynamicData(nameof(GetTestRomPaths))]
        public async Task UnpackAndRepack_MatchesOriginalSha256(string romPath)
        {
            var originalBytes = await File.ReadAllBytesAsync(romPath);
            var originalHash = SHA256.HashData(originalBytes);

            var memFs = new InMemoryFileSystem();
            var unpackDir = "/unpacked";
            using (var rom = await NdsRom.LoadFromFile(romPath))
            {
                // Per GBATEK (NDS Cartridge Header 012h): 00h=NDS, 02h=NDS+DSi, 03h=DSi
                if (rom.Header!.UnitCode != 0)
                {
                    Assert.Inconclusive($"Skipping DSi / DSi-enhanced ROM (UnitCode=0x{rom.Header.UnitCode:X2})");
                }
                await rom.Unpack(unpackDir, memFs);
            }

            using var repackedRom = NdsRom.LoadFromDirectory(unpackDir, memFs);
            await repackedRom.Save("/repacked.nds", memFs);

            var repackedBytes = memFs.ReadAllBytes("/repacked.nds");
            var repackedHash = SHA256.HashData(repackedBytes);

            Assert.AreEqual(
                Convert.ToHexString(originalHash),
                Convert.ToHexString(repackedHash),
                $"SHA256 mismatch for {romPath}. Original length: {originalBytes.Length}, repacked length: {repackedBytes.Length}");
        }
    }
}
