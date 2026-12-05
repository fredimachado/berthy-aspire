namespace Berthy.Aspire.Hosting.Tests;

/// <summary>Writes half of <c>berthy.yml</c> and then fails, as a full disk would. Writes every other file in full.</summary>
internal sealed class FailingOutputWriter : IOutputFileWriter
{
    public const string Failure = "There is not enough space on the disk.";

    public async Task WriteNewAsync(string path, string content, CancellationToken cancellationToken)
    {
        // The publisher writes "berthy.yml" through a temporary sibling named ".berthy.yml.<guid>.tmp".
        var name = Path.GetFileName(path);
        if (name != BerthyPublisher.ManifestFileName &&
            !name.StartsWith($".{BerthyPublisher.ManifestFileName}.", StringComparison.Ordinal))
        {
            await new FileOutputWriter().WriteNewAsync(path, content, cancellationToken);
            return;
        }

        await File.WriteAllTextAsync(path, content[..(content.Length / 2)], cancellationToken);
        throw new IOException(Failure);
    }
}
