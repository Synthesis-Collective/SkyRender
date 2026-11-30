#version 330 core

// One cloud layer on its card (sky_cloud_card.vert), blended over the sky buffer: the texture at the
// card's coordinates (scrolled), times the layer's colour, with the texture's alpha x the layer's
// alpha x the card's vertex alpha as coverage. The vertex alpha fades each card to nothing at its
// edges, so a layer covers only its part of the sky.
//
// ASCII-only (see GlShaderProgram class remarks for why).

in vec2 v_uv;
in float v_alpha;
out vec4 FragColor;

uniform sampler2D u_cloud;
uniform vec3 u_cloudColor;
uniform float u_cloudAlpha;

void main()
{
    vec4 t = texture(u_cloud, v_uv);
    FragColor = vec4(t.rgb * u_cloudColor, t.a * u_cloudAlpha * clamp(v_alpha, 0.0, 1.0));
}
