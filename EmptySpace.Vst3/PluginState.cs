using System.Buffers;
using System.Text.Json;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Vst3.Parameters;

namespace EmptySpace.Vst3;

/// <summary>
/// The VST3 state — what a host saves with a project and hands back on load — as a small versioned
/// JSON document keyed by <see cref="ParamId"/> name, with plain values:
/// <c>{ "format": "EmptySpace", "version": 1, "parameters": { "Mix": 0.3, … }, "bypass": false }</c>.
/// Keys rather than positions, because parameters are appended release after release: a key a state
/// lacks takes its default, and a key this version does not know is ignored. A key never changes its
/// meaning, so a newer version's state is loaded as well, as far as this one knows it. A byte order mark
/// in front and anything behind the document do no harm. Whatever cannot be read as a whole is refused
/// and changes nothing. (NPlug's own default is a raw dump of every value in registration order, read back
/// with <c>ReadExactly</c>, so the first appended parameter would break every older project.) The
/// processor saves and restores it; the controller reads the processor's state into the values it
/// displays.
/// </summary>
internal static class PluginState
{
    public const string Format = "EmptySpace";
    public const int Version = 1;

    private static ReadOnlySpan<byte> ByteOrderMark => [0xEF, 0xBB, 0xBF];

    public static byte[] Save(EmptySpaceModel model)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("format", Format);
            json.WriteNumber("version", Version);
            json.WriteStartObject("parameters");
            foreach (var parameter in model.TableParameters)
                json.WriteNumber(parameter.Info.Id.ToString(), parameter.Info.FromNormalized((float)parameter.NormalizedValue));

            json.WriteEndObject();
            json.WriteBoolean("bypass", model.Bypass.Value);
            json.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Applies a saved state to <paramref name="model"/>. One that is none is an invalid argument, which NPlug turns into the host's error code.</summary>
    public static void Load(Stream stream, EmptySpaceModel model)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        float[] values;
        bool bypass;
        try
        {
            (values, bypass) = Read(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
        }
        catch (Exception ex)
        {
            throw new ArgumentException("This is no state of EmptySpace.", nameof(stream), ex);
        }

        foreach (var parameter in model.TableParameters)
            parameter.NormalizedValue = parameter.Info.ToNormalized(values[parameter.Info.Index]);

        model.Bypass.Value = bypass;
    }

    /// <summary>The plain values of a state by <see cref="ParamId"/>, and the bypass. It throws at the first thing that is not as it should be.</summary>
    private static (float[] Values, bool Bypass) Read(ReadOnlySpan<byte> state)
    {
        var reader = new Utf8JsonReader(state.StartsWith(ByteOrderMark) ? state[ByteOrderMark.Length..] : state);
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.TryGetProperty("format", out var format) && format.GetString() != Format)
            throw new JsonException("It belongs to something else.");

        var parameters = root.GetProperty("parameters");
        var values = ParameterTable.CreateDefaults();
        var found = false;
        foreach (var info in ParameterTable.All)
        {
            if (!parameters.TryGetProperty(info.Id.ToString(), out var stored))
                continue;

            var value = stored.GetSingle();
            values[info.Index] = float.IsFinite(value) ? info.Clamp(value) : throw new JsonException($"{info.Id} is beyond all numbers.");
            found = true;
        }

        if (!found)
            throw new JsonException("It has none of the parameters.");

        return (values, root.TryGetProperty("bypass", out var bypass) && bypass.GetBoolean());
    }
}
