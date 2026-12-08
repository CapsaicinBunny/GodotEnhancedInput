using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The user's view of the world (api-proposal.md §2.3, the view half of module "Godot output"): the camera and screen
/// that view-relative modifiers, pointer spaces and rays read. A handle under the lifecycle contract of the user's
/// feature objects: on a closed user, reads answer neutral and changes throw <see cref="ObjectDisposedException"/>; a
/// disposed handle throws on every member.
/// </summary>
[GlobalClass]
public sealed partial class InputUserView : RefCounted, IUserFeature
{
    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserView() => _a = new FeatureAccess(this, null, nameof(InputUserView));

    internal InputUserView(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserView));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => Array.Empty<StringName>();

    /// <summary>The user (its tombstone once closed).</summary>
    public InputUser User => _a.User;

    /// <summary>The camera view-relative input turns with (null: the viewport's).</summary>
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
    [UserRead]
    public Camera3D ResolveCamera() => _a.Reading?.GetViewCamera();

    /// <summary>The view basis in use.</summary>
    [UserRead]
    public Basis ResolveBasis() => _a.Reading?.GetViewBasis() ?? Basis.Identity;

    /// <summary>The field of view in use, or null.</summary>
    [UserRead]
    public float? ResolveFov() => _a.Reading?.GetViewFov();

    /// <summary>The viewport size in use.</summary>
    [UserRead]
    public Vector2 ResolveViewportSize() => _a.Reading?.GetViewportSize() ?? Vector2.Zero;

    /// <summary>The canvas transform in use.</summary>
    [UserRead]
    public Transform2D ResolveCanvasTransform() => _a.Reading?.GetCanvasTransform() ?? Transform2D.Identity;

    // ------------------------------------------------------------------
    //  GDScript: an override is null when unset
    // ------------------------------------------------------------------

    private bool Change(string method, Action work)
    {
        if (!_a.Open(method)) return false;
        work();
        return true;
    }

    // An override from GDScript: null clears it; another type than expected is an error and changes nothing.
    private bool Override(string method, Variant value, Variant.Type type, Action clear, Action set)
    {
        if (!_a.Open(method)) return false;
        if (value.VariantType == Variant.Type.Nil) clear();
        else if (value.VariantType == type || (type == Variant.Type.Float && value.VariantType == Variant.Type.Int)) set();
        else
        {
            GD.PushError($"[GodotEnhancedInput] view.{method}: expected null or a {type}, got {value.VariantType}.");
            return false;
        }
        return true;
    }

    /// <summary>GDScript: the user.</summary>
    [UserRead]
    public InputUser get_user() => User;

    /// <summary>GDScript: the camera set for the user, or null.</summary>
    [UserRead]
    public Camera3D get_camera() => Camera;

    /// <summary>GDScript: sets the camera (null: the viewport's).</summary>
    [UserChange]
    public bool set_camera(Camera3D camera) => Change("set_camera", () => Camera = camera);

    /// <summary>GDScript: the basis override, or null.</summary>
    [UserRead]
    public Variant get_basis_override() => BasisOverride is { } b ? b : default;

    /// <summary>GDScript: sets the basis override (null: none).</summary>
    [UserChange]
    public bool set_basis_override(Variant basis) => Override("set_basis_override", basis, Variant.Type.Basis, () => BasisOverride = null, () => BasisOverride = basis.AsBasis());

    /// <summary>GDScript: the field of view override, or null.</summary>
    [UserRead]
    public Variant get_fov_override() => FovOverride is { } f ? f : default;

    /// <summary>GDScript: sets the field of view override (null: none).</summary>
    [UserChange]
    public bool set_fov_override(Variant fov) => Override("set_fov_override", fov, Variant.Type.Float, () => FovOverride = null, () => FovOverride = (float)fov.AsDouble());

    /// <summary>GDScript: the screen DPI override, or null.</summary>
    [UserRead]
    public Variant get_screen_dpi_override() => ScreenDpiOverride is { } d ? d : default;

    /// <summary>GDScript: sets the screen DPI override (null: none).</summary>
    [UserChange]
    public bool set_screen_dpi_override(Variant dpi) => Override("set_screen_dpi_override", dpi, Variant.Type.Float, () => ScreenDpiOverride = null, () => ScreenDpiOverride = (float)dpi.AsDouble());

    /// <summary>GDScript: the viewport pointer positions are read in, or null.</summary>
    [UserRead]
    public Viewport get_pointer_viewport() => PointerViewport;

    /// <summary>GDScript: sets the viewport pointer positions are read in.</summary>
    [UserChange]
    public bool set_pointer_viewport(Viewport viewport) => Change("set_pointer_viewport", () => PointerViewport = viewport);

    /// <summary>GDScript: the viewport size override, or null.</summary>
    [UserRead]
    public Variant get_viewport_size_override() => ViewportSizeOverride is { } v ? v : default;

    /// <summary>GDScript: sets the viewport size override (null: none).</summary>
    [UserChange]
    public bool set_viewport_size_override(Variant size) => Override("set_viewport_size_override", size, Variant.Type.Vector2, () => ViewportSizeOverride = null, () => ViewportSizeOverride = size.AsVector2());

    /// <summary>GDScript: the canvas transform override, or null.</summary>
    [UserRead]
    public Variant get_canvas_transform_override() => CanvasTransformOverride is { } t ? t : default;

    /// <summary>GDScript: sets the canvas transform override (null: none).</summary>
    [UserChange]
    public bool set_canvas_transform_override(Variant transform)
        => Override("set_canvas_transform_override", transform, Variant.Type.Transform2D, () => CanvasTransformOverride = null, () => CanvasTransformOverride = transform.AsTransform2D());

    /// <summary>GDScript: the camera in use, or null.</summary>
    [UserRead]
    public Camera3D resolve_camera() => ResolveCamera();

    /// <summary>GDScript: the view basis in use.</summary>
    [UserRead]
    public Basis resolve_basis() => ResolveBasis();

    /// <summary>GDScript: the field of view in use, or null.</summary>
    [UserRead]
    public Variant resolve_fov() => ResolveFov() is { } f ? f : default;

    /// <summary>GDScript: the viewport size in use.</summary>
    [UserRead]
    public Vector2 resolve_viewport_size() => ResolveViewportSize();

    /// <summary>GDScript: the canvas transform in use.</summary>
    [UserRead]
    public Transform2D resolve_canvas_transform() => ResolveCanvasTransform();
}
