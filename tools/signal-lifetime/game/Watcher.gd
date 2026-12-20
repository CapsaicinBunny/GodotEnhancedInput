extends Node
# The GDScript half of the game (Driver.cs): it hears every add-on signal the driver hears, keeping the same count and
# order-sensitive hash of argument identities, and polls the collection-returning methods every frame for every
# player, keeping the last results (a HUD holds what it reads until the next frame).

const P := 2147483647
var _count := {}
var _hash := {}
var _users: Array = []
var _polls := 0
var _reads := 0
var _kept_state
var _kept_devices: Array
var _kept_bindings: Array

func mix(h: int, v: int) -> int:
	return (h * 31 + (v & 0x7FFFFFFFFFFFFFFF) % P) % P

func heard(sig: String, a: int = 0, b: int = 0) -> void:
	_count[sig] = _count.get(sig, 0) + 1
	_hash[sig] = mix(mix(_hash.get(sig, 0), a), b)

func id(o) -> int:
	return 0 if o == null else o.get_instance_id()

func _ready() -> void:
	var host = EnhancedInput
	host.UnclaimedDeviceUsed.connect(func(d, e): heard("UnclaimedDeviceUsed", id(d), id(e)))
	host.DeviceConnectionChanged.connect(func(d, c): heard("DeviceConnectionChanged", id(d), 1 if c else 2))
	host.UserCreated.connect(_on_user_created)
	host.UserClosed.connect(func(u):
		heard("UserClosed", id(u))
		_users.erase(u))

func _on_user_created(user) -> void:
	heard("UserCreated", id(user))
	_users.append(user)
	user.DeviceLost.connect(func(d): heard("DeviceLost", id(d)))
	user.DeviceRegained.connect(func(d): heard("DeviceRegained", id(d)))
	user.RouteChanged.connect(func(r): heard("RouteChanged", id(r)))
	user.ActionStarted.connect(func(a): heard("ActionStarted", id(a)))
	user.ActionTriggered.connect(func(a): heard("ActionTriggered", id(a)))
	user.ActionCompleted.connect(func(a): heard("ActionCompleted", id(a)))
	user.SequenceEvent.connect(func(a, n): heard("SequenceEvent", id(a), 1 if n == &"landed" else 2))
	user.Closed.connect(func(): heard("Closed"))
	user.rebinding.RebindCaptured.connect(func(rebind_id, s): heard("RebindCaptured", id(s)))
	user.control_schemes.ControlSchemeChanged.connect(func(s): heard("ControlSchemeChanged", id(s)))

# The custom predicate of the odd players' pad binding.
func watch_capture(capture) -> void:
	capture.Completed.connect(func(s): heard("CaptureCompleted", id(s), 1 if s != null else 2))


func allow(scope) -> bool:
	return scope != null

func _process(_delta: float) -> void:
	_kept_devices = EnhancedInput.get_devices()
	for user in _users:
		if not user.is_open():
			continue
		_kept_state = user.get_state("jump")
		var _a = user.get_all_states()
		var _u = user.get_usable_devices()
		var _o = user.get_owned_devices()
		# Read what came back, as a HUD does: a call on a returned object runs its C# code through its GC handle.
		for d in _u:
			if d != null and d.get_display_name() != "":
				_reads += 1
		var state_device = _kept_state.get("device") if _kept_state != null else null
		if state_device != null and state_device.get_guid() != "":
			_reads += 1
		var _t = user.get_trigger_progress("jump")
		var contexts: Array = user.get_contexts()
		if not contexts.is_empty():
			_kept_bindings = user.layouts.get_bindings(contexts[0])
		_polls += 1

func result() -> Dictionary:
	var out := {}
	for sig in _count:
		out[sig] = [_count[sig], _hash.get(sig, 0)]
	return out

func polls() -> int:
	return _polls

func reads() -> int:
	return _reads
