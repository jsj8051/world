// 每个顶点对应一个格心。先插值物理量，底色和等值线共享同一个连续场。
uniform sampler2D field_values : filter_nearest, repeat_disable;
uniform vec2 field_range;
varying float field_value;
varying float field_mask;

void vertex() {
    vec2 sample_data = texelFetch(field_values, ivec2(UV), 0).rg;
    field_value = sample_data.r;
    field_mask = sample_data.g;
}

float field_position() {
    return clamp((field_value - field_range.x) / (field_range.y - field_range.x), 0.0, 1.0);
}
