using Blasphemous.ModdingAPI;
using FMODUnity;
using System;
using System.Collections.Generic;
using System.Reflection;

namespace Blasphemous.AssetAccessor.TestMod;

internal sealed partial class TestMod
{
    private const string PlaybackSmokePrefix = "[ASSET_ACCESSOR_SMOKE] PLAYBACK_";
    private const int MaxPlaybackPhaseFrames = 3600;
    private const int PlaybackLoopSettleFrames = 10;
    private const int PlaybackBankSettleFrames = 10;
    private const int PlaybackReleaseTimeoutFrames = 120;
    private const int PlaybackLoopStopTimeoutFrames = 120;
    private const int OneShotMinimumLengthMs = 500;
    private const int OneShotMaximumLengthMs = 5000;

    private readonly List<AudioPlaybackHandle> _playbackOwnedHandles = new List<AudioPlaybackHandle>();
    private PlaybackSmokePhase _playbackPhase = PlaybackSmokePhase.WaitingForAudioSmoke;
    private int _playbackPhaseFrames;
    private int _playbackTotalFrames;
    private int _playbackOneShotStartedAtFrame;
    private int _playbackOneShotBaselineInstances;
    private int _playbackLoopBaselineInstances;
    private string _playbackOneShotPath = string.Empty;
    private AudioEventResource? _playbackOneShotResource;
    private AudioEventResource? _playbackLoopResource;
    private AudioPlaybackHandle? _playbackOneShotHandle;
    private AudioPlaybackHandle? _playbackLoopA;
    private AudioPlaybackHandle? _playbackLoopB;
    private AudioPlaybackHandle? _playbackBankPlaying;
    private AudioPlaybackHandle? _playbackBankPaused;
    private AudioPlaybackHandle? _playbackBankStale;
    private PlaybackNativeReleaseWait _playbackNativeReleaseWait;
    private int _playbackNativeReleaseExpectedInstances;
    private string _playbackNativeReleaseBefore = string.Empty;
    private string _playbackNativeReleasePath = string.Empty;
    private AudioPlaybackHandle? _playbackDisposalPlaying;
    private AudioPlaybackHandle? _playbackDisposalPaused;
    private AudioPlaybackHandle? _playbackDisposalCreated;
    private AudioEventResource? _playbackDisposalResource;
    private AudioEventResource? _playbackFreshResource;
    private int _playbackDisposalBeforeInstances;

    private enum PlaybackSmokePhase
    {
        WaitingForAudioSmoke,
        StartingOneShot,
        WaitingForOneShotCompletion,
        WaitingForLoopSettle,
        WaitingForLoopStopSettle,
        WaitingForNativeRelease,
        WaitingForBankUnloadSettle,
        WaitingForBankReloadLookup,
        Finished
    }

    private enum PlaybackNativeReleaseWait
    {
        None,
        OneShotReleased,
        LoopAReleased,
        LoopBReleased,
        PausedReleased,
        CreatedReleased,
        FreshGenerationReleased,
        DisposalReleased
    }

    private sealed class NativeEventProbe
    {
        internal string Path = string.Empty;
        internal bool IsOneShot;
        internal bool IsSnapshot;
        internal int LengthMs;
        internal int InstanceCount;
    }

    private struct NativePlaybackSnapshot
    {
        internal int Instances;
        internal int Playing;
        internal int Starting;
        internal int Sustaining;
        internal int Stopping;
        internal int Stopped;
        internal int Paused;

        internal int ActiveCount
        {
            get { return Playing + Starting + Sustaining + Stopping; }
        }

        public override string ToString()
        {
            return "instances=" + Instances + ",playing=" + Playing + ",starting=" + Starting
                + ",sustaining=" + Sustaining + ",stopping=" + Stopping + ",stopped=" + Stopped
                + ",paused=" + Paused;
        }
    }

    private void UpdatePlaybackSmoke()
    {
        if (_playbackPhase == PlaybackSmokePhase.Finished)
        {
            return;
        }

        try
        {
            if (_playbackPhase == PlaybackSmokePhase.WaitingForAudioSmoke)
            {
                if (_audioPhase != AudioSmokePhase.Finished
                    || _audioBackToBackCompleted < BackToBackCycleCount)
                {
                    return;
                }

                _playbackPhase = PlaybackSmokePhase.StartingOneShot;
                _playbackPhaseFrames = 0;
            }

            _playbackTotalFrames++;
            _playbackPhaseFrames++;
            if (_playbackPhaseFrames > MaxPlaybackPhaseFrames)
            {
                FinishPlaybackWithFailure(
                    "phase " + _playbackPhase + " exceeded " + MaxPlaybackPhaseFrames
                    + " main-thread frames");
                return;
            }

            switch (_playbackPhase)
            {
                case PlaybackSmokePhase.StartingOneShot:
                    TryStartOneShot();
                    break;
                case PlaybackSmokePhase.WaitingForOneShotCompletion:
                    ObserveOneShotCompletion();
                    break;
                case PlaybackSmokePhase.WaitingForLoopSettle:
                    if (_playbackPhaseFrames >= PlaybackLoopSettleFrames)
                    {
                        RunLoopingLifecycle();
                    }

                    break;
                case PlaybackSmokePhase.WaitingForLoopStopSettle:
                    ObserveLoopStopSettle();
                    break;
                case PlaybackSmokePhase.WaitingForNativeRelease:
                    ObserveNativeRelease();
                    break;
                case PlaybackSmokePhase.WaitingForBankUnloadSettle:
                    if (_playbackPhaseFrames >= PlaybackBankSettleFrames)
                    {
                        ObserveBankLoss();
                    }

                    break;
                case PlaybackSmokePhase.WaitingForBankReloadLookup:
                    TryResolveAfterBankReload();
                    break;
            }
        }
        catch (Exception exception)
        {
            FinishPlaybackWithFailure("unexpected " + exception.GetType().Name + ": " + exception.Message);
        }
    }

    private void DisposePlaybackSmoke()
    {
        if (_playbackPhase == PlaybackSmokePhase.Finished)
        {
            return;
        }

        ReleasePlaybackOwnedHandlesForCleanup();
        RestoreLifecycleBankAfterPlayback();
        _playbackPhase = PlaybackSmokePhase.Finished;
    }

    private void TryStartOneShot()
    {
        if (!TryFindOneShotCandidate(out _playbackOneShotPath))
        {
            FinishPlaybackWithFailure("no unique short one-shot with zero existing instances was found in loaded banks");
            return;
        }

        NativeEventProbe oneShotProbe;
        if (!TryReadNativeEvent(_playbackOneShotPath, out oneShotProbe)
            || !oneShotProbe.IsOneShot || oneShotProbe.LengthMs <= 0)
        {
            FinishPlaybackWithFailure("selected one-shot could not be validated through FMOD: " + _playbackOneShotPath);
            return;
        }

        NativeEventProbe loopProbe;
        if (!TryReadNativeEvent(KnownEvent, out loopProbe) || loopProbe.IsOneShot
            || loopProbe.InstanceCount != 0)
        {
            FinishPlaybackWithFailure(
                "known looping event was missing, one-shot, or already had native instances: " + KnownEvent);
            return;
        }

        _playbackOneShotBaselineInstances = oneShotProbe.InstanceCount;
        _playbackLoopBaselineInstances = loopProbe.InstanceCount;
        LogPlayback(
            "NATIVE_EVENT role=one-shot path=" + _playbackOneShotPath + " oneshot=" + oneShotProbe.IsOneShot
            + " lengthMs=" + oneShotProbe.LengthMs + " baselineInstances=" + oneShotProbe.InstanceCount);
        LogPlayback(
            "NATIVE_EVENT role=loop path=" + KnownEvent + " oneshot=" + loopProbe.IsOneShot
            + " lengthMs=" + loopProbe.LengthMs + " baselineInstances=" + loopProbe.InstanceCount);

        if (!TryResolvePlaybackEvent("fmod-event:" + _playbackOneShotPath, "one-shot", out _playbackOneShotResource)
            || !TryResolvePlaybackEvent(KnownEventIdentifier, "loop", out _playbackLoopResource))
        {
            return;
        }

        NativePlaybackSnapshot beforeCreate = new NativePlaybackSnapshot();
        if (!TryReadNativePlaybackSnapshot(_playbackOneShotPath, out beforeCreate))
        {
            FinishPlaybackWithFailure("could not read native one-shot instances before creating a handle");
            return;
        }

        AssetResult<AudioPlaybackHandle> created = AssetAccessorApi.CreatePlayback(_playbackOneShotResource!);
        if (!created.IsSuccess || created.Value == null)
        {
            FinishPlaybackWithFailure(
                "CreatePlayback(one-shot) failed: reason=" + created.FailureReason
                + " diagnostic=" + created.Diagnostic);
            return;
        }

        _playbackOneShotHandle = created.Value;
        _playbackOwnedHandles.Add(created.Value);
        if (!RequirePlaybackState("one-shot CreatePlayback state", created.Value.GetState(), AudioPlaybackState.Created))
        {
            return;
        }

        NativePlaybackSnapshot afterCreate = new NativePlaybackSnapshot();
        if (!TryReadNativePlaybackSnapshot(_playbackOneShotPath, out afterCreate)
            || afterCreate.Instances != beforeCreate.Instances + 1)
        {
            FinishPlaybackWithFailure(
                "one-shot CreatePlayback did not add exactly one stopped native instance: before={" + beforeCreate
                + "} after={" + afterCreate + "}");
            return;
        }

        LogPlayback(
            "CREATE role=one-shot state=Created nativeInstancesBefore=" + beforeCreate.Instances
            + " nativeInstancesAfter=" + afterCreate.Instances + " native={" + afterCreate + "}");

        if (!RequirePlaybackState("one-shot Start", created.Value.Start(), AudioPlaybackState.Playing))
        {
            return;
        }

        _playbackOneShotStartedAtFrame = _playbackTotalFrames;
        LogPlayback("START role=one-shot result=Success state=Playing");
        _playbackPhase = PlaybackSmokePhase.WaitingForOneShotCompletion;
        _playbackPhaseFrames = 0;
    }

    private void ObserveOneShotCompletion()
    {
        AssetResult<AudioPlaybackState> state = _playbackOneShotHandle!.GetState();
        if (!state.IsSuccess)
        {
            FinishPlaybackWithFailure(
                "one-shot GetState failed while waiting for completion: reason=" + state.FailureReason
                + " diagnostic=" + state.Diagnostic);
            return;
        }

        if (state.Value == AudioPlaybackState.Playing)
        {
            return;
        }

        if (state.Value != AudioPlaybackState.Completed)
        {
            FinishPlaybackWithFailure("one-shot reached unexpected state " + state.Value + " while waiting for completion");
            return;
        }

        CompleteOneShotScenario(_playbackPhaseFrames);
    }

    private void CompleteOneShotScenario(int completionFrames)
    {
        NativePlaybackSnapshot nativeAtCompletion = new NativePlaybackSnapshot();
        if (!TryReadNativePlaybackSnapshot(_playbackOneShotPath, out nativeAtCompletion)
            || nativeAtCompletion.Instances != _playbackOneShotBaselineInstances + 1
            || nativeAtCompletion.Stopped < 1 || nativeAtCompletion.ActiveCount != 0)
        {
            FinishPlaybackWithFailure(
                "one-shot was reported completed but native state was not stopped: {" + nativeAtCompletion + "}");
            return;
        }

        LogPlayback(
            "NATURAL_COMPLETION role=one-shot state=Completed elapsedFrames=" + completionFrames
            + " sinceStartFrames=" + (_playbackTotalFrames - _playbackOneShotStartedAtFrame)
            + " native={" + nativeAtCompletion + "}");

        AudioPlaybackHandle handle = _playbackOneShotHandle!;
        if (!RequirePlaybackState("completed repeated GetState", handle.GetState(), AudioPlaybackState.Completed)
            || !RequireInvalidState("completed Start", handle.Start())
            || !RequireInvalidState("completed Stop", handle.Stop())
            || !RequireInvalidState("completed Pause", handle.Pause())
            || !RequireInvalidState("completed Resume", handle.Resume())
            || !RequirePlaybackState("completed repeated GetState after invalid transitions", handle.GetState(), AudioPlaybackState.Completed))
        {
            return;
        }

        LogPlayback(
            "TERMINAL_STATE role=one-shot state=Completed repeatedQuery=Completed start=InvalidState"
            + " stop=InvalidState pause=InvalidState resume=InvalidState");

        if (!RequireReleaseSuccess("one-shot Release", handle.Release()))
        {
            return;
        }

        BeginNativeReleaseWait(
            PlaybackNativeReleaseWait.OneShotReleased,
            _playbackOneShotPath,
            _playbackOneShotBaselineInstances);
    }

    private void BeginLoopingScenario()
    {
        AssetResult<AudioPlaybackHandle> createdA = AssetAccessorApi.CreatePlayback(_playbackLoopResource!);
        if (!createdA.IsSuccess || createdA.Value == null)
        {
            FinishPlaybackWithFailure(
                "CreatePlayback(loop A) failed: reason=" + createdA.FailureReason + " diagnostic=" + createdA.Diagnostic);
            return;
        }

        _playbackLoopA = createdA.Value;
        _playbackOwnedHandles.Add(createdA.Value);

        AssetResult<AudioPlaybackHandle> createdB = AssetAccessorApi.CreatePlayback(_playbackLoopResource!);
        if (!createdB.IsSuccess || createdB.Value == null)
        {
            FinishPlaybackWithFailure(
                "CreatePlayback(loop B) failed: reason=" + createdB.FailureReason + " diagnostic=" + createdB.Diagnostic);
            return;
        }

        _playbackLoopB = createdB.Value;
        _playbackOwnedHandles.Add(createdB.Value);

        NativePlaybackSnapshot afterCreate = new NativePlaybackSnapshot();
        if (!RequirePlaybackState("loop A created", _playbackLoopA.GetState(), AudioPlaybackState.Created)
            || !RequirePlaybackState("loop B created", _playbackLoopB.GetState(), AudioPlaybackState.Created)
            || !TryReadNativePlaybackSnapshot(KnownEvent, out afterCreate)
            || afterCreate.Instances != _playbackLoopBaselineInstances + 2
            || afterCreate.Stopped != afterCreate.Instances || afterCreate.Paused != 0)
        {
            if (_playbackPhase != PlaybackSmokePhase.Finished)
            {
                FinishPlaybackWithFailure(
                    "two created loop handles were not independent non-playing instances: {" + afterCreate + "}");
            }

            return;
        }

        LogPlayback(
            "MULTI_CREATE role=loop count=2 states=Created,Created noStart=True nativeInstancesBefore="
            + _playbackLoopBaselineInstances + " nativeInstancesAfter=" + afterCreate.Instances
            + " native={" + afterCreate + "}");

        if (!RequirePlaybackState("loop A Start", _playbackLoopA.Start(), AudioPlaybackState.Playing)
            || !RequirePlaybackState("loop B Start", _playbackLoopB.Start(), AudioPlaybackState.Playing)
            || !RequirePlaybackState("loop A playing query", _playbackLoopA.GetState(), AudioPlaybackState.Playing)
            || !RequirePlaybackState("loop B playing query", _playbackLoopB.GetState(), AudioPlaybackState.Playing))
        {
            return;
        }

        LogPlayback("MULTI_START role=loop handles=2 states=Playing,Playing");
        _playbackPhase = PlaybackSmokePhase.WaitingForLoopSettle;
        _playbackPhaseFrames = 0;
    }

    private void RunLoopingLifecycle()
    {
        AudioPlaybackHandle a = _playbackLoopA!;
        AudioPlaybackHandle b = _playbackLoopB!;
        int baseline = _playbackLoopBaselineInstances;

        NativePlaybackSnapshot native = new NativePlaybackSnapshot();
        if (!TryReadNativePlaybackSnapshot(KnownEvent, out native)
            || native.Instances != baseline + 2 || native.ActiveCount < 2 || native.Paused != 0)
        {
            FinishPlaybackWithFailure("two loop handles were not natively active after settling: {" + native + "}");
            return;
        }

        LogPlayback("LOOP_NATIVE phase=after-start handles=2 native={" + native + "}");

        if (!RequirePlaybackState("loop A Pause", a.Pause(), AudioPlaybackState.Paused)
            || !RequirePlaybackState("loop A paused query", a.GetState(), AudioPlaybackState.Paused)
            || !RequirePlaybackState("loop B query while A paused", b.GetState(), AudioPlaybackState.Playing)
            || !TryReadNativePlaybackSnapshot(KnownEvent, out native)
            || native.Instances != baseline + 2 || native.Paused != 1 || native.ActiveCount < 2)
        {
            if (_playbackPhase != PlaybackSmokePhase.Finished)
            {
                FinishPlaybackWithFailure("loop Pause did not pause only handle A: {" + native + "}");
            }

            return;
        }

        LogPlayback(
            "PAUSE role=loop handle=A result=Success stateA=Paused stateB=Playing native={" + native + "}");

        if (!RequirePlaybackState("loop A Resume", a.Resume(), AudioPlaybackState.Playing)
            || !RequirePlaybackState("loop A resumed query", a.GetState(), AudioPlaybackState.Playing)
            || !RequirePlaybackState("loop B query after A resumed", b.GetState(), AudioPlaybackState.Playing)
            || !TryReadNativePlaybackSnapshot(KnownEvent, out native)
            || native.Instances != baseline + 2 || native.Paused != 0 || native.ActiveCount < 2)
        {
            if (_playbackPhase != PlaybackSmokePhase.Finished)
            {
                FinishPlaybackWithFailure("loop Resume did not resume native playback: {" + native + "}");
            }

            return;
        }

        LogPlayback(
            "RESUME role=loop handle=A result=Success stateA=Playing stateB=Playing native={" + native + "}");

        if (!RequirePlaybackState("loop A Stop", a.Stop(), AudioPlaybackState.Stopped)
            || !RequirePlaybackState("loop A stopped query", a.GetState(), AudioPlaybackState.Stopped)
            || !RequirePlaybackState("loop B query while A stopped", b.GetState(), AudioPlaybackState.Playing))
        {
            return;
        }

        LogPlayback(
            "STOP_REQUESTED role=loop handle=A result=Success stateA=Stopped stateB=Playing;"
            + " awaiting native STOPPED");
        _playbackPhase = PlaybackSmokePhase.WaitingForLoopStopSettle;
        _playbackPhaseFrames = 0;
    }

    private void ObserveLoopStopSettle()
    {
        NativePlaybackSnapshot native = new NativePlaybackSnapshot();
        if (!TryReadNativePlaybackSnapshot(KnownEvent, out native)
            || native.Instances != _playbackLoopBaselineInstances + 2)
        {
            FinishPlaybackWithFailure("loop Stop settle lost the two managed native instances: {" + native + "}");
            return;
        }

        if (native.Stopped > 1 || native.ActiveCount < 1)
        {
            FinishPlaybackWithFailure(
                "loop Stop affected unexpected native instances beyond handle A: {" + native + "}");
            return;
        }

        if (native.Stopped != 1 || native.ActiveCount != 1 || native.Paused != 0)
        {
            if (_playbackPhaseFrames >= PlaybackLoopStopTimeoutFrames)
            {
                FinishPlaybackWithFailure(
                    "native loop Stop did not settle to one stopped and one active instance within "
                    + PlaybackLoopStopTimeoutFrames + " frames: {" + native + "}");
            }

            return;
        }

        if (!RequirePlaybackState("loop A settled Stop query", _playbackLoopA!.GetState(), AudioPlaybackState.Stopped)
            || !RequirePlaybackState("loop B settled query", _playbackLoopB!.GetState(), AudioPlaybackState.Playing))
        {
            return;
        }

        LogPlayback(
            "STOP role=loop handle=A result=Success stateA=Stopped stateB=Playing settledAfterFrames="
            + _playbackPhaseFrames + " native={" + native + "}");

        if (!RequireReleaseSuccess("loop A Release after Stop", _playbackLoopA.Release()))
        {
            return;
        }

        LogPlayback(
            "RELEASE_RESULT role=loop-stopped stateBefore=Stopped result=Success value=True; awaiting native release");
        BeginNativeReleaseWait(
            PlaybackNativeReleaseWait.LoopAReleased,
            KnownEvent,
            _playbackLoopBaselineInstances + 1);
    }

    private void ContinueLoopAfterARelease()
    {
        NativePlaybackSnapshot afterARelease = new NativePlaybackSnapshot();
        if (!TryReadNativePlaybackSnapshot(KnownEvent, out afterARelease)
            || afterARelease.Instances != _playbackLoopBaselineInstances + 1 || afterARelease.ActiveCount < 1)
        {
            FinishPlaybackWithFailure("release of stopped loop A did not leave B active: {" + afterARelease + "}");
            return;
        }

        if (ObserveReleasedOperation(delegate { _playbackLoopA!.GetState(); }) != "ObjectDisposedException")
        {
            FinishPlaybackWithFailure("released loop A still allowed GetState");
            return;
        }

        LogPlayback(
            "RELEASE role=loop-stopped stateBefore=Stopped result=Success value=True stateAfter=ObjectDisposedException"
            + " nativeInstancesAfter=" + afterARelease.Instances + " native={" + afterARelease + "}");

        NativePlaybackSnapshot beforeBRelease = new NativePlaybackSnapshot();
        if (!TryReadNativePlaybackSnapshot(KnownEvent, out beforeBRelease) || beforeBRelease.ActiveCount < 1)
        {
            FinishPlaybackWithFailure("loop B was not active before release-while-playing: {" + beforeBRelease + "}");
            return;
        }

        _playbackNativeReleaseBefore = beforeBRelease.ToString();
        if (!RequireReleaseSuccess("loop B Release while Playing", _playbackLoopB!.Release()))
        {
            return;
        }

        LogPlayback(
            "RELEASE_RESULT role=loop stateBefore=Playing result=Success value=True nativeBefore={"
            + beforeBRelease + "}; awaiting native release");
        BeginNativeReleaseWait(PlaybackNativeReleaseWait.LoopBReleased, KnownEvent, _playbackLoopBaselineInstances);
    }

    private void ContinueLoopAfterBRelease()
    {
        NativePlaybackSnapshot afterBRelease = new NativePlaybackSnapshot();
        if (!TryReadNativePlaybackSnapshot(KnownEvent, out afterBRelease)
            || afterBRelease.Instances != _playbackLoopBaselineInstances)
        {
            FinishPlaybackWithFailure("release while playing did not remove loop B native instance: {" + afterBRelease + "}");
            return;
        }

        LogPlayback(
            "RELEASE_WHILE_PLAYING role=loop stateBefore=Playing result=Success value=True nativeBefore={"
            + _playbackNativeReleaseBefore + "} nativeAfter={" + afterBRelease + "}");

        _playbackLoopA = null;
        _playbackLoopB = null;
        BeginPausedReleaseScenario();
    }

    private void BeginPausedReleaseScenario()
    {
        int baseline = _playbackLoopBaselineInstances;

        AssetResult<AudioPlaybackHandle> createdPaused = AssetAccessorApi.CreatePlayback(_playbackLoopResource!);
        if (!createdPaused.IsSuccess || createdPaused.Value == null)
        {
            FinishPlaybackWithFailure("CreatePlayback(loop paused) failed: " + createdPaused.Diagnostic);
            return;
        }

        AudioPlaybackHandle pausedHandle = createdPaused.Value;
        _playbackOwnedHandles.Add(pausedHandle);
        if (!RequirePlaybackState("loop paused handle created", pausedHandle.GetState(), AudioPlaybackState.Created)
            || !RequirePlaybackState("loop paused handle Start", pausedHandle.Start(), AudioPlaybackState.Playing)
            || !RequirePlaybackState("loop paused handle Pause", pausedHandle.Pause(), AudioPlaybackState.Paused))
        {
            return;
        }

        NativePlaybackSnapshot pausedNative = new NativePlaybackSnapshot();
        if (!TryReadNativePlaybackSnapshot(KnownEvent, out pausedNative)
            || pausedNative.Instances != baseline + 1 || pausedNative.Paused != 1)
        {
            FinishPlaybackWithFailure("loop handle was not natively paused before release: {" + pausedNative + "}");
            return;
        }

        if (!RequireReleaseSuccess("loop Release while Paused", pausedHandle.Release()))
        {
            return;
        }

        LogPlayback(
            "RELEASE_RESULT role=loop stateBefore=Paused result=Success value=True nativeBefore={"
            + pausedNative + "}; awaiting native release");
        _playbackNativeReleaseBefore = pausedNative.ToString();
        BeginNativeReleaseWait(PlaybackNativeReleaseWait.PausedReleased, KnownEvent, baseline);
    }

    private void ContinueAfterPausedRelease()
    {
        NativePlaybackSnapshot afterPausedRelease = new NativePlaybackSnapshot();
        if (!TryReadNativePlaybackSnapshot(KnownEvent, out afterPausedRelease)
            || afterPausedRelease.Instances != _playbackLoopBaselineInstances)
        {
            FinishPlaybackWithFailure("release while paused did not remove native instance: {" + afterPausedRelease + "}");
            return;
        }

        LogPlayback(
            "RELEASE_WHILE_PAUSED role=loop stateBefore=Paused result=Success value=True nativeBefore={"
            + _playbackNativeReleaseBefore + "} nativeAfter={" + afterPausedRelease + "}");
        BeginCreatedReleaseScenario();
    }

    private void BeginCreatedReleaseScenario()
    {
        AssetResult<AudioPlaybackHandle> createdOnly = AssetAccessorApi.CreatePlayback(_playbackLoopResource!);
        if (!createdOnly.IsSuccess || createdOnly.Value == null)
        {
            FinishPlaybackWithFailure("CreatePlayback(loop created) failed: " + createdOnly.Diagnostic);
            return;
        }

        AudioPlaybackHandle createdHandle = createdOnly.Value;
        _playbackOwnedHandles.Add(createdHandle);
        if (!RequireReleaseSuccess("loop Release while Created", createdHandle.Release()))
        {
            return;
        }

        LogPlayback("RELEASE_RESULT role=loop stateBefore=Created result=Success value=True; awaiting native release");
        BeginNativeReleaseWait(
            PlaybackNativeReleaseWait.CreatedReleased,
            KnownEvent,
            _playbackLoopBaselineInstances);
    }

    private void ContinueAfterCreatedRelease()
    {
        NativePlaybackSnapshot afterCreatedRelease = new NativePlaybackSnapshot();
        if (!TryReadNativePlaybackSnapshot(KnownEvent, out afterCreatedRelease)
            || afterCreatedRelease.Instances != _playbackLoopBaselineInstances)
        {
            FinishPlaybackWithFailure("release while created did not remove native instance: {" + afterCreatedRelease + "}");
            return;
        }

        LogPlayback(
            "RELEASE_CREATED role=loop stateBefore=Created result=Success value=True nativeInstancesAfter="
            + afterCreatedRelease.Instances);
        LogPlayback("LOOP_PASS path=" + KnownEvent + " pauseResumeStopIndependent=True releaseStates=playing,paused,created");
        BeginBankLossScenario();
    }

    private void BeginBankLossScenario()
    {
        AssetResult<AudioPlaybackHandle> playingResult = AssetAccessorApi.CreatePlayback(_playbackLoopResource!);
        if (!playingResult.IsSuccess || playingResult.Value == null)
        {
            FinishPlaybackWithFailure("CreatePlayback(bank-loss playing) failed: " + playingResult.Diagnostic);
            return;
        }

        _playbackBankPlaying = playingResult.Value;
        _playbackOwnedHandles.Add(playingResult.Value);

        AssetResult<AudioPlaybackHandle> pausedResult = AssetAccessorApi.CreatePlayback(_playbackLoopResource!);
        if (!pausedResult.IsSuccess || pausedResult.Value == null)
        {
            FinishPlaybackWithFailure("CreatePlayback(bank-loss paused) failed: " + pausedResult.Diagnostic);
            return;
        }

        _playbackBankPaused = pausedResult.Value;
        _playbackOwnedHandles.Add(pausedResult.Value);

        AssetResult<AudioPlaybackHandle> staleResult = AssetAccessorApi.CreatePlayback(_playbackLoopResource!);
        if (!staleResult.IsSuccess || staleResult.Value == null)
        {
            FinishPlaybackWithFailure("CreatePlayback(bank-loss stale) failed: " + staleResult.Diagnostic);
            return;
        }

        _playbackBankStale = staleResult.Value;
        _playbackOwnedHandles.Add(staleResult.Value);

        if (!RequirePlaybackState("bank-loss playing Start", _playbackBankPlaying.Start(), AudioPlaybackState.Playing)
            || !RequirePlaybackState("bank-loss paused Start", _playbackBankPaused.Start(), AudioPlaybackState.Playing)
            || !RequirePlaybackState("bank-loss paused Pause", _playbackBankPaused.Pause(), AudioPlaybackState.Paused)
            || !RequirePlaybackState("bank-loss stale Start", _playbackBankStale.Start(), AudioPlaybackState.Playing))
        {
            return;
        }

        NativePlaybackSnapshot beforeUnload = new NativePlaybackSnapshot();
        if (!TryReadNativePlaybackSnapshot(KnownEvent, out beforeUnload)
            || beforeUnload.Instances != _playbackLoopBaselineInstances + 3
            || beforeUnload.ActiveCount < 3 || beforeUnload.Paused != 1)
        {
            FinishPlaybackWithFailure("bank-loss handles were not natively active before unload: {" + beforeUnload + "}");
            return;
        }

        LogPlayback(
            "BANK_LOSS_SETUP handles=3 states=Playing,Paused,Playing native={" + beforeUnload + "}");
        _audioBankUnloaded = true;
        RuntimeManager.UnloadBank(LifecycleBank);
        RuntimeManager.UnloadBank(LifecycleBank);
        LogPlayback("BANK_UNLOAD requested bank=" + LifecycleBank + " references=2");
        _playbackPhase = PlaybackSmokePhase.WaitingForBankUnloadSettle;
        _playbackPhaseFrames = 0;
    }

    private void ObserveBankLoss()
    {
        if (!RequireBankUnavailable("bank-loss playing Start", _playbackBankPlaying!.Start())
            || !RequireBankUnavailable("bank-loss playing Stop", _playbackBankPlaying.Stop())
            || !RequireBankUnavailable("bank-loss playing Pause", _playbackBankPlaying.Pause())
            || !RequireBankUnavailable("bank-loss playing Resume", _playbackBankPlaying.Resume())
            || !RequireBankUnavailable("bank-loss playing GetState", _playbackBankPlaying.GetState()))
        {
            return;
        }

        LogPlayback(
            "BANK_LOSS_CONTROL role=playing start=Unavailable stop=Unavailable pause=Unavailable resume=Unavailable"
            + " state=Unavailable");

        if (!RequireBankUnavailable("bank-loss paused Start", _playbackBankPaused!.Start())
            || !RequireBankUnavailable("bank-loss paused Stop", _playbackBankPaused.Stop())
            || !RequireBankUnavailable("bank-loss paused Pause", _playbackBankPaused.Pause())
            || !RequireBankUnavailable("bank-loss paused Resume", _playbackBankPaused.Resume())
            || !RequireBankUnavailable("bank-loss paused GetState", _playbackBankPaused.GetState()))
        {
            return;
        }

        LogPlayback(
            "BANK_LOSS_CONTROL role=paused start=Unavailable stop=Unavailable pause=Unavailable resume=Unavailable"
            + " state=Unavailable");

        if (!RequireBankUnavailable("bank-loss stale Start", _playbackBankStale!.Start())
            || !RequireBankUnavailable("bank-loss stale Stop", _playbackBankStale.Stop())
            || !RequireBankUnavailable("bank-loss stale Pause", _playbackBankStale.Pause())
            || !RequireBankUnavailable("bank-loss stale Resume", _playbackBankStale.Resume())
            || !RequireBankUnavailable("bank-loss stale GetState", _playbackBankStale.GetState()))
        {
            return;
        }

        LogPlayback(
            "BANK_LOSS_CONTROL role=stale start=Unavailable stop=Unavailable pause=Unavailable resume=Unavailable"
            + " state=Unavailable");

        if (!RequireReleaseSuccess("bank-loss Release(playing)", _playbackBankPlaying.Release())
            || !RequireReleaseSuccess("bank-loss Release(paused)", _playbackBankPaused.Release()))
        {
            return;
        }

        _playbackBankPlaying = null;
        _playbackBankPaused = null;
        LogPlayback("BANK_LOSS_RELEASE role=playing result=Success value=True; role=paused result=Success value=True");

        RuntimeManager.LoadBank(LifecycleBank, true);
        RuntimeManager.LoadBank(LifecycleBank, true);
        _audioBankUnloaded = false;
        LogPlayback("BANK_RELOAD requested bank=" + LifecycleBank + " references=2");
        _playbackPhase = PlaybackSmokePhase.WaitingForBankReloadLookup;
        _playbackPhaseFrames = 0;
    }

    private void TryResolveAfterBankReload()
    {
        AssetResult<AudioEventResource> freshResult = AssetAccessorApi.GetAudioEvent(KnownEventIdentifier);
        if (!freshResult.IsSuccess || freshResult.Value == null)
        {
            if (freshResult.FailureReason == AssetFailureReason.NotReady)
            {
                return;
            }

            FinishPlaybackWithFailure(
                "GetAudioEvent after playback bank reload failed: reason=" + freshResult.FailureReason
                + " diagnostic=" + freshResult.Diagnostic);
            return;
        }

        AudioEventResource freshResource = freshResult.Value;
        if (!RequireBankUnavailable("bank-reload old handle GetState", _playbackBankStale!.GetState()))
        {
            return;
        }

        if (!RequireReleaseSuccess("bank-reload old handle Release", _playbackBankStale.Release()))
        {
            return;
        }

        if (ObserveReleasedOperation(delegate { _playbackBankStale.GetState(); }) != "ObjectDisposedException")
        {
            FinishPlaybackWithFailure("old stale handle did not become a released handle after cleanup");
            return;
        }

        AssetResult<AudioPlaybackHandle> freshPlayback = AssetAccessorApi.CreatePlayback(freshResource);
        if (!freshPlayback.IsSuccess || freshPlayback.Value == null)
        {
            FinishPlaybackWithFailure(
                "CreatePlayback with fresh bank generation failed: reason=" + freshPlayback.FailureReason
                + " diagnostic=" + freshPlayback.Diagnostic);
            return;
        }

        AudioPlaybackHandle freshHandle = freshPlayback.Value;
        _playbackOwnedHandles.Add(freshHandle);
        if (!RequirePlaybackState("fresh generation handle state", freshHandle.GetState(), AudioPlaybackState.Created)
            || !RequireReleaseSuccess("fresh generation handle Release", freshHandle.Release()))
        {
            return;
        }

        LogPlayback(
            "RELEASE_RESULT role=fresh-generation stateBefore=Created result=Success value=True; awaiting native release");
        _playbackFreshResource = freshResource;
        BeginNativeReleaseWait(
            PlaybackNativeReleaseWait.FreshGenerationReleased,
            KnownEvent,
            _playbackLoopBaselineInstances);
    }

    private void ContinueAfterFreshGenerationRelease()
    {
        LogPlayback(
            "BANK_RELOAD_STALE_CHECK lookup=Success freshResource="
            + (!ReferenceEquals(_playbackFreshResource, _playbackLoopResource)) + " staleState=Unavailable"
            + " staleRelease=Success staleStateAfterRelease=ObjectDisposedException freshHandleCreated=True"
            + " freshHandleReleased=True");
        LogPlayback("BANK_LOSS_PASS bank=" + LifecycleBank + " unloadedWithoutNativeStateUse=True oldHandleReleased=True");
        _playbackBankStale = null;
        BeginDisposalScenario(_playbackFreshResource!);
    }

    private void BeginDisposalScenario(AudioEventResource freshResource)
    {
        NativePlaybackSnapshot baselineNative = new NativePlaybackSnapshot();
        if (!TryReadNativePlaybackSnapshot(KnownEvent, out baselineNative)
            || baselineNative.Instances != _playbackLoopBaselineInstances)
        {
            FinishPlaybackWithFailure("native loop instances remained before disposal setup: {" + baselineNative + "}");
            return;
        }

        AssetResult<AudioPlaybackHandle> playingResult = AssetAccessorApi.CreatePlayback(freshResource);
        AssetResult<AudioPlaybackHandle> pausedResult = AssetAccessorApi.CreatePlayback(freshResource);
        AssetResult<AudioPlaybackHandle> createdResult = AssetAccessorApi.CreatePlayback(freshResource);
        if (!playingResult.IsSuccess || playingResult.Value == null
            || !pausedResult.IsSuccess || pausedResult.Value == null
            || !createdResult.IsSuccess || createdResult.Value == null)
        {
            FinishPlaybackWithFailure("CreatePlayback(disposal) failed for one of three handles");
            return;
        }

        AudioPlaybackHandle playing = playingResult.Value;
        AudioPlaybackHandle paused = pausedResult.Value;
        AudioPlaybackHandle created = createdResult.Value;
        _playbackOwnedHandles.Add(playing);
        _playbackOwnedHandles.Add(paused);
        _playbackOwnedHandles.Add(created);

        if (!RequirePlaybackState("disposal playing Start", playing.Start(), AudioPlaybackState.Playing)
            || !RequirePlaybackState("disposal paused Start", paused.Start(), AudioPlaybackState.Playing)
            || !RequirePlaybackState("disposal paused Pause", paused.Pause(), AudioPlaybackState.Paused)
            || !RequirePlaybackState("disposal created state", created.GetState(), AudioPlaybackState.Created))
        {
            return;
        }

        NativePlaybackSnapshot beforeShutdown = new NativePlaybackSnapshot();
        if (!TryReadNativePlaybackSnapshot(KnownEvent, out beforeShutdown)
            || beforeShutdown.Instances != _playbackLoopBaselineInstances + 3
            || beforeShutdown.ActiveCount < 2 || beforeShutdown.Paused != 1)
        {
            FinishPlaybackWithFailure("disposal handles were not represented natively before shutdown: {" + beforeShutdown + "}");
            return;
        }

        LogPlayback(
            "DISPOSAL_SETUP handles=3 states=Playing,Paused,Created native={" + beforeShutdown + "}");

        if (!TryTriggerAccessorShutdownProbe())
        {
            FinishPlaybackWithFailure("diagnostic probe could not invoke the production accessor shutdown path");
            return;
        }

        _playbackDisposalPlaying = playing;
        _playbackDisposalPaused = paused;
        _playbackDisposalCreated = created;
        _playbackDisposalResource = freshResource;
        _playbackDisposalBeforeInstances = beforeShutdown.Instances;
        LogPlayback(
            "DISPOSAL_REQUESTED trigger=AssetAccessorService.Shutdown remainingHandles=3 nativeBefore={"
            + beforeShutdown + "}; awaiting native release");
        BeginNativeReleaseWait(
            PlaybackNativeReleaseWait.DisposalReleased,
            KnownEvent,
            _playbackLoopBaselineInstances);
    }

    private void ContinueAfterDisposal()
    {
        AudioPlaybackHandle playing = _playbackDisposalPlaying!;
        AudioPlaybackHandle paused = _playbackDisposalPaused!;
        AudioPlaybackHandle created = _playbackDisposalCreated!;
        AudioEventResource freshResource = _playbackDisposalResource!;
        NativePlaybackSnapshot afterShutdown = new NativePlaybackSnapshot();
        if (!TryReadNativePlaybackSnapshot(KnownEvent, out afterShutdown)
            || afterShutdown.Instances != _playbackLoopBaselineInstances)
        {
            FinishPlaybackWithFailure(
                "accessor disposal did not release all native playback instances: beforeInstances="
                + _playbackDisposalBeforeInstances + " after={" + afterShutdown + "}");
            return;
        }

        string playingAfter = ObserveReleasedOperation(delegate { playing.GetState(); });
        string pausedAfter = ObserveReleasedOperation(delegate { paused.GetState(); });
        string createdAfter = ObserveReleasedOperation(delegate { created.GetState(); });
        string releaseAfter = ObserveReleasedOperation(delegate { playing.Release(); });
        if (playingAfter != "ObjectDisposedException" || pausedAfter != "ObjectDisposedException"
            || createdAfter != "ObjectDisposedException" || releaseAfter != "ObjectDisposedException")
        {
            FinishPlaybackWithFailure(
                "disposed handles did not consistently raise ObjectDisposedException: playing=" + playingAfter
                + " paused=" + pausedAfter + " created=" + createdAfter + " release=" + releaseAfter);
            return;
        }

        AssetResult<AudioPlaybackHandle> afterDispose = AssetAccessorApi.CreatePlayback(freshResource);
        if (afterDispose.IsSuccess || afterDispose.FailureReason != AssetFailureReason.NotReady)
        {
            FinishPlaybackWithFailure(
                "CreatePlayback after accessor disposal was not NotReady: reason=" + afterDispose.FailureReason
                + " diagnostic=" + afterDispose.Diagnostic);
            return;
        }

        LogPlayback(
            "DISPOSAL_OBSERVED trigger=AssetAccessorService.Shutdown remainingHandles=3 nativeInstancesBefore="
            + _playbackDisposalBeforeInstances + " nativeInstancesAfter=" + afterShutdown.Instances
            + " playingState=" + playingAfter + " pausedState=" + pausedAfter + " createdState=" + createdAfter
            + " releasedHandleRelease=" + releaseAfter + " createAfterDispose=" + afterDispose.FailureReason);
        LogPlayback(
            "PASS order=one-shot-natural-completion->loop-pause-resume-stop-release->bank-loss-reload->disposal"
            + " handlesReleased=nativeInstancesRestored; one-shotPath=" + _playbackOneShotPath
            + " loopPath=" + KnownEvent);
        _playbackOwnedHandles.Clear();
        _playbackPhase = PlaybackSmokePhase.Finished;
    }

    private void BeginNativeReleaseWait(
        PlaybackNativeReleaseWait wait,
        string eventPath,
        int expectedInstances)
    {
        _playbackNativeReleaseWait = wait;
        _playbackNativeReleasePath = eventPath;
        _playbackNativeReleaseExpectedInstances = expectedInstances;
        _playbackPhase = PlaybackSmokePhase.WaitingForNativeRelease;
        _playbackPhaseFrames = 0;
    }

    private void ObserveNativeRelease()
    {
        NativePlaybackSnapshot snapshot = new NativePlaybackSnapshot();
        if (!TryReadNativePlaybackSnapshot(_playbackNativeReleasePath, out snapshot)
            || snapshot.Instances != _playbackNativeReleaseExpectedInstances)
        {
            if (_playbackPhaseFrames >= PlaybackReleaseTimeoutFrames)
            {
                FinishPlaybackWithFailure(
                    "native release for " + _playbackNativeReleaseWait + " did not settle within "
                    + PlaybackReleaseTimeoutFrames + " frames: expectedInstances="
                    + _playbackNativeReleaseExpectedInstances + " native={" + snapshot + "}");
            }

            return;
        }

        PlaybackNativeReleaseWait completedWait = _playbackNativeReleaseWait;
        _playbackNativeReleaseWait = PlaybackNativeReleaseWait.None;
        LogPlayback(
            "NATIVE_RELEASE_OBSERVED role=" + completedWait + " expectedInstances="
            + _playbackNativeReleaseExpectedInstances + " settledAfterFrames=" + _playbackPhaseFrames
            + " native={" + snapshot + "}");

        switch (completedWait)
        {
            case PlaybackNativeReleaseWait.OneShotReleased:
                ContinueAfterOneShotRelease();
                break;
            case PlaybackNativeReleaseWait.LoopAReleased:
                ContinueLoopAfterARelease();
                break;
            case PlaybackNativeReleaseWait.LoopBReleased:
                ContinueLoopAfterBRelease();
                break;
            case PlaybackNativeReleaseWait.PausedReleased:
                ContinueAfterPausedRelease();
                break;
            case PlaybackNativeReleaseWait.CreatedReleased:
                ContinueAfterCreatedRelease();
                break;
            case PlaybackNativeReleaseWait.FreshGenerationReleased:
                ContinueAfterFreshGenerationRelease();
                break;
            case PlaybackNativeReleaseWait.DisposalReleased:
                ContinueAfterDisposal();
                break;
        }
    }

    private void ContinueAfterOneShotRelease()
    {
        AudioPlaybackHandle handle = _playbackOneShotHandle!;
        LogPlayback(
            "RELEASE role=one-shot stateBefore=Completed result=Success value=True nativeInstancesAfter="
            + _playbackOneShotBaselineInstances);
        string stateAfterRelease = ObserveReleasedOperation(delegate { handle.GetState(); });
        string secondRelease = ObserveReleasedOperation(delegate { handle.Release(); });
        if (stateAfterRelease != "ObjectDisposedException" || secondRelease != "ObjectDisposedException")
        {
            FinishPlaybackWithFailure(
                "released one-shot misuse exception differed: state=" + stateAfterRelease
                + " secondRelease=" + secondRelease);
            return;
        }

        LogPlayback(
            "RELEASED_MISUSE role=one-shot state=" + stateAfterRelease + " secondRelease=" + secondRelease);
        LogPlayback("ONE_SHOT_PASS path=" + _playbackOneShotPath);
        _playbackOneShotHandle = null;
        BeginLoopingScenario();
    }

    private bool TryTriggerAccessorShutdownProbe()
    {
        Type? serviceType = typeof(AssetAccessorApi).Assembly.GetType(
            "Blasphemous.AssetAccessor.Internal.AssetAccessorService",
            false);
        if (serviceType == null)
        {
            return false;
        }

        MethodInfo? shutdown = serviceType.GetMethod(
            "Shutdown",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (shutdown == null)
        {
            return false;
        }

        shutdown.Invoke(null, null);
        return true;
    }

    private bool TryResolvePlaybackEvent(
        string identifier,
        string role,
        out AudioEventResource? resource)
    {
        resource = null;
        AssetResult<AudioEventResource> result = AssetAccessorApi.GetAudioEvent(identifier);
        if (!result.IsSuccess || result.Value == null)
        {
            FinishPlaybackWithFailure(
                "GetAudioEvent(" + role + ") failed: reason=" + result.FailureReason
                + " diagnostic=" + result.Diagnostic);
            return false;
        }

        resource = result.Value;
        return true;
    }

    private bool TryFindOneShotCandidate(out string path)
    {
        path = string.Empty;
        List<NativeEventProbe> events = ReadNativeEvents();
        int selectedLength = int.MaxValue;
        for (int index = 0; index < events.Count; index++)
        {
            NativeEventProbe candidate = events[index];
            if (candidate.IsSnapshot || !candidate.IsOneShot || candidate.InstanceCount != 0
                || candidate.LengthMs < OneShotMinimumLengthMs || candidate.LengthMs > OneShotMaximumLengthMs)
            {
                continue;
            }

            int occurrences = 0;
            for (int other = 0; other < events.Count; other++)
            {
                if (events[other].Path == candidate.Path)
                {
                    occurrences++;
                }
            }

            if (occurrences != 1)
            {
                continue;
            }

            if (candidate.LengthMs < selectedLength
                || (candidate.LengthMs == selectedLength
                    && string.CompareOrdinal(candidate.Path, path) < 0))
            {
                selectedLength = candidate.LengthMs;
                path = candidate.Path;
            }
        }

        return path.Length > 0;
    }

    private List<NativeEventProbe> ReadNativeEvents()
    {
        List<NativeEventProbe> events = new List<NativeEventProbe>();
        FMOD.Studio.System studioSystem = RuntimeManager.StudioSystem;
        if (!studioSystem.isValid())
        {
            return events;
        }

        FMOD.Studio.Bank[] banks;
        if (studioSystem.getBankList(out banks) != FMOD.RESULT.OK || banks == null)
        {
            return events;
        }

        for (int bankIndex = 0; bankIndex < banks.Length; bankIndex++)
        {
            FMOD.Studio.Bank bank = banks[bankIndex];
            if (bank.handle == IntPtr.Zero)
            {
                continue;
            }

            FMOD.Studio.EventDescription[] descriptions;
            if (bank.getEventList(out descriptions) != FMOD.RESULT.OK || descriptions == null)
            {
                continue;
            }

            for (int eventIndex = 0; eventIndex < descriptions.Length; eventIndex++)
            {
                FMOD.Studio.EventDescription description = descriptions[eventIndex];
                if (description.handle == IntPtr.Zero)
                {
                    continue;
                }

                NativeEventProbe probe;
                if (TryReadNativeEvent(description, out probe))
                {
                    events.Add(probe);
                }
            }
        }

        return events;
    }

    private static bool TryReadNativeEvent(string path, out NativeEventProbe probe)
    {
        probe = new NativeEventProbe();
        List<NativeEventProbe> matches = new List<NativeEventProbe>();
        FMOD.Studio.System studioSystem = RuntimeManager.StudioSystem;
        if (!studioSystem.isValid())
        {
            return false;
        }

        FMOD.Studio.Bank[] banks;
        if (studioSystem.getBankList(out banks) != FMOD.RESULT.OK || banks == null)
        {
            return false;
        }

        for (int bankIndex = 0; bankIndex < banks.Length; bankIndex++)
        {
            FMOD.Studio.Bank bank = banks[bankIndex];
            if (bank.handle == IntPtr.Zero)
            {
                continue;
            }

            FMOD.Studio.EventDescription[] descriptions;
            if (bank.getEventList(out descriptions) != FMOD.RESULT.OK || descriptions == null)
            {
                continue;
            }

            for (int eventIndex = 0; eventIndex < descriptions.Length; eventIndex++)
            {
                FMOD.Studio.EventDescription description = descriptions[eventIndex];
                if (description.handle == IntPtr.Zero)
                {
                    continue;
                }

                NativeEventProbe candidate;
                if (!TryReadNativeEvent(description, out candidate) || candidate.Path != path)
                {
                    continue;
                }

                matches.Add(candidate);
            }
        }

        if (matches.Count != 1)
        {
            return false;
        }

        probe = matches[0];
        return true;
    }

    private static bool TryReadNativeEvent(
        FMOD.Studio.EventDescription description,
        out NativeEventProbe probe)
    {
        probe = new NativeEventProbe();
        string path;
        if (description.getPath(out path) != FMOD.RESULT.OK
            || string.IsNullOrEmpty(path) || !path.StartsWith("event:/", StringComparison.Ordinal))
        {
            return false;
        }

        bool isSnapshot;
        bool isOneShot;
        int lengthMs;
        FMOD.Studio.EventInstance[] instances;
        if (description.isSnapshot(out isSnapshot) != FMOD.RESULT.OK
            || description.isOneshot(out isOneShot) != FMOD.RESULT.OK
            || description.getLength(out lengthMs) != FMOD.RESULT.OK
            || description.getInstanceList(out instances) != FMOD.RESULT.OK)
        {
            return false;
        }

        probe.Path = path;
        probe.IsSnapshot = isSnapshot;
        probe.IsOneShot = isOneShot;
        probe.LengthMs = lengthMs;
        probe.InstanceCount = instances == null ? 0 : instances.Length;
        return true;
    }

    private static bool TryReadNativePlaybackSnapshot(
        string path,
        out NativePlaybackSnapshot snapshot)
    {
        snapshot = new NativePlaybackSnapshot();
        FMOD.Studio.System studioSystem = RuntimeManager.StudioSystem;
        if (!studioSystem.isValid())
        {
            return false;
        }

        FMOD.Studio.Bank[] banks;
        if (studioSystem.getBankList(out banks) != FMOD.RESULT.OK || banks == null)
        {
            return false;
        }

        for (int bankIndex = 0; bankIndex < banks.Length; bankIndex++)
        {
            FMOD.Studio.Bank bank = banks[bankIndex];
            if (bank.handle == IntPtr.Zero)
            {
                continue;
            }

            FMOD.Studio.EventDescription[] descriptions;
            if (bank.getEventList(out descriptions) != FMOD.RESULT.OK || descriptions == null)
            {
                continue;
            }

            for (int eventIndex = 0; eventIndex < descriptions.Length; eventIndex++)
            {
                FMOD.Studio.EventDescription description = descriptions[eventIndex];
                string descriptionPath;
                if (description.handle == IntPtr.Zero
                    || description.getPath(out descriptionPath) != FMOD.RESULT.OK
                    || descriptionPath != path)
                {
                    continue;
                }

                FMOD.Studio.EventInstance[] instances;
                if (description.getInstanceList(out instances) != FMOD.RESULT.OK)
                {
                    return false;
                }

                NativePlaybackSnapshot result = new NativePlaybackSnapshot();
                if (instances != null)
                {
                    result.Instances = instances.Length;
                    for (int instanceIndex = 0; instanceIndex < instances.Length; instanceIndex++)
                    {
                        FMOD.Studio.EventInstance instance = instances[instanceIndex];
                        FMOD.Studio.PLAYBACK_STATE state;
                        bool paused;
                        if (!instance.hasHandle() || instance.getPlaybackState(out state) != FMOD.RESULT.OK
                            || instance.getPaused(out paused) != FMOD.RESULT.OK)
                        {
                            return false;
                        }

                        switch (state)
                        {
                            case FMOD.Studio.PLAYBACK_STATE.PLAYING:
                                result.Playing++;
                                break;
                            case FMOD.Studio.PLAYBACK_STATE.STARTING:
                                result.Starting++;
                                break;
                            case FMOD.Studio.PLAYBACK_STATE.SUSTAINING:
                                result.Sustaining++;
                                break;
                            case FMOD.Studio.PLAYBACK_STATE.STOPPING:
                                result.Stopping++;
                                break;
                            case FMOD.Studio.PLAYBACK_STATE.STOPPED:
                                result.Stopped++;
                                break;
                        }

                        if (paused)
                        {
                            result.Paused++;
                        }
                    }
                }

                snapshot = result;
                return true;
            }
        }

        return false;
    }

    private bool RequirePlaybackState(
        string step,
        AssetResult<AudioPlaybackState> result,
        AudioPlaybackState expected)
    {
        if (!result.IsSuccess || result.Value != expected)
        {
            FinishPlaybackWithFailure(
                step + " expected " + expected + " but got success=" + result.IsSuccess
                + " state=" + result.Value + " reason=" + result.FailureReason + " diagnostic=" + result.Diagnostic);
            return false;
        }

        return true;
    }

    private bool RequireInvalidState(string step, AssetResult<AudioPlaybackState> result)
    {
        if (result.IsSuccess || result.FailureReason != AssetFailureReason.InvalidState)
        {
            FinishPlaybackWithFailure(
                step + " expected InvalidState but got success=" + result.IsSuccess
                + " reason=" + result.FailureReason + " diagnostic=" + result.Diagnostic);
            return false;
        }

        return true;
    }

    private bool RequireBankUnavailable(string step, AssetResult<AudioPlaybackState> result)
    {
        if (result.IsSuccess || result.FailureReason != AssetFailureReason.Unavailable)
        {
            FinishPlaybackWithFailure(
                step + " expected Unavailable but got success=" + result.IsSuccess
                + " state=" + result.Value + " reason=" + result.FailureReason + " diagnostic=" + result.Diagnostic);
            return false;
        }

        return true;
    }

    private bool RequireReleaseSuccess(string step, AssetResult<bool> result)
    {
        if (!result.IsSuccess || !result.Value)
        {
            FinishPlaybackWithFailure(
                step + " expected Success(true) but got success=" + result.IsSuccess
                + " value=" + result.Value + " reason=" + result.FailureReason + " diagnostic=" + result.Diagnostic);
            return false;
        }

        return true;
    }

    private static string ObserveReleasedOperation(Action operation)
    {
        try
        {
            operation();
            return "NoException";
        }
        catch (Exception exception)
        {
            return exception.GetType().Name;
        }
    }

    private void ReleasePlaybackOwnedHandlesForCleanup()
    {
        for (int index = 0; index < _playbackOwnedHandles.Count; index++)
        {
            try
            {
                _playbackOwnedHandles[index].Release();
            }
            catch
            {
                // Cleanup is best effort and must not hide the verification outcome.
            }
        }
    }

    private void RestoreLifecycleBankAfterPlayback()
    {
        if (!_audioBankUnloaded)
        {
            return;
        }

        try
        {
            RuntimeManager.LoadBank(LifecycleBank, true);
            RuntimeManager.LoadBank(LifecycleBank, true);
        }
        catch
        {
            // Preserve the original verification failure.
        }
        finally
        {
            _audioBankUnloaded = false;
        }
    }

    private void FinishPlaybackWithFailure(string reason)
    {
        if (_playbackPhase == PlaybackSmokePhase.Finished)
        {
            return;
        }

        LogPlayback("FAIL reason=" + reason);
        ReleasePlaybackOwnedHandlesForCleanup();
        RestoreLifecycleBankAfterPlayback();
        _playbackPhase = PlaybackSmokePhase.Finished;
    }

    private void LogPlayback(string message)
    {
        ModLog.Info(PlaybackSmokePrefix + message, this);
    }
}
