namespace Blasphemous.AssetAccessor;

/// <summary>
/// The explicit lifecycle state of a managed audio playback handle.
/// </summary>
public enum AudioPlaybackState
{
    /// <summary>
    /// The handle was created but playback has not started. This is the only state from which
    /// <see cref="AudioPlaybackHandle.Start"/> is valid.
    /// </summary>
    Created,

    /// <summary>
    /// Playback is active and advancing.
    /// </summary>
    Playing,

    /// <summary>
    /// Playback is active but paused until <see cref="AudioPlaybackHandle.Resume"/>,
    /// <see cref="AudioPlaybackHandle.Stop"/>, or <see cref="AudioPlaybackHandle.Release"/>.
    /// </summary>
    Paused,

    /// <summary>
    /// Playback ended through <see cref="AudioPlaybackHandle.Stop"/>. The handle remains
    /// queryable until it is released and cannot be restarted.
    /// </summary>
    Stopped,

    /// <summary>
    /// Playback finished naturally. The handle remains queryable until it is released and cannot
    /// be restarted.
    /// </summary>
    Completed,
}
