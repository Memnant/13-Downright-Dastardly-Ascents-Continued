// Adapted from the user-supplied 13dda.dll. Original design: pooblives.
using System;
using HarmonyLib;
using UnityEngine;
using Zorro.Core;

namespace dda;

[HarmonyPatch(typeof(WindChillZone), "ApplyStatus")]
internal static class intenseWinds
{
	internal const float RegionalSnowForce = 12f, RegionalSnowStatus = .01f;
	internal struct Suppressed { internal bool changed, slippy; internal float status; }
	private static CharacterClimbing localClimber;
	private static int appliedFrame = -1;
	private static float strongestMinimum;

	private static void CombineMinimum(CharacterClimbing climbing)
	{
		if (localClimber != climbing) ResetMinimum();
		float nativeMinimum = climbing.climbingStamMinimumMultiplier;
		strongestMinimum = appliedFrame == Time.frameCount ? Mathf.Max(strongestMinimum, nativeMinimum) : nativeMinimum;
		appliedFrame = Time.frameCount;
		localClimber = climbing;
		climbing.climbingStamMinimumMultiplier = strongestMinimum;
	}

	internal static void EndFrame()
	{
		if (appliedFrame >= 0 && appliedFrame != Time.frameCount) ResetMinimum();
	}

	internal static void ResetMinimum()
	{
		if (localClimber != null && localClimber.climbingStamMinimumMultiplier == strongestMinimum)
			localClimber.climbingStamMinimumMultiplier = 1f;
		localClimber = null;
		appliedFrame = -1;
	}

	// Native ApplyStatus still runs: it computes windPlayerFactor and PEAK 3.0's wind
	// climbing-stamina multiplier. Only its single status/slip delivery is switched off
	// for this call; the tiered statuses below replace it, as in the original mod.
	internal static bool Prefix(WindChillZone __instance, Character character, out Suppressed __state)
	{
		__state = default;
		if (NadirWeather.Owns(__instance))
		{
			NadirWeatherEffects.ApplyStatus(__instance, character);
			return false;
		}
		if (WeatherGrace.Suppress(__instance)) return false;
		if (!Rules.Enabled(14) || !Rules.Owns(character) || !MapHandler.Exists || DayNightManager.instance == null) return true;
		if (__instance.name != "WindStorm" && __instance.name != "SnowStorm" && __instance.name != "RainStorm") return true;
		var map = Singleton<MapHandler>.Instance;
		if (__instance.name == "WindStorm")
		{
			float force = map.GetCurrentBiome() == Biome.BiomeType.Roots && map.GetCurrentSegment() == Segment.Tropics ? 50f :
				map.GetCurrentSegment() == Segment.TheKiln || map.GetCurrentSegment() == Segment.Peak ? 0f : 30f;
			EffectState.Set(__instance, nameof(__instance.windForce), force);
		}
		if (Rules.Enabled(20) && __instance.name == "SnowStorm")
		{
			bool alpine = map.GetCurrentBiome() == Biome.BiomeType.Alpine && map.GetCurrentSegment() == Segment.Alpine;
			EffectState.Set(__instance, nameof(__instance.windForce), alpine ? 20f : RegionalSnowForce);
			EffectState.Set(__instance, nameof(__instance.statusApplicationPerSecond), alpine ? 0.07f : RegionalSnowStatus);
		}
		__state = new Suppressed { changed = true, status = __instance.statusApplicationPerSecond, slippy = __instance.setSlippy };
		__instance.statusApplicationPerSecond = 0f;
		__instance.setSlippy = false;
		return true;
	}

	internal static Exception Finalizer(WindChillZone __instance, Character character, Suppressed __state, Exception __exception)
	{
		if (!__state.changed) return __exception;
		__instance.statusApplicationPerSecond = __state.status;
		__instance.setSlippy = __state.slippy;
		if (__exception == null)
		{
			CombineMinimum(character.refs.climbing);
			ApplyTieredStatus(__instance, character);
		}
		return __exception;
	}

	private static void ApplyTieredStatus(WindChillZone zone, Character character)
	{
		var segment = Singleton<MapHandler>.Instance.GetCurrentSegment();
		if (zone.name == "SnowStorm")
		{
			bool cold = segment == Segment.Alpine || DayNightManager.instance.isDay < 0.5f;
			if (cold || segment != Segment.Caldera) ApplySnow(zone, character, cold);
		}
		if (zone.name == "RainStorm") ApplyRain(zone, character, segment);
	}

	internal static void ApplySnow(WindChillZone zone, Character character, bool cold)
	{
		float ramp = zone.windPlayerFactor * zone.statusApplicationPerSecond * Time.deltaTime * Mathf.Clamp01(zone.hasBeenActiveFor * .2f);
		character.refs.afflictions.AddStatus(cold ? CharacterAfflictions.STATUSTYPE.Cold : CharacterAfflictions.STATUSTYPE.Hot,
			cold ? ramp * 1.2f : ramp, false, true, true);
	}

	internal static void ApplyRain(WindChillZone zone, Character character, Segment segment)
	{
		if (character.data.groundedFor > 0.5f || character.data.isClimbing)
		{
			character.data.slippy = Mathf.Clamp01(Mathf.Max(character.data.slippy, zone.windPlayerFactor * 200f));
			return;
		}
		// The Nadir caller has already checked the nearby, repositioned island geometry.
		if (!NadirWeather.Owns(zone))
		{
			RaycastHit hit = HelperFunctions.LineCheck(character.Center + Vector3.up * 500f, character.Center, HelperFunctions.LayerType.AllPhysical);
			if (hit.transform != null && hit.transform.root != character.transform.root) return;
		}
		character.GetBodypart(BodypartType.Hip).rig.linearVelocity -= Vector3.up * ((segment == Segment.Tropics ? 400f : 200f) * Time.deltaTime);
	}
}
