using System.Runtime.ExceptionServices;
using Aspire.Hosting;
using Aspire.Hosting.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Berthy.Aspire.Hosting.Tests;

/// <summary>
/// Runs the selected publish step through DistributedApplication.RunAsync so BeforeStartEvent assigns
/// container registries. On Aspire 17, RunAsync can return normally after a step failure. The pipeline
/// background service's ExecuteTask faults with a DistributedApplicationException whose InnerException
/// is the original step failure. ASPIRE_HOME must be set before the builder loads deployment state.
/// </summary>
internal sealed class TestAppModel : IDisposable
{
    public IDistributedApplicationBuilder Builder { get; }
    public string OutputDirectory { get; }
    public string AspireHome { get; }
    internal string RootDirectory { get; }

    private TestAppModel(string rootDirectory, string step, string? outputDirectory)
    {
        RootDirectory = rootDirectory;
        OutputDirectory = outputDirectory is null
            ? Path.Combine(rootDirectory, "output")
            : Path.GetFullPath(outputDirectory);
        AspireHome = Path.Combine(rootDirectory, "aspire-home");

        Builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
        {
            Args =
            [
                "--operation", "publish", "--step", step, "--output-path", OutputDirectory,
                "--ASPIRE_HOME", AspireHome, "--contentRoot", rootDirectory, "--environment", "Production",
                "--ASPIRE_SECRETS_FILE", Path.Combine(rootDirectory, "no-secrets.json")
            ],
            AssemblyName = typeof(TestAppModel).Assembly.GetName().Name,
            ProjectDirectory = rootDirectory,
            DisableDashboard = true,
            TrustDeveloperCertificate = false
        });
        Builder.Services.AddSingleton<IDeploymentStateManager, InMemoryDeploymentStateManager>();
    }

    public static TestAppModel Create(string step = "publish", string? outputDirectory = null)
    {
        var root = Directory.CreateTempSubdirectory("berthy-aspire-");
        try
        {
            return new TestAppModel(root.FullName, step, outputDirectory);
        }
        catch
        {
            root.Delete(recursive: true);
            throw;
        }
    }

    public string NewContextDirectory(string name)
    {
        var context = Directory.CreateDirectory(Path.Combine(RootDirectory, "contexts", name));
        File.WriteAllText(Path.Combine(context.FullName, "Dockerfile"), "FROM scratch\n");
        return context.FullName;
    }

    public async Task RunAsync()
    {
        await using var app = Builder.Build();
        var pipeline = app.Services.GetServices<IHostedService>().OfType<BackgroundService>()
            .Single(service => service.GetType().FullName == "Aspire.Hosting.Publishing.PipelineExecutor");

        await app.RunAsync(TestContext.Current.CancellationToken);
        try
        {
            await (pipeline.ExecuteTask ?? throw new InvalidOperationException("Aspire did not start the publish pipeline."));
        }
        catch (DistributedApplicationException exception) when (exception.InnerException is { } failure)
        {
            ExceptionDispatchInfo.Throw(failure);
        }
    }

    public void Dispose() => Directory.Delete(RootDirectory, recursive: true);
}
