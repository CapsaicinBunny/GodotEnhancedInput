extends Node
# A HUD scene (Driver.cs swaps it for a new instance every few hundred frames, as a game changes scenes): every frame
# it calls the collection-returning methods for every open player, keeps what it read across frames, changes some of
# it and keeps nested parts after their parent, as a HUD or a menu holding last frame's data does. Actions are passed
# by name, and again by object (the action and contexts the plugin answered, objects only C# made), with a GDScript
# listener on each player's jump subscribed through the player's form while the scene lives (#169 option B). The
# collections it keeps are freed with the scene.

var calls := 0
var reads := 0
var kept := {}
var parts: Array = []
var frames := 0
var tester
var heard := 0
var subscriptions := {}

func _ready() -> void:
	# A deterministic tester (its own host) with frame captures, read once per scene.
	tester = InputTester.new()
	tester.set_capture_every_tick(true)
	tester.tick(2)
	var captures: Array = tester.get_captures()
	for c in captures:
		var actions: Array = c.get_actions()
		calls += 1
		for a in actions:
			if a.get("action") != null:
				calls += 1
				reads += c.get_state(a["action"]).size()
	tester.close()

func _process(_delta: float) -> void:
	frames += 1
	var host = EnhancedInput
	kept["devices"] = host.get_devices()
	var users: Array = host.get_users()
	calls += 2
	for user in users:
		if not user.is_open():
			continue
		var state: Dictionary = user.get_state("jump")
		var all: Array = user.get_all_states()
		var usable: Array = user.get_usable_devices()
		calls += 3
		for d in usable:
			calls += 1
			reads += host.get_device_users(d).size()
		user.get_owned_devices(); user.get_contexts(); user.get_trigger_progress("jump")
		user.read("jump"); user.get_sample("jump")
		user.get_route().get_devices()
		user.process.get_state("jump"); user.process.read("jump")
		user.rebinding.get_slots(); user.rebinding.get_slot("jump_key"); user.rebinding.get_known_contexts()
		user.rebinding.find_conflicts("jump_key", "key:k", 0)
		user.layouts.get_available(); user.layouts.resolve_action("jump")
		user.control_schemes.get_available(); user.haptics.get_playing(); user.ownership.get_owner("jump")
		var prompts: Array = user.prompts.list("jump", -1)
		user.prompts.list_for("jump", -1, -1)
		calls += 19
		# The same reads with the objects themselves, and a listener per player, subscribed by object.
		var jump = state.get("action")
		if jump != null:
			reads += int(user.is_input_down(jump)) + int(user.was_pressed(jump)) + int(user.is_triggered(jump))
			reads += user.get_state(jump).size() + int(user.get_float(jump) >= 0.0) + user.get_trigger_progress(jump).size()
			reads += user.process.get_state(jump).size() + int(user.process.was_pressed(jump))
			calls += 8
			if not subscriptions.has(user.get_name()):
				subscriptions[user.get_name()] = user.on_triggered(jump, func() -> void: heard += 1)
				calls += 1
		for ctx in user.get_contexts():
			if user.get_context_priority(ctx) != null:
				reads += 1
			reads += user.layouts.get_bindings(ctx).size()
			calls += 2
		# What a HUD keeps until the next frame, read on that frame through the objects in it.
		var last = kept.get(user.get_name())
		if last != null:
			var dev = last["state"].get("device")
			if dev != null and dev.get_guid() != "":
				reads += 1
			for p in last["prompts"]:
				reads += 1 if p["text"] != "" else 0
		kept[user.get_name()] = {"state": state, "all": all, "prompts": prompts}
		# Now and then: change what it keeps, keep a nested part, and start an injection the player reads.
		if frames % 60 == 0:
			state["press_count"] = -1
			all.clear()
			parts.append(state["event_log"])
			parts.append(state["value"]["lanes"])
		if frames % 90 == 0:
			var handle = user.begin_injection("jump", true)
			if handle != null:
				calls += 1
				reads += handle.get_value().size()
				handle.release()
	while parts.size() > 32:
		parts.pop_front()
	for part in parts:
		reads += 1 if part.size() >= 0 else 0
	for d in kept["devices"]:
		if d != null and d.get_display_name() != "":
			reads += 1

func _exit_tree() -> void:
	for s in subscriptions.values():
		if s != null:
			s.release()
	subscriptions.clear()

func counts() -> Array:
	return [calls, reads + heard]
