shader_type spatial;
render_mode unshaded, cull_back, fog_disabled;

#include "res://shaders/scalar_field.gdshaderinc"

uniform sampler2D field_palette : filter_linear, repeat_disable;
uniform bool use_palette = false;

void fragment() {
    float t = field_position();
    vec3 srgb = vec3(t);
    if (use_palette) {
        float width = float(textureSize(field_palette, 0).x);
        float u = (t * (width - 1.0) + 0.5) / width;
        float row = field_mask >= 0.5 ? 0.75 : 0.25;
        srgb = texture(field_palette, vec2(u, row)).rgb;
    }
    vec3 linear_color = mix(srgb / 12.92, pow((srgb + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), srgb));
    ALBEDO = OUTPUT_IS_SRGB ? srgb : linear_color;
}
