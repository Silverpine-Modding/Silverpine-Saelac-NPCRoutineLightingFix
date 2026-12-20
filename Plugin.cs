using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace NPCRoutineLightingFix;

[BepInPlugin(Id, "NPC Routine Lighting Fix", "1.0.0")]
public sealed class Plugin : BaseUnityPlugin
{
    internal const string Id = "silverpine.npcroutinelightingfix";
    internal static ConfigEntry<int> OutdoorRadius;

    private void Awake()
    {
        OutdoorRadius = Config.Bind("Lighting", "OutdoorRadius", 6, new ConfigDescription(
            "Maximum distance in tiles from the original outdoor routine destination. Plot boundaries still apply.",
            new AcceptableValueRange<int>(1, 12)));
        new Harmony(Id).PatchAll(typeof(Plugin).Assembly);
    }
}

[HarmonyPatch(typeof(RoutineArgument_TurnOnLights))]
internal static class LocalLights
{
    private static readonly AccessTools.FieldRef<RoutineArgument_TurnOnLights, string> Zone =
        AccessTools.FieldRefAccess<RoutineArgument_TurnOnLights, string>("targetMapZone");

    // Replace just the selection. The game still controls movement, work time,
    // light duration, returning to the destination and ending winter overrides.
    [HarmonyTranspiler, HarmonyPatch("FindNextLight")]
    private static IEnumerable<CodeInstruction> SelectLocalLight(IEnumerable<CodeInstruction> instructions)
    {
        Func<IEnumerable<TileLight>, Func<TileLight, bool>, TileLight> first = Enumerable.FirstOrDefault;
        var code = instructions.ToList();
        var call = code.Single(i => i.Calls(first.Method));
        int index = code.IndexOf(call);
        call.opcode = OpCodes.Ldarg_0;
        call.operand = null;
        code.Insert(index + 1, new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(LocalLights), nameof(Select))));
        return code;
    }

    private static TileLight Select(IEnumerable<TileLight> lights, Func<TileLight, bool> eligible,
        RoutineArgument_TurnOnLights argument)
    {
        if (Zone(argument) != "Outside")
            return lights.FirstOrDefault(eligible);

        var origin = argument.routine.targetPosition;
        var npc = argument.routine.executor.transform.GetVector2IntPosition();
        TileLight nearest = null;
        float best = float.PositiveInfinity;
        foreach (var light in lights)
        {
            if (!light || light.Lit) continue;
            var position = light.transform.GetVector2IntPosition();
            if (!InScope(origin, position) || !eligible(light)) continue;

            // Prioritize the requested stove, then minimize walking between
            // remaining lights without moving the search center with the NPC.
            float distance = position == origin ? -1f : Vector2Int.Distance(npc, position);
            if (distance >= best || !PathfindingEntity.TryGetPositionOrCompensated(position, out _)) continue;
            nearest = light;
            best = distance;
            if (position == origin) break;
        }
        return nearest;
    }

    private static bool InScope(Vector2Int origin, Vector2Int position)
    {
        if (Vector2Int.Distance(origin, position) > Plugin.OutdoorRadius.Value) return false;
        var start = new Vector3Int(origin.x, origin.y, 0);
        var end = new Vector3Int(position.x, position.y, 0);
        // Also keep a routine on public ground from entering a neighboring plot.
        foreach (var plot in Plot.allPlots)
            if (plot && plot.bounds.Contains(start) != plot.bounds.Contains(end)) return false;
        return true;
    }

    // A save can resume in transit or partway through lighting a distant stove,
    // bypassing FindNextLight until after the first fire has already been lit.
    [HarmonyPrefix, HarmonyPatch(nameof(RoutineArgument_TurnOnLights.OnPostProcessTurn))]
    private static bool CheckPendingLight(RoutineArgument_TurnOnLights __instance, bool ___done,
        string ___targetMapZone, Vector2Int ___currentUnlitPosition, ref int ___workCounter)
    {
        if (___done || ___targetMapZone != "Outside" ||
            InScope(__instance.routine.targetPosition, ___currentUnlitPosition)) return true;

        ___workCounter = -1;
        AccessTools.Method(typeof(RoutineArgument_TurnOnLights), "FindNextLight").Invoke(__instance, null);
        return false;
    }
}
