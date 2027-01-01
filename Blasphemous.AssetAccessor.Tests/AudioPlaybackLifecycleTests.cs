using Blasphemous.AssetAccessor.Internal;
using System;
using System.Linq;
using System.Threading;
using Xunit;

namespace Blasphemous.AssetAccessor.Tests;

public sealed class AudioPlaybackLifecycleTests : IDisposable
{
    private const string EventPath = "event:/Music/MainTheme";
    private const string Identifier = "fmod-event:" + EventPath;

    private readonly FakeAssetRuntime _runtime = new FakeAssetRuntime();
    private readonly RecordingDiagnostics _diagnostics = new RecordingDiagnostics();

    public AudioPlaybackLifecycleTests()
    {
        AssetAccessorService.ResetForTests();
    }

    public void Dispose()
    {
        AssetAccessorService.ResetForTests();
    }

    [Fact]
    public void CreatePlaybackReturnsIndependentNonPlayingHandles()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(bank, EventPath, "event-main-theme", CreateMetadata());
        Initialize();
        AudioEventResource resource = AssetAccessorApi.GetAudioEvent(Identifier).Value;

        AssetResult<AudioPlaybackHandle> firstResult = AssetAccessorApi.CreatePlayback(resource);
        AssetResult<AudioPlaybackHandle> secondResult = AssetAccessorApi.CreatePlayback(resource);

        Assert.True(firstResult.IsSuccess, firstResult.Diagnostic);
        Assert.True(secondResult.IsSuccess, secondResult.Diagnostic);
        AudioPlaybackHandle first = firstResult.Value;
        AudioPlaybackHandle second = secondResult.Value;
        Assert.NotSame(first, second);
        Assert.Equal(2, _runtime.Playbacks.Length);
        Assert.False(_runtime.Playbacks[0].IsPlaying);
        Assert.False(_runtime.Playbacks[1].IsPlaying);
        Assert.Equal(0, _runtime.Playbacks[0].StartCalls);
        Assert.Equal(0, _runtime.Playbacks[1].StartCalls);
        Assert.Equal(AudioPlaybackState.Created, first.GetState().Value);
        Assert.Equal(AudioPlaybackState.Created, second.GetState().Value);

        AssetResult<AudioPlaybackState> firstStart = first.Start();
        AssetResult<AudioPlaybackState> secondStart = second.Start();

        Assert.True(firstStart.IsSuccess, firstStart.Diagnostic);
        Assert.Equal(AudioPlaybackState.Playing, firstStart.Value);
        Assert.True(secondStart.IsSuccess, secondStart.Diagnostic);
        Assert.Equal(AudioPlaybackState.Playing, secondStart.Value);
        Assert.True(_runtime.Playbacks[0].IsPlaying);
        Assert.True(_runtime.Playbacks[1].IsPlaying);

        AssetResult<AudioPlaybackState> pauseFirst = first.Pause();

        Assert.True(pauseFirst.IsSuccess, pauseFirst.Diagnostic);
        Assert.Equal(AudioPlaybackState.Paused, first.GetState().Value);
        Assert.Equal(AudioPlaybackState.Playing, second.GetState().Value);
        Assert.True(_runtime.Playbacks[0].IsPaused);
        Assert.False(_runtime.Playbacks[1].IsPaused);
        Assert.Equal(1, _runtime.Playbacks[0].PauseCalls);
        Assert.Equal(0, _runtime.Playbacks[1].PauseCalls);
    }

    [Fact]
    public void FailedStartReturnsTypedResultLeavesCreatedAndCanBeRetried()
    {
        AudioEventResource resource = CreateLiveEvent();
        AudioPlaybackHandle handle = CreatePlayback(resource);
        FakeAudioPlayback native = _runtime.Playbacks[0];
        native.ThrowOnStart = true;

        AssetResult<AudioPlaybackState> failed = handle.Start();

        AssertFailure(
            failed,
            AssetFailureReason.BackendFailure,
            "StartPlayback failed (BackendFailure)");
        Assert.Contains("Audio playback start failed with InvalidOperationException", failed.Diagnostic);
        Assert.Equal(AudioPlaybackState.Created, handle.GetState().Value);
        Assert.False(native.IsPlaying);
        Assert.Equal(1, native.StartCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.BackendFailure, record.Reason);
        Assert.False(record.IsMisuse);
        Assert.Contains("StartPlayback failed (BackendFailure)", record.Message);

        native.ThrowOnStart = false;
        AssetResult<AudioPlaybackState> retried = handle.Start();

        Assert.True(retried.IsSuccess, retried.Diagnostic);
        Assert.Equal(AudioPlaybackState.Playing, retried.Value);
        Assert.Equal(2, native.StartCalls);
        Assert.True(native.IsPlaying);
        Assert.Equal(AudioPlaybackState.Playing, handle.GetState().Value);
        Assert.True(handle.Release().IsSuccess);
    }

    [Fact]
    public void PauseResumeAndStopFollowExplicitLifecycleWithoutRestart()
    {
        AudioEventResource resource = CreateLiveEvent();
        AudioPlaybackHandle handle = CreatePlayback(resource);
        FakeAudioPlayback native = _runtime.Playbacks[0];

        AssertInvalidState(handle.Stop(), "StopPlayback");
        AssertInvalidState(handle.Pause(), "PausePlayback");
        AssertInvalidState(handle.Resume(), "ResumePlayback");
        Assert.Equal(0, native.StopCalls);
        Assert.Equal(0, native.PauseCalls);
        Assert.Equal(0, native.ResumeCalls);
        Assert.Equal(0, native.StatusCalls);

        Assert.True(handle.Start().IsSuccess);
        Assert.Equal(1, native.StartCalls);
        Assert.True(native.IsPlaying);

        AssetResult<AudioPlaybackState> paused = handle.Pause();
        Assert.True(paused.IsSuccess, paused.Diagnostic);
        Assert.Equal(AudioPlaybackState.Paused, paused.Value);
        Assert.True(native.IsPaused);
        Assert.Equal(1, native.PauseCalls);
        Assert.Equal(1, native.StatusCalls);
        Assert.Equal(AudioPlaybackState.Paused, handle.GetState().Value);
        Assert.Equal(1, native.StatusCalls);
        AssertInvalidState(handle.Pause(), "PausePlayback");
        AssertInvalidState(handle.Start(), "StartPlayback");
        Assert.Equal(1, native.PauseCalls);
        Assert.Equal(1, native.StartCalls);

        AssetResult<AudioPlaybackState> resumed = handle.Resume();
        Assert.True(resumed.IsSuccess, resumed.Diagnostic);
        Assert.Equal(AudioPlaybackState.Playing, resumed.Value);
        Assert.False(native.IsPaused);
        Assert.Equal(1, native.ResumeCalls);
        Assert.Equal(1, native.StatusCalls);
        AssertInvalidState(handle.Resume(), "ResumePlayback");
        Assert.Equal(1, native.ResumeCalls);

        AssetResult<AudioPlaybackState> stopped = handle.Stop();
        Assert.True(stopped.IsSuccess, stopped.Diagnostic);
        Assert.Equal(AudioPlaybackState.Stopped, stopped.Value);
        Assert.False(native.IsPlaying);
        Assert.Equal(1, native.StopCalls);
        Assert.Equal(2, native.StatusCalls);
        Assert.Equal(AudioPlaybackState.Stopped, handle.GetState().Value);
        Assert.Equal(2, native.StatusCalls);

        AssertInvalidState(handle.Start(), "StartPlayback");
        AssertInvalidState(handle.Stop(), "StopPlayback");
        AssertInvalidState(handle.Pause(), "PausePlayback");
        AssertInvalidState(handle.Resume(), "ResumePlayback");
        Assert.Equal(1, native.StartCalls);
        Assert.Equal(1, native.StopCalls);
        Assert.Equal(1, native.PauseCalls);
        Assert.Equal(1, native.ResumeCalls);
        Assert.Equal(
            new[] { "start", "status", "pause", "resume", "status", "stop" },
            native.Calls.ToArray());
        Assert.Equal(10, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record =>
        {
            Assert.Equal(AssetFailureReason.InvalidState, record.Reason);
            Assert.False(record.IsMisuse);
        });
    }

    [Fact]
    public void NaturalCompletionIsTerminalAndObservableUntilRelease()
    {
        AudioEventResource resource = CreateLiveEvent();
        AudioPlaybackHandle handle = CreatePlayback(resource);
        FakeAudioPlayback native = _runtime.Playbacks[0];
        Assert.True(handle.Start().IsSuccess);
        native.CompleteNaturally();

        AssetResult<AudioPlaybackState> observed = handle.GetState();

        Assert.True(observed.IsSuccess, observed.Diagnostic);
        Assert.Equal(AudioPlaybackState.Completed, observed.Value);
        Assert.Equal(1, native.StatusCalls);
        Assert.Equal(AudioPlaybackState.Completed, handle.GetState().Value);
        Assert.Equal(1, native.StatusCalls);

        AssertInvalidState(handle.Start(), "StartPlayback");
        AssertInvalidState(handle.Pause(), "PausePlayback");
        AssertInvalidState(handle.Resume(), "ResumePlayback");
        AssertInvalidState(handle.Stop(), "StopPlayback");
        Assert.Equal(1, native.StartCalls);
        Assert.Equal(0, native.PauseCalls);
        Assert.Equal(0, native.ResumeCalls);
        Assert.Equal(0, native.StopCalls);
        Assert.Equal(1, native.StatusCalls);
        Assert.Equal(4, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record =>
        {
            Assert.Equal(AssetFailureReason.InvalidState, record.Reason);
            Assert.False(record.IsMisuse);
        });

        AssetResult<bool> released = handle.Release();

        Assert.True(released.IsSuccess, released.Diagnostic);
        Assert.True(released.Value);
        Assert.Equal(0, native.StopCalls);
        Assert.Equal(1, native.ReleaseCalls);
        Assert.True(native.IsReleased);
    }

    [Fact]
    public void ReleaseStopsActivePlaybackBeforeNativeReleaseAcrossHandleStates()
    {
        AudioEventResource resource = CreateLiveEvent();
        AudioPlaybackHandle playing = CreatePlayback(resource);
        AudioPlaybackHandle paused = CreatePlayback(resource);
        AudioPlaybackHandle created = CreatePlayback(resource);
        FakeAudioPlayback playingNative = _runtime.Playbacks[0];
        FakeAudioPlayback pausedNative = _runtime.Playbacks[1];
        FakeAudioPlayback createdNative = _runtime.Playbacks[2];
        Assert.True(playing.Start().IsSuccess);
        Assert.True(paused.Start().IsSuccess);
        Assert.True(paused.Pause().IsSuccess);

        AssetResult<bool> playingRelease = playing.Release();

        Assert.True(playingRelease.IsSuccess, playingRelease.Diagnostic);
        Assert.True(playingRelease.Value);
        Assert.Equal(new[] { "start", "stop", "release" }, playingNative.Calls.ToArray());
        Assert.True(playingNative.IsReleased);
        Assert.Equal(AudioPlaybackState.Paused, paused.GetState().Value);
        Assert.Equal(AudioPlaybackState.Created, created.GetState().Value);
        Assert.True(pausedNative.IsPlaying);
        Assert.True(pausedNative.IsPaused);
        Assert.False(pausedNative.IsReleased);

        AssetResult<bool> pausedRelease = paused.Release();

        Assert.True(pausedRelease.IsSuccess, pausedRelease.Diagnostic);
        Assert.True(pausedRelease.Value);
        Assert.Equal(
            new[] { "start", "status", "pause", "stop", "release" },
            pausedNative.Calls.ToArray());
        Assert.True(pausedNative.IsReleased);
        Assert.Equal(AudioPlaybackState.Created, created.GetState().Value);
        Assert.Empty(createdNative.Calls);

        AssetResult<bool> createdRelease = created.Release();

        Assert.True(createdRelease.IsSuccess, createdRelease.Diagnostic);
        Assert.True(createdRelease.Value);
        Assert.Equal(new[] { "release" }, createdNative.Calls.ToArray());
        Assert.Equal(0, createdNative.StopCalls);
        Assert.True(createdNative.IsReleased);
        Assert.Empty(_diagnostics.Records);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReleaseStopFailureWhileBankCurrentDoesNotReleaseNativeAndCanBeRetried(
        bool pauseBeforeRelease)
    {
        AudioEventResource resource = CreateLiveEvent();
        AudioPlaybackHandle handle = CreatePlayback(resource);
        Assert.True(handle.Start().IsSuccess);
        if (pauseBeforeRelease)
        {
            Assert.True(handle.Pause().IsSuccess);
        }

        FakeAudioPlayback native = _runtime.Playbacks[0];
        native.ThrowOnStop = true;
        AudioPlaybackState expectedState = pauseBeforeRelease
            ? AudioPlaybackState.Paused
            : AudioPlaybackState.Playing;
        string[] callsBeforeRetry = pauseBeforeRelease
            ? new[] { "start", "status", "pause", "stop" }
            : new[] { "start", "stop" };
        _diagnostics.Clear();

        AssetResult<bool> failed = handle.Release();

        AssertFailure(failed, AssetFailureReason.BackendFailure, "ReleasePlayback failed (BackendFailure)");
        Assert.Contains(
            "Audio playback stop failed with InvalidOperationException: audio playback stop failed",
            failed.Diagnostic);
        Assert.DoesNotContain("Audio playback release failed", failed.Diagnostic);
        Assert.False(failed.Value);
        Assert.Equal(callsBeforeRetry, native.Calls.ToArray());
        Assert.Equal(1, native.StopCalls);
        Assert.Equal(0, native.ReleaseCalls);
        Assert.False(native.IsReleased);
        Assert.Equal(pauseBeforeRelease ? 1 : 0, native.PauseCalls);
        Assert.Equal(pauseBeforeRelease, native.IsPaused);
        Assert.True(native.IsPlaying);
        Assert.Equal(expectedState, handle.GetState().Value);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.BackendFailure, record.Reason);
        Assert.False(record.IsMisuse);
        Assert.Contains("Audio playback stop failed", record.Message);

        native.ThrowOnStop = false;
        AssetResult<bool> retried = handle.Release();

        string[] callsAfterRetry = pauseBeforeRelease
            ? new[] { "start", "status", "pause", "stop", "stop", "release" }
            : new[] { "start", "stop", "status", "stop", "release" };
        Assert.True(retried.IsSuccess, retried.Diagnostic);
        Assert.True(retried.Value);
        Assert.Equal(callsAfterRetry, native.Calls.ToArray());
        Assert.Equal(2, native.StopCalls);
        Assert.Equal(1, native.ReleaseCalls);
        Assert.True(native.IsReleased);
        Assert.False(native.IsPlaying);
        Assert.False(native.IsPaused);
        Assert.Single(_diagnostics.Records);
        AssertReleasedMisuse(() => handle.Release(), "ReleasePlayback");
        Assert.Equal(2, native.StopCalls);
        Assert.Equal(1, native.ReleaseCalls);
    }

    [Fact]
    public void ReleaseStopFailureWhenBankUnloadsDuringStopReturnsSuccessAndReleasesHandle()
    {
        AudioEventResource resource = CreateLiveEvent(out FakeAudioBank bank);
        AudioPlaybackHandle handle = CreatePlayback(resource);
        Assert.True(handle.Start().IsSuccess);
        FakeAudioPlayback native = _runtime.Playbacks[0];
        native.ThrowOnStop = true;
        native.OnNativeCall = call =>
        {
            if (call == "stop")
            {
                _runtime.RemoveAudioBank(bank);
            }
        };

        AssetResult<bool> released = handle.Release();

        Assert.True(released.IsSuccess, released.Diagnostic);
        Assert.True(released.Value);
        Assert.Equal(new[] { "start", "stop" }, native.Calls.ToArray());
        Assert.Equal(1, native.StopCalls);
        Assert.Equal(0, native.ReleaseCalls);
        Assert.False(native.IsReleased);
        Assert.Empty(_diagnostics.Records);
        AssertReleasedMisuse(() => handle.GetState(), "GetPlaybackState");
        AssertReleasedMisuse(() => handle.Release(), "ReleasePlayback");
        Assert.Equal(1, native.StopCalls);
        Assert.Equal(0, native.ReleaseCalls);
    }

    [Fact]
    public void FailedReleaseStopRemainsRetryableAfterBankUnloadsWithoutNativeAccess()
    {
        AudioEventResource resource = CreateLiveEvent(out FakeAudioBank bank);
        AudioPlaybackHandle handle = CreatePlayback(resource);
        Assert.True(handle.Start().IsSuccess);
        FakeAudioPlayback native = _runtime.Playbacks[0];
        native.ThrowOnStop = true;

        AssetResult<bool> failed = handle.Release();

        AssertFailure(failed, AssetFailureReason.BackendFailure, "ReleasePlayback failed (BackendFailure)");
        Assert.Equal(new[] { "start", "stop" }, native.Calls.ToArray());
        Assert.Equal(0, native.ReleaseCalls);
        Assert.False(native.IsReleased);
        DiagnosticRecord firstRecord = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.BackendFailure, firstRecord.Reason);

        _runtime.RemoveAudioBank(bank);
        native.ThrowOnStop = false;
        AssetResult<bool> released = handle.Release();

        Assert.True(released.IsSuccess, released.Diagnostic);
        Assert.True(released.Value);
        Assert.Equal(new[] { "start", "stop" }, native.Calls.ToArray());
        Assert.Equal(0, native.ReleaseCalls);
        Assert.False(native.IsReleased);
        Assert.Single(_diagnostics.Records);
        AssertReleasedMisuse(() => handle.Release(), "ReleasePlayback");
        Assert.Equal(0, native.ReleaseCalls);
    }

    [Fact]
    public void DisposalWithStopFailureStillReleasesHandleWithoutCallingNativeRelease()
    {
        AudioEventResource resource = CreateLiveEvent();
        AudioPlaybackHandle handle = CreatePlayback(resource);
        Assert.True(handle.Start().IsSuccess);
        FakeAudioPlayback native = _runtime.Playbacks[0];
        native.ThrowOnStop = true;
        _diagnostics.Clear();

        AssetAccessorService.Shutdown();

        Assert.Equal(new[] { "start", "stop" }, native.Calls.ToArray());
        Assert.Equal(1, native.StopCalls);
        Assert.Equal(0, native.ReleaseCalls);
        Assert.False(native.IsReleased);
        Assert.True(native.IsPlaying);
        Assert.Empty(_diagnostics.Records);
        AssertReleasedMisuse(() => handle.GetState(), "GetPlaybackState");
        AssertReleasedMisuse(() => handle.Release(), "ReleasePlayback");
        Assert.Equal(1, native.StopCalls);
        Assert.Equal(0, native.ReleaseCalls);
    }

    [Fact]
    public void ReleasedHandleOperationsIncludingSecondReleaseRaiseMisuseAndLog()
    {
        AudioEventResource resource = CreateLiveEvent();
        AudioPlaybackHandle handle = CreatePlayback(resource);
        AudioPlaybackHandle other = CreatePlayback(resource);
        FakeAudioPlayback native = _runtime.Playbacks[0];
        FakeAudioPlayback otherNative = _runtime.Playbacks[1];
        Assert.True(handle.Release().IsSuccess);
        Assert.Equal(1, native.ReleaseCalls);
        _diagnostics.Clear();

        AssertReleasedMisuse(() => handle.Start(), "StartPlayback");
        AssertReleasedMisuse(() => handle.Stop(), "StopPlayback");
        AssertReleasedMisuse(() => handle.Pause(), "PausePlayback");
        AssertReleasedMisuse(() => handle.Resume(), "ResumePlayback");
        AssertReleasedMisuse(() => handle.GetState(), "GetPlaybackState");
        AssertReleasedMisuse(() => handle.Release(), "ReleasePlayback");

        Assert.Equal(new[] { "release" }, native.Calls.ToArray());
        Assert.Equal(1, native.ReleaseCalls);
        Assert.Empty(otherNative.Calls);
        Assert.Equal(6, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record =>
        {
            Assert.True(record.IsMisuse);
            Assert.Equal(AssetFailureReason.None, record.Reason);
            Assert.Contains("requires an audio playback handle that has not been released.", record.Message);
        });
        Assert.True(other.Start().IsSuccess);
        Assert.True(otherNative.IsPlaying);
        Assert.True(other.Release().IsSuccess);
    }

    [Fact]
    public void BankUnloadAndReloadMakeExistingHandlesUnavailableWithoutNativeAccess()
    {
        FakeAudioBank original = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(original, EventPath, "event-theme", CreateMetadata());
        Initialize();
        AudioEventResource resource = AssetAccessorApi.GetAudioEvent(Identifier).Value;
        AudioPlaybackHandle active = CreatePlayback(resource);
        AudioPlaybackHandle paused = CreatePlayback(resource);
        AudioPlaybackHandle created = CreatePlayback(resource);
        Assert.True(active.Start().IsSuccess);
        Assert.True(paused.Start().IsSuccess);
        Assert.True(paused.Pause().IsSuccess);
        FakeAudioPlayback activeNative = _runtime.Playbacks[0];
        FakeAudioPlayback pausedNative = _runtime.Playbacks[1];
        FakeAudioPlayback createdNative = _runtime.Playbacks[2];
        string[] activeCalls = new[] { "start" };
        string[] pausedCalls = new[] { "start", "status", "pause" };
        string[] createdCalls = Array.Empty<string>();
        Assert.Equal(activeCalls, activeNative.Calls.ToArray());
        Assert.Equal(pausedCalls, pausedNative.Calls.ToArray());
        _diagnostics.Clear();
        _runtime.RemoveAudioBank(original);

        AssetResult<AudioPlaybackHandle> staleCreate = AssetAccessorApi.CreatePlayback(resource);

        AssertFailure(staleCreate, AssetFailureReason.Unavailable, "CreatePlayback failed (Unavailable)");
        Assert.Contains("belongs to a bank generation that is no longer loaded", staleCreate.Diagnostic);
        Assert.Null(staleCreate.Value);
        Assert.Equal(3, _runtime.CreateAudioPlaybackCalls);
        AssertFailure(active.GetState(), AssetFailureReason.Unavailable, "GetPlaybackState failed (Unavailable)");
        AssertFailure(active.Stop(), AssetFailureReason.Unavailable, "StopPlayback failed (Unavailable)");
        AssertFailure(active.Pause(), AssetFailureReason.Unavailable, "PausePlayback failed (Unavailable)");
        AssertFailure(active.Resume(), AssetFailureReason.Unavailable, "ResumePlayback failed (Unavailable)");
        AssertFailure(active.Start(), AssetFailureReason.Unavailable, "StartPlayback failed (Unavailable)");
        AssertFailure(paused.GetState(), AssetFailureReason.Unavailable, "GetPlaybackState failed (Unavailable)");
        AssertFailure(paused.Resume(), AssetFailureReason.Unavailable, "ResumePlayback failed (Unavailable)");
        AssertFailure(created.GetState(), AssetFailureReason.Unavailable, "GetPlaybackState failed (Unavailable)");
        AssertFailure(created.Start(), AssetFailureReason.Unavailable, "StartPlayback failed (Unavailable)");
        Assert.Equal(activeCalls, activeNative.Calls.ToArray());
        Assert.Equal(pausedCalls, pausedNative.Calls.ToArray());
        Assert.Equal(createdCalls, createdNative.Calls.ToArray());
        Assert.Equal(10, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record =>
        {
            Assert.Equal(AssetFailureReason.Unavailable, record.Reason);
            Assert.False(record.IsMisuse);
        });

        AssetResult<bool> releasedWhileUnloaded = active.Release();

        Assert.True(releasedWhileUnloaded.IsSuccess, releasedWhileUnloaded.Diagnostic);
        Assert.True(releasedWhileUnloaded.Value);
        Assert.Equal(activeCalls, activeNative.Calls.ToArray());
        Assert.False(activeNative.IsReleased);

        FakeAudioBank reloaded = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(reloaded, EventPath, "event-theme", CreateMetadata());
        _diagnostics.Clear();

        AssetResult<AudioPlaybackHandle> staleCreateAfterReload = AssetAccessorApi.CreatePlayback(resource);

        AssertFailure(
            staleCreateAfterReload,
            AssetFailureReason.Unavailable,
            "CreatePlayback failed (Unavailable)");
        Assert.Equal(3, _runtime.CreateAudioPlaybackCalls);
        AssertFailure(paused.GetState(), AssetFailureReason.Unavailable, "GetPlaybackState failed (Unavailable)");
        AssertFailure(paused.Resume(), AssetFailureReason.Unavailable, "ResumePlayback failed (Unavailable)");
        AssertFailure(created.Start(), AssetFailureReason.Unavailable, "StartPlayback failed (Unavailable)");
        AssertFailure(created.GetState(), AssetFailureReason.Unavailable, "GetPlaybackState failed (Unavailable)");
        Assert.Equal(activeCalls, activeNative.Calls.ToArray());
        Assert.Equal(pausedCalls, pausedNative.Calls.ToArray());
        Assert.Equal(createdCalls, createdNative.Calls.ToArray());
        Assert.Equal(5, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record =>
        {
            Assert.Equal(AssetFailureReason.Unavailable, record.Reason);
            Assert.False(record.IsMisuse);
        });

        AssetResult<bool> pausedRelease = paused.Release();
        AssetResult<bool> createdRelease = created.Release();

        Assert.True(pausedRelease.IsSuccess, pausedRelease.Diagnostic);
        Assert.True(pausedRelease.Value);
        Assert.True(createdRelease.IsSuccess, createdRelease.Diagnostic);
        Assert.True(createdRelease.Value);
        Assert.Equal(pausedCalls, pausedNative.Calls.ToArray());
        Assert.Equal(createdCalls, createdNative.Calls.ToArray());
        Assert.False(pausedNative.IsReleased);
        Assert.False(createdNative.IsReleased);
        AssertReleasedMisuse(() => active.GetState(), "GetPlaybackState");
        AssertReleasedMisuse(() => paused.GetState(), "GetPlaybackState");
        AssertReleasedMisuse(() => created.Start(), "StartPlayback");

        AudioEventResource fresh = AssetAccessorApi.GetAudioEvent(Identifier).Value;
        Assert.True(fresh.GetMetadata().IsSuccess);
        AudioPlaybackHandle freshHandle = CreatePlayback(fresh);
        Assert.Equal(4, _runtime.Playbacks.Length);
        FakeAudioPlayback freshNative = _runtime.Playbacks[3];
        AssetResult<AudioPlaybackState> freshStart = freshHandle.Start();

        Assert.True(freshStart.IsSuccess, freshStart.Diagnostic);
        Assert.Equal(AudioPlaybackState.Playing, freshStart.Value);
        Assert.Equal(AudioPlaybackState.Playing, freshHandle.GetState().Value);
        Assert.Equal(new[] { "start", "status" }, freshNative.Calls.ToArray());
        Assert.True(freshHandle.Release().IsSuccess);
        Assert.Equal(new[] { "start", "status", "stop", "release" }, freshNative.Calls.ToArray());
        Assert.False(activeNative.IsReleased);
        Assert.False(pausedNative.IsReleased);
        Assert.False(createdNative.IsReleased);
    }

    [Fact]
    public void ResourceFromPreviousAccessorLifetimeCannotCreatePlayback()
    {
        AudioEventResource resource = CreateLiveEvent();
        AudioPlaybackHandle oldHandle = CreatePlayback(resource);
        Assert.True(oldHandle.Release().IsSuccess);
        AssetAccessorService.Shutdown();
        Initialize();
        _diagnostics.Clear();

        AssetResult<AudioPlaybackHandle> stale = AssetAccessorApi.CreatePlayback(resource);

        AssertFailure(stale, AssetFailureReason.Unavailable, "CreatePlayback failed (Unavailable)");
        Assert.Contains("belongs to a previous accessor lifetime", stale.Diagnostic);
        Assert.Null(stale.Value);
        Assert.Equal(1, _runtime.CreateAudioPlaybackCalls);
        AssertReleasedMisuse(() => oldHandle.GetState(), "GetPlaybackState");

        AudioEventResource fresh = AssetAccessorApi.GetAudioEvent(Identifier).Value;
        AudioPlaybackHandle freshHandle = CreatePlayback(fresh);

        Assert.True(freshHandle.Start().IsSuccess);
        Assert.Equal(2, _runtime.Playbacks.Length);
        Assert.Equal(2, _runtime.CreateAudioPlaybackCalls);
    }

    [Fact]
    public void AccessorDisposalReleasesAllRemainingHandlesAndLaterHandleUseIsMisuse()
    {
        AudioEventResource resource = CreateLiveEvent();
        AudioPlaybackHandle created = CreatePlayback(resource);
        AudioPlaybackHandle playing = CreatePlayback(resource);
        AudioPlaybackHandle paused = CreatePlayback(resource);
        AudioPlaybackHandle alreadyReleased = CreatePlayback(resource);
        Assert.True(playing.Start().IsSuccess);
        Assert.True(paused.Start().IsSuccess);
        Assert.True(paused.Pause().IsSuccess);
        Assert.True(alreadyReleased.Release().IsSuccess);
        FakeAudioPlayback createdNative = _runtime.Playbacks[0];
        FakeAudioPlayback playingNative = _runtime.Playbacks[1];
        FakeAudioPlayback pausedNative = _runtime.Playbacks[2];
        FakeAudioPlayback releasedNative = _runtime.Playbacks[3];
        int createCallsBeforeDisposal = _runtime.CreateAudioPlaybackCalls;
        _diagnostics.Clear();

        AssetAccessorService.Shutdown();

        Assert.True(createdNative.IsReleased);
        Assert.Equal(new[] { "release" }, createdNative.Calls.ToArray());
        Assert.True(playingNative.IsReleased);
        Assert.Equal(new[] { "start", "stop", "release" }, playingNative.Calls.ToArray());
        Assert.True(pausedNative.IsReleased);
        Assert.Equal(
            new[] { "start", "status", "pause", "stop", "release" },
            pausedNative.Calls.ToArray());
        Assert.Equal(1, releasedNative.ReleaseCalls);
        Assert.Equal(new[] { "release" }, releasedNative.Calls.ToArray());
        Assert.Empty(_diagnostics.Records);

        AssertReleasedMisuse(() => created.Start(), "StartPlayback");
        AssertReleasedMisuse(() => playing.Pause(), "PausePlayback");
        AssertReleasedMisuse(() => paused.Resume(), "ResumePlayback");
        AssertReleasedMisuse(() => alreadyReleased.Release(), "ReleasePlayback");

        Assert.Equal(4, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record => Assert.True(record.IsMisuse));
        AssetResult<AudioPlaybackHandle> afterDisposal = AssetAccessorApi.CreatePlayback(resource);
        AssertFailure(afterDisposal, AssetFailureReason.NotReady, "CreatePlayback failed (NotReady)");
        Assert.Equal(createCallsBeforeDisposal, _runtime.CreateAudioPlaybackCalls);
    }

    [Fact]
    public void DisposalAfterBankUnloadReleasesHandlesWithoutTouchingStaleNativeState()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(bank, EventPath, "event-theme", CreateMetadata());
        Initialize();
        AudioEventResource resource = AssetAccessorApi.GetAudioEvent(Identifier).Value;
        AudioPlaybackHandle handle = CreatePlayback(resource);
        Assert.True(handle.Start().IsSuccess);
        FakeAudioPlayback native = _runtime.Playbacks[0];
        string[] calls = new[] { "start" };
        _runtime.RemoveAudioBank(bank);

        AssetAccessorService.Shutdown();

        Assert.Equal(calls, native.Calls.ToArray());
        Assert.Equal(0, native.StopCalls);
        Assert.Equal(0, native.ReleaseCalls);
        Assert.False(native.IsReleased);
        AssertReleasedMisuse(() => handle.GetState(), "GetPlaybackState");
        AssertReleasedMisuse(() => handle.Release(), "ReleasePlayback");
    }

    [Fact]
    public void CreationBackendFailuresReturnTypedResultsWithoutCreatingHandles()
    {
        AudioEventResource resource = CreateLiveEvent();
        _runtime.ThrowOnAudioBankGenerationCheck = true;

        AssetResult<AudioPlaybackHandle> checkFailure = AssetAccessorApi.CreatePlayback(resource);

        AssertFailure(checkFailure, AssetFailureReason.BackendFailure, "CreatePlayback failed (BackendFailure)");
        Assert.Contains(
            "Audio bank generation check failed with InvalidOperationException",
            checkFailure.Diagnostic);
        Assert.Null(checkFailure.Value);
        Assert.Equal(0, _runtime.CreateAudioPlaybackCalls);
        Assert.Empty(_runtime.Playbacks);
        _runtime.ThrowOnAudioBankGenerationCheck = false;
        _runtime.ThrowOnCreateAudioPlayback = true;

        AssetResult<AudioPlaybackHandle> createFailure = AssetAccessorApi.CreatePlayback(resource);

        AssertFailure(createFailure, AssetFailureReason.BackendFailure, "CreatePlayback failed (BackendFailure)");
        Assert.Contains(
            "Audio playback creation failed with InvalidOperationException",
            createFailure.Diagnostic);
        Assert.Null(createFailure.Value);
        Assert.Equal(1, _runtime.CreateAudioPlaybackCalls);
        Assert.Empty(_runtime.Playbacks);
        _runtime.ThrowOnCreateAudioPlayback = false;
        _runtime.ReturnNullOnCreateAudioPlayback = true;

        AssetResult<AudioPlaybackHandle> nullFailure = AssetAccessorApi.CreatePlayback(resource);

        AssertFailure(nullFailure, AssetFailureReason.BackendFailure, "CreatePlayback failed (BackendFailure)");
        Assert.Contains("Audio playback creation returned no runtime playback.", nullFailure.Diagnostic);
        Assert.Null(nullFailure.Value);
        Assert.Equal(2, _runtime.CreateAudioPlaybackCalls);
        Assert.Empty(_runtime.Playbacks);
        _runtime.ReturnNullOnCreateAudioPlayback = false;

        AssetResult<AudioPlaybackHandle> recovered = AssetAccessorApi.CreatePlayback(resource);

        Assert.True(recovered.IsSuccess, recovered.Diagnostic);
        Assert.Equal(3, _runtime.CreateAudioPlaybackCalls);
        Assert.Single(_runtime.Playbacks);
        Assert.Equal(AudioPlaybackState.Created, recovered.Value.GetState().Value);
        Assert.Equal(3, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record =>
        {
            Assert.Equal(AssetFailureReason.BackendFailure, record.Reason);
            Assert.False(record.IsMisuse);
        });
    }

    [Fact]
    public void ControlBackendFailuresReturnTypedResultsAndAllowValidRetries()
    {
        AudioEventResource resource = CreateLiveEvent();
        AudioPlaybackHandle handle = CreatePlayback(resource);
        FakeAudioPlayback native = _runtime.Playbacks[0];

        native.ThrowOnStart = true;
        AssetResult<AudioPlaybackState> failedStart = handle.Start();
        AssertFailure(failedStart, AssetFailureReason.BackendFailure, "StartPlayback failed (BackendFailure)");
        Assert.Contains("Audio playback start failed with InvalidOperationException", failedStart.Diagnostic);
        Assert.Equal(AudioPlaybackState.Created, handle.GetState().Value);
        Assert.False(native.IsPlaying);
        native.ThrowOnStart = false;
        AssetResult<AudioPlaybackState> started = handle.Start();
        Assert.True(started.IsSuccess, started.Diagnostic);
        Assert.Equal(AudioPlaybackState.Playing, started.Value);

        native.ThrowOnPause = true;
        AssetResult<AudioPlaybackState> failedPause = handle.Pause();
        AssertFailure(failedPause, AssetFailureReason.BackendFailure, "PausePlayback failed (BackendFailure)");
        Assert.Contains("Audio playback pause failed with InvalidOperationException", failedPause.Diagnostic);
        Assert.Equal(AudioPlaybackState.Playing, handle.GetState().Value);
        Assert.False(native.IsPaused);
        native.ThrowOnPause = false;
        AssetResult<AudioPlaybackState> paused = handle.Pause();
        Assert.True(paused.IsSuccess, paused.Diagnostic);
        Assert.Equal(AudioPlaybackState.Paused, paused.Value);

        native.ThrowOnResume = true;
        AssetResult<AudioPlaybackState> failedResume = handle.Resume();
        AssertFailure(failedResume, AssetFailureReason.BackendFailure, "ResumePlayback failed (BackendFailure)");
        Assert.Contains("Audio playback resume failed with InvalidOperationException", failedResume.Diagnostic);
        Assert.Equal(AudioPlaybackState.Paused, handle.GetState().Value);
        Assert.True(native.IsPaused);
        native.ThrowOnResume = false;
        AssetResult<AudioPlaybackState> resumed = handle.Resume();
        Assert.True(resumed.IsSuccess, resumed.Diagnostic);
        Assert.Equal(AudioPlaybackState.Playing, resumed.Value);

        native.ThrowOnStatus = true;
        AssetResult<AudioPlaybackState> failedState = handle.GetState();
        AssertFailure(
            failedState,
            AssetFailureReason.BackendFailure,
            "GetPlaybackState failed (BackendFailure)");
        Assert.Contains(
            "Audio playback state query failed with InvalidOperationException",
            failedState.Diagnostic);
        native.ThrowOnStatus = false;
        Assert.Equal(AudioPlaybackState.Playing, handle.GetState().Value);

        native.ThrowOnStop = true;
        AssetResult<AudioPlaybackState> failedStop = handle.Stop();
        AssertFailure(failedStop, AssetFailureReason.BackendFailure, "StopPlayback failed (BackendFailure)");
        Assert.Contains("Audio playback stop failed with InvalidOperationException", failedStop.Diagnostic);
        Assert.Equal(AudioPlaybackState.Playing, handle.GetState().Value);
        Assert.True(native.IsPlaying);
        native.ThrowOnStop = false;
        AssetResult<AudioPlaybackState> stopped = handle.Stop();
        Assert.True(stopped.IsSuccess, stopped.Diagnostic);
        Assert.Equal(AudioPlaybackState.Stopped, stopped.Value);

        AssetResult<AudioPlaybackState> restart = handle.Start();
        AssertInvalidState(restart, "StartPlayback");
        Assert.Equal(2, native.StartCalls);
        Assert.Equal(2, native.PauseCalls);
        Assert.Equal(2, native.ResumeCalls);
        Assert.Equal(2, native.StopCalls);
        Assert.Equal(8, native.StatusCalls);
        AssetResult<bool> released = handle.Release();
        Assert.True(released.IsSuccess, released.Diagnostic);
        Assert.True(released.Value);
        Assert.Equal(1, native.ReleaseCalls);
        Assert.Equal(
            new[]
            {
                AssetFailureReason.BackendFailure,
                AssetFailureReason.BackendFailure,
                AssetFailureReason.BackendFailure,
                AssetFailureReason.BackendFailure,
                AssetFailureReason.BackendFailure,
                AssetFailureReason.InvalidState,
            },
            _diagnostics.Records.Select(record => record.Reason).ToArray());
        Assert.All(_diagnostics.Records, record => Assert.False(record.IsMisuse));
    }

    [Fact]
    public void CreationBackendFailureAfterBankLossMapsToUnavailable()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(bank, EventPath, "event-theme", CreateMetadata());
        Initialize();
        AudioEventResource resource = AssetAccessorApi.GetAudioEvent(Identifier).Value;
        _runtime.ThrowOnCreateAudioPlayback = true;
        _runtime.OnCreateAudioPlayback = () => _runtime.RemoveAudioBank(bank);

        AssetResult<AudioPlaybackHandle> result = AssetAccessorApi.CreatePlayback(resource);

        AssertFailure(result, AssetFailureReason.Unavailable, "CreatePlayback failed (Unavailable)");
        Assert.Contains("belongs to a bank generation that is no longer loaded", result.Diagnostic);
        Assert.Null(result.Value);
        Assert.Equal(1, _runtime.CreateAudioPlaybackCalls);
        Assert.Empty(_runtime.Playbacks);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.Unavailable, record.Reason);
        Assert.False(record.IsMisuse);
    }

    [Fact]
    public void StartBackendFailureAfterBankLossMapsToUnavailableAndKeepsAttemptUnused()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(bank, EventPath, "event-theme", CreateMetadata());
        Initialize();
        AudioEventResource resource = AssetAccessorApi.GetAudioEvent(Identifier).Value;
        AudioPlaybackHandle handle = CreatePlayback(resource);
        FakeAudioPlayback native = _runtime.Playbacks[0];
        native.ThrowOnStart = true;
        native.OnNativeCall = call =>
        {
            if (call == "start")
            {
                _runtime.RemoveAudioBank(bank);
            }
        };

        AssetResult<AudioPlaybackState> start = handle.Start();

        AssertFailure(start, AssetFailureReason.Unavailable, "StartPlayback failed (Unavailable)");
        Assert.Contains("belongs to a bank generation that is no longer loaded", start.Diagnostic);
        Assert.Equal(1, native.StartCalls);
        Assert.False(native.IsPlaying);
        AssertFailure(
            handle.GetState(),
            AssetFailureReason.Unavailable,
            "GetPlaybackState failed (Unavailable)");
        Assert.Equal(1, native.StartCalls);
        AssetResult<bool> released = handle.Release();
        Assert.True(released.IsSuccess, released.Diagnostic);
        Assert.True(released.Value);
        Assert.Equal(new[] { "start" }, native.Calls.ToArray());
        Assert.False(native.IsReleased);
        Assert.Equal(2, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record =>
        {
            Assert.Equal(AssetFailureReason.Unavailable, record.Reason);
            Assert.False(record.IsMisuse);
        });
    }

    [Fact]
    public void StateQueryBackendFailureAfterBankLossMapsToUnavailableWithoutReleasing()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(bank, EventPath, "event-theme", CreateMetadata());
        Initialize();
        AudioEventResource resource = AssetAccessorApi.GetAudioEvent(Identifier).Value;
        AudioPlaybackHandle handle = CreatePlayback(resource);
        Assert.True(handle.Start().IsSuccess);
        FakeAudioPlayback native = _runtime.Playbacks[0];
        native.ThrowOnStatus = true;
        native.OnNativeCall = call =>
        {
            if (call == "status")
            {
                _runtime.RemoveAudioBank(bank);
            }
        };

        AssetResult<AudioPlaybackState> state = handle.GetState();

        AssertFailure(state, AssetFailureReason.Unavailable, "GetPlaybackState failed (Unavailable)");
        Assert.Equal(new[] { "start", "status" }, native.Calls.ToArray());
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.Unavailable, record.Reason);
        Assert.False(record.IsMisuse);
        AssetResult<bool> released = handle.Release();
        Assert.True(released.IsSuccess, released.Diagnostic);
        Assert.True(released.Value);
        Assert.Equal(new[] { "start", "status" }, native.Calls.ToArray());
        Assert.Equal(0, native.ReleaseCalls);
        Assert.False(native.IsReleased);
    }

    [Fact]
    public void ReleaseBackendFailureAfterBankLossReturnsSuccessAndReleasesHandle()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(bank, EventPath, "event-theme", CreateMetadata());
        Initialize();
        AudioEventResource resource = AssetAccessorApi.GetAudioEvent(Identifier).Value;
        AudioPlaybackHandle handle = CreatePlayback(resource);
        Assert.True(handle.Start().IsSuccess);
        FakeAudioPlayback native = _runtime.Playbacks[0];
        native.ThrowOnRelease = true;
        native.OnNativeCall = call =>
        {
            if (call == "release")
            {
                _runtime.RemoveAudioBank(bank);
            }
        };

        AssetResult<bool> released = handle.Release();

        Assert.True(released.IsSuccess, released.Diagnostic);
        Assert.True(released.Value);
        Assert.Equal(new[] { "start", "stop", "release" }, native.Calls.ToArray());
        Assert.False(native.IsReleased);
        Assert.Empty(_diagnostics.Records);
        AssertReleasedMisuse(() => handle.GetState(), "GetPlaybackState");
    }

    [Fact]
    public void ReleaseBackendFailureWithLiveBankReturnsResultAndStillReleasesHandle()
    {
        AudioEventResource resource = CreateLiveEvent();
        AudioPlaybackHandle handle = CreatePlayback(resource);
        Assert.True(handle.Start().IsSuccess);
        FakeAudioPlayback native = _runtime.Playbacks[0];
        native.ThrowOnRelease = true;

        AssetResult<bool> released = handle.Release();

        AssertFailure(released, AssetFailureReason.BackendFailure, "ReleasePlayback failed (BackendFailure)");
        Assert.Contains(
            "Audio playback release failed with InvalidOperationException",
            released.Diagnostic);
        Assert.False(released.Value);
        Assert.Equal(new[] { "start", "stop", "release" }, native.Calls.ToArray());
        Assert.False(native.IsPlaying);
        Assert.Equal(1, native.ReleaseCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.BackendFailure, record.Reason);
        Assert.False(record.IsMisuse);
        AssertReleasedMisuse(() => handle.Release(), "ReleasePlayback");
        AssertReleasedMisuse(() => handle.GetState(), "GetPlaybackState");
        Assert.Equal(1, native.ReleaseCalls);
    }

    [Fact]
    public void WrongThreadCreationAndHandleOperationsNeverTouchNativePlayback()
    {
        AudioEventResource resource = CreateLiveEvent();
        AudioPlaybackHandle handle = CreatePlayback(resource);
        Assert.True(handle.Start().IsSuccess);
        FakeAudioPlayback native = _runtime.Playbacks[0];
        int generationChecksBefore = _runtime.AudioBankGenerationCheckCalls;
        int createCallsBefore = _runtime.CreateAudioPlaybackCalls;
        string[] callsBefore = new[] { "start" };
        AssetResult<AudioPlaybackHandle>? threadCreate = null;
        AssetResult<AudioPlaybackState>? threadStart = null;
        AssetResult<AudioPlaybackState>? threadStop = null;
        AssetResult<AudioPlaybackState>? threadPause = null;
        AssetResult<AudioPlaybackState>? threadResume = null;
        AssetResult<AudioPlaybackState>? threadState = null;
        AssetResult<bool>? threadRelease = null;
        Exception? unexpected = null;

        Thread worker = new Thread(() =>
        {
            try
            {
                threadCreate = AssetAccessorApi.CreatePlayback(resource);
                threadStart = handle.Start();
                threadStop = handle.Stop();
                threadPause = handle.Pause();
                threadResume = handle.Resume();
                threadState = handle.GetState();
                threadRelease = handle.Release();
            }
            catch (Exception exception)
            {
                unexpected = exception;
            }
        });
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));

        Assert.Null(unexpected);
        AssertWrongThread(threadCreate);
        AssertWrongThread(threadStart);
        AssertWrongThread(threadStop);
        AssertWrongThread(threadPause);
        AssertWrongThread(threadResume);
        AssertWrongThread(threadState);
        AssertWrongThread(threadRelease);
        Assert.Equal(generationChecksBefore, _runtime.AudioBankGenerationCheckCalls);
        Assert.Equal(createCallsBefore, _runtime.CreateAudioPlaybackCalls);
        Assert.Equal(callsBefore, native.Calls.ToArray());
        Assert.Equal(AudioPlaybackState.Playing, handle.GetState().Value);
        Assert.Equal(7, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record =>
        {
            Assert.Equal(AssetFailureReason.WrongThread, record.Reason);
            Assert.False(record.IsMisuse);
        });
    }

    [Fact]
    public void CreatePlaybackWithNullResourceThrowsAndLogsMisuse()
    {
        CreateLiveEvent();
        int generationChecksBefore = _runtime.AudioBankGenerationCheckCalls;
        int createCallsBefore = _runtime.CreateAudioPlaybackCalls;

        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(
            () => AssetAccessorApi.CreatePlayback(null!));

        Assert.Equal("resource", exception.ParamName);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.True(record.IsMisuse);
        Assert.Equal(AssetFailureReason.None, record.Reason);
        Assert.Contains("CreatePlayback requires a non-null audio event resource.", record.Message);
        Assert.Equal(generationChecksBefore, _runtime.AudioBankGenerationCheckCalls);
        Assert.Equal(createCallsBefore, _runtime.CreateAudioPlaybackCalls);
        Assert.Empty(_runtime.Playbacks);
    }

    [Fact]
    public void DiagnosticSinkFailureDoesNotChangePlaybackResultsOrMisuseExceptions()
    {
        AudioEventResource resource = CreateLiveEvent();
        AudioPlaybackHandle handle = CreatePlayback(resource);
        FakeAudioPlayback native = _runtime.Playbacks[0];
        _diagnostics.ThrowOnWrite = true;
        native.ThrowOnStart = true;

        AssetResult<AudioPlaybackState> failedStart = handle.Start();

        AssertFailure(
            failedStart,
            AssetFailureReason.BackendFailure,
            "StartPlayback failed (BackendFailure)");
        Assert.Equal(AudioPlaybackState.Created, handle.GetState().Value);
        native.ThrowOnStart = false;
        Assert.True(handle.Start().IsSuccess);
        Assert.True(handle.Pause().IsSuccess);
        AssetResult<AudioPlaybackState> invalidPause = handle.Pause();
        AssertInvalidState(invalidPause, "PausePlayback");
        AssetResult<bool> released = handle.Release();
        Assert.True(released.IsSuccess, released.Diagnostic);
        Assert.True(released.Value);
        ObjectDisposedException exception = Assert.Throws<ObjectDisposedException>(() => handle.Release());
        Assert.Contains("has not been released", exception.Message);
        Assert.Empty(_diagnostics.Records);
        Assert.True(native.IsReleased);
    }

    private void Initialize()
    {
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
    }

    private static AudioEventMetadata CreateMetadata(params AudioEventParameterDefinition[] definitions)
    {
        return new AudioEventMetadata(
            definitions,
            new AudioEventCapabilities(true, true, false, definitions.Length > 0));
    }

    private AudioEventResource CreateLiveEvent()
    {
        FakeAudioBank ignored;
        return CreateLiveEvent(out ignored);
    }

    private AudioEventResource CreateLiveEvent(out FakeAudioBank bank)
    {
        bank = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(bank, EventPath, "event-theme", CreateMetadata());
        Initialize();
        return AssetAccessorApi.GetAudioEvent(Identifier).Value;
    }

    private AudioPlaybackHandle CreatePlayback(AudioEventResource resource)
    {
        AssetResult<AudioPlaybackHandle> result = AssetAccessorApi.CreatePlayback(resource);
        Assert.True(result.IsSuccess, result.Diagnostic);
        return result.Value;
    }

    private static void AssertFailure<T>(
        AssetResult<T> result,
        AssetFailureReason reason,
        string diagnosticFragment)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(reason, result.FailureReason);
        Assert.Contains(diagnosticFragment, result.Diagnostic);
    }

    private static void AssertInvalidState(AssetResult<AudioPlaybackState> result, string operation)
    {
        AssertFailure(result, AssetFailureReason.InvalidState, operation + " failed (InvalidState)");
    }

    private void AssertReleasedMisuse<T>(Func<AssetResult<T>> call, string operation)
    {
        ObjectDisposedException exception = Assert.Throws<ObjectDisposedException>(call);
        Assert.Contains(
            operation + " requires an audio playback handle that has not been released.",
            exception.Message);
    }

    private static void AssertWrongThread<T>(AssetResult<T>? result)
    {
        Assert.NotNull(result);
        Assert.False(result!.IsSuccess);
        Assert.Equal(AssetFailureReason.WrongThread, result.FailureReason);
        Assert.Contains("failed (WrongThread)", result.Diagnostic);
    }
}
