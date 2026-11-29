namespace SkyRender.Character;

/// <summary>
/// Which tint the shader's neutral-white hair albedo compensation (<c>u_hairAlbedoCompensate</c>
/// in basic.frag) judges a hair shape by.
///
/// <para>The compensation exists because a hair texture painted for a near-white tint is several
/// times too bright in this gamma-space pipeline and clips (a red wig turns pink), so the shader
/// takes such albedo from sRGB to linear. That is a property of the texture as AUTHORED, which the
/// mesh's baked <c>hairTintColor</c> records. When a worn hair-slot item is drawn with the actor's
/// hair color instead (RaceMenu's recolor, the host's <c>WornHairSlotTintRgb</c>), the effective
/// tint is colored but the texture is just as bright. Judging by the effective tint switched the
/// compensation off exactly when the recolor was applied, so the recolored wig came out about as
/// light as the untinted one (NPC2's 3D preview hair color toggle, Auri, 2026-11-29).</para>
/// </summary>
public static class HairAlbedoNeutrality
{
    /// <summary>Value meaning "judge by the effective tint", the shader's behavior before this.</summary>
    public const float UseEffectiveTint = -1f;

    /// <summary>
    /// The minimum channel of the tint the texture was authored for, or
    /// <see cref="UseEffectiveTint"/> when that is the effective tint anyway: the worn-hair recolor
    /// is not in use, or the mesh carries no baked tint to judge by.
    /// </summary>
    public static float AuthoredTintMin((float R, float G, float B)? bakedTint, bool wornHairSlotTintApplied)
    {
        if (!wornHairSlotTintApplied || bakedTint is not { } t) return UseEffectiveTint;
        return System.Math.Min(System.Math.Min(t.R, t.G), t.B);
    }
}
