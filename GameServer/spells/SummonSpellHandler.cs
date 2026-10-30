using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;
using DOL.Logging;
using OpenDAoC.Pathing;

namespace DOL.GS.Spells
{
	/// <summary>
	/// Pet summon spell handler
	///
	/// Spell.LifeDrainReturn is used for pet ID.
	///
	/// Spell.Value is used for hard pet level cap
	/// Spell.Damage is used to set pet level:
	/// less than zero is considered as a percent (0 .. 100+) of target level;
	/// higher than zero is considered as level value.
	/// Resulting value is limited by the Byte field type.
	/// </summary>
	public abstract class SummonSpellHandler : SpellHandler
	{
		private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		public override string ShortDescription => $"Summon a pet to serve the caster, with a maximum level of {Math.Abs(Spell.Damage)}% of the caster's level (up to {Math.Min((int) (GamePlayer.MAX_LEVEL * Math.Abs(Spell.Damage) / 100.0), Spell.Value)}){GetFrequencyAndDurationSuffix()}.";

		protected GameSummonedPet m_pet = null;

		public GameSummonedPet Pet
		{
			get => m_pet;
			protected set => m_pet = value;
		}

		/// <summary>
		/// Is a summon of this pet silent (no message to caster, or ambient texts)?
		/// </summary>
		protected bool m_isSilent = false;

		public SummonSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

		public override ECSGameSpellEffect CreateECSEffect(in ECSGameEffectInitParams initParams)
		{
			return ECSGameEffectFactory.Create(initParams, static (in i) => new PetECSGameEffect(i));
		}

		/// <summary>
		/// called after normal spell cast is completed and effect has to be started
		/// </summary>
		public override void FinishSpellCast(GameLiving target)
		{
			m_caster.Mana -= PowerCost(target);

			base.FinishSpellCast(target);

			if (m_pet == null)
				return;

			if (Spell.Message1 == string.Empty)
			{
				if (m_isSilent == false)
					MessageToCaster(string.Format("The {0} is now under your control.", m_pet.Name), eChatType.CT_Spell);
			}
			else
				MessageToCaster(Spell.Message1, eChatType.CT_Spell);
		}

		#region ApplyEffectOnTarget Gets

		protected virtual void GetPetLocation(out int x, out int y, out int z, out ushort heading, out Region region)
		{
			Point2D point = Caster.GetPointFromHeading(Caster.Heading, 64);
			Zone zone = Caster.CurrentRegion.GetZone(point.X, point.Y);

			// The spot in front of the caster can lie outside every zone (at the edge of the map): the
			// pet appears at the caster's feet instead.
			if (zone == null)
			{
				x = Caster.X;
				y = Caster.Y;
				z = Caster.Z;
			}
			else if (zone.IsPathfindingEnabled)
			{
				EDtPolyFlags[] filters = PathfindingProvider.Instance.DefaultFilters;
				Vector3? closestPoint = PathfindingProvider.Instance.GetClosestPoint(zone, new(point.X, point.Y, Caster.Z), 32f, 32f, 64f, filters);

				if (closestPoint.HasValue && PathfindingProvider.Instance.HasLineOfSight(zone, closestPoint.Value, new(Caster.X, Caster.Y, Caster.Z), filters))
				{
					x = (int) Math.Round(closestPoint.Value.X);
					y = (int) Math.Round(closestPoint.Value.Y);
					z = (int) Math.Round(closestPoint.Value.Z);
				}
				else
				{
					x = Caster.X;
					y = Caster.Y;
					z = Caster.Z;
				}
			}
			else
			{
				x = point.X;
				y = point.Y;
				z = Caster.Z;
			}

			heading = (ushort) ((Caster.Heading + 2048) % 4096);
			region = Caster.CurrentRegion;
		}

		protected virtual GameSummonedPet GetGamePet(INpcTemplate template)
		{
			return Caster.CreateGamePet(template);
		}

		protected virtual IControlledBrain GetPetBrain(GameLiving owner)
		{
			return new ControlledMobBrain(owner);
		}

		protected virtual void SetBrainToOwner(IControlledBrain brain)
		{
			Caster.AddControlledBrain(brain);
		}

		protected virtual void AddHandlers() { }

		#endregion

		public override void ApplyEffectOnTarget(GameLiving target)
		{
			INpcTemplate template = NpcTemplateMgr.GetTemplate(Spell.LifeDrainReturn);

			if (template == null)
			{
				if (log.IsWarnEnabled)
					log.WarnFormat("NPC template {0} not found! Spell: {1}", Spell.LifeDrainReturn, Spell.ToString());
				MessageToCaster("NPC template " + Spell.LifeDrainReturn + " not found!", eChatType.CT_System);
				return;
			}

			IControlledBrain brain = null;

			if (template.ClassType != null && template.ClassType.Length > 0)
			{
				Assembly asm = Assembly.GetExecutingAssembly();
				brain = (IControlledBrain)asm.CreateInstance(template.ClassType, true);

				if (brain == null && log.IsWarnEnabled)
					log.Warn($"ApplyEffectOnTarget(): ClassType {template.ClassType} on NPCTemplateID {template.TemplateId} not found, using default ControlledBrain");
			}

			if (brain == null)
				brain = GetPetBrain(Caster);

			m_pet = GetGamePet(template);
			m_pet.SetOwnBrain(brain as AI.ABrain);

			m_pet.SummonSpellDamage = Spell.Damage;
			m_pet.SummonSpellValue = Spell.Value;

			int x, y, z;
			ushort heading;
			Region region;

			GetPetLocation(out x, out y, out z, out heading, out region);

			m_pet.X = x;
			m_pet.Y = y;
			m_pet.Z = z;
			m_pet.Heading = heading;
			m_pet.CurrentRegion = region;
			m_pet.Realm = Caster.Realm;
			m_pet.SetPetLevel();

			if (m_isSilent)
				m_pet.IsSilent = true;

			m_pet.SetPetLevel(); // [BT] ???
			m_pet.AddToWorld();
			AddHandlers();

			m_pet.Health = m_pet.MaxHealth;
			m_pet.Spells = template.Spells; // Have to sort spells again now that the pet level has been assigned.

			SetBrainToOwner(brain);
			CreateECSEffect(new(m_pet, CalculateEffectDuration(target), CasterEffectiveness, this));
		}

		public virtual void OnPetReleased()
		{
			GameLiving petOwner;

			// [BT] Stuff
			if (Pet.Brain is IControlledBrain petBrain)
			{
				petOwner = petBrain.Owner;
				petOwner.RemoveControlledBrain(petBrain);
			}
			else if (Pet.Brain is AttackOwnerBrain atkBrain)
			{
				petOwner = atkBrain.m_owner;

				if (petOwner.ControlledBrain != null && petOwner.ControlledBrain.Body == atkBrain.Body)
					petOwner.RemoveControlledBrain(petOwner.ControlledBrain);
			}
			else
				return;
		}

		public override double CalculateSpellResistChance(GameLiving target)
		{
			return 0;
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
			RemoveHandlers();
			effect.Owner.Health = 0; // To send proper remove packet
			effect.Owner.Delete();
			return 0;
		}

		/// <summary>
		/// Remove anything added in handlers
		/// </summary>
		protected virtual void RemoveHandlers()
		{
			GameEventMgr.RemoveAllHandlersForObject(m_pet);
		}

		/// <summary>
		/// Delve Info
		/// </summary>
		public override IList<string> DelveInfo
		{
			get
			{
				var list = new List<string>();

				// TODO: Fix no spellType
				//list.Add("Function: " + (Spell.SpellType == string.Empty ? "(not implemented)" : Spell.SpellType));
				list.Add(" "); //empty line
				list.Add(ShortDescription);
				list.Add(" "); //empty line
				if (Spell.InstrumentRequirement != 0)
					list.Add("Instrument require: " + GlobalConstants.InstrumentTypeToName(Spell.InstrumentRequirement));
				list.Add("Target: " + Spell.Target);
				if (Spell.Range != 0)
					list.Add("Range: " + Spell.Range);
				if (Spell.Duration >= ushort.MaxValue * 1000)
					list.Add("Duration: Permanent.");
				else if (Spell.Duration > 60000)
					list.Add(string.Format("Duration: {0}:{1} min", Spell.Duration / 60000, (Spell.Duration % 60000 / 1000).ToString("00")));
				else if (Spell.Duration != 0)
					list.Add("Duration: " + (Spell.Duration / 1000).ToString("0' sec';'Permanent.';'Permanent.'"));
				if (Spell.Frequency != 0)
					list.Add("Frequency: " + (Spell.Frequency * 0.001).ToString("0.0"));
				if (Spell.Power != 0)
					list.Add("Power cost: " + Spell.Power.ToString("0;0'%'"));
				list.Add("Casting time: " + (Spell.CastTime * 0.001).ToString("0.0## sec;-0.0## sec;'instant'"));
				if (Spell.RecastDelay > 60000)
					list.Add("Recast time: " + (Spell.RecastDelay / 60000).ToString() + ":" + (Spell.RecastDelay % 60000 / 1000).ToString("00") + " min");
				else if (Spell.RecastDelay > 0)
					list.Add("Recast time: " + (Spell.RecastDelay / 1000).ToString() + " sec");
				if (Spell.Concentration != 0)
					list.Add("Concentration cost: " + Spell.Concentration);
				if (Spell.Radius != 0)
					list.Add("Radius: " + Spell.Radius);
				if (Spell.DamageType != eDamageType.Natural)
					list.Add("Damage: " + GlobalConstants.DamageTypeToName(Spell.DamageType));

				return list;
			}
		}
	}
}
