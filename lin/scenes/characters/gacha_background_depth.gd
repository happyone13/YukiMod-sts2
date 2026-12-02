extends Node2D


func _ready() -> void:
	_normalize_canvas_depth(self)


func _normalize_canvas_depth(node: Node) -> void:
	if node is CanvasItem:
		(node as CanvasItem).z_index = 0
	for child in node.get_children():
		_normalize_canvas_depth(child)
