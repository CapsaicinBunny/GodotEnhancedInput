extends Control
## A tiny game with a controls screen, in GDScript only. The player's rebinds are saved to their profile and loaded
## again the next time the scene starts.

const ControlsMenu := preload("res://samples/controls_menu_gd/controls_menu.gd")

@export var player: InputUserNode

var jumps := 0
var fires := 0
var crouches := 0
var menu: Control
var load_status := -1


func _ready() -> void:
	var user: InputUser = player.get_user()
	# 1 is ProfileLoadStatus.Loaded; a first run gives Missing (0) and keeps the defaults.
	load_status = user.profiles.load("")
	var scope := user.create_scope(self)
	scope.on_triggered("jump", func(): jumps += 1)
	scope.on_triggered("fire", func(): fires += 1)
	scope.on_triggered("crouch", func(): crouches += 1)


func open_menu() -> Control:
	menu = ControlsMenu.new()
	menu.user = player.get_user()
	add_child(menu)
	return menu
