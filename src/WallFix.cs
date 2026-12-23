using System;
using HarmonyLib;

namespace Sjg.Auth
{
    /// <summary>
    /// FIX: "When the wall spawns it closes to ~80% of the map instantly."
    ///
    /// Root cause (from decompiling Scripts.dll):
    ///
    ///   <c>MatchScaleController.SetScale(playerCount)</c> picks how many biomes the
    ///   match uses, and — for the small match sizes — gives the closing wall a
    ///   <b>head start</b> by setting <c>Wall.UnitsGrownOffset</c>:
    ///
    ///       case 1 / 2 :  Wall.UnitsGrownOffset = WorldWidth / 4
    ///       case 4     :  Wall.UnitsGrownOffset = WorldWidth / 8
    ///       case 6 / 8 :  Wall.UnitsGrownOffset = 0
    ///
    ///   <c>Wall.FixedUpdate</c> then starts the wall at
    ///   <c>UnitsGrown = UnitsGrownOffset + (time / WallIntervalDuration)</c>, and the
    ///   wall is a band <c>2 * UnitsGrown</c> wide. So for a small match the wall
    ///   spawns already <c>WorldWidth / 2</c> wide — half the world, and far more than
    ///   half of the (much smaller) active map. Players who touch it die instantly.
    ///
    /// The offset is computed from the whole world width, not the active map width, so
    /// it is far too aggressive for the small maps the revived client actually plays.
    ///
    /// Fix: override <c>Wall.UnitsGrownOffset</c> after <c>SetScale</c> runs. Default 0
    /// (no head start) so the wall grows from its spawn point like a full-size match.
    /// </summary>
    internal static class WallFix
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(MatchScaleController), "SetScale")]
        private static void SetScale_Postfix()
        {
            if (AuthPlugin.FixWallHeadStart == null || !AuthPlugin.FixWallHeadStart.Value)
                return;
            try
            {
                int over = AuthPlugin.WallHeadStartOverride == null ? 0 : AuthPlugin.WallHeadStartOverride.Value;
                int before = Wall.UnitsGrownOffset;
                Wall.UnitsGrownOffset = over;
                if (before != over)
                    AuthPlugin.Log.LogInfo($"WallFix: wall head start {before} -> {over} units.");
            }
            catch (Exception e)
            {
                AuthPlugin.Log.LogWarning("WallFix failed: " + e.Message);
            }
        }
    }
}
