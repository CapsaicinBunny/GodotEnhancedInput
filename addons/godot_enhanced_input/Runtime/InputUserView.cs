using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The user's view of the world: the camera and screen
/// that view-relative modifiers, pointer spaces and rays read. A handle under the lifecycle contract of the user's
/// feature objects: on a closed user, reads answer neutral and changes throw <see cref="ObjectDisposedException"/>; a
/// disposed handle throws on every member.
/// </summary>
[GlobalClass]
public sealed partial class InputUserView : RefCounted, IUserFeature
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserView() => _a = new FeatureAccess(this, null, nameof(InputUserView));

    internal InputUserView(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserView));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => Array.Empty<StringName>();

    /// <summary>The user (its tombstone once closed).</summary>
    [IgnoreMember]
    public InputUser User => _a.User;

    /// <summary>The camera view-relative input turns with (null: the viewport's).</summary>
    [IgnoreMember]
    public Camera3D Camera
    {
        get => _a.Reading?.ViewCamera;
        set => _a.Changing().ViewCamera = value;
    }

    /// <summary>A view basis to use instead of the camera's, or null.</summary>
    public Basis? BasisOverride
    {
        get => _a.Reading?.ViewBasisOverride;
        set => _a.Changing().ViewBasisOverride = value;
    }

    /// <summary>A field of view to use instead of the camera's, or null.</summary>
    public float? FovOverride
    {
        get => _a.Reading?.ViewFovOverride;
        set => _a.Changing().ViewFovOverride = value;
    }

    /// <summary>A screen DPI to use instead of the screen's, or null.</summary>
    public float? ScreenDpiOverride
    {
        get => _a.Reading?.ScreenDpiOverride;
        set => _a.Changing().ScreenDpiOverride = value;
    }

    /// <summary>The viewport pointer positions are read in (null: the host's).</summary>
    [IgnoreMember]
    public Viewport PointerViewport
    {
        get => _a.Reading?.PointerViewport;
        set => _a.Changing().PointerViewport = value;
    }

    /// <summary>A viewport size to use instead of the viewport's, or null.</summary>
    public Vector2? ViewportSizeOverride
    {
        get => _a.Reading?.ViewportSizeOverride;
        set => _a.Changing().ViewportSizeOverride = value;
    }

    /// <summary>A canvas transform to use instead of the viewport's, or null.</summary>
    public Transform2D? CanvasTransformOverride
    {
        get => _a.Reading?.CanvasTransformOverride;
        set => _a.Changing().CanvasTransformOverride = value;
    }

    /// <summary>Projects a pointer position to a ray (origin, direction), or null to use the camera. C# only: a delegate.</summary>
    public Func<Vector2, (Vector3 Origin, Vector3 Direction)?> PointerRayProjector
    {
        get => _a.Reading?.PointerRayProjector;
        set => _a.Changing().PointerRayProjector = value;
    }

    /// <summary>The camera in use (<see cref="Camera"/>, else the viewport's), or null.</summary>
    [IgnoreMember]
    [UserRead]
    public Camera3D ResolveCamera() => _a.Reading?.GetViewCamera();

    /// <summary>The view basis in use.</summary>
    [IgnoreMember]
    [UserRead]
    public Basis ResolveBasis() => _a.Reading?.GetViewBasis() ?? Basis.Identity;

    /// <summary>The field of view in use, or null.</summary>
    [UserRead]
    public float? ResolveFov() => _a.Reading?.GetViewFov();

    /// <summary>The viewport size in use.</summary>
    [IgnoreMember]
    [UserRead]
    public Vector2 ResolveViewportSize() => _a.Reading?.GetViewportSize() ?? Vector2.Zero;

    /// <summary>The canvas transform in use.</summary>
    [IgnoreMember]
    [UserRead]
    public Transform2D ResolveCanvasTransform() => _a.Reading?.GetCanvasTransform() ?? Transform2D.Identity;
}
