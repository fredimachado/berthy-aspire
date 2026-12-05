using System.Runtime.CompilerServices;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Pipelines;
using Aspire.Hosting.Publishing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Berthy.Aspire.Hosting.Tests;

/// <summary>
/// <c>aspire deploy</c> runs the deploy step through the real pipeline, with Aspire's image manager, the container
/// runtime and the digest reader replaced, and FakeBerthy in place of the berthy CLI.
/// </summary>
public sealed class DeployStepTests : IDisposable
{
    internal static readonly string FakeBerthyPath =
        Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "FakeBerthy.exe" : "FakeBerthy");

    private readonly List<TestAppModel> _models = [];

    // Children inherit the AppHost's environment, so the test process carries the isolation every berthy process
    // must have: a config file that does not exist, no OS credential store, and no BERTHY_ENV.
    [ModuleInitializer]
    internal static void IsolateBerthy()
    {
        Environment.SetEnvironmentVariable("BERTHY_CONFIG", NoConfigPath);
        Environment.SetEnvironmentVariable("BERTHY_TOKEN_STORE", "none");
        Environment.SetEnvironmentVariable("BERTHY_ENV", null);
    }

    private static readonly string NoConfigPath =
        Path.Combine(Path.GetTempPath(), $"berthy-aspire-no-config-{Guid.NewGuid():N}.json");

    // TestAppModel deletes its folder; every child process has exited by then, because the run waits for berthy.
    public void Dispose()
    {
        foreach (var model in _models)
        {
            model.Dispose();
        }
    }

    // ---- The berthy call ----------------------------------------------------------------------------------------

    [Fact]
    public async Task Deploy_runs_berthy_with_each_image_apps_pushed_digest()
    {
        var shop = Shop();

        await RunWithWatchdogAsync(shop.Model);

        var call = ReadCall(shop.Model);
        Assert.Equal(
            ["deploy", "-e", "dev", "--manifest-dir", shop.Model.OutputDirectory,
                "--version", $"api={FakeDigestReader.DigestOf("api")}",
                "--version", $"web={FakeDigestReader.DigestOf("web")}",
                "--version", $"worker={FakeDigestReader.DigestOf("worker")}"],
            call.Args);
        Assert.True(call.ManifestExisted);
        Assert.Equal(["api", "web", "worker"], shop.Images.Pushes.Select(push => push.Resource).Order(StringComparer.Ordinal));
        Assert.Empty(shop.Runtime.Refused);

        var pushedApi = Assert.Single(shop.Images.Pushes, push => push.Resource == "api").Image;
        Assert.StartsWith("registry.example.com/acme/api:", pushedApi, StringComparison.Ordinal);
        Assert.Equal(pushedApi, Assert.Single(shop.Reader.Requests, request => request.Resource == "api").Image);
    }

    [Fact]
    public async Task The_berthy_child_inherits_the_isolated_environment()
    {
        var shop = Shop();

        await RunWithWatchdogAsync(shop.Model);

        var call = ReadCall(shop.Model);
        Assert.Equal(NoConfigPath, call.BerthyConfig);
        Assert.False(File.Exists(call.BerthyConfig));
        Assert.Equal("none", call.TokenStore);
        Assert.False(call.BerthyEnvSet);
    }

    [Fact]
    public async Task The_deploy_step_waits_for_every_push_and_the_publish_step()
    {
        var shop = Shop(step: "publish");
        IReadOnlyList<PipelineStep> graph = [];
        shop.Model.Builder.Pipeline.AddPipelineConfiguration(context =>
        {
            graph = context.Steps.ToArray();
            return Task.CompletedTask;
        });

        await RunWithWatchdogAsync(shop.Model);

        Assert.All(["push-web", "push-api", "push-worker", "publish-shop", WellKnownPipelineSteps.DeployPrereq],
            step => Assert.True(Reaches("berthy-deploy-shop", step), $"berthy-deploy-shop does not wait for {step}."));
        Assert.True(Reaches("build-web", WellKnownPipelineSteps.DeployPrereq));
        Assert.True(Reaches(WellKnownPipelineSteps.Deploy, "berthy-deploy-shop"));

        bool Reaches(string from, string target)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            bool Visit(string name) => name == target || (visited.Add(name) &&
                graph.Single(step => step.Name == name).DependsOnSteps.Any(Visit));
            return Visit(from);
        }
    }

    [Fact]
    public async Task An_image_app_a_manifest_callback_removed_gets_no_version()
    {
        var shop = Shop(project => project.ConfigureManifest(manifest => Assert.True(manifest.Apps.Remove("worker"))));

        await RunWithWatchdogAsync(shop.Model);

        Assert.DoesNotContain(ReadCall(shop.Model).Args, argument => argument.StartsWith("worker=", StringComparison.Ordinal));
        Assert.DoesNotContain(shop.Reader.Requests, request => request.Resource == "worker");
    }

    // ---- Refusals before berthy runs ----------------------------------------------------------------------------

    [Fact]
    public async Task An_image_app_whose_manifest_image_was_changed_stops_the_deploy()
    {
        var shop = Shop(configureApi: api => api.PublishAsBerthyApp(configure: app => app.Image = "registry.example.com/other/api"));

        var failure = await Assert.ThrowsAsync<DistributedApplicationException>(() => RunWithWatchdogAsync(shop.Model));

        Assert.Equal(
            "The manifest gives app api the image registry.example.com/other/api, and Aspire pushed it to registry.example.com/acme/api: berthy would deploy a digest from another repository. Change the image in the manifest callback, or the registry in the app model.",
            failure.Message);
        Assert.False(File.Exists(CallPath(shop.Model)));
        Assert.Empty(shop.Reader.Requests);
    }

    [Fact]
    public async Task Two_image_apps_that_push_one_reference_stop_the_deploy_before_any_digest_read()
    {
        var shop = Shop(configureApi: api => api.WithRemoteImageName("shared"), configureWeb: web => web.WithRemoteImageName("shared"));

        var failure = await Assert.ThrowsAsync<DistributedApplicationException>(() => RunWithWatchdogAsync(shop.Model));

        Assert.Equal(
            "Apps api and web both push registry.example.com/acme/shared:latest: berthy would deploy one digest for both images. Give each app its own repository or tag in the app model.",
            failure.Message);
        Assert.Empty(shop.Reader.Requests);
        Assert.False(File.Exists(CallPath(shop.Model)));
    }

    [Fact]
    public async Task Deploy_without_WithDeployment_fails_and_names_the_call()
    {
        var shop = Shop(withDeployment: false);

        var failure = await Assert.ThrowsAsync<DistributedApplicationException>(() => RunWithWatchdogAsync(shop.Model));

        Assert.Equal(
            "aspire deploy needs the Berthy environment of project shop: call WithDeployment(\"<environment>\") on AddBerthyProject(\"shop\").",
            failure.Message);
        Assert.False(File.Exists(CallPath(shop.Model)));
    }

    [Fact]
    public async Task Deploy_without_the_overlay_fails_before_berthy_runs()
    {
        var shop = Shop(writeOverlay: false);

        var failure = await Assert.ThrowsAsync<DistributedApplicationException>(() => RunWithWatchdogAsync(shop.Model));

        Assert.Equal(
            $"Berthy deploys {shop.Model.OutputDirectory} with its overlay berthy.dev.yml, and the folder has none. Run aspire deploy with -o set to the folder that holds berthy.yml and its overlays.",
            failure.Message);
        Assert.False(File.Exists(CallPath(shop.Model)));
    }

    [Fact]
    public async Task A_digest_that_cannot_be_read_stops_the_deploy_before_berthy_runs()
    {
        var shop = Shop(failDigestFor: "web");

        var failure = await Assert.ThrowsAsync<DistributedApplicationException>(() => RunWithWatchdogAsync(shop.Model));

        Assert.Equal(FakeDigestReader.FailureMessage, failure.Message);
        Assert.False(File.Exists(CallPath(shop.Model)));
    }

    // ---- berthy's outcome ---------------------------------------------------------------------------------------

    [Fact]
    public async Task A_failing_berthy_fails_the_deploy()
    {
        var shop = Shop();
        File.WriteAllText(Path.Combine(shop.Model.OutputDirectory, "fake-berthy-exit"), "3");

        var failure = await Assert.ThrowsAsync<DistributedApplicationException>(() => RunWithWatchdogAsync(shop.Model));

        Assert.Equal("berthy deploy exited with code 3.", failure.Message);
        Assert.True(File.Exists(CallPath(shop.Model)));
    }

    [Fact]
    public async Task A_missing_berthy_fails_with_install_guidance()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"berthy-aspire-missing-{Guid.NewGuid():N}", "berthy");
        var shop = Shop(berthyPath: missing);

        var failure = await Assert.ThrowsAsync<DistributedApplicationException>(() => RunWithWatchdogAsync(shop.Model));

        Assert.Equal($"Could not start {missing}: install the Berthy CLI, or pass its path to WithDeployment.", failure.Message);
    }

    [Fact]
    public async Task Berthy_stdout_reaches_the_step_log_as_information_and_stderr_as_warning()
    {
        var shop = Shop();
        var stepLog = RecordingActivityReporter.Install(shop.Model.Builder.Services);

        await RunWithWatchdogAsync(shop.Model);

        var markers = stepLog.Where(entry => entry.Step == "berthy-deploy-shop" && entry.Message.StartsWith("fake berthy:", StringComparison.Ordinal))
            .Select(entry => (entry.Level, entry.Message))
            .Order()
            .ToArray();
        Assert.Equal([(LogLevel.Information, "fake berthy: deploy recorded"), (LogLevel.Warning, "fake berthy: stderr marker")], markers);
    }

    // ---- Publish ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Publish_never_runs_berthy()
    {
        var shop = Shop(step: "publish");

        await RunWithWatchdogAsync(shop.Model);

        Assert.True(File.Exists(Path.Combine(shop.Model.OutputDirectory, "berthy.yml")));
        Assert.False(File.Exists(CallPath(shop.Model)));
        Assert.Empty(shop.Images.Pushes);
    }

    [Fact]
    public async Task Publish_works_without_WithDeployment()
    {
        var shop = Shop(step: "publish", withDeployment: false);

        await RunWithWatchdogAsync(shop.Model);

        Assert.True(File.Exists(Path.Combine(shop.Model.OutputDirectory, "berthy.yml")));
    }

    // ---- The digest reader --------------------------------------------------------------------------------------

    [Fact]
    public async Task The_digest_reader_refuses_a_runtime_other_than_docker_or_podman()
    {
        var reader = new ContainerCliDigestReader(new FakeContainerRuntime("Nerdctl"));

        var failure = await Assert.ThrowsAsync<DistributedApplicationException>(() => reader.ReadAsync(
            new ContainerResource("api"), new ImageReference("registry.example.com/acme/api", "v1"),
            TestContext.Current.CancellationToken));

        Assert.Equal("Berthy reads the digest of a pushed image with docker or podman, and Aspire uses Nerdctl.", failure.Message);
    }

    // ---- Fixture ------------------------------------------------------------------------------------------------

    private sealed record ShopModel(
        TestAppModel Model, RecordingImageManager Images, FakeContainerRuntime Runtime, FakeDigestReader Reader);

    private sealed record FakeBerthyCall(string[] Args, bool ManifestExisted, string? BerthyConfig, string? TokenStore, bool BerthyEnvSet);

    /// <summary>
    /// Project <c>shop</c> with image apps <c>api</c>, <c>web</c> and <c>worker</c>, a Compose app <c>db</c>, a registry,
    /// and a hand-written <c>berthy.dev.yml</c>.
    /// </summary>
    private ShopModel Shop(
        Action<IResourceBuilder<BerthyProjectResource>>? configureProject = null,
        Action<IResourceBuilder<ContainerResource>>? configureApi = null,
        Action<IResourceBuilder<ContainerResource>>? configureWeb = null,
        string step = "deploy",
        bool withDeployment = true,
        bool writeOverlay = true,
        string? berthyPath = null,
        string? failDigestFor = null)
    {
        var model = TestAppModel.Create(step);
        _models.Add(model);
        var builder = model.Builder;

        var images = new RecordingImageManager();
        var runtime = new FakeContainerRuntime();
        var reader = new FakeDigestReader(images, failDigestFor);
        builder.Services.AddSingleton<IResourceContainerImageManager>(images);
        builder.Services.AddSingleton<IContainerRuntimeResolver>(runtime);
        builder.Services.AddSingleton<IContainerRuntime>(runtime);

        builder.AddContainerRegistry("registry", "registry.example.com", "acme");
        var project = builder.AddBerthyProject("shop");
        builder.Services.AddSingleton<IImageDigestReader>(reader);
        if (withDeployment)
        {
            project.WithDeployment("dev", berthyPath ?? FakeBerthyPath);
        }
        configureProject?.Invoke(project);

        var api = builder.AddDockerfile("api", model.NewContextDirectory("api")).WithHttpEndpoint(targetPort: 8080);
        configureApi?.Invoke(api);
        var web = builder.AddDockerfile("web", model.NewContextDirectory("web")).WithHttpEndpoint(targetPort: 80);
        configureWeb?.Invoke(web);
        builder.AddDockerfile("worker", model.NewContextDirectory("worker"));
        builder.AddContainer("db", "postgres", "17-alpine").WithEndpoint(targetPort: 5432, name: "tcp", scheme: "tcp");

        Directory.CreateDirectory(model.OutputDirectory);
        if (writeOverlay)
        {
            File.WriteAllText(Path.Combine(model.OutputDirectory, "berthy.dev.yml"), "apps: {}\n");
        }

        return new ShopModel(model, images, runtime, reader);
    }

    private static string CallPath(TestAppModel model) => Path.Combine(model.OutputDirectory, "fake-berthy.json");

    private static FakeBerthyCall ReadCall(TestAppModel model) =>
        JsonSerializer.Deserialize<FakeBerthyCall>(File.ReadAllText(CallPath(model)), JsonSerializerOptions.Web)
        ?? throw new InvalidOperationException("fake-berthy.json is empty.");

    // A failure-only watchdog: cancelling the run stops the pipeline, which kills berthy and waits for it to exit.
    private static async Task RunWithWatchdogAsync(TestAppModel model)
    {
        using var watchdog = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        watchdog.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            await model.RunCancellableAsync(watchdog.Token);
        }
        catch (Exception) when (watchdog.IsCancellationRequested && !TestContext.Current.CancellationToken.IsCancellationRequested)
        {
            Assert.Fail("The pipeline run exceeded the two-minute watchdog.");
        }

        Assert.False(watchdog.IsCancellationRequested && !TestContext.Current.CancellationToken.IsCancellationRequested,
            "The pipeline run exceeded the two-minute watchdog.");
    }
}
