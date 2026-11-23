#version 330 core

// Cut-out-aware overlay tint (GlRenderer.DrawOverlayCutoutTint). Reads position,
// normal, texcoord and vertex colour from a scene mesh's standard 18-float VAO, so
// the fragment shader can drop the texels the main pass's alpha test / blend would
// cut out and tint only what the game shows.
//
// ASCII-only (see GlShaderProgram class remarks for why).

layout (location = 0) in vec3 aPos;
layout (location = 1) in vec3 aNormal;
layout (location = 2) in vec2 aTexCoords;
layout (location = 3) in vec4 aColor;

uniform mat4 u_model;
uniform mat4 u_view;
uniform mat4 u_projection;

// Section-clip plane, world space. Written for the same reason as wireframe.vert:
// the draw runs inside BeginClipPass, so clipped-away geometry is not tinted.
uniform vec4 u_clipPlane;

out vec2 TexCoords;
out float v_vertexAlpha;
out vec3 v_worldNormal;

void main()
{
    vec4 pos_worldSpace = u_model * vec4(aPos, 1.0);
    gl_Position = u_projection * u_view * pos_worldSpace;
    gl_ClipDistance[0] = dot(pos_worldSpace, u_clipPlane);
    TexCoords = aTexCoords;
    v_vertexAlpha = aColor.a;
    v_worldNormal = mat3(u_model) * aNormal;
}
