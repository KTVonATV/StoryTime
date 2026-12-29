using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace StoryTime.Infrastructure.Media;

/// <summary>Reads when a JPEG was taken from its camera data (EXIF DateTimeOriginal).</summary>
public static class ExifDateTaken
{
    private const ushort ExifIfdPointer = 0x8769;
    private const ushort DateTimeOriginal = 0x9003;

    /// <summary>
    /// The date the camera recorded, or null when the file has none. The camera's clock has no time zone,
    /// so the value is kept as written, marked as UTC.
    /// </summary>
    public static DateTimeOffset? Read(ReadOnlySpan<byte> file)
    {
        if (file.Length < 4 || file[0] != 0xFF || file[1] != 0xD8)
            return null;

        var at = 2;
        while (at + 4 <= file.Length && file[at] == 0xFF)
        {
            var marker = file[at + 1];
            if (marker == 0xDA) // Picture data starts here.
                return null;
            var length = BinaryPrimitives.ReadUInt16BigEndian(file[(at + 2)..]);
            if (length < 2 || at + 2 + length > file.Length)
                return null;
            var segment = file.Slice(at + 4, length - 2);
            if (marker == 0xE1 && segment.StartsWith("Exif\0\0"u8))
                return ReadTiff(segment[6..]);
            at += 2 + length;
        }

        return null;
    }

    private static DateTimeOffset? ReadTiff(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8)
            return null;
        bool little;
        if (tiff.StartsWith("II"u8)) little = true;
        else if (tiff.StartsWith("MM"u8)) little = false;
        else return null;

        var exif = FindEntry(tiff, UInt32(tiff[4..], little), ExifIfdPointer, little);
        if (exif < 0)
            return null;
        var date = FindEntry(tiff, UInt32(tiff[(exif + 8)..], little), DateTimeOriginal, little);
        if (date < 0)
            return null;

        const int textLength = 19; // "yyyy:MM:dd HH:mm:ss"
        var offset = UInt32(tiff[(date + 8)..], little);
        if (offset > tiff.Length - textLength)
            return null;
        var text = Encoding.ASCII.GetString(tiff.Slice((int)offset, textLength));
        return DateTimeOffset.TryParseExact(text, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var taken) && taken.Year >= 1800
            ? taken
            : null;
    }

    /// <summary>Where the 12-byte entry for a tag starts, or -1.</summary>
    private static int FindEntry(ReadOnlySpan<byte> tiff, uint directory, ushort tag, bool little)
    {
        if (directory > tiff.Length - 2)
            return -1;
        var start = (int)directory;
        var count = UInt16(tiff[start..], little);
        for (var i = 0; i < count; i++)
        {
            var entry = start + 2 + i * 12;
            if (entry + 12 > tiff.Length)
                return -1;
            if (UInt16(tiff[entry..], little) == tag)
                return entry;
        }

        return -1;
    }

    private static ushort UInt16(ReadOnlySpan<byte> s, bool little) =>
        little ? BinaryPrimitives.ReadUInt16LittleEndian(s) : BinaryPrimitives.ReadUInt16BigEndian(s);

    private static uint UInt32(ReadOnlySpan<byte> s, bool little) =>
        little ? BinaryPrimitives.ReadUInt32LittleEndian(s) : BinaryPrimitives.ReadUInt32BigEndian(s);
}
