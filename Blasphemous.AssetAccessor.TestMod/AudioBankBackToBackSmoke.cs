using FMODUnity;
using System;
using System.Globalization;

namespace Blasphemous.AssetAccessor.TestMod;

internal sealed partial class TestMod
{
    private const int BackToBackCycleCount = 2;

    private AudioEventResource? _audioPreviousCycleResource;
    private AudioBankIdentity? _audioCycleBeforeIdentity;
    private AudioBankIdentity? _audioCycleAfterIdentity;
    private int _audioCurrentBackToBackCycle;
    private int _audioBackToBackCompleted;
    private int _audioIdenticalBankHandleCycles;
    private bool _audioAfterIdentityLogged;

    private void StartBackToBackCycle(int cycle)
    {
        if (_audioInitialResource == null || _audioReloadedResource == null)
        {
            FinishAudioWithFailure("back-to-back cycle " + cycle + " is missing a previously resolved resource");
            return;
        }

        AudioBankIdentity? before;
        if (!TryReadLifecycleBankIdentity(out before) || before == null)
        {
            FinishAudioWithFailure("back-to-back cycle " + cycle + " could not observe the loaded BossMusic bank before unload");
            return;
        }

        LogAudio("BANK_IDENTITY phase=before-back-to-back-cycle-" + cycle + " " + before.Describe());
        LogAudio(
            "BACK_TO_BACK_REQUEST cycle=" + cycle + " bank=" + LifecycleBank
            + " api=FMODUnity.RuntimeManager sequence=UnloadBank,UnloadBank,LoadBank,LoadBank"
            + " unloadCalls=2 loadCalls=2 loadSamples=True assetAccessorCallsBetweenUnloadAndReload=0");
        _audioCurrentBackToBackCycle = cycle;
        _audioCycleBeforeIdentity = before;
        _audioCycleAfterIdentity = null;
        _audioAfterIdentityLogged = false;

        // This unload/reload pair is deliberately contiguous. No AssetAccessor API call or
        // observation of the product resource occurs between the unload and the reload.
        _audioBankUnloaded = true;
        RuntimeManager.UnloadBank(LifecycleBank);
        RuntimeManager.UnloadBank(LifecycleBank);
        RuntimeManager.LoadBank(LifecycleBank, true);
        RuntimeManager.LoadBank(LifecycleBank, true);
        _audioBankUnloaded = false;

        _audioPhase = AudioSmokePhase.WaitingForBackToBackCycle;
        _audioPhaseFrames = 0;
        _audioWaitReason = string.Empty;
        _audioLastProbeState = string.Empty;
    }

    private void TryObserveBackToBackCycle()
    {
        int cycle = _audioCurrentBackToBackCycle;
        if (_audioInitialResource == null || _audioReloadedResource == null
            || _audioCycleBeforeIdentity == null)
        {
            FinishAudioWithFailure("back-to-back cycle " + cycle + " lost its retained resources or identity");
            return;
        }

        AudioBankIdentity? after;
        if (!TryReadLifecycleBankIdentity(out after) || after == null
            || after.LoadingState != FMOD.Studio.LOADING_STATE.LOADED)
        {
            _audioWaitReason = "waiting for reloaded BossMusic bank to report LOADED";
            return;
        }

        if (!_audioAfterIdentityLogged)
        {
            _audioCycleAfterIdentity = after;
            _audioAfterIdentityLogged = true;
            LogAudio("BANK_IDENTITY phase=after-back-to-back-cycle-" + cycle + " " + after.Describe());
            LogAudio(
                "BANK_IDENTITY_COMPARISON cycle=" + cycle
                + " bankGuidSame=" + (_audioCycleBeforeIdentity.BankGuid == after.BankGuid)
                + " bankHandleSame=" + (_audioCycleBeforeIdentity.BankHandle == after.BankHandle)
                + " eventGuidSame=" + (_audioCycleBeforeIdentity.EventGuid == after.EventGuid)
                + " eventHandleSame=" + (_audioCycleBeforeIdentity.EventHandle == after.EventHandle));
        }

        bool notReady;
        string staleStates;
        string staleFailure;
        if (!CheckOldResourcesUnavailable(out notReady, out staleStates, out staleFailure))
        {
            if (notReady)
            {
                _audioWaitReason = "back-to-back cycle " + cycle + " stale metadata NotReady";
                return;
            }

            FinishAudioWithFailure("back-to-back cycle " + cycle + ": " + staleFailure);
            return;
        }

        AssetResult<AudioEventResource> lookup = AssetAccessorApi.GetAudioEvent(KnownEventIdentifier);
        if (lookup.FailureReason == AssetFailureReason.NotReady
            || lookup.FailureReason == AssetFailureReason.Missing
            || lookup.FailureReason == AssetFailureReason.Unavailable
            || lookup.FailureReason == AssetFailureReason.Ambiguous)
        {
            _audioWaitReason = "back-to-back cycle " + cycle + " lookup " + lookup.FailureReason;
            return;
        }

        if (!lookup.IsSuccess || lookup.Value == null)
        {
            FinishAudioWithFailure(
                "back-to-back cycle " + cycle + " fresh lookup failed: reason=" + lookup.FailureReason
                + " diagnostic=" + lookup.Diagnostic);
            return;
        }

        AudioEventResource fresh = lookup.Value;
        if (!ValidateResolvedResource(fresh, "back-to-back-cycle-" + cycle))
        {
            return;
        }

        if (ReferenceEquals(fresh, _audioInitialResource) || ReferenceEquals(fresh, _audioReloadedResource)
            || (_audioPreviousCycleResource != null && ReferenceEquals(fresh, _audioPreviousCycleResource)))
        {
            FinishAudioWithFailure("back-to-back cycle " + cycle + " returned a stale resource instance");
            return;
        }

        AssetResult<AudioEventMetadata> freshMetadata = fresh.GetMetadata();
        if (freshMetadata.FailureReason == AssetFailureReason.NotReady)
        {
            _audioWaitReason = "back-to-back cycle " + cycle + " fresh metadata NotReady";
            return;
        }

        if (!freshMetadata.IsSuccess || freshMetadata.Value == null)
        {
            FinishAudioWithFailure(
                "back-to-back cycle " + cycle + " fresh metadata failed: reason="
                + freshMetadata.FailureReason + " diagnostic=" + freshMetadata.Diagnostic);
            return;
        }

        if (!ValidateMetadata(freshMetadata.Value, "back-to-back-cycle-" + cycle)
            || !ValidateKnownEventMetadata(freshMetadata.Value, "back-to-back-cycle-" + cycle))
        {
            return;
        }

        if (!CheckOldResourcesUnavailable(out notReady, out staleStates, out staleFailure))
        {
            if (notReady)
            {
                _audioWaitReason = "back-to-back cycle " + cycle + " post-resolve stale metadata NotReady";
                return;
            }

            FinishAudioWithFailure(
                "back-to-back cycle " + cycle + " after fresh resolution: " + staleFailure);
            return;
        }

        AssetResult<AssetCatalogEntry[]> afterReload = AssetAccessorApi.GetCatalog(AssetKind.AudioEvent);
        if (afterReload.FailureReason == AssetFailureReason.NotReady)
        {
            _audioWaitReason = "back-to-back cycle " + cycle + " catalog NotReady";
            return;
        }

        if (!afterReload.IsSuccess || afterReload.Value == null)
        {
            FinishAudioWithFailure(
                "back-to-back cycle " + cycle + " catalog failed: reason=" + afterReload.FailureReason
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
                "back-to-back cycle " + cycle + " catalog mismatch: audioEntries=" + reloadedCount
                + " initialEntries=" + _audioInitialAudioCount + " knownListed=" + knownListed
                + " knownAmbiguous=" + knownAmbiguous);
            return;
        }

        if (!CheckOldResourcesUnavailable(out notReady, out staleStates, out staleFailure))
        {
            if (notReady)
            {
                _audioWaitReason = "back-to-back cycle " + cycle + " post-catalog stale metadata NotReady";
                return;
            }

            FinishAudioWithFailure(
                "back-to-back cycle " + cycle + " after catalog discovery: " + staleFailure);
            return;
        }

        bool sameBankGuid = _audioCycleBeforeIdentity.BankGuid == after.BankGuid;
        bool sameBankHandle = _audioCycleBeforeIdentity.BankHandle == after.BankHandle;
        bool sameEventGuid = _audioCycleBeforeIdentity.EventGuid == after.EventGuid;
        bool sameEventHandle = _audioCycleBeforeIdentity.EventHandle == after.EventHandle;
        if (sameBankHandle)
        {
            _audioIdenticalBankHandleCycles++;
        }

        _audioBackToBackCompleted++;
        _audioPreviousCycleResource = fresh;
        LogAudio(
            "BACK_TO_BACK_OBSERVED cycle=" + cycle
            + " assetAccessorCallsBetweenUnloadAndReload=0 bankGuidSame=" + sameBankGuid
            + " bankHandleSame=" + sameBankHandle + " eventGuidSame=" + sameEventGuid
            + " eventHandleSame=" + sameEventHandle + " oldResources=" + staleStates
            + " freshLookup=Success freshGetMetadata=Success freshResourceInstance=True"
            + " staleAfterResolve=Unavailable staleAfterCatalog=Unavailable catalogAudioEntries="
            + reloadedCount + " knownEventListed=True knownEventAmbiguous=False");

        if (_audioBackToBackCompleted < BackToBackCycleCount)
        {
            StartBackToBackCycle(cycle + 1);
            return;
        }

        LogAudio(
            "BACK_TO_BACK_PASS order=initial->bank-unloaded->bank-reloaded->back-to-back-cycle-1"
            + "->back-to-back-cycle-2 backToBackCycles=" + _audioBackToBackCompleted
            + " assetAccessorCallsBetweenUnloadAndReload=0 identicalBankHandleCycles="
            + _audioIdenticalBankHandleCycles + " priorLifecyclePASS=True bank=" + LifecycleBank
            + " bankReferencesRestored=True parameterDefinitionsDefensiveCopy=True"
            + " capabilitiesEstablishedOnly=True");
        _audioPhase = AudioSmokePhase.Finished;
    }

    private bool CheckOldResourcesUnavailable(
        out bool notReady,
        out string staleStates,
        out string failure)
    {
        if (_audioInitialResource == null || _audioReloadedResource == null)
        {
            throw new InvalidOperationException("Previously resolved resources were not retained.");
        }

        AssetResult<AudioEventMetadata> initial = _audioInitialResource.GetMetadata();
        AssetResult<AudioEventMetadata> reloaded = _audioReloadedResource.GetMetadata();
        AssetResult<AudioEventMetadata> previous = _audioPreviousCycleResource == null
            ? _audioReloadedResource.GetMetadata()
            : _audioPreviousCycleResource.GetMetadata();
        staleStates = "initial=" + initial.FailureReason + ",originalReloaded=" + reloaded.FailureReason
            + ",previousCycle=" + previous.FailureReason;
        notReady = initial.FailureReason == AssetFailureReason.NotReady
            || reloaded.FailureReason == AssetFailureReason.NotReady
            || previous.FailureReason == AssetFailureReason.NotReady;
        failure = string.Empty;
        if (notReady)
        {
            return false;
        }

        if (initial.FailureReason != AssetFailureReason.Unavailable
            || reloaded.FailureReason != AssetFailureReason.Unavailable
            || previous.FailureReason != AssetFailureReason.Unavailable)
        {
            failure = "a previously resolved resource was not Unavailable: " + staleStates
                + " initialDiagnostic=" + initial.Diagnostic + " reloadedDiagnostic=" + reloaded.Diagnostic
                + " previousDiagnostic=" + previous.Diagnostic;
            return false;
        }

        return true;
    }

    private static bool TryReadLifecycleBankIdentity(out AudioBankIdentity? identity)
    {
        identity = null;
        FMOD.Studio.System studioSystem = RuntimeManager.StudioSystem;
        if (!studioSystem.isValid())
        {
            return false;
        }

        FMOD.Studio.Bank[] banks;
        if (studioSystem.getBankList(out banks) != FMOD.RESULT.OK || banks == null)
        {
            return false;
        }

        for (int bankIndex = 0; bankIndex < banks.Length; bankIndex++)
        {
            FMOD.Studio.Bank bank = banks[bankIndex];
            if (bank.handle == IntPtr.Zero)
            {
                continue;
            }

            FMOD.Studio.EventDescription[] descriptions;
            if (bank.getEventList(out descriptions) != FMOD.RESULT.OK || descriptions == null)
            {
                continue;
            }

            for (int eventIndex = 0; eventIndex < descriptions.Length; eventIndex++)
            {
                FMOD.Studio.EventDescription description = descriptions[eventIndex];
                if (description.handle == IntPtr.Zero)
                {
                    continue;
                }

                string path;
                if (description.getPath(out path) != FMOD.RESULT.OK || path != KnownEvent)
                {
                    continue;
                }

                FMOD.Studio.LOADING_STATE loadingState;
                Guid bankId;
                Guid eventId;
                if (bank.getLoadingState(out loadingState) != FMOD.RESULT.OK
                    || bank.getID(out bankId) != FMOD.RESULT.OK
                    || description.getID(out eventId) != FMOD.RESULT.OK)
                {
                    return false;
                }

                identity = new AudioBankIdentity
                {
                    BankGuid = bankId.ToString("N"),
                    BankHandle = bank.handle,
                    LoadingState = loadingState,
                    EventGuid = eventId.ToString("N"),
                    EventHandle = description.handle,
                };
                return true;
            }
        }

        return false;
    }

    private sealed class AudioBankIdentity
    {
        internal string BankGuid { get; set; } = string.Empty;

        internal IntPtr BankHandle { get; set; }

        internal FMOD.Studio.LOADING_STATE LoadingState { get; set; }

        internal string EventGuid { get; set; } = string.Empty;

        internal IntPtr EventHandle { get; set; }

        internal string Describe()
        {
            return "bankGuid=" + BankGuid + " bankHandle=" + FormatHandle(BankHandle)
                + " bankState=" + LoadingState + " eventGuid=" + EventGuid
                + " eventHandle=" + FormatHandle(EventHandle);
        }

        private static string FormatHandle(IntPtr handle)
        {
            return "0x" + handle.ToInt64().ToString("X", CultureInfo.InvariantCulture);
        }
    }
}
