using System.Collections.Generic;
using UnityEngine;

namespace Blasphemous.AssetAccessor.Internal;

internal sealed class UnityAssetRuntime : IAssetRuntime
{
    public RuntimeVisual[] DiscoverVisuals()
    {
        Texture2D[] textures = Resources.FindObjectsOfTypeAll<Texture2D>();
        Sprite[] sprites = Resources.FindObjectsOfTypeAll<Sprite>();
        List<RuntimeVisual> visuals = new List<RuntimeVisual>(textures.Length + sprites.Length);
        foreach (Texture2D texture in textures)
        {
            if (texture != null)
            {
                visuals.Add(new RuntimeVisual(VisualAssetKind.Texture, texture, texture.name));
            }
        }

        foreach (Sprite sprite in sprites)
        {
            if (sprite != null)
            {
                visuals.Add(new RuntimeVisual(VisualAssetKind.Sprite, sprite, sprite.name));
            }
        }

        return visuals.ToArray();
    }

    public bool IsAlive(Object resource)
    {
        return resource != null;
    }
}
