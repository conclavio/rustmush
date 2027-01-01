using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    public sealed class ParsedPriceHistoryRow
    {
        public string When = string.Empty;
        public string AskText = string.Empty;
        public string BidText = string.Empty;
        public double? AskMajor;
        public double? BidMajor;
    }

    public sealed class ParsedPriceHistorySummary
    {
        public string GoodLabel;
        /// <summary>The good's code and the venue; null without a series.</summary>
        public string GoodId;
        public string VenueId;
        public readonly List<ParsedPriceHistoryRow> RowsNewestFirst = new List<ParsedPriceHistoryRow>();
        public string AskSparkline = "—";
        public string BidSparkline = "—";
        public string LatestAsk = "—";
        public string LatestBid = "—";
        public string AskRange = "—";
        public string BidRange = "—";
        public double? AskAverageMajor;
        public double? BidAverageMajor;
        public double? AskVsAveragePct;
        public double? BidVsAveragePct;
        public string SignalKind = "none";
        public string SignalLabel = string.Empty;

        /// <summary>Works out the bands, the averages and the signal from the weeks and from the prices on the board now.</summary>
        internal void Reckon(double? askNow, double? bidNow)
        {
            if (RowsNewestFirst.Count == 0) return;
            var asksOldest = new List<double?>(RowsNewestFirst.Count);
            var bidsOldest = new List<double?>(RowsNewestFirst.Count);
            double askMin = double.MaxValue, askMax = double.MinValue;
            double bidMin = double.MaxValue, bidMax = double.MinValue;
            double askSum = 0.0, bidSum = 0.0;
            int askValid = 0, bidValid = 0;

            for (int i = RowsNewestFirst.Count - 1; i >= 0; i--)
            {
                var r = RowsNewestFirst[i];
                asksOldest.Add(r.AskMajor);
                bidsOldest.Add(r.BidMajor);
                if (r.AskMajor.HasValue)
                {
                    askMin = Math.Min(askMin, r.AskMajor.Value);
                    askMax = Math.Max(askMax, r.AskMajor.Value);
                    askSum += r.AskMajor.Value;
                    askValid++;
                }
                if (r.BidMajor.HasValue)
                {
                    bidMin = Math.Min(bidMin, r.BidMajor.Value);
                    bidMax = Math.Max(bidMax, r.BidMajor.Value);
                    bidSum += r.BidMajor.Value;
                    bidValid++;
                }
            }

            AskSparkline = TacSimEconomyPanels.BuildSparkline(asksOldest);
            BidSparkline = TacSimEconomyPanels.BuildSparkline(bidsOldest);
            AskRange = askValid > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.00} - {1:0.00}", askMin, askMax)
                : "—";
            BidRange = bidValid > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.00} - {1:0.00}", bidMin, bidMax)
                : "—";
            if (askValid > 0)
            {
                double askAvg = askSum / askValid;
                AskAverageMajor = askAvg;
                if (askNow.HasValue && askAvg > 0.0001)
                    AskVsAveragePct = ((askNow.Value - askAvg) / askAvg) * 100.0;
            }
            if (bidValid > 0)
            {
                double bidAvg = bidSum / bidValid;
                BidAverageMajor = bidAvg;
                if (bidNow.HasValue && bidAvg > 0.0001)
                    BidVsAveragePct = ((bidNow.Value - bidAvg) / bidAvg) * 100.0;
            }

            bool buyTrigger = askValid >= 2 && AskVsAveragePct.HasValue && AskVsAveragePct.Value <= -5.0;
            bool sellTrigger = bidValid >= 2 && BidVsAveragePct.HasValue && BidVsAveragePct.Value >= 5.0;
            // Review B-139: Use actual sample window week count rather than hardcoded "24w avg".
            int anySpanW = Math.Max(askValid, bidValid);
            if (buyTrigger && (!sellTrigger || Math.Abs(AskVsAveragePct.Value) >= Math.Abs(BidVsAveragePct.Value)))
            {
                SignalKind = "buy";
                SignalLabel = string.Format(CultureInfo.InvariantCulture, "BUY SIGNAL ({0:0}% vs {1}w avg)", AskVsAveragePct.Value, askValid);
            }
            else if (sellTrigger)
            {
                SignalKind = "sell";
                SignalLabel = string.Format(CultureInfo.InvariantCulture, "SELL SIGNAL (+{0:0}% vs {1}w avg)", BidVsAveragePct.Value, bidValid);
            }
            else if (askValid >= 2 || bidValid >= 2)
            {
                SignalKind = "fair";
                SignalLabel = $"NEAR {anySpanW}W AVG";
            }
        }
    }

    /// <summary>
    /// The older tab 24-week history: past prices, the order book, the player's own listings, orders and sales, the forms for an ask and a bid, and
    /// the lots. What is left of the money stands in the files beside it, which put themselves in through the partial methods.
    /// </summary>
    public sealed partial class TacSimEconomyPanels
    {
        private static readonly string[] SparkBlocks = { "▁", "▂", "▃", "▄", "▅", "▆", "▇", "█" };

        public GameObject HistoryTabBody { get; private set; }

        public string SelectedHistoryGood { get; private set; } = "volatiles";
        public ParsedPriceHistorySummary LatestHistory { get; private set; } = new ParsedPriceHistorySummary();

        private int _selectedDepthVenueIndex;
        private InputField _remoteQuoteListingInput;
        private InputField _remoteQuoteQtyInput;
        private Button _remoteQuoteBtn;
        public string SelectedDepthVenue => DepthVenues[_selectedDepthVenueIndex].code;
        public int HistoryGoodsCountForTests => HistoryAndHaulGoods.Length;
        public ParsedMarketDepthBook LatestMarketDepth { get; private set; } = new ParsedMarketDepthBook();

        private Text _historySparkText;
        private Transform _historyChartBarsRoot;
        private GameObject _historyLiveStrip;
        private Text _historyLiveLabel;
        private Button _historyBuyJumpBtn;
        private Text _historyBuyJumpBtnLbl;
        private Button _historySellJumpBtn;
        private Text _historySellJumpBtnLbl;
        private string _historyLiveGoodSlug = string.Empty;
        private GameObject _historyDepthCard;
        private Text _historyDepthText;
        private Text _depthVenueBtnLbl;
        private GameObject _postAskPanel;
        private InputField _postPriceInput;
        private InputField _postDaysInput;
        private InputField _postPrivateToInput;
        private InputField _postMarketVenueInput;
        private Text _postPricingHintText;
        private Button _postUndercutBtn;
        private Text _postUndercutBtnLbl;
        private Button _postMatchAskBtn;
        private Text _postMatchAskBtnLbl;
        private Button _postMatchBidBtn;
        private Text _postMatchBidBtnLbl;
        // Wave NX: Player Buy Bid (`+market/bid`), Vault Lot Inspector (`@inv/*`), and a listing's detail (`+market/show`)
        private static readonly (string code, string label)[] BidCommodityGoods =
        {
            ("metals", "Refined Metals"),
            ("volatiles", "Volatiles & Ice"),
            ("structural_alloys", "Structural Alloys"),
            ("industrial_parts", "Industrial Parts"),
            ("carbon_feedstock", "Carbon Feedstock"),
            ("instrument_boards", "Instrument Boards"),
            ("metal_ore", "Metal Ore"),
            ("ice_ore", "Ice Ore"),
            ("carbon_ore", "Carbon Ore"),
            ("strategic_ore", "Strategic Ore"),
            ("propellant", "Reaction Mass"),
            ("provisions", "Crew Provisions"),
        };
        private GameObject _postBidPanel;
        private int _selectedBidGoodIndex;
        private Button _bidGoodBtn;
        private Text _bidGoodBtnLbl;
        private InputField _bidQtyInput;
        private InputField _bidPriceInput;
        private InputField _bidDaysInput;
        private InputField _bidPrivateToInput;
        private InputField _bidVenueInput;
        private Text _bidVaultLbl;
        private Text _bidEscrowHintText;
        private Button _bidSubmitBtn;
        private Button _postSubmitBtn;
        private GameObject _lotInspectorPanel;
        private InputField _crystallizeGoodInput;
        private InputField _crystallizeQtyInput;
        private InputField _crystallizeGradeInput;
        private bool _crystallizeUseLockerVault;
        private Button _crystallizeVaultBtn;
        private Text _crystallizeVaultBtnLbl;
        private Button _crystallizeSubmitBtn;
        private readonly Dictionary<string, Button> _listingShowButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public bool IsPersonalBidOpen => _postBidPanel != null && _postBidPanel.activeSelf;
        public bool IsLotInspectorOpen => _lotInspectorPanel != null && _lotInspectorPanel.activeSelf;
        public string BidEscrowHintSnapshot => _bidEscrowHintText != null ? _bidEscrowHintText.text : string.Empty;

        private GameObject _historySparkCard;
        private ParsedPersonalMarketDesk _lastPersonalMarketDesk;
        private int _cachedPostUndercutCr;
        private int _cachedPostMatchAskCr;
        private int _cachedPostMatchBidCr;
        private Text _historyOutputText;
        private RectTransform _historyViewportRect;
        private GameObject _historyQuestBanner;
        private Text _historyQuestLabel;
        private string _questHistorySlug = string.Empty;
        private string _questHistoryTitle = string.Empty;
        private int _firstRepriceSuggestedCr;
        private readonly List<string> _staleListingWithdrawCmds = new List<string>();
        private readonly List<string> _openQuoteAcceptCmds = new List<string>();
        private bool _openQuotesBatchAffordable = true;
        private Button _acceptAllQuotesBtn;
        private Text _acceptAllQuotesBtnLbl;
        private long _openQuotesTotalMinor;
        public int ParsedPersonalListingCount { get; private set; }
        public int ParsedOpenQuoteCount { get; private set; }
        public int RenderedChartBarCount { get; private set; }
        public event Action<string, bool> OnJumpToExchangeRequested;
        private readonly List<Image> _goodBtnImages = new List<Image>();

        public string QuestHistoryCommodityForTests => _questHistorySlug;
        public string HistorySparkSummarySnapshot => _historySparkText != null ? _historySparkText.text : string.Empty;
        public bool IsHistoryLiveStripVisible => _historyLiveStrip != null && _historyLiveStrip.activeSelf;
        public string HistoryLiveSummarySnapshot => _historyLiveLabel != null ? _historyLiveLabel.text : string.Empty;
        public bool IsHistoryDepthCardVisible => _historyDepthCard != null && _historyDepthCard.activeSelf;
        public string HistoryDepthSummarySnapshot => _historyDepthText != null ? _historyDepthText.text : string.Empty;
        public string CycleDepthVenue()
        {
            _selectedDepthVenueIndex = (_selectedDepthVenueIndex + 1) % DepthVenues.Length;
            if (_depthVenueBtnLbl != null)
                _depthVenueBtnLbl.text = $"Depth: {DepthVenues[_selectedDepthVenueIndex].label}";
            DrawDepth();
            return SelectedDepthVenue;
        }
        public bool TriggerRemoteQuoteForTests(ulong listingId, int quantity = 1)
        {
            if (_remoteQuoteListingInput != null)
                _remoteQuoteListingInput.text = listingId.ToString(CultureInfo.InvariantCulture);
            if (_remoteQuoteQtyInput != null)
                _remoteQuoteQtyInput.text = quantity > 0 ? quantity.ToString(CultureInfo.InvariantCulture) : string.Empty;
            if (_remoteQuoteBtn == null) return false;
            _remoteQuoteBtn.onClick.Invoke();
            return true;
        }
        public bool IsHistoryBuyJumpVisible => _historyBuyJumpBtn != null && _historyBuyJumpBtn.gameObject.activeSelf;
        public bool IsHistorySellJumpVisible => _historySellJumpBtn != null && _historySellJumpBtn.gameObject.activeSelf;
        public string HistoryBuyJumpLabelSnapshot => _historyBuyJumpBtnLbl != null ? _historyBuyJumpBtnLbl.text : string.Empty;
        public string HistorySellJumpLabelSnapshot => _historySellJumpBtnLbl != null ? _historySellJumpBtnLbl.text : string.Empty;
        public bool TriggerHistoryJumpToExchangeForTests(bool preferSellBids = false)
        {
            string good = !string.IsNullOrEmpty(_historyLiveGoodSlug) ? _historyLiveGoodSlug : SelectedHistoryGood;
            if (string.IsNullOrWhiteSpace(good)) return false;
            OnJumpToExchangeRequested?.Invoke(good, preferSellBids);
            return true;
        }
        public void SelectHistoryGoodForTests(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return;
            ShowGood(code.Trim().ToLowerInvariant());
        }
        public string PersonalListingAuditSummarySnapshot { get; private set; } = string.Empty;
        public string OpenQuotesAuditSummarySnapshot { get; private set; } = string.Empty;
        public int OpenQuotesBatchCountSnapshot => _openQuoteAcceptCmds.Count;
        public long OpenQuotesTotalMinorSnapshot => _openQuotesTotalMinor;
        public bool IsAcceptAllQuotesInteractable => _acceptAllQuotesBtn != null && _acceptAllQuotesBtn.interactable;
        public bool IsAcceptAllQuotesArmed => _twice.IsArmed(OneBatch(_openQuoteAcceptCmds), OpenQuotesAuditSummarySnapshot);
        public string AcceptAllQuotesLabelSnapshot => _acceptAllQuotesBtnLbl != null ? _acceptAllQuotesBtnLbl.text : string.Empty;
        public bool TriggerAcceptAllOpenQuotesForTests()
        {
            if (_openQuoteAcceptCmds.Count < 2 || !_openQuotesBatchAffordable) return false;
            string batch = OneBatch(_openQuoteAcceptCmds);
            if (IsBookActOut(batch) || WaitsForRun() || !_twice.Press(batch, OpenQuotesAuditSummarySnapshot, ShowAcceptAllQuotes)) return false;
            SendInTurn(batch);
            NoteBookActSent("my_orders", batch);
            return true;
        }

        private void ShowAcceptAllQuotes(bool armed)
        {
            if (_acceptAllQuotesBtnLbl != null)
                _acceptAllQuotesBtnLbl.text = $"{(armed ? "CONFIRM ACCEPT" : "ACCEPT ALL")} ({_openQuoteAcceptCmds.Count})";
            TacSimKitLook.Dress(_acceptAllQuotesBtn, armed, false, () => _twice.TimeLeft);
        }

        private static string OneBatch(List<string> commands) => string.Join("\n", commands);
        public int StalePersonalListingCountSnapshot => _staleListingWithdrawCmds.Count;
        public int FirstRepriceSuggestedCrSnapshot => _firstRepriceSuggestedCr;
        public bool IsWithdrawAllStaleArmedSnapshot => _twice.IsArmed(OneBatch(_staleListingWithdrawCmds), WithdrawAllStaleLabel);
        private string WithdrawAllStaleLabel => $"WITHDRAW ALL STALE ({_staleListingWithdrawCmds.Count})";
        private Button _withdrawAllStaleBtn;
        public bool TriggerWithdrawAllStaleListingsForTests()
        {
            if (_staleListingWithdrawCmds.Count < 2 || _withdrawAllStaleBtn == null) return false;
            _withdrawAllStaleBtn.onClick.Invoke();
            return true;
        }
        public bool IsPersonalPostOpen => _postAskPanel != null && _postAskPanel.activeSelf;
        public string PersonalPostPricingHintSnapshot => _postPricingHintText != null ? _postPricingHintText.text : string.Empty;
        public string PersonalPostPriceTextForTests => _postPriceInput != null ? _postPriceInput.text : string.Empty;
        public bool IsHistoryQuestBannerVisible => _historyQuestBanner != null && _historyQuestBanner.activeSelf;

        public void SetPersonalPostOpen(bool open)
        {
            if (_postAskPanel == null) return;
            _postAskPanel.SetActive(open);
            if (open) RefreshPersonalPostPricingAssistant();
            UpdateHistoryVerticalLayout();
        }

        public void SetPersonalPostTargetAndPriceForTests(
            string target,
            decimal priceCr,
            int days = 7,
            string privateTo = null,
            string marketVenue = null)
        {
            _postTarget?.Choose(target);
            if (_postPriceInput != null) _postPriceInput.text = priceCr.ToString("0", CultureInfo.InvariantCulture);
            if (_postDaysInput != null) _postDaysInput.text = days.ToString(CultureInfo.InvariantCulture);
            if (_postPrivateToInput != null) _postPrivateToInput.text = privateTo ?? string.Empty;
            if (_postMarketVenueInput != null) _postMarketVenueInput.text = marketVenue ?? string.Empty;
            RefreshPersonalPostPricingAssistant();
        }

        public bool ApplyPersonalPostPresetForTests(string preset)
        {
            int chosen = preset == "undercut" ? _cachedPostUndercutCr
                : preset == "match_ask" ? _cachedPostMatchAskCr
                : preset == "match_bid" ? _cachedPostMatchBidCr
                : 0;
            if (chosen <= 0 || _postPriceInput == null) return false;
            _postPriceInput.text = chosen.ToString(CultureInfo.InvariantCulture);
            RefreshPersonalPostPricingAssistant();
            return true;
        }

        public bool TriggerPersonalPostSubmitForTests() => Emit(PersonalPostCommand());

        /// <summary>The credits that the player typed. Zero when the box holds no number.</summary>
        private static decimal CreditsIn(InputField box) =>
            box != null && decimal.TryParse(box.text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal credits) ? credits : 0m;

        /// <summary>
        /// What the drafted ask pays to be listed. A ship or a facility is one piece. The size of a lot is what the feed says.
        /// </summary>
        private string PostFeeText()
        {
            string target = _postTarget.Value;
            var size = LotRow(target)?["quantity"];
            long? pieces = target.StartsWith("#", StringComparison.Ordinal) ? 1L : size?.IsNumber == true ? size.AsLong() : (long?)null;
            return pieces.HasValue
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.00}cr",
                    TacSimTradeAndShipState.PersonalListingFeeMinor(TacSimEconomyParsers.TotalMinor(pieces.Value, CreditsIn(_postPriceInput))) / 100m)
                : string.Format(CultureInfo.InvariantCulture, "{0:0.#}%, at least {1:0.00}cr",
                    TacSimTradeAndShipState.PersonalListingFeePermille / 10m, TacSimTradeAndShipState.PersonalListingFeeFloorMinor / 100m);
        }

        /// <summary>What the first press names and the second one confirms, in the words of the web.</summary>
        private string PostNames() => $"sells {_postTarget.Chosen.Label}, and pays a listing fee of {PostFeeText()}";

        private string PersonalPostCommand()
        {
            if (_postTarget == null || _postPriceInput == null) return string.Empty;
            int days = _postDaysInput != null && int.TryParse(_postDaysInput.text.Trim(), out int d) && d > 0 ? d : 7;
            string to = _postPrivateToInput != null ? _postPrivateToInput.text : string.Empty;
            string venue = _postMarketVenueInput != null ? _postMarketVenueInput.text : string.Empty;
            return TacSimEconomyParsers.FormatPersonalPostCommand(_postTarget.Value, CreditsIn(_postPriceInput), days, to, _postTarget.Chosen.Seller, venue);
        }

        public void SetPersonalBidOpen(bool open)
        {
            if (_postBidPanel == null) return;
            _postBidPanel.SetActive(open);
            if (open) RefreshPersonalBidEscrowPreview();
            UpdateHistoryVerticalLayout();
        }

        public void SetLotInspectorOpen(bool open)
        {
            if (_lotInspectorPanel == null) return;
            OpenDesk(_lotInspectorPanel, open);
        }

        private GameObject _frontDesk;
        private readonly List<GameObject> _desks = new List<GameObject>();

        /// <summary>The desk that shows. The others that are open wait behind it, and their buttons bring them back to the front.</summary>
        private GameObject FrontDesk =>
            _frontDesk != null && _frontDesk.activeSelf ? _frontDesk
            : _desks.LastOrDefault(desk => desk != null && desk.activeSelf);

        private bool IsInFront(GameObject desk) => desk.activeSelf && FrontDesk == desk;

        private void OpenDesk(GameObject desk, bool open)
        {
            desk.SetActive(open);
            if (open) _frontDesk = desk;
            UpdateHistoryVerticalLayout();
        }

        /// <summary>
        /// Where a bid's goods go: the open locker. A bid for bulk goods never receives into a hold, and
        /// every good in the list is bulk.
        /// </summary>
        private ulong ResolveBidLockerVaultId()
        {
            var trade = _resolveTradeState != null ? _resolveTradeState() : null;
            return trade != null && trade.PortLockerOpen ? trade.PortLockerVaultId : 0UL;
        }

        private ulong ResolveActiveCrystallizeVaultId()
        {
            var trade = _resolveTradeState != null ? _resolveTradeState() : null;
            if (trade == null) return 0UL;
            ulong lk = trade.PortLockerOpen ? trade.PortLockerVaultId : 0UL;
            ulong hold = trade.ShipHoldVaultId;
            return _crystallizeUseLockerVault ? (lk > 0UL ? lk : hold) : (hold > 0UL ? hold : lk);
        }

        /// <summary>What the drafted bid holds until it is filled or withdrawn. Zero without a quantity and a price.</summary>
        private long BidEscrowMinor()
        {
            int qty = _bidQtyInput != null && int.TryParse(_bidQtyInput.text.Trim(), out int q) ? Math.Max(0, q) : 0;
            return TacSimEconomyParsers.TotalMinor(qty, CreditsIn(_bidPriceInput));
        }

        public void RefreshPersonalBidEscrowPreview()
        {
            var trade = _resolveTradeState != null ? _resolveTradeState() : null;
            ulong vaultId = ResolveBidLockerVaultId();
            bool lockerUnread = trade != null && trade.PortLockerUnread;
            if (_bidGoodBtnLbl != null)
                _bidGoodBtnLbl.text = $"Good: {BidCommodityGoods[_selectedBidGoodIndex].label}";
            if (_bidVaultLbl != null)
                _bidVaultLbl.text = vaultId > 0UL ? $"Into: Locker #{vaultId}" : lockerUnread ? "Into: Not Known" : "Into: No Locker";
            string wordProblem = BidWordProblem();
            long escrowMinor = BidEscrowMinor();
            // The server takes the listing fee in the same post as the escrow (`post_bid` in `seller.rs`).
            long feeMinor = TacSimTradeAndShipState.PersonalListingFeeMinor(escrowMinor);
            bool affordable = escrowMinor <= 0L || trade == null || !trade.HasCreditBalance || escrowMinor + feeMinor <= trade.CreditsMinor;
            if (_bidEscrowHintText != null)
            {
                if (vaultId == 0UL)
                    _bidEscrowHintText.text = lockerUnread
                        ? TacSimTradeAndShipState.LockerUnreadText
                        : "Open a Port Locker here first (+locker/open): a hold cannot receive a bid's goods.";
                else if (wordProblem.Length > 0)
                    _bidEscrowHintText.text = wordProblem;
                else if (escrowMinor > 0L)
                {
                    string status = affordable ? "AFFORDABLE" : "INSUFFICIENT CREDITS";
                    _bidEscrowHintText.text = string.Format(
                        CultureInfo.InvariantCulture,
                        "ESCROW: {0:0.00}cr into vault#{1} · LISTING FEE: {2:0.00}cr · [{3}]",
                        escrowMinor / 100m,
                        vaultId,
                        feeMinor / 100m,
                        status);
                }
                else
                {
                    _bidEscrowHintText.text = $"Enter qty and unit price (cr) to post a standing buy bid into vault#{vaultId}.";
                }
            }
            if (_bidSubmitBtn != null)
                _bidSubmitBtn.interactable = vaultId > 0UL && escrowMinor > 0L && affordable && wordProblem.Length == 0;
        }

        private string BidWordProblem() => FirstProblem(
            WordProblem(_bidPrivateToInput, "Private to", TacSimEconomyParsers.PlayerWordHint),
            WordProblem(_bidVenueInput, "Venue", TacSimEconomyParsers.VenueWordHint));

        private string PostWordProblem() => FirstProblem(
            WordProblem(_postPrivateToInput, "Private to", TacSimEconomyParsers.PlayerWordHint),
            WordProblem(_postMarketVenueInput, "Venue", TacSimEconomyParsers.VenueWordHint));

        public void SetPersonalBidDraftForTests(
            string goodSlug,
            int qty,
            decimal priceCr,
            int days = 7,
            string privateTo = null,
            string marketVenue = null)
        {
            for (int i = 0; i < BidCommodityGoods.Length; i++)
            {
                if (string.Equals(BidCommodityGoods[i].code, (goodSlug ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    _selectedBidGoodIndex = i;
                    break;
                }
            }
            if (_bidQtyInput != null) _bidQtyInput.text = qty.ToString(CultureInfo.InvariantCulture);
            if (_bidPriceInput != null) _bidPriceInput.text = priceCr.ToString("0", CultureInfo.InvariantCulture);
            if (_bidDaysInput != null) _bidDaysInput.text = days.ToString(CultureInfo.InvariantCulture);
            if (_bidPrivateToInput != null) _bidPrivateToInput.text = privateTo ?? string.Empty;
            if (_bidVenueInput != null) _bidVenueInput.text = marketVenue ?? string.Empty;
            SetPersonalBidOpen(true);
        }

        public bool TriggerPersonalBidSubmitForTests()
        {
            if (_bidSubmitBtn == null || !_bidSubmitBtn.interactable) return false;
            _bidSubmitBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerCrystallizeForTests(string goodSlug, int qty, int grade = 0, bool useLockerVault = false)
        {
            _crystallizeUseLockerVault = useLockerVault;
            if (_crystallizeGoodInput != null) _crystallizeGoodInput.text = goodSlug ?? "metals";
            if (_crystallizeQtyInput != null) _crystallizeQtyInput.text = qty.ToString(CultureInfo.InvariantCulture);
            if (_crystallizeGradeInput != null) _crystallizeGradeInput.text = grade.ToString(CultureInfo.InvariantCulture);
            if (_crystallizeSubmitBtn == null) return false;
            _crystallizeSubmitBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerListingShowForTests(string listingId)
        {
            if (string.IsNullOrWhiteSpace(listingId) || !_listingShowButtons.TryGetValue(listingId.Trim(), out var btn) || btn == null)
                return false;
            btn.onClick.Invoke();
            return true;
        }
        public string HistoryQuestBannerTextForTests => _historyQuestLabel != null ? _historyQuestLabel.text : string.Empty;

        public bool TriggerQuestHistoryTrendForTests()
        {
            if (string.IsNullOrEmpty(_questHistorySlug)) return false;
            SelectQuestHistoryCommodityIfAvailable();
            return true;
        }

        public bool SelectQuestHistoryCommodityIfAvailable()
        {
            if (string.IsNullOrEmpty(_questHistorySlug)) return false;
            ShowGood(_questHistorySlug);
            return true;
        }

        private static int FindHistoryGoodIndex(string slug)
        {
            if (string.IsNullOrWhiteSpace(slug)) return -1;
            string s = slug.Trim();
            for (int i = 0; i < HistoryAndHaulGoods.Length; i++)
            {
                if (string.Equals(HistoryAndHaulGoods[i].code, s, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }

        partial void UpdateHistoryVerticalLayout()
        {
            var front = FrontDesk;
            bool writes = _postAskPanel != null && _postAskPanel.activeSelf || _postBidPanel != null && _postBidPanel.activeSelf;
            // A form needs the prices of now, but not the series or the quest. A desk needs neither, and has the height between the buttons and the server's words.
            foreach (var prices in new[] { _historyLiveStrip, _historyDepthCard, _bookCardsPanel })
                if (prices != null) TacSimWindowRoom.StepBack(prices, front != null);
            foreach (var card in new[] { _historySparkCard, _historyQuestBanner })
                if (card != null) TacSimWindowRoom.StepBack(card, front != null || writes);
            float y = front != null || writes ? -88f : -162f;
            if (front == null && _historyLiveStrip != null && _historyLiveStrip.activeSelf)
            {
                var rt = _historyLiveStrip.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 36f), new Vector2(0f, y));
                y -= 40f;
            }
            if (front == null && _historyDepthCard != null && _historyDepthCard.activeSelf)
            {
                var rt = _historyDepthCard.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 76f), new Vector2(0f, y));
                y -= 80f;
            }
            if (_postAskPanel != null && _postAskPanel.activeSelf)
            {
                var rt = _postAskPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 128f), new Vector2(0f, y));
                y -= 132f;
            }
            if (_postBidPanel != null && _postBidPanel.activeSelf)
            {
                var rt = _postBidPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 96f), new Vector2(0f, y));
                y -= 100f;
            }
            foreach (var desk in _desks)
                if (desk != null) TacSimWindowRoom.StepBack(desk, desk != front);
            bool books = front == null && _bookCardsPanel != null && _bookCardsPanel.activeSelf;
            float reply = ReplyHeight(_historyOutputText, LeastReply, front != null ? front : books ? _bookCardsPanel : null);
            if (front != null) Stretch(front, y, reply);
            if (front == null && !writes && _historyQuestBanner != null && _historyQuestBanner.activeSelf)
            {
                var rt = _historyQuestBanner.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 38f), new Vector2(0f, y));
                y -= 42f;
            }
            if (books) Stretch(_bookCardsPanel, y, reply);
            PlaceReply(_historyViewportRect, front != null || books, reply, y);
        }

        public void RefreshHistoryLiveStrip(TacSimTradeAndShipState tradeState = null)
        {
            var trade = tradeState ?? (_resolveTradeState != null ? _resolveTradeState() : null);
            if (_historyLiveStrip == null || _historyLiveLabel == null) return;
            if (trade == null)
            {
                _historyLiveGoodSlug = string.Empty;
                _historyLiveStrip.SetActive(false);
                _historyLiveLabel.text = string.Empty;
                UpdateHistoryVerticalLayout();
                return;
            }

            string good = !string.IsNullOrWhiteSpace(SelectedHistoryGood) ? SelectedHistoryGood : "volatiles";
            // An average is weighed against the prices here only when it is of this good and this port (53a B-097).
            bool historyMatches = LatestHistory.RowsNewestFirst.Count > 0 &&
                string.Equals(LatestHistory.GoodId, good, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(LatestHistory.VenueId, trade.ActiveVenue.Trim(), StringComparison.OrdinalIgnoreCase);
            double? askAvg = historyMatches ? LatestHistory.AskAverageMajor : null;
            double? bidAvg = historyMatches ? LatestHistory.BidAverageMajor : null;

            if (!trade.TryEvaluateHistoryLiveBookContext(good, askAvg, bidAvg, out var ctx))
            {
                _historyLiveGoodSlug = string.Empty;
                _historyLiveStrip.SetActive(false);
                _historyLiveLabel.text = string.Empty;
                UpdateHistoryVerticalLayout();
                return;
            }

            _historyLiveGoodSlug = ctx.GoodSlug;
            var sb = new StringBuilder(180);
            sb.Append("<color=#66DDFF><b>[LIVE BOOK]</b></color> ");
            bool hasSegment = false;
            if (ctx.LiveAskMinor > 0L)
            {
                sb.Append($"Ask <b>{ctx.LiveAskMinor / 100m:0.00}cr</b>");
                if (ctx.LiveAskVsAvgPct.HasValue)
                {
                    int pct = TacSimTradeAndShipState.RoundHalfUpInt(ctx.LiveAskVsAvgPct.Value);
                    string col = pct <= -5 ? "#55EEAA" : (pct >= 5 ? "#FF9977" : "#AADDFF");
                    string sign = pct > 0 ? "+" : string.Empty;
                    sb.Append($" <color={col}>({sign}{pct}% vs 24w)</color>");
                }
                if (ctx.AffordableBuyUnits > 0)
                    sb.Append($" <color=#88CCEE>(afford {ctx.AffordableBuyUnits})</color>");
                hasSegment = true;
            }
            if (ctx.LiveBidMinor > 0L)
            {
                if (hasSegment) sb.Append("  ·  ");
                sb.Append($"Bid <b>{ctx.LiveBidMinor / 100m:0.00}cr</b>");
                if (ctx.LiveBidVsAvgPct.HasValue)
                {
                    int pct = TacSimTradeAndShipState.RoundHalfUpInt(ctx.LiveBidVsAvgPct.Value);
                    string col = pct >= 5 ? "#55EEAA" : (pct <= -5 ? "#FF9977" : "#AADDFF");
                    string sign = pct > 0 ? "+" : string.Empty;
                    sb.Append($" <color={col}>({sign}{pct}% vs 24w)</color>");
                }
                hasSegment = true;
            }
            if (ctx.HoldQty > 0)
            {
                if (hasSegment) sb.Append("  ·  ");
                string held = ctx.GoodSlug == "provisions" ? $"{ctx.HoldQty}d" : TacSimFeedWords.GoodAmount(ctx.GoodSlug, ctx.HoldQty);
                sb.Append($"<color=#FFDD88><b>Hold: {held}</b></color>");
                if (ctx.EstHoldLocalProceedsMinor > 0L)
                    sb.Append($" (~{Math.Round(ctx.EstHoldLocalProceedsMinor / 100.0):0}cr here)");
                hasSegment = true;
            }
            if (ctx.BestRemoteBidMinor > 0L && !string.IsNullOrEmpty(ctx.BestRemoteBidPortName))
            {
                if (hasSegment) sb.Append("  ·  ");
                sb.Append($"Best Remote: <b>{ctx.BestRemoteBidMinor / 100m:0.00}cr</b> @ {MushProtocol.EscapeUnityRichText(ctx.BestRemoteBidPortName)}");
                if (ctx.RemoteSpreadVsAskMinor > 0L)
                    sb.Append($" <color=#55EEAA><b>(+{Math.Round(ctx.RemoteSpreadVsAskMinor / 100.0):0}cr/t)</b></color>");
            }

            _historyLiveLabel.text = sb.ToString();

            bool showSell = ctx.CanSellHeld && ctx.LiveBidMinor > 0L;
            bool showBuy = ctx.CanBuyHere || !showSell;
            if (_historySellJumpBtn != null)
            {
                _historySellJumpBtn.gameObject.SetActive(showSell);
                if (showSell && _historySellJumpBtnLbl != null)
                    _historySellJumpBtnLbl.text = $"SELL HELD ({TacSimFeedWords.GoodAmount(ctx.GoodSlug, ctx.HoldQty)})";
            }
            if (_historyBuyJumpBtn != null)
            {
                _historyBuyJumpBtn.gameObject.SetActive(showBuy);
                if (_historyBuyJumpBtnLbl != null)
                    _historyBuyJumpBtnLbl.text = ctx.CanBuyHere ? "BUY ON EXCHANGE" : "VIEW EXCHANGE";
                var buyRt = _historyBuyJumpBtn.GetComponent<RectTransform>();
                if (buyRt != null)
                {
                    SetRect(
                        buyRt,
                        new Vector2(1f, 0f),
                        new Vector2(1f, 1f),
                        showSell ? new Vector2(-286f, 4f) : new Vector2(-144f, 4f),
                        showSell ? new Vector2(-148f, -4f) : new Vector2(-8f, -4f));
                }
            }
            SetRect(_historyLiveLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(showSell ? -292f : -150f, -2f));
            _historyLiveStrip.SetActive(true);
            UpdateHistoryVerticalLayout();
        }

        public void RefreshPersonalPostPricingAssistant()
        {
            _cachedPostUndercutCr = 0;
            _cachedPostMatchAskCr = 0;
            _cachedPostMatchBidCr = 0;
            if (_postPricingHintText == null) return;

            var trade = _resolveTradeState != null ? _resolveTradeState() : null;
            string target = _postTarget?.Value ?? string.Empty;
            string pricingRef = target.Length > 0 ? LotRow(target)?.Str("good") ?? target : SelectedHistoryGood;
            decimal draftCr = CreditsIn(_postPriceInput);
            bool hasPrice = TacSimEconomyParsers.UnitPriceMinor(draftCr) > 0L;
            bool hasTarget = target.Length > 0;
            if (_postSubmitBtn != null) _postSubmitBtn.interactable = hasTarget && hasPrice;

            if (trade != null && trade.TryEvaluatePersonalPostPricing(pricingRef, draftCr, out var hint))
            {
                _cachedPostUndercutCr = hint.UndercutAskCr;
                _cachedPostMatchAskCr = hint.MatchAskCr;
                _cachedPostMatchBidCr = hint.MatchBidCr;

                var sb = new StringBuilder(128);
                sb.Append("BOOK:");
                if (hint.BestAskMinor > 0) sb.Append($" Best Ask {hint.BestAskMinor / 100m:0.00}cr");
                if (hint.BestBidMinor > 0) sb.Append($" · Best Bid {hint.BestBidMinor / 100m:0.00}cr");
                if (!string.IsNullOrEmpty(hint.CompetitivenessText)) sb.Append($" · [{hint.CompetitivenessText}]");
                if (hint.HoldQty > 0 && hint.EstHoldProceedsMinor > 0)
                    sb.Append($" · Hold {TacSimFeedWords.GoodAmount(hint.GoodSlug, hint.HoldQty)} ~{TacSimTradeAndShipState.RoundHalfUp(hint.EstHoldProceedsMinor / 100.0):0}cr");
                _postPricingHintText.text = sb.ToString();
            }
            else
            {
                _postPricingHintText.text = hasTarget ? string.Empty : "Choose what to sell, and give a price (+market/post).";
            }
            if (hasTarget)
            {
                string fee = hasPrice ? $"LISTING FEE: {PostFeeText()}" : "Enter a price of 0.01cr or more.";
                string book = _postPricingHintText.text;
                _postPricingHintText.text = book.Length > 0 ? $"{fee} · {book}" : fee;
            }

            if (_postUndercutBtn != null) _postUndercutBtn.interactable = _cachedPostUndercutCr > 0;
            if (_postUndercutBtnLbl != null)
                _postUndercutBtnLbl.text = _cachedPostUndercutCr > 0 ? $"UNDERCUT ({_cachedPostUndercutCr}cr)" : "UNDERCUT ASK";
            if (_postMatchAskBtn != null) _postMatchAskBtn.interactable = _cachedPostMatchAskCr > 0;
            if (_postMatchAskBtnLbl != null)
                _postMatchAskBtnLbl.text = _cachedPostMatchAskCr > 0 ? $"MATCH ASK ({_cachedPostMatchAskCr}cr)" : "MATCH ASK";
            if (_postMatchBidBtn != null) _postMatchBidBtn.interactable = _cachedPostMatchBidCr > 0;
            if (_postMatchBidBtnLbl != null)
                _postMatchBidBtnLbl.text = _cachedPostMatchBidCr > 0 ? $"MATCH BID ({_cachedPostMatchBidCr}cr)" : "MATCH BID";
        }

        public static string BuildSparkline(IReadOnlyList<double?> valuesOldestFirst)
        {
            if (valuesOldestFirst == null || valuesOldestFirst.Count == 0)
                return "—";

            double min = double.MaxValue;
            double max = double.MinValue;
            int validCount = 0;
            for (int i = 0; i < valuesOldestFirst.Count; i++)
            {
                if (valuesOldestFirst[i].HasValue)
                {
                    double v = valuesOldestFirst[i].Value;
                    if (v < min) min = v;
                    if (v > max) max = v;
                    validCount++;
                }
            }
            if (validCount == 0) return "—";

            double span = max - min;
            var sb = new StringBuilder(valuesOldestFirst.Count);
            for (int i = 0; i < valuesOldestFirst.Count; i++)
            {
                if (!valuesOldestFirst[i].HasValue)
                {
                    sb.Append('·');
                    continue;
                }
                if (span <= 0.0001)
                {
                    sb.Append(SparkBlocks[4]);
                    continue;
                }
                int idx = Mathf.Clamp(Mathf.RoundToInt((float)((valuesOldestFirst[i].Value - min) / span * 7.0)), 0, 7);
                sb.Append(SparkBlocks[idx]);
            }
            return sb.ToString();
        }

        /// <summary>The desks of the money, and the buttons that open them. They are last in their rows.</summary>
        partial void BuildMoney();
        partial void AddMoneyButtons(Transform row);
        /// <summary>The cards of what the player owes, over those of the listings.</summary>
        partial void DrawDebtCards();

        partial void BuildHistory(Transform parent)
        {
            HistoryTabBody = CreatePanel(parent, "HistoryTabBody", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -154f), Color.clear);

            // On one row the buttons are narrower than the names of the goods.
            var goodRows = new[] { CreateRow(HistoryTabBody.transform, "HistoryGoodsRow", -19f, 0f), CreateRow(HistoryTabBody.transform, "HistoryGoodsRow2", -40f, -21f) };
            _goodBtnImages.Clear();
            for (int i = 0; i < HistoryAndHaulGoods.Length; i++)
            {
                string code = HistoryAndHaulGoods[i].code;
                var b = CreateButton(goodRows[i * 2 / HistoryAndHaulGoods.Length], HistoryAndHaulGoods[i].label, new Color(0.14f, 0.28f, 0.40f), () =>
                {
                    DisarmConfirm();
                    ShowGood(code);
                });
                _goodBtnImages.Add(b.GetComponent<Image>());
            }
            HighlightGoodButtons(0);

            var actRow = CreateRow(HistoryTabBody.transform, "HistoryActionsRow", -82f, -44f);
            CreateButton(actRow, "REFRESH", new Color(0.16f, 0.46f, 0.56f), () =>
            {
                _pricesFeed.Refresh();
                _booksFeed.Refresh();
            });
            var depthVenBtn = CreateButton(actRow, "Depth: Here", new Color(0.14f, 0.28f, 0.40f), () => CycleDepthVenue());
            _depthVenueBtnLbl = depthVenBtn.GetComponentInChildren<Text>();
            _remoteQuoteListingInput = CreateMiniInput(actRow, "List #", string.Empty);
            _remoteQuoteQtyInput = CreateMiniInput(actRow, "Qty", "1");
            _remoteQuoteBtn = CreateButton(actRow, "Remote Quote", new Color(0.20f, 0.38f, 0.52f), () =>
            {
                if (_remoteQuoteListingInput == null || !ulong.TryParse(_remoteQuoteListingInput.text.Trim(), out ulong lid) || lid == 0UL)
                    return;
                int qty = _remoteQuoteQtyInput != null && int.TryParse(_remoteQuoteQtyInput.text.Trim(), out int q) && q > 0 ? q : 0;
                string cmd = TacSimEconomyParsers.FormatMarketQuoteCommand(lid, qty, remote: true);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            CreateButton(actRow, "Post Ask", new Color(0.16f, 0.48f, 0.44f), () => SetPersonalPostOpen(!IsPersonalPostOpen));
            CreateButton(actRow, "Post Bid", new Color(0.16f, 0.42f, 0.56f), () => SetPersonalBidOpen(!IsPersonalBidOpen));
            CreateButton(actRow, "Lots", new Color(0.24f, 0.40f, 0.48f), () =>
                SetLotInspectorOpen(!IsInFront(_lotInspectorPanel)));
            CreateButton(actRow, "Open Locker", new Color(0.16f, 0.50f, 0.38f), () => _emitCommand?.Invoke("+locker/open"));
            AddMoneyButtons(actRow);

            var sparkCard = _historySparkCard = CreatePanel(HistoryTabBody.transform, "SparklineSummaryCard", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -156f), new Vector2(0f, -88f), new Color(0.04f, 0.10f, 0.16f, 0.94f));
            _historySparkText = CreateText(sparkCard.transform, "Select a commodity above to view 24 IC-week house ask & bid price trends.", 13, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
            _historySparkText.supportRichText = true;
            SetRect(_historySparkText.rectTransform, new Vector2(0f, 0f), new Vector2(0.62f, 1f), new Vector2(12f, 4f), new Vector2(-8f, -4f));

            var chartBox = CreatePanel(sparkCard.transform, "HistoryChartBars", new Vector2(0.63f, 0f), new Vector2(1f, 1f), new Vector2(4f, 6f), new Vector2(-10f, -6f), new Color(0.02f, 0.06f, 0.11f, 0.94f));
            var chartHlg = chartBox.AddComponent<HorizontalLayoutGroup>();
            chartHlg.spacing = 2f;
            chartHlg.padding = new RectOffset(4, 4, 4, 4);
            chartHlg.childAlignment = TextAnchor.LowerLeft;
            chartHlg.childControlWidth = true;
            chartHlg.childControlHeight = false;
            chartHlg.childForceExpandWidth = true;
            chartHlg.childForceExpandHeight = false;
            _historyChartBarsRoot = chartBox.transform;

            _historyLiveStrip = CreatePanel(HistoryTabBody.transform, "HistoryLiveBookStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -198f), new Vector2(0f, -162f), new Color(0.05f, 0.14f, 0.22f, 0.96f));
            CreatePanel(_historyLiveStrip.transform, "HistoryLiveAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.32f, 0.88f, 0.98f, 1f));
            _historyLiveLabel = CreateText(_historyLiveStrip.transform, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
            _historyLiveLabel.supportRichText = true;
            _historyLiveLabel.resizeTextForBestFit = true;
            _historyLiveLabel.resizeTextMinSize = 9;
            _historyLiveLabel.resizeTextMaxSize = 12;
            SetRect(_historyLiveLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-292f, -2f));
            _historyBuyJumpBtn = CreateButton(_historyLiveStrip.transform, "BUY ON EXCHANGE", new Color(0.14f, 0.46f, 0.60f), () => TriggerHistoryJumpToExchangeForTests(preferSellBids: false));
            _historyBuyJumpBtnLbl = _historyBuyJumpBtn.GetComponentInChildren<Text>();
            SetRect(_historyBuyJumpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-286f, 4f), new Vector2(-148f, -4f));
            _historySellJumpBtn = CreateButton(_historyLiveStrip.transform, "SELL HELD", new Color(0.16f, 0.52f, 0.36f), () => TriggerHistoryJumpToExchangeForTests(preferSellBids: true));
            _historySellJumpBtnLbl = _historySellJumpBtn.GetComponentInChildren<Text>();
            SetRect(_historySellJumpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-142f, 4f), new Vector2(-8f, -4f));
            _historySellJumpBtn.gameObject.SetActive(false);
            _historyLiveStrip.SetActive(false);

            _historyDepthCard = CreatePanel(HistoryTabBody.transform, "HistoryMarketDepthCard", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -264f), new Vector2(0f, -202f), new Color(0.04f, 0.11f, 0.19f, 0.96f));
            CreatePanel(_historyDepthCard.transform, "HistoryDepthAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.36f, 0.92f, 0.72f, 1f));
            _historyDepthText = CreateText(_historyDepthCard.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
            _historyDepthText.supportRichText = true;
            _historyDepthText.resizeTextForBestFit = true;
            _historyDepthText.resizeTextMinSize = 9;
            _historyDepthText.resizeTextMaxSize = 11;
            SetRect(_historyDepthText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 3f), new Vector2(-10f, -3f));
            _historyDepthCard.SetActive(false);

            _postAskPanel = CreatePanel(HistoryTabBody.transform, "PersonalPostAskPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -290f), new Vector2(0f, -162f), new Color(0.05f, 0.12f, 0.20f, 0.96f));
            // The words of a lot are long, and the end of them tells two lots apart, so the button has the row for itself.
            _postTarget = NewChoiceList(CreateRow(_postAskPanel.transform, "PostAskTargetRow", -32f, -4f), "PostTargetChoices", RefreshPersonalPostPricingAssistant);
            var postInputsRow = CreateRow(_postAskPanel.transform, "PostAskInputsRow", -64f, -36f);
            _postPriceInput = CreateMiniInput(postInputsRow, "Price cr", "250");
            _postPriceInput.onValueChanged.AddListener(_ => RefreshPersonalPostPricingAssistant());
            _postDaysInput = CreateMiniInput(postInputsRow, "Days", "7");
            _postUndercutBtn = CreateButton(postInputsRow, "UNDERCUT ASK", new Color(0.14f, 0.50f, 0.36f), () => ApplyPersonalPostPresetForTests("undercut"));
            _postUndercutBtnLbl = _postUndercutBtn.GetComponentInChildren<Text>();
            _postMatchAskBtn = CreateButton(postInputsRow, "MATCH ASK", new Color(0.16f, 0.38f, 0.52f), () => ApplyPersonalPostPresetForTests("match_ask"));
            _postMatchAskBtnLbl = _postMatchAskBtn.GetComponentInChildren<Text>();
            _postMatchBidBtn = CreateButton(postInputsRow, "MATCH BID", new Color(0.46f, 0.34f, 0.14f), () => ApplyPersonalPostPresetForTests("match_bid"));
            _postMatchBidBtnLbl = _postMatchBidBtn.GetComponentInChildren<Text>();
            _postSubmitBtn = CreateConfirmButton(
                postInputsRow,
                "Post Ask",
                "CONFIRM POST",
                new Color(0.16f, 0.54f, 0.42f),
                onFirstClickPreview: () =>
                {
                    string problem = PostWordProblem();
                    if (_historyOutputText != null)
                        _historyOutputText.text = problem.Length > 0
                            ? $"<color=#FFAA55>Cannot post: {problem}</color>"
                            : $"<color=#FFCC66>Click CONFIRM POST to submit your personal listing (+market/post): it {MushProtocol.EscapeUnityRichText(PostNames())}.</color>";
                },
                sends: PersonalPostCommand,
                onSent: () => OnBoardRefreshRequested?.Invoke(),
                names: PostNames);
            var postOtcRow = CreateRow(_postAskPanel.transform, "PostAskOtcRow", -96f, -68f);
            _postPrivateToInput = CreateMiniInput(postOtcRow, "Private to=", string.Empty);
            _postMarketVenueInput = CreateMiniInput(postOtcRow, "Venue market=", string.Empty);
            _postPricingHintText = CreateText(_postAskPanel.transform, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.72f, 0.94f, 0.98f));
            FitWords(_postPricingHintText);
            SetRect(_postPricingHintText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 4f), new Vector2(-10f, 28f));
            _postAskPanel.SetActive(false);

            // Wave NX: Player Buy Bid (`+market/bid`) composer
            _postBidPanel = CreatePanel(HistoryTabBody.transform, "PersonalPostBidPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -258f), new Vector2(0f, -162f), new Color(0.05f, 0.13f, 0.22f, 0.96f));
            var bidInputsRow = CreateRow(_postBidPanel.transform, "PostBidInputsRow", -32f, -4f);
            _bidGoodBtn = CreateButton(bidInputsRow, $"Good: {BidCommodityGoods[0].label}", new Color(0.16f, 0.36f, 0.48f), () =>
            {
                _selectedBidGoodIndex = (_selectedBidGoodIndex + 1) % BidCommodityGoods.Length;
                RefreshPersonalBidEscrowPreview();
            });
            _bidGoodBtnLbl = _bidGoodBtn.GetComponentInChildren<Text>();
            _bidQtyInput = CreateMiniInput(bidInputsRow, "Qty", "10");
            _bidQtyInput.onValueChanged.AddListener(_ => RefreshPersonalBidEscrowPreview());
            _bidPriceInput = CreateMiniInput(bidInputsRow, "Price cr", "200");
            _bidPriceInput.onValueChanged.AddListener(_ => RefreshPersonalBidEscrowPreview());
            _bidDaysInput = CreateMiniInput(bidInputsRow, "Days", "7");
            _bidVaultLbl = CreateText(bidInputsRow, "Into: Locker", 11, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            _bidSubmitBtn = CreateConfirmButton(
                bidInputsRow,
                "Post Bid",
                "CONFIRM BID",
                new Color(0.16f, 0.50f, 0.58f),
                onFirstClickPreview: () =>
                {
                    long escrowMinor = BidEscrowMinor();
                    if (_historyOutputText != null)
                        _historyOutputText.text = string.Format(
                            CultureInfo.InvariantCulture,
                            "<color=#FFCC66>Click CONFIRM BID to post your buy bid (+market/bid): it holds {0:0.00}cr for the bid, and pays a listing fee of {1:0.00}cr.</color>",
                            escrowMinor / 100m,
                            TacSimTradeAndShipState.PersonalListingFeeMinor(escrowMinor) / 100m);
                },
                sends: () =>
                {
                    ulong vid = ResolveBidLockerVaultId();
                    if (vid == 0UL) return null;
                    if (_bidQtyInput == null || !int.TryParse(_bidQtyInput.text.Trim(), out int q) || q < 1) return null;
                    int d = _bidDaysInput != null && int.TryParse(_bidDaysInput.text.Trim(), out int pd) && pd > 0 ? pd : 7;
                    string to = _bidPrivateToInput != null ? _bidPrivateToInput.text : string.Empty;
                    string venue = _bidVenueInput != null ? _bidVenueInput.text : string.Empty;
                    string cmd = TacSimEconomyParsers.FormatPersonalBidCommand(BidCommodityGoods[_selectedBidGoodIndex].code, q, CreditsIn(_bidPriceInput), vid, d, to, venue);
                    return cmd;
                },
                onSent: () => OnBoardRefreshRequested?.Invoke());
            var bidOtcRow = CreateRow(_postBidPanel.transform, "PostBidOtcRow", -64f, -36f);
            _bidPrivateToInput = CreateMiniInput(bidOtcRow, "Private to=", string.Empty);
            _bidPrivateToInput.onValueChanged.AddListener(_ => RefreshPersonalBidEscrowPreview());
            _bidVenueInput = CreateMiniInput(bidOtcRow, "Venue market=", string.Empty);
            _bidVenueInput.onValueChanged.AddListener(_ => RefreshPersonalBidEscrowPreview());
            _bidEscrowHintText = CreateText(_postBidPanel.transform, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.72f, 0.94f, 0.98f));
            SetRect(_bidEscrowHintText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 4f), new Vector2(-10f, 28f));
            _postBidPanel.SetActive(false);

            // The lots of every vault (CL.39), and the form that makes one (`@inv/crystallize`).
            _lotInspectorPanel = CreatePanel(HistoryTabBody.transform, "VaultLotInspectorPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -296f), new Vector2(0f, -162f), new Color(0.04f, 0.11f, 0.18f, 0.96f));
            var lotBarRow = CreateRow(_lotInspectorPanel.transform, "LotInspectorBarRow", -30f, -2f);
            CreateButton(lotBarRow, "Refresh", new Color(0.16f, 0.42f, 0.54f), () => _ownLotsFeed.Refresh());
            _crystallizeVaultBtn = CreateButton(lotBarRow, "Cryst: Hold", new Color(0.20f, 0.34f, 0.44f), () =>
            {
                _crystallizeUseLockerVault = !_crystallizeUseLockerVault;
                if (_crystallizeVaultBtnLbl != null)
                    _crystallizeVaultBtnLbl.text = _crystallizeUseLockerVault ? "Cryst: Locker" : "Cryst: Hold";
            });
            _crystallizeVaultBtnLbl = _crystallizeVaultBtn.GetComponentInChildren<Text>();
            _crystallizeGoodInput = CreateMiniInput(lotBarRow, "Good", "metals");
            _crystallizeQtyInput = CreateMiniInput(lotBarRow, "Qty", "5");
            _crystallizeGradeInput = CreateMiniInput(lotBarRow, "Grade", "0");
            _crystallizeSubmitBtn = CreateButton(lotBarRow, "Crystallize", new Color(0.18f, 0.52f, 0.42f), () =>
            {
                ulong vid = ResolveActiveCrystallizeVaultId();
                if (vid == 0UL) return;
                string gSlug = _crystallizeGoodInput != null ? _crystallizeGoodInput.text : "metals";
                int qty = _crystallizeQtyInput != null && int.TryParse(_crystallizeQtyInput.text.Trim(), out int cq) ? cq : 0;
                int grade = _crystallizeGradeInput != null && int.TryParse(_crystallizeGradeInput.text.Trim(), out int cg) ? cg : 0;
                string cmd = TacSimEconomyParsers.FormatInvCrystallizeCommand(vid, gSlug, qty, grade);
                // One press is one lot: the next waits until the list has been read again.
                if (!string.IsNullOrEmpty(cmd) && !_ownLotsFeed.Awaits("lots")) SendLotAct(cmd);
            });
            _lotInspectorPanel.SetActive(false);
            _desks.Add(_lotInspectorPanel);
            BuildLots();

            BuildMoney();

            _bookCardsPanel = BuildCardSection(HistoryTabBody.transform, "BookCardsPanel", -294f, -162f, out _bookCardsRoot);
            _bookCardsPanel.SetActive(false);

            _historyQuestBanner = CreatePanel(HistoryTabBody.transform, "HistoryQuestBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -200f), new Vector2(0f, -162f), new Color(0.32f, 0.24f, 0.08f, 0.94f));
            _historyQuestLabel = CreateText(_historyQuestBanner.transform, "[QUEST] 24-WEEK TREND", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.93f, 0.68f));
            SetRect(_historyQuestLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-180f, -2f));
            var hqBtn = CreateButton(_historyQuestBanner.transform, "Load Quest Trend", new Color(0.56f, 0.39f, 0.10f), () => TriggerQuestHistoryTrendForTests());
            SetRect(hqBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-172f, 4f), new Vector2(-8f, -4f));
            _historyQuestBanner.SetActive(false);

            _historyOutputText = BuildScrollOutput(HistoryTabBody.transform, "HistoryViewport", -164f, out _historyViewportRect);
            HistoryTabBody.SetActive(false);
        }

        private static readonly Regex GoodId = new Regex("[a-z][a-z0-9_]+", RegexOptions.Compiled);

        private void RebuildHistoryChartBars(ParsedPriceHistorySummary summary)
        {
            RenderedChartBarCount = 0;
            if (_historyChartBarsRoot == null) return;
            for (int i = _historyChartBarsRoot.childCount - 1; i >= 0; i--)
                UnityEngine.Object.DestroyImmediate(_historyChartBarsRoot.GetChild(i).gameObject);
            if (summary == null || summary.RowsNewestFirst.Count == 0) return;

            double min = double.MaxValue, max = double.MinValue;
            int count = Math.Min(24, summary.RowsNewestFirst.Count);
            for (int i = 0; i < count; i++)
            {
                var r = summary.RowsNewestFirst[i];
                if (r.AskMajor.HasValue) { min = Math.Min(min, r.AskMajor.Value); max = Math.Max(max, r.AskMajor.Value); }
                if (r.BidMajor.HasValue) { min = Math.Min(min, r.BidMajor.Value); max = Math.Max(max, r.BidMajor.Value); }
            }
            if (min > max) return;
            double span = Math.Max(0.01, max - min);

            // Oldest -> newest left to right
            for (int i = count - 1; i >= 0; i--)
            {
                var r = summary.RowsNewestFirst[i];
                var col = new GameObject($"WeekCol_{i}", typeof(RectTransform));
                col.transform.SetParent(_historyChartBarsRoot, false);
                var colRt = col.GetComponent<RectTransform>();
                colRt.sizeDelta = new Vector2(10f, 48f);
                var colHlg = col.AddComponent<HorizontalLayoutGroup>();
                colHlg.spacing = 1f;
                colHlg.childAlignment = TextAnchor.LowerCenter;
                colHlg.childControlWidth = true;
                colHlg.childControlHeight = false;
                colHlg.childForceExpandWidth = true;
                colHlg.childForceExpandHeight = false;

                if (r.AskMajor.HasValue)
                {
                    float frac = (float)((r.AskMajor.Value - min) / span);
                    CreateChartBar(col.transform, "AskBar", Mathf.Lerp(8f, 46f, frac), new Color(0.32f, 0.84f, 1f, 0.92f));
                    RenderedChartBarCount++;
                }
                if (r.BidMajor.HasValue)
                {
                    float frac = (float)((r.BidMajor.Value - min) / span);
                    CreateChartBar(col.transform, "BidBar", Mathf.Lerp(8f, 46f, frac), new Color(1f, 0.78f, 0.34f, 0.92f));
                    RenderedChartBarCount++;
                }
            }
        }

        private static void CreateChartBar(Transform parent, string name, float heightPx, Color col)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(4f, heightPx);
            var img = go.GetComponent<Image>();
            img.color = col;
            img.raycastTarget = false;
        }

        // ---- The books: what the feeds brought for the History tab

        private readonly PortFeedPane _booksFeed = new PortFeedPane(TacSimMarketBooks.Feed, BookSections);
        private static readonly string[] BookSections = { "obligations", "my_listings", "my_orders", "my_sales" };
        private readonly PortFeedPane _pricesFeed = new PortFeedPane(TacSimMarketBooks.Feed, "market_history", "order_depth");
        /// <summary>When a time in each list has passed, and the frame that it was reckoned from.</summary>
        private readonly Dictionary<string, (JsonNode Frame, float At)> _askBooksAt = new Dictionary<string, (JsonNode Frame, float At)>(StringComparer.Ordinal);
        private JsonNode _pricesOf;
        private GameObject _bookCardsPanel;
        private Transform _bookCardsRoot;

        /// <summary>Turns the tab to this good, and asks for its past prices and its order book.</summary>
        public void ShowGood(string code)
        {
            SelectedHistoryGood = code;
            HighlightGoodButtons(FindHistoryGoodIndex(code));
            if (_booksFeed.IsShown) FollowFeeds(_feedsHere, TradeTerminalTab.History);
            _drawnViews.Remove("market_history");
            ReadFeeds();
            RefreshHistoryLiveStrip();
        }

        partial void ShowHistoryLog(string lines)
        {
            if (_historyOutputText != null) _historyOutputText.text = lines;
            UpdateHistoryVerticalLayout();
        }

        private void DrawHistory()
        {
            var view = _pricesFeed.View("market_history");
            string good = MushProtocol.EscapeUnityRichText(SelectedHistoryGood);
            if (LatestHistory.RowsNewestFirst.Count == 0)
            {
                bool away = view.Frame != null && view.Frame["port"].IsNull;
                if (_historySparkText != null)
                    _historySparkText.text = view.Notice != null ? MushProtocol.EscapeUnityRichText(view.Notice)
                        : away ? "Past prices are kept at a port. You stand at none."
                        : $"No price history is kept here for <b>{good}</b>.";
                RebuildHistoryChartBars(null);
                RefreshHistoryLiveStrip();
                return;
            }
            if (_historySparkText != null)
            {
                string Average(double? major) => major.HasValue ? string.Format(CultureInfo.InvariantCulture, "  Avg {0:0.00}", major.Value) : string.Empty;
                string port = view.Frame.Str("port_name");
                string signal = string.Empty;
                if (!string.IsNullOrEmpty(LatestHistory.SignalLabel))
                {
                    string color = LatestHistory.SignalKind == "buy" ? "#55EEAA" : LatestHistory.SignalKind == "sell" ? "#FFCC66" : "#88CCEE";
                    signal = $"  ·  <color={color}><b>[{MushProtocol.EscapeUnityRichText(LatestHistory.SignalLabel)}]</b></color>";
                }
                string stale = view.Notice != null ? $"  <color=#FFCC66>{MushProtocol.EscapeUnityRichText(view.Notice)}</color>" : string.Empty;
                _historySparkText.text =
                    $"<color=#66DDFF><b>{MushProtocol.EscapeUnityRichText(LatestHistory.GoodLabel)}{(string.IsNullOrEmpty(port) ? string.Empty : " at " + MushProtocol.EscapeUnityRichText(port))} — 24-WEEK HOUSE SERIES</b></color>{signal}{stale}\n" +
                    $"ASK TREND: <color=#66EEFF><b>{LatestHistory.AskSparkline}</b></color>   Latest: <b>{LatestHistory.LatestAsk}</b>  (Band {LatestHistory.AskRange}{Average(LatestHistory.AskAverageMajor)})\n" +
                    $"BID TREND: <color=#FFCC66><b>{LatestHistory.BidSparkline}</b></color>   Latest: <b>{LatestHistory.LatestBid}</b>  (Band {LatestHistory.BidRange}{Average(LatestHistory.BidAverageMajor)})";
            }
            RebuildHistoryChartBars(LatestHistory);
            RefreshHistoryLiveStrip();
        }

        /// <summary>
        /// The order book of the port here. Of another port nobody knows more than its daily bulletin (Q-53-10), so the card
        /// shows that.
        /// </summary>
        private void DrawDepth()
        {
            if (_historyDepthCard == null || _historyDepthText == null) return;
            var view = _pricesFeed.View("order_depth");
            var trade = _resolveTradeState?.Invoke();
            bool elsewhere = SelectedDepthVenue.Length > 0 && SelectedDepthVenue != (trade?.ActiveVenue ?? string.Empty);
            string good = MushProtocol.EscapeUnityRichText(SelectedHistoryGood.ToUpperInvariant());
            string Head(string venue) =>
                $"<color=#66EECC><b>[PUBLIC DEPTH — {good}{(string.IsNullOrEmpty(venue) ? string.Empty : " @ " + MushProtocol.EscapeUnityRichText(venue.ToUpperInvariant()))}]</b></color> ";
            string Side(string price, int quantity) => string.IsNullOrEmpty(price) ? "none" : $"<b>{MushProtocol.EscapeUnityRichText(price)}</b> ×{quantity}";
            var sb = new StringBuilder(256);
            if (elsewhere)
            {
                var quote = trade?.GetBulletinQuotesForGood(SelectedHistoryGood)?.Find(row => row.Venue == SelectedDepthVenue);
                sb.Append(Head(SelectedDepthVenue));
                sb.Append(quote == null
                    ? "The daily bulletin has nothing on it."
                    : $"From the daily bulletin, {trade.BulletinAgeIcHours} IC hours old.\nAsk {Side(quote.BestAskText, quote.AskQuantity)}  |  Bid {Side(quote.BestBidText, quote.BidQuantity)}");
            }
            else if (!LatestMarketDepth.HasData)
            {
                sb.Append(Head(null)).Append(MushProtocol.EscapeUnityRichText(view.Notice ?? TacSimFeedWords.Unknown));
            }
            else
            {
                var depth = LatestMarketDepth;
                string vwap = depth.TotalDepthQty > 0 && depth.WeightedAvgMinor > 0L
                    ? string.Format(CultureInfo.InvariantCulture, " · Depth: {0} units (VWAP {1:0.00}cr)", depth.TotalDepthQty, depth.WeightedAvgMinor / 100m)
                    : depth.Levels.Exists(level => level.Quantity == null) ? $" · Depth: {TacSimFeedWords.Unknown}" : " · No public depth";
                sb.Append(Head(depth.Venue));
                sb.AppendLine($"Last: <b>{depth.LastTradeText}</b> · Band: {depth.BandLoText}..{depth.BandHiText} · {depth.WindowDays}d Vol: <b>{depth.VolumeText}</b>{vwap}{(view.Notice != null ? " · " + MushProtocol.EscapeUnityRichText(view.Notice) : string.Empty)}");
                string Levels(List<ParsedMarketDepthLevel> levels, bool bars)
                {
                    var shown = new List<string>();
                    foreach (var level in levels)
                    {
                        if (shown.Count == 5) break;
                        string bar = bars ? $" <color=#55EEAA>{new string('█', Math.Min(6, Math.Max(1, (int)Math.Round(level.SharePct / 16.0))))}</color>" : string.Empty;
                        shown.Add($"<color=#77DDFF><b>{MushProtocol.EscapeUnityRichText(level.PriceText)}</b></color> ×{level.Quantity?.ToString(CultureInfo.InvariantCulture) ?? TacSimFeedWords.Unknown}{bar} (cum {level.CumulativeQty})");
                    }
                    return string.Join("  |  ", shown);
                }
                string whole = depth.WholeLots > 0 ? $"  |  {depth.WholeLots} sold only whole" : string.Empty;
                sb.Append(depth.Levels.Count > 0 ? $"BOOK: {Levels(depth.Levels, true)}{whole}" : $"<color=#99B8CC>No open public asks on this venue book.</color>{whole}");
                sb.Append(depth.Bids.Count > 0 ? $"\nBIDS: {Levels(depth.Bids, false)}" : "\nBIDS: none");
            }
            _historyDepthText.text = sb.ToString();
            _historyDepthCard.SetActive(true);
            UpdateHistoryVerticalLayout();
        }

        partial void FollowHistory(PortFeedStore feeds, bool isOpen)
        {
            _booksFeed.Follow(isOpen, feeds);
            _ownLotsFeed.Follow(isOpen && (IsLotInspectorOpen || IsPersonalPostOpen), feeds);
            _forSaleFeed.Follow(isOpen && IsPersonalPostOpen, feeds);
            foreach (string section in BookSections)
            {
                if (!isOpen || !_askBooksAt.TryGetValue(section, out var next) || Time.unscaledTime < next.At) continue;
                _askBooksAt[section] = (next.Frame, float.MaxValue);
                feeds?.Refresh(TacSimMarketBooks.Feed, section);
            }
            if (_pricesOf == null || _pricesOf.Str("good") != SelectedHistoryGood)
            {
                _pricesOf = JsonNode.NewObject();
                _pricesOf["good"] = JsonNode.FromString(SelectedHistoryGood);
            }
            _pricesFeed.Follow(isOpen, feeds, _pricesOf);
        }

        partial void ReadHistory(bool trade)
        {
            bool prices = Fresh(_pricesFeed, "market_history", "market_history") | Fresh(_pricesFeed, "order_depth", "order_depth");
            bool books = Fresh(_booksFeed, "obligations", "obligations") | Fresh(_booksFeed, "my_listings", "my_listings") | Fresh(_booksFeed, "my_orders", "my_orders") | Fresh(_booksFeed, "my_sales", "my_sales");
            bool lots = Fresh(_ownLotsFeed, "lots", "own lots");
            if (lots) DrawLots();
            if (lots | Fresh(_forSaleFeed, "assets", "for sale")) DrawForSale();
            if (prices)
            {
                var history = _pricesFeed.View("market_history");
                LatestHistory = history.Data != null ? TacSimMarketBooks.HistoryOf(history.Data, history.Frame, SelectedHistoryGood) : new ParsedPriceHistorySummary();
                var depth = _pricesFeed.View("order_depth");
                LatestMarketDepth = depth.Data != null
                    ? TacSimMarketBooks.DepthOf(depth.Data, SelectedHistoryGood, depth.Frame.Str("venue"))
                    : new ParsedMarketDepthBook();
                DrawHistory();
                DrawDepth();
            }
            if (books)
            {
                foreach (string section in BookSections)
                {
                    if (_sentBookSection == section) _sentBook.Settle(_booksFeed.View(section));
                }
                var listingsView = _booksFeed.View("my_listings");
                var listings = listingsView.Data;
                var orders = _booksFeed.View("my_orders");
                _lastPersonalMarketDesk = new ParsedPersonalMarketDesk
                {
                    Listings = TacSimMarketBooks.ListingsOf(listings, listingsView.Frame),
                    Quotes = TacSimMarketBooks.OrdersOf(orders.Data),
                    Sales = TacSimMarketBooks.SalesOf(_booksFeed.View("my_sales").Data)
                };
                // A frame tells the time at which it was made, so its times are reckoned once, when it comes. A hint can bring
                // one of the lists alone.
                foreach (string section in BookSections)
                {
                    var view = _booksFeed.View(section);
                    if (view.Frame == null || (_askBooksAt.TryGetValue(section, out var held) && ReferenceEquals(held.Frame, view.Frame))) continue;
                    double? next = TacSimMarketBooks.NextTimeIn(view.Data, view.Frame);
                    _askBooksAt[section] = (view.Frame, next.HasValue ? Time.unscaledTime + (float)next.Value : float.MaxValue);
                }
            }
            // The cards weigh the player's money and the board, which `port.trade` brings.
            if (books || trade) RebuildBookCards();
            if (trade && !prices) DrawDepth();
        }

        /// <summary>A command from one of the cards, until its section has been read again. Its button says so meanwhile.</summary>
        private readonly TacSimSentWords _sentBook = new TacSimSentWords((_, _) => new List<string>());
        private string _sentBookSends = string.Empty;
        private string _sentBookSection = string.Empty;

        private bool IsBookActOut(string sends) => sends == _sentBookSends && _sentBook.IsOut(_booksFeed.View(_sentBookSection));

        /// <summary>Call it after the command.</summary>
        private void NoteBookActSent(string section, string sends)
        {
            _booksFeed.Refresh();
            if (section != "obligations") OnBoardRefreshRequested?.Invoke();
            var view = _booksFeed.View(section);
            if (view.State != PortSectionState.Data) return;
            _sentBookSection = section;
            _sentBookSends = sends;
            _sentBook.Send(sends, view, () => { });
            RebuildBookCards();
        }

        /// <summary>A button of the books: it asks twice, goes out once, and says so while the answer is on its way.</summary>
        private Button CreateBookButton(Transform card, string section, string label, string confirmLabel, Color bg, string says, string sends)
        {
            bool isOut = IsBookActOut(sends);
            var btn = CreateConfirmButton(card, isOut ? "SENT" : label, confirmLabel, bg,
                says == null ? (Action)null : () => ShowConfirmText(says),
                () => sends,
                () => NoteBookActSent(section, sends));
            btn.interactable = !isOut;
            return btn;
        }

        /// <summary>A reason of the server can be long, so the words get smaller before they are cut.</summary>
        private static void FitWords(Text label)
        {
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 8;
            label.resizeTextMaxSize = label.fontSize;
        }

        /// <summary>The server's reason why a button is off.</summary>
        private static string Because(PortGateButton gate) => string.IsNullOrEmpty(gate.Reason) ? string.Empty : $" — {gate.Reason}";

        /// <summary>What stands in the place of an empty or unread list.</summary>
        private void BookLine(string name, string section, string empty)
        {
            string line = TacSimFeedWords.ListLine(_booksFeed.View(section), empty);
            if (line == null) return;
            var row = CreateCardRow(_bookCardsRoot, name, new Color(0.08f, 0.20f, 0.24f, 0.92f), 26f);
            var text = CreateText(row.transform, line, 11, FontStyle.Italic, TextAnchor.MiddleLeft, new Color(0.76f, 0.94f, 1f));
            SetRect(text.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
        }

        /// <summary>Another character plays.</summary>
        partial void ForgetHistory()
        {
            _crystallizeUseLockerVault = false;
            if (_crystallizeVaultBtnLbl != null) _crystallizeVaultBtnLbl.text = "Cryst: Hold";
            _selectedBidGoodIndex = 0;
            if (_bidGoodBtnLbl != null) _bidGoodBtnLbl.text = $"Good: {BidCommodityGoods[0].label}";
            SelectedHistoryGood = "volatiles";
            LatestHistory = new ParsedPriceHistorySummary();
            if (_historySparkText != null) _historySparkText.text = "Select a commodity above to view 24 IC-week house ask & bid price trends.";
            RebuildHistoryChartBars(null);
            _sentBook.Forget();
            ClearCardsContainer(_bookCardsRoot, _bookCardsPanel);
            _lotRows?.Forget();
            if (_lotPartInput != null) _lotPartInput.text = string.Empty;
            _postTarget?.Choose(string.Empty);
            if (_postBidPanel != null) _postBidPanel.SetActive(false);
            if (_lotInspectorPanel != null) _lotInspectorPanel.SetActive(false);
            _lastPersonalMarketDesk = null;
            ParsedPersonalListingCount = 0;
            ParsedOpenQuoteCount = 0;
            PersonalListingAuditSummarySnapshot = string.Empty;
            _firstRepriceSuggestedCr = 0;
            _staleListingWithdrawCmds.Clear();
            _listingShowButtons.Clear();
            _openQuoteAcceptCmds.Clear();
            OpenQuotesAuditSummarySnapshot = string.Empty;
            _openQuotesBatchAffordable = true;
            _acceptAllQuotesBtn = null;
            _acceptAllQuotesBtnLbl = null;
            _openQuotesTotalMinor = 0L;
            if (_historyOutputText != null) _historyOutputText.text = "Ready.";
            if (_postAskPanel != null) _postAskPanel.SetActive(false);
            if (_postPriceInput != null) _postPriceInput.text = "250";
            if (_postDaysInput != null) _postDaysInput.text = "7";
            if (_postPricingHintText != null) _postPricingHintText.text = string.Empty;
            _historyLiveGoodSlug = string.Empty;
            _selectedDepthVenueIndex = 0;
            LatestMarketDepth = new ParsedMarketDepthBook();
            if (_depthVenueBtnLbl != null) _depthVenueBtnLbl.text = "Depth: Here";
            if (_historyDepthCard != null) _historyDepthCard.SetActive(false);
            if (_historyDepthText != null) _historyDepthText.text = string.Empty;
            if (_historyLiveStrip != null) _historyLiveStrip.SetActive(false);
            if (_historyLiveLabel != null) _historyLiveLabel.text = string.Empty;
            HighlightGoodButtons(0);
        }

        private void RebuildBookCards()
        {
            ClearCardsContainer(_bookCardsRoot, _bookCardsPanel);
            var personalDesk = _lastPersonalMarketDesk ?? new ParsedPersonalMarketDesk();
            ParsedPersonalListingCount = personalDesk.Listings.Count;
            ParsedOpenQuoteCount = personalDesk.Quotes.Count;
            if (_bookCardsRoot == null || _bookCardsPanel == null) return;
            _bookCardsPanel.SetActive(true);
            UpdateHistoryVerticalLayout();

            DrawDebtCards();

            var trade = _resolveTradeState != null ? _resolveTradeState() : null;
            PersonalListingAuditSummarySnapshot = string.Empty;
            _firstRepriceSuggestedCr = 0;
            _staleListingWithdrawCmds.Clear();
            _listingShowButtons.Clear();
            _openQuoteAcceptCmds.Clear();
            OpenQuotesAuditSummarySnapshot = string.Empty;
            _openQuotesBatchAffordable = true;
            _acceptAllQuotesBtn = null;
            _acceptAllQuotesBtnLbl = null;
            _openQuotesTotalMinor = 0L;
            var auditSummaries = new List<string>(personalDesk.Listings.Count);
            var staleWithdrawBatch = new List<string>(personalDesk.Listings.Count);
            var auditsByListing = new List<(bool hasAudit, TacSimTradeAndShipState.PersonalListingBookAudit audit)>(personalDesk.Listings.Count);
            for (int i = 0; i < personalDesk.Listings.Count; i++)
            {
                var l = personalDesk.Listings[i];
                TacSimTradeAndShipState.PersonalListingBookAudit audit = default;
                bool hasAudit = l.IsOpen && trade != null && trade.TryEvaluatePersonalListingAudit(
                    l.ListingId,
                    l.IsBid,
                    l.GoodCode,
                    l.UnitPriceMinor ?? 0L,
                    l.Venue,
                    out audit);
                auditsByListing.Add((hasAudit, audit));
                if (hasAudit)
                {
                    auditSummaries.Add($"#{l.ListingId}: {audit.BadgeText}");
                    if (audit.IsStale && l.Withdraw.Interactable)
                    {
                        staleWithdrawBatch.Add(l.WithdrawCommand);
                        if (!l.IsBid && audit.SuggestedRepriceCr > 0 && _firstRepriceSuggestedCr == 0)
                        {
                            _firstRepriceSuggestedCr = audit.SuggestedRepriceCr;
                        }
                    }
                }
            }
            for (int s = 0; s < staleWithdrawBatch.Count; s++)
                _staleListingWithdrawCmds.Add(staleWithdrawBatch[s]);
            if (auditSummaries.Count > 0)
                PersonalListingAuditSummarySnapshot = string.Join(" | ", auditSummaries);

            if (staleWithdrawBatch.Count >= 2)
            {
                var batchCard = CreateCardRow(_bookCardsRoot, "StaleListingsBatchCard", new Color(0.32f, 0.16f, 0.10f, 0.96f), 36f);
                var bLbl = CreateText(
                    batchCard.transform,
                    $"[MARKET AUDIT] {staleWithdrawBatch.Count} listings undercut/outbid — withdrawing forfeits listing fees.",
                    11,
                    FontStyle.Bold,
                    TextAnchor.MiddleLeft,
                    new Color(1f, 0.88f, 0.62f));
                SetRect(bLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-196f, -2f));
                string withdrawAll = OneBatch(staleWithdrawBatch);
                _withdrawAllStaleBtn = CreateBookButton(batchCard.transform, "my_listings", WithdrawAllStaleLabel, $"CONFIRM WITHDRAW ({staleWithdrawBatch.Count})", new Color(0.62f, 0.24f, 0.16f), null,
                    withdrawAll);
                SetRect(_withdrawAllStaleBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-188f, 4f), new Vector2(-8f, -4f));
            }

            for (int i = 0; i < personalDesk.Listings.Count; i++)
            {
                var l = personalDesk.Listings[i];
                string capListingId = l.ListingId;
                string wCmd = l.WithdrawCommand;
                bool hasAudit = auditsByListing[i].hasAudit;
                var audit = auditsByListing[i].audit;
                Color bgCol = hasAudit
                    ? (audit.IsStale
                        ? new Color(0.30f, 0.16f, 0.10f, 0.95f)
                        : (audit.StatusKind == "top" ? new Color(0.08f, 0.24f, 0.20f, 0.95f) : new Color(0.09f, 0.19f, 0.30f, 0.95f)))
                    : new Color(0.09f, 0.19f, 0.30f, 0.95f);
                var card = CreateCardRow(_bookCardsRoot, $"MyListingCard_{l.ListingId}", bgCol, 40f);
                string tag = l.IsBid ? "MY BID" : "MY ASK";
                string privTag = l.IsPrivate ? " [PRIVATE]" : string.Empty;
                string orgTag = !string.IsNullOrEmpty(l.OrgLabel) ? $" [ORG: {l.OrgLabel}]" : string.Empty;
                string targetHint = hasAudit && audit.IsStale && !l.IsBid && audit.SuggestedRepriceCr > 0
                    ? $" · Target ~{audit.SuggestedRepriceCr}cr"
                    : string.Empty;
                string auditSuffix = hasAudit ? $" · [{audit.BadgeText}]{targetHint}" : string.Empty;
                var lbl = CreateText(card.transform,
                    $"[{tag} #{l.ListingId}]{privTag}{orgTag} {l.ItemName} · {(l.Quantity.HasValue ? l.Quantity.Value.ToString(CultureInfo.InvariantCulture) : TacSimFeedWords.Unknown)} x {l.UnitPriceText} [{l.PortName}] · {l.Standing}{auditSuffix}{Because(l.Withdraw)}",
                    11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.90f, 0.96f, 1f));
                FitWords(lbl);
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-206f, -2f));
                string showCmd = l.InspectCommand;
                var showBtn = CreateButton(card.transform, "INFO", new Color(0.18f, 0.36f, 0.48f), () => _emitCommand?.Invoke(showCmd));
                SetRect(showBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-200f, 4f), new Vector2(-144f, -4f));
                _listingShowButtons[capListingId] = showBtn;
                if (!l.Withdraw.Offered) continue;
                var btn = CreateBookButton(card.transform, "my_listings", "WITHDRAW", "CONFIRM WITHDRAW", new Color(0.46f, 0.20f, 0.22f),
                    $"Click CONFIRM WITHDRAW to send {wCmd}: it ends the listing and forfeits its fee.", wCmd);
                if (!l.Withdraw.Interactable) btn.interactable = false;
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-140f, 4f), new Vector2(-8f, -4f));
            }

            BookLine("ListingsLine", "my_listings", "You have nothing listed.");

            long availCreditsMinor = trade != null ? trade.CreditsMinor : 0L;
            // Review B-140: 0 credits is broke (not unknown) once balance telemetry is present.
            bool hasKnownCredits = trade != null && trade.HasCreditBalance;
            long openQuotesTotal = 0L;
            int openQuotesCount = 0;
            for (int i = 0; i < personalDesk.Quotes.Count; i++)
            {
                var q = personalDesk.Quotes[i];
                if (!q.IsOpen) continue;
                openQuotesCount++;
                openQuotesTotal += q.TotalMinor ?? 0L;
                // Nobody pays what they were not told (Q-53-7).
                if (q.TotalMinor.HasValue) _openQuoteAcceptCmds.Add(q.AcceptCommand);
            }
            _openQuotesTotalMinor = openQuotesTotal;
            _openQuotesBatchAffordable = !hasKnownCredits || openQuotesTotal <= availCreditsMinor;

            if (openQuotesCount > 0)
            {
                if (hasKnownCredits && openQuotesTotal > availCreditsMinor)
                {
                    OpenQuotesAuditSummarySnapshot = string.Format(
                        CultureInfo.InvariantCulture,
                        "Open Quotes ({0}): Total {1:0.00}cr · Short {2:0.00}cr ({3:0.00}cr avail)",
                        openQuotesCount,
                        openQuotesTotal / 100m,
                        (openQuotesTotal - availCreditsMinor) / 100m,
                        availCreditsMinor / 100m);
                }
                else
                {
                    string availNote = hasKnownCredits
                        ? string.Format(CultureInfo.InvariantCulture, " · All Affordable ({0:0.00}cr avail)", availCreditsMinor / 100m)
                        : string.Empty;
                    OpenQuotesAuditSummarySnapshot = string.Format(
                        CultureInfo.InvariantCulture,
                        "Open Quotes ({0}): Total {1:0.00}cr{2}",
                        openQuotesCount,
                        openQuotesTotal / 100m,
                        availNote);
                }
            }

            if (openQuotesCount >= 2)
            {
                Color batchCol = _openQuotesBatchAffordable
                    ? new Color(0.08f, 0.28f, 0.24f, 0.96f)
                    : new Color(0.32f, 0.16f, 0.10f, 0.96f);
                var qBatchCard = CreateCardRow(_bookCardsRoot, "OpenQuotesBatchCard", batchCol, 36f);
                var qbLbl = CreateText(
                    qBatchCard.transform,
                    $"[QUOTES AUDIT] {OpenQuotesAuditSummarySnapshot}",
                    11,
                    FontStyle.Bold,
                    TextAnchor.MiddleLeft,
                    _openQuotesBatchAffordable ? new Color(0.72f, 0.98f, 0.86f) : new Color(1f, 0.86f, 0.62f));
                SetRect(qbLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-196f, -2f));
                string initLbl = _openQuotesBatchAffordable
                    ? $"ACCEPT ALL ({openQuotesCount})"
                    : "SHORT CREDITS";
                _acceptAllQuotesBtn = CreateButton(
                    qBatchCard.transform,
                    initLbl,
                    _openQuotesBatchAffordable ? new Color(0.14f, 0.54f, 0.36f) : new Color(0.42f, 0.22f, 0.18f),
                    () => TriggerAcceptAllOpenQuotesForTests());
                _acceptAllQuotesBtnLbl = _acceptAllQuotesBtn.GetComponentInChildren<Text>();
                _acceptAllQuotesBtn.interactable = _openQuotesBatchAffordable && _openQuoteAcceptCmds.Count == openQuotesCount && !IsBookActOut(OneBatch(_openQuoteAcceptCmds));
                if (IsBookActOut(OneBatch(_openQuoteAcceptCmds))) _acceptAllQuotesBtnLbl.text = "SENT";
                _twice.Redrawn(OneBatch(_openQuoteAcceptCmds), OpenQuotesAuditSummarySnapshot, ShowAcceptAllQuotes);
                SetRect(_acceptAllQuotesBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-188f, 4f), new Vector2(-8f, -4f));
            }

            foreach (var q in personalDesk.Quotes)
            {
                bool quoteShort = q.IsOpen && hasKnownCredits && q.TotalMinor > availCreditsMinor;
                string affordSuffix = !q.IsOpen || !hasKnownCredits || !q.TotalMinor.HasValue ? string.Empty
                    : quoteShort ? string.Format(CultureInfo.InvariantCulture, " · [SHORT {0:0.00}cr]", (q.TotalMinor.Value - availCreditsMinor) / 100m)
                    : " · [AFFORDABLE]";
                var card = CreateCardRow(_bookCardsRoot, $"OpenQuoteCard_{q.QuoteId}",
                    quoteShort ? new Color(0.30f, 0.16f, 0.10f, 0.95f) : new Color(0.08f, 0.24f, 0.24f, 0.95f), 40f);
                var lbl = CreateText(card.transform,
                    $"[QUOTE #{q.QuoteId}] {q.Summary} · {q.StateText}{affordSuffix}",
                    11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.88f, 0.98f, 0.95f));
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(q.IsOpen ? -136f : -10f, -2f));
                // Nobody pays what they were not told (Q-53-7).
                if (!q.IsOpen || !q.TotalMinor.HasValue) continue;
                var btn = CreateBookButton(card.transform, "my_orders", quoteShort ? "SHORT CREDITS" : "ACCEPT QUOTE", "CONFIRM ACCEPT",
                    quoteShort ? new Color(0.42f, 0.22f, 0.18f) : new Color(0.14f, 0.52f, 0.36f),
                    $"Press again to pay {TacSimMarketBooks.Money(q.TotalMinor.Value)} for quote #{q.QuoteId}.", q.AcceptCommand);
                if (quoteShort) btn.interactable = false;
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-128f, 4f), new Vector2(-8f, -4f));
            }
            BookLine("OrdersLine", "my_orders", "You have no orders.");

            foreach (var sale in personalDesk.Sales)
            {
                var card = CreateCardRow(_bookCardsRoot, $"SaleCard_{sale.SaleId}", new Color(0.09f, 0.19f, 0.30f, 0.95f), 40f);
                var lbl = CreateText(card.transform, $"[SALE #{sale.SaleId}] {sale.Summary} · waits for its goods{Because(sale.AskAgain)}",
                    11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.90f, 0.96f, 1f));
                FitWords(lbl);
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(sale.AskAgain.Offered ? -136f : -10f, -2f));
                if (!sale.AskAgain.Offered) continue;
                var btn = CreateBookButton(card.transform, "my_sales", "ASK AGAIN", "CONFIRM ASK", new Color(0.18f, 0.36f, 0.48f),
                    $"Press again to ask again for the hand-over of sale #{sale.SaleId}. It pays nothing.", sale.AskAgainCommand);
                if (!sale.AskAgain.Interactable) btn.interactable = false;
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-128f, 4f), new Vector2(-8f, -4f));
            }
            BookLine("SalesLine", "my_sales", "No sale of yours waits for its goods.");
        }

        partial void GuideHistory(string commoditySlug, string questTitle, string stepSuffix)
        {
            _questHistorySlug = (commoditySlug ?? string.Empty).Trim().ToLowerInvariant();
            _questHistoryTitle = (questTitle ?? string.Empty).Trim();
            bool showHist = !string.IsNullOrEmpty(_questHistorySlug);
            if (_historyQuestBanner != null)
            {
                _historyQuestBanner.SetActive(showHist);
                if (showHist && _historyQuestLabel != null)
                {
                    string lbl = _questHistorySlug.Replace('_', ' ').ToUpperInvariant();
                    string titleSuffix = string.IsNullOrEmpty(_questHistoryTitle) ? string.Empty : $" — {_questHistoryTitle}";
                    _historyQuestLabel.text = $"[QUEST] 24-WEEK TREND: {lbl}{titleSuffix}{stepSuffix}";
                }
            }
            UpdateHistoryVerticalLayout();
            HighlightGoodButtons(FindHistoryGoodIndex(SelectedHistoryGood));
        }

        private void HighlightGoodButtons(int selectedIdx)
        {
            int questIdx = FindHistoryGoodIndex(_questHistorySlug);
            for (int i = 0; i < _goodBtnImages.Count; i++)
            {
                if (_goodBtnImages[i] == null) continue;
                if (i == selectedIdx && i == questIdx)
                    _goodBtnImages[i].color = new Color(0.74f, 0.54f, 0.12f, 1f);
                else if (i == selectedIdx)
                    _goodBtnImages[i].color = new Color(0.22f, 0.66f, 0.88f, 1f);
                else if (i == questIdx)
                    _goodBtnImages[i].color = new Color(0.46f, 0.34f, 0.10f, 0.96f);
                else
                    _goodBtnImages[i].color = new Color(0.14f, 0.26f, 0.38f, 0.92f);
            }
        }

        // ---- The lots, and what is for sale

        private readonly PortFeedPane _ownLotsFeed = new PortFeedPane(TacSimMarketBooks.Feed, "lots");
        private readonly PortFeedPane _forSaleFeed = new PortFeedPane(TacSimMarketBooks.Feed, "assets");

        private void BuildLots()
        {
            _lotPartInput = CreateMiniInput(_lotInspectorPanel.transform.Find("LotInspectorBarRow"), "Split Off", string.Empty);
            _lotPartInput.onValueChanged.AddListener(_ => DrawLots());
            _lotRows = NewDeskRows(NewDeskScroll(_lotInspectorPanel.transform, "LotRowsScroll", -34f), SendLotAct, () => _ownLotsFeed.View("lots"));
            // A part is split off once for each press, and not again before the list says what is left.
            _lotRows.OnePressWaits = () => _ownLotsFeed.Awaits("lots");
            DrawLots();
            DrawForSale();
        }

        private void DrawForSale()
        {
            _postTarget.Draw(TacSimLotActs.SaleChoices(_ownLotsFeed.View("lots"), _forSaleFeed.View("assets")));
            RefreshPersonalPostPricingAssistant();
        }

        partial void HistoryRoomChanged()
        {
            _ownLotsFeed.Refresh();
            _forSaleFeed.Refresh();
        }

        // ---- What the desks of this tab are drawn with

        private TacSimActRows _lotRows;
        private InputField _lotPartInput;
        internal string LotsShown => _lotRows.Shown;
        internal List<Button> LotButtons(string label) => _lotRows.Buttons(label);

        /// <summary>A list that scrolls, from <paramref name="top"/> to the bottom of its panel.</summary>
        private RectTransform NewDeskScroll(Transform panel, string name, float top)
        {
            BuildCardSection(panel, name, top - 10f, top, out var content);
            var scroll = content.parent.GetComponent<RectTransform>();
            SetRect(scroll, Vector2.zero, Vector2.one, new Vector2(0f, 4f), new Vector2(0f, top));
            scroll.gameObject.SetActive(true);
            return content.GetComponent<RectTransform>();
        }

        private RectTransform NewDeskSection(RectTransform content, string name, string title)
        {
            var section = new GameObject(name, typeof(RectTransform));
            section.transform.SetParent(content, false);
            var column = section.AddComponent<VerticalLayoutGroup>();
            column.spacing = 4f;
            column.childControlWidth = true;
            column.childControlHeight = false;
            column.childForceExpandWidth = true;
            column.childForceExpandHeight = false;
            if (title != null)
            {
                var head = CreateText(section.transform, title.ToUpperInvariant(), 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.76f, 0.94f, 1f));
                head.rectTransform.sizeDelta = new Vector2(0f, 18f);
            }
            return section.GetComponent<RectTransform>();
        }

        private TacSimActRows NewDeskRows(RectTransform rows, Action<string> send, Func<PortSectionView> view)
        {
            var layout = rows.GetComponent<VerticalLayoutGroup>();
            layout.childControlHeight = false;
            var line = CreateText(rows, string.Empty, 11, FontStyle.Italic, TextAnchor.UpperLeft, new Color(0.75f, 0.86f, 0.94f));
            line.rectTransform.sizeDelta = new Vector2(0f, 30f);
            return new TacSimActRows(rows, line, 110,
                at => CreatePanel(at, "ActRow", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.07f, 0.14f, 0.22f, 0.94f)),
                at => CreateText(at, string.Empty, 11, FontStyle.Normal, TextAnchor.UpperLeft, Color.white),
                (at, press) => CreateButton(at, string.Empty, new Color(0.14f, 0.38f, 0.48f), press),
                _twice, send, view);
        }

        private void SendLotAct(string command)
        {
            SendInTurn(command);
            _ownLotsFeed.Refresh();
        }

        private void DrawLots()
        {
            var view = _ownLotsFeed.View("lots");
            int? part = int.TryParse(_lotPartInput.text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int typed) ? typed : (int?)null;
            _lotRows.Draw(TacSimLotActs.LotCards(view.Data, LotActs, _ => part), TacSimSquadFeeds.ListLine(view, TacSimLotActs.NoLots));
        }

        private IEnumerable<TacSimAct> LotActs(JsonNode row)
        {
            string lot = row.Str("lot", string.Empty);
            yield return new TacSimAct
            {
                Label = "POST ASK",
                Local = () =>
                {
                    SetPersonalPostOpen(true);
                    _postTarget.Choose(lot);
                }
            };
            yield return TacSimAct.Free("LINEAGE", TacSimEconomyParsers.FormatInvLotInspectCommand(lot));
        }
        private TacSimChoiceList _postTarget;

        internal TacSimChoiceList PostTarget => _postTarget;

        /// <summary>A button in this row that opens a list over the tab.</summary>
        private TacSimChoiceList NewChoiceList(Transform row, string name, Action chosen) => NewChoiceList(row, name, HistoryTabBody, chosen);

        private TacSimChoiceList NewChoiceList(Transform row, string name, GameObject tab, Action chosen)
        {
            TacSimChoiceList list = null;
            var button = CreateButton(row, string.Empty, new Color(0.10f, 0.22f, 0.32f), () => list.Toggle());
            var panel = CreatePanel(tab.transform, name, Vector2.zero, Vector2.one, new Vector2(0f, 4f), new Vector2(0f, -162f), new Color(0.03f, 0.08f, 0.14f, 1f));
            list = new TacSimChoiceList(button, panel, NewDeskRows(NewDeskScroll(panel.transform, "Choices", 0f), _ => { }, () => PortSectionView.Loading), chosen);
            return list;
        }

        /// <summary>The row of a lot, for its good and its size. Null for a thing that is no lot.</summary>
        private JsonNode LotRow(string lot) => TacSimFeedWords.Rows(_ownLotsFeed.View("lots").Data).Find(one => one.Str("lot") == lot);
    }
}
