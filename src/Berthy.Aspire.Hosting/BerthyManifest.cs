namespace Berthy.Aspire.Hosting;

// The part of the Berthy manifest that the Aspire app model can say anything about. Everything else
// (protected, replicas, hostnames, ingress, backups, alerts, probes, jobs) is per environment and lives
// in the hand-written overlays, berthy.<environment>.yml.

/// <summary>The generated base manifest, <c>berthy.yml</c>.</summary>
public sealed class BerthyManifest
{
    /// <summary>The manifest's <c>project</c> name, which prefixes service and Compose project names.</summary>
    public required string Project { get; set; }

    /// <summary>The oldest Berthy release the manifest needs, such as <c>1.0.0</c>.</summary>
    public string? MinVersion { get; set; }

    /// <summary>Credentials under <c>registries</c>, keyed by registry host.</summary>
    public SortedDictionary<string, BerthyRegistry> Registries { get; } = new(StringComparer.Ordinal);

    /// <summary>Secrets Berthy may generate, by name.</summary>
    public SortedDictionary<string, BerthySecret> Secrets { get; } = new(StringComparer.Ordinal);

    /// <summary>Image and Compose apps under <c>apps</c>, keyed by app name.</summary>
    public SortedDictionary<string, BerthyApp> Apps { get; } = new(StringComparer.Ordinal);
}

/// <summary>Credentials Berthy uses to pull private images from a registry.</summary>
public sealed class BerthyRegistry
{
    /// <summary>The registry account in <c>username</c>.</summary>
    public required string Username { get; set; }

    /// <summary>The Berthy secret named in <c>password_secret</c>, which holds the registry token.</summary>
    public required string PasswordSecret { get; set; }
}

/// <summary>A secret generation rule under <c>secrets</c>.</summary>
public sealed class BerthySecret
{
    /// <summary><c>hex</c>, <c>base64</c> or <c>alnum</c>.</summary>
    public required string Format { get; set; }

    /// <summary>The number of random bytes for <c>hex</c> and <c>base64</c> or characters for <c>alnum</c>. Writes <c>generate.bytes</c>.</summary>
    public int Bytes { get; set; } = 32;
}

/// <summary>The deployment type written to an app's <c>kind</c>.</summary>
public enum BerthyAppKind
{
    /// <summary>Berthy deploys a versioned container image.</summary>
    Image,

    /// <summary>Berthy deploys the services from a Compose file.</summary>
    Compose,
}

/// <summary>An image or Compose app in the Berthy manifest.</summary>
public sealed class BerthyApp
{
    /// <summary>How Berthy deploys this app, as specified by <c>kind</c>.</summary>
    public required BerthyAppKind Kind { get; set; }

    /// <summary>The image repository of an image app, with no tag or digest.</summary>
    public string? Image { get; set; }

    /// <summary>The Compose file of a Compose app, relative to the manifest directory.</summary>
    public string? File { get; set; }

    /// <summary>Marks a Compose app that holds persistent data as <c>stateful</c>.</summary>
    public bool Stateful { get; set; }

    /// <summary>Other Berthy apps this app depends on, by name, under <c>depends_on</c>.</summary>
    public SortedSet<string> DependsOn { get; } = new(StringComparer.Ordinal);

    /// <summary>Environment variables Berthy supplies to the app through <c>env</c>.</summary>
    public BerthyEnv Env { get; } = new();

    /// <summary>Container roles for an image app, keyed by name under <c>roles</c>.</summary>
    public SortedDictionary<string, BerthyRole> Roles { get; } = new(StringComparer.Ordinal);
}

/// <summary>The literal values, secret references and templates in an app's <c>env</c>.</summary>
public sealed class BerthyEnv
{
    /// <summary>Literal values under <c>env.plain</c>, keyed by variable name.</summary>
    public SortedDictionary<string, string> Plain { get; } = new(StringComparer.Ordinal);

    /// <summary>Variable to secret name.</summary>
    public SortedDictionary<string, string> Secret { get; } = new(StringComparer.Ordinal);

    /// <summary>Variable to template, with <c>${SECRET}</c> references.</summary>
    public SortedDictionary<string, string> Template { get; } = new(StringComparer.Ordinal);

    /// <summary>Variable names across the plain, secret and template entries.</summary>
    public IEnumerable<string> Names => Plain.Keys.Concat(Secret.Keys).Concat(Template.Keys);
}

/// <summary>A named container role in a Berthy image app.</summary>
public sealed class BerthyRole
{
    /// <summary>The container port Berthy uses for this role when <c>port</c> is set.</summary>
    public int? Port { get; set; }

    /// <summary>The container entrypoint override, written to <c>entrypoint</c>.</summary>
    public List<string>? Entrypoint { get; set; }

    /// <summary>The container command override, written to <c>command</c>.</summary>
    public List<string>? Command { get; set; }

    /// <summary>Container volume mounts Berthy applies to this role through <c>volumes</c>.</summary>
    public List<string> Volumes { get; } = [];

    /// <summary>The HTTP readiness check Berthy runs for the role when <c>readiness</c> is set.</summary>
    public BerthyReadiness? Readiness { get; set; }
}

/// <summary>The HTTP readiness check for a Berthy image role.</summary>
public sealed class BerthyReadiness
{
    /// <summary>The HTTP path Berthy probes, written to <c>readiness.path</c>.</summary>
    public required string Path { get; set; }
}
