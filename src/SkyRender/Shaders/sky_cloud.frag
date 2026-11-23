#version 330 core

// One sky cloud layer (SkySettings.Clouds, SkyCloudLayer), blended over the sky buffer: the texture
// is laid on a sheet over the camera (uv = the ray's sideways travel per unit of height, times the
// layer's scale), scrolled by speed x time, multiplied by the layer's colour, with the texture's
// alpha x the layer's alpha as coverage, fading out toward the horizon.
//
// ASCII-only (see GlShaderProgram class remarks for why).

in vec2 v_uv;
out vec4 FragColor;

uniform mat4 u_view;
uniform vec2 u_projScale;
uniform sampler2D u_cloud;
uniform vec3 u_cloudColor;
uniform float u_cloudAlpha;
uniform float u_cloudScale;
uniform vec2 u_cloudOffset;   // speed x time, in texture repeats

void main()
{
    vec2 ndc = v_uv * 2.0 - 1.0;
    vec3 dir = normalize(transpose(mat3(u_view)) * normalize(vec3(ndc.x * u_projScale.x, ndc.y * u_projScale.y, -1.0)));
    if (dir.y <= 0.0) discard;
    vec2 uv = dir.xz / max(dir.y, 0.02) * u_cloudScale + u_cloudOffset;
    vec4 t = texture(u_cloud, uv);
    float fade = smoothstep(0.0, 0.2, dir.y);
    FragColor = vec4(t.rgb * u_cloudColor, t.a * u_cloudAlpha * fade);
}
