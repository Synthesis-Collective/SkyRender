using OpenTK.Mathematics;

namespace SkyRender;

/// <summary>
/// The sky a host asks <see cref="GlRenderer.Sky"/> to draw behind the scene: the dome's gradient, the
/// weather's cloud layers, the sun, the moons and the stars. Textures are game-relative paths, loaded
/// on the GL thread through <see cref="LoadTexture"/> once per path (the loader owns the textures; the
/// renderer never deletes them). Set it once per scene and replace it (<c>with { ... }</c>) whenever a
/// value changes; <see cref="GlRenderer.SkyTime"/> scrolls the clouds without a new instance.
/// </summary>
public sealed record SkySettings
{
    /// <summary>Loads a texture by game path, returning a GL handle or null when it can't be found
    /// (e.g. <c>GlWorldFactory.LoaderFor(textures)</c>). GL thread.</summary>
    public Func<string, int?>? LoadTexture { get; init; }
    /// <summary>The dome's colour by elevation. Null: <see cref="GlRenderer.SkyGradient"/>, else a flat
    /// <see cref="GlRenderer.ClearColor"/>. Build it with <see cref="SkyGradient.FromSkyDome"/> to fold in
    /// the far fog the way water reflection sees it.</summary>
    public SkyGradient? Gradient { get; init; }
    /// <summary>The weather's cloud layers (WTHR), drawn in order over the dome; at most
    /// <see cref="MaxCloudLayers"/>.</summary>
    public IReadOnlyList<SkyCloudLayer> Clouds { get; init; } = [];
    /// <summary>The cards the game draws cloud layers on (<see cref="SkyCloudCards.FromNif"/> of
    /// <see cref="SkyCloudCards.GamePath"/>). A layer with a <see cref="SkyCloudLayer.Card"/> this set
    /// holds is drawn on that card, as the game draws it; any other layer is laid over the whole sky.
    /// Null: every layer is laid over the whole sky.</summary>
    public SkyCloudCards? CloudCards { get; init; }
    /// <summary>The sun (CLMT sun and glare textures). Null: no sun.</summary>
    public SkySun? Sun { get; init; }
    /// <summary>Masser, Secunda, ... drawn over the sun and under the clouds; at most <see cref="MaxMoons"/>.</summary>
    public IReadOnlyList<SkyMoon> Moons { get; init; } = [];
    /// <summary>The night sky's stars. Null: none.</summary>
    public SkyStars? Stars { get; init; }

    /// <summary>Degrees above the horizon over which a whole-sky cloud layer's alpha rises smoothly from
    /// 0, so the clouds thin into the horizon haze with no edge. The vanilla <c>meshes\sky\clouds.nif</c>
    /// cloud cards' vertex alpha is 0 at their low edges (the lowest about 4 degrees up) and their
    /// coverage builds from about 10 degrees. Layers drawn on a card (<see cref="CloudCards"/>) take the
    /// card's own vertex alpha instead.</summary>
    public float CloudHorizonFadeDegrees { get; init; } = 15f;

    /// <summary>The most cloud layers drawn (the engine's WTHR limit).</summary>
    public const int MaxCloudLayers = 32;
    /// <summary>The most moons drawn.</summary>
    public const int MaxMoons = 4;
}

/// <summary>
/// One WTHR cloud layer: its texture, multiplied by <see cref="Color"/> with the texture's alpha times
/// <see cref="Alpha"/> as coverage, scrolled by <see cref="Speed"/> (texture repeats a second, u and v)
/// times <see cref="GlRenderer.SkyTime"/>. With a <see cref="Card"/> and <see cref="SkySettings.CloudCards"/>
/// it is drawn on that card with the card's texture coordinates and vertex alpha, as the game draws it.
/// Otherwise the texture is laid over the whole dome stereographically with the zenith at its centre and
/// the horizon at its rim (times <see cref="Scale"/>), fading out at the horizon; stacked that way, a
/// weather's many layers read as far heavier cloud than the game shows.
/// </summary>
public sealed record SkyCloudLayer(string TexturePath, Vector3 Color, float Alpha = 1f, Vector2 Speed = default)
{
    /// <summary>The layer's index in its WTHR (0..31), which names its card in
    /// <see cref="SkySettings.CloudCards"/>. Null: laid over the whole sky.</summary>
    public int? Card { get; init; }

    /// <summary>Texture spans from the zenith to the horizon, as a multiple of half the texture
    /// (1: the horizon on the texture's rim, as the game's cloud textures are painted).</summary>
    public float Scale { get; init; } = 1f;
}

/// <summary>
/// The sun: a disc and a glare texture (CLMT FNAM / GNAM), both centred on the sun's direction and
/// drawn behind the clouds. The base game's texture archives hold files named <c>sun.dds</c> and
/// <c>sunglare.dds</c>; whether the engine falls back to a default disc or glare for a climate that
/// names no sun texture, and which, is not established here. The disc is laid over the sky by its alpha; the glare is added. Sizes are
/// the textures' angular widths in degrees.
/// </summary>
public sealed record SkySun(string? DiscTexturePath, string? GlareTexturePath, Vector3 Color)
{
    /// <summary>Degrees of sky the disc texture spans.</summary>
    public float DiscSizeDegrees { get; init; } = 8f;
    /// <summary>Degrees of sky the glare texture spans.</summary>
    public float GlareSizeDegrees { get; init; } = 40f;
    /// <summary>Where the sun stands, toward it (Y-up world). Null: the key light's direction
    /// (<see cref="GlRenderer.SetKeyLight"/>).</summary>
    public Vector3? Direction { get; init; }
}

/// <summary>A moon (<c>textures\sky\masser*.dds</c>, <c>secunda*.dds</c>): its texture laid over the sky by
/// its alpha, <see cref="SizeDegrees"/> wide, at azimuth / elevation degrees (the key light's
/// convention: <see cref="GlRenderer.SetKeyLight"/>).</summary>
public sealed record SkyMoon(string TexturePath, float AzimuthDegrees, float ElevationDegrees, float SizeDegrees)
{
    /// <summary>Multiplies the texture (e.g. dimmed by day).</summary>
    public Vector3 Color { get; init; } = Vector3.One;
}

/// <summary>The stars (<c>textures\sky\stars.dds</c>): added over the dome times <see cref="Visibility"/>
/// (0 by day, 1 at night, as the host decides), tiled <see cref="Tiling"/> times across the sky.</summary>
public sealed record SkyStars(string TexturePath, float Visibility)
{
    public float Tiling { get; init; } = 4f;
}
