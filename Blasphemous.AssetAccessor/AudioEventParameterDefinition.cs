using System;

namespace Blasphemous.AssetAccessor;

/// <summary>
/// Describes one event-defined parameter, including its inclusive value range and default.
/// </summary>
/// <remarks>
/// Parameter definitions cannot be created by callers. They are read-only snapshots obtained
/// from an audio event's metadata.
/// </remarks>
public sealed class AudioEventParameterDefinition
{
    internal AudioEventParameterDefinition(string name, float minimum, float maximum, float defaultValue)
    {
        if (name == null)
        {
            throw new ArgumentNullException(nameof(name));
        }

        Name = name;
        Minimum = minimum;
        Maximum = maximum;
        DefaultValue = defaultValue;
    }

    /// <summary>
    /// Gets the parameter name exactly as defined by the event.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the minimum allowed value.
    /// </summary>
    public float Minimum { get; }

    /// <summary>
    /// Gets the maximum allowed value.
    /// </summary>
    public float Maximum { get; }

    /// <summary>
    /// Gets the default value.
    /// </summary>
    public float DefaultValue { get; }
}
