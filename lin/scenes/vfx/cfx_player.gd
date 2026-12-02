extends Node2D

signal cfx_trace(kind: String, node_path: String, detail: String)
signal cfx_command_finished

enum CommandStatus { INACTIVE, PLAYING, FINISHED }

@export var autoplay := true
@export var spine_intros: Dictionary[StringName, String] = {}

var _elapsed := 0.0
var _spines: Array[Dictionary] = []
var _emitters: Array[Dictionary] = []
var _attachments: Array[Dictionary] = []
var _trace_enabled := false
var _command_status := CommandStatus.INACTIVE

func _ready() -> void:
	process_priority = 1
	_trace_enabled = cfx_trace.has_connections()
	if autoplay:
		play()
	else:
		set_process(false)

func play() -> void:
	_play(false)

func play_command() -> bool:
	return _play(true)

func get_command_status() -> int:
	return _command_status

func _play(as_command: bool) -> bool:
	_command_status = CommandStatus.PLAYING if as_command else CommandStatus.INACTIVE
	_elapsed = 0.0
	_spines.clear()
	_emitters.clear()
	_attachments.clear()
	var spines_by_node := {}
	for layer in get_children():
		if not layer.has_meta("cfx_delay"):
			continue
		var layer_delay := _sample(layer.get_meta("cfx_delay"))
		var layer_life := _sample(layer.get_meta("cfx_lifetime"))
		if layer.get_class() == "SpineSprite":
			layer.hide()
			var state: Object = layer.call("get_animation_state")
			state.call("clear_tracks")
			var speed: float = layer.get_meta("cfx_speed")
			state.call("set_time_scale", speed)
			var animation: String = layer.get_meta("cfx_animation")
			var loop: bool = layer.get_meta("cfx_loop")
			var intro := spine_intros.get(layer.name, "") as String if loop else ""
			var lifetime := layer_life
			var track_completion := as_command and lifetime <= 0.0 and not loop
			if not as_command and lifetime <= 0.0 and not loop:
				var data: Object = layer.get("skeleton_data_res")
				var clip: Object = data.call("find_animation", animation)
				lifetime = float(clip.call("get_duration")) / speed
			var playback := {
				"node": layer, "state": state, "animation": animation, "loop": loop, "intro": intro,
				"delay": layer_delay, "end": layer_delay + lifetime if lifetime > 0.0 else INF, "started": false,
				"track_completion": track_completion, "done": false,
			}
			_spines.append(playback)
			spines_by_node[layer] = playback
		var emitter_delays := {}
		for child in layer.get_children():
			if child is not GPUParticles2D:
				continue
			child.hide()
			child.emitting = false
			var emitter_index: int = child.get_meta("cfx_emitter_index")
			if not emitter_delays.has(emitter_index):
				emitter_delays[emitter_index] = _sample(child.get_meta("cfx_emitter_delay"))
			var start: float = layer_delay + emitter_delays[emitter_index]
			var duration: float = child.get_meta("cfx_emitter_duration")
			var end := start + duration if duration >= 0.0 else INF
			if layer_life > 0.0:
				end = minf(end, layer_delay + layer_life)
			_emitters.append({"node": child, "start": start, "end": end, "started": false, "layer": layer, "carrier": {}})
		if layer.has_meta("cfx_attach_node"):
			var anchor: Node = get_node(layer.get_meta("cfx_attach_node"))
			var skeleton: Object = anchor.call("get_skeleton")
			var bone: Object = skeleton.call("find_bone", layer.get_meta("cfx_attach_bone"))
			if bone != null:
				_attachments.append({"layer": layer, "bone": bone})
			else:
				push_error("CFX attachment bone missing: " + str(layer.get_meta("cfx_attach_bone")))
	if as_command:
		for spine in _spines:
			if not spine.track_completion and is_inf(spine.end):
				stop()
				return false
		for emitter in _emitters:
			if not is_inf(emitter.end):
				continue
			# A continuous attached emitter belongs to its finite carrier, not to its particle tail.
			var layer: Node = emitter.layer
			var anchor := get_node_or_null(layer.get_meta("cfx_attach_node")) if layer.has_meta("cfx_attach_node") else layer
			if not spines_by_node.has(anchor):
				stop()
				return false
			emitter.carrier = spines_by_node[anchor]
	set_process(true)
	_tick()
	return true

func stop() -> void:
	_command_status = CommandStatus.INACTIVE
	for layer in _spines:
		layer.node.hide()
		layer.state.call("clear_tracks")
	for emitter in _emitters:
		emitter.node.emitting = false
	set_process(false)

func _process(delta: float) -> void:
	_elapsed += delta
	_tick()

func _tick() -> void:
	var pending := false
	for layer in _spines:
		if layer.done:
			continue
		var complete: bool = _elapsed >= layer.end
		if layer.track_completion and layer.started:
			var current: Object = layer.state.call("get_current", 0)
			if current == null:
				stop()
				return
			complete = bool(current.call("is_complete"))
		if complete:
			layer.done = true
			if layer.node.visible:
				if _trace_enabled:
					var track: Object = layer.state.call("get_current", 0)
					var track_s: float = track.call("get_track_time") if track != null else -1.0
					cfx_trace.emit("spine.end", str(layer.node.name), "clip=%s clock_s=%.3f track_s=%.3f" % [layer.animation, _elapsed, track_s])
				layer.node.hide()
				layer.state.call("clear_tracks")
			continue
		pending = true
		if _elapsed >= layer.delay and not layer.started:
			layer.node.show()
			var track: Object
			if not layer.intro.is_empty():
				track = layer.state.call("set_animation", layer.intro, false, 0)
				if track != null:
					layer.state.call("add_animation", layer.animation, 0.0, true, 0)
			if track == null:
				track = layer.state.call("set_animation", layer.animation, layer.loop, 0)
			layer.started = true
			if _command_status == CommandStatus.PLAYING and track == null:
				stop()
				return
			if _trace_enabled:
				var clip: Object = track.call("get_animation") if track != null else null
				var actual: String = clip.call("get_name") if clip != null else "<none>"
				var first: String = layer.intro if not layer.intro.is_empty() else layer.animation
				cfx_trace.emit("spine.start", str(layer.node.name), "clip=%s actual=%s clock_s=%.3f end_s=%.3f" % [first, actual, _elapsed, layer.end])
	for attachment in _attachments:
		var layer: Node2D = attachment.layer
		var pose: Transform2D = attachment.bone.call("get_global_transform")
		pose = global_transform.affine_inverse() * pose
		var local: Transform2D = layer.get_meta("cfx_attach_offset")
		var inherit_rotation: bool = layer.get_meta("cfx_attach_rotation")
		var inherit_scale: bool = layer.get_meta("cfx_attach_scale")
		var basis := Transform2D(pose.get_rotation() if inherit_rotation else 0.0,
			pose.get_scale() if inherit_scale else Vector2.ONE, 0.0, pose.origin)
		layer.transform = basis * local
	for emitter in _emitters:
		if _elapsed >= emitter.end or (not emitter.carrier.is_empty() and emitter.carrier.done):
			if _trace_enabled and emitter.node.emitting:
				cfx_trace.emit("particles.stop", str(emitter.node.name), "clock_s=%.3f reason=duration" % _elapsed)
			emitter.node.emitting = false
			continue
		pending = true
		if _elapsed >= emitter.start and not emitter.started:
			var node: GPUParticles2D = emitter.node
			node.show()
			node.restart()
			node.emitting = true
			emitter.started = true
			if _trace_enabled:
				cfx_trace.emit("particles.start", str(node.name), "clock_s=%.3f end_s=%.3f emitting=%s" % [_elapsed, emitter.end, node.emitting])
	set_process(pending)
	if not pending and _command_status == CommandStatus.PLAYING:
		_command_status = CommandStatus.FINISHED
		cfx_command_finished.emit()

func _sample(interval: Vector2) -> float:
	return randf_range(interval.x, interval.y) if interval.x != interval.y else interval.x
