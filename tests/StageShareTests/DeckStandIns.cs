using System;

namespace GridNrootUpdate;

// What the linked deck files need from the rest of the plugin, without Dalamud.

/// <summary>The relay settings the socket reads.</summary>
internal sealed class PluginConfig
{
    public const string VenueRelayUrl = "https://api.nroot.io";

    public string BackendBaseUrl { get; set; } = VenueRelayUrl;

    public bool BackendEnabled { get; set; } = true;
}

/// <summary>The arcade loader's log, which these tests never reach.</summary>
internal static class PluginService
{
    public static SilentLog Log { get; } = new();

    internal sealed class SilentLog
    {
        public void Warning(Exception exception, string template, params object?[] values)
        {
        }
    }
}
