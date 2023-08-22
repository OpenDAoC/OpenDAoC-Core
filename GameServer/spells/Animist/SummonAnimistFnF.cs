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
 */

using System;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS.Effects;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Language;

namespace DOL.GS.Spells
{
    /// <summary>
    /// Summon a fnf animist pet.
    /// </summary>
    [SpellHandler("SummonAnimistFnF")]
    public class SummonAnimistFnF : SummonAnimistPet
    {
        public bool ReplaceOldTurret { get; private set; } = false;

        public SummonAnimistFnF(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line)
        {
        }

        public override bool CheckBeginCast(GameLiving selectedTarget)
        {
            if (Caster.GroundTarget == null)
            {
                if (Caster is GamePlayer)
                    MessageToCaster(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "SummonAnimistPet.CheckBeginCast.GroundTargetNull"), eChatType.CT_SpellResisted);
                return false;
            }

            if (!Caster.GroundTargetInView)
            {
                if (Caster is GamePlayer)
                    MessageToCaster(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "SummonAnimistPet.CheckBeginCast.GroundTargetNotInView"), eChatType.CT_SpellResisted);
                return false;
            }

            if (!Caster.IsWithinRadius(Caster.GroundTarget, CalculateSpellRange()))
            {
                if (Caster is GamePlayer)
                    MessageToCaster(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "SummonAnimistPet.CheckBeginCast.GroundTargetNotInSpellRange"), eChatType.CT_SpellResisted);
                return false;
            }

            if (Caster.ControlledBrain is {IsMainPet: true} && Caster.ControlledBrain.WalkState != eWalkState.Stay)
            {
                MessageToCaster("Your main pet has awakened and you cannot focus on controlling lesser turrets at this time.", eChatType.CT_SpellResisted);
                return false;
            }

            int nCount = 0;

            Region rgn = WorldMgr.GetRegion(Caster.CurrentRegion.ID);
            Zone zone = rgn.GetZone(Caster.GroundTarget.X, Caster.GroundTarget.Y);

            if (rgn == null || zone == null)
            {
                if (Caster is GamePlayer)
                    MessageToCaster(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "SummonAnimistFnF.CheckBeginCast.NoGroundTarget"), eChatType.CT_SpellResisted);
                return false;
            }

            //Limit the height of FnF Shrooms if in a keep area
            foreach (AbstractArea area in rgn.GetAreasOfSpot(Caster.GroundTarget))
            {
                if (area is KeepArea)
                {
                    if (Caster.GroundTarget.Z - Caster.Z > 200)
                    {
                        if (Caster is GamePlayer)
                            MessageToCaster("Cannot summon a turret this high near a keep!", eChatType.CT_SpellResisted);
                        return false;
                    }
                }
            }

            var npcCache = Caster.CurrentRegion.GetNPCsInRadius(Caster.GroundTarget, (ushort) Properties.TURRET_AREA_CAP_RADIUS, true);

            foreach (GameNPC npc in npcCache)
            {
                if (npc.Brain is TurretFNFBrain)
                    nCount++;
            }

            if (nCount >= Properties.TURRET_AREA_CAP_COUNT)
            {
                if (Caster is GamePlayer)
                    MessageToCaster(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "SummonAnimistFnF.CheckBeginCast.TurretAreaCap"), eChatType.CT_SpellResisted);
                return false;
            }

            if (zone.IsRvR && npcCache.Count(s => s.Brain is TurretFNFBrain fnfBrain && fnfBrain.GroupType == Spell.Group) >= Properties.TURRET_TYPE_CAP)
            {
                if (Caster is GamePlayer {ReplaceTurret: true})
                {
                    if (Caster is GamePlayer)
                        MessageToCaster("You have too many turrets of this type in the area already. The oldest turret will be replaced.", eChatType.CT_SpellResisted);

                    ReplaceOldTurret = true;
                }
                else
                {
                    if (Caster is GamePlayer)
                        MessageToCaster("You have too many turrets of this type in the area already!", eChatType.CT_SpellResisted);
                    return false;
                }
            }

            if (npcCache.Count(turret => turret is TurretPet turrPet && turrPet.Owner == Caster) >= Properties.TURRET_PLAYER_CAP_COUNT)
            {
                if (Caster is GamePlayer {ReplaceTurret: true})
                {
                    if (Caster is GamePlayer)
                        MessageToCaster("You have too many turrets already. The oldest turret will be replaced.", eChatType.CT_SpellResisted);
                    ReplaceOldTurret = true;
                }
                else
                {
                    if (Caster is GamePlayer)
                        MessageToCaster("You have too many turrets already!", eChatType.CT_SpellResisted);
                    return false;
                }
            }

            return base.CheckBeginCast(selectedTarget);
        }

        public override void FinishSpellCast(GameLiving target)
        {
            if (Caster.GroundTarget == null)
            {
                if (Caster is GamePlayer)
                    MessageToCaster(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "SummonAnimistPet.CheckBeginCast.GroundTargetNull"), eChatType.CT_SpellResisted);
                return;
            }

            if (!Caster.GroundTargetInView)
            {
                if (Caster is GamePlayer)
                    MessageToCaster(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "SummonAnimistPet.CheckBeginCast.GroundTargetNotInView"), eChatType.CT_SpellResisted);
                return;
            }

            if (!Caster.GroundTargetInView)
            {
                if (Caster is GamePlayer)
                    MessageToCaster(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "SummonAnimistPet.CheckBeginCast.GroundTargetNotInView"), eChatType.CT_SpellResisted);
                return;
            }

            if (!Caster.IsWithinRadius(Caster.GroundTarget, CalculateSpellRange()))
            {
                if (Caster is GamePlayer)
                    MessageToCaster(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "SummonAnimistPet.CheckBeginCast.GroundTargetNotInSpellRange"), eChatType.CT_SpellResisted);
                return;
            }

            base.FinishSpellCast(target);
        }

        public override void ApplyEffectOnTarget(GameLiving target, double effectiveness)
        {
            base.ApplyEffectOnTarget(target, effectiveness);

            if (Spell.SubSpellID > 0 && m_pet.Spells != null && SkillBase.GetSpellByID(Spell.SubSpellID) != null)
            {
                m_pet.Spells.Add(SkillBase.GetSpellByID(Spell.SubSpellID));
            }

            if (m_pet.Spells.Count > 0)
            {
                //[Ganrod] Nidel: Set only one spell.
                (m_pet as TurretPet).TurretSpell = m_pet.Spells[0] as Spell;
            }

            (m_pet.Brain as TurretBrain).IsMainPet = false;
            if (m_pet.Brain is TurretFNFBrain fnfBrain) fnfBrain.GroupType = Spell.Group;
            (m_pet.Brain as TurretBrain).Think();

            if (ReplaceOldTurret && Caster is GamePlayer {ReplaceTurret: true})
            {
                ReplaceOldTurret = false;
                
                TurretPet oldestTurret = null;
                long oldestTurretExpireTime = long.MaxValue;

                foreach (var npcInRadius in Caster.GetNPCsInRadius(10000))
                {
                    if (npcInRadius is not TurretPet turretPet || turretPet.Owner != Caster)
                        continue;

                    var petEffect = turretPet.effectListComponent.GetAllEffects().FirstOrDefault(x => x is PetECSGameEffect);

                    if (petEffect == null)
                        continue;

                    if (petEffect.ExpireTick < oldestTurretExpireTime)
                    {
                        oldestTurret = turretPet;
                        oldestTurretExpireTime = petEffect.ExpireTick;
                    }
                }
                
                oldestTurret?.Die(Caster);
            }
            else
                Caster.UpdatePetCount(true);
        }

        protected override void SetBrainToOwner(IControlledBrain brain)
        {
        }

        /// <summary>
        /// [Ganrod] Nidel: Can remove TurretFNF
        /// </summary>
        /// <param name="e"></param>
        /// <param name="sender"></param>
        /// <param name="arguments"></param>
        protected override void OnNpcReleaseCommand(DOLEvent e, object sender, EventArgs arguments)
        {
            m_pet = sender as GameSummonedPet;
            if (m_pet == null)
                return;

            if ((m_pet.Brain as TurretFNFBrain) == null)
                return;

            if (Caster.ControlledBrain == null)
            {
                ((GamePlayer) Caster).Out.SendPetWindow(null, ePetWindowAction.Close, 0, 0);
            }

            GameEventMgr.RemoveHandler(m_pet, GameLivingEvent.PetReleased, OnNpcReleaseCommand);

            //GameSpellEffect effect = FindEffectOnTarget(m_pet, this);
            //if (effect != null)
            //	effect.Cancel(false);
            if (m_pet.effectListComponent.Effects.TryGetValue(eEffect.Pet, out var petEffect))
                EffectService.RequestImmediateCancelEffect(petEffect.FirstOrDefault());
        }

        /// <summary>
        /// When an applied effect expires.
        /// Duration spells only.
        /// </summary>
        /// <param name="effect">The expired effect</param>
        /// <param name="noMessages">true, when no messages should be sent to player and surrounding</param>
        /// <returns>immunity duration in milliseconds</returns>
        public override int OnEffectExpires(GameSpellEffect effect, bool noMessages)
        {
            Caster.UpdatePetCount(false);
            return base.OnEffectExpires(effect, noMessages);
        }

        protected override IControlledBrain GetPetBrain(GameLiving owner)
        {
            return new TurretFNFBrain(owner);
        }

        /// <summary>
        /// Do not trigger SubSpells
        /// </summary>
        /// <param name="target"></param>
        public override void CastSubSpells(GameLiving target)
        {
        }

        protected override void GetPetLocation(out int x, out int y, out int z, out ushort heading, out Region region)
        {
            x = Caster.GroundTarget.X;
            y = Caster.GroundTarget.Y;
            z = Caster.GroundTarget.Z;
            heading = Caster.Heading;
            region = Caster.CurrentRegion;
        }
    }
}