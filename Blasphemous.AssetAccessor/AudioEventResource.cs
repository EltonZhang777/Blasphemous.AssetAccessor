using Blasphemous.AssetAccessor.Internal;

namespace Blasphemous.AssetAccessor;

/// <summary>
/// A reusable reference to one loaded FMOD Studio event from a particular bank generation.
/// </summary>
/// <remarks>
/// The resource exposes its canonical identity and metadata only; raw FMOD handles are never
/// exposed. A resource becomes stale when its bank is unloaded or reloaded. Its metadata
/// queries then fail with <see cref="AssetFailureReason.Unavailable"/> permanently. Resolving
/// the event again with <see cref="AssetAccessorApi.GetAudioEvent"/> returns a new resource;
/// it never revives this resource or any metadata snapshot obtained from it.
/// </remarks>
public sealed class AudioEventResource
{
    private readonly AssetAccessorService _owner;

    internal AudioEventResource(
        AssetAccessorService owner,
        string identifier,
        RuntimeAudioEvent runtimeEvent)
    {
        _owner = owner;
        Identifier = identifier;
        RuntimeEvent = runtimeEvent;
    }

    /// <summary>
    /// Gets the canonical <c>fmod-event:&lt;eventPath&gt;</c> identifier.
    /// </summary>
    public string Identifier { get; }

    /// <summary>
    /// Gets the exact FMOD Studio event path.
    /// </summary>
    public string EventPath => RuntimeEvent.EventPath;

    internal AssetAccessorService Owner => _owner;

    internal RuntimeAudioEvent RuntimeEvent { get; }

    /// <summary>
    /// Queries the event's metadata from its currently loaded bank generation.
    /// </summary>
    /// <returns>
    /// An immutable metadata snapshot on success. Returns
    /// <see cref="AssetFailureReason.Unavailable"/> when the resolved bank generation is no
    /// longer loaded (permanently for this resource, even if the event is resolved again),
    /// <see cref="AssetFailureReason.NotReady"/> after accessor disposal, or a deterministic
    /// backend failure if current events cannot be inspected.
    /// </returns>
    public AssetResult<AudioEventMetadata> GetMetadata()
    {
        return _owner.GetAudioEventMetadata(this);
    }
}
