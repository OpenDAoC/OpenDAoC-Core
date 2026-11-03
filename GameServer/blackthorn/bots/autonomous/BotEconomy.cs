using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Http;
using System.Numerics;
using System.Threading.Tasks;
using System.Threading;
using DOL.Database;
using DOL.GS.GameEvents;
using DOL.GS.Scripts;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using CraftRecipeDto = DOL.GS.Bots.BotCraftRecipe;

namespace DOL.GS.Bots
{
    /// <summary>One player's paced workshop visit. Only the game loop reads player state;
    /// launcher requests run asynchronously and all mutations use ordinary player routes.</summary>
    public sealed partial class BotEconomy
    {
        private const string MarketSearchResultsProperty = "MARKET_SEARCH_RESULTS";
        private enum Step { Mail, Orders, Vault, Equip, Profession, Recipes, OpenOrders,
            Fulfill, Market, Buy, PurchaseMail, List, Salvage, Sell, Enhance, EnhanceComplete, SelectRecipe, Ingredients,
            Craft, WaitCraft, Finish }
        private readonly BotPlayer _bot;
        private Step _step;
        private Task<BotQuestClient.ActionResponse> _pending;
        private Action<JObject> _completed;
        private long _nextAction, _visitUntil, _nextVisit, _timedUntil;
        private long _purseAtStart, _visitBudget;
        private JObject _orders;
        private readonly List<CraftRecipeDto> _recipes = new();
        private CraftRecipeDto _recipe;
        private JToken _assignment;
        private List<BuyCraftIngredientsDtoIngredient> _missing;
        private List<BuyCraftIngredientsDtoIngredient> _supplierItems;
        private DbInventoryItem _purchase;
        private string _approval;
        private long _approvalUntil;
        private BotEconomy _approvalProvider;
        private int _enhancements, _enhancementsReceived;
        private int _craftedBefore, _combines, _equips, _listings, _sales, _enhancementAttempts;
        private readonly HashSet<string> _attemptedItems = new(StringComparer.Ordinal);
        private readonly HashSet<string> _bidIds = new(StringComparer.Ordinal);
        private readonly HashSet<string> _reservedIds = new(StringComparer.Ordinal);
        private readonly HashSet<string> _ingredientIds = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<BotPlayer> _enhancementCandidates = new();
        private BotPlayer _requestedBy;
        private eCraftingSkill _catalogSkill;
        private bool _visiting;
        private bool _shopped;
        private bool _mailDeferred;
        private bool _prepared;
        private int _batchRemaining;
        private bool _dedicatedCleanupAttempted;
        private bool Dedicated => _bot?.Party?.IsDedicatedCrafter == true;
        private string _finishReason = "workshop visit finished";
        private int _vaultPage;
        private string _path;

        // A craft's recipe list is server data, the same for every bot of a realm: about 0.5 MB of JSON,
        // fetched and parsed by each crafter several times a minute and held through its visit. One bot
        // fetches it through the real route and the others read that copy for ten minutes. Keyed by the
        // API address too, so a test server's own recipes are never mixed with another's.
        private static readonly ConcurrentDictionary<(Uri Api, eCraftingSkill Skill, eRealm Realm), (IReadOnlyList<CraftRecipeDto> Recipes, long At)> SharedRecipes = new();
        internal const long SharedRecipesMilliseconds = 10 * 60_000;

        internal BotEconomy(BotPlayer bot) { _bot = bot; }
        public BotEconomyRole Role { get; set; }
        public eCraftingSkill? PreferredProfession { get; set; }
        public eCraftingSkill Profession => BotEconomyPolicy.IsProfession(_bot.CraftingPrimarySkill)
            ? _bot.CraftingPrimarySkill : PreferredProfession.HasValue && BotEconomyPolicy.IsProfession(PreferredProfession.Value)
                ? PreferredProfession.Value : BotEconomyPolicy.ProfessionFor(_bot.InternalID);
        public string Status { get; private set; } = "waiting for a town visit";
        public int Requests { get; private set; }
        public int Failures { get; private set; }
        public int Crafted { get; private set; }
        public int Purchases { get; private set; }
        public int Listed { get; private set; }
        public int OrdersFulfilled { get; private set; }
        public int VisitsStarted { get; private set; }
        public int VisitsCompleted { get; private set; }
        public int VisitsInterrupted { get; private set; }
        public int MissingStations { get; private set; }
        public int MissingSuppliers { get; private set; }
        public int FacilityTimeouts { get; private set; }
        public string LastVisitResult { get; private set; } = "no workshop visit yet";
        public string LastFailedAction { get; private set; } = "none";
        internal long NextVisitAt => _nextVisit;
        public int Enhancements => Volatile.Read(ref _enhancements);
        public int EnhancementsReceived => Volatile.Read(ref _enhancementsReceived);
        public bool Busy => _visiting || _pending != null || GameLoop.GameLoopTime < _approvalUntil;
        internal bool WaitingForEnhancement => GameLoop.GameLoopTime < _approvalUntil;
        internal long AvailableBudget => Math.Max(0, Math.Min(BotEconomyPolicy.Budget(_bot.GetCurrentMoney(), _bot.Level),
            _visitBudget - Math.Max(0, _purseAtStart - _bot.GetCurrentMoney())));
        internal bool WantsVisit(long now) => Role != BotEconomyRole.Off && now >= _nextVisit
            && DOL.GS.API.ApiHost.algorithm != null && (_bot.GetCurrentMoney() > 200
                || _bot.Inventory.CountSlots(false, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) < 5);

        internal void Initialize()
        {
            Role = BotEconomyPolicy.IsProfession(_bot.CraftingPrimarySkill)
                ? BotEconomyRole.Crafter : BotEconomyPolicy.RoleFor(_bot.InternalID);
            // Spread the first errands without requiring a full repeat cooldown after every restart.
            _nextVisit = GameLoop.GameLoopTime + BotEconomyPolicy.FirstVisitDelay(_bot.InternalID);
        }
        internal void ConfigureDedicated(eCraftingSkill profession)
        {
            Role = BotEconomyRole.Crafter;
            PreferredProfession = BotEconomyPolicy.IsProfession(profession) ? profession : BotEconomyPolicy.ProfessionFor(_bot.InternalID);
            _nextVisit = GameLoop.GameLoopTime;
        }
        internal void Begin(long now)
        {
            if (_visiting || _pending != null || Role == BotEconomyRole.Off || !_bot.QuestClient.Enabled) return;
            _visiting = true;
            VisitsStarted++;
            _finishReason = "workshop visit finished";
            _step = Step.Mail;
            _visitUntil = now + (Dedicated ? BotEconomyPolicy.DedicatedCycleDuration : BotEconomyPolicy.VisitDuration);
            _nextAction = now + Util.Random(0, 2000);
            _purseAtStart = _bot.GetCurrentMoney();
            _visitBudget = BotEconomyPolicy.Budget(_purseAtStart, _bot.Level);
            _orders = null; _recipe = null; _assignment = null; _purchase = null;
            _shopped = _mailDeferred = _prepared = false; _batchRemaining = 0; _vaultPage = 0; _destination = null; _vaultItem = null;
            _recipes.Clear(); _attemptedItems.Clear(); _bidIds.Clear(); _reservedIds.Clear();
            _rejectedRecipes.Clear();
            _combines = _equips = _listings = _sales = _enhancementAttempts = 0;
            _dedicatedCleanupAttempted = false;
        }

        internal void Tick(long now, bool canWork, bool enabled = true)
        {
            if (_pending != null)
            {
                if (!_pending.IsCompleted) return;
                Task<BotQuestClient.ActionResponse> task = _pending;
                _pending = null;
                try
                {
                    BotQuestClient.ActionResponse reply = task.GetAwaiter().GetResult();
                    JObject response = reply.Json;
                    if (_path == "enhance/preview")
                    {
                        if (!string.IsNullOrEmpty((string)response["error"]) || !string.IsNullOrEmpty((string)response["Error"]))
                        { _step = Step.Enhance; _completed = null; return; }
                    }
                    else if (reply.Success != true)
                    {
                        Failures++; LastFailedAction = _path + " rejected";
                        // These optional actions can fail after partial mail collection,
                        // or because another player bought the market offer first. Continue
                        // from current inventory/money without repeating the mutation.
                        if (reply.Success == false && ContinueRejectedOptionalAction()) { _completed = null; return; }
                        End(now, "action rejected: " + _path + "; reconcile next visit"); return;
                    }
                    if (_path == "craft/recipes")
                    {
                        List<CraftRecipeDto> recipes = reply.Catalog.recipes?.recipes;
                        if (recipes is { Count: > 0 } && _bot.QuestClient.Address is Uri api)
                            SharedRecipes[(api, _catalogSkill, _bot.Realm)] = (recipes, now);
                        ReadRecipes(recipes);
                    }
                    else _completed?.Invoke(response);
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
                {
                    Failures++;
                    LastFailedAction = _path + " unavailable";
                    End(now, "API unavailable; reconcile next visit");
                }
                finally
                {
                    _bot?.QuestClient?.ReleaseAction(task);
                    _completed = null;
                    if (!_visiting) ClearVisitData();
                }
            }
            if (!enabled || Role == BotEconomyRole.Off || !_bot.IsAlive || _bot.InCombat || now < _nextAction) return;
            if (_approval != null && now >= _approvalUntil)
            {
                _approval = null;
                _approvalUntil = 0;
                _approvalProvider = null;
            }
            if (_approval != null && now < _approvalUntil)
            {
                string approval = _approval;
                BotEconomy provider = _approvalProvider;
                if (Send("enhance/request/accept", new { requestId = approval }, now, r =>
                {
                    provider?.RecordEnhancement(this);
                    _approvalProvider = null;
                    _approvalUntil = 0;
                }))
                    _approval = null;
                return;
            }
            if (!canWork || !_visiting) return;
            if (now >= _visitUntil) { End(now, "workshop time budget reached", completed: true); return; }
            if (_bot.IsCrafting || _bot.IsSalvagingOrRepairing || _bot.CraftTimer?.IsAlive == true || now < _timedUntil) return;

            switch (_step)
            {
                case Step.Mail:
                    Step afterMail = Dedicated ? Step.Profession : Step.Orders;
                    if (!HasBackpackSpace()) { _mailDeferred = true; _step = afterMail; break; }
                    Next("mail/claim-all", new { }, afterMail, now);
                    break;
                case Step.Orders:
                    Next("craft/order/myOrders", new { }, Step.Vault, now, r =>
                    {
                        _orders = r;
                        foreach (JToken bid in r["myBids"] ?? new JArray())
                        {
                            _bidIds.Add((string)bid["orderId"] ?? "");
                            _reservedIds.Add((string)bid["itemIdNb"] ?? "");
                        }
                        foreach (JToken order in r["assignedToMe"] ?? new JArray()) _reservedIds.Add((string)order["itemIdNb"] ?? "");
                    });
                    break;
                case Step.Vault:
                    // Craft orders normally arrive in the account vault. Fetch through its ordinary
                    // API and walk to a keeper before requesting the inventory transfer.
                    Next(_vaultPage == 0 ? "inventory/vault?type=account1" : "inventory/vault?type=account2", null, Step.Equip, now, ReadVault);
                    break;
                case Step.Equip:
                    if (_vaultItem != null) { RetrieveVault(now); break; }
                    if (!EquipUpgrade(now)) _step = _prepared ? (Dedicated ? Step.List : Step.Fulfill) : Step.Profession;
                    break;
                case Step.Profession:
                    if (Role == BotEconomyRole.Crafter && !BotEconomyPolicy.IsProfession(_bot.CraftingPrimarySkill))
                        Next("choose-craft-skill", new { craftSkill = Profession }, Step.Recipes, now);
                    else _step = Step.Recipes;
                    break;
                case Step.Recipes:
                    _catalogSkill = TrainingSkill != eCraftingSkill.NoCrafting ? TrainingSkill : Role == BotEconomyRole.Crafter ? Profession : DesiredCraft();
                    Step afterRecipes = Dedicated || TrainingSkill != eCraftingSkill.NoCrafting ? Step.SelectRecipe : Step.OpenOrders;
                    if (_bot.QuestClient.Address is Uri sharedApi && SharedRecipes.TryGetValue((sharedApi, _catalogSkill, _bot.Realm), out var shared)
                        && now - shared.At < SharedRecipesMilliseconds)
                    {
                        ReadRecipes(shared.Recipes);
                        _step = afterRecipes;
                        break;
                    }
                    Next("craft/recipes", new { type = (int)_catalogSkill, realm = (int)_bot.Realm }, afterRecipes, now);
                    break;
                case Step.OpenOrders:
                    if (Role == BotEconomyRole.Crafter)
                        Next("craft/order/list", new { requiredCraftSkill = (int)Profession }, Step.Fulfill, now, ReadOpenOrders);
                    else if (!AcceptBid(now)) _step = Step.Fulfill;
                    break;
                case Step.Fulfill:
                    if (!Fulfill(now)) _step = Step.Market;
                    break;
                case Step.Market:
                    if (_shopped || AvailableBudget <= 0 || !HasBackpackSpace()) { _step = Step.List; break; }
                    Next("searchmarket", new MarketSearchDto { searchTerm = "", searchType = "items", realm = (int)_bot.Realm,
                        useableOnly = true, maxLevel = Math.Min(50, _bot.Level + 5),
                        maxPrice = (int)(Math.Min(int.MaxValue, AvailableBudget) * 100 / (100L + Math.Max(0, ServerProperties.Properties.MARKET_FEE_PERCENT))),
                        sortBy = "price", sortByDirection = "asc" }, Step.Buy, now, ReadMarket);
                    break;
                case Step.Buy:
                    _shopped = true;
                    if (_purchase != null && BotEconomyPolicy.PriceWithFee(_purchase.SellPrice, Math.Max(0, ServerProperties.Properties.MARKET_FEE_PERCENT)) <= AvailableBudget)
                        Next("market/buy", new { objectId = _purchase.ObjectId, price = _purchase.SellPrice, ownerLot = _purchase.OwnerLot }, Step.PurchaseMail, now,
                            r => { Purchases++; _bot.TempProperties.RemoveProperty(MarketSearchResultsProperty); });
                    else
                    {
                        _bot.TempProperties.RemoveProperty(MarketSearchResultsProperty);
                        _step = Step.List;
                    }
                    break;
                case Step.PurchaseMail:
                    Next("mail/claim-all", new { }, Step.List, now, r => EquipAfterPurchase());
                    break;
                case Step.List:
                    if (!ListSurplus(now)) _step = Step.Salvage;
                    break;
                case Step.Salvage:
                    if (!Salvage(now)) _step = Step.Sell;
                    break;
                case Step.Sell:
                    if (!SellJunk(now))
                    {
                        if (_mailDeferred && HasBackpackSpace())
                        {
                            if (Next("mail/claim-all", new { }, Step.Equip, now)) _mailDeferred = false;
                        }
                        else _step = Dedicated ? Step.SelectRecipe : Step.Enhance;
                    }
                    break;
                case Step.Enhance:
                    if (!Enhance(now)) _step = Step.SelectRecipe;
                    break;
                case Step.EnhanceComplete:
                    Next("enhance/complete", new { player = _enhancementTarget.Name, itemId = _enhancementItem.ObjectId,
                        craftSkillValue = Profession }, Step.SelectRecipe, now, r =>
                    {
                        if (r.Value<bool?>("pendingApproval") == true)
                        {
                            _enhancementTarget.Economy.Approve((string)r["requestId"], now, this);
                            _timedUntil = now + 10_000;
                        }
                        else RecordEnhancement(_enhancementTarget.Economy);
                    });
                    break;
                case Step.SelectRecipe:
                    int limit = Dedicated ? BotEconomyPolicy.DedicatedMaximumCombines : BotEconomyPolicy.MaximumCombines;
                    if (Role == BotEconomyRole.Crafter && _combines < limit)
                    {
                        _recipe = SelectRecipe();
                        if (_recipe != null && !EnsureRecipeSkills(_recipe)) break;
                        if (TrainingSkill != eCraftingSkill.NoCrafting && _bot.GetCraftingSkillValue(TrainingSkill) >= TrainingTarget)
                        { FinishTraining(); break; }
                        _batchRemaining = _recipe == null ? 0 : BotEconomyPolicy.PlanBatch(_bot, _recipe, AvailableBudget,
                            _assignment == null || TrainingSkill != eCraftingSkill.NoCrafting ? limit - _combines : 1, keepMobile: Dedicated);
                        _step = _batchRemaining == 0 ? Step.Finish : Step.Ingredients;
                        if (Dedicated && _recipe != null && _batchRemaining == 0 && !_dedicatedCleanupAttempted)
                        {
                            _dedicatedCleanupAttempted = true;
                            _equips = _listings = _sales = 0; _attemptedItems.Clear();
                            _step = Step.Equip;
                        }
                        if (_batchRemaining == 0) _finishReason = _recipe == null
                            ? "no affordable eligible recipe" : "no room, carrying capacity or budget for a crafting batch";
                    }
                    else if (Role == BotEconomyRole.Adventurer && !HasPlacedOrder() && TryOrderUpgrade(now)) { }
                    else { _step = Step.Finish; if (Role == BotEconomyRole.Crafter) _finishReason = "combine limit reached"; }
                    break;
                case Step.Ingredients:
                    if (!BotEconomyPolicy.TryIngredients(_bot, _recipe, AvailableBudget, out _missing, out _, _batchRemaining)) { _step = Step.Finish; break; }
                    if (_missing.Count == 0) { _step = Step.Craft; break; }
                    if (AtIngredientMerchant(_missing, now))
                        Next("merchant/buy-ingredients", new { ingredients = _supplierItems }, Step.Ingredients, now);
                    break;
                case Step.Craft:
                    if (!EnsureRecipeSkills(_recipe)) break;
                    if (!AtStation(_catalogSkill, now)) break;
                    _craftedBefore = BotEconomyPolicy.Count(_bot, _recipe.id_nb);
                    Next("craft-queue", new { retry = false, queue = new[] { new { id_nb = _recipe.id_nb, crafting_skill_type = (int)_catalogSkill } } }, Step.WaitCraft, now,
                        r =>
                        {
                            if (r.Value<bool?>("crafting") == false)
                            {
                                _rejectedRecipes.Add((_catalogSkill, _recipe.id_nb)); _batchRemaining = 0; _step = Step.SelectRecipe;
                                Failures++; LastFailedAction = "craft-queue did not start";
                                return;
                            }
                            _combines++; _batchRemaining--; _timedUntil = now + 1000;
                        });
                    break;
                case Step.WaitCraft:
                    if (BotEconomyPolicy.Count(_bot, _recipe.id_nb) > _craftedBefore)
                    { Crafted++; _dedicatedCleanupAttempted = false; }
                    // Keep working through the bought materials at the station. Do not
                    // walk back to a supplier or reload the entire workshop between items.
                    if (TrainingSkill != eCraftingSkill.NoCrafting && _bot.GetCraftingSkillValue(TrainingSkill) >= TrainingTarget)
                    { FinishTraining(); break; }
                    _step = _batchRemaining > 0 && HasBackpackSpace() ? Step.Craft : Dedicated || TrainingSkill != eCraftingSkill.NoCrafting ? Step.SelectRecipe : Step.Equip;
                    // Complete an assignment before listing any surplus from this combine.
                    if (_assignment != null && TrainingSkill == eCraftingSkill.NoCrafting) _step = Step.Fulfill;
                    break;
                case Step.Finish:
                    if (_requestedBy != null && _enhancementAttempts < 3) { _step = Step.Enhance; break; }
                    End(now, _finishReason, completed: true);
                    break;
            }
        }

        private bool Send(string path, object body, long now, Action<JObject> completed = null)
        {
            if (!_bot.QuestClient.TryAction(_bot, path, body, out Task<BotQuestClient.ActionResponse> task))
            {
                // A full bot request budget is expected under a large roster. Avoid retrying the
                // same workshop step every brain tick while the transport is saturated.
                _nextAction = Math.Max(_nextAction, now + 1000);
                return false;
            }
            _pending = task; _completed = completed; _path = path; Requests++;
            Status = path; _nextAction = now + 1500 + Util.Random(0, 1000);
            return true;
        }
        private void ReadRecipes(IReadOnlyList<CraftRecipeDto> recipes)
        {
            BotEconomyPolicy.ReadRecipes(recipes, Role, _bot.GetCraftingSkillValue(_catalogSkill),
                _bot.Level, _reservedIds, _recipes, _ingredientIds);
            _prepared = true;
        }
        private bool HasBackpackSpace() => _bot.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) != eInventorySlot.Invalid;
        private bool ContinueRejectedOptionalAction()
        {
            if (_path == "mail/claim-all")
            {
                if (_step == Step.Orders || (!_prepared && _step == Step.Profession)) _mailDeferred = true;
                else { _mailDeferred = false; _step = Step.Equip; }
                Status = "mail not fully collected; continuing workshop";
                return true;
            }
            if (_path == "market/buy")
            {
                _purchase = null;
                _bot.TempProperties.RemoveProperty(MarketSearchResultsProperty);
                // Step.PurchaseMail already follows the attempted purchase. A single
                // mail/inventory reconciliation also handles a partial server result.
                Status = "market offer unavailable; continuing workshop";
                return true;
            }
            return false;
        }
        private bool Next(string path, object body, Step next, long now, Action<JObject> completed = null)
        {
            if (!Send(path, body, now, completed)) return false;
            _step = next; return true;
        }
        private void End(long now, string reason, bool completed = false)
        {
            if (_visiting)
            {
                LastVisitResult = reason;
                if (completed) VisitsCompleted++;
            }
            _visiting = false; _destination = null; Status = reason;
            // An in-flight mutation must still be observed/reconciled. Its normal completion
            // path clears this state once it has consumed the reply, including early returns.
            if (_pending == null) ClearVisitData();
            _nextVisit = now + (Dedicated ? BotEconomyPolicy.DedicatedRetryDelay : BotEconomyPolicy.VisitInterval + Util.Random(0, 120_000));
        }

        private void ClearVisitData()
        {
            _orders = null;
            _openOrders = null;
            _assignment = null;
            _recipe = null;
            _missing = null;
            _supplierItems = null;
            _purchase = null;
            _vaultItem = null;
            _completed = null;
            _recipes.Clear();
            _recipes.TrimExcess();
            _enhancementCandidates.Clear();
            _enhancementCandidates.TrimExcess();
            _attemptedItems.Clear();
            _attemptedItems.TrimExcess();
            _bidIds.Clear();
            _bidIds.TrimExcess();
            _reservedIds.Clear();
            _reservedIds.TrimExcess();
            _ingredientIds.Clear();
            _ingredientIds.TrimExcess();
            _rejectedRecipes.Clear();
            _rejectedRecipes.TrimExcess();
            _requestedBy = null;
            _enhancementTarget = null;
            _enhancementItem = null;
            _bot?.TempProperties.RemoveProperty(MarketSearchResultsProperty);
        }
        /// <summary>Breaks bot-to-bot and response-state references when the bot leaves the world.</summary>
        internal void Stop()
        {
            _visiting = false;
            _pending = null;
            _destination = null;
            _path = null;
            _step = default;
            _completed = null;
            _approval = null;
            _approvalUntil = 0;
            _approvalProvider = null;
            _requestedBy = null;
            _enhancementTarget = null;
            _enhancementItem = null;
            ClearVisitData();
        }
        internal void StopVisit(long now)
        {
            if (!_visiting) return;
            VisitsInterrupted++;
            End(now, "town visit interrupted; reconcile next visit");
        }
        internal void Approve(string id, long now, BotEconomy provider)
        {
            if (now < _approvalUntil || (_pending != null && _path == "enhance/request/accept")) return;
            _approval = id; _approvalUntil = now + 20_000; _approvalProvider = provider;
        }

        internal void RecordEnhancement(BotEconomy recipient)
        {
            Interlocked.Increment(ref _enhancements);
            Interlocked.Increment(ref recipient._enhancementsReceived);
        }

        private bool EquipUpgrade(long now)
        {
            if (_equips >= 4) return false;
            foreach (DbInventoryItem item in _bot.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (_attemptedItems.Contains(item.ObjectId) || IsReserved(item) || _bot.UpgradeFor(item).Gain <= 0) continue;
                if (!Send("move-item-from-inventory", new[] { new { objectId = item.ObjectId,
                    slot = (int)_bot.UpgradeFor(item).Slot, count = item.Count } }, now)) return true;
                _attemptedItems.Add(item.ObjectId); _equips++; return true;
            }
            return false;
        }
        private void EquipAfterPurchase() { _step = Step.Equip; _purchase = null; }
        private eCraftingSkill DesiredCraft()
        {
            DbInventoryItem weakest = null;
            foreach (DbInventoryItem item in _bot.Inventory.GetItemRange(eInventorySlot.RightHandWeapon, eInventorySlot.Mythical))
                if (weakest == null || BotPlayer.GearScore(item) < BotPlayer.GearScore(weakest)) weakest = item;
            eCraftingSkill skill = weakest == null ? eCraftingSkill.WeaponCrafting : CraftingMgr.GetCraftingSkill(weakest);
            return BotEconomyPolicy.IsProfession(skill) ? skill : eCraftingSkill.WeaponCrafting;
        }
        private void ReadMarket(JObject response)
        {
            _purchase = null;
            if (response["items"] is not JArray offers) return;
            List<DbInventoryItem> cached = _bot.TempProperties.GetProperty<List<DbInventoryItem>>(MarketSearchResultsProperty);
            if (cached == null) return;
            double best = 0;
            foreach (JToken offer in offers)
            {
                string id = (string)offer["objectId"];
                foreach (DbInventoryItem item in cached)
                {
                    if (item.ObjectId != id || item.OwnerID == _bot.InternalID || item.OwnerID == _bot.InternalID + "-forsale") continue;
                    long price = BotEconomyPolicy.PriceWithFee(item.SellPrice, Math.Max(0, ServerProperties.Properties.MARKET_FEE_PERCENT));
                    int gain = _bot.UpgradeFor(item).Gain;
                    if (gain <= 0 || price > AvailableBudget) continue;
                    double value = (double)gain / price;
                    if (value > best) { best = value; _purchase = item; }
                }
            }
            if (_purchase == null)
                _bot.TempProperties.RemoveProperty(MarketSearchResultsProperty);
        }
        private bool IsReserved(DbInventoryItem item)
        {
            foreach (string id in _reservedIds) if (BotEconomyPolicy.MatchesId(item.Id_nb, id)) return true;
            return false;
        }
        private bool ListSurplus(long now)
        {
            if (_listings >= 2 || _bot.GetCurrentMoney() < 100) return false;
            int listed = 0;
            foreach (DbInventoryItem item in MarketCache.SearchItems(new ItemQuery(Owner: _bot.InternalID + "-forsale"))) listed++;
            if (listed >= BotEconomyPolicy.MaximumListings) return false;
            foreach (DbInventoryItem item in _bot.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (!CanDispose(item) || _attemptedItems.Contains(item.ObjectId) || item.Price <= 0 || (!item.IsCrafted && BotPlayer.GearScore(item) < 40)) continue;
                int price = (int)Math.Clamp(item.Price * 2L, 1, int.MaxValue);
                if (!Send("market/list", new { objectId = item.ObjectId, price }, now, r => Listed++)) return true;
                _attemptedItems.Add(item.ObjectId); _listings++; return true;
            }
            return false;
        }
        private bool CanDispose(DbInventoryItem item) => item != null && item.IsTradable && !item.IsLocked && !QuestItemProtection.IsProtected(item)
            && !IsReserved(item) && _bot.UpgradeFor(item).Gain <= 0 && !IsIngredient(item.Id_nb)
            && ((Dedicated && item.IsCrafted) || GlobalConstants.IsWeapon(item.Object_Type) || item.Item_Type is >= (int)eInventorySlot.HeadArmor and <= (int)eInventorySlot.Mythical);
        private bool IsIngredient(string id) => id != null && _ingredientIds.Contains(id);
        private bool Salvage(long now)
        {
            if (Role != BotEconomyRole.Crafter) return false;
            foreach (DbInventoryItem item in _bot.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (!CanDispose(item) || _attemptedItems.Contains(item.ObjectId)
                    || (Dedicated && CraftingMgr.GetSecondaryCraftingSkillToWorkOnItem(item) == eCraftingSkill.NoCrafting)) continue;
                if (!Send("salvage-items", new { objectIds = new[] { item.ObjectId } }, now, r => _timedUntil = now + 1000)) return true;
                _attemptedItems.Add(item.ObjectId);
                // Lighten existing overloaded stock at the station before walking
                // to a merchant. Native timers and attempted-item tracking apply.
                _step = Dedicated && _bot.IsEncumbered ? Step.Salvage : Step.Sell;
                return true;
            }
            return false;
        }
        private bool Enhance(long now)
        {
            if (Role == BotEconomyRole.Adventurer)
            {
                foreach (GamePlayer player in _bot.GetPlayersInRadius(450))
                {
                    if (player is not BotPlayer crafter || crafter == _bot || crafter.Realm != _bot.Realm
                        || crafter.Economy.Role != BotEconomyRole.Crafter || !crafter.Economy._visiting
                        || crafter.Economy._requestedBy != null || crafter.InCombat) continue;
                    crafter.Economy._requestedBy = _bot;
                    Status = "requested an enhancement from " + crafter.Name;
                    break;
                }
                return false;
            }
            if (Role != BotEconomyRole.Crafter || !BotEconomyPolicy.IsProfession(_bot.CraftingPrimarySkill) || _enhancementAttempts >= 3) return false;
            _enhancementCandidates.Clear();
            if (_requestedBy != null) _enhancementCandidates.Add(_requestedBy);
            for (int pass = 0; pass < 2; pass++)
                foreach (BotPlayer target in _bot.Party.Members)
                    if (target != _requestedBy && (pass == 0) == (target.Economy.Role == BotEconomyRole.Adventurer)) _enhancementCandidates.Add(target);
            _requestedBy = null;
            foreach (BotPlayer target in _enhancementCandidates)
            {
                if (!target.IsAlive || target.InCombat || !target.IsWithinRadius(_bot, 450)) continue;
                foreach (DbInventoryItem item in target.Inventory.GetItemRange(eInventorySlot.RightHandWeapon, eInventorySlot.Mythical))
                {
                    if (item.Level >= 49 || item.Level > target.Level + 10 || _attemptedItems.Contains(item.ObjectId)
                        || !AbstractCraftingSkill.IsEnhancementSkill(Profession)) continue;
                    if (item is GameInventoryItem existing && existing.ItemData?.BaseEnhancementType > 0) continue;
                    if (!Send("enhance/preview", new { player = target.Name, itemId = item.ObjectId }, now, response =>
                    {
                        // Preview uses Error/Preview rather than the usual success wrapper.
                        _enhancementTarget = target; _enhancementItem = item;
                    })) return true;
                    _attemptedItems.Add(item.ObjectId); _enhancementAttempts++; _step = Step.EnhanceComplete; return true;
                }
            }
            return false;
        }
        private BotPlayer _enhancementTarget;
        private DbInventoryItem _enhancementItem;

        private bool SellJunk(long now)
        {
            if (_sales >= 5) return false;
            DbInventoryItem junk = null;
            foreach (DbInventoryItem item in _bot.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                if (item.IsTradable && !item.IsLocked && !QuestItemProtection.IsProtected(item) && item.Price > 0
                    && (!IsIngredient(item.Id_nb) || (Dedicated && _dedicatedCleanupAttempted))
                    && !IsReserved(item) && !_attemptedItems.Contains(item.ObjectId)
                    && _bot.UpgradeFor(item).Gain <= 0)
                { junk = item; break; }
            if (junk == null) return false;
            foreach (GameNPC npc in _bot.GetNPCsInRadius(6000))
            {
                if (npc is not GameMerchant merchant || !merchant.IsAlive) continue;
                if (!_bot.IsWithinRadius(merchant, WorldMgr.INTERACT_DISTANCE)) { GoTo(merchant, now); return true; }
                merchant.OnPlayerSell(_bot, junk);
                _attemptedItems.Add(junk.ObjectId); _sales++;
                _nextAction = now + 2000;
                Status = "selling surplus to a merchant";
                return true;
            }
            return false;
        }

        private CraftRecipeDto SelectRecipe()
        {
            CraftRecipeDto best = null;
            int bestRank = int.MinValue;
            int skill = _bot.GetCraftingSkillValue(_catalogSkill);
            foreach (CraftRecipeDto recipe in _recipes)
            {
                if (_rejectedRecipes.Contains((_catalogSkill, recipe.id_nb))) continue;
                if (_assignment != null && TrainingSkill == eCraftingSkill.NoCrafting && !BotEconomyPolicy.MatchesId(recipe.id_nb, (string)_assignment["itemIdNb"])) continue;
                if (recipe.skill > skill + BotEconomyPolicy.RecipeSkillLead || (_assignment == null && recipe.skill < Math.Max(0, skill - 30))) continue;
                if (!BotEconomyPolicy.TryIngredients(_bot, recipe, AvailableBudget, out var missing, out _)) continue;
                int rank = 100 - Math.Abs(recipe.skill - skill);
                DbItemTemplate product = StartDbCache.GetItemTemplate(recipe.id_nb);
                if (product == null) continue;
                if (recipe.NativeRecipe(_catalogSkill) == null) continue;
                rank += _bot.UpgradeFor(new DbInventoryItem(product)).Gain;
                if (Dedicated && BotEconomyPolicy.CanCarryBatch(_bot, recipe, missing, 1)) rank += 100_000;
                if (rank > bestRank) { bestRank = rank; best = recipe; }
            }
            return best;
        }
        private bool HasPlacedOrder() => _orders?["myOpenOrders"] is JArray own && own.Count > 0;
        private bool TryOrderUpgrade(long now)
        {
            CraftRecipeDto best = null;
            int gain = 0;
            foreach (CraftRecipeDto recipe in _recipes)
            {
                DbItemTemplate template = StartDbCache.GetItemTemplate(recipe.id_nb);
                if (template == null || template.Price > AvailableBudget / 2) continue;
                int candidate = _bot.UpgradeFor(new DbInventoryItem(template)).Gain;
                if (candidate > gain) { best = recipe; gain = candidate; }
            }
            if (best == null || AvailableBudget < 100) return false;
            return Next("craft/order/place", new { itemIdNb = best.id_nb, itemName = best.name,
                itemStats = new { requiredCraftSkill = (int)_catalogSkill } }, Step.Finish, now);
        }
        private bool AcceptBid(long now)
        {
            foreach (JToken order in _orders?["myOpenOrders"] ?? new JArray())
            {
                if ((string)order["status"] != "open" && (string)order["status"] != "bids_full") continue;
                string itemId = (string)order["itemIdNb"];
                DbItemTemplate template = StartDbCache.GetItemTemplate(itemId);
                if (template == null || _bot.UpgradeFor(new DbInventoryItem(template)).Gain <= 0) continue;
                foreach (JToken bid in order["bids"] ?? new JArray())
                {
                    long price = (long?)bid["priceCopper"] ?? 0;
                    if (price <= 0 || price > AvailableBudget) continue;
                    return Next("craft/order/acceptPrice", new { orderId = (string)order["id"], crafterId = (string)bid["crafterId"] }, Step.Fulfill, now);
                }
            }
            return false;
        }
        private void ReadOpenOrders(JObject response)
        {
            _openOrders = response["players"] as JArray;
        }
        private JArray _openOrders;
        private bool Fulfill(long now)
        {
            if (Role != BotEconomyRole.Crafter) return false;
            foreach (JToken order in _orders?["assignedToMe"] ?? new JArray())
            {
                if (_attemptedItems.Contains((string)order["id"])) continue;
                foreach (DbInventoryItem item in _bot.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    if (!BotEconomyPolicy.MatchesId(item.Id_nb, (string)order["itemIdNb"]) || !CraftOrderHelper.ItemMatchesOrderStats(item, order["itemStats"]?.ToString())) continue;
                    if (!Send("craft/order/fulfill", new { orderId = (string)order["id"] }, now, r =>
                    {
                        OrdersFulfilled++;
                        if ((string)_assignment?["id"] == (string)order["id"]) _assignment = null;
                    })) return true;
                    _attemptedItems.Add((string)order["id"]); return true;
                }
                // Work on the oldest affordable assigned recipe before making stock.
                _assignment ??= order;
            }
            // Only bid on an item already made and matching the complete order. This prevents
            // speculative bids from locking somebody's money behind an unfulfillable request.
            foreach (JToken player in _openOrders ?? new JArray())
            {
                if ((string)player["playerName"] == _bot.Name) continue;
                foreach (JToken order in player["orders"] ?? new JArray())
                {
                    string id = (string)order["id"];
                    if (_bidIds.Contains(id) || _bidIds.Count >= 3) continue;
                    foreach (DbInventoryItem item in _bot.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                    {
                        if (!item.IsCrafted || IsReserved(item) || !BotEconomyPolicy.MatchesId(item.Id_nb, (string)order["itemIdNb"])
                            || !CraftOrderHelper.ItemMatchesOrderStats(item, order["itemStats"]?.ToString())) continue;
                        long price = Math.Clamp(item.Price * 2L, 1, int.MaxValue);
                        if (!Send("craft/order/requestPrice", new { orderId = id, priceCopper = price }, now)) return true;
                        _reservedIds.Add((string)order["itemIdNb"]); _bidIds.Add(id); return true;
                    }
                }
            }
            return false;
        }

        private AppVaultItem _vaultItem;
        private sealed class AppVaultItem { public string objectId { get; set; } }
        private void ReadVault(JObject response)
        {
            _vaultItem = null;
            foreach (JToken item in response["items"] ?? new JArray())
            {
                string id = (string)item["id_nb"];
                int suffix = id?.IndexOf('#') ?? -1;
                DbItemTemplate template = StartDbCache.GetItemTemplate(suffix > 0 ? id[..suffix] : id);
                if (template == null || _bot.UpgradeFor(new DbInventoryItem(template)).Gain <= 0) continue;
                _vaultItem = item.ToObject<AppVaultItem>(); break;
            }
            if (_vaultItem == null && _vaultPage == 0) { _vaultPage = 1; _step = Step.Vault; }
        }
        private void RetrieveVault(long now)
        {
            AccountVaultKeeper keeper = null;
            foreach (GameNPC npc in _bot.GetNPCsInRadius(6000))
                if (npc is AccountVaultKeeper found) { keeper = found; break; }
            if (keeper == null) { _vaultItem = null; return; }
            if (!_bot.IsWithinRadius(keeper, WorldMgr.INTERACT_DISTANCE)) { GoTo(keeper, now); return; }
            eInventorySlot slot = _bot.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (slot == eInventorySlot.Invalid) { _vaultItem = null; return; }
            if (Send("move-item-from-inventory", new[] { new { objectId = _vaultItem.objectId, slot = (int)slot, count = 1 } }, now))
                _vaultItem = null;
        }
        internal bool HandleMovement(BotBrain brain, long elapsed, long now)
        {
            if (!_visiting || _bot.InCombat || !_bot.IsAlive) return false;
            if (_destination != null && now - _destinationSince > 30_000)
            { FacilityTimeouts++; End(now, "could not reach a workshop facility"); return false; }
            if (_destination != null && _destination.CurrentRegion == _bot.CurrentRegion && !_bot.IsWithinRadius(_destination, _destinationRadius))
            {
                brain.WalkTo(new Vector3(_destination.X, _destination.Y, _destination.Z), 20, elapsed); return true;
            }
            if (_destination != null) _destination = null;
            brain.Halt();
            return true;
        }
        private GameObject _destination;
        private long _destinationSince;
        private int _destinationRadius;
        internal void GoTo(GameObject destination, long now, int radius = WorldMgr.INTERACT_DISTANCE)
        {
            if (ReferenceEquals(_destination, destination) && _destinationRadius == radius) return;
            _destination = destination; _destinationSince = now; _destinationRadius = radius;
        }
        private bool AtIngredientMerchant(List<BuyCraftIngredientsDtoIngredient> missing, long now)
        {
            if (_destination != null) return false;
            foreach (GameNPC npc in _bot.GetNPCsInRadius(6000))
            {
                if (npc is not GameMerchant merchant || merchant.TradeItems == null || merchant.ClassType != typeof(GameMerchant).FullName) continue;
                List<BuyCraftIngredientsDtoIngredient> supplied = new();
                List<MerchantRow> stock = null;
                foreach (BuyCraftIngredientsDtoIngredient ingredient in missing)
                {
                    stock ??= merchant.TradeItems.GetAllMerchantData();
                    foreach (MerchantRow row in stock)
                        if (string.Equals(row.DbItemTemplate?.Id_nb, ingredient.id_nb, StringComparison.OrdinalIgnoreCase)) { supplied.Add(ingredient); break; }
                }
                if (supplied.Count == 0) continue;
                // The launcher ingredient route accepts suppliers within 500, independently of
                // the shorter NPC interaction distance. Keep the same range, with a small margin.
                if (!_bot.IsWithinRadius(merchant, 480)) { GoTo(merchant, now, 480); return false; }
                _supplierItems = supplied;
                return true;
            }
            MissingSuppliers++;
            End(now, "no nearby merchant sells the missing materials"); return false;
        }
        internal bool AtStation(eCraftingSkill skill, long now)
        {
            int model = skill switch { eCraftingSkill.WeaponCrafting or eCraftingSkill.ArmorCrafting => 478,
                eCraftingSkill.Alchemy or eCraftingSkill.SpellCrafting => 820, eCraftingSkill.Fletching => 481, _ => 0 };
            // Match the actual crafting skill's tool rules: arrows need no lathe, and
            // tailoring only needs a forge when its recipe consumes metal bars.
            DbItemTemplate product = StartDbCache.GetItemTemplate(_recipe.id_nb);
            if (skill == eCraftingSkill.Fletching && product?.Object_Type is (int)eObjectType.Arrow or (int)eObjectType.Bolt) model = 0;
            if (skill == eCraftingSkill.Tailoring)
                foreach (CraftItemIngredient ingredient in _recipe.ingredients)
                    if (StartDbCache.GetItemTemplate(ingredient.id_nb)?.Model == 519) { model = 478; break; }
            if (model == 0) return true;
            if (_destination != null) return false;
            string name = model == 478 ? "forge" : model == 481 ? "lathe" : "alchemy table";
            GameStaticItem nearest = null;
            float nearestDistance = float.MaxValue;
            foreach (GameStaticItem item in _bot.GetItemsInRadius(6000))
            {
                if (item.Model != model && !string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                if (_bot.IsWithinRadius(item, AbstractCraftingSkill.CRAFT_DISTANCE - 10)) return true;
                float distance = Vector3.DistanceSquared(new(_bot.X, _bot.Y, _bot.Z), new(item.X, item.Y, item.Z));
                if (distance < nearestDistance) { nearest = item; nearestDistance = distance; }
            }
            if (nearest != null) { GoTo(nearest, now, AbstractCraftingSkill.CRAFT_DISTANCE - 10); return false; }
            MissingStations++;
            End(now, "no nearby crafting station"); return false;
        }
    }
}

