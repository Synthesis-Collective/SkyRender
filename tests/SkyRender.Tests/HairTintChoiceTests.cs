using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SkyRender.Character;
using FluentAssertions;
using Xunit;

namespace SkyRender.Tests;

/// <summary>
/// <see cref="HairTintChoice"/> (shared by the full scene load and the in-place recolor
/// <see cref="VM_CharacterViewer.SetWornHairSlotTint"/>) and
/// <see cref="ResolvedNpcMeshPaths.WithWornHairSlotTintRgb"/>, which keeps the scene's inputs in
/// step with an in-place recolor.
/// </summary>
public class HairTintChoiceTests
{
    private static readonly (float, float, float) Baked = (1f, 1f, 1f);
    private static readonly (float, float, float) Host = (0.6f, 0.5f, 0.4f);
    private static readonly (float, float, float) FaceGen = (0.518f, 0.416f, 0.353f);
    private static readonly (float, float, float) Record = (0.259f, 0.208f, 0.176f);

    [Fact]
    public void WornWithHostTint_TakesFaceGenThenHost()
    {
        HairTintChoice.For(true, Host, FaceGen, Baked, Record).Should().Be(new HairTintChoice(FaceGen, true, 1f));
        HairTintChoice.For(true, Host, null, Baked, Record).Should().Be(new HairTintChoice(Host, true, 1f));
    }

    [Fact]
    public void NotWornOrNoHostTint_TakesBakedThenRecord()
    {
        HairTintChoice.For(false, Host, FaceGen, Baked, Record).Should().Be(new HairTintChoice(Baked, false, -1f));
        HairTintChoice.For(true, null, FaceGen, Baked, Record).Should().Be(new HairTintChoice(Baked, false, -1f));
        HairTintChoice.For(true, null, FaceGen, null, Record).Should().Be(new HairTintChoice(Record, false, -1f));
        HairTintChoice.For(true, null, null, null, null).Tint.Should().BeNull();
    }

    [Fact]
    public void WithWornHairSlotTintRgb_CopiesEveryOtherProperty()
    {
        var original = new ResolvedNpcMeshPaths
        {
            BodyMeshPath = "b", HandsMeshPath = "h", FeetMeshPath = "f", HeadMeshPath = "head",
            HairMeshPath = "hair", TailMeshPath = "t", Gender = NpcGender.Female, SkeletonPath = "s",
            ResolutionChains = new() { ["k"] = "v" },
            TxstTextures = new() { ["Body"] = new() { [0] = "x.dds" } },
            FaceTintPath = "ft", TextureLightingColor = (0.1f, 0.2f, 0.3f), NpcWeight = 70,
            NpcBaseHeight = 1.05f, HairColorRgb = Record, WornHairSlotTintRgb = Host,
            EyeShapeNames = new HashSet<string> { "Eyes" }, HideHeadShapeNames = new HashSet<string> { "Horn" },
        };

        var copy = original.WithWornHairSlotTintRgb(FaceGen);

        copy.WornHairSlotTintRgb.Should().Be(FaceGen);
        foreach (var p in typeof(ResolvedNpcMeshPaths).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(p => p.CanRead && p.Name != nameof(ResolvedNpcMeshPaths.WornHairSlotTintRgb)
                                 && p.GetIndexParameters().Length == 0 && p.SetMethod != null))
        {
            p.GetValue(copy).Should().Be(p.GetValue(original), $"{p.Name} must survive an in-place recolor");
        }
        original.WithWornHairSlotTintRgb(null).WornHairSlotTintRgb.Should().BeNull();
    }
}
