// Adapted from the user-supplied 13dda.dll. Original design: pooblives.
using HarmonyLib;

namespace dda;

[HarmonyPatch(typeof(Action_ReduceUses), "ReduceUsesRPC")]
internal static class lessUse
{
    private static void Prefix(Action_ReduceUses __instance)
    {
        if (!Rules.Enabled(12)) return;

        // Reserve the final use for the native RPC. RunAction handles consumption once on the owner.
        var uses = __instance.item.GetData<OptionableIntItemData>(DataEntryKey.ItemUses);
        if (uses.HasData && uses.Value >= 2) uses.Value--;
    }
}
