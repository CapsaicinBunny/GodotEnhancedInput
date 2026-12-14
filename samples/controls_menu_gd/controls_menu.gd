extends VBoxContainer
## A controls screen: one row per keyboard slot. Press a row's button, then a key. Apply keeps and saves the
## changes, Undo steps back, Back throws them away.

const SWAP := 2            # RebindConflictPolicy.Swap
const SAME_CONTEXT := 0    # ConflictScope.SameContext
const KEYBOARD_MOUSE := 1  # InputDeviceKind.KeyboardMouse

var user: InputUser
var session: InputRebindSession
var pending: RebindCapture  # this menu's capture, while one runs
var buttons := {}          # slot id -> Button
var status: Label


func _ready() -> void:
	session = user.rebinding.begin_session(self)   # leaving the tree cancels whatever was not applied
	status = Label.new()
	add_child(status)
	for slot: Dictionary in user.rebinding.get_slots():
		if slot["category"] != "Keyboard":
			continue
		var row := HBoxContainer.new()
		var label := Label.new()
		label.text = slot["display_name"]
		row.add_child(label)
		var button := Button.new()
		button.name = slot["id"]
		button.pressed.connect(capture.bind(slot["id"]))
		row.add_child(button)
		buttons[slot["id"]] = button
		add_child(row)
	for spec in [["Apply", apply], ["Undo", undo], ["Reset all", reset_all], ["Back", back]]:
		var button := Button.new()
		button.text = spec[0]
		button.pressed.connect(spec[1])
		add_child(button)
	# Deferred: while these signals run for a capture, the session has not counted the capture yet.
	user.rebinding.RebindCaptured.connect(func(_id, _source): refresh.call_deferred())
	user.rebinding.RebindCaptureCanceled.connect(func(_id, _reason): refresh.call_deferred())
	user.rebinding.BindingsChanged.connect(refresh.call_deferred)
	refresh()


func capture(id: String) -> void:
	# The handle is this menu's own capture: canceling it never ends one another screen began.
	pending = user.rebinding.begin_capture(id, {"joypad": false, "conflict_policy": SWAP}, -1)
	refresh()


func slot_text(id: String) -> String:
	var running := user.rebinding.get_current_capture()
	if running != null and running.get_id() == id:
		return "press a key… (Esc cancels)"
	# A slot has no text of its own: find its binding among the action's keyboard prompts.
	var slot := user.rebinding.get_slot(id)
	for prompt: Dictionary in user.prompts.list(slot["action"], KEYBOARD_MOUSE):
		if prompt["binding"].RebindId == id:
			return prompt["text"]
	return "—"


func refresh() -> void:
	for id in buttons:
		buttons[id].text = slot_text(id)
	status.text = "%d unsaved change(s)" % session.get_undo_count() if session.is_open() else ""


func apply() -> void:
	session.commit()
	user.profiles.save("")
	queue_free()


func undo() -> void:
	session.undo()


func reset_all() -> void:
	user.rebinding.reset_all()


func back() -> void:
	queue_free()
