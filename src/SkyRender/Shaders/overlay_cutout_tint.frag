#version 330 core

// Cut-out-aware overlay tint. The coverage alpha is computed as basic.frag does
// (diffuse alpha * vertex alpha unless it is a wind weight * material alpha); a
// fragment below the cutoff is discarded, so a leaf / grass / moss card is tinted
// only where its leaves are. The tint itself is debug.frag's lit shade at u_alpha.
//
// ASCII-only (see GlShaderProgram class remarks for why).

in vec2 TexCoords;
in float v_vertexAlpha;
in vec3 v_worldNormal;

out vec4 FragColor;

uniform sampler2D texture_diffuse;
uniform bool u_sampleTexture;      // false: no cut-out, the whole shape is tinted
uniform bool u_useVertexAlpha;     // has vertex colours and the alpha is not a wind weight
uniform float material_alpha;
uniform float u_cutoff;            // discard below this coverage
uniform vec3 u_color;
uniform float u_alpha;

void main()
{
    if (u_sampleTexture) {
        float a = texture(texture_diffuse, TexCoords).a * material_alpha;
        if (u_useVertexAlpha) a *= v_vertexAlpha;
        if (a < u_cutoff) discard;
    }

    vec3 N = normalize(gl_FrontFacing ? v_worldNormal : -v_worldNormal);
    vec3 L1 = normalize(vec3(0.45, 0.80, 0.40));
    vec3 L2 = normalize(vec3(-0.30, 0.20, -0.60));
    float lamb = max(dot(N, L1), 0.0) * 0.8
               + max(dot(N, L2), 0.0) * 0.35;
    float fresnel = pow(1.0 - abs(N.z), 2.0) * 0.25;
    float shade = clamp(0.35 + lamb + fresnel, 0.0, 1.4);
    FragColor = vec4(u_color * shade, u_alpha);
}
