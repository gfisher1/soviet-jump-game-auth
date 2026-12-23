using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Sjg.Api;
using UnityEngine;

namespace Sjg.Auth
{
    /// <summary>
    /// Soviet Jump Game - Authentication Bypass mod.
    ///
    /// The game's login chain (Steam -> PlayFab -> api.fantasticpassion.games) is
    /// dead, so the client hangs forever on the authentication screen. This mod
    /// short-circuits that gate: it brings Steam up (the menu needs it), skips the
    /// failing PlayFab login, injects a synthetic offline session, and lets the
    /// game reach the main menu, play Practice, and host a local bot match.
    ///
    /// It does NOT talk to any server. For online play, install
    /// SJG_ServerConnect on top of this mod.
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency(SjgApi.PluginGuid)]
    public class AuthPlugin : SjgMod
    {
        public const string Guid = "games.gfi.sjg.auth";
        public const string Name = "Soviet Jump Game - Auth Bypass";
        public const string Version = "2.0.0";

        internal static AuthPlugin Instance;
        internal static new ManualLogSource Log;

        /// <summary>
        /// Set by SJG_ServerConnect to take over the MATCHMAKING button. When null,
        /// MATCHMAKING hosts a local bot match (the auth-only behaviour).
        /// </summary>
        public static Action MatchmakingHandler;

        internal static ConfigEntry<bool> ForceDeveloper;
        internal static ConfigEntry<bool> HostLocalMatches;
        internal static ConfigEntry<string> MatchMap;
        internal static ConfigEntry<int> BotCount;
        internal static ConfigEntry<string> HostHotkey;
        internal static ConfigEntry<int> HostPort;
        internal static ConfigEntry<int> LobbyReservedSlots;

        // Fixes
        internal static ConfigEntry<bool> UnlockCharacters;
        internal static ConfigEntry<string> CycleCharacterHotkey;
        internal static ConfigEntry<bool> FixWallHeadStart;
        internal static ConfigEntry<int> WallHeadStartOverride;

        internal static ushort EffectiveHostPort
        {
            get
            {
                try
                {
                    string env = Environment.GetEnvironmentVariable("SJG_HOST_PORT");
                    int port;
                    if (!string.IsNullOrEmpty(env) && int.TryParse(env, out port) && port > 0 && port <= 65535)
                        return (ushort)port;
                }
                catch { }
                return (ushort)Mathf.Clamp(HostPort == null ? 42010 : HostPort.Value, 1, 65535);
            }
        }

        protected override void OnLoad()
        {
            Instance = this;
            Log = Logger;

            ForceDeveloper = Config.Bind("General", "ForceDeveloper", true,
                "Force ClientPermission.IsDeveloper = true (unlocks the in-game dev console).");
            HostLocalMatches = Config.Bind("LocalMatch", "HostLocalMatches", true,
                "Allow hosting a local bot match (Practice-style) with no server.");
            MatchMap = Config.Bind("LocalMatch", "MatchMap", "Soviet Jump Game Map A",
                "Map to host locally.");
            BotCount = Config.Bind("LocalMatch", "BotCount", 20,
                "Number of bots a locally-hosted server spawns.");
            HostPort = Config.Bind("LocalMatch", "HostPort", 42010,
                "UDP port a locally-hosted match listens on.");
            HostHotkey = Config.Bind("LocalMatch", "HostHotkey", "F8",
                "Hotkey to host a local bot match (empty to disable).");
            LobbyReservedSlots = Config.Bind("LocalMatch", "LobbyReservedSlots", 5,
                "Player slots kept free in the lobby for humans.");

            UnlockCharacters = Config.Bind("Fixes", "UnlockCharacters", true,
                "Fix: populate the local character catalog so you are not locked to one character.");
            CycleCharacterHotkey = Config.Bind("Fixes", "CycleCharacterHotkey", "F7",
                "Hotkey to cycle your equipped character (empty to disable).");
            FixWallHeadStart = Config.Bind("Fixes", "FixWallHeadStart", true,
                "Fix: stop the closing wall from spawning already covering most of the map.");
            WallHeadStartOverride = Config.Bind("Fixes", "WallHeadStartOverride", 0,
                "Units of head start the wall spawns with when FixWallHeadStart is on (0 = none).");

            var harmony = new Harmony(Guid);
            harmony.PatchAll(typeof(AuthPatches));
            AuthPatches.PatchBoltServerPort(harmony);

            Log.LogInfo($"{Name} {Version} loaded.");
        }

        protected override void OnApiReady()
        {
            if (UnlockCharacters.Value)
                CharacterUnlock.Install();
        }

        private void Update()
        {
            HandleHotkey(HostHotkey, () => LocalMatch.Host());
            HandleHotkey(CycleCharacterHotkey, () => CharacterUnlock.CycleSkin());
        }

        private void HandleHotkey(ConfigEntry<string> entry, Action action)
        {
            if (entry == null || string.IsNullOrEmpty(entry.Value))
                return;
            try
            {
                KeyCode key;
                if (Enum.TryParse(entry.Value, true, out key) && Input.GetKeyDown(key))
                    action();
            }
            catch (Exception e)
            {
                Log.LogError($"Invalid hotkey '{entry.Value}': {e.Message}");
                entry.Value = "";
            }
        }
    }
}
