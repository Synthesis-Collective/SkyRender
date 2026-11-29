using SkyRender.Character;
using FluentAssertions;
using Xunit;

namespace SkyRender.Tests;

/// <summary>
/// <see cref="MeshOverride.IsWornHairSlotItem"/>: which overrides take the host's
/// <see cref="ResolvedNpcMeshPaths.WornHairSlotTintRgb"/> (RaceMenu's recolor of worn
/// hair-slot items). A host's outfit- or skin-carried wig arrives as Armor or Headgear
/// under a key of its own; before the slot test it was never tinted, so NPC2's 3D preview
/// hair color toggle changed nothing for an outfit wig.
/// </summary>
public class WornHairSlotItemTests
{
    private const int Slot30 = 1 << 0;
    private const int Slot31 = 1 << 1;
    private const int Slot32 = 1 << 2;
    private const int Slot41 = 1 << 11;
    private const int Slot42 = 1 << 12;

    [Theory]
    [InlineData(MeshOverrideKind.Headgear, Slot31)]            // an outfit wig on the hair slot
    [InlineData(MeshOverrideKind.Armor, Slot31)]
    [InlineData(MeshOverrideKind.Headgear, Slot41)]            // a LongHair wig
    [InlineData(MeshOverrideKind.Headgear, Slot31 | Slot42)]   // a wig that also claims the circlet slot
    public void OverrideOnTheHairSlots_IsAWornHairSlotItem(MeshOverrideKind kind, int slots)
    {
        new MeshOverride { Key = "Headgear:000801:Auri.esp:" + slots, Kind = kind, BipedSlots = slots }
            .IsWornHairSlotItem.Should().BeTrue();
    }

    [Theory]
    [InlineData(MeshOverrideKind.Headgear, Slot30)]   // a helmet on the head slot only
    [InlineData(MeshOverrideKind.Armor, Slot32)]      // body armor
    [InlineData(MeshOverrideKind.Headgear, Slot42)]   // a circlet
    [InlineData(MeshOverrideKind.Skin, 1 << 22)]      // a slot-52 auxiliary skin mesh
    public void OverrideOffTheHairSlots_IsNot(MeshOverrideKind kind, int slots)
    {
        new MeshOverride { Key = "Outfit:x", Kind = kind, BipedSlots = slots }
            .IsWornHairSlotItem.Should().BeFalse();
    }

    [Fact]
    public void HairKindOrHairKey_StillCounts()
    {
        new MeshOverride { Kind = MeshOverrideKind.Hair }.IsWornHairSlotItem.Should().BeTrue();
        new MeshOverride { Key = "Hair", Kind = MeshOverrideKind.Other }.IsWornHairSlotItem.Should().BeTrue();
    }

    [Fact]
    public void Mask_IsRaceMenusShippedHairSlots()
    {
        MeshOverride.WornHairSlotsMask.Should().Be(2050, "RaceMenu's ini ships uTintHairSlot = 2050 (slots 31 and 41)");
    }
}
