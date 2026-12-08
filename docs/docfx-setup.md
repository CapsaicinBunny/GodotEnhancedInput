# Build the documentation

Run these commands from the repository root with the .NET 10 SDK installed:

```shell
dotnet tool restore
dotnet build GodotEnhancedInput.csproj --configuration Debug --output docs/obj/api-input -p:GenerateDocumentationFile=true -p:NoWarn=1591
dotnet docfx metadata docs/docfx.json
node docs/group-api.mjs
dotnet docfx build docs/docfx.json
node docs/version-site.mjs preview
dotnet docfx serve docs/_site
```

Open http://localhost:8080 to preview the generated site. Rebuild the assembly and the site after
API changes. The build writes the assembly to `docs/obj/`, the reference metadata to `docs/api/`,
and the HTML site to `docs/_site/`.

Use Node.js for the API table-of-contents step. It groups the types produced by DocFX and adds
links from available API types to their manual pages. When rebuilding against another checkout,
start with fresh API metadata so the reference matches that checkout.

Use the Debug configuration so the API reference includes Godot's editor-only plugin and dock types.

## Writing examples

Pair C# and GDScript examples in DocFX language tabs. Use the same scene setup, resources,
input values and observable result in both tabs. Label preview APIs so both snippets
target the same revision. Describe editor workflows and language-specific extension
points in prose when the same operation cannot be shown in both languages.

In the GitHub repository, set **Settings → Pages → Build and deployment → Source** to **GitHub
Actions**. The Documentation workflow builds previews for pull requests to `main`. A successful
**Release addon** run rebuilds and publishes every version-aware tag with a matching plugin version.
This covers manually dispatched releases as well as releases started by pushing a tag.

Each tagged edition has a stable path, such as `versions/v0.2.0/` or `versions/v0.2.0-rc.1/`.
The site root serves the newest stable edition, or the newest prerelease when no stable edition
exists. The selector opens the equivalent page in the chosen edition when available and that
edition's home otherwise. Local and pull-request builds show a **Preview** label.
