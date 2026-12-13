using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput;

/// <summary>One device in a <see cref="DiagnosticsReport"/>.</summary>
public sealed class DeviceReportEntry
{
    /// <summary>The stable device id ("joypad:&lt;guid&gt;…", "keyboard_mouse"…); serial numbers are left out unless asked for.</summary>
    public string Id { get; set; } = string.Empty;
    /// <summary>The device's own name.</summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>A name for menus.</summary>
    public string DisplayName { get; set; } = string.Empty;
    /// <summary>The device family.</summary>
    public DeviceKind Kind { get; set; }
    /// <summary>What the device is.</summary>
    public DeviceRole Role { get; set; }
    /// <summary>The current index (−1 for keyboard, touch, pen).</summary>
    public int Index { get; set; } = -1;
    /// <summary>Whether it is connected.</summary>
    public bool Connected { get; set; } = true;
    /// <summary>The recognised controller.</summary>
    public ControllerFamily Family { get; set; }
    /// <summary>The prompt style.</summary>
    public JoypadStyle Style { get; set; }
    /// <summary>USB vendor id (0 when unknown).</summary>
    public int VendorId { get; set; }
    /// <summary>USB product id (0 when unknown).</summary>
    public int ProductId { get; set; }
    /// <summary>The joypad GUID (identifies the model, not the unit).</summary>
    public string Guid { get; set; } = string.Empty;
    /// <summary>The serial number (only with <see cref="DiagnosticsReport.IncludeSerials"/>).</summary>
    public string Serial { get; set; } = string.Empty;
    /// <summary>What the controller has in hardware.</summary>
    public ControllerFeatures HardwareFeatures { get; set; }
    /// <summary>What can be used through Godot now.</summary>
    public ControllerFeatures Features { get; set; }
    /// <summary>Whether it can vibrate.</summary>
    public bool CanVibrate { get; set; }
    /// <summary>Whether it has a light.</summary>
    public bool HasLight { get; set; }
    /// <summary>Whether it has motion sensors.</summary>
    public bool HasMotionSensors { get; set; }
    /// <summary>The users the device reaches (their names, in creation order); empty when none does.</summary>
    public List<string> Users { get; } = new();
    /// <summary>The matching device profile's name, if any.</summary>
    public string Profile { get; set; } = string.Empty;
    /// <summary>The device's controls (see <see cref="InputDeviceInfo.Layout"/>), null when unknown.</summary>
    public InputDeviceLayout Layout { get; set; }
}

/// <summary>One user in a <see cref="DiagnosticsReport"/>.</summary>
public sealed class UserReportEntry
{
    /// <summary>The user's id, as text.</summary>
    public string Id { get; set; } = string.Empty;
    /// <summary>The user's name.</summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>Its route, described.</summary>
    public string Route { get; set; } = string.Empty;
    /// <summary>Active contexts with their priorities, highest first.</summary>
    public List<(string Context, int Priority)> Contexts { get; } = new();
    /// <summary>The active control scheme, if any.</summary>
    public string Mode { get; set; } = string.Empty;
    /// <summary>The kind of device used last.</summary>
    public DeviceKind LastDeviceKind { get; set; }
    /// <summary>The ids of the devices its route gives it.</summary>
    public List<string> Devices { get; } = new();
}

/// <summary>
/// A shareable description of the input setup for bug reports: engine, OS and plugin versions, every device
/// (identity, family, features, controls), users and their contexts, and optionally hardware statistics
/// (<see cref="InputChannelMonitor"/>), calibration results and measured event arrival rates. Save it as text
/// or JSON. Serial numbers are left out unless <see cref="IncludeSerials"/> is set. Rates in the report are
/// measured arrival rates of events at the user; hardware polling rates and end-to-end latency are not
/// measurable from Godot's events and are not reported.
/// </summary>
public sealed class DiagnosticsReport
{
    /// <summary>When the report was made (UTC, ISO 8601).</summary>
    public string Created { get; set; } = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
    /// <summary>The Godot version.</summary>
    public string Engine { get; set; } = string.Empty;
    /// <summary>The operating system.</summary>
    public string OperatingSystem { get; set; } = string.Empty;
    /// <summary>The plugin version (from plugin.cfg).</summary>
    public string PluginVersion { get; set; } = string.Empty;
    /// <summary>Include device serial numbers (off by default: they identify a person's unit).</summary>
    public bool IncludeSerials { get; set; }
    /// <summary>Include every control of each device (off: only the count).</summary>
    public bool IncludeControls { get; set; } = true;
    /// <summary>Free-form notes (what happened, steps to reproduce).</summary>
    public string Notes { get; set; } = string.Empty;
    /// <summary>The devices.</summary>
    public List<DeviceReportEntry> Devices { get; } = new();
    /// <summary>The users.</summary>
    public List<UserReportEntry> Users { get; } = new();
    /// <summary>Hardware statistics to include, if any.</summary>
    public InputChannelMonitor Hardware { get; set; }
    /// <summary>Calibration results to include.</summary>
    public List<CalibrationResult> Calibrations { get; } = new();
    /// <summary>Event arrival counts to include (from <see cref="InputProfiler.Arrivals"/>).</summary>
    public List<EventArrivalStats> Arrivals { get; } = new();
    /// <summary>The registered third-party extensions (<see cref="InputExtensions.Registered"/>), so a bug report names them.</summary>
    public List<InputExtensionInfo> Extensions { get; } = new();
    /// <summary>How many extension faults were caught (<see cref="ExtensionFaults.Count"/>).</summary>
    public long FaultCount { get; set; }
    /// <summary>The last extension faults caught (<see cref="ExtensionFaults.Recent"/>), oldest first.</summary>
    public List<ExtensionFault> Faults { get; } = new();

    /// <summary>
    /// Describes a host: its devices and users (and, when they have one, each user's hardware monitor and profiler
    /// arrival counts). Without a system (in the editor), describes the joypads Godot
    /// reports plus the keyboard and mouse.
    /// </summary>
    public static DiagnosticsReport Capture(EnhancedInput system = null, bool includeSerials = false)
    {
        system ??= EnhancedInput.Instance;
        var report = new DiagnosticsReport { IncludeSerials = includeSerials };
        report.FillEnvironment();
        report.Extensions.AddRange(InputExtensions.Registered);
        report.FaultCount = ExtensionFaults.Count;
        report.Faults.AddRange(ExtensionFaults.Recent);
        if (system == null || !GodotObject.IsInstanceValid(system))
        {
            report.AddKeyboardMouse();
            foreach (var device in Input.GetConnectedJoypads()) report.Devices.Add(JoypadEntry(device, includeSerials));
            return report;
        }

        foreach (var info in system.Devices)
        {
            var entry = FromInfo(info, includeSerials);
            foreach (var user in system.GetDeviceUsers(info)) entry.Users.Add(user.Name);
            report.Devices.Add(entry);
        }
        foreach (var user in system.Users)
        {
            report.Users.Add(FromUser(user, includeSerials));
            if (user.Diagnostics.HardwareMonitor is { } monitor && report.Hardware == null) report.Hardware = monitor;
            if (user.Diagnostics.Profiler is { } profiler) report.Arrivals.AddRange(profiler.Arrivals.Values);
        }
        return report;
    }

    /// <summary>Fills in the engine, OS and plugin versions.</summary>
    public void FillEnvironment()
    {
        using var version = Godot.Engine.GetVersionInfo();
        Engine = version.TryGetValue("string", out var s) ? s.AsString() : string.Empty;
        OperatingSystem = $"{OS.GetName()} {OS.GetVersion()}".Trim();
        var config = new ConfigFile();
        if (config.Load("res://addons/godot_enhanced_input/plugin.cfg") == Error.Ok)
            PluginVersion = config.GetValue("plugin", "version", "").AsString();
    }

    /// <summary>Adds the keyboard and mouse.</summary>
    public void AddKeyboardMouse()
        => Devices.Add(new DeviceReportEntry { Id = "keyboard_mouse", Name = "Keyboard and mouse", DisplayName = "Keyboard and mouse", Kind = DeviceKind.KeyboardMouse, Role = DeviceRole.KeyboardMouse, Layout = InputDeviceLayout.KeyboardMouse });

    /// <summary>An entry for a joypad Godot reports, read straight from <c>Input</c> (no system needed).</summary>
    public static DeviceReportEntry JoypadEntry(int device, bool includeSerials = false)
    {
        var facts = JoypadFacts.Read(device);
        var family = ControllerDetection.Detect(device, facts);
        var available = ControllerDetection.AvailableFeatures(device, family);
        string name = Input.GetJoyName(device);
        string guid = Input.GetJoyGuid(device);
        return new DeviceReportEntry
        {
            Id = $"joypad:{guid}",
            Name = name,
            DisplayName = family is ControllerFamily.Unknown or ControllerFamily.Generic ? name : ControllerDetection.DisplayName(family),
            Kind = DeviceKind.Joypad,
            Role = InputDeviceInfo.GuessJoypadRole(name),
            Index = device,
            Family = family,
            Style = ControllerDetection.StyleOf(family),
            VendorId = facts.Vendor,
            ProductId = facts.Product,
            Guid = guid,
            Serial = includeSerials ? facts.Serial : string.Empty,
            HardwareFeatures = ControllerDetection.HardwareFeatures(family),
            Features = available,
            CanVibrate = (available & ControllerFeatures.Rumble) != 0,
            HasLight = Input.HasJoyLight(device),
            HasMotionSensors = Input.HasJoyMotionSensors(device),
            Layout = InputDeviceLayout.Gamepad(available | ControllerDetection.HardwareFeatures(family), ControllerDetection.StyleOf(family)),
        };
    }

    /// <summary>An entry for a device known to the system.</summary>
    public static DeviceReportEntry FromInfo(InputDeviceInfo info, bool includeSerials = false)
    {
        string id = ReportedId(info, includeSerials);
        InputDeviceLayout layout = null;
        try { layout = info.Layout; }
        catch (Exception e) { GD.PushWarning($"[GodotEnhancedInput] Describing {info.Id} failed: {e.Message}"); }
        return new DeviceReportEntry
        {
            Id = id, Name = info.Name ?? string.Empty, DisplayName = info.DisplayName ?? string.Empty, Kind = info.Kind, Role = info.Role,
            Index = info.Index, Connected = info.IsDeviceConnected, Family = info.Family, Style = info.Style, VendorId = info.VendorId,
            ProductId = info.ProductId, Guid = info.Guid ?? string.Empty, Serial = includeSerials ? info.Serial ?? string.Empty : string.Empty,
            HardwareFeatures = info.HardwareFeatures, Features = info.Features, CanVibrate = info.CanVibrate, HasLight = info.HasLight,
            HasMotionSensors = info.HasMotionSensors,
            Profile = info.Profile == null ? string.Empty : !string.IsNullOrEmpty(info.Profile.DisplayName) ? info.Profile.DisplayName : info.Profile.ResourcePath,
            Layout = layout,
        };
    }

    // A route names the devices it claims by id: their serial numbers are left out too.
    private static string RedactedRoute(InputUser user, bool includeSerials)
    {
        var route = user.Route?.ToString() ?? string.Empty;
        if (includeSerials) return route;
        foreach (var device in user.ControlSchemes.GetOwnedDevices())
            if (!string.IsNullOrEmpty(device.Serial)) route = route.Replace(device.Serial, "<serial>", StringComparison.Ordinal);
        if (user.Route != null)
            foreach (var device in user.Route.Devices)
                if (!string.IsNullOrEmpty(device.Serial)) route = route.Replace(device.Serial, "<serial>", StringComparison.Ordinal);
        return route;
    }

    /// <summary>A device's id as the report shows it: its serial number left out unless serials are included.</summary>
    private static string ReportedId(InputDeviceInfo info, bool includeSerials)
    {
        string id = info.Id;
        if (!includeSerials && !string.IsNullOrEmpty(info.Serial)) id = id.Replace(info.Serial, "<serial>", StringComparison.Ordinal);
        return id;
    }

    /// <summary>An entry for a user (an empty one for a closed user); its devices' ids as <see cref="FromInfo"/> gives them.</summary>
    public static UserReportEntry FromUser(InputUser user, bool includeSerials = false)
    {
        ArgumentNullException.ThrowIfNull(user);
        var mode = user.ControlSchemes.Active;
        var entry = new UserReportEntry
        {
            Id = user.Id.ToString(),
            Name = user.Name,
            Route = RedactedRoute(user, includeSerials),
            Mode = mode?.ResourceName is { Length: > 0 } n ? n : mode?.ToString() ?? string.Empty,
            LastDeviceKind = user.Prompts.LastDeviceKind,
        };
        foreach (var context in user.Contexts) entry.Contexts.Add((context.ToString(), user.GetContextPriority(context) ?? 0));
        foreach (var device in user.ControlSchemes.GetOwnedDevices()) entry.Devices.Add(ReportedId(device, includeSerials));
        return entry;
    }

    /// <summary>The report as readable text.</summary>
    public string ToText()
    {
        var text = new StringBuilder();
        text.AppendLine("Godot Enhanced Input — diagnostics report");
        text.AppendLine(CultureInfo.CurrentCulture, $"Created: {Created}");
        text.AppendLine(CultureInfo.CurrentCulture, $"Engine: {Engine}   OS: {OperatingSystem}   Plugin: {PluginVersion}");
        if (!string.IsNullOrEmpty(Notes)) text.AppendLine(CultureInfo.CurrentCulture, $"Notes: {Notes}");
        text.AppendLine();
        text.AppendLine(CultureInfo.CurrentCulture, $"Devices ({Devices.Count}):");
        foreach (var d in Devices)
        {
            text.AppendLine(CultureInfo.CurrentCulture, $"  {d.DisplayName}  [{d.Kind}, {d.Role}{(d.Connected ? "" : ", disconnected")}]  id {d.Id}");
            if (d.Kind == DeviceKind.Joypad)
            {
                text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"    name \"{d.Name}\"  index {d.Index}  family {d.Family} ({d.Style} prompts)  USB {d.VendorId:X4}:{d.ProductId:X4}"));
                text.AppendLine(CultureInfo.CurrentCulture, $"    GUID {d.Guid}{(string.IsNullOrEmpty(d.Serial) ? "" : "  serial " + d.Serial)}");
                text.AppendLine(CultureInfo.CurrentCulture, $"    hardware: {d.HardwareFeatures}   usable: {d.Features}");
                text.AppendLine(CultureInfo.CurrentCulture, $"    rumble {(d.CanVibrate ? "yes" : "no")}  light {(d.HasLight ? "yes" : "no")}  motion sensors {(d.HasMotionSensors ? "yes" : "no")}");
            }
            if (d.Users.Count > 0) text.AppendLine(CultureInfo.CurrentCulture, $"    users: {string.Join(", ", d.Users)}");
            if (!string.IsNullOrEmpty(d.Profile)) text.AppendLine(CultureInfo.CurrentCulture, $"    profile: {d.Profile}");
            if (d.Layout != null)
            {
                text.AppendLine(CultureInfo.CurrentCulture, $"    layout: {d.Layout.Name}, {d.Layout.Controls.Count} controls");
                if (IncludeControls && d.Kind != DeviceKind.KeyboardMouse)
                    foreach (var c in d.Layout.Controls) text.AppendLine(CultureInfo.CurrentCulture, $"      {c}");
            }
        }
        if (Users.Count > 0)
        {
            text.AppendLine();
            text.AppendLine(CultureInfo.CurrentCulture, $"Users ({Users.Count}):");
            foreach (var u in Users)
            {
                text.AppendLine(CultureInfo.CurrentCulture, $"  {u.Name} ({u.Id}): {u.Route}; last device {u.LastDeviceKind}, devices [{string.Join(", ", u.Devices)}]{(string.IsNullOrEmpty(u.Mode) ? "" : ", mode " + u.Mode)}");
                foreach (var (context, priority) in u.Contexts) text.AppendLine(CultureInfo.CurrentCulture, $"    context {context} (priority {priority})");
            }
        }
        if (Extensions.Count > 0)
        {
            text.AppendLine();
            text.AppendLine(CultureInfo.CurrentCulture, $"Extensions ({Extensions.Count}):");
            foreach (var e in Extensions)
                text.AppendLine(CultureInfo.CurrentCulture, $"  {e}{(e.RequiresPlugin.Length > 0 ? $", needs {e.RequiresPlugin}" : "")}{(e.Capabilities != ExtensionCapabilities.None ? $", adds {e.Capabilities}" : "")}");
        }
        if (FaultCount > 0)
        {
            text.AppendLine();
            text.AppendLine(CultureInfo.CurrentCulture, $"Extension faults: {FaultCount} caught{(Faults.Count > 0 ? $", the last {Faults.Count}:" : "")}");
            foreach (var f in Faults) text.AppendLine(CultureInfo.CurrentCulture, $"  {f}");
        }
        if (Arrivals.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("Measured event arrival rates (events reaching the user; not hardware polling rates or latency):");
            foreach (var a in Arrivals) text.AppendLine(CultureInfo.CurrentCulture, $"  {a}");
        }
        if (Hardware != null)
        {
            text.AppendLine();
            text.Append(Hardware.ToText());
        }
        if (Calibrations.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("Calibrations:");
            foreach (var c in Calibrations) text.AppendLine(CultureInfo.CurrentCulture, $"  {c}");
        }
        return text.ToString();
    }

    private static JsonArray Strings(List<string> values)
    {
        var array = new JsonArray();
        foreach (var value in values) array.Add(value);
        return array;
    }

    /// <summary>The report as JSON.</summary>
    public string ToJson()
    {
        var devices = new JsonArray();
        foreach (var d in Devices)
        {
            var node = new JsonObject
            {
                ["id"] = d.Id, ["name"] = d.Name, ["display_name"] = d.DisplayName, ["kind"] = d.Kind.ToString(), ["role"] = d.Role.ToString(),
                ["index"] = d.Index, ["connected"] = d.Connected, ["family"] = d.Family.ToString(), ["style"] = d.Style.ToString(),
                ["vendor_id"] = d.VendorId, ["product_id"] = d.ProductId, ["guid"] = d.Guid,
                ["hardware_features"] = d.HardwareFeatures.ToString(), ["features"] = d.Features.ToString(),
                ["rumble"] = d.CanVibrate, ["light"] = d.HasLight, ["motion_sensors"] = d.HasMotionSensors, ["users"] = Strings(d.Users), ["profile"] = d.Profile,
            };
            if (IncludeSerials && !string.IsNullOrEmpty(d.Serial)) node["serial"] = d.Serial;
            if (d.Layout != null)
            {
                node["layout"] = d.Layout.Name;
                node["control_count"] = d.Layout.Controls.Count;
                if (IncludeControls && d.Kind != DeviceKind.KeyboardMouse)
                {
                    var controls = new JsonArray();
                    foreach (var c in d.Layout.Controls)
                        controls.Add(new JsonObject
                        {
                            ["path"] = c.Path, ["name"] = c.DisplayName, ["value"] = c.ValueKind.ToString(), ["nature"] = c.Nature.ToString(),
                            ["min"] = float.IsFinite(c.Minimum) && Math.Abs(c.Minimum) < 1e30f ? c.Minimum : null,
                            ["max"] = float.IsFinite(c.Maximum) && Math.Abs(c.Maximum) < 1e30f ? c.Maximum : null,
                            ["unit"] = c.Unit, ["rebindable"] = c.IsRebindable, ["noisy"] = c.IsNoisy, ["tracked"] = c.IsTracked,
                        });
                    node["controls"] = controls;
                }
            }
            devices.Add(node);
        }
        var users = new JsonArray();
        foreach (var u in Users)
        {
            var contexts = new JsonArray();
            foreach (var (context, priority) in u.Contexts) contexts.Add(new JsonObject { ["context"] = context, ["priority"] = priority });
            users.Add(new JsonObject
            {
                ["id"] = u.Id, ["name"] = u.Name, ["route"] = u.Route, ["mode"] = u.Mode, ["last_device"] = u.LastDeviceKind.ToString(),
                ["devices"] = Strings(u.Devices), ["contexts"] = contexts,
            });
        }
        var root = new JsonObject
        {
            ["format"] = SavedJsonFormats.DiagnosticsReportJson.Current, ["created"] = Created, ["engine"] = Engine, ["os"] = OperatingSystem, ["plugin"] = PluginVersion,
            ["notes"] = Notes, ["devices"] = devices, ["users"] = users,
        };
        if (Extensions.Count > 0)
        {
            var extensions = new JsonArray();
            foreach (var e in Extensions)
                extensions.Add(new JsonObject
                {
                    ["id"] = e.Id, ["version"] = e.Version, ["name"] = e.Name, ["requires_plugin"] = e.RequiresPlugin,
                    ["capabilities"] = e.Capabilities.ToString(),
                });
            root["extensions"] = extensions;
        }
        if (FaultCount > 0)
        {
            var recent = new JsonArray();
            foreach (var f in Faults)
                recent.Add(new JsonObject
                {
                    ["slot"] = f.Slot.ToString(), ["type"] = f.ExtensionType?.FullName, ["member"] = f.Member, ["action"] = f.Action,
                    ["internal"] = f.IsInternal, ["exception"] = f.Exception?.GetType().FullName, ["message"] = f.Exception?.Message,
                });
            root["extension_faults"] = new JsonObject { ["count"] = FaultCount, ["recent"] = recent };
        }
        if (Arrivals.Count > 0)
        {
            var arrivals = new JsonArray();
            foreach (var a in Arrivals)
                arrivals.Add(new JsonObject { ["device"] = a.Device, ["count"] = a.Count, ["average_per_second"] = Math.Round(a.AverageRate, 2), ["kind"] = "measured_event_arrival" });
            root["event_arrivals"] = arrivals;
        }
        if (Hardware != null)
        {
            var controls = new JsonArray();
            foreach (var s in Hardware.Sorted())
                controls.Add(new JsonObject
                {
                    ["control"] = s.Name, ["analog"] = s.IsAnalog, ["samples"] = s.Samples,
                    ["measured_sample_rate"] = Math.Round(s.SampleRate, 2), ["peak_rate"] = Math.Round(s.PeakRate, 2),
                    ["min"] = JsonIO.ToArray(s.Min), ["max"] = JsonIO.ToArray(s.Max), ["rest"] = JsonIO.ToArray(s.RestMean), ["noise"] = JsonIO.ToArray(s.RestNoise),
                    ["drift"] = s.Drift, ["jitter"] = s.Jitter,
                });
            var findings = new JsonArray();
            foreach (var f in Hardware.Findings()) findings.Add(f);
            root["hardware"] = new JsonObject { ["controls"] = controls, ["findings"] = findings };
        }
        if (Calibrations.Count > 0)
        {
            var calibrations = new JsonArray();
            foreach (var c in Calibrations)
            {
                var axes = new JsonArray();
                foreach (var a in c.Axes) axes.Add(a);
                calibrations.Add(new JsonObject
                {
                    ["target"] = c.Target.ToString(), ["device"] = c.Device, ["axes"] = axes, ["rest"] = JsonIO.ToArray(c.Rest), ["noise"] = JsonIO.ToArray(c.Noise),
                    ["min"] = JsonIO.ToArray(c.Min), ["max"] = JsonIO.ToArray(c.Max), ["coverage"] = c.Coverage, ["drift"] = c.Drift,
                    ["suggested_deadzone"] = c.SuggestedDeadzone, ["inverted"] = c.Inverted,
                });
            }
            root["calibrations"] = calibrations;
        }
        return root.ToJsonString(JsonIO.Indented);
    }

    /// <summary>Saves the report: JSON when the path ends in ".json", text otherwise.</summary>
    public Error Save(string path)
    {
        return TextFiles.Write(path, path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? ToJson() : ToText());
    }

    /// <inheritdoc/>
    public override string ToString() => ToText();
}
