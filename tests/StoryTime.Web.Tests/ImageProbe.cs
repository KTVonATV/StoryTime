using System.Buffers.Binary;
using System.Text;

namespace StoryTime.Web.Tests;

internal static class ImageProbe
{
    public static (int Width, int Height) PngSize(byte[] data)
    {
        if (data.Length < 24 || !data.AsSpan(0, 8).SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            throw new InvalidOperationException("Not a PNG.");
        return (BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16, 4)),
            BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20, 4)));
    }

    public static bool IsIco(byte[] data) =>
        data.Length >= 6 && data[0] == 0 && data[1] == 0 && data[2] == 1 && data[3] == 0 && data[4] > 0;

    public static bool IsSvg(byte[] data)
    {
        var text = Encoding.UTF8.GetString(data);
        return text.Contains("<svg", StringComparison.OrdinalIgnoreCase);
    }
}
