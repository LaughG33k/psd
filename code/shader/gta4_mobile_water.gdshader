shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

group_uniforms Colors;
uniform vec4 shallow_color : source_color = vec4(0.08, 0.24, 0.28, 0.85);
uniform vec4 deep_color : source_color = vec4(0.01, 0.06, 0.11, 0.98);
uniform vec4 foam_color : source_color = vec4(0.75, 0.82, 0.85, 1.0);
uniform float fresnel_power : hint_range(1.0, 10.0) = 4.0;
uniform vec4 sky_reflection_color : source_color = vec4(0.35, 0.45, 0.52, 1.0);

group_uniforms Waves_Vertex;
uniform float custom_time = 0.0; // <--- НОВЫЙ ПАРАМЕТР ДЛЯ СИНХРОНИЗАЦИИ С C#
uniform float wave_speed : hint_range(0.0, 5.0) = 1.2;
uniform float wave_height : hint_range(0.0, 2.0) = 0.25;
uniform float wave_frequency : hint_range(0.1, 5.0) = 0.8;

group_uniforms Ripples_Normal;
uniform sampler2D normal_map_1 : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D normal_map_2 : hint_normal, filter_linear_mipmap, repeat_enable;
uniform float normal_scale : hint_range(0.0, 2.0) = 0.6;
uniform float uv_scale : hint_range(0.01, 2.0) = 0.15;
uniform vec2 wind_dir_1 = vec2(0.03, 0.02);
uniform vec2 wind_dir_2 = vec2(-0.02, 0.04);

group_uniforms Depth_And_Foam;
uniform sampler2D depth_texture : hint_depth_texture, repeat_disable, filter_nearest;
uniform float depth_fade_distance : hint_range(0.1, 20.0) = 3.5;
uniform float foam_distance : hint_range(0.01, 3.0) = 0.45;
uniform float foam_cutoff : hint_range(0.0, 1.0) = 0.5;

varying vec3 world_pos;

float calculate_wave(vec2 pos, float time) {
	float w1 = sin(pos.x * wave_frequency + time * wave_speed) * cos(pos.y * wave_frequency * 0.8 + time * wave_speed * 0.9);
	float w2 = sin((pos.x * 0.7 - pos.y * 0.7) * wave_frequency * 1.4 + time * wave_speed * 1.3);
	return (w1 + w2 * 0.5) * wave_height;
}

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;

	// Используем custom_time вместо TIME
	float h = calculate_wave(world_pos.xz, custom_time);
	VERTEX.y += h;

	float eps = 0.1;
	float h_x = calculate_wave(world_pos.xz + vec2(eps, 0.0), custom_time);
	float h_z = calculate_wave(world_pos.xz + vec2(0.0, eps), custom_time);
	NORMAL = normalize(vec3(h - h_x, eps, h - h_z));
}

void fragment() {
	vec2 base_uv = world_pos.xz * uv_scale;
	// Используем custom_time вместо TIME
	vec3 n1 = texture(normal_map_1, base_uv + custom_time * wind_dir_1).xyz;
	vec3 n2 = texture(normal_map_2, base_uv * 1.3 + custom_time * wind_dir_2).xyz;

	NORMAL_MAP = mix(n1, n2, 0.5);
	NORMAL_MAP_DEPTH = normal_scale;

	float depth_raw = texture(depth_texture, SCREEN_UV).r;
	vec3 ndc = vec3(SCREEN_UV * 2.0 - 1.0, depth_raw);
	vec4 view = INV_PROJECTION_MATRIX * vec4(ndc, 1.0);
	view.xyz /= view.w;
	float linear_depth = -view.z;
	float surface_depth = -VERTEX.z;
	float water_depth = max(0.0, linear_depth - surface_depth);

	float depth_factor = clamp(water_depth / depth_fade_distance, 0.0, 1.0);
	vec4 water_col = mix(shallow_color, deep_color, depth_factor);

	float foam_noise = n1.r * n2.g * 2.0;
	float foam_mask = 1.0 - clamp(water_depth / foam_distance, 0.0, 1.0);
	float foam = step(foam_cutoff, foam_mask * foam_noise + foam_mask * 0.4);

	float fresnel = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), fresnel_power);
	vec3 final_albedo = mix(water_col.rgb, sky_reflection_color.rgb, fresnel * 0.75);
	final_albedo = mix(final_albedo, foam_color.rgb, foam * 0.7);

	ALBEDO = final_albedo;
	ALPHA = clamp(water_col.a + foam * 0.5 + fresnel * 0.2, 0.0, 1.0);

	ROUGHNESS = mix(0.08, 0.4, foam);
	SPECULAR = 0.85;
	METALLIC = 0.1;
}
