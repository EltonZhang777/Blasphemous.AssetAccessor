using UnityEngine;

namespace Blasphemous.AssetAccessor.Internal;

internal interface IAssetRuntime
{
    RuntimeVisual[] DiscoverVisuals();

    RuntimeAudioEvent[] DiscoverAudioEvents();

    bool IsAlive(Object resource);

    bool IsAudioBankGenerationCurrent(object bankGeneration);

    IAudioPlaybackRuntime CreateAudioPlayback(RuntimeAudioEvent audioEvent);
}

internal interface IAudioPlaybackRuntime
{
    void Start();

    void Stop();

    void Pause();

    void Resume();

    RuntimeAudioPlaybackStatus GetStatus();

    void Release();
}

internal enum RuntimeAudioPlaybackStatus
{
    Playing,
    Stopped,
}

internal sealed class RuntimeVisual
{
    public RuntimeVisual(VisualAssetKind kind, Object resource, string name)
    {
        Kind = kind;
        Resource = resource;
        Name = name;
    }

    public VisualAssetKind Kind { get; }

    public Object Resource { get; }

    public string Name { get; }
}

internal sealed class RuntimeAudioEvent
{
    public RuntimeAudioEvent(
        string eventPath,
        object eventIdentity,
        object bankGeneration,
        AudioEventMetadata metadata)
    {
        EventPath = eventPath;
        EventIdentity = eventIdentity;
        BankGeneration = bankGeneration;
        Metadata = metadata;
    }

    public string EventPath { get; }

    public object EventIdentity { get; }

    public object BankGeneration { get; }

    public AudioEventMetadata Metadata { get; }
}
