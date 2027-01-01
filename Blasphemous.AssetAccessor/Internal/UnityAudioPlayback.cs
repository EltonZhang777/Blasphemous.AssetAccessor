using FMOD;
using FMOD.Studio;
using System;

namespace Blasphemous.AssetAccessor.Internal;

// Owns one native FMOD event instance. Every native operation revalidates the immutable bank
// generation so a BANK_UNLOAD or handle-reusing reload can never reach a stale native object.
internal sealed class UnityAudioPlayback : IAudioPlaybackRuntime
{
    private readonly AudioBankGeneration _generation;
    private EventInstance _instance;

    internal UnityAudioPlayback(AudioBankGeneration generation, EventInstance instance)
    {
        _generation = generation;
        _instance = instance;
    }

    public void Start()
    {
        EnsureCurrent();
        CheckResult(_instance.start(), "start");
    }

    public void Stop()
    {
        EnsureCurrent();
        CheckResult(_instance.stop(FMOD.Studio.STOP_MODE.IMMEDIATE), "stop");
    }

    public void Pause()
    {
        EnsureCurrent();
        CheckResult(_instance.setPaused(true), "pause");
    }

    public void Resume()
    {
        EnsureCurrent();
        CheckResult(_instance.setPaused(false), "resume");
    }

    public RuntimeAudioPlaybackStatus GetStatus()
    {
        EnsureCurrent();
        PLAYBACK_STATE state;
        CheckResult(_instance.getPlaybackState(out state), "query playback state");
        return MapPlaybackStatus(state);
    }

    internal static RuntimeAudioPlaybackStatus MapPlaybackStatus(PLAYBACK_STATE state)
    {
        // FMOD reports STOPPING while a naturally finished one-shot is still winding down.
        // Only STOPPED is terminal; treating STOPPING as completion exposes a premature
        // Completed state while the native instance is still active.
        if (state != PLAYBACK_STATE.STOPPED)
        {
            return RuntimeAudioPlaybackStatus.Playing;
        }

        return RuntimeAudioPlaybackStatus.Stopped;
    }

    public void Release()
    {
        if (!UnityAudioBankLifecycle.Tracker.IsCurrent(_generation))
        {
            _instance.clearHandle();
            return;
        }

        if (!_instance.hasHandle() || !_instance.isValid())
        {
            _instance.clearHandle();
            return;
        }

        RESULT result = _instance.release();
        _instance.clearHandle();
        if (result != RESULT.OK)
        {
            throw new InvalidOperationException(
                "FMOD Studio could not release the event instance (result " + result + ").");
        }
    }

    private void EnsureCurrent()
    {
        if (!UnityAudioBankLifecycle.Tracker.IsCurrent(_generation))
        {
            throw new InvalidOperationException(
                "The audio event's FMOD bank generation is no longer loaded.");
        }
    }

    private static void CheckResult(RESULT result, string action)
    {
        if (result != RESULT.OK)
        {
            throw new InvalidOperationException(
                "FMOD Studio could not " + action + " the event instance (result " + result + ").");
        }
    }
}
