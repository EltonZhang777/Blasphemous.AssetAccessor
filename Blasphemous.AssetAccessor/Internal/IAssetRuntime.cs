using UnityEngine;

namespace Blasphemous.AssetAccessor.Internal;

internal interface IAssetRuntime
{
    RuntimeVisual[] DiscoverTextures();

    bool IsAlive(Object resource);
}

internal sealed class RuntimeVisual
{
    public RuntimeVisual(Texture2D resource, string name)
    {
        Resource = resource;
        Name = name;
    }

    public Texture2D Resource { get; }

    public string Name { get; }
}
