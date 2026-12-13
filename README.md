# Godot Enhanced Input

<img src="docs/assets/project-icon-transparent.png" alt="Godot Enhanced Input icon" width="96" height="96">

An action-based input add-on for Godot. Define actions like Move, Jump, and Interact, then use
mapping contexts to change their bindings for gameplay, vehicles, or menus. Configure input in
the Godot Inspector and read actions from GDScript or C#.

- Combine keyboard, mouse, gamepad, and touch inputs.
- Shape input with modifiers such as deadzones and sensitivity, and choose when actions fire
  with triggers such as press, tap, and hold.
- Support local multiplayer, per-player rebinding, and prompts that follow the active device.

## Install

Requires **Godot 4.8 or later (.NET edition)** and the .NET 10 SDK; 4.8 stays the minimum for every 1.x release. See the [support and compatibility policy](docs/support-policy.md) for which Godot versions are tested and what later releases promise about saved files.
The .NET edition is required even when your gameplay scripts use GDScript.

1. Copy `addons/godot_enhanced_input` into your project, from this repository or from the zip on the
   [Releases](https://github.com/CapsaicinBunny/GodotEnhancedInput/releases) page. The 1.0.0 alphas are
   pre-releases: the API may still change until 1.0.0.
2. Build the project with Godot's **Build** button or `dotnet build`.
3. Enable **Godot Enhanced Input** under **Project → Project Settings → Plugins**.

## Documentation

- [Getting Started](docs/getting-started.md) walks through setting up Move and Jump in GDScript or C#.
- The [documentation site](https://capsaicinbunny.github.io/GodotEnhancedInput/) has the manual and
  API reference for each release; pick a version from its version menu.
- [Build and preview the docs locally](docs/docfx-setup.md).
- [Contributing](CONTRIBUTING.md): building, testing and the checklists for adding a public type, a GDScript method or a built-in stage.

## Credits
Input prompt icons by [Kenney](https://kenney-assets.itch.io/input-prompts).

## License

MIT; see [LICENSE](LICENSE).