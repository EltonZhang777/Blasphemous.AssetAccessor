using Blasphemous.AssetAccessor.Internal;
using System;
using System.Linq;
using System.Threading;
using Xunit;

namespace Blasphemous.AssetAccessor.Tests;

public sealed class AudioEventCatalogTests : IDisposable
{
    private readonly FakeAssetRuntime _runtime = new FakeAssetRuntime();
    private readonly RecordingDiagnostics _diagnostics = new RecordingDiagnostics();

    public AudioEventCatalogTests()
    {
        AssetAccessorService.ResetForTests();
    }

    public void Dispose()
    {
        AssetAccessorService.ResetForTests();
    }

    [Fact]
    public void UnifiedCatalogIncludesLoadedAudioAndVisualsInDeterministicOrdinalOrder()
    {
        FakeAudioBank music = _runtime.AddAudioBank("Music");
        FakeAudioBank master = _runtime.AddAudioBank("Master");
        _runtime.AddAudioEvent(music, "event:/Zeta/Last", "event-zeta", CreateMetadata());
        _runtime.AddAudioEvent(music, "event:/Alpha/First", "event-alpha", CreateMetadata());
        _runtime.AddAudioEvent(music, "event:/Alpha/First", "event-alpha", CreateMetadata());
        _runtime.AddAudioEvent(music, "event:/Duplicate", "event-duplicate-music", CreateMetadata());
        _runtime.AddAudioEvent(master, "event:/Duplicate", "event-duplicate-master", CreateMetadata());
        _runtime.AddSprite("Beta");
        _runtime.AddTexture("Zeta");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<AssetCatalogEntry[]> result = AssetAccessorApi.GetCatalog();

        Assert.True(result.IsSuccess, result.Diagnostic);
        Assert.Equal(1, _runtime.AudioDiscoveryCalls);
        Assert.Equal(1, _runtime.DiscoveryCalls);
        Assert.Empty(_diagnostics.Records);
        Assert.Equal(
            new[]
            {
                "AudioEvent|fmod-event:event:/Alpha/First|False",
                "AudioEvent|fmod-event:event:/Duplicate|True",
                "AudioEvent|fmod-event:event:/Zeta/Last|False",
                "Sprite|sprite:Beta|False",
                "Texture|texture:Zeta|False",
            },
            result.Value.Select(entry => entry.Kind + "|" + entry.Identifier + "|" + entry.IsAmbiguous).ToArray());
    }

    [Fact]
    public void KindFiltersAndSearchUseOnlyTheRequiredRuntimeAndNeverChangeCanonicalIdentifiers()
    {
        FakeAudioBank music = _runtime.AddAudioBank("Music");
        FakeAudioBank ui = _runtime.AddAudioBank("UI");
        _runtime.AddAudioEvent(music, "event:/Music/MainTheme", "event-theme", CreateMetadata());
        _runtime.AddAudioEvent(ui, "event:/UI/Confirm", "event-confirm", CreateMetadata());
        _runtime.AddSprite("Hero");
        _runtime.AddTexture("Wall");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<AssetCatalogEntry[]> audio = AssetAccessorApi.GetCatalog(AssetKind.AudioEvent);
        Assert.True(audio.IsSuccess, audio.Diagnostic);
        Assert.Equal(
            new[] { "fmod-event:event:/Music/MainTheme", "fmod-event:event:/UI/Confirm" },
            audio.Value.Select(entry => entry.Identifier).ToArray());
        Assert.Equal(1, _runtime.AudioDiscoveryCalls);
        Assert.Equal(0, _runtime.DiscoveryCalls);

        AssetResult<AssetCatalogEntry[]> sprite = AssetAccessorApi.GetCatalog(AssetKind.Sprite);
        Assert.True(sprite.IsSuccess, sprite.Diagnostic);
        Assert.Equal("sprite:Hero", Assert.Single(sprite.Value).Identifier);
        Assert.Equal(1, _runtime.AudioDiscoveryCalls);
        Assert.Equal(1, _runtime.DiscoveryCalls);

        AssetResult<AssetCatalogEntry[]> texture = AssetAccessorApi.GetCatalog(AssetKind.Texture);
        Assert.True(texture.IsSuccess, texture.Diagnostic);
        Assert.Equal("texture:Wall", Assert.Single(texture.Value).Identifier);
        Assert.Equal(1, _runtime.AudioDiscoveryCalls);
        Assert.Equal(2, _runtime.DiscoveryCalls);

        AssetResult<AssetCatalogEntry[]> searchAudio = AssetAccessorApi.SearchCatalog("event:/Music");
        Assert.True(searchAudio.IsSuccess, searchAudio.Diagnostic);
        Assert.Equal("fmod-event:event:/Music/MainTheme", Assert.Single(searchAudio.Value).Identifier);
        Assert.Equal(2, _runtime.AudioDiscoveryCalls);
        Assert.Equal(3, _runtime.DiscoveryCalls);

        AssetResult<AssetCatalogEntry[]> caseMismatch = AssetAccessorApi.SearchCatalog("EVENT:/MUSIC");
        Assert.True(caseMismatch.IsSuccess, caseMismatch.Diagnostic);
        Assert.Empty(caseMismatch.Value);

        AssetResult<AssetCatalogEntry[]> kindConstrained = AssetAccessorApi.SearchCatalog("Hero", AssetKind.Sprite);
        Assert.True(kindConstrained.IsSuccess, kindConstrained.Diagnostic);
        Assert.Equal("sprite:Hero", Assert.Single(kindConstrained.Value).Identifier);
        int audioCallsAfterKindSearch = _runtime.AudioDiscoveryCalls;
        AssetResult<AssetCatalogEntry[]> audioSearch = AssetAccessorApi.SearchCatalog("fmod-event:", AssetKind.AudioEvent);
        Assert.True(audioSearch.IsSuccess, audioSearch.Diagnostic);
        Assert.Equal(2, audioSearch.Value.Length);
        Assert.Equal(audioCallsAfterKindSearch + 1, _runtime.AudioDiscoveryCalls);

        AssetResult<AssetCatalogEntry[]> all = AssetAccessorApi.SearchCatalog(string.Empty);
        Assert.True(all.IsSuccess, all.Diagnostic);
        Assert.Equal(4, all.Value.Length);
        all.Value[0] = all.Value[1];
        AssetResult<AssetCatalogEntry[]> next = AssetAccessorApi.GetCatalog(AssetKind.AudioEvent);
        Assert.True(next.IsSuccess, next.Diagnostic);
        Assert.Equal(
            new[] { "fmod-event:event:/Music/MainTheme", "fmod-event:event:/UI/Confirm" },
            next.Value.Select(entry => entry.Identifier).ToArray());
        Assert.Empty(_diagnostics.Records);
    }

    [Fact]
    public void AudioCatalogSkipsUnusableEntriesAndMarksDistinctEventsInOneBankAmbiguous()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(bank, "event:/Music/MainTheme", "event-theme", CreateMetadata());
        _runtime.AddAudioEvent(bank, "event:/Music/MainTheme", "event-theme", CreateMetadata());
        _runtime.AddAudioEvent(bank, "event:/Music/Duplicate", "event-one", CreateMetadata());
        _runtime.AddAudioEvent(bank, "event:/Music/Duplicate", "event-two", CreateMetadata());
        _runtime.AddAudioEvent(bank, "snapshot:/Mix", "event-snapshot", CreateMetadata());
        _runtime.AddAudioEvent(bank, "event:Music", "event-malformed-prefix", CreateMetadata());
        _runtime.AddAudioEvent(bank, "event:/", "event-empty", CreateMetadata());
        _runtime.AddAudioEvent(bank, "event:/Music/Trailing ", "event-trailing-space", CreateMetadata());
        _runtime.AddAudioEvent(bank, "event:/Music/NullMetadata", "event-null-metadata", null!);
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<AssetCatalogEntry[]> catalog = AssetAccessorApi.GetCatalog(AssetKind.AudioEvent);
        AssetResult<AudioEventResource> lookup = AssetAccessorApi.GetAudioEvent("fmod-event:event:/Music/MainTheme");

        Assert.True(catalog.IsSuccess, catalog.Diagnostic);
        Assert.Equal(
            new[]
            {
                "fmod-event:event:/Music/Duplicate|True",
                "fmod-event:event:/Music/MainTheme|False",
            },
            catalog.Value.Select(entry => entry.Identifier + "|" + entry.IsAmbiguous).ToArray());
        Assert.True(lookup.IsSuccess, lookup.Diagnostic);
        Assert.Equal(0, _runtime.LivenessCalls);
        Assert.Equal(0, _runtime.DiscoveryCalls);
        Assert.Empty(_diagnostics.Records);
    }

    [Fact]
    public void VisualOnlyCatalogAndSearchRemainVisualOnlyWhenAudioBanksAreLoaded()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(bank, "event:/Music/MainTheme", "event-theme", CreateMetadata());
        _runtime.AddTexture("Wall");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<VisualCatalogEntry[]> catalog = AssetAccessorApi.GetVisualCatalog();
        AssetResult<VisualCatalogEntry[]> search = AssetAccessorApi.SearchVisualCatalog("fmod-event:");

        Assert.True(catalog.IsSuccess, catalog.Diagnostic);
        Assert.Equal("texture:Wall", Assert.Single(catalog.Value).Identifier);
        Assert.True(search.IsSuccess, search.Diagnostic);
        Assert.Empty(search.Value);
        Assert.Equal(0, _runtime.AudioDiscoveryCalls);
        Assert.Equal(2, _runtime.DiscoveryCalls);
        Assert.Empty(_diagnostics.Records);
    }

    [Fact]
    public void InvalidCatalogArgumentsAreMisuseBeforeDiscovery()
    {
        _runtime.AddAudioBank("Music");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        ArgumentOutOfRangeException kind = Assert.Throws<ArgumentOutOfRangeException>(
            () => AssetAccessorApi.GetCatalog((AssetKind)999));
        ArgumentNullException text = Assert.Throws<ArgumentNullException>(
            () => AssetAccessorApi.SearchCatalog(null!));
        ArgumentOutOfRangeException filter = Assert.Throws<ArgumentOutOfRangeException>(
            () => AssetAccessorApi.SearchCatalog("x", (AssetKind)999));

        Assert.Equal("kind", kind.ParamName);
        Assert.Equal("textFilter", text.ParamName);
        Assert.Equal("kindFilter", filter.ParamName);
        Assert.Equal(0, _runtime.AudioDiscoveryCalls);
        Assert.Equal(0, _runtime.DiscoveryCalls);
        Assert.Equal(3, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record => Assert.True(record.IsMisuse));
    }

    [Fact]
    public void CatalogDiscoveryFailuresAreDeterministicBackendFailuresWithoutPartialSnapshots()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(bank, "event:/Music/MainTheme", "event-theme", CreateMetadata());
        _runtime.AddTexture("Wall");
        _runtime.ThrowOnAudioDiscovery = true;
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<AssetCatalogEntry[]> failed = AssetAccessorApi.GetCatalog();
        _runtime.ThrowOnAudioDiscovery = false;
        _runtime.ReturnNullOnAudioDiscovery = true;
        AssetResult<AssetCatalogEntry[]> nullResult = AssetAccessorApi.GetCatalog(AssetKind.AudioEvent);
        _runtime.ReturnNullOnAudioDiscovery = false;
        _runtime.ThrowOnDiscovery = true;
        AssetResult<AssetCatalogEntry[]> audioStillAvailable =
            AssetAccessorApi.GetCatalog(AssetKind.AudioEvent);
        AssetResult<AssetCatalogEntry[]> visualFailed = AssetAccessorApi.GetCatalog(AssetKind.Texture);

        Assert.Equal(AssetFailureReason.BackendFailure, failed.FailureReason);
        Assert.Null(failed.Value);
        Assert.Contains("Audio event discovery failed with InvalidOperationException", failed.Diagnostic);
        Assert.Equal(AssetFailureReason.BackendFailure, nullResult.FailureReason);
        Assert.Contains("Audio event discovery returned no result collection.", nullResult.Diagnostic);
        Assert.True(audioStillAvailable.IsSuccess, audioStillAvailable.Diagnostic);
        Assert.Equal("fmod-event:event:/Music/MainTheme", Assert.Single(audioStillAvailable.Value).Identifier);
        Assert.Equal(AssetFailureReason.BackendFailure, visualFailed.FailureReason);
        Assert.Contains("Visual discovery failed with InvalidOperationException", visualFailed.Diagnostic);
        Assert.Equal(3, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record =>
        {
            Assert.Equal(AssetFailureReason.BackendFailure, record.Reason);
            Assert.False(record.IsMisuse);
        });
    }

    private static AudioEventMetadata CreateMetadata()
    {
        return new AudioEventMetadata(
            Array.Empty<AudioEventParameterDefinition>(),
            new AudioEventCapabilities(true, true, false, false));
    }
}
