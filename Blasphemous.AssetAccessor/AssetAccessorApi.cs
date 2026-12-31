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
}
