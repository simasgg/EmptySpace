using Jacobi.Vst.Plugin.Framework.Plugin;

namespace EmptySpace.Vst2;

/// <summary>The framework's answers to the host's opcodes, with what it lets through set right.</summary>
internal sealed class PluginCommands(VstPluginContext context) : VstPluginCommandsCached(context)
{
    /// <summary>VST2's values run from 0 to 1: one beyond is held to that, and one that is no number is dropped.</summary>
    public override void SetParameter(int index, float value)
    {
        if (float.IsFinite(value))
            base.SetParameter(index, Math.Clamp(value, 0f, 1f));
    }
}
