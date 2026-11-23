#version 330 core

// Minimal depth-only vertex shader for the key light's shadow-map pass.
// Transforms model-space vertex positions into the light's clip space;
// the fragment shader writes only depth (no color attachment) so the
// resulting depth texture can be sampled by basic.frag for PCF shadows.

layout (location = 0) in vec3 aPos;
layout (location = 2) in vec2 aTexCoords;

out vec2 TexCoords;

uniform mat4 u_model;
uniform mat4 u_lightViewProj;

// Section-clip plane, world space, (normal.xyz, -distance). Clipped in WORLD
// space even though gl_Position here is in the LIGHT's clip space, so the shadow
// pass drops exactly the geometry the camera pass drops. Without this, clipping
// away the near side would still leave its shadow on the newly exposed surface.
uniform vec4 u_clipPlane;

// ---- Distant LOD loaded-cell cut (GlRenderer.SetLodLoadedCells, GlMesh.LodCut). Kept in lockstep
// in basic.vert, shadow_depth.vert and depth_only.vert. aLodCell is the vertex's owner cell (its
// triangle's); a triangle whose owner cell is loaded collapses to a point outside the clip volume.
// Terrain LOD also lowers every vertex strictly inside the loaded area by u_lodSink, as the engine's
// LOD landscape vertex shader does (Community Shaders LodLandscape.hlsli), so the full terrain covers
// the seam. Positions are the renderer's Y-up world: Skyrim (x, y, z) = (pos.x, -pos.z, pos.y).
layout (location = 12) in vec2 aLodCell;
uniform int u_lodCut;            // 0 off, 1 terrain, 2 by owner cell
uniform float u_lodSink;
uniform sampler2D u_lodCells;    // R8, 1 = loaded; texel (cell - u_lodCellRect.xy)
uniform vec4 u_lodCellRect;      // xy south-west cell, zw size in cells

bool lodCellLoaded(ivec2 c)
{
    ivec2 t = c - ivec2(u_lodCellRect.xy);
    if (t.x < 0 || t.y < 0 || t.x >= int(u_lodCellRect.z) || t.y >= int(u_lodCellRect.w)) return false;
    return texelFetch(u_lodCells, t, 0).r > 0.5;
}

// The cells whose closed square holds coordinate v (cell units): one, or two on an edge.
void lodTouching(float v, out int a, out int b)
{
    float r = floor(v + 0.5);
    if (abs(v - r) < 0.25 / 4096.0) { a = int(r) - 1; b = int(r); return; }
    a = int(floor(v)); b = a;
}

// False when the vertex's triangle is cut. Lowers interior terrain vertices in place.
bool lodApplyCut(inout vec3 pos)
{
    if (u_lodCut == 0) return true;
    if (lodCellLoaded(ivec2(floor(aLodCell + 0.5)))) return false;
    if (u_lodCut == 1) {
        int x0, x1, y0, y1;
        lodTouching(pos.x / 4096.0, x0, x1);
        lodTouching(-pos.z / 4096.0, y0, y1);
        if (lodCellLoaded(ivec2(x0, y0)) && lodCellLoaded(ivec2(x1, y0))
            && lodCellLoaded(ivec2(x0, y1)) && lodCellLoaded(ivec2(x1, y1)))
            pos.y -= u_lodSink;
    }
    return true;
}
// ---- end distant LOD cut

void main()
{
    vec3 inPos = aPos;
    bool lodKept = lodApplyCut(inPos);
    vec4 pos_worldSpace = u_model * vec4(inPos, 1.0);
    gl_Position = lodKept ? u_lightViewProj * pos_worldSpace : vec4(2.0, 2.0, 2.0, 1.0);
    gl_ClipDistance[0] = dot(pos_worldSpace, u_clipPlane);
    // Forwarded so the alpha-test-aware fragment can sample the diffuse
    // texture and discard transparent texels (hair / brow strands), so
    // their cutout silhouette is reflected in the cast shadow rather than
    // appearing as solid card-shaped occluders.
    TexCoords = aTexCoords;
}
