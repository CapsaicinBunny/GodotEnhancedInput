# InputUserLayouts

A user's binding layout (api-proposal.md §2.3, module "Layouts"): which layout it uses, and the effective binding the one resolver gives for a binding as one context has it (§2.7). A handle under the lifecycle contract of the user's feature objects: on a closed user, reads answer the base binding and changes throw `System.ObjectDisposedException`; a disposed handle throws on every member.

This type is part of the [PR #23 InputUser preview](../../users-getting-started.md). The generated API includes it when the site is built from that checkout.

## Example

Register a layout with ID `southpaw` in the user's configuration. Both scripts select it, then restore the base bindings when leaving the mode.

# [C#](#tab/csharp)

```csharp
user.Layouts.Set("southpaw");
// When the mode ends:
user.Layouts.UseBase();
```

# [GDScript](#tab/gdscript)

```gdscript
user.layouts.set_layout("southpaw")
# When the mode ends:
user.layouts.use_base()
```

---

## Related guide

[rebinding](../../rebinding.md)
