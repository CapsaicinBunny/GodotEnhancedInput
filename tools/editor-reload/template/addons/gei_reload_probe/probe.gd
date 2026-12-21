@tool
extends EditorPlugin
# Issue 180 driver: runs GEI_STEPS (space separated) in a live editor and prints PROBE lines.
# GDScript is not reloaded by a C# rebuild, so this driver survives every reload it causes.

const PROBE_SCRIPT := "res://Probe/ToolHostProbe.cs"
const ADDON := "godot_enhanced_input"
var _log: FileAccess
var _stamp_node: Node
var _host_probe: Node
var _gen := 0
var _step_no := 0
var _t0 := 0
var _edit_gen := 0
var _inspector_ids := {}
var _debugger_ids := {}
const EDIT_RES := "res://addons/godot_enhanced_input_demo/actions/jump.tres"

func _enter_tree() -> void:
	if OS.get_environment("GEI_STEPS") == "":
		return
	_t0 = Time.get_ticks_msec()
	var path := OS.get_environment("GEI_PROBE_LOG")
	if path != "":
		_log = FileAccess.open(path, FileAccess.WRITE)
	_run.call_deferred()

func _p(msg: String) -> void:
	var line := "PROBE t=%d %s" % [Time.get_ticks_msec() - _t0, msg]
	print(line)
	if _log:
		_log.store_line(line)
		_log.flush()

func _frames(n: int) -> void:
	for i in n:
		await get_tree().process_frame

func _seconds(s: float) -> void:
	await get_tree().create_timer(s, true, false, true).timeout

func _expand(steps: PackedStringArray) -> Array:
	var out := []
	for s in steps:
		if s == "":
			continue
		var m := s.split("*")
		var times := 1 if m.size() == 1 else int(m[1])
		for i in times:
			for part in m[0].split("+"):
				out.append(part)
	return out

func _run() -> void:
	await _seconds(float(OS.get_environment("GEI_SETTLE") if OS.get_environment("GEI_SETTLE") != "" else "4"))
	_stamp_node = load(PROBE_SCRIPT).new()
	_stamp_node.name = "StampProbe"
	add_child(_stamp_node)
	_p("start godot=%s steps=\"%s\"" % [Engine.get_version_info().string, OS.get_environment("GEI_STEPS")])
	await _check("initial")
	for step in _expand(OS.get_environment("GEI_STEPS").split(" ")):
		_step_no += 1
		_p("step %d %s" % [_step_no, step])
		await _do(step)
	_p("done")
	if _log:
		_log.close()
	get_tree().quit(0)

func _stamp() -> String:
	if _stamp_node == null or not is_instance_valid(_stamp_node):
		return "none"
	if not _stamp_node.has_method("GetStamp"):
		return "noscript"
	return _stamp_node.call("GetStamp")

func _touch() -> void:
	_gen += 1
	var f := FileAccess.open("res://Probe/Touch.cs", FileAccess.WRITE)
	f.store_string("// Rewritten by the probe before each rebuild so the assembly changes.\npublic static class Touch { public const int Generation = %d; }\n" % _gen)
	f.close()

func _wait_reload(before: String, timeout_s: float) -> bool:
	var deadline := Time.get_ticks_msec() + int(timeout_s * 1000)
	while Time.get_ticks_msec() < deadline:
		await _frames(1)
		var now := _stamp()
		if now != before and now != "noscript" and now != "none":
			return true
	return false

func _do(step: String) -> void:
	var kv := step.split(":", true, 1)
	var name := kv[0]
	var arg := kv[1] if kv.size() > 1 else ""
	match name:
		"wait":
			await _seconds(float(arg))
		"check":
			await _check(arg)
		"rebuild":
			var before := _stamp()
			_touch()
			var out := []
			var t := Time.get_ticks_msec()
			var dotnet := OS.get_environment("GEI_DOTNET") if OS.get_environment("GEI_DOTNET") != "" else "dotnet"
			var code := OS.execute(dotnet, ["build", ProjectSettings.globalize_path("res://E180Reload.csproj"), "-c", "Debug", "--no-restore", "-nologo", "-v:q"], out, true)
			_p("built exit=%d ms=%d" % [code, Time.get_ticks_msec() - t])
			if code != 0:
				_p("build-output %s" % str(out).substr(0, 2000))
			var ok := await _wait_reload(before, 60.0)
			_p("reload %s ms=%d stamp=%s" % ["seen" if ok else "NOT-SEEN", Time.get_ticks_msec() - t, _stamp()])
			await _frames(5)
		"button":
			var before := _stamp()
			_touch()
			var b := _find_build_button(EditorInterface.get_base_control())
			if b == null:
				_p("button NOT-FOUND")
				return
			var t := Time.get_ticks_msec()
			b.pressed.emit()
			var ok := await _wait_reload(before, 120.0)
			_p("reload %s ms=%d stamp=%s" % ["seen" if ok else "NOT-SEEN", Time.get_ticks_msec() - t, _stamp()])
			await _frames(5)
		"off":
			EditorInterface.set_plugin_enabled(ADDON, false)
			await _frames(3)
			_p("plugin enabled=%s" % EditorInterface.is_plugin_enabled(ADDON))
		"on":
			EditorInterface.set_plugin_enabled(ADDON, true)
			await _frames(3)
			_p("plugin enabled=%s" % EditorInterface.is_plugin_enabled(ADDON))
		"toggle":
			await _do("off")
			await _frames(5)
			await _do("on")
			await _frames(5)
		"users":
			if _host_probe == null or not is_instance_valid(_host_probe):
				_host_probe = load(PROBE_SCRIPT).new()
				_host_probe.name = "HostProbe"
				add_child(_host_probe)
			_host_probe.call("Start", int(arg) if arg != "" else 2, true)
			_p("users started: %s" % _host_probe.call("Report"))
		"pad":
			if _host_probe and is_instance_valid(_host_probe):
				_host_probe.call("PressPad", int(arg))
				await _frames(2)
				_p("pad %s: %s" % [arg, _host_probe.call("Report") if _host_probe.has_method("Report") else "noscript"])
		"hotplug":
			if _host_probe and is_instance_valid(_host_probe):
				_host_probe.call("Hotplug", int(arg), true)
				await _frames(2)
				_p("hotplug %s: %s" % [arg, _host_probe.call("Report")])
		"replay":
			var docks := []
			_count_script(get_tree().root, "EnhancedInputDock.cs", docks)
			if docks.is_empty():
				_p("replay NO-DOCK")
				return
			var r = _stamp_node.call("DockLoadRecording", docks[0], "res://Probe/recording.json")
			var play := _find_named(docks[0], "ToolsPlayPause") as Button
			if play and arg != "paused":
				if play.toggle_mode:
					play.button_pressed = true
				else:
					play.pressed.emit()
			await _frames(10)
			_p("replay %s play=%s" % [r, play != null])
		"edit":
			var res = load(EDIT_RES)
			var old = res.get("Description")
			_edit_gen += 1
			var ur := get_undo_redo()
			ur.create_action("e180 edit %d" % _edit_gen, UndoRedo.MERGE_DISABLE, res)
			ur.add_do_property(res, "Description", "e180-edit-%d" % _edit_gen)
			ur.add_undo_property(res, "Description", old)
			ur.commit_action()
			if arg == "save":
				ResourceSaver.save(res)
			_p("edit %d old=\"%s\" now=\"%s\" saved=%s" % [_edit_gen, old, res.get("Description"), arg == "save"])
		"undo", "redo":
			var res = load(EDIT_RES)
			var ur := get_undo_redo()
			var h := ur.get_history_undo_redo(ur.get_object_history_id(res))
			var ok: bool = h.undo() if name == "undo" else h.redo()
			_p("%s ok=%s now=\"%s\" script=%s" % [name, ok, res.get("Description"), res.get_script() != null])
		"res":
			var res = load(EDIT_RES)
			var text := FileAccess.get_file_as_string(EDIT_RES)
			var line := ""
			for l in text.split("\n"):
				if l.begins_with("Description"):
					line = l
			_p("res now=\"%s\" script=%s file=%s" % [res.get("Description"), res.get_script() != null, line])
		"audit":
			_p("audit %s" % str(_stamp_node.call("AuditDelegates")).replace("\n", "\nPROBE-AUDIT "))
		"stop":
			if _host_probe and is_instance_valid(_host_probe) and _host_probe.has_method("Stop"):
				_host_probe.call("Stop")
				await _frames(3)
			_p("users stopped")
		"profiler":
			await _profiler(arg != "off")
		"open":
			EditorInterface.open_scene_from_path(arg)
			await _frames(10)
			_p("opened %s" % arg)
		"save":
			EditorInterface.save_all_scenes()
			await _frames(3)
			_p("saved scenes")
		"forget":
			var pls := []
			_count_script(get_tree().root, "EnhancedInputPlugin.cs", pls)
			for pl in pls:
				_p("forget %s" % str(_stamp_node.call("ForgetInspector", pl)))
		"forget-dock":
			var pls := []
			_count_script(get_tree().root, "EnhancedInputPlugin.cs", pls)
			for pl in pls:
				_p("forget-dock %s" % str(_stamp_node.call("ForgetDock", pl)))
		"stale-ids":
			var pls := []
			_count_script(get_tree().root, "EnhancedInputPlugin.cs", pls)
			for pl in pls:
				_p("stale-ids %s" % str(_stamp_node.call("StaleIds", pl)))
			await _frames(3)
		"teardown-twice":
			var pls := []
			_count_script(get_tree().root, "EnhancedInputPlugin.cs", pls)
			for pl in pls:
				_p("teardown-twice %s" % str(_stamp_node.call("TearDownTwice", pl)))
			await _frames(3)
		"calib":
			# Drives the dock's Calibration tab wizard through a fed trigger calibration, apply, revert and reset.
			_p("calib %s" % str(_stamp_node.call("CalibrateDockWizard")))
			await _frames(3)
		"partial-debugger":
			var pls := []
			_count_script(get_tree().root, "EnhancedInputPlugin.cs", pls)
			for pl in pls:
				_p("partial-debugger %s" % str(_stamp_node.call("PartialDebugger", pl)))
			await _frames(3)
		"play":
			# Runs a scene as a game, so the debugger tab gets a live session.
			EditorInterface.play_custom_scene(arg)
			await _seconds(6.0)
			_p("playing %s is_playing=%s" % [arg, EditorInterface.is_playing_scene()])
		"stop-game":
			EditorInterface.stop_playing_scene()
			await _seconds(1.0)
			_p("stopped is_playing=%s" % EditorInterface.is_playing_scene())
		"dbg-profile":
			# Presses the Enhanced Input debugger tab's Start profiling, waits, reports what it received, stops.
			var tabs := []
			_count_script(get_tree().root, "EnhancedInputDebuggerTab.cs", tabs)
			var live := tabs.filter(func(t): return t.name == "Enhanced Input")
			if live.is_empty():
				_p("dbg-profile NO-TAB tabs=%d" % tabs.size())
			else:
				var tab: Node = live[0]
				var start := _find_button_text(tab, "Start profiling")
				if start == null:
					_p("dbg-profile NO-BUTTON")
				else:
					start.emit_signal("pressed")
					await _seconds(3.0)
					_p("dbg-profile on %s" % str(_stamp_node.call("DebuggerTabReport", tab)))
					var stop := _find_button_text(tab, "Stop profiling")
					if stop:
						stop.emit_signal("pressed")
					await _seconds(0.5)
					_p("dbg-profile off %s" % str(_stamp_node.call("DebuggerTabReport", tab)))
		"dumpwait":
			# DIAGNOSTIC ONLY: blocks the editor until the harness has written a .NET dump of this process.
			var mark := OS.get_environment("GEI_DUMP_MARK")
			if mark == "":
				_p("dumpwait skipped (no GEI_DUMP_MARK)")
			else:
				var f := FileAccess.open(mark, FileAccess.WRITE)
				f.store_string(str(OS.get_process_id()))
				f.close()
				var waited := 0
				while not FileAccess.file_exists(mark + ".done") and waited < 180000:
					OS.delay_msec(200)
					waited += 200
				_p("dumpwait released after %d ms" % waited)
		"garbage":
			# DIAGNOSTIC ONLY: recreates main's backlog of throwaway InputSource objects.
			_p("garbage %s" % str(_stamp_node.call("MakeGarbage", 3000)))
		"gc-nowait":
			# DIAGNOSTIC ONLY: moves unreachable objects to the finalizer queue right before the editor quits; never a fix.
			_p("gc-nowait %s" % str(_stamp_node.call("CollectNoWait")))
		"gc":
			# DIAGNOSTIC ONLY (tests whether objects waiting for the .NET finalizer cause the reload abort); never a fix.
			_p("gc %s" % str(_stamp_node.call("DrainFinalizers")))
		_:
			_p("unknown step %s" % step)

func _find_build_button(n: Node) -> Button:
	# Godot 4.8 GodotSharpEditor: a run-bar Button whose shortcut is "Build Project" (mono/build_solution); it has no tooltip text.
	if n is Button and n.shortcut != null and (n.shortcut.resource_name == "Build Project" or (n.theme_type_variation == &"RunBarButton" and n.shortcut.get_as_text().ends_with("B"))):
		return n
	for c in n.get_children(true):
		var r := _find_build_button(c)
		if r:
			return r
	return null

func _count_script(n: Node, suffix: String, acc: Array) -> void:
	var s = n.get_script()
	if s is Script and s.resource_path.ends_with(suffix):
		acc.append(n)
	for c in n.get_children(true):
		_count_script(c, suffix, acc)

func _find_named(n: Node, nm: String) -> Node:
	if n.name == nm:
		return n
	for c in n.get_children(true):
		var r := _find_named(c, nm)
		if r:
			return r
	return null

func _find_button_text(n: Node, text: String) -> Button:
	if n is Button and n.text == text:
		return n
	for c in n.get_children(true):
		var r := _find_button_text(c, text)
		if r:
			return r
	return null

func _count_text(n: Node, text: String) -> int:
	var k := 0
	if n is Button and n.text == text:
		k += 1
	for c in n.get_children(true):
		k += _count_text(c, text)
	return k

func _profiler(on: bool) -> void:
	var docks := []
	_count_script(get_tree().root, "EnhancedInputDock.cs", docks)
	if docks.is_empty():
		_p("profiler NO-DOCK")
		return
	var dock: Node = docks[0]
	var contexts := _find_named(dock, "ToolsLiveContexts") as ItemList
	if on and contexts and contexts.item_count > 0:
		contexts.select(0, false)
		contexts.multi_selected.emit(0, true)
	var run := _find_named(dock, "ToolsLiveProfile") as Button
	if run == null:
		_p("profiler NO-BUTTON")
		return
	run.button_pressed = on
	await _frames(10)
	_p("profiler %s contexts=%d pressed=%s" % ["on" if on else "off", contexts.item_count if contexts else -1, run.button_pressed])

func _check(label: String) -> void:
	await _frames(2)
	var docks := []
	_count_script(get_tree().root, "EnhancedInputDock.cs", docks)
	var dock_children := -1
	if docks.size() > 0:
		dock_children = docks[0].get_child_count()
	var prof := "-"
	if docks.size() > 0:
		var run := _find_named(docks[0], "ToolsLiveProfile") as Button
		prof = "none" if run == null else ("on" if run.button_pressed else "off")
	var buttons := -1
	var cfg := "res://addons/godot_enhanced_input_demo/demo_input.tres"
	if EditorInterface.is_plugin_enabled(ADDON) and ResourceLoader.exists(cfg):
		EditorInterface.edit_resource(load(cfg))
		await _frames(4)
		buttons = _count_text(EditorInterface.get_inspector(), "Generate C# class")
		EditorInterface.inspect_object(null)
		await _frames(2)
	var plugins := []
	_count_script(get_tree().root, "EnhancedInputPlugin.cs", plugins)
	for pl in plugins:
		if pl.has_method("_Handles") or true:
			var iid: int = _stamp_node.call("InspectorIdOf", pl) if _stamp_node.has_method("InspectorIdOf") else 0
			if iid != 0:
				_inspector_ids[iid] = true
			var did: int = _stamp_node.call("DebuggerIdOf", pl) if _stamp_node.has_method("DebuggerIdOf") else 0
			if did != 0:
				_debugger_ids[did] = true
	var alive := 0
	var scriptless := 0
	for iid in _inspector_ids.keys():
		if is_instance_id_valid(iid):
			alive += 1
			if instance_from_id(iid).get_script() == null:
				scriptless += 1
	var dbg_alive := 0
	var dbg_scriptless := 0
	for did in _debugger_ids.keys():
		if is_instance_id_valid(did):
			dbg_alive += 1
			if instance_from_id(did).get_script() == null:
				dbg_scriptless += 1
	var tabs := []
	_count_script(get_tree().root, "EnhancedInputDebuggerTab.cs", tabs)
	var closing := tabs.filter(func(t): return t.name != "Enhanced Input").size()
	var users := "-"
	if _host_probe and is_instance_valid(_host_probe) and _host_probe.has_method("Report"):
		users = _host_probe.call("Report")
	_p("check %s plugins=%d inspectors_seen=%d inspectors_alive=%d inspectors_scriptless=%d plugin=%s docks=%d dock_children=%d profiler=%s gen_buttons=%d orphans=%d objects=%d debuggers_seen=%d debuggers_alive=%d debuggers_scriptless=%d dbg_tabs=%d dbg_tabs_other=%d stamp=%s users={%s}" % [label, plugins.size(), _inspector_ids.size(), alive, scriptless, EditorInterface.is_plugin_enabled(ADDON), docks.size(), dock_children, prof, buttons, Performance.get_monitor(Performance.OBJECT_ORPHAN_NODE_COUNT), Performance.get_monitor(Performance.OBJECT_COUNT), _debugger_ids.size(), dbg_alive, dbg_scriptless, tabs.size() - closing, closing, _stamp(), users])
