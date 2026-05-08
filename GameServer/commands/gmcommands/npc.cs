/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 *
 */

using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Styles;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&npc",
		ePrivLevel.GM,
		"Various npc commands",
		"/npc say <text>",
		"/npc yell <text>",
		"/npc action <text>",
		"/npc emote <emote>",
		"/npc face <name>",
		"/npc follow <name>",
		"/npc stopfollow",
		"/npc walkto <name> [speed]",
		"/npc target <name>",
		"/npc weapon <slot>",
		"/npc cast <spellLine> <spellID>",
		"/npc spell search <type or name> [max]",
		"/npc spell add <spellID>",
		"/npc style search <spec, weapon type, or name> [max]",
		"/npc style add <styleID> [classID]")]

	public class NPCCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (args.Length == 1)
			{
				DisplaySyntax(client);
				return;
			}

			if (!(client.Player.TargetObject is GameNPC))
			{
				client.Out.SendMessage("You must target an NPC.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			GameNPC npc = client.Player.TargetObject as GameNPC;

			switch (args[1].ToLower())
			{
				case "say":
					{
						if (args.Length < 3)
						{
							client.Player.Out.SendMessage("Usage: /npc say <message>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return;
						}
						string message = string.Join(" ", args, 2, args.Length - 2);
						npc.Say(message);
						break;
					}
				case "yell":
					{
						if (args.Length < 3)
						{
							client.Player.Out.SendMessage("Usage: /npc yell <message>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return;
						}
						string message = string.Join(" ", args, 2, args.Length - 2);
						npc.Yell(message);
						break;
					}
				case "action":
					{
						if (args.Length < 3)
						{
							client.Player.Out.SendMessage("Usage: /npc action <action message>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return;
						}
						string action = string.Join(" ", args, 2, args.Length - 2);
						action = "<" + npc.Name + " " + action + " >";
						foreach (GamePlayer player in npc.GetPlayersInRadius(WorldMgr.SAY_DISTANCE))
						{
							player.Out.SendMessage(action, eChatType.CT_Emote, eChatLoc.CL_ChatWindow);
						}
						break;
					}
				case "emote":
					{
						if (args.Length != 3)
						{
							client.Player.Out.SendMessage("Usage: /npc emote <emote>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return;
						}

						eEmote emoteID;
						switch (args[2].ToLower())
						{
							case "angry": emoteID = eEmote.Angry; break;
							case "bang": emoteID = eEmote.BangOnShield; break;
							case "beckon": emoteID = eEmote.Beckon; break;
							case "beg": emoteID = eEmote.Beg; break;
							case "bindalb": emoteID = eEmote.BindAlb; break;
							case "bindhib": emoteID = eEmote.BindHib; break;
							case "bindmid": emoteID = eEmote.BindMid; break;
							case "blush": emoteID = eEmote.Blush; break;
							case "bow": emoteID = eEmote.Bow; break;
							case "charge": emoteID = eEmote.LetsGo; break;
							case "cheer": emoteID = eEmote.Cheer; break;
							case "clap": emoteID = eEmote.Clap; break;
							case "confuse": emoteID = eEmote.Confused; break;
							case "cry": emoteID = eEmote.Cry; break;
							case "curtsey": emoteID = eEmote.Curtsey; break;
							case "dance": emoteID = eEmote.Dance; break;
							case "dismiss": emoteID = eEmote.Dismiss; break;
							case "distract": emoteID = eEmote.Distract; break;
							case "drink": emoteID = eEmote.Drink; break;
							case "flex": emoteID = eEmote.Flex; break;
							case "horsecourbette": emoteID = eEmote.Horse_Courbette; break;
							case "horsegraze": emoteID = eEmote.Horse_Graze; break;
							case "horsenod": emoteID = eEmote.Horse_Nod; break;
							case "horserear": emoteID = eEmote.Horse_rear; break;
							case "horsestartle": emoteID = eEmote.Horse_Startle; break;
							case "horsewhistle": emoteID = eEmote.Horse_whistle; break;
							case "hug": emoteID = eEmote.Hug; break;
							case "induct": emoteID = eEmote.Induct; break;
							case "knock": emoteID = eEmote.Knock; break;
							case "kiss": emoteID = eEmote.BlowKiss; break;
							case "laugh": emoteID = eEmote.Laugh; break;
							case "levelup": emoteID = eEmote.LvlUp; break;
							case "meditate": emoteID = eEmote.Meditate; break;
							case "mememe": emoteID = eEmote.Mememe; break;
							case "berzerkerfrenzy": emoteID = eEmote.MidgardFrenzy; break;
							case "military": emoteID = eEmote.Military; break;
							case "no": emoteID = eEmote.No; break;
							case "listen": emoteID = eEmote.PlayerListen; break;
							case "pickup": emoteID = eEmote.PlayerPickup; break;
							case "prepare": emoteID = eEmote.PlayerPrepare; break;
							case "point": emoteID = eEmote.Point; break;
							case "ponder": emoteID = eEmote.Ponder; break;
							case "pray": emoteID = eEmote.Pray; break;
							case "present": emoteID = eEmote.Present; break;
							case "raise": emoteID = eEmote.Raise; break;
							case "riderhalt": emoteID = eEmote.Rider_Halt; break;
							case "riderlook": emoteID = eEmote.Rider_LookFar; break;
							case "riderstench": emoteID = eEmote.Rider_Stench; break;
							case "riderpet": emoteID = eEmote.Rider_pet; break;
							case "ridertrick": emoteID = eEmote.Rider_Trick; break;
							case "roar": emoteID = eEmote.Roar; break;
							case "rofl": emoteID = eEmote.Rofl; break;
							case "rude": emoteID = eEmote.Rude; break;
							case "salute": emoteID = eEmote.Salute; break;
							case "shrug": emoteID = eEmote.Shrug; break;
							case "slap": emoteID = eEmote.Slap; break;
							case "slit": emoteID = eEmote.Slit; break;
							case "smile": emoteID = eEmote.Smile; break;
							case "boom": emoteID = eEmote.SpellGoBoom; break;
							case "herofrenzy": emoteID = eEmote.StagFrenzy; break;
							case "stagger": emoteID = eEmote.Stagger; break;
							case "surrender": emoteID = eEmote.Surrender; break;
							case "taunt": emoteID = eEmote.Taunt; break;
							case "throwdirt": emoteID = eEmote.ThrowDirt; break;
							case "victory": emoteID = eEmote.Victory; break;
							case "wave": emoteID = eEmote.Wave; break;
							case "worship": emoteID = eEmote.Worship; break;
							case "yawn": emoteID = eEmote.Yawn; break;
							case "yes": emoteID = eEmote.Yes; break;
							default: return;
						}

						npc.Emote(emoteID);
						break;
					}
				case "walkto":
					{
						if (args.Length < 3 || args.Length > 4)
						{
							client.Out.SendMessage("Usage: /npc walkto <targetname> [speed]", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return;
						}

						short speed = 200;
						if (args.Length == 4)
						{
							speed = Convert.ToInt16(args[3]);
						}

						int X = 0;
						int Y = 0;
						int Z = 0;
						switch (args[2].ToLower())
						{
							case "me":
								{
									X = client.Player.X;
									Y = client.Player.Y;
									Z = client.Player.Z;
									break;
								}

							default:
								{
									//Check for players by name in visibility distance
									foreach (GamePlayer targetplayer in npc.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
									{
										if (targetplayer.Name.ToLower() == args[2].ToLower())
										{
											X = targetplayer.X;
											Y = targetplayer.Y;
											Z = targetplayer.Z;
											break;
										}
									}
									//Check for NPCs by name in visibility distance
									foreach (GameNPC target in npc.GetNPCsInRadius(WorldMgr.VISIBILITY_DISTANCE))
									{
										if (target.Name.ToLower() == args[2].ToLower())
										{
											X = target.X;
											Y = target.Y;
											Z = target.Z;
											break;
										}
									}
									break;
								}
						}

						if (X == 0 && Y == 0 && Z == 0)
						{
							client.Out.SendMessage("Can't find name " + args[2].ToLower() + " near your target.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return;
						}

						npc.WalkTo(new Point3D(X, Y, Z), speed);
						client.Out.SendMessage("Your target is walking to your location!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
						break;
					}
				case "face":
					{
						if (args.Length != 3)
						{
							client.Player.Out.SendMessage("Usage: /npc face <targetname>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return;
						}

						GameLiving target = null;
						switch (args[2].ToLower())
						{
							case "me":
								{
									target = client.Player;
									break;
								}

							default:
								{
									//Check for players by name in visibility distance
									foreach (GamePlayer targetplayer in npc.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
									{
										if (targetplayer.Name.ToLower() == args[2].ToLower())
										{
											target = targetplayer;
											break;
										}
									}
									//Check for NPCs by name in visibility distance
									foreach (GameNPC targetNpc in npc.GetNPCsInRadius(WorldMgr.VISIBILITY_DISTANCE))
									{
										if (targetNpc.Name.ToLower() == args[2].ToLower())
										{
											target = targetNpc;
											break;
										}
									}
									break;
								}
						}

						if (target == null)
						{
							client.Out.SendMessage("Can't find name " + args[2].ToLower() + " near your target.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return;
						}

						npc.TurnTo(target);
						break;
					}
				case "follow":
					{
						if (args.Length != 3)
						{
							client.Player.Out.SendMessage("Usage: /npc follow <targetname>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return;
						}

						GameLiving target = null;
						switch (args[2].ToLower())
						{
							case "me":
								{
									target = client.Player;
									break;
								}

							default:
								{
									//Check for players by name in visibility distance
									foreach (GamePlayer targetplayer in npc.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
									{
										if (targetplayer.Name.ToLower() == args[2].ToLower())
										{
											target = targetplayer;
											break;
										}
									}
									//Check for NPCs by name in visibility distance
									foreach (GameNPC targetNpc in npc.GetNPCsInRadius(WorldMgr.VISIBILITY_DISTANCE))
									{
										if (targetNpc.Name.ToLower() == args[2].ToLower())
										{
											target = targetNpc;
											break;
										}
									}
									break;
								}
						}

						if (target == null)
						{
							client.Out.SendMessage("Can't find name " + args[2].ToLower() + " near your target.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return;
						}

						npc.Follow(target, 128, short.MaxValue);
						break;
					}
				case "stopfollow":
					{
						if (args.Length != 2)
						{
							client.Player.Out.SendMessage("Usage: /npc stopfollow", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return;
						}

						npc.StopFollowing();
						break;
					}
				case "target":
					{
						if (args.Length != 3)
						{
							client.Player.Out.SendMessage("Usage: /npc target <targetName>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return;
						}

						GameLiving target = null;
						switch (args[2].ToLower())
						{
							case "self":
								{
									target = npc;
								}
								break;

							case "me":
								{
									target = client.Player;
								}
								break;

							default:
								{
									//Check for players by name in visibility distance
									foreach (GamePlayer targetplayer in npc.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
									{
										if (targetplayer.Name.ToLower() == args[2].ToLower())
										{
											target = targetplayer;
											break;
										}
									}
									//Check for NPCs by name in visibility distance
									foreach (GameNPC targetNpc in npc.GetNPCsInRadius(WorldMgr.VISIBILITY_DISTANCE))
									{
										if (targetNpc.Name.ToLower() == args[2].ToLower())
										{
											target = targetNpc;
											break;
										}
									}
									break;
								}
						}

						if (target == null)
						{
							client.Out.SendMessage("Can't find name " + args[2].ToLower() + " near your target.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return;
						}

						npc.TargetObject = target;
						client.Out.SendMessage(npc.Name + " now target " + target.Name + ".", eChatType.CT_System, eChatLoc.CL_SystemWindow);
						break;
					}


				case "cast":
					{
						if (args.Length != 4)
						{
							client.Player.Out.SendMessage("Usage: /npc cast <spellLine> <spellID>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							client.Player.Out.SendMessage("(Be sure the npc target something to be able to cast)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return;
						}

						SpellLine line = SkillBase.GetSpellLine(args[2]);
						List<Spell> spells = SkillBase.GetSpellList(line.KeyName);
						if (spells.Count <= 0)
						{
							client.Out.SendMessage("No spells found in line " + args[2] + "!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return;
						}

						if (spells != null)
						{
							foreach (Spell spl in spells)
							{
								if (spl.ID == Convert.ToInt32(args[3]))
								{
									npc.CastSpell(spl, line);
									return;
								}
							}
						}

						client.Out.SendMessage("Spell with id " + Convert.ToInt16(args[3]) + " not found in db!", eChatType.CT_System, eChatLoc.CL_SystemWindow);

						break;
					}
				case "weapon":
					{
						if (args.Length != 3)
						{
							client.Player.Out.SendMessage("Usage: /npc weapon <activeWeaponSlot>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return;
						}

						if (Convert.ToInt16(args[2]) < 0 || Convert.ToInt16(args[2]) > 2)
						{
							client.Player.Out.SendMessage("The activeWeaponSlot must be between 0 and 2.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return;
						}

						eActiveWeaponSlot slot = (eActiveWeaponSlot)Convert.ToInt16(args[2]);
						npc.SwitchWeapon(slot);
						client.Player.Out.SendMessage(npc.Name + " will now use its " + Enum.GetName(typeof(eActiveWeaponSlot), slot) + " weapon to attack.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

						break;
					}
				case "spell":
					{
						HandleTemplateSpellCommand(client, npc, args);
						break;
					}
				case "style":
					{
						HandleTemplateStyleCommand(client, npc, args);
						break;
					}
				default:
					{
						client.Out.SendMessage("Type /npc for command overview.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					}
					break;
			}
		}

		private void HandleTemplateSpellCommand(GameClient client, GameNPC npc, string[] args)
		{
			if (args.Length < 3)
			{
				client.Out.SendMessage("Usage: /npc spell <search|add> ...", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			switch (args[2].ToLower())
			{
				case "search":
				{
					if (args.Length < 4)
					{
						client.Out.SendMessage("Usage: /npc spell search <type or name> [max]", eChatType.CT_System, eChatLoc.CL_SystemWindow);
						return;
					}

					string query = string.Join(" ", args, 3, GetSearchTermLength(args, 3));
					int max = GetMaxResults(args, 10);
					string loweredQuery = query.ToLower();
					IEnumerable<DbSpell> matches = GameServer.Database.SelectAllObjects<DbSpell>()
						.Where(spell => Contains(spell.Type, loweredQuery) || Contains(spell.Name, loweredQuery))
						.OrderBy(spell => spell.Type)
						.ThenBy(spell => spell.Name)
						.ThenBy(spell => spell.SpellID)
						.Take(max);

					List<string> lines = matches
						.Select(spell => $"{spell.SpellID}: {spell.Name} ({spell.Type}) damage={spell.Damage} value={spell.Value} target={spell.Target}")
						.ToList();

					if (lines.Count == 0)
						lines.Add($"No spells found for '{query}'.");

					client.Out.SendCustomTextWindow("NPC Spell Search", lines);
					return;
				}
				case "add":
				{
					if (args.Length != 4 || !int.TryParse(args[3], out int spellId))
					{
						client.Out.SendMessage("Usage: /npc spell add <spellID>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
						return;
					}

					Spell spell = SkillBase.GetSpellByID(spellId);
					if (spell == null)
					{
						client.Out.SendMessage($"Spell {spellId} was not found in SkillBase.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
						return;
					}

					if (!TryGetTemplateRow(client, npc, out DbNpcTemplate template))
						return;

					if (!AppendTemplateToken(ref template, template.Spells, spellId.ToString(), value => template.Spells = value, "spell", client))
						return;

					npc.NPCTemplate.Spells.Add(spell);
					npc.Spells = npc.NPCTemplate.Spells;
					SaveTemplateAndRefreshNpc(client, npc, template);
					client.Out.SendMessage($"Added spell {spell.ID}: {spell.Name} to NPC template {template.TemplateId}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
				}
				default:
					client.Out.SendMessage("Usage: /npc spell <search|add> ...", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
			}
		}

		private void HandleTemplateStyleCommand(GameClient client, GameNPC npc, string[] args)
		{
			if (args.Length < 3)
			{
				client.Out.SendMessage("Usage: /npc style <search|add> ...", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			switch (args[2].ToLower())
			{
				case "search":
				{
					if (args.Length < 4)
					{
						client.Out.SendMessage("Usage: /npc style search <spec, weapon type, or name> [max]", eChatType.CT_System, eChatLoc.CL_SystemWindow);
						return;
					}

					string query = string.Join(" ", args, 3, GetSearchTermLength(args, 3));
					int max = GetMaxResults(args, 10);
					string loweredQuery = query.ToLower();
					IEnumerable<DbStyle> matches = GameServer.Database.SelectAllObjects<DbStyle>()
						.Where(style => Contains(style.SpecKeyName, loweredQuery)
							|| Contains(style.Name, loweredQuery)
							|| Contains(((eObjectType)style.WeaponTypeRequirement).ToString(), loweredQuery)
							|| style.WeaponTypeRequirement.ToString() == query)
						.OrderBy(style => style.SpecKeyName)
						.ThenBy(style => style.SpecLevelRequirement)
						.ThenBy(style => style.Name)
						.Take(max);

					List<string> lines = matches
						.Select(style => $"{style.ID}|{style.ClassId}: {style.Name} ({style.SpecKeyName}) level={style.SpecLevelRequirement} weapon={(eObjectType)style.WeaponTypeRequirement}")
						.ToList();

					if (lines.Count == 0)
						lines.Add($"No styles found for '{query}'.");

					client.Out.SendCustomTextWindow("NPC Style Search", lines);
					return;
				}
				case "add":
				{
					if (args.Length < 4 || !int.TryParse(args[3], out int styleId))
					{
						client.Out.SendMessage("Usage: /npc style add <styleID> [classID]", eChatType.CT_System, eChatLoc.CL_SystemWindow);
						return;
					}

					int classId = 0;
					if (args.Length > 4 && !int.TryParse(args[4], out classId))
					{
						client.Out.SendMessage("Usage: /npc style add <styleID> [classID]", eChatType.CT_System, eChatLoc.CL_SystemWindow);
						return;
					}

					Style style = SkillBase.GetStyleByID(styleId, classId);
					if (style == null)
					{
						client.Out.SendMessage($"Style {styleId}|{classId} was not found in SkillBase. Use /npc style search first; some styles require a classID.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
						return;
					}

					if (!TryGetTemplateRow(client, npc, out DbNpcTemplate template))
						return;

					string token = $"{style.ID}|{style.ClassID}";
					if (!AppendTemplateToken(ref template, template.Styles, token, value => template.Styles = value, "style", client))
						return;

					npc.NPCTemplate.Styles.Add(style);
					npc.Styles = npc.NPCTemplate.Styles;
					SaveTemplateAndRefreshNpc(client, npc, template);
					client.Out.SendMessage($"Added style {style.ID}|{style.ClassID}: {style.Name} to NPC template {template.TemplateId}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
				}
				default:
					client.Out.SendMessage("Usage: /npc style <search|add> ...", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
			}
		}

		private static bool TryGetTemplateRow(GameClient client, GameNPC npc, out DbNpcTemplate template)
		{
			template = null;

			if (npc.NPCTemplate == null || npc.NPCTemplate.TemplateId <= 0)
			{
				client.Out.SendMessage("The targeted NPC does not have an NPC template.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			template = GameServer.Database.SelectObject<DbNpcTemplate>(DB.Column(nameof(DbNpcTemplate.TemplateId)).IsEqualTo(npc.NPCTemplate.TemplateId));
			if (template == null)
			{
				client.Out.SendMessage($"NPC template {npc.NPCTemplate.TemplateId} was not found in the database.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			return true;
		}

		private static bool AppendTemplateToken(ref DbNpcTemplate template, string currentValue, string token, Action<string> assignValue, string noun, GameClient client)
		{
			List<string> tokens = (currentValue ?? string.Empty)
				.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
				.Select(value => value.Trim())
				.Where(value => value.Length > 0)
				.ToList();

			if (tokens.Any(value => string.Equals(value, token, StringComparison.OrdinalIgnoreCase)))
			{
				client.Out.SendMessage($"This NPC template already has {noun} {token}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			tokens.Add(token);
			assignValue(string.Join(";", tokens));
			return true;
		}

		private static void SaveTemplateAndRefreshNpc(GameClient client, GameNPC npc, DbNpcTemplate template)
		{
			GameServer.Database.SaveObject(template);
			GameServer.Database.UpdateInCache<DbNpcTemplate>(template.ObjectId);
			npc.LoadTemplate(npc.NPCTemplate, true);
			client.Out.SendMessage("The NPC has been refreshed with the updated template.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private static bool Contains(string value, string loweredQuery)
		{
			return !string.IsNullOrEmpty(value) && value.ToLower().Contains(loweredQuery);
		}

		private static int GetSearchTermLength(string[] args, int startIndex)
		{
			if (args.Length > startIndex + 1 && int.TryParse(args[args.Length - 1], out _))
				return args.Length - startIndex - 1;

			return args.Length - startIndex;
		}

		private static int GetMaxResults(string[] args, int defaultValue)
		{
			if (args.Length > 0 && int.TryParse(args[args.Length - 1], out int max))
				return Math.Min(Math.Max(max, 1), 60);

			return defaultValue;
		}
	}
}
