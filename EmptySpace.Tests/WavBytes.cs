using System.Buffers.Binary;
using System.Text;

namespace EmptySpace.Tests;

/// <summary>Builds WAV files byte by byte, sound ones and damaged ones.</summary>
internal static class WavBytes
{
    public const int Rate = 48000;
    public const uint Unknown = 0xFFFFFFFF;

    /// <summary>A fmt chunk. With <paramref name="extensible"/> the tag moves into the GUID of the long form.</summary>
    public static byte[] Fmt(int tag, int bits, int channels = 2, uint rate = Rate, bool extensible = false)
    {
        var body = new byte[extensible ? 40 : 16];
        var frame = bits / 8 * channels;
        BinaryPrimitives.WriteUInt16LittleEndian(body, (ushort)(extensible ? 0xFFFE : tag));
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), (ushort)channels);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(4), rate);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(8), unchecked(rate * (uint)frame));
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(12), (ushort)frame);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(14), (ushort)bits);
        if (extensible)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(16), 22);
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(18), (ushort)bits);
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(24), (ushort)tag);
            Convert.FromHexString("00000000001000800000AA00389B71").AsSpan(1).CopyTo(body.AsSpan(26));
        }

        return Chunk("fmt ", body);
    }

    /// <summary>A chunk that says it has <paramref name="size"/> bytes, whatever it has. An odd one is filled up unless <paramref name="pad"/> says no.</summary>
    public static byte[] Chunk(string name, byte[] body, uint? size = null, bool pad = true)
    {
        var head = new byte[8];
        Encoding.ASCII.GetBytes(name, head);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(4), size ?? (uint)body.Length);

        return [.. head, .. body, .. new byte[pad ? body.Length % 2 : 0]];
    }

    public static byte[] File(string id, params byte[][] chunks)
    {
        var body = chunks.SelectMany(chunk => chunk).ToArray();
        var head = Chunk(id, [], (uint)body.Length + 4);

        return [.. head, .. "WAVE"u8, .. body];
    }

    /// <summary>A plain file with 16-bit stereo sound.</summary>
    public static byte[] Riff(params byte[][] chunks) => File("RIFF", chunks);

    public static byte[] Pcm16(params short[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);

        return bytes;
    }

    /// <summary>One sample from -1 to 1 as a file of this kind stores it.</summary>
    public static byte[] Encode(double sample, bool isFloat, int bits)
    {
        if (isFloat)
            return bits == 64 ? BitConverter.GetBytes(sample) : BitConverter.GetBytes((float)sample);

        var scale = Math.Pow(2, bits - 1);
        var value = (long)Math.Clamp(Math.Round(sample * scale), -scale, scale - 1);

        return BitConverter.GetBytes(bits == 8 ? value + 128 : value)[..(bits / 8)];
    }
}
