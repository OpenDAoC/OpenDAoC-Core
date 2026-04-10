using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS.Commands
{
    [CmdAttribute("&castsequence", ePrivLevel.Player,
        "Modify automatic spell sequences.",
        "/castsequence <set | list | clear> # - where # is an integer above 0.",
        "/castsequence # - to cast your sequence.",
        "/castsequence finish - to finish binding a sequence early.",
        "/castsequence upgrade on/off - toggle upgrading the spells in sequences when you train (on by default).",
        "You can shorten these commands to /casts")]
    public class CastSequenceCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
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
                case "upgrade":
                {
                    if (args.Length < 3 || (args[2].ToLower() != "on" && args[2].ToLower() != "off"))
                    {
                        DisplaySyntax(client);
                        return;
                    }

                    bool upgrade = args[2].ToLower() == "on";
                    string value = upgrade ? "On" : "Off";
                    if (upgrade == client.Player.CastSequenceAutoUpgrade)
                    {
                        client.Out.SendMessage($"Your cast sequence upgrade flag is already {value}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        client.Player.CastSequenceAutoUpgrade = upgrade;
                        client.Out.SendMessage($"Your cast sequence upgrade flag now is {value}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    }

                    break;
                }
                case "set":
                {
                    if (args.Length < 3 || !int.TryParse(args[2], out int bindingTarget) || bindingTarget < 1)
                    {
                        DisplaySyntax(client);
                        return;
                    }

                    client.Player.castingComponent.CastSequences[bindingTarget] = new List<Tuple<Skill, Skill>>();
                    client.Player.castingComponent.AwaitingSequenceInput = true;
                    client.Player.castingComponent.SequenceBindingNumber = bindingTarget;
                    client.Out.SendUpdatePlayerSkills(true);

                    client.Out.SendMessage($"The next three spells you cast will be bound as a sequence. To finish binding a sequence early type '/castsequence finish'", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);

                    break;
                }
                case "clear":
                {
                    if (args.Length < 3 || !int.TryParse(args[2], out int bindingTarget) || bindingTarget < 1)
                    {
                        DisplaySyntax(client);
                        return;
                    }

                    if (client.Player.castingComponent.CastSequences.Remove(bindingTarget))
                    {
                        client.Out.SendUpdatePlayerSkills(true);
                        client.Out.SendMessage($"Spell binding {bindingTarget} has been cleared.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    }
                    else
                        client.Out.SendMessage($"You did not have a spell binding at {bindingTarget}.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    break;
                }
                case "list":
                {
                    foreach (var binding in client.Player.castingComponent.CastSequences)
                    {
                        if (binding.Value != null)
                        {
                            string spellNames = string.Join(", ", binding.Value.Select(tuple => tuple.Item1.Name));
                            client.Out.SendMessage($"Binding {binding.Key}: {spellNames}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    break;
                }
                case "finish":
                {
                    client.Player.castingComponent.FinishSequenceBinding();
                    break;
                }
                default:
                {
                    try
                    {
                        int sequenceNumber = Convert.ToInt32(args[1]);
                        if(IsSpammingCommand(client.Player, $"castsequence{sequenceNumber}", 200))
                            return;
                    
                        if(client.Player.castingComponent.IsCasting)
                        {
                            var currentHandler = client.Player.castingComponent.SpellHandler;
                            if (currentHandler?.Spell.IsFocus == true && currentHandler.CastState is eCastState.Focusing)
                            {
                                // Allow cast sequences to interrupt focus spells, just like normal spells do.
                            }
                            else
                            {
                                client.Out.SendMessage("You cannot use spell sequences while casting.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                                return;
                            }
                        }

                        if (!client.Player.castingComponent.CastSequences.ContainsKey(sequenceNumber))
                        {
                            client.Out.SendMessage("No sequence is bound to that number.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        
                        client.Player.castingComponent.CastSequence(sequenceNumber);   
                    }
                    catch (Exception e)
                    {
                        DisplaySyntax(client);
                    }
                    
                    return;
                }
            }
        }
    }
}