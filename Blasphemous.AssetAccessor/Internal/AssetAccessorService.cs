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
        _visualCache.Clear();
        _unavailableVisuals.Clear();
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
}
