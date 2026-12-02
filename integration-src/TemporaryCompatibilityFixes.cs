using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace ProgressionIntegration
{
    [StaticConstructorOnStartup]
    internal static class TemporaryCompatibilityFixes
    {
        internal const string LeadershipPackage = "pb3n.simpleleadership";
        internal const string LeadershipOwner = "local.progressionintegration.temporary.leadership-faction-def";
        internal const string FleetPackage = "asunib.gravshipfleet";
        internal const string FleetOwner = "local.progressionintegration.temporary.fleet-no-world";

        static TemporaryCompatibilityFixes()
        {
            var settings = IntegrationMod.StartupSettings;
            Install("PI-TEMP-LEADERSHIP", LeadershipPackage, LeadershipOwner, settings?.GuardLeadershipFaction != false,
                "SimpleLeadership.WorldComponent_LeaderTracker", "SimpleLeadership", typeof(WorldComponent),
                "IsValidFactionForLeaders", new[] { typeof(Faction) }, typeof(bool), nameof(CheckFaction),
                NeedsFactionGuard);
            Install("PI-TEMP-FLEET", FleetPackage, FleetOwner, settings?.GuardFleetWithoutWorld != false,
                "GravshipFleet.FleetLandingClock", "GravshipFleet", typeof(GameComponent),
                nameof(GameComponent.GameComponentUpdate), Type.EmptyTypes, typeof(void), nameof(CheckWorld),
                NeedsWorldGuard);
        }

        private static void Install(string id, string package, string owner, bool enabled, string typeName,
            string assembly, Type component, string method, Type[] parameters, Type returns, string prefixName,
            Func<MethodBase, bool> needsGuard)
        {
            if (!enabled || !ModsConfig.IsActive(package))
                return;

            var harmony = new Harmony(owner);
            MethodInfo target = null;
            MethodInfo prefix = null;
            try
            {
                var type = AccessTools.TypeByName(typeName);
                if (type?.Assembly.GetName().Name != assembly || !component.IsAssignableFrom(type))
                    throw new InvalidOperationException("component contract changed");
                target = AccessTools.DeclaredMethod(type, method, parameters);
                if (target?.ReturnType != returns || target.IsStatic)
                    throw new InvalidOperationException("method signature changed");

                prefix = AccessTools.DeclaredMethod(typeof(TemporaryCompatibilityFixes), prefixName);
                if (IntegrationStatus.Registered(target, owner, prefix))
                    return;
                if (!needsGuard(target))
                    throw new InvalidOperationException("audited method body changed; check for an upstream fix");
                var registered = Harmony.GetPatchInfo(target);
                if (registered?.Prefixes.Count > 0 || registered?.Transpilers.Count > 0)
                    throw new InvalidOperationException("another prefix or transpiler changes the method");

                harmony.Patch(target, prefix: new HarmonyMethod(prefix));
                if (!IntegrationStatus.Registered(target, owner, prefix))
                    throw new InvalidOperationException("registration was not observed");
            }
            catch (Exception error)
            {
                try
                {
                    if (target != null && prefix != null && IntegrationStatus.Registered(target, owner, prefix))
                        harmony.Unpatch(target, prefix);
                }
                catch (Exception rollback)
                {
                    IntegrationStatus.NoteFailure(id, method + " rollback", rollback);
                }
                IntegrationStatus.NoteFailure(id, method, error);
                Log.Warning("[Progression Integration] " + id + " skipped: " + error.GetBaseException().Message);
            }
        }

        private static bool NeedsFactionGuard(MethodBase target)
        {
            var code = PatchProcessor.GetOriginalInstructions(target).Take(5).ToArray();
            return code.Length == 5 && code[0].opcode == OpCodes.Ldarg_1 &&
                (code[1].opcode == OpCodes.Brfalse_S || code[1].opcode == OpCodes.Brfalse) &&
                code[2].opcode == OpCodes.Ldarg_1 &&
                code[3].LoadsField(AccessTools.Field(typeof(Faction), nameof(Faction.def))) &&
                code[4].LoadsField(AccessTools.Field(typeof(FactionDef), nameof(FactionDef.humanlikeFaction)));
        }

        private static bool NeedsWorldGuard(MethodBase target)
        {
            var code = PatchProcessor.GetOriginalInstructions(target).Take(3).ToArray();
            return code.Length == 3 && code[0].Calls(AccessTools.PropertyGetter(typeof(Current), nameof(Current.Game))) &&
                code[1].Calls(AccessTools.PropertyGetter(typeof(Game), nameof(Game.World))) &&
                code[2].operand is MethodInfo method && method.DeclaringType == typeof(World) && method.Name == "GetComponent";
        }

        private static bool CheckFaction(Faction __0, ref bool __result)
        {
            if (__0?.def != null)
                return true;
            __result = false;
            return false;
        }

        private static bool CheckWorld() => Current.Game?.World != null;
    }
}
