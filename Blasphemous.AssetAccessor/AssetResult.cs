namespace Blasphemous.AssetAccessor;

/// <summary>
/// Carries either a borrowed resource or a deterministic failure outcome.
/// </summary>
/// <typeparam name="T">The resource type returned by a successful operation.</typeparam>
public sealed class AssetResult<T>
{
    private AssetResult(bool isSuccess, T value, AssetFailureReason failureReason, string diagnostic)
    {
        IsSuccess = isSuccess;
        Value = value;
        FailureReason = failureReason;
        Diagnostic = diagnostic;
    }

    /// <summary>
    /// Gets whether the operation succeeded.
    /// </summary>
    public bool IsSuccess { get; }

    /// <summary>
    /// Gets the borrowed value on success, or the default value on failure.
    /// </summary>
    public T Value { get; }

    /// <summary>
    /// Gets the stable outcome category. This is <see cref="AssetFailureReason.None"/> on success.
    /// </summary>
    public AssetFailureReason FailureReason { get; }

    /// <summary>
    /// Gets a human-readable diagnostic. It is empty on success and non-empty on failure.
    /// </summary>
    public string Diagnostic { get; }

    internal static AssetResult<T> Success(T value)
    {
        return new AssetResult<T>(true, value, AssetFailureReason.None, string.Empty);
    }

    internal static AssetResult<T> Failure(AssetFailureReason reason, string diagnostic)
    {
        return new AssetResult<T>(false, default, reason, diagnostic);
    }
}
