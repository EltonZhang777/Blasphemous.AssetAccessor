using Blasphemous.AssetAccessor.Internal;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Threading;
using UnityEngine;
using Xunit;

namespace Blasphemous.AssetAccessor.Tests;

public sealed class TextureLookupTests : IDisposable
{
    private readonly FakeAssetRuntime _runtime = new FakeAssetRuntime();
    private readonly RecordingDiagnostics _diagnostics = new RecordingDiagnostics();

    public TextureLookupTests()
    {
        AssetAccessorService.ResetForTests();
    }

    public void Dispose()
    {
        AssetAccessorService.ResetForTests();
    }

    [Fact]
    public void CallBeforeInitializationReturnsNotReadyWithoutTouchingBackend()
    {
        AssetAccessorService.PrepareDiagnostics(_diagnostics);

        AssetResult<Texture2D> result = AssetAccessorApi.GetTexture("texture:Known");

        Assert.False(result.IsSuccess);
        Assert.Equal(AssetFailureReason.NotReady, result.FailureReason);
        Assert.False(string.IsNullOrWhiteSpace(result.Diagnostic));
        Assert.Null(result.Value);
        Assert.Equal(0, _runtime.DiscoveryCalls);
        Assert.Equal(0, _runtime.LivenessCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.NotReady, record.Reason);
        Assert.False(record.IsMisuse);
    }

    [Fact]
    public void CallAfterDisposalReturnsNotReadyAndLogsWithoutTouchingBackend()
    {
        _runtime.AddTexture("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        Assert.True(AssetAccessorApi.GetTexture("texture:Known").IsSuccess);
        int discoveriesBeforeDisposal = _runtime.DiscoveryCalls;
        int livenessBeforeDisposal = _runtime.LivenessCalls;
        _diagnostics.Clear();

        AssetAccessorService.Shutdown();
        AssetResult<Texture2D> result = AssetAccessorApi.GetTexture("texture:Known");

        Assert.False(result.IsSuccess);
        Assert.Equal(AssetFailureReason.NotReady, result.FailureReason);
        Assert.Equal(discoveriesBeforeDisposal, _runtime.DiscoveryCalls);
        Assert.Equal(livenessBeforeDisposal, _runtime.LivenessCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.False(record.IsMisuse);
        Assert.Equal(AssetFailureReason.NotReady, record.Reason);
    }

    [Fact]
    public void CallFromAnotherThreadReturnsWrongThreadWithoutTouchingBackend()
    {
        _runtime.AddTexture("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        AssetResult<Texture2D>? result = null;
        Exception? failure = null;
        Thread thread = new Thread(() =>
        {
            try
            {
                result = AssetAccessorApi.GetTexture("texture:Known");
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });

        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));

        Assert.Null(failure);
        Assert.NotNull(result);
        Assert.False(result!.IsSuccess);
        Assert.Equal(AssetFailureReason.WrongThread, result.FailureReason);
        Assert.False(string.IsNullOrWhiteSpace(result.Diagnostic));
        Assert.Equal(0, _runtime.DiscoveryCalls);
        Assert.Equal(0, _runtime.LivenessCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.WrongThread, record.Reason);
    }

    [Fact]
    public void MainThreadLookupReturnsTheBorrowedLiveTexture()
    {
        Texture2D known = _runtime.AddTexture("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<Texture2D> result = AssetAccessorApi.GetTexture("texture:Known");

        Assert.True(result.IsSuccess);
        Assert.Equal(AssetFailureReason.None, result.FailureReason);
        Assert.True(ReferenceEquals(known, result.Value));
        Assert.Equal(1, _runtime.DiscoveryCalls);
        Assert.Equal(1, _runtime.LivenessCalls);
        Assert.Empty(_diagnostics.Records);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Known")]
    [InlineData("texture")]
    [InlineData("texture:")]
    [InlineData("Texture:Known")]
    [InlineData(" texture:Known")]
    [InlineData("sprite:Known")]
    [InlineData("fmod-event:Known")]
    [InlineData("other:Known")]
    public void MalformedOrWrongKindIdentifiersFailAsInvalidWithoutTouchingBackend(string identifier)
    {
        _runtime.AddTexture("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<Texture2D> result = AssetAccessorApi.GetTexture(identifier);

        Assert.False(result.IsSuccess);
        Assert.Equal(AssetFailureReason.InvalidIdentifier, result.FailureReason);
        Assert.False(string.IsNullOrWhiteSpace(result.Diagnostic));
        Assert.Null(result.Value);
        Assert.Equal(0, _runtime.DiscoveryCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.InvalidIdentifier, record.Reason);
        Assert.Contains(identifier, record.Message);
    }

    [Fact]
    public void PayloadMatchingIsExactOrdinalWithoutTrimmingCaseFoldingOrNormalization()
    {
        Texture2D upper = _runtime.AddTexture("Known");
        Texture2D lower = _runtime.AddTexture("known");
        Texture2D colon = _runtime.AddTexture("Name:With Space");
        Texture2D composed = _runtime.AddTexture("Caf\u00e9");
        Texture2D decomposed = _runtime.AddTexture("Cafe\u0301");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        Assert.True(ReferenceEquals(upper, AssetAccessorApi.GetTexture("texture:Known").Value));
        Assert.True(ReferenceEquals(lower, AssetAccessorApi.GetTexture("texture:known").Value));
        Assert.True(ReferenceEquals(colon, AssetAccessorApi.GetTexture("texture:Name:With Space").Value));
        Assert.True(ReferenceEquals(composed, AssetAccessorApi.GetTexture("texture:Caf\u00e9").Value));
        Assert.True(ReferenceEquals(decomposed, AssetAccessorApi.GetTexture("texture:Cafe\u0301").Value));
        Assert.Equal(AssetFailureReason.Missing, AssetAccessorApi.GetTexture("texture: KNOWN").FailureReason);
        Assert.Equal(AssetFailureReason.Missing, AssetAccessorApi.GetTexture("texture:Known ").FailureReason);
    }

    [Fact]
    public void NoLiveCandidateFailsAsMissingAndLogsDiagnostic()
    {
        _runtime.AddTexture("Unrelated");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<Texture2D> result = AssetAccessorApi.GetTexture("texture:Known");

        Assert.False(result.IsSuccess);
        Assert.Equal(AssetFailureReason.Missing, result.FailureReason);
        Assert.Null(result.Value);
        Assert.Equal(1, _runtime.DiscoveryCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.Missing, record.Reason);
        Assert.Contains("texture:Known", record.Message);
        Assert.Contains("Missing", record.Message);
    }

    [Fact]
    public void MultipleLiveCandidatesFailAsAmbiguousAndAreNotCached()
    {
        _runtime.AddTexture("Known");
        _runtime.AddTexture("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<Texture2D> first = AssetAccessorApi.GetTexture("texture:Known");
        AssetResult<Texture2D> second = AssetAccessorApi.GetTexture("texture:Known");

        Assert.Equal(AssetFailureReason.Ambiguous, first.FailureReason);
        Assert.Equal(AssetFailureReason.Ambiguous, second.FailureReason);
        Assert.Null(first.Value);
        Assert.Equal(2, _runtime.DiscoveryCalls);
        Assert.Equal(2, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record => Assert.Equal(AssetFailureReason.Ambiguous, record.Reason));
    }

    [Fact]
    public void LiveLookupRediscoversAndReturnsSameBorrowedTextureOnEveryCall()
    {
        Texture2D known = _runtime.AddTexture("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<Texture2D> first = AssetAccessorApi.GetTexture("texture:Known");
        AssetResult<Texture2D> second = AssetAccessorApi.GetTexture("texture:Known");

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.True(ReferenceEquals(known, first.Value));
        Assert.True(ReferenceEquals(known, second.Value));
        Assert.Equal(2, _runtime.DiscoveryCalls);
        Assert.Equal(2, _runtime.LivenessCalls);
        Assert.Empty(_diagnostics.Records);
    }

    [Fact]
    public void LiveDuplicateAddedAfterCachedTextureLookupFailsAsAmbiguous()
    {
        Texture2D original = _runtime.AddTexture("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        AssetResult<Texture2D> first = AssetAccessorApi.GetTexture("texture:Known");
        Texture2D duplicate = _runtime.AddTexture("Known");

        AssetResult<Texture2D> repeated = AssetAccessorApi.GetTexture("texture:Known");

        Assert.True(first.IsSuccess);
        Assert.True(ReferenceEquals(original, first.Value));
        Assert.False(ReferenceEquals(original, duplicate));
        Assert.False(repeated.IsSuccess);
        Assert.Equal(AssetFailureReason.Ambiguous, repeated.FailureReason);
        Assert.Null(repeated.Value);
        Assert.Equal(2, _runtime.DiscoveryCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.Ambiguous, record.Reason);
        Assert.Contains("Multiple live Texture2D candidates", record.Message);

        _runtime.MarkDead(duplicate);
        AssetResult<Texture2D> resolvedAgain = AssetAccessorApi.GetTexture("texture:Known");

        Assert.True(resolvedAgain.IsSuccess);
        Assert.True(ReferenceEquals(original, resolvedAgain.Value));
        Assert.Equal(3, _runtime.DiscoveryCalls);
        Assert.Single(_diagnostics.Records);
    }

    [Fact]
    public void DeadCacheEntryIsPrunedAndReplacedWithCurrentCandidate()
    {
        Texture2D original = _runtime.AddTexture("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        Assert.True(ReferenceEquals(original, AssetAccessorApi.GetTexture("texture:Known").Value));
        Texture2D replacement = _runtime.AddTexture("Known");
        _runtime.MarkDead(original);

        AssetResult<Texture2D> reResolved = AssetAccessorApi.GetTexture("texture:Known");

        Assert.True(reResolved.IsSuccess);
        Assert.True(ReferenceEquals(replacement, reResolved.Value));
        Assert.Equal(2, _runtime.DiscoveryCalls);

        _runtime.MarkDead(replacement);
        AssetResult<Texture2D> gone = AssetAccessorApi.GetTexture("texture:Known");
        AssetResult<Texture2D> repeatedGone = AssetAccessorApi.GetTexture("texture:Known");
        Assert.False(gone.IsSuccess);
        Assert.Equal(AssetFailureReason.Unavailable, gone.FailureReason);
        Assert.Equal(AssetFailureReason.Unavailable, repeatedGone.FailureReason);
        Assert.Null(gone.Value);
        Assert.Null(repeatedGone.Value);
        Assert.Equal(4, _runtime.DiscoveryCalls);
        Assert.Equal(2, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record => Assert.Equal(AssetFailureReason.Unavailable, record.Reason));
    }

    [Fact]
    public void CacheUsesWeakRetentionAndNeverKeepsATextureAvailable()
    {
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        WeakReference retained = ResolveAndReleaseStrongReference(_runtime);
        _runtime.ClearCandidates();
        CollectGarbage();

        Assert.False(retained.IsAlive);

        Texture2D replacement = _runtime.AddTexture("Known");
        AssetResult<Texture2D> result = AssetAccessorApi.GetTexture("texture:Known");
        Assert.True(result.IsSuccess);
        Assert.True(ReferenceEquals(replacement, result.Value));
        Assert.Equal(2, _runtime.DiscoveryCalls);
    }

    [Fact]
    public void CollectedTextureCacheEntryWithNoReplacementStaysUnavailable()
    {
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        WeakReference retained = ResolveAndReleaseStrongReference(_runtime);
        _runtime.ClearCandidates();
        CollectGarbage();
        Assert.False(retained.IsAlive);

        AssetResult<Texture2D> first = AssetAccessorApi.GetTexture("texture:Known");
        AssetResult<Texture2D> second = AssetAccessorApi.GetTexture("texture:Known");

        Assert.False(first.IsSuccess);
        Assert.False(second.IsSuccess);
        Assert.Equal(AssetFailureReason.Unavailable, first.FailureReason);
        Assert.Equal(AssetFailureReason.Unavailable, second.FailureReason);
        Assert.Null(first.Value);
        Assert.Null(second.Value);
        Assert.Equal(3, _runtime.DiscoveryCalls);
        Assert.Equal(2, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record => Assert.Equal(AssetFailureReason.Unavailable, record.Reason));
    }

    [Fact]
    public void DiscoveryFailureReturnsBackendFailureAndLogsErrorDiagnostic()
    {
        _runtime.AddTexture("Known");
        _runtime.ThrowOnDiscovery = true;
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<Texture2D> result = AssetAccessorApi.GetTexture("texture:Known");

        Assert.False(result.IsSuccess);
        Assert.Equal(AssetFailureReason.BackendFailure, result.FailureReason);
        Assert.Null(result.Value);
        Assert.False(string.IsNullOrWhiteSpace(result.Diagnostic));
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.BackendFailure, record.Reason);
        Assert.Contains("discovery failed", record.Message);
    }

    [Fact]
    public void LivenessFailureReturnsBackendFailureAndDoesNotReuseCachedReference()
    {
        _runtime.AddTexture("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        Assert.True(AssetAccessorApi.GetTexture("texture:Known").IsSuccess);
        _runtime.ThrowOnLiveness = true;

        AssetResult<Texture2D> result = AssetAccessorApi.GetTexture("texture:Known");

        Assert.False(result.IsSuccess);
        Assert.Equal(AssetFailureReason.BackendFailure, result.FailureReason);
        Assert.Null(result.Value);
        Assert.Equal(2, _runtime.DiscoveryCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.BackendFailure, record.Reason);
        Assert.Contains("liveness failed", record.Message);
    }

    [Fact]
    public void NullIdentifierRaisesMisuseExceptionLogsAndDoesNotTouchBackend()
    {
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => AssetAccessorApi.GetTexture(null!));

        Assert.Equal("identifier", exception.ParamName);
        Assert.Equal(0, _runtime.DiscoveryCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.True(record.IsMisuse);
        Assert.Equal(AssetFailureReason.None, record.Reason);
        Assert.Contains("identifier", record.Message);
    }

    [Fact]
    public void LoggingFailureDoesNotChangeSuccessOrFailureSemantics()
    {
        _runtime.AddTexture("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        _diagnostics.ThrowOnWrite = true;

        Assert.True(AssetAccessorApi.GetTexture("texture:Known").IsSuccess);
        AssetResult<Texture2D> missing = AssetAccessorApi.GetTexture("texture:Missing");
        Assert.Equal(AssetFailureReason.Missing, missing.FailureReason);
        Assert.Throws<ArgumentNullException>(() => AssetAccessorApi.GetTexture(null!));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ResolveAndReleaseStrongReference(FakeAssetRuntime runtime)
    {
        runtime.AddTexture("Known");
        AssetResult<Texture2D> result = AssetAccessorApi.GetTexture("texture:Known");
        Assert.True(result.IsSuccess);
        return new WeakReference(result.Value);
    }

    private static void CollectGarbage()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}

internal sealed class DiagnosticRecord
{
    public DiagnosticRecord(AssetFailureReason reason, string message, bool isMisuse)
    {
        Reason = reason;
        Message = message;
        IsMisuse = isMisuse;
    }

    public AssetFailureReason Reason { get; }
    public string Message { get; }
    public bool IsMisuse { get; }
}

internal sealed class RecordingDiagnostics : IAssetDiagnostics
{
    private readonly object _gate = new object();
    private readonly List<DiagnosticRecord> _records = new List<DiagnosticRecord>();

    public bool ThrowOnWrite { get; set; }

    public DiagnosticRecord[] Records
    {
        get
        {
            lock (_gate)
            {
                return _records.ToArray();
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _records.Clear();
        }
    }

    public void ReportFailure(AssetFailureReason reason, string diagnostic)
    {
        Add(new DiagnosticRecord(reason, diagnostic, false));
    }

    public void ReportMisuse(string diagnostic)
    {
        Add(new DiagnosticRecord(AssetFailureReason.None, diagnostic, true));
    }

    private void Add(DiagnosticRecord record)
    {
        if (ThrowOnWrite)
        {
            throw new InvalidOperationException("diagnostic sink failed");
        }

        lock (_gate)
        {
            _records.Add(record);
        }
    }
}

internal sealed class FakeAssetRuntime : IAssetRuntime
{
    private readonly Dictionary<Texture2D, string> _textures =
        new Dictionary<Texture2D, string>(ReferenceComparer<Texture2D>.Instance);
    private readonly Dictionary<Sprite, string> _sprites =
        new Dictionary<Sprite, string>(ReferenceComparer<Sprite>.Instance);
    private readonly HashSet<UnityEngine.Object> _dead =
        new HashSet<UnityEngine.Object>(ReferenceComparer<UnityEngine.Object>.Instance);
    private readonly List<RuntimeVisual> _extraDiscoveries = new List<RuntimeVisual>();
    private readonly List<FakeAudioBank> _audioBanks = new List<FakeAudioBank>();
    private readonly List<FakeAudioPlayback> _playbacks = new List<FakeAudioPlayback>();

    public int DiscoveryCalls { get; private set; }
    public int LivenessCalls { get; private set; }
    public int AudioDiscoveryCalls { get; private set; }
    public int AudioBankGenerationCheckCalls { get; private set; }
    public int CreateAudioPlaybackCalls { get; private set; }
    public int CandidateCount => _textures.Count + _sprites.Count;
    public bool ThrowOnDiscovery { get; set; }
    public bool ThrowOnAudioDiscovery { get; set; }
    public bool ReturnNullOnAudioDiscovery { get; set; }
    public bool ThrowOnLiveness { get; set; }
    public bool ThrowOnAudioBankGenerationCheck { get; set; }
    public bool ThrowOnCreateAudioPlayback { get; set; }
    public bool ReturnNullOnCreateAudioPlayback { get; set; }
    public Action? OnCreateAudioPlayback { get; set; }
    public FakeAudioPlayback[] Playbacks => _playbacks.ToArray();

    public FakeAudioBank AddAudioBank(string name)
    {
        FakeAudioBank bank = new FakeAudioBank(name);
        _audioBanks.Add(bank);
        return bank;
    }

    public void AddAudioEvent(
        FakeAudioBank bank,
        string eventPath,
        string eventId,
        AudioEventMetadata metadata)
    {
        if (!_audioBanks.Contains(bank))
        {
            throw new InvalidOperationException("The audio bank is not loaded.");
        }

        bank.Events.Add(new RuntimeAudioEvent(eventPath, eventId, bank.Generation, metadata));
    }

    public void RemoveAudioBank(FakeAudioBank bank)
    {
        _audioBanks.Remove(bank);
    }

    public Texture2D AddTexture(string name)
    {
        Texture2D texture = (Texture2D)FormatterServices.GetUninitializedObject(typeof(Texture2D));
        _textures.Add(texture, name);
        return texture;
    }

    public Sprite AddSprite(string name)
    {
        Sprite sprite = (Sprite)FormatterServices.GetUninitializedObject(typeof(Sprite));
        _sprites.Add(sprite, name);
        return sprite;
    }

    public void AddDiscoveryEntry(RuntimeVisual visual)
    {
        _extraDiscoveries.Add(visual);
    }

    public void MarkDead(UnityEngine.Object resource)
    {
        _dead.Add(resource);
    }

    public void ClearCandidates()
    {
        _textures.Clear();
        _sprites.Clear();
        _dead.Clear();
        _extraDiscoveries.Clear();
        _audioBanks.Clear();
    }

    public RuntimeAudioEvent[] DiscoverAudioEvents()
    {
        AudioDiscoveryCalls++;
        if (ThrowOnAudioDiscovery)
        {
            throw new InvalidOperationException("audio discovery failed");
        }

        if (ReturnNullOnAudioDiscovery)
        {
            return null!;
        }

        List<RuntimeAudioEvent> results = new List<RuntimeAudioEvent>();
        foreach (FakeAudioBank bank in _audioBanks)
        {
            results.AddRange(bank.Events);
        }

        return results.ToArray();
    }

    public RuntimeVisual[] DiscoverVisuals()
    {
        DiscoveryCalls++;
        if (ThrowOnDiscovery)
        {
            throw new InvalidOperationException("discovery failed");
        }

        List<RuntimeVisual> results = new List<RuntimeVisual>();
        foreach (KeyValuePair<Texture2D, string> pair in _textures)
        {
            results.Add(new RuntimeVisual(VisualAssetKind.Texture, pair.Key, pair.Value));
        }

        foreach (KeyValuePair<Sprite, string> pair in _sprites)
        {
            results.Add(new RuntimeVisual(VisualAssetKind.Sprite, pair.Key, pair.Value));
        }

        results.AddRange(_extraDiscoveries);
        return results.ToArray();
    }

    public bool IsAlive(UnityEngine.Object resource)
    {
        LivenessCalls++;
        if (ThrowOnLiveness)
        {
            throw new InvalidOperationException("liveness failed");
        }

        if (resource is Texture2D texture)
        {
            return _textures.ContainsKey(texture) && !_dead.Contains(texture);
        }

        return resource is Sprite sprite && _sprites.ContainsKey(sprite) && !_dead.Contains(sprite);
    }

    public bool IsAudioBankGenerationCurrent(object bankGeneration)
    {
        AudioBankGenerationCheckCalls++;
        if (ThrowOnAudioBankGenerationCheck)
        {
            throw new InvalidOperationException("audio bank generation check failed");
        }

        foreach (FakeAudioBank bank in _audioBanks)
        {
            if (ReferenceEquals(bank.Generation, bankGeneration))
            {
                return true;
            }
        }

        return false;
    }

    public IAudioPlaybackRuntime CreateAudioPlayback(RuntimeAudioEvent audioEvent)
    {
        CreateAudioPlaybackCalls++;
        OnCreateAudioPlayback?.Invoke();
        if (ThrowOnCreateAudioPlayback)
        {
            throw new InvalidOperationException("audio playback creation failed");
        }

        if (ReturnNullOnCreateAudioPlayback)
        {
            return null!;
        }

        FakeAudioPlayback playback = new FakeAudioPlayback(audioEvent);
        _playbacks.Add(playback);
        return playback;
    }
}

internal sealed class FakeAudioBank
{
    public FakeAudioBank(string name)
    {
        Name = name;
        Generation = new object();
    }

    public string Name { get; }

    public object Generation { get; }

    public List<RuntimeAudioEvent> Events { get; } = new List<RuntimeAudioEvent>();
}

internal sealed class FakeAudioPlayback : IAudioPlaybackRuntime
{
    public FakeAudioPlayback(RuntimeAudioEvent audioEvent)
    {
        Event = audioEvent;
    }

    public RuntimeAudioEvent Event { get; }

    public bool IsPlaying { get; private set; }
    public bool IsPaused { get; private set; }
    public bool IsReleased { get; private set; }
    public int StartCalls { get; private set; }
    public int StopCalls { get; private set; }
    public int PauseCalls { get; private set; }
    public int ResumeCalls { get; private set; }
    public int StatusCalls { get; private set; }
    public int ReleaseCalls { get; private set; }
    public bool ThrowOnStart { get; set; }
    public bool ThrowOnStop { get; set; }
    public bool ThrowOnPause { get; set; }
    public bool ThrowOnResume { get; set; }
    public bool ThrowOnStatus { get; set; }
    public bool ThrowOnRelease { get; set; }
    public Action<string>? OnNativeCall { get; set; }
    public List<string> Calls { get; } = new List<string>();

    public void Start()
    {
        StartCalls++;
        Calls.Add("start");
        EnsureNotReleased();
        OnNativeCall?.Invoke("start");
        if (ThrowOnStart)
        {
            throw new InvalidOperationException("audio playback start failed");
        }

        IsPlaying = true;
    }

    public void Stop()
    {
        StopCalls++;
        Calls.Add("stop");
        EnsureNotReleased();
        OnNativeCall?.Invoke("stop");
        if (ThrowOnStop)
        {
            throw new InvalidOperationException("audio playback stop failed");
        }

        IsPlaying = false;
        IsPaused = false;
    }

    public void Pause()
    {
        PauseCalls++;
        Calls.Add("pause");
        EnsureNotReleased();
        OnNativeCall?.Invoke("pause");
        if (ThrowOnPause)
        {
            throw new InvalidOperationException("audio playback pause failed");
        }

        if (!IsPlaying)
        {
            throw new InvalidOperationException("audio playback is not playing");
        }

        IsPaused = true;
    }

    public void Resume()
    {
        ResumeCalls++;
        Calls.Add("resume");
        EnsureNotReleased();
        OnNativeCall?.Invoke("resume");
        if (ThrowOnResume)
        {
            throw new InvalidOperationException("audio playback resume failed");
        }

        if (!IsPlaying || !IsPaused)
        {
            throw new InvalidOperationException("audio playback is not paused");
        }

        IsPaused = false;
    }

    public RuntimeAudioPlaybackStatus GetStatus()
    {
        StatusCalls++;
        Calls.Add("status");
        EnsureNotReleased();
        OnNativeCall?.Invoke("status");
        if (ThrowOnStatus)
        {
            throw new InvalidOperationException("audio playback status failed");
        }

        return IsPlaying ? RuntimeAudioPlaybackStatus.Playing : RuntimeAudioPlaybackStatus.Stopped;
    }

    public void Release()
    {
        ReleaseCalls++;
        Calls.Add("release");
        EnsureNotReleased();
        OnNativeCall?.Invoke("release");
        if (ThrowOnRelease)
        {
            throw new InvalidOperationException("audio playback release failed");
        }

        IsReleased = true;
        IsPlaying = false;
        IsPaused = false;
    }

    public void CompleteNaturally()
    {
        if (IsPlaying && !IsPaused)
        {
            IsPlaying = false;
        }
    }

    private void EnsureNotReleased()
    {
        if (IsReleased)
        {
            throw new InvalidOperationException("audio playback has already been released");
        }
    }
}

internal sealed class ReferenceComparer<T> : IEqualityComparer<T>
    where T : class
{
    public static readonly ReferenceComparer<T> Instance = new ReferenceComparer<T>();

    public bool Equals(T? x, T? y)
    {
        return ReferenceEquals(x, y);
    }

    public int GetHashCode(T obj)
    {
        return RuntimeHelpers.GetHashCode(obj);
    }
}
