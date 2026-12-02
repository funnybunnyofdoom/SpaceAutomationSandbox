shader_type canvas_item;
// The deep background (#181): distant galaxies and soft nebula clouds behind the stars, in a star system's tint,
// in 2-pixel blocks with dithered steps like the rest of the art. Each layer moves less than the stars as the view
// moves (parallax); the offsets come from scripts/core/Main.Backdrop.cs, already wrapped to whole noise periods.
// View only.

uniform vec3 tint = vec3(0.25, 0.35, 0.6);   // the nebula's main colour
uniform vec3 tint2 = vec3(0.45, 0.25, 0.55); // its second colour, in the thicker parts
uniform vec2 offset_far;  // galaxies, pixels; wraps at 131072
uniform vec2 offset_mid;  // nebulae, pixels; wraps at 131072
uniform float strength = 1.0;
uniform float seed = 0.0;  // per system: a different sky

varying vec2 at_px;

void vertex() {
	at_px = VERTEX;
}

float bayer(vec2 cell) {
	ivec2 c = ivec2(mod(cell, 4.0));
	int v = (((c.x ^ c.y) & 1) << 3) | ((c.y & 1) << 2) | (((c.x ^ c.y) & 2)) | ((c.y & 2) >> 1);
	return (float(v) + 0.5) / 16.0;
}

float hash(vec2 c) {
	return fract(sin(dot(mod(c, 512.0), vec2(12.9898, 78.233)) + seed * 7.31) * 43758.5453);
}

float noise(vec2 p) {
	vec2 c = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(c), hash(c + vec2(1.0, 0.0)), f.x), mix(hash(c + vec2(0.0, 1.0)), hash(c + vec2(1.0, 1.0)), f.x), f.y);
}

// Clouds: four octaves whose periods (512 cells x 256, 128, 64 and 32 px) all divide 131072, so the wrap never shows.
float cloud(vec2 px) {
	float n = noise(px / 256.0) * 0.5 + noise(px / 128.0 + 11.0) * 0.27 + noise(px / 64.0 + 23.0) * 0.15 + noise(px / 32.0 + 31.0) * 0.08;
	float lanes = noise(px / 128.0 + 41.0); // darker dust where this is high
	return clamp((n - 0.52) * 3.2 - smoothstep(0.6, 0.8, lanes) * 0.6, 0.0, 1.0);
}

// A small distant galaxy in some 256 px cells: a bright core and a tilted, dithered disc.
vec4 galaxy(vec2 px, vec2 cell2) {
	vec2 cell = floor(px / 256.0);
	if (hash(cell + 101.0) > 0.28) return vec4(0.0);
	vec2 centre = (cell + 0.2 + 0.6 * vec2(hash(cell + 3.0), hash(cell + 9.0))) * 256.0;
	float size = 5.0 + 9.0 * hash(cell + 17.0);
	float a = hash(cell + 29.0) * 3.14159;
	vec2 d = px - centre;
	d = vec2(d.x * cos(a) + d.y * sin(a), -d.x * sin(a) + d.y * cos(a));
	float flat_ = 0.3 + 0.5 * hash(cell + 31.0);
	float q = length(d / vec2(size, size * flat_));
	if (q > 1.0) return vec4(0.0);
	float glow = floor((1.0 - q) * 3.0 + bayer(cell2)) / 3.0;
	vec3 c = mix(vec3(0.75, 0.78, 0.9), vec3(1.0, 0.9, 0.75), hash(cell + 37.0));
	return vec4(c, 0.28 * glow + (q < 0.18 ? 0.35 : 0.0));
}

void fragment() {
	vec2 block = floor(at_px / 2.0) * 2.0; // 2-pixel blocks
	vec2 cell = floor(at_px / 2.0);
	vec3 rgb = vec3(0.0);
	float alpha = 0.0;

	float c = cloud(block + offset_mid);
	float band = floor(c * 4.0 + bayer(cell) * 0.9) / 4.0; // dithered steps
	if (band > 0.0) {
		rgb = mix(tint, tint2, smoothstep(0.4, 0.9, c));
		alpha = band * 0.2;
	}
	vec4 g = galaxy(block + offset_far, cell);
	if (g.a > 0.0) {
		rgb = mix(rgb, g.rgb, g.a / max(alpha + g.a, 0.001));
		alpha = max(alpha, g.a);
	}
	COLOR = vec4(rgb, clamp(alpha, 0.0, 1.0) * strength);
}
