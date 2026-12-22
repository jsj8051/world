shader_type spatial;
render_mode unshaded, cull_back, depth_draw_never, blend_mix, fog_disabled;

#include "res://shaders/scalar_field.gdshaderinc"

uniform vec2 intervals;
uniform float u_layer_opacity = 1.0;
uniform vec2 widths_px;
uniform float minor_strength;
uniform vec2 ink_gray;

// 对正负值使用同一零点。按屏幕梯度换算像素距离，在陡坡和球缘压缩处淡出过密的线。
float contour(float interval, float width_px, float gradient) {
    float spacing_px = interval / max(gradient, 0.00001);
    float distance_px = abs(fract(field_value / interval + 0.5) - 0.5) * spacing_px;
    float line_width = min(width_px, spacing_px * 0.45);
    float coverage = 1.0 - smoothstep(-0.55, 0.55, distance_px - line_width * 0.5);
    return coverage * smoothstep(1.4, 3.2, spacing_px);
}

void fragment() {
    float gradient = length(vec2(dFdx(field_value), dFdy(field_value)));
    if (gradient < 0.00001) discard;
    float major = contour(intervals.x, widths_px.x, gradient);
    float minor = minor_strength * contour(intervals.y, widths_px.y, gradient);
    float ink = max(major, minor);
    if (ink < 0.002) discard;
    // 按整条线的标量值选择墨色，避免同一条线的两侧分别变黑和变白。
    float step_size = major >= minor ? intervals.x : intervals.y;
    float level = round(field_value / step_size) * step_size;
    bool low = level < mix(field_range.x, field_range.y, 0.35);
    float gray = low ? ink_gray.x : ink_gray.y;
    ALBEDO = vec3(OUTPUT_IS_SRGB ? gray : pow(gray, 2.2));
    ALPHA = ink * u_layer_opacity;
}
