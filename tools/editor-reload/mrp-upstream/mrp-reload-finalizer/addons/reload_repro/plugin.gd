@tool
extends EditorPlugin
# Adds a Dropper node, then rebuilds the C# project REBUILDS times with an external `dotnet build`; the editor's
# assembly watcher reloads each new assembly. This GDScript plugin is not reloaded by a C# reload, so it keeps
# running across reloads. REPRO_DISPOSE=1 makes the Dropper dispose its objects (the control run).

const REBUILDS := 10

func _enter_tree() -> void:
	_run.call_deferred()

func _run() -> void:
	await get_tree().create_timer(4.0).timeout
	var dropper: Node = load("res://Dropper.cs").new()
	dropper.name = "Dropper"
	dropper.set("DisposeEach", OS.get_environment("REPRO_DISPOSE") == "1")
	add_child(dropper)
	var load_id: String = dropper.call("GetLoadId")
	print("repro: Godot %s, dispose_each=%s" % [Engine.get_version_info().string, dropper.get("DisposeEach")])
	await get_tree().create_timer(3.0).timeout
	for i in REBUILDS:
		var f := FileAccess.open("res://Touch.cs", FileAccess.WRITE)
		f.store_string("public static class Touch { public const int Generation = %d; }\n" % (i + 1))
		f.close()
		var out := []
		var code := OS.execute("dotnet", ["build", ProjectSettings.globalize_path("res://ReloadFinalizerRepro.csproj"), "-nologo", "-v:q"], out, true)
		print("repro: build %d exit=%d" % [i + 1, code])
		# Wait until the Dropper answers from a newly loaded assembly (its load id changes), up to 60 s.
		var reloaded := false
		for t in 600:
			await get_tree().create_timer(0.1).timeout
			var id = dropper.call("GetLoadId") if dropper.has_method("GetLoadId") else ""
			if id != "" and id != load_id:
				load_id = id
				reloaded = true
				break
		if not reloaded:
			print("repro: reload %d NOT seen within 60 s, stopping" % (i + 1))
			get_tree().quit(1)
			return
		print("repro: survived reload %d" % (i + 1))
		await get_tree().create_timer(2.0).timeout
	print("repro: no crash after %d reloads" % REBUILDS)
	get_tree().quit(0)
