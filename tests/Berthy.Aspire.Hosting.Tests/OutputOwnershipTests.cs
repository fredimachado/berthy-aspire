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

    // ---- Refusals -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_hand_written_manifest_is_not_overwritten()
    {
        await PublishAsync(CacheAndDb);
        var manifest = Path.Combine(Output, BerthyPublisher.ManifestFileName);
        File.WriteAllText(manifest, "project: mine\napps: {}\n");
        var before = Snapshot(Output);

        var failure = await Assert.ThrowsAsync<DistributedApplicationException>(() => PublishAsync(DbOnly));

        Assert.Equal(
            $"{manifest} exists and was not written by Berthy.Aspire.Hosting: move it away or delete it, then publish again.",
            failure.Message);
        Assert.Equal(before, Snapshot(Output));
    }

    [Fact]
    public async Task A_hand_written_compose_file_of_a_current_app_is_not_overwritten()
    {
        await PublishAsync(CacheAndDb);
        File.WriteAllText(InCompose("db.yml"), "services:\n  db:\n    image: postgres:17-alpine\n");
        var before = Snapshot(Output);

        var failure = await Assert.ThrowsAsync<DistributedApplicationException>(() => PublishAsync(DbOnly));

        Assert.Equal(
            $"{InCompose("db.yml")} exists and was not written by Berthy.Aspire.Hosting: move it away or delete it, then publish again.",
            failure.Message);
        Assert.Equal(before, Snapshot(Output));
    }

    [Fact]
    public async Task A_linked_compose_folder_is_refused()
    {
        var other = _root.CreateSubdirectory("other");
        File.WriteAllText(Path.Combine(other.FullName, "old.yml"), Marked("services: {}\n"));
        File.WriteAllText(Path.Combine(other.FullName, "cache.yml"), Marked("services: {}\n"));
        var otherBefore = Snapshot(other.FullName);
        Directory.CreateDirectory(Output);
        var compose = Path.Combine(Output, BerthyPublisher.ComposeDirectory);
        CreateLink(() => Directory.CreateSymbolicLink(compose, other.FullName));

        var failure = await Assert.ThrowsAsync<DistributedApplicationException>(() => PublishAsync(CacheAndDb));

        Assert.Equal(
            $"{compose} is a link: Berthy.Aspire.Hosting writes and removes Compose files only in a real folder, not through a link.",
            failure.Message);
        Assert.Equal(otherBefore, Snapshot(other.FullName));
        Assert.False(File.Exists(Path.Combine(Output, BerthyPublisher.ManifestFileName)));
    }

    [Fact]
    public async Task A_folder_at_a_target_path_is_refused_before_any_write()
    {
        // bus.yml comes before cache.yml, so a refusal that came only at cache.yml's write would follow a write.
        var folder = Directory.CreateDirectory(InCompose("cache.yml"));
        File.WriteAllText(Path.Combine(folder.FullName, "keep.txt"), "kept\n");
        var before = Snapshot(Output);

        var failure = await Assert.ThrowsAsync<DistributedApplicationException>(() => PublishAsync(BusAndCache));

        Assert.Equal($"{folder.FullName} exists and is not a regular file: move it away, then publish again.", failure.Message);
        Assert.Equal(before, Snapshot(Output));
    }

    [Fact]
    public async Task A_file_at_the_compose_path_is_refused()
    {
        Directory.CreateDirectory(Output);
        var compose = Path.Combine(Output, BerthyPublisher.ComposeDirectory);
        File.WriteAllText(compose, "not a folder\n");
        var before = Snapshot(Output);

        var failure = await Assert.ThrowsAsync<DistributedApplicationException>(() => PublishAsync(CacheAndDb));

        Assert.Equal($"{compose} exists and is not a folder: move it away, then publish again.", failure.Message);
        Assert.Equal(before, Snapshot(Output));
    }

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

    private static void BusAndCache(IDistributedApplicationBuilder builder)
    {
        builder.AddContainer("bus", "rabbitmq", "4-alpine");
        builder.AddContainer("cache", "redis", "7-alpine");
    }

    private static string Marked(string body) => BerthyPublisher.GeneratedMarker + "\n" + body;

    private string InCompose(string name) => Path.Combine(Output, BerthyPublisher.ComposeDirectory, name);

    private static void CreateLink(Action create)
    {
        try
        {
            create();
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
        {
            Assert.Skip($"This OS refused to create a symbolic link: {refused.Message}");
        }
    }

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
