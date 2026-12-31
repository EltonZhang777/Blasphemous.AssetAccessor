using Blasphemous.AssetAccessor.Internal;
using System;
using System.Threading;
using Xunit;

namespace Blasphemous.AssetAccessor.Tests;

public sealed class AudioEventLookupTests : IDisposable
{
    private const string EventPath = "event:/Music/MainTheme";
    private const string Identifier = "fmod-event:" + EventPath;

    private readonly FakeAssetRuntime _runtime = new FakeAssetRuntime();
    private readonly RecordingDiagnostics _diagnostics = new RecordingDiagnostics();

    public AudioEventLookupTests()
    {
        AssetAccessorService.ResetForTests();
    }

    public void Dispose()
    {
        AssetAccessorService.ResetForTests();
    }

    [Fact]
    public void KnownEventResolvesWithEventDefinedParametersAndSupportedCapabilities()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Master");
        _runtime.AddAudioEvent(
            bank,
            EventPath,
            "event-main-theme",
            CreateMetadata(
                new AudioEventParameterDefinition("Intensity", 0f, 1f, 0.25f),
                new AudioEventParameterDefinition("Layer", 1f, 4f, 2f),
                supportsVolume: true,
                supportsPitch: true,
                supports3D: true,
                supportsParameters: true));
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<AudioEventResource> result = AssetAccessorApi.GetAudioEvent(Identifier);

        Assert.True(result.IsSuccess, result.Diagnostic);
        Assert.Equal(AssetFailureReason.None, result.FailureReason);
        Assert.Equal(string.Empty, result.Diagnostic);
        Assert.NotNull(result.Value);
        Assert.Equal(Identifier, result.Value.Identifier);
        Assert.Equal(EventPath, result.Value.EventPath);
        AssetResult<AudioEventMetadata> metadataResult = result.Value.GetMetadata();
        Assert.True(metadataResult.IsSuccess, metadataResult.Diagnostic);
        AudioEventMetadata metadata = metadataResult.Value;
        Assert.Equal(2, metadata.ParameterDefinitions.Length);
        Assert.Equal("Intensity", metadata.ParameterDefinitions[0].Name);
        Assert.Equal(0f, metadata.ParameterDefinitions[0].Minimum);
        Assert.Equal(1f, metadata.ParameterDefinitions[0].Maximum);
        Assert.Equal(0.25f, metadata.ParameterDefinitions[0].DefaultValue);
        Assert.Equal("Layer", metadata.ParameterDefinitions[1].Name);
        Assert.True(metadata.Capabilities.SupportsVolume);
        Assert.True(metadata.Capabilities.SupportsPitch);
        Assert.True(metadata.Capabilities.Supports3D);
        Assert.True(metadata.Capabilities.SupportsParameters);
        // The lookup and the metadata query each rediscover current loaded bank generations.
        Assert.Equal(2, _runtime.AudioDiscoveryCalls);
        Assert.Equal(0, _runtime.DiscoveryCalls);
        Assert.Empty(_diagnostics.Records);
    }

    [Fact]
    public void EventsFromEveryCurrentlyLoadedBankAreAddressable()
    {
        FakeAudioBank master = _runtime.AddAudioBank("Master");
        FakeAudioBank music = _runtime.AddAudioBank("Music");
        _runtime.AddAudioEvent(master, "event:/UI/Confirm", "event-confirm", CreateMetadata());
        _runtime.AddAudioEvent(music, EventPath, "event-main-theme", CreateMetadata());
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<AudioEventResource> first = AssetAccessorApi.GetAudioEvent("fmod-event:event:/UI/Confirm");
        AssetResult<AudioEventResource> second = AssetAccessorApi.GetAudioEvent(Identifier);

        Assert.True(first.IsSuccess, first.Diagnostic);
        Assert.True(second.IsSuccess, second.Diagnostic);
        Assert.Equal("event:/UI/Confirm", first.Value.EventPath);
        Assert.Equal(EventPath, second.Value.EventPath);
        Assert.Equal(2, _runtime.AudioDiscoveryCalls);
        Assert.Empty(_diagnostics.Records);
    }

    [Fact]
    public void UnsupportedCapabilitiesStayUnsupportedAndNoParameterSupportIsInvented()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Master");
        _runtime.AddAudioEvent(
            bank,
            EventPath,
            "event-2d",
            CreateMetadata(
                supportsVolume: true,
                supportsPitch: true,
                supports3D: false,
                supportsParameters: false));
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<AudioEventResource> result = AssetAccessorApi.GetAudioEvent(Identifier);

        Assert.True(result.IsSuccess, result.Diagnostic);
        AssetResult<AudioEventMetadata> metadataResult = result.Value.GetMetadata();
        Assert.True(metadataResult.IsSuccess, metadataResult.Diagnostic);
        AudioEventMetadata metadata = metadataResult.Value;
        Assert.Empty(metadata.ParameterDefinitions);
        Assert.True(metadata.Capabilities.SupportsVolume);
        Assert.True(metadata.Capabilities.SupportsPitch);
        Assert.False(metadata.Capabilities.Supports3D);
        Assert.False(metadata.Capabilities.SupportsParameters);
    }

    [Fact]
    public void MetadataCopiesCannotMutateTheResolvedResourceSnapshot()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Master");
        _runtime.AddAudioEvent(
            bank,
            EventPath,
            "event-main-theme",
            CreateMetadata(
                new AudioEventParameterDefinition("Intensity", 0f, 1f, 0.25f),
                supportsVolume: true,
                supportsPitch: true,
                supports3D: false,
                supportsParameters: true));
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);
        AudioEventResource resource = AssetAccessorApi.GetAudioEvent(Identifier).Value;

        AudioEventMetadata first = resource.GetMetadata().Value;
        first.ParameterDefinitions[0] = new AudioEventParameterDefinition("Changed", 0f, 1f, 1f);
        AudioEventMetadata second = resource.GetMetadata().Value;

        Assert.Single(second.ParameterDefinitions);
        Assert.Equal("Intensity", second.ParameterDefinitions[0].Name);
    }

    [Fact]
    public void NoCurrentEventFailsAsMissingAndLogsDiagnostic()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Master");
        _runtime.AddAudioEvent(bank, "event:/UI/Other", "event-other", CreateMetadata());
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<AudioEventResource> result = AssetAccessorApi.GetAudioEvent(Identifier);

        Assert.False(result.IsSuccess);
        Assert.Equal(AssetFailureReason.Missing, result.FailureReason);
        Assert.Null(result.Value);
        Assert.Equal(1, _runtime.AudioDiscoveryCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.Missing, record.Reason);
        Assert.False(record.IsMisuse);
        Assert.Contains(Identifier, record.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData(EventPath)]
    [InlineData("fmod-event:")]
    [InlineData("fmod-event:event:/")]
    [InlineData("fmod-event:Music/MainTheme")]
    [InlineData("fmod-event:snapshot:/Mix")]
    [InlineData("fmod-event:event:Music")]
    [InlineData("FMOD-EVENT:event:/Music/MainTheme")]
    [InlineData(" fmod-event:event:/Music/MainTheme")]
    [InlineData("fmod-event:event:/Music/MainTheme ")]
    [InlineData("texture:Known")]
    [InlineData("sprite:Known")]
    [InlineData("other:event:/Music/MainTheme")]
    public void MalformedAndWrongKindIdentifiersFailInvalidWithoutTouchingBackend(string identifier)
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Master");
        _runtime.AddAudioEvent(bank, EventPath, "event-main-theme", CreateMetadata());
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<AudioEventResource> result = AssetAccessorApi.GetAudioEvent(identifier);

        Assert.False(result.IsSuccess);
        Assert.Equal(AssetFailureReason.InvalidIdentifier, result.FailureReason);
        Assert.Null(result.Value);
        Assert.False(string.IsNullOrWhiteSpace(result.Diagnostic));
        Assert.Equal(0, _runtime.AudioDiscoveryCalls);
        Assert.Equal(0, _runtime.DiscoveryCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.Equal(AssetFailureReason.InvalidIdentifier, record.Reason);
        Assert.False(record.IsMisuse);
        Assert.Contains(identifier, record.Message);
    }

    [Fact]
    public void NullIdentifierRaisesMisuseExceptionLogsAndDoesNotTouchBackend()
    {
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(
            () => AssetAccessorApi.GetAudioEvent(null!));

        Assert.Equal("identifier", exception.ParamName);
        Assert.Equal(0, _runtime.AudioDiscoveryCalls);
        DiagnosticRecord record = Assert.Single(_diagnostics.Records);
        Assert.True(record.IsMisuse);
        Assert.Equal(AssetFailureReason.None, record.Reason);
    }

    [Fact]
    public void LookupRediscoversCurrentEventsWithoutPrimingAMissingResult()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Master");
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<AudioEventResource> missing = AssetAccessorApi.GetAudioEvent(Identifier);
        _runtime.AddAudioEvent(bank, EventPath, "event-main-theme", CreateMetadata());
        AssetResult<AudioEventResource> resolved = AssetAccessorApi.GetAudioEvent(Identifier);

        Assert.Equal(AssetFailureReason.Missing, missing.FailureReason);
        Assert.True(resolved.IsSuccess, resolved.Diagnostic);
        Assert.Equal(2, _runtime.AudioDiscoveryCalls);
        Assert.Single(_diagnostics.Records);
    }

    [Fact]
    public void RepeatedDiscoveryEntriesOfTheSameLoadedEventAreNotAmbiguous()
    {
        FakeAudioBank bank = _runtime.AddAudioBank("Master");
        _runtime.AddAudioEvent(bank, EventPath, "event-main-theme", CreateMetadata());
        _runtime.AddAudioEvent(bank, EventPath, "event-main-theme", CreateMetadata());
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<AudioEventResource> result = AssetAccessorApi.GetAudioEvent(Identifier);

        Assert.True(result.IsSuccess, result.Diagnostic);
        Assert.Equal(EventPath, result.Value.EventPath);
        Assert.Empty(_diagnostics.Records);
    }

    [Fact]
    public void DuplicateEventPathsInLoadedBanksFailAsAmbiguousUntilOnlyOneGenerationRemains()
    {
        FakeAudioBank first = _runtime.AddAudioBank("First");
        FakeAudioBank second = _runtime.AddAudioBank("Second");
        _runtime.AddAudioEvent(first, EventPath, "event-first", CreateMetadata());
        _runtime.AddAudioEvent(second, EventPath, "event-second", CreateMetadata());
        AssetAccessorService.Initialize(_runtime, _diagnostics, Thread.CurrentThread.ManagedThreadId);

        AssetResult<AudioEventResource> ambiguous = AssetAccessorApi.GetAudioEvent(Identifier);
        AssetResult<AudioEventResource> repeated = AssetAccessorApi.GetAudioEvent(Identifier);
        _runtime.RemoveAudioBank(second);
        AssetResult<AudioEventResource> unique = AssetAccessorApi.GetAudioEvent(Identifier);

        Assert.Equal(AssetFailureReason.Ambiguous, ambiguous.FailureReason);
        Assert.Equal(AssetFailureReason.Ambiguous, repeated.FailureReason);
        Assert.Null(ambiguous.Value);
        Assert.True(unique.IsSuccess, unique.Diagnostic);
        Assert.Equal(3, _runtime.AudioDiscoveryCalls);
        Assert.Equal(2, _diagnostics.Records.Length);
        Assert.All(_diagnostics.Records, record => Assert.Equal(AssetFailureReason.Ambiguous, record.Reason));
    }

    private static AudioEventMetadata CreateMetadata(
        params AudioEventParameterDefinition[] definitions)
    {
        return new AudioEventMetadata(
            definitions,
            new AudioEventCapabilities(true, true, false, definitions.Length > 0));
    }

    private static AudioEventMetadata CreateMetadata(
        AudioEventParameterDefinition first,
        AudioEventParameterDefinition second,
        bool supportsVolume,
        bool supportsPitch,
        bool supports3D,
        bool supportsParameters)
    {
        return new AudioEventMetadata(
            new[] { first, second },
            new AudioEventCapabilities(supportsVolume, supportsPitch, supports3D, supportsParameters));
    }

    private static AudioEventMetadata CreateMetadata(
        AudioEventParameterDefinition first,
        bool supportsVolume,
        bool supportsPitch,
        bool supports3D,
        bool supportsParameters)
    {
        return new AudioEventMetadata(
            new[] { first },
            new AudioEventCapabilities(supportsVolume, supportsPitch, supports3D, supportsParameters));
    }

    private static AudioEventMetadata CreateMetadata(
        bool supportsVolume,
        bool supportsPitch,
        bool supports3D,
        bool supportsParameters)
    {
        return new AudioEventMetadata(
            Array.Empty<AudioEventParameterDefinition>(),
            new AudioEventCapabilities(supportsVolume, supportsPitch, supports3D, supportsParameters));
    }
}
