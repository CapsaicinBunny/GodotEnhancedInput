extends Node2D
## The player character: reads its user's physics frame.

const WALK_SPEED := 200.0
const SPRINT_SPEED := 350.0
const JUMP_VELOCITY := -420.0
const GRAVITY := 1200.0
const COYOTE_SECONDS := 0.1
const JUMP_BUFFER_SECONDS := 0.15

@export var player: InputUserNode
@export var run: EnhancedInputAction
@export var jump: EnhancedInputAction
@export var sprint: EnhancedInputAction

var velocity := Vector2.ZERO
var on_floor := true
var jumps := 0
var air_time := 0.0


func _physics_process(delta: float) -> void:
	var frame: InputFrame = player.get_user().physics

	var speed := SPRINT_SPEED if frame.is_input_down(sprint) else WALK_SPEED
	velocity.x = frame.get_float(run) * speed

	air_time = 0.0 if on_floor else air_time + delta
	var can_jump := on_floor or air_time <= COYOTE_SECONDS
	if can_jump and frame.try_consume_buffered_trigger(jump, JUMP_BUFFER_SECONDS):
		velocity.y = JUMP_VELOCITY
		on_floor = false
		air_time = COYOTE_SECONDS + 1.0
		jumps += 1
	if velocity.y < 0.0 and frame.was_released(jump):
		velocity.y *= 0.5

	if not on_floor:
		velocity.y += GRAVITY * delta
	position += velocity * delta
	if position.y >= 0.0:
		position.y = 0.0
		velocity.y = 0.0
		on_floor = true
