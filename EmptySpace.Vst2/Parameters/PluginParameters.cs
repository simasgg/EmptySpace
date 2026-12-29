using Jacobi.Vst.Plugin.Framework;

namespace EmptySpace.Vst2.Parameters;

/// <summary>
/// Central registry of the plugin's parameters and their categories. Owns the
/// <see cref="ReverbParameters"/> component. The managers get no host automation: VST.NET's would send
/// the host every value the host itself has just set, and Pre-Delay in milliseconds. What the host has to
/// hear are the panel's edits, and <see cref="Editor.EditorParameters"/> sends those.
/// </summary>
internal sealed class PluginParameters
{
    public PluginParameters()
    {
        ReverbParameters = new ReverbParameters(this);
    }

    public ReverbParameters ReverbParameters { get; }
    public VstParameterCategoryCollection Categories { get; } = [];
    public VstParameterInfoCollection ParameterInfos { get; } = [];

    public VstParameterCategory GetParameterCategory(string categoryName)
    {
        if (Categories.Contains(categoryName))
            return Categories[categoryName];

        var category = new VstParameterCategory { Name = categoryName };
        Categories.Add(category);
        return category;
    }
}
