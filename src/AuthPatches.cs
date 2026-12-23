using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UdpKit;
using UnityEngine;

namespace Sjg.Auth
{
    /// <summary>
    /// Harmony patches that remove the client's dependency on the dead services and
    /// make the local bot match behave. Everything server-related lives in the
    /// SJG_ServerConnect mod instead.
    /// </summary>
    internal static class AuthPatches
    {
        // CheckForAuth runs at BeforeSceneLoad and kicks off the failing Steam->PlayFab
        // login. We replace the flow but still bring Steam up (the menu needs it).
        [HarmonyPrefix]
        [HarmonyPatch(typeof(EPB.Networking.Authentication), "CheckForAuth")]
        private static bool CheckForAuth_Prefix()
        {
            try
            {
                if (!Steamworks.SteamClient.IsValid)
                {
                    AuthPlugin.Log.LogInfo("Initializing Steam client.");
                    Steamworks.SteamClient.Init(1072710u);
                    LobbyManager.Initialize();
                }
            }
            catch (Exception e)
            {
                AuthPlugin.Log.LogWarning("Steam initialization failed (continuing without Steam): " + e.Message);
            }
            return false;
        }

        // ForceUpdatePlayFab.AuthenticationRoutine blocks forever on a login that never
        // succeeds. Skip it, flag Initialized, and hand back an empty coroutine.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(ForceUpdatePlayFab), "AuthenticationRoutine")]
        private static bool AuthenticationRoutine_Prefix(ref IEnumerator __result)
        {
            ForceUpdatePlayFab.Initialized = true;
            __result = EmptyRoutine();
            return false;
        }

        private static IEnumerator EmptyRoutine() { yield break; }

        // Unlock the developer console.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(ClientPermission), "get_IsDeveloper")]
        private static void IsDeveloper_Postfix(ref bool __result)
        {
            if (AuthPlugin.ForceDeveloper.Value)
                __result = true;
        }

        // MATCHMAKING -> host a local bot match instead of contacting the dead services.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(EPB.Networking.MatchConnection), "ConnectToMatchmaking")]
        private static bool ConnectToMatchmaking_Prefix()
        {
            var handler = AuthPlugin.MatchmakingHandler;
            if (handler != null) handler();
            else LocalMatch.Host();
            return false;
        }

        private static FieldInfo _retrievedNameField;
        private static MethodInfo _assignAllDefaults;

        // When the server spawns the local player it asks PlayFab for customization.
        // Those calls throw ("Must be logged in"), aborting PlayerSpawnRoutine. Feed
        // local defaults instead.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerObject), "RetrievePlayFabCustomizeData")]
        private static bool RetrievePlayFabCustomizeData_Prefix(PlayerObject __instance)
        {
            try
            {
                if (_retrievedNameField == null)
                    _retrievedNameField = typeof(PlayerObject).GetField("RetrievedName", BindingFlags.Instance | BindingFlags.NonPublic);

                string name = "Comrade";
                try
                {
                    if (Steamworks.SteamClient.IsValid && !string.IsNullOrEmpty(Steamworks.SteamClient.Name))
                        name = Steamworks.SteamClient.Name;
                }
                catch { }

                _retrievedNameField.SetValue(__instance, name);
                __instance.UserAccountInfoRetrieved = true;
                __instance.UserDataRetrieved = true;
                __instance.UserStatisticsRetrieved = true;
            }
            catch (Exception e)
            {
                AuthPlugin.Log.LogError("Could not stub player customization: " + e);
            }
            return false;
        }

        // PlayerObject.RandomizeCustomization has `do { ... } while (palette == null)`.
        // With no PlayFab catalog the loop never terminates. Provide a bounded version.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerObject), "RandomizeCustomization")]
        private static bool RandomizeCustomization_Prefix(PlayerObject __instance)
        {
            try
            {
                if (_assignAllDefaults == null)
                    _assignAllDefaults = typeof(PlayerObject).GetMethod("AssignAllDefaults", BindingFlags.Instance | BindingFlags.NonPublic);
                if (_retrievedNameField == null)
                    _retrievedNameField = typeof(PlayerObject).GetField("RetrievedName", BindingFlags.Instance | BindingFlags.NonPublic);

                string name = "Comrade";
                try
                {
                    List<string> pool = PlayerMachine.BotNamePool;
                    if (pool != null && pool.Count > 0)
                        name = pool[UnityEngine.Random.Range(0, pool.Count)];
                }
                catch { }

                _assignAllDefaults.Invoke(__instance, null);
                _retrievedNameField.SetValue(__instance, name);
            }
            catch (Exception e)
            {
                AuthPlugin.Log.LogError("Safe bot customization failed: " + e);
            }
            return false;
        }

        // Bots pollute PlayerObjectRegistry.ServerPlayer (they are created IsServer=true),
        // which makes ServerCallbacks bail out early. Make ServerPlayer ignore bots.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerObjectRegistry), "get_ServerPlayer")]
        private static void GetServerPlayer_Postfix(ref PlayerObject __result)
        {
            if (__result != null && !__result.IsBot)
                return;
            __result = null;
            foreach (PlayerObject p in PlayerObjectRegistry.Players)
            {
                if (p != null && p.IsServer && !p.IsBot)
                {
                    __result = p;
                    return;
                }
            }
        }

        // Make sure ControllerPlayer is set before RoundManager.Update dereferences it.
        private static bool _loggedControllerDiag;

        [HarmonyPrefix]
        [HarmonyPatch(typeof(RoundManager), "Update")]
        private static void RoundManagerUpdate_EnsureControllerPlayer()
        {
            if (!BoltNetwork.IsServer)
                return;
            if (PlayerMachine.ControllerPlayer != null)
                return;
            try
            {
                PlayerMachine candidate = null;
                PlayerObject server = PlayerObjectRegistry.ServerPlayer;
                if (server != null && server.Machine != null && !server.Machine.IsBot)
                    candidate = server.Machine;
                else
                {
                    foreach (PlayerMachine m in PlayerObjectRegistry.PlayerMachines)
                        if (m != null && !m.IsBot) { candidate = m; break; }
                    if (candidate == null)
                        foreach (PlayerMachine m in PlayerObjectRegistry.PlayerMachines)
                            if (m != null) { candidate = m; break; }
                }
                if (candidate != null && PlayerMachine.ControllerPlayer == null)
                {
                    PlayerMachine.ControllerPlayer = candidate;
                    AuthPlugin.Log.LogInfo("Assigned ControllerPlayer = " + candidate.Name + ".");
                }
                else if (candidate == null && !_loggedControllerDiag)
                {
                    _loggedControllerDiag = true;
                    AuthPlugin.Log.LogWarning("No controller player candidate yet.");
                }
            }
            catch (Exception e)
            {
                AuthPlugin.Log.LogError("Could not assign ControllerPlayer: " + e);
            }
        }

        // A local host must not quit the app when its match ends. Reload the map instead.
        private static bool _localRestartPending;
        private static bool _loggedLocalMatchEnd;

        [HarmonyPrefix]
        [HarmonyPatch(typeof(RoundManager), "ShutdownRoutine")]
        private static bool ShutdownRoutine_Prefix(RoundManager.ShutdownCode code, ref IEnumerator __result)
        {
            if (code == RoundManager.ShutdownCode.ZeroPlayersWhileRoundInProgress)
            {
                __result = EmptyRoutine();
                return false;
            }
            if (IsHeadlessInstance())
                return true;
            if (_localRestartPending)
            {
                __result = EmptyRoutine();
                return false;
            }
            _localRestartPending = true;
            __result = LocalMatchRestartRoutine();
            if (!_loggedLocalMatchEnd)
            {
                _loggedLocalMatchEnd = true;
                AuthPlugin.Log.LogInfo("The match ended on a local host; starting a new match instead of quitting.");
            }
            return false;
        }

        private static IEnumerator LocalMatchRestartRoutine()
        {
            yield return new WaitForSeconds(5f);
            try
            {
                string map = AuthPlugin.MatchMap == null ? null : AuthPlugin.MatchMap.Value;
                if (string.IsNullOrEmpty(map)) map = LocalMatch.MapA;
                AuthPlugin.Log.LogInfo("Loading '" + map + "' for the next match.");
                BoltNetwork.LoadScene(map);
            }
            catch (Exception e)
            {
                AuthPlugin.Log.LogError("Could not start the next match: " + e);
            }
            finally { _localRestartPending = false; }
        }

        // Gym ("waiting area") management for a local host: give friends time to join.
        private static float _loggedGymWait = -1f;
        private static float _firstSawRound = -1f;
        private static bool _endMatchPending;
        private static FieldInfo _initialGymCountdownField;
        private static FieldInfo _gymCountdownStartField;
        private static FieldInfo _gymCountdownActiveField;

        [HarmonyPrefix]
        [HarmonyPatch(typeof(RoundManager), "Update")]
        private static void RoundManagerUpdate_ExtendWaitingArea()
        {
            try
            {
                if (!BoltNetwork.IsServer) return;
                RoundManager rm = RoundManager.CurrentRound;
                if (rm == null || rm.state == null) return;
                if (_firstSawRound < 0f) _firstSawRound = Time.realtimeSinceStartup;
                EnsureGymFields();
                int wait = 60;
                SetField(_initialGymCountdownField, rm, (float)wait);
                if (_loggedGymWait != wait)
                {
                    _loggedGymWait = wait;
                    AuthPlugin.Log.LogInfo("Waiting area (gym) set to " + wait + "s.");
                }
            }
            catch (Exception e)
            {
                AuthPlugin.Log.LogWarning("Could not manage the waiting area: " + e.Message);
            }
        }

        private static void EnsureGymFields()
        {
            if (_initialGymCountdownField == null)
                _initialGymCountdownField = typeof(RoundManager).GetField("InitialGymCountdown", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (_gymCountdownStartField == null)
                _gymCountdownStartField = typeof(RoundManager).GetField("GymCountdownStartTime", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (_gymCountdownActiveField == null)
                _gymCountdownActiveField = typeof(RoundManager).GetField("GymCountdownActive", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        }

        private static void SetField(FieldInfo field, object target, object value)
        {
            if (field != null) field.SetValue(target, value);
        }

        // Bots fill the lobby but never completely, so friends can join.
        private const int MatchSize = 20;
        private static int _lastBotTarget = -1;

        [HarmonyPrefix]
        [HarmonyPatch(typeof(RoundManager), "GetTargetBotPlayerCount")]
        private static bool GetTargetBotPlayerCount_Prefix(ref int __result)
        {
            int humans = 0;
            try
            {
                foreach (PlayerObject p in PlayerObjectRegistry.Players)
                    if (p != null && !p.IsBot) humans++;
            }
            catch { }

            int reserve = AuthPlugin.LobbyReservedSlots == null ? 5 : AuthPlugin.LobbyReservedSlots.Value;
            int cap = Math.Max(0, Math.Min(AuthPlugin.BotCount.Value, MatchSize - reserve));
            __result = Math.Max(0, cap - humans);
            if (__result != _lastBotTarget)
            {
                _lastBotTarget = __result;
                AuthPlugin.Log.LogInfo("[server] bot target = " + __result + " (humans=" + humans + ", cap=" + cap + ")");
            }
            return false;
        }

        // Offline, SteamApps.CurrentBetaName throws, which kills OptionsMenu.PopulateMenuItems.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Steamworks.SteamApps), "get_CurrentBetaName")]
        private static bool CurrentBetaName_Prefix(ref string __result)
        {
            try
            {
                if (!Steamworks.SteamClient.IsValid) { __result = ""; return false; }
            }
            catch { __result = ""; return false; }
            return true;
        }

        private static int _lateUpdateErrors;

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(OptionsButton), "LateUpdate")]
        private static Exception OptionsButton_LateUpdate_Finalizer(Exception __exception)
        {
            if (__exception == null) return null;
            if (_lateUpdateErrors++ < 5)
                AuthPlugin.Log.LogWarning("Suppressed OptionsButton.LateUpdate error: " + __exception.GetType().Name);
            return null;
        }

        // ---- Bolt server port pinning (for the local host) -------------------------

        internal static void ForceServerPort_Prefix(ref UdpEndPoint endpoint)
        {
            try
            {
                ushort port = AuthPlugin.EffectiveHostPort;
                string before = endpoint == null ? "<null>" : endpoint.ToString();
                if (before.IndexOf("0.0.0.0:0", StringComparison.Ordinal) < 0)
                    return;
                endpoint = new UdpEndPoint(UdpIPv4Address.Any, port);
                AuthPlugin.Log.LogInfo("Bolt StartServer endpoint " + before + " -> " + endpoint + ".");
            }
            catch (Exception e)
            {
                AuthPlugin.Log.LogWarning("Could not force the Bolt server port: " + e.Message);
            }
        }

        internal static void PatchBoltServerPort(Harmony harmony)
        {
            try
            {
                Type launcher = null;
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = asm.GetType("Bolt.BoltLauncher", false) ?? asm.GetType("BoltLauncher", false);
                    if (t != null) { launcher = t; break; }
                }
                if (launcher == null) { AuthPlugin.Log.LogWarning("BoltLauncher not found."); return; }

                MethodInfo prefix = typeof(AuthPatches).GetMethod("ForceServerPort_Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                int patched = 0;
                foreach (MethodInfo m in launcher.GetMethods(BindingFlags.Public | BindingFlags.Static))
                {
                    if (m.Name != "StartServer") continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length < 1 || ps[0].ParameterType != typeof(UdpEndPoint)) continue;
                    harmony.Patch(m, new HarmonyMethod(prefix));
                    patched++;
                }
                if (patched == 0) AuthPlugin.Log.LogWarning("No StartServer overload found to pin the port.");
            }
            catch (Exception e)
            {
                AuthPlugin.Log.LogError("Failed to pin the Bolt server port: " + e);
            }
        }

        private static bool? _headlessInstance;

        internal static bool IsHeadlessInstance()
        {
            if (_headlessInstance.HasValue) return _headlessInstance.Value;
            bool value = false;
            try
            {
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = asm.GetType("Headless", false);
                    if (t == null) continue;
                    MethodInfo m = t.GetMethod("IsHeadless", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                    if (m != null && m.ReturnType == typeof(bool)) { value = (bool)m.Invoke(null, null); break; }
                    PropertyInfo p = t.GetProperty("IsHeadless", BindingFlags.Public | BindingFlags.Static);
                    if (p != null && p.PropertyType == typeof(bool)) { value = (bool)p.GetValue(null, null); break; }
                }
            }
            catch { value = false; }
            if (!value) value = UnityEngine.Application.isBatchMode;
            _headlessInstance = value;
            return value;
        }
    }
}
