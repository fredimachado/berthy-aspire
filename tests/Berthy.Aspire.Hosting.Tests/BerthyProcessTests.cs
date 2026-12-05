namespace Berthy.Aspire.Hosting.Tests;

/// <summary>BerthyProcess against FakeBerthy, which a mode file can make misbehave.</summary>
public sealed class BerthyProcessTests : IDisposable
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromMinutes(2);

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

    [Fact]
    public async Task A_sink_that_throws_does_not_stall_a_child_that_fills_the_pipe()
    {
        File.WriteAllText(Path.Combine(_directory.FullName, "fake-berthy-mode"), "flood");
        var failure = new InvalidOperationException("the sink failed");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var run = BerthyProcess.RunAsync(DeployStepTests.FakeBerthyPath, Arguments, _ => throw failure, _ => { }, stop.Token);

        await CompletesWithinWatchdogAsync(run, stop.CancelAsync);
        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => run));
    }

    /// <summary>
    /// Fails the test when <paramref name="run"/> has not ended within the watchdog. Before failing, it releases what
    /// holds the run, then waits for the run to end, so no child outlives the test.
    /// </summary>
    private static async Task CompletesWithinWatchdogAsync(Task run, Func<Task> release)
    {
        if (await Task.WhenAny(run, Task.Delay(Watchdog, TestContext.Current.CancellationToken)) == run)
        {
            return;
        }

        await release();
        await Task.WhenAny(run, Task.Delay(Watchdog, TestContext.Current.CancellationToken));
        Assert.Fail("The run did not end within the two-minute watchdog.");
    }
}
