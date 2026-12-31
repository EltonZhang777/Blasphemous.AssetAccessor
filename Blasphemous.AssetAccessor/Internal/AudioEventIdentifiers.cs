using System;

namespace Blasphemous.AssetAccessor.Internal;

internal static class AudioEventIdentifiers
{
    internal const string IdentifierPrefix = "fmod-event:";
    internal const string EventPathPrefix = "event:/";

    internal static bool TryParseIdentifier(string identifier, out string eventPath)
    {
        eventPath = null;
        if (identifier == null
            || !identifier.StartsWith(IdentifierPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        string path = identifier.Substring(IdentifierPrefix.Length);
        if (!IsValidEventPath(path))
        {
            return false;
        }

        eventPath = path;
        return true;
    }

    internal static bool IsValidEventPath(string eventPath)
    {
        if (eventPath == null
            || !eventPath.StartsWith(EventPathPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        string payload = eventPath.Substring(EventPathPrefix.Length);
        if (payload.Length == 0)
        {
            return false;
        }

        foreach (char character in eventPath)
        {
            if (char.IsControl(character))
            {
                return false;
            }
        }

        string[] segments = payload.Split('/');
        foreach (string segment in segments)
        {
            if (segment.Length == 0 || segment.Trim().Length != segment.Length)
            {
                return false;
            }
        }

        return true;
    }

    internal static string GetIdentifier(string eventPath)
    {
        return IdentifierPrefix + eventPath;
    }
}
