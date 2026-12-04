using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using Table = ExitGames.Client.Photon.Hashtable;

internal static class NadirWeatherRegression
{
    private static Room room;
    private static bool online, host;
    private static Guid run;
    private static double now;
    private static int writes;
    private static readonly ExitGames.Client.Photon.IProtocol protocol = new ExitGames.Client.Photon.Protocol18();

    internal static int Run(Assembly mod)
    {
        var coordinator = mod.GetType("dda.RunCoordinator");
        var clock = mod.GetType("dda.TideSync");
        var weather = mod.GetType("dda.NadirWeather");
        var biomeType = AccessTools.TypeByName("Peak.VoidBiome");
        var events = AccessTools.TypeByName("GlobalEvents");
        var soulEvent = AccessTools.Field(events, "OnSoulFreed");
        var fields = new[] {
            AccessTools.Field(coordinator, "Active"), AccessTools.Field(coordinator, "InRun"),
            AccessTools.Field(coordinator, "ResumePrepared"), AccessTools.Field(biomeType, "instance"),
            AccessTools.Field(biomeType, "<SoulFreedStatus>k__BackingField"), soulEvent
        };
        var saved = Array.ConvertAll(fields, f => f.GetValue(null));
        var patches = new Harmony("dda.continued.nadir-weather-fixture");
        var root = new GameObject("Nadir soul weather fixture");
        root.transform.position = new Vector3(123, 2222, 447);
        root.SetActive(false);
        var rock = new GameObject("Nadir shelter fixture");
        rock.layer = LayerMask.NameToLayer("Map");
        var surface = rock.AddComponent<BoxCollider>();
        var exposure = AccessTools.Method(mod.GetType("dda.NadirWeatherEffects"), "Exposed");
        var biome = root.AddComponent(biomeType);
        string key = (string)AccessTools.Field(weather, "RoomKey").GetRawConstantValue();
        var tick = AccessTools.Method(weather, "Tick");
        var reset = AccessTools.Method(weather, "Reset");
        var zoneField = AccessTools.Field(weather, "zone");
        var nativeEvent = AccessTools.Method(events, "TriggerSoulFreed");
        int checks = 0;
        try
        {
            Patch(typeof(PhotonNetwork), "InRoom", nameof(InRoom));
            Patch(typeof(PhotonNetwork), "CurrentRoom", nameof(CurrentRoom));
            Patch(coordinator, "IsHost", nameof(IsHost));
            Patch(clock, "RunId", nameof(RunId));
            Patch(clock, "Clock", nameof(Clock));
            patches.Patch(AccessTools.Method(typeof(Room), "SetCustomProperties"), prefix: new HarmonyMethod(typeof(NadirWeatherRegression), nameof(Publish)));
            room = new Room("synthetic-nadir", new RoomOptions());
            fields[1].SetValue(null, true); fields[2].SetValue(null, false);
            fields[3].SetValue(null, biome); soulEvent.SetValue(null, null);
            AccessTools.Method(biomeType, "Activate").Invoke(biome, null);
            run = Guid.NewGuid(); now = 100; online = host = true; writes = 0;
            SetTier(0, mask: 4095); Fire(1); At(1000);
            Assert(Zone() == null && writes == 0, "official and forced effects do not arm Nadir weather");
            SetTier(9); At(5000);
            Assert(Zone() == null, "arriving at the Nadir alone cannot start the timer");
            Fire(0); At(5300);
            Assert(writes == 0 && Zone() == null, "only the release of the soul arms the timer");
            Fire(1); At(5350); Fire(1);
            Assert(writes == 1, "duplicate release does not restart the room clock");
            At(5419.999);
            Assert(Zone() == null, "clear just before 120 seconds");
            At(5420);
            var rain = Zone();
            Assert(rain != null && rain.name == "Nadir Rain" && Active(rain), "rain at exactly 120 seconds");
            var drops = rain.GetComponentInChildren<ParticleSystem>(true);
            Assert(drops != null && drops.GetComponent<ParticleSystemRenderer>().sharedMaterial != null &&
                (bool)AccessTools.Field(rain.GetType(), "setSlippy").GetValue(rain), "rain has a particle material and native slip");
            MoveRock(Vector3.up * 3);
            Assert(!IsExposed(rain), "overhead rock blocks rain");
            surface.isTrigger = true;
            Assert(IsExposed(rain), "a trigger does not block rain");
            surface.isTrigger = false;
            MoveRock(Vector3.right * 2);
            Assert(IsExposed(rain), "a side wall alone does not block vertical rain");
            VerifyRainMovement(rain, root.transform, MoveRock, Assert);
            At(5479.999);
            Assert(Zone() == rain, "rain lasts until the third minute");
            At(5480);
            var snow = Zone();
            Assert(snow != null && snow.name == "Nadir Blizzard" && !rain.gameObject.activeSelf, "snow replaces rain exactly at 180 seconds");
            var layers = snow.GetComponentsInChildren<ParticleSystem>(true);
            Assert(layers.Length == 2 && Array.Exists(layers, p => p.name == "Blowing snow" && p.velocityOverLifetime.z.constant > 0),
                "near snow blows downwind alongside the Alpine particles");
            double firstRest = 5480 + Duration(snow);
            MoveRock(-Direction(snow) * 2);
            Assert(!IsExposed(snow), "an upwind wall protects against the gust");
            MoveRock(Direction(snow) * 2);
            Assert(IsExposed(snow), "a downwind wall leaves the scout exposed");
            MoveRock(Vector3.up * 3);
            Assert(!IsExposed(snow), "an overhead ledge also protects against the gust");
            MoveRock(Vector3.up * 15);
            Assert(IsExposed(snow), "a distant floating island does not shelter this platform");
            At(firstRest - .001);
            Assert(Active(snow) && snow.gameObject.activeSelf, "the gust stays on until its deadline");
            At(firstRest);
            Assert(!Active(snow) && !snow.gameObject.activeSelf && !IsExposed(snow), "the entire storm stops at the rest boundary");
            double secondGust = firstRest + Duration(snow);
            At(secondGust - .001); Assert(!Active(snow), "the full rest is clear");
            double nextGust = secondGust;
            Vector3 secondDirection = default;
            for (int i = 0; i < 8; i++)
            {
                At(nextGust);
                Assert(Zone() == snow && Active(snow) && Duration(snow) >= 15 && Duration(snow) <= 25,
                    "the same storm starts another 15-25 second gust");
                if (i == 0) secondDirection = Direction(snow);
                double nextRest = nextGust + Duration(snow);
                At(nextRest);
                Assert(Zone() == snow && !Active(snow) && Duration(snow) >= 30 && Duration(snow) <= 90,
                    "every gust is followed by a 30-90 second rest");
                nextGust = nextRest + Duration(snow);
            }

            host = false; reset.Invoke(null, null); At(firstRest + 3); Fire(1);
            Assert(Zone()?.name == "Nadir Blizzard" && !Active(Zone()) && !Zone().gameObject.activeSelf && writes == 1,
                "a late client joining during a rest sees clear weather and cannot re-arm");
            host = true; Fire(1); At(secondGust);
            Assert(Active(Zone()) && Direction(Zone()) == secondDirection && writes == 1,
                "host migration preserves the next gust deadline and direction");
            AccessTools.Method(biomeType, "Deactivate").Invoke(biome, null); At(6000);
            Assert(Zone() == null && room.CustomProperties[key] == null, "leaving Nadir clears the weather and room epoch");
            AccessTools.Method(biomeType, "Activate").Invoke(biome, null);
            SetTier(20); host = false;
            foreach (object invalid in new object[] { "bad", new object[] { Guid.NewGuid().ToString("N"), 0d },
                new object[] { run.ToString("N"), double.NaN }, new object[] { run.ToString("N"), -1d } })
            {
                room.CustomProperties[key] = invalid; At(7000);
                Assert(Zone() == null, "invalid or different run cannot start weather");
            }
            room.CustomProperties[key] = new object[] { run.ToString("N"), 4294967.296 - 100 };
            At(19.999); Assert(Zone() == null, "clear before rain across clock wrap");
            At(20); Assert(Zone()?.name == "Nadir Rain", "correct rain across clock wrap");
            At(80); Assert(Zone()?.name == "Nadir Blizzard", "correct blizzard across clock wrap");
            var suppress = AccessTools.Method(mod.GetType("dda.EveryMapSnow"), "Suppress");
            Assert(!(bool)suppress.Invoke(null, new object[] { Zone() }), "the summit weather exclusion permits this Nadir storm at tier 20");
            reset.Invoke(null, null); room.CustomProperties.Clear(); online = false; host = true;
            for (int tier = 9; tier <= 20; tier++)
            {
                SetTier(tier); run = Guid.NewGuid(); At(0); Fire(1); At(121);
                Assert(Zone()?.name == "Nadir Rain", "offline rain at tier " + tier);
                At(184); Assert(Zone()?.name == "Nadir Blizzard", "offline blizzard at tier " + tier);
                At(206); Assert(!Active(Zone()) && !Zone().gameObject.activeSelf, "offline respite at tier " + tier);
                reset.Invoke(null, null);
            }
            return checks;
        }
        finally
        {
            reset.Invoke(null, null); patches.UnpatchSelf();
            for (int i = 0; i < fields.Length; i++) fields[i].SetValue(null, saved[i]);
            UnityEngine.Object.DestroyImmediate(root);
            UnityEngine.Object.DestroyImmediate(rock);
            room = null;
        }

        void Patch(Type type, string property, string prefix) => patches.Patch(AccessTools.PropertyGetter(type, property),
            prefix: new HarmonyMethod(typeof(NadirWeatherRegression), prefix));
        void SetTier(int tier, int mask = 0) => fields[0].SetValue(null, Activator.CreateInstance(mod.GetType("dda.DifficultySnapshot"), tier, mask, true, true));
        void Fire(int phase) => nativeEvent.Invoke(null, new object[] { phase });
        void At(double instant) { now = instant; tick.Invoke(null, null); }
        Component Zone() => (Component)zoneField.GetValue(null);
        bool Active(Component component) => (bool)AccessTools.Field(component.GetType(), "windActive").GetValue(component);
        float Duration(Component component) => (float)AccessTools.Field(component.GetType(), "timeUntilNextWind").GetValue(component);
        Vector3 Direction(Component component) => (Vector3)AccessTools.Field(component.GetType(), "currentWindDirection").GetValue(component);
        void MoveRock(Vector3 offset) { rock.transform.position = root.transform.position + offset; Physics.SyncTransforms(); }
        bool IsExposed(Component component) => (bool)exposure.Invoke(null, new object[] { component, root.transform.position });
        void Assert(bool success, string description)
        { if (!success) throw new InvalidOperationException("Nadir weather: " + description); checks++; }
    }

    private static void VerifyRainMovement(Component rain, Transform parent, Action<Vector3> moveRock, Action<bool, string> check)
    {
        var actor = new GameObject("Nadir rain scout");
        actor.transform.SetParent(parent, false);
        var body = new GameObject("Rain physics body");
        try
        {
            var character = actor.AddComponent(AccessTools.TypeByName("Character"));
            var data = actor.AddComponent(AccessTools.TypeByName("CharacterData"));
            var ragdoll = actor.AddComponent(AccessTools.TypeByName("CharacterRagdoll"));
            var part = actor.AddComponent(AccessTools.TypeByName("Bodypart"));
            var rig = body.AddComponent<Rigidbody>();
            rig.useGravity = false;
            AccessTools.Field(part.GetType(), "rig").SetValue(part, rig);
            var field = AccessTools.Field(ragdoll.GetType(), "partDict");
            var parts = (IDictionary)Activator.CreateInstance(field.FieldType);
            var partType = field.FieldType.GetGenericArguments()[0];
            foreach (var bodyPart in Enum.GetValues(partType)) parts[bodyPart] = part;
            field.SetValue(ragdoll, parts);
            var references = AccessTools.Field(character.GetType(), "refs");
            var refs = Activator.CreateInstance(references.FieldType);
            AccessTools.Field(refs.GetType(), "ragdoll").SetValue(refs, ragdoll);
            references.SetValue(character, refs);
            AccessTools.Field(character.GetType(), "data").SetValue(character, data);
            var climbing = AccessTools.Field(data.GetType(), "isClimbing");
            var slip = AccessTools.Field(data.GetType(), "slippy");
            var apply = AccessTools.Method(rain.GetType(), "ApplyStatus");
            var args = new object[] { character };

            climbing.SetValue(data, true);
            apply.Invoke(rain, args);
            check((float)slip.GetValue(data) == 1f, "exposed climbing receives the Continued rain slip");
            climbing.SetValue(data, false);
            AccessTools.Field(data.GetType(), "groundedFor").SetValue(data, 0f);
            rig.linearVelocity = Vector3.up * 3;
            apply.Invoke(rain, args);
            check(Time.deltaTime > 0 && Mathf.Abs(rig.linearVelocity.y - (3f - 200f * Time.deltaTime)) < .001f,
                "the original non-jungle downforce changes an airborne scout's actual rigidbody velocity");
            moveRock(Vector3.up * 3);
            rig.linearVelocity = Vector3.up * 3;
            apply.Invoke(rain, args);
            check(rig.linearVelocity == Vector3.up * 3, "a roof stops the airborne rain effect");
            climbing.SetValue(data, true); slip.SetValue(data, 0f);
            apply.Invoke(rain, args);
            check((float)slip.GetValue(data) == 0f, "a covered climber receives no new slip");
        }
        finally { UnityEngine.Object.DestroyImmediate(body); UnityEngine.Object.DestroyImmediate(actor); }
    }

    private static bool InRoom(ref bool __result) { __result = online; return false; }
    private static bool CurrentRoom(ref Room __result) { __result = room; return false; }
    private static bool IsHost(ref bool __result) { __result = host; return false; }
    private static bool RunId(ref Guid __result) { __result = run; return false; }
    private static bool Clock(ref double __result) { __result = now; return false; }
    private static bool Publish(Room __instance, Table propertiesToSet, ref bool __result)
    {
        var decoded = (Table)protocol.Deserialize(protocol.Serialize(propertiesToSet));
        foreach (var key in decoded.Keys) __instance.CustomProperties[key] = decoded[key];
        writes++; __result = true; return false;
    }
}
