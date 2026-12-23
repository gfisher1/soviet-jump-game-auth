namespace Sjg.Auth
{
    /// <summary>
    /// Public bridge so SJG_ServerConnect can use the auth mod's local-host settings
    /// and trigger a local bot match (when matchmaking finds no open server).
    /// </summary>
    public static class LocalMatchBridge
    {
        public static void Host() => LocalMatch.Host();

        /// <summary>The UDP port a local match listens on.</summary>
        public static ushort HostPort => AuthPlugin.EffectiveHostPort;

        /// <summary>The map a local match hosts.</summary>
        public static string HostMap => AuthPlugin.MatchMap == null ? LocalMatch.MapA : AuthPlugin.MatchMap.Value;
    }
}
