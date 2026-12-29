using Jacobi.Vst.Core;
using Jacobi.Vst.Plugin.Framework;
using Jacobi.Vst.Plugin.Framework.Plugin;

namespace EmptySpace.Vst2;

public sealed class PluginCommandStub : StdPluginCommandStub
{
    protected override IVstPlugin CreatePluginInstance() => new EmptySpacePlugin();

    protected override IVstPluginCommands24 CreatePluginCommands(VstPluginContext pluginCtx) => new PluginCommands(pluginCtx);
}
