using EmptySpace.TestHarness;

namespace EmptySpace.Tests;

/// <summary>The harness's WAV files: every kind it says it reads, and headers that are wrong, cut short or made up.</summary>
public class WavFileTests
{
    private static readonly byte[] Format = WavBytes.Fmt(1, 16);
    private static readonly byte[] Sound = WavBytes.Pcm16(8192, -8192, 16384, -16384, 24576, -24576);

    private static WavFile Read(byte[] file) => WavFile.Read(new MemoryStream(file));

    private static byte[] Data(byte[] body, uint? size = null) => WavBytes.Chunk("data", body, size);

    private static void AssertSound(byte[] file)
    {
        var wav = Read(file);
        Assert.Equal([0.25f, 0.5f, 0.75f], wav.Left);
        Assert.Equal([-0.25f, -0.5f, -0.75f], wav.Right);
        Assert.Equal(WavBytes.Rate, wav.SampleRate);
    }

    public static TheoryData<bool, int, bool> Kinds()
    {
        var kinds = new TheoryData<bool, int, bool>();
        foreach (var extensible in new[] { false, true })
        {
            foreach (var bits in new[] { 8, 16, 24, 32 })
                kinds.Add(false, bits, extensible);

            foreach (var bits in new[] { 32, 64 })
                kinds.Add(true, bits, extensible);
        }

        return kinds;
    }

    /// <summary>A program writes the long form of the header above 48 kHz or two channels. Read as integers, its floats were noise.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public void Every_Kind_Of_Sample_Is_Read(bool isFloat, int bits, bool extensible)
    {
        double[] left = [0, 0.26, -0.26, 0.7, -1], right = [0, -0.4, 0.4, -0.01, 0.99];
        var body = left.Zip(right).SelectMany(pair => WavBytes.Encode(pair.First, isFloat, bits).Concat(WavBytes.Encode(pair.Second, isFloat, bits))).ToArray();

        var wav = Read(WavBytes.Riff(WavBytes.Fmt(isFloat ? 3 : 1, bits, rate: 96000, extensible: extensible), Data(body)));

        var step = isFloat ? 1e-7 : Math.Max(1e-7, 1 / Math.Pow(2, bits - 1));
        Assert.Equal(96000, wav.SampleRate);
        Assert.Equal(left.Length, wav.Length);
        for (var i = 0; i < left.Length; i++)
        {
            Assert.InRange(wav.Left[i], left[i] - step, left[i] + step);
            Assert.InRange(wav.Right[i], right[i] - step, right[i] + step);
        }

        Assert.Equal($", {bits}-bit{(isFloat ? " float" : "")}", wav.Description);
    }

    [Fact]
    public void A_Mono_File_Sounds_On_Both_Sides()
    {
        var wav = Read(WavBytes.Riff(WavBytes.Fmt(1, 16, channels: 1), Data(WavBytes.Pcm16(8192, -16384))));

        Assert.Equal([0.25f, -0.5f], wav.Left);
        Assert.Equal(wav.Left, wav.Right);
        Assert.EndsWith(", mono", wav.Description);
    }

    [Fact]
    public void Of_More_Channels_It_Takes_Two_And_Says_So()
    {
        var wav = Read(WavBytes.Riff(WavBytes.Fmt(1, 16, channels: 6, extensible: true), Data(WavBytes.Pcm16(8192, -8192, 1, 2, 3, 4, 16384, -16384, 5, 6, 7, 8))));

        Assert.Equal([0.25f, 0.5f], wav.Left);
        Assert.Equal([-0.25f, -0.5f], wav.Right);
        Assert.EndsWith(", the first two of 6 channels", wav.Description);
    }

    [Fact]
    public void Chunks_May_Come_In_Any_Order_And_Of_Any_Length()
    {
        var note = WavBytes.Chunk("note", [1, 2, 3, 4, 5]);
        AssertSound(WavBytes.Riff(Format, Data(Sound)));
        AssertSound(WavBytes.Riff(note, Format, note, Data(Sound), note));
        AssertSound(WavBytes.Riff(Format, WavBytes.Chunk("note", [1, 2, 3, 4, 5], pad: false), Data(Sound)));
        AssertSound(WavBytes.Riff(Data(Sound), note, Format));
        AssertSound(WavBytes.Riff(Format, WavBytes.Chunk("none", []), Data(Sound)));
    }

    /// <summary>A second one is a leftover, or somebody else's.</summary>
    [Fact]
    public void The_First_Chunk_Of_Its_Kind_Counts()
    {
        AssertSound(WavBytes.Riff(Format, Data(Sound), Data(WavBytes.Pcm16(1, 2))));
        AssertSound(WavBytes.Riff(Data(Sound), Data(WavBytes.Pcm16(1, 2)), Format));
        AssertSound(WavBytes.Riff(Format, WavBytes.Fmt(3, 32), Data(Sound)));
    }

    /// <summary>A recorder that crashed leaves 0, a program that writes into a pipe 0xFFFFFFFF or 0x7FFFF000, a damaged file anything.</summary>
    [Theory]
    [InlineData(0u)]
    [InlineData(0xFFFFFFFFu)]
    [InlineData(0x7FFFF000u)]
    [InlineData(0x90000000u)]
    [InlineData(1000u)]
    public void A_Size_That_Cannot_Be_Ends_With_The_File(uint size) => AssertSound(WavBytes.Riff(Format, Data(Sound, size)));

    [Fact]
    public void A_File_Cut_Off_Within_A_Frame_Ends_With_The_Last_Whole_One() => AssertSound([.. WavBytes.Riff(Format, Data(Sound, 4000)), 1, 2, 3]);

    [Theory]
    [InlineData("RF64")]
    [InlineData("BW64")]
    public void Files_Over_4_GB_Say_Their_Size_Elsewhere(string id)
    {
        byte[] Sizes(long data) => WavBytes.Chunk("ds64", [.. BitConverter.GetBytes(9_000_000_000L), .. BitConverter.GetBytes(data), .. new byte[12]]);

        // What follows the sound here is no part of it. Without a size it would be taken for one.
        AssertSound(WavBytes.File(id, Sizes(Sound.Length), Format, Data(Sound, WavBytes.Unknown), WavBytes.Chunk("note", new byte[8])));
        AssertSound(WavBytes.File(id, Sizes(0), Format, Data(Sound, WavBytes.Unknown)));
        AssertSound(WavBytes.File(id, Sizes(-1), Format, Data(Sound, WavBytes.Unknown)));
    }

    public static TheoryData<string, byte[], string> Refused() => new()
    {
        { "nothing", [], "no WAV file" },
        { "four letters", [.. "RIFF"u8], "no WAV file" },
        { "text", [.. "this is a text file, not audio\n"u8], "no WAV file" },
        { "an AIFF", [.. "FORM\0\0\0\0AIFF"u8, .. new byte[64]], "no WAV file" },
        { "big-endian", WavBytes.File("RIFX", Format, Data(Sound)), "RIFX" },
        { "only a header", WavBytes.Riff(), "no fmt chunk" },
        { "no format", WavBytes.Riff(Data(Sound)), "no fmt chunk" },
        { "no sound", WavBytes.Riff(Format), "no sound" },
        { "an empty sound", WavBytes.Riff(Format, Data([])), "no sound" },
        { "less than a frame", WavBytes.Riff(Format, Data([1, 2, 3])), "no sound" },
        { "a chunk that never ends", WavBytes.Riff(Format, WavBytes.Chunk("note", [], 0xFFFFFFF8), Data(Sound)), "no sound" },
        { "a format cut off", WavBytes.Riff(Format)[..26], "cut short" },
        { "a short format", WavBytes.Riff(WavBytes.Chunk("fmt ", Format[8..22]), Data(Sound)), "cut short" },
        { "a long form cut short", WavBytes.Riff(WavBytes.Chunk("fmt ", WavBytes.Fmt(3, 32, extensible: true)[8..46]), Data(Sound)), "cut short" },
        { "no channels", WavBytes.Riff(WavBytes.Fmt(1, 16, channels: 0), Data(Sound)), "no channels" },
        { "12 bits", WavBytes.Riff(WavBytes.Fmt(1, 12), Data(Sound)), "PCM with 12 bits" },
        { "20 bits", WavBytes.Riff(WavBytes.Fmt(1, 20), Data(Sound)), "PCM with 20 bits" },
        { "16-bit floats", WavBytes.Riff(WavBytes.Fmt(3, 16), Data(Sound)), "float with 16 bits" },
        { "Microsoft ADPCM", WavBytes.Riff(WavBytes.Fmt(2, 4), Data(Sound)), "Microsoft ADPCM" },
        { "A-law", WavBytes.Riff(WavBytes.Fmt(6, 8), Data(Sound)), "A-law" },
        { "mu-law", WavBytes.Riff(WavBytes.Fmt(7, 8, extensible: true), Data(Sound)), "mu-law" },
        { "IMA ADPCM", WavBytes.Riff(WavBytes.Fmt(0x11, 4), Data(Sound)), "IMA ADPCM" },
        { "MP3", WavBytes.Riff(WavBytes.Fmt(0x55, 0), Data(Sound)), "MP3" },
        { "an unknown kind", WavBytes.Riff(WavBytes.Fmt(0x1234, 16), Data(Sound)), "0x1234" },
        { "0 Hz", WavBytes.Riff(WavBytes.Fmt(1, 16, rate: 0), Data(Sound)), "is 0 Hz" },
        { "3 Hz", WavBytes.Riff(WavBytes.Fmt(1, 16, rate: 3), Data(Sound)), "is 3 Hz" },
        { "768 kHz", WavBytes.Riff(WavBytes.Fmt(1, 16, rate: 768000), Data(Sound)), "is 768000 Hz" },
        { "less than 0 Hz", WavBytes.Riff(WavBytes.Fmt(1, 16, rate: 0xFFFF5100), Data(Sound)), "is 4294922496 Hz" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void What_Cannot_Be_Read_Is_Refused_In_A_Sentence(string what, byte[] file, string reason)
    {
        var refusal = Assert.Throws<InvalidDataException>(() => Read(file));

        Assert.True(refusal.Message.Contains(reason) && refusal.Message.EndsWith('.'), $"{what}: {refusal.Message}");
    }

    /// <summary>A 12-byte sound that claims a gigabyte took a gigabyte.</summary>
    [Fact]
    public void Memory_Is_Taken_For_What_Is_There_And_Not_For_What_Is_Claimed()
    {
        var file = WavBytes.Riff(Format, Data(Sound, 1 << 30));
        var before = GC.GetAllocatedBytesForCurrentThread();
        Read(file);

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1_000_000);
    }

    [Fact]
    public void What_Is_Written_Reads_Back_Bit_For_Bit()
    {
        var sound = new WavFile { SampleRate = 384000, Left = [0f, 1.7f, float.Epsilon, float.NaN, -3f], Right = [-0f, 1e30f, 0.1f, float.NegativeInfinity, 5f] };
        var file = new MemoryStream();
        sound.Write(file);

        file.Position = 0;
        var back = WavFile.Read(file);
        Assert.Equal(58 + 5 * 8, file.Length);
        Assert.Equal((uint)file.Length - 8, BitConverter.ToUInt32(file.GetBuffer(), 4));
        Assert.Equal(sound.SampleRate, back.SampleRate);
        Assert.Equal(sound.Left.Select(BitConverter.SingleToInt32Bits), back.Left.Select(BitConverter.SingleToInt32Bits));
        Assert.Equal(sound.Right.Select(BitConverter.SingleToInt32Bits), back.Right.Select(BitConverter.SingleToInt32Bits));
        Assert.Equal(2, back.CountStrangeSamples());
    }
}
