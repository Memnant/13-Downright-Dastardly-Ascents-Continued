using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

internal static class SummitFlareRegression
{
    private static PhotonView flareView;
    private static Action receiveRescue;
    private static int rescueRequests;

    internal static int Run(Assembly mod)
    {
        var coordinator = mod.GetType("dda.RunCoordinator");
        var snapshot = mod.GetType("dda.DifficultySnapshot");
        var active = AccessTools.Field(coordinator, "Active");
        var running = AccessTools.Field(coordinator, "InRun");
        var ascents = AccessTools.TypeByName("Ascents");
        var ascent = AccessTools.Property(ascents, "currentAscent");
        var requiresNadir = AccessTools.Property(ascents, "shouldRequireNadir");
        var spawnsFlare = AccessTools.Property(ascents, "shouldSpawnFlare");
        var custom = AccessTools.Field(AccessTools.TypeByName("RunSettings"), "_isCustomRun");
        var mountainType = AccessTools.TypeByName("MountainProgressHandler");
        var peakType = AccessTools.TypeByName("PeakHandler");
        var mountainInstance = AccessTools.Field(mountainType.BaseType, "_instance");
        var peakInstance = AccessTools.Field(peakType.BaseType, "_instance");
        var oldActive = active.GetValue(null);
        var oldRunning = running.GetValue(null);
        var oldAscent = ascent.GetValue(null);
        var oldCustom = custom.GetValue(null);
        var oldMountain = mountainInstance.GetValue(null);
        var oldPeak = peakInstance.GetValue(null);

        var root = new GameObject("Continued summit flare fixture");
        root.SetActive(false);
        var relay = new Harmony("dda.continued.summit-flare-fixture");
        int checks = 0;
        try
        {
            var mountain = root.AddComponent(mountainType);
            mountainInstance.SetValue(null, mountain);
            var progressPoints = AccessTools.Field(mountainType, "progressPoints");
            var pointType = progressPoints.FieldType.GetElementType();
            var point = Activator.CreateInstance(pointType);
            Set(point, "transform", root.transform);
            var points = Array.CreateInstance(pointType, 1);
            points.SetValue(point, 0);
            progressPoints.SetValue(mountain, points);

            var peak = root.AddComponent(peakType);
            peakInstance.SetValue(null, peak);
            var sequence = Child("helicopter sequence");
            var summoned = AccessTools.Field(peakType, "summonedHelicopter");
            Set(peak, "peakSequence", sequence);

            var scout = Child("flare holder");
            var character = scout.AddComponent(AccessTools.TypeByName("Character"));
            var ragdoll = scout.AddComponent(AccessTools.TypeByName("CharacterRagdoll"));
            var parts = (IDictionary)AccessTools.Field(ragdoll.GetType(), "partDict").GetValue(ragdoll);
            parts[Enum.Parse(AccessTools.TypeByName("BodypartType"), "Torso")] = scout.AddComponent(AccessTools.TypeByName("Bodypart"));
            var refs = AccessTools.Field(character.GetType(), "refs");
            var references = Activator.CreateInstance(refs.FieldType);
            Set(references, "ragdoll", ragdoll);
            refs.SetValue(character, references);
            scout.transform.position = root.transform.position + Vector3.forward;

            var stick = Child("signal flare");
            flareView = stick.AddComponent<PhotonView>();
            var item = stick.AddComponent(AccessTools.TypeByName("Item"));
            var ui = AccessTools.Field(item.GetType(), "UIData");
            ui.SetValue(item, Activator.CreateInstance(ui.FieldType));
            Set(item, "data", Activator.CreateInstance(AccessTools.TypeByName("ItemInstanceData"), Guid.NewGuid()));
            Set(item, "overrideHolderCharacter", character);
            var trackable = stick.AddComponent(AccessTools.TypeByName("TrackableNetworkObject"));
            Set(trackable, "currentTracker", stick.AddComponent(AccessTools.TypeByName("TrackNetworkedObject")));
            var flare = stick.AddComponent(AccessTools.TypeByName("Flare"));
            var flareType = flare.GetType();
            AccessTools.Method(flareType, "Awake").Invoke(flare, null);
            var update = (Action)AccessTools.Method(flareType, "Update").CreateDelegate(typeof(Action), flare);
            receiveRescue = (Action)AccessTools.Method(flareType, "TriggerHelicopter").CreateDelegate(typeof(Action), flare);
            var getData = AccessTools.Method(item.GetType(), "GetData", new[] { AccessTools.TypeByName("DataEntryKey") });
            var lit = getData.MakeGenericMethod(AccessTools.TypeByName("BoolItemData")).Invoke(item,
                new[] { Enum.Parse(AccessTools.TypeByName("DataEntryKey"), "FlareActive") });
            Set(lit, "Value", true);
            var rpc = AccessTools.Method(typeof(PhotonView), nameof(PhotonView.RPC), new[] { typeof(string), typeof(RpcTarget), typeof(object[]) });
            relay.Patch(rpc, prefix: new HarmonyMethod(typeof(SummitFlareRegression), nameof(DeliverLocally)));

            running.SetValue(null, true);
            custom.SetValue(null, false);
            Rules(0);
            foreach (int official in new[] { 0, 3, 4, 7, 8 })
            {
                ascent.SetValue(null, official);
                ExpectRescue(official < 8, "official ascent " + official);
                Assert((bool)spawnsFlare.GetValue(null) == (official < 4), "official summit flare supply " + official);
            }
            Rules(0, true, 4095);
            ExpectRescue(false, "forced effects on official ascent 8");

            for (int tier = 9; tier <= 20; tier++)
            foreach (bool freeHonor in new[] { false, true })
            {
                Rules(tier, freeHonor);
                ExpectRescue(true, $"continued ascent {tier}, free honor {freeHonor}");
                Assert((bool)requiresNadir.GetValue(null) && !(bool)spawnsFlare.GetValue(null), "native Nadir and supply rules");
            }
            Set(lit, "Value", false);
            ExpectRescue(false, "unlit flare");
            Set(lit, "Value", true);
            Set(item, "overrideHolderCharacter", null);
            ExpectRescue(false, "dropped flare");
            Set(item, "overrideHolderCharacter", character);
            scout.transform.position = root.transform.position - Vector3.forward;
            ExpectRescue(false, "below the summit");
            scout.transform.position = root.transform.position + Vector3.forward;
            running.SetValue(null, false);
            ExpectRescue(false, "outside an active run");
            return checks;

            void ExpectRescue(bool expected, string scenario)
            {
                sequence.SetActive(false);
                summoned.SetValue(peak, false);
                rescueRequests = 0;
                update();
                update();
                Assert(rescueRequests == (expected ? 1 : 0) && sequence.activeSelf == expected &&
                    (bool)summoned.GetValue(peak) == expected, scenario);
            }
        }
        finally
        {
            relay.UnpatchSelf();
            receiveRescue = null;
            flareView = null;
            active.SetValue(null, oldActive);
            running.SetValue(null, oldRunning);
            ascent.SetValue(null, oldAscent);
            custom.SetValue(null, oldCustom);
            mountainInstance.SetValue(null, oldMountain);
            peakInstance.SetValue(null, oldPeak);
            UnityEngine.Object.DestroyImmediate(root);
        }

        void Rules(int tier, bool freeHonor = false, int forced = 0) =>
            active.SetValue(null, Activator.CreateInstance(snapshot, tier, forced, true, true, freeHonor));
        GameObject Child(string name)
        {
            var child = new GameObject(name);
            child.transform.SetParent(root.transform, false);
            return child;
        }
        void Assert(bool condition, string scenario)
        {
            if (!condition) throw new InvalidOperationException("Summit flare: " + scenario);
            checks++;
        }
    }

    private static void Set(object instance, string field, object value) =>
        AccessTools.Field(instance.GetType(), field).SetValue(instance, value);

    // Deliver the game's buffered RPC directly to its real receiver in this offline fixture.
    private static bool DeliverLocally(PhotonView __instance, string __0, RpcTarget __1, object[] __2)
    {
        if (__instance != flareView) return true;
        if (__0 != "TriggerHelicopter" || __1 != RpcTarget.AllBuffered || __2.Length != 0)
            throw new InvalidOperationException("Unexpected summit flare RPC");
        rescueRequests++;
        receiveRescue();
        return false;
    }
}
