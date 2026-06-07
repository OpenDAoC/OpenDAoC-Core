using System;
using System.Linq;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS.Commands
{
    [CmdAttribute("&castsequence", ePrivLevel.Player,
        "Manage spell doublebinds.",
        "/castsequence set # - Bind the next two spells you cast to a slot.",
        "/castsequence # - Fire a doublebind.",
        "/castsequence list - Show all doublebinds.",
        "/castsequence clear # - Clear a slot.",
        "/castsequence finish - Cancel binding.",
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
                case "set":
                {
                    if (args.Length < 3 || !int.TryParse(args[2], out int bindingTarget) || bindingTarget < 1 || bindingTarget > 17)
                    {
                        DisplaySyntax(client);
                        return;
                    }

                    client.Player.castingComponent.CastSequences[bindingTarget] = new DoublebindEntry();
                    client.Player.castingComponent.AwaitingSequenceInput = true;
                    client.Player.castingComponent.SequenceBindingNumber = bindingTarget;
                    client.Out.SendUpdatePlayerSkills(true);

                    client.Out.SendMessage($"Binding slot {bindingTarget}. Cast the next two spells to bind them. Type '/castsequence finish' to finish early.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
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
                        client.Out.SendMessage($"Doublebind {bindingTarget} has been cleared.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    }
                    else
                        client.Out.SendMessage($"You did not have a doublebind at {bindingTarget}.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    break;
                }
                case "list":
                {
                    if (!client.Player.castingComponent.CastSequences.Any())
                    {
                        client.Out.SendMessage("You have no doublebinds.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        break;
                    }

                    foreach (var binding in client.Player.castingComponent.CastSequences)
                    {
                        if (binding.Value != null)
                        {
                            string spell1Name = binding.Value.Spell1?.Name ?? "(empty)";
                            string spell2Name = binding.Value.Spell2?.Name ?? "(empty)";
                            client.Out.SendMessage($"Binding {binding.Key}: {spell1Name}, {spell2Name}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    break;
                }
                case "finish":
                {
                    client.Player.castingComponent.CancelSequenceBinding();
                    break;
                }
                default:
                {
                    try
                    {
                        int sequenceNumber = Convert.ToInt32(args[1]);
                        if (IsSpammingCommand(client.Player, $"castsequence{sequenceNumber}", 200))
                            return;

                        if (client.Player.castingComponent.IsCasting)
                        {
                            var currentHandler = client.Player.castingComponent.SpellHandler;
                            if (currentHandler?.Spell.IsFocus == true && currentHandler.CastState is eCastState.Focusing)
                            {
                                // Allow doublebinds to interrupt focus spells
                            }
                            else
                            {
                                client.Out.SendMessage("You cannot use doublebinds while casting.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                                return;
                            }
                        }

                        if (!client.Player.castingComponent.CastSequences.ContainsKey(sequenceNumber))
                        {
                            client.Out.SendMessage("No doublebind is bound to that number.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        client.Player.castingComponent.CastDoublebind(sequenceNumber);
                    }
                    catch (Exception)
                    {
                        DisplaySyntax(client);
                    }

                    return;
                }
            }
        }
    }
}
