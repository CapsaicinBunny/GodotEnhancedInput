#if TOOLS
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The dock's Devices workspace: the devices connected now and every model of the <see cref="DeviceCatalog"/>, a
/// live drawing of the device (<see cref="DeviceVisualizer"/>; a preview at rest for a model that is not connected),
/// what the hardware has next to what the driver lets Godot use, measured characteristics, every control of its
/// layout, output testing, its prompt glyphs and the diagnostics report.
/// </summary>
public partial class EnhancedInputDock
{
    private const string DevicesTabName = "Devices";
    private const int ModelItem = -13;
    private const int AllGroups = 100;

    private Control BuildDevicesTab()
    {
        var page = _ui.Column(0);
        page.Name = DevicesTabName;

        var (bar, row) = _ui.Toolbar();
        row.AddChild(ToolButton(_ui.Button("Refresh", RefreshPads, "Reload", "List the connected devices again.")));
        T.MonitorOn = new CheckButton { Name = "ToolsMonitorOn", Text = "Measure", ButtonPressed = true, TooltipText = "Measure drift, noise, range and arrival rate of every control while this workspace is open" };
        row.AddChild(T.MonitorOn);
        row.AddChild(ToolButton(_ui.Button("Clear measurements", ClearMeasurements, "Clear", "Forget what was measured")));
        row.AddChild(DockUi.Spacer());
        var report = ToolButton(new MenuButton { Text = "Export report", Icon = Icon("Save"), TooltipText = "The diagnostics report: devices, controls, measurements, calibrations" });
        report.GetPopup().AddItem("Export report…", 0);
        report.GetPopup().AddItem("Copy report", 1);
        report.GetPopup().IdPressed += OnReportMenu;
        row.AddChild(report);
        page.AddChild(bar);

        page.AddChild(_ui.ThreePane(BuildDeviceList(), BuildDeviceDetails(), null, "devices", leftWidth: 230));
        page.GetChild<Control>(1).SizeFlagsVertical = SizeFlags.ExpandFill;
        return page;
    }

    private Control BuildDeviceList()
    {
        var (scroll, body) = _ui.ScrollPane(_ui.Pane);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        body.AddChild(_ui.Subheading("Device layouts"));
        T.DeviceSearch = new LineEdit { Name = "ToolsDeviceSearch", PlaceholderText = "Find a device…", ClearButtonEnabled = true };
        T.DeviceSearch.TextChanged += _ => RefreshPads();
        body.AddChild(T.DeviceSearch);
        T.DeviceGroupFilter = new OptionButton { Name = "ToolsDeviceGroup", FitToLongestItem = false };
        T.DeviceGroupFilter.AddItem("All", AllGroups);   // an id of its own: −1 would make Godot number it 0, the first group
        foreach (var group in Enum.GetValues<DeviceGroup>()) T.DeviceGroupFilter.AddItem(DeviceCatalog.TitleOf(group), (int)group);
        T.DeviceGroupFilter.ItemSelected += _ => RefreshPads();
        body.AddChild(T.DeviceGroupFilter);
        T.DeviceList = new Tree { Name = "ToolsDeviceList", HideRoot = true, SelectMode = Tree.SelectModeEnum.Single, SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, _ui.Px(300)), ScrollVerticalEnabled = false };
        T.DeviceList.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        T.DeviceList.AddThemeStyleboxOverride("selected", _ui.Box(_ui.Selection, radius: 4));
        T.DeviceList.AddThemeStyleboxOverride("selected_focus", _ui.Box(_ui.Selection, _ui.Accent with { A = 0.5f }, radius: 4));
        T.DeviceList.ItemSelected += OnDeviceListSelected;
        body.AddChild(T.DeviceList);
        body.AddChild(_ui.Rule());
        body.AddChild(_ui.MutedLabel("Connected devices are measured live. A model that is not connected is previewed at rest, from what the plugin knows about it.", small: true, wrap: true));
        return scroll;
    }

    private Control BuildDeviceDetails()
    {
        var (scroll, box) = _ui.ScrollPane();
        box.AddThemeConstantOverride("separation", _ui.Px(12));

        // Who it is.
        var head = _ui.Row(10);
        var titles = _ui.Column(2);
        titles.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        T.DeviceName = _ui.Heading("Select a device");
        T.DeviceName.Name = "ToolsDeviceName";
        titles.AddChild(T.DeviceName);
        T.DeviceInfo = _ui.MutedLabel(string.Empty);
        T.DeviceInfo.Name = "ToolsDeviceInfo";
        T.DeviceInfo.ClipText = true;
        T.DeviceInfo.MouseFilter = MouseFilterEnum.Pass;
        titles.AddChild(T.DeviceInfo);
        head.AddChild(titles);
        T.DeviceChip = new Label { Name = "ToolsDeviceChip", VerticalAlignment = VerticalAlignment.Center, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        head.AddChild(T.DeviceChip);
        box.AddChild(head);

        // The device, drawn live, next to what it can do (one above the other when the dock is narrow).
        var row = new HFlowContainer();
        row.AddThemeConstantOverride("h_separation", _ui.Px(12));
        row.AddThemeConstantOverride("v_separation", _ui.Px(12));
        var visual = _ui.Card("Control visualization", out var visualBody);
        visual.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        visual.SizeFlagsStretchRatio = 1.4f;
        visual.CustomMinimumSize = new Vector2(_ui.Px(340), 0);
        T.Visualizer = new DeviceVisualizer { Name = "ToolsVisualizer", SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(_ui.Px(300), _ui.Px(250)), Palette = ToolPalette() };
        visualBody.AddChild(T.Visualizer);
        row.AddChild(visual);
        var caps = _ui.Card("Capabilities", out var capsBody);
        caps.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        caps.CustomMinimumSize = new Vector2(_ui.Px(280), 0);
        capsBody.Name = "ToolsCapabilities";
        T.Capabilities = capsBody;
        row.AddChild(caps);
        box.AddChild(row);

        // What was measured.
        T.MeasuredCards = _ui.Row(8);
        T.MeasuredCards.Name = "ToolsMeasuredCards";
        box.AddChild(T.MeasuredCards);
        T.Findings = new Label { Name = "ToolsFindings", AutowrapMode = TextServer.AutowrapMode.WordSmart, Text = "", Visible = false };
        T.Findings.AddThemeColorOverride("font_color", _ui.Warning);
        box.AddChild(T.Findings);

        // Every control of the layout.
        box.AddChild(_ui.Card("Controls", out var controlsBody));
        T.ControlTree = new Tree { Name = "ToolsControlTree", Columns = 6, ColumnTitlesVisible = true, HideRoot = true, CustomMinimumSize = new Vector2(0, _ui.Px(220)), SelectMode = Tree.SelectModeEnum.Row };
        string[] columns = { "Control", "Path", "Kind", "Range", "Rate", "Rest ± noise  [reached]" };
        int[] widths = { 140, 150, 72, 80, 70, 200 };
        for (int i = 0; i < columns.Length; i++)
        {
            T.ControlTree.SetColumnTitle(i, columns[i]);
            T.ControlTree.SetColumnTitleAlignment(i, HorizontalAlignment.Left);
            T.ControlTree.SetColumnExpand(i, i is 0 or 1 or 5);
            T.ControlTree.SetColumnClipContent(i, true);
            T.ControlTree.SetColumnCustomMinimumWidth(i, _ui.Px(widths[i]));
        }
        T.ControlTree.SetColumnExpandRatio(5, 2);
        // A flat table, as in Live Input: quiet column titles, the selection in the accent.
        DiagnosticsUi.As(T.ControlTree, "tree");
        DiagnosticsUi.Style(T.ControlTree, ToolPalette(), _ui.BaseFontSize, _ui.BoldFont, null);
        T.ControlTree.ItemActivated += () =>
        {
            var path = T.ControlTree.GetSelected()?.GetText(1);
            if (!string.IsNullOrEmpty(path) && SelectedBinding() != null) { _pathEdit.Text = path; ApplyPath(path); }
        };
        T.ControlTree.TooltipText = "Each control the device offers (double-click: use its path for the selected mapping). The rate is how often changed values arrived — a lower bound, not the hardware polling rate.";
        controlsBody.AddChild(T.ControlTree);

        // Output testing (connected pads).
        box.AddChild(BuildOutputTesting());

        // The prompt glyphs of a family.
        var family = new OptionButton { Name = "ToolsPromptFamily", FitToLongestItem = false, TooltipText = "The glyph family to preview" };
        foreach (var name in InputGlyphs.GetFamilies())
            if (name != InputGlyphs.FlairFamily) family.AddItem(name);
        family.ItemSelected += _ => ShowPromptPreview(null);
        T.PromptFamily = family;
        box.AddChild(_ui.Card("Prompt preview", out var promptBody, family));
        T.PromptGlyphs = new HFlowContainer { Name = "ToolsPromptGlyphs" };
        promptBody.AddChild(T.PromptGlyphs);
        promptBody.AddChild(_ui.MutedLabel("The family's glyphs as prompts draw them (the dock's glyph settings). A mapping's own glyph is set in Mappings.", small: true, wrap: true));
        return scroll;
    }

    /// <summary>A quiet toolbar button (no frame until hovered), as the diagnostics workspaces draw them.</summary>
    private TButton ToolButton<TButton>(TButton button) where TButton : Button
    {
        DiagnosticsUi.As(button, "tool");
        DiagnosticsUi.Style(button, ToolPalette(), _ui.BaseFontSize, _ui.BoldFont, text => DockUi.Wrap(text));
        return button;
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
        var section = _ui.Card("Output testing", out var output);
        section.Name = "ToolsOutput";
        T.Output = section;
        var grid = new GridContainer { Columns = 3 };
        grid.AddThemeConstantOverride("h_separation", _ui.Px(12));
        foreach (var (name, value, title) in new[] { ("ToolsWeak", 0.3, "Weak motor"), ("ToolsStrong", 0.6, "Strong motor") })
        {
            grid.AddChild(new Label { Text = title, CustomMinimumSize = new Vector2(_ui.Px(110), 0) });
            var slider = new HSlider { Name = name, MinValue = 0, MaxValue = 1, Step = 0.05, Value = value, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            var percent = new Label { Text = $"{value * 100:0}%", CustomMinimumSize = new Vector2(_ui.Px(48), 0), HorizontalAlignment = HorizontalAlignment.Right };
            slider.ValueChanged += v => percent.Text = $"{v * 100:0}%";
            grid.AddChild(slider);
            grid.AddChild(percent);
            if (name == "ToolsWeak") T.Weak = slider;
            else T.Strong = slider;
        }
        output.AddChild(grid);

        var rumbleRow = _ui.Row(6);
        rumbleRow.AddChild(new Label { Text = "Duration" });
        T.Seconds = new SpinBox { Name = "ToolsSeconds", MinValue = 0.05, MaxValue = 5, Step = 0.05, Value = 0.4, TooltipText = "How long to rumble, in seconds" };
        rumbleRow.AddChild(T.Seconds);
        rumbleRow.AddChild(_ui.MutedLabel("s"));
        rumbleRow.AddChild(_ui.Button("Test rumble", () => { if (_selectedPad >= 0) { Tester.Rumble(_selectedPad, (float)T.Weak.Value, (float)T.Strong.Value, (float)T.Seconds.Value); ShowOutputLog(); } }, "AudioStreamPlayer"));
        rumbleRow.AddChild(new VSeparator());
        T.Patterns = new OptionButton { Name = "ToolsPatterns" };
        foreach (var (name, _) in OutputTester.Patterns) T.Patterns.AddItem(name);
        rumbleRow.AddChild(T.Patterns);
        rumbleRow.AddChild(_ui.Button("Play pattern", () =>
        {
            if (_selectedPad < 0) return;
            Tester.PlayDirect(OutputTester.Patterns[T.Patterns.Selected].Effect, _selectedPad);
            ShowOutputLog();
        }, "Play"));
        rumbleRow.AddChild(_ui.Button("Stop", () => { if (_selectedPad >= 0) { Tester.Stop(_selectedPad); T.CycleLight.ButtonPressed = false; ShowOutputLog(); } }, "Stop"));
        output.AddChild(rumbleRow);

        var lightRow = _ui.Row(6);
        lightRow.Name = "ToolsLightRow";
        lightRow.AddChild(new Label { Text = "Controller light", CustomMinimumSize = new Vector2(_ui.Px(110), 0) });
        lightRow.AddChild(DockUi.Spacer());
        foreach (var color in new[] { new Color(0.2f, 0.45f, 1f), new Color(0.95f, 0.25f, 0.25f), new Color(0.2f, 0.8f, 0.35f), new Color(0.65f, 0.35f, 0.95f), Colors.White })
        {
            var swatch = new Button { CustomMinimumSize = new Vector2(_ui.Px(28), _ui.Px(28)), TooltipText = "Set the light to this colour" };
            var style = _ui.Box(color, _ui.Line, radius: 14);
            swatch.AddThemeStyleboxOverride("normal", style);
            swatch.AddThemeStyleboxOverride("hover", _ui.Box(color, _ui.Text, radius: 14, borderWidth: 2));
            swatch.AddThemeStyleboxOverride("pressed", _ui.Box(color, _ui.Accent, radius: 14, borderWidth: 2));
            swatch.Pressed += () => SetLight(color);
            lightRow.AddChild(swatch);
        }
        _lightColor = new ColorPickerButton { Color = Colors.Blue, CustomMinimumSize = new Vector2(_ui.Px(40), _ui.Px(28)), TooltipText = "Any colour" };
        _lightColor.ColorChanged += SetLight;
        lightRow.AddChild(_lightColor);
        T.CycleLight = new CheckButton { Name = "ToolsCycleLight", Text = "Cycle" };
        T.CycleLight.Toggled += on => Tester.CycleLight(on && _selectedPad >= 0 && Input.HasJoyLight(_selectedPad) ? _selectedPad : -1);
        lightRow.AddChild(T.CycleLight);
        output.AddChild(lightRow);
        output.AddChild(_ui.Note("These send real commands to the selected controller; a controller only gets the outputs it has."));
        return section;
    }

    private void SetLight(Color color)
    {
        if (_selectedPad < 0 || !Input.HasJoyLight(_selectedPad)) return;
        Tester.SetLight(_selectedPad, color);
        if (T.Visualizer != null)
        {
            T.Visualizer.LightColor = color;
            T.Visualizer.QueueRedraw();
        }
        ShowOutputLog();
    }

    private void ShowOutputLog()
    {
        if (Tester.Log.Count > 0) SetStatus(Tester.Log[^1]);
    }

    // ------------------------------------------------------------------
    //  Picking a device
    // ------------------------------------------------------------------

    /// <summary>Lists the connected pads, then the catalogue by group (search and group filter applied).</summary>
    private void RefreshPads()
    {
        var list = T.DeviceList;
        if (list == null) return;
        list.Clear();
        T.RowModels.Clear();
        var root = list.CreateItem();
        var pads = Input.GetConnectedJoypads();
        var search = T.DeviceSearch?.Text.Trim() ?? string.Empty;
        int groupFilter = T.DeviceGroupFilter == null || T.DeviceGroupFilter.Selected < 0 ? AllGroups : T.DeviceGroupFilter.GetItemId(T.DeviceGroupFilter.Selected);
        if (groupFilter == AllGroups) groupFilter = -1;
        bool Match(string name) => search.Length == 0 || name.Contains(search, StringComparison.OrdinalIgnoreCase);
        var padIcon = Icon("JoyButton") ?? Icon("InputEventJoypadButton");

        var connectedFamilies = new HashSet<ControllerFamily>();
        var connected = pads.Where(p => Match(CalibrationWizard.DeviceLabel(p))).ToList();
        foreach (int device in pads) connectedFamilies.Add(ControllerDetection.Detect(device));
        if (connected.Count > 0 && groupFilter < 0)
        {
            DeviceGroupRow(root, "Connected");
            foreach (int device in connected)
            {
                var item = list.CreateItem(root);
                item.SetText(0, CalibrationWizard.DeviceLabel(device));
                item.SetIcon(0, padIcon);
                LimitIcon(item, 0);
                item.SetSuffix(0, "●");
                item.SetCustomColor(0, _ui.Text);
                item.SetMetadata(0, device);
                item.SetTooltipText(0, Input.GetJoyName(device));
            }
        }
        foreach (var group in Enum.GetValues<DeviceGroup>())
        {
            if (groupFilter >= 0 && (int)group != groupFilter) continue;
            var models = DeviceCatalog.Models.Where(m => m.Group == group && Match(m.Name)).ToList();
            if (models.Count == 0) continue;
            DeviceGroupRow(root, DeviceCatalog.TitleOf(group));
            foreach (var model in models)
            {
                var item = list.CreateItem(root);
                item.SetText(0, model.Name);
                item.SetIcon(0, model.View switch
                {
                    DeviceView.KeyboardMouse => Icon("Keyboard") ?? Icon("InputEventKey"),
                    DeviceView.Touch => Icon("InputEventScreenTouch"),
                    DeviceView.Pen => Icon("Edit"),
                    DeviceView.XR => Icon("XRController3D") ?? padIcon,
                    _ => padIcon,
                });
                LimitIcon(item, 0);
                if (model.Family != ControllerFamily.Unknown && connectedFamilies.Contains(model.Family))
                {
                    item.SetSuffix(0, "●");
                    item.SetTooltipText(0, "Connected now");
                }
                item.SetMetadata(0, ItemOf(model));
                T.RowModels[item] = model;
            }
        }
        for (var item = root.GetFirstChild(); item != null; item = item.GetNext())
            if (item.GetSuffix(0) == "●") item.SetCustomColor(0, _ui.Text);

        // Keep the device inspected; when it is gone (or nothing was picked yet), the first pad, else the keyboard and mouse.
        int pick = T.Inspected;
        if (pick >= 0 ? !pads.Contains(pick) : pick == -1 || (pick == ModelItem && T.InspectedModel == null))
            pick = pads.Count > 0 ? pads[0] : KeyboardMouseItem;
        if (pick == ModelItem) ShowModel(T.InspectedModel);
        else SelectPad(pick);
    }

    // The desktop models are the live keyboard and mouse, touch and pen views; the others are previews.
    private static int ItemOf(DeviceModel model) => model.View switch
    {
        DeviceView.KeyboardMouse => KeyboardMouseItem,
        DeviceView.Touch => TouchItem,
        DeviceView.Pen => PenItem,
        _ => ModelItem,
    };

    private void DeviceGroupRow(TreeItem root, string title)
    {
        var header = T.DeviceList.CreateItem(root);
        header.SetText(0, title.ToUpperInvariant());
        header.SetCustomColor(0, _ui.Muted);
        if (_ui.BoldFont != null) header.SetCustomFont(0, _ui.BoldFont);
        header.SetCustomFontSize(0, Mathf.RoundToInt(_ui.BaseFontSize * 0.8f));
        header.SetSelectable(0, false);
        header.SetMetadata(0, NoDeviceItem);
    }

    private void OnDeviceListSelected()
    {
        var item = T.DeviceList.GetSelected();
        if (item == null) return;
        int kind = item.GetMetadata(0).AsInt32();
        if (kind == ModelItem)
        {
            T.RowModels.TryGetValue(item, out var model);
            // A model that is connected now opens the connected pad, measured live.
            var pad = model == null ? -1 : Input.GetConnectedJoypads().FirstOrDefault(d => ControllerDetection.Detect(d) == model.Family && model.Family != ControllerFamily.Unknown, -1);
            if (pad >= 0) SelectPad(pad);
            else ShowModel(model);
            return;
        }
        SelectPad(kind);
    }

    private void SelectDeviceRow(Func<TreeItem, bool> match)
    {
        var list = T.DeviceList;
        for (var item = list?.GetRoot()?.GetFirstChild(); item != null; item = item.GetNext())
            if (match(item)) { if (!item.IsSelected(0)) item.Select(0); return; }
    }

    private void SelectPad(int device)
    {
        if (device == NoDeviceItem) return;
        T.Inspected = device;
        T.InspectedModel = null;
        _selectedPad = device >= 0 ? device : -1;
        if (T.Wizard != null && device >= 0) T.Wizard.Device = device;
        SelectDeviceRow(item => item.GetMetadata(0).AsInt32() == device && !T.RowModels.ContainsKey(item));
        if (T.Output != null) T.Output.Visible = device >= 0;
        if (T.Visualizer != null)
        {
            T.Visualizer.Model = null;
            T.Visualizer.Joypad = device >= 0 ? device : -1;
            T.Visualizer.View = device switch { TouchItem => DeviceView.Touch, PenItem => DeviceView.Pen, KeyboardMouseItem => DeviceView.KeyboardMouse, _ => DeviceView.Auto };
        }
        RefreshInspector();
        ShowIdentity(device);
        ShowCapabilities(device);
        UpdateMeasured();
        ShowPromptPreview(device >= 0 ? InputGlyphs.FamilyOf(ControllerDetection.StyleOf(ControllerDetection.Detect(device))) : device == TouchItem ? "touch" : "keyboard_mouse");
    }

    /// <summary>A catalogue model that is not connected: drawn at rest, with what the model has.</summary>
    private void ShowModel(DeviceModel model)
    {
        if (model == null) return;
        T.Inspected = ModelItem;
        T.InspectedModel = model;
        _selectedPad = -1;
        SelectDeviceRow(item => T.RowModels.TryGetValue(item, out var m) && m == model);
        if (T.Output != null) T.Output.Visible = false;
        if (T.Visualizer != null)
        {
            T.Visualizer.Joypad = -1;
            T.Visualizer.View = DeviceView.Auto;
            T.Visualizer.Model = model;
        }
        RefreshInspector();
        T.DeviceName.Text = model.Name;
        T.DeviceInfo.Text = $"{DeviceCatalog.TitleOf(model.Group)} · {model.Style} prompts · layout preview";
        T.DeviceInfo.TooltipText = model.Description;
        SetDeviceChip(false);
        ShowCapabilities(ModelItem);
        UpdateMeasured();
        ShowPromptPreview(model.GlyphFamily);
    }

    private void SetDeviceChip(bool connected)
    {
        var chip = T.DeviceChip;
        chip.Text = connected ? "Connected" : "Not connected";
        var colour = connected ? _ui.Success : _ui.Muted;
        chip.AddThemeColorOverride("font_color", colour);
        chip.AddThemeStyleboxOverride("normal", _ui.Box(colour with { A = 0.14f }, colour with { A = 0.35f }, radius: 10, padX: 10, padY: 3));
    }

    private void ShowIdentity(int device)
    {
        if (T.DeviceName == null) return;
        if (device < 0)
        {
            T.DeviceName.Text = device switch { KeyboardMouseItem => "Keyboard & Mouse", TouchItem => "Touchscreen", PenItem => "Pen", _ => "" };
            T.DeviceInfo.Text = device switch
            {
                KeyboardMouseItem => "Keys by physical position, mouse buttons, movement and wheel",
                TouchItem => "Fingers, drags and gestures",
                PenItem => "Pressure, tilt, eraser; hovering where the tablet reports it",
                _ => "",
            };
            T.DeviceInfo.TooltipText = T.DeviceInfo.Text;
            T.DeviceChip.Text = "Available class";
            T.DeviceChip.AddThemeColorOverride("font_color", _ui.Accent);
            T.DeviceChip.AddThemeStyleboxOverride("normal", _ui.Box(_ui.Accent with { A = 0.14f }, _ui.Accent with { A = 0.35f }, radius: 10, padX: 10, padY: 3));
            return;
        }
        var family = ControllerDetection.Detect(device);
        var (vendor, product) = ControllerDetection.ReadIds(device);
        T.DeviceName.Text = ControllerDetection.DisplayName(family) is { Length: > 0 } model && family is not (ControllerFamily.Unknown or ControllerFamily.Generic) ? model : Input.GetJoyName(device);
        T.DeviceInfo.Text = $"{Input.GetJoyName(device)} · Device #{device} · USB {vendor:X4}:{product:X4} · {ControllerDetection.StyleOf(family)} prompts";
        T.DeviceInfo.TooltipText = $"{ControllerDetection.DisplayName(family)}   ({family}, prompts: {ControllerDetection.StyleOf(family)})\nName: {Input.GetJoyName(device)}\nGUID: {Input.GetJoyGuid(device)}\nUSB: {vendor:X4}:{product:X4}\nRole (guessed from its name): {InputDeviceInfo.GuessJoypadRole(Input.GetJoyName(device))}\nGodot maps it to the standard layout: {(Input.IsJoyKnown(device) ? "yes" : "no")}";
        SetDeviceChip(true);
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
        if (device < 0 && device != ModelItem)
        {
            string[] lines = device switch
            {
                KeyboardMouseItem => new[] { "Keys by physical position, key labels, Unicode text", "Mouse buttons 1–9, movement, velocity, wheel (also horizontal)", "Rollover: hold keys to test it" },
                TouchItem => new[] { "Up to as many fingers as the screen reports", "Drags with velocity; pinch, pan and rotate gestures" },
                PenItem => new[] { "Pressure 0…1, tilt, eraser end", "Hovering where the tablet reports it" },
                _ => Array.Empty<string>(),
            };
            foreach (var line in lines) box.AddChild(CapabilityLine(line, true));
            return;
        }
        var model = device == ModelItem ? T.InspectedModel : null;
        var family = model?.Family ?? ControllerDetection.Detect(device);
        var hardware = model?.Features ?? ControllerDetection.HardwareFeatures(family);
        var usable = model != null ? ControllerFeatures.None : ControllerDetection.AvailableFeatures(device, family);
        var facts = _ui.KeyValues();
        _ui.AddKeyValue(facts, "Family", model?.Style.ToString() ?? ControllerDetection.StyleOf(family).ToString());
        _ui.AddKeyValue(facts, "Model", model?.Name ?? (ControllerDetection.DisplayName(family) is { Length: > 0 } name ? name : family.ToString()));
        box.AddChild(facts);
        var grid = new GridContainer { Columns = 3 };
        grid.AddThemeConstantOverride("h_separation", _ui.Px(10));
        grid.AddThemeConstantOverride("v_separation", _ui.Px(6));
        var feature = _ui.MutedLabel("Feature", small: true);
        feature.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        grid.AddChild(feature);
        grid.AddChild(_ui.MutedLabel("Hardware", small: true));
        grid.AddChild(_ui.MutedLabel("Usable here", small: true));
        AddCapability(grid, "Buttons and axes", true, model == null);
        foreach (ControllerFeatures f in Enum.GetValues(typeof(ControllerFeatures)))
        {
            if (f == ControllerFeatures.None) continue;
            bool has = (hardware & f) != 0, use = (usable & f) != 0;
            if (!has && !use) continue;
            AddCapability(grid, Spaced(f.ToString()), has, use);
        }
        box.AddChild(grid);
        if (model != null)
        {
            box.AddChild(_ui.Note("What the model has. What the driver lets Godot use is shown once it is connected."));
            return;
        }
        box.AddChild(_ui.Note("Hardware: what this model has. Usable here: what the driver and Godot let you use on this machine."));
        if (Input.HasJoyMotionSensors(device))
        {
            // Godot 4.8 calibrates pad gyroscopes itself (automatically by default).
            bool auto = Input.IsJoyMotionSensorsAutoCalibrationEnabled(device);
            var gyro = _ui.MutedLabel(auto ? "Gyroscope: Godot calibrates it automatically" : Input.IsJoyMotionSensorsCalibrated(device) ? "Gyroscope: calibrated by Godot" : "Gyroscope: not calibrated by Godot", small: true, wrap: true);
            gyro.TooltipText = "With Godot's calibration on, do not add a GyroCalibrationModifier: it would correct the gyroscope twice.";
            gyro.MouseFilter = MouseFilterEnum.Pass;
            box.AddChild(gyro);
        }
        if (Input.GetJoyNumTouchpads(device) > 0)
            box.AddChild(_ui.MutedLabel($"Touchpad: {Input.GetJoyNumTouchpads(device)} reporting fingers (pad:touchpad/position)", small: true, wrap: true));
        if (hardware == ControllerFeatures.None)
            box.AddChild(_ui.MutedLabel("Model not recognised: only what Godot reports is shown.", small: true, wrap: true));
    }

    private Control CapabilityLine(string text, bool on)
    {
        var row = _ui.Row(6);
        var mark = new Label { Text = on ? "✓" : "—" };
        mark.AddThemeColorOverride("font_color", on ? _ui.Success : _ui.Muted);
        row.AddChild(mark);
        row.AddChild(new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = SizeFlags.ExpandFill });
        return row;
    }

    private void AddCapability(GridContainer grid, string name, bool hardware, bool usable)
    {
        grid.AddChild(new Label { Text = name });
        foreach (bool on in new[] { hardware, usable })
        {
            var mark = new Label { Text = on ? "✓" : "—", HorizontalAlignment = HorizontalAlignment.Center };
            mark.AddThemeColorOverride("font_color", on ? _ui.Success : _ui.Muted);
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

    /// <summary>A family's glyphs (filled or outlined as set in Mappings), in the dock's tone; null keeps the chosen family.</summary>
    private void ShowPromptPreview(string family)
    {
        var picker = T.PromptFamily;
        var flow = T.PromptGlyphs;
        if (picker == null || flow == null) return;
        if (family != null)
            for (int i = 0; i < picker.ItemCount; i++)
                if (picker.GetItemText(i) == family) picker.Select(i);
        var chosen = picker.Selected < 0 ? null : picker.GetItemText(picker.Selected);
        foreach (var child in flow.GetChildren()) child.QueueFree();
        if (chosen == null) return;
        bool outline = GlyphOutline;
        var glyphs = InputGlyphs.GetGlyphsIn(chosen);
        var all = new HashSet<string>(glyphs);
        int cell = _ui.Px(30), shown = 0;
        foreach (var glyph in glyphs)
        {
            bool isOutline = glyph.EndsWith(InputGlyphs.OutlineSuffix);
            if (outline ? !isOutline && all.Contains(glyph + InputGlyphs.OutlineSuffix) : isOutline) continue;
            if (++shown > 40) break;
            var texture = InputGlyphs.RenderStrip(new[] { InputGlyphs.PathOf(glyph) }, cell, GlyphTone, GlyphTint);
            if (texture == null) continue;
            flow.AddChild(new TextureRect { Texture = texture, TooltipText = glyph.Substring(chosen.Length + 1), StretchMode = TextureRect.StretchModeEnum.KeepCentered, CustomMinimumSize = new Vector2(cell + _ui.Px(6), cell + _ui.Px(6)) });
        }
    }

    // ------------------------------------------------------------------
    //  Measured characteristics
    // ------------------------------------------------------------------

    /// <summary>Feeds every event to the hardware monitor while the Devices workspace is shown.</summary>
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

    /// <summary>The measured cards: stick drift, circularity and estimated resolution for pads; rollover for the keyboard.</summary>
    private void UpdateMeasured()
    {
        var cards = T.MeasuredCards;
        if (cards == null) return;
        var items = new List<(string Title, string Value, string Sub, string Tip)>();
        var v = T.Visualizer;
        if (_selectedPad >= 0 && v != null)
        {
            foreach (var (name, stick) in new[] { ("Left stick", v.LeftStick), ("Right stick", v.RightStick) })
            {
                items.Add(($"{name} drift", stick.RestSamples < 10 ? "—" : Percent(stick.Drift), stick.RestSamples < 10 ? "let the stick rest" : "stationary estimate",
                    "How far the stick rests from the centre, as a share of its full travel (measured while it rests)."));
                float coverage = stick.EdgeCoverage;
                bool measured = stick.CircularityError >= 0f && coverage >= 0.95f;
                items.Add(($"{name} circularity", measured ? Percent(stick.CircularityError) : "—", measured ? "full turn measured" : $"{coverage:P0} of the edge covered",
                    $"How far the outline the stick reaches is from a circle. Rotate it around its edge: it is measured once 95 % of the directions are reached ({coverage:P0} so far)."));
            }
            int bits = Math.Max(v.LeftStick.ResolutionBits, v.RightStick.ResolutionBits);
            items.Add(("Resolution", bits == 0 ? "—" : $"≈ {bits} bits", bits == 0 ? "move a stick slowly" : "estimated",
                "Estimated effective resolution, from the smallest step a stick reported (a lower bound if it moved coarsely). The driver does not report the hardware's resolution."));
        }
        else if (T.Inspected == ModelItem && T.InspectedModel?.View is DeviceView.Gamepad or DeviceView.Handheld or DeviceView.JoyCon)
        {
            foreach (var title in new[] { "Left stick drift", "Right stick drift", "Circularity", "Resolution" })
                items.Add((title, "—", "awaiting samples", "Connect the device to measure it."));
        }
        else if (_selectedPad < 0 && T.Inspected == KeyboardMouseItem && v != null)
        {
            items.Add(("Keys held", v.KeysHeld.Count.ToString(CultureInfo.InvariantCulture), "now", "Keys held now"));
            items.Add(("Most keys at once", v.MostKeysHeld.ToString(CultureInfo.InvariantCulture), "rollover", "Rollover: the most keys the keyboard reported held at the same time"));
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
            var sub = (Label)column.GetChild(2);
            sub.Text = items[i].Sub;
            sub.Visible = items[i].Sub.Length > 0;
            card.TooltipText = items[i].Tip;
        }
        cards.Visible = items.Count > 0;

        if (T.Findings != null)
        {
            var findings = T.Inspected == ModelItem ? new List<string>() : InspectedFindings();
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

    // A stat card whose labels UpdateMeasured fills: caption, value, sub-line.
    private PanelContainer MeasuredCard()
    {
        var card = _ui.StatCard(string.Empty, out var value, out var sub);
        card.MouseFilter = MouseFilterEnum.Pass;
        value.MouseFilter = sub.MouseFilter = MouseFilterEnum.Pass;
        ((Label)card.GetChild(0).GetChild(0)).MouseFilter = MouseFilterEnum.Pass;
        return card;
    }
}
#endif
