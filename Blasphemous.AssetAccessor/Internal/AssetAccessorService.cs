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
    private readonly Dictionary<string, WeakReference> _textureCache =
        new Dictionary<string, WeakReference>(StringComparer.Ordinal);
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
        if (identifier == null)
        {
            string misuse = "GetTexture requires a non-null identifier.";
            ReportMisuse(misuse);
            throw new ArgumentNullException(nameof(identifier), misuse);
        }

        AssetFailureReason availability = GetAvailabilityFailure();
        if (availability != AssetFailureReason.None)
        {
            return Failure<Texture2D>("GetTexture", availability, GetAvailabilityDetail());
        }

        const string expectedPrefix = "texture:";
        if (!identifier.StartsWith(expectedPrefix, StringComparison.Ordinal)
            || identifier.Length == expectedPrefix.Length)
        {
            return Failure<Texture2D>(
                "GetTexture",
                AssetFailureReason.InvalidIdentifier,
                "Identifier '" + identifier + "' must be a non-empty payload after the exact prefix 'texture:'.");
        }

        string name = identifier.Substring(expectedPrefix.Length);
        if (TryGetCachedTexture(name, out Texture2D cached, out string cacheFailure))
        {
            return AssetResult<Texture2D>.Success(cached);
        }

        if (cacheFailure != null)
        {
            return Failure<Texture2D>("GetTexture", AssetFailureReason.BackendFailure, cacheFailure);
        }

        RuntimeVisual[] discovered;
        try
        {
            discovered = _runtime.DiscoverTextures();
        }
        catch (Exception exception)
        {
            return Failure<Texture2D>(
                "GetTexture",
                AssetFailureReason.BackendFailure,
                "Texture discovery failed with " + exception.GetType().Name + ": " + exception.Message);
        }

        if (discovered == null)
        {
            return Failure<Texture2D>(
                "GetTexture",
                AssetFailureReason.BackendFailure,
                "Texture discovery returned no result collection.");
        }

        Texture2D selected = null;
        int matches = 0;
        foreach (RuntimeVisual visual in discovered)
        {
            if (visual == null
                || ReferenceEquals(visual.Resource, null)
                || !string.Equals(visual.Name, name, StringComparison.Ordinal))
            {
                continue;
            }

            if (!TryCheckLiveness(visual.Resource, out bool alive, out string livenessFailure))
            {
                return Failure<Texture2D>("GetTexture", AssetFailureReason.BackendFailure, livenessFailure);
            }

            if (!alive)
            {
                continue;
            }

            matches++;
            if (ReferenceEquals(selected, null))
            {
                selected = visual.Resource;
            }
            else if (!ReferenceEquals(selected, visual.Resource))
            {
                selected = null;
                matches = 2;
                break;
            }
        }

        if (matches == 0)
        {
            _textureCache.Remove(name);
            return Failure<Texture2D>(
                "GetTexture",
                AssetFailureReason.Missing,
                "No live Texture2D matches identifier '" + identifier + "'.");
        }

        if (matches > 1)
        {
            _textureCache.Remove(name);
            return Failure<Texture2D>(
                "GetTexture",
                AssetFailureReason.Ambiguous,
                "Multiple live Texture2D candidates match identifier '" + identifier + "'.");
        }

        _textureCache[name] = new WeakReference(selected);
        return AssetResult<Texture2D>.Success(selected);
    }

    private bool TryGetCachedTexture(string name, out Texture2D cached, out string failure)
    {
        cached = null;
        failure = null;
        if (!_textureCache.TryGetValue(name, out WeakReference entry))
        {
            return false;
        }

        cached = entry.Target as Texture2D;
        if (ReferenceEquals(cached, null))
        {
            _textureCache.Remove(name);
            cached = null;
            return false;
        }

        if (!TryCheckLiveness(cached, out bool alive, out string livenessFailure))
        {
            _textureCache.Remove(name);
            cached = null;
            failure = livenessFailure;
            return false;
        }

        if (alive)
        {
            return true;
        }

        _textureCache.Remove(name);
        cached = null;
        return false;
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
        _textureCache.Clear();
    }
}
