## Named values for the plugin's enums, for GDScript: pass GEI.ConflictPolicy.SWAP where a method takes a
## policy, and compare GEI.TriggerPhase.TRIGGERED with what get_phase returns. Written from the C# enums by
## GdscriptConstantsTests (GEI_WRITE_API=1): do not edit by hand.
class_name GEI
extends Object

## Flags: combine with |.
enum ActionEvents {
	NONE = 0,
	STARTED = 1,
	ONGOING = 2,
	TRIGGERED = 4,
	COMPLETED = 8,
	CANCELED = 16,
	ALL = 31,
}

enum ActionValueKind {
	DIGITAL = 0,
	AXIS_1D = 1,
	AXIS_2D = 2,
	AXIS_3D = 3,
	AXIS_4D = 4,
	QUATERNION = 5,
	EULER = 6,
	INTEGER = 7,
	ENUM = 8,
	POSE_2D = 9,
	POSE_3D = 10,
	RAY_3D = 11,
	TOUCH_CONTACT = 12,
	PEN_SAMPLE = 13,
	SKELETON = 14,
	CUSTOM = 15,
}

enum ConflictPolicy {
	ALLOW = 0,
	REJECT = 1,
	SWAP = 2,
	CLEAR_OTHERS = 3,
}

enum ConflictScope {
	SAME_CONTEXT = 0,
	ALL_CONTEXTS = 1,
}

enum ContactPhase {
	NONE = 0,
	BEGAN = 1,
	MOVED = 2,
	STATIONARY = 3,
	ENDED = 4,
	CANCELED = 5,
}

enum DeviceKind {
	OTHER = 0,
	KEYBOARD_MOUSE = 1,
	JOYPAD = 2,
	TOUCH = 3,
	PEN = 4,
	CUSTOM = 5,
}

enum EndReason {
	RELEASED = 0,
	DEVICE_DISCONNECTED = 1,
	FOCUS_LOST = 2,
	APPLICATION_SUSPENDED = 3,
	CONTEXT_REMOVED = 4,
	DEVICE_REASSIGNED = 5,
	BINDING_CHANGED = 6,
	CONTROL_SCHEME_CHANGED = 7,
	BLOCKED = 8,
	PAUSED = 9,
	CLEARED = 10,
	REPLAY = 11,
	TRACKING_LOST = 12,
	SYSTEM_CANCELED = 13,
	TAKEN_OVER = 14,
	LAYOUT_CHANGED = 15,
}

enum InputLoop {
	PHYSICS = 0,
	PROCESS = 1,
}

enum JoypadStyle {
	GENERIC = 0,
	XBOX = 1,
	PLAY_STATION = 2,
	NINTENDO = 3,
	STEAM_DECK = 4,
}

enum KeyMatch {
	PHYSICAL = 0,
	LOGICAL = 1,
	LABEL = 2,
}

enum ProfileLoadStatus {
	NONE = 0,
	LOADED = 1,
	MISSING = 2,
	UNREADABLE = 3,
	NOT_A_PROFILE = 4,
	UNSUPPORTED_FORMAT = 5,
	INVALID_NAME = 6,
}

enum ReadStatus {
	VALUE = 0,
	NO_STATE = 1,
	ABSENT = 2,
	INVALID = 3,
	INCOMPATIBLE = 4,
	NOT_SUPPORTED = 5,
}

enum RebindCaptureStatus {
	WAITING = 0,
	CAPTURED = 1,
	CANCELED = 2,
	TIMED_OUT = 3,
	REPLACED = 4,
}

enum TickMode {
	AUTO = 0,
	PROCESS = 1,
	PHYSICS = 2,
	MANUAL = 3,
}

enum TrackingState {
	UNAVAILABLE = 0,
	PARTIAL = 1,
	TRACKED = 2,
}

enum TriggerPhase {
	IDLE = 0,
	ONGOING = 1,
	TRIGGERED = 2,
}

enum TriggerResistanceMode {
	OFF = 0,
	FEEDBACK = 1,
	WEAPON = 2,
	VIBRATION = 3,
}

enum TriggerSide {
	LEFT = 0,
	RIGHT = 1,
}

enum UserNodeRoute {
	MAIN_WINDOW = 0,
	PARENT_WINDOW = 1,
	DEVICES = 2,
	MANUAL = 3,
	SINGLE_PLAYER = 4,
}
