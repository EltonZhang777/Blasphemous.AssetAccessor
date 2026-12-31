using Blasphemous.AssetAccessor.Internal;
using System;
using System.Runtime.CompilerServices;
using System.Threading;
using UnityEngine;
using Xunit;

namespace Blasphemous.AssetAccessor.Tests;

public sealed class SpriteLookupTests : IDisposable
{
    private readonly FakeAssetRuntime _runtime = new FakeAssetRuntime();
    private readonly RecordingDiagnostics _diagnostics = new RecordingDiagnostics();

    public SpriteLookupTests()
    {
        AssetAccessorService.ResetForTests();
    }

    public void Dispose()
    {
        AssetAccessorService.ResetForTests();
    }

    [Fact]
    public void MainThreadLookupReturnsTheBorrowedLiveSprite()
    {
        Sprite known = _runtime.AddSprite("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<Sprite> result = AssetAccessorApi.GetSprite("sprite:Known");

        Assert.True(result.IsSuccess);
        Assert.Equal(AssetFailureReason.None, result.FailureReason);
        Assert.Equal(string.Empty, result.Diagnostic);
        Assert.True(ReferenceEquals(known, result.Value));
        Assert.Equal(1, _runtime.DiscoveryCalls);
        Assert.Equal(1, _runtime.LivenessCalls);
        Assert.Empty(_diagnostics.Records);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Known")]
    [InlineData("sprite")]
    [InlineData("sprite:")]
    [InlineData("Sprite:Known")]
    [InlineData(" sprite:Known")]
    [InlineData("texture:Known")]
    [InlineData("fmod-event:Known")]
    [InlineData("other:Known")]
    public void MalformedOrWrongKindIdentifiersFailAsInvalidWithoutTouchingBackend(string identifier)
    {
        _runtime.AddSprite("Known");
        _runtime.AddTexture("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<Sprite> result = AssetAccessorApi.GetSprite(identifier);

        Assert.False(result.IsSuccess);
        Assert.Equal(AssetFailureReason.InvalidIdentifier, result.FailureReason);
        Assert.Null(result.Value);
        Assert.False(string.IsNullOrWhiteSpace(result.Diagnostic));
        Assert.Equal(0, _runtime.DiscoveryCalls);
        Assert.Equal(0, _runtime.LivenessCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.InvalidIdentifier, record.Reason);
        Assert.False(record.IsMisuse);
        Assert.Contains(identifier, record.Message);
    }

    [Fact]
    public void PayloadMatchingIsExactOrdinalWithoutTrimmingCaseFoldingOrNormalization()
    {
        _runtime.AddSprite("Known");
        _runtime.AddSprite("Caf\u00e9");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        Assert.True(AssetAccessorApi.GetSprite("sprite:Known").IsSuccess);
        Assert.True(AssetAccessorApi.GetSprite("sprite:Caf\u00e9").IsSuccess);

        string[] nonMatches =
        {
            "sprite:known",
            "sprite: KNOWN",
            "sprite:Known ",
            "sprite:Cafe\u0301",
            "sprite:Caf\u00e9 "
        };
        foreach (string identifier in nonMatches)
        {
            Assert.Equal(AssetFailureReason.Missing, AssetAccessorApi.GetSprite(identifier).FailureReason);
        }
    }

    [Fact]
    public void NoLiveSpriteCandidateFailsAsMissingAndLogsDiagnostic()
    {
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<Sprite> result = AssetAccessorApi.GetSprite("sprite:Missing");

        Assert.False(result.IsSuccess);
        Assert.Equal(AssetFailureReason.Missing, result.FailureReason);
        Assert.Null(result.Value);
        Assert.False(string.IsNullOrWhiteSpace(result.Diagnostic));
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.Missing, record.Reason);
        Assert.False(record.IsMisuse);
    }

    [Fact]
    public void MultipleLiveSpriteCandidatesFailAsAmbiguousAndAreNotCached()
    {
        Sprite first = _runtime.AddSprite("Duplicate");
        Sprite second = _runtime.AddSprite("Duplicate");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<Sprite> result = AssetAccessorApi.GetSprite("sprite:Duplicate");
        AssetResult<Sprite> repeated = AssetAccessorApi.GetSprite("sprite:Duplicate");

        Assert.False(result.IsSuccess);
        Assert.Equal(AssetFailureReason.Ambiguous, result.FailureReason);
        Assert.Equal(AssetFailureReason.Ambiguous, repeated.FailureReason);
        Assert.Null(result.Value);
        Assert.Equal(2, _runtime.DiscoveryCalls);
        Assert.Equal(4, _runtime.LivenessCalls);
        Assert.Equal(2, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record => Assert.Equal(AssetFailureReason.Ambiguous, record.Reason));

        _runtime.MarkDead(first);
        AssetResult<Sprite> unique = AssetAccessorApi.GetSprite("sprite:Duplicate");

        Assert.True(unique.IsSuccess);
        Assert.True(ReferenceEquals(second, unique.Value));
        Assert.Equal(3, _runtime.DiscoveryCalls);
    }

    [Fact]
    public void SpriteAndTextureLookupsRemainSeparateAndRediscoverOnEveryCall()
    {
        Texture2D texture = _runtime.AddTexture("Shared");
        Sprite sprite = _runtime.AddSprite("Shared");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<Texture2D> textureResult = AssetAccessorApi.GetTexture("texture:Shared");
        AssetResult<Sprite> spriteResult = AssetAccessorApi.GetSprite("sprite:Shared");

        Assert.True(textureResult.IsSuccess);
        Assert.True(spriteResult.IsSuccess);
        Assert.True(ReferenceEquals(texture, textureResult.Value));
        Assert.True(ReferenceEquals(sprite, spriteResult.Value));
        Assert.Equal(2, _runtime.DiscoveryCalls);
        Assert.Equal(2, _runtime.LivenessCalls);

        AssetResult<Sprite> cachedSprite = AssetAccessorApi.GetSprite("sprite:Shared");
        AssetResult<Texture2D> cachedTexture = AssetAccessorApi.GetTexture("texture:Shared");

        Assert.True(ReferenceEquals(sprite, cachedSprite.Value));
        Assert.True(ReferenceEquals(texture, cachedTexture.Value));
        Assert.Equal(4, _runtime.DiscoveryCalls);
        Assert.Equal(4, _runtime.LivenessCalls);
        Assert.Empty(_diagnostics.Records);
    }

    [Fact]
    public void LiveDuplicateAddedAfterCachedSpriteLookupFailsAsAmbiguous()
    {
        Sprite original = _runtime.AddSprite("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        AssetResult<Sprite> first = AssetAccessorApi.GetSprite("sprite:Known");
        Sprite duplicate = _runtime.AddSprite("Known");

        AssetResult<Sprite> repeated = AssetAccessorApi.GetSprite("sprite:Known");

        Assert.True(first.IsSuccess);
        Assert.True(ReferenceEquals(original, first.Value));
        Assert.False(ReferenceEquals(original, duplicate));
        Assert.False(repeated.IsSuccess);
        Assert.Equal(AssetFailureReason.Ambiguous, repeated.FailureReason);
        Assert.Null(repeated.Value);
        Assert.Equal(2, _runtime.DiscoveryCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.Ambiguous, record.Reason);
        Assert.Contains("Multiple live Sprite candidates", record.Message);

        _runtime.MarkDead(duplicate);
        AssetResult<Sprite> resolvedAgain = AssetAccessorApi.GetSprite("sprite:Known");

        Assert.True(resolvedAgain.IsSuccess);
        Assert.True(ReferenceEquals(original, resolvedAgain.Value));
        Assert.Equal(3, _runtime.DiscoveryCalls);
        Assert.Single(_diagnostics.Records);
    }

    [Fact]
    public void DeadSpriteCacheEntryIsPrunedAndReplacedWithCurrentCandidate()
    {
        Sprite first = _runtime.AddSprite("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        Assert.True(AssetAccessorApi.GetSprite("sprite:Known").IsSuccess);

        _runtime.MarkDead(first);
        AssetResult<Sprite> gone = AssetAccessorApi.GetSprite("sprite:Known");
        AssetResult<Sprite> repeatedGone = AssetAccessorApi.GetSprite("sprite:Known");

        Assert.False(gone.IsSuccess);
        Assert.Equal(AssetFailureReason.Unavailable, gone.FailureReason);
        Assert.Equal(AssetFailureReason.Unavailable, repeatedGone.FailureReason);
        Assert.Null(gone.Value);
        Assert.Null(repeatedGone.Value);
        Assert.Equal(3, _runtime.DiscoveryCalls);
        Assert.Equal(2, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record => Assert.Equal(AssetFailureReason.Unavailable, record.Reason));

        Sprite replacement = _runtime.AddSprite("Known");
        AssetResult<Sprite> result = AssetAccessorApi.GetSprite("sprite:Known");

        Assert.True(result.IsSuccess);
        Assert.True(ReferenceEquals(replacement, result.Value));
        Assert.Equal(4, _runtime.DiscoveryCalls);
    }

    [Fact]
    public void CacheUsesWeakRetentionAndNeverKeepsASpriteAvailable()
    {
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        WeakReference retained = ResolveAndReleaseStrongReference(_runtime);
        _runtime.ClearCandidates();
        CollectGarbage();

        Assert.False(retained.IsAlive);

        Sprite replacement = _runtime.AddSprite("Known");
        AssetResult<Sprite> result = AssetAccessorApi.GetSprite("sprite:Known");
        Assert.True(result.IsSuccess);
        Assert.True(ReferenceEquals(replacement, result.Value));
        Assert.Equal(2, _runtime.DiscoveryCalls);
    }

    [Fact]
    public void CollectedSpriteCacheEntryWithNoReplacementStaysUnavailable()
    {
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        WeakReference retained = ResolveAndReleaseStrongReference(_runtime);
        _runtime.ClearCandidates();
        CollectGarbage();
        Assert.False(retained.IsAlive);

        AssetResult<Sprite> first = AssetAccessorApi.GetSprite("sprite:Known");
        AssetResult<Sprite> second = AssetAccessorApi.GetSprite("sprite:Known");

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
    public void CallBeforeInitializationReturnsNotReadyWithoutTouchingBackend()
    {
        _runtime.AddSprite("Known");
        AssetAccessorService.PrepareDiagnostics(_diagnostics);

        AssetResult<Sprite> result = AssetAccessorApi.GetSprite("sprite:Known");

        Assert.False(result.IsSuccess);
        Assert.Equal(AssetFailureReason.NotReady, result.FailureReason);
        Assert.Null(result.Value);
        Assert.False(string.IsNullOrWhiteSpace(result.Diagnostic));
        Assert.Equal(0, _runtime.DiscoveryCalls);
        Assert.Equal(0, _runtime.LivenessCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.NotReady, record.Reason);
        Assert.False(record.IsMisuse);
    }

    [Fact]
    public void CallAfterDisposalReturnsNotReadyAndLogsWithoutTouchingBackend()
    {
        _runtime.AddSprite("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        Assert.True(AssetAccessorApi.GetSprite("sprite:Known").IsSuccess);
        int discoveriesBeforeDisposal = _runtime.DiscoveryCalls;
        int livenessBeforeDisposal = _runtime.LivenessCalls;
        _diagnostics.Clear();

        AssetAccessorService.Shutdown();
        AssetResult<Sprite> result = AssetAccessorApi.GetSprite("sprite:Known");

        Assert.False(result.IsSuccess);
        Assert.Equal(AssetFailureReason.NotReady, result.FailureReason);
        Assert.Null(result.Value);
        Assert.Equal(discoveriesBeforeDisposal, _runtime.DiscoveryCalls);
        Assert.Equal(livenessBeforeDisposal, _runtime.LivenessCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.False(record.IsMisuse);
        Assert.Equal(AssetFailureReason.NotReady, record.Reason);
    }

    [Fact]
    public void CallFromAnotherThreadReturnsWrongThreadWithoutTouchingBackend()
    {
        _runtime.AddSprite("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        AssetResult<Sprite>? result = null;
        Exception? failure = null;
        Thread thread = new Thread(() =>
        {
            try
            {
                result = AssetAccessorApi.GetSprite("sprite:Known");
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
        Assert.Null(result.Value);
        Assert.False(string.IsNullOrWhiteSpace(result.Diagnostic));
        Assert.Equal(0, _runtime.DiscoveryCalls);
        Assert.Equal(0, _runtime.LivenessCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.WrongThread, record.Reason);
        Assert.False(record.IsMisuse);
    }

    [Fact]
    public void DiscoveryFailureReturnsBackendFailureAndLogsErrorDiagnostic()
    {
        _runtime.AddSprite("Known");
        _runtime.ThrowOnDiscovery = true;
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<Sprite> result = AssetAccessorApi.GetSprite("sprite:Known");

        Assert.False(result.IsSuccess);
        Assert.Equal(AssetFailureReason.BackendFailure, result.FailureReason);
        Assert.Null(result.Value);
        Assert.False(string.IsNullOrWhiteSpace(result.Diagnostic));
        Assert.Equal(0, _runtime.LivenessCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.BackendFailure, record.Reason);
        Assert.False(record.IsMisuse);
        Assert.Contains("discovery failed", record.Message);
    }

    [Fact]
    public void LivenessFailureReturnsBackendFailureAndDoesNotReuseCachedSprite()
    {
        _runtime.AddSprite("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        Assert.True(AssetAccessorApi.GetSprite("sprite:Known").IsSuccess);
        _runtime.ThrowOnLiveness = true;

        AssetResult<Sprite> result = AssetAccessorApi.GetSprite("sprite:Known");

        Assert.False(result.IsSuccess);
        Assert.Equal(AssetFailureReason.BackendFailure, result.FailureReason);
        Assert.Null(result.Value);
        Assert.Equal(2, _runtime.DiscoveryCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.BackendFailure, record.Reason);
        Assert.Contains("liveness failed", record.Message);
    }

    [Fact]
    public void LivenessFailureReturnsBackendFailureUntilCurrentCandidateCanBeValidatedAgain()
    {
        Sprite known = _runtime.AddSprite("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        Assert.True(AssetAccessorApi.GetSprite("sprite:Known").IsSuccess);
        _runtime.ThrowOnLiveness = true;
        AssetResult<Sprite> failed = AssetAccessorApi.GetSprite("sprite:Known");

        _runtime.ThrowOnLiveness = false;
        AssetResult<Sprite> recovered = AssetAccessorApi.GetSprite("sprite:Known");

        Assert.Equal(AssetFailureReason.BackendFailure, failed.FailureReason);
        Assert.Null(failed.Value);
        Assert.True(recovered.IsSuccess);
        Assert.True(ReferenceEquals(known, recovered.Value));
        Assert.Equal(3, _runtime.DiscoveryCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.BackendFailure, record.Reason);
    }

    [Fact]
    public void NullIdentifierRaisesMisuseExceptionLogsAndDoesNotTouchBackend()
    {
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => AssetAccessorApi.GetSprite(null!));

        Assert.Equal("identifier", exception.ParamName);
        Assert.Equal(0, _runtime.DiscoveryCalls);
        Assert.Equal(0, _runtime.LivenessCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.True(record.IsMisuse);
        Assert.Equal(AssetFailureReason.None, record.Reason);
        Assert.Contains("identifier", record.Message);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ResolveAndReleaseStrongReference(FakeAssetRuntime runtime)
    {
        runtime.AddSprite("Known");
        AssetResult<Sprite> result = AssetAccessorApi.GetSprite("sprite:Known");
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
