using System;
using System.Collections.Generic;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS.Commands
{
    [CmdAttribute("&castsequence", ePrivLevel.Player, "Modify automatic spell sequences.", "`/castsequence <set | clear> #` where # is an integer above 0")]
    public class CastSequenceCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "backupstyle"))
                return;

            if (!Properties.ALLOW_SPELL_SEQUENCES)
            {
                client.Out.SendMessage("This command is not enabled on this server.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                return;
            }

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            switch (args[1])
            {
                case "set":
                {
                    if(args.Length < 3 || !int.TryParse(args[2], out int bindingTarget) || bindingTarget < 1)
                    {
                        DisplaySyntax(client);
                        return;
                    }
                    client.Player.castingComponent.AwaitingSequenceInput = true;
                    client.Player.castingComponent.SequenceBindingNumber = bindingTarget;
                    
                    client.Player.castingComponent.CastSequences[bindingTarget] = new List<Tuple<Spell, SpellLine>>();

                    client.Out.SendMessage($"The next three spells you cast will be bound as a sequence. To finish binding a sequence early type '/castsequence finish'", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);

                    break;
                }
                case "clear":
                {
                    if(args.Length < 3 || !int.TryParse(args[2], out int bindingTarget) || bindingTarget < 1)
                    {
                        DisplaySyntax(client);
                        return;
                    }
                    if(client.Player.castingComponent.CastSequences.ContainsKey(bindingTarget))
                        client.Player.castingComponent.CastSequences[bindingTarget] = null;
                    
                    client.Out.SendMessage($"Spell binding {bindingTarget} has been cleared.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    break;
                }
                case "finish":
                {
                    client.Player.castingComponent.FinishSequenceBinding();
                    client.Out.SendMessage($"Spell sequence binding has been completed.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    break;
                }
                default:
                {
                    try
                    {
                        int sequenceNumber = Convert.ToInt32(args[1]);
                    
                        if(client.Player.castingComponent.IsCasting)
                        {
                            client.Out.SendMessage("You cannot use spell sequences while casting.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        Console.WriteLine($"Cast sequences: {sequenceNumber} | client: {client.Player.castingComponent.CastSequences.ContainsKey(sequenceNumber)}");
                        foreach (var seq in client.Player.castingComponent.CastSequences)  
                        {
                            Console.WriteLine($"Key: {seq.Key}");
                            foreach (var tuple in seq.Value)
                            {
                                Console.WriteLine($"Spell: {tuple.Item1} | Line: {tuple.Item2}");
                            }
                        }
                        client.Player.castingComponent.CastSequence(sequenceNumber);   
                    }
                    catch (Exception e)
                    {
                        DisplaySyntax(client);
                        Console.WriteLine(e);
                    }
                    
                    return;
                }
            }
        }
    }
}