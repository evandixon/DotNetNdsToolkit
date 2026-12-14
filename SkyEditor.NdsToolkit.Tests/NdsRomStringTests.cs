using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkyEditor.IO.Binary;
using SkyEditor.NdsToolkit.Subtypes;
using System.Text;
using System.Threading.Tasks;

namespace SkyEditor.NdsToolkit.Tests
{
    [TestClass]
    public class NdsRomStringTests
    {
        public const string TestCategory = "NDS ROM";

        [TestMethod]
        [TestCategory(TestCategory)]
        public async Task RomStrings_DoNotContainNullCharacters()
        {
            foreach (var romPath in new[] { NdsRomTests.EosUsPath, NdsRomTests.BrtUsPath })
            {
                using var rom = await NdsRom.LoadFromFile(romPath);
                Assert.IsNotNull(rom.Header);
                Assert.IsFalse(string.IsNullOrEmpty(rom.Header.GameTitle));
                Assert.IsFalse(rom.Header.GameTitle.Contains('\0'));
                Assert.IsFalse(string.IsNullOrEmpty(rom.Header.GameCode));
                Assert.IsFalse(rom.Header.GameCode.Contains('\0'));
                Assert.IsFalse(string.IsNullOrEmpty(rom.Header.MakerCode));
                Assert.IsFalse(rom.Header.MakerCode.Contains('\0'));

                Assert.IsNotNull(rom.FNT);
                AssertNoNullCharsInFnt(rom.FNT);
            }
        }

        [TestMethod]
        [TestCategory(TestCategory)]
        public async Task FntNames_StripNullCharacters()
        {
            const int fntOffset = NdsHeader.HeaderLength;
            var dirName = Encoding.ASCII.GetBytes("dir\0xy");
            var fileName = Encoding.ASCII.GetBytes("file\0ab");

            // 2 DirectoryMainTables (16 bytes) + root subtable + subdir subtable
            var rootSubTableSize = 1 + dirName.Length + 2 + 1;
            var subDirSubTableSize = 1 + fileName.Length + 1;
            var romBytes = new byte[fntOffset + 16 + rootSubTableSize + subDirSubTableSize];

            using (var binary = new BinaryFile(romBytes))
            {
                _ = new NdsHeader(binary)
                {
                    GameTitle = "TEST",
                    GameCode = "ABCD",
                    MakerCode = "01",
                    FilenameTableOffset = fntOffset,
                    FilenameTableSize = 16 + rootSubTableSize + subDirSubTableSize
                };

                // Root DirectoryMainTable
                binary.WriteUInt32(fntOffset + 0, 16);
                binary.WriteUInt16(fntOffset + 4, 0);
                binary.WriteUInt16(fntOffset + 6, 2);

                // Subdir DirectoryMainTable
                binary.WriteUInt32(fntOffset + 8, (uint)(16 + rootSubTableSize));
                binary.WriteUInt16(fntOffset + 12, 0);
                binary.WriteUInt16(fntOffset + 14, 0xF000);

                // Root subtable: directory "dir\0xy" -> subDirID 0xF001, then 0x00 terminator
                var cursor = fntOffset + 16;
                binary.Write(cursor++, (byte)(0x80 | dirName.Length));
                binary.Write(cursor, dirName.Length, dirName);
                cursor += dirName.Length;
                binary.WriteUInt16(cursor, 0xF001);
                cursor += 2;
                binary.Write(cursor++, 0x00);

                // Subdir subtable: file "file\0ab", then 0x00 terminator
                binary.Write(cursor++, (byte)fileName.Length);
                binary.Write(cursor, fileName.Length, fileName);
                cursor += fileName.Length;
                binary.Write(cursor, 0x00);
            }

            using var rom = await NdsRom.LoadFromFile(romBytes);
            Assert.IsNotNull(rom.FNT);
            Assert.AreEqual(1, rom.FNT.Children.Count);
            Assert.AreEqual("dir", rom.FNT.Children[0].Name);
            Assert.AreEqual(1, rom.FNT.Children[0].Children.Count);
            Assert.AreEqual("file", rom.FNT.Children[0].Children[0].Name);
        }

        private static void AssertNoNullCharsInFnt(FilenameTable node)
        {
            Assert.IsFalse(node.Name.Contains('\0'), $"FNT entry '{node.Name}' contains a null character.");
            foreach (var child in node.Children)
            {
                AssertNoNullCharsInFnt(child);
            }
        }
    }
}
