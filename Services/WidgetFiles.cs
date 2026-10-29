using System.Text;
using Newtonsoft.Json.Linq;

namespace League.Services;

/// <summary>
/// The JSON files the Game Bar widget and the main program trade through one directory. Reads return null for
/// anything the widget has not written yet, wrote too large, or was caught writing; writes replace a file whole.
/// </summary>
public sealed class WidgetFiles
{
    private readonly Func<string> _directory;

    /// <param name="directory">The directory to use right now; empty while the widget is not installed.</param>
    public WidgetFiles(Func<string> directory) => _directory = directory;

    /// <summary>
    /// Reads and parses <paramref name="name"/>. Null when the directory is unknown, the file is missing or larger
    /// than <paramref name="maxBytes"/>, it cannot be read or parsed, or <paramref name="parse"/> returns null.
    /// </summary>
    public async Task<T?> ReadAsync<T>(string name, int maxBytes, Func<JObject, T?> parse)
        where T : class
    {
        string directory = _directory();
        if (directory.Length == 0)
        {
            return null;
        }

        string path = Path.Combine(directory, name);
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > maxBytes)
            {
                return null;
            }

            return parse(JObject.Parse(await File.ReadAllTextAsync(path).ConfigureAwait(false)));
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or Newtonsoft.Json.JsonException
                        or FormatException
                        or OverflowException
                        or ArgumentException
            )
        {
            // The widget replaces its files atomically; a read during the swap is retried on the next poll.
            return null;
        }
    }

    /// <summary>
    /// Writes <paramref name="data"/> to <paramref name="temporaryName"/> and moves it over <paramref name="name"/>, so the
    /// widget never sees half a file. I/O failures propagate; the caller decides whether a lost write matters.
    /// </summary>
    public async Task WriteAsync(string name, string temporaryName, JObject data)
    {
        string directory = _directory();
        string temporary = Path.Combine(directory, temporaryName);
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(
                    temporary,
                    data.ToString(Newtonsoft.Json.Formatting.None),
                    new UTF8Encoding(false)
                )
                .ConfigureAwait(false);
            File.Move(temporary, Path.Combine(directory, name), true);
        }
        finally
        {
            try
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
            catch (IOException)
            {
                // Cleanup must not stop the background writers or mask the failure that got us here.
            }
        }
    }

    /// <summary>Removes <paramref name="name"/> if it is there; a file the widget holds open is left for later.</summary>
    public void Delete(string name)
    {
        string directory = _directory();
        if (directory.Length == 0)
        {
            return;
        }

        try
        {
            File.Delete(Path.Combine(directory, name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Session and id checks on both sides keep a leftover file from being taken as current.
        }
    }
}
