using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using static CheryTools.Sonnet.Shared.SonnetText;

namespace CheryTools.Overlayer.Preview
{
    // Offset of the last hit in milliseconds for {timing}, computed the way the game's own hit error meter
    // does: after scrPlayer.Hit switches planets, the planet that was hit still holds the angle it was hit
    // at (cachedAngle) and the angle it should have left at (targetExitAngle). Hit takes (bool) on 3.3.1
    // and (long?, bool) on 3.4.0, so it is looked up by name and patched by hand.
    internal static class OvHitTiming
    {
        private const string HarmonyId = "CheryTools.Overlayer.HitTiming";
        private static Harmony _harmony;

        internal static bool HasValue { get; private set; }
        internal static double LastMs { get; private set; }

        private struct HitState
        {
            internal scrPlanet Planet;
            internal scrFloor Floor;
            internal bool Auto;
            internal bool Midspin;
        }

        internal static void Install()
        {
            if (_harmony != null) return;
            try
            {
                MethodInfo hit = typeof(scrPlayer).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .FirstOrDefault(method => method.Name == "Hit" && method.ReturnType == typeof(bool) && method.DeclaringType == typeof(scrPlayer));
                if (hit == null)
                {
                    OvRuntime.Logger?.Warning(L("未找到 scrPlayer.Hit，{timing} 将始终为 0", "scrPlayer.Hit not found; {timing} will stay 0"));
                    return;
                }
                _harmony = new Harmony(HarmonyId);
                _harmony.Patch(hit,
                    prefix: new HarmonyMethod(typeof(OvHitTiming), nameof(Prefix)),
                    postfix: new HarmonyMethod(typeof(OvHitTiming), nameof(Postfix)));
            }
            catch (Exception ex)
            {
                _harmony = null;
                OvRuntime.Logger?.Warning(L("{timing} 补丁安装失败：", "Failed to install the {timing} patch: ") + ex.GetBaseException().Message);
            }
        }

        internal static void Uninstall()
        {
            _harmony?.UnpatchAll(HarmonyId);
            _harmony = null;
            HasValue = false;
            LastMs = 0d;
        }

        private static void Prefix(scrPlayer __instance, out HitState __state)
        {
            __state = default(HitState);
            try
            {
                scrPlanet planet = __instance?.planetarySystem?.chosenPlanet;
                scrFloor floor = planet?.currfloor;
                if (floor == null) return;
                __state.Planet = planet;
                __state.Floor = floor;
                __state.Auto = (__instance.auto || (floor.nextfloor != null && floor.nextfloor.auto)) && !RDC.useOldAuto;
                __state.Midspin = __instance.midspinInfiniteMargin;
            }
            catch
            {
                __state = default(HitState);
            }
        }

        private static void Postfix(bool __result, HitState __state)
        {
            if (!__result || __state.Planet == null || __state.Midspin) return;
            try
            {
                double ms = 0d;
                if (!__state.Auto)
                {
                    scrConductor conductor = scrConductor.instance;
                    double bpmTimesSpeed = (conductor != null ? conductor.bpm : 0d) * __state.Planet.planetarySystem.speed
                        * (conductor?.song != null ? conductor.song.pitch : 1d);
                    if (bpmTimesSpeed <= 0d || double.IsNaN(bpmTimesSpeed)) return;
                    double angle = __state.Planet.cachedAngle - __state.Planet.targetExitAngle;
                    if (__state.Floor.isCCW) angle = -angle;
                    // One beat is PI radians.
                    ms = angle * 60000d / (Math.PI * bpmTimesSpeed);
                }
                if (double.IsNaN(ms) || double.IsInfinity(ms)) return;
                LastMs = Math.Max(-9999d, Math.Min(9999d, ms));
                HasValue = true;
            }
            catch
            {
            }
        }
    }
}
