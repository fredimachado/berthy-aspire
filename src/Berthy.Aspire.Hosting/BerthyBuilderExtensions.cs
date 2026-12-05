using Aspire.Hosting.ApplicationModel;
using Berthy.Aspire.Hosting;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Aspire.Hosting;

/// <summary>Adds Berthy publishing to an Aspire AppHost.</summary>
public static class BerthyBuilderExtensions
{
    /// <summary>
    /// Adds a Berthy project. <c>aspire publish</c> then writes <c>berthy.yml</c> and the Compose files of its
    /// Compose apps to the output directory.
    /// </summary>
    /// <param name="builder">The distributed application builder.</param>
    /// <param name="name">The Berthy project name, which prefixes service and Compose project names. Use up to 63 lowercase letters, digits, underscores or hyphens, starting with a letter or digit.</param>
    public static IResourceBuilder<BerthyProjectResource> AddBerthyProject(
        this IDistributedApplicationBuilder builder,
        [ResourceName] string name)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(name);

        var resource = new BerthyProjectResource(name);
        builder.Services.TryAddSingleton<IOutputFileWriter, FileOutputWriter>();

        // In run mode the project is not a resource, so the dashboard does not show it.
        return builder.ExecutionContext.IsRunMode
            ? builder.CreateResourceBuilder(resource)
            : builder.AddResource(resource);
    }

    /// <summary>
    /// Writes a registry credential to the manifest, so the agent can pull private images from that registry.
    /// </summary>
    /// <param name="builder">The Berthy project.</param>
    /// <param name="registryHost">The registry host, such as <c>ghcr.io</c>.</param>
    /// <param name="username">The registry user.</param>
    /// <param name="passwordSecret">The name of the Berthy secret that holds the registry token.</param>
    public static IResourceBuilder<BerthyProjectResource> WithRegistryCredential(
        this IResourceBuilder<BerthyProjectResource> builder,
        string registryHost,
        string username,
        string passwordSecret)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Resource.RegistryCredentials[registryHost] =
            new BerthyRegistry { Username = username, PasswordSecret = passwordSecret };
        return builder;
    }

    /// <summary>Changes the generated manifest before it is written.</summary>
    public static IResourceBuilder<BerthyProjectResource> ConfigureManifest(
        this IResourceBuilder<BerthyProjectResource> builder,
        Action<BerthyManifest> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        builder.Resource.ManifestCallbacks.Add(configure);
        return builder;
    }

    /// <summary>Changes how a resource becomes a Berthy app.</summary>
    /// <param name="builder">The resource.</param>
    /// <param name="role">The role name of an image app; default <c>web</c> with an HTTP endpoint, else <c>worker</c>.</param>
    /// <param name="configure">Changes the generated app.</param>
    public static IResourceBuilder<T> PublishAsBerthyApp<T>(
        this IResourceBuilder<T> builder,
        string? role = null,
        Action<BerthyApp>? configure = null)
        where T : IComputeResource
    {
        ArgumentNullException.ThrowIfNull(builder);

        var annotation = builder.Resource.Annotations.OfType<BerthyAppAnnotation>().LastOrDefault();
        if (annotation is null)
        {
            annotation = new BerthyAppAnnotation();
            builder.WithAnnotation(annotation);
        }

        annotation.Role = role ?? annotation.Role;
        if (configure is not null)
        {
            annotation.Callbacks.Add(configure);
        }

        return builder;
    }
}
