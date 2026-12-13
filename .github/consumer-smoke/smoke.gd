extends Node

# The GDScript half of the clean-project smoke test (.github/consumer-smoke/run.sh): loads the context the C# half saved
# and reads it through the EnhancedInput autoload, as a GDScript game does, and loads files a released version saved.
# Quits with 0 only when both halves passed.

var _user
var _frames := 0

func _ready() -> void:
	# Files a released version saved (run.sh copies them in from the compatibility fixtures): each still loads here,
	# in the editor run and in the exported build, where resources come from the .pck.
	var fixtures := 0
	for file in ResourceLoader.list_directory("res://fixtures"):
		if not file.ends_with(".tres"):
			continue
		fixtures += 1
		if load("res://fixtures/" + file) == null:
			_finish(false, "the released file %s does not load" % file)
			return
	if fixtures == 0:
		print("GEI_CONSUMER_SMOKE gdscript: no released files to load yet (they start at 1.0.0-rc.1)")
	var context = load("user://gei_smoke_context.tres")
	if context == null:
		_finish(false, "cannot load the context the C# half saved")
		return
	_user = EnhancedInput.create_user(EnhancedInput.manual_route(), null)
	if _user == null or _user.push_context(context) == null:
		_finish(false, "cannot create a user or push the context")
		return
	if not _user.inject("jump", true):
		_finish(false, "inject(\"jump\", true) was refused")

func _process(_delta: float) -> void:
	if _user == null:
		return
	_frames += 1
	if _user.was_triggered("jump") or _user.is_triggered("jump"):
		_finish(true, "")
	elif _frames >= 60:
		_finish(false, "jump never triggered in 60 frames")

func _finish(ok: bool, why: String) -> void:
	set_process(false)
	_user = null
	if not ok:
		printerr("GEI_CONSUMER_SMOKE gdscript: ", why)
	print("GEI_CONSUMER_SMOKE %s gdscript" % ("PASS" if ok else "FAIL"))
	var csharp_ok: bool = get_tree().root.get_meta("gei_csharp_ok", false)
	get_tree().quit(0 if ok and csharp_ok else 1)
