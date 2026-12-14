using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkyEditor.IO.Binary;
using SkyEditor.NdsToolkit.Subtypes;
using System.Text;

namespace SkyEditor.NdsToolkit.Tests
{
    [TestClass]
    public class NdsHeaderTests
    {
        public const string TestCategory = "NDS Header";

        [TestMethod]
        [TestCategory(TestCategory)]
        public void StringProperties_DoNotIncludeNullCharacters()
        {
            using var data = new BinaryFile(new byte[NdsHeader.HeaderLength]);
            var header = new NdsHeader(data);

            // All-null buffer returns empty strings
            Assert.AreEqual(string.Empty, header.GameTitle);
            Assert.AreEqual(string.Empty, header.GameCode);
            Assert.AreEqual(string.Empty, header.MakerCode);

            // Shorter values written via setters are null-padded in binary, but trimmed on read
            header.GameTitle = "POKEMON";
            header.GameCode = "C2S";
            header.MakerCode = "1";

            Assert.AreEqual("POKEMON", header.GameTitle);
            Assert.AreEqual("C2S", header.GameCode);
            Assert.AreEqual("1", header.MakerCode);

            // Full-length values round-trip cleanly
            header.GameTitle = "123456789012";
            header.GameCode = "ABCD";
            header.MakerCode = "01";

            Assert.AreEqual("123456789012", header.GameTitle);
            Assert.AreEqual("ABCD", header.GameCode);
            Assert.AreEqual("01", header.MakerCode);

            // Embedded null characters truncate at the first null
            data.WriteString(0, Encoding.ASCII, "ABC\0DEF\0\0\0\0\0");
            data.WriteString(12, Encoding.ASCII, "XY\0Z");
            data.WriteString(16, Encoding.ASCII, "A\0");

            Assert.AreEqual("ABC", header.GameTitle);
            Assert.AreEqual("XY", header.GameCode);
            Assert.AreEqual("A", header.MakerCode);
        }

        [TestMethod]
        [TestCategory(TestCategory)]
        public void StringProperties_OverwriteWithShorterStrings_PadsWithNulls()
        {
            using var data = new BinaryFile(new byte[NdsHeader.HeaderLength]);
            var header = new NdsHeader(data)
            {
                GameTitle = "123456789012",
                GameCode = "ABCD",
                MakerCode = "01"
            };

            // Overwrite with shorter strings
            header.GameTitle = "SHORT";
            header.GameCode = "XY";
            header.MakerCode = "A";

            Assert.AreEqual("SHORT", header.GameTitle);
            Assert.AreEqual("XY", header.GameCode);
            Assert.AreEqual("A", header.MakerCode);

            // Verify raw binary bytes are null-padded (no leftover characters from previous values)
            CollectionAssert.AreEqual(Encoding.ASCII.GetBytes("SHORT\0\0\0\0\0\0\0"), data.ReadArray(0, 12));
            CollectionAssert.AreEqual(Encoding.ASCII.GetBytes("XY\0\0"), data.ReadArray(12, 4));
            CollectionAssert.AreEqual(Encoding.ASCII.GetBytes("A\0"), data.ReadArray(16, 2));

            // Overwrite with empty strings
            header.GameTitle = string.Empty;
            header.GameCode = string.Empty;
            header.MakerCode = string.Empty;

            Assert.AreEqual(string.Empty, header.GameTitle);
            Assert.AreEqual(string.Empty, header.GameCode);
            Assert.AreEqual(string.Empty, header.MakerCode);

            CollectionAssert.AreEqual(new byte[12], data.ReadArray(0, 12));
            CollectionAssert.AreEqual(new byte[4], data.ReadArray(12, 4));
            CollectionAssert.AreEqual(new byte[2], data.ReadArray(16, 2));
        }
    }
}
