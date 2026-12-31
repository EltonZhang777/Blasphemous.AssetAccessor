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

}
