using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Berthy.Aspire.Hosting;

/// <summary>Reads the digest a push gave an image.</summary>
internal interface IImageDigestReader
{
    Task<ImageDigest> ReadAsync(IResource resource, ImageReference image, CancellationToken cancellationToken);
}

/// <summary>
/// Runs <c>berthy deploy</c> on the manifest the publish step wrote, with the pushed digest of each image app the
/// manifest still has.
/// </summary>
/// <remarks>
/// The step graph guarantees the order: publish has written the manifest and every image app's push has finished.
/// Every check that can refuse runs before the first digest is read, and every digest is read before berthy runs.
/// </remarks>
internal sealed class BerthyDeployer(BerthyProjectResource project, PipelineStepContext context)
{
    public async Task DeployAsync()
    {
        var target = project.Deployment ?? throw new DistributedApplicationException(
            $"aspire deploy needs the Berthy environment of project {project.Name}: call WithDeployment(\"<environment>\") on AddBerthyProject(\"{project.Name}\").");
        var published = project.PublishedManifest
            ?? throw new InvalidOperationException("The deploy step ran before the publish step of the same project.");
        var directory = project.ManifestDirectory(context);
        var overlay = BerthyDeploy.OverlayFileName(target.Environment);
        if (!File.Exists(Path.Combine(directory, overlay)))
        {
            throw new DistributedApplicationException(
                $"Berthy deploys {directory} with its overlay {overlay}, and the folder has none. Run aspire deploy with -o set to the folder that holds berthy.yml and its overlays.");
        }

        var built = new List<(string, IResource, ImageReference)>();
        foreach (var resource in project.Members(context.Model).Where(BerthyNaming.IsImageApp))
        {
            built.Add((BerthyNaming.AppName(resource), resource,
                await BerthyProjectModel.RemoteImageAsync(resource, context.ExecutionContext, context.CancellationToken)
                    .ConfigureAwait(false)));
        }
        var planned = BerthyDeploy.Reconcile(published, built);

        var reader = context.Services.GetRequiredService<IImageDigestReader>();
        var versions = new List<(string, ImageDigest)>();
        foreach (var version in planned)
        {
            versions.Add((version.App,
                await reader.ReadAsync(version.Resource, version.Image, context.CancellationToken).ConfigureAwait(false)));
        }

        var code = await BerthyProcess.RunAsync(target.CliPath, BerthyDeploy.Arguments(directory, target.Environment, versions),
            line => context.ReportingStep.Log(LogLevel.Information, line),
            line => context.ReportingStep.Log(LogLevel.Warning, line),
            context.CancellationToken).ConfigureAwait(false);
        if (code != 0)
        {
            throw new DistributedApplicationException($"berthy deploy exited with code {code}.");
        }

        context.Summary.Add("Berthy deploy", $"{project.Name} to {target.Environment}");
    }
}
