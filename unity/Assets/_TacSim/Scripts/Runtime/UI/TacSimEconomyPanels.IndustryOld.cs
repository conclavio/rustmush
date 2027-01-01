using System;
using System.Collections.Generic;
using System.Globalization;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The tab Works &amp; yard as it was before the desk with the sidebar: its three rows of buttons, the catalog, the cards and the row under
    /// the posture. It stands until each section of the new desk has its page, and goes as a whole then.
    /// </summary>
    public sealed partial class TacSimEconomyPanels
    {
        private DeskSheet _industrySheet;
        private DeskSheet IndustrySheet => _industrySheet ??= new DeskSheet
        {
            Root = () => _industryOrderCardsRoot, Redraw = () => RebuildIndustryOrderCards(), Texts = _bayTexts, Acts = _bayActBtns,
        };

        /// <summary>Launches a rig with a mind. The posture and the captives stand on the cards below.</summary>
        private GameObject _posturePanel;
        private int _autonomyRigSlot = 1;
        private Text _autonomyRigSlotBtnLbl;
        private InputField _autonomyLaunchMindInput;
        private InputField _autonomyLaunchOrgInput;
        private Button _autonomyLaunchMindBtn;
        // Wave OK: The corridor atlas, the world clock and the rules packs
        private GameObject _corridorAtlasPanel;
        private int _corridorPresetIndex;
        private InputField _corridorRouteInput;
        private InputField _rulesPackRefInput;
        private Button _corridorShowBtn;
        private Button _corridorRulesBtn;
        private Button _corridorDomainBtn;
        private Button _worldTimeBtn;
        private Button _rulesPackListBtn;
        private Button _rulesPackShowBtn;
        public bool IsCorridorAtlasOpen => _corridorAtlasPanel != null && _corridorAtlasPanel.activeSelf;
        private Transform _industryOrderCardsRoot;
        private GameObject _industryOrderCardsPanel;
        private Text _industryOutputText;
        private GameObject _industryCatalogPanel;
        private Transform _industryCatalogRoot;
        private InputField _industryBatchQtyInput;
        private InputField _industryOrgInput;
        private TacSimEconomyParsers.IndustryCatalogCategory _selectedIndustryCategory =
            TacSimEconomyParsers.IndustryCatalogCategory.Refining;
        private readonly Dictionary<TacSimEconomyParsers.IndustryCatalogCategory, Button> _industryCatButtons =
            new Dictionary<TacSimEconomyParsers.IndustryCatalogCategory, Button>();
        private readonly Dictionary<TacSimEconomyParsers.IndustryCatalogCategory, Image> _industryCatButtonImgs =
            new Dictionary<TacSimEconomyParsers.IndustryCatalogCategory, Image>();
        private Button _firstCatalogQuoteBtn;
        private RectTransform _industryViewportRect;
        private GameObject _industryQuestBanner;
        private Image _industryQuestBannerBg;
        private Text _industryQuestLabel;
        private Text _industryQuestBtnLabel;
        private string _industryQuestCommand = string.Empty;
        private bool _industryQuestIsWayfinder;
        private bool _industryQuestIsClearHold;
        /// <summary>The button shows what the Co-op's yard would do with her.</summary>
        private bool _industryQuestIsYard;
        private bool _industryQuestClosesTradeModal;

        public event Action OnIndustryQuestWayfinderRequested;
        public event Action OnIndustryQuestTurnInDispatched;
        public event Action OnIndustryQuestClearHoldRequested;
        private InputField _bayHullInput;
        public TacSimEconomyParsers.IndustryCatalogCategory SelectedIndustryCategory => _selectedIndustryCategory;
        public int VisibleIndustryCatalogCountSnapshot { get; private set; }
        public string IndustryCatalogSummarySnapshot { get; private set; } = string.Empty;
        public void SelectIndustryCatalogCategoryForTests(TacSimEconomyParsers.IndustryCatalogCategory category)
        {
            if (_industryCatButtons.TryGetValue(category, out var btn) && btn != null)
            {
                btn.onClick.Invoke();
                return;
            }
            _selectedIndustryCategory = category;
            RebuildIndustryCatalogCards();
        }

        public void SetIndustryBatchQtyForTests(int qty)
        {
            if (_industryBatchQtyInput != null)
                _industryBatchQtyInput.text = Math.Max(1, Math.Min(99, qty)).ToString(CultureInfo.InvariantCulture);
            RebuildIndustryCatalogCards();
        }

        public void SetIndustryOrgForTests(string orgName)
        {
            if (_industryOrgInput != null)
                _industryOrgInput.text = orgName ?? string.Empty;
            RebuildIndustryCatalogCards();
        }

        public bool TriggerFirstCatalogQuoteForTests()
        {
            if (_firstCatalogQuoteBtn == null || !_firstCatalogQuoteBtn.interactable) return false;
            _firstCatalogQuoteBtn.onClick.Invoke();
            return true;
        }

        public void SetCorridorAtlasOpen(bool open)
        {
            if (_corridorAtlasPanel == null) return;
            _corridorAtlasPanel.SetActive(open);
            UpdateIndustryVerticalLayout();
        }

        public void SetCorridorAtlasInputsForTests(
            string routeId = "ceres_stickney",
            string packRef = "")
        {
            if (_corridorRouteInput != null) _corridorRouteInput.text = routeId ?? string.Empty;
            if (_rulesPackRefInput != null) _rulesPackRefInput.text = packRef ?? string.Empty;
        }

        public bool TriggerCorridorAtlasActionForTests(string action)
        {
            Button btn = (action ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "show" => _corridorShowBtn,
                "rules" => _corridorRulesBtn,
                "domain" => _corridorDomainBtn,
                "time" => _worldTimeBtn,
                "pack_list" => _rulesPackListBtn,
                "pack_show" => _rulesPackShowBtn,
                _ => null
            };
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        public void SetAutonomyInputsForTests(int rigSlot = 1, string launchMind = "", string launchOrg = "")
        {
            _autonomyRigSlot = Mathf.Clamp(rigSlot, 1, 4);
            if (_autonomyRigSlotBtnLbl != null) _autonomyRigSlotBtnLbl.text = $"Rig {_autonomyRigSlot}";
            if (_autonomyLaunchMindInput != null) _autonomyLaunchMindInput.text = launchMind ?? string.Empty;
            if (_autonomyLaunchOrgInput != null) _autonomyLaunchOrgInput.text = launchOrg ?? string.Empty;
        }
        public bool IsIndustryQuestBannerVisible => _industryQuestBanner != null && _industryQuestBanner.activeSelf;
        public string IndustryQuestBannerTextForTests => _industryQuestLabel != null ? _industryQuestLabel.text : string.Empty;
        public string IndustryQuestButtonLabelForTests => _industryQuestBtnLabel != null ? _industryQuestBtnLabel.text : string.Empty;
        public Color IndustryQuestBannerColorSnapshot => _industryQuestBannerBg != null ? _industryQuestBannerBg.color : Color.clear;

        public bool TriggerIndustryQuestActionForTests()
        {
            if (!IsIndustryQuestBannerVisible) return false;
            if (_industryQuestIsClearHold)
            {
                OnIndustryQuestClearHoldRequested?.Invoke();
                return true;
            }
            if (_industryQuestIsYard)
            {
                ShowYard();
                return true;
            }
            if (_industryQuestIsWayfinder)
            {
                OnIndustryQuestWayfinderRequested?.Invoke();
                return true;
            }
            if (string.IsNullOrEmpty(_industryQuestCommand)) return false;
            _emitCommand?.Invoke(_industryQuestCommand);
            if (_industryQuestClosesTradeModal)
                OnIndustryQuestTurnInDispatched?.Invoke();
            return true;
        }

        private void UpdateIndustryVerticalLayout()
        {
            float y = -132f;
            if (_industryQuestBanner != null && _industryQuestBanner.activeSelf)
            {
                var rt = _industryQuestBanner.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 38f), new Vector2(0f, y));
                y -= 42f;
            }
            if (IsPostureOpen)
            {
                var rt = _posturePanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 38f), new Vector2(0f, y));
                y -= 42f;
            }
            if (_corridorAtlasPanel != null && _corridorAtlasPanel.activeSelf)
            {
                var rt = _corridorAtlasPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 72f), new Vector2(0f, y));
                y -= 76f;
            }
            if (_benchPanel != null && _benchPanel.activeSelf)
            {
                var rt = _benchPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 38f), new Vector2(0f, y));
                y -= 42f;
            }
            // The operations take the height down to the server's words, and the lists of the works wait behind them.
            foreach (var list in new[] { _industryOrderCardsPanel, _industryCatalogPanel })
                if (list != null) TacSimWindowRoom.StepBack(list, IsOperationsOpen);
            bool orders = !IsOperationsOpen && _industryOrderCardsPanel != null && _industryOrderCardsPanel.activeSelf;
            bool catalog = !IsOperationsOpen && _industryCatalogPanel != null && _industryCatalogPanel.activeSelf;
            var last = IsOperationsOpen ? _operationsPanel : catalog ? _industryCatalogPanel : orders ? _industryOrderCardsPanel : null;
            float reply = ReplyHeight(_industryOutputText, LeastReply, last);
            // Where the lower one begins does not go by the words, or its rows would move with each answer.
            if (orders && catalog)
            {
                float high = Mathf.Floor((BodyHeight + y - LeastReply - OverReply) * 0.5f);
                SetRect(_industryOrderCardsPanel.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - high + 4f), new Vector2(0f, y - 2f));
                y -= high;
            }
            if (last != null) Stretch(last, IsOperationsOpen ? y : y - 2f, reply);
            PlaceReply(_industryViewportRect, last != null, reply, y);
        }

        private string ResolveBayTarget()
        {
            if (_bayHullInput != null && !string.IsNullOrWhiteSpace(_bayHullInput.text))
                return _bayHullInput.text.Trim();
            string active = ResolveEscortHullDbref();
            return !string.IsNullOrEmpty(active) ? active : "ship";
        }

        private void BuildIndustryTab(Transform parent)
        {
            IndustryTabBody = CreatePanel(parent, "IndustryTabBody", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -154f), Color.clear);

            var topRow = CreateRow(IndustryTabBody.transform, "WorksStatusRow", -38f, 0f);
            _bayHullInput = CreateMiniInput(topRow, "Ship", string.Empty);
            CreateButton(topRow, "Ship Bay", new Color(0.18f, 0.42f, 0.36f), () => ShowBay(_bayHullInput != null ? _bayHullInput.text : string.Empty));
            CreateButton(topRow, "Core Shop", new Color(0.32f, 0.26f, 0.48f), () => SetCoreShopOpen(!_coreShopOpen));
            CreateButton(topRow, "Ship Mind", new Color(0.28f, 0.30f, 0.50f), () => SetMindAboardOpen(!IsMindAboardOpen));
            CreateButton(topRow, "Posture", new Color(0.20f, 0.38f, 0.50f), () => SetPostureOpen(!IsPostureOpen));
            CreateButton(topRow, "Atlas/Clock", new Color(0.26f, 0.34f, 0.52f), () => SetCorridorAtlasOpen(!IsCorridorAtlasOpen));
            CreateButton(topRow, "Mind Market", new Color(0.32f, 0.24f, 0.50f), () => OpenMindTerminal(MindTerminalTab.Market));
            CreateButton(topRow, "Mind Workshop", new Color(0.26f, 0.26f, 0.50f), () => OpenMindTerminal(MindTerminalTab.Workshop));
            CreateButton(topRow, "Mind Bench", new Color(0.24f, 0.32f, 0.52f), () => SetBenchOpen(!IsBenchOpen));
            CreateButton(topRow, "Operations", new Color(0.26f, 0.30f, 0.48f), () => SetOperationsOpen(!IsOperationsOpen));

            var recipeRow = CreateRow(IndustryTabBody.transform, "WorksRecipesRow", -82f, -44f);
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.Refining, "Refining");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.Munitions, "Munitions");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.Parts, "Parts");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.Modules, "Modules");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.LightYard, "Light Yard");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.HeavyYard, "Heavy Yard");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.Drydock, "Co-op Yard");

            var orderRow = CreateRow(IndustryTabBody.transform, "OrderEscrowRow", -126f, -88f);
            _industryBatchQtyInput = CreateMiniInput(orderRow, "Qty", "1");
            _industryBatchQtyInput.onValueChanged.AddListener(_ => RebuildIndustryCatalogCards());
            _industryOrgInput = CreateMiniInput(orderRow, "Org (opt)", string.Empty);
            _industryOrgInput.onEndEdit.AddListener(_ => RefreshIndustryCards());
            CreateButton(orderRow, "Refresh Works", new Color(0.16f, 0.36f, 0.48f), RefreshWorks);

            _industryQuestBanner = CreatePanel(IndustryTabBody.transform, "IndustryQuestBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -170f), new Vector2(0f, -132f), new Color(0.32f, 0.24f, 0.08f, 0.94f));
            _industryQuestBannerBg = _industryQuestBanner.GetComponent<Image>();
            _industryQuestLabel = CreateText(_industryQuestBanner.transform, "[QUEST] REFIT DRAY-P", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.94f, 0.72f));
            SetRect(_industryQuestLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-216f, -2f));
            var iqBtn = CreateButton(_industryQuestBanner.transform, "Refit to Prospector", new Color(0.56f, 0.39f, 0.10f), () => TriggerIndustryQuestActionForTests());
            SetRect(iqBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 4f), new Vector2(-8f, -4f));
            _industryQuestBtnLabel = iqBtn.GetComponentInChildren<Text>();
            _industryQuestBanner.SetActive(false);

            _posturePanel = CreatePanel(IndustryTabBody.transform, "PostureAndRigLaunchPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -170f), new Vector2(0f, -132f), new Color(0.05f, 0.13f, 0.22f, 0.96f));
            var cabRow = CreateRow(_posturePanel.transform, "RigLaunchRow", -32f, -4f);
            CreateButton(cabRow, "Rigs & Cabs", new Color(0.16f, 0.44f, 0.40f), () => OnWorldTabRequested?.Invoke(SceneIntelTab.FieldRigs));
            var slotCycleBtn = CreateButton(cabRow, "Rig 1", new Color(0.26f, 0.30f, 0.44f), () =>
            {
                _autonomyRigSlot = (_autonomyRigSlot % 4) + 1;
                if (_autonomyRigSlotBtnLbl != null) _autonomyRigSlotBtnLbl.text = $"Rig {_autonomyRigSlot}";
            });
            _autonomyRigSlotBtnLbl = slotCycleBtn.GetComponentInChildren<Text>();
            _autonomyLaunchMindInput = CreateMiniInput(cabRow, "Mind", string.Empty);
            _autonomyLaunchOrgInput = CreateMiniInput(cabRow, "Org", string.Empty);
            _autonomyLaunchMindBtn = CreateConfirmButton(
                cabRow,
                "Launch Mind",
                "CONFIRM GO",
                new Color(0.14f, 0.48f, 0.36f),
                onFirstClickPreview: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatTvLaunchMindCommand(
                        _autonomyRigSlot,
                        _autonomyLaunchMindInput != null ? _autonomyLaunchMindInput.text : string.Empty,
                        _autonomyLaunchOrgInput != null ? _autonomyLaunchOrgInput.text : string.Empty,
                        commit: false);
                    NotifyIndustryConfirm(string.IsNullOrEmpty(cmd) ? "Enter filed:<lic> or draft:<name>" : cmd);
                },
                sends: () => TacSimEconomyParsers.FormatTvLaunchMindCommand(
                        _autonomyRigSlot,
                        _autonomyLaunchMindInput != null ? _autonomyLaunchMindInput.text : string.Empty,
                        _autonomyLaunchOrgInput != null ? _autonomyLaunchOrgInput.text : string.Empty,
                        commit: true));
            _posturePanel.SetActive(false);

            // Wave OK: The atlas, the world clock and the rules packs are read, and the tab shows the server's words.
            _corridorAtlasPanel = CreatePanel(IndustryTabBody.transform, "CorridorAtlasAndClockPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -204f), new Vector2(0f, -132f), new Color(0.06f, 0.12f, 0.23f, 0.96f));
            var corRow = CreateRow(_corridorAtlasPanel.transform, "CorridorAtlasRow", -32f, -4f);
            CreateButton(corRow, "Cycle Route", new Color(0.24f, 0.30f, 0.46f), () =>
            {
                _corridorPresetIndex = (_corridorPresetIndex + 1) % TacSimEconomyParsers.ShippedCorridorPresetIds.Length;
                if (_corridorRouteInput != null)
                    _corridorRouteInput.text = TacSimEconomyParsers.ShippedCorridorPresetIds[_corridorPresetIndex];
            });
            _corridorRouteInput = CreateMiniInput(corRow, "Route", "ceres_stickney");
            _corridorShowBtn = CreateButton(corRow, "Show", new Color(0.18f, 0.36f, 0.50f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatCorridorShowCommand(_corridorRouteInput != null ? _corridorRouteInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _corridorRulesBtn = CreateButton(corRow, "Hazard", new Color(0.46f, 0.28f, 0.16f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatCorridorRulesCommand(_corridorRouteInput != null ? _corridorRouteInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _corridorDomainBtn = CreateButton(corRow, "Domains", new Color(0.28f, 0.26f, 0.48f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatCorridorDomainCommand(_corridorRouteInput != null ? _corridorRouteInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _worldTimeBtn = CreateButton(corRow, "Clock", new Color(0.16f, 0.42f, 0.40f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatWorldTimeShowCommand()));
            _rulesPackListBtn = CreateButton(corRow, "Packs", new Color(0.20f, 0.36f, 0.46f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatRulesPackListCommand()));

            var packRow = CreateRow(_corridorAtlasPanel.transform, "RulesPackRow", -66f, -36f);
            _rulesPackRefInput = CreateMiniInput(packRow, "Pack@v [from]", string.Empty);
            _rulesPackShowBtn = CreateButton(packRow, "Show Pack", new Color(0.22f, 0.38f, 0.48f), () =>
            {
                // The pack, and after it the entry to go on from, as the server's own words name them.
                string[] typed = (_rulesPackRefInput != null ? _rulesPackRefInput.text : string.Empty).Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
                string cmd = TacSimEconomyParsers.FormatRulesPackShowCommand(typed.Length > 0 ? typed[0] : string.Empty, typed.Length > 1 ? typed[1] : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _corridorAtlasPanel.SetActive(false);

            BuildBench();

            BuildOperations();

            _industryOrderCardsPanel = BuildCardSection(IndustryTabBody.transform, "IndustryOrderCardsPanel", -286f, -134f, out _industryOrderCardsRoot);
            _industryOrderCardsPanel.SetActive(false);

            _industryCatalogPanel = BuildCardSection(IndustryTabBody.transform, "IndustryCatalogPanel", -432f, -286f, out _industryCatalogRoot);
            _industryCatalogPanel.SetActive(true);

            _industryOutputText = BuildScrollOutput(IndustryTabBody.transform, "IndustryViewport", -286f, out _industryViewportRect);
            RebuildIndustryCatalogCards();
            UpdateIndustryVerticalLayout();
            IndustryTabBody.SetActive(false);
        }

        private void AddIndustryCategoryButton(Transform parent, TacSimEconomyParsers.IndustryCatalogCategory cat, string label)
        {
            int count = TacSimEconomyParsers.GetIndustryCatalogEntries(cat).Count;
            if (count > 0) label = $"{label} ({count})";
            var btn = CreateButton(parent, label, new Color(0.14f, 0.28f, 0.40f), () =>
            {
                _selectedIndustryCategory = cat;
                RebuildIndustryCatalogCards();
            });
            _industryCatButtons[cat] = btn;
            _industryCatButtonImgs[cat] = btn.GetComponent<Image>();
        }

        private int ResolveIndustryBatchQty()
        {
            if (_industryBatchQtyInput != null &&
                int.TryParse(_industryBatchQtyInput.text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int q))
            {
                return Math.Max(1, Math.Min(MostRuns, q));
            }
            return 1;
        }

        private string ResolveIndustryOrg()
        {
            return _industryOrgInput != null ? (_industryOrgInput.text ?? string.Empty).Trim() : string.Empty;
        }

        public void RebuildIndustryCatalogCards()
        {
            if (_industryCatalogRoot == null || _industryCatalogPanel == null) return;
            ClearCardsContainer(_industryCatalogRoot, _industryCatalogPanel);
            _firstCatalogQuoteBtn = null;
            VisibleIndustryCatalogCountSnapshot = 0;
            IndustryCatalogSummarySnapshot = string.Empty;

            foreach (var kv in _industryCatButtonImgs)
            {
                if (kv.Value != null)
                {
                    kv.Value.color = kv.Key == _selectedIndustryCategory
                        ? new Color(0.14f, 0.50f, 0.66f)
                        : new Color(0.14f, 0.28f, 0.40f);
                }
            }

            int batchQty = ResolveIndustryBatchQty();
            var summaryLines = new List<string>();

            _industryCatalogPanel.SetActive(true);
            if (_selectedIndustryCategory == TacSimEconomyParsers.IndustryCatalogCategory.Drydock)
            {
                DrawYard();
            }
            else
            {
                var entries = TacSimEconomyParsers.GetIndustryCatalogEntries(_selectedIndustryCategory);
                VisibleIndustryCatalogCountSnapshot = entries.Count;
                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i];
                    var row = CreateCardRow(_industryCatalogRoot, $"IndCat_{e.Id}",
                        IsAsked(e.Id) ? AskedRow : e.HeavyYardOnly ? new Color(0.18f, 0.14f, 0.24f, 0.94f) : new Color(0.08f, 0.16f, 0.24f, 0.94f), 44f);
                    string heavyTag = e.HeavyYardOnly ? " [HEAVY]" : string.Empty;
                    string txt = $"{e.Label}{heavyTag} ({WorkWords(e.WorkUnits)})\n{e.InputsSummary} -> {e.OutputSummary}";
                    summaryLines.Add(txt);

                    var lbl = CreateText(row.transform, GoodsByName(txt), 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-100f, -2f));

                    int runs = e.IsYard ? 1 : RunsOf(e.Id, batchQty);
                    var qBtn = CreateButton(row.transform, IsAsked(e.Id) ? "SHOWN" : runs > 1 ? $"QUOTE {runs}x" : "QUOTE", new Color(0.18f, 0.34f, 0.48f), () => AskQuote(e.Id, runs));
                    SetRect(qBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-92f, 5f), new Vector2(-8f, -5f));
                    if (_firstCatalogQuoteBtn == null) _firstCatalogQuoteBtn = qBtn;
                }
            }

            IndustryCatalogSummarySnapshot = string.Join(" | ", summaryLines);
            UpdateIndustryVerticalLayout();
        }

        /// <summary>The digest of what the cards of the Industry tab show now. Null when they show nothing.</summary>
        private ulong? _drawnIndustryData;
        /// <summary>How often the Industry tab has drawn its cards.</summary>
        public int IndustryDrawCount { get; private set; }

        /// <summary>Draws the cards of the Industry tab, and leaves them alone when nothing that they draw has changed: a pose in the room is a line too.</summary>
        public void RefreshIndustryCards()
        {
            if (IsShown(IndustryTabBody)) RebuildIndustryOrderCards(onlyIfChanged: true);
        }

        private void RebuildIndustryOrderCards(bool onlyIfChanged = false)
        {
            SettleBooking();
            ulong data = TacSimDrawnData.Digest(
                BayDrawnFrom(), WorksDrawnFrom(), MindDrawnFrom(), YardDrawnFrom(), FieldDrawnFrom(),
                IsBenchOpen ? DrawnFrom(_provingFeed) : null, IsBenchOpen && _reportOf != null ? DrawnFrom(_reportFeed) : null,
                _selectedIndustryCategory, ResolveIndustryOrg(), ResolveIndustryBatchQty(), ResolveBayTarget());
            if (onlyIfChanged && data == _drawnIndustryData) return;
            _drawnIndustryData = data;
            IndustryDrawCount++;
            ClearCardsContainer(_industryOrderCardsRoot, _industryOrderCardsPanel);
            _mindProvingReportNextBtn = null;
            _mindProvingCancelBtns.Clear();
            _mindProvingForgetBtns.Clear();

            if (_industryOrderCardsRoot == null || _industryOrderCardsPanel == null) return;
            if (!_bayFeed.IsShown && !IsPostureOpen && !IsBenchOpen)
            {
                UpdateIndustryVerticalLayout();
                return;
            }

            _industryOrderCardsPanel.SetActive(true);
            UpdateIndustryVerticalLayout();

            _bayActBtns.Clear();
            _bayPickBtns.Clear();
            _bayTexts.Clear();
            if (_selectedIndustryCategory == TacSimEconomyParsers.IndustryCatalogCategory.Drydock)
                RebuildIndustryCatalogCards();
            DrawIndustryDesks();
        }

        private void NotifyIndustryConfirm(string command)
        {
            if (_industryOutputText != null)
                _industryOutputText.text = $"<color=#FFCC66>Click again to confirm order: <b>{MushProtocol.EscapeUnityRichText(command)}</b></color>";
        }
    }
}
