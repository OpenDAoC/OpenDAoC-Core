using DOL.GS.PacketHandler;
using System.Collections;
using System.Collections.Generic;
using DOL.Language;
using DOL.GS.Keeps;
using DOL.GS.ServerRules;
using System;
using System.Diagnostics;
using System.Net.Http;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&charbuilder",
        new string[] { "&char" },
        ePrivLevel.Player,
        "The command redirects you to the charbuilder on the website.", "/charbuilder")]
    public class CharBuilderCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        
        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "charbuilder"))
                return;
            
            const string charBuilderLink = "https://blackthorn-daoc.com/class"; 
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = charBuilderLink,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                client.Out.SendMessage($"Could not open the charbuilder browser. Error: {ex.Message}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }
}
