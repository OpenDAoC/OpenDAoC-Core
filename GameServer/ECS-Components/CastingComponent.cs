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
        public ServiceObjectId ServiceObjectId { get; } = new(ServiceObjectType.CastingComponent);
        public bool IsCasting => SpellHandler != null; // May not be actually casting yet.

        public bool AwaitingSequenceInput = false;
        public int SequenceBindingNumber = 0;
        public Dictionary<int, DoublebindEntry> CastSequences = new();
        private DoublebindEntry _pendingDoublebind;
        private long _pendingDoublebindTick;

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

            if (_pendingDoublebindTick != 0 && GameLoop.GameLoopTime >= _pendingDoublebindTick)
            {
                var pending = _pendingDoublebind;
                _pendingDoublebind = null;
                _pendingDoublebindTick = 0;

                if (pending?.Spell2 != null)
                    RequestCastSpell(pending.Spell2, pending.Line2);
            }

            // Only process up to count per tick to avoid infinite loops caused by some scripted NPCs able to call CastSpell recursively.
            int count = _startSkillRequests.Count;

            while (count-- > 0 && _startSkillRequests.TryDequeue(out StartSkillRequest startSkillRequest))
            {
                startSkillRequest.StartSkill();
                startSkillRequest.ResetAndReturn();
            }

            if (SpellHandler == null && QueuedSpellHandler == null && _startSkillRequests.Count == 0 && _pendingDoublebindTick == 0)
                ServiceObjectStore.Remove(this);
        }

        public void HandleBinding(Skill skill, Skill skillLine)
        {
            if (Owner is not GamePlayer player || !AwaitingSequenceInput || !Properties.ALLOW_SPELL_SEQUENCES)
                return;

            if (skill is not Spell spell || skillLine is not SpellLine line)
            {
                player.Out.SendMessage("Only spells can be bound to a doublebind.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (spell.SpellType == eSpellType.Sequence)
            {
                player.Out.SendMessage("A doublebind cannot be bound to another doublebind.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                return;
            }

            if (IsCharmSpell(spell, line))
            {
                player.Out.SendMessage("Charm spells cannot be doublebound.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                return;
            }

            var bindingNumber = SequenceBindingNumber;
            if (bindingNumber == 0)
            {
                player.Out.SendMessage("You must first bind a doublebind to a key.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                AwaitingSequenceInput = false;
                return;
            }

            if (!CastSequences.TryGetValue(bindingNumber, out var entry))
            {
                entry = new DoublebindEntry();
                CastSequences[bindingNumber] = entry;
            }

            if (entry.Spell1 == null)
            {
                entry.Spell1 = spell;
                entry.Line1 = line;
                player.Out.SendMessage($"Bound {spell.Name} as spell 1. Cast one more spell to complete the doublebind.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else if (entry.Spell2 == null)
            {
                bool bothHarmful = entry.Spell1.IsHarmful && spell.IsHarmful;
                bool bothHelpful = entry.Spell1.IsHelpful && spell.IsHelpful;
                bool bothInstant = entry.Spell1.IsInstantCast && spell.IsInstantCast;

                if (bothInstant && !bothHelpful)
                {
                    player.Out.SendMessage("Two instant spells can only be doublebound if both are defensive.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    return;
                }

                if ((bothHarmful || bothHelpful) && !bothInstant)
                {
                    string type = bothHarmful ? "offensive" : "defensive";
                    player.Out.SendMessage($"You cannot bind two {type} spells unless both are instant cast.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    return;
                }

                entry.Spell2 = spell;
                entry.Line2 = line;
                player.Out.SendMessage($"Bound {spell.Name} as spell 2. Doublebind {bindingNumber} complete.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                AwaitingSequenceInput = false;
                SequenceBindingNumber = 0;
                player.Out.SendUpdatePlayerSkills(true);
            }
        }

        public bool RequestCastSpell(
            Spell spell,
            SpellLine spellLine,
            ISpellCastingAbilityHandler spellCastingAbilityHandler = null,
            GameLiving target = null, // Always null for players.
            bool checkLos = true)
        {
            GamePlayer losChecker = checkLos && spell.RequiresLosCheck() ? GetLosChecker(target) : null;
            return RequestCastSpellInternal(spell, spellLine, spellCastingAbilityHandler, target, losChecker);
        }

        protected virtual bool RequestCastSpellInternal(
            Spell spell,
            SpellLine spellLine,
            ISpellCastingAbilityHandler spellCastingAbilityHandler,
            GameLiving target,
            GamePlayer losChecker)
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

                        if (log.IsInfoEnabled)
                        {
                            string mapDump = player.BolsterSpellMap == null
                                ? "<null>"
                                : string.Join(", ", player.BolsterSpellMap.Select(kvp => $"{kvp.Key}->{kvp.Value?.ID}:{kvp.Value?.Name}(L{kvp.Value?.Level})"));

                            log.Info($"[DownLevel] Blocked cast of '{spell.Name}' (ID {spell.ID}, Level {spell.Level}) for {player.Name} " +
                                     $"(real level {player.Level}, DownLevelTo {player.DownLevelTo}). " +
                                     $"BolsterSpellMap has {player.BolsterSpellMap?.Count ?? 0} entries: {mapDump}");
                        }

                        return false;
                    }
                }
            }

            lock (_startSkillRequestsLock)
            {
                if (!_castSpellRequestPool.TryDequeue(out CastSpellRequest request))
                    request = new();

                request.Init(this, spell, spellLine, spellCastingAbilityHandler, target, losChecker);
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

        public void CancelSequenceBinding()
        {
            if (!AwaitingSequenceInput)
                return;

            var bindingNumber = SequenceBindingNumber;
            AwaitingSequenceInput = false;
            SequenceBindingNumber = 0;

            if (bindingNumber > 0)
                CastSequences.Remove(bindingNumber);

            if (Owner is GamePlayer player)
            {
                player.Out.SendMessage("Doublebind cancelled.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendUpdatePlayerSkills(true);
            }
        }

        public void CastDoublebind(int slotNumber)
        {
            if (!CastSequences.TryGetValue(slotNumber, out var entry))
                return;

            GamePlayer player = Owner as GamePlayer;

            if (player != null && Commands.AbstractCommandHandler.IsSpammingCommand(player, $"doublebind{slotNumber}", 200))
                return;

            if (IsCasting)
            {
                SpellHandler currentHandler = SpellHandler;

                if (currentHandler?.Spell.IsFocus == true && currentHandler.CastState is eCastState.Focusing)
                {
                    InterruptCasting(false);
                }
                else if (player != null
                         && entry.Spell1 != null && entry.Spell2 != null
                         && !entry.Spell1.IsInstantCast && !entry.Spell2.IsInstantCast)
                {
                    // Both spells have cast times — only one can be queued without clipping the other.
                    QueueAppropriateDoublebindSpell(player, entry);
                    return;
                }
                // At least one spell is instant or only one spell is bound — safe to fall through.
                // Instants fire immediately during casting; at most one cast-time spell gets queued.
            }

            if (entry.Spell1 != null)
                RequestCastSpell(entry.Spell1, entry.Line1);

            if (entry.Spell2 != null)
            {
                _pendingDoublebind = entry;
                _pendingDoublebindTick = GameLoop.GameLoopTime + 1;
                ServiceObjectStore.Add(this);
            }
        }

        private void QueueAppropriateDoublebindSpell(GamePlayer player, DoublebindEntry entry)
        {
            GameLiving target = player.TargetObject as GameLiving;
            bool targetIsEnemy = target != null && GameServer.ServerRules.IsAllowedToAttack(player, target, true);

            Spell spell;
            SpellLine line;

            if (targetIsEnemy)
            {
                if (entry.Spell1.IsHarmful)
                    (spell, line) = (entry.Spell1, entry.Line1);
                else
                    (spell, line) = (entry.Spell2, entry.Line2);
            }
            else
            {
                if (entry.Spell1.IsHelpful)
                    (spell, line) = (entry.Spell1, entry.Line1);
                else
                    (spell, line) = (entry.Spell2, entry.Line2);
            }

            RequestCastSpell(spell, line);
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

        public Spell FindVisibleDoublebindSpellByInternalId(int internalId)
        {
            foreach (var binding in CastSequences
                         .Where(entry => entry.Value?.Spell1 != null)
                         .OrderBy(entry => entry.Key))
            {
                ushort icon = binding.Value.Spell1?.Icon ?? 1;
                string name = binding.Value.Spell2 != null
                    ? $"{binding.Value.Spell1.Name} / {binding.Value.Spell2.Name}"
                    : binding.Value.Spell1.Name;

                Spell spell = new SequenceSpell(name, 190000 + binding.Key, icon, binding.Key, binding.Key);
                if (spell.InternalID == internalId)
                    return spell;
            }

            return null;
        }

        public void RequestUseAbility(Ability ability)
        {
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
            QueuedSpellHandler = null;
            SpellHandler = null;
        }

        public void ClearUpQueuedSpellHandler()
        {
            QueuedSpellHandler = null;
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
            var activeSpecId = player.SpecIdBeforeSwitching;
            var activeBindings = player.castingComponent.CastSequences
                .Where(sequence => sequence.Value?.Spell1 != null)
                .ToList();
            var activeBindingSlots = activeBindings
                .Select(sequence => sequence.Key)
                .ToHashSet();

            foreach (var existingBinding in existingSequences)
            {
                if (existingBinding.SpecId != activeSpecId)
                    continue;

                if (!activeBindingSlots.Contains(existingBinding.BindingSlot))
                    GameServer.Database.DeleteObject(existingBinding);
            }

            foreach (var sequence in activeBindings)
            {
                try
                {
                    var currentSeq = existingSequences.FirstOrDefault(seq => seq.BindingSlot == sequence.Key && seq.SpecId == activeSpecId)
                                     ?? new DBCharacterXSequenceBinding
                                     {
                                         DOLCharactersObjectId = player.ObjectId,
                                         BindingSlot = sequence.Key,
                                         LastModifiedTime = DateTime.Now,
                                         SpecId = activeSpecId
                                     };
                    bool isNewBinding = currentSeq.DOLCharactersXSequenceBinding_ID == 0;

                    currentSeq.SpecId = activeSpecId;
                    currentSeq.Bind1Skill = sequence.Value.Spell1.ID;
                    currentSeq.Bind1Line = sequence.Value.Line1.Name.TrimEnd('?');
                    currentSeq.Bind1SkillType = (int)sequence.Value.Spell1.SkillType;

                    if (sequence.Value.Spell2 != null)
                    {
                        currentSeq.Bind2Skill = sequence.Value.Spell2.ID;
                        currentSeq.Bind2Line = sequence.Value.Line2.Name.TrimEnd('?');
                        currentSeq.Bind2SkillType = (int)sequence.Value.Spell2.SkillType;
                    }
                    else
                    {
                        currentSeq.Bind2Skill = 0;
                        currentSeq.Bind2Line = null;
                        currentSeq.Bind2SkillType = 0;
                    }

                    currentSeq.Bind3Skill = 0;
                    currentSeq.Bind3Line = null;
                    currentSeq.Bind3SkillType = 0;

                    currentSeq.LastModifiedTime = DateTime.Now;

                    if (isNewBinding)
                        GameServer.Database.AddObject(currentSeq);
                    else
                        GameServer.Database.SaveObject(currentSeq);
                }
                catch (Exception)
                {
                    player.Out.SendMessage($"Error saving doublebind {sequence.Key} and it has been deleted.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    var existingBinding = existingSequences.FirstOrDefault(seq => seq.BindingSlot == sequence.Key && seq.SpecId == activeSpecId);
                    if (existingBinding != null)
                        GameServer.Database.DeleteObject(existingBinding);
                    player.castingComponent.CastSequences.Remove(sequence.Key);
                }
            }
        }

        public void OnPlayerLoadFromDatabase()
        {
            if (Owner is not BTPlayer player)
                return;

            var activeSpecId = player.SpecIdBeforeSwitching;

            var sequences = DOLDB<DBCharacterXSequenceBinding>.SelectObjects(DB.Column("DOLCharactersObjectId").IsEqualTo(player.ObjectId))
                            ?? new List<DBCharacterXSequenceBinding>();

            CastSequences.Clear();

            // Force a fresh snapshot during login load. The non-updating accessors can return
            // a stale cached view if another subsystem touched usable skills earlier in init.
            var listSpellSnap = player.GetAllUsableListSpells(true);
            var skillSnap = player.GetAllUsableSkills(true);
            foreach (var sequence in sequences)
            {
                if (sequence.SpecId != activeSpecId)
                    continue;

                try
                {
                    static string NormalizeLineName(string lineName)
                    {
                        return string.IsNullOrWhiteSpace(lineName) ? null : lineName.TrimEnd('?');
                    }

                    (Spell spell, SpellLine line) resolveSpell(int id, string expectedLineName, int expectedSkillType)
                    {
                        if (id == 0)
                            return (null, null);

                        string normalizedLineName = NormalizeLineName(expectedLineName);
                        List<(Spell spell, SpellLine line)> candidates = new();

                        foreach (var list in listSpellSnap)
                        {
                            foreach (var skill in list.Item2)
                            {
                                if (skill is Spell s && s.ID == id)
                                    candidates.Add((s, list.Item1));
                            }
                        }

                        foreach (var tuple in skillSnap)
                        {
                            if (tuple.Item1 is Spell s && s.ID == id && tuple.Item2 is SpellLine line)
                                candidates.Add((s, line));
                        }

                        if (candidates.Count == 0)
                            return (null, null);

                        return candidates
                            .OrderByDescending(candidate =>
                            {
                                int score = 0;

                                if (candidate.line != null && normalizedLineName != null
                                    && string.Equals(NormalizeLineName(candidate.line.Name), normalizedLineName, StringComparison.Ordinal))
                                {
                                    score += 4;
                                }

                                if (expectedSkillType != 0 && (int)candidate.spell.SkillType == expectedSkillType)
                                    score += 2;

                                return score;
                            })
                            .ThenByDescending(candidate => candidate.spell.Level)
                            .First();
                    }

                    var (spell1, line1) = resolveSpell(sequence.Bind1Skill, sequence.Bind1Line, sequence.Bind1SkillType);
                    var (spell2, line2) = resolveSpell(sequence.Bind2Skill, sequence.Bind2Line, sequence.Bind2SkillType);

                    if ((spell1 != null && IsCharmSpell(spell1, line1)) || (spell2 != null && IsCharmSpell(spell2, line2)))
                    {
                        player.Out.SendMessage($"Doublebind {sequence.BindingSlot} contained a charm spell and has been removed.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        GameServer.Database.DeleteObject(sequence);
                        continue;
                    }

                    if (spell1 != null && line1 != null)
                    {
                        var entry = new DoublebindEntry { Spell1 = spell1, Line1 = line1 };
                        if (spell2 != null && line2 != null)
                        {
                            entry.Spell2 = spell2;
                            entry.Line2 = line2;
                        }
                        player.castingComponent.CastSequences[sequence.BindingSlot] = entry;
                    }
                }
                catch (Exception)
                {
                    player.Out.SendMessage($"Error loading doublebind {sequence.BindingSlot} and it has been deleted.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    GameServer.Database.DeleteObject(sequence);
                }
            }
        }
        

        private static bool IsCharmSpell(Spell spell, SpellLine line)
        {
            return spell.SpellType is eSpellType.Charm && line?.Spec == Specs.Instruments;
        }

        protected virtual bool CanCastSpell()
        {
            return !Owner.IsCrowdControlled && !Owner.IsSilenced;
        }

        private static bool IsMatchingInstrument(DbInventoryItem item, int instrumentRequirement)
        {
            return item != null
                && item.Object_Type == (int)eObjectType.Instrument
                && (item.DPS_AF == 4 || item.DPS_AF == instrumentRequirement);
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
            // Respect the instrument the player is already actively holding.
            if (IsMatchingInstrument(player.ActiveWeapon, instrumentRequirement))
                return true;

            // Check if the player already has the correct instrument equipped in ranged slot
            var currentRangedWeapon = player.Inventory.GetItem(eInventorySlot.DistanceWeapon);
            if (IsMatchingInstrument(currentRangedWeapon, instrumentRequirement))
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
            if (IsMatchingInstrument(currentTwoHandedItem, instrumentRequirement))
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
                if (IsMatchingInstrument(item, instrumentRequirement))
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
            if (!CastSequences.Any())
                return;

            if (Owner is not BTPlayer player)
                return;

            bool changed = false;
            var spellsByType = new Dictionary<eSpellType, List<Spell>>();

            if (player.CharacterClass.ClassType == eClassType.ListCaster)
            {
                foreach (var spellLine in player.GetAllUsableListSpells())
                {
                    foreach (var skill in spellLine.Item2)
                    {
                        if (skill is Spell listCasterSpell)
                        {
                            if (spellsByType.TryGetValue(listCasterSpell.SpellType, out var spellList))
                                spellList.Add(listCasterSpell);
                            else
                                spellsByType[listCasterSpell.SpellType] = [listCasterSpell];
                        }
                    }
                }
            }

            foreach (var tuple in player.GetAllUsableSkills())
            {
                if (tuple.Item1 is Spell spell)
                {
                    if (spellsByType.TryGetValue(spell.SpellType, out var spellList))
                        spellList.Add(spell);
                    else
                        spellsByType[spell.SpellType] = [spell];
                }
            }

            HashSet<int> toRemove = new();
            foreach (var kvp in CastSequences)
            {
                var entry = kvp.Value;
                if (entry == null) continue;

                var newSpell1 = TryUpgradeSpell(entry.Spell1, spellsByType);
                var newSpell2 = TryUpgradeSpell(entry.Spell2, spellsByType);

                if (newSpell1 == null && entry.Spell1 != null)
                {
                    player.Out.SendMessage($"You no longer have {entry.Spell1.Name} and a replacement cannot be found. Doublebind {kvp.Key} removed.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    toRemove.Add(kvp.Key);
                    continue;
                }

                if (newSpell2 == null && entry.Spell2 != null)
                {
                    player.Out.SendMessage($"You no longer have {entry.Spell2.Name} and a replacement cannot be found. Doublebind {kvp.Key} removed.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    toRemove.Add(kvp.Key);
                    continue;
                }

                if (newSpell1 != null && newSpell1 != entry.Spell1)
                {
                    player.Out.SendMessage($"Doublebind {kvp.Key}: Replaced {entry.Spell1.Name} with {newSpell1.Name}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    entry.Spell1 = newSpell1;
                    changed = true;
                }

                if (newSpell2 != null && newSpell2 != entry.Spell2)
                {
                    player.Out.SendMessage($"Doublebind {kvp.Key}: Replaced {entry.Spell2.Name} with {newSpell2.Name}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    entry.Spell2 = newSpell2;
                    changed = true;
                }
            }

            foreach (var key in toRemove)
            {
                CastSequences.Remove(key);
                changed = true;
            }

            if (changed)
                player.Out.SendUpdatePlayerSkills(true);
        }

        private Spell TryUpgradeSpell(Spell spell, Dictionary<eSpellType, List<Spell>> spellsByType)
        {
            if (spell == null)
                return null;

            if (!spellsByType.TryGetValue(spell.SpellType, out var candidates))
                return null;

            var sorted = candidates.OrderByDescending(s => s.Level);
            foreach (var candidate in sorted)
            {
                if (candidate.ID == spell.ID)
                    return spell;

                if (candidate.Group == spell.Group && candidate.SharedTimerGroup == spell.SharedTimerGroup)
                    return candidate;
            }

            return null;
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

            public void Init(CastingComponent castingComponent, Spell spell, SpellLine spellLine, ISpellCastingAbilityHandler spellCastingAbilityHandler, GameLiving target, GamePlayer losChecker)
            {
                Init(castingComponent);
                Spell = spell;
                SpellLine = spellLine;
                SpellCastingAbilityHandler = spellCastingAbilityHandler;
                Target = target;
                LosChecker = losChecker;
            }

            public override void ResetAndReturn()
            {
                Spell = null;
                SpellLine = null;
                SpellCastingAbilityHandler = null;
                Target = null;
                LosChecker = null;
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

    public class DoublebindEntry
    {
        public Spell Spell1 { get; set; }
        public SpellLine Line1 { get; set; }
        public Spell Spell2 { get; set; }
        public SpellLine Line2 { get; set; }
    }
}
