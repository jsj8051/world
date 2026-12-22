shader_type spatial;
render_mode unshaded, cull_back;

// 每个批次使用局部顶点编号。UV 保留全局格心的整数列、行，跨批次共用同一组纹素。
uniform sampler2D terrain_fields : filter_nearest, repeat_disable;
uniform float coast_detail : hint_range(0.0, 1.0) = 1.0;
uniform float relief_detail : hint_range(0.0, 1.0) = 1.0;
uniform float vegetation_detail : hint_range(0.0, 1.0) = 1.0;
uniform float regional_detail : hint_range(0.0, 1.0) = 1.0;
uniform float local_detail : hint_range(0.0, 1.0) = 0.0;
varying vec3 sphere;
varying vec3 view_normal;
varying vec4 vegetation;
varying vec4 relief;  // 陆高、水深、岸线有符号距离、西北坡向明暗
varying vec4 climate; // 最热月气温、雨量、河流影响、湖面
varying float ruggedness;

void vertex() {
	ivec2 uv = ivec2(UV) * ivec2(3, 1);
	vegetation = texelFetch(terrain_fields, uv, 0);
	vec4 terrain = texelFetch(terrain_fields, uv + ivec2(1, 0), 0);
	climate = texelFetch(terrain_fields, uv + ivec2(2, 0), 0);
	sphere = normalize(VERTEX);
	view_normal = MODELVIEW_NORMAL_MATRIX * sphere;
	// 分开插值陆高与水深，避免近海深度把沿岸山脉抹平。
	relief = vec4(max(terrain.x, 0.0), max(-terrain.x, 0.0), terrain.yz);
	ruggedness = terrain.w;
}

float hash3(vec3 p) {
	p = fract(p * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

// 在球面方向上采样，返回明度与解析梯度。坡向光照不受屏幕像素分组或旋转影响。
vec4 field(vec3 p, float scale, float footprint) {
	float weight = 1.0 - smoothstep(0.28, 0.94, footprint * scale);
	if (weight <= 0.0) return vec4(0.0);
	vec3 b = floor(p * scale);
	vec3 t = fract(p * scale);
	vec3 f = t * t * (3.0 - 2.0 * t);
	vec3 x = vec3(1.0, 0.0, 0.0);
	vec3 y = x.zxy;
	vec3 z = x.yzx;
	vec4 lo = vec4(hash3(b), hash3(b+y), hash3(b+z), hash3(b+y+z));
	vec4 hi = vec4(hash3(b+x), hash3(b+x+y), hash3(b+x+z), hash3(b+x+y+z));
	vec4 yz = mix(lo, hi, f.x);
	vec2 pair = mix(yz.xz, yz.yw, f.y);
	vec4 delta = hi - lo;
	vec3 gradient = vec3(
		mix(mix(delta.x, delta.y, f.y), mix(delta.z, delta.w, f.y), f.z),
		mix(yz.y - yz.x, yz.w - yz.z, f.z),
		pair.y - pair.x);
	return weight * vec4(mix(pair.x, pair.y, f.z) - 0.5, gradient * 6.0 * t * (1.0 - t));
}

vec3 water_color(float depth, float coast, float lake, float grain, float ripple, float foam) {
	float shelf = exp(-depth / 490.0);
	float bank = exp(min(coast, 0.0) * 0.97);
	float shoal = exp(min(coast, 0.0) * (3.1 - shelf * 1.45));
	vec3 sea = mix(vec3(0.030, 0.094, 0.203), vec3(0.060, 0.31, 0.46), exp(-depth / 3650.0));
	vec3 fresh = mix(vec3(0.065, 0.28, 0.37), vec3(0.13, 0.48, 0.49), exp(-depth / 33.0));
	vec3 base = mix(sea, fresh, lake);
	if (coast_detail <= 0.0) return base;
	sea = mix(sea, vec3(0.067, 0.48, 0.54), shelf * 0.73 + 0.26 * bank);
	sea = mix(sea, fresh, lake);
	sea = mix(sea, vec3(0.35, 0.75, 0.68), shoal * (0.75 - 0.43 * lake));
	sea += vec3(0.02, 0.04, 0.035) * (grain + relief.w * 0.65);
	sea += vec3(0.065, 0.095, 0.10) * ripple;
	sea = mix(sea, vec3(0.81, 0.93, 0.85), foam * (0.58 - lake * 0.38));
	return mix(base, sea, coast_detail);
}

// 地表先确定植被，再覆盖岩雪和沙滩。坡向光照最后作用于整片陆地。
vec3 vegetation_color(float variation, float valley, vec4 micro, vec4 small, vec4 fleck, vec3 light_dir) {
	vec3 base = vegetation.rgb / max(vegetation.a, 0.2);
	// 沿河谷加深湿润色。林冠在近景显出亮面与阴面，远景按像素尺寸淡出。
	if (vegetation_detail <= 0.0) return base;
	float moisture = clamp(climate.y + 0.4 * valley, 0.0, 1.0);
	float warm = smoothstep(-2.0, 10.0, climate.x);
	float greenery = smoothstep(0.02, 0.14, base.g - base.r);
	float cover = smoothstep(-0.16, 0.13, variation + moisture * 0.31 - 0.14 + small.x * 0.24);
	float forest = clamp(greenery + valley * 0.6, 0.0, 1.0) * cover * warm;
	vec3 clearing = base * mix(vec3(1.0), vec3(1.30, 1.13, 0.95), greenery * (1.0 - cover));
	clearing = mix(clearing, vec3(0.35, 0.49, 0.25), valley * warm * 0.61);
	vec3 leaves = mix(clearing * vec3(0.72, 0.86, 0.83), vec3(0.12, 0.31, 0.23), moisture * 0.52);
	vec3 soil = mix(clearing, leaves, forest);
	soil += vec3(0.115, 0.12, 0.075) * variation;
	soil += (0.068 * micro.x + 0.081 * small.x + 0.085 * fleck.x) * (0.65 + forest);
	return mix(base, soil - forest * 0.065 * dot(fleck.yzw, light_dir), vegetation_detail);
}

vec3 exposed_ground(vec3 soil, float latitude_y, float height, float coast, float rugged, float variation, float valley) {
	// 岩层随真实高差增强，积雪结合当地最热月气温与海拔。
	float rock = smoothstep(1450.0, 3950.0, height + 705.0 * variation + 750.0 * rugged);
	float snowline = 4850.0 - 3000.0 * pow(abs(latitude_y), 3.0);
	float snow = max(1.0 - smoothstep(-1.5, 2.0, climate.x - variation * 3.0),
		smoothstep(snowline - 460.0, snowline + 340.0, height + variation * 940.0));
	soil = mix(soil, vec3(0.51, 0.45, 0.39) + variation * 0.15, rock);
	soil = mix(soil, vec3(0.86, 0.90, 0.94), snow);
	float beach = (1.0 - smoothstep(0.0, 0.14 + variation * 0.08, coast)) * (1.0 - smoothstep(40.0, 430.0, height));
	soil = mix(soil, vec3(0.87, 0.78, 0.56), coast_detail * beach * (1.0 - snow) * (0.86 - 0.55 * valley));
	return soil;
}

float relief_light(vec3 light_dir, float rugged, float height, vec4 crests, vec4 grain, vec4 fine, vec4 micro, vec4 small) {
	float base = 1.0 + 0.18 * relief.w;
	if (relief_detail <= 0.0) return base;
	float folds = crests.x + 0.42 * grain.x + 0.22 * fine.x + 0.095 * micro.x;
	vec3 slopes = crests.yzw + 0.72 * grain.yzw + 0.74 * fine.yzw + 0.61 * micro.yzw + 0.36 * small.yzw;
	float slope = tanh(dot(slopes, light_dir) * 1.27) * smoothstep(0.0, 0.06, abs(folds)) * sign(folds);
	float strength = 0.18 + 0.22 * smoothstep(260.0, 1350.0, height) + 0.6 * rugged;
	float detailed = 1.0 + 0.34 * relief.w + strength * (0.35 * slope + 0.25 * (0.37 - abs(1.7 * folds)));
	return mix(base, detailed, relief_detail);
}

void fragment() {
	vec3 p = normalize(sphere);
	vec3 normal = normalize(view_normal);
	float pixel = max(length(dFdx(p)), length(dFdy(p)));
	float facing = clamp(dot(normal, VIEW), 0.0, 1.0);
	float broad = field(p, 61.0, pixel).x;
	vec3 q = p + vec3(broad, field(p.yzx, 72.0, pixel).x, field(p.zxy, 57.0, pixel).x) * 0.005;
	vec4 grain = vec4(0.0), fine = vec4(0.0), micro = vec4(0.0), small = vec4(0.0), fleck = vec4(0.0);
	if (regional_detail > 0.0) {
		grain = field(q, 192.0, pixel);
		fine = field(q + 0.0016 * grain.x, 528.0, pixel);
		grain *= regional_detail;
		fine *= regional_detail;
	}
	if (local_detail > 0.0) {
		micro = field(q + 0.0005 * fine.x, 1360.0, pixel) * local_detail;
		small = field(q, 3120.0, pixel) * local_detail;
		fleck = field(q, 8200.0, pixel) * local_detail;
	}
	float variation = broad * 0.51 + grain.x * 0.49 + fine.x * 0.35 + micro.x * 0.25 + small.x * 0.19;
	float coast_noise = dot(vec4(grain.x, fine.x, micro.x, small.x), vec4(0.55, 0.34, 0.19, 0.10));
	float coast = relief.z + coast_noise * (1.0 - smoothstep(0.15, 0.50, abs(vegetation.a - 0.5)));
	float aa = max(fwidth(coast) * 0.55, 0.004);
	float land = smoothstep(-aa, aa, coast);
	float height = relief.x / max(vegetation.a, 0.2);
	float depth = relief.y / max(1.0 - vegetation.a, 0.2);
	float lake = clamp(climate.w / max(1.0 - vegetation.a, 0.2), 0.0, 1.0);

	vec3 surface = vec3(0.0);
	if (land < 1.0) {
		float foam = local_detail * (1.0 - smoothstep(0.0, 0.035 + aa, abs(coast + 0.026 + small.x * 0.032)));
		float ripple = (small.y + fleck.z) * 0.23 + 0.08 * micro.z;
		surface = water_color(depth, coast, lake, variation, ripple, foam);
		float glint = pow(max(0.0, dot(reflect(-VIEW, normal), normalize(vec3(-0.52, 0.65, 0.56)))), 15.0);
		surface += vec3(0.14, 0.15, 0.13) * glint * max(0.0, 1.0 + variation + 2.2 * ripple);
	}
	if (land > 0.0) {
		float valley = smoothstep(0.10, 0.90, climate.z + variation * 0.16);
		float rugged = smoothstep(0.01, 0.82, ruggedness);
		vec3 east = normalize(cross(vec3(0.0, 1.0, 0.0), p) + vec3(0.00001, 0.0, 0.0));
		vec3 light_dir = normalize(cross(p, east) - east);
		vec3 soil = vegetation_color(variation, valley, micro, small, fleck, light_dir);
		soil = exposed_ground(soil, p.y, height, coast, rugged, variation, valley);
		vec4 crests = relief_detail > 0.0 ? field(q + grain.x * 0.0018, 118.0, pixel) : vec4(0.0);
		soil *= relief_light(light_dir, rugged, height, crests, grain, fine, micro, small);
		surface = mix(surface, soil, land);
	}

	float light = dot(normal, normalize(vec3(-0.48, 0.64, 0.78)));
	surface *= 0.82 + 0.23 * light;
	surface = mix(surface, vec3(0.48, 0.73, 0.88), 0.72 * pow(1.0 - facing, 3.5));
	ALBEDO = OUTPUT_IS_SRGB ? surface : pow(max(surface, vec3(0.0)), vec3(2.2));
}
