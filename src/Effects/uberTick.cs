// Adapted from the user-supplied 13dda.dll. Original design: pooblives.
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace dda;

[HarmonyPatch(typeof(Bugfix), "LateUpdate")]
internal static class uberTick
{
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = new List<CodeInstruction>(instructions);
        var counter = AccessTools.Field(typeof(Bugfix), nameof(Bugfix.counter));
        int interval = -1;
        for (int i = 1; i + 1 < code.Count; i++)
        {
            if (code[i - 1].opcode != OpCodes.Ldfld || !Equals(code[i - 1].operand, counter) ||
                code[i].opcode != OpCodes.Ldc_R4 ||
                (code[i + 1].opcode != OpCodes.Ble_Un && code[i + 1].opcode != OpCodes.Ble_Un_S))
                continue;
            if (interval >= 0)
            {
                interval = -1;
                break;
            }
            interval = i;
        }

        if (interval < 0)
        {
            Plugin.Log.LogWarning("Could not identify a unique tick poison interval in Bugfix.LateUpdate. Keeping native tick behavior.");
            return code;
        }

        // Keep the game's delayed player lookup, attachment, poison cap and despawn timer.
        code.Insert(interval + 1, CodeInstruction.Call(typeof(uberTick), nameof(PoisonInterval)));
        return code;
    }

    private static float PoisonInterval(float nativeInterval) => Rules.Enabled(9) ? 0.5f : nativeInterval;
}
