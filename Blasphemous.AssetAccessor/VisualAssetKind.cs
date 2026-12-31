namespace Blasphemous.AssetAccessor;

/// <summary>
/// Identifies a visual resource kind supported by the catalog and typed lookups.
/// </summary>
/// <remarks>
/// The member order matches the ordinal order of the canonical identifier prefixes
/// (<c>sprite:</c> before <c>texture:</c>) and is used for deterministic catalog ordering.
/// </remarks>
public enum VisualAssetKind
{
    /// <summary>
    /// A <see cref="UnityEngine.Sprite"/> addressed by <c>sprite:&lt;name&gt;</c>.
    /// </summary>
    Sprite = 0,

    /// <summary>
    /// A <see cref="UnityEngine.Texture2D"/> addressed by <c>texture:&lt;name&gt;</c>.
    /// </summary>
    Texture = 1
}
