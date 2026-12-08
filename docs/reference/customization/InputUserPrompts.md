# InputUserPrompts

A user's prompts (api-proposal.md §2.3, module "Prompts"): what to show for an action on the device the user is using, read through the one effective-binding resolver (§2.7). A handle under the lifecycle contract of the user's feature objects: on a closed user, reads answer empty and changes throw `System.ObjectDisposedException`; a disposed handle throws on every member.

This type is part of the [PR #23 InputUser preview](../../users-getting-started.md). The generated API includes it when the site is built from that checkout.

## Related guide

[rebinding](../../rebinding.md)
