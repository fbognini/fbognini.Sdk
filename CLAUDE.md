# fbognini.Sdk

Shared conventions live in the `vendor/conventions` submodule. Run `git submodule update --init` after cloning, or `git clone --recurse-submodules`.

@vendor/conventions/rules/comments.md
@vendor/conventions/rules/csharp.md
@vendor/conventions/rules/git.md
@vendor/conventions/rules/testing.md

## Solution layout

| Project | Role |
| --- | --- |
| `src/fbognini.Sdk` | `BaseApiService`, the base class of a typed SDK, split in partial files: `BaseRestApiService` returns the raw `HttpResponseMessage`, `BaseRestManagedApiService` wraps it in a `ManagedApiResult`, `BasePrivateApiService` holds the shared plumbing. `HttpClientBuilderExtensions` wires the handlers under `Handlers/` (`AddLogging`, `ThrowApiExceptionIfNotSuccess`, `AddAuthenticationPolicy`). `Utils/QueryStringBuilderFromJson` turns an object into a query string through its JSON shape. |
| `src/fbognini.Sdk.AspNetCore` | `AddHttpContextAuthenticationPolicy`, which resolves the current user from the `HttpContext`. |
| `examples/JsonPlaceholder.Sdk`, `examples/JsonPlaceholder.Client` | A sample SDK over jsonplaceholder.typicode.com and a web host that consumes it, with Serilog and correlation ids. |
| `tests/fbognini.Sdk.Tests` | xUnit suite, run on every target framework. |

Shared build settings live in `Directory.Build.props`: target frameworks `net8.0;net10.0`, nullable, `TreatWarningsAsErrors`, package metadata and `ExtensionsVersion`, the `Microsoft.Extensions.*` version matched to each target framework. A project file only declares what is specific to it.

Both packages ship on nuget.org, so a change to a public signature, or to a default that consumers rely on, is a breaking change and needs a major version.

## Commands

```bash
dotnet build -c Release
dotnet test -c Release
dotnet pack -c Release -o ./artifacts
```

## Versioning and release

`fbognini.Sdk` and `fbognini.Sdk.AspNetCore` move in lockstep: one version, one `v*` tag.

The tag is the single source of truth for a published version. Pushing `v4.1.0` runs `.github/workflows/publish.yml`, which builds, tests and packs with the version taken from the tag and pushes both packages to nuget.org through trusted publishing. `VersionPrefix` in `Directory.Build.props` only serves local builds, and is bumped in the same commit the tag points to.

Releases go through the `/release` skill. Never push a tag outside of it.

## Logging

`LoggingHandler` can write urls, headers and bodies, which may carry secrets or personal data. A change to what it logs by default is a breaking change for consumers' compliance, not only for their code: keep `LoggingHandlerOptions` defaults stable and document any new level in the README.
