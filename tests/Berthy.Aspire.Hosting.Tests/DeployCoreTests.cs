using Aspire.Hosting;

namespace Berthy.Aspire.Hosting.Tests;

public class DeployCoreTests
{
    [Fact]
    public async Task Publish_hands_its_final_manifest_to_the_project()
    {
        using var model = TestAppModel.Create();
        model.Builder.AddContainerRegistry("registry", "registry.example.com", "acme");
        var project = model.Builder.AddBerthyProject("shop");
        project.ConfigureManifest(manifest =>
        {
            Assert.Null(project.Resource.PublishedManifest);
            Assert.True(manifest.Apps.Remove("worker"));
        });
        model.Builder.AddDockerfile("api", model.NewContextDirectory("api"));
        model.Builder.AddDockerfile("worker", model.NewContextDirectory("worker"));

        Assert.Null(project.Resource.PublishedManifest);

        await model.RunAsync();

        Assert.Equal(["api"], Assert.IsType<BerthyManifest>(project.Resource.PublishedManifest).Apps.Keys);
    }

    [Fact]
    public async Task Remote_image_keeps_the_registry_repository_and_tag()
    {
        using var model = TestAppModel.Create();
        var registry = model.Builder.AddContainerRegistry("registry", "registry.example.com", "acme");
        var api = model.Builder.AddDockerfile("api", model.NewContextDirectory("api"))
            .WithContainerRegistry(registry);
        await using var app = model.Builder.Build();

        var image = await BerthyProjectModel.RemoteImageAsync(api.Resource, model.Builder.ExecutionContext,
            TestContext.Current.CancellationToken);

        Assert.Equal("registry.example.com/acme/api", image.Repository);
        Assert.Equal("latest", image.Tag);
        Assert.Equal("registry.example.com/acme/api:latest", image.Full);
    }

    [Fact]
    public async Task Remote_image_requires_a_registry()
    {
        using var model = TestAppModel.Create();
        var api = model.Builder.AddDockerfile("api", model.NewContextDirectory("api"));
        await using var app = model.Builder.Build();

        var failure = await Assert.ThrowsAsync<DistributedApplicationException>(() =>
            BerthyProjectModel.RemoteImageAsync(api.Resource, model.Builder.ExecutionContext, TestContext.Current.CancellationToken));

        Assert.Equal("Berthy pulls the image of api from a registry, and the app model names none: add one with AddContainerRegistry.",
            failure.Message);
    }
}
