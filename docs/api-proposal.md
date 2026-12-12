# Public input API design

[Phase 3](https://github.com/CapsaicinBunny/GodotEnhancedInput/pull/23) shipped the explicit-user API. [Phase 4](https://github.com/CapsaicinBunny/GodotEnhancedInput/pull/29) optimized evaluation and publication while preserving that API. The [generated API reference](api-guide.md) lists members and signatures. The [checked-in API snapshot](https://github.com/CapsaicinBunny/GodotEnhancedInput/blob/ecaf807/GodotEnhancedInput.Tests/Api/PublicApi.txt) pins the C# surface. See the [runtime architecture](architecture.md) for implementation details. The [original proposal](https://github.com/CapsaicinBunny/GodotEnhancedInput/blob/ecaf807/docs/api-proposal.md) records the design history.

## 1. Summary

Create one `InputUser` for each independent consumer, such as a local player, document window, tool or replay. Add or switch contexts when the same consumer needs different bindings. Share action and context resources across users to reuse definitions while keeping their input state independent.

## 2. Types and contracts

### 2.1 EnhancedInput

`EnhancedInput` owns the host's users, routes, devices, tick and frame publication. The autoload is the usual host. An isolated tool or test can create a host with `IsMainHost = false`. Hosts start with zero users. `CreateUser(route, options)` creates a user, `Users` lists the open users in creation order, and `GetUser(id)` retrieves an open user.

`FeedEvent` routes an event through the host. `InputUser.Feed` supplies an event to a specific user, and `InputUser.Inject` supplies an action value. A manually driven host advances through `Tick(delta)`. Call `PublishFrames(loop)` when a manual consumer needs a publication.

### 2.2 InputRoute

Use `InputRoute.ForWindow(window)` for window input, `ForDevices(...)` for specific devices or a filter, and `Manual()` for a consumer driven by code. A window route can add devices through `WithDevices` and can narrow pointer input through `WithPointerRegion`. `WithInputMap` enables InputMap polling on the main host subject to its single-route ownership rule.

Claims are exclusive unless the conflicting routes are explicitly shared. Explicit device claims take precedence over filters. Conflicting changes leave the existing route intact. Use `SetRoute` or `TrySetRoute` to change a route, and `TransferDevice` for an explicit handoff. Disconnects and reassignment cut held input with the corresponding end reason. See [routing and reconnect behavior](users-routing.md).

### 2.3 InputUser

An `InputUser` handle refers to world-owned state through an `InputUserId`. Disposing a wrapper invalidates that wrapper. The host can provide a fresh wrapper while the user remains open. `Close()` ends the user, drops pending input, cancels held actions and tears down contexts, subscriptions and outputs. The closed handle retains identity and route information and rejects mutations. Closing the host closes its users.

Use `PushContext` to acquire a counted hold, `SwitchContext` for a single transition, and `CreateScope` to group context holds and subscriptions by owner. Releasing a hold leaves the context active while other holds remain. `LoadConfiguration` manages its startup holds, and `FindAction` and `FindContext` resolve authored identifiers.

Feature objects group layouts, modes, rebinding, profiles, prompts, ownership, haptics, sensors, view, recording and diagnostics under the user. See [user features](users-features.md) for examples.

### 2.4 Reading values

Use `Read`, `Read<T>` and `TryRead<T>` for action values, and `GetPhase`, `IsInputDown` and the `WasPressed` family for phase and edge queries. Typed reads use the same value conversion rules on the user and its frames. An incompatible type fails conversion. Use `On`, its event-specific helpers or the user's Godot signals for subscriptions. See [action reads and subscriptions](users-actions.md).

### 2.5 Frames, snapshots and callback visibility

`user.Process` and `user.Physics` are reusable `InputFrame` views of the latest publication for each loop. Their values reflect the publication, and their edges cover the interval since the previous publication of that loop. A short press and release between physics publications can both be visible in the next physics view.

`GetState` produces an immutable `ActionSnapshot`. Frame event counts remain exact even when the per-action log retains only its newest 256 events. Inspect `DroppedEventCount` and `EventLogTruncated` when event details matter. User reads during an action callback can observe the current evaluation step. A frame continues to report its last publication.

### 2.6 Explicit ownership

With `BindingOwnership.Explicit`, use `user.Ownership` to select a binding by `BindingAddress`, select injection, or clear the selection. A binding address distinguishes the same resource used in different contexts. `ActionSnapshot.ExplicitOwner` reports the selection. Replays that require an explicit selection set it again.

### 2.7 Effective-binding resolution

Runtime compilation, prompts, rebinding and diagnostics use the same rules to resolve the source for a binding in its context. Resolution accounts for the active layout and its inherited entries, context-local edits, and profile overrides. Rebinding stores the override in the user's profile while preserving the authored default.

### 2.8 Extension hooks see the user

`TriggerContext`, `ModifierContext`, `ConditionContext` and `SequenceContext` expose the current `User` and step reads such as `Read`, `GetPhase` and `GetEvents`. The evaluator resolves dependencies as needed. A recursive read uses the previous evaluation of the action already being evaluated. Extension contexts constructed outside evaluation can have no associated user.

#### Scheduling and dependencies

The runtime indexes the specific dependencies it recognizes in built-in stages. A custom stage (a project's own trigger, modifier or condition, including a subclass of a built-in one) counts as reading other actions unless it overrides `ReadsOtherActions`: its dependencies are opaque, so its action is scheduled on each queued input step, as before Phase 4. A stage counts as the plugin's own when its own class carries the plugin's internal built-in marker; the namespace does not matter, and the marker is not inherited. A project's subclass of a built-in stage counts as unknown even when the built-in overrides `ReadsOtherActions`, unless the subclass overrides it itself. An action with a `TriggerGroup` is scheduled at every step, so edits inside the group need no new plan (only pairing a Tap by pointer position is decided when the plan is made). A custom stage that reads only its own value can override `ReadsOtherActions` to return false, so its action is evaluated only when its own inputs change and at the frame's final sample. Read another action through the evaluation context to get its step-local result.

| Dependency | How to use it |
|---|---|
| Source value | Use the modifier's input value or the trigger context's value. The input may be neutral. |
| Time | Use the supplied delta. For modifier sample windows, use `IsFrameSample` and `FrameDelta` to distinguish the final sample from intermediate evaluations. |
| Another action | Read it through the evaluation context. A custom stage is scheduled at every step unless it overrides `ReadsOtherActions` to return false; never return false from a stage that reads another action. |
| User settings, view, devices, or external state | Read the current value when invoked. These inputs do not independently queue an input step. |
| Previous evaluation | Store state in the memory supplied by the context. |

A custom stage can run more than once in a tick. The final sample advances eligible time-based stages even when no new event arrives. Context blocking, consumption, pause policies, and disabled stages still apply. The settled-idle shortcut uses exact built-in type checks, so subclassing a built-in trigger does not opt a custom implementation into its shortcut.

For modifiers, `SupportedFieldsFor(kind)` declares the supported fields. `SupportsValueKind(kind)` reads only that declaration: for a nonstructured kind it must include `Primary` (the whole value); for a structured kind, a field the kind has, with `Primary` standing for the kind's first field. `Supports(kind, field)` checks the requested field the same way. The runtime skips an unsupported modifier, numeric or structured, and the validator reports it.

#### Memory and resource edits

Keep authored settings on resources and mutable evaluation state in `ModifierMemory` or `TriggerMemory`. Memory is isolated per user and per evaluated stage slot, including when several bindings use the same resource. A plan rebuild can reuse binding memory when the slot, binding, effective source, and stage identities match. Replacing the effective source or changing the stage identities creates new binding memory. Releasing one of several context holds leaves its stages active.

Input cuts can clear memory. Treat the custom state (`Memory.GetCustom<T>()`) as optional and let it be created again after a reset. Neither the memory object nor its custom payload is a persistent identifier. If an edit changes what an active binding reads, notify the context with `NotifyBindingsChanged()` or call `user.RefreshBindings()` after the edit.

### 2.9 Core value types

`ActionValue` represents the action's numeric or structured value, including presence and tracking flags where applicable. An `ActionSnapshot` also carries phase, counts, event records and provenance. Provenance identifies the effective source and can include a binding address and device identity. Phase 4 preserved these public facts while making publication cheaper.

## 3. Behavior

Users evaluate independently even when they share authored resources. Context priority determines consumption before triggers run. Closing, disconnection and handoff preserve the distinction between cancellation and a physical release. Ordered steps preserve short input transitions within a tick.

## 4. Common setups

- **Scene or document window.** Add an `InputUserNode` with a window route, or call `host.CreateUser(InputRoute.ForWindow(window))` and close the user with its owner. Read that user's frame in the loop that consumes input.
- **Independent local users.** Create a user for each device or window that needs independent state. Use `InputJoinAdapter` for press-to-join or create users in the lobby from `UnclaimedDeviceUsed`.
- **Manual consumer.** Create an isolated manual host and a manual-route user. Push the required contexts, feed events or inject actions, then tick the host with the intended delta.

See [getting started](users-getting-started.md) for scene examples in C# and GDScript.

## 5. GDScript bridge

The autoload exposes `create_user(route, options)` and route helpers such as `window_route` and `manual_route`. Pass `null` explicitly when using default options. The user and frame expose snake_case queries. C# generic reads correspond to typed script getters such as `get_vector2(action)`. See the [GDScript guide](gdscript.md).

## 6. Optional adapters

`InputUserNode` creates a user on entry, closes it on exit and forwards action signals. Its `OwnHost` option supports isolated tools. `InputJoinAdapter` creates users from unclaimed joypad presses and can feed the joining press once to the newly created user. The application owns joined users after creation. Context nodes, touch controls and the debug overlay can target a user directly or through an `InputUserNode`. `InputUIAdapter` lets one user's actions drive one menu: navigation, submit, cancel and scrolling within a focus root, with a focus of its own when two users' menus share a viewport, and a context held while the menu is open.

## 7. Migration from the player API

The public player type, default player, player-index methods, the old standalone player helper, action-resource shortcuts, and host GDScript action readers were removed in Phase 3. Use an explicit user, its frame, or an adapter. Generated convenience methods take an `InputUser`. See the [migration table](users-migration.md) for replacements.
