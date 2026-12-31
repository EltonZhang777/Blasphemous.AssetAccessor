using System;
using System.Collections.Generic;

namespace Blasphemous.AssetAccessor.Internal;

internal enum AudioEventInspectionResult
{
    Ok,
    Failed,
}

internal sealed class AudioEventParameterInfo
{
    internal bool IsGameControlled { get; set; }

    internal string Name { get; set; }

    internal float Minimum { get; set; }

    internal float Maximum { get; set; }

    internal float DefaultValue { get; set; }
}

internal interface IAudioEventMetadataSource
{
    AudioEventInspectionResult GetParameterCount(out int count);

    AudioEventInspectionResult GetParameterByIndex(
        int index,
        out AudioEventParameterInfo parameter);

    AudioEventInspectionResult Is3D(out bool is3D);
}

internal static class AudioEventMetadataReader
{
    internal static AudioEventMetadata Read(IAudioEventMetadataSource source)
    {
        if (source == null)
        {
            throw new ArgumentNullException(nameof(source));
        }

        List<AudioEventParameterDefinition> definitions = new List<AudioEventParameterDefinition>();
        bool parametersEstablished = true;
        int parameterCount;
        if (source.GetParameterCount(out parameterCount) != AudioEventInspectionResult.Ok
            || parameterCount < 0)
        {
            parametersEstablished = false;
        }
        else
        {
            for (int index = 0; index < parameterCount; index++)
            {
                AudioEventParameterInfo parameter;
                if (source.GetParameterByIndex(index, out parameter) != AudioEventInspectionResult.Ok
                    || parameter == null)
                {
                    parametersEstablished = false;
                    break;
                }

                // Automatic parameters are driven by FMOD itself. Only game-controlled
                // parameters are advertised as event-defined, caller-addressable inputs.
                if (!parameter.IsGameControlled)
                {
                    continue;
                }

                string name = parameter.Name;
                if (string.IsNullOrEmpty(name)
                    || !IsFinite(parameter.Minimum)
                    || !IsFinite(parameter.Maximum)
                    || !IsFinite(parameter.DefaultValue)
                    || parameter.Minimum > parameter.Maximum
                    || parameter.DefaultValue < parameter.Minimum
                    || parameter.DefaultValue > parameter.Maximum)
                {
                    parametersEstablished = false;
                    break;
                }

                definitions.Add(
                    new AudioEventParameterDefinition(
                        name,
                        parameter.Minimum,
                        parameter.Maximum,
                        parameter.DefaultValue));
            }
        }

        if (!parametersEstablished)
        {
            definitions.Clear();
        }

        bool is3D = false;
        bool spatialized;
        if (source.Is3D(out spatialized) == AudioEventInspectionResult.Ok)
        {
            is3D = spatialized;
        }

        // Every valid non-snapshot event can produce an EventInstance, whose volume and pitch
        // controls are part of the FMOD Studio API. Other capabilities require positive proof.
        return new AudioEventMetadata(
            definitions.ToArray(),
            new AudioEventCapabilities(
                supportsVolume: true,
                supportsPitch: true,
                supports3D: is3D,
                supportsParameters: parametersEstablished && definitions.Count > 0));
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
