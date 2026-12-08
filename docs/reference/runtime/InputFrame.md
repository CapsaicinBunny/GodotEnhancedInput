# InputFrame

One update loop's view of a user's input (api-proposal.md §2.5): `InputUser.Process` and `InputUser.Physics`. A reusable live view of the **latest publication** of its loop: holding it does not freeze it. It shows what happened between two publications: edges and events that happened at least once (`InputFrame.WasPressed` and the others), their counts and order (`InputFrame.GetState`), and the values as they were at the publication (`InputFrame.Read`). The host publishes `Process` once per rendered frame, after it ticks, and `Physics` at the start of every physics step, so a short press in a frame without a physics step is seen by the next one (never lost), and a press is seen by one physics step only (never doubled). With manual ticking the game publishes (`EnhancedInput.PublishFrames`). `InputFrame.Epoch` counts publications.

This type is part of the [PR #23 InputUser preview](../../users-getting-started.md). The generated API includes it when the site is built from that checkout.

## Related guide

[godot integration](../../godot-integration.md)
