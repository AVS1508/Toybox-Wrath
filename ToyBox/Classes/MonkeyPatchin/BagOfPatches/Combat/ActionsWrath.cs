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
using static TurnBased.Controllers.TurnController;

namespace ToyBox.BagOfPatches
{
    /// <summary>
    /// Provides Harmony patches that modify action/cooldown/turn-based behavior.
    ///
    /// This helper class contains a set of small, focused patches that:
    /// - Remove or reset cooldown checks
    /// - Zero cooldowns each round
    /// - Prevent action consumption for party members
    /// - Fix UI-facing Has*Action checks
    /// - Adjust Turn-Based Mode (TBM) ActionState so unlimited actions behave correctly
    /// - Extend movement budgets
    ///
    /// Many patches check the runtime toggles in `Game.Settings`/`Settings` such as
    /// `debugUnlimitedActions`, `toggleInstantCooldown`, or
    /// `toggleUnlimitedActionsPerTurn`. These patches intentionally change only
    /// evaluation paths (postfix/prefix) and do not modify underlying game data
    /// structures beyond clearing action predictions or setting numeric cooldowns
    /// to zero.
    /// </summary>
    internal static class Actions
    {
        private static bool debugUnlimitedActions => Main.Settings.debugUnlimitedActions;
        private static bool toggleInstantCooldown => Main.Settings.toggleInstantCooldown;
        private static bool toggleUnlimitedActionsPerTurn => Main.Settings.toggleUnlimitedActionsPerTurn;
        const float MAX_MOVEMENT_RANGE = 9999f;

        private static void Log(string msg)
        {
            if (debugUnlimitedActions)
                Mod.Log($"[ActionsWrath] {msg}");
        }

        /// <summary>
        /// Postfix for <c>UnitCombatState.HasCooldownForCommand(UnitCommand)</c>.
        /// When enabled, this patch forces the cooldown check to return false so
        /// the command is considered available immediately.
        /// - Respects the runtime toggles: `toggleInstantCooldown` and
        ///   `toggleUnlimitedActionsPerTurn`.
        /// - Only applies to directly controllable units or party/pet units in TBM.
        /// </summary>
        [HarmonyPatch(typeof(UnitCombatState), nameof(UnitCombatState.HasCooldownForCommand))]
        [HarmonyPatch([typeof(UnitCommand)])]
        public static class UnitCombatState_HasCooldownForCommand_PostfixPatch1 
        {
            public static void Postfix(ref bool __result, UnitCombatState __instance, UnitCommand command)
            {
                var unit = __instance.Unit;
                // If instant cooldown is enabled and the unit is directly controllable,
                // override the result to false (no cooldown).
                if (toggleInstantCooldown && unit.IsDirectlyControllable) {
                    __result = false;
                    Log($"InstantCooldown_BypassCooldown(Command)| Unit={unit.CharacterName} | Cmd={command?.Type}");
                }
                // If in turn-based combat and unlimited actions per turn is enabled 
                // for party/pet units, override the result to false (no cooldown).
                if (CombatController.IsInTurnBasedCombat() && toggleUnlimitedActionsPerTurn && unit.Descriptor.IsPartyOrPet()) {
                    __result = false;
                    Log($"UnlimitedActions_BypassCooldown(Command) | Unit={unit.CharacterName} | Cmd={command?.Type}");
                }
            }
        }

        /// <summary>
        /// Postfix for <c>UnitCombatState.HasCooldownForCommand(UnitCommand.CommandType)</c>.
        /// Similar to Patch1 but targets the overload that takes a command type.
        /// Ensures cooldown checks can be bypassed for types when the corresponding
        /// settings are enabled.
        /// </summary>
        [HarmonyPatch(typeof(UnitCombatState), nameof(UnitCombatState.HasCooldownForCommand))]
        [HarmonyPatch([typeof(UnitCommand.CommandType)])]
        public static class UnitCombatState_HasCooldownForCommand_PostfixPatch2
        {
            public static void Postfix(ref bool __result, UnitCombatState __instance, UnitCommand.CommandType commandType)
            {
                var unit = __instance.Unit;
                // If instant cooldown is enabled and the unit is directly controllable,
                // override the result to false (no cooldown).
                if (toggleInstantCooldown && unit.IsDirectlyControllable) {
                    __result = false;
                    Log($"InstantCooldown_BypassCooldown(Type)| Unit={unit.CharacterName} | CmdType={commandType}");
                }
                // If in turn-based combat and unlimited actions per turn is enabled 
                // for party/pet units, override the result to false (no cooldown).
                if (CombatController.IsInTurnBasedCombat() && toggleUnlimitedActionsPerTurn && unit.Descriptor.IsPartyOrPet()) {
                    __result = false;
                    Log($"UnlimitedActions_BypassCooldown(Type) | Unit={unit.CharacterName} | CmdType={commandType}");
                }
            }
        }

        /// <summary>
        /// Postfix for <c>UnitCombatState.OnNewRound()</c>.
        /// When unlimited actions are enabled this resets the unit's cooldown
        /// counters at the start of each new round so the party can act freely.
        /// Only applies to party members and pets.
        /// </summary>
        [HarmonyPatch(typeof(UnitCombatState), nameof(UnitCombatState.OnNewRound))]
        public static class UnitCombatState_OnNewRound_PostfixPatch 
        {
            public static void Postfix(UnitCombatState __instance)
            {
                var unit = __instance.Unit;
                var cooldown = __instance.Cooldown;
                // If unlimited actions per turn is enabled for party/pets, reset all cooldowns to 0.
                if (toggleUnlimitedActionsPerTurn && unit.Descriptor.IsPartyOrPet()) {
                    cooldown.Initiative = 0;
                    cooldown.StandardAction = 0;
                    // cooldown.MoveAction = 0;
                    cooldown.SwiftAction = 0;
                    cooldown.AttackOfOpportunity = 0;
                    Log($"UnlimitedActions_ResetCooldown | {unit.CharacterName}");
                }
            }
        }

        /// <summary>
        /// Prefix for <c>UnitEntityData.SpendAction</c> that prevents action
        /// consumption when unlimited actions per turn is enabled for party/pets.
        /// Returning <c>false</c> blocks the original method and therefore
        /// prevents action points from being decremented.
        /// </summary>
        [HarmonyPatch(typeof(UnitEntityData), nameof(UnitEntityData.SpendAction))]
        public static class UnitEntityData_SpendAction_PrefixPatch
        {
            public static bool Prefix(UnitEntityData __instance, UnitCommand.CommandType type)
            {
                if (type == UnitCommand.CommandType.Move) {
                    return true; // Always allow move actions to be spent normally.
                }
                // If unlimited actions are enabled for party/pets, block action spending.
                if (toggleUnlimitedActionsPerTurn && __instance.Descriptor.IsPartyOrPet()) {
                    Log($"UnlimitedActions_PreventSpendAction | Unit={__instance.CharacterName} | CmdType={type}");
                    return false;
                }
                return true;
            }
        }

        /// <summary>
        /// Postfix for <c>UnitEntityData.HasMoveAction</c> to make the UI show a
        /// move action available when unlimited actions are enabled for party/pets.
        /// </summary>
        // [HarmonyPatch(typeof(UnitEntityData), nameof(UnitEntityData.HasMoveAction))]
        // public static class UnitEntityData_HasMoveAction_PostfixPatch
        // {
        //     public static void Postfix(UnitEntityData __instance, ref bool __result)
        //     {
        //         // If unlimited actions are enabled for party/pets, ensure the move action shows as available.
        //         if (toggleUnlimitedActionsPerTurn && __instance.Descriptor.IsPartyOrPet())
        //         {
        //             // Log($"UnlimitedActions_UIMoveAction | Unit={__instance.CharacterName}");
        //             __result = true;
        //         }
        //     }
        // }

        /// <summary>
        /// Postfix for <c>UnitEntityData.HasStandardAction</c> to keep standard
        /// action UI enabled under unlimited actions for party/pets.
        /// </summary>
        [HarmonyPatch(typeof(UnitEntityData), nameof(UnitEntityData.HasStandardAction))]
        public static class UnitEntityData_HasStandardAction_PostfixPatch
        {
            public static void Postfix(UnitEntityData __instance, ref bool __result)
            {
                // If unlimited actions are enabled for party/pets, ensure the standard action shows as available.
                if (toggleUnlimitedActionsPerTurn && __instance.Descriptor.IsPartyOrPet())
                {
                    // Log($"UnlimitedActions_UIStandardAction | Unit={__instance.CharacterName}");
                    __result = true;
                }
            }
        }

        /// <summary>
        /// Postfix for <c>UnitEntityData.HasSwiftAction</c> to show swift actions
        /// available in the UI when unlimited actions are enabled.
        /// </summary>
        [HarmonyPatch(typeof(UnitEntityData), nameof(UnitEntityData.HasSwiftAction))]
        public static class UnitEntityData_HasSwiftAction_PostfixPatch
        {
            public static void Postfix(UnitEntityData __instance, ref bool __result)
            {
                // If unlimited actions are enabled for party/pets, ensure the swift action shows as available.
                if (toggleUnlimitedActionsPerTurn && __instance.Descriptor.IsPartyOrPet())
                {
                    // Log($"UnlimitedActions_UISwiftAction | Unit={__instance.CharacterName}");
                    __result = true;
                }
            }
        }

        /// <summary>
        /// Postfix on the TBM ActionState getter to clear any predicted action
        /// consumption so the Turn-Based Mode considers the unit to still have
        /// available actions. This prevents TBM from marking a party member as
        /// out-of-actions when unlimited actions are enabled.
        /// </summary>
        [HarmonyPatch(typeof(UnitCombatState.TBMState), nameof(UnitCombatState.TBMState.ActionState), MethodType.Getter)]
        public static class UnitCombatState_TBMState_ActionStateGetter_PostfixPatch
        {
            public static void Postfix(UnitCombatState.TBMState __instance, ref ActionsState __result)
            {
                // If unlimited actions are enabled for party/pets, clear action predictions.
                if ( __result != null && toggleUnlimitedActionsPerTurn) {
                    // Get the owning unit from TBMState.m_Unit (private field)
                    var unitField = AccessTools.Field(typeof(UnitCombatState.TBMState), "m_Unit");
                    var unit = unitField?.GetValue(__instance) as UnitEntityData;
                    if (unit == null || !unit.Descriptor.IsPartyOrPet()) return;

                    // Nuke all predictions & Overused flag so TBM believes we still have actions
                    // Verbose from `ActionsState.Clear()`
                    __result.Overused = false;
                    // __result.FiveFootStep.ClearPredictions();
                    // __result.Move.ClearPredictions();
                    __result.Standard.ClearPredictions();
                    __result.Swift.ClearPredictions();
                    __result.Free.ClearPredictions();
                    // __result.ApproachPoint = Vector3.zero;
                    // __result.ApproachRadius = 0f;
                    __result.NeedLOS = false;
                    __result.IgnoreBlockerId = 0;
                    
                    // Log($"UnlimitedActions_ClearActionState | Unit={unit.CharacterName}");
                }
            }
        }
    }
}