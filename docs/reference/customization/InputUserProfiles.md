# InputUserProfiles

A user's profile (api-proposal.md §2.3, module "Rebinding & profiles"): its rebinds and settings, saved and loaded as JSON under its profile id (fixed when the user is created, `InputUserOptions.ProfileId`), named profiles and presets. A handle under the lifecycle contract of the user's feature objects: on a closed user, reads answer empty and changes throw `System.ObjectDisposedException`.

This type is part of the [PR #23 InputUser preview](../../users-getting-started.md). The generated API includes it when the site is built from that checkout.

## Related guide

[rebinding](../../rebinding.md)
