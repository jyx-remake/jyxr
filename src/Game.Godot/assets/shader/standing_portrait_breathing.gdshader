shader_type canvas_item;

uniform float breath_speed : hint_range(0.2, 6.0) = 1.8;
uniform float breath_scale_y : hint_range(0.0, 0.05) = 0.012;
uniform float sway_x : hint_range(0.0, 0.03) = 0.004;
uniform float enabled : hint_range(0.0, 1.0) = 1.0;

uniform vec2 portrait_size = vec2(1.0);

void vertex() {
	// Deform the quad around its feet, keeping atlas UVs and canvas modulation intact.
	float weight = clamp(1.0 - VERTEX.y / portrait_size.y, 0.0, 1.0) * enabled;
	float phase = TIME * breath_speed;
	VERTEX.y -= portrait_size.y * weight * (sin(phase) * 0.5 + 0.5) * breath_scale_y;
	VERTEX.x += portrait_size.x * weight * sin(phase * 0.65) * sway_x;
}
