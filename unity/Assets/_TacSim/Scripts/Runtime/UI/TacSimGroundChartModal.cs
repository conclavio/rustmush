using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    public sealed class GroundChartPort
    {
        public string Glyph = "P";
        public string Port = string.Empty;
        public int LatMdeg;
        public int LonMdeg;
        public bool Drawn;
    }

    public sealed class GroundChartSite
    {
        public string Letter = "A";
        public string Site = string.Empty;
        public string Entry = string.Empty;
        public string Venue = string.Empty;
        /// <summary>What the site is, or null.</summary>
        public TacSimPlaceAbout About;
        public int LatMdeg;
        public int LonMdeg;
        public string Survey = string.Empty;
        public string Tenure = string.Empty;
        public string Passage = string.Empty;
        /// <summary>By the player's own clock. Null when no passage is planned, as is the fuel that it burns.</summary>
        public double? PassageIcSecs;
        public int? PassageBurnTonnes;
        public bool Here;
        public bool Dark;
        public string BestLine = string.Empty;
        /// <summary>The ore and the grade of the player's best reading there, or null when they have none.</summary>
        public string BestFamily;
        public string BestGrade;
        /// <summary>The worse word when that reading allows two, or null.</summary>
        public string BestGradeLow;
        /// <summary>Blocks that nobody claims, open or common.</summary>
        public int FreeBlockCount;
        /// <summary>The same blocks one by one, and those that are claimed or held.</summary>
        public int OpenBlockCount, CommonsBlockCount, ClaimedBlockCount, HeldBlockCount;
        /// <summary>The passage is for what the ship has aboard, and not for a full hold.</summary>
        public bool IsAtLoad;
    }

    /// <summary>
    /// Decoded live `body.ground` planetary survey grid &amp; prospecting site listing
    /// (mirrors `crates/tacsim/src/port/ground_chart.rs` and `web/src/lib/quarry.ts`).
    /// </summary>
    public sealed class GroundChartFrame
    {
        public string Title = string.Empty;
        public int Width;
        public int Height;
        public char[] Glyphs;
        public string Body = string.Empty;
        public string Name = string.Empty;
        public string Family = string.Empty;
        public string FamilyWord = string.Empty;
        public string Footer = string.Empty;
        public readonly List<string> Families = new List<string>();
        public readonly List<GroundChartPort> Ports = new List<GroundChartPort>();
        public readonly List<GroundChartSite> Sites = new List<GroundChartSite>();
        public readonly List<string> Lines = new List<string>();

        public static Vector2 ProjectLatLonToUv(int latMdeg, int lonMdeg)
        {
            float u = Mathf.Clamp01(lonMdeg / 360000f);
            float v = Mathf.Clamp01((latMdeg + 90000f) / 180000f);
            return new Vector2(u, v);
        }

        public static GroundChartFrame FromJson(JsonNode raw)
        {
            if (raw == null || !raw.IsObject || raw.Bool("refused", false))
                return null;

            var g = raw["ground"];
            if (g == null || !g.IsObject)
                return null;

            int w = Mathf.Clamp(raw.Int("width", 56), 1, 256);
            int h = Mathf.Clamp(raw.Int("height", 28), 1, 256);
            var rowsNode = raw["rows"];
            char[] glyphs = (rowsNode != null && rowsNode.IsArray && rowsNode.AsArray().Count > 0)
                ? TacSimTerrainDecoder.DecodeRleGlyphRows(rowsNode, w, h)
                : new char[w * h];

            var frame = new GroundChartFrame
            {
                Title = raw.Str("title", g.Str("name", "Planetary Ground Survey")),
                Width = w,
                Height = h,
                Glyphs = glyphs,
                Body = g.Str("body", string.Empty),
                Name = g.Str("name", string.Empty),
                Family = g.Str("family", string.Empty),
                FamilyWord = g.Str("family_word", g.Str("family", "volatiles")),
                Footer = g.Str("footer", string.Empty)
            };

            var fams = g["families"].AsArray();
            if (fams != null)
            {
                for (int i = 0; i < fams.Count; i++)
                {
                    string f = fams[i].AsString().Trim();
                    if (!string.IsNullOrEmpty(f))
                        frame.Families.Add(f);
                }
            }

            var portsArr = g["ports"].AsArray();
            if (portsArr != null)
            {
                for (int i = 0; i < portsArr.Count; i++)
                {
                    var p = portsArr[i];
                    if (!p.IsObject) continue;
                    frame.Ports.Add(new GroundChartPort
                    {
                        Glyph = p.Str("glyph", "P"),
                        Port = p.Str("port", string.Empty),
                        LatMdeg = p.Int("lat_mdeg", 0),
                        LonMdeg = p.Int("lon_mdeg", 0),
                        Drawn = p.Bool("drawn", true)
                    });
                }
            }

            var sitesArr = g["sites"].AsArray();
            if (sitesArr != null)
            {
                for (int i = 0; i < sitesArr.Count; i++)
                {
                    var s = sitesArr[i];
                    if (!s.IsObject) continue;
                    frame.Sites.Add(new GroundChartSite
                    {
                        Letter = s.Str("letter", "?"),
                        Site = s.Str("site", string.Empty),
                        Entry = s.Str("entry", string.Empty),
                        Venue = s.Str("venue", string.Empty),
                        About = TacSimPlaceAbout.Of(s),
                        LatMdeg = s.Int("lat_mdeg", 0),
                        LonMdeg = s.Int("lon_mdeg", 0),
                        Survey = s.Str("survey", string.Empty),
                        Tenure = s.Str("tenure", string.Empty),
                        Passage = s.Str("passage", string.Empty),
                        PassageIcSecs = s["passage_ic_secs"].IsNumber ? s.Double("passage_ic_secs") : (double?)null,
                        PassageBurnTonnes = s["passage_burn_t"].IsNumber ? s.Int("passage_burn_t") : (int?)null,
                        Here = s.Bool("here", false),
                        Dark = s.Bool("dark", false),
                        BestLine = s.Str("best_line", string.Empty),
                        BestFamily = s.Str("best_family"),
                        BestGrade = s.Str("best_grade"),
                        BestGradeLow = s.Str("best_grade_low"),
                        OpenBlockCount = s.Int("open_block_count"),
                        CommonsBlockCount = s.Int("commons_block_count"),
                        ClaimedBlockCount = s.Int("claimed_block_count"),
                        HeldBlockCount = s.Int("held_block_count"),
                        IsAtLoad = s.Bool("passage_loaded", false),
                        FreeBlockCount = s.Int("open_block_count") + s.Int("commons_block_count")
                    });
                }
            }

            var linesArr = g["lines"].AsArray();
            if (linesArr != null)
            {
                for (int i = 0; i < linesArr.Count; i++)
                {
                    string ln = linesArr[i].AsString();
                    if (!string.IsNullOrWhiteSpace(ln))
                        frame.Lines.Add(ln);
                }
            }

            return frame;
        }

        public GroundChartSite FindSiteByVenueOrLetter(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;
            string trimmed = key.Trim();
            for (int i = 0; i < Sites.Count; i++)
            {
                if (string.Equals(Sites[i].Venue, trimmed, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Sites[i].Letter, trimmed, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Sites[i].Site, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return Sites[i];
                }
            }
            return null;
        }

        public GroundChartSite FindNearestSite(Vector2 uv, float maxDistUv = 0.08f)
        {
            GroundChartSite best = null;
            float bestDist = maxDistUv;
            for (int i = 0; i < Sites.Count; i++)
            {
                Vector2 suv = ProjectLatLonToUv(Sites[i].LatMdeg, Sites[i].LonMdeg);
                float d = Vector2.Distance(uv, suv);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = Sites[i];
                }
            }
            return best;
        }
    }

    public enum GroundSiteFilter
    {
        All = 0,
        Open = 1,
        Rich = 2,
        MyClaims = 3
    }

    public struct GroundSiteYieldEvaluation
    {
        public GroundChartSite Site;
        public string OreLabel;
        public long BestBidMinor;
        public string BestPortLabel;
        /// <summary>Null for a site of which the player has no reading.</summary>
        public string YieldGrade;
        public double YieldScore;
        public int EstHoldTonnes;
        public long EstHoldGrossMinor;
        /// <summary>For the way out alone. The way home with ore takes more, and nobody knows it yet.</summary>
        public int BurnTonnes;
        public long CreditsPerFuelTonne;
    }

    /// <summary>
    /// Live `[G]` Planetary Ground Survey &amp; Landing Sites modal driven strictly by `mushd`'s `body.ground` feed.
    /// Renders the 56x28 equirectangular mineral survey wash map, port &amp; site beacons, ore-family wash switcher,
    /// site dossier, and one-click corridor sailing plan actions (`+ship/plan`, `+ship/order depart`, `+chart`).
    /// </summary>
    public sealed partial class TacSimGroundChartModal : MonoBehaviour
    {
        public event Action<string> OnRefreshGroundChartRequested; // (familyOrNull)
        public event Action<string> OnCommandRequested;
        public event Action<string> OnOpenSailingPlanRequested;
        /// <summary>The player adds a departure: the line `+ship/order depart ...` and the place. The chart closes, and the page with the orders under "To file" opens. Nothing is sent.</summary>
        public event Action<string, string> OnAddToPlanRequested;
        internal void AddToPlan(string order, string venue) => OnAddToPlanRequested?.Invoke(order, venue);

        private const int TexWidth = 560;
        private const int TexHeight = 280;
        private const int MaxSiteRows = 12;
        private const int MaxFamilyButtons = 6;

        private sealed class PooledSiteRow
        {
            public GameObject Root;
            public Image Bg;
            public Button Btn;
            public Text Label;
            public string BoundVenue;
            public string BoundLetter;
        }

        private sealed class PooledFamilyBtn
        {
            public GameObject Root;
            public Image Bg;
            public Button Btn;
            public Text Label;
            public string BoundFamily;
        }

        private Font _font;
        private GameObject _overlay;
        private Text _headingText;
        private Text _footerText;
        private Text _dossierText;
        private Button _planSiteBtn;
        private Text _planSiteLbl;
        private Button _undockSiteBtn;
        private Image _undockSiteBg;
        /// <summary>The Undock button with no lack found. Never green: no figure here clears the ship (53a B-027).</summary>
        private static readonly Color UndockUncheckedColor = new Color(0.05f, 0.29f, 0.43f);
        private Text _undockSiteLbl;
        private Button _departSiteBtn;
        private Text _departSiteLbl;
        private GameObject _questBanner;
        private Text _questBannerText;
        private Button _questWashBtn;
        private Text _questWashBtnLbl;
        private RectTransform _sitesListBoxRect;
        private TacSimQuestJournal _questJournal;
        private TacSimTradeAndShipState _tradeState;
        private SpaceFlightController _spaceStage;
        private string _questRecommendedFamily = string.Empty;
        private string _questReturnPortId = string.Empty;
        private bool _questReturnBlocked;
        private string _questRestockCmd = string.Empty;
        private bool _questNeedsRigRecovery;
        private RawImage _mapImage;
        private RectTransform _mapRect;
        private Texture2D _mapTex;
        private Color32[] _pixelBuffer;
        private readonly List<PooledSiteRow> _sitePool = new List<PooledSiteRow>(MaxSiteRows);
        private readonly List<PooledFamilyBtn> _familyPool = new List<PooledFamilyBtn>(MaxFamilyButtons);
        private readonly List<Image> _siteFilterImages = new List<Image>(4);
        private Text _myClaimsFilterLbl;
        private GroundSiteFilter _siteFilter = GroundSiteFilter.All;
        private bool _sortByBestYield;
        private Button _sortBestYieldBtn;
        private Image _sortBestYieldBg;
        private Text _washMarketBannerText;
        private Button _bestWashBtn;
        private Text _bestWashBtnLbl;
        private string _bestWashFamily = string.Empty;
        private Button _bestSitePlanBtn;
        private Text _bestSitePlanBtnLbl;
        private string _bestSitePlanVenue = string.Empty;
        private string _bestSitePlanLetter = string.Empty;
        /// <summary>The run that renews several claims.</summary>
        public TacSimBatchCommandQueue BatchQueue { get; } = new TacSimBatchCommandQueue();

        private Button _renewClaimBtn;
        private Text _renewClaimBtnLbl;
        private Image _renewClaimBtnBg;
        /// <summary>The second press of the acts on the claims.</summary>
        private readonly TacSimSecondPress _twice = new TacSimSecondPress();
        private Button _workClaimBtn;
        private Text _workClaimBtnLbl;
        private string _workClaimCmd = string.Empty;

        public bool IsOpen => _overlay != null && _overlay.activeSelf;
        public GroundSiteFilter ActiveSiteFilter => _siteFilter;
        public bool SortByBestYield => _sortByBestYield;
        public int VisibleSiteRowCountForTests { get; private set; }
        public int ClaimedSiteCountSnapshot { get; private set; }
        public string MyClaimsFilterLabelSnapshot => _myClaimsFilterLbl != null ? _myClaimsFilterLbl.text : string.Empty;
        public string FirstSiteRowLabelSnapshot => _sitePool.Count > 0 && _sitePool[0].Root != null && _sitePool[0].Root.activeSelf && _sitePool[0].Label != null ? _sitePool[0].Label.text : string.Empty;
        public string WashMarketSummaryForTests => _washMarketBannerText != null ? _washMarketBannerText.text : string.Empty;
        public string BestWashFamilySnapshot { get; private set; } = string.Empty;
        public string BestWashSummarySnapshot { get; private set; } = string.Empty;
        public bool IsBestWashButtonVisible => _bestWashBtn != null && _bestWashBtn.gameObject.activeSelf;
        public string BestWashButtonLabelSnapshot => _bestWashBtnLbl != null ? _bestWashBtnLbl.text : string.Empty;
        public string GetFamilyButtonLabelForTests(string family)
        {
            if (string.IsNullOrWhiteSpace(family)) return string.Empty;
            string needle = family.Trim().ToLowerInvariant();
            for (int i = 0; i < _familyPool.Count; i++)
            {
                if (_familyPool[i].Root != null && _familyPool[i].Root.activeSelf &&
                    string.Equals(_familyPool[i].BoundFamily, needle, StringComparison.OrdinalIgnoreCase))
                {
                    return _familyPool[i].Label != null ? _familyPool[i].Label.text : string.Empty;
                }
            }
            return string.Empty;
        }
        public bool TriggerBestWashForTests()
        {
            if (!IsBestWashButtonVisible || string.IsNullOrEmpty(_bestWashFamily))
                return false;
            SelectFamily(_bestWashFamily);
            return true;
        }
        public string BestGroundSiteSummarySnapshot { get; private set; } = string.Empty;
        public string ClaimsWorkSummarySnapshot { get; private set; } = string.Empty;
        public bool IsBestSitePlanButtonVisible => _bestSitePlanBtn != null && _bestSitePlanBtn.gameObject.activeSelf;
        public bool IsBestSitePlanButtonInteractable => _bestSitePlanBtn != null && _bestSitePlanBtn.gameObject.activeSelf && _bestSitePlanBtn.interactable;
        public string BestSitePlanButtonLabelSnapshot => _bestSitePlanBtnLbl != null ? _bestSitePlanBtnLbl.text : string.Empty;
        public bool TriggerPlanBestSiteForTests()
        {
            if (!IsBestSitePlanButtonVisible || !IsBestSitePlanButtonInteractable || string.IsNullOrEmpty(_bestSitePlanVenue))
                return false;
            if (IsPlanBlocked(out _))
                return false;
            if (!MushProtocol.TryValidateSafeCommandToken(_bestSitePlanVenue, out string safeVenue, maxLen: 48))
                return false;
            SelectSite(_bestSitePlanVenue, _bestSitePlanLetter);
            OnCommandRequested?.Invoke(TacSimPassages.Command(_tradeState, "+ship/plan", safeVenue));
            return true;
        }
        public bool IsRenewClaimButtonVisible => _renewClaimBtn != null && _renewClaimBtn.gameObject.activeSelf;
        public string RenewClaimButtonLabelSnapshot => _renewClaimBtnLbl != null ? _renewClaimBtnLbl.text : string.Empty;
        public int RenewableClaimCountSnapshot => _renewable.Count;
        public bool IsRenewClaimArmed => _twice.IsArmed(RenewCommands, RenewNames);
        public bool IsWorkUnworkedClaimButtonVisible => _workClaimBtn != null && _workClaimBtn.gameObject.activeSelf;
        public bool IsWorkUnworkedClaimButtonInteractable => _workClaimBtn != null && _workClaimBtn.gameObject.activeSelf && _workClaimBtn.interactable;
        public string WorkUnworkedClaimLabelSnapshot => _workClaimBtnLbl != null ? _workClaimBtnLbl.text : string.Empty;
        public string WorkUnworkedClaimCommandSnapshot => _workClaimCmd;
        /// <summary>True, and the player is told so, while a run of commands is on its way. The server refuses another act on a claim until it is over.</summary>
        private bool WaitsForRun()
        {
            if (!BatchQueue.IsInFlight && _tradeState?.IsRunOut != true) return false;
            ShowNote("Not sent: the commands before this one are still on their way. Try again in a moment.");
            return true;
        }

        /// <summary>It stands in the footer until the chart is drawn again.</summary>
        private void ShowNote(string text)
        {
            if (_footerText != null) _footerText.text = $"<color=#FFCC66>{MushProtocol.EscapeUnityRichText(text)}</color>";
        }

        private bool DispatchWorkUnworkedClaim()
        {
            if (IsPlanBlocked(out _) || (_tradeState != null && _tradeState.HasActiveVoyage)) return false;
            if (string.IsNullOrEmpty(_workClaimCmd)) return false;
            OnCommandRequested?.Invoke(_workClaimCmd);
            return true;
        }

        public bool TriggerRenewClaimForTests()
        {
            if (!IsRenewClaimButtonVisible) return false;
            return DispatchRenewReadyClaims();
        }

        public bool TriggerWorkUnworkedClaimForTests()
        {
            if (!IsWorkUnworkedClaimButtonVisible || !IsWorkUnworkedClaimButtonInteractable) return false;
            return DispatchWorkUnworkedClaim();
        }

        public bool HasQuestMiningBanner => _questBanner != null && _questBanner.activeSelf;
        public string QuestMiningBannerText => _questBannerText != null ? _questBannerText.text : string.Empty;
        public string QuestBannerButtonLabelSnapshot => _questWashBtnLbl != null ? _questWashBtnLbl.text : string.Empty;
        public bool IsQuestBannerButtonInteractable => _questWashBtn != null && _questWashBtn.interactable;
        public string DossierTextSnapshot => _dossierText != null ? _dossierText.text : string.Empty;
        public bool IsPlanSiteButtonInteractable => _planSiteBtn != null && _planSiteBtn.interactable;
        public string PlanSiteButtonLabelSnapshot => _planSiteLbl != null ? _planSiteLbl.text : string.Empty;
        public string UndockSiteLabelSnapshot => _undockSiteLbl != null ? _undockSiteLbl.text : string.Empty;
        public Color UndockSiteColorSnapshot => _undockSiteBg != null ? _undockSiteBg.color : Color.clear;
        public bool IsUndockSiteButtonInteractable => _undockSiteBtn != null && _undockSiteBtn.interactable;
        public bool IsQueueDepartButtonInteractable => _departSiteBtn != null && _departSiteBtn.interactable;
        public string QueueDepartButtonLabelSnapshot => _departSiteLbl != null ? _departSiteLbl.text : string.Empty;
        public bool IsSelectedSiteLowSupplies { get; private set; }
        public GroundChartFrame CurrentFrame { get; private set; }
        /// <summary>The body that it was opened for, or null: the ground where the ship lies.</summary>
        internal string AskedBody { get; private set; }
        private GroundChartSite Selected => CurrentFrame?.FindSiteByVenueOrLetter(!string.IsNullOrEmpty(SelectedSiteVenue) ? SelectedSiteVenue : SelectedSiteLetter);
        public string ActiveFamily { get; private set; } = "volatiles";
        public string SelectedSiteVenue { get; private set; } = string.Empty;
        public string SelectedSiteLetter { get; private set; } = string.Empty;
        public string FirstListedSiteVenueSnapshot =>
            _sitePool.Count > 0 && _sitePool[0].Root != null && _sitePool[0].Root.activeSelf
                ? (_sitePool[0].BoundVenue ?? string.Empty)
                : string.Empty;
        public string FirstListedSiteLabelSnapshot =>
            _sitePool.Count > 0 && _sitePool[0].Root != null && _sitePool[0].Root.activeSelf && _sitePool[0].Label != null
                ? _sitePool[0].Label.text
                : string.Empty;

        private static readonly string[] DefaultFamilies = { "volatiles", "metals", "strategic", "carbon" };

        private sealed class GroundMapPointerRelay : MonoBehaviour, IPointerClickHandler
        {
            public Action<PointerEventData> OnClick;
            public void OnPointerClick(PointerEventData eventData) => OnClick?.Invoke(eventData);
        }

        public static Color32 WashColorForGlyph(char g)
        {
            switch (g)
            {
                case '.': return new Color32(42, 46, 56, 255);    // barren
                case '-': return new Color32(84, 102, 78, 255);   // lean
                case '+': return new Color32(112, 138, 166, 255); // fair
                case '*': return new Color32(218, 166, 66, 255);  // rich
                case '=': return new Color32(138, 184, 212, 255); // ice
                case '^': return new Color32(74, 78, 86, 255);    // ridge
                case 'O': return new Color32(44, 42, 40, 255);    // crater rim
                case ' ': return new Color32(16, 20, 28, 255);
                default: return new Color32(142, 192, 216, 255);  // site/port mark
            }
        }

        public void BuildModal(Transform parent, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : TacSimFonts.Base;
            _sitePool.Clear();
            _familyPool.Clear();

            _overlay = CreatePanel(parent, "PlanetaryGroundChartModal", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);

            // The ground map gains from each unit of a larger screen, so the card fills the right area.
            var card = CreatePanel(_overlay.transform, "GroundChartCard", Vector2.zero, Vector2.one,
                new Vector2(TacSimFrameLayout.RightAreaLeft, TacSimFrameLayout.BottomMargin), new Vector2(-TacSimFrameLayout.SideMargin, -TacSimFrameLayout.RightAreaTop), new Color(0.03f, 0.06f, 0.11f, 0.99f));
            CreatePanel(card.transform, "TopAccent", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -3f), Vector2.zero, new Color(0.32f, 0.92f, 0.72f, 0.95f));

            _headingText = CreateText(card.transform, "PLANETARY GROUND SURVEY CHART [G]  //  WAITING FOR LIVE BODY.GROUND...", 16, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.96f, 0.84f));
            SetRect(_headingText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(18f, -44f), new Vector2(-240f, -8f));

            var refreshBtn = CreateButton(card.transform, "REFRESH GROUND", new Color(0.14f, 0.42f, 0.52f), () => OnRefreshGroundChartRequested?.Invoke(ActiveFamily));
            SetRect(refreshBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-232f, -40f), new Vector2(-106f, -10f));

            var closeBtn = CreateButton(card.transform, "CLOSE [ESC]", new Color(0.42f, 0.16f, 0.18f), () => SetOpen(false));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-98f, -40f), new Vector2(-14f, -10f));

            // Left pane: Ore-Family Wash Bar + 2:1 Equirectangular Survey Wash Map + Legend/Footer
            var leftPane = CreatePanel(card.transform, "GroundMapPane", new Vector2(0f, 0f), new Vector2(0.58f, 1f), new Vector2(16f, 14f), new Vector2(-8f, -52f), new Color(0.02f, 0.04f, 0.08f, 0.96f));

            var famRow = CreatePanel(leftPane.transform, "GroundFamilyRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -38f), new Vector2(-8f, -6f), Color.clear);
            var fHlg = famRow.AddComponent<HorizontalLayoutGroup>();
            fHlg.spacing = 5f;
            fHlg.childControlWidth = true;
            fHlg.childControlHeight = true;
            fHlg.childForceExpandWidth = true;

            for (int i = 0; i < MaxFamilyButtons; i++)
            {
                var btn = CreateButton(famRow.transform, i < DefaultFamilies.Length ? DefaultFamilies[i].ToUpperInvariant() : string.Empty, new Color(0.12f, 0.24f, 0.34f), null);
                var entry = new PooledFamilyBtn
                {
                    Root = btn.gameObject,
                    Bg = btn.GetComponent<Image>(),
                    Btn = btn,
                    Label = btn.GetComponentInChildren<Text>(),
                    BoundFamily = i < DefaultFamilies.Length ? DefaultFamilies[i] : string.Empty
                };
                btn.onClick.AddListener(() =>
                {
                    if (!string.IsNullOrEmpty(entry.BoundFamily))
                        SelectFamily(entry.BoundFamily);
                });
                entry.Root.SetActive(i < DefaultFamilies.Length);
                _familyPool.Add(entry);
            }

            var viewportGo = new GameObject("GroundMapViewport", typeof(RectTransform), typeof(RawImage));
            viewportGo.transform.SetParent(leftPane.transform, false);
            _mapRect = viewportGo.GetComponent<RectTransform>();
            SetRect(_mapRect, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(10f, 44f), new Vector2(-10f, -46f));
            _mapImage = viewportGo.GetComponent<RawImage>();
            _mapImage.raycastTarget = true;

            _mapTex = new Texture2D(TexWidth, TexHeight, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            _pixelBuffer = new Color32[TexWidth * TexHeight];
            _mapImage.texture = _mapTex;

            var relay = viewportGo.AddComponent<GroundMapPointerRelay>();
            relay.OnClick = HandleMapClick;

            _footerText = CreateText(leftPane.transform, "Wash: [.] Barren  [-] Lean  [+] Fair  [*] Rich  |  Click any beacon to inspect landing site & plot passage", 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.68f, 0.84f, 0.94f));
            SetRect(_footerText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(12f, 8f), new Vector2(-12f, 38f));

            // Right pane: Prospecting Sites Ledger + Dossier + One-Click Actions
            var rightPane = CreatePanel(card.transform, "GroundSitesSidebar", new Vector2(0.58f, 0f), new Vector2(1f, 1f), new Vector2(8f, 14f), new Vector2(-16f, -52f), new Color(0.03f, 0.06f, 0.10f, 0.96f));

            var listHdr = CreateText(rightPane.transform, "PROSPECTING SITES", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.76f, 0.92f, 1f));
            SetRect(listHdr.rectTransform, new Vector2(0f, 1f), new Vector2(0.38f, 1f), new Vector2(10f, -30f), new Vector2(0f, -4f));

            var filterBar = CreatePanel(rightPane.transform, "GroundSiteFilterBar", new Vector2(0.38f, 1f), new Vector2(1f, 1f), new Vector2(4f, -28f), new Vector2(-10f, -6f), Color.clear);
            var sfHlg = filterBar.AddComponent<HorizontalLayoutGroup>();
            sfHlg.spacing = 4f; sfHlg.childControlWidth = true; sfHlg.childControlHeight = true; sfHlg.childForceExpandWidth = true;
            _siteFilterImages.Clear();
            _myClaimsFilterLbl = null;
            string[] sfLabels = { "ALL", "OPEN", "RICH", "MY CLAIMS" };
            for (int fi = 0; fi < sfLabels.Length; fi++)
            {
                var capturedFilter = (GroundSiteFilter)fi;
                var fb = CreateButton(filterBar.transform, sfLabels[fi], new Color(0.11f, 0.21f, 0.31f), () => SelectSiteFilter(capturedFilter));
                var fl = fb.GetComponentInChildren<Text>();
                if (fl != null) fl.fontSize = 10;
                if (capturedFilter == GroundSiteFilter.MyClaims)
                    _myClaimsFilterLbl = fl;
                _siteFilterImages.Add(fb.GetComponent<Image>());
            }
            _sortBestYieldBtn = CreateButton(filterBar.transform, "BY YIELD", new Color(0.16f, 0.26f, 0.22f), ToggleBestYieldSort);
            var syLbl = _sortBestYieldBtn.GetComponentInChildren<Text>();
            if (syLbl != null) syLbl.fontSize = 10;
            _sortBestYieldBg = _sortBestYieldBtn.GetComponent<Image>();
            RefreshSiteFilterVisuals();

            var washMarketBox = CreatePanel(rightPane.transform, "WashMarketSummaryBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -56f), new Vector2(-10f, -32f), new Color(0.05f, 0.12f, 0.16f, 0.95f));
            _washMarketBannerText = CreateText(washMarketBox.transform, "ORE MARKET: Select a mineral wash family to view live port bids", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.62f, 0.96f, 0.80f));
            _washMarketBannerText.supportRichText = true;
            SetRect(_washMarketBannerText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 0f), new Vector2(-8f, 0f));
            _bestWashBtn = CreateButton(washMarketBox.transform, "BEST WASH", new Color(0.16f, 0.48f, 0.44f), () =>
            {
                TriggerBestWashForTests();
            });
            _bestWashBtnLbl = _bestWashBtn.GetComponentInChildren<Text>();
            if (_bestWashBtnLbl != null) _bestWashBtnLbl.fontSize = 9;
            SetRect(_bestWashBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-152f, 2f), new Vector2(-4f, -2f));
            _bestWashBtn.gameObject.SetActive(false);
            _bestSitePlanBtn = CreateButton(washMarketBox.transform, "PLAN BEST", new Color(0.56f, 0.42f, 0.10f), () =>
            {
                TriggerPlanBestSiteForTests();
            });
            _bestSitePlanBtnLbl = _bestSitePlanBtn.GetComponentInChildren<Text>();
            if (_bestSitePlanBtnLbl != null) _bestSitePlanBtnLbl.fontSize = 9;
            SetRect(_bestSitePlanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-168f, 2f), new Vector2(-4f, -2f));
            _bestSitePlanBtn.gameObject.SetActive(false);

            _questBanner = CreatePanel(rightPane.transform, "QuestMiningBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -88f), new Vector2(-10f, -58f), new Color(0.24f, 0.18f, 0.05f, 0.96f));
            _questBannerText = CreateText(_questBanner.transform, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.88f, 0.44f));
            _questBannerText.supportRichText = true;
            SetRect(_questBannerText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 0f), new Vector2(-112f, 0f));
            _questWashBtn = CreateButton(_questBanner.transform, "CARBON WASH", new Color(0.62f, 0.44f, 0.12f), () => TriggerQuestBannerAction());
            SetRect(_questWashBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-106f, 3f), new Vector2(-4f, -3f));
            _questWashBtnLbl = _questWashBtn.GetComponentInChildren<Text>();
            _questBanner.SetActive(false);

            var listBox = CreatePanel(rightPane.transform, "SitesListBox", new Vector2(0f, 0.44f), new Vector2(1f, 1f), new Vector2(10f, 4f), new Vector2(-10f, -34f), new Color(0.02f, 0.04f, 0.07f, 0.92f));
            _sitesListBoxRect = listBox.GetComponent<RectTransform>();
            var vlg = listBox.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.padding = new RectOffset(6, 6, 6, 6);
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxSiteRows; i++)
            {
                var rowGo = CreatePanel(listBox.transform, $"GroundSiteRow_{i}", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, 26f), new Color(0.07f, 0.13f, 0.20f, 0.92f));
                rowGo.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 26f);
                var bg = rowGo.GetComponent<Image>();
                bg.raycastTarget = true;
                var btn = rowGo.AddComponent<Button>();
                btn.targetGraphic = bg;
                var lbl = CreateText(rowGo.transform, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                lbl.supportRichText = true;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 0f), new Vector2(-8f, 0f));

                var row = new PooledSiteRow { Root = rowGo, Bg = bg, Btn = btn, Label = lbl };
                btn.onClick.AddListener(() => SelectSite(row.BoundVenue, row.BoundLetter));
                rowGo.SetActive(false);
                _sitePool.Add(row);
            }

            var dossierBox = CreatePanel(rightPane.transform, "GroundSiteDossier", new Vector2(0f, 0.16f), new Vector2(1f, 0.43f), new Vector2(10f, 4f), new Vector2(-10f, -4f), new Color(0.04f, 0.08f, 0.13f, 0.95f));
            _dossierText = CreateText(dossierBox.transform, "Click <b>REFRESH GROUND</b> or press <b>[G]</b> while in-system to load the live planetary survey wash (`body.ground`).", 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.94f, 0.98f));
            TacSimEconomyPanels.MakeScrolling(dossierBox, _dossierText);

            var act1 = CreatePanel(rightPane.transform, "GroundActs1", new Vector2(0f, 0.08f), new Vector2(1f, 0.15f), new Vector2(10f, 2f), new Vector2(-10f, -2f), Color.clear);
            var a1 = act1.AddComponent<HorizontalLayoutGroup>();
            a1.spacing = 6f; a1.childControlWidth = true; a1.childControlHeight = true; a1.childForceExpandWidth = true;
            _planSiteBtn = CreateButton(act1.transform, "Plan (+ship/plan)", new Color(0.14f, 0.46f, 0.58f), DispatchPlanPassage);
            _planSiteLbl = _planSiteBtn.GetComponentInChildren<Text>();
            _undockSiteBtn = CreateButton(act1.transform, "Undock to Site", UndockUncheckedColor, DispatchUndockToSite);
            _undockSiteBg = _undockSiteBtn.GetComponent<Image>();
            _undockSiteLbl = _undockSiteBtn.GetComponentInChildren<Text>();
            _departSiteBtn = CreateButton(act1.transform, TacSimRunWords.Add, new Color(0.18f, 0.40f, 0.46f), DispatchQueueDepart);
            _departSiteLbl = _departSiteBtn.GetComponentInChildren<Text>();

            var act2 = CreatePanel(rightPane.transform, "GroundActs2", new Vector2(0f, 0.01f), new Vector2(1f, 0.08f), new Vector2(10f, 2f), new Vector2(-10f, -2f), Color.clear);
            var a2 = act2.AddComponent<HorizontalLayoutGroup>();
            a2.spacing = 6f; a2.childControlWidth = true; a2.childControlHeight = true; a2.childForceExpandWidth = true;
            CreateButton(act2.transform, "CHART WINDOW (+chart)", new Color(0.24f, 0.34f, 0.52f), DispatchChartWindow);
            CreateButton(act2.transform, "CLAIMS", new Color(0.18f, 0.44f, 0.48f), () => SetClaimsPaneOpen(!IsClaimsPaneOpen));
            _renewClaimBtn = CreateButton(act2.transform, "RENEW CLAIM", new Color(0.14f, 0.58f, 0.38f), () => DispatchRenewReadyClaims());
            _renewClaimBtnBg = _renewClaimBtn.GetComponent<Image>();
            _renewClaimBtnLbl = _renewClaimBtn.GetComponentInChildren<Text>();
            _renewClaimBtn.gameObject.SetActive(false);
            _workClaimBtn = CreateButton(act2.transform, "WORK CLAIM", new Color(0.20f, 0.44f, 0.60f), () => DispatchWorkUnworkedClaim());
            _workClaimBtnLbl = _workClaimBtn.GetComponentInChildren<Text>();
            _workClaimBtn.gameObject.SetActive(false);
            CreateButton(act2.transform, "OPEN SAILING PLAN", new Color(0.46f, 0.34f, 0.14f), DispatchOpenSailingPlan);

            BuildClaimsPane(rightPane.transform);
            RedrawMapTexture();
            _overlay.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_questJournal != null)
            {
                _questJournal.OnQuestsPanelUpdated -= RefreshQuestMiningBanner;
                _questJournal = null;
            }
            if (_tradeState != null)
            {
                _tradeState.OnStateChanged -= HandleTradeStateChanged;
                _tradeState = null;
            }
            if (_mapTex != null)
            {
                if (Application.isPlaying) Destroy(_mapTex);
                else DestroyImmediate(_mapTex);
                _mapTex = null;
            }
        }

        private void HandleTradeStateChanged()
        {
            RefreshQuestMiningBanner();
            RefreshFamilyButtons();
            RefreshWashMarketBanner();
            RefreshSiteRowsAndDossier();
        }

        public void BindQuestJournal(TacSimQuestJournal journal)
        {
            if (_questJournal != null)
                _questJournal.OnQuestsPanelUpdated -= RefreshQuestMiningBanner;
            _questJournal = journal;
            if (_questJournal != null)
                _questJournal.OnQuestsPanelUpdated += RefreshQuestMiningBanner;
            RefreshQuestMiningBanner();
        }

        public void BindTradeState(TacSimTradeAndShipState trade)
        {
            if (_tradeState != null)
                _tradeState.OnStateChanged -= HandleTradeStateChanged;
            _tradeState = trade;
            if (_tradeState != null)
                _tradeState.OnStateChanged += HandleTradeStateChanged;
            HandleTradeStateChanged();
        }

        public void BindSpaceStage(SpaceFlightController space)
        {
            _spaceStage = space;
            RefreshQuestMiningBanner();
            RefreshSiteRowsAndDossier();
        }

        private bool IsPlanBlocked(out string label)
        {
            if (_spaceStage != null && _spaceStage.IsHullWrecked)
            {
                label = "Hull Wrecked";
                return true;
            }
            if (_spaceStage != null && _spaceStage.IsDockingActive)
            {
                label = "Docking Active";
                return true;
            }
            label = string.Empty;
            return false;
        }

        private bool IsShipDepartureBlocked(out string label)
        {
            if (IsPlanBlocked(out label))
                return true;
            if (_tradeState != null && _tradeState.HasActiveVoyage)
            {
                label = "Under Way";
                return true;
            }
            if (_questNeedsRigRecovery)
            {
                label = "Recover Rig First";
                return true;
            }
            label = string.Empty;
            return false;
        }

        public bool TriggerQuestBannerAction()
        {
            if (_questNeedsRigRecovery)
            {
                SetOpen(false);
                OnCommandRequested?.Invoke(TacSimRecoverRig.Command);
                return true;
            }
            if (!string.IsNullOrEmpty(_questRestockCmd))
            {
                string cmd = _questRestockCmd;
                SetOpen(false);
                OnCommandRequested?.Invoke(cmd);
                return true;
            }
            if (_questReturnBlocked)
                return false;
            if (!string.IsNullOrEmpty(_questReturnPortId))
            {
                if (IsPlanBlocked(out _))
                    return false;
                OnCommandRequested?.Invoke(TacSimPassages.Command(_tradeState, "+ship/plan", _questReturnPortId));
                return true;
            }
            return ApplyQuestWashFilter();
        }

        public bool ApplyQuestWashFilter()
        {
            if (string.IsNullOrEmpty(_questRecommendedFamily)) return false;
            SelectFamily(_questRecommendedFamily);
            return true;
        }

        private static bool MatchesQuestSite(GroundChartSite site, in QuestSurfaceMiningStatus qMine) =>
            !string.IsNullOrEmpty(site?.BestFamily) && site.BestFamily == qMine.RecommendedFamily;

        private static bool IsVenue(GroundChartSite site, string venue) =>
            !string.IsNullOrEmpty(venue) && string.Equals(site?.Venue, venue, StringComparison.OrdinalIgnoreCase);

        public bool TryGetRecommendedQuestSite(out GroundChartSite site)
        {
            site = null;
            if (CurrentFrame == null || _questJournal == null) return false;
            if (!_questJournal.TryGetActiveSurfaceMiningStatus(out var qMine) || qMine.MineDone)
                return false;

            // The site that the quest names, also when she is there.
            site = CurrentFrame.Sites.Find(s => IsVenue(s, qMine.Site));
            if (site != null) return true;
            for (int i = 0; i < CurrentFrame.Sites.Count; i++)
            {
                var s = CurrentFrame.Sites[i];
                if (!s.Here && !string.IsNullOrEmpty(s.Venue) && MatchesQuestSite(s, qMine))
                {
                    site = s;
                    return true;
                }
            }
            string[] starterVenues = { "commons", "ahuna" };
            for (int v = 0; v < starterVenues.Length; v++)
            {
                for (int i = 0; i < CurrentFrame.Sites.Count; i++)
                {
                    var s = CurrentFrame.Sites[i];
                    if (!s.Here && string.Equals(s.Venue, starterVenues[v], StringComparison.OrdinalIgnoreCase))
                    {
                        site = s;
                        return true;
                    }
                }
            }
            for (int i = 0; i < CurrentFrame.Sites.Count; i++)
            {
                var s = CurrentFrame.Sites[i];
                if (!s.Here && !string.IsNullOrEmpty(s.Venue) && s.FreeBlockCount > 0)
                {
                    site = s;
                    return true;
                }
            }
            return false;
        }

        /// <summary>How to sail to the site of the quest. On her way and on a pad there is nowhere to sail.</summary>
        private string QuestPlanMarkup(GroundChartSite site) =>
            _tradeState != null && (_tradeState.IsOnPad || _tradeState.IsAwayOrCleared) ? string.Empty : $" (+ship/plan {MushProtocol.EscapeUnityRichText(site.Venue)})";

        private void RefreshQuestMiningBanner()
        {
            if (_questBanner == null) return;
            _questReturnPortId = string.Empty;
            _questReturnBlocked = false;
            _questRestockCmd = string.Empty;
            _questNeedsRigRecovery = false;
            bool planBlocked = IsPlanBlocked(out string planBlockLabel);
            if (_questJournal != null && _questJournal.TryGetActiveSurfaceMiningStatus(out var qMine))
            {
                _questRecommendedFamily = qMine.RecommendedFamily;
                var tracked = _questJournal.GetTrackedActiveQuest();
                int stepNo = TacSimQuestJournal.GuidedStepNumber(tracked?.Key);
                string stepTag = TacSimQuestJournal.StepSuffix(stepNo);
                string scanMark = qMine.ScanDone ? "<color=#55EE99>[✓]</color>" : "<color=#99BBCC>[ ]</color>";
                string soundMark = qMine.SoundDone ? "<color=#55EE99>[✓]</color>" : "<color=#99BBCC>[ ]</color>";
                string mineMark = qMine.MineDone ? "<color=#55EE99>[✓]</color>" : "<color=#99BBCC>[ ]</color>";
                bool hasStowage = _tradeState != null && !string.IsNullOrEmpty(_tradeState.ShipHullId);
                int oreQty = _tradeState != null ? _tradeState.GetHoldCommodityQuantity(qMine.TargetOreSlug) : 0;
                string holdTxt = _tradeState != null ? $"  ·  Hold: {oreQty}t" : string.Empty;
                string leadTag = "[QUEST]";
                string extra = string.Empty;
                string restockBtnLabel = string.Empty;
                if (_questJournal.TryGetPadAct(out var padAct))
                {
                    extra = padAct.Words.Length > 0 ? $"  ·  <color=#FFDD44>{MushProtocol.EscapeUnityRichText(padAct.Words)}</color>" : string.Empty;
                    _questRestockCmd = padAct.Command;
                    restockBtnLabel = padAct.Label.ToUpperInvariant();
                }
                else if (qMine.MineDone)
                {
                    if (qMine.RecoverRig && hasStowage && oreQty < 1)
                    {
                        _questNeedsRigRecovery = true;
                        leadTag = "<color=#FF7766><b>[RECOVER RIG FIRST]</b></color>";
                        extra = $"  ·  <color=#FF7766>Recover rig ({TacSimRecoverRig.Command}) before returning to port</color>";
                    }
                    else
                    {
                        if (hasStowage && oreQty >= 1)
                            leadTag = "<color=#55EE99><b>[ORE HOLD READY]</b></color>";
                        string retPortId;
                        string retPortLabel;
                        if (_questJournal.TryGetActiveDestinationPort(out var returnDest))
                        {
                            retPortId = returnDest.PortId;
                            retPortLabel = returnDest.PortLabel;
                        }
                        else
                        {
                            retPortId = TacSimQuestJournal.InferStationPortFromRoomEntry(tracked?.NextRoomEntry);
                            if (string.IsNullOrEmpty(retPortId)) retPortId = "ceres";
                            retPortLabel = retPortId switch
                            {
                                "stickney" => "Stickney Yards",
                                "luna" => "Aitken Basin",
                                "deimos" => "Voltaire Base",
                                "titan" => "Ligeia Dock",
                                _ => "Ceres Freeport"
                            };
                        }
                        string pfPart = string.Empty;
                        if (hasStowage && oreQty >= 1)
                        {
                            pfPart = $"  ·  {TacSimQuestJournal.DepartureMarkup(_tradeState, retPortId)}";
                        }
                        if (planBlocked)
                        {
                            _questReturnBlocked = true;
                            extra = $"  ·  <color=#FF7766>Return: {MushProtocol.EscapeUnityRichText(retPortLabel)} — {MushProtocol.EscapeUnityRichText(planBlockLabel)}</color>{pfPart}";
                        }
                        else
                        {
                            _questReturnPortId = retPortId;
                            extra = $"  ·  <color=#55EE99>Return: {MushProtocol.EscapeUnityRichText(retPortLabel)} (+ship/plan {MushProtocol.EscapeUnityRichText(retPortId)})</color>{pfPart}";
                        }
                    }
                }
                else
                {
                    if (hasStowage && tracked != null)
                    {
                        int tankT = Mathf.Max(0, _tradeState.TankTonnes);
                        int storesD = Mathf.Max(0, _tradeState.StoresCrewDays);
                        QuestTradeNeed preRestock = default;
                        bool restockBlocked = planBlocked || _tradeState.HasActiveVoyage;
                        if (!restockBlocked && _questJournal.TryGetOriginPortRestockNeed(tracked, out preRestock))
                        {
                            bool isAboardDocked = !string.IsNullOrEmpty(_tradeState.AboardDockedPortHint);
                            _questRestockCmd = isAboardDocked ? "+ship/leave" : "+market/list";
                            restockBtnLabel = isAboardDocked
                                ? "STEP ASHORE"
                                : $"RESTOCK {preRestock.CommoditySlug.ToUpperInvariant()}";
                            leadTag = "<color=#FFD166><b>[CHECK HOLD]</b></color>";
                            string safeDesk = MushProtocol.EscapeUnityRichText(preRestock.RoomName);
                            extra = isAboardDocked
                                ? $"  ·  <color=#FFD166>Fuel {tankT}t | Stores {storesD}d — Step ashore (+ship/leave) -> {safeDesk}</color>"
                                : $"  ·  <color=#FFD166>Fuel {tankT}t | Stores {storesD}d — Restock {MushProtocol.EscapeUnityRichText(preRestock.CommoditySlug)} at {safeDesk} (+market/list)</color>";
                        }
                        else if (_questJournal.TryGetActiveDestinationPort(out var bound))
                        {
                            extra = $"  ·  {TacSimQuestJournal.DepartureMarkup(_tradeState, bound.PortId)}";
                        }
                    }
                    if (TryGetRecommendedQuestSite(out var recSite))
                    {
                        extra += planBlocked
                            ? $"  ·  <color=#FF7766>Site: [!]{MushProtocol.EscapeUnityRichText(recSite.Site)} ({MushProtocol.EscapeUnityRichText(planBlockLabel)})</color>"
                            : $"  ·  <color=#FFDD44>Site: [!]{MushProtocol.EscapeUnityRichText(recSite.Site)}{QuestPlanMarkup(recSite)}</color>";
                    }
                }
                if (_questBannerText != null)
                    _questBannerText.text = $"{leadTag}{stepTag} {scanMark} Scan  {soundMark} Sound  {mineMark} Mine {MushProtocol.EscapeUnityRichText(qMine.TargetOreSlug)}{holdTxt}{extra}";
                if (_questWashBtn != null)
                {
                    _questWashBtn.interactable = !_questReturnBlocked;
                    var wImg = _questWashBtn.GetComponent<Image>();
                    if (wImg != null)
                    {
                        wImg.color = _questNeedsRigRecovery
                            ? new Color(0.68f, 0.22f, 0.20f, 1f)
                            : (_questReturnBlocked
                                ? new Color(0.42f, 0.16f, 0.16f, 1f)
                                : (!string.IsNullOrEmpty(_questRestockCmd)
                                    ? new Color(0.64f, 0.32f, 0.12f, 1f)
                                    : (!string.IsNullOrEmpty(_questReturnPortId)
                                        ? new Color(0.14f, 0.52f, 0.34f, 1f)
                                        : new Color(0.62f, 0.44f, 0.12f, 1f))));
                    }
                }
                if (_questWashBtnLbl != null)
                {
                    _questWashBtnLbl.text = _questNeedsRigRecovery
                        ? "RECOVER RIG"
                        : (_questReturnBlocked
                            ? planBlockLabel.ToUpperInvariant()
                            : (!string.IsNullOrEmpty(restockBtnLabel)
                                ? restockBtnLabel
                                : (!string.IsNullOrEmpty(_questReturnPortId)
                                    ? $"RETURN: {_questReturnPortId.ToUpperInvariant()}"
                                    : $"{qMine.RecommendedFamily.ToUpperInvariant()} WASH")));
                }
                _questBanner.SetActive(true);
                if (_sitesListBoxRect != null)
                    _sitesListBoxRect.offsetMax = new Vector2(-10f, -92f);
            }
            else
            {
                _questRecommendedFamily = string.Empty;
                _questBanner.SetActive(false);
                if (_sitesListBoxRect != null)
                    _sitesListBoxRect.offsetMax = new Vector2(-10f, -60f);
            }
        }

        public void ResetSessionState()
        {
            CurrentFrame = null;
            AskedBody = null;
            SelectedSiteVenue = string.Empty;
            SelectedSiteLetter = string.Empty;
            ActiveFamily = "volatiles";
            _siteFilter = GroundSiteFilter.All;
            _sortByBestYield = false;
            RefreshSiteFilterVisuals();
            _questNeedsRigRecovery = false;
            _questReturnPortId = string.Empty;
            _questReturnBlocked = false;
            _questRestockCmd = string.Empty;
            BatchQueue.Stop(null);
            _renewable.Clear();
            _workClaimCmd = string.Empty;
            _claimRows?.Forget();
            _registryRows?.Forget();
            _claimsDrawn.Clear();
            _claimsPane?.SetActive(false);
            SetOpen(false);
            RefreshUi();
        }

        public void SelectSiteFilter(GroundSiteFilter filter)
        {
            _siteFilter = filter;
            RefreshSiteFilterVisuals();
            RefreshSiteRowsAndDossier();
        }

        public void SetSortByBestYield(bool enabled)
        {
            _sortByBestYield = enabled;
            RefreshSiteFilterVisuals();
            RefreshSiteRowsAndDossier();
        }

        public void ToggleBestYieldSort() => SetSortByBestYield(!_sortByBestYield);

        private void RefreshSiteFilterVisuals()
        {
            for (int i = 0; i < _siteFilterImages.Count; i++)
            {
                if (_siteFilterImages[i] == null) continue;
                bool active = i == (int)_siteFilter;
                _siteFilterImages[i].color = active
                    ? new Color(0.18f, 0.56f, 0.72f, 1f)
                    : new Color(0.11f, 0.21f, 0.31f, 0.92f);
            }
            if (_sortBestYieldBg != null)
            {
                _sortBestYieldBg.color = _sortByBestYield
                    ? new Color(0.58f, 0.44f, 0.10f, 1f)
                    : new Color(0.16f, 0.26f, 0.22f, 0.92f);
            }
        }

        private bool TryEvaluateSiteYield(GroundChartSite site, out GroundSiteYieldEvaluation eval)
        {
            eval = default;
            if (site == null || _tradeState == null) return false;
            if (!_tradeState.TryResolveWashFamilyOreMarket(site.BestFamily ?? ActiveFamily, out var mkt) || mkt.BestBidMinor <= 0)
                return false;
            // Review B-202: Score barren sites at 0.0x so they never outrank rich ore sites.
            double mult = site.BestGrade switch { "rich" => 1.5, "fair" => 1.0, "lean" => 0.6, "barren" => 0.0, _ => 0.5 };
            // Review B-201: Respect actual free hold (0t when full or unhydrated; never invent 100t).
            int estHoldT = Math.Max(0, mkt.FreeHoldTonnes);
            long estHoldGrossMinor = mkt.BestBidMinor * Math.Min(estHoldT, mkt.BestBidQty);
            int burnT = site.PassageBurnTonnes ?? 0;
            long crPerFuelT = burnT > 0
                ? (long)Math.Round((estHoldGrossMinor / 100.0) / burnT)
                : 0L;
            eval = new GroundSiteYieldEvaluation
            {
                Site = site,
                OreLabel = mkt.OreLabel,
                BestBidMinor = mkt.BestBidMinor,
                BestPortLabel = mkt.BestPortLabel,
                YieldGrade = site.BestGrade,
                YieldScore = mkt.BestBidMinor * mult,
                EstHoldTonnes = estHoldT,
                EstHoldGrossMinor = estHoldGrossMinor,
                BurnTonnes = burnT,
                CreditsPerFuelTonne = crPerFuelT
            };
            return true;
        }

        private static int CompareSiteYield(GroundSiteYieldEvaluation a, GroundSiteYieldEvaluation b)
        {
            int scoreCmp = b.YieldScore.CompareTo(a.YieldScore);
            if (scoreCmp != 0) return scoreCmp;
            int effCmp = b.CreditsPerFuelTonne.CompareTo(a.CreditsPerFuelTonne);
            if (effCmp != 0) return effCmp;
            int aBurn = a.BurnTonnes > 0 ? a.BurnTonnes : int.MaxValue;
            int bBurn = b.BurnTonnes > 0 ? b.BurnTonnes : int.MaxValue;
            int burnCmp = aBurn.CompareTo(bBurn);
            if (burnCmp != 0) return burnCmp;
            return string.Compare(a.Site?.Letter ?? string.Empty, b.Site?.Letter ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        private static bool MatchesSiteFilter(GroundChartSite site, GroundSiteFilter filter, TacSimClaimsFacts claims)
        {
            switch (filter)
            {
                case GroundSiteFilter.Open: return site.Here || site.FreeBlockCount > 0;
                case GroundSiteFilter.MyClaims: return ClaimAt(site, claims) != null;
                case GroundSiteFilter.Rich: return site.BestGrade == "rich";
                default: return true;
            }
        }

        /// <summary>Opens it on the ground of this body, which can be another one than where the ship lies, with this site picked.</summary>
        internal void OpenAt(string body, string site)
        {
            if (_overlay == null) return;
            string asked = (body ?? string.Empty).Trim().ToLowerInvariant();
            if (asked.Length == 0)
            {
                SetOpen(true);
                return;
            }
            // Another ground says nothing of this site.
            if (CurrentFrame != null && !string.Equals(CurrentFrame.Body, asked, StringComparison.OrdinalIgnoreCase)) CurrentFrame = null;
            if (!string.IsNullOrEmpty(site)) SelectSite(site);
            Open(asked);
        }

        /// <summary>Opens it on the ground where the ship lies, or closes it.</summary>
        public void SetOpen(bool open)
        {
            if (_overlay == null) return;
            if (open)
            {
                Open(null);
                return;
            }
            _overlay.SetActive(false);
            BatchQueue.Stop("The window closed.");
            _twice.Disarm();
        }

        private void Open(string body)
        {
            AskedBody = body;
            _overlay.SetActive(true);
            _overlay.transform.SetAsLastSibling();
            OnRefreshGroundChartRequested?.Invoke(ActiveFamily);
            RefreshUi();
        }

        public void ToggleOpen() => SetOpen(!IsOpen);

        public void SelectFamily(string family)
        {
            if (string.IsNullOrWhiteSpace(family)) return;
            ActiveFamily = family.Trim().ToLowerInvariant();
            RefreshFamilyButtons();
            RefreshWashMarketBanner();
            OnRefreshGroundChartRequested?.Invoke(ActiveFamily);
        }

        public void SelectSite(string venue, string letter = null)
        {
            SelectedSiteVenue = venue ?? string.Empty;
            SelectedSiteLetter = letter ?? string.Empty;
            // The text begins with what the site is, so it shows from its first line.
            if (_dossierText != null) _dossierText.rectTransform.anchoredPosition = Vector2.zero;
            RefreshSiteRowsAndDossier();
            RedrawMapTexture();
        }

        public void ApplyGroundFrame(JsonNode data)
        {
            var frame = GroundChartFrame.FromJson(data);
            if (frame == null) return;
            // The answer to a question from before it was opened for this body.
            if (AskedBody != null && !string.Equals(frame.Body, AskedBody, StringComparison.OrdinalIgnoreCase)) return;
            CurrentFrame = frame;
            if (!string.IsNullOrWhiteSpace(frame.FamilyWord))
                ActiveFamily = frame.FamilyWord.Trim().ToLowerInvariant();

            // Preserve selected site if still present, else default to current `here` site,
            // then recommended active-quest landing site, else first listed site.
            var existing = frame.FindSiteByVenueOrLetter(!string.IsNullOrEmpty(SelectedSiteVenue) ? SelectedSiteVenue : SelectedSiteLetter);
            if (existing == null && frame.Sites.Count > 0)
            {
                for (int i = 0; i < frame.Sites.Count; i++)
                {
                    if (frame.Sites[i].Here) { existing = frame.Sites[i]; break; }
                }
                if (existing == null && TryGetRecommendedQuestSite(out var recSite))
                    existing = recSite;
                if (existing == null)
                    existing = frame.Sites[0];
            }
            if (existing != null)
            {
                SelectedSiteVenue = existing.Venue;
                SelectedSiteLetter = existing.Letter;
            }
            RefreshUi();
        }

        private bool TryResolveSelectedVenue(out string safeVenue)
        {
            safeVenue = null;
            if (string.IsNullOrWhiteSpace(SelectedSiteVenue)) return false;
            return MushProtocol.TryValidateSafeCommandToken(SelectedSiteVenue, out safeVenue, maxLen: 48);
        }

        public void DispatchPlanPassage()
        {
            if (IsPlanBlocked(out _)) return;
            if (TryResolveSelectedVenue(out string venue))
                OnCommandRequested?.Invoke(TacSimPassages.Command(_tradeState, "+ship/plan", venue));
            else
                OnCommandRequested?.Invoke("+chart/ground");
        }

        /// <summary>Why a departure cannot come under "To file" now, or null. The chart is a part of the HUD object, and without one nobody can say.</summary>
        private string WhyNoAdd(string venue) => GetComponent<TacSimHudController>() is { } hud && hud != null ? hud.WhyNotAddDeparture(OrderFor(venue), venue) : null;
        private bool IsNoHourTyped(string venue) => GetComponent<TacSimHudController>() is { } hud && hud != null && hud.IsNoHourTyped(venue);
        private string OrderFor(string venue) => TacSimPassages.Command(_tradeState, "+ship/order depart", venue);

        /// <summary>A press on `Add to the plan`: the departure goes under "To file", and nothing is sent.</summary>
        public void DispatchQueueDepart()
        {
            if (IsShipDepartureBlocked(out _)) return;
            var active = Selected;
            if (active != null && active.Here) return;
            if (TryResolveSelectedVenue(out string venue) && WhyNoAdd(venue) == null) AddToPlan(OrderFor(venue), venue);
        }

        public void DispatchUndockToSite()
        {
            if (IsShipDepartureBlocked(out _)) return;
            var active = Selected;
            if (active != null && active.Here) return;
            if (TryResolveSelectedVenue(out string venue) && !IsNoHourTyped(venue))
                OnCommandRequested?.Invoke(TacSimPassages.Command(_tradeState, "+ship/undock", venue));
        }

        public void DispatchChartWindow()
        {
            if (TryResolveSelectedVenue(out string venue))
                OnCommandRequested?.Invoke($"+chart {venue}");
            else
                OnCommandRequested?.Invoke("+chart/ground");
        }

        public bool TriggerForgetSiteChartForTests(bool confirm = false)
        {
            if (!TryResolveSelectedVenue(out string venue)) return false;
            string cmd = TacSimEconomyParsers.FormatSurfaceForgetCommand(venue, confirm);
            if (string.IsNullOrEmpty(cmd)) return false;
            OnCommandRequested?.Invoke(cmd);
            return true;
        }

        public void DispatchOpenSailingPlan()
        {
            string venue = TryResolveSelectedVenue(out string safeVenue) ? safeVenue : string.Empty;
            SetOpen(false);
            OnOpenSailingPlanRequested?.Invoke(venue);
        }

        private void HandleMapClick(PointerEventData eventData)
        {
            if (CurrentFrame == null || _mapRect == null || eventData == null) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_mapRect, eventData.position, eventData.pressEventCamera, out Vector2 local))
                return;
            Rect r = _mapRect.rect;
            if (r.width <= 1f || r.height <= 1f) return;
            Vector2 uv = new Vector2((local.x - r.x) / r.width, (local.y - r.y) / r.height);
            var hit = CurrentFrame.FindNearestSite(uv);
            if (hit != null)
                SelectSite(hit.Venue, hit.Letter);
        }

        private void RefreshUi()
        {
            if (_headingText != null)
            {
                _headingText.text = CurrentFrame != null
                    ? $"PLANETARY GROUND SURVEY [G]  //  {CurrentFrame.Title.ToUpperInvariant()} [{ActiveFamily.ToUpperInvariant()}]"
                    : "PLANETARY GROUND SURVEY CHART [G]  //  PRESS REFRESH GROUND FOR LIVE SURVEY";
            }
            if (_footerText != null)
            {
                _footerText.text = CurrentFrame != null && !string.IsNullOrEmpty(CurrentFrame.Footer)
                    ? $"{CurrentFrame.Footer}  |  Wash: [.] Barren [-] Lean [+] Fair [*] Rich"
                    : "Wash: [.] Barren  [-] Lean  [+] Fair  [*] Rich  |  Click any beacon to inspect landing site & plot passage";
            }
            RefreshQuestMiningBanner();
            RefreshFamilyButtons();
            RefreshWashMarketBanner();
            RefreshSiteRowsAndDossier();
            RedrawMapTexture();
        }

        private IReadOnlyList<string> ResolveAvailableFamilies()
        {
            return (CurrentFrame != null && CurrentFrame.Families.Count > 0)
                ? (IReadOnlyList<string>)CurrentFrame.Families
                : DefaultFamilies;
        }

        private bool TryFindBestWashFamily(
            IReadOnlyList<string> families,
            out string bestFamily,
            out TacSimTradeAndShipState.WashFamilyOreMarketQuote bestQuote,
            out long deltaOverActiveMinor)
        {
            bestFamily = string.Empty;
            bestQuote = default;
            deltaOverActiveMinor = 0L;
            if (_tradeState == null || families == null || families.Count == 0)
                return false;

            long activeBidMinor = 0L;
            if (_tradeState.TryResolveWashFamilyOreMarket(ActiveFamily, out var activeQ))
                activeBidMinor = activeQ.BestBidMinor;

            bool found = false;
            for (int i = 0; i < families.Count; i++)
            {
                string fam = (families[i] ?? string.Empty).Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(fam)) continue;
                if (!_tradeState.TryResolveWashFamilyOreMarket(fam, out var q) || q.BestBidMinor <= 0L)
                    continue;
                if (!found || q.BestBidMinor > bestQuote.BestBidMinor)
                {
                    found = true;
                    bestFamily = fam;
                    bestQuote = q;
                }
            }

            if (!found) return false;
            if (!string.Equals(bestFamily, ActiveFamily, StringComparison.OrdinalIgnoreCase) && bestQuote.BestBidMinor > activeBidMinor)
                deltaOverActiveMinor = bestQuote.BestBidMinor - activeBidMinor;
            return true;
        }

        private void LayoutWashMarketBar()
        {
            bool showBestSite = _bestSitePlanBtn != null && _bestSitePlanBtn.gameObject.activeSelf;
            bool showBestWash = _bestWashBtn != null && _bestWashBtn.gameObject.activeSelf;
            if (_bestWashBtn != null && showBestWash)
            {
                float rightEdge = showBestSite ? -172f : -4f;
                SetRect(_bestWashBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(rightEdge - 148f, 2f), new Vector2(rightEdge, -2f));
            }
            if (_washMarketBannerText != null)
            {
                float textRight = showBestSite && showBestWash
                    ? -326f
                    : showBestSite
                        ? -174f
                        : showBestWash
                            ? -158f
                            : -8f;
                SetRect(_washMarketBannerText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 0f), new Vector2(textRight, 0f));
            }
        }

        private void RefreshWashMarketBanner()
        {
            BestWashFamilySnapshot = string.Empty;
            BestWashSummarySnapshot = string.Empty;
            _bestWashFamily = string.Empty;
            if (_washMarketBannerText == null) return;

            var fams = ResolveAvailableFamilies();
            bool hasBestWash = TryFindBestWashFamily(fams, out string bestFam, out var bestQ, out long deltaMinor);
            bool bestBeatsActive = hasBestWash && deltaMinor > 0L && !string.Equals(bestFam, ActiveFamily, StringComparison.OrdinalIgnoreCase);

            if (hasBestWash)
            {
                BestWashFamilySnapshot = bestFam;
                if (bestBeatsActive)
                {
                    _bestWashFamily = bestFam;
                    BestWashSummarySnapshot =
                        $"BEST WASH: {bestFam.ToUpperInvariant()} ({bestQ.OreLabel} · {Math.Round(bestQ.BestBidMinor / 100.0):0}cr/t @ {bestQ.BestPortLabel} · +{Math.Round(deltaMinor / 100.0):0}cr/t)";
                }
                else
                {
                    BestWashSummarySnapshot =
                        $"TOP WASH: {bestFam.ToUpperInvariant()} ({bestQ.OreLabel} · {Math.Round(bestQ.BestBidMinor / 100.0):0}cr/t @ {bestQ.BestPortLabel})";
                }
            }

            TacSimTradeAndShipState.WashFamilyOreMarketQuote q = default;
            if (_tradeState != null && _tradeState.TryResolveWashFamilyOreMarket(ActiveFamily, out q))
            {
                string srcTag = q.IsLiveBulletin ? "daily" : "ref";
                string holdPart = q.FreeHoldTonnes > 0 && q.EstFullHoldMinor > 0
                    ? $" · Free Hold ({q.FreeHoldTonnes}t) ≈ <b>{q.EstFullHoldMinor / 100.0:0}cr</b>"
                    : string.Empty;
                string comparePart = bestBeatsActive
                    ? $" · <color=#FFE066>Best Wash: <b>{MushProtocol.EscapeUnityRichText(bestFam.ToUpperInvariant())}</b> (+{Math.Round(deltaMinor / 100.0):0}cr/t)</color>"
                    : (hasBestWash && fams.Count > 1
                        ? " · <color=#66EEAA>Top Wash</color>"
                        : string.Empty);
                _washMarketBannerText.text =
                    $"<color=#FFDD66><b>{MushProtocol.EscapeUnityRichText(q.OreLabel.ToUpperInvariant())}:</b></color> Best <b>{q.BestBidMinor / 100.0:0.00}cr/t</b> @ {MushProtocol.EscapeUnityRichText(q.BestPortLabel)} ({srcTag}){holdPart}{comparePart}";
            }
            else if (!string.IsNullOrEmpty(q.OreLabel))
            {
                _washMarketBannerText.text = $"{q.OreLabel.ToUpperInvariant()}: No port bids for it now";
            }
            else
            {
                _washMarketBannerText.text = "ORE MARKET: Select a mineral wash family to view live port bids";
            }

            if (_bestWashBtn != null)
            {
                _bestWashBtn.gameObject.SetActive(bestBeatsActive);
                if (bestBeatsActive && _bestWashBtnLbl != null)
                    _bestWashBtnLbl.text = $"BEST: {bestFam.ToUpperInvariant()} (+{Math.Round(deltaMinor / 100.0):0}cr)";
            }
            LayoutWashMarketBar();
        }

        private void RefreshFamilyButtons()
        {
            IReadOnlyList<string> fams = ResolveAvailableFamilies();
            bool hasBestWash = TryFindBestWashFamily(fams, out string bestFam, out _, out _);

            for (int i = 0; i < _familyPool.Count; i++)
            {
                var item = _familyPool[i];
                if (i < fams.Count)
                {
                    string fam = fams[i].ToLowerInvariant();
                    item.BoundFamily = fam;
                    bool sel = string.Equals(item.BoundFamily, ActiveFamily, StringComparison.OrdinalIgnoreCase);
                    bool isBest = hasBestWash && fams.Count > 1 && string.Equals(fam, bestFam, StringComparison.OrdinalIgnoreCase);
                    if (item.Label != null)
                    {
                        if (_tradeState != null && _tradeState.TryResolveWashFamilyOreMarket(fam, out var fq) && fq.BestBidMinor > 0L)
                        {
                            string star = isBest ? "★ " : string.Empty;
                            item.Label.text = $"{star}{fam.ToUpperInvariant()} · {Math.Round(fq.BestBidMinor / 100.0):0}cr/t";
                        }
                        else
                        {
                            item.Label.text = fam.ToUpperInvariant();
                        }
                    }
                    item.Bg.color = sel
                        ? new Color(0.18f, 0.56f, 0.72f, 1f)
                        : isBest
                            ? new Color(0.28f, 0.24f, 0.08f, 0.96f)
                            : new Color(0.10f, 0.20f, 0.30f, 0.94f);
                    item.Root.SetActive(true);
                }
                else
                {
                    item.BoundFamily = string.Empty;
                    item.Root.SetActive(false);
                }
            }
        }

        private void RefreshSiteRowsAndDossier()
        {
            int count = CurrentFrame != null ? CurrentFrame.Sites.Count : 0;
            QuestSurfaceMiningStatus qMineRow = default;
            bool hasQuestMining = _questJournal != null && _questJournal.TryGetActiveSurfaceMiningStatus(out qMineRow);
            string recVenue = TryGetRecommendedQuestSite(out var recRowSite) ? recRowSite.Venue : string.Empty;
            List<GroundChartSite> orderedSites = null;
            if (count > 0)
            {
                if (hasQuestMining && !qMineRow.MineDone)
                {
                    orderedSites = new List<GroundChartSite>(count);
                    var oreSites = new List<GroundChartSite>(2);
                    var restSites = new List<GroundChartSite>(count);
                    for (int i = 0; i < count; i++)
                    {
                        var s = CurrentFrame.Sites[i];
                        if (IsVenue(s, recVenue))
                            orderedSites.Add(s);
                        else if (MatchesQuestSite(s, qMineRow))
                            oreSites.Add(s);
                        else
                            restSites.Add(s);
                    }
                    orderedSites.AddRange(oreSites);
                    orderedSites.AddRange(restSites);
                }
                else
                {
                    orderedSites = CurrentFrame.Sites;
                }
            }
            var claims = Claims;

            int claimedSiteCount = 0;
            if (orderedSites != null)
            {
                for (int i = 0; i < orderedSites.Count; i++)
                {
                    if (MatchesSiteFilter(orderedSites[i], GroundSiteFilter.MyClaims, claims))
                        claimedSiteCount++;
                }
            }
            ClaimedSiteCountSnapshot = claimedSiteCount;
            if (_myClaimsFilterLbl != null)
                _myClaimsFilterLbl.text = claimedSiteCount > 0 ? $"MY CLAIMS ({claimedSiteCount})" : "MY CLAIMS";

            List<GroundChartSite> filteredSites = null;
            if (orderedSites != null)
            {
                if (_siteFilter == GroundSiteFilter.All)
                {
                    filteredSites = orderedSites;
                }
                else
                {
                    filteredSites = new List<GroundChartSite>(orderedSites.Count);
                    for (int i = 0; i < orderedSites.Count; i++)
                    {
                        if (MatchesSiteFilter(orderedSites[i], _siteFilter, claims))
                            filteredSites.Add(orderedSites[i]);
                    }
                }
            }
            // Wave MN: Evaluate live market value & fuel efficiency for every visible site
            var evalBySite = new Dictionary<GroundChartSite, GroundSiteYieldEvaluation>();
            var rankedEvals = new List<GroundSiteYieldEvaluation>();
            if (filteredSites != null)
            {
                for (int i = 0; i < filteredSites.Count; i++)
                {
                    if (TryEvaluateSiteYield(filteredSites[i], out var ev))
                    {
                        evalBySite[filteredSites[i]] = ev;
                        rankedEvals.Add(ev);
                    }
                }
            }
            rankedEvals.Sort(CompareSiteYield);
            GroundSiteYieldEvaluation bestOverallEval = rankedEvals.Count > 0 ? rankedEvals[0] : default;
            GroundSiteYieldEvaluation bestHopEval = default;
            bool hasBestOverall = rankedEvals.Count > 0;
            bool hasBestHop = false;
            for (int i = 0; i < rankedEvals.Count; i++)
            {
                if (rankedEvals[i].Site != null && !rankedEvals[i].Site.Here && !string.IsNullOrEmpty(rankedEvals[i].Site.Venue))
                {
                    bestHopEval = rankedEvals[i];
                    hasBestHop = true;
                    break;
                }
            }
            if (!hasBestHop && hasBestOverall && !string.IsNullOrEmpty(bestOverallEval.Site?.Venue))
            {
                bestHopEval = bestOverallEval;
                hasBestHop = true;
            }

            if (_sortByBestYield && filteredSites != null && filteredSites.Count > 1 && evalBySite.Count > 0)
            {
                var sortedCopy = new List<GroundChartSite>(filteredSites);
                sortedCopy.Sort((a, b) =>
                {
                    bool hasA = evalBySite.TryGetValue(a, out var ea);
                    bool hasB = evalBySite.TryGetValue(b, out var eb);
                    if (hasA && hasB) return CompareSiteYield(ea, eb);
                    if (hasA != hasB) return hasA ? -1 : 1;
                    return string.Compare(a.Letter ?? string.Empty, b.Letter ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                });
                filteredSites = sortedCopy;
            }

            BestGroundSiteSummarySnapshot = string.Empty;
            _bestSitePlanVenue = string.Empty;
            _bestSitePlanLetter = string.Empty;
            bool planBlockedEarly = IsPlanBlocked(out string planBlockedEarlyLabel);
            if (hasBestHop && bestHopEval.Site != null)
            {
                long bestCrPerT = (long)Math.Round(bestHopEval.BestBidMinor / 100.0);
                long bestHoldCr = (long)Math.Round(bestHopEval.EstHoldGrossMinor / 100.0);
                string effBit = bestHopEval.CreditsPerFuelTonne > 0
                    ? $" · {bestHopEval.CreditsPerFuelTonne:0}cr/fuel t"
                    : string.Empty;
                BestGroundSiteSummarySnapshot =
                    $"BEST SITE: [{bestHopEval.Site.Letter}] {bestHopEval.Site.Site} ({bestHopEval.OreLabel} · {bestCrPerT:0}cr/t · ~{bestHoldCr:0}cr hold{effBit})";
                _bestSitePlanVenue = bestHopEval.Site.Venue;
                _bestSitePlanLetter = bestHopEval.Site.Letter;
            }
            if (_bestSitePlanBtn != null)
            {
                bool showBestBtn = hasBestHop && bestHopEval.Site != null && !bestHopEval.Site.Here;
                _bestSitePlanBtn.gameObject.SetActive(showBestBtn);
                if (showBestBtn)
                {
                    _bestSitePlanBtn.interactable = !planBlockedEarly;
                    if (_bestSitePlanBtnLbl != null)
                    {
                        _bestSitePlanBtnLbl.text = planBlockedEarly
                            ? planBlockedEarlyLabel
                            : $"PLAN BEST: {bestHopEval.Site.Site.ToUpperInvariant()}";
                    }
                }
                LayoutWashMarketBar();
            }

            VisibleSiteRowCountForTests = filteredSites != null ? Math.Min(filteredSites.Count, _sitePool.Count) : 0;
            for (int i = 0; i < _sitePool.Count; i++)
            {
                var row = _sitePool[i];
                if (filteredSites != null && i < filteredSites.Count)
                {
                    var s = filteredSites[i];
                    row.BoundVenue = s.Venue;
                    row.BoundLetter = s.Letter;
                    bool sel = (!string.IsNullOrEmpty(SelectedSiteVenue) && string.Equals(s.Venue, SelectedSiteVenue, StringComparison.OrdinalIgnoreCase)) ||
                               (!string.IsNullOrEmpty(SelectedSiteLetter) && string.Equals(s.Letter, SelectedSiteLetter, StringComparison.OrdinalIgnoreCase));
                    bool isQuestSite = IsVenue(s, recVenue);
                    bool isBestYieldSite = hasBestOverall && filteredSites.Count >= 2 && ReferenceEquals(bestOverallEval.Site, s);
                    row.Bg.color = sel
                        ? new Color(0.16f, 0.44f, 0.58f, 0.98f)
                        : isQuestSite
                            ? new Color(0.20f, 0.16f, 0.05f, 0.94f)
                            : isBestYieldSite
                                ? new Color(0.14f, 0.22f, 0.14f, 0.94f)
                                : new Color(0.06f, 0.12f, 0.18f, 0.90f);
                    string questTag = isQuestSite ? "<color=#FFDD44>[!]</color> " : string.Empty;
                    string bestTag = isBestYieldSite ? "<color=#FFDD66>[BEST]</color> " : string.Empty;
                    var siteClaim = ClaimAt(s, claims);
                    string claimTag = string.Empty;
                    if (siteClaim != null)
                    {
                        claimTag = siteClaim.CanRenew
                            ? $" <color=#55EE99>[MY CLAIM: Blk {MushProtocol.EscapeUnityRichText(siteClaim.Block)} · RENEW]</color>"
                            : (siteClaim.FloorT > siteClaim.WorkedT
                                ? $" <color=#FFCC66>[MY CLAIM: Blk {MushProtocol.EscapeUnityRichText(siteClaim.Block)} · -{siteClaim.FloorT - siteClaim.WorkedT}t]</color>"
                                : $" <color=#55EE99>[MY CLAIM: Blk {MushProtocol.EscapeUnityRichText(siteClaim.Block)}]</color>");
                    }
                    string hereTag = s.Here ? " <color=#66FFAA>[HERE]</color>" : string.Empty;
                    string darkTag = s.Dark ? " <color=#FFAA55>[DARK]</color>" : string.Empty;
                    string pass = !string.IsNullOrEmpty(s.Passage) ? $" · <color=#99CCEE>{MushProtocol.EscapeUnityRichText(s.Passage)}</color>" : string.Empty;
                    string mktSuffix = string.Empty;
                    if (evalBySite.TryGetValue(s, out var rowEv) && rowEv.BestBidMinor > 0)
                    {
                        long rowCrPerT = (long)Math.Round(rowEv.BestBidMinor / 100.0);
                        string rowEff = rowEv.CreditsPerFuelTonne > 0
                            ? $" <color=#FFE077>({rowEv.CreditsPerFuelTonne:0}cr/fuel t)</color>"
                            : string.Empty;
                        mktSuffix = $" · <color=#66EECC>{rowCrPerT:0}cr/t</color>{rowEff}";
                    }
                    row.Label.text = $"{questTag}{bestTag}<color=#FFDD66>[{MushProtocol.EscapeUnityRichText(s.Letter)}]</color> {MushProtocol.EscapeUnityRichText(s.Site)}{claimTag}{hereTag}{darkTag}{pass}{mktSuffix}";
                    row.Root.SetActive(true);
                }
                else
                {
                    row.BoundVenue = null;
                    row.BoundLetter = null;
                    row.Root.SetActive(false);
                }
            }

            if (_dossierText == null) return;
            IsSelectedSiteLowSupplies = false;
            bool planBlocked = IsPlanBlocked(out string planBlockedLabel);
            if (_planSiteBtn != null) _planSiteBtn.interactable = !planBlocked;
            if (_planSiteLbl != null) _planSiteLbl.text = planBlocked ? planBlockedLabel : "Plan (+ship/plan)";
            bool departBlocked = IsShipDepartureBlocked(out string departBlockedLabel);
            var active = Selected;
            if (active == null)
            {
                if (_undockSiteBtn != null) _undockSiteBtn.interactable = false;
                if (_undockSiteLbl != null) _undockSiteLbl.text = departBlocked ? departBlockedLabel : "Undock to Site";
                if (_undockSiteBg != null) _undockSiteBg.color = departBlocked ? new Color(0.42f, 0.16f, 0.16f) : UndockUncheckedColor;
                if (_departSiteBtn != null) _departSiteBtn.interactable = false;
                if (_departSiteLbl != null) _departSiteLbl.text = departBlocked ? departBlockedLabel : TacSimRunWords.Add;
                _dossierText.text = CurrentFrame != null && CurrentFrame.Lines.Count > 0
                    ? MushProtocol.EscapeUnityRichText(string.Join("\n", CurrentFrame.Lines))
                    : "Click <b>REFRESH GROUND</b> to pull the server's live planetary survey wash (`body.ground`).";
                return;
            }

            int siteBurnT = active.PassageBurnTonnes ?? 0;
            string siteRealEta = active.PassageIcSecs is double icSecs ? TacSimTradeAndShipState.FormatRealTransitDuration(icSecs) : string.Empty;

            var sb = new StringBuilder(256);
            sb.AppendFormat("<color=#FFDD66><b>[{0}] {1}</b></color>  <color=#88CCEE>(venue: {2})</color>\n",
                MushProtocol.EscapeUnityRichText(active.Letter),
                MushProtocol.EscapeUnityRichText(active.Site),
                MushProtocol.EscapeUnityRichText(active.Venue));
            sb.Append(active.About?.MarkupWithKind);
            sb.Append(TacSimRaiderWords.Markup(active.Venue));
            sb.AppendFormat(CultureInfo.InvariantCulture, "COORDS: <b>{0:0.0}° lat, {1:0.0}° lon</b>", active.LatMdeg / 1000.0, active.LonMdeg / 1000.0);
            if (!string.IsNullOrEmpty(active.Tenure))
                sb.AppendFormat("   |   TENURE: <b>{0}</b>", MushProtocol.EscapeUnityRichText(active.Tenure));
            sb.AppendLine();
            if (!string.IsNullOrEmpty(active.Survey))
                sb.AppendLine($"SURVEY: <color=#88EEAA>{MushProtocol.EscapeUnityRichText(active.Survey)}</color>");
            if (!string.IsNullOrEmpty(active.Passage))
            {
                string etaSuffix = !string.IsNullOrEmpty(siteRealEta) ? $" ({siteRealEta})" : string.Empty;
                sb.AppendLine($"PASSAGE: <color=#99DDFF>{MushProtocol.EscapeUnityRichText(active.Passage)}{etaSuffix}</color>");
            }
            if (!string.IsNullOrEmpty(active.BestLine))
                sb.AppendLine($"READINGS: {MushProtocol.EscapeUnityRichText(active.BestLine)}");
            if (_tradeState != null)
            {
                if (_tradeState.TryResolveWashFamilyOreMarket(active.BestFamily ?? ActiveFamily, out var siteVal))
                {
                    long crPerT = (long)Math.Round(siteVal.BestBidMinor / 100.0);
                    string freeHoldBit = siteVal.EstFullHoldMinor > 0
                        ? $" · Free Hold ({siteVal.FreeHoldTonnes}t): ~{Math.Round(siteVal.EstFullHoldMinor / 100.0):0}cr"
                        : string.Empty;
                    string fuelEffBit = string.Empty;
                    if (siteBurnT > 0 && siteVal.BestBidMinor > 0)
                    {
                        int holdT = siteVal.FreeHoldTonnes > 0 ? siteVal.FreeHoldTonnes : 100;
                        long crPerFuel = (long)Math.Round(((siteVal.BestBidMinor * Math.Min(holdT, siteVal.BestBidQty)) / 100.0) / siteBurnT);
                        fuelEffBit = $" · ~{crPerFuel:0}cr/fuel t (way out {siteBurnT}t)";
                    }
                    sb.AppendLine($"ORE MARKET: <color=#66EECC><b>{MushProtocol.EscapeUnityRichText(siteVal.OreLabel)} {crPerT:0}cr/t @ {MushProtocol.EscapeUnityRichText(siteVal.BestPortLabel)}</b>{MushProtocol.EscapeUnityRichText(freeHoldBit)}{MushProtocol.EscapeUnityRichText(fuelEffBit)}</color>");
                }
            }

            bool hasShipVitals = _tradeState != null && !string.IsNullOrEmpty(_tradeState.ShipHullId);
            bool canUndockThisSite = !active.Here && !departBlocked;
            if (_undockSiteBtn != null) _undockSiteBtn.interactable = canUndockThisSite && !IsNoHourTyped(active.Venue);
            string noAdd = canUndockThisSite ? WhyNoAdd(active.Venue) : null;
            if (_departSiteBtn != null) _departSiteBtn.interactable = canUndockThisSite && noAdd == null;
            if (noAdd != null) sb.AppendLine($"{TacSimRunWords.Add}: {MushProtocol.EscapeUnityRichText(noAdd)}");
            if (_departSiteLbl != null) _departSiteLbl.text = departBlocked ? departBlockedLabel : (active.Here ? "At Site" : TacSimRunWords.Add);
            if (departBlocked)
            {
                if (_undockSiteLbl != null) _undockSiteLbl.text = departBlockedLabel;
                if (_undockSiteBg != null) _undockSiteBg.color = new Color(0.42f, 0.16f, 0.16f);
            }
            else if (active.Here)
            {
                if (hasShipVitals)
                    sb.AppendLine($"<color=#66FFAA>Ship: Fuel {_tradeState.TankTonnes}/{_tradeState.TankLimitTonnes}t · Stores {_tradeState.StoresCrewDays}d · Hold {_tradeState.HoldMassTonnes}/{_tradeState.HoldMassLimitTonnes}t · Settled at this site</color>");
                if (_undockSiteLbl != null) _undockSiteLbl.text = "At Site";
                if (_undockSiteBg != null) _undockSiteBg.color = new Color(0.22f, 0.28f, 0.34f);
            }
            else if (hasShipVitals)
            {
                var voyage = _tradeState.Passages.To(active.Venue);
                IsSelectedSiteLowSupplies = voyage.IsShort || _tradeState.TankTonnes <= 0 || _tradeState.StoresCrewDays <= 0;
                sb.AppendLine(TacSimQuestJournal.DepartureMarkup(_tradeState, active.Venue));
                sb.AppendLine($"Ship: Fuel {_tradeState.TankTonnes}/{_tradeState.TankLimitTonnes}t · Stores {_tradeState.StoresCrewDays}d · Hold {_tradeState.HoldMassTonnes}/{_tradeState.HoldMassLimitTonnes}t");
                if (_undockSiteLbl != null) _undockSiteLbl.text = voyage.IsShort ? $"{voyage.Tag} Undock" : "Undock to Site";
                if (_undockSiteBg != null) _undockSiteBg.color = IsSelectedSiteLowSupplies ? new Color(0.62f, 0.34f, 0.08f) : UndockUncheckedColor;
            }
            else
            {
                if (_undockSiteLbl != null) _undockSiteLbl.text = "Undock to Site";
                if (_undockSiteBg != null) _undockSiteBg.color = UndockUncheckedColor;
            }

            if (IsVenue(active, recVenue))
            {
                sb.AppendLine(planBlocked
                    ? $"<color=#FF7766><b>[QUEST TARGET SITE]</b> Recommended for {MushProtocol.EscapeUnityRichText(qMineRow.TargetOreSlug)} ({MushProtocol.EscapeUnityRichText(planBlockedLabel)})</color>"
                    : $"<color=#FFDD44><b>[QUEST TARGET SITE]</b> Recommended for {MushProtocol.EscapeUnityRichText(qMineRow.TargetOreSlug)}{QuestPlanMarkup(active)}</color>");
            }
            bool oreAlreadyStowed = hasQuestMining &&
                                    qMineRow.MineDone &&
                                    _tradeState != null &&
                                    !string.IsNullOrEmpty(_tradeState.ShipHullId) &&
                                    _tradeState.GetHoldCommodityQuantity(qMineRow.TargetOreSlug) >= 1;
            if (hasQuestMining && !oreAlreadyStowed)
                sb.AppendLine($"<color=#FFDD44>[PROSPECTING]</color> <color=#77DDFF>{MushProtocol.EscapeUnityRichText(_questJournal.PrepLine(qMineRow))}</color>");

            ClaimsWorkSummarySnapshot = string.Empty;
            _renewable = claims?.Claims.FindAll(claim => claim.CanRenew) ?? new List<TacSimClaimFacts>();
            ShowRenewButton();
            var toWork = claims?.Claims.Where(claim => !claim.CanRenew && claim.FloorT > claim.WorkedT).OrderByDescending(claim => claim.FloorT - claim.WorkedT).ToList() ?? new List<TacSimClaimFacts>();
            _workClaimBtn.gameObject.SetActive(toWork.Count > 0);
            _workClaimCmd = toWork.Count > 0 ? TacSimPassages.Command(_tradeState, "+ship/plan", toWork[0].Venue) : string.Empty;
            if (toWork.Count > 0)
            {
                _workClaimBtn.interactable = !IsPlanBlocked(out _) && (_tradeState == null || !_tradeState.HasActiveVoyage);
                _workClaimBtnLbl.text = $"WORK BLK {toWork[0].Block} (-{toWork[0].FloorT - toWork[0].WorkedT}t)";
            }
            if (claims != null && claims.Claims.Count > 0)
            {
                int remFloorT = claims.Claims.Sum(claim => Math.Max(0, claim.FloorT - claim.WorkedT));
                string floorValBit = remFloorT > 0 && _tradeState != null && _tradeState.TryResolveWashFamilyOreMarket(ActiveFamily, out var clMkt) && clMkt.BestBidMinor > 0
                    ? $" (~{(long)Math.Round(Math.Min(remFloorT, clMkt.BestBidQty) * (double)clMkt.BestBidMinor / 100.0):0}cr)"
                    : string.Empty;
                ClaimsWorkSummarySnapshot = $"CLAIMS SUMMARY: {claims.Claims.Count} held · {_renewable.Count} renew ready · {remFloorT}t floor left{floorValBit}";
                sb.AppendLine($"<color=#99DDFF>{MushProtocol.EscapeUnityRichText(ClaimsWorkSummarySnapshot)}</color>");
            }
            _dossierText.text = sb.ToString();
        }

        private void RedrawMapTexture()
        {
            if (_mapTex == null || _pixelBuffer == null) return;

            Color32 bg = new Color32(10, 16, 26, 255);
            for (int i = 0; i < _pixelBuffer.Length; i++) _pixelBuffer[i] = bg;

            if (CurrentFrame != null && CurrentFrame.Glyphs != null && CurrentFrame.Width > 0 && CurrentFrame.Height > 0)
            {
                int gw = CurrentFrame.Width;
                int gh = CurrentFrame.Height;
                for (int py = 0; py < TexHeight; py++)
                {
                    int gy = Mathf.Clamp((py * gh) / TexHeight, 0, gh - 1);
                    int rowBase = py * TexWidth;
                    int gRowBase = gy * gw;
                    for (int px = 0; px < TexWidth; px++)
                    {
                        int gx = Mathf.Clamp((px * gw) / TexWidth, 0, gw - 1);
                        _pixelBuffer[rowBase + px] = WashColorForGlyph(CurrentFrame.Glyphs[gRowBase + gx]);
                    }
                }
            }

            // Equirectangular lat/lon graticule lines (equator, ±45°, 60° longitude bands)
            Color32 gridCol = new Color32(50, 96, 124, 255);
            for (int i = 1; i < 4; i++)
            {
                int y = (TexHeight * i) / 4;
                for (int x = 0; x < TexWidth; x += 2) _pixelBuffer[y * TexWidth + x] = gridCol;
            }
            for (int i = 1; i < 6; i++)
            {
                int x = (TexWidth * i) / 6;
                for (int y = 0; y < TexHeight; y += 2) _pixelBuffer[y * TexWidth + x] = gridCol;
            }

            if (CurrentFrame != null)
            {
                // Draw planetary ports as golden squares
                Color32 portCol = new Color32(246, 206, 76, 255);
                for (int i = 0; i < CurrentFrame.Ports.Count; i++)
                {
                    Vector2 uv = GroundChartFrame.ProjectLatLonToUv(CurrentFrame.Ports[i].LatMdeg, CurrentFrame.Ports[i].LonMdeg);
                    int cx = Mathf.Clamp(Mathf.RoundToInt(uv.x * (TexWidth - 1)), 4, TexWidth - 5);
                    int cy = Mathf.Clamp(Mathf.RoundToInt(uv.y * (TexHeight - 1)), 4, TexHeight - 5);
                    DrawFilledBox(cx, cy, 4, portCol);
                }

                // Draw prospecting sites as bright cyan/white discs + quest/selection reticle
                string recMapVenue = TryGetRecommendedQuestSite(out var recMapSite) ? recMapSite.Venue : string.Empty;
                for (int i = 0; i < CurrentFrame.Sites.Count; i++)
                {
                    var s = CurrentFrame.Sites[i];
                    Vector2 uv = GroundChartFrame.ProjectLatLonToUv(s.LatMdeg, s.LonMdeg);
                    int cx = Mathf.Clamp(Mathf.RoundToInt(uv.x * (TexWidth - 1)), 5, TexWidth - 6);
                    int cy = Mathf.Clamp(Mathf.RoundToInt(uv.y * (TexHeight - 1)), 5, TexHeight - 6);
                    bool sel = (!string.IsNullOrEmpty(SelectedSiteVenue) && string.Equals(s.Venue, SelectedSiteVenue, StringComparison.OrdinalIgnoreCase)) ||
                               (!string.IsNullOrEmpty(SelectedSiteLetter) && string.Equals(s.Letter, SelectedSiteLetter, StringComparison.OrdinalIgnoreCase));
                    bool isQuestSite = IsVenue(s, recMapVenue);

                    string yieldGrade = s.BestGrade;
                    Color32 yieldRing = yieldGrade == "rich"
                        ? new Color32(251, 191, 36, 255)
                        : yieldGrade == "fair"
                            ? new Color32(52, 211, 153, 255)
                            : yieldGrade == "lean"
                                ? new Color32(56, 189, 248, 255)
                                : new Color32(0, 0, 0, 0);
                    Color32 siteCol = s.Here
                        ? new Color32(96, 255, 170, 255)
                        : isQuestSite
                            ? new Color32(255, 224, 96, 255)
                            : yieldRing.a > 0
                                ? yieldRing
                                : new Color32(146, 224, 255, 255);
                    DrawFilledBox(cx, cy, s.Here ? 4 : 3, siteCol);
                    if (yieldRing.a > 0 && !sel && !isQuestSite)
                        DrawHollowRing(cx, cy, 6, yieldRing);
                    if (isQuestSite && !sel)
                        DrawHollowRing(cx, cy, 6, new Color32(255, 210, 72, 255));
                    if (sel)
                        DrawHollowRing(cx, cy, 8, new Color32(255, 220, 90, 255));
                }
            }

            _mapTex.SetPixels32(_pixelBuffer);
            _mapTex.Apply(false);
        }

        private void DrawFilledBox(int cx, int cy, int halfSize, Color32 col)
        {
            for (int dy = -halfSize; dy <= halfSize; dy++)
            {
                int y = cy + dy;
                if (y < 0 || y >= TexHeight) continue;
                int row = y * TexWidth;
                for (int dx = -halfSize; dx <= halfSize; dx++)
                {
                    int x = cx + dx;
                    if (x >= 0 && x < TexWidth)
                        _pixelBuffer[row + x] = col;
                }
            }
        }

        private void DrawHollowRing(int cx, int cy, int radius, Color32 col)
        {
            int rMin = (radius - 1) * (radius - 1);
            int rMax = (radius + 1) * (radius + 1);
            for (int dy = -radius - 1; dy <= radius + 1; dy++)
            {
                int y = cy + dy;
                if (y < 0 || y >= TexHeight) continue;
                int row = y * TexWidth;
                for (int dx = -radius - 1; dx <= radius + 1; dx++)
                {
                    int x = cx + dx;
                    if (x < 0 || x >= TexWidth) continue;
                    int d2 = dx * dx + dy * dy;
                    if (d2 >= rMin && d2 <= rMax)
                        _pixelBuffer[row + x] = col;
                }
            }
        }

        private GameObject CreatePanel(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color bg)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
            var img = go.GetComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, bg);
            return go;
        }

        private Text CreateText(Transform parent, string content, int size, FontStyle style, TextAnchor align, Color color)
        {
            var t = TacSimFonts.CreateText(parent, "Text", _font, content, size, style, align, color);
            t.supportRichText = false;
            t.raycastTarget = false;
            return t;
        }

        private Button CreateButton(Transform parent, string label, Color bg, Action onClick)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            var btn = go.GetComponent<Button>();
            TacSimUiTheme.ApplyButtonChrome(img, btn, bg, tintViaColorBlock: false);
            if (onClick != null) btn.onClick.AddListener(() => onClick.Invoke());
            var txt = CreateText(go.transform, label, 11, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 2f), new Vector2(-4f, -2f));
            return btn;
        }

        private static void SetRect(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
        }
    }
}
