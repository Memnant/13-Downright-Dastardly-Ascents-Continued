using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

internal static class ItemTickRegression
{
    private const int ScoutId = -123456;
    private static PhotonView availableScout, itemView;
    private static Component item, afflictions;
    private static GameObject bug;
    private static Action reduce;
    private static int destroys, consumeRequests;
    private static float poison;

    internal static int Run(Assembly mod)
    {
        var coordinator = mod.GetType("dda.RunCoordinator");
        var active = AccessTools.Field(coordinator, "Active");
        var running = AccessTools.Field(coordinator, "InRun");
        var characterType = AccessTools.TypeByName("Character");
        var local = AccessTools.Field(characterType, "localCharacter");
        var oldActive = active.GetValue(null);
        var oldRunning = running.GetValue(null);
        var oldLocal = local.GetValue(null);
        var tickType = AccessTools.TypeByName("Bugfix");
        var attached = (IDictionary)AccessTools.Field(tickType, "AllAttachedBugs").GetValue(null);
        var root = new GameObject("Continued tick and item fixture");
        root.SetActive(false);
        var patches = new Harmony("dda.continued.item-tick-fixture");
        Component tick = null;
        int checks = 0;
        try
        {
            running.SetValue(null, true);
            var scout = Child("scout");
            var view = scout.AddComponent<PhotonView>();
            var character = scout.AddComponent(characterType);
            var data = scout.AddComponent(AccessTools.TypeByName("CharacterData"));
            Set(character, "data", data);
            Set(data, "character", character);
            local.SetValue(null, character);
            var refs = Activator.CreateInstance(AccessTools.Field(characterType, "refs").FieldType);
            var ragdoll = scout.AddComponent(AccessTools.TypeByName("CharacterRagdoll"));
            var leg = Child("leg");
            leg.AddComponent<Rigidbody>();
            var parts = (IDictionary)Get(ragdoll, "partDict");
            parts[Enum.Parse(AccessTools.TypeByName("BodypartType"), "Knee_R")] = leg.AddComponent(AccessTools.TypeByName("Bodypart"));
            Set(refs, "ragdoll", ragdoll);
            afflictions = scout.AddComponent(AccessTools.TypeByName("CharacterAfflictions"));
            Set(afflictions, "character", character);
            Set(refs, "afflictions", afflictions);
            Set(character, "refs", refs);

            Patch(typeof(PhotonNetwork), "GetPhotonView", nameof(FindScout), typeof(int));
            Patch(typeof(PhotonNetwork), "Destroy", nameof(DestroyTick), typeof(GameObject));
            patches.Patch(AccessTools.Method(afflictions.GetType(), "AddAffliction"),
                prefix: new HarmonyMethod(typeof(ItemTickRegression), nameof(SkipAffliction)));
            patches.Patch(AccessTools.Method(afflictions.GetType(), "AddStatus"),
                prefix: new HarmonyMethod(typeof(ItemTickRegression), nameof(CaptureStatus)) { priority = Priority.Last });

            Rules(9);
            bug = Child("tick");
            Set(bug.AddComponent<PhotonView>(), "<IsMine>k__BackingField", true);
            tick = bug.AddComponent(tickType);
            AccessTools.Method(tickType, "Start").Invoke(tick, null);
            AccessTools.Method(tickType, "AttachBug").Invoke(tick, new object[] { ScoutId });
            var update = (Action)AccessTools.Method(tickType, "LateUpdate").CreateDelegate(typeof(Action), tick);
            destroys = 0;
            poison = 0;
            update();
            Assert(destroys == 0 && Get(tick, "targetCharacter") == null && !attached.Contains(tick), "wait for late scout");
            availableScout = view;
            Set(tick, "counter", .51f);
            update();
            Assert(ReferenceEquals(attached[tick], character) && ReferenceEquals(Get(tick, "leg"), leg.transform), "retry attachment");
            Assert(poison == .05f && (float)Get(tick, "counter") == 0f, "ascent 9 poison interval");
            Rules(0);
            Set(tick, "counter", 1f);
            update();
            Assert(poison == .05f, "native poison interval");
            Rules(9);
            local.SetValue(null, null);
            update();
            Assert(poison == .05f, "remote scout cannot receive local poison");
            local.SetValue(null, character);
            Set(data, "_dead", true);
            update();
            Assert(destroys == 1, "dead scout removes owned tick");
            Set(data, "_dead", false);

            var consumable = Child("consumable");
            itemView = consumable.AddComponent<PhotonView>();
            item = consumable.AddComponent(AccessTools.TypeByName("Item"));
            Set(item, "data", Activator.CreateInstance(AccessTools.TypeByName("ItemInstanceData"), Guid.NewGuid()));
            Set(item, "overrideHolderCharacter", character);
            Set(data, "_currentitem", item);
            Set(item, "totalUses", 4);
            int callbacks = 0;
            Set(item, "OnConsumed", (Action)(() => callbacks++));
            var key = AccessTools.TypeByName("DataEntryKey");
            var getData = AccessTools.Method(item.GetType(), "GetData", new[] { key });
            object Entry(string type, string name) => getData.MakeGenericMethod(AccessTools.TypeByName(type))
                .Invoke(item, new[] { Enum.Parse(key, name) });
            var uses = Entry("OptionableIntItemData", "ItemUses");
            var fraction = Entry("FloatItemData", "UseRemainingPercentage");
            Set(uses, "HasData", true);
            var action = consumable.AddComponent(AccessTools.TypeByName("Action_ReduceUses"));
            Set(action, "item", item);
            reduce = (Action)AccessTools.Method(action.GetType(), "ReduceUsesRPC").CreateDelegate(typeof(Action), action);
            var run = (Action)AccessTools.Method(action.GetType(), "RunAction").CreateDelegate(typeof(Action), action);
            Patch(typeof(PhotonView), "RPC", nameof(DeliverLocally), typeof(string), typeof(RpcTarget), typeof(object[]));
            Patch(typeof(MonoBehaviour), "StartCoroutine", nameof(ConsumeLocally), typeof(IEnumerator));

            foreach (int tier in new[] { 0, 11, 12, 20 })
            foreach (int start in new[] { 1, 2, 3 })
                CheckItem(tier, start, Math.Max(0, start - (tier >= 12 ? 2 : 1)));
            CheckItem(12, 2, 0, consume: false);
            CheckItem(12, 2, 0, owner: false);
            return checks;

            void CheckItem(int tier, int start, int expected, bool consume = true, bool owner = true)
            {
                Rules(tier);
                local.SetValue(null, owner ? character : null);
                Set(action, "consumeOnFullyUsed", consume);
                Set(uses, "Value", start);
                Set(fraction, "Value", start / 4f);
                Set(item, "<consuming>k__BackingField", false);
                callbacks = consumeRequests = 0;
                run();
                int count = consume && owner && expected == 0 ? 1 : 0;
                Assert((int)Get(uses, "Value") == expected && (float)Get(fraction, "Value") == expected / 4f &&
                    callbacks == count && consumeRequests == count,
                    $"tier {tier}, uses {start}, consume {consume}, owner {owner}, callbacks {callbacks}, RPCs {consumeRequests}");
            }
        }
        finally
        {
            patches.UnpatchSelf();
            if (tick != null) attached.Remove(tick);
            availableScout = itemView = null;
            item = afflictions = null;
            bug = null;
            reduce = null;
            active.SetValue(null, oldActive);
            running.SetValue(null, oldRunning);
            local.SetValue(null, oldLocal);
            UnityEngine.Object.DestroyImmediate(root);
        }

        void Patch(Type type, string method, string prefix, params Type[] args) =>
            patches.Patch(AccessTools.Method(type, method, args), prefix: new HarmonyMethod(typeof(ItemTickRegression), prefix));
        void Rules(int tier) =>
            active.SetValue(null, Activator.CreateInstance(mod.GetType("dda.DifficultySnapshot"), tier, 0, true, true));
        GameObject Child(string name)
        {
            var child = new GameObject(name);
            child.transform.SetParent(root.transform, false);
            return child;
        }
        void Assert(bool pass, string reason)
        {
            if (!pass) throw new InvalidOperationException("Item/tick: " + reason);
            checks++;
        }
    }

    private static void Set(object target, string name, object value) => AccessTools.Field(target.GetType(), name).SetValue(target, value);
    private static object Get(object target, string name) => AccessTools.Field(target.GetType(), name).GetValue(target);

    private static bool FindScout(int __0, ref PhotonView __result)
    {
        if (__0 != ScoutId) return true;
        __result = availableScout;
        return false;
    }

    private static bool DestroyTick(GameObject __0)
    {
        if (__0 != bug) return true;
        destroys++;
        return false;
    }

    private static bool SkipAffliction(object __instance) => !ReferenceEquals(__instance, afflictions);
    private static bool CaptureStatus(object __instance, float __1)
    {
        if (!ReferenceEquals(__instance, afflictions)) return true;
        poison += __1;
        return false;
    }

    // Run both frames of the fixture's native ConsumeDelayed without activating a real item.
    private static bool ConsumeLocally(MonoBehaviour __instance, IEnumerator __0)
    {
        if (__instance != item) return true;
        if (!__0.MoveNext() || __0.MoveNext()) throw new InvalidOperationException("Unexpected ConsumeDelayed steps");
        return false;
    }

    private static bool DeliverLocally(PhotonView __instance, string __0)
    {
        if (__instance != itemView) return true;
        if (__0 == "ReduceUsesRPC") reduce();
        else if (__0 == "Consume") consumeRequests++;
        else throw new InvalidOperationException("Unexpected item RPC " + __0);
        return false;
    }
}
