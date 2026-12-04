using System.Collections.Generic;
using HarmonyLib;
using Peak;
using UnityEngine;

namespace dda;

[HarmonyPatch(typeof(VoidBiome), nameof(VoidBiome.Activate))]
internal static class NadirLayout
{
    private const float HorizontalSpacing = 1.06f;
    private const float VerticalSpacing = 1.10f;
    private const float GateClearance = 4f;

    // Multipliers of the map's native metres per second, shared with maps that use the original cap.
    internal static float RiseSpeedMultiplier => Rules.Enabled(15) ? 1.25f : 0.75f;

    private static readonly List<(Transform target, Transform parent, Vector3 original, Vector3 applied)> moves = new();
    private static VoidBiome current;
    private static LavaRising field;
    private static float originalTime, extendedTime, appliedTime;

    private static void Postfix(VoidBiome __instance) => Refresh(__instance);

    internal static void Refresh(VoidBiome biome)
    {
        if (!Plugin.Ready || !Rules.Snapshot.IsExtended) { Reset(); return; }
        if (biome == null || !biome.isActive) return;
        if (current != biome)
        {
            Reset();
            var soul = biome.GetComponentInChildren<ScoutmasterSoulPillar>(true);
            var gate = biome.GetComponentInChildren<PeakGatePortal>(true);
            if (soul == null || gate == null) return;
            var island = gate.transform.parent;
            if (island == null || island.name != "Nadir Peak") return;
            current = biome;

            // Move each baked foothold or prop as a unit, including its colliders and LODs.
            // The entrance statue anchors the stretch and the whole exit island moves with its gate.
            var anchor = soul.transform.position;
            foreach (var group in biome.GetComponentsInChildren<PropSpawner>(true))
            {
                var parent = group.transform.parent;
                if (group.transform.IsChildOf(island) || (parent != null && parent.GetComponentInParent<PropSpawner>(true) != null)) continue;
                foreach (Transform prop in group.transform) Move(prop, Offset(prop.position, anchor));
            }
            Move(island, Offset(gate.transform.position, anchor));

            foreach (var rise in biome.GetComponentsInChildren<LavaRising>(true))
            {
                if (rise.risingFieldType != LavaRising.RisingFieldType.VoidGhosts || rise.requiredSegment != Segment.Void ||
                    rise.lava == null || rise.topTransform == null) continue;
                float start = rise.started ? rise.startHeight : rise.lava.transform.position.y;
                float top = rise.topTransform.position.y;
                float cap = gate.transform.position.y - GateClearance;
                if (top <= start || cap <= start) continue;
                field = rise;
                originalTime = EffectState.Original(rise, "rising.travelTime", rise.travelTime);
                extendedTime = originalTime * ((cap - start) / (top - start));
                Move(rise.topTransform, Vector3.up * (cap - top));
                break;
            }
            Physics.SyncTransforms();
        }
        if (field != null)
        {
            appliedTime = extendedTime / RiseSpeedMultiplier;
            field.travelTime = appliedTime;
            AlignFinishedField(field);
        }
    }

    internal static bool Controls(LavaRising rise) => field != null && field == rise;

    internal static void AlignFinishedField(LavaRising rise)
    {
        if (!Controls(rise) || !rise.started || !rise.ended) return;
        if (rise.timeTraveled < appliedTime)
        {
            // This peer reached the old cap before it received the active Continued rules.
            rise.ended = false;
            return;
        }
        // The native receiver sets "ended" before Update can place a late joiner's liquid.
        var position = rise.lava.position;
        float cap = rise.topTransform.position.y;
        if (Mathf.Approximately(position.y, cap)) return;
        position.y = cap;
        rise.lava.position = position;
    }

    private static Vector3 Offset(Vector3 position, Vector3 anchor) =>
        Vector3.Scale(position - anchor, new Vector3(HorizontalSpacing - 1f, VerticalSpacing - 1f, HorizontalSpacing - 1f));

    private static void Move(Transform target, Vector3 offset)
    {
        var original = target.localPosition;
        target.position += offset;
        moves.Add((target, target.parent, original, target.localPosition));
    }

    internal static void Reset()
    {
        foreach (var move in moves)
            if (move.target != null && move.target.parent == move.parent && move.target.localPosition == move.applied)
                move.target.localPosition = move.original;
        if (moves.Count != 0) Physics.SyncTransforms();
        moves.Clear();
        if (field != null && field.travelTime == appliedTime) field.travelTime = originalTime;
        field = null;
        current = null;
    }
}

[HarmonyPatch(typeof(LavaRising), nameof(LavaRising.RecieveLavaData))]
internal static class NadirLiquidSync
{
    private static void Postfix(LavaRising __instance) => NadirLayout.AlignFinishedField(__instance);
}
