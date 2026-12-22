shader_type canvas_item;

uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear;
uniform vec4 tint_color : source_color = vec4(0.05, 0.25, 0.32, 0.55);
uniform float distortion_strength : hint_range(0.0, 0.05) = 0.006;
uniform float wave_speed : hint_range(0.0, 10.0) = 2.5;
uniform float wave_frequency : hint_range(1.0, 50.0) = 18.0;
uniform float vignette_intensity : hint_range(0.0, 1.0) = 0.45;

void fragment() {
	// Лёгкое волнообразное искажение по экрану
	vec2 uv = SCREEN_UV;
	uv.x += sin(uv.y * wave_frequency + TIME * wave_speed) * distortion_strength;
	uv.y += cos(uv.x * wave_frequency * 0.8 + TIME * wave_speed * 1.1) * distortion_strength;
	uv = clamp(uv, vec2(0.001), vec2(0.999));

	vec4 screen_col = texture(screen_texture, uv);

	// Виньетка по краям экрана (имитация давления и мутности воды)
	vec2 centered_uv = SCREEN_UV * 2.0 - 1.0;
	float vignette = clamp(1.0 - dot(centered_uv, centered_uv) * vignette_intensity, 0.0, 1.0);

	// Смешиваем экран с цветом воды и виньеткой
	vec3 underwater_rgb = mix(screen_col.rgb, tint_color.rgb, tint_color.a);
	underwater_rgb *= mix(0.65, 1.0, vignette);

	COLOR = vec4(underwater_rgb, 1.0);
}
