using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SkyEditor.NdsToolkit.Subtypes
{
    /// <summary>
    /// Stores ROM layout and padding metadata in <c>SkyEditor.NdsToolkit.json</c>.
    /// </summary>
    internal sealed class NdsToolkitMetadata
    {
        private static readonly JsonSerializerOptions SerializerOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public byte SectionPadding { get; set; } = 0xFF;
        public byte? PostArm7Padding { get; set; }
        public byte OverlayPadding { get; set; } = 0xFF;
        public byte? LastOverlayPadding { get; set; }
        public byte FilePadding { get; set; } = 0xFF;
        public int SectionAlignment { get; set; } = 0x200;
        public int OverlayAlignment { get; set; } = 0x200;
        public int FileAlignment { get; set; } = 0x200;
        public int HeaderPaddingLength { get; set; } = 0x4000 - NdsHeader.HeaderLength;
        public int BannerPaddingLength { get; set; } = -1;
        public bool IsTrimmed { get; set; } = true;
        public byte TrailingPaddingByte { get; set; } = 0xFF;
        public int TrailingPaddingLength { get; set; }

        public byte[] ToJsonBytes()
        {
            return JsonSerializer.SerializeToUtf8Bytes(this, SerializerOptions);
        }

        public static NdsToolkitMetadata FromJsonBytes(byte[] data)
        {
            return JsonSerializer.Deserialize<NdsToolkitMetadata>(data, SerializerOptions) ?? new NdsToolkitMetadata();
        }
    }
}
