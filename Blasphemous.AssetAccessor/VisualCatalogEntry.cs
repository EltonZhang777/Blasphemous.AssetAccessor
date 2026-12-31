namespace Blasphemous.AssetAccessor;

/// <summary>
/// Describes one grouped visual resource in a catalog snapshot.
/// </summary>
/// <remarks>
/// An entry contains only metadata; it does not retain or return the underlying Unity object.
/// Entries are snapshots and can disappear or change ambiguity state as live objects are
/// loaded, destroyed, or collected.
/// </remarks>
public sealed class VisualCatalogEntry
{
    internal VisualCatalogEntry(VisualAssetKind kind, string identifier, bool isAmbiguous)
    {
        Kind = kind;
        Identifier = identifier;
        IsAmbiguous = isAmbiguous;
    }

    /// <summary>
    /// Gets the visual resource kind.
    /// </summary>
    public VisualAssetKind Kind { get; }

    /// <summary>
    /// Gets the canonical, type-qualified identifier for the resource name.
    /// </summary>
    public string Identifier { get; }

    /// <summary>
    /// Gets whether more than one distinct live object currently shares this identifier.
    /// </summary>
    /// <remarks>
    /// An ambiguous identifier is listed once and typed lookup fails with
    /// <see cref="AssetFailureReason.Ambiguous"/>.
    /// </remarks>
    public bool IsAmbiguous { get; }
}
