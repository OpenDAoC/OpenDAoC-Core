using System;
using System.Collections;
using System.Collections.Generic;

namespace DOL.GS
{
    // A spawn point for a nearby anchor, not an additional resource allocation.
    public class KeepReforgeResourceAnchorStatic : GameNPC
    {
        public override bool Interact(GamePlayer player)
        {
            if (player?.Client?.Account?.PrivLevel >= (uint)ePrivLevel.GM)
                SayTo(player, $"Keep reforge resources from anchors within {KeepReforgeResourceAnchor.ResourceSpawnRadius} units can spawn at this exact position. Whisper [test] to preview this realm's resource for 5 seconds.");

            return base.Interact(player);
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (source is not GamePlayer player
                || !(player.Client?.Account?.PrivLevel >= (uint)ePrivLevel.GM)
                || !base.WhisperReceive(source, text))
                return false;

            if (!string.Equals(text?.Trim(), "test", StringComparison.OrdinalIgnoreCase))
                return false;

            eRealm resourceRealm = BTUtils.GetRealmFromRegionId(CurrentRegionID);
            if (resourceRealm is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia))
                resourceRealm = CurrentZone?.Realm ?? eRealm.None;

            if (resourceRealm is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia))
            {
                SayTo(player, "This location has no resource realm to preview.");
                return true;
            }

            ResourceGatheringNode resource = new();
            resource.MarkAsKeepReforgeSupplyNode(resourceRealm);

            // Use the real resource appearance without persistence, gathering, or reconciliation.
            GameStaticItem preview = new()
            {
                Name = resource.Name,
                Model = resource.Model,
                X = X,
                Y = Y,
                Z = Z,
                Heading = Heading,
                CurrentRegionID = CurrentRegionID,
                Realm = eRealm.None,
                LoadedFromScript = true
            };

            if (!preview.AddToWorld())
            {
                SayTo(player, "The resource preview could not be spawned here.");
                return true;
            }

            new ECSGameTimer(this, _ =>
            {
                preview.Delete();
                return 0;
            }, 5000);
            SayTo(player, $"Spawned a preview of {resource.Name}. It will disappear in 5 seconds.");
            return true;
        }

        public override IList GetExamineMessages(GamePlayer player)
        {
            List<string> messages = [];
            if (player?.Client?.Account?.PrivLevel >= (uint)ePrivLevel.GM)
                messages.Add("Keep reforge static resource spawn point.");

            return messages;
        }

        public override bool IsVisibleTo(GameObject checkObject)
        {
            return checkObject is GamePlayer player
                && player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM;
        }
    }
}
