# Scratch add-on variants (issue 180 diagnosis only)

Each folder holds files to copy over a copy of `addons/godot_enhanced_input` (never over the add-on itself). None of
them is a proposed change; they exist to test hypotheses in real editor sessions.

- `trace/Runtime/FinalizerTrace.cs`: gives every add-on class that derives directly from a Godot RefCounted type a
  finalizer that writes `GEI-FIN <time> <type> n=<count>` to stderr (powers of two, and every editor inspector/debugger
  plugin). Shows which add-on objects the .NET finalizer reaches around a reload abort.
- `meta/EnhancedInputPlugin.cs`: the plugin keeps the instance ids of the dock and inspector plugin it added as
  metadata on its own native object, so a reload that loses its C# fields (Godot's failed-unload placeholder path) can
  still take those parts out before adding new ones. Tested with the probe's `forget` / `forget-dock` steps.
- `parts-by-id/EnhancedInputPlugin.cs`: the isolated prototype of item 3 (metadata + inspector by id). Like `meta`,
  and it also removes only parts whose stored id still names a live object of the plugin's own type (stale ids are
  ignored). Not integrated; results are in the #180 report.
