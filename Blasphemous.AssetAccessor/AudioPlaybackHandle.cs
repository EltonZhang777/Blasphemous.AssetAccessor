using Blasphemous.AssetAccessor.Internal;
using System;

namespace Blasphemous.AssetAccessor;

/// <summary>
/// A managed handle for one successful playback of an <see cref="AudioEventResource"/>. A failed
/// <see cref="Start"/> does not consume that single playback attempt.
/// </summary>
/// <remarks>
/// Create handles with <see cref="AssetAccessorApi.CreatePlayback"/>. A new handle does not play
/// until <see cref="Start"/> succeeds. Each operation is synchronous, must run on the Unity main
/// thread, and returns a typed result except for documented caller misuse. There are no public
/// callbacks or background completion notifications; query <see cref="GetState"/> to observe
/// natural completion. Raw FMOD objects and handles are never exposed.
///
/// Once released, including by accessor disposal, every operation on the handle raises
/// <see cref="ObjectDisposedException"/>. When the owning bank unloads, later operations except
/// <see cref="Release"/> fail with <see cref="AssetFailureReason.Unavailable"/> without
/// inspecting native playback state; <see cref="Release"/> remains safe cleanup.
///
/// Disposing the accessor releases every remaining handle even if native cleanup fails, so no
/// later operation can use native state. During <see cref="Release"/>, a native Stop failure
/// while the bank is still loaded skips native release and leaves the handle owned for a retry.
/// During accessor disposal there is no retry: the handle is invalidated without that native
/// release.
/// </remarks>
public sealed class AudioPlaybackHandle
{
    private readonly AssetAccessorService _owner;

    internal AudioPlaybackHandle(
        AssetAccessorService owner,
        RuntimeAudioEvent runtimeEvent,
        IAudioPlaybackRuntime runtimePlayback)
    {
        _owner = owner;
        RuntimeEvent = runtimeEvent;
        RuntimePlayback = runtimePlayback;
        State = AudioPlaybackState.Created;
    }

    internal RuntimeAudioEvent RuntimeEvent { get; }

    internal IAudioPlaybackRuntime RuntimePlayback { get; }

    internal AudioPlaybackState State { get; set; }

    internal bool IsReleased { get; set; }

    /// <summary>
    /// Starts this handle's single playback attempt.
    /// </summary>
    /// <returns>
    /// <see cref="AudioPlaybackState.Playing"/> on success. A failed attempt returns a typed
    /// failure and leaves the handle in <see cref="AudioPlaybackState.Created"/>, so a later
    /// <see cref="Start"/> may still succeed. Returns
    /// <see cref="AssetFailureReason.InvalidState"/> unless the handle is newly created,
    /// <see cref="AssetFailureReason.Unavailable"/> when its bank is no longer loaded, or a
    /// deterministic readiness, threading, or backend failure result.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The handle has been released.</exception>
    public AssetResult<AudioPlaybackState> Start()
    {
        return _owner.StartPlayback(this);
    }

    /// <summary>
    /// Stops active playback and leaves the handle in the terminal
    /// <see cref="AudioPlaybackState.Stopped"/> state until it is released.
    /// </summary>
    /// <returns>
    /// <see cref="AudioPlaybackState.Stopped"/> on success, or a typed failure. Stopping is valid
    /// only while <see cref="AudioPlaybackState.Playing"/> or
    /// <see cref="AudioPlaybackState.Paused"/>; other states return
    /// <see cref="AssetFailureReason.InvalidState"/>.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The handle has been released.</exception>
    public AssetResult<AudioPlaybackState> Stop()
    {
        return _owner.StopPlayback(this);
    }

    /// <summary>
    /// Pauses active playback without releasing the handle.
    /// </summary>
    /// <returns>
    /// <see cref="AudioPlaybackState.Paused"/> on success, or a typed failure. Pausing is valid
    /// only while <see cref="AudioPlaybackState.Playing"/>; other states return
    /// <see cref="AssetFailureReason.InvalidState"/>.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The handle has been released.</exception>
    public AssetResult<AudioPlaybackState> Pause()
    {
        return _owner.PausePlayback(this);
    }

    /// <summary>
    /// Resumes playback previously paused by <see cref="Pause"/>.
    /// </summary>
    /// <returns>
    /// <see cref="AudioPlaybackState.Playing"/> on success, or a typed failure. Resuming is valid
    /// only while <see cref="AudioPlaybackState.Paused"/>; other states return
    /// <see cref="AssetFailureReason.InvalidState"/>.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The handle has been released.</exception>
    public AssetResult<AudioPlaybackState> Resume()
    {
        return _owner.ResumePlayback(this);
    }

    /// <summary>
    /// Queries the handle's explicit lifecycle state.
    /// </summary>
    /// <returns>
    /// The current state on success. While the handle is playing, natural completion is observed
    /// synchronously and reported as <see cref="AudioPlaybackState.Completed"/>.
    /// <see cref="AudioPlaybackState.Stopped"/> and <see cref="AudioPlaybackState.Completed"/>
    /// remain queryable until release. Returns <see cref="AssetFailureReason.Unavailable"/> if
    /// the owning bank is no longer loaded, or another typed failure if the query cannot be
    /// completed.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The handle has been released.</exception>
    public AssetResult<AudioPlaybackState> GetState()
    {
        return _owner.GetPlaybackState(this);
    }

    /// <summary>
    /// Releases this handle exactly once. When playback is active or paused, playback must be
    /// stopped before its native resources are released.
    /// </summary>
    /// <returns>
    /// A success result carrying <c>true</c> once cleanup has completed. If the owning bank has
    /// already unloaded, cleanup succeeds without touching stale native playback. A failure to
    /// stop playback while the bank is still loaded returns
    /// <see cref="AssetFailureReason.BackendFailure"/>, does not attempt native release, and
    /// leaves the handle unreleased so a later <see cref="Release"/> can retry. If stopping fails
    /// while the bank becomes unavailable, cleanup succeeds without releasing stale native
    /// playback. If the bank generation cannot be verified, the handle is released; the call
    /// still fails unless a subsequent check confirms that the bank is gone. Once playback has
    /// stopped, a native release failure also still releases the handle and returns
    /// <see cref="AssetFailureReason.BackendFailure"/> so its native state can never be used
    /// again.
    /// </returns>
    /// <exception cref="ObjectDisposedException">
    /// The handle has already been released, including by accessor disposal.
    /// </exception>
    public AssetResult<bool> Release()
    {
        return _owner.ReleasePlayback(this);
    }
}
