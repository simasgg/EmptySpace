namespace EmptySpace.TestHarness;

/// <summary>
/// A file that takes its name only when it is whole. Whether it can be written shows at once: the folder has to take a file,
/// and what has the name already must not be locked, read-only or a folder.
/// </summary>
internal sealed class PendingFile : IDisposable
{
    private readonly string partial;
    private readonly FileStream stream;
    private bool written;

    public PendingFile(string path)
    {
        Path = path;
        partial = path + ".partial";
        if (Directory.Exists(path))
            throw new IOException($"This is a folder: {path}");

        if (File.Exists(path))
            File.Open(path, FileMode.Open, FileAccess.Write, FileShare.None).Dispose();

        stream = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None);
    }

    public string Path { get; }

    public void Write(WavFile sound)
    {
        sound.Write(stream);
        stream.Dispose();
        File.Move(partial, Path, overwrite: true);
        written = true;
    }

    public void Dispose()
    {
        stream.Dispose();
        if (!written)
            File.Delete(partial);
    }
}
