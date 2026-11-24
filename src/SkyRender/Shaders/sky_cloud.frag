#version 330 core

// One sky cloud layer (SkySettings.Clouds, SkyCloudLayer), blended over the sky buffer: the texture
// is laid on the dome over the camera as a picture of the whole sky, as the game's cloud textures are
// painted (SkyrimCloudsUpper*: the zenith at the centre; SkyrimCloudsHorizon*: a band at the rim):
// mapped stereographically, the zenith at uv (0.5, 0.5) and the horizon at radius 0.5 / scale,
// scrolled by speed x time, multiplied by the layer's colour, with the texture's
// alpha x the layer's alpha as coverage, fading smoothly to 0 at the horizon over
// u_cloudHorizonFade (sin of SkySettings.CloudHorizonFadeDegrees), as the vanilla
// clouds.nif cards' vertex alpha falls to 0 at their low edges.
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
uniform float u_cloudHorizonFade;

void main()
{
    vec2 ndc = v_uv * 2.0 - 1.0;
    vec3 dir = normalize(transpose(mat3(u_view)) * normalize(vec3(ndc.x * u_projScale.x, ndc.y * u_projScale.y, -1.0)));
    if (dir.y <= 0.0) discard;
    vec2 uv = vec2(0.5) + dir.xz / (1.0 + dir.y) * (0.5 * u_cloudScale) + u_cloudOffset;
    vec4 t = texture(u_cloud, uv);
    float fade = smoothstep(0.0, max(u_cloudHorizonFade, 1e-4), dir.y);
    FragColor = vec4(t.rgb * u_cloudColor, t.a * u_cloudAlpha * fade);
}
