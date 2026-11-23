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
    /// <summary>The sun (CLMT sun and glare textures). Null: no sun.</summary>
    public SkySun? Sun { get; init; }
    /// <summary>Masser, Secunda, ... drawn over the sun and under the clouds; at most <see cref="MaxMoons"/>.</summary>
    public IReadOnlyList<SkyMoon> Moons { get; init; } = [];
    /// <summary>The night sky's stars. Null: none.</summary>
    public SkyStars? Stars { get; init; }

    /// <summary>The most cloud layers drawn (the engine's WTHR limit).</summary>
    public const int MaxCloudLayers = 32;
    /// <summary>The most moons drawn.</summary>
    public const int MaxMoons = 4;
}

/// <summary>
/// One WTHR cloud layer: its texture, multiplied by <see cref="Color"/> with the texture's alpha times
/// <see cref="Alpha"/> as coverage, scrolled by <see cref="Speed"/> (texture repeats a second, u and v)
/// times <see cref="GlRenderer.SkyTime"/>. The texture is a picture of the whole sky, as the game's are
/// painted: laid on the dome stereographically with the zenith at its centre and the horizon at its
/// rim (times <see cref="Scale"/>), fading out at the horizon.
/// </summary>
public sealed record SkyCloudLayer(string TexturePath, Vector3 Color, float Alpha = 1f, Vector2 Speed = default)
{
    /// <summary>Texture spans from the zenith to the horizon, as a multiple of half the texture
    /// (1: the horizon on the texture's rim, as the game's cloud textures are painted).</summary>
    public float Scale { get; init; } = 1f;
}

/// <summary>
/// The sun: a disc and a glare texture (CLMT FNAM / GNAM), both centred on the sun's direction and
/// drawn behind the clouds. The disc is laid over the sky by its alpha; the glare is added. Sizes are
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
