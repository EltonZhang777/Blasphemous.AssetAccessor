namespace Blasphemous.AssetAccessor;

/// <summary>
/// Describes only the audio event capabilities that were positively established.
/// </summary>
/// <remarks>
/// A false value means the capability is unsupported or could not be established. Callers must
/// not treat a false value as proof that a later operation will fail, only that it is not
/// advertised as supported.
/// </remarks>
public sealed class AudioEventCapabilities
{
    internal AudioEventCapabilities(
        bool supportsVolume,
        bool supportsPitch,
        bool supports3D,
        bool supportsParameters)
    {
        SupportsVolume = supportsVolume;
        SupportsPitch = supportsPitch;
        Supports3D = supports3D;
        SupportsParameters = supportsParameters;
    }

    /// <summary>
    /// Gets whether volume control is advertised as supported.
    /// </summary>
    public bool SupportsVolume { get; }

    /// <summary>
    /// Gets whether pitch control is advertised as supported.
    /// </summary>
    public bool SupportsPitch { get; }

    /// <summary>
    /// Gets whether three-dimensional spatialization is advertised as supported.
    /// </summary>
    public bool Supports3D { get; }

    /// <summary>
    /// Gets whether at least one event-defined, game-controlled parameter is advertised.
    /// </summary>
    public bool SupportsParameters { get; }
}
