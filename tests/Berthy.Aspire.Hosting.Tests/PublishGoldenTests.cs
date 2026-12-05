using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace Berthy.Aspire.Hosting.Tests;

public class PublishGoldenTests
{
    [Fact]
    public async Task ImageAndComposeApps()
    {
        using var model = TestAppModel.Create();
        model.Builder.AddContainerRegistry("registry", "registry.example.com", "acme");
        model.Builder.AddBerthyProject("shop");

        model.Builder.Configuration["Parameters:db-password"] = "test-password";
        var password = model.Builder.AddParameter("db-password", secret: true);
        var signingKey = model.Builder.AddParameter("signing-key",
            new GenerateParameterDefault { MinLength = 32, Special = false }, secret: true);
        var db = model.Builder.AddContainer("db", "postgres", "17-alpine")
            .WithVolume("db-data", "/var/lib/postgresql/data")
            .WithEndpoint(targetPort: 5432, name: "tcp", scheme: "tcp")
            .WithEnvironment("POSTGRES_PASSWORD", password);

        var dbAddress = db.GetEndpoint("tcp").Property(EndpointProperty.HostAndPort);
        var api = model.Builder.AddDockerfile("api", model.NewContextDirectory("api"))
            .WithHttpEndpoint(targetPort: 8080)
            .WithHttpProbe(ProbeType.Readiness, "/health")
            .WithEnvironment("DATABASE_URL", ReferenceExpression.Create($"postgres://app:{password}@{dbAddress}/app"))
            .WithEnvironment("SIGNING_KEY", signingKey)
            .WithArgs("--urls", "http://+:8080")
            .WaitFor(db);
        model.Builder.AddDockerfile("worker", model.NewContextDirectory("worker"))
            .WithEnvironment("API_URL", api.GetEndpoint("http"))
            .WaitFor(api);

        await model.RunAsync();

        Golden.AssertMatches(nameof(ImageAndComposeApps), model.OutputDirectory);
        BerthyCli.AssertValid(model.OutputDirectory);
    }

    [Fact]
    public async Task LeftOutValues()
    {
        using var model = TestAppModel.Create();
        model.Builder.AddContainerRegistry("registry", "registry.example.com", "acme");
        model.Builder.AddBerthyProject("shop");
        var context = model.NewContextDirectory("api");
        var api = model.Builder.AddDockerfile("api", context)
            .WithHttpEndpoint(targetPort: 8080)
            .WithHttpsEndpoint(targetPort: 8443)
            .WithBindMount(context, "/app/config")
            .WithEnvironment("my-var", "ignored")
            .WithEnvironment("BERTHY_X", "ignored");
        api.WithEnvironment("HTTPS_URL", api.GetEndpoint("https"));

        await model.RunAsync();

        Golden.AssertMatches(nameof(LeftOutValues), model.OutputDirectory);
        BerthyCli.AssertValid(model.OutputDirectory);
    }

    [Fact]
    public async Task Customized()
    {
        using var model = TestAppModel.Create();
        model.Builder.AddContainerRegistry("registry", "registry.example.com", "acme");
        model.Builder.AddBerthyProject("shop")
            .ConfigureManifest(manifest =>
            {
                manifest.MinVersion = null;
                manifest.Apps["worker"].Roles["jobs"].Health = new() { Uptime = "20s" };
                manifest.Apps["web"].Roles["web"].Health = new()
                {
                    Test = ["CMD", "wget", "-q", "-O", "/dev/null", "http://127.0.0.1/"],
                    Interval = "5s",
                    Timeout = "3s",
                    StartPeriod = "10s",
                    StartInterval = "1s",
                    Retries = 3,
                };
            })
            .WithRegistryCredential("registry.example.com", "acme", "REGISTRY_TOKEN");
        model.Builder.AddDockerfile("worker", model.NewContextDirectory("worker"))
            .PublishAsBerthyApp(role: "jobs", configure: app => app.Stateful = true);
        model.Builder.AddDockerfile("web", model.NewContextDirectory("web"))
            .WithHttpEndpoint(targetPort: 80);

        await model.RunAsync();

        Golden.AssertMatches(nameof(Customized), model.OutputDirectory);
        BerthyCli.AssertValid(model.OutputDirectory);
    }

    [Fact]
    public async Task Quoting()
    {
        using var model = TestAppModel.Create();
        model.Builder.AddContainerRegistry("registry", "registry.example.com", "acme");
        model.Builder.AddBerthyProject("shop");

        model.Builder.Configuration["Parameters:port"] = "8080";
        var port = model.Builder.AddParameter("port");
        var token = model.Builder.AddParameter("token", secret: true);

        model.Builder.AddDockerfile("api", model.NewContextDirectory("api"))
            .PublishAsBerthyApp(role: "1")
            .WithEnvironment("PORT", port)
            .WithEnvironment("FLAG", "true")
            .WithEnvironment("PRICE", "$5")
            .WithEnvironment("NOTE", "a: b")
            .WithEnvironment("HASH", "#x")
            .WithEnvironment("MIXED", ReferenceExpression.Create($"{token}$"));

        await model.RunAsync();

        Golden.AssertMatches(nameof(Quoting), model.OutputDirectory);
        BerthyCli.AssertValid(model.OutputDirectory);
    }
}
