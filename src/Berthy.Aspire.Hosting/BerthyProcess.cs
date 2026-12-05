using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Aspire.Hosting;

namespace Berthy.Aspire.Hosting;

/// <summary>The one place that starts a CLI: berthy for a deploy, docker or podman for a digest.</summary>
/// <remarks>
/// The child inherits the AppHost's environment, which is how berthy finds its config and token. Arguments go through
/// ArgumentList, so no shell quoting applies. Standard input is closed at once: nothing can prompt.
/// </remarks>
internal static class BerthyProcess
{
    /// <summary>Runs berthy and hands each output line to its sink; returns the exit code.</summary>
    public static Task<int> RunAsync(string path, IReadOnlyList<string> arguments, Action<string> stdout, Action<string> stderr,
        CancellationToken cancellationToken) =>
        RunCoreAsync(path, arguments, $"Could not start {path}: install the Berthy CLI, or pass its path to WithDeployment.",
            stdout, stderr, cancellationToken);

    /// <summary>Runs a CLI and returns its exit code and standard output; standard error is discarded.</summary>
    public static async Task<(int Code, string Stdout)> RunForOutputAsync(string path, IReadOnlyList<string> arguments,
        string startFailure, CancellationToken cancellationToken)
    {
        var output = new StringBuilder();
        var code = await RunCoreAsync(path, arguments, startFailure, line => output.AppendLine(line), _ => { }, cancellationToken)
            .ConfigureAwait(false);
        return (code, output.ToString());
    }

    private static async Task<int> RunCoreAsync(string path, IReadOnlyList<string> arguments, string startFailure,
        Action<string> stdout, Action<string> stderr, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            throw new DistributedApplicationException(startFailure, ex);
        }

        process.StandardInput.Close();

        // The two streams are read concurrently; the sinks are called one at a time.
        var sinkLock = new Lock();
        var readStdout = PumpAsync(process.StandardOutput, stdout, sinkLock);
        var readStderr = PumpAsync(process.StandardError, stderr, sinkLock);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
                // It exited between the cancellation and the kill.
            }

            // Wait for the exit, so no caller deletes a folder the child still uses.
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            await Task.WhenAll(readStdout, readStderr).ConfigureAwait(false);
            throw;
        }

        await Task.WhenAll(readStdout, readStderr).ConfigureAwait(false);
        return process.ExitCode;
    }

    private static async Task PumpAsync(StreamReader reader, Action<string> sink, Lock sinkLock)
    {
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            lock (sinkLock)
            {
                sink(line);
            }
        }
    }
}
