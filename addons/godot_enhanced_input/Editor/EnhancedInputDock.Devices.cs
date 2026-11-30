#if TOOLS
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The dock's Devices tab: hardware identification, what the hardware has and what the driver lets Godot use,
/// a live drawing of the device (<see cref="DeviceVisualizer"/>), measured characteristics, output testing, the
/// generic control table and the diagnostics report.
/// </summary>
public partial class EnhancedInputDock
{
    private const string DevicesTabName = "Devices";

    private Control BuildDevicesTab()
    {
        int width = EditorInterface.Singleton.GetEditorSettings()?.GetProjectMetadata(SettingsSection, "devices_split", 250).AsInt32() ?? 250;
        var split = new HSplitContainer { Name = DevicesTabName, SplitOffsets = new[] { width } };
        var left = new VBoxContainer { CustomMinimumSize = new Vector2(210, 0) };
        T.DeviceList = new ItemList { Name = "ToolsDeviceList", SizeFlagsVertical = SizeFlags.ExpandFill };
        T.DeviceList.ItemSelected += i => SelectPad(T.DeviceList.GetItemMetadata((int)i).AsInt32());
        left.AddChild(T.DeviceList);
        split.AddChild(left);

        var scroll = new ScrollContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(box);
        split.AddChild(scroll);

        // Who it is.
        var head = new HBoxContainer();
        var titles = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        T.DeviceName = new Label { Name = "ToolsDeviceName", Text = "Select a device" };
        T.DeviceName.AddThemeFontSizeOverride("font_size", 18);
        titles.AddChild(T.DeviceName);
        T.DeviceInfo = new Label { Name = "ToolsDeviceInfo", ClipText = true, MouseFilter = MouseFilterEnum.Pass, Modulate = new Color(1, 1, 1, 0.7f) };
        titles.AddChild(T.DeviceInfo);
        head.AddChild(titles);
        T.DeviceChip = new Label { Name = "ToolsDeviceChip", VerticalAlignment = VerticalAlignment.Center, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        head.AddChild(T.DeviceChip);
        var report = new MenuButton { Text = "Report", Icon = Icon("Save"), Flat = false, SizeFlagsVertical = SizeFlags.ShrinkCenter, TooltipText = "The diagnostics report: devices, controls, measurements, calibrations" };
        report.GetPopup().AddItem("Export report…", 0);
        report.GetPopup().AddItem("Copy report", 1);
        report.GetPopup().IdPressed += OnReportMenu;
        head.AddChild(report);
        box.AddChild(head);
        box.AddChild(new HSeparator());

        // The device, drawn live, next to what it can do.
        var row = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        T.Visualizer = new DeviceVisualizer { Name = "ToolsVisualizer", SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(420, 280) };
        row.AddChild(T.Visualizer);
        var caps = new VBoxContainer { Name = "ToolsCapabilities", CustomMinimumSize = new Vector2(300, 0) };
        T.Capabilities = caps;
        row.AddChild(caps);
        box.AddChild(row);

        // What was measured.
        var measureRow = new HBoxContainer();
        measureRow.AddChild(Heading("Measured"));
        T.MonitorOn = new CheckButton { Name = "ToolsMonitorOn", Text = "Measure", ButtonPressed = true, TooltipText = "Measure drift, noise, range and arrival rate of every control while this tab is open" };
        measureRow.AddChild(T.MonitorOn);
        measureRow.AddChild(ToolButton("Clear", "Forget what was measured", ClearMeasurements, "Clear"));
        box.AddChild(measureRow);
        T.MeasuredCards = new HBoxContainer { Name = "ToolsMeasuredCards" };
        box.AddChild(T.MeasuredCards);
        T.Findings = new Label { Name = "ToolsFindings", AutowrapMode = TextServer.AutowrapMode.WordSmart, Text = "", Visible = false };
        T.Findings.AddThemeColorOverride("font_color", WarningColor);
        box.AddChild(T.Findings);

        // Output testing (pads).
        box.AddChild(BuildOutputTesting());

        // Every control of the layout: the generic view, always there.
        var controlsHead = new HBoxContainer();
        T.ControlsToggle = new Button { Name = "ToolsControlsToggle", Text = "▸ Controls", Flat = true, ToggleMode = true, ButtonPressed = ViewSetting("devices_controls", false), TooltipText = "Every control the device's layout describes, with its path and measurements" };
        T.ControlsToggle.Toggled += OnControlsToggled;
        controlsHead.AddChild(T.ControlsToggle);
        box.AddChild(controlsHead);
        T.ControlTree = new Tree { Name = "ToolsControlTree", Columns = 6, ColumnTitlesVisible = true, HideRoot = true, CustomMinimumSize = new Vector2(0, 220), SelectMode = Tree.SelectModeEnum.Row };
        string[] columns = { "Control", "Path", "Kind", "Range", "Rate", "Rest ± noise  [reached]" };
        int[] widths = { 140, 150, 72, 80, 70, 200 };
        for (int i = 0; i < columns.Length; i++)
        {
            T.ControlTree.SetColumnTitle(i, columns[i]);
            T.ControlTree.SetColumnExpand(i, i is 0 or 1 or 5);
            T.ControlTree.SetColumnClipContent(i, true);
            T.ControlTree.SetColumnCustomMinimumWidth(i, widths[i]);
        }
        T.ControlTree.SetColumnExpandRatio(5, 2);
        T.ControlTree.ItemActivated += () =>
        {
            var path = T.ControlTree.GetSelected()?.GetText(1);
            if (!string.IsNullOrEmpty(path) && SelectedBinding() != null) { _pathEdit.Text = path; ApplyPath(path); }
        };
        T.ControlTree.TooltipText = "Each control the device offers (double-click: use its path for the selected mapping). The rate is how often changed values arrived — a lower bound, not the hardware polling rate.";
        box.AddChild(T.ControlTree);
        OnControlsToggled(T.ControlsToggle.ButtonPressed);
        return split;
    }

    private void OnControlsToggled(bool on)
    {
        SaveViewSetting("devices_controls", on);
        if (T.ControlsToggle != null) T.ControlsToggle.Text = (on ? "▾" : "▸") + " Controls";
        if (T.ControlTree != null) T.ControlTree.Visible = on;
    }

    private bool DevicesShown => _tabs != null && IsVisibleInTree() && _tabs.GetCurrentTabControl()?.Name == DevicesTabName;

    private void OnReportMenu(long id)
    {
        if (id == 0)
        {
            ExportReport();
            return;
        }
        DisplayServer.ClipboardSet(BuildReport().ToText());
        SetStatus("Report copied.");
    }

    // ------------------------------------------------------------------
    //  Output testing
    // ------------------------------------------------------------------

    private Control BuildOutputTesting()
    {
        var output = new VBoxContainer { Name = "ToolsOutput" };
        T.Output = output;
        output.AddChild(Heading("Output testing"));
        var grid = new GridContainer { Columns = 3 };
        foreach (var (name, value, title) in new[] { ("ToolsWeak", 0.3, "Weak motor"), ("ToolsStrong", 0.6, "Strong motor") })
        {
            grid.AddChild(new Label { Text = title, CustomMinimumSize = new Vector2(110, 0) });
            var slider = new HSlider { Name = name, MinValue = 0, MaxValue = 1, Step = 0.05, Value = value, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            var percent = new Label { Text = $"{value * 100:0}%", CustomMinimumSize = new Vector2(48, 0), HorizontalAlignment = HorizontalAlignment.Right };
            slider.ValueChanged += v => percent.Text = $"{v * 100:0}%";
            grid.AddChild(slider);
            grid.AddChild(percent);
            if (name == "ToolsWeak") T.Weak = slider;
            else T.Strong = slider;
        }
        output.AddChild(grid);

        var rumbleRow = new HBoxContainer();
        rumbleRow.AddChild(new Label { Text = "Duration" });
        T.Seconds = new SpinBox { Name = "ToolsSeconds", MinValue = 0.05, MaxValue = 5, Step = 0.05, Value = 0.4, TooltipText = "How long to rumble" };
        rumbleRow.AddChild(T.Seconds);
        rumbleRow.AddChild(new Label { Text = "s" });
        var rumble = new Button { Text = "Rumble", Icon = Icon("AudioStreamPlayer") };
        rumble.Pressed += () => { if (_selectedPad >= 0) { Tester.Rumble(_selectedPad, (float)T.Weak.Value, (float)T.Strong.Value, (float)T.Seconds.Value); ShowOutputLog(); } };
        rumbleRow.AddChild(rumble);
        rumbleRow.AddChild(new VSeparator());
        T.Patterns = new OptionButton { Name = "ToolsPatterns" };
        foreach (var (name, _) in OutputTester.Patterns) T.Patterns.AddItem(name);
        rumbleRow.AddChild(T.Patterns);
        var play = new Button { Text = "Play pattern" };
        play.Pressed += () =>
        {
            if (_selectedPad < 0) return;
            Tester.PlayDirect(OutputTester.Patterns[T.Patterns.Selected].Effect, _selectedPad);
            ShowOutputLog();
        };
        rumbleRow.AddChild(play);
        var stop = new Button { Text = "Stop" };
        stop.Pressed += () => { if (_selectedPad >= 0) { Tester.Stop(_selectedPad); T.CycleLight.ButtonPressed = false; ShowOutputLog(); } };
        rumbleRow.AddChild(stop);
        output.AddChild(rumbleRow);

        var lightRow = new HBoxContainer { Name = "ToolsLightRow" };
        lightRow.AddChild(new Label { Text = "Controller light", CustomMinimumSize = new Vector2(110, 0) });
        foreach (var color in new[] { new Color(0.2f, 0.45f, 1f), new Color(0.95f, 0.25f, 0.25f), new Color(0.2f, 0.8f, 0.35f), new Color(0.65f, 0.35f, 0.95f), Colors.White })
        {
            var swatch = new Button { CustomMinimumSize = new Vector2(28, 24), TooltipText = "Set the light to this colour" };
            var style = new StyleBoxFlat { BgColor = color, CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 };
            swatch.AddThemeStyleboxOverride("normal", style);
            swatch.AddThemeStyleboxOverride("hover", style);
            swatch.AddThemeStyleboxOverride("pressed", style);
            swatch.Pressed += () => SetLight(color);
            lightRow.AddChild(swatch);
        }
        _lightColor = new ColorPickerButton { Color = Colors.Blue, CustomMinimumSize = new Vector2(48, 0), TooltipText = "Any colour" };
        _lightColor.ColorChanged += SetLight;
        lightRow.AddChild(_lightColor);
        T.CycleLight = new CheckButton { Name = "ToolsCycleLight", Text = "Cycle" };
        T.CycleLight.Toggled += on => Tester.CycleLight(on && _selectedPad >= 0 && Input.HasJoyLight(_selectedPad) ? _selectedPad : -1);
        lightRow.AddChild(T.CycleLight);
        output.AddChild(lightRow);
        output.AddChild(new Label { Text = "These send real commands to the selected controller.", Modulate = new Color(1, 1, 1, 0.55f) });
        return output;
    }

    private void SetLight(Color color)
    {
        if (_selectedPad < 0 || !Input.HasJoyLight(_selectedPad)) return;
        Tester.SetLight(_selectedPad, color);
        ShowOutputLog();
    }

    private void ShowOutputLog()
    {
        if (Tester.Log.Count > 0) SetStatus(Tester.Log[^1]);
    }

    // ------------------------------------------------------------------
    //  Picking a device
    // ------------------------------------------------------------------

    /// <summary>Lists the connected pads by name, then the keyboard and mouse, touch and pen.</summary>
    private void RefreshPads()
    {
        var list = T.DeviceList;
        if (list == null) return;
        list.Clear();
        var pads = Input.GetConnectedJoypads();
        foreach (int device in pads)
            list.SetItemMetadata(list.AddItem(CalibrationWizard.DeviceLabel(device), Icon("JoyButton") ?? Icon("InputEventJoypadButton")), device);
        if (pads.Count == 0)
        {
            list.AddItem("No controllers connected");
            list.SetItemMetadata(0, NoDeviceItem);
            list.SetItemDisabled(0, true);
        }
        foreach (var (item, name, icon) in new[] { (KeyboardMouseItem, "Keyboard and mouse", "Keyboard"), (TouchItem, "Touchscreen", "InputEventScreenTouch"), (PenItem, "Pen", "Edit") })
            list.SetItemMetadata(list.AddItem(name, Icon(icon)), item);
        // Keep the device inspected; when it is gone (or nothing was picked yet), the first pad, else the keyboard and mouse.
        int pick = T.Inspected;
        if (pick >= 0 ? !pads.Contains(pick) : pick == -1) pick = pads.Count > 0 ? pads[0] : KeyboardMouseItem;
        SelectPad(pick);
    }

    private void SelectPad(int device)
    {
        if (device == NoDeviceItem) return;
        T.Inspected = device;
        _selectedPad = device >= 0 ? device : -1;
        if (T.Wizard != null && device >= 0) T.Wizard.Device = device;
        var list = T.DeviceList;
        for (int i = 0; i < (list?.ItemCount ?? 0); i++)
            if (list.GetItemMetadata(i).AsInt32() == device && !list.IsSelected(i)) list.Select(i);
        if (T.Output != null) T.Output.Visible = device >= 0;
        if (T.Visualizer != null)
        {
            T.Visualizer.Joypad = device >= 0 ? device : -1;
            T.Visualizer.View = device switch { TouchItem => DeviceView.Touch, PenItem => DeviceView.Pen, KeyboardMouseItem => DeviceView.KeyboardMouse, _ => DeviceView.Auto };
        }
        RefreshInspector();
        ShowIdentity(device);
        ShowCapabilities(device);
        UpdateMeasured();
    }

    private void ShowIdentity(int device)
    {
        if (T.DeviceName == null) return;
        T.DeviceChip.Text = "";
        if (device < 0)
        {
            T.DeviceName.Text = device switch { KeyboardMouseItem => "Keyboard and mouse", TouchItem => "Touchscreen", PenItem => "Pen", _ => "" };
            T.DeviceInfo.Text = device switch
            {
                KeyboardMouseItem => "Keys by physical position, mouse buttons, movement and wheel",
                TouchItem => "Fingers, drags and gestures",
                PenItem => "Pressure, tilt, eraser; hovering where the tablet reports it",
                _ => "",
            };
            T.DeviceInfo.TooltipText = T.DeviceInfo.Text;
            return;
        }
        var family = ControllerDetection.Detect(device);
        var (vendor, product) = ControllerDetection.ReadIds(device);
        T.DeviceName.Text = ControllerDetection.DisplayName(family) is { Length: > 0 } model && family is not (ControllerFamily.Unknown or ControllerFamily.Generic) ? model : Input.GetJoyName(device);
        T.DeviceInfo.Text = $"{Input.GetJoyName(device)} · Device #{device} · USB {vendor:X4}:{product:X4} · {ControllerDetection.StyleOf(family)} prompts";
        T.DeviceInfo.TooltipText = $"{ControllerDetection.DisplayName(family)}   ({family}, prompts: {ControllerDetection.StyleOf(family)})\nName: {Input.GetJoyName(device)}\nGUID: {Input.GetJoyGuid(device)}\nUSB: {vendor:X4}:{product:X4}\nRole (guessed from its name): {InputDeviceInfo.GuessJoypadRole(Input.GetJoyName(device))}\nGodot maps it to the standard layout: {(Input.IsJoyKnown(device) ? "yes" : "no")}";
        T.DeviceChip.Text = "● Connected";
        T.DeviceChip.AddThemeColorOverride("font_color", new Color(0.4f, 0.85f, 0.45f));
        if (_lightColor != null) _lightColor.Disabled = !Input.HasJoyLight(device);
    }

    /// <summary>What the hardware has, next to what the driver lets Godot use here — they differ (a DualSense's adaptive triggers exist but Godot cannot drive them).</summary>
    private void ShowCapabilities(int device)
    {
        var box = T.Capabilities;
        if (box == null) return;
        foreach (Node child in box.GetChildren())
        {
            box.RemoveChild(child);
            child.QueueFree();
        }
        box.AddChild(Heading("Capabilities"));
        if (device < 0)
        {
            string[] lines = device switch
            {
                KeyboardMouseItem => new[] { "Keys by physical position, key labels, Unicode text", "Mouse buttons 1–9, movement, velocity, wheel (also horizontal)", "Rollover: tested on the left — hold keys" },
                TouchItem => new[] { "Up to as many fingers as the screen reports", "Drags with velocity; pinch, pan and rotate gestures" },
                PenItem => new[] { "Pressure 0…1, tilt, eraser end", "Hovering where the tablet reports it" },
                _ => Array.Empty<string>(),
            };
            foreach (var line in lines) box.AddChild(new Label { Text = "✓ " + line, AutowrapMode = TextServer.AutowrapMode.WordSmart });
            return;
        }
        var family = ControllerDetection.Detect(device);
        var hardware = ControllerDetection.HardwareFeatures(family);
        var usable = ControllerDetection.AvailableFeatures(device, family);
        var grid = new GridContainer { Columns = 3 };
        grid.AddChild(new Label { Text = "", CustomMinimumSize = new Vector2(150, 0) });
        grid.AddChild(new Label { Text = "Hardware", TooltipText = "What this model has (from its family)", Modulate = new Color(1, 1, 1, 0.65f) });
        grid.AddChild(new Label { Text = "Usable here", TooltipText = "What the driver and Godot let you use on this machine", Modulate = new Color(1, 1, 1, 0.65f) });
        AddCapability(grid, "Buttons and axes", true, true);
        foreach (ControllerFeatures feature in Enum.GetValues(typeof(ControllerFeatures)))
        {
            if (feature == ControllerFeatures.None) continue;
            bool has = (hardware & feature) != 0, use = (usable & feature) != 0;
            if (!has && !use) continue;
            AddCapability(grid, Spaced(feature.ToString()), has, use);
        }
        box.AddChild(grid);
        if (Input.HasJoyMotionSensors(device))
        {
            // Godot 4.8 calibrates pad gyroscopes itself (automatically by default).
            bool auto = Input.IsJoyMotionSensorsAutoCalibrationEnabled(device);
            box.AddChild(new Label
            {
                Text = auto ? "Gyroscope: Godot calibrates it automatically" : Input.IsJoyMotionSensorsCalibrated(device) ? "Gyroscope: calibrated by Godot" : "Gyroscope: not calibrated by Godot",
                TooltipText = "With Godot's calibration on, do not add a GyroCalibrationModifier: it would correct the gyroscope twice.",
                MouseFilter = MouseFilterEnum.Pass,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                Modulate = new Color(1, 1, 1, 0.7f),
            });
        }
        if (Input.GetJoyNumTouchpads(device) > 0)
            box.AddChild(new Label { Text = $"Touchpad: {Input.GetJoyNumTouchpads(device)} reporting fingers (pad:touchpad/position)", AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1, 1, 1, 0.7f) });
        if (hardware == ControllerFeatures.None)
            box.AddChild(new Label { Text = "Model not recognised: only what Godot reports is shown.", AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1, 1, 1, 0.6f) });
    }

    private void AddCapability(GridContainer grid, string name, bool hardware, bool usable)
    {
        grid.AddChild(new Label { Text = name });
        foreach (bool on in new[] { hardware, usable })
        {
            var mark = new Label { Text = on ? "✓" : "—", HorizontalAlignment = HorizontalAlignment.Center };
            mark.AddThemeColorOverride("font_color", on ? new Color(0.4f, 0.85f, 0.45f) : DimColor);
            grid.AddChild(mark);
        }
    }

    /// <summary>"TriggerRumble" → "Trigger rumble", "HDHaptics" → "HD haptics".</summary>
    private static string Spaced(string name)
    {
        var words = new List<string>();
        int start = 0;
        for (int i = 1; i < name.Length; i++)
        {
            bool lowerToUpper = char.IsLower(name[i - 1]) && char.IsUpper(name[i]);
            bool acronymEnd = char.IsUpper(name[i - 1]) && char.IsUpper(name[i]) && i + 1 < name.Length && char.IsLower(name[i + 1]);
            if (!lowerToUpper && !acronymEnd) continue;
            words.Add(name[start..i]);
            start = i;
        }
        words.Add(name[start..]);
        for (int i = 1; i < words.Count; i++)
            if (words[i].Length > 1 && !char.IsUpper(words[i][1])) words[i] = char.ToLowerInvariant(words[i][0]) + words[i][1..];
        return string.Join(" ", words);
    }

    // ------------------------------------------------------------------
    //  Measured characteristics
    // ------------------------------------------------------------------

    /// <summary>Feeds every event to the hardware monitor while the Devices tab is shown.</summary>
    private void ObserveForDiagnostics(InputEvent @event)
    {
        if (!DevicesShown || T.MonitorOn == null || !T.MonitorOn.ButtonPressed) return;
        T.Monitor.Observe(@event, Time.GetTicksUsec());
    }

    private void ClearMeasurements()
    {
        T.Monitor.Clear();
        T.Visualizer?.ResetMeasurements();
        RefreshInspector();
        UpdateMeasured();
    }

    private static string Percent(float fraction) => (fraction * 100f).ToString("0.##", CultureInfo.InvariantCulture) + "%";

    /// <summary>The measured cards: stick drift, estimated resolution and circularity for pads; rollover for the keyboard.</summary>
    private void UpdateMeasured()
    {
        var cards = T.MeasuredCards;
        if (cards == null) return;
        var items = new List<(string Title, string Value, string Tip)>();
        var v = T.Visualizer;
        if (_selectedPad >= 0 && v != null)
        {
            foreach (var (name, stick) in new[] { ("Left stick", v.LeftStick), ("Right stick", v.RightStick) })
            {
                items.Add(($"{name} drift", stick.RestSamples < 10 ? "let go" : Percent(stick.Drift),
                    "How far the stick rests from the centre, as a share of its full travel (measured while it rests)."));
                float coverage = stick.EdgeCoverage;
                items.Add(($"{name} circularity", stick.CircularityError < 0f || coverage < 0.95f ? $"— ({coverage:P0} covered)" : Percent(stick.CircularityError),
                    $"How far the outline the stick reaches is from a circle. Rotate it around its edge: it is measured once 95 % of the directions are reached ({coverage:P0} so far)."));
            }
            int bits = Math.Max(v.LeftStick.ResolutionBits, v.RightStick.ResolutionBits);
            items.Add(("Resolution (est.)", bits == 0 ? "move slowly" : $"≈ {bits} bits",
                "Estimated effective resolution, from the smallest step a stick reported (a lower bound if it moved coarsely). The driver does not report the hardware's resolution."));
        }
        else if (_selectedPad < 0 && T.Inspected == KeyboardMouseItem && v != null)
        {
            items.Add(("Keys held", v.KeysHeld.Count.ToString(CultureInfo.InvariantCulture), "Keys held now"));
            items.Add(("Most keys at once", v.MostKeysHeld.ToString(CultureInfo.InvariantCulture), "Rollover: the most keys the keyboard reported held at the same time"));
        }
        while (cards.GetChildCount() > items.Count)
        {
            var last = cards.GetChild(cards.GetChildCount() - 1);
            cards.RemoveChild(last);
            last.QueueFree();
        }
        while (cards.GetChildCount() < items.Count) cards.AddChild(MeasuredCard());
        for (int i = 0; i < items.Count; i++)
        {
            var card = (PanelContainer)cards.GetChild(i);
            var column = card.GetChild(0);
            ((Label)column.GetChild(0)).Text = items[i].Title;
            ((Label)column.GetChild(1)).Text = items[i].Value;
            card.TooltipText = items[i].Tip;
        }
        cards.Visible = items.Count > 0;

        if (T.Findings != null)
        {
            var findings = InspectedFindings();
            T.Findings.Text = string.Join("\n", findings);
            T.Findings.Visible = findings.Count > 0;
        }
    }

    /// <summary>The findings about the device inspected (a pad's own controls; the keyboard, mouse, touch or pen's).</summary>
    private List<string> InspectedFindings()
    {
        int inspected = T.Inspected;
        return T.Monitor.Findings(s => inspected >= 0
            ? s.Key.IsJoypad && s.Key.Device == inspected
            : !s.Key.IsJoypad && inspected switch
            {
                PenItem => s.Key.Kind is RawKind.PenPressure or RawKind.PenTilt or RawKind.PenEraser,
                TouchItem => s.Key.Kind.ToString().StartsWith("Touch", StringComparison.Ordinal),
                _ => s.Key.Kind is not (RawKind.PenPressure or RawKind.PenTilt or RawKind.PenEraser),
            });
    }

    private static PanelContainer MeasuredCard()
    {
        var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var style = new StyleBoxFlat { BgColor = new Color(1, 1, 1, 0.05f), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 };
        style.SetContentMarginAll(6);
        panel.AddThemeStyleboxOverride("panel", style);
        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Pass };
        column.AddChild(new Label { Modulate = new Color(1, 1, 1, 0.65f), MouseFilter = MouseFilterEnum.Pass, ClipText = true });
        var value = new Label { MouseFilter = MouseFilterEnum.Pass, ClipText = true };
        value.AddThemeFontSizeOverride("font_size", 16);
        column.AddChild(value);
        panel.AddChild(column);
        return panel;
    }
}
#endif
