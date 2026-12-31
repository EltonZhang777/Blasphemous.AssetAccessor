using Blasphemous.ModdingAPI;
using FMODUnity;
using Framework.Managers;
using System;
using System.Text;

namespace Blasphemous.AssetAccessor.TestMod;

internal sealed partial class TestMod
{
    private const string AudioSmokePrefix = "[ASSET_ACCESSOR_SMOKE] AUDIO_";
    private const string KnownEvent = "event:/Boss Music/Laudes";
    private const string KnownEventIdentifier = "fmod-event:" + KnownEvent;
    private const string LifecycleBank = "BossMusic";
    private const int MaxAudioPhaseFrames = 3600;
    private const int AudioSettleFrames = 20;

    private AudioSmokePhase _audioPhase = AudioSmokePhase.WaitingForLevel;
    private int _audioPhaseFrames;
    private bool _audioBankUnloaded;
    private int _audioInitialAudioCount;
    private int _audioInitialTotalCount;
    private AudioEventResource? _audioInitialResource;
    private AudioEventResource? _audioReloadedResource;
    private string _audioWaitReason = string.Empty;
    private string _audioLastProbeState = string.Empty;

    private enum AudioSmokePhase
    {
        WaitingForLevel,
        WaitingForInitialResolution,
        WaitingForBankUnload,
        WaitingForBankReload,
        WaitingForBackToBackCycle,
        Finished
    }

    private void OnAudioSmokeLevelLoaded(string newLevel)
    {
        if (_audioPhase != AudioSmokePhase.WaitingForLevel)
        {
            return;
        }

        _audioPhase = AudioSmokePhase.WaitingForInitialResolution;
        _audioPhaseFrames = 0;
        LogAudio("LEVEL_LOADED level=" + newLevel);
    }

    private void UpdateAudioSmoke()
    {
        if (_audioPhase == AudioSmokePhase.WaitingForLevel || _audioPhase == AudioSmokePhase.Finished)
        {
            return;
        }

        _audioPhaseFrames++;
        if (_audioPhaseFrames < AudioSettleFrames)
        {
            return;
        }

        if (_audioPhaseFrames > MaxAudioPhaseFrames)
        {
            FinishAudioWithFailure(
                "phase " + _audioPhase + " exceeded " + MaxAudioPhaseFrames + " main-thread frames; lastWait="
                + _audioWaitReason);
            return;
        }

        try
        {
            switch (_audioPhase)
            {
                case AudioSmokePhase.WaitingForInitialResolution:
                    TryResolveInitialAudio();
                    break;
                case AudioSmokePhase.WaitingForBankUnload:
                    ObserveUnloadedBank();
                    break;
                case AudioSmokePhase.WaitingForBankReload:
                    TryResolveReloadedBank();
                    break;
                case AudioSmokePhase.WaitingForBackToBackCycle:
                    TryObserveBackToBackCycle();
                    break;
            }
        }
        catch (Exception exception)
        {
            FinishAudioWithFailure("unexpected " + exception.GetType().Name + ": " + exception.Message);
        }
    }

    private void DisposeAudioSmoke()
    {
        if (_audioPhase == AudioSmokePhase.Finished || !_audioBankUnloaded)
        {
            return;
        }

        try
        {
            RestoreLifecycleBank();
        }
        catch
        {
            // The process is shutting down; the isolated verification profile is discarded.
        }
    }

    private void TryResolveInitialAudio()
    {
        AssetResult<AssetCatalogEntry[]> catalogResult = AssetAccessorApi.GetCatalog();
        if (catalogResult.FailureReason == AssetFailureReason.NotReady)
        {
            _audioWaitReason = "catalog NotReady";
            return;
        }

        if (!catalogResult.IsSuccess)
        {
            FinishAudioWithFailure(
                "unified catalog failed: reason=" + catalogResult.FailureReason
                + " diagnostic=" + catalogResult.Diagnostic);
            return;
        }

        AssetCatalogEntry[]? entries = catalogResult.Value;
        if (entries == null)
        {
            FinishAudioWithFailure("unified catalog succeeded without an array");
            return;
        }

        int audioCount = 0;
        int visualCount = 0;
        int ambiguousAudioCount = 0;
        bool ordered = true;
        bool canonical = true;
        bool foundKnownEvent = false;
        for (int index = 0; index < entries.Length; index++)
        {
            AssetCatalogEntry? entry = entries[index];
            if (entry == null || !IsCanonicalEntry(entry))
            {
                canonical = false;
                continue;
            }

            if (entry.Kind == AssetKind.AudioEvent)
            {
                audioCount++;
                if (entry.IsAmbiguous)
                {
                    ambiguousAudioCount++;
                }

                if (entry.Identifier == KnownEventIdentifier)
                {
                    foundKnownEvent = true;
                    if (entry.IsAmbiguous)
                    {
                        FinishAudioWithFailure("the known original BossMusic event was unexpectedly ambiguous");
                        return;
                    }
                }
            }
            else
            {
                visualCount++;
            }

            if (index > 0 && CompareCatalogEntries(entries[index - 1], entry) > 0)
            {
                ordered = false;
            }
        }

        if (!canonical || !ordered)
        {
            FinishAudioWithFailure("unified catalog canonical=" + canonical + " ordered=" + ordered);
            return;
        }

        if (audioCount == 0 || visualCount == 0 || !foundKnownEvent)
        {
            _audioWaitReason = "audio=" + audioCount + " visual=" + visualCount
                + " foundKnownEvent=" + foundKnownEvent;
            return;
        }

        LogAudio(
            "CATALOG total=" + entries.Length + " audio=" + audioCount + " visual=" + visualCount
            + " ambiguousAudio=" + ambiguousAudioCount + " canonical=" + canonical + " ordered=" + ordered
            + " kindPrefix=fmod-event:");

        AssetResult<AssetCatalogEntry[]> audioCatalog = AssetAccessorApi.GetCatalog(AssetKind.AudioEvent);
        if (!audioCatalog.IsSuccess || audioCatalog.Value == null)
        {
            FinishAudioWithFailure("audio kind catalog failed: reason=" + audioCatalog.FailureReason);
            return;
        }

        bool audioOnly = audioCatalog.Value.Length == audioCount;
        for (int index = 0; index < audioCatalog.Value.Length; index++)
        {
            AssetCatalogEntry? entry = audioCatalog.Value[index];
            if (!audioOnly || entry == null || entry.Kind != AssetKind.AudioEvent || !IsCanonicalEntry(entry))
            {
                audioOnly = false;
                break;
            }
        }

        if (!audioOnly)
        {
            FinishAudioWithFailure("audio kind catalog returned another kind or an invalid identifier");
            return;
        }

        AssetResult<AssetCatalogEntry[]> audioSearch = AssetAccessorApi.SearchCatalog(
            KnownEvent,
            AssetKind.AudioEvent);
        if (!audioSearch.IsSuccess || audioSearch.Value == null)
        {
            FinishAudioWithFailure("audio search failed: reason=" + audioSearch.FailureReason);
            return;
        }

        bool searchMatched = false;
        for (int index = 0; index < audioSearch.Value.Length; index++)
        {
            AssetCatalogEntry? entry = audioSearch.Value[index];
            if (entry != null && entry.Kind == AssetKind.AudioEvent
                && entry.Identifier == KnownEventIdentifier)
            {
                searchMatched = true;
            }
        }

        if (!searchMatched)
        {
            FinishAudioWithFailure("audio search did not return the known BossMusic event");
            return;
        }

        LogAudio(
            "FILTER kind=AudioEvent entries=" + audioCatalog.Value.Length + " onlyRequestedKind=" + audioOnly
            + " SEARCH text=" + KnownEvent + " entries=" + audioSearch.Value.Length
            + " foundKnownEvent=" + searchMatched);

        AssetResult<AudioEventResource> lookup = AssetAccessorApi.GetAudioEvent(KnownEventIdentifier);
        if (lookup.FailureReason == AssetFailureReason.NotReady
            || lookup.FailureReason == AssetFailureReason.Missing)
        {
            _audioWaitReason = "initial lookup " + lookup.FailureReason;
            return;
        }

        if (!lookup.IsSuccess || lookup.Value == null)
        {
            FinishAudioWithFailure(
                "initial audio lookup failed: reason=" + lookup.FailureReason
                + " diagnostic=" + lookup.Diagnostic);
            return;
        }

        AudioEventResource initial = lookup.Value;
        if (!ValidateResolvedResource(initial, "initial"))
        {
            return;
        }

        AssetResult<AudioEventMetadata> metadataResult = initial.GetMetadata();
        if (metadataResult.FailureReason == AssetFailureReason.NotReady)
        {
            _audioWaitReason = "initial metadata NotReady";
            return;
        }

        if (!metadataResult.IsSuccess || metadataResult.Value == null)
        {
            FinishAudioWithFailure(
                "initial metadata failed: reason=" + metadataResult.FailureReason
                + " diagnostic=" + metadataResult.Diagnostic);
            return;
        }

        AudioEventMetadata metadata = metadataResult.Value;
        if (!ValidateMetadata(metadata, "initial") || !ValidateKnownEventMetadata(metadata, "initial"))
        {
            return;
        }

        _audioInitialResource = initial;
        _audioInitialAudioCount = audioCount;
        _audioInitialTotalCount = entries.Length;
        LogAudio(
            "LOOKUP result=Success lookupKey=" + KnownEventIdentifier
            + " identifier=" + initial.Identifier + " eventPath=" + initial.EventPath);
        LogAudioMetadata("METADATA", "initial", metadata);

        LogAudio(
            "UNLOAD_REQUEST bank=" + LifecycleBank + " api=FMODUnity.RuntimeManager.UnloadBank calls=2"
            + " role=event-bearing-original-bank knownEvent=" + KnownEvent);
        _audioBankUnloaded = true;
        RuntimeManager.UnloadBank(LifecycleBank);
        RuntimeManager.UnloadBank(LifecycleBank);
        _audioPhase = AudioSmokePhase.WaitingForBankUnload;
        _audioPhaseFrames = 0;
        _audioWaitReason = string.Empty;
        _audioLastProbeState = string.Empty;
    }

    private void ObserveUnloadedBank()
    {
        if (_audioInitialResource == null)
        {
            FinishAudioWithFailure("initial audio resource was not retained");
            return;
        }

        AssetResult<AudioEventMetadata> staleMetadata = _audioInitialResource.GetMetadata();
        AssetResult<AudioEventResource> lookup = AssetAccessorApi.GetAudioEvent(KnownEventIdentifier);
        LogAudioProbe("bank-unloaded", staleMetadata.FailureReason, lookup.FailureReason);
        if (staleMetadata.FailureReason == AssetFailureReason.NotReady
            || lookup.FailureReason == AssetFailureReason.NotReady)
        {
            _audioWaitReason = "unload observation NotReady";
            return;
        }

        if (staleMetadata.FailureReason == AssetFailureReason.None || lookup.IsSuccess)
        {
            _audioWaitReason = "bank unload still reports the initial resource as current; stale="
                + staleMetadata.FailureReason + " lookup=" + lookup.FailureReason;
            return;
        }

        if (staleMetadata.FailureReason != AssetFailureReason.Unavailable)
        {
            FinishAudioWithFailure(
                "unexpected stale metadata result after bank unload: reason=" + staleMetadata.FailureReason
                + " diagnostic=" + staleMetadata.Diagnostic);
            return;
        }

        if (lookup.FailureReason != AssetFailureReason.Unavailable)
        {
            FinishAudioWithFailure(
                "lookup after bank unload returned unexpected failure: reason=" + lookup.FailureReason
                + " diagnostic=" + lookup.Diagnostic);
            return;
        }

        AssetResult<AudioEventMetadata> staleMetadataRepeat = _audioInitialResource.GetMetadata();
        AssetResult<AudioEventResource> lookupRepeat = AssetAccessorApi.GetAudioEvent(KnownEventIdentifier);
        if (staleMetadataRepeat.FailureReason != AssetFailureReason.Unavailable
            || lookupRepeat.FailureReason != AssetFailureReason.Unavailable)
        {
            FinishAudioWithFailure(
                "unloaded bank results were not deterministic: stale=" + staleMetadataRepeat.FailureReason
                + " staleDiagnostic=" + staleMetadataRepeat.Diagnostic + " lookup=" + lookupRepeat.FailureReason
                + " lookupDiagnostic=" + lookupRepeat.Diagnostic);
            return;
        }

        AssetResult<AssetCatalogEntry[]> afterUnload = AssetAccessorApi.GetCatalog(AssetKind.AudioEvent);
        if (afterUnload.FailureReason == AssetFailureReason.NotReady)
        {
            _audioWaitReason = "catalog after unload NotReady";
            return;
        }

        if (!afterUnload.IsSuccess || afterUnload.Value == null)
        {
            FinishAudioWithFailure(
                "catalog after unload failed: reason=" + afterUnload.FailureReason
                + " diagnostic=" + afterUnload.Diagnostic);
            return;
        }

        bool knownStillListed = false;
        for (int index = 0; index < afterUnload.Value.Length; index++)
        {
            AssetCatalogEntry? entry = afterUnload.Value[index];
            if (entry != null && entry.Kind == AssetKind.AudioEvent && entry.Identifier == KnownEventIdentifier)
            {
                knownStillListed = true;
                break;
            }
        }

        int unloadedCount = afterUnload.Value.Length;
        if (knownStillListed || unloadedCount >= _audioInitialAudioCount)
        {
            FinishAudioWithFailure(
                "catalog did not lose the unloaded bank's event: audioEntries=" + unloadedCount
                + " initialEntries=" + _audioInitialAudioCount + " knownStillListed=" + knownStillListed);
            return;
        }

        LogAudio(
            "UNLOAD_OBSERVED bank=" + LifecycleBank + " staleGetMetadata=Unavailable"
            + " staleGetMetadataRepeat=Unavailable lookup=Unavailable lookupRepeat=Unavailable"
            + " catalogAudioEntries=" + unloadedCount + " catalogDelta="
            + (unloadedCount - _audioInitialAudioCount) + " knownEventListed=False diagnostic="
            + lookup.Diagnostic);

        LogAudio(
            "RELOAD_REQUEST bank=" + LifecycleBank
            + " api=FMODUnity.RuntimeManager.LoadBank calls=2 loadSamples=True");
        RuntimeManager.LoadBank(LifecycleBank, true);
        RuntimeManager.LoadBank(LifecycleBank, true);
        _audioBankUnloaded = false;
        _audioPhase = AudioSmokePhase.WaitingForBankReload;
        _audioPhaseFrames = 0;
        _audioWaitReason = string.Empty;
        _audioLastProbeState = string.Empty;
    }

    private void TryResolveReloadedBank()
    {
        if (_audioInitialResource == null)
        {
            FinishAudioWithFailure("initial audio resource was not retained");
            return;
        }

        AssetResult<AudioEventMetadata> staleMetadata = _audioInitialResource.GetMetadata();
        if (staleMetadata.FailureReason == AssetFailureReason.NotReady)
        {
            return;
        }

        if (staleMetadata.FailureReason == AssetFailureReason.None)
        {
            FinishAudioWithFailure("old resource reported the reloaded bank generation as current");
            return;
        }

        if (staleMetadata.FailureReason != AssetFailureReason.Unavailable)
        {
            FinishAudioWithFailure(
                "old resource did not remain stale after reload: reason=" + staleMetadata.FailureReason
                + " diagnostic=" + staleMetadata.Diagnostic);
            return;
        }

        AssetResult<AudioEventResource> lookup = AssetAccessorApi.GetAudioEvent(KnownEventIdentifier);
        LogAudioProbe("bank-reloaded", staleMetadata.FailureReason, lookup.FailureReason);
        if (lookup.FailureReason == AssetFailureReason.NotReady
            || lookup.FailureReason == AssetFailureReason.Missing
            || lookup.FailureReason == AssetFailureReason.Unavailable
            || lookup.FailureReason == AssetFailureReason.Ambiguous)
        {
            _audioWaitReason = "reload lookup " + lookup.FailureReason;
            return;
        }

        if (!lookup.IsSuccess || lookup.Value == null)
        {
            FinishAudioWithFailure(
                "reloaded audio lookup failed: reason=" + lookup.FailureReason
                + " diagnostic=" + lookup.Diagnostic);
            return;
        }

        AudioEventResource reloaded = lookup.Value;
        if (!ValidateResolvedResource(reloaded, "reloaded"))
        {
            return;
        }

        if (ReferenceEquals(_audioInitialResource, reloaded))
        {
            FinishAudioWithFailure("reloaded lookup returned the stale resource instance");
            return;
        }

        AssetResult<AudioEventMetadata> metadataResult = reloaded.GetMetadata();
        if (metadataResult.FailureReason == AssetFailureReason.NotReady)
        {
            _audioWaitReason = "reloaded metadata NotReady";
            return;
        }

        if (!metadataResult.IsSuccess || metadataResult.Value == null)
        {
            FinishAudioWithFailure(
                "reloaded metadata failed: reason=" + metadataResult.FailureReason
                + " diagnostic=" + metadataResult.Diagnostic);
            return;
        }

        if (!ValidateMetadata(metadataResult.Value, "reloaded")
            || !ValidateKnownEventMetadata(metadataResult.Value, "reloaded"))
        {
            return;
        }

        AssetResult<AudioEventMetadata> staleAfterResolve = _audioInitialResource.GetMetadata();
        if (staleAfterResolve.FailureReason == AssetFailureReason.NotReady)
        {
            _audioWaitReason = "post-reload stale validation NotReady";
            return;
        }

        if (staleAfterResolve.FailureReason != AssetFailureReason.Unavailable)
        {
            FinishAudioWithFailure(
                "initial resource became usable after the event was resolved again: reason="
                + staleAfterResolve.FailureReason + " diagnostic=" + staleAfterResolve.Diagnostic);
            return;
        }

        AssetResult<AssetCatalogEntry[]> afterReload = AssetAccessorApi.GetCatalog(AssetKind.AudioEvent);
        if (afterReload.FailureReason == AssetFailureReason.NotReady)
        {
            _audioWaitReason = "catalog after reload NotReady";
            return;
        }

        if (!afterReload.IsSuccess || afterReload.Value == null)
        {
            FinishAudioWithFailure(
                "catalog after reload failed: reason=" + afterReload.FailureReason
                + " diagnostic=" + afterReload.Diagnostic);
            return;
        }

        bool knownListed = false;
        bool knownAmbiguous = false;
        for (int index = 0; index < afterReload.Value.Length; index++)
        {
            AssetCatalogEntry? entry = afterReload.Value[index];
            if (entry != null && entry.Kind == AssetKind.AudioEvent && entry.Identifier == KnownEventIdentifier)
            {
                knownListed = true;
                knownAmbiguous = entry.IsAmbiguous;
                break;
            }
        }

        int reloadedCount = afterReload.Value.Length;
        if (!knownListed || knownAmbiguous || reloadedCount != _audioInitialAudioCount)
        {
            FinishAudioWithFailure(
                "catalog did not restore the reloaded bank's entries: audioEntries=" + reloadedCount
                + " initialEntries=" + _audioInitialAudioCount + " knownListed=" + knownListed
                + " knownAmbiguous=" + knownAmbiguous);
            return;
        }

        _audioReloadedResource = reloaded;
        LogAudio(
            "RELOAD_LOOKUP result=Success staleGetMetadata=Unavailable staleAfterResolve=Unavailable"
            + " freshResourceInstance=True identifier=" + reloaded.Identifier + " eventPath=" + reloaded.EventPath);
        LogAudioMetadata("RELOAD_METADATA", "reloaded", metadataResult.Value);
        LogAudio(
            "CATALOG_AFTER_RELOAD audioEntries=" + reloadedCount + " initialAudioEntries="
            + _audioInitialAudioCount + " unifiedInitialEntries=" + _audioInitialTotalCount
            + " knownEventListed=True knownEventAmbiguous=False catalogRestored=True");
        LogAudio(
            "PASS order=initial->bank-unloaded->bank-reloaded lookupsValidated=2 staleResourceChecks=4"
            + " metadataChecks=2 unloadRepeatChecks=2 catalogSnapshots=3 parameterDefinitionsDefensiveCopy=True"
            + " capabilitiesEstablishedOnly=True bank=" + LifecycleBank + " bankReferencesRestored=True");
        _audioPreviousCycleResource = null;
        _audioBackToBackCompleted = 0;
        _audioIdenticalBankHandleCycles = 0;
        StartBackToBackCycle(1);
    }

    private void RestoreLifecycleBank()
    {
        RuntimeManager.LoadBank(LifecycleBank, true);
        RuntimeManager.LoadBank(LifecycleBank, true);
        _audioBankUnloaded = false;
    }

    private bool ValidateResolvedResource(AudioEventResource resource, string phase)
    {
        if (resource.Identifier != "fmod-event:" + resource.EventPath
            || resource.EventPath != KnownEvent)
        {
            FinishAudioWithFailure(
                phase + " resource exposed unexpected identity: identifier=" + resource.Identifier
                + " eventPath=" + resource.EventPath);
            return false;
        }

        return true;
    }

    private bool ValidateMetadata(AudioEventMetadata metadata, string phase)
    {
        AudioEventCapabilities capabilities = metadata.Capabilities;
        AudioEventParameterDefinition[] definitions = metadata.ParameterDefinitions;
        if (capabilities == null || definitions == null)
        {
            FinishAudioWithFailure(phase + " metadata exposed a null capability or parameter collection");
            return false;
        }

        if (capabilities.SupportsParameters != (definitions.Length > 0))
        {
            FinishAudioWithFailure(
                phase + " metadata advertised parameters inconsistently: supportsParameters="
                + capabilities.SupportsParameters + " definitions=" + definitions.Length);
            return false;
        }

        for (int index = 0; index < definitions.Length; index++)
        {
            AudioEventParameterDefinition? definition = definitions[index];
            if (definition == null || string.IsNullOrEmpty(definition.Name)
                || !IsFinite(definition.Minimum) || !IsFinite(definition.Maximum)
                || !IsFinite(definition.DefaultValue) || definition.Minimum > definition.Maximum
                || definition.DefaultValue < definition.Minimum || definition.DefaultValue > definition.Maximum)
            {
                FinishAudioWithFailure(phase + " metadata exposed an invalid parameter at index " + index);
                return false;
            }
        }

        if (definitions.Length > 0)
        {
            Array.Clear(definitions, 0, 1);
            AudioEventParameterDefinition[] secondRead = metadata.ParameterDefinitions;
            if (secondRead.Length != definitions.Length || secondRead[0] == null
                || string.IsNullOrEmpty(secondRead[0].Name))
            {
                FinishAudioWithFailure(phase + " metadata did not return a defensive copy of parameter definitions");
                return false;
            }
        }

        return true;
    }

    private bool ValidateKnownEventMetadata(AudioEventMetadata metadata, string phase)
    {
        AudioEventCapabilities capabilities = metadata.Capabilities;
        AudioEventParameterDefinition[] definitions = metadata.ParameterDefinitions;
        if (!capabilities.SupportsVolume || !capabilities.SupportsPitch
            || capabilities.Supports3D || !capabilities.SupportsParameters)
        {
            FinishAudioWithFailure(
                phase + " metadata capabilities differed from the inspected original event: supportsVolume="
                + capabilities.SupportsVolume + " supportsPitch=" + capabilities.SupportsPitch
                + " supports3D=" + capabilities.Supports3D + " supportsParameters="
                + capabilities.SupportsParameters);
            return false;
        }

        if (definitions.Length != 5)
        {
            FinishAudioWithFailure(
                phase + " known original event exposed " + definitions.Length
                + " event-defined parameters instead of 5");
            return false;
        }

        bool foundIntensity = false;
        for (int index = 0; index < definitions.Length; index++)
        {
            AudioEventParameterDefinition definition = definitions[index];
            if (definition.Name == "Intensity" && definition.Minimum == 0f
                && definition.Maximum == 100f && definition.DefaultValue == 100f)
            {
                foundIntensity = true;
            }
        }

        if (!foundIntensity)
        {
            FinishAudioWithFailure(phase + " known original event did not expose the Intensity parameter 0..100 default 100");
            return false;
        }

        return true;
    }

    private void LogAudioMetadata(string eventName, string phase, AudioEventMetadata metadata)
    {
        AudioEventCapabilities capabilities = metadata.Capabilities;
        AudioEventParameterDefinition[] definitions = metadata.ParameterDefinitions;
        StringBuilder builder = new StringBuilder();
        builder.Append(eventName);
        builder.Append(" phase=");
        builder.Append(phase);
        builder.Append(" eventDefinedParameters=");
        builder.Append(definitions.Length);
        builder.Append(" supportsVolume=");
        builder.Append(capabilities.SupportsVolume);
        builder.Append(" supportsPitch=");
        builder.Append(capabilities.SupportsPitch);
        builder.Append(" supports3D=");
        builder.Append(capabilities.Supports3D);
        builder.Append(" supportsParameters=");
        builder.Append(capabilities.SupportsParameters);
        for (int index = 0; index < definitions.Length; index++)
        {
            AudioEventParameterDefinition definition = definitions[index];
            builder.Append(" parameter[");
            builder.Append(index);
            builder.Append("]={name=");
            builder.Append(definition.Name);
            builder.Append(",min=");
            builder.Append(definition.Minimum.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            builder.Append(",max=");
            builder.Append(definition.Maximum.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            builder.Append(",default=");
            builder.Append(definition.DefaultValue.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            builder.Append("}");
        }

        LogAudio(builder.ToString());
    }

    private static bool IsCanonicalEntry(AssetCatalogEntry entry)
    {
        string prefix;
        if (entry.Kind == AssetKind.AudioEvent)
        {
            prefix = "fmod-event:";
        }
        else if (entry.Kind == AssetKind.Sprite)
        {
            prefix = "sprite:";
        }
        else if (entry.Kind == AssetKind.Texture)
        {
            prefix = "texture:";
        }
        else
        {
            return false;
        }

        if (entry.Identifier == null || !entry.Identifier.StartsWith(prefix, StringComparison.Ordinal)
            || entry.Identifier.Length == prefix.Length)
        {
            return false;
        }

        if (entry.Kind == AssetKind.AudioEvent)
        {
            string path = entry.Identifier.Substring(prefix.Length);
            if (!path.StartsWith("event:/", StringComparison.Ordinal) || path.Length == "event:/".Length)
            {
                return false;
            }
        }

        return true;
    }

    private static int CompareCatalogEntries(AssetCatalogEntry left, AssetCatalogEntry right)
    {
        int kindOrder = GetCatalogKindOrder(left.Kind).CompareTo(GetCatalogKindOrder(right.Kind));
        return kindOrder != 0
            ? kindOrder
            : string.Compare(left.Identifier, right.Identifier, StringComparison.Ordinal);
    }

    private static int GetCatalogKindOrder(AssetKind kind)
    {
        if (kind == AssetKind.AudioEvent)
        {
            return 0;
        }

        return kind == AssetKind.Sprite ? 1 : 2;
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private void FinishAudioWithFailure(string reason)
    {
        LogAudio("FAIL reason=" + reason);
        try
        {
            if (_audioBankUnloaded)
            {
                RestoreLifecycleBank();
            }
        }
        catch
        {
            // Preserve the original failure as the useful verification output.
        }
        finally
        {
            _audioBankUnloaded = false;
            _audioPhase = AudioSmokePhase.Finished;
        }
    }

    private void LogAudio(string message)
    {
        ModLog.Info(AudioSmokePrefix + message, this);
    }

    private void LogAudioProbe(string phase, AssetFailureReason staleState, AssetFailureReason lookupState)
    {
        string probeState = phase + "|" + staleState + "|" + lookupState;
        if (probeState == _audioLastProbeState)
        {
            return;
        }

        _audioLastProbeState = probeState;
        LogAudio(
            "LIFECYCLE_PROBE phase=" + phase + " staleGetMetadata=" + staleState
            + " lookup=" + lookupState);
    }
}
