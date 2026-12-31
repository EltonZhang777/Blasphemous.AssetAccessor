using System.Collections.Generic;
using UnityEngine;

namespace Blasphemous.AssetAccessor.Internal;

internal sealed class UnityAssetRuntime : IAssetRuntime
{
    public RuntimeVisual[] DiscoverTextures()
    {
        Texture2D[] textures = Resources.FindObjectsOfTypeAll<Texture2D>();
        List<RuntimeVisual> visuals = new List<RuntimeVisual>(textures.Length);
        foreach (Texture2D texture in textures)
        {
            if (texture != null)
            {
                visuals.Add(new RuntimeVisual(texture, texture.name));
            }
        }

        return visuals.ToArray();
    }

    public bool IsAlive(Object resource)
    {
        return resource != null;
    }
}
