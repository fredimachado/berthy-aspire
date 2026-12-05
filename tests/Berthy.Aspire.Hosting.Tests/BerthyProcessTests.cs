using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Berthy.Aspire.Hosting.Tests;

/// <summary>BerthyProcess against FakeBerthy, which a mode file can make misbehave.</summary>
public sealed partial class BerthyProcessTests : IDisposable
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan DescendantExitWait = TimeSpan.FromSeconds(30);

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("berthy-aspire-process-");
    private Process? _descendant;

    private string[] Arguments => ["deploy", "-e", "dev", "--manifest-dir", _directory.FullName];

    private string CallPath => Path.Combine(_directory.FullName, "fake-berthy.json");

    // Every child has exited before the folder goes: the runner waits for FakeBerthy, and the descendant test kills
    // and waits for its descendant. That wait is bounded: on Linux .NET polls a pid that is not its child, and a killed
    // orphan that nobody reaps (a container whose PID 1 does not reap) stays a zombie and counts as running.
    public void Dispose()
    {
        var descendantGone = true;
        if (_descendant is { } descendant)
        {
            try
            {
                try
                {
                    descendant.Kill();
                }
                catch (InvalidOperationException) when (descendant.HasExited)
                {
                    // It ended on its own.
                }

                descendantGone = descendant.WaitForExit(DescendantExitWait);
            }
            finally
            {
                descendant.Dispose();
            }
        }

        try
        {
            _directory.Delete(recursive: true);
        }
        catch (Exception exception) when (!descendantGone && exception is IOException or UnauthorizedAccessException)
        {
            // The descendant was killed but not seen to exit, so it may still hold the folder. Leave it rather than
            // fail a test whose result is already decided.
        }
    }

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

    [Fact]
    public async Task Cancelling_while_a_descendant_holds_stdout_ends_the_run_at_once()
    {
        File.WriteAllText(Path.Combine(_directory.FullName, "fake-berthy-mode"), "descendant");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var launched = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Process? launcher = null;

        var run = BerthyProcess.RunAsync(DeployStepTests.FakeBerthyPath, Arguments, line =>
        {
            if (DescendantLine().Match(line) is not { Success: true } match)
            {
                return;
            }

            try
            {
                _descendant = Process.GetProcessById(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture));
                launcher = TryGetProcess(int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
                launched.TrySetResult(0);
            }
            catch (Exception exception)
            {
                launched.TrySetException(exception);
            }
        }, _ => { }, stop.Token);

        await launched.Task.WaitAsync(Watchdog, TestContext.Current.CancellationToken);
        if (launcher is not null)
        {
            using (launcher)
            {
                await launcher.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(Watchdog, TestContext.Current.CancellationToken);
            }
        }

        // The launcher has exited and the descendant still writes to its stdout: the runner is draining.
        Assert.False(run.IsCompleted);
        await stop.CancelAsync();

        await CompletesWithinWatchdogAsync(run, KillDescendantAsync);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        Task KillDescendantAsync()
        {
            _descendant?.Kill();
            return Task.CompletedTask;
        }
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

    private static Process? TryGetProcess(int id)
    {
        try
        {
            return Process.GetProcessById(id);
        }
        catch (ArgumentException)
        {
            return null; // It has already exited.
        }
    }

    [GeneratedRegex(@"^fake berthy: descendant (\d+) launcher (\d+)$")]
    private static partial Regex DescendantLine();
}
