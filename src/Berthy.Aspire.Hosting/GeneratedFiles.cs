using System.Text;

namespace Berthy.Aspire.Hosting;

/// <summary>The write itself, replaceable so a test can make it fail part-way.</summary>
internal interface IOutputFileWriter
{
    /// <summary>Writes content to path, a new temporary file, and flushes it to disk.</summary>
    Task WriteNewAsync(string path, string content, CancellationToken cancellationToken);
}

/// <summary>The files a publish owns: those whose first line is <see cref="BerthyPublisher.GeneratedMarker"/>.</summary>
internal static class GeneratedFiles
{
    /// <summary>
    /// Writes content to a temporary sibling of path, then moves it over path, so a failed write leaves the previous
    /// file as it was.
    /// </summary>
    public static async Task ReplaceAsync(IOutputFileWriter writer, string path, string content, CancellationToken cancellationToken)
    {
        // Never ends in .yml, so the removal of stale Compose files never sees it.
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await writer.WriteNewAsync(temp, content, cancellationToken).ConfigureAwait(false);
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(temp);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                // The write's failure is the one to report. A temp file left behind is never read or removed by a publish.
            }

            throw;
        }
    }
}

internal sealed class FileOutputWriter : IOutputFileWriter
{
    // What File.WriteAllTextAsync writes: UTF-8 without a byte order mark.
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public async Task WriteNewAsync(string path, string content, CancellationToken cancellationToken)
    {
        var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 4096, useAsync: true);
        await using (stream.ConfigureAwait(false))
        {
            await stream.WriteAsync(Utf8.GetBytes(content), cancellationToken).ConfigureAwait(false);
            stream.Flush(flushToDisk: true);
        }
    }
}
