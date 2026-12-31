namespace Blasphemous.AssetAccessor;

/// <summary>
/// Identifies the kind of an addressable resource in the unified catalog.
/// </summary>
public enum AssetKind
{
    /// <summary>
    /// A loaded FMOD Studio event.
    /// </summary>
    AudioEvent = 0,

    /// <summary>
    /// A live Unity sprite.
    /// </summary>
    Sprite = 1,

    /// <summary>
    /// A live Unity texture.
    /// </summary>
    Texture = 2,
}
