using Blasphemous.AssetAccessor.Internal;
using Blasphemous.ModdingAPI;
using System.Threading;

namespace Blasphemous.AssetAccessor;

/// <summary>
/// Asset Accessor mod entry type. Use <see cref="AssetAccessorApi"/> for resource access.
/// </summary>
public class AssetAccessor : BlasMod
{
    private readonly ModLogDiagnostics _diagnostics;

    internal AssetAccessor() : base(ModInfo.MOD_ID, ModInfo.MOD_NAME, ModInfo.MOD_AUTHOR, ModInfo.MOD_VERSION)
    {
        _diagnostics = new ModLogDiagnostics(this);
        AssetAccessorService.PrepareDiagnostics(_diagnostics);
    }

    /// <summary>
    /// Initializes the public asset access service after the mod has been registered.
    /// </summary>
    protected override void OnInitialize()
    {
        AssetAccessorService.Initialize(
            new UnityAssetRuntime(),
            _diagnostics,
            Thread.CurrentThread.ManagedThreadId);
    }

    /// <summary>
    /// Releases resources owned by the asset access service during mod shutdown.
    /// </summary>
    protected override void OnDispose()
    {
        AssetAccessorService.Shutdown();
    }
}
