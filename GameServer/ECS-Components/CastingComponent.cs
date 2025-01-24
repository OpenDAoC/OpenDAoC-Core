using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;
using DOL.Language;
using log4net;

namespace DOL.GS
{
    public class CastingComponent : IManagedEntity
    {
        protected ConcurrentQueue<StartSkillRequest> _startSkillRequests = new(); // This isn't the actual spell queue. Also contains abilities.

        public GameLiving Owner { get; }
        public SpellHandler SpellHandler { get; protected set; }
        public SpellHandler QueuedSpellHandler { get; private set; }
        
        public SpellHandler DoubleQueuedSpellHandler { get; private set; }
        public EntityManagerId EntityManagerId { get; set; } = new(EntityManager.EntityType.CastingComponent, false);
        public bool IsCasting => SpellHandler != null; // May not be actually casting yet.
        public bool IsUsingSequence => _currentSequence.Count > 0;
        public bool SuccessfullyHardcastedSequenceSpell = false;

        public bool AwaitingSequenceInput = false;
        public int SequenceBindingNumber = 0;
        public Dictionary<int, List<Tuple<Spell, SpellLine>>> CastSequences = new();
        private List<Tuple<Spell,SpellLine>> _currentSequence = new();

        protected CastingComponent(GameLiving owner)
        {
            Owner = owner;
        }

        public static CastingComponent Create(GameLiving living)
        {
            if (living is GameNPC npc)
                return new NpcCastingComponent(npc);
            else if (living is GamePlayer player)
                return new PlayerCastingComponent(player);
            else
                return new CastingComponent(living);
        }

        public void Tick()
        {
            SpellHandler?.Tick();
            ProcessStartSkillRequests();

            if (SpellHandler == null && QueuedSpellHandler == null && _startSkillRequests.IsEmpty)
                EntityManager.Remove(this);
        }

        public void HandleBinding(Spell spell, SpellLine line)
        {
            if(Owner is GamePlayer player && AwaitingSequenceInput && Properties.ALLOW_SPELL_SEQUENCES)
            {
                var bindingNumber = player.castingComponent.SequenceBindingNumber;
                if(bindingNumber == 0)
                {
                    player.Out.SendMessage("You must first bind a sequence to a key.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    player.castingComponent.AwaitingSequenceInput = false;
                    return;
                }
                    
                var sequences = player.castingComponent.CastSequences;
                if(sequences[bindingNumber] == null)
                    sequences[bindingNumber] = new List<Tuple<Spell, SpellLine>>();
                    
                if(sequences[bindingNumber].Any(seq => seq.Item1 == spell && seq.Item2 == line))
                {
                    player.Out.SendMessage("You have already added this spell to the sequence.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                    
                if(sequences[bindingNumber].Any(seq => spell.CastTime > 0 && seq.Item1.CastTime > 0 && (seq.Item1.IsHelpful == spell.IsHelpful || seq.Item1.IsHarmful == spell.IsHarmful)))
                {
                    player.Out.SendMessage("A spell sequence can contain at most 1 harmful and 1 helpful spell with cast times.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                    
                sequences[bindingNumber].Add(Tuple.Create(spell, line));

                player.Out.SendMessage($"You will now use {spell.Name} in your sequence.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (sequences[bindingNumber]?.Count >= 3)
                {
                    player.castingComponent.FinishSequenceBinding();
                }
            } 
        }

        public virtual bool RequestStartCastSpell(Spell spell, SpellLine spellLine, ISpellCastingAbilityHandler spellCastingAbilityHandler = null, GameLiving target = null)
        {
            if (RequestStartCastSpellInternal(new StartCastSpellRequest(this, spell, spellLine, spellCastingAbilityHandler, target)))
            {
                EntityManager.Add(this);
                return true;
            }

            return false;
        }

        protected bool RequestStartCastSpellInternal(StartCastSpellRequest startCastSpellRequest)
        {
            if (Owner.IsIncapacitated)
                Owner.Notify(GameLivingEvent.CastFailed, this, new CastFailedEventArgs(null, CastFailedEventArgs.Reasons.CrowdControlled));

            if (!CanCastSpell())
                return false;

            // [BT] Stuff
            if (Owner is GamePlayer player)
            {
                var spell = startCastSpellRequest.Spell;

                if (player.Bolstered && player.BolsterSpellMap != null && player.BolsterSpellMap.ContainsKey(spell.ID))
                {
                    Spell bolsteredSpell = null;
                    player.BolsterSpellMap.TryGetValue(spell.ID, out bolsteredSpell);
                    Spell spellToCast = new Spell(bolsteredSpell, bolsteredSpell.SpellType);
                    spellToCast.Name = spell.Name;
                    //spellToCast.Power = spell.Power;
                    //spellToCast.Level = spell.Level;
                    spellToCast.ID = spell.ID;
                    _startSkillRequests.Enqueue(new StartCastSpellRequest(this, spellToCast, startCastSpellRequest.SpellLine, startCastSpellRequest.SpellCastingAbilityHandler, startCastSpellRequest.Target));
                    return true;
                }
                else
                {
                    if (player.Bolstered && player.BolsterType == EBolsterType.DownLevel && spell.Level > player.DownLevelTo)
                    {
                        player.Out.SendMessage($"{spell.Name} is too high level for you to cast, cancel your Level Downgrade effect first.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        return false;
                    }
                }
            }

            _startSkillRequests.Enqueue(startCastSpellRequest);
            return true;
        }

        public void FinishSequenceBinding()
        {
            AwaitingSequenceInput = false;
            SequenceBindingNumber = 0;
            (Owner as GamePlayer)?.Out.SendMessage("Sequence binding complete.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public virtual void RequestStartUseAbility(Ability ability)
        {
            // Always allowed. The handler will check if the ability can be used or not.
            _startSkillRequests.Enqueue(new StartUseAbilityRequest(this, ability));
            EntityManager.Add(this);
        }

        protected virtual void ProcessStartSkillRequests()
        {
            while (_startSkillRequests.TryDequeue(out StartSkillRequest startSkillRequest))
                startSkillRequest.StartSkill();
        }

        public void InterruptCasting(bool moving)
        {
            if (SpellHandler != null)
            {
                if (SpellHandler.IsInCastingPhase)
                {
                    foreach (GamePlayer player in Owner.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                        player.Out.SendInterruptAnimation(Owner);
                }

                CancelFocusSpells(moving);
            }

            ClearUpSpellHandlers();
        }

        public void CancelFocusSpells(bool moving)
        {
            SpellHandler?.CancelFocusSpells(moving);
        }

        public virtual void ClearUpSpellHandlers()
        {
            DoubleQueuedSpellHandler = null;
            QueuedSpellHandler = null;
            SpellHandler = null;
            SuccessfullyHardcastedSequenceSpell = false;
            _currentSequence.Clear();
        }

        public void ClearUpQueuedSpellHandler()
        {
            QueuedSpellHandler = null;
            DoubleQueuedSpellHandler = null;
        }

        public void CastSequence( int sequenceNumber)
        {
            if(CastSequences.Count == 0 || !CastSequences.ContainsKey(sequenceNumber))
                return;
            
            if(IsCasting) InterruptCasting(false);
            SuccessfullyHardcastedSequenceSpell = false;
            
            _currentSequence = CastSequences[sequenceNumber].OrderBy(seq => seq.Item1.CastTime).ToList();
            RequestStartCastSpell(_currentSequence[0].Item1, _currentSequence[0].Item2);
        }

        public void OnSpellHandlerCleanUp(Spell currentSpell)
        {
            if (Owner is GamePlayer player)
            {
                if (IsUsingSequence)
                {
                    _currentSequence.RemoveAt(0);

                    if (_currentSequence.Count > 0)
                    {
                        if (SuccessfullyHardcastedSequenceSpell && _currentSequence[0].Item1.CastTime > 0)
                            _currentSequence.RemoveAt(0);
                        
                        if (_currentSequence.Count > 0)
                            RequestStartCastSpell(_currentSequence[0].Item1, _currentSequence[0].Item2);
                        
                        else
                            _currentSequence.Clear();
                    }
                    else
                        _currentSequence.Clear();
                    
                }
                else if (currentSpell.CastTime > 0)
                {
                    if (QueuedSpellHandler != null && player.SpellQueue)
                    {
                        SpellHandler = QueuedSpellHandler;
                        QueuedSpellHandler = null;
                    }
                    else
                        SpellHandler = null;
                }
            }
            else if (Owner is NecromancerPet necroPet)
            {
                if (necroPet.Brain is NecromancerPetBrain necroBrain)
                {
                    if (currentSpell.CastTime > 0)
                    {
                        if (!Owner.attackComponent.AttackState)
                            necroBrain.CheckAttackSpellQueue();

                        if (QueuedSpellHandler != null)
                        {
                            SpellHandler = QueuedSpellHandler;
                            QueuedSpellHandler = null;
                        }
                        else
                            SpellHandler = null;

                        if (necroBrain.HasSpellsQueued())
                            necroBrain.CheckSpellQueue();
                    }
                }
            }
            else
            {
                if (QueuedSpellHandler != null)
                {
                    SpellHandler = QueuedSpellHandler;
                    QueuedSpellHandler = null;
                }
                else
                    SpellHandler = null;
            }
        }

        protected virtual bool CanCastSpell()
        {
            return !Owner.IsStunned && !Owner.IsMezzed && !Owner.IsSilenced;
        }

        public class StartCastSpellRequest : StartSkillRequest
        {
            public Spell Spell { get; }
            public SpellLine SpellLine { get; private set ; }
            public ISpellCastingAbilityHandler SpellCastingAbilityHandler { get; }
            public GameLiving Target { get; }

            public StartCastSpellRequest(CastingComponent castingComponent, Spell spell, SpellLine spellLine, ISpellCastingAbilityHandler spellCastingAbilityHandler, GameLiving target) : base(castingComponent)
            {
                Spell = spell;
                SpellLine = spellLine;
                SpellCastingAbilityHandler = spellCastingAbilityHandler;
                Target = target;
            }

            public override void StartSkill()
            {
                SpellHandler newSpellHandler = CreateSpellHandler();
                Spell newSpell = newSpellHandler.Spell;

                SpellHandler currentSpellHandler = CastingComponent.SpellHandler;
                Spell currentSpell = currentSpellHandler?.Spell;

                if (currentSpellHandler != null)
                {
                    if (newSpell.IsInstantCast)
                        newSpellHandler.Tick();
                    else if (currentSpell != null)
                    {
                        if (CastingComponent.Owner is not GamePlayer player)
                        {
                            CastingComponent.QueuedSpellHandler = newSpellHandler;
                            return;
                        }

                        if (newSpell.CastTime > 0 && currentSpell.InstrumentRequirement != 0)
                        {
                            HandleSong(player);
                            return;
                        }

                        string message = "You are already casting a spell!";

                        // Focus spells aren't allowed to have any spell be queued after them.
                        if (currentSpell.IsFocus)
                        {
                            if (currentSpellHandler.CastState is eCastState.Focusing)
                                CastingComponent.SpellHandler = newSpellHandler;
                            else
                                player.Out.SendMessage(message, eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);

                            return;
                        }

                        if (player.SpellQueue )
                        {
                            if (!player.castingComponent.IsUsingSequence)
                                player.Out.SendMessage($"{message} You prepare this spell as a follow up!", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                            CastingComponent.QueuedSpellHandler = newSpellHandler;
                        }
                        else
                            player.Out.SendMessage(message, eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    }
                }
                else
                {
                    if (newSpell.IsInstantCast)
                        newSpellHandler.Tick();
                    else
                    {
                        CastingComponent.SpellHandler = newSpellHandler;
                        newSpellHandler.Tick();
                    }
                }

                SpellHandler CreateSpellHandler()
                {
                    SpellHandler spellHandler = ScriptMgr.CreateSpellHandler(CastingComponent.Owner, Spell, SpellLine) as SpellHandler;

                    // 'GameLiving.TargetObject' is used by 'SpellHandler.Tick()' but is likely to change during LoS checks or for queued spells (affects NPCs only).
                    // So we pre-initialize 'SpellHandler.Target' with the passed down target, if there's any.
                    if (Target != null)
                        spellHandler.Target = Target;

                    // Abilities that cast spells (i.e. Realm Abilities such as Volcanic Pillar) need to set this so the associated ability gets disabled if the cast is successful.
                    spellHandler.Ability = SpellCastingAbilityHandler;
                    return spellHandler;
                }

                void HandleSong(GamePlayer player)
                {
                    // Since flute mez is allowed to effectively stay in a casting state even after losing LoS for example, we allow the player to cast other songs here.
                    // Otherwise the only way to cancel an out of LoS / range flute mez is to swap weapons.
                    if (currentSpellHandler.CastState is eCastState.CastingRetry)
                    {
                        CastingComponent.InterruptCasting(false);

                        if (newSpell.SpellType is eSpellType.Mesmerize && newSpell.InstrumentRequirement != 0)
                        {
                            currentSpellHandler.MessageToCaster("You stop playing your song.", eChatType.CT_Spell);
                            return;
                        }

                        // Not very elegant, but we need to do something with our new spell now that we've cancelled the flute mez.
                        if (CastingComponent.SpellHandler == null)
                            StartSkill();

                        return;
                    }

                    if (player != null)
                    {
                        if (newSpell.InstrumentRequirement != 0)
                            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.CastSpell.AlreadyPlaySong"), eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                        else
                            player.Out.SendMessage($"You must wait {(currentSpellHandler.CastStartTick + currentSpell.CastTime - GameLoop.GameLoopTime) / 1000 + 1} seconds to cast a spell!", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    }

                    return;
                }
            }
        }

        public class StartUseAbilityRequest : StartSkillRequest
        {
            public Ability Ability { get; }

            public StartUseAbilityRequest(CastingComponent castingComponent, Ability ability) : base(castingComponent)
            {
                Ability = ability;
            }

            public override void StartSkill()
            {
                // Only players are currently supported.
                if (CastingComponent.Owner is not GamePlayer player)
                    return;

                // [BT] Stuff
                if (player is BTPlayer btp)
                    btp.OnDoAction(EPlayerAction.UseAbility, new UseAbilityEventArgs(Ability.KeyName));

                IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler(Ability.KeyName);

                if (handler != null)
                    handler.Execute(Ability, player);
                else
                    Ability.Execute(player);
            }
        }

        public abstract class StartSkillRequest
        {
            protected CastingComponent CastingComponent { get; }

            public StartSkillRequest(CastingComponent castingComponent)
            {
                CastingComponent = castingComponent;
            }

            public virtual void StartSkill() { }
        }

        public class ChainedSpell : ChainedAction<Func<StartCastSpellRequest, bool>>
        {
            private StartCastSpellRequest _startCastSpellRequest;
            public override Skill Skill => Spell;
            public Spell Spell => _startCastSpellRequest.Spell;
            public SpellLine SpellLine => _startCastSpellRequest.SpellLine;

            public ChainedSpell(StartCastSpellRequest startCastSpellRequest, GamePlayer player) : base(player.castingComponent.RequestStartCastSpellInternal)
            {
                _startCastSpellRequest = startCastSpellRequest;
            }

            public override void Execute()
            {
                Handler.Invoke(_startCastSpellRequest);
            }
        }
    }
}