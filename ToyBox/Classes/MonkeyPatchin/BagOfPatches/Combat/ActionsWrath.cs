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
        private static bool debugUnlimitedActions => Game.Settings.debugUnlimitedActions;
        private static bool toggleInstantCooldown => Game.Settings.toggleInstantCooldown;
        private static bool toggleUnlimitedActionsPerTurn => Game.toggleUnlimitedActionsPerTurn;
        const float MAX_MOVEMENT_RANGE = 120f;

        private static void Log(string msg)
        {
            if (Settings.debugUnlimitedActions)
                Mod.Log($"[ActionsPatches] {msg}");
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
                    cooldown.MoveAction = 0;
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
        [HarmonyPatch(typeof(UnitEntityData), nameof(UnitEntityData.HasMoveAction))]
        public static class UnitEntityData_HasMoveAction_PostfixPatch
        {
            public static void Postfix(UnitEntityData __instance, ref bool __result)
            {
                // If unlimited actions are enabled for party/pets, ensure the move action shows as available.
                if (toggleUnlimitedActionsPerTurn && __instance.Descriptor.IsPartyOrPet())
                {
                    Log($"UnlimitedActions_UIMoveAction | Unit={__instance.CharacterName}");
                    __result = true;
                }
            }
        }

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
                    Log($"UnlimitedActions_UIStandardAction | Unit={__instance.CharacterName}");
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
                    Log($"UnlimitedActions_UISwiftAction | Unit={__instance.CharacterName}");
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
                    __result.Clear();
                    __result.Overused = false;

                    Log($"UnlimitedActions_ClearActionState | Unit={unit.CharacterName}");
                }
            }
        }

        /// <summary>
        /// Postfix for <c>TurnController.GetRemainingActionMovementRangeFeet</c>
        /// which increases the reported remaining movement to a very large
        /// value for party/pet units when unlimited actions are enabled.
        /// This affects movement UI and pathing ranges.
        /// </summary>
        [HarmonyPatch(typeof(TurnController), nameof(TurnController.GetRemainingActionMovementRangeFeet))]
        public static class TurnController_GetRemainingActionMovementRangeFeet_PostfixPatch
        {
            public static void Postfix(UnitEntityData unit, UnitCommand.CommandType commandtype, ref Feet __result)
            {
                // If unlimited actions are enabled for party/pets, set remaining movement to a large value.
                if (toggleUnlimitedActionsPerTurn && unit.Descriptor.IsPartyOrPet()) {
                    Mod.Log($"UnlimitedActions_SetInfiniteRemainingMovement | Unit={unit.CharacterName} | Cmd={commandtype}");
                    __result = new Feet(MAX_MOVEMENT_RANGE);
                }
            }
        }

        /// <summary>
        /// Postfix for <c>TurnController.GetMaxMovementRangeFeet</c> that returns
        /// an effectively unlimited maximum movement range when toggled on.
        /// </summary>
        [HarmonyPatch(typeof(TurnController), nameof(TurnController.GetMaxMovementRangeFeet))]
        public static class TurnController_GetMaxMovementRangeFeet_PostfixPatch
        {
            // If unlimited actions are enabled for party/pets, set max movement to a large value.
            public static void Postfix(UnitEntityData unit, ref Feet __result)
            {
                if (toggleUnlimitedActionsPerTurn && unit.Descriptor.IsPartyOrPet()) {
                    Mod.Log($"UnlimitedActions_SetInfiniteMaxMovement | Unit={unit.CharacterName}");
                    __result = new Feet(MAX_MOVEMENT_RANGE);
                }
            }
        }

        /// <summary>
        /// Postfix for <c>TurnController.HasMovement</c> to indicate movement is
        /// available when unlimited actions are enabled for party/pet units.
        /// </summary>
        [HarmonyPatch(typeof(TurnController), nameof(TurnController.HasMovement))]
        public static class TurnController_HasMovement_PostfixPatch
        {
            public static void Postfix(UnitEntityData unit, ref bool __result)
            {
                // If unlimited actions are enabled for party/pets, ensure movement shows as available.
                if (toggleUnlimitedActionsPerTurn && unit.Descriptor.IsPartyOrPet()) {
                    Mod.Log($"UnlimitedActions_SetMovementPossible | Unit={unit.CharacterName}");
                    __result = true;
                }
            }
        }

        /// <summary>
        /// Prefix for <c>ActionsState.Use</c> which ensures TBM does not mark an
        /// action as consumed when unlimited actions are enabled. This leaves the
        /// action state available for further use.
        /// </summary>
        [HarmonyPatch(typeof(ActionsState), nameof(ActionsState.Use))]
        public static class ActionsState_Use_PrefixPatch
        {
            public static bool Prefix(ActionsState __instance,
                UnitCommand.CommandType type,
                CombatAction.UsageType usageType,
                CombatAction.ActivityType activityType,
                IUIDataProvider ability,
                float? predictionDistance)
            {
                if (!toggleUnlimitedActionsPerTurn) return true;

                // Never mark an action as consumed
                __instance.Overused = false;

                // Let TBM run but force the action to always be allowed
                return true;
            }
        }

        /// <summary>
        /// Postfix for <c>ActionsState.UpdateOutOfRange</c> that forces the
        /// internal out-of-range flag to false so the action is treated as in range
        /// when unlimited actions are enabled.
        /// </summary>
        [HarmonyPatch(typeof(ActionsState), nameof(ActionsState.UpdateOutOfRange))]
        public static class ActionState_UpdateOutOfRange_PostfixPatch
        {
            public static void Postfix(ActionsState __instance)
            {
                if (!toggleUnlimitedActionsPerTurn) return;

                var field = AccessTools.Field(typeof(ActionsState), "m_IsOutOfRange");
                field?.SetValue(__instance, false);
            }
        }

        /// <summary>
        /// Postfix for <c>UnitMovementData.Update</c> that resets movement usage
        /// and remaining range to allow effectively unlimited movement when the
        /// corresponding setting is enabled.
        /// </summary>
        [HarmonyPatch(typeof(UnitMovementData), nameof(UnitMovementData.Update))]
        public static class UnitMovementData_Update_PostfixPatch
        {
            public static void Postfix(UnitMovementData __instance)
            {
                if (!toggleUnlimitedActionsPerTurn)
                    return;

                // Infinite movement
                __instance.m_IsMovementBlocked = false;
                __instance.m_UsedRange = 0f;
                __instance.m_RemainingRange = MAX_MOVEMENT_RANGE;

                // Ensure grid is never exhausted
                if (__instance.m_ReachablePoints != null)
                {
                    foreach (var key in __instance.m_ReachablePoints.Keys.ToList())
                        __instance.m_ReachablePoints[key] = true;
                }
            }
        }

        /// <summary>
        /// Postfix for <c>UnitMovementData.GetAvailableRange</c> that returns
        /// an effectively unlimited movement range when the corresponding setting
        /// is enabled.
        /// </summary>
        [HarmonyPatch(typeof(UnitMovementData), nameof(UnitMovementData.GetAvailableRange))]
        public static class UnitMovementData_GetAvailableRange_PostfixPatch
        {
            public static void Postfix(UnitMovementData __instance, ref float __result)
            {
                if (toggleUnlimitedActionsPerTurn) {
                    __result = MAX_MOVEMENT_RANGE;
                }
            }
        }
    }
}