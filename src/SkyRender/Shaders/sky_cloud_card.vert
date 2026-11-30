#version 330 core

// One cloud card of meshes\sky\clouds.nif (SkyCloudCards), drawn around the viewer: only the view's
// rotation applies, as the game's sky follows the camera. z is pinned to 0 so a card hundreds of
// units out is never cut by the far plane, while w keeps clipping what is behind the camera and
// keeps the texture coordinates perspective-correct across each triangle.
//
// ASCII-only (see GlShaderProgram class remarks for why).

layout(location = 0) in vec3 a_position;
layout(location = 1) in vec2 a_uv;
layout(location = 2) in float a_alpha;

uniform mat4 u_view;
uniform mat4 u_projection;
uniform vec2 u_cloudOffset;   // speed x time, in texture repeats

out vec2 v_uv;
out float v_alpha;

void main()
{
    vec4 clip = u_projection * vec4(mat3(u_view) * a_position, 1.0);
    clip.z = 0.0;
    gl_Position = clip;
    v_uv = a_uv + u_cloudOffset;
    v_alpha = a_alpha;
}
