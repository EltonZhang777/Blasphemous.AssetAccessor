using BepInEx;

namespace Blasphemous.AssetAccessor;

[BepInPlugin(ModInfo.MOD_ID, ModInfo.MOD_NAME, ModInfo.MOD_VERSION)]
[BepInDependency("Blasphemous.ModdingAPI", "0.1.0")]
internal class Main : BaseUnityPlugin
{
    public static AssetAccessor AssetAccessor { get; private set; }

    private void Start()
    {
        AssetAccessor = new AssetAccessor();
    }
}
