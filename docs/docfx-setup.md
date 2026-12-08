# Build the documentation

Run these commands from the repository root with the .NET 10 SDK installed:

```shell
dotnet tool restore
dotnet build GodotEnhancedInput.csproj --configuration Debug --output docs/obj/api-input -p:GenerateDocumentationFile=true -p:NoWarn=1591
dotnet docfx metadata docs/docfx.json
node docs/group-api.mjs
dotnet docfx build docs/docfx.json --serve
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
Actions**. The Documentation workflow builds on pull requests to `main`. It publishes when a
new version tag such as `v0.2.0` is pushed, using both the guides and assembly from that tag.
