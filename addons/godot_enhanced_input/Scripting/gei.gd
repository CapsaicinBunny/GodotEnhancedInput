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

## Flags: combine with |.
enum ActionOverrideFields {
	NONE = 0,
	MODIFIERS = 1,
	TRIGGERS = 2,
	EVENTS = 4,
	ACCUMULATION = 8,
}

## Flags: combine with |.
enum ActionValueFlags {
	NONE = 0,
	PRESENT = 1,
	VALID = 2,
	ACTUATED = 4,
	COHERENT = 8,
	POSITION_TRACKED = 16,
	ROTATION_TRACKED = 32,
	LINEAR_VELOCITY_TRACKED = 64,
	ANGULAR_VELOCITY_TRACKED = 128,
	ERASER = 256,
	HOVERING = 512,
	LATCHED = 1024,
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

## Flags: combine with |.
enum BindingOverrideFields {
	NONE = 0,
	SOURCE = 1,
	MODIFIERS = 2,
	TRIGGERS = 4,
	ENABLED = 8,
	GLYPH = 16,
	GROUPS = 32,
	CONTROLLERS = 64,
	REBIND_ID = 128,
}

enum CalibrationTarget {
	STICK = 0,
	TRIGGER = 1,
	WHEEL = 2,
	PEDAL = 3,
	GYROSCOPE = 4,
	AXIS = 5,
	ACCELEROMETER = 6,
	MAGNETOMETER = 7,
	PEN_PRESSURE = 8,
	TOUCHPAD = 9,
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

## Flags: combine with |.
enum ContextConflict {
	NONE = 0,
	PRIORITY = 1,
	OPTIONS = 2,
}

enum ControllerFamily {
	UNKNOWN = 0,
	GENERIC = 1,
	XBOX_360 = 2,
	XBOX_ONE = 3,
	XBOX_SERIES = 4,
	XBOX_ELITE = 5,
	PLAY_STATION_3 = 6,
	PLAY_STATION_4 = 7,
	PLAY_STATION_5 = 8,
	PLAY_STATION_5_EDGE = 9,
	SWITCH_PRO = 10,
	JOY_CON_LEFT = 11,
	JOY_CON_RIGHT = 12,
	JOY_CON_PAIR = 13,
	NINTENDO_OTHER = 14,
	STEAM_DECK = 15,
	STEAM_CONTROLLER = 16,
	STEAM_VIRTUAL = 17,
	WEB_STANDARD = 18,
	VIVE_CONTROLLER = 19,
	VALVE_INDEX = 20,
	META_TOUCH = 21,
	MIXED_REALITY = 22,
}

## Flags: combine with |.
enum ControllerFeatures {
	NONE = 0,
	RUMBLE = 1,
	TRIGGER_RUMBLE = 2,
	ADAPTIVE_TRIGGERS = 4,
	LIGHT = 8,
	MOTION_SENSORS = 16,
	TOUCHPAD = 32,
	BACK_BUTTONS = 64,
	TRACKPADS = 128,
	MICROPHONE = 256,
	SHARE_BUTTON = 512,
	HD_HAPTICS = 1024,
}

## Flags: combine with |.
enum ControllerFamilies {
	NONE = 0,
	XBOX_360 = 1,
	XBOX_ONE = 2,
	XBOX_SERIES = 4,
	XBOX_ELITE = 8,
	PLAY_STATION_3 = 16,
	PLAY_STATION_4 = 32,
	PLAY_STATION_5 = 64,
	PLAY_STATION_5_EDGE = 128,
	SWITCH_PRO = 256,
	JOY_CON_PAIR = 512,
	JOY_CON_LEFT = 1024,
	JOY_CON_RIGHT = 2048,
	NINTENDO_OTHER = 4096,
	STEAM_DECK = 8192,
	STEAM_CONTROLLER = 16384,
	STEAM_VIRTUAL = 32768,
	GENERIC = 65536,
	VIVE_CONTROLLER = 131072,
	VALVE_INDEX = 262144,
	META_TOUCH = 524288,
	MIXED_REALITY = 1048576,
}

enum DeviceKind {
	OTHER = 0,
	KEYBOARD_MOUSE = 1,
	JOYPAD = 2,
	TOUCH = 3,
	PEN = 4,
	CUSTOM = 5,
}

enum DeviceRole {
	OTHER = 0,
	KEYBOARD_MOUSE = 1,
	TOUCHSCREEN = 2,
	PEN = 3,
	GAMEPAD = 4,
	WHEEL = 5,
	PEDALS = 6,
	FLIGHT_STICK = 7,
	THROTTLE = 8,
	XR_CONTROLLER = 9,
	XR_HAND = 10,
	HEAD_TRACKER = 11,
	EYE_TRACKER = 12,
}

enum ExplicitOwnerKind {
	NONE = 0,
	BINDING = 1,
	INJECTION = 2,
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
	EXTENSION_FAULT = 16,
}

## Flags: combine with |.
enum InputEdges {
	NONE = 0,
	PRESSED = 1,
	RELEASED = 2,
}

enum InputLoop {
	PHYSICS = 0,
	PROCESS = 1,
}

enum IntakeStage {
	DIRECT = 0,
	EARLY = 1,
	UNHANDLED = 2,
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

enum RawKind {
	PHYSICAL_KEY = 0,
	LOGICAL_KEY = 1,
	KEY_LABEL = 2,
	MOUSE_BUTTON = 3,
	MOUSE_MOTION = 4,
	MOUSE_POSITION = 5,
	JOY_BUTTON = 6,
	JOY_AXIS = 7,
	INPUT_MAP_ACTION = 8,
	VIRTUAL = 9,
	TOUCH_PRESSED = 10,
	TOUCH_POSITION = 11,
	TOUCH_DRAG = 12,
	MOUSE_WHEEL = 13,
	GESTURE = 14,
	PEN_PRESSURE = 15,
	PEN_TILT = 16,
	PEN_ERASER = 17,
	MOTION = 18,
	DEVICE_CONTROL = 19,
	JOY_TOUCHPAD = 20,
	TOUCH_PRESSURE = 21,
	TOUCH_VELOCITY = 22,
	TOUCH_COUNT = 23,
	POINTER_RAY_ORIGIN = 24,
	POINTER_RAY_DIRECTION = 25,
	MOUSE_SCREEN_MOTION = 26,
}

enum ReadStatus {
	VALUE = 0,
	NO_STATE = 1,
	ABSENT = 2,
	INVALID = 3,
	INCOMPATIBLE = 4,
	NOT_SUPPORTED = 5,
}

enum RebindCaptureCancelReason {
	CANCEL_INPUT = 0,
	CANCELED_BY_CODE = 1,
	TIMED_OUT = 2,
	REPLACED = 3,
	SESSION_ENDED = 4,
	USER_CLOSED = 5,
}

enum RebindCaptureStatus {
	WAITING = 0,
	CAPTURED = 1,
	CANCELED = 2,
	TIMED_OUT = 3,
	REPLACED = 4,
}

enum RouteConflictReason {
	CLAIMED_EXCLUSIVELY = 0,
	NOT_SHARED = 1,
	FILTERS_OVERLAP = 2,
	INPUT_MAP_POLLED = 3,
}

enum TickMode {
	AUTO = 0,
	PROCESS = 1,
	PHYSICS = 2,
	MANUAL = 3,
}

## Flags: combine with |.
enum TrackingFlags {
	NONE = 0,
	POSITION = 1,
	ROTATION = 2,
	LINEAR_VELOCITY = 4,
	ANGULAR_VELOCITY = 8,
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

enum ValueAccumulation {
	STRONGEST = 0,
	SUM = 1,
}
