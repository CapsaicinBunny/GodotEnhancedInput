extends SceneTree

# A saved-property layout check: saves every resource of the demo again with the editor's own saver, where a script's
# default values apply, and fails if a file gains or loses a property line (an empty list a getter hid from the generator
# gave every saved asset one more). It compares which properties are written and how often, not their values: the C#
# save and load tests check values.
# Run by .github/workflows/editor-smoke.yml with the .NET editor:
#   godot --headless --path . -s res://GodotEnhancedInput.Tests/Harness/Editor/save_check.gd

const ROOT := "res://addons/godot_enhanced_input_demo"
# The demo has 15 saved resources; fewer than this means the check looked in the wrong place, not that all is well.
const MIN_FILES := 10

# Lines a file of a class may gain when saved again: an asset writes its id when saved (by design). Anything else fails,
# such as an empty list a getter hid from the generator (#56).
const KNOWN := {
	"EnhancedInputConfig": ["Id"],
	"EnhancedInputMappingContext": ["Id"],
	"EnhancedInputAction": ["Id"],
}

func _init() -> void:
	var files: Array[String] = []
	_collect(ROOT, files)
	var failures := 0
	if files.size() < MIN_FILES:
		printerr("GEI_SAVE_CHECK found %d resource files under %s, expected at least %d" % [files.size(), ROOT, MIN_FILES])
		failures += 1
	for path in files:
		var resource := load(path)
		if resource == null:
			printerr("GEI_SAVE_CHECK cannot load ", path)
			failures += 1
			continue
		var out := "user://gei_save_check_%d.tres" % files.find(path)
		if ResourceSaver.save(resource, out) != OK:
			printerr("GEI_SAVE_CHECK cannot save ", path)
			failures += 1
			continue
		var text := FileAccess.get_file_as_string(path)
		var before := _properties(text)
		var after := _properties(FileAccess.get_file_as_string(out))
		DirAccess.remove_absolute(ProjectSettings.globalize_path(out))
		var known: Array = KNOWN.get(_class_of(text), [])
		var names := {}
		for name in before.keys() + after.keys():
			names[name] = true
		for name in names.keys():
			var was: int = before.get(name, 0)
			var now: int = after.get(name, 0)
			if was == now:
				continue
			if name in known and now > was:
				print("GEI_SAVE_CHECK %s: %s %d -> %d line(s) (known)" % [path, name, was, now])
				continue
			failures += 1
			printerr("GEI_SAVE_CHECK %s: %s %d -> %d line(s) when saved again" % [path, name, was, now])
	print("GEI_SAVE_CHECK %s (%d files)" % ["PASS" if failures == 0 else "FAIL", files.size()])
	quit(1 if failures > 0 else 0)

# The script class a text resource's header names ("EnhancedInputAction"), or "".
func _class_of(text: String) -> String:
	var at := text.find("script_class=\"")
	if at < 0:
		return ""
	at += "script_class=\"".length()
	return text.substr(at, text.find("\"", at) - at)

func _collect(dir: String, into: Array[String]) -> void:
	for file in DirAccess.get_files_at(dir):
		if file.ends_with(".tres"):
			into.append(dir.path_join(file))
	for sub in DirAccess.get_directories_at(dir):
		_collect(dir.path_join(sub), into)

# How many lines set each property, over the whole file ("Parts" → 3).
func _properties(text: String) -> Dictionary:
	var counts := {}
	for line in text.split("\n"):
		var at := line.find(" = ")
		if at <= 0 or line.begins_with("[") or line.begins_with(" ") or line.begins_with("\t"):
			continue
		var name := line.substr(0, at)
		if name.contains(" ") or name.contains("\""):
			continue
		counts[name] = counts.get(name, 0) + 1
	return counts
