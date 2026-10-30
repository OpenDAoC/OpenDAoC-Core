using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS;

public static class TrainingDummyControls
{
    private static readonly Lazy<object[]> ClassChoices = new(BuildClassChoices);
    private static readonly string[] Armors = Enum.GetNames<DummyArmor>();
    private static readonly eDamageType[] DamageTypes = { eDamageType.Crush, eDamageType.Slash, eDamageType.Thrust,
        eDamageType.Body, eDamageType.Cold, eDamageType.Heat, eDamageType.Energy, eDamageType.Matter, eDamageType.Spirit };
    private static readonly eStat[] Stats = { eStat.STR, eStat.CON, eStat.DEX, eStat.QUI, eStat.INT, eStat.PIE, eStat.EMP, eStat.CHR };

    public static object Read(GamePlayer player, string dummyId)
    {
        TrainingDummyPlayer dummy = Resolve(player, dummyId);
        if (dummy == null)
            return new { success = false, error = "Target this training dummy and stay within sight to view its controls." };

        Dictionary<string, int> stats = new();
        foreach (eStat stat in Stats)
            stats[stat.ToString()] = dummy.GetModified((eProperty)stat);
        Dictionary<string, int> resists = new();
        foreach (eDamageType type in DamageTypes)
            resists[type.ToString()] = dummy.GetResist(type);
        bool inRange = dummy.IsWithinRadius(player, dummy.InteractDistance);
        int remaining = dummy.ResetRemainingMs;
        return new {
            success = true,
            dummy = new {
                id = dummy.InternalID, name = dummy.Name, level = dummy.Level,
                classId = ((eCharacterClass)dummy.CharacterClass.ID).ToString(), className = dummy.CharacterClass.Name,
                realm = (int)dummy.Realm, armor = dummy.Armor.ToString(),
                health = dummy.Health, maxHealth = dummy.MaxHealth, mana = dummy.Mana, maxMana = dummy.MaxMana,
                endurance = dummy.Endurance, maxEndurance = dummy.MaxEndurance,
                armorFactor = Math.Round(dummy.GetArmorAF(eArmorSlot.TORSO), 1),
                absorption = Math.Round(dummy.GetArmorAbsorb(eArmorSlot.TORSO) * 100, 1),
                stats, resists, damage = dummy.PracticeDamage, hits = dummy.PracticeHits,
                kills = dummy.PracticeKills, dps = Math.Round(dummy.PracticeDps, 1), resetRemainingMs = remaining,
                canConfigure = inRange && remaining == 0,
                lockReason = !inRange ? "Move closer to change settings." : remaining > 0 ? "Practice in progress. Stop attacking to unlock controls." : "",
            },
            armors = Armors, classes = ClassChoices.Value
        };
    }

    public static object Change(GamePlayer player, TrainingDummyChange request)
    {
        TrainingDummyPlayer dummy = Resolve(player, request?.DummyId);
        if (dummy == null || request == null || string.IsNullOrEmpty(request.DummyId))
            return new { success = false, error = "This dummy is no longer targeted. Right-click it to reconnect the controls." };
        string command = request.Action switch {
            "armor" => "armor " + request.Value,
            "class" => "class " + request.Value,
            "reset" => "reset",
            _ => null
        };
        if (!dummy.TryConfigure(player, command, out string error))
            return new { success = false, error };
        return Read(player, request.DummyId);
    }

    private static TrainingDummyPlayer Resolve(GamePlayer player, string dummyId)
    {
        if (player?.IsAlive != true || player.TargetObject is not TrainingDummyPlayer dummy ||
            dummy.ObjectState != GameObject.eObjectState.Active || !player.IsWithinRadius(dummy, WorldMgr.VISIBILITY_DISTANCE) ||
            (!string.IsNullOrEmpty(dummyId) && !string.Equals(dummy.InternalID, dummyId, StringComparison.Ordinal)))
            return null;
        return dummy;
    }

    private static object[] BuildClassChoices()
    {
        List<object> choices = new();
        foreach (eCharacterClass id in Enum.GetValues<eCharacterClass>())
        {
            if (id == eCharacterClass.Unknown) continue;
            ICharacterClass info = ScriptMgr.FindCharacterClass((int)id);
            if (info?.HasAdvancedFromBaseClass() != true || info.EligibleRaces.Count == 0) continue;
            choices.Add(new { id = id.ToString(), name = info.Name, realm = (int)info.EligibleRaces[0].Realm });
        }
        return choices.ToArray();
    }
}

public sealed class TrainingDummyChange
{
    public string DummyId { get; set; }
    public string Action { get; set; }
    public string Value { get; set; }
}

[APIRoute(APIMethod.GET, "/training-dummy", "View the targeted player training dummy")]
public class GetTrainingDummyControls : InGameRouteHandler
{
    public override async Task HandleRequest(HttpContext c, TaskCompletionSource completion)
    {
        await base.HandleRequest(c, completion);
        if (Player == null) return;
        string id = c.Request.Query["dummyId"];
        TaskCompletionSource<object> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        GameLoopService.Instance.Post(static state => {
            var (player, id, result) = state;
            try { result.SetResult(TrainingDummyControls.Read(player, id)); }
            catch (Exception ex) { result.SetException(ex); }
        }, (Player, id, result));
        await c.Response.WriteAsJsonAsync(await result.Task);
    }
}

[APIRoute(APIMethod.POST, "/training-dummy/configure", "Change the targeted player training dummy")]
public class ConfigureTrainingDummyControls : InGameRouteHandler
{
    public override async Task HandleRequest(HttpContext c, TaskCompletionSource completion)
    {
        await base.HandleRequest(c, completion);
        if (Player == null) return;
        TrainingDummyChange request = await c.Request.ReadFromJsonAsync<TrainingDummyChange>();
        TaskCompletionSource<object> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        GameLoopService.Instance.Post(static state => {
            var (player, request, result) = state;
            try { result.SetResult(TrainingDummyControls.Change(player, request)); }
            catch (Exception ex) { result.SetException(ex); }
        }, (Player, request, result));
        await c.Response.WriteAsJsonAsync(await result.Task);
    }
}
