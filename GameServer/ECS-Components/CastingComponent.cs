using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;
using DOL.Language;
using DOL.Logging;
using static DOL.GS.GameObject;

namespace DOL.GS
{
    public class CastingComponent : IServiceObject
    {
        private static readonly Logger log = LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private const string ALREADY_CASTING_MESSAGE = "You are already casting a spell!";
        private const int NO_QUEUE_INPUT_BUFFER = 250; // 250ms is roughly equivalent to the delay between inputs imposed by the client.

        private readonly Queue<StartSkillRequest> _startSkillRequests = new(); // This isn't the actual spell queue. Also contains abilities.
        private readonly Queue<CastSpellRequest> _castSpellRequestPool = new();
        private readonly Queue<UseAbilityRequest> _useAbilityRequestPool = new();
        private readonly Lock _startSkillRequestsLock = new();
        private readonly DuringCastLosCheckListener _duringCastLosCheckListener;
        private readonly EndOfCastLosCheckListener _endOfCastLosCheckListener;

        public GameLiving Owner { get; }
        public SpellHandler SpellHandler { get; protected set; }
        public SpellHandler QueuedSpellHandler { get; private set; }
        public SpellHandler DoubleQueuedSpellHandler { get; private set; }
        public ServiceObjectId ServiceObjectId { get; } = new(ServiceObjectType.CastingComponent);
        public bool IsCasting => SpellHandler != null; // May not be actually casting yet.
        public bool IsUsingSequence => _currentSequence.Count > 0;
        public bool SuccessfullyHardcastedSequenceSpell = false;

        public bool AwaitingSequenceInput = false;
        public int SequenceBindingNumber = 0;
        public Dictionary<int, List<Tuple<Skill, Skill>>> CastSequences = new();
        private List<Tuple<Skill,Skill>> _currentSequence = new();
        private long _nextSequenceHandleTick = 0; // Track when to fire the next spell in sequence

        protected CastingComponent(GameLiving owner)
        {
            Owner = owner;
            _duringCastLosCheckListener = new(this);
            _endOfCastLosCheckListener = new(this);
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
            if (Owner.ObjectState is not eObjectState.Active)
            {
                ServiceObjectStore.Remove(this);
                return;
            }

            SpellHandler?.Tick();
            
            // Handle delayed sequence casting - fire one spell per tick
            if (_nextSequenceHandleTick != 0 && GameLoop.GameLoopTime >= _nextSequenceHandleTick)
            {
                _nextSequenceHandleTick = 0;
                HandleNextSequence();
            }

            // Only process up to count per tick to avoid infinite loops caused by some scripted NPCs able to call CastSpell recursively.
            int count = _startSkillRequests.Count;

            while (count-- > 0 && _startSkillRequests.TryDequeue(out StartSkillRequest startSkillRequest))
            {
                startSkillRequest.StartSkill();
                startSkillRequest.ResetAndReturn();
            }

            if (SpellHandler == null && QueuedSpellHandler == null && _startSkillRequests.Count == 0 && _nextSequenceHandleTick == 0)
                ServiceObjectStore.Remove(this);
        }

        public void HandleBinding(Skill skill, Skill skillLine)
        {
            if (Owner is GamePlayer player && AwaitingSequenceInput && Properties.ALLOW_SPELL_SEQUENCES)
            {
                var bindingNumber = player.castingComponent.SequenceBindingNumber;
                if (bindingNumber == 0)
                {
                    player.Out.SendMessage("You must first bind a sequence to a key.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    player.castingComponent.AwaitingSequenceInput = false;
                    return;
                }

                var sequences = player.castingComponent.CastSequences;
                if (sequences.ContainsKey(bindingNumber) == false)
                    sequences[bindingNumber] = new List<Tuple<Skill, Skill>>();

                if (sequences[bindingNumber].Any(seq => seq.Item1 == skill && seq.Item2 == skillLine))
                {
                    player.Out.SendMessage("You have already added this skill to the sequence.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (skill is Spell spell)
                {
                    bool found = false;

                    if (spell.SpellType != eSpellType.Resurrect) // don't block res spells
                    {
                        foreach (var seq in sequences[bindingNumber])
                        {
                            if (spell.CastTime > 0 &&
                                seq.Item1 is Spell s &&
                                s.CastTime > 0 &&
                                s.SpellType != eSpellType.Resurrect && // don't let a res spell block a different helpful spell
                                (s.IsHelpful == spell.IsHelpful || s.IsHarmful == spell.IsHarmful))
                            {
                                found = true;
                                break;
                            }
                        }
                    }

                    if (found)
                    {
                        player.Out.SendMessage("A spell sequence can contain at most 1 harmful and 1 helpful spell with cast times (other than resurrection spells).", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                }

                sequences[bindingNumber].Add(Tuple.Create(skill, skillLine));

                player.Out.SendMessage($"You will now use {skill.Name} in your sequence.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (sequences[bindingNumber]?.Count >= 3)
                {
                    player.castingComponent.FinishSequenceBinding();
                }
            }
        }

        public bool RequestCastSpell(
            Spell spell,
            SpellLine spellLine,
            ISpellCastingAbilityHandler spellCastingAbilityHandler = null,
            GameLiving target = null, // Always null for players.
            bool checkLos = true,
            bool isCastSequenceSpell = false)
        {
            // [BT] Macro recorder intercept
            if (Owner is BTPlayer recPlayer && recPlayer.IsRecording)
            {
                if (spell is MacroSpell)
                {
                    recPlayer.Out.SendMessage("[Macro] You cannot use a macro while recording.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }
                recPlayer.RecordSpell(spell, spellLine);
                return false;
            }

            GamePlayer losChecker = checkLos && spell.RequiresLosCheck() ? GetLosChecker(target) : null;
            return RequestCastSpellInternal(spell, spellLine, spellCastingAbilityHandler, target, losChecker, isCastSequenceSpell);
        }

        protected virtual bool RequestCastSpellInternal(
            Spell spell,
            SpellLine spellLine,
            ISpellCastingAbilityHandler spellCastingAbilityHandler,
            GameLiving target,
            GamePlayer losChecker,
            bool isCastSequenceSpell = false)
        {
            if (Owner.IsIncapacitated)
                Owner.Notify(GameLivingEvent.CastFailed, this, new CastFailedEventArgs(null, CastFailedEventArgs.Reasons.CrowdControlled));

            if (!CanCastSpell())
                return false;

            // [BT] Stuff
            if (Owner is GamePlayer player)
            {
                // Task 9.1: Auto-equip proper instrument when casting songs (ranged slot only)
                if (spell.InstrumentRequirement != 0)
                {
                    if (!TryAutoEquipInstrument(player, spell.InstrumentRequirement))
                    {
                        // If we can't auto-equip the right instrument, let the normal spell casting flow handle the error
                        // The CheckInstrument() method will provide the appropriate error message
                    }
                }

                if (player.Bolstered && player.BolsterSpellMap != null && player.BolsterSpellMap.ContainsKey(spell.ID))
                {
                    Spell bolsteredSpell = null;
                    player.BolsterSpellMap.TryGetValue(spell.ID, out bolsteredSpell);
                    Spell spellToCast = new Spell(bolsteredSpell, bolsteredSpell.SpellType);
                    spellToCast.Name = spell.Name;
                    spellToCast.ID = spell.ID;
                    spellToCast.CastTime = spell.CastTime;
                    spell = spellToCast;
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

            lock (_startSkillRequestsLock)
            {
                if (!_castSpellRequestPool.TryDequeue(out CastSpellRequest request))
                    request = new();

                request.Init(this, spell, spellLine, spellCastingAbilityHandler, target, losChecker, isCastSequenceSpell);
                _startSkillRequests.Enqueue(request);
            }

            ServiceObjectStore.Add(this);
            return true;
        }

        protected virtual GamePlayer GetLosChecker(GameLiving target)
        {
            return null;
        }

        public bool StartDuringCastLosCheck(GameLiving target)
        {
            // Target check may appear redundant since CastingComponent is supposed to set LosChecker to null when no LoS check is required.
            // But for player casted spells, the target is determined by SpellHandler.
            if (SpellHandler.LosChecker == null || target == null || target == Owner)
                return false;

            _duringCastLosCheckListener.SpellHandler = SpellHandler;
            SpellHandler.LosChecker.Out.SendLosCheckRequest(Owner, target, _duringCastLosCheckListener);
            return true;
        }

        public bool StartEndOfCastLosCheck(GameLiving target, SpellHandler spellHandler)
        {
            if (SpellHandler.LosChecker == null || target == null || target == Owner)
                return false;

            _endOfCastLosCheckListener.AddPendingLosCheck(target, spellHandler);
            SpellHandler.LosChecker.Out.SendLosCheckRequest(Owner, target, _endOfCastLosCheckListener);
            return true;
        }

        public void FinishSequenceBinding()
        {
            AwaitingSequenceInput = false;
            SequenceBindingNumber = 0;
            if (Owner is GamePlayer player)
            {
                player.Out.SendMessage("Sequence binding complete.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendUpdatePlayerSkills(true);
            }
        }
        
        public void ClearSequencesOnRespec()
        {
            if (Properties.CLEAR_SPELL_SEQUENCES_ON_RESPEC)
            {
                if (CastSequences.Any()) // can be called multiple times during respec, so only clear if there are sequences to clear
                {
                    CastSequences.Clear();
                    if (Owner is GamePlayer player)
                    {
                        var sequences = DOLDB<DBCharacterXSequenceBinding>.SelectObjects(DB.Column("DOLCharactersObjectId").IsEqualTo(player.ObjectId));
                        GameServer.Database.DeleteObject(sequences);
                    }
                }
            }
        }

        public void RequestUseAbility(Ability ability)
        {
            // [BT] Macro recorder intercept
            if (Owner is BTPlayer recPlayer && recPlayer.IsRecording)
            {
                recPlayer.RecordAbility(ability);
                return;
            }

            // Always allowed. The handler will check if the ability can be used or not.
            lock (_startSkillRequestsLock)
            {
                if (!_useAbilityRequestPool.TryDequeue(out UseAbilityRequest startUseAbilityRequest))
                    startUseAbilityRequest = new();

                startUseAbilityRequest.Init(this, ability);
                _startSkillRequests.Enqueue(startUseAbilityRequest);
            }

            ServiceObjectStore.Add(this);
        }

        public int CalculateSpellRange(Spell spell)
        {
            const int minRange = 32;
            return spell == null ? minRange : Math.Max(minRange, (int) (spell.Range * Owner.GetModified(eProperty.SpellRange) * 0.01));
        }

        public void InterruptCasting(bool moving)
        {
            // A race condition can happen here.
            SpellHandler spellHandler = SpellHandler;

            if (spellHandler != null)
            {
                if (spellHandler.IsInCastingPhase)
                {
                    foreach (GamePlayer player in Owner.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                        player.Out.SendInterruptAnimation(Owner);
                }

                // Only send a spell cancel message if we're not cancelling a focus spell (already handled by `CancelFocusSpells`).
                if (!CancelFocusSpells(moving))
                    SendSpellCancelMessage(moving, false);
            }

            ClearSpellHandlers();
        }

        public bool CancelFocusSpells(bool moving)
        {
            SpellHandler spellHandler = SpellHandler;

            if (spellHandler == null || !spellHandler.Spell.IsFocus)
                return false;

            spellHandler.CancelFocusSpells();
            SendSpellCancelMessage(moving, true);
            return true;
        }

        protected virtual void SendSpellCancelMessage(bool moving, bool focusSpell) { }

        public virtual void ClearSpellHandlers()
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

        public void CastSequence(int sequenceNumber)
        {
            if (CastSequences.Count == 0 || !CastSequences.ContainsKey(sequenceNumber))
                return;
            
            if (IsCasting)
                InterruptCasting(false);

            SuccessfullyHardcastedSequenceSpell = false;

            _currentSequence.Clear();
            var sequence = CastSequences[sequenceNumber];
            if (sequence != null)
            {
                // Items that are not spells are treated as having a cast time of 0 and are ordered before spells with a cast time.
                // Separate into two lists based on CastTime condition
                List<Tuple<Skill, Skill>> withCastTime = new List<Tuple<Skill, Skill>>();
                List<Tuple<Skill, Skill>> withoutCastTime = new List<Tuple<Skill, Skill>>();

                foreach (var seq in sequence)
                {
                    if (seq != null)
                    {
                        Skill firstSkill = seq.Item1;
                        if (firstSkill != null && firstSkill is Spell spell && spell.CastTime > 0)
                            withCastTime.Add(seq);
                        else
                            withoutCastTime.Add(seq);
                    }
                }

                // no cast time first, then with cast time
                _currentSequence.AddRange(withoutCastTime);
                _currentSequence.AddRange(withCastTime);
            }

            HandleNextSequence();
        }

        private void HandleNextSequence()
        {
            if (_currentSequence.Count == 0)
                return;

            if (_currentSequence[0].Item1 is Spell spell && _currentSequence[0].Item2 is SpellLine line)
            {
                Console.WriteLine($"request start {line.Name} - {spell.Name} --- spellLevel:{spell.Level} --- lineLevel:{line.Level}");
                RequestCastSpell(spell, line, null, null, true, true);
            }
            else if (_currentSequence[0].Item1 is Ability ability)
            {
                if (Owner.GetSkillDisabledDuration(ability) > 0)
                {
                    if (Owner is GamePlayer player)
                        player.Out.SendMessage($"You cannot re-use {ability.Name} yet.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);

                    FinishCurrentSequenceCast();
                    return;
                }

                RequestUseAbility(ability);
            }
        }

        public void FinishCurrentSequenceCast()
        {
            _currentSequence.RemoveAt(0);

            if (_currentSequence.Count > 0)
            {
                if (SuccessfullyHardcastedSequenceSpell && _currentSequence[0].Item1 is Spell sp && sp.CastTime > 0)
                    _currentSequence.RemoveAt(0);

                // Schedule the next spell in the sequence to fire on the next tick
                // This ensures proper timing and allows pulse effect cleanup to complete
                if (_currentSequence.Count > 0)
                    _nextSequenceHandleTick = GameLoop.GameLoopTime + 1;
                else
                    _currentSequence.Clear();
            }
            else
                _currentSequence.Clear();
            
        }

        public virtual void OnSpellCast(Spell spell) { }

        public void PromoteQueuedSpellHandler()
        {
            if (Owner is NecromancerPet necroPet && necroPet.Brain is NecromancerPetBrain necroBrain)
                necroBrain.CheckAttackSpellQueue();

            if (QueuedSpellHandler != null)
            {
                SpellHandler = QueuedSpellHandler;
                QueuedSpellHandler = null;
            }
            else
                SpellHandler = null;
        }

        public void OnPlayerSaveIntoDatabase()
        {
            if (Owner is not BTPlayer player)
                return;

            var existingSequences = DOLDB<DBCharacterXSequenceBinding>.SelectObjects(DB.Column("DOLCharactersObjectId").IsEqualTo(player.ObjectId)) ?? new List<DBCharacterXSequenceBinding>();
            var newBindings = new List<DBCharacterXSequenceBinding>();
            var activeSpecId = player.SpecIdBeforeSwitching;

            foreach (var sequence in player.castingComponent.CastSequences)
            {
                try
                {
                    if (sequence.Value == null || sequence.Value.Count == 0)
                        continue;

                    var currentSeq = existingSequences.FirstOrDefault(seq => seq.BindingSlot == sequence.Key && seq.SpecId == activeSpecId)
                                     ?? new DBCharacterXSequenceBinding
                                     {
                                         DOLCharactersObjectId = player.ObjectId,
                                         BindingSlot = sequence.Key,
                                         LastModifiedTime = DateTime.Now,
                                         SpecId = activeSpecId
                                     };

                    currentSeq.SpecId = activeSpecId;

                    if (currentSeq.Bind1Skill == 0) 
                        newBindings.Add(currentSeq);
                
                    if (sequence.Value.Count > 0 && sequence.Value[0].Item1 != null)
                    {
                        currentSeq.Bind1Skill = sequence.Value[0].Item1.ID;
                        currentSeq.Bind1Line = sequence.Value[0].Item2.Name.TrimEnd('?');
                        currentSeq.Bind1SkillType = (int)sequence.Value[0].Item1.SkillType;
                    }

                    if (sequence.Value.Count > 1 && sequence.Value[1].Item1 != null)
                    {
                        currentSeq.Bind2Skill = sequence.Value[1].Item1.ID;
                        currentSeq.Bind2Line = sequence.Value[1].Item2.Name.TrimEnd('?');
                        currentSeq.Bind2SkillType = (int)sequence.Value[1].Item1.SkillType;
                    }
                    else
                    {
                        currentSeq.Bind2Skill = 0;
                        currentSeq.Bind2Line = null;
                        currentSeq.Bind2SkillType = 0;
                    }

                    if (sequence.Value.Count > 2 && sequence.Value[2].Item1 != null)
                    {
                        currentSeq.Bind3Skill = sequence.Value[2].Item1.ID;
                        currentSeq.Bind3Line = sequence.Value[2].Item2.Name.TrimEnd('?');
                        currentSeq.Bind3SkillType = (int)sequence.Value[2].Item1.SkillType;
                    }
                    else
                    {
                        currentSeq.Bind3Skill = 0;
                        currentSeq.Bind3Line = null;
                        currentSeq.Bind3SkillType = 0;
                    }

                    currentSeq.LastModifiedTime = DateTime.Now;
                } 
                catch (Exception)
                {
                    player.Out.SendMessage($"Error saving sequence binding {sequence.Key} and it has been deleted.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    GameServer.Database.DeleteObject(existingSequences.FirstOrDefault(seq => seq.BindingSlot == sequence.Key));
                }
            }

            // Remove the existing sequences now
            GameServer.Database.DeleteObject(existingSequences);

            // Flag any existing ones that aren't in our current cast sequences for the active spec to be skipped from being saved
            List<DBCharacterXSequenceBinding> bindingsToSkip = new();
            foreach (var existingBinding in existingSequences)
            {
                // don't remove bindings tied to the other spec
                if (existingBinding.SpecId != activeSpecId)
                    continue;

                // this check ensures that we only delete bindings that are not present in the current cast sequences for the active spec
                if (player.castingComponent.CastSequences.All(currentBinding => currentBinding.Key != existingBinding.BindingSlot))
                    bindingsToSkip.Add(existingBinding);
            }

            // add any existing sequences aren't being skipped to the new bindings list to be saved
            foreach (var binding in existingSequences)
            {
                if (bindingsToSkip.Contains(binding))
                    continue;

                newBindings.Add(binding);
            }
           
            GameServer.Database.AddObject(newBindings);
        }

        public void OnPlayerLoadFromDatabase()
        {
            if (Owner is not BTPlayer player)
                return;

            var activeSpecId = player.SpecIdBeforeSwitching;

            var sequences = DOLDB<DBCharacterXSequenceBinding>.SelectObjects(DB.Column("DOLCharactersObjectId").IsEqualTo(player.ObjectId))
                            ?? new List<DBCharacterXSequenceBinding>();

            var snap = player.GetAllUsableListSpells();
            foreach (var sequence in sequences)
            {
                if (sequence.SpecId != activeSpecId)
                    continue;

                try
                {
                    Skill skill1 = sequence.Bind1Skill != 0 ? GetSkillByTypeAndId((eSkillPage)sequence.Bind1SkillType, sequence.Bind1Skill) : null;
                    Skill skill2 = sequence.Bind2Skill != 0 ? GetSkillByTypeAndId((eSkillPage)sequence.Bind2SkillType, sequence.Bind2Skill) : null;
                    Skill skill3 = sequence.Bind3Skill != 0 ? GetSkillByTypeAndId((eSkillPage)sequence.Bind3SkillType, sequence.Bind3Skill) : null;
                      
                    (Skill, SpellLine) getFromSnap(int id)
                    {
                        foreach (var list in snap)
                        {
                            foreach (var skill in list.Item2)
                            {
                                if (skill.ID == id) return (skill, list.Item1);
                            }
                        }
                        return (null, null);
                    }

                    (skill1, SpellLine line1) = getFromSnap(sequence.Bind1Skill);
                    (skill2, SpellLine line2) = getFromSnap(sequence.Bind2Skill);
                    (skill3, SpellLine line3) = getFromSnap(sequence.Bind3Skill);
                     

                    var castSequence = new List<Tuple<Skill, Skill>>();
                    if (skill1 != null && line1 != null) castSequence.Add(Tuple.Create<Skill, Skill>(skill1, line1));
                    if (skill2 != null && line2 != null) castSequence.Add(Tuple.Create<Skill, Skill>(skill2, line2));
                    if (skill3 != null && line3 != null) castSequence.Add(Tuple.Create<Skill, Skill>(skill3, line3));

                    if (castSequence.Count > 0)
                        player.castingComponent.CastSequences[sequence.BindingSlot] = castSequence;
                }
                catch (Exception)
                {
                    player.Out.SendMessage($"Error loading sequence binding {sequence.BindingSlot} and it has been deleted.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    GameServer.Database.DeleteObject(sequence);
                }
            }
        }
            
        private Skill GetSkillByTypeAndId(eSkillPage skillType, int skillId)
        {
            return skillType switch
            {
                eSkillPage.Spells => SkillBase.GetSpellByID(skillId),
                eSkillPage.Abilities => SkillBase.GetAbility(skillId),
                eSkillPage.RealmAbilities => SkillBase.GetAbility(skillId),
                eSkillPage.Songs => SkillBase.GetSpellByID(skillId)
            };
        } 
        

        protected virtual bool CanCastSpell()
        {
            return !Owner.IsCrowdControlled && !Owner.IsSilenced;
        }

        /// <summary>
        /// Attempts to auto-equip the proper instrument for a song in the ranged slot.
        /// Task 9.1: Auto-equip proper instrument when casting songs (ranged slot only)
        /// </summary>
        /// <param name="player">The player casting the song</param>
        /// <param name="instrumentRequirement">The required instrument type (1=Drum, 2=Lute, 3=Flute, 4=Harp/Universal)</param>
        /// <returns>True if the correct instrument is equipped or successfully auto-equipped</returns>
        private bool TryAutoEquipInstrument(GamePlayer player, int instrumentRequirement)
        {
            // Check if the player already has the correct instrument equipped in ranged slot
            var currentRangedWeapon = player.Inventory.GetItem(eInventorySlot.DistanceWeapon);
            if (currentRangedWeapon != null && 
                currentRangedWeapon.Object_Type == (int)eObjectType.Instrument &&
                (currentRangedWeapon.DPS_AF == 4 || currentRangedWeapon.DPS_AF == instrumentRequirement))
            {
                if (player.ActiveWeaponSlot == eActiveWeaponSlot.Distance)
                    return true; // Already have the correct instrument equipped and active
                else
                {
                    // they have a correct instrument in the ranged slot, but it's not active, so switch to it
                    player.SwitchWeapon(eActiveWeaponSlot.Distance);
                    return true;
                }
            }

            // Check if the player already has the correct instrument equipped in twohanded slot
            var currentTwoHandedItem = player.Inventory.GetItem(eInventorySlot.TwoHandWeapon);
            if (currentTwoHandedItem != null &&
                currentTwoHandedItem.Object_Type == (int)eObjectType.Instrument &&
                (currentTwoHandedItem.DPS_AF == 4 || currentTwoHandedItem.DPS_AF == instrumentRequirement))
            {
                if (player.ActiveWeaponSlot == eActiveWeaponSlot.TwoHanded)
                    return true; // Already have the correct instrument equipped and active
                else
                {
                    // they have a correct instrument in the two-handed slot, but it's not active, so switch to it
                    player.SwitchWeapon(eActiveWeaponSlot.TwoHanded);
                    return true;
                }
            }

            // Search backpack for a matching instrument.
            DbInventoryItem matchingInstrument = null;
            foreach (var item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (item == null || item.Object_Type != (int)eObjectType.Instrument)
                    continue;

                // Check if this instrument matches the requirement
                // DPS_AF = 4 means universal instrument (harp), otherwise must match exactly
                if (item.DPS_AF == 4 || item.DPS_AF == instrumentRequirement)
                {
                    matchingInstrument = item;
                    break; // Take the first matching instrument found
                }
            }

            // If no matching instrument found, return false
            if (matchingInstrument == null)
                return false;

            // Auto-equip the instrument by moving it to the ranged slot
            try
            {
                eInventorySlot oldDistance = eInventorySlot.Invalid;
                // If there's already something in the ranged slot, we need to swap
                if (currentRangedWeapon != null)
                {
                    var emptySlot = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    
                    if(emptySlot == eInventorySlot.Invalid)
                    {
                        // No empty slot found, cannot auto-equip
                        player.Out.SendMessage("You have no empty inventory slots to swap the instrument.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }
                    
                    oldDistance = emptySlot;

                    // Move current ranged weapon to empty inventory slot
                    player.Inventory.MoveItem(eInventorySlot.DistanceWeapon, emptySlot, 1);
                }
                
                var newPosition = (eInventorySlot)matchingInstrument.SlotPosition;
                // Move the matching instrument to the ranged slot
                player.Inventory.MoveItem((eInventorySlot)matchingInstrument.SlotPosition, eInventorySlot.DistanceWeapon, 1);
                if(oldDistance != eInventorySlot.Invalid)
                    player.Inventory.MoveItem(oldDistance, newPosition, 1);

                // Notify the player about the auto-equip
                string instrumentType = GlobalConstants.InstrumentTypeToName(instrumentRequirement);
                player.Out.SendMessage($"Auto-equipped {matchingInstrument.Name} for casting {instrumentType} songs.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                return true;
            }
            catch
            {
                // If something went wrong with the inventory manipulation, return false
                return false;
            }
        }

        public void ReturnToPool(CastSpellRequest request)
        {
            // A few classes can cast many instant spells simultaneously.
            if (_castSpellRequestPool.Count > 10)
                return;

            _castSpellRequestPool.Enqueue(request);
        }

        public void ReturnToPool(UseAbilityRequest request)
        {
            if (_useAbilityRequestPool.Count > 2)
                return;

            _useAbilityRequestPool.Enqueue(request);
        }

        public void UpdateSequences()
        {
            if (CastSequences.Any() == false)
                return;

            if (Owner is BTPlayer player)
            {
                bool sequencesChanged = false;
                var allUsableAbilities = player.GetAllUsableSkills();
                var abilitiesById = new Dictionary<int, Ability>();
                var spellsById = new Dictionary<int, Spell>();
                var spellsByType = new Dictionary<eSpellType, List<Spell>>();

                if (player.CharacterClass.ClassType == eClassType.ListCaster)
                {
                    var listCasterSpells = player.GetAllUsableListSpells();
                    foreach (var spellLine in listCasterSpells)
                    {
                        foreach (var spell in spellLine.Item2)
                        {
                            if (spell is Spell listCasterSpell && !spellsById.ContainsKey(listCasterSpell.ID))
                            {
                                spellsById[listCasterSpell.ID] = listCasterSpell;
                                if (spellsByType.TryGetValue(listCasterSpell.SpellType, out var spellList))
                                    spellList.Add(listCasterSpell);
                                else
                                    spellsByType[listCasterSpell.SpellType] = [listCasterSpell];
                            }
                        }
                    }
                }

                foreach (var tuple in allUsableAbilities)
                {
                    if (tuple.Item1 is Spell spell)
                    {
                        spellsById[spell.ID] = spell;

                        if (spellsByType.TryGetValue(spell.SpellType, out var spellList))
                            spellList.Add(spell);
                        else
                            spellsByType[spell.SpellType] = [spell];
                    }
                    else if (tuple.Item1 is Ability ability)
                    {
                        abilitiesById[ability.ID] = ability;
                    }
                }

                HashSet<int> sequencesToRemove = new();
                foreach (var kvp in CastSequences)
                {
                    Dictionary<int, Tuple<Skill, Skill>> tuplesToReplace = new();
                    bool removeSequence = false;
                    for (int i = 0; i < kvp.Value.Count; i++)
                    {
                        var sequenceTuple = kvp.Value[i];
                        bool isSpellStillUsable = spellsById.TryGetValue(sequenceTuple.Item1.ID, out var matchingSpecLineTuple);
                        if (isSpellStillUsable == false || player.CastSequenceAutoUpgrade)
                        {
                            if (sequenceTuple.Item1 is Spell spell)
                            {
                                var similarSpellsFound = spellsByType.TryGetValue(spell.SpellType, out var spellsOfSameGroup);
                                if (similarSpellsFound)
                                {
                                    if (spellsOfSameGroup.Count > 1)
                                        spellsOfSameGroup = spellsOfSameGroup.OrderByDescending(s => s.Level).ToList();

                                    bool found = false;
                                    foreach (var potentialReplacementSpell in spellsOfSameGroup)
                                    {
                                        // We start at then highest level, trying to find a replacement that isn't the same spell
                                        // It needs to be the same group though, as SpellType is too broad.
                                        if (potentialReplacementSpell.ID != spell.ID && potentialReplacementSpell.Group == spell.Group && potentialReplacementSpell.SharedTimerGroup == spell.SharedTimerGroup)
                                        {
                                            var newTuple = Tuple.Create((Skill)potentialReplacementSpell, sequenceTuple.Item2);
                                            tuplesToReplace.Add(i, newTuple);
                                            sequencesChanged = true;
                                            found = true;
                                            break;
                                        }

                                        // If we hit our spell, then we couldn't find a replacement, but our spell is valid still because it's in this list.
                                        if (potentialReplacementSpell.ID == spell.ID)
                                        {
                                            found = true;
                                            break;
                                        }
                                    }

                                    if (found == false)
                                    {
                                        // couldn't replace, remove
                                        removeSequence = true;
                                    }
                                }
                                else
                                {
                                    // remove sequence
                                    removeSequence = true;
                                }
                            }
                            else if (sequenceTuple.Item1 is Ability ability)
                            {
                                var abilityFound = abilitiesById.TryGetValue(ability.ID, out var unused);
                                if (abilityFound == false)
                                {
                                    // remove sequence
                                    removeSequence = true;
                                }
                            }
                        }

                        if (removeSequence)
                        {
                            player.Out.SendMessage($"You don't have {sequenceTuple.Item1.Name} any more and a replacement cannot be found, this cast sequence will be removed.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            sequencesToRemove.Add(kvp.Key);
                            tuplesToReplace.Clear(); // we're deleting this sequence so none of these need to replace now
                            break;
                        }
                    }

                    // stomp over the old kvp with the new
                    foreach (var newKvp in tuplesToReplace)
                    {
                        player.Out.SendMessage($"Cast Sequence {kvp.Key}: Replaced {kvp.Value[newKvp.Key].Item1.Name} with {newKvp.Value.Item1.Name} ", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        kvp.Value[newKvp.Key] = newKvp.Value;
                    }
                }

                if (sequencesToRemove.Any())
                {
                    // Remove sequences that were marked for removal
                    foreach (var sequenceIndex in sequencesToRemove)
                    {
                        CastSequences.Remove(sequenceIndex);
                        sequencesChanged = true;
                        player.Out.SendMessage($"Cast Sequence {sequenceIndex} has been removed.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    }
                }

                if (sequencesChanged)
                    player.Out.SendUpdatePlayerSkills(true);
            }
        }

        public bool CheckCooldown(Spell spell)
        {
            int cooldown = Owner.GetSkillDisabledDuration(spell);

            if (cooldown <= 0)
                return true;

            // Live behavior as of 1.127:
            // Client side cooldown: "You must wait ... to recast this type of spell." (spell resisted, system window).
            // The duration is sent by SendDisableSkill. A X seconds cooldown will show exactly X on the first couple of recast attempts (probably rounded to the nearest).
            // More importantly, it ends about a second too early, at which point the server side cooldown takes relay.
            // This can causes mismatches during server lags, but this is how it's supposed to work (I suspect it helps against latency a bit).
            // Server side cooldown: "You must wait ... to recast this type of spell!" (spell resisted, system window).
            (Owner as GamePlayer)?.Out.SendMessage($"You must wait {FormatCooldown(cooldown)} to recast this type of spell!", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
            return false;
        }

        public bool CheckCooldown(Ability ability)
        {
            int cooldown = Owner.GetSkillDisabledDuration(ability);

            if (cooldown <= 0)
                return true;

            // Live behavior as of 1.127:
            // No client side cooldown.
            // Server side cooldown: "You must wait ... to use this ability." (system, system window).
            (Owner as GamePlayer)?.Out.SendMessage($"You must wait {FormatCooldown(cooldown)} to use this ability.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return false;
        }

        private static string FormatCooldown(int durationMs)
        {
            int totalSeconds = durationMs / 1000 + 1;
            string timeMsg;

            if (totalSeconds >= 60)
            {
                int minutes = totalSeconds / 60;
                int seconds = totalSeconds % 60;
                timeMsg = $"{minutes} minutes {seconds} seconds";
            }
            else
                timeMsg = $"{totalSeconds} seconds";

            return timeMsg;
        }

        public class CastSpellRequest : StartSkillRequest
        {
            public Spell Spell { get; private set; }
            public SpellLine SpellLine { get; private set ; }
            public ISpellCastingAbilityHandler SpellCastingAbilityHandler { get; private set; }
            public GameLiving Target { get; private set; }
            public GamePlayer LosChecker { get; private set; } // Only used by NPCs.
            public bool IsCastSequenceSpell = false;

            public void Init(CastingComponent castingComponent, Spell spell, SpellLine spellLine, ISpellCastingAbilityHandler spellCastingAbilityHandler, GameLiving target, GamePlayer losChecker, bool isCastSequenceSpell = false)
            {
                Init(castingComponent);
                Spell = spell;
                SpellLine = spellLine;
                SpellCastingAbilityHandler = spellCastingAbilityHandler;
                Target = target;
                LosChecker = losChecker;
                IsCastSequenceSpell = isCastSequenceSpell;
            }

            public override void ResetAndReturn()
            {
                Spell = null;
                SpellLine = null;
                SpellCastingAbilityHandler = null;
                Target = null;
                LosChecker = null;
                IsCastSequenceSpell = false;
                CastingComponent.ReturnToPool(this);
                base.ResetAndReturn();
            }

            public override void StartSkill()
            {
                // Cancel pulsing spell if already active.
                if (Spell.IsPulsing && CastingComponent.Owner.ActivePulseSpells.ContainsKey(Spell.SpellType))
                {
                    ECSPulseEffect effect = EffectListService.GetPulseEffectOnTarget(CastingComponent.Owner, Spell);

                    if (effect != null)
                    {
                        if (effect.End() && CastingComponent.Owner is GamePlayer player)
                        {
                            if (Spell.InstrumentRequirement == 0)
                                player.Out.SendMessage("You cancel your effect.", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
                            else
                                player.Out.SendMessage("You stop playing your song.", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
                        }

                        return;
                    }
                }

                SpellHandler newSpellHandler = ScriptMgr.CreateSpellHandler(CastingComponent.Owner, Spell, SpellLine) as SpellHandler;
                newSpellHandler.Target = Target;
                newSpellHandler.LosChecker = LosChecker;
                newSpellHandler.Ability = SpellCastingAbilityHandler;
                newSpellHandler.IsCastSequenceSpell = IsCastSequenceSpell;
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

                        // Handle songs.
                        if (newSpell.CastTime > 0 && currentSpell.InstrumentRequirement != 0)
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

                        // Focus spells aren't allowed to have any spell be queued after them.
                        if (currentSpell.IsFocus)
                        {
                            if (currentSpellHandler.CastState is eCastState.Focusing)
                                CastingComponent.SpellHandler = newSpellHandler;
                            else
                                player.Out.SendMessage(ALREADY_CASTING_MESSAGE, eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);

                            return;
                        }

                        if (player.SpellQueue)
                        {
                            if (!player.castingComponent.IsUsingSequence)
                                player.Out.SendMessage($"{ALREADY_CASTING_MESSAGE} You prepare this spell as a follow up!", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);

                            CastingComponent.QueuedSpellHandler = newSpellHandler;
                        }
                        else if (currentSpellHandler.IsInCastingPhase && currentSpellHandler.IsCastEndingSoon(NO_QUEUE_INPUT_BUFFER))
                            CastingComponent.QueuedSpellHandler = newSpellHandler; // Spell queue is disabled. Silently queue the spell.
                        else
                            player.Out.SendMessage(ALREADY_CASTING_MESSAGE, eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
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
            }
        }

        public class UseAbilityRequest : StartSkillRequest
        {
            public Ability Ability { get; private set; }

            public void Init(CastingComponent castingComponent, Ability ability)
            {
                Init(castingComponent);
                Ability = ability;
            }

            public override void ResetAndReturn()
            {
                Ability = null;
                CastingComponent.ReturnToPool(this);
                base.ResetAndReturn();
            }

            public override void StartSkill()
            {
                // Only players are currently supported.
                if (CastingComponent.Owner is not GamePlayer player || !CastingComponent.CheckCooldown(Ability))
                    return;

                // [BT] Stuff
                if (player is BTPlayer btp)
                    btp.OnDoAction(EPlayerAction.UseAbility, new UseAbilityEventArgs(Ability.KeyName));

                // Track TimedRealmAbility usage for fight metrics
                if (Ability is RealmAbilities.TimedRealmAbility)
                    Services.PvPFightTrackingService.TrackRealmAbilityUsage(player, Ability.KeyName);

                IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler(Ability.KeyName);

                if (handler != null)
                    handler.Execute(Ability, player);
                else
                    Ability.Execute(player);
                
                if (player.castingComponent.IsUsingSequence) // Telchar: I haven't hit this when testing the problem where non-sequence spells firing would remove the next sequence spell, but this may need a similar protection in the future.
                    player.castingComponent.FinishCurrentSequenceCast();
            }
        }

        public abstract class StartSkillRequest
        {
            protected CastingComponent CastingComponent { get; private set; }

            public void Init(CastingComponent castingComponent)
            {
                CastingComponent = castingComponent;
            }

            public virtual void ResetAndReturn()
            {
                CastingComponent = null;
            }

            public virtual void StartSkill() { }
        }

        private class DuringCastLosCheckListener : ILosCheckListener
        {
            private CastingComponent _castingComponent;

            public SpellHandler SpellHandler { get; set; }

            public DuringCastLosCheckListener(CastingComponent castingComponent)
            {
                _castingComponent = castingComponent;
            }

            public void HandleLosCheckResponse(GamePlayer player, LosCheckResponse response, ushort targetId)
            {
                // Ensure the spell handler is still relevant.
                if (SpellHandler == null || SpellHandler != _castingComponent.SpellHandler)
                    return;

                // Let the spell handler handle the response on its next tick.
                SpellHandler.HasLos = response is LosCheckResponse.True;
            }
        }

        private class EndOfCastLosCheckListener : ILosCheckListener
        {
            private CastingComponent _castingComponent;
            private Dictionary<ushort, List<SpellHandler>> _pendingLosChecks;

            public EndOfCastLosCheckListener(CastingComponent castingComponent)
            {
                _castingComponent = castingComponent;
            }

            public void AddPendingLosCheck(GameLiving target, SpellHandler spellHandler)
            {
                _pendingLosChecks ??= new();

                if (_pendingLosChecks.TryGetValue(target.ObjectID, out var list))
                    list.Add(spellHandler);
                else
                    _pendingLosChecks[target.ObjectID] = [spellHandler]; // Consider pooling if end of cast LoS checks become common.
            }

            public void HandleLosCheckResponse(GamePlayer player, LosCheckResponse response, ushort targetId)
            {
                if (_pendingLosChecks == null)
                {
                    if (log.IsErrorEnabled)
                        log.Error($"{nameof(EndOfCastLosCheckListener)} encountered null {nameof(_pendingLosChecks)}");

                    return;
                }

                if (!_pendingLosChecks.Remove(targetId, out var spellHandlers))
                    return;

                if (_castingComponent.Owner.CurrentRegion.GetObject(targetId) is not GameLiving target)
                    return;

                foreach (SpellHandler spellHandler in spellHandlers)
                {
                    if (spellHandler.CastState is not eCastState.Finished)
                    {
                        if (log.IsWarnEnabled)
                            log.Warn($"{nameof(EndOfCastLosCheckListener)} received LoS response for spell handler not in {nameof(eCastState.Finished)} state. (Spell handler: {spellHandler})");

                        continue;
                    }

                    spellHandler.OnEndOfCastLosCheck(target, response);
                }
            }
        }
    }
}