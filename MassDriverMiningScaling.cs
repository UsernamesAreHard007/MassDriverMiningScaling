using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Windows.Forms;
using Aurora;
using AuroraPatch;
using HarmonyLib;

// =====================================================================================
//  Mass Driver Mining Scaling  -  for Aurora C# 3.3.1
//
//  Mass driver capacity grows with the race's mining productivity.
//
//  HOW THE GAME DOES IT (traced from the supplied 3.3.1 Aurora.exe)
//    i7.k(bool)        sets the population's mass driver throughput  i7.dn = (number of Mass Drivers) * l4.cd,
//                      where l4.cd is a fixed 5,000 (tons per driver). Mining technology plays no part.
//    i7.e3(decimal)    the mass driver update, run every increment for a population with i7.dn > 0.
//                      capacity this increment = i7.dn * increment; if the stockpiled minerals exceed it, every
//                      mineral is scaled down by capacity / available, and the rest stays behind.
//    aj.bp             the race's mining production (FCT_Race.MineProduction), the "Improved Mining Production"
//                      tech. It starts at 10 and is what multiplies every mine's output in i7.ft().
//    i7.k(ListView x3, Label x2, ComboBox x5, Label x3, Button x3, ComboBox, CheckBox, TextBox, Label)
//                      the population summary; its second ListView gets a "Mass Driver Capacity" row.
//
//  WHAT THIS MOD DOES
//    1. A transpiler on i7.e3 replaces its single read of i7.dn with a call to Capacity(pop), which returns
//           dn * Factor(race)        Factor = 1 + (aj.bp / Baseline - 1) * Strength, clamped to [Minimum, Maximum]
//       so a race whose mines are 20% better moves 20% more per mass driver. Nothing is stored: i7.dn itself is
//       untouched, so saves, the "has capacity" test and every other reader see the vanilla value, and a
//       research completing takes effect on the very next increment.
//    2. A postfix on the population summary rewrites the "Mass Driver Capacity" row to the scaled figure.
//
//  With default settings and a race that has not researched mining production (bp = 10) the factor is exactly 1,
//  so the game behaves as vanilla until mining technology improves.
// =====================================================================================

namespace MassDriverMiningScalingMod
{
    // AuroraPatch derives Patch.Name from GetType().Name and Patch.Folder from <AuroraDir>\Patches\<name>.
    public class MassDriverMiningScaling : AuroraPatch.Patch
    {
        public override string Description =>
            "Mass driver capacity scales with the race's mining productivity (Improved Mining Production tech).";

        public override IEnumerable<string> Dependencies => new List<string>();

        protected override void Loaded(Harmony harmony)
        {
            ScalingLogic.Owner = this;

            // Resolve everything first so a mismatch changes nothing.
            MethodInfo mass = AccessTools.Method(typeof(global::i7), "e3", new[] { typeof(decimal) });
            FieldInfo dn = AccessTools.Field(typeof(global::i7), "dn");
            FieldInfo mining = AccessTools.Field(typeof(global::aj), "bp");
            FieldInfo raceOfPop = AccessTools.Field(typeof(global::i7), "l");
            FieldInfo perDriver = AccessTools.Field(typeof(global::l4), "cd");

            if (mass == null || dn == null || dn.FieldType != typeof(decimal) ||
                mining == null || mining.FieldType != typeof(decimal) ||
                raceOfPop == null || raceOfPop.FieldType != typeof(global::aj) ||
                perDriver == null || perDriver.FieldType != typeof(int))
            {
                LogError("[MassDriverMiningScaling] NOT applied: i7.e3(decimal), i7.dn, i7.l, aj.bp and/or l4.cd were " +
                         "not found with the expected types. The obfuscated names have probably shifted in this Aurora build.");
                return;
            }

            // The transpiler must find exactly one read of i7.dn in e3, or nothing is patched.
            int matches = ScalingLogic.CountCapacityReads(mass);
            if (matches != 1)
            {
                LogError("[MassDriverMiningScaling] NOT applied: expected exactly 1 read of i7.dn in i7.e3, found " + matches +
                         ". Aurora's mass driver code has changed.");
                return;
            }

            harmony.Patch(mass, null, null, new HarmonyMethod(
                AccessTools.Method(typeof(ScalingLogic), nameof(ScalingLogic.CapacityTranspiler))), null);

            // The summary row is cosmetic: if its method can't be found, the capacity change still applies.
            MethodInfo summary = ScalingLogic.FindSummaryMethod();
            bool display = false;
            if (summary != null)
            {
                harmony.Patch(summary, null, new HarmonyMethod(
                    AccessTools.Method(typeof(ScalingLogic), nameof(ScalingLogic.SummaryPostfix))), null, null);
                display = true;
            }
            else
            {
                LogError("[MassDriverMiningScaling] The population summary method was not found (or is not unique); " +
                         "the 'Mass Driver Capacity' row will show the unscaled figure. The capacity itself IS scaled.");
            }

            LogInfo("[MassDriverMiningScaling] Active (Aurora checksum " + AuroraChecksum + "). Capacity factor = 1 + (mining production / " +
                    ScalingLogic.BaselineMiningProduction + " - 1) x " + ScalingLogic.Strength + ", clamped to " +
                    ScalingLogic.MinimumFactor + (ScalingLogic.MaximumFactor > 0m ? " .. " + ScalingLogic.MaximumFactor : " .. no cap") +
                    ". Summary row updated: " + (display ? "yes" : "no") + ".");
        }
    }

    public static class ScalingLogic
    {
        // ------------------------------------------------------------------ tuning knobs

        /// <summary>The mining production (aj.bp) at which the factor is exactly 1: the starting tech level, 10.</summary>
        public static decimal BaselineMiningProduction = 10m;

        /// <summary>How strongly capacity follows mining productivity. 1.0 = proportional (a race with 2x the baseline
        /// moves 2x as much); 0.5 = half the effect; 0 = off; 2.0 = twice the effect.</summary>
        public static decimal Strength = 1.0m;

        /// <summary>The factor never drops below this. 1.0 means capacity is never reduced below vanilla.</summary>
        public static decimal MinimumFactor = 1.0m;

        /// <summary>The factor never exceeds this. 0 = no cap.</summary>
        public static decimal MaximumFactor = 0m;

        /// <summary>AuroraInstallationType.MassDriver (installation id 24 in DIM_PlanetaryInstallation).</summary>
        private const int MassDriverInstallationId = 24;

        internal static AuroraPatch.Patch Owner;
        private static readonly FieldInfo DnField = AccessTools.Field(typeof(global::i7), "dn");
        private static readonly Dictionary<global::aj, decimal> _loggedFactor = new Dictionary<global::aj, decimal>();
        private static bool _loggedError;

        // ------------------------------------------------------------------ the factor

        /// <summary>Capacity multiplier for a race, from its mining production tech.</summary>
        public static decimal Factor(global::aj race)
        {
            if (race == null) return 1m;
            decimal mining = race.bp;
            if (mining <= 0m || BaselineMiningProduction <= 0m) return 1m;

            decimal factor = 1m + (mining / BaselineMiningProduction - 1m) * Strength;
            if (factor < MinimumFactor) factor = MinimumFactor;
            if (MaximumFactor > 0m && factor > MaximumFactor) factor = MaximumFactor;
            return factor;
        }

        /// <summary>The scaled throughput for a population. Replaces the read of i7.dn inside i7.e3.</summary>
        public static decimal Capacity(global::i7 pop)
        {
            decimal vanilla = pop.dn;
            try
            {
                if (vanilla <= 0m) return vanilla;
                global::aj race = pop.l;
                decimal factor = Factor(race);
                if (factor == 1m) return vanilla;

                decimal last;
                if (Owner != null && race != null && (!_loggedFactor.TryGetValue(race, out last) || last != factor))
                {
                    _loggedFactor[race] = factor;
                    Owner.LogInfo(string.Format(
                        "[MassDriverMiningScaling] Mass driver capacity factor x{0:0.####} (mining production {1}) in effect for the race of {2}.",
                        factor, race.bp, SafePopName(pop)));
                }
                return vanilla * factor;
            }
            catch (Exception e)
            {
                LogOnce("[MassDriverMiningScaling] Capacity threw (logged once), using the vanilla value: " + e);
                return vanilla;
            }
        }

        // ------------------------------------------------------------------ transpiler

        internal static int CountCapacityReads(MethodBase method)
        {
            int n = 0;
            foreach (CodeInstruction ci in PatchProcessor.GetOriginalInstructions(method))
                if (IsDnRead(ci)) n++;
            return n;
        }

        private static bool IsDnRead(CodeInstruction ci)
        {
            return ci.opcode == OpCodes.Ldfld && ci.operand is FieldInfo f && f == DnField;
        }

        /// <summary>i7.e3: the stack holds the population (ldarg.0) when i7.dn is read, so swapping the field read for
        /// a static call taking the population leaves the rest of the method untouched.</summary>
        public static IEnumerable<CodeInstruction> CapacityTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo capacity = AccessTools.Method(typeof(ScalingLogic), nameof(Capacity));
            foreach (CodeInstruction ci in instructions)
            {
                if (IsDnRead(ci))
                {
                    ci.opcode = OpCodes.Call;
                    ci.operand = capacity;
                }
                yield return ci;
            }
        }

        // ------------------------------------------------------------------ the summary row

        /// <summary>The population summary: i7.k with 20 parameters, the first two being ListViews.</summary>
        internal static MethodInfo FindSummaryMethod()
        {
            List<MethodInfo> found = AccessTools.GetDeclaredMethods(typeof(global::i7))
                .Where(m => m.Name == "k")
                .Where(m =>
                {
                    ParameterInfo[] p = m.GetParameters();
                    return p.Length == 20 && p[0].ParameterType == typeof(ListView) && p[1].ParameterType == typeof(ListView) &&
                           p[19].ParameterType == typeof(System.Windows.Forms.Label);
                })
                .ToList();
            return found.Count == 1 ? found[0] : null;
        }

        /// <summary>The game adds a "Mass Driver Capacity" row (value = installations x l4.cd, in tons) to the second
        /// ListView. Rewrite its value to the scaled figure.</summary>
        public static void SummaryPostfix(global::i7 __instance, ListView __1)
        {
            try
            {
                if (__instance == null || __1 == null || __instance.a == null) return;

                global::jj record;
                if (!__instance.a.TryGetValue((AuroraInstallationType)MassDriverInstallationId, out record) || record == null) return;

                decimal factor = Factor(__instance.l);
                if (factor == 1m) return;

                // the game shows int(count) * l4.cd
                decimal vanilla = (int)record.d * (decimal)global::l4.cd;
                if (vanilla <= 0m) return;
                decimal scaled = Math.Floor(vanilla * factor);

                foreach (ListViewItem item in __1.Items)
                {
                    if (item.Text != "Mass Driver Capacity" || item.SubItems.Count < 2) continue;
                    item.SubItems[1].Text = string.Format("{0:#,0} tons (x{1:0.##} mining)", scaled, factor);
                    break;
                }
            }
            catch (Exception e)
            {
                LogOnce("[MassDriverMiningScaling] Summary postfix threw (logged once): " + e);
            }
        }

        // ------------------------------------------------------------------ helpers

        private static string SafePopName(global::i7 pop)
        {
            try { return pop.PopName ?? "<unnamed>"; } catch (Exception) { return "<unknown>"; }
        }

        private static void LogOnce(string message)
        {
            if (_loggedError || Owner == null) return;
            _loggedError = true;
            Owner.LogError(message);
        }
    }
}
