extends SpineSprite

## 让 SpineSprite 在运行时真正播起来。
##
## 为什么需要它：SpineSprite 上的 preview_skin / preview_animation 只是**编辑器预览**属性，
## 运行时不生效（实测：只设 preview_* 的骨架在游戏里停在 setup pose，脸/表情附件都不显示）。
## 运行时必须显式 set_skin_by_name + set_animation。
##
## 用法：挂在 SpineSprite 上，填 skin / animation / loop。

@export var skin: String = "normal"
@export var animation: String = "idle"
@export var loop: bool = true
@export var start_time: float = 0.0

func _ready() -> void:
	play_now()

func play_now() -> void:
	if skeleton_data_res == null:
		return
	var skeleton: Object = call("get_skeleton")
	if skeleton != null and not skin.is_empty():
		skeleton.call("set_skin_by_name", skin)
		skeleton.call("set_to_setup_pose")
	var state: Object = call("get_animation_state")
	if state == null or animation.is_empty():
		return
	state.call("clear_tracks")
	state.call("set_animation", animation, loop, 0)
	if start_time > 0.0:
		skeleton.call("set_time", start_time)
