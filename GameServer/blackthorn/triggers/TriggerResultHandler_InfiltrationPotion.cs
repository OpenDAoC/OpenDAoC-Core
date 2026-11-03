using DOL.GS;
using DOL.GS.PacketHandler;
using System;

namespace DOL.GS
{
    /// <summary>
    /// Handles the infiltration potion effect - changes player model to match the target mob
    /// </summary>
    public class TriggerResultHandler_InfiltrationPotion : TriggerResultHandler
    {
        public override void Handle(BTPlayer player, Trigger trigger, EventArgs args, string data)
        {
            if (player == null)
            {
                return;
            }

            // Data should contain the mob model ID to transform into
            if (string.IsNullOrEmpty(data) || !int.TryParse(data, out int targetModel))
            {
                player.Out.SendMessage("Something went wrong with the infiltration potion!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }
             

            // Change the player's model to the target mob model
            player.Model = (ushort)targetModel;
            
            // Send updates to other players
            foreach (GamePlayer nearbyPlayer in player.GetPlayersInRadius(2000))
            {
                if (nearbyPlayer != player)
                {
                    nearbyPlayer.Out.SendPlayerCreate(player);
                    nearbyPlayer.Out.SendLivingEquipmentUpdate(player);
                }
            }

            // Send confirmation message
            player.Out.SendMessage("The potion takes effect and you feel your form changing! You now appear as one of them.", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("Your disguise will be maintained as long as you avoid drawing attention to yourself.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            
            // Set a flag to indicate the player is disguised
            player.TempProperties.SetProperty("InfiltrationDisguise", targetModel);
            player.TempProperties.SetProperty("InfiltrationStart", DateTime.UtcNow);
        }
    }
}

/// <summary>
/// Handles removing the infiltration disguise
/// </summary>
public class TriggerResultHandler_RemoveInfiltration : TriggerResultHandler
{
    public override void Handle(BTPlayer player, Trigger trigger, EventArgs args, string data)
    {
        if (player == null)
        {
            return;
        }

        // Restore original model if disguised
        if (player.TempProperties.GetProperty<int>("InfiltrationDisguise") > 0)
        {
            int originalModel = player.CreationModel;


            player.Model = (ushort)originalModel;
            
            // Send updates to other players
            foreach (GamePlayer nearbyPlayer in player.GetPlayersInRadius(2000))
            {
                if (nearbyPlayer != player)
                {
                    nearbyPlayer.Out.SendPlayerCreate(player);
                    nearbyPlayer.Out.SendLivingEquipmentUpdate(player);
                }
            }

            // Clear disguise properties
            player.TempProperties.RemoveProperty("InfiltrationDisguise");
            player.TempProperties.RemoveProperty("InfiltrationStart");
            player.TempProperties.RemoveProperty("OriginalModel");

            player.Out.SendMessage("Your disguise fades and you return to your normal appearance.", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
        }
    }
} 