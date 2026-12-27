using System.Text;

namespace TacSimShot.Session;

/// <summary>
/// Writes a file whole or not at all: to a .tmp beside it, flushed to the disk, then renamed.
/// </summary>
public static class AtomicFile
{
    private const int Tries = 10;
    private const int WaitMs = 100;

    public static void Write(string path, byte[] bytes)
    {
        string tmp = path + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes);
                fs.Flush(flushToDisk: true);
            }
            Retry(() => File.Move(tmp, path, overwrite: true));
        }
        catch
        {
            try { File.Delete(tmp); } catch { }
            throw;
        }
    }

    public static void Write(string path, string text) => Write(path, new UTF8Encoding(false).GetBytes(text));

    /// <summary>
    /// Tries again for a second when another program holds the file for a moment.
    /// </summary>
    public static T Retry<T>(Func<T> action)
    {
        for (int i = 1; ; i++)
        {
            try
            {
                return action();
            }
            catch (Exception ex) when (i < Tries && ex is IOException or UnauthorizedAccessException
                                       && ex is not (FileNotFoundException or DirectoryNotFoundException))
            {
                Thread.Sleep(WaitMs);
            }
        }
    }

    public static void Retry(Action action) => Retry(() => { action(); return true; });
}
