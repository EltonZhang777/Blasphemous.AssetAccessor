using Blasphemous.AssetAccessor.Internal;
using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using Xunit;

namespace Blasphemous.AssetAccessor.Tests;

public sealed class AudioEventLifecycleTests : IDisposable
{
    private const string EventPath = "event:/Music/MainTheme";
    private const string Identifier = "fmod-event:" + EventPath;

    private readonly FakeAssetRuntime _runtime = new FakeAssetRuntime();
    private readonly RecordingDiagnostics _diagnostics = new RecordingDiagnostics();

    public AudioEventLifecycleTests()
    {
        AssetAccessorService.ResetForTests();
    }

    public void Dispose()
    {
        AssetAccessorService.ResetForTests();
    }

    [Fact]
    public void UnloadAndReloadPermanentlyInvalidateResourceAndMetadataEvenAfterResolvingAgain()
    {
        FakeAudioBank original = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(
            original,
            EventPath,
            "event-main-theme",
            CreateMetadata(new AudioEventParameterDefinition("Intensity", 0f, 1f, 0.25f)));
        Initialize();

        AudioEventResource first = AssetAccessorApi.GetAudioEvent(Identifier).Value;
        Assert.True(first.GetMetadata().IsSuccess);

        _runtime.RemoveAudioBank(original);
        AssetResult<AudioEventResource> unloadedLookup = AssetAccessorApi.GetAudioEvent(Identifier);
        AssetResult<AudioEventMetadata> unloadedMetadata = first.GetMetadata();
        AssetResult<AudioEventMetadata> repeatedMetadata = first.GetMetadata();

        Assert.Equal(AssetFailureReason.Unavailable, unloadedLookup.FailureReason);
        Assert.Null(unloadedLookup.Value);
        Assert.Equal(AssetFailureReason.Unavailable, unloadedMetadata.FailureReason);
        Assert.Null(unloadedMetadata.Value);
        Assert.Equal(AssetFailureReason.Unavailable, repeatedMetadata.FailureReason);
        Assert.Equal(Identifier, first.Identifier);
        Assert.Equal(EventPath, first.EventPath);

        FakeAudioBank reloaded = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(
            reloaded,
            EventPath,
            "event-main-theme",
            CreateMetadata(new AudioEventParameterDefinition("Intensity", 0f, 1f, 0.75f)));

        AssetResult<AudioEventResource> secondLookup = AssetAccessorApi.GetAudioEvent(Identifier);
        AssetResult<AudioEventMetadata> oldAfterReload = first.GetMetadata();

        Assert.True(secondLookup.IsSuccess, secondLookup.Diagnostic);
        Assert.NotSame(first, secondLookup.Value);
        Assert.Equal(EventPath, secondLookup.Value.EventPath);
        Assert.Equal(AssetFailureReason.Unavailable, oldAfterReload.FailureReason);

        AssetResult<AudioEventMetadata> newMetadata = secondLookup.Value.GetMetadata();
        Assert.True(newMetadata.IsSuccess, newMetadata.Diagnostic);
        Assert.Equal(0.75f, Assert.Single(newMetadata.Value.ParameterDefinitions).DefaultValue);

        _runtime.RemoveAudioBank(reloaded);
        Assert.Equal(AssetFailureReason.Unavailable, secondLookup.Value.GetMetadata().FailureReason);
        Assert.Equal(AssetFailureReason.Unavailable, first.GetMetadata().FailureReason);
        Assert.Equal(AssetFailureReason.Unavailable, AssetAccessorApi.GetAudioEvent(Identifier).FailureReason);
        Assert.Equal(7, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record =>
        {
            Assert.Equal(AssetFailureReason.Unavailable, record.Reason);
            Assert.False(record.IsMisuse);
            Assert.Contains(Identifier, record.Message);
        });
    }

    [Fact]
    public void AmbiguousLookupDoesNotPrimeUnavailableAndMissingRemainsMissingUntilResolved()
    {
        FakeAudioBank first = _runtime.AddAudioBank("First");
        FakeAudioBank second = _runtime.AddAudioBank("Second");
        _runtime.AddAudioEvent(first, EventPath, "event-theme", CreateMetadata());
        _runtime.AddAudioEvent(second, EventPath, "event-theme", CreateMetadata());
        Initialize();

        AssetResult<AudioEventResource> ambiguous = AssetAccessorApi.GetAudioEvent(Identifier);
        _runtime.RemoveAudioBank(first);
        _runtime.RemoveAudioBank(second);
        AssetResult<AudioEventResource> removedBeforeResolution = AssetAccessorApi.GetAudioEvent(Identifier);
        FakeAudioBank replacement = _runtime.AddAudioBank("Replacement");
        _runtime.AddAudioEvent(replacement, EventPath, "event-theme", CreateMetadata());
        AssetResult<AudioEventResource> resolved = AssetAccessorApi.GetAudioEvent(Identifier);
        _runtime.RemoveAudioBank(replacement);
        AssetResult<AudioEventResource> removedAfterResolution = AssetAccessorApi.GetAudioEvent(Identifier);

        Assert.Equal(AssetFailureReason.Ambiguous, ambiguous.FailureReason);
        Assert.Equal(AssetFailureReason.Missing, removedBeforeResolution.FailureReason);
        Assert.True(resolved.IsSuccess, resolved.Diagnostic);
        Assert.Equal(AssetFailureReason.Unavailable, removedAfterResolution.FailureReason);
        Assert.Equal(3, _diagnostics.Records.Length);
        Assert.Equal(
            new[]
            {
                AssetFailureReason.Ambiguous,
                AssetFailureReason.Missing,
                AssetFailureReason.Unavailable,
            },
            _diagnostics.Records.Select(record => record.Reason).ToArray());
    }

    [Fact]
    public void AudioDiscoveryFailuresDuringLookupAndMetadataChecksStayBackendFailures()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(bank, EventPath, "event-theme", CreateMetadata());
        Initialize();
        AudioEventResource resource = AssetAccessorApi.GetAudioEvent(Identifier).Value;

        _runtime.ThrowOnAudioDiscovery = true;
        AssetResult<AudioEventResource> thrownLookup = AssetAccessorApi.GetAudioEvent(Identifier);
        AssetResult<AudioEventMetadata> thrownMetadata = resource.GetMetadata();
        _runtime.ThrowOnAudioDiscovery = false;
        _runtime.ReturnNullOnAudioDiscovery = true;
        AssetResult<AudioEventResource> nullLookup = AssetAccessorApi.GetAudioEvent(Identifier);
        AssetResult<AudioEventMetadata> nullMetadata = resource.GetMetadata();
        _runtime.ReturnNullOnAudioDiscovery = false;
        AssetResult<AudioEventResource> recoveredLookup = AssetAccessorApi.GetAudioEvent(Identifier);
        AssetResult<AudioEventMetadata> recoveredMetadata = resource.GetMetadata();

        Assert.Equal(AssetFailureReason.BackendFailure, thrownLookup.FailureReason);
        Assert.Equal(AssetFailureReason.BackendFailure, thrownMetadata.FailureReason);
        Assert.Contains("Audio event discovery failed with InvalidOperationException", thrownLookup.Diagnostic);
        Assert.Contains("GetAudioEventMetadata failed (BackendFailure)", thrownMetadata.Diagnostic);
        Assert.Equal(AssetFailureReason.BackendFailure, nullLookup.FailureReason);
        Assert.Equal(AssetFailureReason.BackendFailure, nullMetadata.FailureReason);
        Assert.Contains("Audio event discovery returned no result collection.", nullLookup.Diagnostic);
        Assert.True(recoveredLookup.IsSuccess, recoveredLookup.Diagnostic);
        Assert.True(recoveredMetadata.IsSuccess, recoveredMetadata.Diagnostic);
        Assert.Equal(7, _runtime.AudioDiscoveryCalls);
        Assert.Equal(0, _runtime.DiscoveryCalls);
        Assert.Equal(0, _runtime.LivenessCalls);
        Assert.Equal(4, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record =>
        {
            Assert.Equal(AssetFailureReason.BackendFailure, record.Reason);
            Assert.False(record.IsMisuse);
        });
    }

    [Fact]
    public void DisposedOwnerMakesExistingResourcesAndLookupsNotReady()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(bank, EventPath, "event-theme", CreateMetadata());
        Initialize();
        AudioEventResource first = AssetAccessorApi.GetAudioEvent(Identifier).Value;

        AssetAccessorService.Shutdown();
        AssetResult<AudioEventMetadata> staleMetadata = first.GetMetadata();
        AssetResult<AudioEventResource> lookup = AssetAccessorApi.GetAudioEvent(Identifier);

        Assert.Equal(AssetFailureReason.NotReady, staleMetadata.FailureReason);
        Assert.Equal(AssetFailureReason.NotReady, lookup.FailureReason);
        Assert.Null(staleMetadata.Value);
        Assert.Null(lookup.Value);
        Assert.Equal(1, _runtime.AudioDiscoveryCalls);
        Assert.Equal(2, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record => Assert.Equal(AssetFailureReason.NotReady, record.Reason));

        Initialize();
        AudioEventResource replacement = AssetAccessorApi.GetAudioEvent(Identifier).Value;
        Assert.True(replacement.GetMetadata().IsSuccess);
        Assert.Equal(AssetFailureReason.NotReady, first.GetMetadata().FailureReason);
    }

    [Fact]
    public void WrongThreadLookupAndMetadataQueryNeverTouchTheBackend()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(bank, EventPath, "event-theme", CreateMetadata());
        Initialize();
        AudioEventResource resource = AssetAccessorApi.GetAudioEvent(Identifier).Value;
        AssetResult<AudioEventResource> threadLookup = null!;
        AssetResult<AudioEventMetadata> threadMetadata = null!;

        Thread worker = new Thread(() =>
        {
            threadLookup = AssetAccessorApi.GetAudioEvent(Identifier);
            threadMetadata = resource.GetMetadata();
        });
        worker.Start();
        worker.Join();

        Assert.Equal(AssetFailureReason.WrongThread, threadLookup.FailureReason);
        Assert.Equal(AssetFailureReason.WrongThread, threadMetadata.FailureReason);
        Assert.Equal(1, _runtime.AudioDiscoveryCalls);
        Assert.Equal(0, _runtime.DiscoveryCalls);
        Assert.Equal(2, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record => Assert.Equal(AssetFailureReason.WrongThread, record.Reason));
        Assert.True(resource.GetMetadata().IsSuccess);
    }

    [Fact]
    public void PublicAudioTypesDoNotExposeInternalOrFmodHandleTypes()
    {
        Type[] publicAudioTypes =
        {
            typeof(AudioEventResource),
            typeof(AudioEventMetadata),
            typeof(AudioEventParameterDefinition),
            typeof(AudioEventCapabilities),
            typeof(AudioPlaybackHandle),
            typeof(AudioPlaybackState),
        };

        foreach (Type type in publicAudioTypes)
        {
            Assert.True(type.IsPublic);
            foreach (MemberInfo member in type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                Assert.DoesNotContain("FMOD", member.ToString()!, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Internal", member.ToString()!, StringComparison.Ordinal);
            }

            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                Assert.DoesNotContain("FMOD", property.PropertyType.FullName ?? property.PropertyType.Name, StringComparison.OrdinalIgnoreCase);
                Assert.False(property.PropertyType.IsNotPublic, property.Name + " exposes a non-public implementation type.");
            }

            Assert.DoesNotContain(
                type.GetConstructors(BindingFlags.Public | BindingFlags.Instance),
                constructor => constructor.GetParameters().Length > 0);
        }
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
}
