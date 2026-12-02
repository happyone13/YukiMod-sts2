shader_type canvas_item;

uniform vec4 top_color : source_color = vec4(0.0, 0.0, 0.0, 0.0);
uniform vec4 bottom_color : source_color = vec4(0.0, 0.0, 0.0, 0.5);
uniform float fade_start : hint_range(0.0, 1.0) = 0.0;
uniform float fade_end : hint_range(0.0, 1.0) = 1.0;

void fragment() {
    float t = UV.y;
    
    // 将 fade_start 到 fade_end 的范围映射到 0~1
    float alpha = smoothstep(fade_start, fade_end, t);
    
    // 从下往上渐变：底部不透明，顶部透明
    // 所以 alpha 需要反转（UV.y=0 是顶部，UV.y=1 是底部）
    alpha = 1.0 - alpha;
    
    vec4 grad_color = mix(top_color, bottom_color, alpha);
    COLOR = grad_color;
}
