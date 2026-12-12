using System;
using System.Collections.Generic;
using System.Threading;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Where a user is in its life: one way, Open → Closing → Closed (api-proposal.md §2.3).</summary>
internal enum UserLifecycle
{
    Open,
    Closing,
    Closed,
}

/// <summary>
/// One user's state, owned by its host's <see cref="InputWorld"/>, apart from the <see cref="InputUser"/> wrapper C# and
/// GDScript hold: the identity, the lifecycle and, while the user is open, its runtime. A closed user's state keeps
/// what its tombstone answers.
/// </summary>
internal sealed class UserState
{
    public InputUserId Id;
    public string Name = string.Empty;

    /// <summary>The user asked to mirror to Godot's InputMap (<see cref="InputUserOptions.MirrorsToInputMap"/>): it does while its host is the main host.</summary>
    public bool Mirrors;
    public UserLifecycle Lifecycle;
    public InputRoute Route;
    public EnhancedInput Host;

    /// <summary>
    /// The user's runtime while it is open: for now a player of today's runtime, ticked by the host but not one of its
    /// players (indices, joining and routing of players never see it). Null once the user is closed.
    /// </summary>
    public InputPlayer Runtime;

    /// <summary>Close was asked while the runtime was in its own tick: the teardown runs when that tick ends.</summary>
    public bool CloseDeferred;

    /// <summary>Devices routed to the user that are disconnected now (DeviceLost was raised for each).</summary>
    public HashSet<InputDeviceInfo> Missing;

    /// <summary>What <see cref="InputUser.HasDevices"/> last said (DevicesAvailableChanged is raised when it flips).</summary>
    public bool HasDevices;

    /// <summary>The configuration the user loaded last (kept after close, for its tombstone).</summary>
    public EnhancedInputConfig Configuration;

    /// <summary>The holds the configuration's startup contexts took (released by the next LoadConfiguration).</summary>
    public readonly List<ContextHandle> ConfigurationHolds = new();

    /// <summary>The user's scopes that are not released yet (closing the user releases them).</summary>
    public readonly List<InputScope> Scopes = new();

    // The loop views: their data lives with the state, so a closed user's frame still answers (as empty).
    public FrameData ProcessData, PhysicsData;
    private InputFrame _process, _physics;

    /// <summary>A loop's frame: the same object while it is valid, a fresh one over the same data once it was disposed.</summary>
    public InputFrame Frame(InputLoop loop)
    {
        bool physics = loop == InputLoop.Physics;
        var frame = physics ? _physics : _process;
        if (frame != null && GodotObject.IsInstanceValid(frame)) return frame;
        frame = Runtime != null ? Runtime.FrameOf(loop) : new InputFrame(physics ? PhysicsData : ProcessData, null, this);
        if (physics) _physics = frame;
        else _process = frame;
        return frame;
    }

    private readonly Dictionary<Type, GodotObject> _features = new();

    /// <summary>C# handlers of the prompts' DeviceSwitched, kept with the state so a fresh feature handle has them.</summary>
    public Action<InputDeviceInfo, InputDeviceInfo> DeviceSwitched;

    /// <summary>C# handlers of the rebinding's RebindCompleted, kept with the state the same way.</summary>
    public Action<RebindResult> RebindCompleted;

    /// <summary>The user's open rebinding session, or null (one at a time).</summary>
    public InputRebindSession RebindSession;

    /// <summary>A feature object: the same one while it is valid, a fresh one over this state once it was disposed.</summary>
    public T Feature<T>(Func<UserState, T> make) where T : GodotObject, IUserFeature
    {
        if (_features.TryGetValue(typeof(T), out var feature) && GodotObject.IsInstanceValid(feature))
        {
            // A closed user raises nothing: connections a script made on its feature since are ended each time the
            // feature is handed out again, at once (connecting to a closed user is not supported; see §2.3).
            if (Lifecycle == UserLifecycle.Closed)
                foreach (var signal in ((IUserFeature)feature).Signals) EnhancedInput.EndScriptConnections(feature, signal);
            return (T)feature;
        }
        var made = make(this);
        _features[typeof(T)] = made;
        return made;
    }

    /// <summary>The feature object if one exists and is valid (its signals are raised on it), else null.</summary>
    public T ExistingFeature<T>() where T : GodotObject, IUserFeature
        => _features.TryGetValue(typeof(T), out var feature) && GodotObject.IsInstanceValid(feature) ? (T)feature : null;

    /// <summary>Every feature object handed out that is still valid.</summary>
    public IEnumerable<GodotObject> ExistingFeatures()
    {
        foreach (var feature in _features.Values)
            if (GodotObject.IsInstanceValid(feature)) yield return feature;
    }

    /// <summary>Raises ContextsChanged on the user's handle (while it is open and a handle exists).</summary>
    public void RaiseContextsChanged()
    {
        if (IsOpen) ExistingView?.EmitSignal(InputUser.SignalName.ContextsChanged);
    }

    private InputUser _view;

    public bool IsOpen => Lifecycle == UserLifecycle.Open;

    /// <summary>The user's wrapper: the same object while it is valid, a fresh one over this state once it was disposed.</summary>
    public InputUser View()
    {
        if (_view == null || !GodotObject.IsInstanceValid(_view)) _view = new InputUser(this);
        return _view;
    }

    /// <summary>The wrapper if one exists and is valid (signals are raised on it), else null.</summary>
    public InputUser ExistingView => _view != null && GodotObject.IsInstanceValid(_view) ? _view : null;

    /// <summary>Lets go of the wrapper once the user is closed: the world keeps no handle alive.</summary>
    public void ForgetView() => _view = null;
}

/// <summary>
/// A host's users: identity (world, slot, generation) and the open users in creation order. Plain C#: it holds no Godot
/// object of its own. Phase 4 turns this into dense storage; the identity rules stay.
/// </summary>
internal sealed class InputWorld
{
    private static int _nextWorld;

    private readonly List<uint> _generations = new();     // per slot: the generation of its current or last user
    private readonly Stack<int> _freeSlots = new();
    private readonly List<UserState> _open = new();

    public InputWorld() => Id = (uint)Interlocked.Increment(ref _nextWorld);

    /// <summary>This world's identity, part of every user id it gives.</summary>
    public uint Id { get; }

    /// <summary>The open users (and those closing), in creation order.</summary>
    public IReadOnlyList<UserState> Open => _open;

    public UserState Create()
    {
        int slot;
        if (_freeSlots.Count > 0)
        {
            slot = _freeSlots.Pop();
            _generations[slot]++;
        }
        else
        {
            slot = _generations.Count;
            _generations.Add(1);
        }
        var state = new UserState { Id = new InputUserId(Id, slot, _generations[slot]), Lifecycle = UserLifecycle.Open };
        _open.Add(state);
        return state;
    }

    /// <summary>Takes a closed user out of the world; its slot is reused with a new generation.</summary>
    public void Release(UserState state)
    {
        if (!_open.Remove(state)) return;
        _freeSlots.Push(state.Id.Slot);
    }

    public UserState Find(InputUserId id)
    {
        if (id.World != Id) return null;
        foreach (var state in _open)
            if (state.Id == id) return state;
        return null;
    }
}
