using System.Collections.Generic;
using HarmonyLib;

namespace dda;

[HarmonyPatch(typeof(Flare), "Update")]
internal static class SummitFlare
{
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = new List<CodeInstruction>(instructions);
        var getter = AccessTools.PropertyGetter(typeof(Ascents), nameof(Ascents.shouldRequireNadir));
        int gate = getter == null ? -1 : code.FindIndex(instruction => instruction.Calls(getter));
        if (gate < 0 || code.FindLastIndex(instruction => instruction.Calls(getter)) != gate)
        {
            Plugin.Log.LogWarning("Summit flare rescue could not locate a unique Nadir check in Flare.Update. Using the game's flare rules.");
            return code;
        }

        // Filter this use of the rule. The statue, flare spawners and rescue RPC stay native.
        code.Insert(gate + 1, CodeInstruction.Call(typeof(SummitFlare), nameof(RequiresNadirForFlare)));
        return code;
    }

    private static bool RequiresNadirForFlare(bool nativeRequirement) =>
        nativeRequirement && !(Plugin.Ready && Rules.Snapshot.IsExtended);
}
