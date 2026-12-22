shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never, fog_disabled;

// 风场和洋流共用一个带状模板，每条流线是一个实例。左右顶点读取相同的采样点。
// 宽度是屏幕 px，在 vertex 里按投影后的横向方向展开；
// 深度层次靠 NDC 偏移，不把顶点抬离地表（掠射角下抬升会横向漂移）。
uniform vec2 u_viewport = vec2(1920.0, 1080.0);
uniform sampler2DArray u_flow_points : filter_nearest, repeat_disable;
uniform float u_cycle = 0.22;
uniform float u_rate = 0.55;
uniform float u_time = 0.0;
uniform float u_tail_scale = 1.0;
uniform float u_density = 1.0;
uniform float u_layer_opacity = 1.0;
uniform float u_min_arc = 0.0;
uniform float u_arrow_width_px = 7.0;
uniform float u_depth_bias = 0.00006;
uniform float u_base = 0.10;

varying float v_cross;
varying float v_u;
varying float v_phase;
varying float v_end;
varying vec3 v_color;
varying float v_density;
varying float v_arc;
varying float v_half_width;

float line_cycle(float phase) {
	// 每条流线 ±22% 的周期：打散"所有线等间距排点"的规则感；只依赖线相位，不随 zoom 变。
	return u_cycle * (0.78 + 0.44 * fract(phase * 17.17));
}

float comet_phase(float u, float phase, float cycle) {
	// p=0 是箭头尖端；p>0 落在头后方（u 更小），越靠后尾迹越淡。
	return fract(phase - u / cycle + u_time * u_rate);
}

vec3 decode_side(vec2 oct) {
	vec2 f = oct * (2.0 / 65535.0) - 1.0;
	vec3 side = vec3(f, 1.0 - abs(f.x) - abs(f.y));
	float t = max(-side.z, 0.0);
	side.xy += mix(vec2(t), vec2(-t), greaterThanEqual(side.xy, vec2(0.0)));
	return normalize(side);
}

void vertex() {
	// 短线的多余顶点重复最后一对，形成零面积三角形，绝不读取下一条线。
	int point = int(INSTANCE_CUSTOM.x) + min(int(VERTEX.x), int(INSTANCE_CUSTOM.y) - 1);
	int columns = textureSize(u_flow_points, 0).x / 2;
	ivec3 uv = ivec3((point % columns) * 2, point / columns, int(INSTANCE_CUSTOM.w));
	vec4 center_time = texelFetch(u_flow_points, uv, 0);
	vec4 style = texelFetch(u_flow_points, uv + ivec3(1, 0, 0), 0);
	ivec3 encoded = ivec3(style.xyz);
	vec3 side = decode_side(vec2(encoded.xy >> ivec2(8)));
	vec4 tint = vec4(ivec4(encoded.x & 255, encoded.y & 255, (encoded.z >> 8) & 255, encoded.z & 255)) / 255.0;
	v_density = 1.0 - float(encoded.z >> 16) / 255.0;
	v_half_width = style.w * 0.5;
	v_arc = fract(INSTANCE_CUSTOM.w);
	float phase = INSTANCE_CUSTOM.z;
	vec3 center = center_time.xyz;
	vec4 c0 = PROJECTION_MATRIX * (MODELVIEW_MATRIX * vec4(center, 1.0));
	vec4 c1 = PROJECTION_MATRIX * (MODELVIEW_MATRIX * vec4(center + side * 0.001, 1.0));
	float w0 = max(abs(c0.w), 1e-6);
	float w1 = max(abs(c1.w), 1e-6);
	vec2 s0 = (c0.xy / w0) * u_viewport;
	vec2 s1 = (c1.xy / w1) * u_viewport;
	vec2 d = s1 - s0;
	float dl = length(d);
	vec2 dir = dl > 1e-9 ? d / dl : vec2(1.0, 0.0);

	float cross_sign = VERTEX.y;
	vec2 offset = dir * (u_arrow_width_px * 0.5) * cross_sign;
	c0.xy += (offset / max(u_viewport, vec2(1.0, 1.0))) * 2.0 * c0.w;
	POSITION = c0;
	POSITION.z += u_depth_bias * POSITION.w;

	v_cross = cross_sign;
	v_u = center_time.w;
	v_phase = phase;
	v_end = tint.a;
	v_color = tint.rgb;
}

// 以头部向后的屏幕距离绘制箭头和渐细尾迹。相位向下游移动，尖端始终指向前方。
float arrow_streak(float p, float spacing, float across) {
	float behind = p * spacing;
	float length_px = min(u_arrow_width_px * 1.35, spacing * 0.26);
	float half_width = min(u_arrow_width_px * 0.5, length_px * 0.42);
	float head_width = half_width * clamp(behind / max(length_px, 0.001), 0.0, 1.0);
	float tip = (1.0 - smoothstep(head_width - 0.5, head_width + 0.5, across))
		* (1.0 - smoothstep(length_px - 0.5, length_px + 0.5, behind));
	float tail = 1.0 - smoothstep(0.0, min(0.85 * spacing, 68.0), behind);
	float thread = 1.0 - smoothstep(v_half_width - 0.55, v_half_width + 0.55, across);
	return max(tip, thread * (u_base + 0.85 * tail));
}

void fragment() {
	float crossAbs = abs(v_cross);
	float cycle = line_cycle(v_phase);
	float p = comet_phase(v_u, v_phase, cycle);
	// 每条流线的筛选顺序固定，缩放只改变阈值，局部强度在相邻采样点之间插值。
	float rank = fract(v_phase * 113.27);
	float density = u_density * v_density;
	float visibility = u_layer_opacity * smoothstep(rank * 0.94, rank * 0.94 + 0.06, density);
	// 在长度阈值附近淡入较短的流线，缩放时不重新积分。
	if (u_min_arc > 0.0) visibility *= smoothstep(u_min_arc * 0.8, u_min_arc, v_arc);
	float spacing = cycle / max(length(vec2(dFdx(v_u), dFdy(v_u))), 0.000001);
	if (visibility <= 0.0) discard;
	float across = crossAbs * u_arrow_width_px * 0.5;
	// 拉近时在旧箭头之间淡入新的箭头，不移动已有箭头的相位。
	float level = log2(max(u_tail_scale, 1.0));
	float repeats = exp2(floor(level));
	float coarse = arrow_streak(fract(p * repeats), spacing / repeats, across);
	float fine = arrow_streak(fract(p * repeats * 2.0), spacing / (repeats * 2.0), across);
	float intensity = mix(coarse, fine, smoothstep(0.0, 1.0, fract(level)));
	ALBEDO = v_color * intensity * visibility * v_end;
	ALPHA = 1.0;
}
