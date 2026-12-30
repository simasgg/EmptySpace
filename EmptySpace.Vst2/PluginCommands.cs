using EmptySpace.Dsp.Parameters;
using EmptySpace.Vst2.Editor;
using Jacobi.Vst.Core;
using Jacobi.Vst.Plugin.Framework.Plugin;

namespace EmptySpace.Vst2;

/// <summary>
/// The framework's answers to the host's opcodes, with some replaced. A parameter shows the panel's readout, its number
/// and its unit apart, and takes typed text as the panel writes it; its properties come from the table; and a preset
/// file of the plugin's own can be loaded. A call for something that is not there — a fifteenth parameter, a second
/// program — gets an empty answer: VST.NET would show its exception in a message box, on the thread that asked.
/// </summary>
internal sealed class PluginCommands(VstPluginContext context) : VstPluginCommandsCached(context)
{
    /// <summary>What a host reads back of a name; VST.NET throws for one that is longer by two.</summary>
    private const int ProgramNameRoom = 23;

    /// <summary>VST2's values run from 0 to 1: one beyond is held to that, and one that is no number is dropped.</summary>
    public override void SetParameter(int index, float value)
    {
        if (IsParameter(index) && float.IsFinite(value))
            base.SetParameter(index, Math.Clamp(value, 0f, 1f));
    }

    public override float GetParameter(int index) => IsParameter(index) ? base.GetParameter(index) : 0f;

    public override string GetParameterName(int index) => IsParameter(index) ? base.GetParameterName(index) : "";

    public override string GetParameterDisplay(int index) => IsParameter(index) ? Readout(index).Text : "";

    public override string GetParameterLabel(int index) => IsParameter(index) ? Readout(index).Unit : "";

    public override bool CanParameterBeAutomated(int index) => IsParameter(index) && base.CanParameterBeAutomated(index);

    /// <summary>Typed text. Without any, the host asks whether it may offer typing at all.</summary>
    public override bool String2Parameter(int index, string? text)
    {
        if (!IsParameter(index))
            return false;

        if (string.IsNullOrEmpty(text))
            return true;

        if (!ParameterTable.All[index].TryParse(text, out var value))
            return false;

        SetParameter(index, ParameterTable.All[index].ToNormalized(value));

        return true;
    }

    public override VstParameterProperties? GetParameterProperties(int index)
    {
        if (!IsParameter(index) || base.GetParameterProperties(index) is not { } properties)
            return null;

        var info = ParameterTable.All[index];
        properties.Label = info.Title;
        properties.ShortLabel = info.ShortTitle;
        properties.Flags = VstParameterPropertiesFlags.ParameterSupportsDisplayIndex | VstParameterPropertiesFlags.ParameterSupportsDisplayCategory;
        if (info.Kind == ParamKind.Continuous)
        {
            properties.Flags |= VstParameterPropertiesFlags.ParameterUsesFloatStep;
            properties.SmallStepFloat = 0.01f;
            properties.StepFloat = 0.05f;
            properties.LargeStepFloat = 0.1f;
        }
        else
        {
            properties.Flags |= VstParameterPropertiesFlags.ParameterUsesIntegerMinMax | VstParameterPropertiesFlags.ParameterUsesIntStep;
            properties.MinInteger = 0;
            properties.MaxInteger = info.StepCount;
            properties.StepInteger = 1;
            properties.LargeStepInteger = 1;
            if (info.StepCount == 1)
                properties.Flags |= VstParameterPropertiesFlags.ParameterIsSwitch;
        }

        return properties;
    }

    public override void SetProgram(int index)
    {
        if (IsProgram(index))
            base.SetProgram(index);
    }

    /// <summary>For a program that is not there it is null, which VST.NET answers the host with a 0.</summary>
    public override string GetProgramNameIndexed(int index) => IsProgram(index) ? base.GetProgramNameIndexed(index) : null!;

    public override void SetProgramName(string? name) => base.SetProgramName(name is { Length: > ProgramNameRoom } ? name[..ProgramNameRoom] : name ?? "");

    public override VstCanDoResult CanDo(string? question) => string.IsNullOrEmpty(question) ? VstCanDoResult.Unknown : base.CanDo(question);

    public override VstCanDoResult BeginLoadProgram(VstPatchChunkInfo? file) => CanLoad(file, ParameterTable.Count);

    public override VstCanDoResult BeginLoadBank(VstPatchChunkInfo? file) => CanLoad(file, PluginContext.PluginInfo.ProgramCount);

    public override bool EditorOpen(nint window) => PluginContext.Plugin.GetInstance<PluginEditor>()?.Open(window) ?? false;

    /// <summary>
    /// A preset file names its plugin and says how many values it holds, or how many programs if it is a bank. VST.NET
    /// says no to every file, because this plugin keeps no data beside its values.
    /// </summary>
    private VstCanDoResult CanLoad(VstPatchChunkInfo? file, int room)
    {
        var isOwn = file is not null && file.PluginID == PluginContext.Plugin.PluginID && file.ElementCount >= 0 && file.ElementCount <= room;

        return isOwn ? VstCanDoResult.Yes : VstCanDoResult.No;
    }

    private (string Text, string Unit) Readout(int index)
    {
        var info = ParameterTable.All[index];

        return info.FormatForHost(info.FromNormalized(GetParameter(index)));
    }

    private bool IsProgram(int index) => index >= 0 && index < PluginContext.PluginInfo.ProgramCount;

    private static bool IsParameter(int index) => index >= 0 && index < ParameterTable.Count;
}
