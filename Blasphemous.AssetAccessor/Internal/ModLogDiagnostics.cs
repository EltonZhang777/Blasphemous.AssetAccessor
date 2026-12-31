using Blasphemous.ModdingAPI;

namespace Blasphemous.AssetAccessor.Internal;

internal sealed class ModLogDiagnostics : IAssetDiagnostics
{
    private readonly AssetAccessor _mod;

    public ModLogDiagnostics(AssetAccessor mod)
    {
        _mod = mod;
    }

    public void ReportFailure(AssetFailureReason reason, string diagnostic)
    {
        if (reason == AssetFailureReason.BackendFailure)
        {
            ModLog.Error(diagnostic, _mod);
        }
        else
        {
            ModLog.Warn(diagnostic, _mod);
        }
    }

    public void ReportMisuse(string diagnostic)
    {
        ModLog.Error(diagnostic, _mod);
    }
}
