extends Node2D
## The platformer sample in GDScript only: the same game as samples/platformer_cs, written from docs/gdscript.md.

const CHARGE_SECONDS := 0.5

@export var player: InputUserNode
@export var hero: Node2D
@export var hud: Label
@export var pause_menu: EnhancedInputMappingContext

var paused := false
var inspections := 0
var pick_ups := 0
var charge_shots := 0
var charge_fraction := 0.0

var _menu_hold: ContextHandle


func _ready() -> void:
	var user: InputUser = player.get_user()
	var scope := user.create_scope(self)
	# Actions by id: the user resolves them through its configuration.
	scope.on_triggered("inspect", func(): inspections += 1)
	scope.on_triggered("pick_up", func(): pick_ups += 1)
	scope.on_triggered("charge", func(): charge_shots += 1)
	scope.on_triggered("pause", _open_pause_menu)
	scope.on_triggered("resume", _close_pause_menu)
	user.prompts.Changed.connect(_update_hud)
	_update_hud()
	# A main-window route takes the keyboard and mouse only: give this player every pad they pick up.
	EnhancedInput.UnclaimedDeviceUsed.connect(_take_pad)


func _exit_tree() -> void:
	EnhancedInput.UnclaimedDeviceUsed.disconnect(_take_pad)


func _take_pad(device: InputDeviceInfo, event: InputEvent) -> void:
	var user: InputUser = player.get_user()
	if user == null or not device.is_joypad():
		return
	user.set_route(user.get_route().with_devices([device]))
	if event != null:
		user.feed(event)   # the press that picked the pad up counts


func _process(_delta: float) -> void:
	var fraction := 0.0
	for progress: Dictionary in player.get_user().get_trigger_progress("charge"):
		fraction = maxf(fraction, progress["fraction"])
	charge_fraction = fraction


func _open_pause_menu() -> void:
	if paused:
		return
	paused = true
	_menu_hold = player.get_user().push_context_at(pause_menu, null, {
		"ignore_held_sources_until_released": true,
	})


func _close_pause_menu() -> void:
	if not paused:
		return
	paused = false
	_menu_hold.release()
	_menu_hold = null


func _update_hud() -> void:
	var prompts: InputUserPrompts = player.get_user().prompts
	hud.text = "%s run   %s jump   %s charge" % [prompts.text("run"), prompts.text("jump"), prompts.text("charge")]
