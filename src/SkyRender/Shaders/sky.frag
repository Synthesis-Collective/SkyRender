#version 330 core

// Sky base pass (GlRenderer.Sky, SkySettings): the dome's gradient by the view ray's elevation,
// in linear colour into the sky buffer. Clouds are blended over it pass by pass (sky_cloud.frag)
// and sky_composite.frag finishes the result into the frame behind the scene.
//
// ASCII-only (see GlShaderProgram class remarks for why).

in vec2 v_uv;
out vec4 FragColor;

uniform mat4 u_view;          // as the scene shaders get it
uniform vec2 u_projScale;     // (1 / P[0][0], 1 / P[1][1])

#define MAX_SKY_KEYS 16
uniform vec4 u_skyKeys[MAX_SKY_KEYS];   // (rgb, elevation degrees), sorted
uniform int u_skyKeyCount;              // 0: flat u_skyFlat
uniform vec3 u_skyFlat;

vec3 skyRay()
{
    vec2 ndc = v_uv * 2.0 - 1.0;
    vec3 v = normalize(vec3(ndc.x * u_projScale.x, ndc.y * u_projScale.y, -1.0));
    return normalize(transpose(mat3(u_view)) * v);
}

vec3 skyGradientAt(float elevationDeg)
{
    if (u_skyKeyCount <= 0) return u_skyFlat;
    if (elevationDeg <= u_skyKeys[0].w) return u_skyKeys[0].rgb;
    for (int i = 1; i < MAX_SKY_KEYS; i++) {
        if (i >= u_skyKeyCount) break;
        if (elevationDeg <= u_skyKeys[i].w) {
            float span = u_skyKeys[i].w - u_skyKeys[i - 1].w;
            float t = span > 1.0e-6 ? (elevationDeg - u_skyKeys[i - 1].w) / span : 1.0;
            return mix(u_skyKeys[i - 1].rgb, u_skyKeys[i].rgb, t);
        }
    }
    return u_skyKeys[u_skyKeyCount - 1].rgb;
}

void main()
{
    vec3 dir = skyRay();
    vec3 c = skyGradientAt(degrees(asin(clamp(dir.y, -1.0, 1.0))));
    FragColor = vec4(c, 1.0);
}
