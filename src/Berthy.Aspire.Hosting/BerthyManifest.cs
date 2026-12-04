namespace Berthy.Aspire.Hosting;

// The part of the Berthy manifest that the Aspire app model can say anything about. Everything else
// (protected, replicas, hostnames, ingress, backups, alerts, probes, jobs) is per environment and lives
// in the hand-written overlays, berthy.<environment>.yml.

/// <summary>The generated base manifest, <c>berthy.yml</c>.</summary>
public sealed class BerthyManifest
{
    public required string Project { get; set; }

    /// <summary>The oldest Berthy release the manifest needs, such as <c>1.0.0</c>.</summary>
    public string? MinVersion { get; set; }

    public SortedDictionary<string, BerthyRegistry> Registries { get; } = new(StringComparer.Ordinal);

    /// <summary>Secrets Berthy may generate, by name.</summary>
    public SortedDictionary<string, BerthySecret> Secrets { get; } = new(StringComparer.Ordinal);

    public SortedDictionary<string, BerthyApp> Apps { get; } = new(StringComparer.Ordinal);
}

public sealed class BerthyRegistry
{
    public required string Username { get; set; }
    public required string PasswordSecret { get; set; }
}

public sealed class BerthySecret
{
    /// <summary><c>hex</c>, <c>base64</c> or <c>alnum</c>.</summary>
    public required string Format { get; set; }
    public int Bytes { get; set; } = 32;
}

public enum BerthyAppKind
{
    Image,
    Compose,
}

public sealed class BerthyApp
{
    public required BerthyAppKind Kind { get; set; }

    /// <summary>The image repository of an image app, with no tag or digest.</summary>
    public string? Image { get; set; }

    /// <summary>The Compose file of a Compose app, relative to the manifest directory.</summary>
    public string? File { get; set; }

    public bool Stateful { get; set; }

    public SortedSet<string> DependsOn { get; } = new(StringComparer.Ordinal);

    public BerthyEnv Env { get; } = new();

    public SortedDictionary<string, BerthyRole> Roles { get; } = new(StringComparer.Ordinal);
}

public sealed class BerthyEnv
{
    public SortedDictionary<string, string> Plain { get; } = new(StringComparer.Ordinal);

    /// <summary>Variable to secret name.</summary>
    public SortedDictionary<string, string> Secret { get; } = new(StringComparer.Ordinal);

    /// <summary>Variable to template, with <c>${SECRET}</c> references.</summary>
    public SortedDictionary<string, string> Template { get; } = new(StringComparer.Ordinal);

    public IEnumerable<string> Names => Plain.Keys.Concat(Secret.Keys).Concat(Template.Keys);
}

public sealed class BerthyRole
{
    public int? Port { get; set; }
    public List<string>? Entrypoint { get; set; }
    public List<string>? Command { get; set; }
    public List<string> Volumes { get; } = [];
    public BerthyReadiness? Readiness { get; set; }
}

public sealed class BerthyReadiness
{
    public required string Path { get; set; }
}
