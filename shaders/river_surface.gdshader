shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_always, cull_disabled;

// 河流表面材质（River v2.0，2026-10-04）：
//   把 H3 河网当**控制数据**，表现层另生成连续样条（RiverPresentationSpline），
//   本 shader 负责"河流在屏幕上怎么表现"——**屏幕空间恒定宽度** + 横截面柔化。
//
// ★不是真实水体：没有反射/折射/波动，就是战略地图河流材质。
// ★取代 v1.x 的"两套共面 mesh"（SoftEdge + Water）⇒ 软边白块 / z-fighting 从根上消失。
//
// 顶点属性约定（由 RiverLineOverlay 写入）：
//   VERTEX    = 中心线点（同一采样点 emit 两个顶点，位置相同）
//   NORMAL    = 该点的**球面横向**单位向量（side）
//   UV.x      = 河道进入湖海的比例（陆地 0，水中 1）
//   UV.y      = 横截面坐标 cross ∈ {-1, +1} ⇒ 片元里插值为 [-1, 1]
//   河网的 UV2 存起点纹素序号和段内比例，COLOR.r 标记干流，COLOR.a 存显示等级 / 3。
//   选中描边沿用 UV2 的屏幕宽度和深度偏移，COLOR.rgb 直接给出描边色。
//   线宽保留浮点数，避免顶点色通道把超过 1px 的宽度截断。

// ★★为什么用 NDC 深度偏移，而不是把顶点物理抬离地表（2026-10-04 实测改，勿改回去）：
//   物理抬 lift 在**掠射角**下会换算成很大的**横向屏幕位移**（旧 lift=1.0040 实测：
//   近景中位 55 px、P90 101 px）⇒ 河流明显"浮在表面上"、偏离真实河道。
//   NDC z 偏移只改深度、**不改 x/y** ⇒ 屏幕位置零视差。
//   而且恒定 NDC 偏移对应的世界距离 ∝ z_view²，正好匹配深度精度的 1/z² 分布
//   ⇒ 全视距余量恒定（实测口径 R=2/Near=0.02R/Far=10R/24-bit：Δz_world / 精度 = 1.68e7 × bias）。
//
// uniform u_viewport：视口尺寸（px），把"目标 px 宽度"换算成 NDC 偏移。

// 同一材质也用于专题图和选中描边。仅自然地貌启用近景河岸。
uniform bool u_natural = false;
uniform float u_layer_opacity = 1.0;
uniform vec3 u_channel_visibility = vec3(1.0);
uniform bool u_use_river_styles = false;
uniform sampler2D u_river_styles : filter_nearest, repeat_disable;
uniform vec2 u_viewport = vec2(1920.0, 1080.0);
// 球面上 100 km 对应的模型长度。按局部投影尺度决定细节，兼顾 FOV、视口与透视距离。
uniform float u_detail_span = 0.015696;
uniform float u_core = 0.62;          // |cross| < u_core ⇒ 主水面（不透明）
uniform float u_edge = 1.0;           // |cross| = u_edge ⇒ 完全淡出
uniform float u_edge_gain = 1.16;     // 边缘相对中心的提亮系数（★不是白边，只是同色系稍亮）

varying float v_cross;
varying vec3 v_color;
varying float v_visibility;
varying float v_bank;

vec4 river_style(int index) {
	int width = textureSize(u_river_styles, 0).x;
	return texelFetch(u_river_styles, ivec2(index % width, index / width), 0);
}

void vertex() {
	float cross_sign = UV.y;
	float target_px = UV2.x;
	float depth_bias = UV2.y;
	vec3 water_color = COLOR.rgb;
	if (u_use_river_styles) {
		int anchor = int(UV2.x);
		vec4 style = river_style(anchor);
		// 河口点只有一个锚点。段末跨纹理行时，两端各自换算纹素坐标。
		if (UV2.y > 0.0) {
			style = mix(style, river_style(anchor + 1), UV2.y);
		}
		water_color = style.rgb;
		target_px = style.a;
		depth_bias = cross_sign == 0.0 ? 3.0e-4 : (COLOR.r > 0.5 ? 2.0e-4 : 1.0e-4);
	}

	vec3 p = VERTEX;
	vec3 side = NORMAL;

	// ── 恒 px：中心线与"沿 side 偏移一点"的辅助点分别投影，
	//    取屏幕空间方向作为加宽方向 ⇒ 宽度**与相机距离无关**。
	vec4 c0 = PROJECTION_MATRIX * (MODELVIEW_MATRIX * vec4(p, 1.0));
	vec3 view_point = (MODELVIEW_MATRIX * vec4(p, 1.0)).xyz;
	vec3 radial = normalize(mat3(MODELVIEW_MATRIX) * normalize(p));
	vec3 view_direction = PROJECTION_MATRIX[3][3] > 0.5 ? vec3(0.0, 0.0, 1.0) : normalize(-view_point);
	float facing = max(dot(radial, view_direction), 0.0);
	float span_px = u_detail_span * abs(PROJECTION_MATRIX[1][1]) * u_viewport.y * 0.5
		/ max(abs(c0.w), 1e-6) * sqrt(facing);
	float grade = COLOR.a * 3.0;
	// 专题线条额外参考局部投影尺寸，两种画法均使用当前模式的河网配置。
	float reveal_px = grade > 2.5 ? 0.0 : (grade > 1.5 ? 8.0 : (grade > 0.5 ? 24.0 : 64.0));
	v_visibility = reveal_px == 0.0 ? 1.0 : smoothstep(reveal_px, reveal_px * 1.5, span_px);
	v_bank = u_natural ? smoothstep(10.0, 80.0, span_px) : 0.0;
	if (u_natural) {
		v_visibility = 1.0;
		// 球缘投影压缩时收起支流，保留干流。
		if (grade < 1.5) {
			v_visibility *= smoothstep(1.0, 5.0, span_px);
		}
		// 全球视距弱化细线，近景展开河岸。河道进入湖海后逐渐融入水面。
		target_px *= mix(0.83, 2.8, v_bank) * (1.0 + 0.56 * UV.x);
		v_visibility *= 0.87 + 0.13 * v_bank;
	}
	v_visibility *= grade > 1.5 ? u_channel_visibility.x : (grade > 0.5 ? u_channel_visibility.y : u_channel_visibility.z);
	v_visibility *= 1.0 - smoothstep(0.37, 0.82, UV.x);
	vec4 c1 = PROJECTION_MATRIX * (MODELVIEW_MATRIX * vec4(p + side * 0.001, 1.0));
	float w0 = max(abs(c0.w), 1e-6);
	float w1 = max(abs(c1.w), 1e-6);
	vec2 s0 = (c0.xy / w0) * u_viewport;
	vec2 s1 = (c1.xy / w1) * u_viewport;
	vec2 d = s1 - s0;
	float dl = length(d);
	vec2 dir = dl > 1e-9 ? d / dl : vec2(1.0, 0.0);
	// px → NDC：NDC 跨度 2 对应整个视口 ⇒ offset_ndc = px / viewport * 2
	vec2 offs = dir * (target_px * 0.5) * cross_sign;
	c0.xy += (offs / max(u_viewport, vec2(1.0, 1.0))) * 2.0 * c0.w;
	POSITION = c0;

	// ★深度层次：把顶点在 NDC 深度上"拉近"一点（只改 z，不改 x/y ⇒ 零视差）。
	//   ⚠️ **方向由实测确定**（2026-10-04）：Godot 4 的 RenderingDevice 在 D3D12/Vulkan 下用
	//      **reversed-Z**（NDC z 近大远小）⇒ 必须用 `+=`。写成 `-=` 时实测墨水从 26523 掉到 7446
	//      （河流被地形遮住），可据此判别方向是否翻错。
	POSITION.z += depth_bias * POSITION.w;

	v_cross = cross_sign;
	v_color = water_color;
}

void fragment() {
	float a = abs(v_cross);
	// 中心主水面 → 两侧柔化淡出（取代 v1.x 的第二套 SoftEdge 几何）
	float body = (1.0 - smoothstep(u_core, u_edge, a)) * v_visibility * u_layer_opacity;
	if (body <= 0.002) discard;
	// 边缘只做**同色系轻微提亮**，绝不是白边
	vec3 c = mix(v_color, v_color * u_edge_gain, smoothstep(0.35, 1.0, a));
	if (u_natural) {
		float edge = mix(0.84, 0.43, v_bank);
		float bank = smoothstep(edge - 0.15, edge + 0.12, a);
		vec3 channel = mix(v_color * vec3(0.54, 0.67, 0.85), v_color * 1.38, smoothstep(0.0, edge, a));
		channel = mix(channel, vec3(0.09, 0.40, 0.43), smoothstep(0.05, 0.7, UV.x));
		c = mix(channel, vec3(0.04, 0.094, 0.043), bank);
		body *= mix(1.0, 0.37 * (1.0 - smoothstep(edge, 1.0, a)), bank);
	}
	ALBEDO = c;
	ALPHA = body;
}
