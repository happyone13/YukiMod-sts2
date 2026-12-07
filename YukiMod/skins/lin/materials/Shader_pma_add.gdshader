shader_type canvas_item;
render_mode blend_add, unshaded;

varying float tint_alpha;

void vertex() {
	tint_alpha = COLOR.a;
}

void fragment() {
	// Godot multiplies both source RGB and source alpha by source alpha.
	float blend_alpha = sqrt(COLOR.a);
	COLOR.rgb = blend_alpha > 0.0 ? COLOR.rgb * tint_alpha / blend_alpha : vec3(0.0);
	COLOR.a = blend_alpha;
}
