using System.Runtime;

namespace EmptySpace.Dsp.Shared;

/// <summary>
/// The garbage collector's mode, which belongs to the whole process of the host. The plugins leave no garbage on the audio
/// thread, but a full collection of what other .NET code there left would stop that thread as well.
/// </summary>
public static class CollectorMode
{
    /// <summary>
    /// Asks for collections that stop the threads only for a moment. The plugins do so when the host starts them, not when it
    /// only looks at them. The mode is not put back: another .NET plugin may have asked for it, too.
    /// </summary>
    public static void AskForShortPauses()
    {
        try
        {
            GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
        }
        catch (InvalidOperationException)
        {
            // Other code has forbidden collections for a moment, and the mode cannot be changed meanwhile.
        }
    }
}
