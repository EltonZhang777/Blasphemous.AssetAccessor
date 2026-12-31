using Blasphemous.AssetAccessor.Internal;
using System.Collections.Generic;
using Xunit;

namespace Blasphemous.AssetAccessor.Tests;

public sealed class AudioEventMetadataReaderTests
{
    [Fact]
    public void ReadsGameControlledParametersInOrderAndEstablishedCapabilities()
    {
        StubMetadataSource source = new StubMetadataSource
        {
            Count = 3,
            Spatialized = true,
        };
        source.Parameters[0] = Parameter("Intensity", 0f, 100f, 50f);
        source.Parameters[1] = Parameter("IgnoredAutomatic", float.NaN, 1f, 0f);
        source.Parameters[1].IsGameControlled = false;
        source.Parameters[2] = Parameter("State", 0f, 1f, 1f);

        AudioEventMetadata metadata = AudioEventMetadataReader.Read(source);

        AudioEventParameterDefinition[] definitions = metadata.ParameterDefinitions;
        Assert.Equal(2, definitions.Length);
        Assert.Equal("Intensity", definitions[0].Name);
        Assert.Equal(0f, definitions[0].Minimum);
        Assert.Equal(100f, definitions[0].Maximum);
        Assert.Equal(50f, definitions[0].DefaultValue);
        Assert.Equal("State", definitions[1].Name);
        Assert.Equal(0f, definitions[1].Minimum);
        Assert.Equal(1f, definitions[1].Maximum);
        Assert.Equal(1f, definitions[1].DefaultValue);
        Assert.True(metadata.Capabilities.SupportsVolume);
        Assert.True(metadata.Capabilities.SupportsPitch);
        Assert.True(metadata.Capabilities.Supports3D);
        Assert.True(metadata.Capabilities.SupportsParameters);
        Assert.Equal(new[] { 0, 1, 2 }, source.RequestedIndices);
    }

    [Fact]
    public void ParameterCountFailureSuppressesParametersButNotIndependentlyEstablishedSpatialSupport()
    {
        StubMetadataSource source = new StubMetadataSource
        {
            Count = 2,
            CountResult = AudioEventInspectionResult.Failed,
            Spatialized = true,
        };
        source.Parameters[0] = Parameter("Intensity", 0f, 1f, 0.5f);

        AudioEventMetadata metadata = AudioEventMetadataReader.Read(source);

        Assert.Empty(metadata.ParameterDefinitions);
        Assert.True(metadata.Capabilities.SupportsVolume);
        Assert.True(metadata.Capabilities.SupportsPitch);
        Assert.True(metadata.Capabilities.Supports3D);
        Assert.False(metadata.Capabilities.SupportsParameters);
        Assert.Empty(source.RequestedIndices);
    }

    [Fact]
    public void NegativeParameterCountSuppressesParametersAndDoesNotReadEntries()
    {
        StubMetadataSource source = new StubMetadataSource
        {
            Count = -1,
        };

        AudioEventMetadata metadata = AudioEventMetadataReader.Read(source);

        Assert.Empty(metadata.ParameterDefinitions);
        Assert.False(metadata.Capabilities.SupportsParameters);
        Assert.Empty(source.RequestedIndices);
    }

    [Fact]
    public void MidEnumerationFailureDiscardsPartialDefinitions()
    {
        StubMetadataSource source = new StubMetadataSource
        {
            Count = 3,
        };
        source.Parameters[0] = Parameter("Intensity", 0f, 1f, 0.25f);
        source.Parameters[1] = Parameter("State", 0f, 1f, 0f);
        source.Parameters[2] = Parameter("Layer", 1f, 4f, 2f);
        source.IndexResults[1] = AudioEventInspectionResult.Failed;

        AudioEventMetadata metadata = AudioEventMetadataReader.Read(source);

        Assert.Empty(metadata.ParameterDefinitions);
        Assert.True(metadata.Capabilities.SupportsVolume);
        Assert.True(metadata.Capabilities.SupportsPitch);
        Assert.False(metadata.Capabilities.SupportsParameters);
        Assert.Equal(new[] { 0, 1 }, source.RequestedIndices);
    }

    [Theory]
    [InlineData(0, float.NaN)]
    [InlineData(0, float.PositiveInfinity)]
    [InlineData(0, float.NegativeInfinity)]
    [InlineData(1, float.NaN)]
    [InlineData(1, float.PositiveInfinity)]
    [InlineData(1, float.NegativeInfinity)]
    [InlineData(2, float.NaN)]
    [InlineData(2, float.PositiveInfinity)]
    [InlineData(2, float.NegativeInfinity)]
    public void NonFiniteParameterValuesDiscardAllDefinitions(int field, float invalidValue)
    {
        StubMetadataSource source = new StubMetadataSource
        {
            Count = 2,
        };
        source.Parameters[0] = Parameter("Valid", 0f, 1f, 0.5f);
        AudioEventParameterInfo invalid = Parameter("Invalid", 0f, 1f, 0.5f);
        if (field == 0)
        {
            invalid.Minimum = invalidValue;
        }
        else if (field == 1)
        {
            invalid.Maximum = invalidValue;
        }
        else
        {
            invalid.DefaultValue = invalidValue;
        }

        source.Parameters[1] = invalid;

        AudioEventMetadata metadata = AudioEventMetadataReader.Read(source);

        Assert.Empty(metadata.ParameterDefinitions);
        Assert.False(metadata.Capabilities.SupportsParameters);
    }

    [Theory]
    [InlineData(1f, 0f, 0.5f)]
    [InlineData(0f, 1f, 2f)]
    [InlineData(0f, 1f, -0.1f)]
    public void InvalidParameterRangeOrDefaultOutsideRangeIsRejected(
        float minimum,
        float maximum,
        float defaultValue)
    {
        StubMetadataSource source = new StubMetadataSource
        {
            Count = 2,
        };
        source.Parameters[0] = Parameter("Valid", 0f, 1f, 0.5f);
        source.Parameters[1] = Parameter("Invalid", minimum, maximum, defaultValue);

        AudioEventMetadata metadata = AudioEventMetadataReader.Read(source);

        Assert.Empty(metadata.ParameterDefinitions);
        Assert.False(metadata.Capabilities.SupportsParameters);
    }

    [Fact]
    public void BoundaryDefaultsAndEqualBoundsAreAccepted()
    {
        StubMetadataSource source = new StubMetadataSource
        {
            Count = 3,
        };
        source.Parameters[0] = Parameter("AtMinimum", 0f, 1f, 0f);
        source.Parameters[1] = Parameter("AtMaximum", 0f, 1f, 1f);
        source.Parameters[2] = Parameter("Fixed", 2f, 2f, 2f);

        AudioEventMetadata metadata = AudioEventMetadataReader.Read(source);

        Assert.Equal(3, metadata.ParameterDefinitions.Length);
        Assert.True(metadata.Capabilities.SupportsParameters);
    }

    [Fact]
    public void SpatialInspectionFailureIsNotAdvertised()
    {
        StubMetadataSource source = new StubMetadataSource
        {
            Count = 1,
            Spatialized = true,
            SpatialResult = AudioEventInspectionResult.Failed,
        };
        source.Parameters[0] = Parameter("Intensity", 0f, 1f, 0.5f);

        AudioEventMetadata metadata = AudioEventMetadataReader.Read(source);

        Assert.Single(metadata.ParameterDefinitions);
        Assert.True(metadata.Capabilities.SupportsParameters);
        Assert.False(metadata.Capabilities.Supports3D);
    }

    [Fact]
    public void AutomaticOnlyParametersAreNotAdvertisedAsCallerControlled()
    {
        StubMetadataSource source = new StubMetadataSource
        {
            Count = 1,
        };
        source.Parameters[0] = Parameter("ListenerOrientation", 0f, 1f, 0f);
        source.Parameters[0].IsGameControlled = false;

        AudioEventMetadata metadata = AudioEventMetadataReader.Read(source);

        Assert.Empty(metadata.ParameterDefinitions);
        Assert.False(metadata.Capabilities.SupportsParameters);
    }

    private static AudioEventParameterInfo Parameter(
        string name,
        float minimum,
        float maximum,
        float defaultValue)
    {
        return new AudioEventParameterInfo
        {
            IsGameControlled = true,
            Name = name,
            Minimum = minimum,
            Maximum = maximum,
            DefaultValue = defaultValue,
        };
    }

    private sealed class StubMetadataSource : IAudioEventMetadataSource
    {
        public AudioEventInspectionResult CountResult { get; set; } = AudioEventInspectionResult.Ok;

        public int Count { get; set; }

        public Dictionary<int, AudioEventParameterInfo> Parameters { get; } =
            new Dictionary<int, AudioEventParameterInfo>();

        public Dictionary<int, AudioEventInspectionResult> IndexResults { get; } =
            new Dictionary<int, AudioEventInspectionResult>();

        public AudioEventInspectionResult SpatialResult { get; set; } = AudioEventInspectionResult.Ok;

        public bool Spatialized { get; set; }

        public List<int> RequestedIndices { get; } = new List<int>();

        public AudioEventInspectionResult GetParameterCount(out int count)
        {
            count = Count;
            return CountResult;
        }

        public AudioEventInspectionResult GetParameterByIndex(
            int index,
            out AudioEventParameterInfo parameter)
        {
            RequestedIndices.Add(index);
            if (IndexResults.TryGetValue(index, out AudioEventInspectionResult result))
            {
                parameter = default!;
                return result;
            }

            if (Parameters.TryGetValue(index, out parameter))
            {
                return AudioEventInspectionResult.Ok;
            }

            parameter = default!;
            return AudioEventInspectionResult.Failed;
        }

        public AudioEventInspectionResult Is3D(out bool is3D)
        {
            is3D = Spatialized;
            return SpatialResult;
        }
    }
}
