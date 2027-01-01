using FMOD;
using FMOD.Studio;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Blasphemous.AssetAccessor.Internal;

internal sealed class UnityAssetRuntime : IAssetRuntime
{
    public RuntimeVisual[] DiscoverVisuals()
    {
        Texture2D[] textures = Resources.FindObjectsOfTypeAll<Texture2D>();
        Sprite[] sprites = Resources.FindObjectsOfTypeAll<Sprite>();
        List<RuntimeVisual> visuals = new List<RuntimeVisual>(textures.Length + sprites.Length);
        foreach (Texture2D texture in textures)
        {
            if (texture != null)
            {
                visuals.Add(new RuntimeVisual(VisualAssetKind.Texture, texture, texture.name));
            }
        }

        foreach (Sprite sprite in sprites)
        {
            if (sprite != null)
            {
                visuals.Add(new RuntimeVisual(VisualAssetKind.Sprite, sprite, sprite.name));
            }
        }

        return visuals.ToArray();
    }

    public RuntimeAudioEvent[] DiscoverAudioEvents()
    {
        FMOD.Studio.System studioSystem = FMODUnity.RuntimeManager.StudioSystem;
        if (!studioSystem.isValid())
        {
            throw new InvalidOperationException("The FMOD Studio system is not available.");
        }

        UnityAudioBankLifecycle.EnsureRegistered(studioSystem);

        Bank[] banks;
        RESULT result = studioSystem.getBankList(out banks);
        if (result != RESULT.OK)
        {
            throw new InvalidOperationException(
                "FMOD Studio could not enumerate loaded banks (result " + result + ").");
        }

        UnityAudioBankLifecycle.Tracker.BeginDiscovery();
        List<RuntimeAudioEvent> events = new List<RuntimeAudioEvent>();
        if (banks != null)
        {
            foreach (Bank bank in banks)
            {
                if (bank.handle == IntPtr.Zero)
                {
                    continue;
                }

                LOADING_STATE loadingState;
                result = bank.getLoadingState(out loadingState);
                if (result != RESULT.OK)
                {
                    throw new InvalidOperationException(
                        "FMOD Studio could not inspect a bank's loading state (result " + result + ").");
                }

                if (loadingState != LOADING_STATE.LOADED)
                {
                    continue;
                }

                Guid bankId;
                result = bank.getID(out bankId);
                if (result != RESULT.OK)
                {
                    throw new InvalidOperationException(
                        "FMOD Studio could not identify a loaded bank (result " + result + ").");
                }

                EventDescription[] descriptions;
                result = bank.getEventList(out descriptions);
                if (result != RESULT.OK)
                {
                    throw new InvalidOperationException(
                        "FMOD Studio could not enumerate a loaded bank's events (result " + result + ").");
                }

                if (descriptions == null)
                {
                    descriptions = new EventDescription[0];
                }

                IntPtr[] eventHandles = new IntPtr[descriptions.Length];
                for (int index = 0; index < descriptions.Length; index++)
                {
                    eventHandles[index] = descriptions[index].handle;
                }

                AudioBankGeneration generation = UnityAudioBankLifecycle.Tracker.ObserveBank(
                    studioSystem.handle,
                    bankId,
                    bank.handle,
                    eventHandles);

                foreach (EventDescription description in descriptions)
                {
                    if (description.handle == IntPtr.Zero || !description.isValid())
                    {
                        continue;
                    }

                    bool snapshot;
                    result = description.isSnapshot(out snapshot);
                    if (result != RESULT.OK || snapshot)
                    {
                        continue;
                    }

                    string eventPath;
                    result = description.getPath(out eventPath);
                    if (result != RESULT.OK || !AudioEventIdentifiers.IsValidEventPath(eventPath))
                    {
                        continue;
                    }

                    Guid eventId;
                    result = description.getID(out eventId);
                    if (result != RESULT.OK)
                    {
                        continue;
                    }

                    events.Add(
                        new RuntimeAudioEvent(
                            eventPath,
                            eventId,
                            generation,
                            AudioEventMetadataReader.Read(new FmodAudioEventMetadataSource(description))));
                }
            }
        }

        if (!UnityAudioBankLifecycle.Tracker.CommitDiscovery())
        {
            throw new InvalidOperationException(
                "FMOD bank lifecycle changed while audio events were being discovered.");
        }

        return events.ToArray();
    }

    public bool IsAlive(UnityEngine.Object resource)
    {
        return resource != null;
    }

    public bool IsAudioBankGenerationCurrent(object bankGeneration)
    {
        AudioBankGeneration generation = bankGeneration as AudioBankGeneration;
        return generation != null && UnityAudioBankLifecycle.Tracker.IsCurrent(generation);
    }

    public IAudioPlaybackRuntime CreateAudioPlayback(RuntimeAudioEvent audioEvent)
    {
        if (audioEvent == null)
        {
            throw new ArgumentNullException(nameof(audioEvent));
        }

        AudioBankGeneration generation = audioEvent.BankGeneration as AudioBankGeneration;
        if (generation == null)
        {
            throw new InvalidOperationException(
                "The audio event does not belong to a tracked FMOD bank generation.");
        }

        if (!UnityAudioBankLifecycle.Tracker.IsCurrent(generation))
        {
            throw new InvalidOperationException(
                "The audio event's FMOD bank generation is no longer loaded.");
        }

        if (!(audioEvent.EventIdentity is Guid))
        {
            throw new InvalidOperationException("The audio event has no FMOD event identity.");
        }

        FMOD.Studio.System studioSystem = FMODUnity.RuntimeManager.StudioSystem;
        if (!studioSystem.isValid())
        {
            throw new InvalidOperationException("The FMOD Studio system is not available.");
        }

        EventDescription description;
        RESULT result = studioSystem.getEventByID((Guid)audioEvent.EventIdentity, out description);
        if (result != RESULT.OK)
        {
            throw new InvalidOperationException(
                "FMOD Studio could not resolve the event description (result " + result + ").");
        }

        if (description.handle == IntPtr.Zero || !description.isValid())
        {
            throw new InvalidOperationException(
                "FMOD Studio returned an invalid event description for playback.");
        }

        EventInstance instance;
        result = description.createInstance(out instance);
        if (result != RESULT.OK)
        {
            throw new InvalidOperationException(
                "FMOD Studio could not create an event instance (result " + result + ").");
        }

        if (!instance.hasHandle())
        {
            throw new InvalidOperationException(
                "FMOD Studio returned an event instance without a native handle.");
        }

        return new UnityAudioPlayback(generation, instance);
    }

}
