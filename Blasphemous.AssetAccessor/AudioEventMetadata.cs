using System;

namespace Blasphemous.AssetAccessor;

/// <summary>
/// An immutable snapshot of an audio event's established metadata.
/// </summary>
/// <remarks>
/// Metadata belongs to one loaded bank generation and its owning resource. After that
/// generation is unloaded or reloaded, querying it through the old resource returns
/// <see cref="AssetFailureReason.Unavailable"/> permanently. Resolving the event again returns
/// a new resource and a new metadata snapshot; the old resource and snapshot are never revived.
/// </remarks>
public sealed class AudioEventMetadata
{
    private readonly AudioEventParameterDefinition[] _parameterDefinitions;

    internal AudioEventMetadata(
        AudioEventParameterDefinition[] parameterDefinitions,
        AudioEventCapabilities capabilities)
    {
        if (capabilities == null)
        {
            throw new ArgumentNullException(nameof(capabilities));
        }

        if (parameterDefinitions == null)
        {
            _parameterDefinitions = new AudioEventParameterDefinition[0];
        }
        else
        {
            _parameterDefinitions = new AudioEventParameterDefinition[parameterDefinitions.Length];
            Array.Copy(parameterDefinitions, _parameterDefinitions, parameterDefinitions.Length);
        }

        Capabilities = capabilities;
    }

    /// <summary>
    /// Gets a caller-owned copy of the event-defined parameter definitions.
    /// </summary>
    /// <remarks>
    /// Mutating the returned array does not change this metadata snapshot or the resolved
    /// audio event resource.
    /// </remarks>
    public AudioEventParameterDefinition[] ParameterDefinitions
    {
        get
        {
            AudioEventParameterDefinition[] copy =
                new AudioEventParameterDefinition[_parameterDefinitions.Length];
            Array.Copy(_parameterDefinitions, copy, _parameterDefinitions.Length);
            return copy;
        }
    }

    /// <summary>
    /// Gets the positively established capability metadata.
    /// </summary>
    public AudioEventCapabilities Capabilities { get; }
}
