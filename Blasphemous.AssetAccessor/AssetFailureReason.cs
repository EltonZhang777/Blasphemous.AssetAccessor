namespace Blasphemous.AssetAccessor;

/// <summary>
/// Identifies the stable outcome category of an Asset Accessor operation.
/// </summary>
public enum AssetFailureReason
{
    /// <summary>
    /// The operation succeeded.
    /// </summary>
    None,

    /// <summary>
    /// The identifier is malformed or targets a different resource kind.
    /// </summary>
    InvalidIdentifier,

    /// <summary>
    /// No currently loaded resource matches the identifier.
    /// </summary>
    Missing,

    /// <summary>
    /// More than one currently loaded resource matches the identifier.
    /// </summary>
    Ambiguous,

    /// <summary>
    /// The selected resource is no longer available.
    /// </summary>
    Unavailable,

    /// <summary>
    /// Asset Accessor has not been initialized or has been disposed.
    /// </summary>
    NotReady,

    /// <summary>
    /// The caller is not on the Unity main thread.
    /// </summary>
    WrongThread,

    /// <summary>
    /// The selected event does not support the requested control.
    /// </summary>
    UnsupportedControl,

    /// <summary>
    /// The selected handle does not allow the operation in its current state.
    /// </summary>
    InvalidState,

    /// <summary>
    /// A supplied control value is not valid for the selected event.
    /// </summary>
    InvalidValue,

    /// <summary>
    /// Unity or FMOD reported an unexpected backend failure.
    /// </summary>
    BackendFailure
}
