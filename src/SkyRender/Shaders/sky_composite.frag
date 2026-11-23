#version 330 core

// Sky composite: the linear sky buffer into the frame, finished by the image space as the engine
// finishes the whole frame (the same arithmetic as basic.frag's engineImageSpace), or as is,
// like GlRenderer.ClearColor, without one.
//
// ASCII-only (see GlShaderProgram class remarks for why).

in vec2 v_uv;
out vec4 FragColor;

uniform sampler2D u_sky;
uniform bool u_imageSpaceEnabled;
uniform vec4 u_isParam;
uniform vec4 u_isCinematic;
uniform vec4 u_isTint;

vec3 engineImageSpace(vec3 a)
{
    const vec3 L = vec3(0.2125, 0.7154, 0.0721);
    float y = max(dot(a, L), 0.00001);
    float z = y * u_isParam.y;
    float q = z * (1.0 + u_isParam.x * z) / (1.0 + z);
    vec3 rgb = a * (q / y);
    float k = dot(rgb, L);
    vec3 g = mix(vec3(k), rgb, u_isCinematic.x);
    g = mix(g, k * u_isTint.rgb, u_isTint.a);
    vec3 c = vec3(u_isParam.z) + u_isCinematic.z * (u_isCinematic.y * g - vec3(u_isParam.z));
    return pow(clamp(c, 0.0, 1.0), vec3(u_isParam.w));
}

void main()
{
    vec3 c = texture(u_sky, v_uv).rgb;
    FragColor = vec4(u_imageSpaceEnabled ? engineImageSpace(c) : c, 1.0);
}
