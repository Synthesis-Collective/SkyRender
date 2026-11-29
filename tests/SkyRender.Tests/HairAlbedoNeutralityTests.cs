using System;
using System.IO;
using SkyRender.Character;
using FluentAssertions;
using Xunit;

namespace SkyRender.Tests;

/// <summary>
/// <see cref="HairAlbedoNeutrality"/>: the neutral-white hair albedo compensation judges a hair
/// shape by the tint its texture was authored for, not by a worn-hair recolor that replaced it.
/// Before, a white-authored wig lost the compensation exactly when recolored, so NPC2's 3D preview
/// showed Auri's bob about as light with her hair color as without (2026-11-29).
/// </summary>
public class HairAlbedoNeutralityTests
{
    private static readonly (float, float, float) White = (1f, 1f, 1f);
    private static readonly (float, float, float) Placeholder = (0.133f, 0.133f, 0.133f);

    [Fact]
    public void Recolored_JudgesByTheBakedTint()
    {
        HairAlbedoNeutrality.AuthoredTintMin(White, wornHairSlotTintApplied: true).Should().Be(1f);
        HairAlbedoNeutrality.AuthoredTintMin(Placeholder, wornHairSlotTintApplied: true).Should().BeApproximately(0.133f, 1e-6f);
        HairAlbedoNeutrality.AuthoredTintMin((0.9f, 0.6f, 0.8f), wornHairSlotTintApplied: true).Should().BeApproximately(0.6f, 1e-6f);
    }

    [Fact]
    public void NotRecoloredOrNoBakedTint_JudgesByTheEffectiveTint()
    {
        HairAlbedoNeutrality.AuthoredTintMin(White, wornHairSlotTintApplied: false).Should().Be(HairAlbedoNeutrality.UseEffectiveTint);
        HairAlbedoNeutrality.AuthoredTintMin(null, wornHairSlotTintApplied: true).Should().Be(HairAlbedoNeutrality.UseEffectiveTint);
    }

    // basic.frag's compensation, in C#: weight from the tint's neutrality, then a blend toward
    // sRGB->linear of the tinted albedo.
    private static (double R, double G, double B) Shade((double R, double G, double B) albedo,
        (double R, double G, double B) tint, float authoredMin)
    {
        double Smooth(double e0, double e1, double x) { var t = Math.Clamp((x - e0) / (e1 - e0), 0, 1); return t * t * (3 - 2 * t); }
        var c = (R: albedo.R * tint.R, G: albedo.G * tint.G, B: albedo.B * tint.B);
        double neutral = authoredMin >= 0 ? authoredMin : Math.Min(Math.Min(tint.R, tint.G), tint.B);
        double w = Smooth(0.60, 0.95, neutral);
        double Comp(double v, double t) => authoredMin >= 0
            ? Math.Pow(Math.Max(v / Math.Max(t, 1e-4), 0), 2.2) * t   // recolored: linearize the albedo only
            : Math.Pow(Math.Max(v, 0), 2.2);
        double Mix(double v, double t) => v + (Comp(v, t) - v) * w;
        return (Mix(c.R, tint.R), Mix(c.G, tint.G), Mix(c.B, tint.B));
    }

    [Fact]
    public void AuriBob_RecolorIsClearlyDarkerThanUntinted()
    {
        // Measured: FoxGlove's 13a.dds averages (0.714, 0.450, 0.400); the bob's NIF bakes white;
        // Auri's FaceGen hair tint is (0.518, 0.416, 0.353).
        var albedo = (0.714, 0.450, 0.400);
        var chestnut = (0.518, 0.416, 0.353);

        var off = Shade(albedo, (1, 1, 1), HairAlbedoNeutrality.AuthoredTintMin(White, false));
        var on = Shade(albedo, chestnut, HairAlbedoNeutrality.AuthoredTintMin(White, true));
        var onBefore = Shade(albedo, chestnut, HairAlbedoNeutrality.UseEffectiveTint);

        // The recolor darkens by exactly the tint, as a multiply on the linearized texture does in
        // game; not by the tint run through the gamma curve as well (too dark, 2026-11-29).
        (on.R / off.R).Should().BeApproximately(0.518, 0.005);
        (on.G / off.G).Should().BeApproximately(0.416, 0.005);
        (on.B / off.B).Should().BeApproximately(0.353, 0.005);
        (onBefore.G / off.G).Should().BeGreaterThan(1.0, "the old rule made the recolored wig LIGHTER in green than the untinted one");
    }

    [Fact]
    public void Shader_ReadsTheAuthoredTint()
    {
        var frag = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "SkyRender", "Shaders", "basic.frag"));
        frag.Should().Contain("uniform float hair_authored_tint_min;");
        frag.Should().Contain("hair_authored_tint_min >= 0.0");
        frag.Should().Contain("pow(max(baseColor.rgb / safeTint, vec3(0.0)), vec3(2.2)) * tint_color",
            "a recolored wig linearizes its albedo only, keeping the tint a plain multiplier");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "SkyRender.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("SkyRender.sln not found above the test output.");
    }
}
