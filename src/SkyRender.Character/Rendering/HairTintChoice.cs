namespace SkyRender.Character;

/// <summary>
/// The tint a hair-tint shape is drawn with, decided in one place so the full scene load
/// (<c>VM_CharacterViewer.ApplyTexturesToGlMesh</c>) and the in-place recolor
/// (<see cref="VM_CharacterViewer.SetWornHairSlotTint"/>) cannot drift apart.
///
/// <para>Order: for a WORN hair-slot item with a host tint (RaceMenu's recolor), the FaceGen's own
/// head hair tint, else the host's tint; otherwise the mesh's baked hairTintColor, else the
/// record's hair color. <see cref="AuthoredTintMin"/> is what the shader's hair albedo
/// compensation judges by (see <see cref="HairAlbedoNeutrality"/>).</para>
/// </summary>
public readonly record struct HairTintChoice((float R, float G, float B)? Tint, bool WornRecolor, float AuthoredTintMin)
{
    public static HairTintChoice For(bool isWornHairSlotItem,
        (float R, float G, float B)? hostWornTint,
        (float R, float G, float B)? faceGenHairTint,
        (float R, float G, float B)? bakedTint,
        (float R, float G, float B)? recordHairColor)
    {
        var worn = isWornHairSlotItem && hostWornTint.HasValue ? (faceGenHairTint ?? hostWornTint) : null;
        return new HairTintChoice(
            worn ?? bakedTint ?? recordHairColor,
            worn.HasValue,
            HairAlbedoNeutrality.AuthoredTintMin(bakedTint, worn.HasValue));
    }
}
