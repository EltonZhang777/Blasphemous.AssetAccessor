namespace Blasphemous.AssetAccessor;

/// <summary>
/// Describes one grouped resource in a unified catalog snapshot.
/// </summary>
/// <remarks>
/// An entry contains only metadata. Entries are snapshots and can disappear or change
/// ambiguity state as resources are loaded, unloaded, destroyed, or collected.
/// </remarks>
public sealed class AssetCatalogEntry
{
    internal AssetCatalogEntry(AssetKind kind, string identifier, bool isAmbiguous)
    {
        Kind = kind;
        Identifier = identifier;
        IsAmbiguous = isAmbiguous;
    }

    /// <summary>
    /// Gets the resource kind.
    /// </summary>
    public AssetKind Kind { get; }

    /// <summary>
    /// Gets the canonical, type-qualified identifier for the resource.
    /// </summary>
    public string Identifier { get; }

    /// <summary>
    /// Gets whether more than one distinct currently loaded resource shares this identifier.
    /// </summary>
    /// <remarks>
    /// An ambiguous identifier is listed once and typed lookup fails with
    /// <see cref="AssetFailureReason.Ambiguous"/>.
    /// </remarks>
    public bool IsAmbiguous { get; }
}
