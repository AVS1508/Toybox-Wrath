using HarmonyLib;
using Kingmaker;
using Kingmaker.Controllers.Combat;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Commands.Base;
using Kingmaker.TurnBasedMode;
using ModKit;
using System;
using Kingmaker.TurnBasedMode.Controllers;
using TurnBased.Controllers;
using Kingmaker.Utility;
using Kingmaker.UI;

namespace ToyBox.BagOfPatches
{
    internal static class Actions
    {
        private static Settings Settings => Main.Settings;
        public static Player player => Game.Instance.Player;

        private static void Log(string msg)
        {
            if (Settings.debugUnlimitedActions)
                Mod.Log($"[UnlimitedActions] {msg}");
        }

        // ================================================================
        // 1. Remove cooldown checks
        // ================================================================
        [HarmonyPatch(typeof(UnitCombatState), nameof(UnitCombatState.HasCooldownForCommand))]
        [HarmonyPatch([typeof(UnitCommand)])]
        public static class UnitCombatState_HasCooldownForCommand_Patch1 
        {
            public static void Postfix(ref bool __result, UnitCombatState __instance, UnitCommand command)
            {
                if (Settings.toggleInstantCooldown && __instance.Unit.IsDirectlyControllable) {
                    __result = false;
                    Log($"InstantCooldown(Command)| {__instance.Unit.CharacterName} | Cmd={command?.Type}");
                }
                if (CombatController.IsInTurnBasedCombat() && Settings.toggleUnlimitedActionsPerTurn && __instance.Unit.Descriptor.IsPartyOrPet()) {
                    __result = false;
                    Log($"CooldownBypass(Command) | {__instance.Unit.CharacterName} | Cmd={command?.Type}");
                }
            }
        }

        [HarmonyPatch(typeof(UnitCombatState), nameof(UnitCombatState.HasCooldownForCommand))]
        [HarmonyPatch([typeof(UnitCommand.CommandType)])]
        public static class UnitCombatState_HasCooldownForCommand_Patch2
        {
            public static void Postfix(ref bool __result, UnitCombatState __instance, UnitCommand.CommandType commandType)
            {
                if (Settings.toggleInstantCooldown && __instance.Unit.IsDirectlyControllable) {
                    __result = false;
                    Log($"InstantCooldown(Type)| {__instance.Unit.CharacterName }| CmdType={commandType}");
                }
                if (CombatController.IsInTurnBasedCombat() && Settings.toggleUnlimitedActionsPerTurn && __instance.Unit.Descriptor.IsPartyOrPet()) {
                    __result = false;
                    Log($"CooldownBypass(Type) | {__instance.Unit.CharacterName} | CmdType={commandType}");
                }
            }
        }

        // ================================================================
        // 2. Zero cooldowns each round
        // ================================================================
        [HarmonyPatch(typeof(UnitCombatState), nameof(UnitCombatState.OnNewRound))]
        public static class UnitCombatState_OnNewRound_Patch 
        {
            public static void Postfix(UnitCombatState __instance)
            {
                if (!Settings.toggleUnlimitedActionsPerTurn) return;
                if (!__instance.Unit.Descriptor.IsPartyOrPet()) return;

                var cd = __instance.Cooldown;
                cd.Initiative = 0;
                cd.StandardAction = 0;
                cd.MoveAction = 0;
                cd.SwiftAction = 0;
                cd.AttackOfOpportunity = 0;
                Log($"ResetCooldowns          | {__instance.Unit.CharacterName}");
            }
        }


        // ================================================================
        // 3. Intercept and block SpendAction
        // ================================================================
        [HarmonyPatch(typeof(UnitEntityData), nameof(UnitEntityData.SpendAction))]
        public static class Patch_SpendAction
        {
            public static bool Prefix(UnitEntityData __instance, UnitCommand.CommandType type)
            {
                if (!Settings.toggleUnlimitedActionsPerTurn) return true;
                if (!__instance.Descriptor.IsPartyOrPet()) return true;

                Log($"PreventSpendAction      | {__instance.CharacterName} | Type={type}");
                return false; // block spending
            }
        }


        // ================================================================
        // 4. Fix UI (HasAction checks)
        // ================================================================
        [HarmonyPatch(typeof(UnitEntityData), nameof(UnitEntityData.HasMoveAction))]
        public static class Patch_HasMoveAction
        {
            public static void Postfix(UnitEntityData __instance, ref bool __result)
            {
                if (Settings.toggleUnlimitedActionsPerTurn && __instance.Descriptor.IsPartyOrPet())
                {
                    Log($"UI MoveAction TRUE      | {__instance.CharacterName}");
                    __result = true;
                }
            }
        }

        [HarmonyPatch(typeof(UnitEntityData), nameof(UnitEntityData.HasStandardAction))]
        public static class Patch_HasStandardAction
        {
            public static void Postfix(UnitEntityData __instance, ref bool __result)
            {
                if (Settings.toggleUnlimitedActionsPerTurn && __instance.Descriptor.IsPartyOrPet())
                {
                    Log($"UI Standard TRUE        | {__instance.CharacterName}");
                    __result = true;
                }
            }
        }

        [HarmonyPatch(typeof(UnitEntityData), nameof(UnitEntityData.HasSwiftAction))]
        public static class Patch_HasSwiftAction
        {
            public static void Postfix(UnitEntityData __instance, ref bool __result)
            {
                if (Settings.toggleUnlimitedActionsPerTurn && __instance.Descriptor.IsPartyOrPet())
                {
                    Log($"UI SwiftAction TRUE     | {__instance.CharacterName}");
                    __result = true;
                }
            }
        }

        // ============================================
        // 5. Fix TBM ActionState (WotR 2.2+ version)
        // ============================================


        // =============================================
        // FIX: TBM ActionState patch (safe version)
        // =============================================
        [HarmonyPatch(typeof(UnitCombatState.TBMState), nameof(UnitCombatState.TBMState.ActionState), MethodType.Getter)]
        public static class Patch_TBMState_ActionState
        {
            public static void Postfix(UnitCombatState.TBMState __instance, ref ActionsState __result)
            {
                if (!Main.Settings.toggleUnlimitedActionsPerTurn)
                    return;
            }
        }


        // =============================================
        // FIX: Patch CombatAction.CanUse getter
        // =============================================
        [HarmonyPatch(typeof(CombatAction), nameof(CombatAction.CanUse), MethodType.Getter)]
        public static class Patch_CombatAction_CanUse
        {
            public static void Postfix(ref bool __result)
            {
                if (Main.Settings.toggleUnlimitedActionsPerTurn)
                    __result = true;
            }
        }
    }
}