using System.Security.Cryptography;
using Aspire.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Berthy.Aspire.Hosting.Tests;

/// <summary>
/// A publish writes, replaces and removes only the files it generated: those whose first line is the marker.
/// </summary>
public sealed class OutputOwnershipTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("berthy-aspire-");

    private string Output => Path.Combine(_root.FullName, "output");

    public void Dispose() => _root.Delete(recursive: true);

    // ---- Writes ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_failed_write_leaves_the_previous_file_intact()
    {
        await PublishAsync(DbOnly);
        var manifest = Path.Combine(Output, BerthyPublisher.ManifestFileName);
        var before = File.ReadAllBytes(manifest);

        // Aspire reports a step failure that is not a DistributedApplicationException wrapped in one that names the step.
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => PublishAsync(CacheAndDb, new FailingOutputWriter()));

        Assert.Equal(FailingOutputWriter.Failure, Assert.IsType<IOException>(failure.InnerException).Message);
        Assert.Equal(before, File.ReadAllBytes(manifest));
        Assert.DoesNotContain(Snapshot(Output).Keys, file => file.EndsWith(".tmp", StringComparison.Ordinal));

        await PublishAsync(CacheAndDb);

        Assert.Equal(await ExpectedAsync(CacheAndDb), Snapshot(Output));
    }

    [Fact]
    public async Task No_temporary_file_is_left_after_a_publish()
    {
        await PublishAsync(CacheAndDb);

        Assert.Equal<string>(["berthy.yml", "compose/cache.yml", "compose/db.yml"], Snapshot(Output).Keys);
    }

    [Fact]
    public async Task Publishing_twice_changes_nothing()
    {
        await PublishAsync(CacheAndDb);
        var first = Snapshot(Output);

        await PublishAsync(CacheAndDb);

        Assert.Equal(first, Snapshot(Output));
    }

    // ---- Fixture --------------------------------------------------------------------------------------------------

    private static void CacheAndDb(IDistributedApplicationBuilder builder)
    {
        builder.AddContainer("cache", "redis", "7-alpine");
        DbOnly(builder);
    }

    private static void DbOnly(IDistributedApplicationBuilder builder) =>
        builder.AddContainer("db", "postgres", "17-alpine").WithVolume("db-data", "/var/lib/postgresql/data");

    private Task PublishAsync(Action<IDistributedApplicationBuilder> appModel, IOutputFileWriter? writer = null) =>
        PublishAsync(Output, appModel, writer);

    private static async Task PublishAsync(
        string output,
        Action<IDistributedApplicationBuilder> appModel,
        IOutputFileWriter? writer = null)
    {
        using var model = TestAppModel.Create(outputDirectory: output);
        model.Builder.AddBerthyProject("shop");
        appModel(model.Builder);
        if (writer is not null)
        {
            model.Builder.Services.AddSingleton<IOutputFileWriter>(writer);
        }

        await model.RunAsync();
    }

    /// <summary>What publishing the app model into an empty folder writes.</summary>
    private async Task<SortedDictionary<string, string>> ExpectedAsync(Action<IDistributedApplicationBuilder> appModel)
    {
        var output = Path.Combine(_root.FullName, "expected-" + Guid.NewGuid().ToString("N"));
        await PublishAsync(output, appModel);
        return Snapshot(output);
    }

    /// <summary>Every file under root, by relative path, with the SHA-256 of its bytes. A link is recorded by its target, not followed.</summary>
    private static SortedDictionary<string, string> Snapshot(string root)
    {
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        Walk(new DirectoryInfo(root));
        return files;

        void Walk(DirectoryInfo directory)
        {
            foreach (var entry in directory.EnumerateFileSystemInfos())
            {
                var relative = Path.GetRelativePath(root, entry.FullName).Replace(Path.DirectorySeparatorChar, '/');
                if (entry.LinkTarget is { } target)
                {
                    files[relative] = "link to " + target;
                }
                else if (entry is DirectoryInfo subdirectory)
                {
                    Walk(subdirectory);
                }
                else
                {
                    files[relative] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(entry.FullName)));
                }
            }
        }
    }
}
