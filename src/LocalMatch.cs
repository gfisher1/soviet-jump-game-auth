using System;
using System.Collections;
using System.Reflection;
using UnityEngine;
using UdpKit;

namespace Sjg.Auth
{
    /// <summary>Hosting a local bot match (no server required).</summary>
    internal static class LocalMatch
    {
        internal const string MapA = "Soviet Jump Game Map A";
        internal const string MapB = "Soviet Jump Game Map B";
        internal const string MapMoon = "Soviet Jump Game Map Moon";
        internal const string Tutorial = "Soviet Jump Game Tutorial";

        private static float _lastHost;

        internal static void Host(string map = null)
        {
            if (Time.unscaledTime - _lastHost < 3f) return;
            _lastHost = Time.unscaledTime;
            try
            {
                map = string.IsNullOrEmpty(map) ? AuthPlugin.MatchMap.Value : map;
                if (string.IsNullOrEmpty(map)) map = MapA;

                int bots = Mathf.Max(0, AuthPlugin.BotCount.Value);
                NetworkDebugSettings nds = NetworkDebugSettings.Instance;
                nds.ServerBotAmount = (uint)bots;
                nds.ServerBotSkinRandomization = false;
                nds.ClientBotSkinRandomization = false;

                ushort port = AuthPlugin.EffectiveHostPort;
                AuthPlugin.Log.LogInfo("Hosting local match: map='" + map + "', bots=" + bots + ", port=" + port);
                StartBoltServer(new UdpEndPoint(UdpIPv4Address.Any, port), map);
            }
            catch (Exception e)
            {
                AuthPlugin.Log.LogError("Failed to host local match: " + e);
            }
        }

        private static MethodInfo _startServer;

        private static void StartBoltServer(UdpEndPoint endpoint, string map)
        {
            if (_startServer == null)
            {
                Type launcher = null;
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = asm.GetType("Bolt.BoltLauncher", false) ?? asm.GetType("BoltLauncher", false);
                    if (t != null) { launcher = t; break; }
                }
                if (launcher == null) throw new InvalidOperationException("Could not find BoltLauncher.");
                _startServer = launcher.GetMethod("StartServer", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(UdpEndPoint), typeof(string) }, null);
                if (_startServer == null) throw new InvalidOperationException("Could not find BoltLauncher.StartServer(UdpEndPoint,string).");
            }
            _startServer.Invoke(null, new object[] { endpoint, map });
        }
    }
}
