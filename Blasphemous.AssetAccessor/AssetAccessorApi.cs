using Blasphemous.AssetAccessor.Internal;
using System;
using UnityEngine;

namespace Blasphemous.AssetAccessor;

/// <summary>
/// Public entry point for resolving currently loaded Blasphemous resources.
/// </summary>
/// <remarks>
/// Every operation must run on the Unity main thread. Resolved Unity resources are borrowed:
/// callers must not modify, destroy, or take ownership of them. The Asset Accessor mod must be
/// initialized before calls can succeed.
/// </remarks>
public static class AssetAccessorApi
{
    /// <summary>
    /// Resolves one live, game-owned <see cref="Texture2D"/> by its exact
    /// <c>texture:&lt;name&gt;</c> identifier.
    /// </summary>
    /// <remarks>
    /// Each call rediscovers current live candidates. A lookup fails with
    /// <see cref="AssetFailureReason.Ambiguous"/> when more than one distinct live texture
    /// matches, even if an earlier lookup succeeded.
    /// </remarks>
    /// <param name="identifier">
    /// A case-sensitive, type-qualified identifier. The payload is used verbatim and is never
    /// trimmed, case-folded, or normalized.
    /// </param>
    /// <returns>
    /// A borrowed reference to the original texture, or a deterministic failure result.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="identifier"/> is null.</exception>
    public static AssetResult<Texture2D> GetTexture(string identifier)
    {
        return AssetAccessorService.Current.GetTexture(identifier);
    }

    /// <summary>
    /// Resolves one live, game-owned <see cref="Sprite"/> by its exact
    /// <c>sprite:&lt;name&gt;</c> identifier.
    /// </summary>
    /// <remarks>
    /// Each call rediscovers current live candidates. A lookup fails with
    /// <see cref="AssetFailureReason.Ambiguous"/> when more than one distinct live sprite
    /// matches, even if an earlier lookup succeeded.
    /// </remarks>
    /// <param name="identifier">
    /// A case-sensitive, type-qualified identifier. The payload is used verbatim and is never
    /// trimmed, case-folded, or normalized.
    /// </param>
    /// <returns>
    /// A borrowed reference to the original sprite, or a deterministic failure result.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="identifier"/> is null.</exception>
    public static AssetResult<Sprite> GetSprite(string identifier)
    {
        return AssetAccessorService.Current.GetSprite(identifier);
    }

    /// <summary>
    /// Enumerates a deterministic snapshot of every addressable live visual resource.
    /// </summary>
    /// <remarks>
    /// Entries are ordered by <see cref="VisualAssetKind"/> and then by identifier using ordinal
    /// string ordering. The operation does not load files, scenes, or assets, and it does not
    /// filter by provenance: built-in, runtime-generated, and mod-created objects are included
    /// when they are currently discoverable. No object reference is retained by the catalog.
    /// </remarks>
    /// <returns>
    /// A snapshot of grouped catalog entries, or a deterministic failure result.
    /// </returns>
    public static AssetResult<VisualCatalogEntry[]> GetVisualCatalog()
    {
        return AssetAccessorService.Current.GetVisualCatalog();
    }

    /// <summary>
    /// Enumerates a deterministic snapshot of addressable live visual resources of one kind.
    /// </summary>
    /// <param name="kind">The visual kind to include.</param>
    /// <returns>
    /// A snapshot containing only entries of <paramref name="kind"/>, ordered by identifier using
    /// ordinal string ordering, or a deterministic failure result.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="kind"/> is not a defined <see cref="VisualAssetKind"/> value.
    /// </exception>
    public static AssetResult<VisualCatalogEntry[]> GetVisualCatalog(VisualAssetKind kind)
    {
        return AssetAccessorService.Current.GetVisualCatalog(kind);
    }

    /// <summary>
    /// Searches the live visual catalog by canonical identifier text and optional visual kind.
    /// </summary>
    /// <param name="textFilter">
    /// A required, non-null ordinal substring of the canonical identifier. Matching is
    /// case-sensitive and never trims, case-folds, or normalizes the text. An empty string matches
    /// every entry allowed by <paramref name="kindFilter"/>. Matching never changes the canonical
    /// identifiers in the returned entries.
    /// </param>
    /// <param name="kindFilter">
    /// An optional visual kind filter; null includes every visual kind.
    /// </param>
    /// <returns>
    /// A deterministic snapshot of matching grouped entries, or a deterministic failure result.
    /// Searching never changes availability and does not load files, scenes, or assets.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="textFilter"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="kindFilter"/> is present but is not a defined <see cref="VisualAssetKind"/>
    /// value.
    /// </exception>
    public static AssetResult<VisualCatalogEntry[]> SearchVisualCatalog(
        string textFilter,
        VisualAssetKind? kindFilter = null)
    {
        return AssetAccessorService.Current.SearchVisualCatalog(textFilter, kindFilter);
    }
}
