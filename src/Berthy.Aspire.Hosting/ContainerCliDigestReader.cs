using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Publishing;

namespace Berthy.Aspire.Hosting;

/// <summary>Reads a pushed image's digest from the RepoDigests the container runtime recorded for it.</summary>
/// <remarks>
/// RepoDigests holds the digest of the local image, which is the pushed digest for an image Aspire built in this run.
/// For a pulled multi-platform image whose content is only partly local, docker push sends a new single-platform
/// manifest and RepoDigests keeps the old index digest: berthy then fails to pull it, never deploying another image.
/// </remarks>
internal sealed class ContainerCliDigestReader(IContainerRuntimeResolver runtimes) : IImageDigestReader
{
    public async Task<ImageDigest> ReadAsync(IResource resource, ImageReference image, CancellationToken cancellationToken)
    {
        var runtime = await runtimes.ResolveAsync(cancellationToken).ConfigureAwait(false);
        // The names Aspire's Docker and Podman runtimes report.
        var cli = runtime.Name switch
        {
            "Docker" => "docker",
            "Podman" => "podman",
            _ => throw new DistributedApplicationException(
                $"Berthy reads the digest of a pushed image with docker or podman, and Aspire uses {runtime.Name}."),
        };

        var (code, stdout) = await BerthyProcess.RunForOutputAsync(cli,
            ["image", "inspect", "--format", "{{json .RepoDigests}}", image.Full],
            $"Could not read the pushed digest of {resource.Name}: could not start {cli}.", cancellationToken).ConfigureAwait(false);
        if (code != 0)
        {
            throw new DistributedApplicationException(
                $"Could not read the pushed digest of {resource.Name}: {cli} image inspect exited with code {code}.");
        }

        return BerthyDeploy.SelectRepoDigest(stdout, image.Repository, resource.Name);
    }
}
