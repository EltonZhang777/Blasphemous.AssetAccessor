using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace Blasphemous.AssetAccessor.Internal;

internal sealed class AssetAccessorService
{
    private static readonly object LifecycleGate = new object();
    private static AssetAccessorService _current =
        new AssetAccessorService(null, NullAssetDiagnostics.Instance, -1, false);

    private readonly IAssetRuntime _runtime;
    private IAssetDiagnostics _diagnostics;
    private readonly int _mainThreadId;
    private readonly bool _preparedForUse;

    // Weak history of successfully resolved identifiers. Typed retrieval always rediscovers
    // current candidates first; these entries only classify a missing result as unavailable.
    private readonly Dictionary<string, WeakReference> _visualCache =
        new Dictionary<string, WeakReference>(StringComparer.Ordinal);

    // Metadata-only tombstones for identifiers whose resolved object was unusable and removed.
    private readonly HashSet<string> _unavailableVisuals =
        new HashSet<string>(StringComparer.Ordinal);

    // Audio resources belong to one loaded bank generation. Keeping the last resolved
    // generation lets a missing event distinguish a never-seen path from a stale resolution.
    private readonly Dictionary<string, RuntimeAudioEvent> _audioResolutions =
        new Dictionary<string, RuntimeAudioEvent>(StringComparer.Ordinal);
    private readonly List<AudioPlaybackHandle> _playbackHandles = new List<AudioPlaybackHandle>();
    private bool _disposed;

    private AssetAccessorService(
        IAssetRuntime runtime,
        IAssetDiagnostics diagnostics,
        int mainThreadId,
        bool preparedForUse)
    {
        _runtime = runtime;
        _diagnostics = diagnostics;
        _mainThreadId = mainThreadId;
        _preparedForUse = preparedForUse;
    }

    internal static AssetAccessorService Current => _current;

    internal static void PrepareDiagnostics(IAssetDiagnostics diagnostics)
    {
        if (diagnostics == null)
        {
            throw new ArgumentNullException(nameof(diagnostics));
        }

        lock (LifecycleGate)
        {
            if (!_current._preparedForUse)
            {
                _current._diagnostics = diagnostics;
            }
        }
    }

    internal static void Initialize(IAssetRuntime runtime, IAssetDiagnostics diagnostics, int mainThreadId)
    {
        if (runtime == null)
        {
            throw new ArgumentNullException(nameof(runtime));
        }

        if (diagnostics == null)
        {
            throw new ArgumentNullException(nameof(diagnostics));
        }

        lock (LifecycleGate)
        {
            _current.DisposeCore();
            _current = new AssetAccessorService(runtime, diagnostics, mainThreadId, true);
        }
    }

    internal static void Shutdown()
    {
        lock (LifecycleGate)
        {
            _current.DisposeCore();
        }
    }

    internal static void ResetForTests()
    {
        lock (LifecycleGate)
        {
            _current.DisposeCore();
            _current = new AssetAccessorService(null, NullAssetDiagnostics.Instance, -1, false);
        }
    }

    internal AssetResult<Texture2D> GetTexture(string identifier)
    {
        return GetVisual<Texture2D>(VisualAssetKind.Texture, identifier, "GetTexture");
    }

    internal AssetResult<Sprite> GetSprite(string identifier)
    {
        return GetVisual<Sprite>(VisualAssetKind.Sprite, identifier, "GetSprite");
    }

    internal AssetResult<AudioEventResource> GetAudioEvent(string identifier)
    {
        const string operation = "GetAudioEvent";
        if (identifier == null)
        {
            string misuse = operation + " requires a non-null identifier.";
            ReportMisuse(misuse);
            throw new ArgumentNullException(nameof(identifier), misuse);
        }

        AssetFailureReason availability = GetAvailabilityFailure();
        if (availability != AssetFailureReason.None)
        {
            return Failure<AudioEventResource>(operation, availability, GetAvailabilityDetail());
        }

        if (!AudioEventIdentifiers.TryParseIdentifier(identifier, out string eventPath))
        {
            return Failure<AudioEventResource>(
                operation,
                AssetFailureReason.InvalidIdentifier,
                "Identifier '" + identifier + "' must use the exact prefix 'fmod-event:' followed by a valid FMOD event path beginning 'event:/'.");
        }

        RuntimeAudioEvent[] discovered = DiscoverAudioEvents(out AssetFailureReason discoveryFailure, out string discoveryDetail);
        if (discovered == null)
        {
            return Failure<AudioEventResource>(operation, discoveryFailure, discoveryDetail);
        }

        RuntimeAudioEvent selected = null;
        int matches = 0;
        foreach (RuntimeAudioEvent audioEvent in discovered)
        {
            if (!IsUsableAudioEvent(audioEvent)
                || !string.Equals(audioEvent.EventPath, eventPath, StringComparison.Ordinal))
            {
                continue;
            }

            if (selected == null)
            {
                selected = audioEvent;
                matches = 1;
            }
            else if (!IsSameLoadedEvent(selected, audioEvent))
            {
                selected = null;
                matches = 2;
                break;
            }
        }

        if (matches == 0)
        {
            if (_audioResolutions.ContainsKey(identifier))
            {
                return Failure<AudioEventResource>(
                    operation,
                    AssetFailureReason.Unavailable,
                    "Previously resolved FMOD event for identifier '" + identifier + "' belongs to a bank generation that is no longer loaded.");
            }

            return Failure<AudioEventResource>(
                operation,
                AssetFailureReason.Missing,
                "No currently loaded FMOD event matches identifier '" + identifier + "'.");
        }

        if (matches > 1)
        {
            return Failure<AudioEventResource>(
                operation,
                AssetFailureReason.Ambiguous,
                "Multiple distinct loaded FMOD events match identifier '" + identifier + "'.");
        }

        _audioResolutions[identifier] = selected;
        return AssetResult<AudioEventResource>.Success(
            new AudioEventResource(this, identifier, selected));
    }

    internal AssetResult<AudioEventMetadata> GetAudioEventMetadata(AudioEventResource resource)
    {
        const string operation = "GetAudioEventMetadata";
        if (resource == null)
        {
            throw new ArgumentNullException(nameof(resource));
        }

        AssetFailureReason availability = GetAvailabilityFailure();
        if (availability != AssetFailureReason.None)
        {
            return Failure<AudioEventMetadata>(operation, availability, GetAvailabilityDetail());
        }

        RuntimeAudioEvent[] discovered = DiscoverAudioEvents(out AssetFailureReason discoveryFailure, out string discoveryDetail);
        if (discovered == null)
        {
            return Failure<AudioEventMetadata>(operation, discoveryFailure, discoveryDetail);
        }

        RuntimeAudioEvent resolved = resource.RuntimeEvent;
        foreach (RuntimeAudioEvent audioEvent in discovered)
        {
            if (IsUsableAudioEvent(audioEvent)
                && string.Equals(audioEvent.EventPath, resolved.EventPath, StringComparison.Ordinal)
                && IsSameLoadedEvent(resolved, audioEvent))
            {
                return AssetResult<AudioEventMetadata>.Success(resolved.Metadata);
            }
        }

        return Failure<AudioEventMetadata>(
            operation,
            AssetFailureReason.Unavailable,
            "FMOD event '" + resource.Identifier + "' belongs to a bank generation that is no longer loaded.");
    }

    internal AssetResult<AudioPlaybackHandle> CreatePlayback(AudioEventResource resource)
    {
        const string operation = "CreatePlayback";
        if (resource == null)
        {
            string misuse = operation + " requires a non-null audio event resource.";
            ReportMisuse(misuse);
            throw new ArgumentNullException(nameof(resource), misuse);
        }

        AssetFailureReason availability = GetAvailabilityFailure();
        if (availability != AssetFailureReason.None)
        {
            return Failure<AudioPlaybackHandle>(operation, availability, GetAvailabilityDetail());
        }

        if (!ReferenceEquals(resource.Owner, this))
        {
            return Failure<AudioPlaybackHandle>(
                operation,
                AssetFailureReason.Unavailable,
                "The audio event resource belongs to a previous accessor lifetime.");
        }

        RuntimeAudioEvent runtimeEvent = resource.RuntimeEvent;
        bool generationCurrent;
        string checkFailure;
        if (!TryCheckAudioBankGeneration(runtimeEvent, out generationCurrent, out checkFailure))
        {
            return Failure<AudioPlaybackHandle>(operation, AssetFailureReason.BackendFailure, checkFailure);
        }

        if (!generationCurrent)
        {
            return Failure<AudioPlaybackHandle>(
                operation,
                AssetFailureReason.Unavailable,
                GetStalePlaybackDetail(resource.Identifier));
        }

        IAudioPlaybackRuntime runtimePlayback;
        try
        {
            runtimePlayback = _runtime.CreateAudioPlayback(runtimeEvent);
        }
        catch (Exception exception)
        {
            if (IsAudioBankGenerationNowUnavailable(runtimeEvent))
            {
                return Failure<AudioPlaybackHandle>(
                    operation,
                    AssetFailureReason.Unavailable,
                    GetStalePlaybackDetail(resource.Identifier));
            }

            return Failure<AudioPlaybackHandle>(
                operation,
                AssetFailureReason.BackendFailure,
                "Audio playback creation failed with " + exception.GetType().Name + ": " + exception.Message);
        }

        if (runtimePlayback == null)
        {
            return Failure<AudioPlaybackHandle>(
                operation,
                AssetFailureReason.BackendFailure,
                "Audio playback creation returned no runtime playback.");
        }

        AudioPlaybackHandle handle = new AudioPlaybackHandle(this, runtimeEvent, runtimePlayback);
        _playbackHandles.Add(handle);
        return AssetResult<AudioPlaybackHandle>.Success(handle);
    }

    internal AssetResult<AudioPlaybackState> StartPlayback(AudioPlaybackHandle handle)
    {
        const string operation = "StartPlayback";
        EnsurePlaybackHandleNotReleased(handle, operation);
        AssetFailureReason availability = GetAvailabilityFailure();
        if (availability != AssetFailureReason.None)
        {
            return Failure<AudioPlaybackState>(operation, availability, GetAvailabilityDetail());
        }

        AssetFailureReason bankFailure;
        string bankDetail;
        if (!TryValidatePlaybackBank(handle, out bankFailure, out bankDetail))
        {
            return Failure<AudioPlaybackState>(operation, bankFailure, bankDetail);
        }

        if (handle.State != AudioPlaybackState.Created)
        {
            return Failure<AudioPlaybackState>(
                operation,
                AssetFailureReason.InvalidState,
                "Start requires a newly created handle; current state is " + handle.State + ".");
        }

        try
        {
            handle.RuntimePlayback.Start();
        }
        catch (Exception exception)
        {
            return PlaybackBackendFailure<AudioPlaybackState>(
                operation,
                handle,
                "Audio playback start",
                exception);
        }

        handle.State = AudioPlaybackState.Playing;
        return AssetResult<AudioPlaybackState>.Success(handle.State);
    }

    internal AssetResult<AudioPlaybackState> StopPlayback(AudioPlaybackHandle handle)
    {
        const string operation = "StopPlayback";
        EnsurePlaybackHandleNotReleased(handle, operation);
        AssetFailureReason availability = GetAvailabilityFailure();
        if (availability != AssetFailureReason.None)
        {
            return Failure<AudioPlaybackState>(operation, availability, GetAvailabilityDetail());
        }

        AssetFailureReason bankFailure;
        string bankDetail;
        if (!TryValidatePlaybackBank(handle, out bankFailure, out bankDetail))
        {
            return Failure<AudioPlaybackState>(operation, bankFailure, bankDetail);
        }

        if (handle.State == AudioPlaybackState.Playing)
        {
            AssetFailureReason refreshFailure;
            string refreshDetail;
            if (!TryRefreshPlaybackCompletion(handle, out refreshFailure, out refreshDetail))
            {
                return Failure<AudioPlaybackState>(operation, refreshFailure, refreshDetail);
            }
        }

        if (handle.State != AudioPlaybackState.Playing && handle.State != AudioPlaybackState.Paused)
        {
            return Failure<AudioPlaybackState>(
                operation,
                AssetFailureReason.InvalidState,
                "Stop requires a playing or paused handle; current state is " + handle.State + ".");
        }

        try
        {
            handle.RuntimePlayback.Stop();
        }
        catch (Exception exception)
        {
            return PlaybackBackendFailure<AudioPlaybackState>(
                operation,
                handle,
                "Audio playback stop",
                exception);
        }

        handle.State = AudioPlaybackState.Stopped;
        return AssetResult<AudioPlaybackState>.Success(handle.State);
    }

    internal AssetResult<AudioPlaybackState> PausePlayback(AudioPlaybackHandle handle)
    {
        const string operation = "PausePlayback";
        EnsurePlaybackHandleNotReleased(handle, operation);
        AssetFailureReason availability = GetAvailabilityFailure();
        if (availability != AssetFailureReason.None)
        {
            return Failure<AudioPlaybackState>(operation, availability, GetAvailabilityDetail());
        }

        AssetFailureReason bankFailure;
        string bankDetail;
        if (!TryValidatePlaybackBank(handle, out bankFailure, out bankDetail))
        {
            return Failure<AudioPlaybackState>(operation, bankFailure, bankDetail);
        }

        if (handle.State == AudioPlaybackState.Playing)
        {
            AssetFailureReason refreshFailure;
            string refreshDetail;
            if (!TryRefreshPlaybackCompletion(handle, out refreshFailure, out refreshDetail))
            {
                return Failure<AudioPlaybackState>(operation, refreshFailure, refreshDetail);
            }
        }

        if (handle.State != AudioPlaybackState.Playing)
        {
            return Failure<AudioPlaybackState>(
                operation,
                AssetFailureReason.InvalidState,
                "Pause requires a playing handle; current state is " + handle.State + ".");
        }

        try
        {
            handle.RuntimePlayback.Pause();
        }
        catch (Exception exception)
        {
            return PlaybackBackendFailure<AudioPlaybackState>(
                operation,
                handle,
                "Audio playback pause",
                exception);
        }

        handle.State = AudioPlaybackState.Paused;
        return AssetResult<AudioPlaybackState>.Success(handle.State);
    }

    internal AssetResult<AudioPlaybackState> ResumePlayback(AudioPlaybackHandle handle)
    {
        const string operation = "ResumePlayback";
        EnsurePlaybackHandleNotReleased(handle, operation);
        AssetFailureReason availability = GetAvailabilityFailure();
        if (availability != AssetFailureReason.None)
        {
            return Failure<AudioPlaybackState>(operation, availability, GetAvailabilityDetail());
        }

        AssetFailureReason bankFailure;
        string bankDetail;
        if (!TryValidatePlaybackBank(handle, out bankFailure, out bankDetail))
        {
            return Failure<AudioPlaybackState>(operation, bankFailure, bankDetail);
        }

        if (handle.State != AudioPlaybackState.Paused)
        {
            return Failure<AudioPlaybackState>(
                operation,
                AssetFailureReason.InvalidState,
                "Resume requires a paused handle; current state is " + handle.State + ".");
        }

        try
        {
            handle.RuntimePlayback.Resume();
        }
        catch (Exception exception)
        {
            return PlaybackBackendFailure<AudioPlaybackState>(
                operation,
                handle,
                "Audio playback resume",
                exception);
        }

        handle.State = AudioPlaybackState.Playing;
        return AssetResult<AudioPlaybackState>.Success(handle.State);
    }

    internal AssetResult<AudioPlaybackState> GetPlaybackState(AudioPlaybackHandle handle)
    {
        const string operation = "GetPlaybackState";
        EnsurePlaybackHandleNotReleased(handle, operation);
        AssetFailureReason availability = GetAvailabilityFailure();
        if (availability != AssetFailureReason.None)
        {
            return Failure<AudioPlaybackState>(operation, availability, GetAvailabilityDetail());
        }

        AssetFailureReason bankFailure;
        string bankDetail;
        if (!TryValidatePlaybackBank(handle, out bankFailure, out bankDetail))
        {
            return Failure<AudioPlaybackState>(operation, bankFailure, bankDetail);
        }

        if (handle.State == AudioPlaybackState.Playing)
        {
            AssetFailureReason refreshFailure;
            string refreshDetail;
            if (!TryRefreshPlaybackCompletion(handle, out refreshFailure, out refreshDetail))
            {
                return Failure<AudioPlaybackState>(operation, refreshFailure, refreshDetail);
            }
        }

        return AssetResult<AudioPlaybackState>.Success(handle.State);
    }

    internal AssetResult<bool> ReleasePlayback(AudioPlaybackHandle handle)
    {
        const string operation = "ReleasePlayback";
        EnsurePlaybackHandleNotReleased(handle, operation);
        AssetFailureReason availability = GetAvailabilityFailure();
        if (availability != AssetFailureReason.None)
        {
            return Failure<bool>(operation, availability, GetAvailabilityDetail());
        }

        string failureDetail;
        if (ReleasePlaybackCore(handle, out failureDetail))
        {
            return AssetResult<bool>.Success(true);
        }

        if (IsAudioBankGenerationNowUnavailable(handle.RuntimeEvent))
        {
            handle.IsReleased = true;
            return AssetResult<bool>.Success(true);
        }

        return Failure<bool>(operation, AssetFailureReason.BackendFailure, failureDetail);
    }

    internal AssetResult<VisualCatalogEntry[]> GetVisualCatalog()
    {
        return GetVisualCatalogCore("GetVisualCatalog", null, null);
    }

    internal AssetResult<VisualCatalogEntry[]> GetVisualCatalog(VisualAssetKind kind)
    {
        if (!IsDefinedVisualKind(kind))
        {
            string misuse = "GetVisualCatalog requires a defined VisualAssetKind value.";
            ReportMisuse(misuse);
            throw new ArgumentOutOfRangeException(nameof(kind), kind, misuse);
        }

        return GetVisualCatalogCore("GetVisualCatalog", kind, null);
    }

    internal AssetResult<VisualCatalogEntry[]> SearchVisualCatalog(
        string textFilter,
        VisualAssetKind? kindFilter)
    {
        if (textFilter == null)
        {
            string misuse = "SearchVisualCatalog requires a non-null textFilter.";
            ReportMisuse(misuse);
            throw new ArgumentNullException(nameof(textFilter), misuse);
        }

        if (kindFilter.HasValue && !IsDefinedVisualKind(kindFilter.Value))
        {
            string misuse = "SearchVisualCatalog requires a defined VisualAssetKind value when a kind filter is supplied.";
            ReportMisuse(misuse);
            throw new ArgumentOutOfRangeException(nameof(kindFilter), kindFilter, misuse);
        }

        return GetVisualCatalogCore("SearchVisualCatalog", kindFilter, textFilter);
    }

    internal AssetResult<AssetCatalogEntry[]> GetCatalog()
    {
        return GetCatalogCore("GetCatalog", null, null);
    }

    internal AssetResult<AssetCatalogEntry[]> GetCatalog(AssetKind kind)
    {
        if (!IsDefinedAssetKind(kind))
        {
            string misuse = "GetCatalog requires a defined AssetKind value.";
            ReportMisuse(misuse);
            throw new ArgumentOutOfRangeException(nameof(kind), kind, misuse);
        }

        return GetCatalogCore("GetCatalog", kind, null);
    }

    internal AssetResult<AssetCatalogEntry[]> SearchCatalog(
        string textFilter,
        AssetKind? kindFilter)
    {
        if (textFilter == null)
        {
            string misuse = "SearchCatalog requires a non-null textFilter.";
            ReportMisuse(misuse);
            throw new ArgumentNullException(nameof(textFilter), misuse);
        }

        if (kindFilter.HasValue && !IsDefinedAssetKind(kindFilter.Value))
        {
            string misuse = "SearchCatalog requires a defined AssetKind value when a kind filter is supplied.";
            ReportMisuse(misuse);
            throw new ArgumentOutOfRangeException(nameof(kindFilter), kindFilter, misuse);
        }

        return GetCatalogCore("SearchCatalog", kindFilter, textFilter);
    }

    private AssetResult<T> GetVisual<T>(VisualAssetKind kind, string identifier, string operation)
        where T : UnityEngine.Object
    {
        if (identifier == null)
        {
            string misuse = operation + " requires a non-null identifier.";
            ReportMisuse(misuse);
            throw new ArgumentNullException(nameof(identifier), misuse);
        }

        AssetFailureReason availability = GetAvailabilityFailure();
        if (availability != AssetFailureReason.None)
        {
            return Failure<T>(operation, availability, GetAvailabilityDetail());
        }

        string expectedPrefix = GetVisualPrefix(kind);
        if (!identifier.StartsWith(expectedPrefix, StringComparison.Ordinal)
            || identifier.Length == expectedPrefix.Length)
        {
            return Failure<T>(
                operation,
                AssetFailureReason.InvalidIdentifier,
                "Identifier '" + identifier + "' must be a non-empty payload after the exact prefix '" + expectedPrefix + "'.");
        }

        string name = identifier.Substring(expectedPrefix.Length);
        RuntimeVisual[] discovered = DiscoverVisuals(out AssetFailureReason discoveryFailure, out string discoveryDetail);
        if (discovered == null)
        {
            return Failure<T>(operation, discoveryFailure, discoveryDetail);
        }

        T selected = null;
        int matches = 0;
        foreach (RuntimeVisual visual in discovered)
        {
            if (visual == null
                || visual.Kind != kind
                || ReferenceEquals(visual.Resource, null)
                || !string.Equals(visual.Name, name, StringComparison.Ordinal))
            {
                continue;
            }

            T typed = visual.Resource as T;
            if (ReferenceEquals(typed, null))
            {
                continue;
            }

            if (!TryCheckLiveness(visual.Resource, out bool alive, out string livenessFailure))
            {
                return Failure<T>(operation, AssetFailureReason.BackendFailure, livenessFailure);
            }

            if (!alive)
            {
                continue;
            }

            if (ReferenceEquals(selected, null))
            {
                selected = typed;
                matches = 1;
            }
            else if (!ReferenceEquals(selected, typed))
            {
                selected = null;
                matches = 2;
                break;
            }
        }

        string typeName = GetVisualTypeName(kind);
        if (matches == 0)
        {
            if (TryIdentifyUnavailableVisual<T>(identifier, out string livenessFailure))
            {
                return Failure<T>(
                    operation,
                    AssetFailureReason.Unavailable,
                    "Previously resolved " + typeName + " for identifier '" + identifier + "' is no longer usable and no live replacement exists.");
            }

            if (livenessFailure != null)
            {
                return Failure<T>(operation, AssetFailureReason.BackendFailure, livenessFailure);
            }

            return Failure<T>(
                operation,
                AssetFailureReason.Missing,
                "No live " + typeName + " matches identifier '" + identifier + "'.");
        }

        if (matches > 1)
        {
            return Failure<T>(
                operation,
                AssetFailureReason.Ambiguous,
                "Multiple live " + typeName + " candidates match identifier '" + identifier + "'.");
        }

        _visualCache[identifier] = new WeakReference(selected);
        _unavailableVisuals.Remove(identifier);
        return AssetResult<T>.Success(selected);
    }

    private AssetResult<VisualCatalogEntry[]> GetVisualCatalogCore(
        string operation,
        VisualAssetKind? kindFilter,
        string textFilter)
    {
        AssetFailureReason availability = GetAvailabilityFailure();
        if (availability != AssetFailureReason.None)
        {
            return Failure<VisualCatalogEntry[]>(operation, availability, GetAvailabilityDetail());
        }

        RuntimeVisual[] discovered = DiscoverVisuals(out AssetFailureReason discoveryFailure, out string discoveryDetail);
        if (discovered == null)
        {
            return Failure<VisualCatalogEntry[]>(operation, discoveryFailure, discoveryDetail);
        }

        Dictionary<string, CatalogAccumulator> groups =
            new Dictionary<string, CatalogAccumulator>(StringComparer.Ordinal);
        foreach (RuntimeVisual visual in discovered)
        {
            if (visual == null
                || (kindFilter.HasValue && visual.Kind != kindFilter.Value)
                || !IsDefinedVisualKind(visual.Kind)
                || ReferenceEquals(visual.Resource, null)
                || !IsExpectedVisualResource(visual.Kind, visual.Resource)
                || string.IsNullOrEmpty(visual.Name))
            {
                continue;
            }

            string identifier = GetVisualPrefix(visual.Kind) + visual.Name;
            if (textFilter != null && identifier.IndexOf(textFilter, StringComparison.Ordinal) < 0)
            {
                continue;
            }

            if (!TryCheckLiveness(visual.Resource, out bool alive, out string livenessFailure))
            {
                return Failure<VisualCatalogEntry[]>(operation, AssetFailureReason.BackendFailure, livenessFailure);
            }

            if (!alive)
            {
                continue;
            }

            if (groups.TryGetValue(identifier, out CatalogAccumulator existing))
            {
                if (!ReferenceEquals(existing.Resource, visual.Resource))
                {
                    existing.IsAmbiguous = true;
                }
            }
            else
            {
                groups.Add(identifier, new CatalogAccumulator(visual.Kind, identifier, visual.Resource));
            }
        }

        List<VisualCatalogEntry> entries = new List<VisualCatalogEntry>(groups.Count);
        foreach (CatalogAccumulator group in groups.Values)
        {
            entries.Add(new VisualCatalogEntry(group.Kind, group.Identifier, group.IsAmbiguous));
        }

        entries.Sort(CompareCatalogEntries);
        return AssetResult<VisualCatalogEntry[]>.Success(entries.ToArray());
    }

    private AssetResult<AssetCatalogEntry[]> GetCatalogCore(
        string operation,
        AssetKind? kindFilter,
        string textFilter)
    {
        AssetFailureReason availability = GetAvailabilityFailure();
        if (availability != AssetFailureReason.None)
        {
            return Failure<AssetCatalogEntry[]>(operation, availability, GetAvailabilityDetail());
        }

        bool includeVisuals = !kindFilter.HasValue || kindFilter.Value != AssetKind.AudioEvent;
        bool includeAudio = !kindFilter.HasValue || kindFilter.Value == AssetKind.AudioEvent;
        RuntimeVisual[] visuals = null;
        RuntimeAudioEvent[] audioEvents = null;
        if (includeVisuals)
        {
            visuals = DiscoverVisuals(out AssetFailureReason visualFailure, out string visualDetail);
            if (visuals == null)
            {
                return Failure<AssetCatalogEntry[]>(operation, visualFailure, visualDetail);
            }
        }

        if (includeAudio)
        {
            audioEvents = DiscoverAudioEvents(out AssetFailureReason audioFailure, out string audioDetail);
            if (audioEvents == null)
            {
                return Failure<AssetCatalogEntry[]>(operation, audioFailure, audioDetail);
            }
        }

        Dictionary<string, AssetCatalogAccumulator> groups =
            new Dictionary<string, AssetCatalogAccumulator>(StringComparer.Ordinal);
        if (visuals != null)
        {
            foreach (RuntimeVisual visual in visuals)
            {
                if (visual == null
                    || !IsDefinedVisualKind(visual.Kind)
                    || ReferenceEquals(visual.Resource, null)
                    || !IsExpectedVisualResource(visual.Kind, visual.Resource)
                    || string.IsNullOrEmpty(visual.Name))
                {
                    continue;
                }

                AssetKind kind = visual.Kind == VisualAssetKind.Sprite
                    ? AssetKind.Sprite
                    : AssetKind.Texture;
                if (kindFilter.HasValue && kind != kindFilter.Value)
                {
                    continue;
                }

                string identifier = GetVisualPrefix(visual.Kind) + visual.Name;
                if (textFilter != null && identifier.IndexOf(textFilter, StringComparison.Ordinal) < 0)
                {
                    continue;
                }

                if (!TryCheckLiveness(visual.Resource, out bool alive, out string livenessFailure))
                {
                    return Failure<AssetCatalogEntry[]>(operation, AssetFailureReason.BackendFailure, livenessFailure);
                }

                if (!alive)
                {
                    continue;
                }

                if (groups.TryGetValue(identifier, out AssetCatalogAccumulator existingVisual))
                {
                    if (!ReferenceEquals(existingVisual.VisualResource, visual.Resource))
                    {
                        existingVisual.IsAmbiguous = true;
                    }
                }
                else
                {
                    groups.Add(
                        identifier,
                        new AssetCatalogAccumulator(kind, identifier, visual.Resource, null));
                }
            }
        }

        if (audioEvents != null)
        {
            foreach (RuntimeAudioEvent audioEvent in audioEvents)
            {
                if (!IsUsableAudioEvent(audioEvent))
                {
                    continue;
                }

                if (kindFilter.HasValue && kindFilter.Value != AssetKind.AudioEvent)
                {
                    continue;
                }

                string identifier = AudioEventIdentifiers.GetIdentifier(audioEvent.EventPath);
                if (textFilter != null && identifier.IndexOf(textFilter, StringComparison.Ordinal) < 0)
                {
                    continue;
                }

                if (groups.TryGetValue(identifier, out AssetCatalogAccumulator existingAudio))
                {
                    if (!IsSameLoadedEvent(existingAudio.AudioEvent, audioEvent))
                    {
                        existingAudio.IsAmbiguous = true;
                    }
                }
                else
                {
                    groups.Add(
                        identifier,
                        new AssetCatalogAccumulator(AssetKind.AudioEvent, identifier, null, audioEvent));
                }
            }
        }

        List<AssetCatalogEntry> entries = new List<AssetCatalogEntry>(groups.Count);
        foreach (AssetCatalogAccumulator group in groups.Values)
        {
            entries.Add(new AssetCatalogEntry(group.Kind, group.Identifier, group.IsAmbiguous));
        }

        entries.Sort(CompareAssetCatalogEntries);
        return AssetResult<AssetCatalogEntry[]>.Success(entries.ToArray());
    }

    private bool TryIdentifyUnavailableVisual<T>(string identifier, out string failure)
        where T : UnityEngine.Object
    {
        failure = null;
        if (_unavailableVisuals.Contains(identifier))
        {
            return true;
        }

        if (!_visualCache.TryGetValue(identifier, out WeakReference entry))
        {
            return false;
        }

        T cached = entry.Target as T;
        if (ReferenceEquals(cached, null))
        {
            _visualCache.Remove(identifier);
            _unavailableVisuals.Add(identifier);
            return true;
        }

        if (!TryCheckLiveness(cached, out bool alive, out string livenessFailure))
        {
            failure = livenessFailure;
            return false;
        }

        if (alive)
        {
            return false;
        }

        _visualCache.Remove(identifier);
        _unavailableVisuals.Add(identifier);
        return true;
    }

    private RuntimeVisual[] DiscoverVisuals(out AssetFailureReason failureReason, out string failureDetail)
    {
        failureReason = AssetFailureReason.None;
        failureDetail = null;
        RuntimeVisual[] discovered;
        try
        {
            discovered = _runtime.DiscoverVisuals();
        }
        catch (Exception exception)
        {
            failureReason = AssetFailureReason.BackendFailure;
            failureDetail = "Visual discovery failed with " + exception.GetType().Name + ": " + exception.Message;
            return null;
        }

        if (discovered == null)
        {
            failureReason = AssetFailureReason.BackendFailure;
            failureDetail = "Visual discovery returned no result collection.";
            return null;
        }

        return discovered;
    }

    private RuntimeAudioEvent[] DiscoverAudioEvents(out AssetFailureReason failureReason, out string failureDetail)
    {
        failureReason = AssetFailureReason.None;
        failureDetail = null;
        RuntimeAudioEvent[] discovered;
        try
        {
            discovered = _runtime.DiscoverAudioEvents();
        }
        catch (Exception exception)
        {
            failureReason = AssetFailureReason.BackendFailure;
            failureDetail = "Audio event discovery failed with " + exception.GetType().Name + ": " + exception.Message;
            return null;
        }

        if (discovered == null)
        {
            failureReason = AssetFailureReason.BackendFailure;
            failureDetail = "Audio event discovery returned no result collection.";
            return null;
        }

        return discovered;
    }

    private static bool IsUsableAudioEvent(RuntimeAudioEvent audioEvent)
    {
        return audioEvent != null
            && AudioEventIdentifiers.IsValidEventPath(audioEvent.EventPath)
            && audioEvent.EventIdentity != null
            && audioEvent.BankGeneration != null
            && audioEvent.Metadata != null;
    }

    private static bool IsSameLoadedEvent(RuntimeAudioEvent left, RuntimeAudioEvent right)
    {
        return ReferenceEquals(left.BankGeneration, right.BankGeneration)
            && Equals(left.EventIdentity, right.EventIdentity);
    }

    private bool TryCheckLiveness(UnityEngine.Object resource, out bool alive, out string failure)
    {
        try
        {
            alive = _runtime.IsAlive(resource);
            failure = null;
            return true;
        }
        catch (Exception exception)
        {
            alive = false;
            failure = "Liveness check failed with " + exception.GetType().Name + ": " + exception.Message;
            return false;
        }
    }

    private void EnsurePlaybackHandleNotReleased(AudioPlaybackHandle handle, string operation)
    {
        if (!handle.IsReleased)
        {
            return;
        }

        string misuse = operation + " requires an audio playback handle that has not been released.";
        ReportMisuse(misuse);
        throw new ObjectDisposedException("AudioPlaybackHandle", misuse);
    }

    private bool TryCheckAudioBankGeneration(
        RuntimeAudioEvent runtimeEvent,
        out bool current,
        out string failure)
    {
        current = false;
        failure = null;
        if (runtimeEvent == null || runtimeEvent.BankGeneration == null)
        {
            return true;
        }

        try
        {
            current = _runtime.IsAudioBankGenerationCurrent(runtimeEvent.BankGeneration);
            return true;
        }
        catch (Exception exception)
        {
            failure = "Audio bank generation check failed with "
                + exception.GetType().Name
                + ": "
                + exception.Message;
            return false;
        }
    }

    private bool TryValidatePlaybackBank(
        AudioPlaybackHandle handle,
        out AssetFailureReason failureReason,
        out string failureDetail)
    {
        failureReason = AssetFailureReason.None;
        failureDetail = null;
        bool current;
        string checkFailure;
        if (!TryCheckAudioBankGeneration(handle.RuntimeEvent, out current, out checkFailure))
        {
            failureReason = AssetFailureReason.BackendFailure;
            failureDetail = checkFailure;
            return false;
        }

        if (!current)
        {
            failureReason = AssetFailureReason.Unavailable;
            failureDetail = GetStalePlaybackDetail(handle.RuntimeEvent.EventPath);
            return false;
        }

        return true;
    }

    private bool IsAudioBankGenerationNowUnavailable(RuntimeAudioEvent runtimeEvent)
    {
        bool current;
        string checkFailure;
        return TryCheckAudioBankGeneration(runtimeEvent, out current, out checkFailure) && !current;
    }

    private static string GetStalePlaybackDetail(string identifier)
    {
        return "FMOD event '" + identifier + "' belongs to a bank generation that is no longer loaded.";
    }

    private bool TryRefreshPlaybackCompletion(
        AudioPlaybackHandle handle,
        out AssetFailureReason failureReason,
        out string failureDetail)
    {
        failureReason = AssetFailureReason.None;
        failureDetail = null;
        if (handle.State != AudioPlaybackState.Playing)
        {
            return true;
        }

        RuntimeAudioPlaybackStatus status;
        try
        {
            status = handle.RuntimePlayback.GetStatus();
        }
        catch (Exception exception)
        {
            if (IsAudioBankGenerationNowUnavailable(handle.RuntimeEvent))
            {
                failureReason = AssetFailureReason.Unavailable;
                failureDetail = GetStalePlaybackDetail(handle.RuntimeEvent.EventPath);
                return false;
            }

            failureReason = AssetFailureReason.BackendFailure;
            failureDetail = "Audio playback state query failed with "
                + exception.GetType().Name
                + ": "
                + exception.Message;
            return false;
        }

        if (status != RuntimeAudioPlaybackStatus.Playing)
        {
            handle.State = AudioPlaybackState.Completed;
        }

        return true;
    }

    private AssetResult<T> PlaybackBackendFailure<T>(
        string operation,
        AudioPlaybackHandle handle,
        string action,
        Exception exception)
    {
        if (IsAudioBankGenerationNowUnavailable(handle.RuntimeEvent))
        {
            return Failure<T>(
                operation,
                AssetFailureReason.Unavailable,
                GetStalePlaybackDetail(handle.RuntimeEvent.EventPath));
        }

        return Failure<T>(
            operation,
            AssetFailureReason.BackendFailure,
            action + " failed with " + exception.GetType().Name + ": " + exception.Message);
    }

    private bool ReleasePlaybackCore(AudioPlaybackHandle handle, out string failureDetail)
    {
        failureDetail = null;
        bool current;
        try
        {
            current = _runtime.IsAudioBankGenerationCurrent(handle.RuntimeEvent.BankGeneration);
        }
        catch (Exception exception)
        {
            failureDetail = "Audio bank generation check failed with "
                + exception.GetType().Name
                + ": "
                + exception.Message;
            handle.IsReleased = true;
            return false;
        }

        if (current)
        {
            if (handle.State == AudioPlaybackState.Playing || handle.State == AudioPlaybackState.Paused)
            {
                try
                {
                    handle.RuntimePlayback.Stop();
                }
                catch (Exception exception)
                {
                    string stopFailure = "Audio playback stop failed with "
                        + exception.GetType().Name
                        + ": "
                        + exception.Message;
                    bool stillCurrent;
                    string checkFailure;
                    if (!TryCheckAudioBankGeneration(handle.RuntimeEvent, out stillCurrent, out checkFailure))
                    {
                        failureDetail = stopFailure + " " + checkFailure;
                        return false;
                    }

                    if (!stillCurrent)
                    {
                        handle.IsReleased = true;
                        return true;
                    }

                    // Keep ownership of the still-current native instance so a later Release can
                    // retry Stop. Releasing after a failed Stop would violate the stop-before-release
                    // contract.
                    failureDetail = stopFailure;
                    return false;
                }
            }

            try
            {
                handle.RuntimePlayback.Release();
            }
            catch (Exception exception)
            {
                string releaseFailure = "Audio playback release failed with "
                    + exception.GetType().Name
                    + ": "
                    + exception.Message;
                failureDetail = failureDetail == null ? releaseFailure : failureDetail + " " + releaseFailure;
            }
        }

        handle.IsReleased = true;
        return failureDetail == null;
    }

    private AssetFailureReason GetAvailabilityFailure()
    {
        if (!_preparedForUse || _disposed)
        {
            return AssetFailureReason.NotReady;
        }

        if (Thread.CurrentThread.ManagedThreadId != _mainThreadId)
        {
            return AssetFailureReason.WrongThread;
        }

        return AssetFailureReason.None;
    }

    private static string GetAvailabilityDetail()
    {
        return "The service is unavailable before initialization or after disposal, or the caller is not on the Unity main thread.";
    }

    private static bool IsDefinedVisualKind(VisualAssetKind kind)
    {
        return kind == VisualAssetKind.Sprite || kind == VisualAssetKind.Texture;
    }

    private static bool IsDefinedAssetKind(AssetKind kind)
    {
        return kind == AssetKind.AudioEvent
            || kind == AssetKind.Sprite
            || kind == AssetKind.Texture;
    }

    private static string GetVisualPrefix(VisualAssetKind kind)
    {
        switch (kind)
        {
            case VisualAssetKind.Sprite:
                return "sprite:";
            case VisualAssetKind.Texture:
                return "texture:";
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "Undefined visual asset kind.");
        }
    }

    private static string GetAssetPrefix(AssetKind kind)
    {
        switch (kind)
        {
            case AssetKind.AudioEvent:
                return AudioEventIdentifiers.IdentifierPrefix;
            case AssetKind.Sprite:
                return GetVisualPrefix(VisualAssetKind.Sprite);
            case AssetKind.Texture:
                return GetVisualPrefix(VisualAssetKind.Texture);
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "Undefined asset kind.");
        }
    }

    private static string GetVisualTypeName(VisualAssetKind kind)
    {
        return kind == VisualAssetKind.Sprite ? "Sprite" : "Texture2D";
    }

    private static bool IsExpectedVisualResource(VisualAssetKind kind, UnityEngine.Object resource)
    {
        if (kind == VisualAssetKind.Sprite)
        {
            return resource is Sprite;
        }

        if (kind == VisualAssetKind.Texture)
        {
            return resource is Texture2D;
        }

        return false;
    }

    private static int CompareCatalogEntries(VisualCatalogEntry left, VisualCatalogEntry right)
    {
        int kindComparison = string.CompareOrdinal(GetVisualPrefix(left.Kind), GetVisualPrefix(right.Kind));
        if (kindComparison != 0)
        {
            return kindComparison;
        }

        return string.CompareOrdinal(left.Identifier, right.Identifier);
    }

    private static int CompareAssetCatalogEntries(AssetCatalogEntry left, AssetCatalogEntry right)
    {
        int kindComparison = string.CompareOrdinal(GetAssetPrefix(left.Kind), GetAssetPrefix(right.Kind));
        if (kindComparison != 0)
        {
            return kindComparison;
        }

        return string.CompareOrdinal(left.Identifier, right.Identifier);
    }

    private AssetResult<T> Failure<T>(string operation, AssetFailureReason reason, string detail)
    {
        string diagnostic = operation + " failed (" + reason + "): " + detail;
        ReportFailure(reason, diagnostic);
        return AssetResult<T>.Failure(reason, diagnostic);
    }

    private void ReportFailure(AssetFailureReason reason, string diagnostic)
    {
        try
        {
            _diagnostics.ReportFailure(reason, diagnostic);
        }
        catch
        {
            // Diagnostics never change the operation's deterministic result.
        }
    }

    private void ReportMisuse(string diagnostic)
    {
        try
        {
            _diagnostics.ReportMisuse(diagnostic);
        }
        catch
        {
            // Diagnostics never replace the documented misuse exception.
        }
    }

    private void DisposeCore()
    {
        _disposed = true;
        AudioPlaybackHandle[] handles = _playbackHandles.ToArray();
        foreach (AudioPlaybackHandle handle in handles)
        {
            if (handle.IsReleased)
            {
                continue;
            }

            try
            {
                string ignored;
                ReleasePlaybackCore(handle, out ignored);
            }
            catch
            {
                // Disposal must release every managed handle even if native cleanup misbehaves.
            }
            finally
            {
                handle.IsReleased = true;
            }
        }

        _playbackHandles.Clear();
        _visualCache.Clear();
        _unavailableVisuals.Clear();
        _audioResolutions.Clear();
    }

    private sealed class CatalogAccumulator
    {
        public CatalogAccumulator(VisualAssetKind kind, string identifier, UnityEngine.Object resource)
        {
            Kind = kind;
            Identifier = identifier;
            Resource = resource;
        }

        public VisualAssetKind Kind { get; }

        public string Identifier { get; }

        public UnityEngine.Object Resource { get; }

        public bool IsAmbiguous { get; set; }
    }

    private sealed class AssetCatalogAccumulator
    {
        public AssetCatalogAccumulator(
            AssetKind kind,
            string identifier,
            UnityEngine.Object visualResource,
            RuntimeAudioEvent audioEvent)
        {
            Kind = kind;
            Identifier = identifier;
            VisualResource = visualResource;
            AudioEvent = audioEvent;
        }

        public AssetKind Kind { get; }

        public string Identifier { get; }

        public UnityEngine.Object VisualResource { get; }

        public RuntimeAudioEvent AudioEvent { get; }

        public bool IsAmbiguous { get; set; }
    }
}
