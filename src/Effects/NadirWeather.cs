using System;
using HarmonyLib;
using Peak;
using Photon.Pun;
using UnityEngine;
using Hashtable = ExitGames.Client.Photon.Hashtable;
using Object = UnityEngine.Object;

namespace dda;

[HarmonyPatch(typeof(VoidBiome), "SetSoulState")]
internal static class NadirWeather
{
    internal const string RoomKey = "dda.continued.nadir.soul.v1";
    private const double RainStart = 120, BlizzardStart = 180;
    private enum Stage { Clear, Rain, Blizzard }
    private static Guid awakenedRun;
    private static double awakenedAt;
    private static float nextPublish, retryZoneAt;
    private static Stage stage;
    private static WindChillZone zone;
    private static Guid cycleRun;
    private static System.Random cycleRandom;
    private static double phaseStart, phaseEnd;
    private static bool gust;
    private static Vector3 gustDirection;

    // Phase 1 is emitted by the pillar's release sequence and starts the native rising souls.
    private static void Postfix(VoidBiome __instance, int state)
    {
        if (state != 1 || __instance != VoidBiome.instance || !__instance.isActive ||
            !Plugin.Ready || !Rules.Snapshot.IsExtended || RunCoordinator.ResumePrepared) return;
        var run = TideSync.RunId;
        if (run == Guid.Empty || TryGetStart(run, out _) || awakenedRun == run) return;
        awakenedRun = run;
        awakenedAt = TideSync.Clock;
        nextPublish = 0;
        if (PhotonNetwork.InRoom && RunCoordinator.IsHost) Publish();
    }

    private static void Publish()
    {
        nextPublish = Time.unscaledTime + 2f;
        PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable {
            [RoomKey] = new object[] { TideSync.RunKey, awakenedAt }
        });
    }

    private static bool TryGetStart(Guid run, out double start)
    {
        // A late peer or a new master reads the original release time, even when its own
        // pillar replays the animation. The host can use its local value before Photon echoes it.
        if (PhotonNetwork.InRoom && TryReadStart(PhotonNetwork.CurrentRoom.CustomProperties[RoomKey], TideSync.RunKey, out start))
        {
            awakenedRun = run;
            awakenedAt = start;
            return true;
        }
        start = awakenedAt;
        if (awakenedRun != run || run == Guid.Empty || !RunCoordinator.IsHost) return false;
        if (PhotonNetwork.InRoom && Time.unscaledTime >= nextPublish) Publish();
        return true;
    }

    private static bool TryReadStart(object record, string run, out double start)
    {
        start = 0;
        if (!(record is object[] pair) || pair.Length != 2 || !(pair[0] is string id) ||
            id != run || !(pair[1] is double clock) || !WireJson.Finite(clock) || clock < 0) return false;
        start = clock;
        return true;
    }

    internal static bool Owns(WindChillZone candidate) => zone != null && candidate == zone;
    internal static bool Raining => stage == Stage.Rain && zone != null && zone.windActive;

    internal static void Tick()
    {
        if (!Plugin.Ready || !Rules.Snapshot.IsExtended || !VoidBiome.VoidBiomeActive || RunCoordinator.ResumePrepared ||
            TideSync.RunId == Guid.Empty || !TryGetStart(TideSync.RunId, out double start))
        {
            if (stage != Stage.Clear) Stop();
            return;
        }

        double elapsed = WireJson.Elapsed(TideSync.Clock, start);
        Stage next = elapsed >= BlizzardStart ? Stage.Blizzard : elapsed >= RainStart ? Stage.Rain : Stage.Clear;
        if (next != stage || (next != Stage.Clear && zone == null && Time.unscaledTime >= retryZoneAt))
            ChangeStage(next);
        if (zone == null) return;
        if (stage == Stage.Rain)
            SetPhase(true, elapsed - RainStart, BlizzardStart - RainStart, Vector3.right);
        else
        {
            double seconds = elapsed - BlizzardStart;
            ResolveGust(awakenedRun, seconds);
            SetPhase(gust, seconds - phaseStart, phaseEnd - phaseStart, gustDirection);
        }
    }

    // All peers have the same run ID and release epoch. Replaying these short phases
    // also recovers the current gust direction after a late join or a master change.
    private static void ResolveGust(Guid run, double seconds)
    {
        if (cycleRandom == null || cycleRun != run || seconds < phaseStart)
        {
            cycleRun = run;
            cycleRandom = new System.Random(BitConverter.ToInt32(run.ToByteArray(), 0));
            phaseStart = phaseEnd = 0;
            gust = false;
        }
        while (seconds >= phaseEnd)
        {
            phaseStart = phaseEnd;
            gust = !gust;
            var range = gust ? zone.windTimeRangeOn : zone.windTimeRangeOff;
            phaseEnd += Mathf.Lerp(range.x, range.y, (float)cycleRandom.NextDouble());
            if (gust)
                gustDirection = new Vector3(cycleRandom.Next(2) == 0 ? -1f : 1f, 0f, .25f).normalized;
        }
    }

    private static void SetPhase(bool active, double age, double duration, Vector3 direction)
    {
        if (zone.gameObject.activeSelf != active)
        {
            if (active)
            {
                // WindChillZone.Awake overwrites the current scene's singleton.
                var previous = WindChillZone.instance;
                try { zone.gameObject.SetActive(true); }
                finally { WindChillZone.instance = previous; }
            }
            else DisableZone();
        }
        zone.windActive = active;
        zone.currentWindDirection = direction;
        zone.hasBeenActiveFor = active ? Mathf.Max(0, (float)age - Time.deltaTime) : 0;
        zone.currentForceMult = active ? Mathf.Clamp01((float)age) : 0;
        zone.untilSwitch = (float)(duration - age);
        zone.timeUntilNextWind = (float)duration;
    }

    private static void ChangeStage(Stage next)
    {
        if (next == Stage.Clear) { Stop(); return; }
        var biome = VoidBiome.instance;
        Bounds bounds = zone != null ? zone.windZoneBounds : GetBounds(biome);
        Stop();
        stage = next;
        try
        {
            zone = next == Stage.Rain ? NadirPrecipitation.CreateRain(biome.transform) : EveryMapSnow.CreateInactive(biome.transform);
            zone.transform.position = bounds.center;
            zone.windZoneBounds = bounds;
            if (next == Stage.Blizzard)
            {
                zone.name = "Nadir Blizzard";
                zone.windForce = intenseWinds.RegionalSnowForce;
                zone.statusApplicationPerSecond = intenseWinds.RegionalSnowStatus;
                NadirPrecipitation.AddBlowingSnow(zone);
            }
        }
        catch (Exception error)
        {
            ReleaseZone();
            retryZoneAt = Time.unscaledTime + 5f;
            Plugin.Log.LogError("Could not start Nadir " + next + ": " + error);
        }
    }

    private static Bounds GetBounds(VoidBiome biome)
    {
        var area = new Bounds(biome.transform.position, Vector3.zero);
        foreach (var group in biome.GetComponentsInChildren<PropSpawner>(true))
            foreach (Transform foothold in group.transform) area.Encapsulate(foothold.position);
        foreach (var point in biome.spawnPoints ?? Array.Empty<Transform>())
            if (point != null) area.Encapsulate(point.position);
        var soul = biome.GetComponentInChildren<ScoutmasterSoulPillar>(true);
        if (soul != null) area.Encapsulate(soul.transform.position);
        var gate = biome.GetComponentInChildren<PeakGatePortal>(true);
        if (gate != null) area.Encapsulate(gate.transform.position);
        area.Expand(80f);
        return area;
    }

    private static void DisableZone()
    {
        var visual = zone.GetComponentInChildren<StormVisual>(true);
        if (visual != null)
        {
            var day = DayNightManager.instance;
            if (day != null && stage == Stage.Rain && day.rainstormWindFactor == visual.windFactor) day.rainstormWindFactor = 0;
            if (day != null && stage == Stage.Blizzard && day.snowstormWindFactor == visual.windFactor) day.snowstormWindFactor = 0;
            var fog = visual.GetComponent<FogConfig>();
            if (fog != null && FogConfig.currentFog == fog)
            {
                FogConfig.currentFog = null;
                Shader.SetGlobalFloat("_WeatherBlend", 0f);
            }
            var audio = Character.observedCharacter?.refs?.animations?.stormAudio;
            if (audio != null && audio.stormVisual == visual)
            {
                audio.stormVisual = null;
                if (audio.loopStorm != null) audio.loopStorm.volume = 0;
            }
            if (audio != null && audio.rainVisual == visual) audio.rainVisual = null;
            visual.windFactor = visual.windIntensity = 0f;
            visual.observedPlayerInWindZone = false;
            foreach (var layer in visual.part ?? Array.Empty<ParticleSystem>())
                if (layer != null) layer.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        zone.localCharacterInsideBounds = zone.observedCharacterInsideBounds = false;
        zone.windPlayerFactor = zone.windIntensity = zone.currentForceMult = zone.hasBeenActiveFor = 0;
        zone.gameObject.SetActive(false);
    }

    private static void ReleaseZone()
    {
        if (zone == null) return;
        if (zone.gameObject.activeSelf) DisableZone();
        Object.Destroy(zone.gameObject);
        zone = null;
    }

    private static void Stop()
    {
        ReleaseZone();
        stage = Stage.Clear;
    }

    internal static void Reset()
    {
        Stop();
        awakenedRun = Guid.Empty;
        cycleRandom = null;
        awakenedAt = 0;
        nextPublish = retryZoneAt = 0;
    }

    internal static void Leave()
    {
        if (PhotonNetwork.InRoom && RunCoordinator.IsHost && (awakenedRun != Guid.Empty ||
            TryReadStart(PhotonNetwork.CurrentRoom.CustomProperties[RoomKey], TideSync.RunKey, out _)))
            PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable { [RoomKey] = null });
        Reset();
    }
}

[HarmonyPatch(typeof(VoidBiome), nameof(VoidBiome.Deactivate))]
internal static class NadirWeatherExit
{
    private static void Prefix(VoidBiome __instance)
    {
        if (__instance.isActive && __instance == VoidBiome.instance) NadirWeather.Leave();
    }
}
