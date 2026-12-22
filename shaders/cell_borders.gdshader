shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, fog_disabled;

uniform float u_layer_opacity = 1.0;
varying vec3 radial;

void vertex() {
    radial = MODELVIEW_NORMAL_MATRIX * normalize(VERTEX);
    POSITION = PROJECTION_MATRIX * (MODELVIEW_MATRIX * vec4(VERTEX, 1.0));
    POSITION.z += 0.00004 * POSITION.w;
}

void fragment() {
    float facing = dot(normalize(radial), VIEW);
    ALBEDO = vec3(0.028, 0.047, 0.042);
    ALPHA = u_layer_opacity * smoothstep(0.10, 0.55, facing);
}
