#version 330 core

// Sky base pass (GlRenderer.Sky, SkySettings): the dome's gradient by the view ray's elevation,
// then the stars (added, times the host's visibility), the sun (glare added, disc laid over by its
// alpha) and the moons (laid over by their alpha),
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

// The sun (SkySun): toward it, its colour, and the two textures' angular widths (degrees).
uniform bool u_sunOn;
uniform vec3 u_sunDir;
uniform vec3 u_sunColor;
uniform vec2 u_sunSizes;          // (disc, glare)
uniform sampler2D u_sunDisc;      // unit 1
uniform sampler2D u_sunGlare;     // unit 2
uniform bool u_sunHasDisc;
uniform bool u_sunHasGlare;

// Stars (SkyStars): added over the dome above the horizon, times the visibility; unit 7. Mapped
// stereographically from the nadir (no seam, no pinch at the zenith), tiled.
uniform float u_starsVisibility;   // 0: none
uniform float u_starsTiling;
uniform sampler2D u_stars;

// Moons (SkyMoon, at most SkySettings.MaxMoons): direction, size (degrees), colour; textures on units 3-6.
uniform int u_moonCount;
uniform vec4 u_moonDirSize[4];   // (toward the moon, size degrees)
uniform vec3 u_moonColor[4];
uniform sampler2D u_moon0;
uniform sampler2D u_moon1;
uniform sampler2D u_moon2;
uniform sampler2D u_moon3;

// A texture centred on direction b, sizeDeg wide, as the ray dir sees it; alpha 0 off it.
vec4 skyBillboard(sampler2D tex, vec3 dir, vec3 b, float sizeDeg)
{
    float d = dot(dir, b);
    if (d <= 0.0) return vec4(0.0);
    vec3 right = abs(b.y) < 0.999 ? normalize(cross(b, vec3(0.0, 1.0, 0.0))) : vec3(1.0, 0.0, 0.0);
    vec3 up = cross(right, b);
    float halfWidth = tan(radians(sizeDeg * 0.5));
    vec2 uv = vec2(dot(dir, right), dot(dir, up)) / (d * halfWidth) * 0.5 + 0.5;
    if (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) return vec4(0.0);
    return texture(tex, vec2(uv.x, 1.0 - uv.y));
}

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
    if (u_starsVisibility > 0.0 && dir.y > 0.0) {
        vec4 st = texture(u_stars, dir.xz / (1.0 + dir.y) * u_starsTiling);
        c += st.rgb * st.a * u_starsVisibility * smoothstep(0.0, 0.1, dir.y);
    }
    if (u_sunOn) {
        if (u_sunHasGlare) {
            vec4 g = skyBillboard(u_sunGlare, dir, u_sunDir, u_sunSizes.y);
            c += g.rgb * g.a * u_sunColor;
        }
        if (u_sunHasDisc) {
            vec4 s = skyBillboard(u_sunDisc, dir, u_sunDir, u_sunSizes.x);
            c = mix(c, s.rgb * u_sunColor, s.a);
        }
    }
    // Moons over the sun, in order (GLSL 3.30 indexes samplers only by constants).
    for (int i = 0; i < 4; i++) {
        if (i >= u_moonCount) break;
        vec3 md = u_moonDirSize[i].xyz;
        float ms = u_moonDirSize[i].w;
        vec4 m = i == 0 ? skyBillboard(u_moon0, dir, md, ms)
               : i == 1 ? skyBillboard(u_moon1, dir, md, ms)
               : i == 2 ? skyBillboard(u_moon2, dir, md, ms)
               :          skyBillboard(u_moon3, dir, md, ms);
        c = mix(c, m.rgb * u_moonColor[i], m.a);
    }
    FragColor = vec4(c, 1.0);
}
