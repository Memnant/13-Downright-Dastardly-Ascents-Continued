using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

internal static class NadirLayoutRegression
{
    internal static int Run(Assembly mod)
    {
        var coordinator = mod.GetType("dda.RunCoordinator");
        var active = AccessTools.Field(coordinator, "Active");
        var running = AccessTools.Field(coordinator, "InRun");
        var soulEvent = AccessTools.Field(AccessTools.TypeByName("GlobalEvents"), "OnSoulFreed");
        var oldRules = active.GetValue(null);
        var oldRunning = running.GetValue(null);
        var oldEvent = soulEvent.GetValue(null);
        var refresh = AccessTools.Method(mod.GetType("dda.NadirLayout"), "Refresh");
        var reset = AccessTools.Method(mod.GetType("dda.NadirLayout"), "Reset");
        var root = new GameObject("Nadir layout regression");
        root.SetActive(false);
        int checks = 0;
        try
        {
            var biome = root.AddComponent(AccessTools.TypeByName("Peak.VoidBiome"));
            var activate = AccessTools.Method(biome.GetType(), "Activate");
            var soul = Child("soul", root.transform, Vector3.zero);
            soul.gameObject.AddComponent(AccessTools.TypeByName("Peak.ScoutmasterSoulPillar"));
            var island = Child("Nadir Peak", root.transform, new Vector3(0, 90, 50));
            var gate = Child("gate", island, Vector3.up * 10);
            gate.gameObject.AddComponent(AccessTools.TypeByName("Peak.PeakGatePortal"));
            var group = Child("rocks", root.transform, Vector3.zero);
            group.gameObject.AddComponent(AccessTools.TypeByName("PropSpawner_Line"));
            group.localRotation = Quaternion.Euler(18, 0, 0);
            var rock = Child("rock", group, Vector3.zero);
            rock.position = new Vector3(10, 20, 30);
            var ledge = Child("hold", rock, new Vector3(1, 2, 0));
            var originalLedge = ledge.localPosition;
            var liquid = Child("liquid", root.transform, Vector3.zero).gameObject.AddComponent<Rigidbody>();
            var cap = Child("cap", root.transform, Vector3.up * 60);
            var rise = root.AddComponent(AccessTools.TypeByName("LavaRising"));
            Set("lava", liquid); Set("topTransform", cap); Set("travelTime", 600f);
            var fieldType = AccessTools.Field(rise.GetType(), "risingFieldType");
            fieldType.SetValue(rise, Enum.Parse(fieldType.FieldType, "VoidGhosts"));
            var segment = AccessTools.Field(rise.GetType(), "requiredSegment");
            segment.SetValue(rise, Enum.Parse(segment.FieldType, "Void"));
            var travel = AccessTools.Field(rise.GetType(), "travelTime");

            running.SetValue(null, true);
            Rules(0, 4095);
            activate.Invoke(biome, null);
            Assert(cap.position.y == 60 && gate.position.y == 100, "official run with forced effects");
            foreach (int tier in new[] { 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 9 })
            {
                Rules(tier);
                refresh.Invoke(null, new[] { biome });
                Assert(Vector3.Distance(rock.position, new Vector3(10.6f, 22f, 31.8f)) < .001f, "world-space spacing");
                Assert(ledge.localPosition == originalLedge && rock.localScale == Vector3.one, "attached holds move with the rock");
                Assert(Mathf.Abs(gate.position.y - 110) < .001f && Mathf.Abs(cap.position.y - 106) < .001f, "cap follows real gate");
                float metresPerSecond = (cap.position.y - liquid.position.y) / (float)travel.GetValue(rise);
                Assert(Mathf.Abs(metresPerSecond - (tier < 15 ? .075f : .125f)) < .00001f, "tier " + tier + " liquid speed at the extended cap");
            }
            running.SetValue(null, false);
            refresh.Invoke(null, new[] { biome });
            Assert(Vector3.Distance(rock.position, new Vector3(10, 20, 30)) < .001f && Mathf.Abs(gate.position.y - 100) < .001f,
                "run exit restores both terrain and gate");
            Assert(cap.position.y == 60 && (float)travel.GetValue(rise) == 600, "run exit restores native field");
            return checks;

            void Set(string name, object value) => AccessTools.Field(rise.GetType(), name).SetValue(rise, value);
        }
        finally
        {
            reset.Invoke(null, null);
            active.SetValue(null, oldRules);
            running.SetValue(null, oldRunning);
            soulEvent.SetValue(null, oldEvent);
            UnityEngine.Object.DestroyImmediate(root);
        }

        void Rules(int tier, int mask = 0) => active.SetValue(null, Activator.CreateInstance(mod.GetType("dda.DifficultySnapshot"), tier, mask, true, true));
        void Assert(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("Nadir layout: " + message);
            checks++;
        }
    }

    private static Transform Child(string name, Transform parent, Vector3 localPosition)
    {
        var child = new GameObject(name).transform;
        child.SetParent(parent, false);
        child.localPosition = localPosition;
        return child;
    }
}
