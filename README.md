# Berthy.Aspire.Hosting (spike)

Publishes an Aspire app model as a Berthy manifest. `aspire publish` writes `berthy.yml` and one Compose file
per Compose app; Berthy deploys them. This is a working spike against Aspire 17.0 and Berthy 1.0.0: it has no
tests yet, and no deploy step.

## Use

```csharp
#pragma warning disable ASPIRECOMPUTE003 // AddContainerRegistry is experimental in Aspire 17
builder.AddContainerRegistry("ghcr", "ghcr.io", "fredimachado");   // where CI pushes the built images
builder.AddBerthyProject("productdetails")                           // the Berthy project name
    .WithRegistryCredential("ghcr.io", "fredimachado", "GHCR_TOKEN");
```

```text
aspire publish -o .berthy
```

The Berthy CLI finds `.berthy/berthy.yml` from the repository root. Commit the generated files, and write
`berthy.<environment>.yml` overlays by hand next to them.

## Check the committed manifest in CI

Opt into Aspire's experimental output diffing so CI fails when the AppHost changed but nobody published again:

```csharp
#pragma warning disable ASPIREPIPELINES005 // output diffing is experimental in Aspire 17
builder.WithOutputDiffing();          // adds the step publish-and-diff
#pragma warning restore ASPIREPIPELINES005
```

```text
aspire do publish-and-diff -o .berthy --non-interactive
```

The check regenerates into the folder, then compares the result against the folder as it was before the run, so CI
checks the committed copy. It needs the same parameters as publish. When a file it compares differs it exits non-zero
and lists the `Added:`, `Changed:` or `Removed:` paths, for example:

```text
Pipeline output changed:
  Changed: berthy.yml
```

In a Git work tree it compares the tracked files and the untracked files Git does not ignore, using Git's canonical
hashes so CRLF checkouts do not show false drift. Every generated file must be committed, not ignored.

## How the app model maps

Aspire owns the topology (what runs, how it connects). The overlays own everything that differs per environment.

| Aspire | Berthy |
| --- | --- |
| `AddBerthyProject("x")` | `project: x`, one manifest |
| A resource Aspire builds (project, Dockerfile, `PublishAsStaticWebsite`) | `kind: image` app; `image` is the registry repository with no tag; one role, `web` with an HTTP endpoint, else `worker` |
| A resource Aspire pulls (`AddMongoDB`, `AddRabbitMQ`, `AddContainer`) | `kind: compose` app with a generated `compose/<app>.yml`; `stateful: true` when it mounts a volume |
| Secret parameter | Berthy secret, `UPPER_SNAKE` of the parameter name |
| Generated secret parameter (`GenerateParameterDefault`) | `secrets.<NAME>.generate: {format: alnum}`, so `berthy setup` can create it |
| Non-secret parameter | its value, read at publish time, in `env.plain` |
| A value that is exactly one secret | `env.secret` entry (`VAR: SECRET` when the names differ) |
| A value built from secrets (connection strings) | `env.template` with `${SECRET}` |
| Endpoint reference | `scheme://host:port` on the environment network: `app-role` for an image role, the app name for a Compose service |
| `WaitFor` | `depends_on` |
| Named volume | role `volumes`, or a Compose volume; the AppHost-path hash Aspire puts in volume names is dropped so the name never changes |
| `WithHttpProbe(ProbeType.Readiness, path)` | role `readiness.path` |
| Command-line args, container entrypoint | role `command` / `entrypoint`, or the Compose service's |

Left out, with a warning: bind mounts (Berthy mounts named volumes only), variables whose names Berthy refuses,
references to https endpoints (nothing on the network serves TLS).

Never generated: `protected`, `replicas`, `resources`, `hostnames`, `ingress`, `backups`, `destinations`,
`alerts`, `probes`, `jobs`, `migrations`, `hooks`. They go in the overlays, or through `ConfigureManifest` and
`PublishAsBerthyApp(configure: ...)` when every environment shares them.

## Workflow

1. A developer changes the AppHost, runs `aspire publish -o .berthy`, and commits the result. The diff of
   `berthy.yml` is reviewed like code.
2. CI builds and pushes the images (`aspire do push`, with a tag set through `WithRemoteImageTag`).
3. CI deploys with `berthy deploy -e prod --version <app>=sha256:... ...`, one `--version` per image app.

## Open questions and gaps

In this package:

- A deploy step, so `aspire deploy` builds, pushes and runs `berthy deploy` with each image's digest.
- A check that the committed manifest matches the app model, for CI.
- Stale Compose files are not removed when an app goes away.
- Tests: golden manifests from small app models, each checked with `berthy config validate`.

In Berthy (found with ProductDetails):

- Variable names: Aspire's service discovery variables carry resource names with hyphens
  (`services__productdetails-api__http__0`). Berthy refuses `-` in a variable name, so the package leaves them out.
- One-shot tasks: `productdetails-dbmigration` runs and exits. An image app's role must keep running, so it does
  not fit an image app.
- Optional secrets: an `AsOptional()` secret parameter (`admin-password`) must still be set before Berthy deploys.
- Deploying every app: with several image apps, `berthy deploy` needs one `--version app=...` per app.
