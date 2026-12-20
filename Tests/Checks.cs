using System;
using System.IO;
using System.Linq;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace NPCRoutineLightingFix.Tests;

[BepInPlugin("silverpine.npcroutinelightingfix.checks", "NPC routine lighting checks", "1.0.0")]
[BepInDependency("silverpine.npcroutinelightingfix")]
public sealed class Checks : BaseUnityPlugin
{
    private static NPCRoutineExecutor actor;
    private static readonly string Report = Path.Combine(Paths.GameRootPath, "checks.log");

    private void Awake()
    {
        if (!Application.isBatchMode || !File.Exists(Path.Combine(Paths.GameRootPath, "quit-to-menu-test.instance"))
            || Application.persistentDataPath != Path.Combine(Paths.GameRootPath, "TestData")) return;
        new Harmony("silverpine.npcroutinelightingfix.checks").Patch(
            AccessTools.Method(typeof(FOVManager), nameof(FOVManager.Initialize)),
            postfix: new HarmonyMethod(typeof(Checks), nameof(Run)));
    }

    private static Vector2Int At(int x) => new(x, 1000);

    private static TileLight Place(int x, string kind = "stove")
    {
        var prefab = SerializationManager.GetPrefabFromName("prefab_furniture_" + kind);
        var obj = Instantiate(prefab, (Vector3Int)At(x), Quaternion.identity);
        obj.GetComponent<TurfRegistrar>().Register();
        var light = obj.GetComponent<TileLight>();
        light.Extinguish();
        return light;
    }

    private static void Room(int x)
    {
        var floor = new GameObject("Test floor");
        floor.transform.position = (Vector3Int)At(x);
        floor.AddComponent<MapZone>().SetZoneName("Test room");
    }

    private static RoutineArgument_TurnOnLights Begin(int x, bool heatOnly = false)
    {
        actor.transform.position = (Vector3Int)At(x);
        var argument = new RoutineArgument_TurnOnLights(180, false, heatOnly);
        var routine = new NPCRoutine("walking", "cooking", "cooking", At(x), argument) { executor = actor };
        routine.DeclareOwnership();
        argument.OnArrivedAtInitialRoutineTargetPosition();
        return argument;
    }

    private static Vector2Int Selected(RoutineArgument_TurnOnLights arg) =>
        Traverse.Create(arg).Field("currentUnlitPosition").GetValue<Vector2Int>();

    private static void FinishLight(RoutineArgument_TurnOnLights arg)
    {
        actor.transform.position = (Vector3Int)actor.pathfindingEntity.GetTargetPosition();
        arg.OnReachedPathfindingTargetPosition();
        for (int i = 0; i < 5; ++i) arg.OnPostProcessTurn();
    }

    private static void Check(bool success, string test)
    {
        if (!success) throw new InvalidOperationException(test);
        File.AppendAllText(Report, test + Environment.NewLine);
    }

    // Use the game's registered prefabs, routine callbacks and pathfinder in an
    // isolated scene. Advance just the tested argument, without loading a save.
    private static void Run()
    {
        if (actor) return;
        try
        {
            actor = NeuralNPC.neuralNPCs[NPCName.Hayden].GetComponent<NPCRoutineExecutor>();
            Turfs.UnRegister(actor.gameObject);
            var remote = Place(40);
            var chain = Place(8);
            var edge = Place(6);
            var close = Place(2);
            var routine = Begin(0);
            Check(Selected(routine) == At(2), "Nearest eligible stove is selected first");
            FinishLight(routine);
            Check(close.Lit && Selected(routine) == At(6), "The six-tile boundary is inclusive");
            FinishLight(routine);
            Check(edge.Lit && !chain.Lit && !remote.Lit && !routine.IsPreventingMovement()
                && actor.pathfindingEntity.GetTargetPosition() == At(0), "No chain beyond the original destination radius");

            var plot = new GameObject("Test plot").AddComponent<Plot>();
            plot.bounds = new BoundsInt(100, At(0).y - 2, 0, 12, 5, 1);
            plot.owners = new() { NPCName.Hayden };
            var outside = Place(99);
            var inside = Place(104);
            var candle = Place(101, "candle");
            var heat = Begin(100, true);
            Check(Selected(heat) == At(104), "Heat-only routine ignores a candle and a nearer off-plot stove");
            FinishLight(heat);
            Check(inside.Lit && !outside.Lit && !candle.Lit && !heat.IsPreventingMovement(), "Plot limits persist after lighting");
            Check(Selected(Begin(100)) == At(101), "Ordinary routines still select candles");
            outside.Light();
            Check(!Begin(98).IsPreventingMovement(), "An unplotted destination cannot enter the neighboring plot");

            Room(200);
            Room(223);
            var indoors = Place(223);
            var outdoor = Place(201);
            var room = Begin(200);
            Check(Selected(room) == At(223), "Named rooms retain their full extent");
            FinishLight(room);
            Check(indoors.Lit && !outdoor.Lit && !room.IsPreventingMovement(), "Indoor lighting does not spill outside");
            Check(Selected(Begin(201)) == At(201), "A stove at the routine destination has priority");

            // Simulate a pre-fix save with one turn left on a distant stove.
            var stale = Begin(201);
            Traverse.Create(stale).Field("currentUnlitPosition").SetValue(At(40));
            Traverse.Create(stale).Field("workCounter").SetValue(1);
            using var data = new MemoryStream();
            stale.Serialize(new BinaryWriter(data));
            data.Position = 0;
            var restored = new RoutineArgument_TurnOnLights { routine = stale.routine };
            restored.Deserialize(new BinaryReader(data));
            actor.transform.position = (Vector3Int)At(40);
            restored.OnPostProcessTurn();
            Check(!remote.Lit && Selected(restored) == At(201), "A restored distant target is replaced before ignition");
            FinishLight(restored);
            Check(outdoor.Lit && !restored.IsPreventingMovement(), "The restored routine finishes normally");

            var setting = Traverse.Create(typeof(Plugin)).Field("OutdoorRadius")
                .GetValue<BepInEx.Configuration.ConfigEntry<int>>();
            setting.Value = 1;
            Check(!Begin(6).IsPreventingMovement(), "A custom one-tile limit skips a stove two tiles away");
            setting.Value = 6;

            // Start an actual winter override and allow its completion callback
            // to hand control back to the NPC's normal schedule.
            WorldInfoManager.Instance.currentSeason = Season.Winter;
            inside.Extinguish();
            outside.Extinguish();
            var farOnPlot = Place(111);
            foreach (var stove in new[] { inside, outside, farOnPlot })
                HeatSource.allHeatSources.Add(stove.GetComponent<HeatSource>());
            actor.transform.position = (Vector3Int)At(100);
            actor.StartNPCRoutine(new NPCRoutine("waiting", "waiting", "waiting", At(100)));
            var winter = new DynamicRoutineStarter_WinterFire { owner = actor }.GetOverrideRoutine();
            Check(winter != null && winter.targetPosition == At(104), "Winter picks the nearest eligible on-plot stove");
            actor.StartOverrideRoutine(winter);
            actor.transform.position = (Vector3Int)actor.pathfindingEntity.GetTargetPosition();
            actor.pathfindingEntity.ClearPathAndDeclareSuccess();
            var fire = winter.GetRoutineArgument<RoutineArgument_TurnOnLights>();
            Check(Selected(fire) == At(104), "Winter keeps its intended heat source");
            FinishLight(fire);
            Check(inside.Lit && !outside.Lit && !farOnPlot.Lit && !candle.Lit
                && actor.currentRoutine != winter && !actor.IsCurrentRoutineOverrideRoutine(),
                "Winter lights only local on-plot heat sources and releases the override");
            File.AppendAllText(Report, "PASS" + Environment.NewLine);
            Application.Quit(0);
        }
        catch (Exception error)
        {
            File.AppendAllText(Report, error.ToString());
            Application.Quit(1);
        }
    }
}
