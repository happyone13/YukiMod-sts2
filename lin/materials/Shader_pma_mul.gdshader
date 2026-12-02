shader_type canvas_item;
render_mode blend_mul, unshaded;

varying float tint_alpha;

void vertex() {
	tint_alpha = COLOR.a;
}

void fragment() {
	// Yuna multiplies the backdrop by the PMA color plus uncovered alpha.
	vec3 source_rgb = COLOR.a > 0.0 ? COLOR.rgb * tint_alpha : vec3(0.0);
	COLOR.rgb = source_rgb + vec3(1.0 - COLOR.a);
	COLOR.a = 1.0;
}
