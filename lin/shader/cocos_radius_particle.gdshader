shader_type particles;
render_mode disable_velocity, disable_force;

// ============================================================================
// cocos_radius_particle.gdshader —— CZN(cocos2d) 半径模式(emitterType=1) 的通用还原
//
// 用途：所有 `.particle` 里 emitterType=1 的发射器统一用这一份 shader，
//       不再为单个特效手写 shader（旧做法见 chizuru_1060_u1_attack_play_pati1.gdshader）。
//       重力模式(emitterType=0) 仍用 ParticleProcessMaterial，见 tools/particle2godot.py。
//
// 语义依据（已用 CZN 原档 + 两个第三方实现交叉验证）：
//   · 粒子在 **maxRadius ± maxRadiusVariance** 上出生，半径随寿命线性收到 minRadius
//     → 故 start_radius = maxRadius，end_radius = minRadius（命名是"寿命起点/终点"而非几何大小）
//   · angle 是**起始角**，且 `-cos` 祖传负号：angle=180° 实际生成在 +X 侧
//   · sourcePosition 在 CZN 里是**环心**（原版 cocos 会丢弃，CZN 扩展了）
//   · cocos 是 y-up，Godot 2D 是 y-down：位置 y 与所有角度都要翻转
//   · 关掉内置积分（disable_velocity/disable_force），位置全部解析式求值，
//     否则 Godot 会把 velocity/gravity 二次叠加到 TRANSFORM 上
//
// 颜色：由转换器把 `lerp(顶点色(t), blendColor, weight)` 烘焙进 Gradient，
//       alpha 恒为 1（权重是混合因子，不是透明度）。见 docs/CFX_to_GPUParticles2D_Guide.md §3.5。
// ============================================================================

uniform sampler2D color_ramp : repeat_disable, filter_linear;

// 发射源（已由转换器做 y 翻转）
uniform vec2 source_position = vec2(0.0);              // 环心
uniform vec2 source_position_variance = vec2(0.0);     // 环心抖动（全宽 = 2×该值）

uniform float angle_degrees = 0.0;                     // 起始角
uniform float angle_variance_degrees = 0.0;

uniform float start_radius = 0.0;                      // = maxRadius
uniform float start_radius_variance = 0.0;
uniform float end_radius = 0.0;                        // = minRadius
uniform float end_radius_variance = 0.0;

uniform float rotate_per_second_degrees = 0.0;         // 环绕角速度（绕环心）
uniform float rotate_per_second_variance_degrees = 0.0;

uniform float lifespan_seconds = 1.0;                  // ± variance，对称随机
uniform float lifespan_variance_seconds = 0.0;

uniform float start_size = 1.0;                        // 设计像素（cocos size = quad 全宽）
uniform float start_size_variance = 0.0;
uniform float finish_size = 0.0;
uniform float finish_size_variance = 0.0;
uniform float texture_size = 100.0;                    // 贴图尺寸，用于把像素尺寸折算成 quad 缩放

uniform float rotation_start_degrees = 0.0;            // 精灵自转
uniform float rotation_start_variance_degrees = 0.0;
uniform float rotation_speed_degrees = 0.0;            // 度/秒
uniform float rotation_speed_variance_degrees = 0.0;
uniform bool use_frozen_emission_transform = false;

// ---------------------------------------------------------------------------
// 随机数：同一个 seed 必须能复算出同一组值。
// start() 与 process() 各自调用一次同一序列，保证两侧一致（process 只做插值，
// 不依赖 start 的局部变量——粒子着色器里局部变量不跨帧保留）。
// ---------------------------------------------------------------------------
float rand_signed(inout uint seed) {
	seed = seed * 747796405u + 2891336453u;
	uint word = ((seed >> ((seed >> 28u) + 4u)) ^ seed) * 277803737u;
	word = (word >> 22u) ^ word;
	return float(word) / 4294967295.0 * 2.0 - 1.0;   // [-1, 1]
}

mat4 build_particle_transform(vec2 position, float sprite_rotation, float sprite_size) {
	float scale_value = max(0.0, sprite_size) / max(0.0001, texture_size);
	float c = cos(sprite_rotation);
	float s = sin(sprite_rotation);
	return mat4(
		vec4(c * scale_value, s * scale_value, 0.0, 0.0),
		vec4(-s * scale_value, c * scale_value, 0.0, 0.0),
		vec4(0.0, 0.0, 1.0, 0.0),
		vec4(position.x, position.y, 0.0, 1.0)
	);
}

// FREE particles retain their birth transform; recompute samples to leave
// USERDATA1/2 available for the frozen 2D basis and origin.
mat4 sampled_particle_transform(uint seed, float age, float life) {
	float life_sample = rand_signed(seed);
	float src_x = source_position.x + rand_signed(seed) * source_position_variance.x;
	float src_y = source_position.y + rand_signed(seed) * source_position_variance.y;
	float angle = radians(angle_degrees + rand_signed(seed) * angle_variance_degrees);
	float r0 = start_radius + rand_signed(seed) * start_radius_variance;
	float r1 = end_radius + rand_signed(seed) * end_radius_variance;
	float spd = radians(rotate_per_second_degrees + rand_signed(seed) * rotate_per_second_variance_degrees);
	float size0 = max(0.0, start_size + rand_signed(seed) * start_size_variance);
	float size1 = max(0.0, finish_size + rand_signed(seed) * finish_size_variance);
	float rot0 = radians(rotation_start_degrees + rand_signed(seed) * rotation_start_variance_degrees);
	float rotv = radians(rotation_speed_degrees + rand_signed(seed) * rotation_speed_variance_degrees);
	if (finish_size < 0.0) {
		size1 = size0;
	}
	float t = clamp(age / life, 0.0, 1.0);
	angle += spd * age;
	float radius = mix(r0, r1, t);
	vec2 position = vec2(src_x - cos(angle) * radius, src_y + sin(angle) * radius);
	return build_particle_transform(position, rot0 + rotv * age, mix(size0, size1, t));
}

void start() {
	uint seed = uint(NUMBER) + 1u + uint(RANDOM_SEED);
	uint initial_seed = seed;

	float life   = max(0.001, lifespan_seconds + rand_signed(seed) * lifespan_variance_seconds);
	float src_x  = source_position.x + rand_signed(seed) * source_position_variance.x;
	float src_y  = source_position.y + rand_signed(seed) * source_position_variance.y;
	float angle  = radians(angle_degrees + rand_signed(seed) * angle_variance_degrees);
	float r0     = start_radius + rand_signed(seed) * start_radius_variance;
	float r1     = end_radius + rand_signed(seed) * end_radius_variance;
	float spd    = radians(rotate_per_second_degrees + rand_signed(seed) * rotate_per_second_variance_degrees);
	float size0  = max(0.0, start_size + rand_signed(seed) * start_size_variance);
	float size1  = max(0.0, finish_size + rand_signed(seed) * finish_size_variance);
	float rot0   = radians(rotation_start_degrees + rand_signed(seed) * rotation_start_variance_degrees);
	float rotv   = radians(rotation_speed_degrees + rand_signed(seed) * rotation_speed_variance_degrees);
	if (finish_size < 0.0) {
		size1 = size0;
	}

	// CUSTOM   = (age, life, angle0, radius0)
	// USERDATA1= (radius_end, angular_speed, src_x, src_y)
	// USERDATA2= (size0, size1, rot0, rot_speed)
	CUSTOM    = vec4(0.0, life, angle, r0);
	USERDATA1 = vec4(r1, spd, src_x, src_y);
	USERDATA2 = vec4(size0, size1, rot0, rotv);

	// 起始位置：cocos 半径模式 pos = src + (-cos θ, +sin θ)·r（y 已翻转）
	vec2 position = vec2(src_x - cos(angle) * r0, src_y + sin(angle) * r0);
	TRANSFORM = build_particle_transform(position, rot0, size0);
	if (use_frozen_emission_transform) {
		CUSTOM.z = float(initial_seed & 65535u);
		CUSTOM.w = float(initial_seed >> 16u);
		USERDATA1 = vec4(EMISSION_TRANSFORM[0].xy, EMISSION_TRANSFORM[1].xy);
		USERDATA2 = vec4(EMISSION_TRANSFORM[3].xy, 0.0, 0.0);
		TRANSFORM = EMISSION_TRANSFORM * TRANSFORM;
	}
	COLOR = texture(color_ramp, vec2(0.0, 0.5));
}

void process() {
	// 注意：particles 的 process() 里**不允许 return**（Godot 语法限制），只能嵌套 if。
	if (ACTIVE) {
		float age  = CUSTOM.x + DELTA;
		float life = max(0.001, CUSTOM.y);
		if (age >= life) {
			ACTIVE = false;
			COLOR = vec4(0.0);
		} else {
			CUSTOM.x = age;

			float t = clamp(age / life, 0.0, 1.0);
			if (use_frozen_emission_transform) {
				mat4 frozen = mat4(
					vec4(USERDATA1.xy, 0.0, 0.0),
					vec4(USERDATA1.zw, 0.0, 0.0),
					vec4(0.0, 0.0, 1.0, 0.0),
					vec4(USERDATA2.xy, 0.0, 1.0)
				);
				uint seed = uint(CUSTOM.z) | (uint(CUSTOM.w) << 16u);
				TRANSFORM = frozen * sampled_particle_transform(seed, age, life);
			} else {
				float angle  = CUSTOM.z + USERDATA1.y * age;              // 环绕累加
				float radius = mix(CUSTOM.w, USERDATA1.x, t);             // 半径线性收放
				vec2 position = vec2(USERDATA1.z - cos(angle) * radius,
									 USERDATA1.w + sin(angle) * radius);
				float sprite_size = mix(USERDATA2.x, USERDATA2.y, t);
				float sprite_rotation = USERDATA2.z + USERDATA2.w * age;
				TRANSFORM = build_particle_transform(position, sprite_rotation, sprite_size);
			}
			COLOR = texture(color_ramp, vec2(t, 0.5));
		}
	}
}
