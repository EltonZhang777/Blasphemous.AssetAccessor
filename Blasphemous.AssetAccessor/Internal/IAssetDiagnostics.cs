namespace Blasphemous.AssetAccessor.Internal;

internal interface IAssetDiagnostics
{
    void ReportFailure(AssetFailureReason reason, string diagnostic);

    void ReportMisuse(string diagnostic);
}

internal sealed class NullAssetDiagnostics : IAssetDiagnostics
{
    public static readonly NullAssetDiagnostics Instance = new NullAssetDiagnostics();

    public void ReportFailure(AssetFailureReason reason, string diagnostic)
    {
    }

    public void ReportMisuse(string diagnostic)
    {
    }
}
