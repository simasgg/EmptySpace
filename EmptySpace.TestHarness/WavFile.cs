using System.Buffers.Binary;
using System.Text;

namespace EmptySpace.TestHarness;

/// <summary>
/// A stereo sound, and the WAV files it comes from and goes to. Reads PCM with 8, 16, 24 and 32 bits and floats with 32 and 64,
/// in RIFF files and in those over 4 GB (RF64, BW64); anything else is refused in one sentence. Writes 32-bit float, which
/// nothing clips. An integer sample is read as its part of full scale, so what the reverb leaves alone comes out unchanged.
///
/// What a header says is not believed: a recorder that crashed leaves sizes of 0, a program that writes into a pipe the
/// largest there is, and a damaged file anything. A size is only an upper limit for what the file holds.
/// </summary>
internal sealed class WavFile
{
    private const int LowestRate = 1000;
    private const int HighestRate = 384000;

    private const int Pcm = 1;
    private const int Float = 3;
    private const int Extensible = 0xFFFE;
    private const uint Unknown = 0xFFFFFFFF;

    private const int OutputHeader = 58;
    private const int OutputFrame = 8;

    /// <summary>What fits into the 4 GB of the file that is written: three hours at 48 kHz.</summary>
    public const long MostFrames = (uint.MaxValue - OutputHeader) / OutputFrame;

    public required int SampleRate { get; init; }

    public required float[] Left { get; init; }

    public required float[] Right { get; init; }

    public int Length => Left.Length;

    /// <summary>What there is to say about the file this comes from, to go behind its sample rate.</summary>
    public string Description { get; private init; } = "";

    public int CountStrangeSamples() => Left.Count(sample => !float.IsFinite(sample)) + Right.Count(sample => !float.IsFinite(sample));

    public static WavFile Read(string path)
    {
        using var stream = File.OpenRead(path);
        try
        {
            return Read(stream);
        }
        catch (InvalidDataException exception)
        {
            throw new InvalidDataException($"{path}: {exception.Message}");
        }
    }

    public static WavFile Read(Stream stream)
    {
        Span<byte> head = stackalloc byte[12];
        var isRiff = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length && NameAt(head[8..]) == "WAVE";
        if (isRiff && NameAt(head) == "RIFX")
            throw new InvalidDataException("Big-endian WAV files (RIFX) are not supported.");

        if (!isRiff || NameAt(head) is not ("RIFF" or "RF64" or "BW64"))
            throw new InvalidDataException("This is no WAV file.");

        SampleFormat? format = null;
        var largeSize = long.MaxValue;
        long dataStart = -1, dataSize = 0;
        var position = (long)head.Length;
        while ((format is null || dataStart < 0) && position + 8 <= stream.Length)
        {
            stream.Position = position;
            stream.ReadExactly(head[..8]);
            position += 8;
            var name = NameAt(head);
            var announced = BinaryPrimitives.ReadUInt32LittleEndian(head[4..]);
            var size = Math.Min(announced, stream.Length - position);
            switch (name)
            {
                case "ds64" when size >= 16:
                    stream.Position = position + 8;   // behind the size of the whole file
                    stream.ReadExactly(head[..8]);
                    largeSize = BinaryPrimitives.ReadInt64LittleEndian(head) is var real and > 0 ? real : long.MaxValue;
                    break;
                case "fmt " when format is null:
                    format = SampleFormat.Read(stream, size);
                    break;
                case "data" when dataStart < 0:
                    if (announced is 0 or Unknown)
                        size = Math.Min(announced == 0 ? long.MaxValue : largeSize, stream.Length - position);

                    dataStart = position;
                    dataSize = size;
                    break;
            }

            // An odd chunk is filled up with a zero, which some programs forget. No chunk's name starts with one.
            position += size;
            if (size % 2 == 1 && position < stream.Length)
            {
                stream.Position = position;
                position += stream.ReadByte() == 0 ? 1 : 0;
            }
        }

        if (format is null)
            throw new InvalidDataException("It does not say what its samples are (no fmt chunk).");

        if (dataStart < 0 || dataSize < format.FrameBytes)
            throw new InvalidDataException("There is no sound in it.");

        stream.Position = dataStart;

        return Decode(stream, format, dataSize / format.FrameBytes);
    }

    public void Write(Stream stream)
    {
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        var dataSize = (uint)Length * OutputFrame;
        writer.Write("RIFF"u8);
        writer.Write(OutputHeader - 8 + dataSize);
        writer.Write("WAVEfmt "u8);
        writer.Write(18);
        writer.Write((short)Float);
        writer.Write((short)2);
        writer.Write(SampleRate);
        writer.Write(SampleRate * OutputFrame);
        writer.Write((short)OutputFrame);
        writer.Write((short)32);
        writer.Write((short)0);
        writer.Write("fact"u8);
        writer.Write(4);
        writer.Write(Length);
        writer.Write("data"u8);
        writer.Write(dataSize);
        for (var i = 0; i < Length; i++)
        {
            writer.Write(Left[i]);
            writer.Write(Right[i]);
        }
    }

    private static WavFile Decode(Stream stream, SampleFormat format, long frames)
    {
        if (frames > MostFrames)
            throw new InvalidDataException("It is longer than what can be written.");

        var left = new float[frames];
        var right = new float[frames];
        var buffer = new byte[Math.Max(1, 65536 / format.FrameBytes) * format.FrameBytes];
        var second = format.Channels > 1 ? format.SampleBytes : 0;   // a mono file sounds on both sides
        for (var done = 0; done < frames;)
        {
            var count = (int)Math.Min(buffer.Length / format.FrameBytes, frames - done);
            stream.ReadExactly(buffer, 0, count * format.FrameBytes);
            for (var i = 0; i < count; i++, done++)
            {
                left[done] = format.Decode(buffer.AsSpan(i * format.FrameBytes));
                right[done] = format.Decode(buffer.AsSpan(i * format.FrameBytes + second));
            }
        }

        var channels = format.Channels switch
        {
            1 => ", mono",
            2 => "",
            _ => $", the first two of {format.Channels} channels",
        };

        return new WavFile { SampleRate = format.SampleRate, Left = left, Right = right, Description = $", {format.SampleBytes * 8}-bit{(format.IsFloat ? " float" : "")}{channels}" };
    }

    private static string NameAt(ReadOnlySpan<byte> bytes) => Encoding.Latin1.GetString(bytes[..4]);

    /// <summary>What a fmt chunk says, as far as it is needed here.</summary>
    private sealed record SampleFormat(bool IsFloat, int SampleBytes, int Channels, int SampleRate)
    {
        public int FrameBytes => SampleBytes * Channels;

        public static SampleFormat Read(Stream stream, long size)
        {
            Span<byte> chunk = stackalloc byte[40];
            chunk = chunk[..(int)Math.Min(chunk.Length, size)];
            stream.ReadExactly(chunk);
            var tag = chunk.Length >= 16 ? BinaryPrimitives.ReadUInt16LittleEndian(chunk) : 0;
            if (chunk.Length < 16 || tag == Extensible && chunk.Length < 40)
                throw new InvalidDataException("What it says about its samples is cut short (fmt chunk).");

            // The long form keeps the tag in the first two bytes of a GUID. Programs use it above 48 kHz or two channels.
            if (tag == Extensible)
                tag = BinaryPrimitives.ReadUInt16LittleEndian(chunk[24..]);

            var channels = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
            var rate = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            var bits = BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]);
            if (!(tag == Pcm && bits is 8 or 16 or 24 or 32) && !(tag == Float && bits is 32 or 64))
                throw new InvalidDataException($"Its samples are {NameOf(tag, bits)}. Only PCM with 8, 16, 24 or 32 bits and float with 32 or 64 are supported.");

            if (channels == 0)
                throw new InvalidDataException("It has no channels.");

            if (rate is < LowestRate or > HighestRate)
                throw new InvalidDataException($"Its sample rate is {rate} Hz. Only {LowestRate} to {HighestRate} are supported.");

            return new SampleFormat(tag == Float, bits / 8, channels, (int)rate);
        }

        public float Decode(ReadOnlySpan<byte> sample) => (IsFloat, SampleBytes) switch
        {
            (true, 4) => BinaryPrimitives.ReadSingleLittleEndian(sample),
            (true, _) => (float)BinaryPrimitives.ReadDoubleLittleEndian(sample),
            (_, 1) => (sample[0] - 128) / 128f,
            (_, 2) => BinaryPrimitives.ReadInt16LittleEndian(sample) / 32768f,
            (_, 3) => (sample[0] | sample[1] << 8 | (sbyte)sample[2] << 16) / 8388608f,
            _ => BinaryPrimitives.ReadInt32LittleEndian(sample) / 2147483648f,
        };

        private static string NameOf(int tag, int bits) => tag switch
        {
            Pcm => $"PCM with {bits} bits",
            Float => $"float with {bits} bits",
            0x02 => "Microsoft ADPCM",
            0x06 => "A-law",
            0x07 => "mu-law",
            0x11 => "IMA ADPCM",
            0x31 => "GSM 6.10",
            0x50 => "MPEG",
            0x55 => "MP3",
            _ => $"of an unknown kind (0x{tag:X4})",
        };
    }
}
