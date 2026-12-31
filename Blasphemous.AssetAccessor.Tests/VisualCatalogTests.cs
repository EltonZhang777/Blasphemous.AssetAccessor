using Blasphemous.AssetAccessor.Internal;
using System;
using System.Threading;
using UnityEngine;
using Xunit;

namespace Blasphemous.AssetAccessor.Tests;

public sealed class VisualCatalogTests : IDisposable
{
    private readonly FakeAssetRuntime _runtime = new FakeAssetRuntime();
    private readonly RecordingDiagnostics _diagnostics = new RecordingDiagnostics();

    public VisualCatalogTests()
    {
        AssetAccessorService.ResetForTests();
    }

    public void Dispose()
    {
        AssetAccessorService.ResetForTests();
    }

    [Fact]
    public void CatalogExposesEveryLiveAddressableVisualWithKindIdentifierAndAmbiguityState()
    {
        _runtime.AddTexture("SoloTexture");
        _runtime.AddSprite("SoloSprite");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<VisualCatalogEntry[]> result = AssetAccessorApi.GetVisualCatalog();

        Assert.True(result.IsSuccess);
        Assert.Equal(AssetFailureReason.None, result.FailureReason);
        Assert.Equal(string.Empty, result.Diagnostic);
        Assert.Equal(2, result.Value.Length);
        AssertEntry(result, "sprite:SoloSprite", VisualAssetKind.Sprite, false);
        AssertEntry(result, "texture:SoloTexture", VisualAssetKind.Texture, false);
        Assert.Equal(1, _runtime.DiscoveryCalls);
        Assert.Equal(2, _runtime.LivenessCalls);
        Assert.Empty(_diagnostics.Records);
    }

    [Fact]
    public void CatalogGroupsDuplicateLiveCandidatesPerKindUnderOneCanonicalIdentifier()
    {
        _runtime.AddTexture("Shared");
        _runtime.AddSprite("Shared");
        _runtime.AddTexture("Duplicate");
        _runtime.AddTexture("Duplicate");
        _runtime.AddSprite("Duplicate");
        _runtime.AddSprite("Duplicate");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<VisualCatalogEntry[]> result = AssetAccessorApi.GetVisualCatalog();

        Assert.True(result.IsSuccess);
        Assert.Equal(4, result.Value.Length);
        AssertEntry(result, "sprite:Duplicate", VisualAssetKind.Sprite, true);
        AssertEntry(result, "sprite:Shared", VisualAssetKind.Sprite, false);
        AssertEntry(result, "texture:Duplicate", VisualAssetKind.Texture, true);
        AssertEntry(result, "texture:Shared", VisualAssetKind.Texture, false);
        Assert.Empty(_diagnostics.Records);
    }

    [Fact]
    public void RepeatedDiscoveryEntriesOfTheSameReferenceAreNotAmbiguous()
    {
        Texture2D repeated = _runtime.AddTexture("Repeated");
        _runtime.AddDiscoveryEntry(new RuntimeVisual(VisualAssetKind.Texture, repeated, "Repeated"));
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<VisualCatalogEntry[]> catalog = AssetAccessorApi.GetVisualCatalog();

        Assert.True(catalog.IsSuccess);
        VisualCatalogEntry entry = Assert.Single(catalog.Value);
        Assert.Equal(VisualAssetKind.Texture, entry.Kind);
        Assert.Equal("texture:Repeated", entry.Identifier);
        Assert.False(entry.IsAmbiguous);
        AssetResult<Texture2D> lookup = AssetAccessorApi.GetTexture("texture:Repeated");
        Assert.True(lookup.IsSuccess);
        Assert.True(ReferenceEquals(repeated, lookup.Value));
    }

    [Fact]
    public void MislabeledRuntimeResourcesAreNeverReturnedAsTheRequestedKindOrCountedAsDuplicates()
    {
        Texture2D actualTextureForSpriteName = _runtime.AddTexture("MislabeledSprite");
        Sprite sprite = _runtime.AddSprite("MislabeledSprite");
        _runtime.AddDiscoveryEntry(
            new RuntimeVisual(VisualAssetKind.Sprite, actualTextureForSpriteName, "MislabeledSprite"));
        Sprite actualSpriteForTextureName = _runtime.AddSprite("MislabeledTexture");
        Texture2D texture = _runtime.AddTexture("MislabeledTexture");
        _runtime.AddDiscoveryEntry(
            new RuntimeVisual(VisualAssetKind.Texture, actualSpriteForTextureName, "MislabeledTexture"));
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<VisualCatalogEntry[]> catalog = AssetAccessorApi.GetVisualCatalog();

        Assert.True(catalog.IsSuccess);
        Assert.Equal(4, catalog.Value.Length);
        AssertEntry(catalog, "sprite:MislabeledSprite", VisualAssetKind.Sprite, false);
        AssertEntry(catalog, "sprite:MislabeledTexture", VisualAssetKind.Sprite, false);
        AssertEntry(catalog, "texture:MislabeledSprite", VisualAssetKind.Texture, false);
        AssertEntry(catalog, "texture:MislabeledTexture", VisualAssetKind.Texture, false);
        AssetResult<Sprite> spriteResult = AssetAccessorApi.GetSprite("sprite:MislabeledSprite");
        Assert.True(spriteResult.IsSuccess);
        Assert.True(ReferenceEquals(sprite, spriteResult.Value));
        AssetResult<Texture2D> textureResult = AssetAccessorApi.GetTexture("texture:MislabeledTexture");
        Assert.True(textureResult.IsSuccess);
        Assert.True(ReferenceEquals(texture, textureResult.Value));
    }

    [Fact]
    public void CatalogAndEmptySearchAreOrderedByKindThenIdentifierUsingOrdinalOrdering()
    {
        string[] names = { "zeta", "2", "Alpha", "10", "alpha", "Beta" };
        foreach (string name in names)
        {
            _runtime.AddSprite(name);
        }

        foreach (string name in names)
        {
            _runtime.AddTexture(name);
        }

        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        string[] expected =
        {
            "sprite:10",
            "sprite:2",
            "sprite:Alpha",
            "sprite:Beta",
            "sprite:alpha",
            "sprite:zeta",
            "texture:10",
            "texture:2",
            "texture:Alpha",
            "texture:Beta",
            "texture:alpha",
            "texture:zeta"
        };

        Assert.Equal(expected, Identifiers(AssetAccessorApi.GetVisualCatalog()));
        Assert.Equal(expected, Identifiers(AssetAccessorApi.SearchVisualCatalog(string.Empty, null)));
        Assert.Equal(expected, Identifiers(AssetAccessorApi.GetVisualCatalog()));
        Assert.Empty(_diagnostics.Records);
    }

    [Fact]
    public void TextFilterNarrowsByIdentifierSubstringWithoutChangingCanonicalIdentifiers()
    {
        foreach (string name in new[] { "Known", "known", "Unknown" })
        {
            _runtime.AddTexture(name);
            _runtime.AddSprite(name);
        }

        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        Assert.Equal(
            new[] { "sprite:Known", "texture:Known" },
            Identifiers(AssetAccessorApi.SearchVisualCatalog("Known")));
        Assert.Equal(
            new[] { "sprite:Unknown", "sprite:known", "texture:Unknown", "texture:known" },
            Identifiers(AssetAccessorApi.SearchVisualCatalog("known")));
        Assert.Equal(
            new[] { "sprite:Known", "texture:Known" },
            Identifiers(AssetAccessorApi.SearchVisualCatalog(":Known")));
        Assert.Equal(
            new[] { "texture:Known" },
            Identifiers(AssetAccessorApi.SearchVisualCatalog("texture:Known")));
        Assert.Equal(
            new[] { "sprite:Known", "sprite:Unknown", "sprite:known" },
            Identifiers(AssetAccessorApi.SearchVisualCatalog("sprite:")));
        Assert.Empty(AssetAccessorApi.SearchVisualCatalog("NoSuchFragment").Value);
        Assert.Empty(_diagnostics.Records);
    }

    [Fact]
    public void TextFilterIsOrdinalWithoutTrimmingCaseFoldingOrUnicodeNormalization()
    {
        _runtime.AddTexture("Known");
        _runtime.AddTexture("Known Name");
        _runtime.AddTexture("My Known");
        _runtime.AddTexture("Caf\u00e9");
        _runtime.AddTexture("Cafe\u0301");
        _runtime.AddTexture("My Caf\u00e9");
        _runtime.AddSprite("Caf\u00e9");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        Assert.Equal(
            new[] { "texture:My Known" },
            Identifiers(AssetAccessorApi.SearchVisualCatalog(" Known")));
        Assert.Equal(
            new[] { "texture:Known Name" },
            Identifiers(AssetAccessorApi.SearchVisualCatalog("Known ")));
        Assert.Empty(AssetAccessorApi.SearchVisualCatalog("KNOWN").Value);
        Assert.Empty(AssetAccessorApi.SearchVisualCatalog("known").Value);
        Assert.Equal(
            new[] { "sprite:Caf\u00e9", "texture:Caf\u00e9", "texture:My Caf\u00e9" },
            Identifiers(AssetAccessorApi.SearchVisualCatalog("Caf\u00e9")));
        Assert.Equal(
            new[] { "texture:Cafe\u0301" },
            Identifiers(AssetAccessorApi.SearchVisualCatalog("Cafe\u0301")));
        Assert.Empty(_diagnostics.Records);
    }

    [Fact]
    public void KindFilterReturnsOnlyTheRequestedVisualKindForCatalogAndSearch()
    {
        _runtime.AddTexture("TextureOnly");
        _runtime.AddTexture("Shared");
        _runtime.AddSprite("SpriteOnly");
        _runtime.AddSprite("Shared");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<VisualCatalogEntry[]> sprites = AssetAccessorApi.GetVisualCatalog(VisualAssetKind.Sprite);
        AssetResult<VisualCatalogEntry[]> textures = AssetAccessorApi.GetVisualCatalog(VisualAssetKind.Texture);

        Assert.Equal(new[] { "sprite:Shared", "sprite:SpriteOnly" }, Identifiers(sprites));
        Assert.Equal(new[] { "texture:Shared", "texture:TextureOnly" }, Identifiers(textures));
        Assert.All(sprites.Value, entry => Assert.Equal(VisualAssetKind.Sprite, entry.Kind));
        Assert.All(textures.Value, entry => Assert.Equal(VisualAssetKind.Texture, entry.Kind));
        Assert.Equal(
            new[] { "sprite:Shared", "sprite:SpriteOnly" },
            Identifiers(AssetAccessorApi.SearchVisualCatalog(string.Empty, VisualAssetKind.Sprite)));
        Assert.Equal(
            new[] { "texture:Shared" },
            Identifiers(AssetAccessorApi.SearchVisualCatalog("Shared", VisualAssetKind.Texture)));
        Assert.Equal(
            new[] { "texture:Shared", "texture:TextureOnly" },
            Identifiers(AssetAccessorApi.SearchVisualCatalog("texture:", null)));
        Assert.Empty(AssetAccessorApi.SearchVisualCatalog("tex", VisualAssetKind.Sprite).Value);
        Assert.Empty(_diagnostics.Records);
    }

    [Fact]
    public void EmptySearchReturnsTheCompleteCurrentSnapshotIncludingItsAmbiguityMarkers()
    {
        _runtime.AddTexture("B");
        _runtime.AddTexture("Duplicate");
        _runtime.AddTexture("Duplicate");
        _runtime.AddSprite("A");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<VisualCatalogEntry[]> catalog = AssetAccessorApi.GetVisualCatalog();
        AssetResult<VisualCatalogEntry[]> search = AssetAccessorApi.SearchVisualCatalog(string.Empty, null);

        Assert.Equal(Identifiers(catalog), Identifiers(search));
        Assert.Equal(3, search.Value.Length);
        AssertEntry(search, "sprite:A", VisualAssetKind.Sprite, false);
        AssertEntry(search, "texture:B", VisualAssetKind.Texture, false);
        AssertEntry(search, "texture:Duplicate", VisualAssetKind.Texture, true);
        Assert.Equal(
            Identifiers(AssetAccessorApi.GetVisualCatalog(VisualAssetKind.Sprite)),
            Identifiers(AssetAccessorApi.SearchVisualCatalog(string.Empty, VisualAssetKind.Sprite)));
        Assert.Empty(_diagnostics.Records);
    }

    [Fact]
    public void CatalogAndSearchReadTheRuntimeWithoutLoadingOrPrimingLookupCache()
    {
        Texture2D texture = _runtime.AddTexture("Known");
        Sprite sprite = _runtime.AddSprite("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        int candidatesBefore = _runtime.CandidateCount;

        Assert.Equal(new[] { "sprite:Known", "texture:Known" }, Identifiers(AssetAccessorApi.GetVisualCatalog()));
        Assert.Equal(1, _runtime.DiscoveryCalls);
        Assert.Equal(2, _runtime.LivenessCalls);
        Assert.Equal(new[] { "texture:Known" }, Identifiers(AssetAccessorApi.GetVisualCatalog(VisualAssetKind.Texture)));
        Assert.Equal(2, _runtime.DiscoveryCalls);
        Assert.Equal(3, _runtime.LivenessCalls);
        Assert.Equal(new[] { "sprite:Known", "texture:Known" }, Identifiers(AssetAccessorApi.SearchVisualCatalog("Known")));
        Assert.Equal(3, _runtime.DiscoveryCalls);
        Assert.Equal(5, _runtime.LivenessCalls);

        AssetResult<Texture2D> firstTexture = AssetAccessorApi.GetTexture("texture:Known");
        Assert.True(firstTexture.IsSuccess);
        Assert.True(ReferenceEquals(texture, firstTexture.Value));
        Assert.Equal(4, _runtime.DiscoveryCalls);
        Assert.Equal(6, _runtime.LivenessCalls);
        AssetResult<Sprite> firstSprite = AssetAccessorApi.GetSprite("sprite:Known");
        Assert.True(firstSprite.IsSuccess);
        Assert.True(ReferenceEquals(sprite, firstSprite.Value));
        Assert.Equal(5, _runtime.DiscoveryCalls);
        Assert.Equal(7, _runtime.LivenessCalls);

        AssetResult<Texture2D> rediscoveredTexture = AssetAccessorApi.GetTexture("texture:Known");
        Assert.True(rediscoveredTexture.IsSuccess);
        Assert.True(ReferenceEquals(texture, rediscoveredTexture.Value));
        Assert.Equal(6, _runtime.DiscoveryCalls);
        Assert.Equal(8, _runtime.LivenessCalls);
        Assert.Equal(new[] { "sprite:Known", "texture:Known" }, Identifiers(AssetAccessorApi.GetVisualCatalog()));
        Assert.Equal(7, _runtime.DiscoveryCalls);
        Assert.Equal(10, _runtime.LivenessCalls);
        Assert.Equal(candidatesBefore, _runtime.CandidateCount);
        Assert.Empty(_diagnostics.Records);
    }

    [Fact]
    public void DeadReferencesDisappearFromCatalogAndAreNeverReturnedByTypedLookup()
    {
        Texture2D oldTexture = _runtime.AddTexture("Solo");
        Sprite firstSprite = _runtime.AddSprite("Group");
        Sprite secondSprite = _runtime.AddSprite("Group");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<VisualCatalogEntry[]> initial = AssetAccessorApi.GetVisualCatalog();
        Assert.Equal(new[] { "sprite:Group", "texture:Solo" }, Identifiers(initial));
        AssertEntry(initial, "sprite:Group", VisualAssetKind.Sprite, true);
        AssertEntry(initial, "texture:Solo", VisualAssetKind.Texture, false);
        Assert.True(AssetAccessorApi.GetTexture("texture:Solo").IsSuccess);

        _runtime.MarkDead(oldTexture);
        AssetResult<VisualCatalogEntry[]> afterTextureDeath = AssetAccessorApi.GetVisualCatalog();
        Assert.Equal(new[] { "sprite:Group" }, Identifiers(afterTextureDeath));
        AssertEntry(afterTextureDeath, "sprite:Group", VisualAssetKind.Sprite, true);
        AssetResult<Texture2D> stale = AssetAccessorApi.GetTexture("texture:Solo");
        Assert.False(stale.IsSuccess);
        Assert.Equal(AssetFailureReason.Unavailable, stale.FailureReason);
        Assert.Null(stale.Value);

        _runtime.MarkDead(firstSprite);
        AssetResult<VisualCatalogEntry[]> afterDuplicateDeath = AssetAccessorApi.GetVisualCatalog();
        Assert.Equal(new[] { "sprite:Group" }, Identifiers(afterDuplicateDeath));
        AssertEntry(afterDuplicateDeath, "sprite:Group", VisualAssetKind.Sprite, false);
        AssetResult<Sprite> remainingSprite = AssetAccessorApi.GetSprite("sprite:Group");
        Assert.True(remainingSprite.IsSuccess);
        Assert.True(ReferenceEquals(secondSprite, remainingSprite.Value));

        Texture2D replacement = _runtime.AddTexture("Solo");
        AssetResult<VisualCatalogEntry[]> afterReplacement = AssetAccessorApi.GetVisualCatalog();
        Assert.Equal(new[] { "sprite:Group", "texture:Solo" }, Identifiers(afterReplacement));
        AssertEntry(afterReplacement, "texture:Solo", VisualAssetKind.Texture, false);
        AssetResult<Texture2D> resolved = AssetAccessorApi.GetTexture("texture:Solo");
        Assert.True(resolved.IsSuccess);
        Assert.True(ReferenceEquals(replacement, resolved.Value));
        Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.Unavailable, _diagnostics.Records[0].Reason);
    }

    [Fact]
    public void CatalogIncludesWhitespaceNamesVerbatimAndOmitsOnlyEmptyNames()
    {
        _runtime.AddTexture(string.Empty);
        _runtime.AddTexture("   ");
        _runtime.AddSprite(string.Empty);
        _runtime.AddSprite("   ");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<VisualCatalogEntry[]> result = AssetAccessorApi.GetVisualCatalog();

        Assert.Equal(new[] { "sprite:   ", "texture:   " }, Identifiers(result));
        AssertEntry(result, "sprite:   ", VisualAssetKind.Sprite, false);
        AssertEntry(result, "texture:   ", VisualAssetKind.Texture, false);
        Assert.Equal(new[] { "sprite:   ", "texture:   " }, Identifiers(AssetAccessorApi.SearchVisualCatalog("   ")));
        Assert.True(AssetAccessorApi.GetTexture("texture:   ").IsSuccess);
        Assert.True(AssetAccessorApi.GetSprite("sprite:   ").IsSuccess);
    }

    [Fact]
    public void CatalogAndSearchIncludeAllLiveNamesWithoutProvenanceFiltering()
    {
        foreach (string name in new[] { "unity_builtin_extra.Default", "RuntimeGenerated.123", "OtherMod.CustomTexture" })
        {
            _runtime.AddTexture(name);
        }

        foreach (string name in new[] { "Builtin.Sprite.Default", "RuntimeGenerated.Sprite.456", "OtherMod.CustomSprite" })
        {
            _runtime.AddSprite(name);
        }

        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        string[] expected =
        {
            "sprite:Builtin.Sprite.Default",
            "sprite:OtherMod.CustomSprite",
            "sprite:RuntimeGenerated.Sprite.456",
            "texture:OtherMod.CustomTexture",
            "texture:RuntimeGenerated.123",
            "texture:unity_builtin_extra.Default"
        };

        Assert.Equal(expected, Identifiers(AssetAccessorApi.GetVisualCatalog()));
        Assert.Equal(
            new[] { "sprite:OtherMod.CustomSprite", "texture:OtherMod.CustomTexture" },
            Identifiers(AssetAccessorApi.SearchVisualCatalog("OtherMod")));
        Assert.Equal(
            new[] { "sprite:Builtin.Sprite.Default" },
            Identifiers(AssetAccessorApi.SearchVisualCatalog("Builtin")));
        Assert.All(AssetAccessorApi.GetVisualCatalog().Value, entry => Assert.False(entry.IsAmbiguous));
    }

    [Fact]
    public void CatalogAndSearchBeforeInitializationReturnNotReadyWithoutTouchingBackend()
    {
        _runtime.AddTexture("Known");
        AssetAccessorService.PrepareDiagnostics(_diagnostics);

        AssetResult<VisualCatalogEntry[]> catalog = AssetAccessorApi.GetVisualCatalog();
        AssetResult<VisualCatalogEntry[]> sprites = AssetAccessorApi.GetVisualCatalog(VisualAssetKind.Sprite);
        AssetResult<VisualCatalogEntry[]> search = AssetAccessorApi.SearchVisualCatalog("Known");

        AssertNotReady(catalog);
        AssertNotReady(sprites);
        AssertNotReady(search);
        Assert.Equal(0, _runtime.DiscoveryCalls);
        Assert.Equal(0, _runtime.LivenessCalls);
        Assert.Equal(3, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record =>
        {
            Assert.Equal(AssetFailureReason.NotReady, record.Reason);
            Assert.False(record.IsMisuse);
        });
    }

    [Fact]
    public void CatalogAndSearchAfterDisposalReturnNotReadyWithoutTouchingBackend()
    {
        _runtime.AddTexture("Known");
        _runtime.AddSprite("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        Assert.True(AssetAccessorApi.GetVisualCatalog().IsSuccess);
        int discoveriesBeforeDisposal = _runtime.DiscoveryCalls;
        int livenessBeforeDisposal = _runtime.LivenessCalls;
        _diagnostics.Clear();

        AssetAccessorService.Shutdown();
        AssetResult<VisualCatalogEntry[]> catalog = AssetAccessorApi.GetVisualCatalog();
        AssetResult<VisualCatalogEntry[]> search = AssetAccessorApi.SearchVisualCatalog("Known", VisualAssetKind.Texture);

        AssertNotReady(catalog);
        AssertNotReady(search);
        Assert.Equal(discoveriesBeforeDisposal, _runtime.DiscoveryCalls);
        Assert.Equal(livenessBeforeDisposal, _runtime.LivenessCalls);
        Assert.Equal(2, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record =>
        {
            Assert.Equal(AssetFailureReason.NotReady, record.Reason);
            Assert.False(record.IsMisuse);
        });
    }

    [Fact]
    public void CatalogAndSearchFromAnotherThreadReturnWrongThreadWithoutTouchingBackend()
    {
        _runtime.AddTexture("Known");
        _runtime.AddSprite("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        AssetResult<VisualCatalogEntry[]>? catalog = null;
        AssetResult<VisualCatalogEntry[]>? search = null;
        Exception? failure = null;
        Thread thread = new Thread(() =>
        {
            try
            {
                catalog = AssetAccessorApi.GetVisualCatalog();
                search = AssetAccessorApi.SearchVisualCatalog("Known", VisualAssetKind.Sprite);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });

        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));

        Assert.Null(failure);
        Assert.NotNull(catalog);
        Assert.NotNull(search);
        Assert.Equal(AssetFailureReason.WrongThread, catalog!.FailureReason);
        Assert.Equal(AssetFailureReason.WrongThread, search!.FailureReason);
        Assert.Null(catalog.Value);
        Assert.Null(search.Value);
        Assert.False(string.IsNullOrWhiteSpace(catalog.Diagnostic));
        Assert.False(string.IsNullOrWhiteSpace(search.Diagnostic));
        Assert.Equal(0, _runtime.DiscoveryCalls);
        Assert.Equal(0, _runtime.LivenessCalls);
        Assert.Equal(2, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record => Assert.Equal(AssetFailureReason.WrongThread, record.Reason));
    }

    [Fact]
    public void CatalogAndSearchDiscoveryFailureReturnBackendFailureAndLogErrorDiagnostic()
    {
        _runtime.AddTexture("Known");
        _runtime.AddSprite("Known");
        _runtime.ThrowOnDiscovery = true;
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<VisualCatalogEntry[]> catalog = AssetAccessorApi.GetVisualCatalog();
        AssetResult<VisualCatalogEntry[]> search = AssetAccessorApi.SearchVisualCatalog("Known");

        AssertBackendFailure(catalog);
        AssertBackendFailure(search);
        Assert.Equal(0, _runtime.LivenessCalls);
        Assert.Equal(2, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record =>
        {
            Assert.Equal(AssetFailureReason.BackendFailure, record.Reason);
            Assert.False(record.IsMisuse);
            Assert.Contains("discovery failed", record.Message);
        });
    }

    [Fact]
    public void CatalogAndSearchLivenessFailureReturnBackendFailureWithoutPartialEntries()
    {
        _runtime.AddTexture("Known");
        _runtime.AddSprite("Known");
        _runtime.ThrowOnLiveness = true;
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<VisualCatalogEntry[]> catalog = AssetAccessorApi.GetVisualCatalog();
        AssetResult<VisualCatalogEntry[]> search = AssetAccessorApi.SearchVisualCatalog("Known");

        AssertBackendFailure(catalog);
        AssertBackendFailure(search);
        Assert.Equal(2, _runtime.DiscoveryCalls);
        Assert.Equal(2, _runtime.LivenessCalls);
        Assert.Equal(2, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record =>
        {
            Assert.Equal(AssetFailureReason.BackendFailure, record.Reason);
            Assert.False(record.IsMisuse);
            Assert.Contains("liveness failed", record.Message);
        });
    }

    [Fact]
    public void NullSearchTextRaisesMisuseExceptionLogsAndDoesNotTouchBackend()
    {
        _runtime.AddTexture("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(
            () => AssetAccessorApi.SearchVisualCatalog(null!));

        Assert.Equal("textFilter", exception.ParamName);
        Assert.Equal(0, _runtime.DiscoveryCalls);
        Assert.Equal(0, _runtime.LivenessCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.True(record.IsMisuse);
        Assert.Equal(AssetFailureReason.None, record.Reason);
        Assert.Contains("textFilter", record.Message);

        _diagnostics.Clear();
        ArgumentNullException filtered = Assert.Throws<ArgumentNullException>(
            () => AssetAccessorApi.SearchVisualCatalog(null!, VisualAssetKind.Texture));
        Assert.Equal("textFilter", filtered.ParamName);
        Assert.Equal(0, _runtime.DiscoveryCalls);
        Assert.Single(_diagnostics.Records);
    }

    [Fact]
    public void UndefinedKindValuesRaiseMisuseExceptionsLogsAndDoNotTouchBackend()
    {
        _runtime.AddTexture("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        VisualAssetKind[] invalidKinds =
        {
            (VisualAssetKind)(-1),
            (VisualAssetKind)2,
            (VisualAssetKind)99
        };
        foreach (VisualAssetKind kind in invalidKinds)
        {
            ArgumentOutOfRangeException catalogException = Assert.Throws<ArgumentOutOfRangeException>(
                () => AssetAccessorApi.GetVisualCatalog(kind));
            Assert.Equal("kind", catalogException.ParamName);
            DiagnosticRecord catalogRecord = Assert.Single(_diagnostics.Records);
            Assert.True(catalogRecord.IsMisuse);
            Assert.Equal(AssetFailureReason.None, catalogRecord.Reason);
            _diagnostics.Clear();

            ArgumentOutOfRangeException searchException = Assert.Throws<ArgumentOutOfRangeException>(
                () => AssetAccessorApi.SearchVisualCatalog(string.Empty, kind));
            Assert.Equal("kindFilter", searchException.ParamName);
            DiagnosticRecord searchRecord = Assert.Single(_diagnostics.Records);
            Assert.True(searchRecord.IsMisuse);
            Assert.Equal(AssetFailureReason.None, searchRecord.Reason);
            _diagnostics.Clear();
        }

        Assert.Equal(0, _runtime.DiscoveryCalls);
        Assert.Equal(0, _runtime.LivenessCalls);
    }

    [Fact]
    public void CatalogLoggingFailureDoesNotChangeCatalogOrSearchSemantics()
    {
        _runtime.AddTexture("Known");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        _diagnostics.ThrowOnWrite = true;

        Assert.Equal(new[] { "texture:Known" }, Identifiers(AssetAccessorApi.GetVisualCatalog()));
        AssetResult<VisualCatalogEntry[]> search = AssetAccessorApi.SearchVisualCatalog("Missing");
        Assert.True(search.IsSuccess);
        Assert.Empty(search.Value);
        _runtime.ThrowOnDiscovery = true;
        Assert.Equal(AssetFailureReason.BackendFailure, AssetAccessorApi.GetVisualCatalog().FailureReason);
    }

    private static string[] Identifiers(AssetResult<VisualCatalogEntry[]> result)
    {
        Assert.True(result.IsSuccess, result.Diagnostic);
        return Array.ConvertAll(result.Value, entry => entry.Identifier);
    }

    private static void AssertEntry(
        AssetResult<VisualCatalogEntry[]> result,
        string identifier,
        VisualAssetKind kind,
        bool isAmbiguous)
    {
        Assert.True(result.IsSuccess, result.Diagnostic);
        VisualCatalogEntry[] matches = Array.FindAll(result.Value, entry => entry.Identifier == identifier);
        VisualCatalogEntry entry = Assert.Single(matches);
        Assert.Equal(kind, entry.Kind);
        Assert.Equal(isAmbiguous, entry.IsAmbiguous);
    }

    private static void AssertNotReady(AssetResult<VisualCatalogEntry[]> result)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(AssetFailureReason.NotReady, result.FailureReason);
        Assert.Null(result.Value);
        Assert.False(string.IsNullOrWhiteSpace(result.Diagnostic));
    }

    private static void AssertBackendFailure(AssetResult<VisualCatalogEntry[]> result)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(AssetFailureReason.BackendFailure, result.FailureReason);
        Assert.Null(result.Value);
        Assert.False(string.IsNullOrWhiteSpace(result.Diagnostic));
    }
}
