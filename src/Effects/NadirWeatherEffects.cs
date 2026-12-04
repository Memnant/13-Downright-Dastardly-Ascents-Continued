using System;
using HarmonyLib;
using UnityEngine;

namespace dda;

internal static class NadirWeatherEffects
{
    private static readonly int ShelterMask = LayerMask.GetMask("Terrain", "Map");

    // Use the collision surfaces the scout can actually climb. The Nadir's light
    // volume is baked before the floating islands are selected and moved.
    internal static bool Exposed(WindChillZone zone, Vector3 center)
    {
        if (!zone.windActive || !zone.windZoneBounds.Contains(center)) return false;
        if (Physics.Raycast(center, Vector3.up, 8f, ShelterMask, QueryTriggerInteraction.Ignore)) return false;
        return NadirWeather.Raining || !Physics.Raycast(center, -zone.currentWindDirection,
            6f, ShelterMask, QueryTriggerInteraction.Ignore);
    }

    internal static void ApplyStatus(WindChillZone zone, Character character)
    {
        bool exposed = Exposed(zone, character.Center);
        zone.windPlayerFactor = exposed ? 1f : 0f;
        if (!exposed) return;
        if (NadirWeather.Raining)
            intenseWinds.ApplyRain(zone, character, Segment.Void);
        else
            intenseWinds.ApplySnow(zone, character, cold: true);
    }
}

[HarmonyPatch(typeof(WindChillZone), "AddWindForceToCharacter")]
internal static class NadirShelteredWind
{
    private static bool Prefix(WindChillZone __instance, Character character, out float? __state)
    {
        __state = null;
        if (!NadirWeather.Owns(__instance)) return true;
        if (__instance.windForce <= 0 || !NadirWeatherEffects.Exposed(__instance, character.Center)) return false;
        // Native physics also processes bots, using the zone's local-player factor.
        __state = __instance.windPlayerFactor;
        __instance.windPlayerFactor = 1f;
        return true;
    }

    private static Exception Finalizer(WindChillZone __instance, float? __state, Exception __exception)
    {
        if (__state.HasValue) __instance.windPlayerFactor = __state.Value;
        return __exception;
    }
}
