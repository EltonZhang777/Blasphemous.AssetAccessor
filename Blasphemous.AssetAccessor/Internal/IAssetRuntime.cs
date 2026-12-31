using UnityEngine;

namespace Blasphemous.AssetAccessor.Internal;

internal interface IAssetRuntime
{
    RuntimeVisual[] DiscoverVisuals();

    bool IsAlive(Object resource);
}

internal sealed class RuntimeVisual
{
    public RuntimeVisual(VisualAssetKind kind, Object resource, string name)
    {
        Kind = kind;
        Resource = resource;
        Name = name;
    }

    public VisualAssetKind Kind { get; }

    public Object Resource { get; }

    public string Name { get; }
}
