namespace Berthy.Aspire.Hosting.Tests;

/// <summary>BerthyProcess against FakeBerthy, which a mode file can make misbehave.</summary>
public sealed class BerthyProcessTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("berthy-aspire-process-");

    private string[] Arguments => ["deploy", "-e", "dev", "--manifest-dir", _directory.FullName];

    private string CallPath => Path.Combine(_directory.FullName, "fake-berthy.json");

    // Every child has exited before the folder goes: the runner waits for FakeBerthy.
    public void Dispose() => _directory.Delete(recursive: true);

    [Fact]
    public async Task An_already_cancelled_token_never_starts_berthy()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            BerthyProcess.RunAsync(DeployStepTests.FakeBerthyPath, Arguments, _ => { }, _ => { }, cancelled.Token));

        Assert.False(File.Exists(CallPath));
    }

    // Deterministic where the test above is not: a start that was attempted fails at once with "Could not start".
    [Fact]
    public async Task An_already_cancelled_token_wins_over_a_missing_cli()
    {
        var missing = Path.Combine(_directory.FullName, "missing", "berthy");
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            BerthyProcess.RunAsync(missing, Arguments, _ => { }, _ => { }, cancelled.Token));
    }
}
