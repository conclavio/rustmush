<script lang="ts">
  // Diegetic Svelte 5 Modals for Corridor Port Trade, Sailing Plans, Co-op Chartering,
  // NPC Conversations, Prospector Rigs, and the OOC 6v6 Simulator Console.
  // Preserves `Game.test.ts`'s single `"command input"` invariant by naming every
  // modal field distinctly.

  import { untrack } from "svelte";

  import type { GameApp } from "$lib/game.svelte";
  import { WHOLE, type SectionView, type Shown } from "$lib/stores/portFeeds.svelte";
  import { copyText } from "./copyText";
  import TacsimAvatarModal from "./TacsimAvatarModal.svelte";
  import PortSection from "./PortSection.svelte";
  import TacsimWorldModal from "./TacsimWorldModal.svelte";
  import TacsimSquadModal from "./TacsimSquadModal.svelte";
  import SecondPressLine from "./SecondPressLine.svelte";
  import { secondPress } from "$lib/tacsim/secondPress.svelte";
  import { SENT, sentWords } from "$lib/tacsim/sentWords.svelte";
  import { isSpaceDockingActive, isSpaceHullDisabled } from "$lib/tacsim/space-fire";
  import {
    GUIDED_TOUR_KEYS,
    evaluateQuestStowageReadiness,
    evaluateRefitHoldReadiness,
    evaluateSailingPreflightReadiness,
    preflightTag,
    extractActiveDestinationPort,
    extractActiveTradeNeed,
    extractQuestSuggestedAction,
    extractSurfaceMiningPrepActions,
    findSecondaryReadyTurnIn,
    formatQuestHoldReadinessSummary,
    inferStationPortFromRoomEntry,
    isQuestMark,
    formatTradeNeedVenueHint,
    matchesQuestTradeRow,
    normalizeGoodSlug,
    resolveContextualTradeNeed,
    resolveNextGuidedOfferDestination,
    resolveOriginPortRestockNeed,
    resolveQuestPreflightDestination,
  } from "$lib/stores/quests.svelte";
  import { featureSwitches } from "$lib/tacsim/featureSwitches";
  import { CONSTANTS, UNITS } from "$lib/tacsim/reference";
  import { TRADE_HELP_PAGES, type TradeTab } from "$lib/tacsim/tradeHelp";
  import {
    auditIndustryOrder,
    deskStockLines,
    shipDockedHere,
    buildArbitrageLoopCommands,
    buildBayBerthCommand,
    buildBayFitCommand,
    buildBayReturnBaleCommand,
    buildBayScrapCommand,
    buildBayBulkOrder,
    buildQuotedBayOrder,
    buildBaySelectiveOrderCommand,
    buildBayStowCommand,
    buildBayStripCommand,
    buildCoopRefitCommand,
    buildIndustryBuyShortfallCommand,
    buildPriceChartGeometry,
    BID_COMMODITY_GOODS,
    buildWorksOrderCommand,
    buildWorksQuoteCommand,
    buildYardFundCommand,
    buildYardOrderCommand,
    CORE_CATALOGUE_TIERS,
    computeDeclaredHaulBondMinor,
    creditsToMinorInt,
    DEPART_AT_PRESETS,
    DEPART_THROTTLE_PRESETS,
    DEPART_UNTIL_PRESETS,
    ESCORT_FIELD_SITES,
    evaluateAndRankJobBoardCards,
    evaluateCoopDrydockReadiness,
    formatAccountListCommand,
    formatContractActionCommand,
    formatContractListCommand,
    formatCoreOfferCommand,
    formatCoreOfferWithdrawCommand,
    formatCoreSellCommand,
    formatEconApprovalDecisionCommand,
    formatEconApprovalsCommand,
    formatEconPayCommand,
    formatEscortPostByModeCommand,
    formatHaulPostCommand,
    formatHoldCaptureCommand,
    formatHoldListCommand,
    formatHoldPlaceCommand,
    formatObligationListCommand,
    formatInvCrystallizeCommand,
    formatInvDissolveCommand,
    formatInvLotInspectCommand,
    formatInvLotsCommand,
    formatInvMergeCommand,
    formatInvSplitCommand,
    formatJobCommand,
    formatMarketJobsCommand,
    formatMarketQuoteCommand,
    formatPersonalBidCommand,
    optionWordProblem,
    ORG_WORD_HINT,
    PLAYER_WORD_HINT,
    VENUE_WORD_HINT,
    formatPersonalPostCommand,
    isValidPersonalPostTarget,
    formatSailingOrderLegCommand,
    formatSalvageAskConsentCommand,
    formatSalvageAuthorizeCommand,
    salvageAuthorityEnd,
    formatSalvageBuyCommand,
    formatSalvageClaimCommand,
    formatSalvageContestCommand,
    formatSalvageInspectCommand,
    formatSalvageRefuseConsentCommand,
    formatSalvageRegistryLogCommand,
    formatSalvageReportCommand,
    formatSalvageRetrieveCommand,
    formatSurveyAcceptCommand,
    type EscortPostMode,
    type SailingOrderLegAction,
    type SailingOrderQtyMode,
    type SailingOrderShortPolicy,
    type SalvageContestGround,
    HISTORY_GOODS,
    JOB_BOARD_FILTERS,
    MAX_AWAIT_RIG_IC_HOURS,
    MAX_BAY_RIG_SLOTS,
    MAX_SAILING_PLAN_ORDERS,
    parseAccountStandingLines,
    parseTreasuryGovernanceLines,
    parseFleetCustodyLines,
    formatAssetAssignCommand,
    formatAssetListCommand,
    formatAssetMaintenanceCommand,
    formatAssetReleaseCommand,
    formatAssetShowCommand,
    formatAssetStolenCommand,
    formatAssetTransferCommand,
    formatAssetWriteoffCommand,
    formatUnitGrantCheckCommand,
    formatUnitGrantIssueCommand,
    formatUnitGrantListCommand,
    formatVaultDepositCommand,
    formatVaultListCommand,
    UNIT_GRANT_CAPABILITIES,
    type AssetStolenVisibility,
    type UnitGrantCapability,
    parseWreckAndLedgerLines,
    formatInvReservationsCommand,
    formatInvSalvageRecoverCommand,
    formatInvSalvageStatusCommand,
    formatInvShowCommand,
    formatShipMindSealCommand,
    formatShipMindStatusCommand,
    formatShipMindUnsealCommand,
    formatShipCaptivesCommand,
    formatShipPostureCommand,
    formatShipReleaseCaptiveCommand,
    formatTvBayAccessCommand,
    formatTvBoardCommand,
    formatTvLaunchMindCommand,
    formatTvLeaveCommand,
    formatTvPermissionsCommand,
    formatTvPostureCommand,
    parseAutonomyAndCaptivesLines,
    type AutonomyPostureWord,
    formatCorridorDomainCommand,
    formatCorridorRulesCommand,
    formatCorridorShowCommand,
    formatRulesPackListCommand,
    formatRulesPackShowCommand,
    formatWorldTimeShowCommand,
    SHIPPED_CORRIDOR_PRESETS,
    formatMindAttestCommand,
    formatMindForkCommand,
    formatMindPublishCommand,
    formatMindsBuyStepCommand,
    formatMindsCharterAcceptCommand,
    formatMindsCharterOfferCommand,
    formatMindsHoldingsCommand,
    formatMindsListCommand,
    formatMindsNextCommand,
    formatMindsRenewCommand,
    formatMindsResellAcceptCommand,
    formatMindsResellOfferCommand,
    parseMindMarketLines,
    type MindPublishForm,
    formatStationCancelCommand,
    formatStationReleaseCommand,
    formatStationShowCommand,
    formatStationsListCommand,
    parseStationLines,
    MIND_DOCTRINE_PRESETS,
    MIND_LAUNCH_RECIPES,
    MIND_PROVING_SCENARIOS,
    formatJourneyListCommand,
    formatJourneyPlanCommand,
    formatJourneyShowCommand,
    formatMindCancelCommand,
    formatMindCheckCommand,
    formatMindClaimCommand,
    formatMindDoctrineCommand,
    formatMindFileCommand,
    formatMindForgetCommand,
    type DebtPaydownItem,
    type SupplyChainMaterialRow,
    formatMindInfoCommand,
    formatMindLaunchCommand,
    formatMindListCommand,
    formatMindLocalcopyCommand,
    formatMindNewCommand,
    formatMindProveCommand,
    formatMindPruneCommand,
    formatMindRateCommand,
    formatMindRemoveCommand,
    formatMindRenameCommand,
    formatMindSaveCommand,
    formatMindUpdateCommand,
    formatMindWithdrawCommand,
    parseJourneyAndMindWorkshopLines,
    type MindLaunchRecipe,
    type MindProvingScenario,
    formatContactInspectCommand,
    formatOrderReportCommand,
    OPERATION_TERM_FIELDS,
    formatOpActivateCommand,
    formatOpConcedeFailureCommand,
    formatOpDeclareCommand,
    formatOpJoinCommand,
    formatOpListCommand,
    formatOpShowCommand,
    formatOpTermsCommand,
    formatOpWithdrawCommand,
    parseCampaignForcesAndOpsLines,
    type OperationTermField,
    analyzeRefiningMargins,
    buildActiveContractPortfolioAdvisor,
    bayPartsNeeded,
    buildBayRefitPartsPlan,
    buildBayStripVsRepairPlan,
    buildBayTriagePlan,
    buildBidVsAskNetProceedsAdvisor,
    buildCargoDensityCubeOutOptimizer,
    buildCargoLiquidationPlan,
    buildCarrierJourneyAdvisor,
    buildClaimWorkFloorReserveAdvisor,
    buildCommoditySpreadMatrixAdvisor,
    buildCoopBuyoutForecast,
    buildCoopDormancyAndReleaseGuard,
    buildCoreDrillAndMastEnergyPlanner,
    buildCoreUpgradePlanner,
    buildCorridorPassengerDirectoryAdvisor,
    buildCrewPayrollBurnAdvisor,
    buildDebtSolvencyPlan,
    buildDrayPBayPairingPlanner,
    buildFieldRepairBalePlanner,
    buildFivePortPriceAtlas,
    buildFleetBayReadinessAdvisor,
    buildEmergencyReachPremiumAdvisor,
    buildExportFaucetDemandSinkAdvisor,
    buildFacilityUpkeepOwnershipAdvisor,
    buildFuelBunkeringAdvisor,
    buildGovernedCoreDieChainAdvisor,
    buildGroundMunitionsRefitAdvisor,
    buildGroundWeaponMountCraftAdvisor,
    buildHeavyRecoveryFleetAdvisor,
    buildHistoryPriceSignalAdvisor,
    buildHullResaleReadinessAdvisor,
    buildHullSelfSmeltAdvisor,
    buildHullVariantRefitAdvisor,
    buildIndustryQueueTracker,
    buildInterplanetaryCorridorMatrixPlanner,
    buildJobAndTradeStackPlan,
    buildLandingTwrAndThrottleOptimizer,
    buildLockerEconomicsAdvisor,
    buildLoopAutopilotSequencer,
    buildMarketDepthSlippageAdvisor,
    buildMarketMakerSpreadAdvisor,
    buildMindLicenseEconomicsAdvisor,
    buildMiningRigCyclePlanner,
    buildOuterSystemArbitragePlanner,
    buildOuterSystemBodiesAtlas,
    buildPortOrgLiquidityAtlas,
    buildRelayTrunkCoverageAtlas,
    buildShipInteriorAndStowageAtlas,
    buildSixPortCastDirectory,
    buildSlackLineCrewDirectory,
    buildSpaceCombatMountAndScreenPlanner,
    buildSpaceRcsAndMagazineAtlas,
    buildWorkshopLaborTariffSchedule,
    buildMiningYieldAdvisor,
    buildModuleCraftVsBuyAdvisor,
    buildMunitionsRestockPlan,
    buildNetWorthAllocationAdvisor,
    buildNpcHaulerCompetitionAdvisor,
    buildOptimalCargoMixPlan,
    buildOrbitalClusterMiningPlanner,
    buildOreHaulPipelinePlan,
    buildPassengerBerthEconomicsAdvisor,
    buildPersonalOrderBookAdvisor,
    buildPolityCustomsDutyAdvisor,
    buildPortServicesAndReleaseFeeAdvisor,
    buildPowerPlantWorksAdvisor,
    buildProcessMillFeedstockAdvisor,
    buildRecipeProcurementPlan,
    buildRefitCashflowSequencer,
    buildRefitPlantAndCoreBudgetAdvisor,
    buildRelayManufacturingAdvisor,
    buildRelayServiceTariffAdvisor,
    buildRigBatteryEndurancePlanner,
    buildRigLeaseVsBuildAdvisor,
    buildRoundTripCircuitPlan,
    buildSalvagePortfolioAdvisor,
    buildSensorEwRefitAdvisor,
    buildShipyardHullCommissionScheduler,
    buildSortieCrewAndSupportAdvisor,
    buildSpaceInterdictionThreatAdvisor,
    buildSpaceOrdnanceReadinessAdvisor,
    buildSpaceOrdnanceWorksEstimator,
    buildSupplyChainBottleneckAdvisor,
    buildSurfaceMiningSiteDirectoryAdvisor,
    buildSurfaceRaiderThreatAdvisor,
    buildTreasuryLiquidityAdvisor,
    buildWorkshopLaborScheduleAdvisor,
    buildTriangleTradeLoopPlan,
    buildTwoStageRelayChainPlanner,
    buildVendorOreIntakeSaturationAdvisor,
    buildVoyagePreflightChecklist,
    buildWorkshopTariffAuditor,
    buildWorkshopThroughputOptimizer,
    buildWreckRecoveryLogisticsAdvisor,
    formatMinorCreditsCompact,
    parseMiningClaimsLines,
    rankCorridorTradeOpportunities,
    rankProcurementReadyRecipes,
    parseActiveContractsLines,
    parseActiveRosterLines,
    isSoundCondition,
    parseBayLines,
    parseCoopStatementLines,
    parseCoreLines,
    parseIndustryOrderLines,
    parseInventoryLotsLines,
    parseJobBoardLines,
    parsePilotConditionLines,
    parseSailingPlanLines,
    parseSalvageDeskLines,
    bindsPlayer,
    isPageTo,
    PASSAGE_NOT_KNOWN,
    planLabel,
    resolveJobCommandWithHull,
    SIM_UNIT_CHASSIS,
    SURVEY_OFFERS,
    WORKS_RECIPES,
    YARD_RECIPES,
  } from "$lib/tacsim/economy";
  import {
    buildSimAiClassCommand,
    buildSimMindProfileCommand,
    buildSimQuickPresetCommands,
    computeSimAiFillOptions,
    resolveSimChassisDossier,
    SIM_AI_CLASS_TIERS,
    SIM_DOCTRINE_PROFILES,
    SIM_QUICK_PRESETS,
  } from "$lib/tacsim/groundCombatTactics";
  import {
    buildNpcTopics,
    classifyShipSimMedal,
    computeAskTradePreview,
    computeBestRoundTripBulletinLoops,
    computeBidProfitPreview,
    computeBulletinArbitrageOpportunities,
    computeBulletinSpreadMatrix,
    computeCargoPortfolioSummary,
    computeDockedTurnaroundPlan,
    computeMaxFitQuantity,
    evaluateExchangeHoldLiquidation,
    computeRouteSupplyTopUps,
    computeSellableCargoOffers,
    computeVendorQuickBuyPlan,
    CORRIDOR_DESTINATIONS,
    PERSONAL_SALE_CUT_PERMILLE,
    PERSONAL_SALE_LEVY_PERMILLE,
    estimateBestDestinationCargoPayout,
    estimateDestinationCargoNetPnl,
    evaluateCargoRefiningOpportunity,
    evaluateCoopBuyoutForecast,
    evaluateDestinationBackhaulBrief,
    evaluateHaulPostReadiness,
    evaluateHistoryLiveBookContext,
    evaluateOreRefiningChains,
    evaluatePersonalListingBookAudit,
    evaluatePersonalPostPricing,
    evaluatePortLockerValuation,
    evaluateSailingOrderLegPreview,
    evaluateSailingPlanPnl,
    evaluateSailingTripEconomics,
    BEFORE_WORKS_FEE,
    BULK_MATERIALS_ONLY,
    evaluateWorksRecipeMargin,
    filterAndSortInventoryItems,
    findBestOutboundArbitrageForPort,
    filterTournamentRows,
    formatBulletinAgeSummary,
    formatBulletinResaleHint,
    formatCorridorPlanCommand,
    formatMassKg,
    formatMinorCredits,
    formatOneClickAtomicBuyCommand,
    formatOneClickSellCommand,
    formatRealTransitDuration,
    formatShipSimRunReceipt,
    formatSimLeaderGap,
    formatSimSplitPaceDelta,
    formatVaultMoveCommand,
    formatVolumeL,
    getAllStowedItems,
    getBestBulletinBid,
    getBulletinQuotesForGood,
    getCommodityBadge,
    getOwnedQuantity,
    getSellableQuantity,
    personalListingFeeMinor,
    PERSONAL_LISTING_FEE_FLOOR_MINOR,
    PERSONAL_LISTING_FEE_PERMILLE,
    sellableUnits,
    isLockerUnread,
    lockerAsStowage,
    LOCKER_UNREAD,
    cargoLineUnitCostMinor,
    estimateCargoLineNetProfitMinor,
    formatCargoNetPnl,
    matchesExchangeSearchAndFilter,
    pickBestFundedVendorBid,
    pickCheapestVendorAsk,
    planPortLockerBulkMoves,
    resolveCanonicalVenuePortId,
    resolveSailingPlanTerminalPortId,
    suggestUniqueHullName,
    summarizeShipSimCareer,
    supportsKirkwoodViaOption,
    venueNamed,
    type CargoLine,
    type ExchangeQuickFilter,
    type InventoryCategory,
    type InventorySortMode,
    PORT_TRADE_FEED,
    type PortListingRow,
    type TournamentBoardScope,
  } from "$lib/tacsim/tradePlans";
  import { buildOrderAckCommand } from "$lib/tacsim/travelSeatsOrders";
  import {
    bulletinBook,
    creditLine,
    debtCards,
    type DebtCard,
    type DepthBook,
    type MyOrder,
    depthBook,
    isEveryDebt,
    listingPlaces,
    myListings,
    myOrders,
    nextCharge,
    nextExpiry,
    ofGood,
    priceHistory,
    readSection,
    simHistory,
    TRADE_DESK,
  } from "$lib/tacsim/tradeFeeds";
  import {
    contactCards,
    CONTACTS_FEED,
    cutLine,
    emptyLine,
    envelopeCards,
    EVERY_ENVELOPE,
    FINANCE_FEED,
    MORE_DEBTS,
    NETWORK_FEED,
  } from "$lib/tacsim/worldFeeds";

  let {
    app,
    onCmd: sendCmd,
    onSilentCmd,
  }: {
    app: GameApp;
    onCmd: (cmd: string) => void;
    onSilentCmd?: (cmd: string) => void;
  } = $props();

  /**
   * Sends a read. The scrollback leaves such a reply out, and its card can be in another tab, so the dialog's own log
   * shows the line and what the server answers (53a B-088).
   */
  function runQuery(cmd: string): void {
    twice.disarm();
    app.tacsim.logAsk(cmd);
    (onSilentCmd ?? sendCmd)(cmd);
  }
  /** Reads what the open tab shows. The tab shows the answer, so the log leaves it out. */
  function fillTab(cmd: string): void {
    twice.disarm();
    (onSilentCmd ?? sendCmd)(cmd);
  }

  /** Keeps the newest line of a log in view. An answer that is only read stays where the reader put it. */
  function followTail(node: HTMLElement, lines: readonly string[]) {
    const follow = (now: readonly string[]): void => {
      if (!app.tacsim.logReadsFromTop) node.scrollTop = node.scrollHeight;
      else if (now.length === 1) node.scrollTop = 0;
    };
    follow(lines);
    return { update: follow };
  }

  // Q-53-7: an act that spends or ends something asks again through this one. Unit CL.11 gives the
  // act list and brings in those that still go on one press: single sales at the Exchange,
  // bookings, bills and orders of the Works, the Yard and the bay, job posts and takes, the crew's
  // discharge, canceled passages and jobs, and the rest of the quick actions.
  const twice = secondPress(() => app);
  /** Sends a line. Whatever else waited for its second press is dropped. */
  function onCmd(cmd: string): void {
    twice.disarm();
    sendCmd(cmd);
  }
  /** Sends on the second press. The first sends `termsCmd`, if any, so the server states the price. */
  function sendTwice(cmd: string | null, names = "", termsCmd?: string): void {
    if (twice.press(cmd, names)) onCmd(cmd!);
    else if (cmd && termsCmd) sendCmd(termsCmd);
  }
  const LICENSE_BUY = "+license/buy go";
  const RIG_LEASE = "+tv/lease go";
  const CONCEDE_NAMES = "gives the match to the other side";
  const ABORT_NAMES = "calls the match off for everyone in it";
  const buyLicense = (): void => sendTwice(LICENSE_BUY, "", "+license/buy");
  const leaseRig = (): void => sendTwice(RIG_LEASE, "", "+tv/lease");
  /** Spends on the second press, with the total on the first (Q-53-7). It goes out once, and waits for the board. */
  function buy(ask: PortListingRow, qty: number): void {
    const cmd = formatOneClickAtomicBuyCommand(ask, qty);
    if (cmd === null || buyOut || !twice.press(cmd, buyNames(ask, qty))) return;
    app.tacsim.buyListingAtomic(ask, qty);
    buying.send(cmd, () => {});
  }
  const buyNames = (ask: PortListingRow, qty: number): string => totalOf([{ ask, qty }]);
  type Purchase = { readonly ask: PortListingRow; readonly qty: number };
  const totalOf = (items: readonly Purchase[]): string =>
    `pays ${formatMinorCredits(items.reduce((sum, item) => sum + item.ask.unitPriceMinor * item.qty, 0))}`;
  const buyLines = (items: readonly Purchase[]): string[] =>
    items.flatMap((item) => formatOneClickAtomicBuyCommand(item.ask, item.qty) ?? []);
  function buyAll(items: readonly Purchase[]): void {
    if (items.length === 1) return buy(items[0]!.ask, items[0]!.qty);
    const cmds = buyLines(items);
    if (buyOut || !twice.press(cmds, totalOf(items))) return;
    const words = cmds.join("\n");
    buyingRun = words;
    app.tacsim.buyListingsAtomicBatch(items, () => {
      buyingRun = null;
      buying.send(words, () => {});
    });
  }
  const buying = sentWords(() => app.portFeeds.view(PORT_TRADE_FEED, "listings"), () => []);
  /** The lines of a purchase of several that goes out one by one. */
  let buyingRun = $state<string | null>(null);
  /** Nothing more is bought while a purchase is on its way, or a run of commands that go out one by one. */
  const buyOut = $derived(buying.out || app.tacsim.batchOut);
  function openLocker(): void {
    onCmd("+locker/open");
    app.tacsim.requestPortTrade();
  }
  /** A page waits in the input line for its words. */
  function writePage(cmd: string): void {
    app.tacsim.closeModal();
    app.fillComposer(cmd);
  }
  /** A plain act takes one press. */
  function sendNow(cmd: string | null): void {
    if (cmd) onCmd(cmd);
  }
  /** An advisor's top action: `asks` is false when it is a plain act. */
  function sendPriority(cmd: string | null, asks: boolean): void {
    if (asks) sendTwice(cmd);
    else sendNow(cmd);
  }

  type TradeSubView = Exclude<TradeTab, "sailing">;

  let modalEl: HTMLDivElement | undefined = $state();
  let npcSayDraft = $state("");
  let hullNameDraft = $state("");
  let tradeSubView = $state<TradeSubView>("book");
  let historyGood = $state<string>("volatiles");
  let historyDepthVenue = $state<string>("");
  let depthOpen = $state(false);
  /** The player asked for their listings and orders, so the desk shows also when there are none. */
  let deskOpen = $state(false);
  let wantsLocker = false;
  let jobsVenueFilter = $state<string>("");
  let activeJobFilter = $state<string>("all");
  let jobIdDraft = $state<string>("");
  let surveyIdDraft = $state<string>(SURVEY_OFFERS[0]!.id);
  let haulQtyDraft = $state<number>(10);
  let haulFeeDraft = $state<number>(250);
  let haulDeclaredValueDraft = $state<string>("");
  let haulAsOrgDraft = $state<string>("");
  let haulIntoOrgDraft = $state<string>("");
  let escortModeDraft = $state<EscortPostMode>("passage");
  let escortFieldSiteDraft = $state<string>(ESCORT_FIELD_SITES[0]!.id);
  let escortHaulJobDraft = $state<string>("");
  let escortAsOrgDraft = $state<string>("");
  // Wave OE: Org Treasury, Escrow Holds, Obligations & Contracts Governance state
  let treasuryFromAcctDraft = $state<string>("");
  let treasuryToAcctDraft = $state<string>("");
  let treasuryAmountCrDraft = $state<number>(100);
  let treasuryAssetOrReasonDraft = $state<string>("");
  let treasuryContractCondDraft = $state<number | null>(null);
  // Wave OF: Fleet Asset Custody, Vaults & Hull Unit-Grants state
  let custodyObjIdDraft = $state<string>("");
  let custodyPrincipalDraft = $state<string>("");
  let custodyDetailDraft = $state<string>("");
  let custodyUpkeepAcctDraft = $state<string>("");
  let custodyStolenVisDraft = $state<AssetStolenVisibility>("public");
  let custodyVaultIdDraft = $state<string>("");
  let grantUnitIdDraft = $state<string>("");
  let grantCharIdDraft = $state<string>("");
  let grantCapDraft = $state<UnitGrantCapability>("operate_crew");
  let grantDelegableDraft = $state<boolean>(false);
  let grantReturnOnlyDraft = $state<boolean>(false);
  // Wave OI: Wreck Stranded-Lot Salvage, Endpoint Pool/Reservations & Ship-Mind Berth Sealing
  let wreckLedgerOpen = $state<boolean>(false);
  /** A desk's lines when the player hid it. The next answer makes new lines, which show the desk again. */
  let hiddenLines = $state.raw<ReadonlySet<readonly string[]>>(new Set());
  function hideLines(lines: readonly string[]): void {
    hiddenLines = new Set([...hiddenLines, lines]);
  }
  /** A release gives the later claims a lower number. So the asset is read again, and no claim has a button before that. */
  function releaseClaim(assetId: string, cmd: string | null): void {
    if (!twice.press(cmd)) return;
    hideLines(app.tacsim.fleetCustodyLines);
    onCmd(cmd!);
    runQuery(formatAssetShowCommand(assetId)!);
  }
  let wreckIdDraft = $state<string>("");
  let wreckFromEpDraft = $state<string>("");
  let wreckLotIdDraft = $state<string>("");
  let wreckToEpDraft = $state<string>("");
  let invLedgerEpDraft = $state<string>("");
  let shipMindLicDraft = $state<string>("");
  let shipMindOrgDraft = $state<string>("");
  // Wave OJ: Ship & Rig Autonomy Posture, Mind-Guided Launch, Rig Cab & Permissions, and Ship Captives
  let autonomyCaptivesOpen = $state<boolean>(false);
  let autonomyRigSlotDraft = $state<number>(1);
  let autonomyLaunchMindDraft = $state<string>("");
  let autonomyLaunchOrgDraft = $state<string>("");
  // Reading matter of the corridor
  let corridorAtlasOpen = $state<boolean>(false);
  let corridorRouteDraft = $state<string>("ceres_stickney");
  let rulesPackRefDraft = $state<string>("");
  // Wave OL: Mind License Marketplace, Renewals, Peer Resale, Charter Trading & Counter Publishing
  let mindMarketOpen = $state<boolean>(false);
  let mindMarketOrgDraft = $state<string>("");
  let mindTradeKindDraft = $state<"resale" | "charter">("resale");
  let mindTradeSubjectDraft = $state<string>("");
  let mindTradePlayerDraft = $state<string>("");
  let mindTradePriceDraft = $state<string>("");
  let mindPubFiledDraft = $state<string>("");
  let mindPubFormDraft = $state<MindPublishForm>("sealed");
  let mindPubRoyaltyDraft = $state<string>("0");
  let mindPubTransferable = $state<boolean>(true);
  let mindForkDraftName = $state<string>("");
  // Wave OM: Station Control
  let stationDeskOpen = $state<boolean>(false);
  // Wave ON: Carrier Journeys & Mind Workshop / Registry Filing / Proving / Doctrine Desk
  let journeyWorkshopOpen = $state<boolean>(false);
  let journeyCarrierDraft = $state<string>("");
  let journeyRouteDraft = $state<string>("ceres_stickney");
  let journeyLegsDraft = $state<string>("");
  let mindDraftName = $state<string>("");
  let mindSourceRefDraft = $state<string>("Standard");
  let mindTargetNameDraft = $state<string>("");
  let mindSaveNoteDraft = $state<string>("checkpoint");
  let mindRevDraft = $state<string>("");
  let mindCharterDraft = $state<string>("");
  let mindFiledIdDraft = $state<string>("");
  let mindLaunchRecipeDraft = $state<MindLaunchRecipe>("meridiani");
  let mindClaimHullsDraft = $state<string>("");
  let mindClaimTextDraft = $state<string>("");
  let mindProveOpponentDraft = $state<string>("Standard/Line");
  let mindProveGamesDraft = $state<number>(30);
  let mindProveScenarioDraft = $state<MindProvingScenario>("MUSTER");
  let mindProveSizeDraft = $state<number>(1);
  let mindProveSeedDraft = $state<string>("");
  // The bench reads `mind.bulk`, as the mind editor does. Nothing tells of a run that ends, so "Proving Runs" asks again.
  const proving = $derived(app.minds.proving);
  function readRuns(run: number | null = null, page: number | null = null): void {
    twice.disarm();
    app.minds.readProving(run, page);
  }
  /** Queues, cancels or forgets a run on the second press, and reads the runs again. */
  function sendProving(cmd: string | null): void {
    if (!twice.press(cmd)) return;
    onCmd(cmd!);
    readRuns();
  }
  // The contact ledger reads `tactics.contacts`, and its orders and reports `port.network` (doc 53 unit CL.40a).
  const CONTACT_LEDGER: readonly Shown[] = [
    [CONTACTS_FEED, [WHOLE]],
    [NETWORK_FEED, ["envelopes"], EVERY_ENVELOPE],
  ];
  let contactsDeskOpen = $state<boolean>(false);
  let contactInspectDraft = $state<string>("");
  let contactReportRecipientDraft = $state<string>("");
  // Wave OP: Declared Operations (@op/*)
  let campaignOpsOpen = $state<boolean>(false);
  let opDeclareObjectiveDraft = $state<string>("");
  let opIdDraft = $state<string>("");
  let opTermFieldDraft = $state<OperationTermField>("visibility");
  let opTermValueDraft = $state<string>("public");
  let opJoinTargetDraft = $state<string>("");
  let opWithdrawUnitDraft = $state<string>("");
  // Wave OQ: Live Refining Margins, Corridor Hazard Trade Advisor & Bay Triage Presets
  let profitAdvisorOpen = $state<boolean>(false);
  // Wave OR: Multi-Stage Ore Haul Pipeline & Shipyard/Refit BOM Procurement Readiness Calculator
  let bomRecipeIdDraft = $state<string>("tv_prospector");
  let bomBatchesDraft = $state<string>("1");
  // Wave OX: Voyage Pre-Flight Supply Readiness Checklist & Debt Solvency Paydown Planner
  let preflightDestDraft = $state<string>("stickney");
  let workOrderIdDraft = $state<string>("");
  let debtIdDraft = $state<string>("");
  let postListingOpen = $state<boolean>(false);
  let postTargetDraft = $state<string>("");
  let postPricingGoodRef = $state<string>("");
  let postPriceCrDraft = $state<number>(250);
  let postDaysDraft = $state<number>(7);
  let postPrivateToDraft = $state<string>("");
  let postAsOrgDraft = $state<string>("");
  let postMarketVenueDraft = $state<string>("");
  // Wave NX: Player Buy Bid composer, Lot Inspector & Operations drawer, and direct Locker sell source
  let postBidOpen = $state<boolean>(false);
  let bidGoodDraft = $state<string>("metals");
  let bidQtyDraft = $state<number>(10);
  let bidPriceCrDraft = $state<number>(200);
  let bidDaysDraft = $state<number>(7);
  let bidPrivateToDraft = $state<string>("");
  let bidMarketVenueDraft = $state<string>("");
  let lotInspectorOpen = $state<boolean>(false);
  let lotSplitQtyById = $state<Record<string, number>>({});
  let selectedMergeLotIds = $state<string[]>([]);
  let crystallizeVaultChoice = $state<"hold" | "locker">("hold");
  let crystallizeGoodDraft = $state<string>("metals");
  let crystallizeQtyDraft = $state<number>(5);
  let crystallizeGradeDraft = $state<number>(0);
  let exchangeSellSource = $state<"hold" | "locker">("hold");
  let legActionDraft = $state<SailingOrderLegAction>("buy");
  let legGoodDraft = $state<string>("metals");
  let legQtyModeDraft = $state<SailingOrderQtyMode>("count");
  let legQtyDraft = $state<number>(10);
  let legPriceLimitDraft = $state<string | number | null>("");
  let legShortPolicyDraft = $state<SailingOrderShortPolicy>("partial");
  let legAwaitRigSlotDraft = $state<number>(0);
  let legAwaitUntilHoursDraft = $state<string | number>("");
  let legDepartAtDraft = $state<string>("");
  let legDepartUntilDraft = $state<string>("");
  let legDepartThrottleDraft = $state<number>(1000);
  let worksCategoryFilter = $state<"all" | "refining" | "munitions" | "parts" | "modules" | "ready">("all");
  let yardCategoryFilter = $state<"all" | "light_yard" | "heavy_yard">("all");
  let worksBatchQtyDraft = $state<number>(1);
  let industryOrgDraft = $state<string>("");
  // Wave NW: Bay Workbench multi-hull target, selective jobs, part fitting & permanent Co-op drydock
  let bayTargetOverrideDraft = $state<string>("");
  let selectedBayWorkTokens = $state<string[]>([]);
  let bayFitSlotDraft = $state<string>("");
  let bayFitPartDraft = $state<string>("");
  let sailViaKirkwood = $state<boolean>(false);
  let selectedSimTourDrill = $state<string>("all");
  let selectedSimTourScope = $state<TournamentBoardScope>("all");
  let copiedSimReceipt = $state<boolean>(false);
  let selectedSimTeamOverride = $state<"red" | "blue" | null>(null);
  let selectedSimUnit = $state<string>("line_tank");
  let selectedSimUnitOverride = $state<string | null>(null);
  let selectedSimAiFillOverride = $state<number | null>(null);
  let selectedSimAiClass = $state<string | null>(null);
  let selectedSimMode = $state<"skirmish" | "hold">("skirmish");
  let simMindTargetAiFill = $state<boolean>(true);
  let selectedSimAiMindProfile = $state<string | null>(null);
  let selectedSimOwnMindProfile = $state<string | null>(null);
  let rowQtyOverrides = $state<Record<number, number>>({});
  let exchangeSearchQuery = $state<string>("");
  let exchangeQuickFilter = $state<ExchangeQuickFilter>("all");
  let exchangeShowSpreads = $state(false);
  let exchangeSpreadsFromHere = $state(false);
  let exchangeSpreadSort = $state<"spread" | "net_per_day">("spread");
  let invCategory = $state<InventoryCategory>("all");
  let invSellHereOnly = $state(false);
  let invSearchQuery = $state<string>("");
  let invSortMode = $state<InventorySortMode>("default");
  let invSubView = $state<"hold" | "locker">("hold");
  let lockerTransferQty = $state<number | "all">(1);
  let lockerSearchQuery = $state("");
  let selectedInvGood = $state<string | null>(null);
  // Wave NZ: Governed Core Shop fit target & private resale offer composer drafts.
  let coreFitTargetDraft = $state<string>("");
  let coreOfferTargetDraft = $state<string>("");
  let coreOfferBuyerDraft = $state<string>("");
  let coreOfferPriceCreditsDraft = $state<string>("");
  // Wave OA: Salvage Claims Desk, Legal Recovery & Restored Hull Dealership state.
  let salvageDeskOpen = $state<boolean>(false);
  let salvageContestGround = $state<SalvageContestGround>("");
  let salvageReportWhoDraft = $state<string>("");
  let salvageRetrieveHullDraft = $state<string>("");
  let salvageRetrievePortDraft = $state<string>("");
  let salvageRetrieveFeeDraft = $state<string>("");
  let salvageAuthTargetDraft = $state<string>("");
  let salvageAuthWhoDraft = $state<string>("");
  let salvageAuthDaysDraft = $state<string | number | null>("");
  let salvageRegistrySiteDraft = $state<string>("");
  /** A box's whole number, or null when it holds none. A number box stores a number, and null when it is empty. */
  const wholeOrNull = (draft: string | number | null): number | null => {
    const n = Number.parseInt(String(draft), 10);
    return Number.isFinite(n) && n > 0 ? n : null;
  };
  const salvageRetrieveCmd = $derived(
    formatSalvageRetrieveCommand(
      salvageRetrieveHullDraft,
      salvageRetrievePortDraft,
      wholeOrNull(salvageRetrieveFeeDraft),
      true,
    ),
  );
  // The server reads when an authorization ends, and the player gives how long it lasts (53a B-094). The first press
  // reckons the end and asks for the server's preview, and the second sends that same line with `go`.
  const salvageAuthForm = $derived(JSON.stringify([salvageAuthTargetDraft, salvageAuthWhoDraft, salvageAuthDaysDraft]));
  let salvageAuthPressed = $state<{ form: string; cmd: string; names: string } | null>(null);
  const salvageAuthReady = $derived(salvageAuthPressed?.form === salvageAuthForm ? salvageAuthPressed : null);
  let salvageAuthWaitsForClock = $state(false);
  function authorizeSalvage(): void {
    if (salvageAuthReady && twice.armed(salvageAuthReady.cmd, salvageAuthReady.names)) {
      sendTwice(salvageAuthReady.cmd, salvageAuthReady.names);
      return;
    }
    // A block's authorization ends on the IC clock, which the sky chart gives.
    salvageAuthWaitsForClock = Number(salvageAuthDaysDraft) > 0 && salvageAuthTargetDraft.includes("/");
    if (salvageAuthWaitsForClock) app.refreshChart();
    else previewSalvageAuthorize(null);
  }
  function previewSalvageAuthorize(icNow: number | null): void {
    const days = Number(salvageAuthDaysDraft);
    const nowMs = Date.now();
    const end = days > 0 ? salvageAuthorityEnd(salvageAuthTargetDraft, days, { nowMs, icNow }) : null;
    const line = (go: boolean): string => formatSalvageAuthorizeCommand(salvageAuthTargetDraft, salvageAuthWhoDraft, end, go);
    const names =
      end === null
        ? "with no end"
        : salvageAuthTargetDraft.includes("/")
          ? `for ${days} IC ${days === 1 ? "day" : "days"} from now`
          : `until ${new Date(end * 1_000).toISOString().slice(0, 16).replace("T", " ")} UTC`;
    salvageAuthPressed = { form: salvageAuthForm, cmd: line(true), names };
    sendTwice(line(true), names, line(false));
  }
  $effect(() => {
    const clock = app.tacsim.icClock;
    untrack(() => {
      if (!clock || !salvageAuthWaitsForClock) return;
      salvageAuthWaitsForClock = false;
      previewSalvageAuthorize(clock.icNow);
    });
  });
  const salvageRefuseCmd = $derived(
    formatSalvageRefuseConsentCommand(salvageAuthTargetDraft, salvageAuthWhoDraft, true),
  );

  async function copySimReceipt(receipt: string): Promise<void> {
    if (receipt) copiedSimReceipt = await copyText(receipt);
  }

  function formatTourClock(ms: number): string {
    const s = Math.max(0, Math.floor(ms / 1000));
    const m = Math.floor(s / 60);
    const rem = s % 60;
    return `${String(m).padStart(2, "0")}:${String(rem).padStart(2, "0")}`;
  }

  let lastAutoSailingPort = "";

  /** The tab that the button which opens the trade dialog asked for. */
  let wantedTradeView: TradeSubView | null = null;
  function openTrade(view: TradeSubView = "book"): void {
    if (app.tacsim.activeModal !== "trade") wantedTradeView = view;
    app.tacsim.activeModal = "trade";
    tradeSubView = view;
  }

  // What a dialog starts with. Only a change of dialog runs this: it reads the rest untracked, so that picking an
  // item or a tab does not start the dialog again (53a B-069, B-070).
  $effect(() => {
    if (app.tacsim.activeModal !== null) modalEl?.focus();
  });
  $effect(() => {
    const opened = app.tacsim.activeModal;
    untrack(() => {
      if (opened === "coop") {
        hullNameDraft = app.tacsim.coopSuggestedHull;
      } else if (opened === "npc") {
        npcSayDraft = "";
      } else if (opened === "trade") {
        tradeSubView = wantedTradeView ?? "book";
        rowQtyOverrides = {};
        exchangeSearchQuery = "";
        exchangeQuickFilter = "all";
        exchangeShowSpreads = false;
        exchangeSpreadsFromHere = false;
      } else if (opened === "inventory") {
        selectedInvGood = app.tacsim.selectedInventoryGood ?? selectedInvGood;
        invCategory = "all";
        invSearchQuery = "";
        invSortMode = "default";
        invSubView = wantsLocker ? "locker" : "hold";
        wantsLocker = false;
        lockerSearchQuery = "";
      }
      wantedTradeView = null;
    });
  });

  $effect(() => {
    if (
      app.tacsim.activeModal === "sailing" &&
      questDestPort &&
      lastAutoSailingPort !== questDestPort.portId
    ) {
      lastAutoSailingPort = questDestPort.portId;
      app.tacsim.selectedDestination = questDestPort.portId;
    }
    if (app.tacsim.activeModal !== "sailing") {
      lastAutoSailingPort = "";
    }
    if (app.tacsim.activeModal !== "sim") {
      copiedSimReceipt = false;
      selectedSimTeamOverride = null;
      selectedSimUnitOverride = null;
      selectedSimAiFillOverride = null;
    }
  });

  function onWindowKeyDown(ev: KeyboardEvent): void {
    if (app.tacsim.activeModal !== null && ev.key === "Escape") {
      ev.preventDefault();
      ev.stopPropagation();
      app.tacsim.closeModal();
    }
  }

  // What the open tab shows of the feeds (doc 53 unit CL.31). Each line asks when it begins to be on the screen, and
  // the store asks again when the server says that a section has changed.
  const atMarket = $derived(
    ["trade", "sailing", "inventory", "coop", "npc"].includes(app.tacsim.activeModal ?? ""),
  );
  const onBook = $derived(app.tacsim.activeModal === "trade" && tradeSubView === "book");
  const onHistory = $derived(app.tacsim.activeModal === "trade" && tradeSubView === "history");
  const onAdvisor = $derived(app.tacsim.activeModal === "trade" && tradeSubView === "industry" && profitAdvisorOpen);
  const showsHistory = $derived(onHistory || onAdvisor);
  const showsDepth = $derived((onHistory && depthOpen && historyDepthVenue === "") || onAdvisor);
  const showsMine = $derived(onBook || onAdvisor);
  const board = $derived(app.tacsim.tradePage ?? null);
  $effect(() => (atMarket ? app.portFeeds.show(PORT_TRADE_FEED, TRADE_DESK) : undefined));
  $effect(() => (atMarket && board !== null ? app.portFeeds.show(PORT_TRADE_FEED, ["listings"], { after: board }) : undefined));
  $effect(() => (app.tacsim.activeModal === "sim" ? app.portFeeds.show(PORT_TRADE_FEED, ["simulator", "simulator_history"]) : undefined));
  $effect(() => (app.tacsim.activeModal === "coop" ? app.portFeeds.show(FINANCE_FEED, ["credit"]) : undefined));
  $effect(() => (showsMine ? app.portFeeds.show(FINANCE_FEED, ["my_listings", "my_orders"]) : undefined));
  $effect(() => (showsHistory ? app.portFeeds.show(FINANCE_FEED, ["obligations"]) : undefined));
  $effect(() => (showsHistory ? app.portFeeds.show(FINANCE_FEED, ["market_history"], ofGood(historyGood)) : undefined));
  $effect(() => (showsDepth ? app.portFeeds.show(FINANCE_FEED, ["order_depth"], ofGood(historyGood)) : undefined));

  const historyView = $derived(app.portFeeds.view(FINANCE_FEED, "market_history", ofGood(historyGood)));
  const history = $derived(readSection(historyView, (section, frame) => priceHistory(section, frame, historyGood)));
  const depthView = $derived(app.portFeeds.view(FINANCE_FEED, "order_depth", ofGood(historyGood)));
  const depthHere = $derived(readSection(depthView, (section, frame) => depthBook(section, frame, historyGood)));
  /** Why the last try to read the exchange failed, or null. */
  const tradeTrouble = $derived.by((): SectionView | null => {
    if (!atMarket) return null;
    const views = TRADE_DESK.map((section) => app.portFeeds.view(PORT_TRADE_FEED, section));
    if (board !== null) views.push(app.portFeeds.view(PORT_TRADE_FEED, "listings", { after: board }));
    return (
      views.find((view) => view.state === "no_answer" || view.state === "refused") ??
      views.find((view) => view.state === "data" && view.trouble !== null) ??
      null
    );
  });
  /** What the gauges say while there is no hold to show: it was not read, or there is none, and that is not zero. */
  const noHold = $derived.by((): string | null => {
    const { trade: now, ambient } = app.tacsim;
    if (now.hasAuthoritativeStowage !== false || ambient?.stowage || ambient?.ownStowage) return null;
    return app.portFeeds.view(PORT_TRADE_FEED, "ship").state === "not_here" ? "no ship" : "unknown";
  });
  /** Whether the board was read. An empty one is no answer until then. */
  const boardRead = $derived(app.portFeeds.view(PORT_TRADE_FEED, "listings").state === "data");
  /** Asks again for these, whatever the good. */
  const askFinance = (...sections: string[]): void => app.portFeeds.refresh(FINANCE_FEED, sections);
  /** Asks for this once after `secs`, for a time on the screen that passes then. */
  function askAfter(secs: number | null, ...sections: string[]): (() => void) | undefined {
    if (secs === null || secs > 86_400) return undefined;
    const timer = setTimeout(() => askFinance(...sections), secs * 1_000);
    return () => clearTimeout(timer);
  }
  function showHistory(good: string): void {
    historyGood = good;
    openTrade("history");
  }
  function showDepth(good: string, venue = ""): void {
    historyDepthVenue = venue;
    depthOpen = true;
    showHistory(good);
  }
  function showMine(): void {
    deskOpen = true;
    openTrade();
  }
  /** The next step for a material that a build is short of. */
  function getMaterial(mat: SupplyChainMaterialRow): void {
    if (mat.actionOpens === "depth") showDepth(mat.goodSlug);
    else if (mat.actionOpens === "locker") showLocker();
    else sendNow(mat.actionCommand);
  }
  /** Opens the locker in the window of the hold. */
  function showLocker(): void {
    openItemInInventory("");
    wantsLocker = true;
  }
  // Review B-84: Canonical commercial port venues (`crates/tacsim/content/lane/ceres_phobos.json`).
  const DEPTH_VENUES: readonly { id: string; label: string }[] = [
    { id: "", label: "Here" },
    { id: "ceres", label: "Ceres" },
    { id: "stickney", label: "Stickney" },
    { id: "luna", label: "Aitken (Luna)" },
    { id: "deimos", label: "Voltaire (Deimos)" },
    { id: "isidis", label: "Isidis" },
    { id: "titan", label: "Ligeia (Titan)" },
  ];
  const priceChartGeo = $derived(buildPriceChartGeometry(history));
  // An average is weighed against the prices here only when it is of this port.
  const historyIsOfHere = $derived(history !== null && history.venueId === app.tacsim.trade.venueId);
  const historyTitle = $derived(
    (history?.goodLabel ?? historyGood) +
      (history === null || historyIsOfHere ? "" : ` at ${venueNamed(history.venueId)?.label ?? history.venueId}`),
  );
  const historyLiveCtx = $derived(
    evaluateHistoryLiveBookContext(
      historyGood,
      historyIsOfHere ? history!.askAvgMajor : null,
      historyIsOfHere ? history!.bidAvgMajor : null,
      app.tacsim.trade,
      app.tacsim.trade.stowage,
    ),
  );
  function jumpFromHistoryToExchange(goodSlug: string, preferInHold: boolean): void {
    tradeSubView = "book";
    exchangeShowSpreads = false;
    exchangeQuickFilter = preferInHold ? "in_hold" : "all";
    exchangeSearchQuery = goodSlug;
  }
  let jobsTakeableOnly = $state(false);
  const hasKnownTradeBalance = $derived(
    Boolean(
      app.tacsim.trade.hasCreditBalance ||
        app.tacsim.trade.creditsMinor > 0 ||
        (app.tacsim.trade.creditsText &&
          app.tacsim.trade.creditsText !== "unknown" &&
          app.tacsim.trade.creditsText !== "— cr" &&
          app.tacsim.trade.creditsText !== "-- cr"),
    ),
  );
  const parsedJobCards = $derived(parseJobBoardLines(app.tacsim.jobBoardLines ?? []));
  const rankedJobBoard = $derived.by(() => {
    const tr = app.tacsim.trade;
    const st = tr.stowage;
    // Review B-174: Never invent a phantom 100t free hold when `ship: null` or stowage is unhydrated.
    const hasHoldCap =
      tr.hasAuthoritativeStowage !== false &&
      Boolean(st && typeof st.cargoMaxKg === "number" && st.cargoMaxKg > 0);
    const freeHoldKg = hasHoldCap ? Math.max(0, (st?.cargoMaxKg ?? 0) - (st?.cargoKg ?? 0)) : 0;
    const freeHoldL =
      hasHoldCap && typeof st?.cargoMaxL === "number" && st.cargoMaxL > 0
        ? Math.max(0, st.cargoMaxL - (st.cargoL ?? 0))
        : null;
    const freeTankKg =
      hasHoldCap && typeof st?.propellantMaxKg === "number" && st.propellantMaxKg > 0
        ? Math.max(0, st.propellantMaxKg - (st.propellantKg ?? 0))
        : null;
    const freeStoresDays =
      hasHoldCap && typeof st?.provisionsMaxCrewDays === "number" && st.provisionsMaxCrewDays > 0
        ? Math.max(0, st.provisionsMaxCrewDays - (st.provisionsCrewDays ?? 0))
        : null;
    const freeHoldT = hasHoldCap ? Math.floor(freeHoldKg / 1000) : 0;
    const bestCargo =
      hasHoldCap && st ? estimateBestDestinationCargoPayout(st, tr.marketBulletins) : null;
    return evaluateAndRankJobBoardCards({
      cards: parsedJobCards,
      selectedDestPort: app.tacsim.selectedDestination,
      bestCargoDestPort: bestCargo?.portId ?? null,
      freeHoldTonnes: freeHoldT,
      freeHoldKg,
      freeHoldL,
      freeTankKg,
      freeStoresDays,
      hasHoldCapacity: hasHoldCap,
      hullClass: tr.hullClass ?? null,
      hullUnit: tr.hullUnit ?? null,
      activeHullRef: app.tacsim.activeHullRef ?? tr.hullId ?? "",
      availCreditsMinor: tr.creditsMinor,
      hasKnownBalance: hasKnownTradeBalance,
      goodsById: app.tacsim.goodsById,
    });
  });
  const visibleJobBoardCards = $derived(
    jobsTakeableOnly ? rankedJobBoard.cards.filter((c) => c.economics.isTakeable) : rankedJobBoard.cards,
  );
  const parsedIndustryBoard = $derived(parseIndustryOrderLines(app.tacsim.industryOrderLines ?? []));
  const creditView = $derived(app.portFeeds.view(FINANCE_FEED, "credit"));
  const debtsView = $derived(app.portFeeds.view(FINANCE_FEED, "obligations"));
  const debts = $derived(readSection(debtsView, debtCards));
  const paying = sentWords(() => debtsView, () => []);
  const debtNames = (debt: Pick<DebtCard, "amountText"> | null): string =>
    debt ? `pays ${debt.amountText}` : "pays the whole debt";
  /** Pays on the second press. It goes out once, and waits for the list. */
  function payDebt(cmd: string, debt: Pick<DebtCard, "amountText"> | null): void {
    if (paying.out || !twice.press(cmd, debtNames(debt))) return;
    onCmd(cmd);
    askFinance("obligations");
    paying.send(cmd, () => {});
  }
  /** The debt whose number is in the box, or null when it is none of the reader's. */
  const debtInBox = $derived(debts?.find((debt) => debt.id === debtIdDraft.trim()) ?? null);
  const parsedCoopStatement = $derived(parseCoopStatementLines(app.tacsim.coopStatementLines ?? []));
  const parsedActiveRoster = $derived(parseActiveRosterLines(app.tacsim.activeRosterLines ?? []));
  const parsedActiveContracts = $derived(parseActiveContractsLines(app.tacsim.activeContractLines ?? []));
  const listingsView = $derived(app.portFeeds.view(FINANCE_FEED, "my_listings"));
  const ordersView = $derived(app.portFeeds.view(FINANCE_FEED, "my_orders"));
  const ownListings = $derived(readSection(listingsView, myListings));
  const ownOrders = $derived(readSection(ordersView, myOrders));
  const showsDesk = $derived(
    deskOpen ||
      (ownListings ?? []).length > 0 ||
      (ownOrders ?? []).some((order) => !order.isSettled) ||
      [listingsView, ordersView].some((view) => view.state === "no_answer" || view.state === "refused"),
  );
  // An offer that runs out while it is on the screen is asked for again, once.
  $effect(() => {
    if (!showsMine || listingsView.state !== "data" || ordersView.state !== "data") return;
    // The newer of the two answers has the clock of now.
    const [one, other] = [listingsView.frame, ordersView.frame];
    const left = nextExpiry(
      [...(ownListings ?? []), ...(ownOrders ?? [])],
      Number(one["now_utc"]) > Number(other["now_utc"]) ? one : other,
    );
    return askAfter(left === null ? null : left + 1, "my_listings", "my_orders");
  });
  // Nothing tells that a charge was taken or missed once more, so its due date asks again.
  $effect(() => {
    if (!showsHistory || debtsView.state !== "data") return;
    return askAfter(nextCharge(debtsView.data, debtsView.frame), "obligations");
  });
  const personalListingAudits = $derived.by(() => {
    const out = new Map<string, ReturnType<typeof evaluatePersonalListingBookAudit>>();
    for (const item of ownListings ?? []) {
      out.set(item.listingId, evaluatePersonalListingBookAudit(item, app.tacsim.trade));
    }
    return out;
  });
  const stalePersonalListings = $derived(
    (ownListings ?? []).filter(
      (item) => !item.withdraw.disabled && Boolean(personalListingAudits.get(item.listingId)?.isStale),
    ),
  );
  function clearBatches(): void {
    app.tacsim.logStoppedBatch("The window closed.", app.tacsim.batchDispatcher.clear());
  }
  // Review B-172: a paced batch ends when the dialog closes and when this component goes. It lives
  // through a change of dialog: a run queued at the Exchange shows the sailing desk while it files.
  $effect(() => {
    if (app.tacsim.activeModal === null) clearBatches();
  });
  $effect(() => clearBatches);
  function dispatchPacedBatch(commands: readonly string[], onComplete?: () => void): void {
    const clean = commands.map((c) => c.trim()).filter((c) => c.length > 0);
    if (clean.length === 0) return;
    if (clean.length === 1) {
      onCmd(clean[0]!);
      onComplete?.();
      return;
    }
    app.tacsim.batchDispatcher.enqueue(clean, sendCmd, onComplete, (reason, dropped) => {
      app.tacsim.logStoppedBatch(reason, dropped);
      onComplete?.();
    });
  }
  const FORFEITS_ORDER = "ends the order and forfeits its booking fee and finished work";
  const FORFEITS_LISTING_FEE = "ends the listing and forfeits its fee";
  const withdrawing = sentWords(() => listingsView, () => []);
  /** Sends a command about my listings on the second press. It goes out once, and waits for the listings. */
  function sendListing(sent: typeof withdrawing, cmd: string | null, names: string): void {
    if (cmd === null || sent.out || !twice.press(cmd, names)) return;
    onCmd(cmd);
    app.tacsim.requestPortTrade();
    sent.send(cmd, () => {});
  }
  const handleWithdrawSingleListing = (cmd: string): void => sendListing(withdrawing, cmd, FORFEITS_LISTING_FEE);
  const withdrawAllStaleCmds = $derived(stalePersonalListings.map((item) => item.withdrawCommand));
  function handleWithdrawAllStaleListings(): void {
    if (stalePersonalListings.length < 2) return;
    if (!twice.press(withdrawAllStaleCmds, FORFEITS_LISTING_FEE)) return;
    // Review B-86: Pace multi-command withdrawals one per server receipt (server holds 1 pending action per actor).
    dispatchPacedBatch(withdrawAllStaleCmds, () => app.tacsim.requestPortTrade());
  }
  const openQuotesAudit = $derived.by(() => {
    // A price that the server did not tell cannot be taken up.
    const openQuotes = (ownOrders ?? []).filter((q) => q.isOpen && q.totalMinor !== null);
    let totalMinor = 0;
    for (const q of openQuotes) totalMinor += q.totalMinor!;
    // Review B-140: 0 credits is broke (unaffordable), NOT unknown.
    const availCreditsMinor = app.tacsim.trade.hasCreditBalance === false ? null : app.tacsim.trade.creditsMinor;
    const allAffordable = availCreditsMinor === null || totalMinor <= availCreditsMinor;
    const shortMinor =
      availCreditsMinor !== null && totalMinor > availCreditsMinor ? totalMinor - availCreditsMinor : 0;
    return {
      openQuotes,
      count: openQuotes.length,
      totalMinor,
      availCreditsMinor,
      allAffordable,
      shortMinor,
    };
  });
  const acceptAllQuotesCmds = $derived(openQuotesAudit.openQuotes.map((q) => q.acceptCommand));
  const acceptAllQuotesNames = $derived(
    `${openQuotesAudit.count} quotes for ${formatMinorCredits(openQuotesAudit.totalMinor)}`,
  );
  function handleAcceptAllOpenQuotes(): void {
    if (openQuotesAudit.count < 2 || !openQuotesAudit.allAffordable) return;
    if (!twice.press(acceptAllQuotesCmds, acceptAllQuotesNames)) return;
    dispatchPacedBatch(
      acceptAllQuotesCmds,
      () => app.tacsim.requestPortTrade(),
    );
  }
  const accepting = sentWords(() => ordersView, () => []);
  /** Takes up a price on the second press. The order stays on the desk until its goods are in. */
  function acceptOrder(order: MyOrder): void {
    if (accepting.out || !twice.press(order.acceptCommand, orderNames(order))) return;
    onCmd(order.acceptCommand);
    app.tacsim.requestPortTrade();
    accepting.send(order.acceptCommand, () => {});
  }
  const orderNames = (order: MyOrder): string => `pays ${formatMinorCredits(order.totalMinor ?? 0)} for ${order.summary}`;
  const parsedBayReport = $derived(parseBayLines(app.tacsim.bayReportLines ?? []));
  const parsedCoreDesk = $derived(parseCoreLines(app.tacsim.coreDeskLines ?? []));
  const parsedSalvageDesk = $derived(parseSalvageDeskLines(app.tacsim.salvageDeskLines ?? []));
  const holdTracedPartSlugs = $derived.by(() => {
    const out: string[] = [];
    const seen = new Set<string>();
    for (const line of app.tacsim.trade.stowage?.cargoLines ?? []) {
      if (!line || line.qty <= 0) continue;
      const g = (line.good ?? "").trim().replace(/^tacsim:/i, "");
      if (!g.toLowerCase().includes("part.")) continue;
      if (!seen.has(g.toLowerCase())) {
        seen.add(g.toLowerCase());
        out.push(g);
      }
    }
    return out;
  });
  const coopDrydockReadiness = $derived(
    evaluateCoopDrydockReadiness({
      hullClass: app.tacsim.trade.hullClass,
      hullUnit: app.tacsim.trade.hullUnit,
      hullDocked: Boolean(app.tacsim.trade.hullDocked || app.tacsim.ambient?.docked),
      voyageUnderWay: Boolean(app.tacsim.trade.voyage?.status === "under_way"),
      hold: evaluateRefitHoldReadiness(app.tacsim.trade.stowage),
      bayReport: parsedBayReport.hasReport ? parsedBayReport : null,
    }),
  );
  function toggleBayWorkToken(token: string): void {
    const clean = token.trim();
    if (!clean) return;
    if (selectedBayWorkTokens.includes(clean)) {
      selectedBayWorkTokens = selectedBayWorkTokens.filter((t) => t !== clean);
    } else {
      selectedBayWorkTokens = [...selectedBayWorkTokens, clean];
    }
  }
  const oreRefiningChains = $derived(
    evaluateOreRefiningChains(app.tacsim.trade, app.tacsim.trade.stowage),
  );
  const isAtStickneyYard = $derived(
    (app.tacsim.trade.venueId ?? "").trim().toLowerCase() === "stickney",
  );
  const normalizedWorksBatchQty = $derived(
    Math.max(1, Math.min(99, Math.trunc(Number(worksBatchQtyDraft) || 1))),
  );
  const trimmedIndustryOrg = $derived(industryOrgDraft.trim());
  const filteredWorksRecipes = $derived.by(() => {
    if (worksCategoryFilter === "all") return WORKS_RECIPES;
    if (worksCategoryFilter === "ready") {
      return WORKS_RECIPES.filter((r) => {
        const m = evaluateWorksRecipeMargin(r, app.tacsim.trade, app.tacsim.trade.stowage);
        return Boolean(m?.inputsReadyInHold);
      });
    }
    return WORKS_RECIPES.filter((r) => r.category === worksCategoryFilter);
  });
  const filteredYardRecipes = $derived.by(() => {
    if (yardCategoryFilter === "all") return YARD_RECIPES;
    return YARD_RECIPES.filter((y) => y.category === yardCategoryFilter);
  });
  function holdQtyForSlug(slug: string): number {
    const want = slug.trim().toLowerCase().replace(/^tacsim:/, "");
    let total = 0;
    for (const line of app.tacsim.trade.stowage?.cargoLines ?? []) {
      const g = (line.good ?? "").trim().toLowerCase().replace(/^tacsim:/, "");
      if (g === want) total += Math.max(0, line.qty);
    }
    return total;
  }
  const parsedAccountStanding = $derived(parseAccountStandingLines(app.tacsim.accountStandingLines ?? []));
  const parsedTreasuryDesk = $derived(parseTreasuryGovernanceLines(app.tacsim.treasuryDeskLines ?? []));
  const treasuryPayPreviewCmd = $derived(
    formatEconPayCommand(
      treasuryFromAcctDraft,
      treasuryToAcctDraft,
      treasuryAmountCrDraft,
      /^\s*#?\d+\s*$/.test(treasuryAssetOrReasonDraft) ? treasuryAssetOrReasonDraft : null,
    ),
  );
  const treasuryHoldPreviewCmd = $derived(
    formatHoldPlaceCommand(
      treasuryFromAcctDraft,
      treasuryAmountCrDraft,
      null,
      null,
      /^\s*#?\d+\s*$/.test(treasuryAssetOrReasonDraft) ? null : treasuryAssetOrReasonDraft,
    ),
  );
  const parsedFleetCustody = $derived(parseFleetCustodyLines(app.tacsim.fleetCustodyLines ?? []));
  const custodyTransferPreviewCmd = $derived(
    formatAssetTransferCommand(custodyObjIdDraft, custodyPrincipalDraft),
  );
  const custodyAssignPreviewCmd = $derived(
    formatAssetAssignCommand(custodyObjIdDraft, custodyPrincipalDraft, custodyDetailDraft),
  );
  const custodyUpkeepPreviewCmd = $derived(
    formatAssetMaintenanceCommand(custodyObjIdDraft, custodyUpkeepAcctDraft || "none"),
  );
  const custodyStolenPreviewCmd = $derived(
    formatAssetStolenCommand(custodyObjIdDraft, custodyStolenVisDraft, custodyDetailDraft),
  );
  const custodyWriteoffPreviewCmd = $derived(
    formatAssetWriteoffCommand(custodyObjIdDraft, custodyDetailDraft),
  );
  const custodyDepositPreviewCmd = $derived(
    formatVaultDepositCommand(custodyObjIdDraft, custodyVaultIdDraft),
  );
  const unitGrantCheckPreviewCmd = $derived(
    formatUnitGrantCheckCommand(grantUnitIdDraft, grantCapDraft, grantDelegableDraft),
  );
  const unitGrantIssuePreviewCmd = $derived(
    formatUnitGrantIssueCommand(grantUnitIdDraft, grantCharIdDraft, grantCapDraft, {
      delegate: grantDelegableDraft,
      returnOnly: grantReturnOnlyDraft,
    }),
  );
  const parsedWreckAndLedger = $derived(
    parseWreckAndLedgerLines(app.tacsim.wreckAndLedgerLines ?? []),
  );
  const effectiveInvLedgerEndpoint = $derived(
    invLedgerEpDraft.trim() ||
      (app.tacsim.trade.locker?.open && app.tacsim.trade.locker.vaultId
        ? String(app.tacsim.trade.locker.vaultId)
        : "") ||
      (parsedFleetCustody.vaults[0]?.id ? String(parsedFleetCustody.vaults[0].id) : ""),
  );
  const effectiveWreckDestEndpoint = $derived(
    wreckToEpDraft.trim() || effectiveInvLedgerEndpoint,
  );
  const wreckRecoverPreviewCmd = $derived(
    formatInvSalvageRecoverCommand(
      wreckIdDraft,
      wreckFromEpDraft,
      wreckLotIdDraft,
      effectiveWreckDestEndpoint,
    ),
  );
  const shipMindSealPreviewCmd = $derived(
    formatShipMindSealCommand(shipMindLicDraft, shipMindOrgDraft, true),
  );
  const parsedAutonomyDesk = $derived(
    parseAutonomyAndCaptivesLines(app.tacsim.autonomyAndCaptivesLines ?? []),
  );
  const autonomyLaunchPreviewCmd = $derived(
    formatTvLaunchMindCommand(autonomyRigSlotDraft, autonomyLaunchMindDraft, autonomyLaunchOrgDraft, false),
  );
  const autonomyLaunchCommitCmd = $derived(
    formatTvLaunchMindCommand(autonomyRigSlotDraft, autonomyLaunchMindDraft, autonomyLaunchOrgDraft, true),
  );
  /** A long pack comes in pages, and the reply names the entry that the next one starts from. */
  const rulesPackCmd = $derived.by(() => {
    const [ref = "", from] = rulesPackRefDraft.trim().split(/\s+/, 2);
    return formatRulesPackShowCommand(ref, from);
  });
  const parsedMindMarket = $derived(parseMindMarketLines(app.tacsim.mindMarketLines ?? []));
  const mindTradeOfferPreviewCmd = $derived(
    mindTradeKindDraft === "resale"
      ? formatMindsResellOfferCommand(mindTradeSubjectDraft, mindTradePlayerDraft, mindTradePriceDraft)
      : formatMindsCharterOfferCommand(mindTradeSubjectDraft, mindTradePlayerDraft, mindTradePriceDraft),
  );
  const mindTradeAcceptCheckCmd = $derived(
    mindTradeKindDraft === "resale"
      ? formatMindsResellAcceptCommand(mindTradeSubjectDraft)
      : formatMindsCharterAcceptCommand(mindTradeSubjectDraft),
  );
  const mindPublishPreviewCmd = $derived(
    formatMindPublishCommand(
      mindPubFiledDraft,
      mindPubFormDraft,
      mindPubFormDraft === "sealed" ? 0 : Number.parseInt(mindPubRoyaltyDraft || "0", 10),
      mindPubTransferable,
    ),
  );
  const parsedStations = $derived(parseStationLines(app.tacsim.stationLines ?? []));
  const parsedJourneyWorkshop = $derived(
    parseJourneyAndMindWorkshopLines(app.tacsim.journeyWorkshopLines ?? []),
  );
  const effectiveJourneyCarrier = $derived(
    journeyCarrierDraft.trim() ||
      parsedJourneyWorkshop.journeyDetail?.carrier ||
      parsedJourneyWorkshop.journeys[0]?.carrier ||
      app.tacsim.ambient?.ownHullName ||
      app.tacsim.trade.hullName ||
      "",
  );
  const effectiveMindDraft = $derived(
    mindDraftName.trim() ||
      parsedJourneyWorkshop.draftInfo?.name ||
      parsedJourneyWorkshop.draftNames[0] ||
      "",
  );
  /** The saved revision that the server named for the chosen draft, or "" when it is not read yet. */
  const readMindRev = $derived(
    parsedJourneyWorkshop.draftInfo?.name === effectiveMindDraft &&
      parsedJourneyWorkshop.draftInfo.revision !== "unsaved"
      ? parsedJourneyWorkshop.draftInfo.revision
      : "",
  );
  const effectiveMindRev = $derived(mindRevDraft.trim() || readMindRev);
  const mindRevTitle = $derived(
    effectiveMindRev ? undefined : "Read the draft's info, or give its saved revision",
  );
  const contactLedger = $derived(app.portFeeds.view(CONTACTS_FEED, WHOLE));
  const effectiveContactId = $derived(
    contactInspectDraft.trim() ||
      (contactLedger.state === "data" ? contactCards(contactLedger.data)[0]?.id : "") ||
      "",
  );
  const askEnvelopes = (): void => app.portFeeds.refresh(NETWORK_FEED, ["envelopes"]);
  /** Sends a report, or an answer to an order, and asks for the envelopes again. */
  function sendEnvelope(cmd: string | null): void {
    sendNow(cmd);
    askEnvelopes();
  }
  const parsedCampaignOps = $derived(
    parseCampaignForcesAndOpsLines(app.tacsim.campaignForcesOpsLines ?? []),
  );
  const effectiveOpId = $derived(
    opIdDraft.trim() ||
      parsedCampaignOps.latestDeclaredOpId ||
      parsedCampaignOps.operations[0]?.id ||
      "",
  );
  const liveRefiningMargins = $derived(analyzeRefiningMargins(app.tacsim.trade));
  const liveCorridorTradeOpps = $derived(
    rankCorridorTradeOpportunities(app.tacsim.trade, 6, app.tacsim.goodsById),
  );
  const leavesOut = (order: { leftOut: string }): string => (order.leftOut ? ` · leaves out ${order.leftOut}` : "");
  /** Until a balance is read, the triage says nothing of what the player can pay (53a B-271). */
  const bayBalanceKnown = $derived(app.tacsim.trade.hasCreditBalance !== false);
  const liveBayTriagePlan = $derived(
    buildBayTriagePlan(
      parsedBayReport,
      app.tacsim.trade.creditsMinor ?? 0,
      selectedBayWorkTokens,
      app.tacsim.trade.hullId || "ship",
    ),
  );
  const liveOreHaulPipelines = $derived(buildOreHaulPipelinePlan(app.tacsim.trade));
  const liveTopProcurementPlans = $derived(rankProcurementReadyRecipes(app.tacsim.trade, "all", 5));
  const liveBomProcurementPlan = $derived(
    buildRecipeProcurementPlan(
      app.tacsim.trade,
      bomRecipeIdDraft,
      Math.max(1, Math.min(99, Number.parseInt(bomBatchesDraft, 10) || 1)),
    ),
  );
  const liveRoundTripCircuits = $derived(
    featureSwitches.tradeLoops
      ? buildRoundTripCircuitPlan(
          app.tacsim.trade,
          parsedCoopStatement,
          5,
        )
      : [],
  );
  const liveCoopBuyoutForecast = $derived(
    buildCoopBuyoutForecast(parsedCoopStatement, app.tacsim.trade),
  );
  const liveBayRefitParts = $derived(
    buildBayRefitPartsPlan(
      app.tacsim.trade,
      parsedBayReport,
      app.tacsim.trade.hullId || "ship",
      8,
    ),
  );
  const bayPartsUnnamed = $derived(bayPartsNeeded(parsedBayReport, app.tacsim.trade).unnamed);
  const liveBayStripVsRepair = $derived(
    buildBayStripVsRepairPlan(
      parsedBayReport,
      app.tacsim.trade,
      app.tacsim.trade.hullId || "ship",
    ),
  );
  const parsedMiningClaims = $derived(
    parseMiningClaimsLines(app.tacsim.miningClaimLines ?? []),
  );
  const liveMiningYieldAdvisor = $derived(
    buildMiningYieldAdvisor(app.tacsim.trade, parsedMiningClaims),
  );
  const liveMunitionsRestock = $derived(
    buildMunitionsRestockPlan(
      app.tacsim.trade,
      parsedBayReport,
      app.tacsim.trade.hullId || "ship",
    ),
  );
  const liveCargoLiquidation = $derived(buildCargoLiquidationPlan(app.tacsim.trade));
  const liveLockerEconomics = $derived(
    buildLockerEconomicsAdvisor(app.tacsim.trade, liveCargoLiquidation),
  );
  const liveIndustryQueueTracker = $derived(
    buildIndustryQueueTracker(parsedIndustryBoard.orders, app.tacsim.trade),
  );
  const liveMarketMakerSpreads = $derived(
    buildMarketMakerSpreadAdvisor(app.tacsim.trade, 6),
  );
  const liveVoyagePreflight = $derived(
    buildVoyagePreflightChecklist(
      app.tacsim.trade,
      preflightDestDraft || liveRoundTripCircuits[0]?.destPortId || "stickney",
      parsedBayReport,
      app.tacsim.trade.hullId || "ship",
    ),
  );
  const liveDebtSolvency = $derived(
    buildDebtSolvencyPlan(
      debts,
      app.tacsim.trade,
    ),
  );
  const liveJobAndTradeStack = $derived(
    buildJobAndTradeStackPlan(
      parsedJobCards,
      app.tacsim.trade,
      preflightDestDraft || liveRoundTripCircuits[0]?.destPortId || "stickney",
      app.tacsim.goodsById,
    ),
  );
  const liveOptimalCargoMix = $derived(
    buildOptimalCargoMixPlan(
      app.tacsim.trade,
      preflightDestDraft || liveRoundTripCircuits[0]?.destPortId || "stickney",
    ),
  );
  const liveSalvageAdvisor = $derived(
    buildSalvagePortfolioAdvisor(parsedSalvageDesk, app.tacsim.trade),
  );
  const liveTriangleTradeLoops = $derived(
    featureSwitches.tradeLoops
      ? buildTriangleTradeLoopPlan(
          app.tacsim.trade,
          parsedCoopStatement,
          4,
        )
      : [],
  );
  const liveHistoryPriceSignal = $derived(
    buildHistoryPriceSignalAdvisor(
      history,
      app.tacsim.trade,
    ),
  );
  const liveCrewPayrollBurn = $derived(
    buildCrewPayrollBurnAdvisor(parsedActiveRoster, app.tacsim.trade),
  );
  const liveCoreUpgradePlanner = $derived(
    buildCoreUpgradePlanner(parsedCoreDesk, app.tacsim.trade, app.tacsim.trade.hullId || "ship"),
  );
  const liveMiningRigCycles = $derived(
    buildMiningRigCyclePlanner(app.tacsim.trade, parsedAutonomyDesk),
  );
  const liveFleetBayReadiness = $derived(
    buildFleetBayReadinessAdvisor(
      parsedFleetCustody,
      parsedBayReport,
      parsedWreckAndLedger,
      app.tacsim.trade.hullId || "ship",
    ),
  );
  const livePersonalOrderBook = $derived(
    buildPersonalOrderBookAdvisor(ownListings, ownOrders, app.tacsim.trade),
  );
  const liveFieldRepairBale = $derived(
    buildFieldRepairBalePlanner(parsedBayReport, app.tacsim.trade, app.tacsim.trade.hullId || "ship"),
  );
  const liveMindLicenseAdvisor = $derived(
    buildMindLicenseEconomicsAdvisor(parsedMindMarket, app.tacsim.trade, parsedWreckAndLedger),
  );
  const liveContractPortfolioAdvisor = $derived(
    buildActiveContractPortfolioAdvisor(parsedActiveContracts),
  );
  const liveTreasuryLiquidity = $derived(
    buildTreasuryLiquidityAdvisor(parsedTreasuryDesk),
  );
  const liveWreckRecovery = $derived(
    buildWreckRecoveryLogisticsAdvisor(parsedWreckAndLedger, parsedFleetCustody, app.tacsim.trade),
  );
  const liveHullVariantRefit = $derived(
    buildHullVariantRefitAdvisor(
      coopDrydockReadiness,
      liveMiningYieldAdvisor,
      app.tacsim.trade.hullId || "ship",
    ),
  );
  const liveCarrierJourneyAdvisor = $derived(
    buildCarrierJourneyAdvisor(parsedJourneyWorkshop),
  );
  const liveCommoditySpreadMatrix = $derived(
    buildCommoditySpreadMatrixAdvisor(app.tacsim.trade),
  );
  const liveSupplyChainBottleneck = $derived(
    buildSupplyChainBottleneckAdvisor(app.tacsim.trade, parsedIndustryBoard, parsedBayReport),
  );
  const parsedPilotCondition = $derived(parsePilotConditionLines(app.tacsim.pilotConditionLines ?? []));
  let coreShopOpen = $state(false);
  const personalPostPreviewCmd = $derived(
    formatPersonalPostCommand(
      postTargetDraft,
      postPriceCrDraft,
      postDaysDraft,
      postPrivateToDraft,
      postAsOrgDraft,
      postMarketVenueDraft,
    ),
  );
  const personalPostWordProblem = $derived(
    optionWordProblem(
      ["Private To", postPrivateToDraft, PLAYER_WORD_HINT],
      ["Org Seller", postAsOrgDraft, ORG_WORD_HINT],
      ["Venue", postMarketVenueDraft, VENUE_WORD_HINT],
    ),
  );
  /** A hull is one piece. The size of a lot is known once the lots were read. */
  const personalPostFeeText = $derived.by(() => {
    const target = postTargetDraft.trim().toLowerCase().replace(/^lot#/, "");
    const pieces = target.startsWith("#")
      ? 1
      : parsedInventoryLots.lots.find((lot) => lot.lotId === `lot#${target}`)?.quantity;
    return pieces === undefined
      ? `${PERSONAL_LISTING_FEE_PERMILLE / 10}%, at least ${formatMinorCredits(PERSONAL_LISTING_FEE_FLOOR_MINOR)}`
      : formatMinorCredits(personalListingFeeMinor(pieces * Math.round((Number(postPriceCrDraft) || 0) * 100)));
  });
  const personalPostNames = $derived(`pays a listing fee of ${personalPostFeeText}`);
  const posting = sentWords(() => listingsView, () => []);
  const legBuilderIsConsumable = $derived(
    legGoodDraft === "propellant" || legGoodDraft === "provisions",
  );
  const legBuilderPreviewCmd = $derived.by(() => {
    const parsedAwaitHours = Number.parseInt(String(legAwaitUntilHoursDraft ?? "").trim(), 10);
    return formatSailingOrderLegCommand({
      action: legActionDraft,
      goodSlug: legGoodDraft,
      quantity: legQtyDraft,
      qtyMode: legQtyModeDraft,
      priceLimitMajor: wholeOrNull(legPriceLimitDraft),
      shortPolicy: legShortPolicyDraft,
      destPortId: app.tacsim.selectedDestination,
      viaKirkwood: effectiveSailViaKirkwood,
      departAt: legDepartAtDraft,
      departUntil: legDepartUntilDraft,
      throttlePermille: legDepartThrottleDraft,
      awaitRigSlot: legAwaitRigSlotDraft,
      awaitUntilIcHours:
        Number.isFinite(parsedAwaitHours) && parsedAwaitHours > 0 ? parsedAwaitHours : null,
    });
  });
  const escortHullRef = $derived(app.tacsim.activeHullRef);
  const haulDeclaredValueNum = $derived.by(() => {
    const parsed = Number.parseInt(String(haulDeclaredValueDraft ?? "").trim(), 10);
    return Number.isFinite(parsed) && parsed > 0 ? parsed : null;
  });
  const haulCustomBondMinor = $derived(
    haulDeclaredValueNum !== null ? computeDeclaredHaulBondMinor(haulDeclaredValueNum) : 0,
  );
  const haulPostOptions = $derived({
    valueCredits: haulDeclaredValueNum,
    asOrg: haulAsOrgDraft,
    intoOrg: haulIntoOrgDraft,
  });
  const haulPostWordProblem = $derived(
    optionWordProblem(
      ["As org", haulAsOrgDraft, ORG_WORD_HINT],
      ["Into org", haulAsOrgDraft.trim() ? haulIntoOrgDraft : "", ORG_WORD_HINT],
    ),
  );
  const escortWordProblem = $derived(
    optionWordProblem(["Escort as org", escortAsOrgDraft, ORG_WORD_HINT]),
  );
  const haulPostPreviewLine = $derived(
    formatHaulPostCommand(
      haulQtyDraft,
      historyGood,
      app.tacsim.selectedDestination,
      haulFeeDraft,
      false,
      haulPostOptions,
    ),
  );
  const haulPostCommitLine = $derived(
    formatHaulPostCommand(
      haulQtyDraft,
      historyGood,
      app.tacsim.selectedDestination,
      haulFeeDraft,
      true,
      haulPostOptions,
    ),
  );
  const escortPostPreviewLine = $derived(
    formatEscortPostByModeCommand({
      mode: escortModeDraft,
      hullDbref: escortHullRef,
      destPort: app.tacsim.selectedDestination,
      fieldSite: escortFieldSiteDraft,
      haulJobId: escortHaulJobDraft,
      feeCredits: haulFeeDraft,
      asOrg: escortAsOrgDraft,
      commit: false,
    }),
  );
  const escortPostLine = $derived(
    formatEscortPostByModeCommand({
      mode: escortModeDraft,
      hullDbref: escortHullRef,
      destPort: app.tacsim.selectedDestination,
      fieldSite: escortFieldSiteDraft,
      haulJobId: escortHaulJobDraft,
      feeCredits: haulFeeDraft,
      asOrg: escortAsOrgDraft,
      commit: true,
    }),
  );

  const modal = $derived(app.tacsim.activeModal);
  const helpPage = $derived(TRADE_HELP_PAGES[modal === "sailing" ? "sailing" : tradeSubView]);
  const trade = $derived(app.tacsim.trade);
  const st = $derived(trade.stowage);
  // Wave NX: Lot Inspector, Listing Detail / Vendor Directory, Buy Bid Escrow & Direct Locker Sell
  const parsedInventoryLots = $derived(
    parseInventoryLotsLines(app.tacsim.inventoryLotsLines ?? []),
  );
  const showsLots = $derived(
    !hiddenLines.has(app.tacsim.inventoryLotsLines) &&
      Boolean(parsedInventoryLots.lots.length > 0 || parsedInventoryLots.inspectedDetail || parsedInventoryLots.empty || parsedInventoryLots.notice),
  );
  /** The bid that the player looks at. */
  let inspectedBid = $state<number | null>(null);
  const bidDetail = $derived(app.tacsim.trade.bids.find((row) => row.listingId === inspectedBid) ?? null);
  // A bid for bulk goods receives into a vault, never into a hold, and every good in the list is bulk.
  const bidLockerVaultId = $derived(trade.locker?.open ? (trade.locker.vaultId ?? null) : null);
  const lockerUnread = $derived(isLockerUnread(trade));
  const personalBidPreviewCmd = $derived(
    formatPersonalBidCommand(
      bidGoodDraft,
      bidQtyDraft,
      bidPriceCrDraft,
      bidLockerVaultId,
      bidDaysDraft,
      bidPrivateToDraft,
      bidMarketVenueDraft,
    ),
  );
  const personalBidEscrowMinor = $derived.by(() => {
    const q = Math.max(0, Math.trunc(Number(bidQtyDraft) || 0));
    return q * Math.max(0, Math.round((Number(bidPriceCrDraft) || 0) * 100));
  });
  const personalBidNames = $derived(
    `holds ${formatMinorCredits(personalBidEscrowMinor)} for the bid, and pays a listing fee of ${formatMinorCredits(personalListingFeeMinor(personalBidEscrowMinor))}`,
  );
  const bidding = sentWords(() => listingsView, () => []);
  function postBid(): void {
    if (personalBidAffordable) sendListing(bidding, personalBidPreviewCmd, personalBidNames);
  }
  const personalBidAffordable = $derived(
    !hasKnownTradeBalance || personalBidEscrowMinor <= trade.creditsMinor,
  );
  const personalBidWordProblem = $derived(
    optionWordProblem(
      ["Private To", bidPrivateToDraft, PLAYER_WORD_HINT],
      ["Venue", bidMarketVenueDraft, VENUE_WORD_HINT],
    ),
  );
  const activeCrystallizeVaultId = $derived.by((): number | null => {
    const lkId =
      trade.locker?.open && typeof trade.locker.vaultId === "number" && trade.locker.vaultId > 0
        ? trade.locker.vaultId
        : null;
    const holdId = typeof st.vaultId === "number" && st.vaultId > 0 ? st.vaultId : null;
    if (crystallizeVaultChoice === "locker") return lkId ?? holdId;
    return holdId ?? lkId;
  });
  const crystallizePreviewCmd = $derived(
    formatInvCrystallizeCommand(
      activeCrystallizeVaultId,
      crystallizeGoodDraft,
      crystallizeQtyDraft,
      crystallizeGradeDraft,
    ),
  );
  const selectedMergeCmd = $derived(formatInvMergeCommand(selectedMergeLotIds));
  const activeSellFromVaultId = $derived.by((): number | null => {
    if (exchangeSellSource !== "locker") return null;
    const lk = trade.locker;
    return lk?.open && typeof lk.vaultId === "number" && lk.vaultId > 0 ? lk.vaultId : null;
  });
  // A sale takes goods from a hold only while the ship is docked at this port.
  const holdSellsHere = $derived(shipDockedHere(trade));
  // What a sale takes from: every sell quantity, limit and profit is read from this one stock.
  const sellStock = $derived(
    activeSellFromVaultId ? lockerAsStowage(st, trade.locker?.items ?? []) : st,
  );
  function toggleMergeLot(lotId: string): void {
    const id = lotId.toLowerCase();
    if (selectedMergeLotIds.includes(id)) {
      selectedMergeLotIds = selectedMergeLotIds.filter((x) => x !== id);
    } else {
      selectedMergeLotIds = [...selectedMergeLotIds, id];
    }
  }
  function openVaultLotsInspector(vaultId: number | null | undefined): void {
    lotInspectorOpen = true;
    selectedMergeLotIds = [];
    const cmd = formatInvLotsCommand(vaultId);
    if (cmd) runQuery(cmd);
  }
  const haulPostReadiness = $derived(
    evaluateHaulPostReadiness(
      haulQtyDraft,
      historyGood,
      app.tacsim.selectedDestination,
      haulFeeDraft,
      trade,
      st,
      app.tacsim.goodsById,
    ),
  );
  const haulPostCanSubmit = $derived(
    haulPostCommitLine !== null &&
      (Boolean(haulAsOrgDraft.trim()) ||
        Boolean(haulPostReadiness !== null && haulPostReadiness.isReady)),
  );
  const sailingLegPreview = $derived.by(() => {
    if (legActionDraft !== "buy" && legActionDraft !== "sell") return null;
    return evaluateSailingOrderLegPreview(
      legActionDraft,
      legGoodDraft,
      legQtyModeDraft,
      legQtyDraft,
      wholeOrNull(legPriceLimitDraft),
      app.tacsim.selectedDestination,
      trade,
      st,
      app.tacsim.goodsById,
    );
  });
  const allQuestTradeNeeds = $derived(
    app.quests.activeTradeNeeds ?? (app.quests.activeTradeNeed ? [app.quests.activeTradeNeed] : []),
  );
  const questTradeNeed = $derived(
    resolveContextualTradeNeed(allQuestTradeNeeds, st, trade.asks, trade.bids),
  );
  const secondaryTradeNeeds = $derived(
    allQuestTradeNeeds.filter(
      (n) => questTradeNeed === null || n.commoditySlug !== questTradeNeed.commoditySlug,
    ),
  );
  const questHistoryCode = $derived(questTradeNeed ? questTradeNeed.commoditySlug : null);
  const currentVenueRaw = $derived(
    trade.venueId || trade.venueLabel || trade.portName || app.tacsim.ambient?.port || trade.hullPort || null,
  );
  const currentVenueId = $derived.by(() => {
    const low = (currentVenueRaw ?? "").trim().toLowerCase();
    if (!low) return null;
    const match = CORRIDOR_DESTINATIONS.find(
      (d) =>
        d.id === low ||
        low.includes(d.id) ||
        d.label.toLowerCase() === low ||
        low.includes(d.label.toLowerCase()),
    );
    return match?.id ?? null;
  });
  const questDestPort = $derived(
    app.quests.activeDestinationPort ??
      resolveNextGuidedOfferDestination(
        app.quests.nextGuidedOffer,
        currentVenueRaw,
      ),
  );
  const questMining = $derived(app.quests?.surfaceMiningStatus ?? null);
  const orderedDestinations = $derived.by(() => {
    const targetId =
      questDestPort?.portId ?? (questMining && !questMining.mineDone ? "commons" : null);
    if (!targetId) return CORRIDOR_DESTINATIONS;
    return [
      ...CORRIDOR_DESTINATIONS.filter((d) => d.id === targetId),
      ...CORRIDOR_DESTINATIONS.filter((d) => d.id !== targetId),
    ];
  });
  const questMiningPrep = $derived(extractSurfaceMiningPrepActions(questMining));
  const questJobGuidance = $derived.by(() => {
    if (questMining) {
      return {
        filterId: "survey" as const,
        portLabel: "",
        detail: "Check open survey commissions alongside your guided surface prospecting.",
        btnLabel: "Filter Surveys (+market/jobs survey)",
      };
    }
    if (questDestPort) {
      return {
        filterId: "haul" as const,
        portLabel: questDestPort.portLabel,
        detail: `Check open haulage jobs bound for ${questDestPort.portLabel} to stack bonus freight along your route.`,
        btnLabel: "Filter Haulage (+market/jobs haul)",
      };
    }
    return null;
  });
  const questRigNextCmd = $derived.by((): { label: string; command: string } | null => {
    if (!questMining) return null;
    if (!questMining.scanDone) return { label: "Scan Site (+tv/1 scan go)", command: "+tv/1 scan go" };
    if (!questMining.soundDone) return { label: "Sound Pocket (+tv/1 sound go)", command: "+tv/1 sound go" };
    if (!questMining.mineDone) return { label: "Mine Ore (+tv/1 mine go)", command: "+tv/1 mine go" };
    if (!questMining.recoverRig) return null;
    return { label: "Recover Rig (+tv/1 recover go)", command: "+tv/1 recover go" };
  });
  const trackedQuestStep = $derived.by((): number | null => {
    const key = app.quests?.trackedQuest?.key;
    if (!key) return null;
    const idx = GUIDED_TOUR_KEYS.indexOf(key);
    return idx >= 0 ? idx + 1 : null;
  });
  const questStepTag = $derived(trackedQuestStep !== null ? ` Step ${trackedQuestStep}/7` : "");
  const questMiningHoldQty = $derived.by((): number => {
    if (!questMining || !st?.cargoLines) return 0;
    const want = normalizeGoodSlug(questMining.targetOreSlug);
    let total = 0;
    for (const line of st.cargoLines) {
      if (normalizeGoodSlug(line.good) === want || normalizeGoodSlug(line.label) === want) {
        total += Math.max(0, line.qty);
      }
    }
    return total;
  });
  const questMiningReturnDest = $derived.by((): { portId: string; portLabel: string } | null => {
    if (!questMining?.mineDone) return null;
    if (questDestPort) return { portId: questDestPort.portId, portLabel: questDestPort.portLabel };
    const inferred = inferStationPortFromRoomEntry(app.quests?.trackedQuest?.nextRoomEntry) ?? "ceres";
    const dest = CORRIDOR_DESTINATIONS.find((d) => d.id === inferred);
    return { portId: inferred, portLabel: dest?.label ?? "Ceres Freeport" };
  });
  const questMiningHoldState = $derived.by((): "stowed" | "recover" | null => {
    if (!questMining?.mineDone) return null;
    if (questMiningHoldQty > 0) return "stowed";
    return questMining.recoverRig ? "recover" : null;
  });
  const portDockingActive = $derived(
    isSpaceDockingActive(app.picture?.spaceMode, app.picture?.spaceDockingData),
  );
  const portHullWrecked = $derived(isSpaceHullDisabled(app.tacsim?.spaceFire));
  const portUnderWay = $derived(Boolean(app.tacsim?.trade?.voyage));
  const portAshoreBlocked = $derived(portHullWrecked || portDockingActive || portUnderWay);
  const portSailBlocked = $derived(portHullWrecked || portDockingActive);
  const questArrivedAtDest = $derived(
    Boolean(
      questDestPort &&
        currentVenueId &&
        currentVenueId === questDestPort.portId &&
        !app.tacsim.ambient?.settledPad &&
        !(app.tacsim.isAboardShip && portAshoreBlocked) &&
        !(questMining && !questMining.mineDone) &&
        questMiningHoldState !== "recover",
    ),
  );
  const stowageReadiness = $derived(evaluateQuestStowageReadiness(questTradeNeed, st));
  const sailingPreflight = $derived(
    evaluateSailingPreflightReadiness(questDestPort, questTradeNeed, st),
  );
  const questTradeReadyToSail = $derived(
    Boolean(
      questTradeNeed &&
        !questTradeNeed.wantsBuy &&
        questTradeNeed.wantsSell &&
        stowageReadiness?.ready &&
        questDestPort &&
        currentVenueId &&
        currentVenueId !== questDestPort.portId,
    ),
  );
  const isPreExpeditionMining = $derived(Boolean(questMining && !questMining.mineDone));
  const isBetweenStepsCrossPort = $derived(
    Boolean(!app.quests.trackedQuest && app.quests.nextGuidedOffer && questDestPort),
  );
  const originRestockNeed = $derived(
    !portAshoreBlocked && (questTradeReadyToSail || isPreExpeditionMining || isBetweenStepsCrossPort)
      ? resolveOriginPortRestockNeed(
          app.quests.active,
          app.quests.trackedKey,
          st,
          currentVenueId,
          app.quests.nextGuidedOffer,
        )
      : null,
  );
  const sailingRestockNeed = $derived(
    !portAshoreBlocked && sailingPreflight && !sailingPreflight.stocked && !questArrivedAtDest
      ? resolveOriginPortRestockNeed(
          app.quests.active,
          app.quests.trackedKey,
          st,
          currentVenueId,
          app.quests.nextGuidedOffer,
        )
      : null,
  );
  const preExpeditionSailingPreflight = $derived.by(() => {
    if (questDestPort || !isPreExpeditionMining || !st || app.tacsim.ambient?.settledPad) {
      return null;
    }
    const propellantTonnes = Math.floor(Math.max(0, st.propellantKg) / 1000);
    const provisionsDays = Math.max(0, Math.floor(st.provisionsCrewDays));
    const propellantOk = propellantTonnes > 0;
    const provisionsOk = provisionsDays > 0;
    const stocked = propellantOk && provisionsOk;
    const restockNeed =
      !stocked && !portAshoreBlocked
        ? resolveOriginPortRestockNeed(app.quests.active, app.quests.trackedKey, st, currentVenueId)
        : null;
    return {
      propellantTonnes,
      provisionsDays,
      propellantOk,
      provisionsOk,
      stocked,
      restockNeed,
    };
  });
  const rigDockedPreflight = $derived.by(() => {
    if (!preExpeditionSailingPreflight) return null;
    if (!app.tacsim.ambient?.docked || app.tacsim.ambient?.settledPad) return null;
    if (currentVenueId !== "ceres" && currentVenueId !== "stickney") return null;
    return preExpeditionSailingPreflight;
  });
  // Wave 189: Live ship vitals, mined ore payout, & pad-return readiness in Dray-P Vehicle Bay
  const rigVitals = $derived.by(() => {
    const hasHull = Boolean(
      app.tacsim.ambient?.ownHullName ||
        app.tacsim.ambient?.hullName ||
        st.cargoMaxKg > 0 ||
        st.propellantMaxKg > 0,
    );
    if (!hasHull) return null;
    const fuelT = Math.floor(Math.max(0, st.propellantKg) / 1000);
    const fuelMaxT = Math.floor(Math.max(0, st.propellantMaxKg) / 1000);
    const storesD = Math.max(0, Math.floor(st.provisionsCrewDays));
    const holdT = Math.floor(Math.max(0, st.cargoKg) / 1000);
    const holdMaxT = Math.floor(Math.max(0, st.cargoMaxKg) / 1000);
    const lowFuel = fuelT <= 0;
    const lowStores = storesD <= 0;
    const settledPad = Boolean(app.tacsim.ambient?.settledPad);
    const bestPayout = estimateBestDestinationCargoPayout(st, trade.marketBulletins);
    return {
      fuelT,
      fuelMaxT,
      storesD,
      holdT,
      holdMaxT,
      lowFuel,
      lowStores,
      ready: !lowFuel && !lowStores,
      settledPad,
      bestPayout,
    };
  });
  const needsRestockPropellant = $derived(
    Boolean(
      (questTradeReadyToSail && sailingPreflight && !sailingPreflight.propellantOk) ||
        (originRestockNeed && st && st.propellantKg <= 0),
    ),
  );
  const needsRestockProvisions = $derived(
    Boolean(
      (questTradeReadyToSail && sailingPreflight && !sailingPreflight.provisionsOk) ||
        (originRestockNeed && st && st.provisionsCrewDays <= 0),
    ),
  );
  function isRestockAsk(row: PortListingRow): boolean {
    if (!needsRestockProvisions && !needsRestockPropellant) return false;
    const g = normalizeGoodSlug(row.goodId ?? "");
    const n = normalizeGoodSlug(row.itemName ?? "");
    if (needsRestockProvisions && (g === "provisions" || n.includes("provisions"))) {
      return true;
    }
    if (
      needsRestockPropellant &&
      (g === "propellant" || n.includes("propellant") || n.includes("reaction_mass"))
    ) {
      return true;
    }
    return false;
  }
  const hasRestockAskHere = $derived(trade.asks.some((r) => isRestockAsk(r)));
  const orderedAsks = $derived(
    questTradeNeed || originRestockNeed
      ? [
          ...trade.asks.filter(
            (r) => matchesQuestTradeRow(questTradeNeed, r, false) || isRestockAsk(r),
          ),
          ...trade.asks.filter(
            (r) => !matchesQuestTradeRow(questTradeNeed, r, false) && !isRestockAsk(r),
          ),
        ]
      : trade.asks,
  );
  const questTradeMissingDeskHint = $derived.by((): string | null => {
    if (!questTradeNeed || questTradeReadyToSail) return null;
    if (trade.asks.length + trade.bids.length === 0) return null;
    const hasAskMatch =
      questTradeNeed.wantsBuy &&
      trade.asks.some((r) => matchesQuestTradeRow(questTradeNeed, r, false));
    const hasBidMatch =
      questTradeNeed.wantsSell &&
      trade.bids.some((r) => matchesQuestTradeRow(questTradeNeed, r, true));
    if (hasAskMatch || hasBidMatch) return null;
    return formatTradeNeedVenueHint(questTradeNeed);
  });
  const questCoopAction = $derived.by(() => {
    const sug = app.quests?.suggestedAction;
    if (!sug || !sug.command.startsWith("+coop/")) return null;
    const isRefit = sug.command.startsWith("+coop/refit");
    return {
      kind: isRefit ? ("refit" as const) : ("enroll" as const),
      label: sug.label,
      command: sug.command,
      questTitle: app.quests?.trackedQuest?.title ?? "Guided Quest",
    };
  });
  const refitHoldReadiness = $derived(
    questCoopAction?.kind === "refit" ? evaluateRefitHoldReadiness(st) : null,
  );
  const secondaryReadyHere = $derived(
    findSecondaryReadyTurnIn(
      app.quests?.active ?? [],
      app.quests?.trackedKey ?? null,
      st,
    ),
  );
  const questReadyTurnIn = $derived.by(() => {
    const q = app.quests?.trackedQuest;
    if (q && (q.canFinishNow || q.readyToFinish) && questMiningHoldState !== "recover") {
      return {
        key: q.key,
        title: q.title,
        turnInName: q.turnInName || "quest contact",
        nextRoomName: q.nextRoomName || "",
        canFinishNow: Boolean(q.canFinishNow && q.finishCmd),
        finishCmd: q.finishCmd || "",
        isSecondary: false,
        stepTag: questStepTag,
      };
    }
    const sec = secondaryReadyHere;
    if (!sec) return null;
    const secIdx = GUIDED_TOUR_KEYS.indexOf(sec.key);
    return {
      key: sec.key,
      title: sec.title,
      turnInName: sec.turnInName || "quest contact",
      nextRoomName: sec.nextRoomName || "",
      canFinishNow: true,
      finishCmd: sec.finishCmd,
      isSecondary: true,
      stepTag: secIdx >= 0 ? ` Step ${secIdx + 1}/7` : "",
    };
  });
  const refitClearSlugs = $derived.by((): Set<string> => {
    const out = new Set<string>();
    if (!refitHoldReadiness || refitHoldReadiness.ready) return out;
    if (!refitHoldReadiness.cargoEmpty && st?.cargoLines) {
      for (const line of st.cargoLines) {
        if (line.qty <= 0) continue;
        const g = normalizeGoodSlug(line.good);
        const l = normalizeGoodSlug(line.label);
        if (g) out.add(g);
        if (l) out.add(l);
      }
    }
    return out;
  });
  function isRefitClearBid(row: PortListingRow): boolean {
    if (refitClearSlugs.size === 0) return false;
    const g = normalizeGoodSlug(row.goodId ?? "");
    const n = normalizeGoodSlug(row.itemName ?? "");
    return (g.length > 0 && refitClearSlugs.has(g)) || (n.length > 0 && refitClearSlugs.has(n));
  }
  const refitClearActions = $derived.by(
    (): Array<{ bid: PortListingRow; qty: number; revText: string }> => {
      if (!holdSellsHere || !refitHoldReadiness || refitHoldReadiness.ready || refitClearSlugs.size === 0) {
        return [];
      }
      const heldBySlug = new Map<string, number>();
      for (const line of st.cargoLines ?? []) {
        const sellable = sellableUnits(line);
        if (sellable <= 0) continue;
        const g = normalizeGoodSlug(line.good);
        const l = normalizeGoodSlug(line.label);
        if (g) heldBySlug.set(g, (heldBySlug.get(g) ?? 0) + sellable);
        if (l && l !== g) heldBySlug.set(l, (heldBySlug.get(l) ?? 0) + sellable);
      }
      const seen = new Set<string>();
      const out: Array<{ bid: PortListingRow; qty: number; revText: string }> = [];
      for (const bid of trade.bids) {
        if (out.length >= 2) break;
        if (bid.quantity <= 0 || !isRefitClearBid(bid)) continue;
        const g = normalizeGoodSlug(bid.goodId ?? "");
        const n = normalizeGoodSlug(bid.itemName ?? "");
        const slug = g && heldBySlug.has(g) ? g : n;
        if (!slug || seen.has(slug)) continue;
        const held = heldBySlug.get(slug) ?? 0;
        const qty = Math.min(held, bid.quantity);
        if (qty <= 0) continue;
        seen.add(slug);
        const revText =
          bid.unitPriceMinor > 0
            ? `+${((bid.unitPriceMinor * qty) / 100).toFixed(0)}cr`
            : bid.unitPriceText;
        out.push({ bid, qty, revText });
      }
      return out;
    },
  );
  // Wave 172: 1-click `[SELL CARGO]` payday strip for held non-consumable cargo with funded Port Bids
  // (suppressed while Step 5 Refit hold-clearing banner is active to avoid duplicate sell prompts).
  const sellableCargoOffers = $derived.by(() => {
    if (!holdSellsHere || refitClearActions.length > 0) return [];
    return computeSellableCargoOffers(trade.bids, st);
  });
  const holdLiquidation = $derived.by(() =>
    evaluateExchangeHoldLiquidation(sellableCargoOffers, trade, st),
  );
  const sellAllHoldCmds = $derived(
    (holdLiquidation?.offers ?? []).map((offer) =>
      formatOneClickSellCommand(offer.bid.listingId, offer.sellQty, offer.sellAll),
    ),
  );
  const sellAllHoldNames = $derived(
    holdLiquidation
      ? `sells ${holdLiquidation.totalLotCount} lots for ${formatMinorCredits(holdLiquidation.totalGrossMinor)}`
      : "",
  );
  function handleSellAllHoldClick(): void {
    if (!holdLiquidation || holdLiquidation.totalLotCount < 2 || portAshoreBlocked) return;
    if (!twice.press(sellAllHoldCmds, sellAllHoldNames)) return;
    // Review B-154: Pace multi-lot Sell All commands via the commit-paced batch queue
    // so back-to-back authoritative `+market/sell` submissions never hit engine.rs:5342.
    dispatchPacedBatch(sellAllHoldCmds, () => app.tacsim.requestPortTrade?.());
  }
  const sellableBidIds = $derived(new Set(sellableCargoOffers.map((o) => o.bid.listingId)));

  const orderedBids = $derived(
    questTradeNeed
      ? [
          ...trade.bids.filter((r) => matchesQuestTradeRow(questTradeNeed, r, true)),
          ...trade.bids.filter((r) => !matchesQuestTradeRow(questTradeNeed, r, true)),
        ]
      : refitClearSlugs.size > 0
        ? [
            ...trade.bids.filter((r) => isRefitClearBid(r)),
            ...trade.bids.filter((r) => !isRefitClearBid(r)),
          ]
        : sellableBidIds.size > 0
          ? [
              ...trade.bids.filter((r) => sellableBidIds.has(r.listingId)),
              ...trade.bids.filter((r) => !sellableBidIds.has(r.listingId)),
            ]
          : trade.bids,
  );
  const hasExchangeFilterActive = $derived(
    exchangeSearchQuery.trim().length > 0 || exchangeQuickFilter !== "all",
  );
  const filteredAsks = $derived(
    hasExchangeFilterActive
      ? orderedAsks.filter((r) =>
          matchesExchangeSearchAndFilter(
            r,
            exchangeSearchQuery,
            exchangeQuickFilter,
            st,
            trade,
            currentVenueId || trade.venueId || trade.venueLabel,
          ),
        )
      : orderedAsks,
  );
  const filteredBids = $derived(
    hasExchangeFilterActive
      ? orderedBids.filter((r) =>
          matchesExchangeSearchAndFilter(
            r,
            exchangeSearchQuery,
            exchangeQuickFilter,
            sellStock,
            trade,
            currentVenueId || trade.venueId || trade.venueLabel,
          ),
        )
      : orderedBids,
  );
  const allBulletinSpreads = $derived(
    computeBulletinSpreadMatrix({
      marketBulletins: trade.marketBulletins,
      goodsById: app.tacsim.goodsById,
      stowage: st,
      hasActiveHull: Boolean(trade.hullId),
      currentVenue: currentVenueId || trade.venueId || trade.portName,
      skyChartRoutes: app.chart?.frame?.chart?.routes ?? null,
      sortBy: exchangeSpreadSort,
    }),
  );
  const visibleBulletinSpreads = $derived(
    exchangeSearchQuery.trim().length > 0 || exchangeSpreadsFromHere
      ? computeBulletinSpreadMatrix({
          marketBulletins: trade.marketBulletins,
          goodsById: app.tacsim.goodsById,
          stowage: st,
          hasActiveHull: Boolean(trade.hullId),
          currentVenue: currentVenueId || trade.venueId || trade.portName,
          searchQuery: exchangeSearchQuery,
          onlyFromCurrentPort: exchangeSpreadsFromHere,
          skyChartRoutes: app.chart?.frame?.chart?.routes ?? null,
          sortBy: exchangeSpreadSort,
        })
      : allBulletinSpreads,
  );
  const topRoundTripLoop = $derived(
    featureSwitches.tradeLoops
      ? (computeBestRoundTripBulletinLoops(allBulletinSpreads, exchangeSpreadsFromHere)[0] ?? null)
      : null,
  );
  const topRoundTripLoopCmds = $derived.by(() => {
    if (!topRoundTripLoop) return [];
    const outCmds = buildArbitrageLoopCommands({
      goodSlug: topRoundTripLoop.outGoodSlug,
      quantity: topRoundTripLoop.outQty,
      askUnitPriceMinor: topRoundTripLoop.outBuyAskMinor,
      destPortId: topRoundTripLoop.portBId,
      remoteUnitBidMinor: topRoundTripLoop.outSellBidMinor,
      includeConsumableFill: false,
    });
    const backCmds = buildArbitrageLoopCommands({
      goodSlug: topRoundTripLoop.backGoodSlug,
      quantity: topRoundTripLoop.backQty,
      askUnitPriceMinor: topRoundTripLoop.backBuyAskMinor,
      destPortId: topRoundTripLoop.portAId,
      remoteUnitBidMinor: topRoundTripLoop.backSellBidMinor,
      includeConsumableFill: false,
    });
    return outCmds.length === 0 || backCmds.length === 0 ? [] : [...outCmds, ...backCmds];
  });
  /**
   * Files a run of sailing orders one at a time, each after the server has filed the one before,
   * and drops the rest on a refusal: a plan with its buys refused and its departures filed sails
   * empty (B-032). The orders panel is asked again either way, so it shows what was filed.
   */
  function fileSailingRun(cmds: readonly string[]): void {
    // Review B-171: never file part of a run because too few slots are left.
    if (cmds.length === 0 || parsedSailingPlan.remainingSlots < cmds.length) return;
    dispatchPacedBatch(cmds, () => fillTab("+ship/orders"));
  }
  function queueTopRoundTripLoop(): void {
    if (!topRoundTripLoop || portSailBlocked || !topRoundTripLoop.startsAtCurrentPort) return;
    if (!twice.press(topRoundTripLoopCmds)) return;
    app.tacsim.activeModal = "sailing";
    fileSailingRun(topRoundTripLoopCmds);
  }
  const bayHullTarget = $derived(
    app.tacsim.activeHullRef ||
      app.tacsim.ambient.ownHullName ||
      app.tacsim.ambient.hullName ||
      "ship",
  );
  const effectiveBayInspectTarget = $derived(
    bayTargetOverrideDraft.trim() || bayHullTarget,
  );
  const fullRepair = $derived(buildBayBulkOrder(parsedBayReport, effectiveBayInspectTarget));
  const rearmMagazines = $derived(buildBayBulkOrder(parsedBayReport, effectiveBayInspectTarget, ["rearm"]).command);
  const effectiveCoreFitTarget = $derived(
    coreFitTargetDraft.trim() || effectiveBayInspectTarget,
  );
  const coreOfferDraftPriceNum = $derived(Number.parseFloat(coreOfferPriceCreditsDraft));
  const coreOfferDraftCommand = $derived(
    formatCoreOfferCommand(
      coreOfferTargetDraft.trim() || effectiveCoreFitTarget,
      coreOfferBuyerDraft,
      coreOfferDraftPriceNum,
    ),
  );

  const massPct = $derived(Math.min(100, Math.round((st.cargoKg / Math.max(1, st.cargoMaxKg)) * 100)));
  const volPct = $derived(Math.min(100, Math.round((st.cargoL / Math.max(1, st.cargoMaxL)) * 100)));
  const tankPct = $derived(Math.min(100, Math.round((st.propellantKg / Math.max(1, st.propellantMaxKg)) * 100)));
  const storesPct = $derived(
    Math.min(100, Math.round((st.provisionsCrewDays / Math.max(1, st.provisionsMaxCrewDays)) * 100)),
  );

  // Wave 163 + 174: Live sky.chart route fuel & provisions top-up suggestions with have/need
  // telemetry and 1-click "Top Up All" (suppressed during Step 5 refit hold-clearing).
  const routeSupplyTopUpPlan = $derived.by(() => {
    if (refitHoldReadiness && questCoopAction?.kind === "refit") return null;
    const routes = app.chart?.frame?.chart?.routes ?? [];
    const targetPort = (questDestPort?.portId || app.tacsim.selectedDestination || "stickney").toLowerCase();
    return computeRouteSupplyTopUps(
      routes,
      trade.asks,
      app.tacsim.goodsById,
      st,
      trade.creditsMinor,
      targetPort,
    );
  });
  const routeSupplyTopUps = $derived(routeSupplyTopUpPlan?.items ?? []);

  // Wave 171 + Wave E: Live Daily Bulletin Cross-Port Arbitrage / Trade Runs Planner
  // (reserves credits for missing route fuel/stores, suppressed during Step 5 refit).
  const bulletinArbitrageOpportunities = $derived.by(() => {
    if (refitHoldReadiness && questCoopAction?.kind === "refit") return [];
    const reserveMinor = routeSupplyTopUps.reduce(
      (sum, tu) => sum + Math.max(0, tu.ask.unitPriceMinor * tu.qty),
      0,
    );
    return computeBulletinArbitrageOpportunities({
      venue: trade.venueId || currentVenueId,
      asks: trade.asks,
      marketBulletins: trade.marketBulletins,
      goodsById: app.tacsim.goodsById,
      stowage: st,
      creditsMinor: trade.creditsMinor,
      routeReserveMinor: reserveMinor,
      maxResults: 3,
    });
  });
  const profitableCorridorLoad = $derived(bulletinArbitrageOpportunities[0] ?? null);
  const parsedSailingPlan = $derived(parseSailingPlanLines(app.tacsim.sailingOrderLines ?? []));
  const liveClaimWorkFloorReserve = $derived(
    buildClaimWorkFloorReserveAdvisor(parsedMiningClaims, app.tacsim.trade),
  );
  const liveLoopAutopilotSequence = $derived(
    buildLoopAutopilotSequencer(
      app.tacsim.trade,
      parsedSailingPlan,
      liveRoundTripCircuits,
      liveTriangleTradeLoops,
      true,
    ),
  );
  function queueLoopAutopilot(): void {
    if (!liveLoopAutopilotSequence.canQueueAll || liveLoopAutopilotSequence.commands.length === 0) return;
    if (twice.press(liveLoopAutopilotSequence.commands)) fileSailingRun(liveLoopAutopilotSequence.commands);
  }
  const liveNetWorthAllocation = $derived(
    buildNetWorthAllocationAdvisor(
      app.tacsim.trade,
      liveCargoLiquidation,
      liveLockerEconomics,
      livePersonalOrderBook,
      liveDebtSolvency,
      liveTreasuryLiquidity,
      liveCoopBuyoutForecast,
    ),
  );
  const liveRefitCashflowSequence = $derived(
    buildRefitCashflowSequencer(
      parsedBayReport,
      app.tacsim.trade.creditsMinor ?? 0,
      app.tacsim.trade.hullId || "ship",
    ),
  );
  const liveWorkshopTariffAudit = $derived(
    buildWorkshopTariffAuditor(
      parsedBayReport,
      app.tacsim.trade,
      app.tacsim.trade.hullId || "ship",
    ),
  );
  const liveMarketDepthSlippage = $derived(
    buildMarketDepthSlippageAdvisor(depthHere, app.tacsim.trade),
  );
  const liveHullSelfSmelt = $derived(
    buildHullSelfSmeltAdvisor(app.tacsim.trade),
  );
  const liveWorkshopThroughput = $derived(
    buildWorkshopThroughputOptimizer(app.tacsim.trade),
  );
  const liveModuleCraftVsBuy = $derived(
    buildModuleCraftVsBuyAdvisor(app.tacsim.trade),
  );
  const liveFuelBunkering = $derived(
    buildFuelBunkeringAdvisor(app.tacsim.trade),
  );
  const liveRigBatteryEndurance = $derived(
    buildRigBatteryEndurancePlanner(app.tacsim.trade, 1),
  );
  const liveRelayManufacturing = $derived(
    buildRelayManufacturingAdvisor(app.tacsim.trade),
  );
  const liveRigLeaseVsBuild = $derived(
    buildRigLeaseVsBuildAdvisor(app.tacsim.trade),
  );
  const liveBidVsAskProceeds = $derived(
    buildBidVsAskNetProceedsAdvisor(app.tacsim.trade, parsedCoopStatement),
  );
  const livePolityCustomsDuty = $derived(
    buildPolityCustomsDutyAdvisor(
      app.tacsim.trade,
      parsedAccountStanding.license?.state ?? null,
      parsedMiningClaims,
    ),
  );
  const liveEmergencyReachPremium = $derived(
    buildEmergencyReachPremiumAdvisor(app.tacsim.trade),
  );
  const liveVendorOreIntake = $derived(
    buildVendorOreIntakeSaturationAdvisor(app.tacsim.trade),
  );
  const liveSpaceOrdnanceReadiness = $derived(
    buildSpaceOrdnanceReadinessAdvisor(app.tacsim.trade),
  );
  const liveOrbitalClusterMining = $derived(
    buildOrbitalClusterMiningPlanner(app.tacsim.trade),
  );
  const liveRefitPlantAndCore = $derived(
    buildRefitPlantAndCoreBudgetAdvisor(app.tacsim.trade),
  );
  const liveNpcHaulerCompetition = $derived(
    buildNpcHaulerCompetitionAdvisor(app.tacsim.trade),
  );
  const liveFacilityUpkeepOwnership = $derived(
    buildFacilityUpkeepOwnershipAdvisor(app.tacsim.trade),
  );
  const liveSurfaceMiningSites = $derived(
    buildSurfaceMiningSiteDirectoryAdvisor(
      app.tacsim.trade,
      parsedAccountStanding.license?.state ?? null,
    ),
  );
  const liveHullResaleReadiness = $derived(
    buildHullResaleReadinessAdvisor(app.tacsim.trade, parsedBayReport, parsedCoopStatement),
  );
  const liveExportFaucetSinks = $derived(
    buildExportFaucetDemandSinkAdvisor(app.tacsim.trade),
  );
  const liveLandingTwrThrottle = $derived(
    buildLandingTwrAndThrottleOptimizer(app.tacsim.trade),
  );
  const liveRelayServiceTariff = $derived(
    buildRelayServiceTariffAdvisor(app.tacsim.trade),
  );
  const livePassengerBerthEconomics = $derived(
    buildPassengerBerthEconomicsAdvisor(app.tacsim.trade),
  );
  const liveSortieCrewSupport = $derived(
    buildSortieCrewAndSupportAdvisor(app.tacsim.trade),
  );
  const livePortServicesRelease = $derived(
    buildPortServicesAndReleaseFeeAdvisor(app.tacsim.trade, parsedBayReport),
  );
  const liveGroundMunitionsRefit = $derived(
    buildGroundMunitionsRefitAdvisor(app.tacsim.trade),
  );
  const liveCoopDormancyGuard = $derived(
    buildCoopDormancyAndReleaseGuard(app.tacsim.trade, parsedCoopStatement, parsedBayReport),
  );
  const liveProcessMillFeedstock = $derived(
    buildProcessMillFeedstockAdvisor(app.tacsim.trade),
  );
  const liveSensorEwRefit = $derived(
    buildSensorEwRefitAdvisor(app.tacsim.trade),
  );
  const liveCargoDensityCubeOut = $derived(
    buildCargoDensityCubeOutOptimizer(app.tacsim.trade),
  );
  const liveHeavyRecoveryFleet = $derived(
    buildHeavyRecoveryFleetAdvisor(app.tacsim.trade),
  );
  const liveWorkshopLaborSchedule = $derived(
    buildWorkshopLaborScheduleAdvisor(app.tacsim.trade, parsedBayReport),
  );
  const liveGovernedCoreDieChain = $derived(
    buildGovernedCoreDieChainAdvisor(app.tacsim.trade),
  );
  const liveSurfaceRaiderThreat = $derived(
    buildSurfaceRaiderThreatAdvisor(app.tacsim.trade),
  );
  const liveCoreDrillMastEnergy = $derived(
    buildCoreDrillAndMastEnergyPlanner(app.tacsim.trade),
  );
  const liveSpaceInterdictionThreat = $derived(
    buildSpaceInterdictionThreatAdvisor(app.tacsim.trade),
  );
  const liveShipyardHullCommission = $derived(
    buildShipyardHullCommissionScheduler(app.tacsim.trade),
  );
  const liveGroundWeaponMountCraft = $derived(
    buildGroundWeaponMountCraftAdvisor(app.tacsim.trade),
  );
  const liveInterplanetaryCorridors = $derived(
    buildInterplanetaryCorridorMatrixPlanner(app.tacsim.trade),
  );
  const liveTwoStageRelayChain = $derived(
    buildTwoStageRelayChainPlanner(app.tacsim.trade),
  );
  const livePowerPlantWorks = $derived(
    buildPowerPlantWorksAdvisor(app.tacsim.trade),
  );
  const liveSpaceOrdnanceWorks = $derived(
    buildSpaceOrdnanceWorksEstimator(app.tacsim.trade),
  );
  const liveCorridorPassengers = $derived(
    buildCorridorPassengerDirectoryAdvisor(app.tacsim.trade),
  );
  const liveDrayPBayPairings = $derived(
    buildDrayPBayPairingPlanner(app.tacsim.trade),
  );
  const liveOuterSystemArbitrage = $derived(
    buildOuterSystemArbitragePlanner(app.tacsim.trade),
  );
  const liveFivePortPriceAtlas = $derived(
    buildFivePortPriceAtlas(app.tacsim.trade),
  );
  const liveSlackLineCrew = $derived(
    buildSlackLineCrewDirectory(app.tacsim.trade),
  );
  const liveSpaceCombatScreen = $derived(
    buildSpaceCombatMountAndScreenPlanner(app.tacsim.trade),
  );
  const livePortOrgLiquidity = $derived(
    buildPortOrgLiquidityAtlas(app.tacsim.trade),
  );
  const liveSixPortCast = $derived(
    buildSixPortCastDirectory(app.tacsim.trade),
  );
  const liveOuterSystemBodies = $derived(
    buildOuterSystemBodiesAtlas(app.tacsim.trade),
  );
  const liveShipInteriorAndStowage = $derived(
    buildShipInteriorAndStowageAtlas(app.tacsim.trade),
  );
  const liveWorkshopLaborTariff = $derived(
    buildWorkshopLaborTariffSchedule(app.tacsim.trade),
  );
  const liveRelayTrunkCoverage = $derived(
    buildRelayTrunkCoverageAtlas(app.tacsim.trade),
  );
  const liveSpaceRcsAndMagazines = $derived(
    buildSpaceRcsAndMagazineAtlas(app.tacsim.trade),
  );
  $effect(() => {
    // Another part of the desk is on screen: what waited for a second press there is dropped.
    void tradeSubView;
    twice.disarm();
  });
  const coopBuyoutNames = $derived(
    `pays ${parsedCoopStatement?.buyoutText ?? "the buyout price"} and takes the hull's title`,
  );
  const COOP_RELEASE_NAMES =
    "ends the charter and gives up the ship, with the fuel and stores aboard; the stake stays yours";
  const clearPlanNames = $derived(
    `strikes the whole sailing plan (${parsedSailingPlan.orders.length} orders, ${parsedSailingPlan.planState}, revision ${parsedSailingPlan.revision})`,
  );
  const sailingPlanPnl = $derived(
    evaluateSailingPlanPnl(
      parsedSailingPlan.orders,
      app.tacsim.trade,
      app.tacsim.trade.stowage,
    ),
  );
  const topSailingBulletinLoop = $derived.by(() => {
    if (!featureSwitches.tradeLoops) return null;
    const spreads = computeBulletinSpreadMatrix({
      marketBulletins: app.tacsim.trade.marketBulletins,
      goodsById: app.tacsim.goodsById,
      stowage: app.tacsim.trade.stowage,
      hasActiveHull: Boolean(app.tacsim.trade.hullId),
      currentVenue: app.tacsim.trade.venueId,
      onlyFromCurrentPort: true,
    });
    return spreads.find((s) => s.holdLoadQty > 0 && s.estLoadProfitMinor > 0) ?? null;
  });

  // The chart plans the port's empty hull and never reads this one's hold, so its figures can show
  // a lack and can clear nothing (B-027).
  const routeTelemetryByPort = $derived.by(() => {
    const routes = app.chart?.frame?.chart?.routes ?? [];
    const haveFuelT = Math.floor(Math.max(0, st.propellantKg) / 1000);
    const haveStoresD = Math.max(0, Math.floor(st.provisionsCrewDays));
    const map = new Map<
      string,
      {
        realEta: string;
        icDays: string;
        burnT: number;
        crewDays: number;
        legs: number;
        lowFuel: boolean;
        lowStores: boolean;
        ready: boolean;
      }
    >();
    for (const dest of CORRIDOR_DESTINATIONS) {
      const target = dest.id.toLowerCase();
      const matched = routes.find(
        (r) =>
          r.venue.toLowerCase() === target ||
          r.body.toLowerCase() === target ||
          r.to.toLowerCase().includes(target),
      );
      const passage = matched?.loaded ?? matched?.empty ?? null;
      if (!passage || (passage.total_s <= 0 && passage.burn_t <= 0)) continue;
      const burnT = Math.ceil(passage.burn_t);
      const crewDays = Math.ceil(passage.crew_days);
      const lowFuel = burnT > 0 && haveFuelT < burnT;
      const lowStores = crewDays > 0 && haveStoresD < crewDays;
      map.set(dest.id, {
        realEta: formatRealTransitDuration(passage.total_s),
        icDays: (passage.total_s / 86400).toFixed(1),
        burnT,
        crewDays,
        legs: matched?.legs?.length ?? 1,
        lowFuel,
        lowStores,
        ready: !lowFuel && !lowStores,
      });
    }
    return map;
  });

  const selectedRouteAllowsKirkwood = $derived(
    supportsKirkwoodViaOption(currentVenueId, app.tacsim.selectedDestination),
  );
  const effectiveSailViaKirkwood = $derived(selectedRouteAllowsKirkwood && sailViaKirkwood);
  const selectedRouteTelemetry = $derived(
    routeTelemetryByPort.get(app.tacsim.selectedDestination) ?? null,
  );
  const selectedRouteTopUpPlan = $derived.by(() => {
    if (refitHoldReadiness && questCoopAction?.kind === "refit") return null;
    const routes = app.chart?.frame?.chart?.routes ?? [];
    return computeRouteSupplyTopUps(
      routes,
      trade.asks,
      app.tacsim.goodsById,
      st,
      trade.creditsMinor,
      app.tacsim.selectedDestination,
    );
  });
  const selectedDestCargoNetPnl = $derived(
    estimateDestinationCargoNetPnl(app.tacsim.selectedDestination, st, trade.marketBulletins),
  );
  const selectedDestCargoPayout = $derived(selectedDestCargoNetPnl?.payout ?? null);
  const selectedRouteTripEcon = $derived(
    selectedRouteTelemetry
      ? evaluateSailingTripEconomics({
          destPort: app.tacsim.selectedDestination,
          needFuelTonnes: selectedRouteTelemetry.burnT,
          needStoresDays: selectedRouteTelemetry.crewDays,
          stowage: st,
          asks: trade.asks,
          marketBulletins: trade.marketBulletins,
        })
      : null,
  );
  const isHoldEmptyForRoute = $derived(
    st.cargoKg <= 0 &&
      (st.cargoLines ?? []).every((l) => l.qty <= 0) &&
      !(refitHoldReadiness && questCoopAction?.kind === "refit"),
  );
  const isHoldEmptyForCorridor = $derived(isHoldEmptyForRoute && selectedRouteAllowsKirkwood);
  const selectedRouteEmptyHoldArb = $derived(
    isHoldEmptyForRoute &&
      !portAshoreBlocked &&
      !app.tacsim.ambient?.settledPad &&
      trade.asks.length > 0
      ? findBestOutboundArbitrageForPort({
          destPort: app.tacsim.selectedDestination,
          asks: trade.asks,
          marketBulletins: trade.marketBulletins,
          goodsById: app.tacsim.goodsById,
          stowage: st,
          creditsMinor: trade.creditsMinor,
          hasActiveHull: Boolean(trade.hullId),
        })
      : null,
  );
  const selectedDestBackhaul = $derived.by(() => {
    const brief = evaluateDestinationBackhaulBrief(
      app.tacsim.selectedDestination,
      currentVenueId,
      trade,
      st,
      app.tacsim.goodsById,
    );
    if (!brief || featureSwitches.tradeLoops) return brief;
    // The bids stand on their own; the run back has no route behind it.
    return brief.topBids.length > 0 ? { ...brief, bestBackhaul: null } : null;
  });
  const selectedPlanCmd = $derived(
    formatCorridorPlanCommand(
      "plan",
      app.tacsim.selectedDestination,
      effectiveSailViaKirkwood,
      currentVenueId,
    ),
  );
  const selectedUndockCmd = $derived(
    formatCorridorPlanCommand(
      "undock",
      app.tacsim.selectedDestination,
      effectiveSailViaKirkwood,
      currentVenueId,
    ),
  );
  const sailingPlanBlock = $derived.by((): { label: string; reason: string } | null => {
    if (portHullWrecked) {
      return { label: "Hull Wrecked", reason: "Hull wrecked — drive offline" };
    }
    if (portDockingActive) {
      return { label: "Docking Active", reason: "Complete or abort 6-DOF docking first" };
    }
    return null;
  });
  const sailingUndockBlock = $derived.by((): { label: string; reason: string } | null => {
    if (sailingPlanBlock) return sailingPlanBlock;
    if (portUnderWay) {
      return { label: "Under Way", reason: "Ship is already under way" };
    }
    return null;
  });
  const departLegBlocked = $derived(legActionDraft === "depart" && sailingUndockBlock !== null);

  /** The most one press can sell into a bid: what it wants, and what a sale can take from the source. */
  function bidSellLimit(row: PortListingRow): number {
    return Math.max(1, Math.min(row.quantity, getSellableQuantity(sellStock, row.goodId, row.itemName)));
  }

  function resolveLotQty(row: PortListingRow, isBid = false): number {
    if (row.soldWhole) return row.quantity;
    const custom = rowQtyOverrides[row.listingId];
    const limit = isBid ? bidSellLimit(row) : row.quantity;
    if (typeof custom === "number" && Number.isFinite(custom) && custom >= 1) {
      return Math.max(1, Math.min(limit || custom, Math.trunc(custom)));
    }
    const preset = app.tacsim.selectedQtyPreset;
    if (preset === "max") {
      return isBid ? limit : computeMaxFitQuantity(row, app.tacsim.goodsById, st, trade.creditsMinor);
    }
    return Math.max(1, Math.min(limit || preset, preset));
  }

  function applyGlobalQtyPreset(preset: number | "max"): void {
    app.tacsim.selectedQtyPreset = preset;
    rowQtyOverrides = {};
  }

  function stepRowQty(row: PortListingRow, delta: number, isBid = false): void {
    const current = resolveLotQty(row, isBid);
    const maxCap = isBid ? bidSellLimit(row) : Math.max(1, row.quantity || 1);
    const next = Math.max(1, Math.min(maxCap, current + delta));
    rowQtyOverrides = { ...rowQtyOverrides, [row.listingId]: next };
  }

  function setRowMaxQty(row: PortListingRow, isBid = false): void {
    const target = isBid
      ? bidSellLimit(row)
      : computeMaxFitQuantity(row, app.tacsim.goodsById, st, trade.creditsMinor);
    rowQtyOverrides = { ...rowQtyOverrides, [row.listingId]: target };
  }

  const allStowedItems = $derived(getAllStowedItems(st, app.tacsim.goodsById));
  const inventoryPortfolio = $derived(
    computeCargoPortfolioSummary(trade, st, app.tacsim.goodsById),
  );
  function hasLocalSellBidForItem(item: CargoLine): boolean {
    if (item.isSupply) return false;
    if (findLocalFundedBidForItem(item) !== null) return true;
    const quotes = getBulletinQuotesForGood(trade, item.good);
    return quotes.some((q) => q.isCurrentPort && q.bestBidMinor !== null && q.bestBidMinor > 0 && q.bidQty > 0);
  }
  const sellableHereCount = $derived(
    allStowedItems.filter((it) => hasLocalSellBidForItem(it)).length,
  );
  const filteredInventoryItems = $derived.by(() => {
    const base = filterAndSortInventoryItems(allStowedItems, invCategory, invSearchQuery, invSortMode, trade);
    return invSellHereOnly ? base.filter((it) => hasLocalSellBidForItem(it)) : base;
  });
  const activeInventoryItem = $derived.by((): CargoLine | null => {
    const items = filteredInventoryItems;
    if (items.length === 0) return null;
    const want = selectedInvGood ?? app.tacsim.selectedInventoryGood;
    if (want) {
      const wantNorm = normalizeGoodSlug(want);
      const found = items.find(
        (it) =>
          it.good === want ||
          normalizeGoodSlug(it.good) === wantNorm ||
          normalizeGoodSlug(it.label) === wantNorm,
      );
      if (found) return found;
    }
    return items[0] ?? null;
  });
  const activeItemRefining = $derived(
    activeInventoryItem
      ? evaluateCargoRefiningOpportunity(activeInventoryItem.good, activeInventoryItem.qty, trade)
      : null,
  );
  const activeItemBulletins = $derived(
    activeInventoryItem ? getBulletinQuotesForGood(trade, activeInventoryItem.good) : [],
  );
  const bulletinAgeText = $derived(formatBulletinAgeSummary(trade.marketBulletins));

  const holdCrateSegments = $derived.by(() => {
    const lots = (st.cargoLines ?? []).filter((l) => l && l.qty > 0);
    const maxKg = Math.max(1000, st.cargoMaxKg || 100_000);
    return lots.map((lot) => {
      const lotKg = lot.massKg > 0 ? lot.massKg : Math.max(1000, lot.qty * 1000);
      const rawPct = (lotKg / maxKg) * 100;
      const badge = getCommodityBadge(lot.good, lot.category, lot.stowage);
      return {
        lot,
        badge,
        widthPct: Math.max(4, Math.min(100, Number(rawPct.toFixed(1)))),
        massPct: Math.round(rawPct),
      };
    });
  });

  const inventoryTurnaroundPlan = $derived(
    computeDockedTurnaroundPlan({
      asks: trade.asks ?? [],
      goodsById: app.tacsim.goodsById ?? new Map(),
      stowage: st,
      creditsMinor: trade.creditsMinor ?? 0,
    }),
  );

  const purchaseOf = ({ ask, buyQty }: { ask: PortListingRow | null; buyQty: number }): Purchase[] =>
    ask !== null && buyQty > 0 ? [{ ask, qty: buyQty }] : [];
  const turnaroundFuel = $derived(purchaseOf(inventoryTurnaroundPlan.fuel));
  const turnaroundStores = $derived(purchaseOf(inventoryTurnaroundPlan.stores));

  function findLocalFundedBidForItem(item: CargoLine): PortListingRow | null {
    const want = normalizeGoodSlug(item.good) || normalizeGoodSlug(item.label);
    if (!want) return null;
    let best: PortListingRow | null = null;
    for (const bid of trade.bids) {
      if (!bid.funded || bid.quantity <= 0 || bid.unitPriceMinor <= 0) continue;
      const bSlug = normalizeGoodSlug(bid.goodId) || normalizeGoodSlug(bid.itemName);
      if (bSlug !== want) continue;
      if (!best || bid.unitPriceMinor > best.unitPriceMinor) {
        best = bid;
      }
    }
    return best;
  }

  const HOUSE_NEEDS_HOLD_HINT = "A port house buys only from a hold docked here: load the goods into the hold first";
  const NO_SHIP_HERE_HINT = "Your ship is not docked at this port, so a sale cannot take goods from its hold";
  const CANNOT_MOVE_HINT = "Parts and sealed lots stay where they are: only loose goods move";

  function formatCostBasisSourceLabel(source: string | undefined): string {
    switch ((source ?? "").toLowerCase()) {
      case "purchased":
        return "Purchased";
      case "mixed":
        return "Mixed";
      case "mined":
        return "Mined";
      default:
        return "Cost unknown";
    }
  }

  function computeItemCapacityShare(item: CargoLine): string {
    const stow = (item.stowage ?? "").toLowerCase();
    const g = normalizeGoodSlug(item.good);
    if (stow === "stow.propellant" || g === "propellant") {
      const pct = Math.min(100, Math.round((item.massKg / Math.max(1, st.propellantMaxKg)) * 100));
      return `${pct}% of reaction tank`;
    }
    if (stow === "stow.provisions" || g === "provisions") {
      const pct = Math.min(
        100,
        Math.round((item.qty / Math.max(1, st.provisionsMaxCrewDays)) * 100),
      );
      return `${pct}% of crew stores`;
    }
    const massShare = Math.min(100, Math.round((item.massKg / Math.max(1, st.cargoMaxKg)) * 100));
    const volShare = Math.min(
      100,
      Math.round(((item.volumeL ?? 0) / Math.max(1, st.cargoMaxL)) * 100),
    );
    return `${massShare}% hold mass · ${volShare}% hold vol`;
  }

  function openItemInInventory(goodId: string): void {
    selectedInvGood = goodId;
    invCategory = "all";
    if (typeof app.tacsim.openInventoryModal === "function") {
      app.tacsim.openInventoryModal(goodId);
    } else {
      app.tacsim.selectedInventoryGood = goodId;
      app.tacsim.activeModal = "inventory";
    }
  }

  function submitNpcSay(): void {
    const npc = app.tacsim.focusedNpc;
    const trimmed = npcSayDraft.trim();
    if (!npc || !trimmed) return;
    onCmd(`say ${npc.name}, ${trimmed}`);
    npcSayDraft = "";
  }

  let hullRollSeq = 0;

  function rollHullName(): void {
    const prev = hullNameDraft.trim();
    let next = suggestUniqueHullName(Date.now() + ++hullRollSeq * 137);
    if (next === prev) {
      next = suggestUniqueHullName(Date.now() + ++hullRollSeq * 271);
    }
    hullNameDraft = next;
  }

  function submitCoopEnroll(): void {
    const chosen = hullNameDraft.trim() || app.tacsim.coopSuggestedHull;
    onCmd(`+coop/enroll ${chosen}`);
  }

  const activeCharterHullName = $derived(
    app.tacsim.ambient?.ownHullName ||
      trade.hullName ||
      (trade.hullId ? `Hull ${trade.hullId}` : ""),
  );
  const showPostEnrollCharterCard = $derived(
    Boolean(activeCharterHullName) && questCoopAction?.kind !== "enroll",
  );

  const simSlots = $derived(
    trade.simulator?.slots && trade.simulator.slots.length > 0
      ? trade.simulator.slots
      : app.tacsim.ambient.simSlots,
  );

  /** Keeps the newest line of the answers in view. */</script>

<svelte:window onkeydown={onWindowKeyDown} />

{#snippet notShown(count: number | undefined)}
  {#if count}<p class="muted">{count} more not shown.</p>{/if}
{/snippet}

{#snippet payButton(debt: DebtCard | DebtPaydownItem, label: string)}
  {#if debt.pay.offered}
    {@const armed = twice.armed(debt.payCommand, debtNames(debt))}
    <button
      type="button"
      class="sellbtn sm"
      class:armed
      title={debt.pay.reason ?? undefined}
      disabled={debt.pay.disabled || paying.out}
      onclick={() => payDebt(debt.payCommand, debt)}
    >
      {paying.words === debt.payCommand ? SENT : `${armed ? "Confirm Pay" : label} (${debt.amountText})`}
    </button>
  {/if}
{/snippet}

{#snippet buyButton(items: readonly Purchase[], label: string, look = "buybtn")}
  {@const lines = buyLines(items)}
  {@const words = lines.join("\n")}
  {@const armed = twice.armed(lines, totalOf(items))}
  {@const sent = buyOut && (buying.words === words || buyingRun === words)}
  <button type="button" class={look} class:armed disabled={buyOut} onclick={() => buyAll(items)}>
    {sent ? SENT : armed ? `Confirm ${label}` : label}
  </button>
{/snippet}

{#snippet tradeTroubleLine()}
  {#if tradeTrouble}
    <PortSection view={tradeTrouble} onRefresh={() => app.tacsim.requestPortTrade()}>
      {#snippet children()}{/snippet}
    </PortSection>
  {/if}
{/snippet}

<!-- What the server answered. Every dialog draws it, since it covers the scrollback. -->
{#snippet serverLines()}
  {#if app.tacsim.modalLog.length > 0}
    <div class="modal-log" aria-label="terminal output" use:followTail={app.tacsim.modalLog}>
      {#each app.tacsim.modalLog as ln, idx (idx)}
        <div>{ln}</div>
      {/each}
    </div>
  {/if}
{/snippet}

{#if modal !== null}
  <div
    class="tac-backdrop"
    role="presentation"
    onclick={() => app.tacsim.closeModal()}
  >
    {#if modal === "avatar"}
      <div
        class="desk"
        role="presentation"
        onclick={(ev) => ev.stopPropagation()}
        onkeydown={(ev) => {
          if (ev.key === "Escape") {
            ev.preventDefault();
            ev.stopPropagation();
            app.tacsim.closeModal();
          }
        }}
      >
        <TacsimAvatarModal {app} onClose={() => app.tacsim.closeModal()} />
        {@render serverLines()}
      </div>
    {:else if modal === "world"}
      <div
        class="desk"
        role="presentation"
        onclick={(ev) => ev.stopPropagation()}
        onkeydown={(ev) => {
          if (ev.key === "Escape") {
            ev.stopPropagation();
            app.tacsim.closeModal();
          }
        }}
      >
        <TacsimWorldModal {app} {onCmd} onClose={() => app.tacsim.closeModal()} />
        {@render serverLines()}
      </div>
    {:else if modal === "squad"}
      <div
        class="desk"
        role="presentation"
        onclick={(ev) => ev.stopPropagation()}
        onkeydown={(ev) => {
          if (ev.key === "Escape") {
            ev.stopPropagation();
            app.tacsim.closeModal();
          }
        }}
      >
        <TacsimSquadModal {app} {onCmd} onClose={() => app.tacsim.closeModal()} />
        {@render serverLines()}
      </div>
    {:else}
    <div
      bind:this={modalEl}
      class="tac-modal"
      class:wide={modal === "trade" || modal === "inventory" || modal === "sailing" || modal === "sim"}
      role="dialog"
      aria-label="port terminal dialog"
      tabindex="-1"
      onclick={(ev) => ev.stopPropagation()}
      onkeydown={(ev) => {
        if (ev.key === "Escape") {
          ev.preventDefault();
          ev.stopPropagation();
          app.tacsim.closeModal();
        }
      }}
    >
      {#if modal === "trade" || modal === "sailing"}
        <header class="mhead">
          <div>
            <h2>{trade.venueLabel.toUpperCase()}</h2>
            <span class="sub">Liquid Balance: <strong class="cr">{trade.creditsText}</strong></span>
          </div>
          <div class="tab-switch">
            <button
              type="button"
              class="tbtn"
              class:active={modal === "trade" && tradeSubView === "book"}
              onclick={() => {
                openTrade();
              }}
            >
              Commodity Exchange
            </button>
            <button
              type="button"
              class="tbtn"
              class:active={modal === "trade" && tradeSubView === "history"}
              onclick={() => {
                openTrade("history");
                if (questHistoryCode) {
                  historyGood = questHistoryCode;
                }
              }}
            >
              24-Week History
            </button>
            <button
              type="button"
              class="tbtn"
              class:active={modal === "trade" && tradeSubView === "jobs"}
              onclick={() => {
                openTrade("jobs");
                fillTab("+market/jobs");
              }}
            >
              Jobs & Crew
            </button>
            <button
              type="button"
              class="tbtn"
              class:active={modal === "trade" && tradeSubView === "industry"}
              onclick={() => {
                openTrade("industry");
                fillTab("+works");
              }}
            >
              Works & Yard
            </button>
            <button
              type="button"
              class="tbtn"
              class:active={modal === "sailing"}
              onclick={() => {
                app.tacsim.activeModal = "sailing";
                fillTab("+ship/orders");
              }}
            >
              Sailing Plan & Route
            </button>
            <button
              type="button"
              class="tbtn"
              onclick={() => openItemInInventory("")}
            >
              Cargo &amp; Hold [I]
            </button>
            <button type="button" class="ghost" onclick={() => app.tacsim.requestPortTrade()}>
              Refresh
            </button>
            <button type="button" class="ghost" onclick={() => onCmd(`help ${helpPage}`)}>
              Help: {helpPage}
            </button>
            <button type="button" class="ghost" onclick={() => app.tacsim.closeModal()}>✕</button>
          </div>
        </header>
        {#if app.tacsim.helpPage}
          <section class="help-page" aria-label="help page">
            <div class="card-section-head">
              <h4>{app.tacsim.helpPage.title}</h4>
              <button type="button" class="ghost sm" onclick={() => (app.tacsim.helpPage = null)}>Close Help</button>
            </div>
            <pre>{app.tacsim.helpPage.body}</pre>
          </section>
        {/if}
        {@render tradeTroubleLine()}

        <div class="gauges">
          <div
            class="gauge"
            class:quest-target={stowageReadiness?.gaugeKind === "cargo"}
            class:quest-ready={stowageReadiness?.gaugeKind === "cargo" && stowageReadiness.ready}
          >
            <div class="gtop">
              <span>
                {#if stowageReadiness?.gaugeKind === "cargo"}<span class="qtag">{stowageReadiness.ready ? "[READY]" : "[QUEST]"}</span>{" "}{/if}Hold Mass
              </span>
              <span>{noHold ?? `${(st.cargoKg / 1000).toFixed(1)} / ${(st.cargoMaxKg / 1000).toFixed(0)} t`}</span>
            </div>
            <div class="gbar"><div class="gfill mass" style="width: {massPct}%"></div></div>
          </div>
          <div class="gauge">
            <div class="gtop"><span>Packed Vol</span><span>{noHold ?? `${(st.cargoL / 1000).toFixed(1)} / ${(st.cargoMaxL / 1000).toFixed(0)} m³`}</span></div>
            <div class="gbar"><div class="gfill vol" style="width: {volPct}%"></div></div>
          </div>
          <div
            class="gauge"
            class:quest-target={stowageReadiness?.gaugeKind === "propellant" || needsRestockPropellant}
            class:quest-ready={stowageReadiness?.gaugeKind === "propellant" && stowageReadiness.ready}
          >
            <div class="gtop">
              <span>
                {#if stowageReadiness?.gaugeKind === "propellant"}<span class="qtag">{stowageReadiness.ready ? "[READY]" : "[QUEST]"}</span>{" "}{:else if needsRestockPropellant}<span class="qtag">[RESTOCK]</span>{" "}{/if}Reaction Tank
              </span>
              <span>{noHold ?? `${(st.propellantKg / 1000).toFixed(1)} / ${(st.propellantMaxKg / 1000).toFixed(0)} t`}</span>
            </div>
            <div class="gbar"><div class="gfill tank" style="width: {tankPct}%"></div></div>
          </div>
          <div
            class="gauge"
            class:quest-target={stowageReadiness?.gaugeKind === "provisions" || needsRestockProvisions}
            class:quest-ready={stowageReadiness?.gaugeKind === "provisions" && stowageReadiness.ready}
          >
            <div class="gtop">
              <span>
                {#if stowageReadiness?.gaugeKind === "provisions"}<span class="qtag">{stowageReadiness.ready ? "[READY]" : "[QUEST]"}</span>{" "}{:else if needsRestockProvisions}<span class="qtag">[RESTOCK]</span>{" "}{/if}Crew Stores
              </span>
              <span>{noHold ?? `${st.provisionsCrewDays} / ${st.provisionsMaxCrewDays} d`}</span>
            </div>
            <div class="gbar"><div class="gfill stores" style="width: {storesPct}%"></div></div>
          </div>
        </div>

        {#if stowageReadiness || st.cargoLines.length > 0}
          <div class="hold-readiness-strip">
            {#if stowageReadiness}
              <span
                class="hold-quest-pill"
                class:ready={stowageReadiness.ready}
                aria-label="quest cargo readiness"
              >
                <span class="qtag">{stowageReadiness.ready ? "[READY]" : "[QUEST]"}</span>{" "}
                {stowageReadiness.label}: {stowageReadiness.currentQty} / {stowageReadiness.targetQty} {stowageReadiness.unit}
              </span>
            {/if}
            {#each st.cargoLines as lot (`${lot.good}-${lot.label}`)}
              {@const isQuestLot =
                questTradeNeed !== null &&
                (normalizeGoodSlug(lot.good) === questTradeNeed.commoditySlug ||
                  normalizeGoodSlug(lot.label) === questTradeNeed.commoditySlug)}
              <span class="hold-lot-chip" class:quest-lot={isQuestLot}>
                {#if isQuestLot}<span class="qtag">[Q]</span>{" "}{/if}{lot.label}: {lot.qty} {lot.unit}
              </span>
            {/each}
          </div>
        {/if}

        {#if modal === "trade" && tradeSubView === "book"}
          {#if questTradeNeed}
            <div
              class="quest-banner"
              class:ready={Boolean(stowageReadiness?.ready || questTradeReadyToSail)}
              role="status"
              aria-label="active quest trade guidance"
            >
              <div class="qb-text">
                <span class="qtag">[QUEST]{questStepTag}</span>
                <strong>
                  {questTradeNeed.wantsBuy && questTradeNeed.wantsSell
                    ? "BUY/SELL"
                    : questTradeNeed.wantsSell
                      ? "SELL"
                      : "BUY"}
                  {questTradeNeed.targetQuantity} × {questTradeNeed.commoditySlug.replaceAll("_", " ").toUpperCase()}
                </strong>
                <span class="muted">— {questTradeNeed.questTitle}</span>
                {#each secondaryTradeNeeds as extra (extra.commoditySlug)}
                  {@const extraReady = evaluateQuestStowageReadiness(extra, st)?.ready === true}
                  <span class="muted">
                    · Also: {extra.targetQuantity} {extra.commoditySlug.replaceAll("_", " ").toUpperCase()}{extraReady ? " [✓]" : ""}
                  </span>
                {/each}
                {#if questTradeReadyToSail && questDestPort}
                  <span class="qtag">· Haul → {questDestPort.portLabel} (do not sell here)</span>
                  {#if sailingPreflight && (!sailingPreflight.propellantOk || !sailingPreflight.provisionsOk)}
                    <span class="muted">
                      · Top up {!sailingPreflight.propellantOk && !sailingPreflight.provisionsOk
                        ? "Fuel & Stores"
                        : !sailingPreflight.propellantOk
                          ? "Fuel"
                          : "Stores"} before undocking{#if originRestockNeed?.roomName && !hasRestockAskHere}{" "}at {originRestockNeed.roomName}{/if}
                    </span>
                  {/if}
                {:else if questTradeMissingDeskHint}
                  <span class="qtag">· Not listed at this desk — try {questTradeMissingDeskHint}</span>
                {/if}
              </div>
              <div class="qb-text">
                {#if questTradeReadyToSail && questDestPort}
                  <button
                    type="button"
                    class="buybtn"
                    onclick={() => {
                      app.tacsim.selectedDestination = questDestPort.portId;
                      app.tacsim.activeModal = "sailing";
                    }}
                  >
                    Sail → {questDestPort.portLabel}
                  </button>
                {:else if questTradeMissingDeskHint}
                  <button
                    type="button"
                    class="ghost sm"
                    onclick={() => app.tacsim.closeModal()}
                  >
                    Walk → {questTradeMissingDeskHint}
                  </button>
                {/if}
                <button
                  type="button"
                  class="qbtn-gold"
                  onclick={() => applyGlobalQtyPreset(questTradeNeed.targetQuantity)}
                >
                  Set Quest Qty ({questTradeNeed.targetQuantity})
                </button>
              </div>
            </div>
          {:else if refitHoldReadiness && questCoopAction?.kind === "refit"}
            <div
              class="quest-banner"
              class:ready={refitHoldReadiness.ready}
              role="status"
              aria-label="active quest refit hold clearing"
            >
              <div class="qb-text">
                <span class="qtag">[QUEST]{questStepTag}</span>
                {#if refitHoldReadiness.ready}
                  <strong>[REFIT HOLD CLEAR]</strong>
                  <span class="muted">
                    — Cargo empty (tank &amp; stores OK) · Ready for +coop/refit prospector at Registry &amp; Co-op Desk
                  </span>
                {:else}
                  <strong>[REFIT PREP] EMPTY HOLD BEFORE REFIT</strong>
                  <span class="muted">
                    — Cargo {(refitHoldReadiness.cargoKg / 1000).toFixed(1)}t remaining (tank &amp; stores OK) · Sell stowed lots below before +coop/refit prospector
                  </span>
                {/if}
              </div>
              {#if refitHoldReadiness.ready}
                <button
                  type="button"
                  class="buybtn"
                  onclick={() => {
                    app.tacsim.activeModal = "coop";
                  }}
                >
                  Co-op Desk (+coop/refit)
                </button>
              {:else if refitClearActions.length > 0}
                <div class="qb-text">
                  {#each refitClearActions as entry (entry.bid.listingId)}
                    <button
                      type="button"
                      class="sellbtn"
                      onclick={() => app.tacsim.sellListing(entry.bid, entry.qty, false)}
                    >
                      Sell Leftover {entry.qty} {entry.bid.itemName} ({entry.revText})
                    </button>
                  {/each}
                </div>
              {/if}
            </div>
          {:else if originRestockNeed && (isPreExpeditionMining || isBetweenStepsCrossPort)}
            <div class="quest-banner" role="status" aria-label="active quest expedition restock">
              <div class="qb-text">
                <span class="qtag">[RESTOCK]{questStepTag}</span>
                <strong>
                  {#if originRestockNeed.commoditySlug === "provisions"}
                    BUY PROVISIONS
                  {:else}
                    BUY PROPELLANT
                  {/if}
                </strong>
                <span class="muted">
                  — {originRestockNeed.questTitle} · {#if isPreExpeditionMining}Top up before surface expedition{:else}Top up before departing for next guided step{/if}{#if !hasRestockAskHere && originRestockNeed.roomName}{" "}at {originRestockNeed.roomName}{/if}
                </span>
              </div>
              <div class="qb-text">
                {#if !hasRestockAskHere && originRestockNeed.roomName}
                  <button
                    type="button"
                    class="ghost sm"
                    onclick={() => app.tacsim.closeModal()}
                  >
                    Walk → {originRestockNeed.roomName}
                  </button>
                {/if}
                <button
                  type="button"
                  class="qbtn-gold"
                  onclick={() => applyGlobalQtyPreset(originRestockNeed.targetQuantity)}
                >
                  Set Quest Qty ({originRestockNeed.targetQuantity})
                </button>
              </div>
            </div>
          {:else if questMiningHoldState === "recover" && questMining}
            <div class="quest-banner recover" role="status" aria-label="active quest rig recovery required">
              <div class="qb-text">
                <span class="qtag">[RECOVER RIG FIRST]{questStepTag}</span>
                <strong>STOW MINED {questMining.targetOreSlug.replaceAll("_", " ").toUpperCase()}</strong>
                <span class="muted">— Recover surface rig (+tv/1 recover go) before returning to turn in</span>
              </div>
              <button
                type="button"
                class="qbtn-gold recover"
                onclick={() => {
                  onCmd("+tv/1 recover go");
                  app.tacsim.closeModal();
                }}
              >
                Recover Rig (+tv/1 recover go)
              </button>
            </div>
          {:else if questReadyTurnIn}
            <div class="quest-banner ready" role="status" aria-label="active quest ready to turn in">
              <div class="qb-text">
                <span class="qtag">[QUEST READY]{questReadyTurnIn.stepTag}</span>
                <strong>{questReadyTurnIn.title}</strong>
                <span class="muted">
                  {#if questReadyTurnIn.canFinishNow}
                    — Ready to turn in to {questReadyTurnIn.turnInName} here
                  {:else}
                    — Return to {questReadyTurnIn.turnInName}{questReadyTurnIn.nextRoomName
                      ? ` (${questReadyTurnIn.nextRoomName})`
                      : ""}
                  {/if}
                </span>
              </div>
              <div class="qb-text">
                {#if questReadyTurnIn.canFinishNow}
                  <button
                    type="button"
                    class="buybtn"
                    onclick={() => {
                      onCmd(questReadyTurnIn.finishCmd);
                      app.tacsim.closeModal();
                    }}
                  >
                    Turn In Now (?)
                  </button>
                {/if}
                <button
                  type="button"
                  class="qbtn-gold"
                  onclick={() => {
                    app.tacsim.closeModal();
                    app.quests.openQuestDialog(questReadyTurnIn.key);
                  }}
                >
                  Open Quest Dialog
                </button>
              </div>
            </div>
          {/if}
          {#if secondaryReadyHere && (questTradeNeed || (refitHoldReadiness && questCoopAction?.kind === "refit") || (originRestockNeed && (isPreExpeditionMining || isBetweenStepsCrossPort)) || (questMiningHoldState === "recover" && questMining))}
            <div class="quest-banner ready" role="status" aria-label="secondary quest ready to turn in">
              <div class="qb-text">
                <span class="qtag">[? READY HERE]</span>
                <strong>{secondaryReadyHere.title}</strong>
                <span class="muted">— Ready to turn in to {secondaryReadyHere.turnInName || "quest contact"} here</span>
              </div>
              <div class="qb-text">
                <button
                  type="button"
                  class="buybtn"
                  onclick={() => {
                    onCmd(secondaryReadyHere.finishCmd);
                    app.tacsim.closeModal();
                  }}
                >
                  Turn In Now (?)
                </button>
                <button
                  type="button"
                  class="qbtn-gold"
                  onclick={() => {
                    app.tacsim.closeModal();
                    app.quests.openQuestDialog(secondaryReadyHere.key);
                  }}
                >
                  Open Quest Dialog
                </button>
              </div>
            </div>
          {/if}

          {#if routeSupplyTopUpPlan && routeSupplyTopUpPlan.items.length > 0}
            <div class="quest-banner" role="status" aria-label="route supply top-up">
              <div class="qb-text">
                <span class="qtag">[ROUTE TOP-UP]</span>
                <strong>{routeSupplyTopUpPlan.destLabel}:</strong>
                <span class="muted">
                  {#each routeSupplyTopUpPlan.items as tu, idx (tu.slug)}
                    {#if idx > 0}{" "}·{" "}{/if}{tu.slug === "propellant" ? "Fuel" : "Stores"} {tu.haveQty}/{tu.needQty}{tu.unit} (+{tu.qty}{tu.unit})
                  {/each}
                </span>
              </div>
              <div class="act-row">
                {#if routeSupplyTopUpPlan.canBuyAll}
                  {@render buyButton(routeSupplyTopUpPlan.items, `Top Up All (${routeSupplyTopUpPlan.totalCostText})`, "qbtn-gold")}
                {/if}
                {#each routeSupplyTopUpPlan.items as tu (tu.slug)}
                  {@render buyButton([tu], `${tu.label} (${tu.costText})`)}
                {/each}
              </div>
            </div>
          {/if}

          {#if sellableCargoOffers.length > 0}
            <div class="quest-banner sell-payday" role="status" aria-label="sell cargo payday">
              <div class="qb-text">
                <span class="qtag">[SELL CARGO]</span>
                <strong>
                  {sellableCargoOffers[0]!.sellQty} {sellableCargoOffers[0]!.unit} {sellableCargoOffers[0]!.bid.itemName} → {sellableCargoOffers[0]!.bid.vendorName}
                </strong>
                <span class="muted">
                  +{(sellableCargoOffers[0]!.grossMinor / 100).toFixed(2)}cr ({sellableCargoOffers[0]!.bid.unitPriceText}){#if !sellableCargoOffers[0]!.sellAll}{" "}· {sellableCargoOffers[0]!.sellQty} of {sellableCargoOffers[0]!.heldQty} {sellableCargoOffers[0]!.unit} aboard{/if}
                </span>
                {#if holdLiquidation?.hasCostBasis}
                  <span
                    class="liq-pnl-pill"
                    class:pos={holdLiquidation.estRealizedNetPnlMinor >= 0}
                    class:neg={holdLiquidation.estRealizedNetPnlMinor < 0}
                  >
                    Est. Net {holdLiquidation.estRealizedNetPnlMinor >= 0 ? "+" : "-"}{Math.round(Math.abs(holdLiquidation.estRealizedNetPnlMinor) / 100)}cr
                  </span>
                {/if}
                {#if holdLiquidation?.hasUnknownCost}
                  <span class="muted">Cost unknown for {holdLiquidation.hasCostBasis ? "some of it" : "this cargo"}</span>
                {/if}
                {#if holdLiquidation && holdLiquidation.totalLotCount >= 2}
                  <span class="liq-total-pill">
                    All {holdLiquidation.totalLotCount} lots: +{Math.round(holdLiquidation.totalGrossMinor / 100)}cr
                  </span>
                {/if}
                {#if holdLiquidation && holdLiquidation.holdBackCount > 0}
                  <span class="liq-holdback-pill" role="alert">
                    Hold Back: {holdLiquidation.topHoldBackItemLabel} pays +{Math.round(holdLiquidation.topHoldBackExtraMinor / 100)}cr more at {holdLiquidation.topHoldBackPortLabel}
                  </span>
                {/if}
              </div>
              <div class="act-row">
                {#if holdLiquidation && holdLiquidation.totalLotCount >= 2}
                  <button
                    type="button"
                    class="sell-all-lots-btn"
                    class:armed={twice.armed(sellAllHoldCmds, sellAllHoldNames)}
                    disabled={portAshoreBlocked}
                    title={portHullWrecked
                      ? "Hull wrecked — cargo liquidation unavailable"
                      : portDockingActive
                        ? "6-DOF docking active — abort dock first"
                        : portUnderWay
                          ? "Ship under way — dock to sell cargo"
                          : twice.armed(sellAllHoldCmds, sellAllHoldNames)
                            ? "Click again to liquidate all matching cargo lots here"
                            : "Arm bulk liquidation of all locally matched cargo lots"}
                    onclick={handleSellAllHoldClick}
                  >
                    {#if portHullWrecked}
                      Hull Wrecked
                    {:else if portDockingActive}
                      Docking Active
                    {:else if portUnderWay}
                      Under Way
                    {:else if twice.armed(sellAllHoldCmds, sellAllHoldNames)}
                      Confirm Sell All ({holdLiquidation.totalLotCount})
                    {:else}
                      Sell All {holdLiquidation.totalLotCount} Lots (+{Math.round(holdLiquidation.totalGrossMinor / 100)}cr)
                    {/if}
                  </button>
                {/if}
                {#each sellableCargoOffers.slice(0, 2) as offer (offer.bid.listingId)}
                  <button
                    type="button"
                    class="qbtn-gold"
                    onclick={() =>
                      onCmd(
                        formatOneClickSellCommand(
                          offer.bid.listingId,
                          offer.sellQty,
                          offer.sellAll,
                        ),
                      )}
                  >
                    Sell {offer.sellQty} {offer.unit} {offer.bid.itemName} (+{(offer.grossMinor / 100).toFixed(2)}cr)
                  </button>
                {/each}
              </div>
            </div>
          {/if}

          {#if profitableCorridorLoad}
            <div
              class="quest-banner ready arb-banner"
              role="status"
              aria-label="profitable corridor cargo loader"
              data-bulletin-arbitrage={profitableCorridorLoad.isBulletinBacked ? "1" : "0"}
            >
              <div class="arb-primary-row">
                <div class="qb-text">
                  {#if profitableCorridorLoad.isBulletinBacked}
                    <span class="qtag">[BULLETIN TRADE]</span>
                  {:else}
                    <span class="qtag">[CORRIDOR CARGO]</span>
                  {/if}
                  <strong>
                    {profitableCorridorLoad.qty} {profitableCorridorLoad.ask.itemName} → {profitableCorridorLoad.destLabel}
                  </strong>
                  <span class="muted">
                    Est. +{Math.floor(profitableCorridorLoad.estProfitMinor / 100)}cr profit (+{profitableCorridorLoad.unitProfitCr}cr/unit){#if profitableCorridorLoad.reservedFuelMinor > 0}{" "}· reserving {(profitableCorridorLoad.reservedFuelMinor / 100).toFixed(0)}cr for fuel/stores{/if}
                  </span>
                </div>
                <div class="act-row">
                  {@render buyButton(
                    [profitableCorridorLoad],
                    `Load ${profitableCorridorLoad.qty} ${profitableCorridorLoad.ask.itemName} (${(profitableCorridorLoad.totalCostMinor / 100).toFixed(2)}cr)`,
                  )}
                  <button
                    type="button"
                    class="ghost sm"
                    onclick={() => {
                      app.tacsim.selectedDestination = profitableCorridorLoad.destPortId;
                      app.tacsim.activeModal = "sailing";
                      onCmd(
                        formatCorridorPlanCommand(
                          "plan",
                          profitableCorridorLoad.destPortId,
                          false,
                          currentVenueId,
                        ),
                      );
                    }}
                  >
                    Plot → {profitableCorridorLoad.destLabel}
                  </button>
                  {#if featureSwitches.tradeLoops}
                    <button
                      type="button"
                      class="qbtn-gold"
                      onclick={() => {
                        const cmds = buildArbitrageLoopCommands({
                          goodSlug: profitableCorridorLoad.ask.goodId,
                          quantity: profitableCorridorLoad.qty,
                          askUnitPriceMinor: profitableCorridorLoad.ask.unitPriceMinor,
                          destPortId: profitableCorridorLoad.destPortId,
                          remoteUnitBidMinor: profitableCorridorLoad.remoteUnitBidMinor,
                        });
                        if (cmds.length === 0 || parsedSailingPlan.remainingSlots < cmds.length) return;
                        app.tacsim.selectedDestination = profitableCorridorLoad.destPortId;
                        app.tacsim.activeModal = "sailing";
                        fileSailingRun(cmds);
                      }}
                    >
                      Queue Full Run
                    </button>
                  {/if}
                </div>
              </div>
              {#if bulletinArbitrageOpportunities.length > 1}
                <div class="arb-alt-list" aria-label="bulletin arbitrage opportunities">
                  {#each bulletinArbitrageOpportunities.slice(1) as alt (alt.ask.listingId + ":" + alt.destPortId)}
                    <div class="arb-alt-row">
                      <span class="arb-alt-meta">
                        <strong>{alt.qty} {alt.ask.itemName} → {alt.destLabel}</strong>
                        <span class="muted">
                          Est. +{Math.floor(alt.estProfitMinor / 100)}cr (+{alt.unitProfitCr}cr/u · bid {(alt.remoteUnitBidMinor / 100).toFixed(0)}cr)
                        </span>
                      </span>
                      <span class="act-row">
                        {@render buyButton([alt], `Buy ${alt.qty} (${(alt.totalCostMinor / 100).toFixed(0)}cr)`, "buybtn sm")}
                        <button
                          type="button"
                          class="ghost sm"
                          onclick={() => {
                            app.tacsim.selectedDestination = alt.destPortId;
                            app.tacsim.activeModal = "sailing";
                            onCmd(
                              formatCorridorPlanCommand(
                                "plan",
                                alt.destPortId,
                                false,
                                currentVenueId,
                              ),
                            );
                          }}
                        >
                          Plot → {alt.destLabel}
                        </button>
                      </span>
                    </div>
                  {/each}
                </div>
              {/if}
            </div>
          {/if}

          <div class="qty-row">
            <span class="muted">Lot Quantity:</span>
            {#each [1, 5, 10, 25, "max"] as const as q (q)}
              <button
                type="button"
                class="qchip"
                class:on={app.tacsim.selectedQtyPreset === q}
                onclick={() => applyGlobalQtyPreset(q)}
              >
                {q === "max" ? "Max Fit" : `${q}`}
              </button>
            {/each}
            <div class="book-acct-btns">
              <button type="button" class="ghost sm" onclick={showMine}>My Listings</button>
              <button type="button" class="ghost sm" onclick={showMine}>Open Quotes</button>
              <button
                type="button"
                class="ghost sm"
                onclick={() => {
                  postListingOpen = !postListingOpen;
                  if (postListingOpen && !postTargetDraft && app.tacsim.activeHullRef) {
                    postTargetDraft = app.tacsim.activeHullRef;
                  }
                }}
              >
                {postListingOpen ? "Hide Post Ask" : "Post Listing"}
              </button>
              <button
                type="button"
                class="ghost sm"
                onclick={() => {
                  postBidOpen = !postBidOpen;
                }}
              >
                {postBidOpen ? "Hide Buy Bid" : "Post Bid"}
              </button>
              <button
                type="button"
                class="ghost sm"
                onclick={() => {
                  if (lotInspectorOpen) {
                    lotInspectorOpen = false;
                    hideLines(app.tacsim.inventoryLotsLines);
                  } else {
                    openVaultLotsInspector(st.vaultId ?? trade.locker?.vaultId);
                  }
                }}
              >
                {lotInspectorOpen ? "Hide Lots" : "Inspect Lots"}
              </button>
              <button type="button" class="ghost sm" onclick={showLocker}>Check Locker</button>
              <button type="button" class="ghost sm" onclick={openLocker}>Open Locker</button>
              <button type="button" class="ghost sm" onclick={() => openTrade("history")}>Arrears & Debts</button>
            </div>
          </div>

          {#if postListingOpen || postBidOpen || lotInspectorOpen || showsDesk || showsLots || bidDetail}
            <section class="personal-desk" aria-label="my listings and open quotes">
              <div class="card-section-head">
                <h3>
                  My Market Desk{#if listingsView.state === "data"}{" "}({listingPlaces(listingsView.data)}){/if}
                </h3>
                <div class="act-row">
                  {#if stalePersonalListings.length >= 2}
                    <button
                      type="button"
                      class="sellbtn sm"
                      class:armed={twice.armed(withdrawAllStaleCmds, FORFEITS_LISTING_FEE)}
                      onclick={handleWithdrawAllStaleListings}
                    >
                      {twice.armed(withdrawAllStaleCmds, FORFEITS_LISTING_FEE)
                        ? `Confirm Withdraw All (${stalePersonalListings.length})`
                        : `Withdraw All Undercut (${stalePersonalListings.length})`}
                    </button>
                  {/if}
                  <button type="button" class="ghost sm" onclick={() => askFinance("my_listings")}>
                    Refresh Listings
                  </button>
                  <button type="button" class="ghost sm" onclick={() => askFinance("my_orders")}>
                    Refresh Quotes
                  </button>
                </div>
              </div>
              {#if postListingOpen}
                {@const postPricing = evaluatePersonalPostPricing(
                  postPricingGoodRef || postTargetDraft,
                  postPriceCrDraft,
                  app.tacsim.trade,
                  app.tacsim.trade.stowage,
                )}
                {@const invalidPostTarget =
                  postTargetDraft.trim().length > 0 && !isValidPersonalPostTarget(postTargetDraft)}
                <div class="post-listing-row" aria-label="post personal market listing">
                  <input
                    type="text"
                    class="mini-input"
                    aria-label="listing lot or hull ref"
                    bind:value={postTargetDraft}
                    placeholder="Lot ID (16 hex) or #Hull"
                  />
                  <label class="post-num-field">
                    <span class="muted">Price (cr)</span>
                    <input
                      type="number"
                      min="1"
                      step="1"
                      class="mini-input num"
                      aria-label="listing unit price credits"
                      bind:value={postPriceCrDraft}
                    />
                  </label>
                  <label class="post-num-field">
                    <span class="muted">Days</span>
                    <input
                      type="number"
                      min="1"
                      max="30"
                      class="mini-input num"
                      aria-label="listing duration days"
                      bind:value={postDaysDraft}
                    />
                  </label>
                  <button
                    type="button"
                    class="buybtn sm"
                    class:armed={twice.armed(personalPostPreviewCmd, personalPostNames)}
                    disabled={personalPostPreviewCmd === null || posting.out}
                    title={personalPostPreviewCmd ?? personalPostWordProblem ?? undefined}
                    onclick={() => sendListing(posting, personalPostPreviewCmd, personalPostNames)}
                  >
                    {posting.out
                      ? SENT
                      : twice.armed(personalPostPreviewCmd, personalPostNames)
                        ? "Confirm Ask"
                        : "Post Ask"}
                  </button>
                </div>
                {#if personalPostWordProblem}
                  <div class="post-listing-row muted" role="alert">{personalPostWordProblem}</div>
                {/if}
                <div class="post-listing-row" aria-label="post ask private otc and org options">
                  <label class="post-num-field">
                    <span class="muted">Private To (optional)</span>
                    <input
                      type="text"
                      class="mini-input"
                      aria-label="ask private buyer name or ref"
                      bind:value={postPrivateToDraft}
                      placeholder="player or #id"
                    />
                  </label>
                  <label class="post-num-field">
                    <span class="muted">Org Seller (as=)</span>
                    <input
                      type="text"
                      class="mini-input"
                      aria-label="ask seller org"
                      bind:value={postAsOrgDraft}
                      placeholder="org alias (optional)"
                    />
                  </label>
                  <label class="post-num-field">
                    <span class="muted">Venue (market=)</span>
                    <input
                      type="text"
                      class="mini-input"
                      aria-label="ask venue override"
                      bind:value={postMarketVenueDraft}
                      placeholder="here (or ceres/stickney)"
                    />
                  </label>
                  {#if st.vaultId || trade.locker?.vaultId}
                    <button
                      type="button"
                      class="ghost sm"
                      onclick={() => openVaultLotsInspector(st.vaultId ?? trade.locker?.vaultId)}
                    >
                      Pick Lot ID…
                    </button>
                  {/if}
                </div>
                {#if parsedInventoryLots.lots.length > 0}
                  <div class="ppa-row" aria-label="discovered vault lot chips">
                    <span class="muted">Vault Lots:</span>
                    {#each parsedInventoryLots.lots as vLot (`pick-${vLot.lotId}`)}
                      <button
                        type="button"
                        class="qchip"
                        class:on={postTargetDraft.trim().toLowerCase() === vLot.lotId}
                        onclick={() => {
                          postTargetDraft = vLot.lotId;
                          postPricingGoodRef = vLot.commodity;
                        }}
                      >
                        {vLot.lotId} ({vLot.quantity} {vLot.commodity} g{vLot.grade})
                      </button>
                    {/each}
                  </div>
                {/if}
                {#if invalidPostTarget}
                  <div class="ppa-row" role="alert" aria-label="invalid personal post target">
                    <span class="muted">
                      Enter a 16-hex lot ID (e.g. lot#0123456789abcdef) or titled #hull ref — goods names are refused by +market/post.
                    </span>
                  </div>
                {/if}
                {#if app.tacsim.trade.stowage.cargoLines.length > 0 || postPricing}
                  <div
                    class="post-pricing-assistant"
                    role="status"
                    aria-label="personal listing pricing assistant"
                  >
                    {#if app.tacsim.trade.stowage.cargoLines.length > 0}
                      <div class="ppa-row">
                        <span class="muted">Hold Price Ref:</span>
                        {#each app.tacsim.trade.stowage.cargoLines as holdLot (`ppa-${holdLot.good}`)}
                          <button
                            type="button"
                            class="qchip"
                            class:on={postPricingGoodRef.trim().toLowerCase() === holdLot.good.toLowerCase()}
                            title="Inspect live book price & prefill suggested ask credits (enter your 16-hex Lot ID above to post)"
                            onclick={() => {
                              postPricingGoodRef = holdLot.good;
                              const hinted = evaluatePersonalPostPricing(
                                holdLot.good,
                                postPriceCrDraft,
                                app.tacsim.trade,
                                app.tacsim.trade.stowage,
                              );
                              if (hinted && hinted.undercutAskCr > 0) {
                                postPriceCrDraft = hinted.undercutAskCr;
                              }
                            }}
                          >
                            {holdLot.label} ({holdLot.qty}{holdLot.unit})
                          </button>
                        {/each}
                      </div>
                    {/if}
                    {#if postPricing}
                      <div class="ppa-row">
                        <span class="muted">
                          Book:{#if postPricing.bestAskMinor > 0}{" "}Best Ask <strong>{formatMinorCredits(postPricing.bestAskMinor)}</strong>{/if}{#if postPricing.bestBidMinor > 0}{" "}· Best Bid <strong>{formatMinorCredits(postPricing.bestBidMinor)}</strong>{/if}
                        </span>
                        {#if postPricing.competitivenessText}
                          <span class="ppa-pill {postPricing.competitivenessKind}">
                            {postPricing.competitivenessText}
                          </span>
                        {/if}
                        {#if postPricing.holdQty > 0 && postPricing.estHoldProceedsMinor > 0}
                          <span class="muted">
                            Hold {postPricing.holdQty}t ≈ <strong>{formatMinorCredits(postPricing.estHoldProceedsMinor)}</strong>
                          </span>
                        {/if}
                      </div>
                      <div class="ppa-row">
                        {#if postPricing.undercutAskCr > 0}
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => (postPriceCrDraft = postPricing.undercutAskCr)}
                          >
                            Undercut Ask ({postPricing.undercutAskCr}cr)
                          </button>
                        {/if}
                        {#if postPricing.matchAskCr > 0}
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => (postPriceCrDraft = postPricing.matchAskCr)}
                          >
                            Match Ask ({postPricing.matchAskCr}cr)
                          </button>
                        {/if}
                        {#if postPricing.matchBidCr > 0}
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => (postPriceCrDraft = postPricing.matchBidCr)}
                          >
                            Match Bid ({postPricing.matchBidCr}cr)
                          </button>
                        {/if}
                      </div>
                    {/if}
                  </div>
                {/if}
              {/if}
              {#if postBidOpen}
                <div class="post-pricing-assistant" aria-label="post player buy bid composer">
                  <div class="ppa-row">
                    <strong>Post Buy Bid (+market/bid)</strong>
                    <span class="muted">
                      Escrows total upfront; goods deliver into your selected vault.
                    </span>
                  </div>
                  <div class="post-listing-row">
                    <label class="post-num-field">
                      <span class="muted">Commodity</span>
                      <select
                        class="mini-input"
                        aria-label="buy bid commodity"
                        bind:value={bidGoodDraft}
                      >
                        {#each BID_COMMODITY_GOODS as g (g.code)}
                          <option value={g.code}>{g.label} ({g.code})</option>
                        {/each}
                      </select>
                    </label>
                    <label class="post-num-field">
                      <span class="muted">Qty</span>
                      <input
                        type="number"
                        min="1"
                        step="1"
                        class="mini-input num"
                        aria-label="buy bid quantity"
                        bind:value={bidQtyDraft}
                      />
                    </label>
                    <label class="post-num-field">
                      <span class="muted">Unit Price (cr)</span>
                      <input
                        type="number"
                        min="1"
                        step="1"
                        class="mini-input num"
                        aria-label="buy bid unit price credits"
                        bind:value={bidPriceCrDraft}
                      />
                    </label>
                    <label class="post-num-field">
                      <span class="muted">Days</span>
                      <input
                        type="number"
                        min="1"
                        max="30"
                        class="mini-input num"
                        aria-label="buy bid duration days"
                        bind:value={bidDaysDraft}
                      />
                    </label>
                  </div>
                  <div class="post-listing-row">
                    <div class="act-row" role="group" aria-label="buy bid destination vault">
                      <span class="muted">Deliver Into:</span>
                      {#if bidLockerVaultId}
                        <span>Port Locker (#{bidLockerVaultId})</span>
                      {:else if lockerUnread}
                        <span class="muted">{LOCKER_UNREAD}</span>
                      {:else}
                        <span class="muted">Open a port locker here first: a hold cannot receive a bid's goods.</span>
                      {/if}
                    </div>
                    <label class="post-num-field">
                      <span class="muted">Private To</span>
                      <input
                        type="text"
                        class="mini-input"
                        aria-label="buy bid private seller"
                        bind:value={bidPrivateToDraft}
                        placeholder="optional"
                      />
                    </label>
                    <label class="post-num-field">
                      <span class="muted">Venue</span>
                      <input
                        type="text"
                        class="mini-input"
                        aria-label="buy bid venue"
                        bind:value={bidMarketVenueDraft}
                        placeholder="here"
                      />
                    </label>
                    <button
                      type="button"
                      class="buybtn sm"
                      class:armed={twice.armed(personalBidPreviewCmd, personalBidNames)}
                      disabled={personalBidPreviewCmd === null || !personalBidAffordable || bidding.out}
                      title={personalBidPreviewCmd ?? personalBidWordProblem ?? "Requires valid commodity, qty, price, and an open port locker"}
                      onclick={postBid}
                    >
                      {bidding.out
                        ? SENT
                        : !personalBidAffordable
                          ? "Insufficient Credits"
                          : twice.armed(personalBidPreviewCmd, personalBidNames)
                            ? `Confirm Buy Bid (${formatMinorCredits(personalBidEscrowMinor)})`
                            : "Post Buy Bid"}
                    </button>
                  </div>
                  {#if personalBidWordProblem}
                    <div class="ppa-row muted" role="alert">{personalBidWordProblem}</div>
                  {/if}
                  {#if personalBidEscrowMinor > 0}
                    <div class="ppa-row">
                      <span class="muted">
                        Escrow Hold: <strong class="cr">{formatMinorCredits(personalBidEscrowMinor)}</strong>
                        {#if hasKnownTradeBalance}
                          {" "}· Available: <strong>{formatMinorCredits(trade.creditsMinor)}</strong>
                        {/if}
                      </span>
                      {#if personalBidPreviewCmd}
                        <code class="muted">{personalBidPreviewCmd}</code>
                      {/if}
                    </div>
                  {/if}
                </div>
              {/if}
              {#if lotInspectorOpen || showsLots}
                <div class="post-pricing-assistant" aria-label="inventory lot inspector and operations">
                  <div class="ppa-row">
                    <strong>
                      Vault Lot Inspector{#if parsedInventoryLots.endpointLabel}{" "}({parsedInventoryLots.endpointLabel}){/if}
                    </strong>
                    <div class="act-row">
                      {#if st.vaultId}
                        <button
                          type="button"
                          class="ghost sm"
                          onclick={() => openVaultLotsInspector(st.vaultId)}
                        >
                          Hold Lots (#{st.vaultId})
                        </button>
                      {/if}
                      {#if trade.locker?.open && trade.locker.vaultId}
                        <button
                          type="button"
                          class="ghost sm"
                          onclick={() => openVaultLotsInspector(trade.locker?.vaultId)}
                        >
                          Locker Lots (#{trade.locker.vaultId})
                        </button>
                      {/if}
                      {#if selectedMergeCmd}
                        <button
                          type="button"
                          class="buybtn sm"
                          onclick={() => {
                            if (selectedMergeCmd) {
                              onCmd(selectedMergeCmd);
                              selectedMergeLotIds = [];
                              const refreshCmd = formatInvLotsCommand(
                                parsedInventoryLots.vaultId ?? st.vaultId ?? trade.locker?.vaultId,
                              );
                              if (refreshCmd) runQuery(refreshCmd);
                            }
                          }}
                        >
                          Merge Selected ({selectedMergeLotIds.length})
                        </button>
                      {/if}
                    </div>
                  </div>
                  {#if parsedInventoryLots.notice}
                    <div class="ppa-row" role="status">
                      <span class="ppa-pill">{parsedInventoryLots.notice}</span>
                    </div>
                  {/if}
                  {#if activeCrystallizeVaultId}
                    <div class="post-listing-row" aria-label="crystallize pooled cargo into lot">
                      <span class="muted">Crystallize Pool:</span>
                      {#if st.vaultId && trade.locker?.open && trade.locker.vaultId}
                        <button
                          type="button"
                          class="qchip"
                          class:on={activeCrystallizeVaultId === st.vaultId}
                          onclick={() => (crystallizeVaultChoice = "hold")}
                        >
                          Hold #{st.vaultId}
                        </button>
                        <button
                          type="button"
                          class="qchip"
                          class:on={activeCrystallizeVaultId === trade.locker.vaultId}
                          onclick={() => (crystallizeVaultChoice = "locker")}
                        >
                          Locker #{trade.locker.vaultId}
                        </button>
                      {/if}
                      <select
                        class="mini-input"
                        aria-label="crystallize good"
                        bind:value={crystallizeGoodDraft}
                      >
                        {#each BID_COMMODITY_GOODS as g (`cry-${g.code}`)}
                          <option value={g.code}>{g.label}</option>
                        {/each}
                      </select>
                      <input
                        type="number"
                        min="1"
                        step="1"
                        class="mini-input num"
                        aria-label="crystallize quantity"
                        bind:value={crystallizeQtyDraft}
                      />
                      <input
                        type="number"
                        min="0"
                        max="100"
                        step="1"
                        class="mini-input num"
                        aria-label="crystallize grade"
                        title="Optional grade 0-100"
                        bind:value={crystallizeGradeDraft}
                      />
                      <button
                        type="button"
                        class="buybtn sm"
                        disabled={crystallizePreviewCmd === null}
                        onclick={() => {
                          if (crystallizePreviewCmd) {
                            onCmd(crystallizePreviewCmd);
                            const refreshCmd = formatInvLotsCommand(activeCrystallizeVaultId);
                            if (refreshCmd) runQuery(refreshCmd);
                          }
                        }}
                      >
                        Crystallize Lot
                      </button>
                    </div>
                  {/if}
                  {#if parsedInventoryLots.lots.length > 0}
                    <div class="action-cards">
                      {#each parsedInventoryLots.lots as lot (lot.lotId)}
                        {@const splitDraft = lotSplitQtyById[lot.lotId] ?? Math.max(1, Math.floor(lot.quantity / 2))}
                        {@const isMergeChecked = selectedMergeLotIds.includes(lot.lotId)}
                        <div class="action-card">
                          <div class="ac-main">
                            <div class="ac-top">
                              <span class="kind-pill">{lot.lotId}</span>
                              <strong>{lot.quantity} × {lot.commodity}</strong>
                              <span class="muted">Grade {lot.grade}</span>
                            </div>
                          </div>
                          <div class="ac-btns">
                            <button
                              type="button"
                              class="ghost sm"
                              onclick={() => {
                                postListingOpen = true;
                                postTargetDraft = lot.lotId;
                                postPricingGoodRef = lot.commodity;
                              }}
                            >
                              Post Ask
                            </button>
                            <button
                              type="button"
                              class="ghost sm"
                              onclick={() => {
                                const cmd = formatInvLotInspectCommand(lot.lotId);
                                if (cmd) runQuery(cmd);
                              }}
                            >
                              Lineage
                            </button>
                            <button
                              type="button"
                              class="qchip"
                              class:on={isMergeChecked}
                              onclick={() => toggleMergeLot(lot.lotId)}
                            >
                              {isMergeChecked ? "Merge ✓" : "Merge +"}
                            </button>
                            {#if lot.quantity >= 2}
                              <input
                                type="number"
                                min="1"
                                max={lot.quantity - 1}
                                step="1"
                                class="mini-input num"
                                aria-label={`split quantity for ${lot.lotId}`}
                                value={splitDraft}
                                oninput={(e) => {
                                  const v = Number.parseInt((e.currentTarget as HTMLInputElement).value, 10);
                                  lotSplitQtyById = {
                                    ...lotSplitQtyById,
                                    [lot.lotId]: Number.isFinite(v) ? Math.max(1, Math.min(lot.quantity - 1, v)) : 1,
                                  };
                                }}
                              />
                              <button
                                type="button"
                                class="ghost sm"
                                onclick={() => {
                                  const cmd = formatInvSplitCommand(lot.lotId, splitDraft);
                                  if (cmd) {
                                    onCmd(cmd);
                                    const refreshCmd = formatInvLotsCommand(lot.vaultId ?? parsedInventoryLots.vaultId);
                                    if (refreshCmd) runQuery(refreshCmd);
                                  }
                                }}
                              >
                                Split
                              </button>
                            {/if}
                            <button
                              type="button"
                              class="sellbtn sm"
                              class:armed={twice.armed(formatInvDissolveCommand(lot.lotId))}
                              onclick={() => {
                                const cmd = formatInvDissolveCommand(lot.lotId);
                                if (cmd && twice.press(cmd)) {
                                  onCmd(cmd);
                                  const refreshCmd = formatInvLotsCommand(lot.vaultId ?? parsedInventoryLots.vaultId);
                                  if (refreshCmd) runQuery(refreshCmd);
                                }
                              }}
                            >
                              {twice.armed(formatInvDissolveCommand(lot.lotId)) ? "Confirm Dissolve" : "Dissolve"}
                            </button>
                          </div>
                        </div>
                      {/each}
                    </div>
                  {:else if parsedInventoryLots.empty}
                    <p class="muted sailing-empty-hint">
                      No exact crystallized lots in this vault yet. Crystallize pooled cargo above to post an exact lot ask.
                    </p>
                  {/if}
                  {#if parsedInventoryLots.continuationCmd}
                    <div class="ppa-row">
                      <button
                        type="button"
                        class="ghost sm"
                        onclick={() => {
                          if (parsedInventoryLots.continuationCmd) runQuery(parsedInventoryLots.continuationCmd);
                        }}
                      >
                        Load More Lots
                      </button>
                    </div>
                  {/if}
                  {#if parsedInventoryLots.inspectedDetail}
                    {@const det = parsedInventoryLots.inspectedDetail}
                    <div class="ppa-row" aria-label="lot lineage detail">
                      <strong>{det.lotId}</strong>
                      <span class="muted">
                        {det.quantity} {det.commodity} (grade {det.grade}) at {det.endpointText} · depth {det.lineageDepth}
                      </span>
                      {#each det.lineageLines as lLine (`lin-${lLine}`)}
                        <span class="muted">· {lLine}</span>
                      {/each}
                    </div>
                  {/if}
                </div>
              {/if}
              {#if bidDetail}
                <div class="post-pricing-assistant" aria-label="listing details">
                  <div class="ppa-row" aria-label="listing supply detail">
                    <span class="kind-pill">Bid #{bidDetail.listingId}</span>
                    <strong>{bidDetail.itemName}</strong>
                    <span class="muted">{bidDetail.wantedQuantity ?? bidDetail.quantity} × {bidDetail.unitPriceText} [{trade.venueId}] at {bidDetail.vendorName}</span>
                    {#if bidDetail.isPrivate}<span class="qtag">PRIVATE OTC</span>{/if}
                    <span class="ppa-pill">
                      Supply: {bidDetail.isPersonal ? "a standing bid, escrowed; the bidder buys this" : "a standing bid; the house buys this"}
                    </span>
                    <button type="button" class="ghost sm" onclick={() => (inspectedBid = null)}>Hide</button>
                  </div>
                </div>
              {/if}
              {#if openQuotesAudit.count > 0}
                <div
                  class="open-quotes-audit-bar"
                  class:short={!openQuotesAudit.allAffordable}
                  role="status"
                  aria-label="open buyer quotes summary"
                >
                  <span>
                    Open Quotes ({openQuotesAudit.count}): Total {formatMinorCredits(openQuotesAudit.totalMinor)}
                    {#if openQuotesAudit.shortMinor > 0 && openQuotesAudit.availCreditsMinor !== null}
                      · Short {formatMinorCredits(openQuotesAudit.shortMinor)} ({formatMinorCredits(openQuotesAudit.availCreditsMinor)} avail)
                    {:else if openQuotesAudit.availCreditsMinor !== null}
                      · All Affordable ({formatMinorCredits(openQuotesAudit.availCreditsMinor)} avail)
                    {/if}
                  </span>
                  {#if openQuotesAudit.count >= 2}
                    <button
                      type="button"
                      class="buybtn sm"
                      class:armed={twice.armed(acceptAllQuotesCmds, acceptAllQuotesNames)}
                      disabled={!openQuotesAudit.allAffordable}
                      onclick={handleAcceptAllOpenQuotes}
                    >
                      {#if !openQuotesAudit.allAffordable}
                        Insufficient Credits
                      {:else if twice.armed(acceptAllQuotesCmds, acceptAllQuotesNames)}
                        Confirm Accept All ({openQuotesAudit.count})
                      {:else}
                        Accept All Open ({openQuotesAudit.count} · {formatMinorCredits(openQuotesAudit.totalMinor)})
                      {/if}
                    </button>
                  {/if}
                </div>
              {/if}
              {#if showsDesk}
                <PortSection view={listingsView} onRefresh={() => askFinance("my_listings")}>
                  {#snippet children(section)}
                    <div class="action-cards" aria-label="my listings">
                      {#each ownListings ?? [] as item, i (i)}
                        {@const audit = personalListingAudits.get(item.listingId) ?? null}
                        <div class="action-card" class:warn-card={Boolean(audit?.isStale)}>
                          <div class="ac-main">
                            <div class="ac-top">
                              <span class="kind-pill">{item.side === "bid" ? "My Bid" : "My Ask"} #{item.listingId}</span>
                              <strong>{item.itemName}</strong>
                              <span class="muted">[{item.portName}]</span>
                              {#if item.privateTo}
                                <span class="qtag">PRIVATE</span>
                                <span class="muted">to {item.privateTo}</span>
                              {/if}
                              {#if item.orgLabel}
                                <span class="kind-pill">Org: {item.orgLabel}</span>
                              {/if}
                              {#if audit}
                                <span
                                  class="listing-audit-pill"
                                  class:top={audit.statusKind === "top"}
                                  class:tied={audit.statusKind === "tied"}
                                  class:stale={audit.isStale}
                                >
                                  {audit.badgeText}
                                </span>
                              {/if}
                            </div>
                            <span class="muted">
                              {item.quantity ?? "unknown"} × <strong class="cr">{item.unitPriceText}</strong> · {item.standing}
                            </span>
                            {#if item.withdraw.reason}<span class="muted">{item.withdraw.reason}</span>{/if}
                          </div>
                          <div class="ac-btns">
                            {#if audit && audit.isStale && item.side === "ask" && audit.suggestedRepriceCr > 0}
                              <span class="muted" title="Suggested competitive undercut if reposting by 16-hex lot ID">
                                Target ~{audit.suggestedRepriceCr}cr
                              </span>
                            {/if}
                            {#if item.withdraw.offered}
                              <button
                                type="button"
                                class="sellbtn sm"
                                class:armed={twice.armed(item.withdrawCommand, FORFEITS_LISTING_FEE)}
                                title="Withdrawing cancels the listing and forfeits the listing fee — click twice to confirm"
                                disabled={item.withdraw.disabled || withdrawing.out}
                                onclick={() => handleWithdrawSingleListing(item.withdrawCommand)}
                              >
                                {withdrawing.words === item.withdrawCommand
                                  ? SENT
                                  : twice.armed(item.withdrawCommand, FORFEITS_LISTING_FEE)
                                    ? "Confirm Withdraw"
                                    : "Withdraw"}
                              </button>
                            {/if}
                          </div>
                        </div>
                      {:else}
                        <p class="muted sailing-empty-hint">{emptyLine(section, "You have nothing listed.")}</p>
                      {/each}
                    </div>
                    {#if cutLine(section)}<p class="muted">{cutLine(section)}</p>{/if}
                  {/snippet}
                </PortSection>
                <PortSection view={ordersView} onRefresh={() => askFinance("my_orders")}>
                  {#snippet children(section)}
                    <div class="action-cards" aria-label="my orders">
                      {#each ownOrders ?? [] as q, i (i)}
                        {@const avail = openQuotesAudit.availCreditsMinor}
                        {@const shortMinor = q.isOpen && avail !== null && q.totalMinor !== null ? Math.max(0, q.totalMinor - avail) : 0}
                        <div class="action-card" class:warn-card={shortMinor > 0}>
                          <div class="ac-main">
                            <div class="ac-top">
                              <span class="kind-pill">Quote #{q.quoteId}</span>
                              <strong>{q.summary}</strong>
                              {#if q.isOpen && avail !== null && q.totalMinor !== null}
                                <span class="quote-afford-pill" class:short={shortMinor > 0}>
                                  {shortMinor > 0 ? `Short ${formatMinorCredits(shortMinor)}` : "Affordable"}
                                </span>
                              {/if}
                            </div>
                            <span class="muted">{q.stateText}</span>
                          </div>
                          {#if q.isOpen}
                            <div class="ac-btns">
                              <button
                                type="button"
                                class="buybtn sm"
                                disabled={shortMinor > 0 || q.totalMinor === null || accepting.out}
                                title={shortMinor > 0 ? "Insufficient credits for this quote" : q.acceptCommand}
                                onclick={() => acceptOrder(q)}
                              >
                                {accepting.words === q.acceptCommand
                                  ? SENT
                                  : shortMinor > 0
                                    ? "Short Credits"
                                    : twice.armed(q.acceptCommand, orderNames(q))
                                      ? `Confirm Accept (${formatMinorCredits(q.totalMinor ?? 0)})`
                                      : "Accept Quote"}
                              </button>
                            </div>
                          {/if}
                        </div>
                      {:else}
                        <p class="muted sailing-empty-hint">{emptyLine(section, "You have no orders.")}</p>
                      {/each}
                    </div>
                    {#if cutLine(section)}<p class="muted">{cutLine(section)}</p>{/if}
                  {/snippet}
                </PortSection>
              {/if}
            </section>
          {/if}

          <div class="exchange-filter-row" role="region" aria-label="exchange search and quick filters">
            <input
              type="search"
              class="mini-input exchange-search-input"
              aria-label="filter exchange listings"
              placeholder="Filter by commodity, vendor, or #id..."
              bind:value={exchangeSearchQuery}
            />
            {#if exchangeSearchQuery.trim().length > 0}
              <button
                type="button"
                class="ghost sm"
                aria-label="clear exchange filter"
                onclick={() => (exchangeSearchQuery = "")}
              >
                Clear
              </button>
            {/if}
            <div class="exchange-quick-chips" role="group" aria-label="exchange quick filters">
              {#each [
                { id: "all" as const, label: "All" },
                { id: "in_hold" as const, label: "In Hold" },
                { id: "profitable" as const, label: "Profitable" },
              ] as chip (chip.id)}
                <button
                  type="button"
                  class="qchip"
                  class:on={!exchangeShowSpreads && exchangeQuickFilter === chip.id}
                  aria-pressed={!exchangeShowSpreads && exchangeQuickFilter === chip.id}
                  onclick={() => {
                    exchangeShowSpreads = false;
                    exchangeQuickFilter = chip.id;
                  }}
                >
                  {chip.label}
                </button>
              {/each}
              <button
                type="button"
                class="qchip spreads-toggle"
                class:on={exchangeShowSpreads}
                aria-pressed={exchangeShowSpreads}
                onclick={() => (exchangeShowSpreads = !exchangeShowSpreads)}
              >
                Spreads ({allBulletinSpreads.length})
              </button>
            </div>
          </div>

          {#if exchangeShowSpreads}
            {#if topRoundTripLoop}
              <div class="round-trip-loop-banner" role="status" aria-label="best round-trip trade loop">
                <div class="rtl-copy">
                  <span class="rtl-badge">Round-Trip Loop</span>
                  <strong>{topRoundTripLoop.portAName} → {topRoundTripLoop.portBName} → {topRoundTripLoop.portAName}</strong>
                  <span class="rtl-leg">
                    Out: {topRoundTripLoop.outQty}t {topRoundTripLoop.outGoodLabel} (+{Math.round(topRoundTripLoop.outProfitMinor / 100)}cr)
                  </span>
                  <span class="rtl-leg">
                    Back: {topRoundTripLoop.backQty}t {topRoundTripLoop.backGoodLabel} (+{Math.round(topRoundTripLoop.backProfitMinor / 100)}cr)
                  </span>
                  <span class="rtl-total">
                    Combined: +{Math.round(topRoundTripLoop.combinedProfitMinor / 100)}cr
                  </span>
                </div>
                <button
                  type="button"
                  class="rtl-queue-btn"
                  class:armed={twice.armed(topRoundTripLoopCmds) && topRoundTripLoop.startsAtCurrentPort}
                  disabled={portSailBlocked || !topRoundTripLoop.startsAtCurrentPort}
                  title={portHullWrecked
                    ? "Hull wrecked — drive offline"
                    : portDockingActive
                      ? "6-DOF docking active — abort dock first"
                      : !topRoundTripLoop.startsAtCurrentPort
                        ? `Starts at ${topRoundTripLoop.portAName} — dock there or filter 'From Here' before queueing`
                        : "Queue both outbound and return sailing plan order legs (click twice to confirm)"}
                  onclick={queueTopRoundTripLoop}
                >
                  {#if portHullWrecked}
                    Hull Wrecked
                  {:else if portDockingActive}
                    Docking Active
                  {:else if !topRoundTripLoop.startsAtCurrentPort}
                    Starts at {topRoundTripLoop.portAName}
                  {:else if twice.armed(topRoundTripLoopCmds)}
                    Confirm Round-Trip (+{Math.round(topRoundTripLoop.combinedProfitMinor / 100)}cr)
                  {:else}
                    Queue Round-Trip (+{Math.round(topRoundTripLoop.combinedProfitMinor / 100)}cr)
                  {/if}
                </button>
              </div>
            {/if}
            <section class="spread-matrix-panel" aria-label="multi-port bulletin spread matrix">
              <div class="spread-matrix-head">
                <div>
                  <h3>Multi-Port Bulletin Spread Matrix</h3>
                  <span class="muted">{bulletinAgeText}</span>
                </div>
                <div class="exchange-quick-chips" role="group" aria-label="spread matrix scope">
                  <button
                    type="button"
                    class="qchip"
                    class:on={!exchangeSpreadsFromHere}
                    aria-pressed={!exchangeSpreadsFromHere}
                    onclick={() => (exchangeSpreadsFromHere = false)}
                  >
                    All Corridors
                  </button>
                  <button
                    type="button"
                    class="qchip"
                    class:on={exchangeSpreadsFromHere}
                    aria-pressed={exchangeSpreadsFromHere}
                    onclick={() => (exchangeSpreadsFromHere = true)}
                  >
                    Buy From Here
                  </button>
                  <button
                    type="button"
                    class="qchip"
                    class:on={exchangeSpreadSort === "spread"}
                    aria-pressed={exchangeSpreadSort === "spread"}
                    onclick={() => (exchangeSpreadSort = "spread")}
                  >
                    Sort: Spread
                  </button>
                  <button
                    type="button"
                    class="qchip"
                    class:on={exchangeSpreadSort === "net_per_day"}
                    aria-pressed={exchangeSpreadSort === "net_per_day"}
                    onclick={() => (exchangeSpreadSort = "net_per_day")}
                  >
                    Sort: Net cr/day
                  </button>
                </div>
              </div>
              {#if visibleBulletinSpreads.length === 0}
                <p class="muted">
                  {#if allBulletinSpreads.length > 0}
                    No bulletin spreads match the current search or scope ({allBulletinSpreads.length} system-wide available).
                  {:else}
                    No profitable multi-port bulletin spreads cached yet — refresh the Exchange to fetch the Daily Port Bulletin.
                  {/if}
                </p>
              {:else}
                <div class="spread-matrix-rows">
                  {#each visibleBulletinSpreads as sp (sp.goodSlug + ":" + sp.buyPortId + ":" + sp.sellPortId)}
                    {@const badge = getCommodityBadge(sp.goodSlug)}
                    <div class="spread-matrix-row" class:buy-here={sp.isBuyAtCurrentPort}>
                      <div class="spread-row-main">
                        <span class="item-badge sm" data-tone={badge.tone} aria-hidden="true">{badge.glyph}</span>
                        <div class="spread-row-copy">
                          <div class="spread-row-title">
                            {#if sp.isBuyAtCurrentPort}
                              <span class="spread-here-pill">Buy Here</span>
                            {/if}
                            <strong>{sp.goodLabel}</strong>
                            <span class="spread-margin">
                              +{Math.floor(sp.unitSpreadMinor / 100)}cr/t (+{sp.roiPct}%)
                            </span>
                          </div>
                          <div class="spread-row-sub muted">
                            Buy {sp.buyPortName} @ {Math.floor(sp.buyAskMinor / 100)}cr → Sell {sp.sellPortName} @ {Math.floor(sp.sellBidMinor / 100)}cr
                            {#if sp.holdLoadQty > 0}
                              {" "}· <strong class="spread-load">Hold {sp.holdLoadQty}t → Est. +{Math.floor(sp.estLoadProfitMinor / 100)}cr</strong>
                            {:else}
                              {" "}· Book {sp.bookDepthQty}t
                            {/if}
                            {#if (sp.routeDays ?? 0) > 0}
                              {" "}· ~{(sp.routeDays ?? 0).toFixed(1)}d ({Math.ceil(sp.estBurnTonnes ?? 0)}t fuel, -{Math.floor((sp.estTripCostMinor ?? 0) / 100)}cr) → Net <strong>{(sp.estNetLoadProfitMinor ?? 0) >= 0 ? "+" : ""}{Math.floor((sp.estNetLoadProfitMinor ?? 0) / 100)}cr</strong> (<strong>{(sp.netProfitPerDayMinor ?? 0) >= 0 ? "+" : ""}{Math.floor((sp.netProfitPerDayMinor ?? 0) / 100)}cr/d</strong>)
                            {/if}
                            {#if sp.refinedProductLabel && (sp.refinedExtraPerInputMinor ?? 0) > 0}
                              {" "}· <span class="ppa-pill">Refine → {sp.refinedProductLabel} (+{Math.floor((sp.refinedExtraPerInputMinor ?? 0) / 100)}cr/t {BEFORE_WORKS_FEE})</span>
                            {/if}
                          </div>
                        </div>
                      </div>
                      <div class="act-row">
                        {#if sp.isBuyAtCurrentPort}
                          <button
                            type="button"
                            class="buybtn sm"
                            onclick={() => {
                              exchangeShowSpreads = false;
                              exchangeQuickFilter = "all";
                              exchangeSearchQuery = sp.goodLabel;
                            }}
                          >
                            Filter Buy
                          </button>
                          {#if sp.holdLoadQty > 0 && featureSwitches.tradeLoops}
                            {@const spCmds = buildArbitrageLoopCommands({
                              goodSlug: sp.goodSlug,
                              quantity: sp.holdLoadQty,
                              askUnitPriceMinor: sp.buyAskMinor,
                              destPortId: sp.sellPortId,
                              remoteUnitBidMinor: sp.sellBidMinor,
                              includeConsumableFill: false,
                            })}
                            <button
                              type="button"
                              class="ghost sm"
                              class:armed={twice.armed(spCmds)}
                              disabled={portSailBlocked}
                              title={portSailBlocked ? "Hull wrecked or docking active" : `Queue buy ${sp.holdLoadQty} ${sp.goodSlug}, depart ${sp.sellPortId}, sell all (click twice to confirm)`}
                              onclick={() => {
                                if (portSailBlocked) return;
                                if (twice.press(spCmds)) fileSailingRun(spCmds);
                              }}
                            >
                              {twice.armed(spCmds) ? "Confirm Load Plan" : "Load Plan"}
                            </button>
                          {/if}
                        {:else}
                          <button
                            type="button"
                            class="ghost sm"
                            disabled={portSailBlocked}
                            title={portSailBlocked ? "Hull wrecked or docking active" : `+ship/plan ${sp.buyPortId}`}
                            onclick={() => {
                              if (portSailBlocked) return;
                              app.tacsim.selectedDestination = sp.buyPortId;
                              app.tacsim.activeModal = "sailing";
                              onCmd(formatCorridorPlanCommand("plan", sp.buyPortId, false, currentVenueId));
                            }}
                          >
                            Plot Buy ({sp.buyPortId})
                          </button>
                        {/if}
                        <button
                          type="button"
                          class="ghost sm"
                          disabled={portSailBlocked}
                          title={portSailBlocked ? "Hull wrecked or docking active" : `+ship/plan ${sp.sellPortId}`}
                          onclick={() => {
                            if (portSailBlocked) return;
                            app.tacsim.selectedDestination = sp.sellPortId;
                            app.tacsim.activeModal = "sailing";
                            onCmd(formatCorridorPlanCommand("plan", sp.sellPortId, false, currentVenueId));
                          }}
                        >
                          Plot Sell ({sp.sellPortId})
                        </button>
                      </div>
                    </div>
                  {/each}
                </div>
              {/if}
            </section>
          {/if}

          <div class="vendor-split">
            <div class="tables">
              <section class="tcol">
                <h3>
                  Port Asks (Buy Into Hold){#if hasExchangeFilterActive}{" "}<span class="muted">({filteredAsks.length}/{orderedAsks.length})</span>{/if}
                </h3>
                {#if filteredAsks.length === 0}
                  {#if hasExchangeFilterActive && orderedAsks.length > 0}
                    <p class="muted">
                      No asks match current filter.
                      <button
                        type="button"
                        class="ghost sm"
                        onclick={() => {
                          exchangeSearchQuery = "";
                          exchangeQuickFilter = "all";
                        }}
                      >
                        Reset Filter
                      </button>
                    </p>
                  {:else}
                    <p class="muted">{boardRead ? "No active vendor asks at this port venue." : "The board has not been read yet."}</p>
                  {/if}
                {:else}
                  <div class="rows">
                    {#each filteredAsks as row (row.listingId)}
                      {@const qty = resolveLotQty(row, false)}
                      {@const ownedQty = getOwnedQuantity(st, row.goodId, row.itemName)}
                      {@const badge = getCommodityBadge(row.goodId)}
                      {@const isTradeMatch = matchesQuestTradeRow(questTradeNeed, row, false)}
                      {@const isRestockMatch = !isTradeMatch && isRestockAsk(row)}
                      {@const isQuestMatch = isTradeMatch || isRestockMatch}
                      {@const marginHint = formatBulletinResaleHint(
                        trade,
                        currentVenueId || trade.venueId || trade.venueLabel,
                        row.goodId,
                        row.unitPriceMinor,
                      )}
                      {@const askPreview = computeAskTradePreview(
                        trade,
                        currentVenueId || trade.venueId || trade.venueLabel,
                        row,
                        qty,
                        app.tacsim.goodsById,
                        st,
                        Boolean(app.tacsim.activeHullRef || trade.hullId),
                      )}
                      {@const fitsNow = askPreview.fitsNow}
                      {@const lineTotalMinor = askPreview.lineTotalMinor}
                      {@const buyCmd = formatOneClickAtomicBuyCommand(row, qty)}
                      {@const buyArmed = twice.armed(buyCmd, buyNames(row, qty))}
                      <div class="lrow" class:quest-match={isQuestMatch}>
                        <div class="lrow-head">
                          <span class="item-badge" data-tone={badge.tone} title={badge.tag} aria-hidden="true">
                            {badge.glyph}
                          </span>
                          <div class="lmeta">
                            <strong>
                              {#if isRestockMatch}<span class="qtag">[RESTOCK]</span>{" "}{:else if isTradeMatch}<span class="qtag">[QUEST]</span>{" "}{/if}{row.itemName}
                              {#if ownedQty > 0}
                                <span class="owned-pill" aria-label={`Owned ${ownedQty} ${row.itemName}`}>Owned: {ownedQty}</span>
                              {/if}
                            </strong>
                            <span class="muted">
                              #{row.listingId} · {row.vendorName} · {row.quantity} {row.unit} avail{#if row.soldWhole}{" "}· sold whole{/if}{#if fitsNow !== null}{" "}· <span class="fits-hint" class:tight={askPreview.exceedsHold}>Fits: {fitsNow} {row.unit}{#if askPreview.exceedsHold}{" "}(Exceeds fit){/if}</span>{/if}
                            </span>
                            {#if marginHint || (qty > 1 && askPreview.projectedProfitMinor) || askPreview.creditShortfallMinor > 0}
                              <div class="lmeta-badges">
                                {#if marginHint}
                                  <span class="corridor-margin-badge">{marginHint}</span>
                                {/if}
                                {#if qty > 1 && askPreview.projectedProfitMinor && askPreview.projectedProfitMinor > 0}
                                  <span class="pnl-pill" data-tone="profit">
                                    Est. +{formatMinorCredits(askPreview.projectedProfitMinor)} total{#if askPreview.bestRemotePortName}{" "}at {askPreview.bestRemotePortName}{/if}
                                  </span>
                                {/if}
                                {#if askPreview.creditShortfallMinor > 0}
                                  <span class="short-pill">
                                    Short {formatMinorCredits(askPreview.creditShortfallMinor)}
                                  </span>
                                {/if}
                              </div>
                            {/if}
                          </div>
                        </div>
                        <div class="lact">
                          <div class="price-stack">
                            <span class="price">{row.unitPriceText}</span>
                            {#if lineTotalMinor > 0}
                              <span class="line-total">={formatMinorCredits(lineTotalMinor)}</span>
                            {/if}
                          </div>
                          <div class="qty-stepper" role="group" aria-label={`Quantity stepper for ${row.itemName}`}>
                            <button
                              type="button"
                              class="step-btn"
                              aria-label={`Decrease quantity for ${row.itemName}`}
                              disabled={row.soldWhole || qty <= 1}
                              onclick={() => stepRowQty(row, -1, false)}
                            >
                              -
                            </button>
                            <span class="step-val">{qty}</span>
                            <button
                              type="button"
                              class="step-btn"
                              aria-label={`Increase quantity for ${row.itemName}`}
                              disabled={qty >= row.quantity}
                              onclick={() => stepRowQty(row, 1, false)}
                            >
                              +
                            </button>
                            <button
                              type="button"
                              class="step-btn max"
                              aria-label={`Max quantity for ${row.itemName}`}
                              disabled={row.soldWhole}
                              onclick={() => setRowMaxQty(row, false)}
                            >
                              Max
                            </button>
                          </div>
                          {#if isTradeMatch && !row.soldWhole && questTradeNeed?.wantsBuy && questTradeNeed.targetQuantity > 0}
                            {@const heldNow =
                              questTradeNeed.commoditySlug === "propellant"
                                ? Math.floor((st.propellantKg ?? 0) / 1000)
                                : questTradeNeed.commoditySlug === "provisions"
                                  ? (st.provisionsCrewDays ?? 0)
                                  : (st.cargoLines ?? []).reduce(
                                      (acc, l) =>
                                        normalizeGoodSlug(l.good) === questTradeNeed.commoditySlug
                                          ? acc + l.qty
                                          : acc,
                                      0,
                                    )}
                            {@const questRemQty = Math.min(
                              row.quantity,
                              Math.max(1, questTradeNeed.targetQuantity - heldNow),
                            )}
                            {@render buyButton([{ ask: row, qty: questRemQty }], `Buy ${questRemQty} ${row.unit} (Quest)`)}
                          {/if}
                          <button
                            type="button"
                            class="buybtn"
                            class:armed={buyArmed}
                            disabled={qty <= 0 || row.quantity <= 0 || buyOut}
                            title={lineTotalMinor > 0 ? `Buy ${qty} ${row.unit} for ${formatMinorCredits(lineTotalMinor)}` : "One-click atomic purchase"}
                            onclick={() => buy(row, qty)}
                          >
                            {buying.words !== null && buying.words === buyCmd
                              ? SENT
                              : buyArmed
                                ? `Confirm Buy (${formatMinorCredits(lineTotalMinor)})`
                                : `Buy ${qty} ${row.unit}`}
                          </button>
                          <button
                            type="button"
                            class="ghost sm"
                            disabled={qty <= 0 || row.quantity <= 0}
                            title={`Lock remote-window quote (+market/quote ${row.listingId}=${qty} remote)`}
                            onclick={() => {
                              const qCmd = formatMarketQuoteCommand(row.listingId, qty, true);
                              if (qCmd) onCmd(qCmd);
                            }}
                          >
                            Remote Quote
                          </button>
                        </div>
                      </div>
                    {/each}
                  </div>
                {/if}
              </section>

              <section class="tcol">
                <div class="card-section-head">
                  <h3>
                    Standing Bids ({activeSellFromVaultId ? `Sell From Locker #${activeSellFromVaultId}` : "Sell From Hold"}){#if hasExchangeFilterActive}{" "}<span class="muted">({filteredBids.length}/{orderedBids.length})</span>{/if}
                  </h3>
                  {#if trade.locker?.open && trade.locker.vaultId}
                    <div class="act-row" role="group" aria-label="bid sell source vault">
                      <button
                        type="button"
                        class="qchip"
                        class:on={exchangeSellSource === "hold"}
                        onclick={() => (exchangeSellSource = "hold")}
                      >
                        From Hold
                      </button>
                      <button
                        type="button"
                        class="qchip"
                        class:on={exchangeSellSource === "locker"}
                        onclick={() => (exchangeSellSource = "locker")}
                      >
                        From Locker (#{trade.locker.vaultId})
                      </button>
                    </div>
                  {/if}
                </div>
                {#if activeSellFromVaultId}
                  <p class="muted">{HOUSE_NEEDS_HOLD_HINT}. A player's own bid takes them from the locker.</p>
                {/if}
                {#if filteredBids.length === 0}
                  {#if hasExchangeFilterActive && orderedBids.length > 0}
                    <p class="muted">
                      No standing bids match current filter.
                      <button
                        type="button"
                        class="ghost sm"
                        onclick={() => {
                          exchangeSearchQuery = "";
                          exchangeQuickFilter = "all";
                        }}
                      >
                        Reset Filter
                      </button>
                    </p>
                  {:else}
                    <p class="muted">{boardRead ? "No standing buyer bids at this port venue." : "The board has not been read yet."}</p>
                  {/if}
                {:else}
                  <div class="rows">
                    {#each filteredBids as row (row.listingId)}
                      {@const qty = resolveLotQty(row, true)}
                      {@const ownedQty = getOwnedQuantity(sellStock, row.goodId, row.itemName)}
                      {@const badge = getCommodityBadge(row.goodId)}
                      {@const isTradeMatch = matchesQuestTradeRow(questTradeNeed, row, true)}
                      {@const isRefitClear = !isTradeMatch && isRefitClearBid(row)}
                      {@const isQuestMatch = isTradeMatch || isRefitClear}
                      {@const bidPreview = computeBidProfitPreview(row, qty, sellStock)}
                      {@const sellBlock = !row.funded
                        ? "Buyer is not currently funded"
                        : activeSellFromVaultId && !row.isPersonal
                          ? HOUSE_NEEDS_HOLD_HINT
                          : !activeSellFromVaultId && !holdSellsHere
                            ? NO_SHIP_HERE_HINT
                            : null}
                      <div class="lrow" class:quest-match={isQuestMatch} class:unfunded={!row.funded}>
                        <div class="lrow-head">
                          <span class="item-badge" data-tone={badge.tone} title={badge.tag} aria-hidden="true">
                            {badge.glyph}
                          </span>
                          <div class="lmeta">
                            <strong>
                              {#if isRefitClear}<span class="qtag">[REFIT CLEAR]</span>{" "}{:else if isTradeMatch}<span class="qtag">[QUEST]</span>{" "}{/if}{row.itemName}
                              {#if ownedQty > 0}
                                <span class="owned-pill" aria-label={`Owned ${ownedQty} ${row.itemName}`}>
                                  {activeSellFromVaultId ? `In Locker: ${ownedQty}` : `Owned: ${ownedQty}`}
                                </span>
                              {:else}
                                <span class="muted none-in-hold">
                                  {activeSellFromVaultId ? "(none in locker)" : "(none in hold)"}
                                </span>
                              {/if}
                            </strong>
                            <span class="muted">
                              #{row.listingId} · {row.vendorName} · wants {row.wantedQuantity ?? row.quantity} {row.unit}{#if !row.funded}{" "}· (unfunded){:else if (row.wantedQuantity ?? 0) > row.quantity}, buys {row.quantity} {row.unit} now{/if}
                            </span>
                            {#if ownedQty > 0 && bidPreview.label}
                              <div class="lmeta-badges">
                                <span class="pnl-pill" data-tone={bidPreview.tone}>{bidPreview.label}</span>
                              </div>
                            {/if}
                          </div>
                        </div>
                        <div class="lact">
                          <div class="price-stack">
                            <span class="price bid">{row.unitPriceText}</span>
                            {#if bidPreview.grossMinor > 0}
                              <span class="line-total bid-rev">=+{formatMinorCredits(bidPreview.grossMinor)}</span>
                            {/if}
                          </div>
                          <div class="qty-stepper" role="group" aria-label={`Sell quantity stepper for ${row.itemName}`}>
                            <button
                              type="button"
                              class="step-btn"
                              aria-label={`Decrease sell quantity for ${row.itemName}`}
                              disabled={sellBlock !== null || qty <= 1}
                              onclick={() => stepRowQty(row, -1, true)}
                            >
                              -
                            </button>
                            <span class="step-val">{qty}</span>
                            <button
                              type="button"
                              class="step-btn"
                              aria-label={`Increase sell quantity for ${row.itemName}`}
                              disabled={sellBlock !== null || qty >= bidSellLimit(row)}
                              onclick={() => stepRowQty(row, 1, true)}
                            >
                              +
                            </button>
                            <button
                              type="button"
                              class="step-btn max"
                              aria-label={`Max sell quantity for ${row.itemName}`}
                              disabled={sellBlock !== null || getSellableQuantity(sellStock, row.goodId, row.itemName) <= 0}
                              onclick={() => setRowMaxQty(row, true)}
                            >
                              Max
                            </button>
                          </div>
                          <button
                            type="button"
                            class="sellbtn"
                            disabled={sellBlock !== null}
                            title={sellBlock ?? (bidPreview.grossMinor > 0 ? `Sell ${qty} ${row.unit} for +${formatMinorCredits(bidPreview.grossMinor)}${activeSellFromVaultId ? ` from locker #${activeSellFromVaultId}` : ""}` : undefined)}
                            onclick={() => app.tacsim.sellListing(row, qty, false, activeSellFromVaultId)}
                          >
                            {!row.funded ? "Unfunded" : sellBlock ? (activeSellFromVaultId ? "Hold Only" : "No Ship Here") : activeSellFromVaultId ? `Sell ${qty} (Locker)` : `Sell ${qty}`}
                          </button>
                          <button
                            type="button"
                            class="ghost sm"
                            disabled={sellBlock !== null}
                            title={sellBlock ?? (activeSellFromVaultId ? `Sell all matching stock from locker #${activeSellFromVaultId}` : undefined)}
                            onclick={() => app.tacsim.sellListing(row, qty, true, activeSellFromVaultId)}
                          >
                            All
                          </button>
                          <button
                            type="button"
                            class="ghost sm"
                            title={`Inspect listing #${row.listingId} supply`}
                            onclick={() => (inspectedBid = row.listingId)}
                          >
                            ?
                          </button>
                        </div>
                      </div>
                    {/each}
                  </div>
                {/if}
              </section>
            </div>

            <aside class="hold-pane" aria-label="your hold and credits">
              <div class="hold-pane-head">
                <div>
                  <h3>Your Hold &amp; Credits</h3>
                  <span class="sub">
                    {activeCharterHullName || "Active Hold"} · <strong class="cr">{trade.creditsText}</strong>
                  </span>
                </div>
                <button
                  type="button"
                  class="ghost sm"
                  onclick={() => openItemInInventory("")}
                  title="Open full Cargo Hold & Inventory Manifest [I]"
                >
                  Inspect [I]
                </button>
              </div>
              <div class="hold-pane-bulletin">{bulletinAgeText}</div>
              {#if allStowedItems.length === 0}
                <p class="muted hold-empty-msg">
                  Hold &amp; lockers are empty. Buy items on the left and watch your inventory increment live here.
                </p>
              {:else}
                <div class="hold-rows">
                  {#each allStowedItems as item (`${item.isSupply ? "s" : "c"}-${item.good}`)}
                    {@const badge = getCommodityBadge(item.good, item.category, item.stowage)}
                    {@const localBid = findLocalFundedBidForItem(item)}
                    {@const bestRemote = getBestBulletinBid(trade, item.good, true, item.qty)}
                    {@const localSellQty = localBid && holdSellsHere ? Math.min(sellableUnits(item), localBid.quantity) : 0}
                    {@const localBidPreview = localBid && localSellQty > 0 ? computeBidProfitPreview(localBid, localSellQty, st) : null}
                    <div class="hold-row">
                      <div class="hold-row-top">
                        <span class="item-badge sm" data-tone={badge.tone} aria-hidden="true">{badge.glyph}</span>
                        <div class="hold-row-meta">
                          <strong>{item.label}</strong>
                          <span class="muted">
                            {item.qty} {item.unit} · {formatMassKg(item.massKg)}{#if (item.volumeL ?? 0) > 0}{" "}· {formatVolumeL(item.volumeL ?? 0)}{/if}
                          </span>
                          {#if item.costSource === "mined"}
                            <span class="hold-cost-line mined">Mined (0.00cr basis)</span>
                          {:else if item.avgCostText}
                            <span class="hold-cost-line">
                              Paid {item.avgCostText}/u ({formatCostBasisSourceLabel(item.costSource)})
                            </span>
                          {:else}
                            <span class="hold-cost-line">Cost unknown</span>
                          {/if}
                          {#if localBidPreview && localBidPreview.label}
                            <span class="hold-pnl-line" data-tone={localBidPreview.tone}>
                              Local sell: {localBidPreview.label}
                            </span>
                          {/if}
                          {#if bestRemote && bestRemote.bestBidText}
                            <span class="hold-bid-hint">
                              Best port bid: {bestRemote.portName} {bestRemote.bestBidText}
                            </span>
                          {/if}
                        </div>
                      </div>
                      <div class="hold-row-acts">
                        <button
                          type="button"
                          class="ghost sm"
                          onclick={() => openItemInInventory(item.good)}
                        >
                          Details
                        </button>
                        {#if localBid && localSellQty > 0}
                          {@const sellAllGrossMinor = localBid.unitPriceMinor > 0 ? localBid.unitPriceMinor * localSellQty : 0}
                          <button
                            type="button"
                            class="sellbtn sm"
                            onclick={() => app.tacsim.sellListing(localBid, 1, false)}
                            title={`Sell 1 ${item.label} to ${localBid.vendorName} (${localBid.unitPriceText})`}
                          >
                            {localBid.unitPriceMinor > 0 ? `Sell 1 (+${Math.round(localBid.unitPriceMinor / 100)}cr)` : "Sell 1"}
                          </button>
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => app.tacsim.sellListing(localBid, localSellQty, true)}
                            title={`Sell all ${item.label} to ${localBid.vendorName}`}
                          >
                            {sellAllGrossMinor > 0 ? `Sell All (+${Math.round(sellAllGrossMinor / 100)}cr)` : "Sell All"}
                          </button>
                        {/if}
                      </div>
                    </div>
                  {/each}
                </div>
              {/if}
            </aside>
          </div>

          {#if trade.hasMore && trade.nextAfterId !== null}
            <div class="foot-row">
              <button
                type="button"
                class="ghost"
                onclick={() => app.tacsim.loadMoreListings()}
              >
                Load More Listings
              </button>
            </div>
          {/if}

        {:else if modal === "trade" && tradeSubView === "history"}
          <div class="econ-pane">
            {#if questTradeNeed}
              <div class="quest-banner" role="status" aria-label="active quest history guidance">
                <div class="qb-text">
                  <span class="qtag">[QUEST]{questStepTag}</span>
                  <strong>24-WEEK TREND: {questTradeNeed.commoditySlug.replaceAll("_", " ").toUpperCase()}</strong>
                  <span class="muted">— {questTradeNeed.questTitle}</span>
                </div>
                <button
                  type="button"
                  class="qbtn-gold"
                  onclick={() => {
                    historyGood = questTradeNeed.commoditySlug;
                  }}
                >
                  Load Quest Trend ({questTradeNeed.commoditySlug})
                </button>
              </div>
            {/if}
            <div class="qty-row">
              <span class="muted">Commodity Series:</span>
              {#each HISTORY_GOODS as g (g.code)}
                {@const isQuestGood = questHistoryCode === g.code}
                <button
                  type="button"
                  class="qchip"
                  class:on={historyGood === g.code}
                  class:quest-match={isQuestGood}
                  onclick={() => {
                    historyGood = g.code;
                  }}
                >
                  {isQuestGood ? `[Q] ${g.label}` : g.label}
                </button>
              {/each}
            </div>

            <div class="act-row">
              <button
                type="button"
                class="buybtn"
                onclick={() => askFinance("market_history")}
              >
                Load 24-Week Trend
              </button>
              <button
                type="button"
                class="ghost"
                onclick={() => {
                  depthOpen = true;
                  askFinance("order_depth");
                }}
              >
                Public Depth
              </button>
              <select
                class="mini-input"
                aria-label="public depth venue"
                bind:value={historyDepthVenue}
                onchange={() => (depthOpen = true)}
              >
                {#each DEPTH_VENUES as dv (dv.id)}
                  <option value={dv.id}>Depth: {dv.label}</option>
                {/each}
              </select>
              <button type="button" class="ghost" onclick={() => askFinance("obligations")}>
                Check Debts
              </button>
            </div>

            {#snippet depthCard(book: DepthBook | null)}
              <div class="depth-ladder-card" role="region" aria-label="public market depth ladder">
                <div class="depth-head">
                  <strong>
                    Public Depth — {historyGood} @ {book?.venue ?? historyDepthVenue}
                  </strong>
                  {#if book && !book.fromBulletin}
                    <div class="depth-tape">
                      <span>Last: <strong>{book.lastTradeText}</strong></span>
                      <span>{book.windowDays}d Band: {book.bandLoText}–{book.bandHiText}</span>
                      <span>{book.windowDays}d Vol: <strong>{book.volumeText}</strong></span>
                      {#if book.totalDepthQty > 0 && book.weightedAvgMinor > 0}
                        <span class="depth-vwap">
                          Depth: {book.totalDepthQty} units · VWAP {formatMinorCredits(book.weightedAvgMinor)}
                        </span>
                      {/if}
                    </div>
                  {:else if book}
                    <div class="depth-tape"><span>{bulletinAgeText}</span></div>
                  {/if}
                </div>
                {#if book === null}
                  <p class="muted depth-empty">What is on this venue book is unknown.</p>
                {:else if book.levels.length > 0}
                  <div class="depth-levels">
                    {#each book.levels as lv, li (li)}
                      <div class="depth-row">
                        <span class="depth-price">{lv.priceText}</span>
                        <div class="depth-bar-track">
                          <div class="depth-bar-fill" style={`width: ${lv.sharePct}%`}></div>
                        </div>
                        <span class="depth-qty">×{lv.quantity}</span>
                        <span class="depth-cum muted">{lv.cumulativeQty === null ? "sold whole" : `cum ${lv.cumulativeQty}`}</span>
                      </div>
                    {/each}
                  </div>
                  {#if book.cut}<p class="muted">{book.cut}</p>{/if}
                {:else}
                  <p class="muted depth-empty">No open public asks on this venue book.</p>
                {/if}
              </div>
            {/snippet}
            {#if depthOpen && historyDepthVenue === ""}
              <PortSection view={depthView} onRefresh={() => askFinance("order_depth")}>
                {#snippet children()}{@render depthCard(depthHere)}{/snippet}
              </PortSection>
            {:else if depthOpen}
              {@render depthCard(bulletinBook(trade.marketBulletins, historyGood, historyDepthVenue))}
            {/if}

            {#if historyLiveCtx}
              <div class="history-live-strip" role="region" aria-label="live exchange book context">
                <div class="hls-meta">
                  <span class="hls-tag">Live Book</span>
                  {#if historyLiveCtx.liveAskMinor > 0}
                    <span class="hls-item">
                      Ask <strong>{formatMinorCredits(historyLiveCtx.liveAskMinor)}</strong>
                      {#if historyLiveCtx.liveAskVsAvgPct !== null}
                        <span
                          class="hls-delta"
                          class:good={historyLiveCtx.liveAskVsAvgPct <= -5}
                          class:warn={historyLiveCtx.liveAskVsAvgPct >= 5}
                        >
                          ({historyLiveCtx.liveAskVsAvgPct >= 0 ? "+" : ""}{Math.round(historyLiveCtx.liveAskVsAvgPct)}% vs 24w)
                        </span>
                      {/if}
                      {#if historyLiveCtx.affordableBuyUnits > 0}
                        <span class="muted">· afford {historyLiveCtx.affordableBuyUnits}</span>
                      {/if}
                    </span>
                  {/if}
                  {#if historyLiveCtx.liveBidMinor > 0}
                    <span class="hls-item">
                      Bid <strong>{formatMinorCredits(historyLiveCtx.liveBidMinor)}</strong>
                      {#if historyLiveCtx.liveBidVsAvgPct !== null}
                        <span
                          class="hls-delta"
                          class:good={historyLiveCtx.liveBidVsAvgPct >= 5}
                          class:warn={historyLiveCtx.liveBidVsAvgPct <= -5}
                        >
                          ({historyLiveCtx.liveBidVsAvgPct >= 0 ? "+" : ""}{Math.round(historyLiveCtx.liveBidVsAvgPct)}% vs 24w)
                        </span>
                      {/if}
                    </span>
                  {/if}
                  {#if historyLiveCtx.holdQty > 0}
                    <span class="hls-item hold">
                      Hold: <strong>{historyLiveCtx.holdQty}{historyLiveCtx.goodSlug === "provisions" ? "d" : "t"}</strong>
                      {#if historyLiveCtx.estHoldLocalProceedsMinor > 0}
                        (~{Math.round(historyLiveCtx.estHoldLocalProceedsMinor / 100)}cr here)
                      {/if}
                    </span>
                  {/if}
                  {#if historyLiveCtx.bestRemoteBidMinor > 0 && historyLiveCtx.bestRemoteBidPortName}
                    <span class="hls-item">
                      Best Remote: <strong>{formatMinorCredits(historyLiveCtx.bestRemoteBidMinor)}</strong> @ {historyLiveCtx.bestRemoteBidPortName}
                      {#if historyLiveCtx.remoteSpreadVsAskMinor > 0}
                        <span class="hls-delta good">
                          (+{Math.round(historyLiveCtx.remoteSpreadVsAskMinor / 100)}cr/t)
                        </span>
                      {/if}
                    </span>
                  {/if}
                </div>
                <div class="hls-actions">
                  {#if historyLiveCtx.canBuyHere || !(historyLiveCtx.canSellHeld && historyLiveCtx.liveBidMinor > 0)}
                    <button
                      type="button"
                      class="buybtn sm"
                      onclick={() => jumpFromHistoryToExchange(historyLiveCtx.goodSlug, false)}
                    >
                      {historyLiveCtx.canBuyHere ? "Buy on Exchange" : "View Exchange"}
                    </button>
                  {/if}
                  {#if historyLiveCtx.canSellHeld && historyLiveCtx.liveBidMinor > 0}
                    <button
                      type="button"
                      class="sellbtn sm"
                      onclick={() => jumpFromHistoryToExchange(historyLiveCtx.goodSlug, true)}
                    >
                      Sell Held ({historyLiveCtx.holdQty}t)
                    </button>
                  {/if}
                </div>
              </div>
            {/if}

            <div class="card-section" aria-label="open debts cards">
              <div class="card-section-head">
                <h3>Open Debts &amp; Arrears</h3>
                {#if debts && debts.length > 0}
                  <span class="muted">{debts.length} open</span>
                {:else if debtsView.state === "data" && isEveryDebt(debtsView.data)}
                  <span class="pill-ok">All Clear — No Open Debts</span>
                {/if}
              </div>
              <PortSection view={debtsView} onRefresh={() => askFinance("obligations")}>
                {#snippet children(section)}
                  <div class="action-cards">
                    {#each debts ?? [] as d, i (i)}
                      <div class="action-card" class:warn-card={d.state === "delinquent"}>
                        <div class="ac-main">
                          <div class="ac-top">
                            <span class="kind-pill" class:danger={d.state === "delinquent"}>{d.state.toUpperCase()}</span>
                            <strong>Debt #{d.id} · {d.amountText}</strong>
                          </div>
                          <span class="muted">Creditor: {d.creditor}</span>
                          {#if d.pay.reason}<span class="muted">{d.pay.reason}</span>{/if}
                        </div>
                        {@render payButton(d, "Pay Now")}
                      </div>
                    {/each}
                  </div>
                  {#if !isEveryDebt(section)}<p class="muted">{emptyLine(section, MORE_DEBTS)}</p>{/if}
                {/snippet}
              </PortSection>
            </div>

            <details class="manual-fallback">
              <summary class="muted">Manual debt ID fallback</summary>
              <div class="act-row">
                <input
                  type="text"
                  class="mini-input"
                  aria-label="debt obligation id"
                  bind:value={debtIdDraft}
                  placeholder="Debt #"
                />
                <button
                  type="button"
                  class="sellbtn sm"
                  class:armed={twice.armed(`+debts/pay ${debtIdDraft.trim()}`, debtNames(debtInBox))}
                  disabled={!/^\d+$/.test(debtIdDraft.trim()) || (debtInBox?.pay.disabled ?? false) || paying.out}
                  onclick={() => {
                    const id = debtIdDraft.trim();
                    if (/^\d+$/.test(id)) payDebt(`+debts/pay ${id}`, debtInBox);
                  }}
                >
                  {twice.armed(`+debts/pay ${debtIdDraft.trim()}`, debtNames(debtInBox))
                    ? `Confirm Pay #${debtIdDraft.trim()}`
                    : "Pay Debt"}
                </button>
              </div>
            </details>

            <PortSection view={historyView} onRefresh={() => askFinance("market_history")}>
            {#snippet children(section, frame)}
            {#if history}
              {#if priceChartGeo}
                <div class="chart-card" aria-label="24-week graphical price chart">
                  <div class="chart-head">
                    <div class="chart-title-group">
                      <strong>{historyTitle} — 24-Week Price Curve</strong>
                      {#if history.signalLabel}
                        <span
                          class="hist-signal {history.signalKind}"
                          aria-label="24-week market price signal"
                        >
                          {history.signalLabel}
                        </span>
                      {/if}
                    </div>
                    <div class="chart-legend">
                      <span class="leg ask">● Ask ({history.latestAsk})</span>
                      <span class="leg bid">● Bid ({history.latestBid})</span>
                    </div>
                  </div>
                  <svg
                    class="price-svg"
                    viewBox={`0 0 ${priceChartGeo.width} ${priceChartGeo.height}`}
                    role="img"
                    aria-label={`24-week ask and bid trend for ${historyTitle}`}
                  >
                    <line x1="12" y1="10" x2={priceChartGeo.width - 12} y2="10" class="grid-line" />
                    <line x1="12" y1={priceChartGeo.height / 2} x2={priceChartGeo.width - 12} y2={priceChartGeo.height / 2} class="grid-line" />
                    <line x1="12" y1={priceChartGeo.height - 10} x2={priceChartGeo.width - 12} y2={priceChartGeo.height - 10} class="grid-line" />
                    {#if priceChartGeo.askPoints.length > 1}
                      <polyline points={priceChartGeo.askPolyline} class="series-line ask" />
                    {/if}
                    {#if priceChartGeo.bidPoints.length > 1}
                      <polyline points={priceChartGeo.bidPolyline} class="series-line bid" />
                    {/if}
                    {#each priceChartGeo.askPoints as pt, idx (`a-${idx}`)}
                      <circle cx={pt.x} cy={pt.y} r="3" class="series-dot ask">
                        <title>{pt.when}: Ask {pt.text}</title>
                      </circle>
                    {/each}
                    {#each priceChartGeo.bidPoints as pt, idx (`b-${idx}`)}
                      <circle cx={pt.x} cy={pt.y} r="3" class="series-dot bid">
                        <title>{pt.when}: Bid {pt.text}</title>
                      </circle>
                    {/each}
                  </svg>
                  <div class="chart-axis">
                    <span>{priceChartGeo.oldestLabel}</span>
                    <span>Band {priceChartGeo.minVal.toFixed(0)} – {priceChartGeo.maxVal.toFixed(0)} cr</span>
                    <span>{priceChartGeo.newestLabel}</span>
                  </div>
                </div>
              {/if}
              <div class="spark-grid">
                <div class="spark-card">
                  <span class="muted">House Ask Trend ({historyTitle})</span>
                  <div class="spark-line ask">{history.askSparkline}</div>
                  <span class="muted">
                    Latest: <strong>{history.latestAsk}</strong> · Band: {history.askRange}
                    {#if history.askAvgMajor !== null}
                      · 24w Avg: <strong>{history.askAvgMajor.toFixed(2)} cr</strong>
                      {#if history.askVsAvgPct !== null}
                        ({history.askVsAvgPct >= 0 ? "+" : ""}{Math.round(history.askVsAvgPct)}%)
                      {/if}
                    {/if}
                  </span>
                </div>
                <div class="spark-card">
                  <span class="muted">House Bid Trend ({historyTitle})</span>
                  <div class="spark-line bid">{history.bidSparkline}</div>
                  <span class="muted">
                    Latest: <strong>{history.latestBid}</strong> · Band: {history.bidRange}
                    {#if history.bidAvgMajor !== null}
                      · 24w Avg: <strong>{history.bidAvgMajor.toFixed(2)} cr</strong>
                      {#if history.bidVsAvgPct !== null}
                        ({history.bidVsAvgPct >= 0 ? "+" : ""}{Math.round(history.bidVsAvgPct)}%)
                      {/if}
                    {/if}
                  </span>
                </div>
              </div>
              <div class="rows">
                {#each history.rowsNewestFirst as hr, i (i)}
                  <div class="lrow">
                    <span class="muted">{hr.when}</span>
                    <div class="lact">
                      <span class="price">Ask: {hr.askText}</span>
                      <span class="price bid">Bid: {hr.bidText}</span>
                    </div>
                  </div>
                {/each}
              </div>
            {:else}
              <p class="muted">
                {frame["venue"] === null
                  ? "You are not at a market here, so there are no past prices to show."
                  : emptyLine(section, `No price history is kept here for ${HISTORY_GOODS.find((g) => g.code === historyGood)?.label ?? historyGood} yet.`)}
              </p>
            {/if}
            {/snippet}
            </PortSection>
          </div>

        {:else if modal === "trade" && tradeSubView === "jobs"}
          <div class="econ-pane">
            {#if questMiningHoldState === "recover" && questMining}
              <div class="quest-banner recover" role="status" aria-label="active quest rig recovery required">
                <div class="qb-text">
                  <span class="qtag">[RECOVER RIG FIRST]{questStepTag}</span>
                  <strong>STOW MINED {questMining.targetOreSlug.replaceAll("_", " ").toUpperCase()}</strong>
                  <span class="muted">— Recover surface rig (+tv/1 recover go) before returning to turn in</span>
                </div>
                <button
                  type="button"
                  class="qbtn-gold recover"
                  onclick={() => {
                    onCmd("+tv/1 recover go");
                    app.tacsim.closeModal();
                  }}
                >
                  Recover Rig (+tv/1 recover go)
                </button>
              </div>
            {:else if questReadyTurnIn && questReadyTurnIn.canFinishNow}
              <div class="quest-banner ready" role="status" aria-label="active quest ready to turn in">
                <div class="qb-text">
                  <span class="qtag">[QUEST READY]{questReadyTurnIn.stepTag}</span>
                  <strong>{questReadyTurnIn.title}</strong>
                  <span class="muted">— Ready to turn in to {questReadyTurnIn.turnInName} here</span>
                </div>
                <div class="qb-text">
                  <button
                    type="button"
                    class="buybtn"
                    onclick={() => {
                      onCmd(questReadyTurnIn.finishCmd);
                      app.tacsim.closeModal();
                    }}
                  >
                    Turn In Now (?)
                  </button>
                  <button
                    type="button"
                    class="qbtn-gold"
                    onclick={() => {
                      app.tacsim.closeModal();
                      app.quests.openQuestDialog(questReadyTurnIn.key);
                    }}
                  >
                    Open Quest Dialog
                  </button>
                </div>
              </div>
            {:else if questJobGuidance}
              <div class="quest-banner" role="status" aria-label="active quest jobs guidance">
                <div class="qb-text">
                  <span class="qtag">[QUEST]{questStepTag}</span>
                  <strong>
                    {#if questJobGuidance.filterId === "survey"}
                      SURFACE SURVEY COMMISSIONS
                    {:else}
                      CORRIDOR HAULAGE -&gt; {questJobGuidance.portLabel.toUpperCase()}
                    {/if}
                  </strong>
                  <span class="muted">— {questJobGuidance.detail}</span>
                </div>
                <button
                  type="button"
                  class="qbtn-gold"
                  onclick={() => {
                    activeJobFilter = questJobGuidance.filterId;
                    onCmd(formatMarketJobsCommand(questJobGuidance.filterId, jobsVenueFilter));
                  }}
                >
                  {questJobGuidance.btnLabel}
                </button>
              </div>
            {:else if questReadyTurnIn}
              <div class="quest-banner ready" role="status" aria-label="active quest ready to turn in">
                <div class="qb-text">
                  <span class="qtag">[QUEST READY]{questStepTag}</span>
                  <strong>{questReadyTurnIn.title}</strong>
                  <span class="muted">
                    — Return to {questReadyTurnIn.turnInName}{questReadyTurnIn.nextRoomName
                      ? ` (${questReadyTurnIn.nextRoomName})`
                      : ""}
                  </span>
                </div>
                <button
                  type="button"
                  class="qbtn-gold"
                  onclick={() => {
                    app.tacsim.closeModal();
                    app.quests.openQuestDialog(questReadyTurnIn.key);
                  }}
                >
                  Open Quest Dialog
                </button>
              </div>
            {:else if app.quests?.guidedTourProgress?.allDone}
              <div class="quest-banner ready" role="status" aria-label="corridor captain jobs board">
                <div class="qb-text">
                  <span class="qtag">[★ CORRIDOR CAPTAIN 7/7]</span>
                  <strong>GUIDED TOUR COMPLETE</strong>
                  <span class="muted">— Open corridor freight &amp; surface survey contracts unlocked.</span>
                </div>
                <div class="qb-text">
                  <button
                    type="button"
                    class="qbtn-gold"
                    onclick={() => {
                      activeJobFilter = "haul";
                      runQuery(formatMarketJobsCommand("haul", jobsVenueFilter));
                    }}
                  >
                    Haulage Contracts
                  </button>
                  <button
                    type="button"
                    class="ghost sm"
                    onclick={() => {
                      activeJobFilter = "survey";
                      runQuery(formatMarketJobsCommand("survey", jobsVenueFilter));
                    }}
                  >
                    Survey Commissions
                  </button>
                </div>
              </div>
            {/if}
            <div class="qty-row">
              <span class="muted">Board Filter:</span>
              {#each JOB_BOARD_FILTERS as jf (jf.id)}
                {@const isQuestFilter = questJobGuidance?.filterId === jf.id}
                <button
                  type="button"
                  class="qchip"
                  class:on={activeJobFilter === jf.id}
                  class:quest-match={isQuestFilter}
                  onclick={() => {
                    activeJobFilter = jf.id;
                    runQuery(formatMarketJobsCommand(jf.id, jobsVenueFilter));
                  }}
                >
                  {isQuestFilter ? `[Q] ${jf.label}` : jf.label}
                </button>
              {/each}
              <select
                class="mini-input"
                aria-label="job board venue"
                bind:value={jobsVenueFilter}
                onchange={() => runQuery(formatMarketJobsCommand(activeJobFilter, jobsVenueFilter))}
              >
                {#each DEPTH_VENUES as dv (`jv-${dv.id}`)}
                  <option value={dv.id}>Board: {dv.label}</option>
                {/each}
              </select>
              <button type="button" class="ghost sm" onclick={() => runQuery("+sortie/crew")}>
                Crew Terms
              </button>
              <button type="button" class="ghost sm" onclick={() => runQuery("+sortie/contract")}>
                My Crew
              </button>
            </div>

            <div class="card-section" aria-label="open job board cards">
              <div class="card-section-head">
                <h3>Open Contracts &amp; Crew Roster</h3>
                <div class="act-row">
                  {#if rankedJobBoard.cards.length > 0}
                    <button
                      type="button"
                      class="qchip"
                      class:on={jobsTakeableOnly}
                      aria-pressed={jobsTakeableOnly}
                      onclick={() => (jobsTakeableOnly = !jobsTakeableOnly)}
                    >
                      Takeable Only ({rankedJobBoard.takeableCount}/{rankedJobBoard.cards.length})
                    </button>
                  {/if}
                  <span class="muted">
                    {parsedJobCards.length > 0
                      ? `${parsedJobCards.length} active ${parsedJobCards.length === 1 ? "listing" : "listings"}`
                      : "Choose a filter above to load live port contracts"}
                  </span>
                </div>
              </div>
              {#if rankedJobBoard.synergySummary}
                <div class="jobs-synergy-bar" role="status" aria-label="route synergy jobs summary">
                  <span>{rankedJobBoard.synergySummary}</span>
                </div>
              {/if}
              {#if visibleJobBoardCards.length > 0}
                <div class="action-cards">
                  {#each visibleJobBoardCards as item (item.card.id)}
                    {@const job = item.card}
                    {@const econ = item.economics}
                    {@const overHold = econ.hasHoldCheck && !econ.fitsHold}
                    {@const resolvedPrimaryCmd = resolveJobCommandWithHull(job.primaryCommand, app.tacsim.activeHullRef)}
                    {@const resolvedPreviewCmd = resolveJobCommandWithHull(job.previewCommand, app.tacsim.activeHullRef)}
                    {@const missingHullForJob = resolvedPrimaryCmd === null && /<hull>/i.test(job.primaryCommand)}
                    {@const canSubmitJob = econ.isTakeable && resolvedPrimaryCmd !== null}
                    <div
                      class="action-card"
                      class:synergy={econ.isRouteSynergy && econ.isTakeable}
                      class:over-hold={!canSubmitJob}
                    >
                      <div class="ac-main">
                        <div class="ac-top">
                          <span class="kind-pill">{job.kind.toUpperCase()}</span>
                          {#if econ.isRouteSynergy}
                            <span class="job-pill synergy" title={econ.synergyReason ?? "Route synergy"}>
                              Route Synergy
                            </span>
                          {/if}
                          {#if econ.payPerTonneCr > 0}
                            <span class="job-pill yield">{econ.payPerTonneCr}cr/t</span>
                          {/if}
                          {#if econ.holdFitText}
                            <span class="job-pill {econ.hasHoldCheck && econ.fitsHold ? 'fit' : 'warn'}">{econ.holdFitText}</span>
                          {/if}
                          {#if econ.hasBondCheck && econ.bondFitText}
                            <span class="job-pill {econ.affordsBond ? 'fit' : 'warn'}">{econ.bondFitText}</span>
                          {/if}
                          <strong>{job.subject}</strong>
                        </div>
                        <span class="muted">
                          Pays <strong class="cr">{job.payText}</strong>{#if job.bondText}{" "}· Bond {job.bondText}{/if} · {job.termText} · {job.poster}
                        </span>
                      </div>
                      <div class="ac-btns">
                        {#if job.previewCommand && resolvedPreviewCmd !== null}
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => runQuery(resolvedPreviewCmd)}
                          >
                            Terms
                          </button>
                        {/if}
                        <button
                          type="button"
                          class="buybtn sm"
                          disabled={!canSubmitJob}
                          title={missingHullForJob
                            ? "Board or charter a hull before accepting an escort contract"
                            : !econ.isTakeable
                              ? overHold
                                ? econ.holdFitText ?? "Insufficient hold space"
                                : econ.bondFitText ?? "Insufficient credits for hauler bond"
                              : isPageTo(job.primaryCommand)
                                ? `Writes a page to ${job.poster} in the input line, for you to finish`
                                : resolvedPrimaryCmd ?? undefined}
                          onclick={() => {
                            if (!canSubmitJob || !resolvedPrimaryCmd) return;
                            if (isPageTo(resolvedPrimaryCmd)) writePage(resolvedPrimaryCmd);
                            else onCmd(resolvedPrimaryCmd);
                          }}
                        >
                          {missingHullForJob
                            ? "Need Hull"
                            : !econ.isTakeable
                              ? overHold
                                ? "Over Hold"
                                : "Short Bond"
                              : job.primaryLabel}
                        </button>
                      </div>
                    </div>
                  {/each}
                </div>
              {:else if rankedJobBoard.cards.length > 0 && jobsTakeableOnly}
                <p class="muted sailing-empty-hint">
                  No contracts fit your current free hold and credit balance.
                </p>
              {/if}
            </div>

            {#if parsedActiveRoster.crew.length > 0 || parsedActiveRoster.passengers.length > 0 || parsedActiveRoster.noPassages}
              <div class="card-section roster-section" aria-label="active crew and passenger roster">
                <div class="card-section-head">
                  <h3>Active Crew &amp; Passengers Roster</h3>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery("+passage")}>
                      Refresh Passengers
                    </button>
                  </div>
                </div>
                {#if parsedActiveRoster.crew.length > 0 || parsedActiveRoster.passengers.length > 0}
                  <div class="action-cards">
                    {#each parsedActiveRoster.crew as c (c.npcId)}
                      <div class="action-card roster-crew">
                        <div class="ac-main">
                          <div class="ac-top">
                            <span class="kind-pill">CREW {c.npcId}</span>
                            <strong>{c.roleSummary}</strong>
                          </div>
                          {#if c.wageSummary}
                            <span class="muted">{c.wageSummary}</span>
                          {/if}
                        </div>
                        <div class="ac-btns">
                          <button
                            type="button"
                            class="buybtn sm"
                            onclick={() => onCmd(c.boardCommand)}
                          >
                            Board Crew
                          </button>
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => onCmd(c.unseatCommand)}
                          >
                            Unseat
                          </button>
                          <button
                            type="button"
                            class="sellbtn sm"
                            onclick={() => onCmd(c.dischargeCommand)}
                          >
                            Discharge
                          </button>
                        </div>
                      </div>
                    {/each}
                    {#each parsedActiveRoster.passengers as p (p.travelerName)}
                      <div class="action-card roster-passenger" class:aboard={p.phase === "aboard"}>
                        <div class="ac-main">
                          <div class="ac-top">
                            <span class="kind-pill">PASSENGER</span>
                            <strong>{p.travelerName} → {p.destination}</strong>
                            <span class="order-status-pill" data-status={p.phase === "aboard" ? "next" : p.phase === "canceled" ? "held" : "pending"}>
                              {p.statusText}
                            </span>
                          </div>
                          <span class="muted">
                            Agreed fare <strong class="cr">{p.fareText}</strong> · Hull: {p.hullName}
                          </span>
                        </div>
                        <div class="ac-btns">
                          {#if p.canBoard}
                            <button
                              type="button"
                              class="buybtn sm"
                              onclick={() => onCmd(p.boardCommand)}
                            >
                              Invite Aboard
                            </button>
                          {/if}
                          {#if p.canCancel}
                            <button
                              type="button"
                              class="sellbtn sm"
                              onclick={() => onCmd(p.cancelCommand)}
                            >
                              Cancel Passage
                            </button>
                          {/if}
                        </div>
                      </div>
                    {/each}
                  </div>
                {:else}
                  <p class="muted sailing-empty-hint">
                    No active passage bookings yet. Negotiate with travelers in port rooms to book passage.
                  </p>
                {/if}
              </div>
            {/if}

            {#if parsedActiveContracts.contracts.length > 0 || parsedActiveContracts.emptyNotice}
              <div class="card-section contracts-section" aria-label="active player contracts">
                <div class="card-section-head">
                  <h3>My Active Contracts ({parsedActiveContracts.contracts.length})</h3>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery("+haul")}>Hauls</button>
                    <button type="button" class="ghost sm" onclick={() => runQuery("+escort")}>Escorts</button>
                    <button type="button" class="ghost sm" onclick={() => runQuery("+survey")}>Surveys</button>
                    <button type="button" class="ghost sm" onclick={() => runQuery("+salvage/jobs")}>Retrievals</button>
                    <button
                      type="button"
                      class="ghost sm"
                      onclick={() => {
                        salvageDeskOpen = true;
                        runQuery("+salvage");
                      }}>Salvage Claims</button
                    >
                    <button
                      type="button"
                      class="ghost sm"
                      onclick={() => {
                        salvageDeskOpen = true;
                        runQuery("+salvage/forsale");
                      }}>Used Hulls</button
                    >
                  </div>
                </div>
                {#if parsedActiveContracts.contracts.length > 0}
                  <div class="action-cards">
                    {#each parsedActiveContracts.contracts as c (c.kind + ":" + c.contractId)}
                      <div class="action-card" class:contract-active={c.isUrgentOrActive}>
                        <div class="ac-main">
                          <div class="ac-top">
                            <span class="kind-pill">{c.kind} {c.contractId}</span>
                            <strong>{c.title}</strong>
                          </div>
                          <span class="muted">Status: {c.stage}</span>
                        </div>
                        <div class="ac-btns">
                          {#if c.destinationPortId}
                            <button
                              type="button"
                              class="ghost sm"
                              onclick={() => {
                                app.tacsim.selectedDestination = c.destinationPortId!;
                                app.tacsim.activeModal = "sailing";
                                runQuery("+ship/orders");
                              }}
                            >
                              Plot → {c.destinationPort}
                            </button>
                          {/if}
                          {#if c.primaryCommand && c.primaryLabel}
                            <button
                              type="button"
                              class={c.primaryLabel.includes("Withdraw") || c.primaryLabel.includes("Cancel")
                                ? "sellbtn sm"
                                : "buybtn sm"}
                              onclick={() => onCmd(c.primaryCommand!)}
                            >
                              {c.primaryLabel}
                            </button>
                          {/if}
                        </div>
                      </div>
                    {/each}
                  </div>
                {:else if parsedActiveContracts.emptyNotice}
                  <p class="muted sailing-empty-hint">{parsedActiveContracts.emptyNotice}</p>
                {/if}
              </div>
            {/if}

            {#if salvageDeskOpen || parsedSalvageDesk.hasData}
              <section class="card-section salvage-desk-panel" aria-label="salvage claims and restored hull dealership">
                <div class="card-section-head">
                  <h3>Salvage Claims &amp; Restored Hull Dealership</h3>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery("+salvage")}>
                      Refresh Claims
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery("+salvage/forsale")}>
                      Used Hulls
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery("+salvage/jobs")}>
                      Retrieval Jobs
                    </button>
                  </div>
                </div>

                {#if parsedSalvageDesk.blackBoxReadout}
                  <div class="bay-order-strip ready" aria-label="salvage black box readout">
                    <span>
                      <strong>Black Box — {parsedSalvageDesk.blackBoxReadout.hullName}:</strong>{" "}
                      {parsedSalvageDesk.blackBoxReadout.lines}
                    </span>
                  </div>
                {/if}

                {#if parsedSalvageDesk.buyPreview}
                  {@const bp = parsedSalvageDesk.buyPreview}
                  <div class="bay-order-strip ready" aria-label="restored hull buy preview">
                    <span>
                      <strong>{bp.house}</strong> sells <strong>{bp.hullName}</strong> ({bp.port}) for{" "}
                      <strong>{bp.priceText}</strong> · Title passes at next settlement.
                    </span>
                  </div>
                {/if}

                {#if parsedSalvageDesk.latestNotice}
                  <div class="bay-order-strip">
                    <span>{parsedSalvageDesk.latestNotice}</span>
                  </div>
                {/if}

                {#if parsedSalvageDesk.forSaleHulls.length > 0}
                  <div class="action-cards" aria-label="restored hulls for sale">
                    {#each parsedSalvageDesk.forSaleHulls as hull (hull.hullId)}
                      <div class="action-card ready-card">
                        <div class="ac-main">
                          <div class="ac-top">
                            <span class="kind-pill ready">Used Hull {hull.hullRef}</span>
                            <strong>{hull.hullName}</strong>
                            <span class="pill-info">{hull.priceText}</span>
                          </div>
                          <span class="muted">Restored by {hull.house} · Berthed at {hull.port}</span>
                        </div>
                        <div class="ac-btns">
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => runQuery(formatSalvageBuyCommand(hull.hullRef, false))}
                          >
                            Quote Sale
                          </button>
                          <button
                            type="button"
                            class="buybtn sm"
                            onclick={() => sendTwice(formatSalvageBuyCommand(hull.hullRef, true), `pays ${hull.priceText}`)}
                          >
                            {twice.armed(formatSalvageBuyCommand(hull.hullRef, true), `pays ${hull.priceText}`)
                              ? `Confirm Buy ${hull.hullRef}`
                              : "Buy Restored Hull"}
                          </button>
                        </div>
                      </div>
                    {/each}
                  </div>
                {:else if parsedSalvageDesk.noForSale}
                  <p class="muted">No recovery house currently has a restored hull for sale.</p>
                {/if}

                {#if parsedSalvageDesk.claims.length > 0}
                  <div class="bay-order-strip" aria-label="salvage contest and evidence controls">
                    <div class="act-row">
                      <span class="muted">Contest ground:</span>
                      <select
                        class="mini-input"
                        aria-label="salvage contest ground"
                        bind:value={salvageContestGround}
                      >
                        <option value="">Best Ground (Auto)</option>
                        <option value="recovery">Unlawful Recovery</option>
                        <option value="procedure">Defective Procedure</option>
                        <option value="right">Prior Authorization Right</option>
                      </select>
                      <input
                        type="text"
                        class="mini-input"
                        aria-label="evidence recipient"
                        placeholder="Report evidence to player"
                        bind:value={salvageReportWhoDraft}
                      />
                    </div>
                  </div>
                  <div class="action-cards" aria-label="active salvage claims">
                    {#each parsedSalvageDesk.claims as claim (claim.hullId)}
                      {@const claimPreviewCmd = formatSalvageClaimCommand(claim.hullRef, false)}
                      {@const claimGoCmd = formatSalvageClaimCommand(claim.hullRef, true)}
                      {@const contestPreviewCmd = formatSalvageContestCommand(claim.hullRef, salvageContestGround, false)}
                      {@const contestGoCmd = formatSalvageContestCommand(claim.hullRef, salvageContestGround, true)}
                      {@const reportGoCmd = formatSalvageReportCommand(claim.hullRef, salvageReportWhoDraft, true)}
                      <div class="action-card" class:contract-active={claim.claimStage === "filed"}>
                        <div class="ac-main">
                          <div class="ac-top">
                            <span class="kind-pill" class:ready={claim.claimStage === "owed"}>
                              {claim.claimStage === "filed"
                                ? `Claim #${claim.contractId ?? "?"}`
                                : "Claim Owed"}
                            </span>
                            <strong>{claim.hullRef} {claim.hullName}</strong>
                            {#each claim.roles as role (role)}
                              <span class="pill-info">{role}</span>
                            {/each}
                          </div>
                          <span class="muted">
                            Recovered at {claim.site} · Bay: {claim.carrier} · {claim.windowText}{claim.claimStage === "filed"
                              ? ` · ${claim.contestCount} contest(s)`
                              : ""}
                          </span>
                        </div>
                        <div class="ac-btns">
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => runQuery(formatSalvageInspectCommand(claim.hullRef))}
                          >
                            Inspect Box
                          </button>
                          {#if claim.isCustodian && claim.claimStage === "owed"}
                            <button
                              type="button"
                              class="ghost sm"
                              onclick={() => runQuery(claimPreviewCmd)}
                            >
                              Preview Claim
                            </button>
                            <button
                              type="button"
                              class="buybtn sm"
                              onclick={() => sendTwice(claimGoCmd)}
                            >
                              {twice.armed(claimGoCmd)
                                ? "Confirm File Claim"
                                : "File Claim"}
                            </button>
                          {/if}
                          {#if claim.claimStage === "filed"}
                            <button
                              type="button"
                              class="ghost sm"
                              onclick={() => runQuery(contestPreviewCmd)}
                            >
                              Preview Contest
                            </button>
                            <button
                              type="button"
                              class="sellbtn sm"
                              onclick={() => sendTwice(contestGoCmd)}
                            >
                              {twice.armed(contestGoCmd)
                                ? "Confirm Contest"
                                : "Contest Claim"}
                            </button>
                          {/if}
                          {#if claim.holdsEvidence}
                            <button
                              type="button"
                              class="ghost sm"
                              disabled={!reportGoCmd}
                              title={reportGoCmd || "Enter a recipient character name above to hand off recovery evidence"}
                              onclick={() => sendTwice(reportGoCmd)}
                            >
                              {twice.armed(reportGoCmd) && reportGoCmd
                                ? "Confirm Hand Off"
                                : "Hand Off Evidence"}
                            </button>
                          {/if}
                        </div>
                      </div>
                    {/each}
                  </div>
                {:else if parsedSalvageDesk.noClaims}
                  <p class="muted">You currently stand in no active salvage claims.</p>
                {/if}

                <div class="bay-order-strip" aria-label="post retrieval job composer">
                  <div class="act-row">
                    <strong>Post Retrieval</strong>
                    <input
                      type="text"
                      class="mini-input bay-target-mini"
                      aria-label="retrieval hull ref"
                      placeholder="#hull"
                      bind:value={salvageRetrieveHullDraft}
                    />
                    <input
                      type="text"
                      class="mini-input"
                      aria-label="retrieval destination port"
                      placeholder="Dest port (opt)"
                      bind:value={salvageRetrievePortDraft}
                    />
                    <input
                      type="number"
                      min="1"
                      step="1"
                      class="mini-input"
                      aria-label="retrieval fee credits"
                      placeholder="Fee cr (opt)"
                      bind:value={salvageRetrieveFeeDraft}
                    />
                    <button
                      type="button"
                      class="ghost sm"
                      disabled={!salvageRetrieveHullDraft.trim()}
                      onclick={() => {
                        const feeVal = Number.parseInt(salvageRetrieveFeeDraft, 10);
                        const cmd = formatSalvageRetrieveCommand(
                          salvageRetrieveHullDraft,
                          salvageRetrievePortDraft,
                          Number.isFinite(feeVal) && feeVal > 0 ? feeVal : null,
                          false,
                        );
                        if (cmd) runQuery(cmd);
                      }}
                    >
                      Quote Retrieval
                    </button>
                    <button
                      type="button"
                      class="buybtn sm"
                      disabled={!salvageRetrieveHullDraft.trim()}
                      onclick={() => sendTwice(salvageRetrieveCmd)}
                    >
                      {twice.armed(salvageRetrieveCmd)
                        ? "Confirm Post Retrieval"
                        : "Post Retrieval"}
                    </button>
                  </div>
                </div>

                <div class="bay-order-strip" aria-label="recovery authorization and block consent">
                  <div class="act-row">
                    <strong>Authority &amp; Consent</strong>
                    <input
                      type="text"
                      class="mini-input"
                      aria-label="salvage authority target"
                      placeholder="#hull or site/block"
                      bind:value={salvageAuthTargetDraft}
                    />
                    <input
                      type="text"
                      class="mini-input"
                      aria-label="salvage authority player"
                      placeholder="Player name"
                      bind:value={salvageAuthWhoDraft}
                    />
                    <input
                      type="number"
                      min="0"
                      step="any"
                      class="mini-input"
                      aria-label="salvage authority days"
                      placeholder={salvageAuthTargetDraft.includes("/") ? "IC days (opt)" : "Real days (opt)"}
                      title="How long the authorization lasts. Empty: it has no end."
                      bind:value={salvageAuthDaysDraft}
                    />
                    <button
                      type="button"
                      class="buybtn sm"
                      disabled={!salvageAuthTargetDraft.trim() || !salvageAuthWhoDraft.trim()}
                      onclick={authorizeSalvage}
                    >
                      {salvageAuthReady && twice.armed(salvageAuthReady.cmd, salvageAuthReady.names)
                        ? "Confirm Authorize"
                        : salvageAuthWaitsForClock
                          ? "Reading the Clock"
                          : "Authorize"}
                    </button>
                    <button
                      type="button"
                      class="ghost sm"
                      disabled={!salvageAuthTargetDraft.includes("/")}
                      onclick={() => {
                        const cmd = formatSalvageAskConsentCommand(salvageAuthTargetDraft, true);
                        if (cmd) onCmd(cmd);
                      }}
                    >
                      Ask Block Consent
                    </button>
                    <button
                      type="button"
                      class="sellbtn sm"
                      disabled={!salvageAuthTargetDraft.includes("/") || !salvageAuthWhoDraft.trim()}
                      onclick={() => sendTwice(salvageRefuseCmd)}
                    >
                      {twice.armed(salvageRefuseCmd) ? "Confirm Refuse" : "Refuse Block"}
                    </button>
                  </div>
                  <div class="act-row">
                    <input
                      type="text"
                      class="mini-input"
                      aria-label="registry log site"
                      placeholder="Site (e.g. occator)"
                      bind:value={salvageRegistrySiteDraft}
                    />
                    <button
                      type="button"
                      class="ghost sm"
                      disabled={!salvageRegistrySiteDraft.trim()}
                      onclick={() => {
                        const cmd = formatSalvageRegistryLogCommand(
                          salvageRegistrySiteDraft,
                          salvageAuthWhoDraft,
                        );
                        if (cmd) runQuery(cmd);
                      }}
                    >
                      Site Registry Log
                    </button>
                  </div>
                </div>
              </section>
            {/if}

            <div class="tables">
              <section class="tcol">
                <h3>Surveys &amp; Active Contracts</h3>
                <div class="act-row">
                  <select
                    class="mini-select"
                    aria-label="survey commission id"
                    bind:value={surveyIdDraft}
                  >
                    {#each SURVEY_OFFERS as s (s.id)}
                      <option value={s.id}>{s.label}</option>
                    {/each}
                  </select>
                  <button
                    type="button"
                    class="ghost sm"
                    onclick={() => runQuery(formatSurveyAcceptCommand(surveyIdDraft, false))}
                  >
                    Preview Survey
                  </button>
                  <button
                    type="button"
                    class="buybtn"
                    onclick={() => onCmd(formatSurveyAcceptCommand(surveyIdDraft, true))}
                  >
                    Accept Survey
                  </button>
                </div>
                <div class="act-row">
                  <button type="button" class="ghost sm" onclick={() => runQuery("+haul")}>My Hauls</button>
                  <button type="button" class="ghost sm" onclick={() => runQuery("+escort")}>My Escorts</button>
                  <button type="button" class="ghost sm" onclick={() => runQuery("+survey")}>Surveys</button>
                  <button type="button" class="ghost sm" onclick={() => runQuery("+salvage/jobs")}>Retrieval</button>
                  <button
                    type="button"
                    class="ghost sm"
                    onclick={() => {
                      salvageDeskOpen = true;
                      runQuery("+salvage");
                    }}>Salvage Claims</button
                  >
                  <button
                    type="button"
                    class="ghost sm"
                    onclick={() => {
                      salvageDeskOpen = true;
                      runQuery("+salvage/forsale");
                    }}>Used Hulls</button
                  >
                  <button type="button" class="ghost sm" onclick={() => runQuery("+passage")}>Passage</button>
                  <button type="button" class="ghost sm" onclick={() => runQuery("+sortie/condition")}>
                    Medical Status
                  </button>
                </div>
                <details class="manual-fallback">
                  <summary class="muted">Manual haul contract ID</summary>
                  <div class="act-row">
                    <input
                      type="text"
                      class="mini-input"
                      aria-label="job contract id"
                      bind:value={jobIdDraft}
                      placeholder="Job #"
                    />
                    {#each [
                      { label: "Accept Haul", cls: "buybtn", verb: "+haul/accept", go: true },
                      { label: "Deliver Haul", cls: "sellbtn", verb: "+haul/deliver", go: true },
                    ] as job (job.label)}
                      {@const line = formatJobCommand(job.verb, jobIdDraft, job.go)}
                      <button
                        type="button"
                        class={job.cls}
                        disabled={line === null}
                        onclick={() => {
                          if (line !== null) onCmd(line);
                        }}
                      >
                        {job.label}
                      </button>
                    {/each}
                  </div>
                </details>
              </section>

              <section class="tcol">
                <h3>Post Shipper Haul or Convoy Escort</h3>
                <div class="act-row">
                  <select
                    class="mini-select"
                    aria-label="haul commodity"
                    bind:value={historyGood}
                  >
                    {#each HISTORY_GOODS as g (g.code)}
                      <option value={g.code}>{g.label}</option>
                    {/each}
                  </select>
                  <select
                    class="mini-select"
                    aria-label="haul destination port"
                    value={app.tacsim.selectedDestination}
                    onchange={(ev) => {
                      app.tacsim.selectedDestination = (ev.currentTarget as HTMLSelectElement).value;
                    }}
                  >
                    {#each CORRIDOR_DESTINATIONS as dest (dest.id)}
                      <option value={dest.id}>{dest.label}</option>
                    {/each}
                  </select>
                </div>
                <div class="act-row">
                  <input
                    type="number"
                    class="mini-input"
                    aria-label="haul quantity tonnes"
                    bind:value={haulQtyDraft}
                    min="1"
                  />
                  <input
                    type="number"
                    class="mini-input"
                    aria-label="job fee credits"
                    bind:value={haulFeeDraft}
                    min="1"
                  />
                  <input
                    type="number"
                    class="mini-input"
                    aria-label="haul declared value credits"
                    bind:value={haulDeclaredValueDraft}
                    min="1"
                    placeholder="Value cr (opt)"
                  />
                  <input
                    type="text"
                    class="mini-input"
                    aria-label="haul post as organization"
                    bind:value={haulAsOrgDraft}
                    placeholder="As org (opt)"
                  />
                  {#if haulAsOrgDraft.trim().length > 0}
                    <input
                      type="text"
                      class="mini-input"
                      aria-label="haul destination recipient organization"
                      bind:value={haulIntoOrgDraft}
                      placeholder="Into org (opt)"
                    />
                  {/if}
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!haulPostCanSubmit}
                    title={haulPostPreviewLine}
                    onclick={() => {
                      if (!haulPostCanSubmit || haulPostPreviewLine === null) return;
                      onCmd(haulPostPreviewLine);
                    }}
                  >
                    Preview Haul
                  </button>
                  <button
                    type="button"
                    class="buybtn"
                    disabled={!haulPostCanSubmit}
                    title={!haulPostCanSubmit
                      ? (haulPostWordProblem ??
                        haulPostReadiness?.statusText ??
                        "Enter a positive haul quantity and fee to post")
                      : haulPostCommitLine}
                    onclick={() => {
                      if (!haulPostCanSubmit || haulPostCommitLine === null) return;
                      onCmd(haulPostCommitLine);
                    }}
                  >
                    Post Haul ({historyGood} → {app.tacsim.selectedDestination})
                  </button>
                </div>
                {#if haulPostWordProblem ?? escortWordProblem}
                  <div class="act-row muted" role="alert">{haulPostWordProblem ?? escortWordProblem}</div>
                {/if}
                {#if haulCustomBondMinor > 0}
                  <div class="act-row muted" role="status" aria-label="custom declared haul bond">
                    Declared Value: {haulDeclaredValueNum}cr · 25% Hauler Bond: {formatMinorCredits(haulCustomBondMinor)}
                  </div>
                {/if}
                <div class="act-row" role="group" aria-label="3-mode escort contract composer">
                  <select
                    class="mini-select"
                    aria-label="escort contract mode"
                    bind:value={escortModeDraft}
                  >
                    <option value="passage">Escort: Passage (to=port)</option>
                    <option value="haul">Escort: Haul Convoy (haul=#job)</option>
                    <option value="field">Escort: Surface Field (field=site)</option>
                  </select>
                  {#if escortModeDraft === "haul"}
                    <input
                      type="text"
                      class="mini-input"
                      aria-label="escort haul job id"
                      bind:value={escortHaulJobDraft}
                      placeholder="Haul #id (e.g. 42)"
                    />
                  {:else if escortModeDraft === "field"}
                    <select
                      class="mini-select"
                      aria-label="escort surface field site"
                      bind:value={escortFieldSiteDraft}
                    >
                      {#each ESCORT_FIELD_SITES as site (site.id)}
                        <option value={site.id}>{site.label}</option>
                      {/each}
                    </select>
                  {/if}
                  <input
                    type="text"
                    class="mini-input"
                    aria-label="escort post as organization"
                    bind:value={escortAsOrgDraft}
                    placeholder="Escort as org (opt)"
                  />
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={escortPostPreviewLine === null}
                    title={escortPostPreviewLine ?? escortWordProblem ?? "Provide valid hull or haul job id to preview"}
                    onclick={() => {
                      if (escortPostPreviewLine !== null) onCmd(escortPostPreviewLine);
                    }}
                  >
                    Preview Escort
                  </button>
                  <button
                    type="button"
                    class="sellbtn"
                    disabled={escortPostLine === null}
                    title={escortPostLine === null
                      ? escortWordProblem ?? (escortModeDraft === "haul"
                          ? "Enter a positive haul job ID (#id) to bind a freight convoy escort."
                          : "No active ship docked here — board or refresh vessel status first.")
                      : escortPostLine}
                    onclick={() => {
                      if (escortPostLine !== null) onCmd(escortPostLine);
                    }}
                  >
                    Post Escort ({escortModeDraft === "haul"
                      ? `haul #${escortHaulJobDraft.replace(/^#/, "") || "?"}`
                      : escortModeDraft === "field"
                        ? `${activeCharterHullName || escortHullRef || "no ship"} @ ${escortFieldSiteDraft}`
                        : `${activeCharterHullName || escortHullRef || "no ship"} → ${app.tacsim.selectedDestination}`})
                  </button>
                </div>
                {#if haulPostReadiness}
                  <div
                    class="haul-readiness-box"
                    class:ready={haulPostReadiness.isReady}
                    class:blocked={!haulPostReadiness.isReady}
                    role="status"
                    aria-label="shipper haul readiness"
                  >
                    <div class="hrb-top">
                      <span class="hrb-pill" class:ready={haulPostReadiness.isReady}>
                        {haulPostReadiness.isReady ? "Haul Ready" : "Haul Blocked"}
                      </span>
                      <span class="hrb-status">{haulPostReadiness.statusText}</span>
                      {#if haulPostReadiness.quickFixCommand && haulPostReadiness.quickFixLabel}
                        {@const fixCmd = haulPostReadiness.quickFixCommand}
                        <button
                          type="button"
                          class="buybtn sm hrb-fix-btn"
                          onclick={() => {
                            onCmd(fixCmd);
                            app.tacsim.requestPortTrade();
                          }}
                        >
                          {haulPostReadiness.quickFixLabel}
                        </button>
                      {/if}
                    </div>
                    <div class="hrb-econ">
                      <span>Fee {haulPostReadiness.feeCr}cr ({haulPostReadiness.feePerTonneCr.toFixed(1)}cr/t)</span>
                      {#if haulPostReadiness.estHaulerBondMinor > 0}
                        <span>
                          · 25% Bond ~{formatMinorCredits(haulPostReadiness.estHaulerBondMinor)}
                          (Val ~{formatMinorCredits(haulPostReadiness.estCargoValueMinor)})
                        </span>
                      {/if}
                      {#if haulPostReadiness.estDestProceedsMinor > 0}
                        <span>
                          · {haulPostReadiness.destPortName} Bid ~{formatMinorCredits(haulPostReadiness.estDestProceedsMinor)}
                          (<strong class:pos={haulPostReadiness.estNetAfterFeeMinor >= 0} class:neg={haulPostReadiness.estNetAfterFeeMinor < 0}>
                            Net {haulPostReadiness.estNetAfterFeeMinor >= 0 ? "+" : ""}{formatMinorCredits(haulPostReadiness.estNetAfterFeeMinor)}
                          </strong>)
                        </span>
                      {/if}
                    </div>
                  </div>
                {/if}
              </section>
            </div>
          </div>

        {:else if modal === "trade" && tradeSubView === "industry"}
          <div class="econ-pane">
            {#if questCoopAction?.kind === "refit"}
              <div
                class="quest-banner"
                class:ready={Boolean(refitHoldReadiness?.ready)}
                role="status"
                aria-label="active quest refit guidance"
              >
                <div class="qb-text">
                  <span class="qtag">
                    {#if refitHoldReadiness && !refitHoldReadiness.ready}
                      [CLEAR HOLD FIRST]
                    {:else if refitHoldReadiness?.ready}
                      [READY TO REFIT]
                    {:else}
                      [QUEST]
                    {/if}{questStepTag}
                  </span>
                  <strong>{questCoopAction.label.toUpperCase()}</strong>
                  <span class="muted">— {questCoopAction.questTitle}</span>
                </div>
                {#if refitHoldReadiness && !refitHoldReadiness.ready}
                  <div class="qb-text">
                    {#each refitClearActions as entry (entry.bid.listingId)}
                      <button
                        type="button"
                        class="sellbtn"
                        onclick={() => app.tacsim.sellListing(entry.bid, entry.qty, false)}
                      >
                        Sell Leftover {entry.qty} {entry.bid.itemName} ({entry.revText})
                      </button>
                    {/each}
                    <button
                      type="button"
                      class="qbtn-gold"
                      onclick={() => {
                        tradeSubView = "book";
                      }}
                    >
                      Clear Hold at Exchange
                    </button>
                  </div>
                {:else}
                  <button
                    type="button"
                    class="qbtn-gold"
                    onclick={() => onCmd(questCoopAction.command)}
                  >
                    Run {questCoopAction.command}
                  </button>
                {/if}
              </div>
              {#if refitHoldReadiness}
                <div class="refit-check-strip" class:ready={refitHoldReadiness.ready} aria-label="refit hold readiness">
                  <span class="qtag">{refitHoldReadiness.ready ? "[READY TO REFIT]" : "[CLEAR HOLD FIRST]"}</span>
                  <span class:ok={refitHoldReadiness.cargoEmpty}>
                    {refitHoldReadiness.cargoEmpty
                      ? "✓ Cargo empty"
                      : `✗ Cargo ${(refitHoldReadiness.cargoKg / 1000).toFixed(1)} t`}
                  </span>
                  <span class="muted">Stores {refitHoldReadiness.provisionsCrewDays} d OK</span>
                  <span class="muted">Propellant {refitHoldReadiness.propellantTonnes} t OK</span>
                </div>
              {/if}
            {:else if questMiningHoldState === "recover" && questMining}
              <div class="quest-banner recover" role="status" aria-label="active quest rig recovery required">
                <div class="qb-text">
                  <span class="qtag">[RECOVER RIG FIRST]{questStepTag}</span>
                  <strong>STOW MINED {questMining.targetOreSlug.replaceAll("_", " ").toUpperCase()}</strong>
                  <span class="muted">— Recover surface rig (+tv/1 recover go) before returning to turn in</span>
                </div>
                <button
                  type="button"
                  class="qbtn-gold recover"
                  onclick={() => {
                    onCmd("+tv/1 recover go");
                    app.tacsim.closeModal();
                  }}
                >
                  Recover Rig (+tv/1 recover go)
                </button>
              </div>
            {:else if questReadyTurnIn}
              <div class="quest-banner ready" role="status" aria-label="active quest industry ready to turn in">
                <div class="qb-text">
                  <span class="qtag">[QUEST READY]{questReadyTurnIn.stepTag}</span>
                  <strong>{questReadyTurnIn.title}</strong>
                  <span class="muted">
                    {#if questReadyTurnIn.canFinishNow}
                      — Ready to turn in to {questReadyTurnIn.turnInName} here
                    {:else}
                      — Return to {questReadyTurnIn.turnInName}{questReadyTurnIn.nextRoomName
                        ? ` (${questReadyTurnIn.nextRoomName})`
                        : ""}
                    {/if}
                  </span>
                </div>
                <div class="qb-text">
                  {#if questReadyTurnIn.canFinishNow}
                    <button
                      type="button"
                      class="buybtn"
                      onclick={() => {
                        onCmd(questReadyTurnIn.finishCmd);
                        app.tacsim.closeModal();
                      }}
                    >
                      Turn In Now (?)
                    </button>
                  {/if}
                  <button
                    type="button"
                    class="qbtn-gold"
                    onclick={() => {
                      app.tacsim.closeModal();
                      app.quests.openQuestDialog(questReadyTurnIn.key);
                    }}
                  >
                    Open Quest Dialog
                  </button>
                </div>
              </div>
            {/if}
            <div class="act-row">
              <button
                type="button"
                class="ghost sm"
                onclick={() => runQuery("+works")}
              >Works Status</button>
              <button
                type="button"
                class="ghost sm"
                onclick={() => runQuery("+yard")}
              >Shipyard Status</button>
              <input
                type="text"
                class="mini-input bay-target-mini"
                aria-label="bay hull target"
                placeholder={`Hull (${bayHullTarget})`}
                bind:value={bayTargetOverrideDraft}
              />
              <button
                type="button"
                class="ghost sm"
                onclick={() => {
                  selectedBayWorkTokens = [];
                  runQuery(`+bay ${effectiveBayInspectTarget}`);
                }}
              >
                Bay &amp; Magazines
              </button>
              <button
                type="button"
                class="ghost sm"
                disabled={!rearmMagazines}
                title={rearmMagazines ? "Order every reload" : "No reload to order in the last bay report. Read Bay & Magazines again."}
                onclick={() => rearmMagazines && onCmd(rearmMagazines)}
              >
                Rearm Magazines
              </button>
              <button
                type="button"
                class="ghost sm"
                disabled={!fullRepair.command}
                title={fullRepair.leftOut
                  ? `Leaves out ${fullRepair.leftOut}`
                  : fullRepair.command
                    ? "Order all the work"
                    : "No work to order in the last bay report. Read Bay & Magazines again."}
                onclick={() => fullRepair.command && onCmd(fullRepair.command)}
              >
                Full Repair
              </button>
              <button
                type="button"
                class="ghost sm"
                onclick={() => {
                  coreShopOpen = true;
                  runQuery("+core");
                }}
              >
                Core Shop
              </button>
              <button
                type="button"
                class="ghost sm"
                onclick={() => {
                  coreShopOpen = true;
                  runQuery("+core/offers");
                }}
              >
                Core Offers
              </button>
              <button
                type="button"
                class="ghost sm"
                onclick={() => {
                  wreckLedgerOpen = true;
                  runQuery(formatShipMindStatusCommand());
                }}
              >
                Ship Mind &amp; Wrecks
              </button>
              <button
                type="button"
                class="ghost sm"
                onclick={() => {
                  autonomyCaptivesOpen = true;
                  runQuery(formatShipPostureCommand());
                }}
              >
                Autonomy &amp; Captives
              </button>
              <button
                type="button"
                class="ghost sm"
                onclick={() => (corridorAtlasOpen = !corridorAtlasOpen)}
              >
                Corridor Atlas
              </button>
              <button
                type="button"
                class="ghost sm"
                onclick={() => {
                  mindMarketOpen = true;
                  runQuery(formatMindsListCommand());
                }}
              >
                Mind Market
              </button>
              <button
                type="button"
                class="ghost sm"
                onclick={() => {
                  stationDeskOpen = true;
                  runQuery(formatStationsListCommand());
                }}
              >
                Stations
              </button>
              <button
                type="button"
                class="ghost sm"
                onclick={() => {
                  journeyWorkshopOpen = true;
                  runQuery(formatJourneyListCommand());
                  runQuery(formatMindListCommand());
                  readRuns();
                }}
              >
                Journeys &amp; Mind Bench
              </button>
              <button
                type="button"
                class="ghost sm"
                onclick={() => {
                  contactsDeskOpen = true;
                }}
              >
                Contacts
              </button>
              <button
                type="button"
                class="ghost sm"
                onclick={() => {
                  campaignOpsOpen = true;
                  runQuery(formatOpListCommand());
                }}
              >
                Declared Operations
              </button>
              <button
                type="button"
                class="ghost sm"
                onclick={() => (profitAdvisorOpen = !profitAdvisorOpen)}
              >
                Smelt &amp; Route Advisor
              </button>
            </div>

            {#if wreckLedgerOpen || (parsedWreckAndLedger.hasData && !hiddenLines.has(app.tacsim.wreckAndLedgerLines))}
              <section class="card-section bay-panel" aria-label="ship mind berth sealing wreck salvage and vault ledger">
                <div class="card-section-head">
                  <h3>Ship Mind Berth, Wreck Lot Salvage &amp; Vault Ledger (+ship/mind · @salvage · @inv)</h3>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(formatShipMindStatusCommand())}>
                      Check Ship Mind
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(formatInvSalvageStatusCommand())}>
                      Scan Wrecks
                    </button>
                    <button
                      type="button"
                      class="ghost sm"
                      disabled={formatInvShowCommand(effectiveInvLedgerEndpoint) === null}
                      onclick={() => {
                        const c = formatInvShowCommand(effectiveInvLedgerEndpoint);
                        if (c) runQuery(c);
                      }}
                    >
                      Pool Ledger
                    </button>
                    <button
                      type="button"
                      class="ghost sm"
                      disabled={formatInvReservationsCommand(effectiveInvLedgerEndpoint) === null}
                      onclick={() => {
                        const c = formatInvReservationsCommand(effectiveInvLedgerEndpoint);
                        if (c) runQuery(c);
                      }}
                    >
                      Reservations
                    </button>
                    <button type="button" class="ghost sm" onclick={() => { wreckLedgerOpen = false; hideLines(app.tacsim.wreckAndLedgerLines); }}>Hide</button>
                  </div>
                </div>

                {#if parsedWreckAndLedger.shipMind.state !== "unknown"}
                  <div class="bay-alert" class:warn-txt={parsedWreckAndLedger.shipMind.refitBlocked}>
                    <strong>Ship Mind:</strong> {parsedWreckAndLedger.shipMind.summaryText}
                    {#if parsedWreckAndLedger.shipMind.refitBlocked}
                      {" "}· <em>Unseal before refitting, stripping, or scrapping this hull.</em>
                    {/if}
                  </div>
                {/if}
                {#if parsedWreckAndLedger.latestNotice && parsedWreckAndLedger.latestNotice !== parsedWreckAndLedger.shipMind.summaryText}
                  <div class="bay-alert muted">{parsedWreckAndLedger.latestNotice}</div>
                {/if}

                <div class="act-row" aria-label="ship mind berth sealing controls">
                  <input type="text" class="mini-input" placeholder="Mind License #" bind:value={shipMindLicDraft} />
                  <input type="text" class="mini-input" placeholder="Org (opt)" bind:value={shipMindOrgDraft} />
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={formatShipMindSealCommand(shipMindLicDraft, shipMindOrgDraft, false) === null}
                    onclick={() => {
                      const c = formatShipMindSealCommand(shipMindLicDraft, shipMindOrgDraft, false);
                      if (c) onCmd(c);
                    }}
                  >
                    Preview Seal
                  </button>
                  <button
                    type="button"
                    class="buybtn sm"
                    class:armed={twice.armed(shipMindSealPreviewCmd)}
                    disabled={shipMindSealPreviewCmd === null}
                    title={shipMindSealPreviewCmd ?? "Enter filed mind license # to seal aboard berthed hull"}
                    onclick={() => sendTwice(shipMindSealPreviewCmd)}
                  >
                    {twice.armed(shipMindSealPreviewCmd) ? "Confirm Seal Mind" : "Seal Mind"}
                  </button>
                  <button
                    type="button"
                    class="sellbtn sm"
                    class:armed={twice.armed(formatShipMindUnsealCommand(true))}
                    onclick={() => sendTwice(formatShipMindUnsealCommand(true))}
                  >
                    {twice.armed(formatShipMindUnsealCommand(true)) ? "Confirm Unseal" : "Unseal Mind"}
                  </button>
                </div>

                <div class="act-row" aria-label="wreck stranded lot recovery controls">
                  <input type="text" class="mini-input" placeholder="Wreck #" bind:value={wreckIdDraft} />
                  <input type="text" class="mini-input" placeholder="Wreck Ep #" bind:value={wreckFromEpDraft} />
                  <input type="text" class="mini-input" placeholder="lot#<16hex>" bind:value={wreckLotIdDraft} />
                  <input type="text" class="mini-input" placeholder="Dest Vault # (opt)" bind:value={wreckToEpDraft} />
                  <button
                    type="button"
                    class="buybtn sm"
                    class:armed={twice.armed(wreckRecoverPreviewCmd)}
                    disabled={wreckRecoverPreviewCmd === null}
                    title={wreckRecoverPreviewCmd ?? "Enter Wreck #, Wreck Endpoint #, Lot ID, and Destination Vault #"}
                    onclick={() => sendTwice(wreckRecoverPreviewCmd)}
                  >
                    {twice.armed(wreckRecoverPreviewCmd) ? "Confirm Recover Lot" : "Recover Stranded Lot"}
                  </button>
                </div>

                {#if parsedWreckAndLedger.wreckSites.length > 0}
                  <div class="treasury-sublist" aria-label="recoverable wreck endpoints">
                    {#each parsedWreckAndLedger.wreckSites as ws (ws.siteToken)}
                      <div class="act-row">
                        <span>
                          <strong>Wreck #{ws.wreckId}</strong> (in #{ws.siteId}) · Endpoint #{ws.endpointId}
                        </span>
                        <button
                          type="button"
                          class="ghost sm"
                          onclick={() => {
                            wreckIdDraft = ws.wreckId;
                            wreckFromEpDraft = ws.endpointId;
                            invLedgerEpDraft = ws.endpointId;
                          }}
                        >
                          Select Site
                        </button>
                        <button type="button" class="ghost sm" onclick={() => runQuery(ws.listLotsCommand)}>
                          List Wreck Lots
                        </button>
                      </div>
                    {/each}
                  </div>
                {/if}

                <div class="act-row" aria-label="inventory endpoint ledger inspector">
                  <input type="text" class="mini-input" placeholder="Vault Endpoint # (opt)" bind:value={invLedgerEpDraft} />
                  {#if parsedWreckAndLedger.endpointHeader}
                    <span class="muted">
                      <strong>{parsedWreckAndLedger.endpointHeader}</strong>
                      {#if parsedWreckAndLedger.quarantineReason}{" "}· <strong class="warn">QUARANTINED: {parsedWreckAndLedger.quarantineReason}</strong>{/if}
                      {#if parsedWreckAndLedger.poolEmpty}{" "}· (nothing pooled){/if}
                    </span>
                  {/if}
                  {#if parsedWreckAndLedger.poolNextAfter}
                    <button
                      type="button"
                      class="ghost sm"
                      onclick={() => {
                        const c = formatInvShowCommand(effectiveInvLedgerEndpoint, parsedWreckAndLedger.poolNextAfter);
                        if (c) runQuery(c);
                      }}
                    >
                      More Pool
                    </button>
                  {/if}
                  {#if parsedWreckAndLedger.reservationsNextAfter}
                    <button
                      type="button"
                      class="ghost sm"
                      onclick={() => {
                        const c = formatInvReservationsCommand(effectiveInvLedgerEndpoint, parsedWreckAndLedger.reservationsNextAfter);
                        if (c) runQuery(c);
                      }}
                    >
                      More Reservations
                    </button>
                  {/if}
                </div>

                {#if parsedWreckAndLedger.poolRows.length > 0}
                  <div class="treasury-sublist" aria-label="pooled endpoint commodities">
                    {#each parsedWreckAndLedger.poolRows as pr, idx (idx)}
                      <div class="act-row">
                        <span><strong>{pr.commodity}</strong> · {pr.heldReservations} held reservation(s)</span>
                      </div>
                    {/each}
                  </div>
                {/if}

                {#if parsedWreckAndLedger.reservations.length > 0}
                  <div class="treasury-sublist" aria-label="active inventory reservations">
                    {#each parsedWreckAndLedger.reservations as rr (rr.reservationHex)}
                      <div class="act-row">
                        <span><strong>{rr.commodity}</strong> · {rr.amount} × {rr.reservationHex} · [{rr.state}]</span>
                      </div>
                    {/each}
                  </div>
                {/if}
              </section>
            {/if}

            {#if autonomyCaptivesOpen || parsedAutonomyDesk.hasData}
              <section class="card-section bay-panel" aria-label="ship and rig autonomy posture cab boarding permissions and captives">
                <div class="card-section-head">
                  <h3>Autonomy Posture, Rig Cab, Permissions &amp; Captives (+ship/posture · +tv · +ship/captives)</h3>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(formatShipPostureCommand())}>
                      Ship Posture
                    </button>
                    <button
                      type="button"
                      class="ghost sm"
                      onclick={() => {
                        const c = formatTvPostureCommand(autonomyRigSlotDraft);
                        if (c) runQuery(c);
                      }}
                    >
                      Rig {autonomyRigSlotDraft} Posture
                    </button>
                    <button
                      type="button"
                      class="ghost sm"
                      onclick={() => {
                        const c = formatTvPermissionsCommand(autonomyRigSlotDraft, false);
                        if (c) runQuery(c);
                      }}
                    >
                      Rig {autonomyRigSlotDraft} Perms
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(formatShipCaptivesCommand())}>
                      Captives
                    </button>
                  </div>
                </div>

                {#if parsedAutonomyDesk.latestNotice}
                  <div class="bay-alert muted">{parsedAutonomyDesk.latestNotice}</div>
                {/if}

                <div class="act-row" aria-label="ship offline posture controls">
                  <span>
                    <strong>Ship Offline Posture:</strong>
                    {parsedAutonomyDesk.shipPosture.posture
                      ? ` ${parsedAutonomyDesk.shipPosture.posture}${parsedAutonomyDesk.shipPosture.unitName ? ` (${parsedAutonomyDesk.shipPosture.unitName})` : ""}`
                      : " unread"}
                  </span>
                  {#each ["return", "guard", "hold"] as AutonomyPostureWord[] as word (word)}
                    <button
                      type="button"
                      class="ghost sm"
                      class:active={parsedAutonomyDesk.shipPosture.posture === word.toUpperCase()}
                      onclick={() => onCmd(formatShipPostureCommand(word))}
                    >
                      {word.toUpperCase()}
                    </button>
                  {/each}
                </div>

                <div class="act-row" aria-label="rig slot posture bay hatch and cab boarding controls">
                  <select class="mini-input" aria-label="rig slot" bind:value={autonomyRigSlotDraft}>
                    <option value={1}>Rig 1</option>
                    <option value={2}>Rig 2</option>
                    <option value={3}>Rig 3</option>
                    <option value={4}>Rig 4</option>
                  </select>
                  {#each ["return", "guard", "hold"] as AutonomyPostureWord[] as word (word)}
                    <button
                      type="button"
                      class="ghost sm"
                      onclick={() => {
                        const c = formatTvPostureCommand(autonomyRigSlotDraft, word);
                        if (c) onCmd(c);
                      }}
                    >
                      Rig {word.toUpperCase()}
                    </button>
                  {/each}
                  <button type="button" class="ghost sm" onclick={() => onCmd(formatTvBayAccessCommand("in"))}>
                    Enter Bay
                  </button>
                  <button type="button" class="ghost sm" onclick={() => onCmd(formatTvBayAccessCommand("out"))}>
                    To Hold
                  </button>
                  <button
                    type="button"
                    class="ghost sm"
                    onclick={() => {
                      const c = formatTvBoardCommand(autonomyRigSlotDraft);
                      if (c) onCmd(c);
                    }}
                  >
                    Board Rig {autonomyRigSlotDraft}
                  </button>
                  <button
                    type="button"
                    class="ghost sm"
                    onclick={() => {
                      const c = formatTvLeaveCommand(autonomyRigSlotDraft);
                      if (c) onCmd(c);
                    }}
                  >
                    Leave Rig {autonomyRigSlotDraft}
                  </button>
                </div>

                {#if parsedAutonomyDesk.rigPostures.length > 0}
                  <div class="treasury-sublist" aria-label="rig autonomy postures">
                    {#each parsedAutonomyDesk.rigPostures as rp (rp.slot)}
                      <div class="act-row">
                        <span>
                          <strong>Rig {rp.slot}:</strong> {rp.posture} · [{rp.delivery}]
                        </span>
                      </div>
                    {/each}
                  </div>
                {/if}

                <div class="act-row" aria-label="mind guided rig launch controls">
                  <input
                    type="text"
                    class="mini-input"
                    placeholder="Mind (filed:<lic> or draft:<name>)"
                    bind:value={autonomyLaunchMindDraft}
                  />
                  <input
                    type="text"
                    class="mini-input"
                    placeholder="Org (opt)"
                    bind:value={autonomyLaunchOrgDraft}
                  />
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!autonomyLaunchPreviewCmd}
                    onclick={() => {
                      if (autonomyLaunchPreviewCmd) runQuery(autonomyLaunchPreviewCmd);
                    }}
                  >
                    Preview Launch
                  </button>
                  <button
                    type="button"
                    class="buybtn sm"
                    disabled={!autonomyLaunchCommitCmd}
                    onclick={() => sendTwice(autonomyLaunchCommitCmd)}
                  >
                    {twice.armed(autonomyLaunchCommitCmd)
                      ? `Confirm Launch Rig ${autonomyRigSlotDraft}`
                      : `Launch Rig ${autonomyRigSlotDraft} w/ Mind`}
                  </button>
                </div>

                {#if parsedAutonomyDesk.activeCabConsole}
                  <div class="bay-alert" aria-label="active rig cab console handoff">
                    <strong>Rig {parsedAutonomyDesk.activeCabConsole.slot} {parsedAutonomyDesk.activeCabConsole.station} Console (#{parsedAutonomyDesk.activeCabConsole.unitId}):</strong>
                    <button
                      type="button"
                      class="ghost sm"
                      onclick={() => onCmd(parsedAutonomyDesk.activeCabConsole!.focusCommand)}
                    >
                      Focus Console
                    </button>
                    <button
                      type="button"
                      class="buybtn sm"
                      onclick={() => onCmd(parsedAutonomyDesk.activeCabConsole!.handoffCommand)}
                    >
                      Request Control
                    </button>
                  </div>
                {/if}

                {#if parsedAutonomyDesk.pendingLoanOffer}
                  <div class="bay-alert" aria-label="occator operational loan offer">
                    <span>{parsedAutonomyDesk.pendingLoanOffer.text}</span>
                    <button
                      type="button"
                      class="buybtn sm"
                      onclick={() =>
                        sendTwice(parsedAutonomyDesk.pendingLoanOffer!.acceptCommand)}
                    >
                      {twice.armed(parsedAutonomyDesk.pendingLoanOffer.acceptCommand)
                        ? `Confirm Rig ${parsedAutonomyDesk.pendingLoanOffer.slot} Loans`
                        : `Accept Rig ${parsedAutonomyDesk.pendingLoanOffer.slot} Loans`}
                    </button>
                  </div>
                {/if}

                {#if parsedAutonomyDesk.rigLoans.length > 0}
                  <div class="treasury-sublist" aria-label="occator rig operational loans">
                    {#each parsedAutonomyDesk.rigLoans as loan (`${loan.slot}:${loan.grantId}`)}
                      <div class="act-row">
                        <span>
                          <strong>Rig {loan.slot} Loan #{loan.grantId}:</strong> {loan.capability} ·
                          {loan.allowed ? "allowed now" : "inactive"} ·
                          {loan.delegable ? "delegable" : "no onward delegation"}
                        </span>
                      </div>
                    {/each}
                  </div>
                {/if}

                {#if parsedAutonomyDesk.captives.length > 0}
                  <div class="treasury-sublist" aria-label="ship captives roster">
                    {#each parsedAutonomyDesk.captives as cap (cap.id)}
                      <div class="act-row">
                        <span>
                          <strong>{cap.name} (#{cap.id})</strong> · aboard {cap.carrier} · {cap.condition} · {cap.hoursHeld} IC h
                        </span>
                        <button
                          type="button"
                          class="sellbtn sm"
                          onclick={() =>
                            sendTwice(formatShipReleaseCaptiveCommand(cap.id))}
                        >
                          {twice.armed(formatShipReleaseCaptiveCommand(cap.id))
                            ? `Confirm Release ${cap.name}`
                            : "Release"}
                        </button>
                      </div>
                    {/each}
                  </div>
                {:else if parsedAutonomyDesk.captivesEmpty}
                  <div class="muted">You hold nobody aboard.</div>
                {/if}
              </section>
            {/if}

            {#if corridorAtlasOpen}
              <section class="card-section bay-panel" aria-label="corridor atlas, world clock and rules packs">
                <div class="card-section-head">
                  <h3>Corridor Atlas, World Clock &amp; Rules Packs (@corridor · @tacsim)</h3>
                  <div class="act-row">
                    <button
                      type="button"
                      class="ghost sm"
                      onclick={() => {
                        const c = formatCorridorShowCommand(corridorRouteDraft);
                        if (c) runQuery(c);
                      }}
                    >
                      Show Route
                    </button>
                    <button
                      type="button"
                      class="ghost sm"
                      onclick={() => {
                        const c = formatCorridorRulesCommand(corridorRouteDraft);
                        if (c) runQuery(c);
                      }}
                    >
                      Hazard &amp; Interdiction
                    </button>
                    <button
                      type="button"
                      class="ghost sm"
                      onclick={() => {
                        const c = formatCorridorDomainCommand(corridorRouteDraft);
                        if (c) runQuery(c);
                      }}
                    >
                      Domain Hosts
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(formatWorldTimeShowCommand())}>
                      World Clock
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(formatRulesPackListCommand())}>
                      Rules Packs
                    </button>
                  </div>
                </div>

                <div class="act-row" aria-label="corridor route selector">
                  <select class="mini-input" aria-label="shipped corridor preset" bind:value={corridorRouteDraft}>
                    {#each SHIPPED_CORRIDOR_PRESETS as preset (preset.id)}
                      <option value={preset.id}>{preset.label} ({preset.hazardHint})</option>
                    {/each}
                  </select>
                  <input
                    type="text"
                    class="mini-input"
                    aria-label="custom corridor id"
                    placeholder="Route id"
                    bind:value={corridorRouteDraft}
                  />
                </div>

                <div class="act-row" aria-label="public rules pack inspector">
                  <input
                    type="text"
                    class="mini-input"
                    aria-label="rules pack id"
                    placeholder="Pack id[@ver], then the entry to go on from"
                    bind:value={rulesPackRefDraft}
                  />
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!rulesPackCmd}
                    onclick={() => rulesPackCmd && runQuery(rulesPackCmd)}
                  >
                    Inspect Pack
                  </button>
                </div>
              </section>
            {/if}

            {#if mindMarketOpen || parsedMindMarket.hasData}
              <section class="card-section bay-panel" aria-label="mind license marketplace renewals resale and publishing">
                <div class="card-section-head">
                  <h3>Mind License Exchange, Renewals, Resale &amp; Publishing (+minds · @mind/publish)</h3>
                  <div class="act-row">
                    <input
                      type="text"
                      class="mini-input"
                      aria-label="mind market org"
                      placeholder="Org (opt)"
                      bind:value={mindMarketOrgDraft}
                    />
                    <button type="button" class="ghost sm" onclick={() => runQuery(formatMindsListCommand())}>
                      Counter Listings
                    </button>
                    <button
                      type="button"
                      class="ghost sm"
                      onclick={() => {
                        const c = formatMindsHoldingsCommand(mindMarketOrgDraft);
                        if (c) runQuery(c);
                      }}
                    >
                      My Licenses
                    </button>
                    {#if parsedMindMarket.listingsNextCode}
                      <button
                        type="button"
                        class="ghost sm"
                        onclick={() => {
                          const c = formatMindsNextCommand(parsedMindMarket.listingsNextCode!);
                          if (c) runQuery(c);
                        }}
                      >
                        Next Listings Page
                      </button>
                    {/if}
                    {#if parsedMindMarket.holdingsMoreCommand}
                      <button
                        type="button"
                        class="ghost sm"
                        onclick={() => runQuery(parsedMindMarket.holdingsMoreCommand!)}
                      >
                        More Licenses
                      </button>
                    {/if}
                  </div>
                </div>

                {#if parsedMindMarket.latestNotice}
                  <div class="bay-alert muted">{parsedMindMarket.latestNotice}</div>
                {/if}

                {#if parsedMindMarket.listings.length > 0}
                  <div class="treasury-sublist" aria-label="mind market counter listings">
                    {#each parsedMindMarket.listings as row (row.code)}
                      <div class="act-row">
                        <span>
                          <strong>{row.code}</strong> · {row.name} [{row.form} · Class {row.coreClass}] · {row.priceText} ({row.termDays}+{row.graceDays}d)
                          {#if row.flags} · {row.flags}{/if}
                        </span>
                        <button type="button" class="ghost sm" onclick={() => runQuery(row.detailCommand)}>
                          Terms
                        </button>
                        <button
                          type="button"
                          class="buybtn sm"
                          onclick={() => {
                            const c = formatMindsBuyStepCommand(row.code, "quote", mindMarketOrgDraft);
                            if (c) onCmd(c);
                          }}
                        >
                          Quote
                        </button>
                      </div>
                    {/each}
                  </div>
                {:else if parsedMindMarket.listingsEmpty}
                  <div class="muted">No minds are for sale at this counter.</div>
                {/if}

                {#if parsedMindMarket.detail}
                  <div class="bay-alert" aria-label="mind listing detail and escrow actions">
                    <div>
                      <strong>Listing {parsedMindMarket.detail.code}:</strong> {parsedMindMarket.detail.name}
                      {#if parsedMindMarket.detail.form} · {parsedMindMarket.detail.form}{/if}
                      {#if parsedMindMarket.detail.coreClass} · Class {parsedMindMarket.detail.coreClass}+{/if}
                    </div>
                    {#if parsedMindMarket.detail.termsText}
                      <div class="muted">{parsedMindMarket.detail.termsText}</div>
                    {/if}
                    {#if parsedMindMarket.detail.splitText}
                      <div class="muted">{parsedMindMarket.detail.splitText}</div>
                    {/if}
                    {#if parsedMindMarket.detail.quoteStatusText}
                      <div class="muted">{parsedMindMarket.detail.quoteStatusText}</div>
                    {/if}
                    <div class="act-row">
                      <button
                        type="button"
                        class="ghost sm"
                        onclick={() => {
                          const c = formatMindsBuyStepCommand(parsedMindMarket.detail!.code, "quote", mindMarketOrgDraft);
                          if (c) onCmd(c);
                        }}
                      >
                        Request Quote
                      </button>
                      <button
                        type="button"
                        class="buybtn sm"
                        onclick={() =>
                          sendTwice(formatMindsBuyStepCommand(parsedMindMarket.detail!.code, "pay", mindMarketOrgDraft))}
                      >
                        {twice.armed(formatMindsBuyStepCommand(parsedMindMarket.detail.code, "pay", mindMarketOrgDraft))
                          ? "Confirm Pay Escrow"
                          : "Pay Quote"}
                      </button>
                      <button
                        type="button"
                        class="buybtn sm"
                        onclick={() =>
                          sendTwice(formatMindsBuyStepCommand(parsedMindMarket.detail!.code, "complete", mindMarketOrgDraft))}
                      >
                        {twice.armed(formatMindsBuyStepCommand(parsedMindMarket.detail.code, "complete", mindMarketOrgDraft))
                          ? "Confirm Take License"
                          : "Complete"}
                      </button>
                      <button
                        type="button"
                        class="sellbtn sm"
                        onclick={() =>
                          sendTwice(formatMindsBuyStepCommand(parsedMindMarket.detail!.code, "refund", mindMarketOrgDraft))}
                      >
                        {twice.armed(formatMindsBuyStepCommand(parsedMindMarket.detail.code, "refund", mindMarketOrgDraft))
                          ? "Confirm Refund"
                          : "Refund"}
                      </button>
                    </div>
                  </div>
                {/if}

                {#if parsedMindMarket.waitingPurchases.length > 0}
                  <div class="treasury-sublist" aria-label="mind escrow purchases waiting">
                    {#each parsedMindMarket.waitingPurchases as wp (wp.code)}
                      <div class="act-row">
                        <span><strong>Escrow {wp.code}:</strong> paid into escrow</span>
                        <button
                          type="button"
                          class="buybtn sm"
                          onclick={() => sendTwice(wp.completeCommand)}
                        >
                          {twice.armed(wp.completeCommand) ? "Confirm Complete" : "Complete"}
                        </button>
                        <button
                          type="button"
                          class="sellbtn sm"
                          onclick={() => sendTwice(wp.refundCommand)}
                        >
                          {twice.armed(wp.refundCommand) ? "Confirm Refund" : "Refund"}
                        </button>
                      </div>
                    {/each}
                  </div>
                {/if}

                {#if parsedMindMarket.holdings.length > 0}
                  <div class="treasury-sublist" aria-label="owned and paid mind licenses">
                    {#each parsedMindMarket.holdings as hold (`${hold.kind}:${hold.id}`)}
                      <div class="act-row">
                        <span>
                          <strong>{hold.kind === "owner" ? `Filed #${hold.id}` : `License #${hold.id}`}</strong>
                          {" "}· {hold.name} ({hold.lineKind})
                          {#if hold.form} · {hold.form}{/if}
                          {" "}· {hold.phaseAndFlags}
                        </span>
                        {#if hold.kind === "paid"}
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => {
                              const c = formatMindsRenewCommand(hold.id, "check", mindMarketOrgDraft);
                              if (c) onCmd(c);
                            }}
                          >
                            Renew
                          </button>
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => {
                              mindTradeKindDraft = "resale";
                              mindTradeSubjectDraft = hold.id;
                            }}
                          >
                            Resell
                          </button>
                        {:else}
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => {
                              const c = formatMindAttestCommand(hold.id, mindMarketOrgDraft);
                              if (c) onCmd(c);
                            }}
                          >
                            Attest
                          </button>
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => {
                              mindPubFiledDraft = hold.id;
                            }}
                          >
                            Publish
                          </button>
                        {/if}
                      </div>
                    {/each}
                  </div>
                {:else if parsedMindMarket.holdingsEmpty}
                  <div class="muted">You hold no mind licenses.</div>
                {/if}

                {#if parsedMindMarket.renewalOffer}
                  {@const renewNames = `pays ${parsedMindMarket.renewalOffer.priceText}`}
                  <div class="bay-alert" aria-label="mind license renewal offer">
                    <span>
                      <strong>Renewal Offer (License #{parsedMindMarket.renewalOffer.licenseId}):</strong>
                      {" "}{parsedMindMarket.renewalOffer.priceText} ({parsedMindMarket.renewalOffer.termDays}+{parsedMindMarket.renewalOffer.graceDays}d · {parsedMindMarket.renewalOffer.hoursLeft}h left)
                    </span>
                    <button
                      type="button"
                      class="buybtn sm"
                      onclick={() =>
                        sendTwice(formatMindsRenewCommand(parsedMindMarket.renewalOffer!.licenseId, "pay", mindMarketOrgDraft), renewNames)}
                    >
                      {twice.armed(formatMindsRenewCommand(parsedMindMarket.renewalOffer.licenseId, "pay", mindMarketOrgDraft), renewNames)
                        ? "Confirm Pay Renewal"
                        : "Pay Renewal"}
                    </button>
                    <button
                      type="button"
                      class="sellbtn sm"
                      onclick={() =>
                        sendTwice(formatMindsRenewCommand(parsedMindMarket.renewalOffer!.licenseId, "decline", mindMarketOrgDraft))}
                    >
                      {twice.armed(formatMindsRenewCommand(parsedMindMarket.renewalOffer.licenseId, "decline", mindMarketOrgDraft))
                        ? "Confirm Decline"
                        : "Decline"}
                    </button>
                  </div>
                {/if}

                {#if parsedMindMarket.privateTradeOffers.length > 0}
                  <div class="treasury-sublist" aria-label="incoming mind resale and charter offers">
                    {#each parsedMindMarket.privateTradeOffers as offer (`${offer.kind}:${offer.subjectId}`)}
                      <div class="act-row">
                        <span>
                          <strong>{offer.kind === "resale" ? `License #${offer.subjectId} Resale` : `Filed #${offer.subjectId} Charter`}</strong>
                          {" "}· {offer.priceText} ({offer.minutesLeft}m left)
                        </span>
                        {#if offer.acceptCommand}
                          <button
                            type="button"
                            class="buybtn sm"
                            onclick={() =>
                              sendTwice(offer.acceptCommand, `pays ${offer.priceText}`)}
                          >
                            {twice.armed(offer.acceptCommand, `pays ${offer.priceText}`)
                              ? "Confirm Accept"
                              : "Accept Offer"}
                          </button>
                        {/if}
                      </div>
                    {/each}
                  </div>
                {/if}

                <div class="act-row" aria-label="peer mind resale and charter trading composer">
                  <select class="mini-input" aria-label="mind trade kind" bind:value={mindTradeKindDraft}>
                    <option value="resale">License Resale</option>
                    <option value="charter">Charter Transfer</option>
                  </select>
                  <input
                    type="text"
                    class="mini-input"
                    placeholder={mindTradeKindDraft === "resale" ? "License #" : "Filed #"}
                    bind:value={mindTradeSubjectDraft}
                  />
                  <input type="text" class="mini-input" placeholder="Buyer player" bind:value={mindTradePlayerDraft} />
                  <input type="text" class="mini-input" placeholder="Price (cr)" bind:value={mindTradePriceDraft} />
                  <button
                    type="button"
                    class="buybtn sm"
                    disabled={!mindTradeOfferPreviewCmd}
                    onclick={() => sendTwice(mindTradeOfferPreviewCmd)}
                  >
                    {twice.armed(mindTradeOfferPreviewCmd) ? "Confirm Offer" : "Offer Trade"}
                  </button>
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!mindTradeAcceptCheckCmd}
                    onclick={() => {
                      if (mindTradeAcceptCheckCmd) runQuery(mindTradeAcceptCheckCmd);
                    }}
                  >
                    Check Offers
                  </button>
                </div>

                <div class="act-row" aria-label="counter mind publish and fork controls">
                  <input type="text" class="mini-input" placeholder="Filed # or Lic #" bind:value={mindPubFiledDraft} />
                  <select class="mini-input" aria-label="mind publish form" bind:value={mindPubFormDraft}>
                    <option value="sealed">sealed</option>
                    <option value="open">open</option>
                    <option value="open-resale">open-resale</option>
                  </select>
                  {#if mindPubFormDraft !== "sealed"}
                    <input
                      type="number"
                      min="0"
                      max="300"
                      class="mini-input"
                      placeholder="Royalty ‰"
                      bind:value={mindPubRoyaltyDraft}
                    />
                  {/if}
                  <label class="muted">
                    <input type="checkbox" bind:checked={mindPubTransferable} /> Transferable
                  </label>
                  <button
                    type="button"
                    class="buybtn sm"
                    disabled={!mindPublishPreviewCmd}
                    onclick={() => sendTwice(mindPublishPreviewCmd)}
                  >
                    {twice.armed(mindPublishPreviewCmd) ? "Confirm Publish" : "Publish at Counter"}
                  </button>
                  <input type="text" class="mini-input" placeholder="Fork draft name" bind:value={mindForkDraftName} />
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!formatMindForkCommand(mindPubFiledDraft, mindForkDraftName)}
                    onclick={() => {
                      const c = formatMindForkCommand(mindPubFiledDraft, mindForkDraftName);
                      if (c) onCmd(c);
                    }}
                  >
                    Fork Open
                  </button>
                </div>
              </section>
            {/if}

            {#if stationDeskOpen || parsedStations.hasData}
              <section class="card-section bay-panel" aria-label="station control">
                <div class="card-section-head">
                  <h3>Station Control (+stations · @station)</h3>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(formatStationsListCommand())}>
                      My Billets
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(formatStationShowCommand())}>
                      Driving Station
                    </button>
                  </div>
                </div>

                {#if parsedStations.latestNotice}
                  <div class="bay-alert muted">{parsedStations.latestNotice}</div>
                {/if}

                {#if parsedStations.drivingStatusText}
                  <div class="bay-alert" aria-label="active driving station lease">
                    <strong>Station Control:</strong> {parsedStations.drivingStatusText}
                    {#if parsedStations.drivingUnit && parsedStations.drivingStation}
                      <button
                        type="button"
                        class="sellbtn sm"
                        onclick={() =>
                          sendTwice(
                            formatStationReleaseCommand(
                              parsedStations.drivingUnit!,
                              parsedStations.drivingStation!,
                            ),
                          )}
                      >
                        {twice.armed(formatStationReleaseCommand( parsedStations.drivingUnit, parsedStations.drivingStation, ))
                          ? "Confirm Release Lease"
                          : "Release Lease"}
                      </button>
                      <button
                        type="button"
                        class="ghost sm"
                        onclick={() => {
                          const c = formatStationCancelCommand(
                            parsedStations.drivingUnit!,
                            parsedStations.drivingStation!,
                          );
                          if (c) onCmd(c);
                        }}
                      >
                        Cancel Handoff
                      </button>
                    {/if}
                  </div>
                {/if}

                {#if parsedStations.billets.length > 0}
                  <div class="treasury-sublist" aria-label="station billets">
                    {#each parsedStations.billets as b (`${b.unitLabel}:${b.station}`)}
                      <div class="act-row">
                        <span>
                          <strong>{b.unitLabel}</strong> · <code>{b.station}</code> ({b.role})
                          {#if b.focused} · <strong>[FOCUSED]</strong>{/if}
                        </span>
                        {#if b.focusCommand}
                          <button type="button" class="ghost sm" onclick={() => onCmd(b.focusCommand!)}>
                            Focus
                          </button>
                        {/if}
                        {#if b.releaseCommand}
                          <button
                            type="button"
                            class="sellbtn sm"
                            onclick={() =>
                              sendTwice(b.releaseCommand)}
                          >
                            {twice.armed(b.releaseCommand) ? "Confirm Release" : "Release"}
                          </button>
                        {/if}
                      </div>
                    {/each}
                  </div>
                {:else if parsedStations.billetsEmpty}
                  <div class="muted">You hold no billets.</div>
                {/if}

              </section>
            {/if}

            {#if journeyWorkshopOpen || (parsedJourneyWorkshop.hasData && !hiddenLines.has(app.tacsim.journeyWorkshopLines))}
              <section class="card-section bay-panel" aria-label="carrier journeys and mind workshop desk">
                <div class="card-section-head">
                  <h3>Carrier Journeys &amp; Mind Workshop (@journey · @mind)</h3>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(formatJourneyListCommand())}>
                      List Journeys
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(formatMindListCommand())}>
                      Mind Library
                    </button>
                    <button type="button" class="ghost sm" onclick={() => readRuns()}>
                      Proving Runs
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(formatMindDoctrineCommand())}>
                      Doctrine Library
                    </button>
                    <button type="button" class="ghost sm" onclick={() => { journeyWorkshopOpen = false; hideLines(app.tacsim.journeyWorkshopLines); }}>Hide</button>
                  </div>
                </div>

                {#if parsedJourneyWorkshop.latestNotice}
                  <div class="bay-alert muted">{parsedJourneyWorkshop.latestNotice}</div>
                {/if}

                <div class="act-row" aria-label="carrier journey planner controls">
                  <input
                    type="text"
                    class="mini-input"
                    placeholder="Carrier (#id or name)"
                    bind:value={journeyCarrierDraft}
                  />
                  <input
                    type="text"
                    class="mini-input"
                    placeholder="Route id (e.g. ceres_stickney)"
                    bind:value={journeyRouteDraft}
                  />
                  <input
                    type="text"
                    class="mini-input"
                    placeholder="Staff only: place[:secs] ..."
                    bind:value={journeyLegsDraft}
                  />
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!formatJourneyShowCommand(effectiveJourneyCarrier)}
                    onclick={() => {
                      const c = formatJourneyShowCommand(effectiveJourneyCarrier);
                      if (c) runQuery(c);
                    }}
                  >
                    Inspect Journey
                  </button>
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!formatJourneyPlanCommand(effectiveJourneyCarrier, journeyRouteDraft, journeyLegsDraft)}
                    onclick={() => {
                      const c = formatJourneyPlanCommand(
                        effectiveJourneyCarrier,
                        journeyRouteDraft,
                        journeyLegsDraft,
                      );
                      if (c) runQuery(c);
                    }}
                  >
                    Dry-Run Plan
                  </button>
                </div>

                {#if parsedJourneyWorkshop.journeys.length > 0}
                  <div class="order-cards" aria-label="active carrier journeys">
                    {#each parsedJourneyWorkshop.journeys as j (`j-${j.id}`)}
                      <div class="order-card">
                        <div class="order-card-head">
                          <strong>#{j.id} {j.carrier}</strong>
                          <span class="badge">{j.state}</span>
                          <span class="muted">route `{j.routeId}` · leg {j.cursor}/{j.totalLegs}</span>
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => {
                              journeyCarrierDraft = j.carrier;
                              runQuery(j.showCommand);
                            }}
                          >
                            Show Legs
                          </button>
                        </div>
                      </div>
                    {/each}
                  </div>
                {:else if parsedJourneyWorkshop.journeysEmpty}
                  <p class="muted">No carrier journeys currently visible.</p>
                {/if}

                {#if parsedJourneyWorkshop.journeyDetail}
                  {@const jd = parsedJourneyWorkshop.journeyDetail}
                  <div class="order-card" aria-label="carrier journey detail">
                    <div class="order-card-head">
                      <strong>
                        {jd.isPlanned ? "Planned Dry-Run" : `Carrier Journey #${jd.id}`}: {jd.carrier}
                      </strong>
                      <span class="badge">{jd.state}</span>
                      <span class="muted">route `{jd.routeId}` · leg {jd.cursor}/{jd.totalLegs}</span>
                      {#if jd.commitDepartCommand}
                        <button
                          type="button"
                          class="buybtn sm"
                          onclick={() =>
                            sendTwice(jd.commitDepartCommand)}
                        >
                          {twice.armed(jd.commitDepartCommand)
                            ? "Confirm Planned Departure"
                            : "Commit Planned Departure"}
                        </button>
                      {/if}
                    </div>
                    {#if jd.destination}
                      <div class="muted">Destination: {jd.destination}</div>
                    {/if}
                    {#if jd.anomaly}
                      <div class="bay-alert warn"><strong>ANOMALY:</strong> {jd.anomaly}</div>
                    {/if}
                    {#if jd.legs.length > 0}
                      <div class="act-row">
                        {#each jd.legs as leg (`leg-${leg.index}`)}
                          <span class="badge" data-tone={leg.completed ? "ok" : "neutral"}>
                            {leg.completed ? "✓" : "•"} Leg {leg.index} → {leg.place} ({leg.secs}s, IC {leg.dueIc})
                          </span>
                        {/each}
                      </div>
                    {/if}
                  </div>
                {/if}

                <div class="card-section-head" style="margin-top: 0.6rem;">
                  <h4>Mind Drafts, Registry Rating &amp; Filing (@mind/list · /rate · /file · /claim)</h4>
                </div>

                {#if parsedJourneyWorkshop.draftNames.length > 0}
                  <div class="act-row" aria-label="authored mind drafts">
                    <span class="muted">Drafts:</span>
                    {#each parsedJourneyWorkshop.draftNames as name (`draft-${name}`)}
                      <button
                        type="button"
                        class="qchip"
                        class:on={effectiveMindDraft === name}
                        onclick={() => {
                          mindDraftName = name;
                          const c = formatMindInfoCommand(name);
                          if (c) runQuery(c);
                        }}
                      >
                        {name}
                      </button>
                    {/each}
                  </div>
                {:else if parsedJourneyWorkshop.draftsEmpty}
                  <p class="muted">No authored mind drafts in your library yet.</p>
                {/if}

                {#if parsedJourneyWorkshop.draftInfo}
                  {@const di = parsedJourneyWorkshop.draftInfo}
                  <div class="bay-alert muted">
                    <strong>{di.name}</strong> · {di.bytes} B · Class {di.declaredClass} · Edit {di.edit} · Rev{" "}
                    <strong>{di.revision}</strong> · {di.namedVersions} named versions
                  </div>
                {/if}

                {#if parsedJourneyWorkshop.pendingReserveFileCommand}
                  <div class="bay-alert warn">
                    <strong>Charter Shell Reserved:</strong> Complete filing once confirmation settles.
                    <button
                      type="button"
                      class="buybtn sm"
                      onclick={() =>
                        sendTwice(parsedJourneyWorkshop.pendingReserveFileCommand)}
                    >
                      {twice.armed(parsedJourneyWorkshop.pendingReserveFileCommand)
                        ? "Confirm Complete Filing"
                        : `Complete Filing (${parsedJourneyWorkshop.pendingReserveFileCommand})`}
                    </button>
                  </div>
                {/if}

                <div class="act-row" aria-label="mind draft lifecycle controls">
                  <input type="text" class="mini-input" placeholder="Draft name" bind:value={mindDraftName} />
                  <input
                    type="text"
                    class="mini-input"
                    placeholder="Source (Standard or owned)"
                    bind:value={mindSourceRefDraft}
                  />
                  <input
                    type="text"
                    class="mini-input"
                    placeholder="Target / Rename name"
                    bind:value={mindTargetNameDraft}
                  />
                  <input type="text" class="mini-input" placeholder="Save note" bind:value={mindSaveNoteDraft} />
                  <button
                    type="button"
                    class="buybtn sm"
                    disabled={!formatMindNewCommand(mindDraftName, mindSourceRefDraft)}
                    onclick={() => {
                      const c = formatMindNewCommand(mindDraftName, mindSourceRefDraft);
                      if (c) onCmd(c);
                    }}
                  >
                    New Draft
                  </button>
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!formatMindInfoCommand(effectiveMindDraft)}
                    onclick={() => {
                      const c = formatMindInfoCommand(effectiveMindDraft);
                      if (c) runQuery(c);
                    }}
                  >
                    Info
                  </button>
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!formatMindCheckCommand(effectiveMindDraft)}
                    onclick={() => {
                      const c = formatMindCheckCommand(effectiveMindDraft);
                      if (c) runQuery(c);
                    }}
                  >
                    Check
                  </button>
                  <button
                    type="button"
                    class="buybtn sm"
                    disabled={!formatMindSaveCommand(effectiveMindDraft, mindSaveNoteDraft)}
                    onclick={() => {
                      const c = formatMindSaveCommand(effectiveMindDraft, mindSaveNoteDraft);
                      if (c) onCmd(c);
                    }}
                  >
                    Save Rev
                  </button>
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!formatMindLocalcopyCommand(effectiveMindDraft, mindTargetNameDraft)}
                    onclick={() => {
                      const c = formatMindLocalcopyCommand(effectiveMindDraft, mindTargetNameDraft);
                      if (c) onCmd(c);
                    }}
                  >
                    Copy Draft
                  </button>
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!formatMindRenameCommand(effectiveMindDraft, mindTargetNameDraft)}
                    onclick={() => {
                      const c = formatMindRenameCommand(effectiveMindDraft, mindTargetNameDraft);
                      if (c) onCmd(c);
                    }}
                  >
                    Rename
                  </button>
                  <button
                    type="button"
                    class="sellbtn sm"
                    disabled={!formatMindRemoveCommand(effectiveMindDraft)}
                    onclick={() =>
                      sendTwice(formatMindRemoveCommand(effectiveMindDraft))}
                  >
                    {twice.armed(formatMindRemoveCommand(effectiveMindDraft)) ? "Confirm Remove" : "Remove"}
                  </button>
                  <button
                    type="button"
                    class="ghost sm"
                    onclick={() => sendTwice(formatMindPruneCommand(64))}
                  >
                    {twice.armed(formatMindPruneCommand(64)) ? "Confirm Prune (64)" : "Prune Old Revs"}
                  </button>
                </div>

                <div class="act-row" aria-label="mind launch recipe and registry filing controls">
                  <select class="mini-input" aria-label="launch recipe" bind:value={mindLaunchRecipeDraft}>
                    {#each MIND_LAUNCH_RECIPES as r (r.id)}
                      <option value={r.id}>Launch: {r.label}</option>
                    {/each}
                  </select>
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!formatMindLaunchCommand(mindLaunchRecipeDraft, mindDraftName)}
                    onclick={() => {
                      const c = formatMindLaunchCommand(mindLaunchRecipeDraft, mindDraftName);
                      if (c) onCmd(c);
                    }}
                  >
                    Import Launch Draft
                  </button>
                  <input
                    type="text"
                    class="mini-input"
                    aria-label="mind revision"
                    placeholder={readMindRev ? `Rev ${readMindRev}` : "Rev #"}
                    bind:value={mindRevDraft}
                  />
                  <input
                    type="text"
                    class="mini-input"
                    placeholder="Charter name (opt)"
                    bind:value={mindCharterDraft}
                  />
                  <input type="text" class="mini-input" placeholder="Filed #" bind:value={mindFiledIdDraft} />
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!formatMindRateCommand(effectiveMindDraft, effectiveMindRev)}
                    title={mindRevTitle}
                    onclick={() => {
                      const c = formatMindRateCommand(effectiveMindDraft, effectiveMindRev);
                      if (c) onCmd(c);
                    }}
                  >
                    Rate{effectiveMindRev ? ` @${effectiveMindRev}` : ""}
                  </button>
                  <button
                    type="button"
                    class="buybtn sm"
                    disabled={!formatMindFileCommand(effectiveMindDraft, effectiveMindRev, mindCharterDraft)}
                    title={mindRevTitle}
                    onclick={() =>
                      sendTwice(formatMindFileCommand(effectiveMindDraft, effectiveMindRev, mindCharterDraft))}
                  >
                    {twice.armed(formatMindFileCommand(effectiveMindDraft, effectiveMindRev, mindCharterDraft))
                      ? `Confirm File Revision @${effectiveMindRev}`
                      : `File Revision${effectiveMindRev ? ` @${effectiveMindRev}` : ""}`}
                  </button>
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!formatMindUpdateCommand(mindFiledIdDraft, effectiveMindDraft, effectiveMindRev)}
                    title={mindRevTitle}
                    onclick={() =>
                      sendTwice(formatMindUpdateCommand(mindFiledIdDraft, effectiveMindDraft, effectiveMindRev))}
                  >
                    {twice.armed(formatMindUpdateCommand(mindFiledIdDraft, effectiveMindDraft, effectiveMindRev)) ? `Confirm Update Line @${effectiveMindRev}` : `Update Filed${effectiveMindRev ? ` @${effectiveMindRev}` : ""}`}
                  </button>
                  <button
                    type="button"
                    class="sellbtn sm"
                    disabled={!formatMindWithdrawCommand(mindFiledIdDraft)}
                    onclick={() =>
                      sendTwice(formatMindWithdrawCommand(mindFiledIdDraft))}
                  >
                    {twice.armed(formatMindWithdrawCommand(mindFiledIdDraft)) ? "Confirm Withdraw" : "Withdraw Filed"}
                  </button>
                </div>

                <div class="act-row" aria-label="registry quirk claim testimony">
                  <input
                    type="text"
                    class="mini-input"
                    placeholder="Earned hulls (#77 #91)"
                    bind:value={mindClaimHullsDraft}
                  />
                  <input
                    type="text"
                    class="mini-input"
                    placeholder="Registry testimony text"
                    bind:value={mindClaimTextDraft}
                  />
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!formatMindClaimCommand(mindClaimHullsDraft, mindClaimTextDraft)}
                    onclick={() =>
                      sendTwice(formatMindClaimCommand(mindClaimHullsDraft, mindClaimTextDraft))}
                  >
                    {twice.armed(formatMindClaimCommand(mindClaimHullsDraft, mindClaimTextDraft))
                      ? "Confirm File Quirk Claim"
                      : "File Quirk Claim"}
                  </button>
                </div>

                {#if parsedJourneyWorkshop.checkReports.length > 0}
                  {#if app.tacsim.mindCheckedDraft}
                    <div class="muted">Check of draft {app.tacsim.mindCheckedDraft}</div>
                  {/if}
                  <div class="order-cards" aria-label="mind check reports">
                    {#each parsedJourneyWorkshop.checkReports as rep, idx (`chk-${idx}`)}
                      <div class="order-card">
                        <div class="order-card-head">
                          <strong>{rep.picture}</strong>
                          <span class="badge">{rep.armed ? "Armed" : "Unarmed"}</span>
                          <span class="muted">
                            ops {rep.ops} · fees {rep.fees} · {rep.intents} intents · fault: {rep.fault}
                          </span>
                        </div>
                      </div>
                    {/each}
                  </div>
                {/if}

                <div class="card-section-head" style="margin-top: 0.6rem;">
                  <h4>Private Proving Bench (@mind/prove · /proves · /report)</h4>
                </div>
                <div class="act-row" aria-label="proving run builder">
                  <input
                    type="text"
                    class="mini-input"
                    placeholder="Opponent (Standard/Line or mirror)"
                    bind:value={mindProveOpponentDraft}
                  />
                  <input
                    type="number"
                    class="mini-input"
                    min="10"
                    max="100"
                    step="2"
                    aria-label="proving games count"
                    bind:value={mindProveGamesDraft}
                  />
                  <select class="mini-input" aria-label="proving scenario" bind:value={mindProveScenarioDraft}>
                    {#each MIND_PROVING_SCENARIOS as sc (sc)}
                      <option value={sc}>{sc}</option>
                    {/each}
                  </select>
                  <input
                    type="number"
                    class="mini-input"
                    min="1"
                    max="6"
                    aria-label="proving team size"
                    bind:value={mindProveSizeDraft}
                  />
                  <input type="text" class="mini-input" placeholder="Seed (opt)" bind:value={mindProveSeedDraft} />
                  <button
                    type="button"
                    class="buybtn sm"
                    disabled={!formatMindProveCommand(
                      effectiveMindDraft,
                      mindProveOpponentDraft,
                      mindProveGamesDraft,
                      mindProveScenarioDraft,
                      mindProveSizeDraft,
                      mindProveSeedDraft,
                    )}
                    onclick={() =>
                      sendProving(formatMindProveCommand( effectiveMindDraft, mindProveOpponentDraft, mindProveGamesDraft, mindProveScenarioDraft, mindProveSizeDraft, mindProveSeedDraft, ))}
                  >
                    {twice.armed(formatMindProveCommand( effectiveMindDraft, mindProveOpponentDraft, mindProveGamesDraft, mindProveScenarioDraft, mindProveSizeDraft, mindProveSeedDraft, ))
                      ? "Confirm Queue Proving"
                      : "Queue Proving Run"}
                  </button>
                </div>

                {#if !proving && app.minds.error}
                  <p class="muted" role="alert">{app.minds.error}</p>
                {/if}
                {#if !proving}
                  <p class="muted">Your proving runs have not been read yet.</p>
                {:else if proving.runs.length === 0}
                  <p class="muted">No retained proving runs.</p>
                {:else}
                  <div class="order-cards" aria-label="retained proving runs">
                    {#each proving.runs as run (run.run)}
                      {@const cancel = formatMindCancelCommand(run.run)}
                      {@const forget = formatMindForgetCommand(run.run)}
                      <div class="order-card">
                        <div class="order-card-head">
                          <strong>Run #{run.run}</strong>
                          <span class="badge">{run.state.replaceAll("_", " ")}</span>
                          <span class="muted">{run.games} games · {(run.charged / 60_000).toFixed(3)} unit-min</span>
                          <button type="button" class="ghost sm" onclick={() => readRuns()}>
                            Status
                          </button>
                          {#if run.state === "complete"}
                            <button type="button" class="buybtn sm" onclick={() => readRuns(run.run, 1)}>
                              Report
                            </button>
                          {/if}
                          {#if run.canCancel}
                            <button type="button" class="sellbtn sm" onclick={() => sendProving(cancel)}>
                              {twice.armed(cancel) ? "Confirm Cancel" : "Cancel"}
                            </button>
                          {/if}
                          {#if run.canForget}
                            <button type="button" class="ghost sm" onclick={() => sendProving(forget)}>
                              {twice.armed(forget) ? "Confirm Forget" : "Forget"}
                            </button>
                          {/if}
                        </div>
                      </div>
                    {/each}
                  </div>
                {/if}

                {#if proving?.report}
                  {@const pr = proving.report}
                  <div class="order-card" aria-label="proving run report">
                    <div class="order-card-head">
                      <strong>Run #{pr.run} Report</strong>
                      <span class="badge">Page {pr.page}/{pr.pages}</span>
                      {#if pr.page > 1}
                        <button type="button" class="ghost sm" onclick={() => readRuns(pr.run, pr.page - 1)}>
                          Prev Page
                        </button>
                      {/if}
                      {#if pr.page < pr.pages}
                        <button type="button" class="ghost sm" onclick={() => readRuns(pr.run, pr.page + 1)}>
                          Next Page
                        </button>
                      {/if}
                    </div>
                    {#each pr.lines as rline, rIdx (rIdx)}
                      <div class="muted">{rline}</div>
                    {/each}
                  </div>
                {/if}

                <div class="card-section-head" style="margin-top: 0.6rem;">
                  <h4>Stickney Teaching Library (@mind/doctrine)</h4>
                </div>
                <div class="act-row" aria-label="doctrine teaching presets">
                  <button type="button" class="ghost sm" onclick={() => runQuery(formatMindDoctrineCommand())}>
                    All Presets
                  </button>
                  {#each MIND_DOCTRINE_PRESETS as preset (preset)}
                    <button
                      type="button"
                      class="qchip"
                      onclick={() => runQuery(formatMindDoctrineCommand(preset))}
                    >
                      {preset}
                    </button>
                  {/each}
                </div>

              </section>
            {/if}

            {#if contactsDeskOpen}
              <section
                class="card-section bay-panel"
                aria-label="sensor contacts desk"
                {@attach () => app.portFeeds.showAll(CONTACT_LEDGER)}
              >
                <div class="card-section-head">
                  <h3>Sensor Contact Ledger &amp; Intel Propagation (+contacts · +order/report · +orders)</h3>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => app.portFeeds.refresh(CONTACTS_FEED, [WHOLE])}>
                      Scan Contacts
                    </button>
                    <button type="button" class="ghost sm" onclick={askEnvelopes}>Traffic Envelopes</button>
                    <button type="button" class="ghost sm" onclick={() => (contactsDeskOpen = false)}>Hide</button>
                  </div>
                </div>

                <div class="act-row" aria-label="sensor contact report controls">
                  <input
                    type="text"
                    class="mini-input"
                    placeholder="Contact hex prefix"
                    bind:value={contactInspectDraft}
                  />
                  <input
                    type="text"
                    class="mini-input"
                    placeholder="Report recipient (#id/name)"
                    bind:value={contactReportRecipientDraft}
                  />
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!formatContactInspectCommand(effectiveContactId)}
                    onclick={() => {
                      const c = formatContactInspectCommand(effectiveContactId);
                      if (c) runQuery(c);
                    }}
                  >
                    Inspect Contact
                  </button>
                  <button
                    type="button"
                    class="buybtn sm"
                    disabled={!formatOrderReportCommand(contactReportRecipientDraft, effectiveContactId)}
                    onclick={() =>
                      sendEnvelope(formatOrderReportCommand(contactReportRecipientDraft, effectiveContactId))}
                  >
                    Share Contact Report
                  </button>
                </div>

                <PortSection
                  view={contactLedger}
                  onRefresh={() => app.portFeeds.refresh(CONTACTS_FEED, [WHOLE])}
                >
                  {#snippet children(contacts)}
                    {@const cards = contactCards(contacts)}
                    {#if cards.length > 0}
                      <div class="order-cards" aria-label="sensor contact rows">
                        {#each cards as c, i (i)}
                          <div class="order-card">
                            <div class="order-card-head">
                              <strong>{c.id}</strong>
                              <span class="badge" data-tone={c.held ? "ok" : "warn"}>{c.state.toUpperCase()}</span>
                              <span class="muted">{c.detail}</span>
                              <button
                                type="button"
                                class="ghost sm"
                                disabled={!formatContactInspectCommand(c.id)}
                                onclick={() => {
                                  contactInspectDraft = c.id;
                                  const ask = formatContactInspectCommand(c.id);
                                  if (ask) runQuery(ask);
                                }}
                              >
                                Select
                              </button>
                              {#if formatOrderReportCommand(contactReportRecipientDraft, c.id)}
                                <button
                                  type="button"
                                  class="buybtn sm"
                                  onclick={() =>
                                    sendEnvelope(formatOrderReportCommand(contactReportRecipientDraft, c.id))}
                                >
                                  Report
                                </button>
                              {/if}
                            </div>
                          </div>
                        {/each}
                      </div>
                      {#if cutLine(contacts)}<p class="muted">{cutLine(contacts)}</p>{/if}
                    {:else}
                      <p class="muted">{emptyLine(contacts, "You hold no contacts.")}</p>
                    {/if}
                  {/snippet}
                </PortSection>

                <PortSection
                  view={app.portFeeds.view(NETWORK_FEED, "envelopes", EVERY_ENVELOPE)}
                  onRefresh={askEnvelopes}
                >
                  {#snippet children(envelopes, frame)}
                    {@const cards = envelopeCards(envelopes, frame)}
                    {#if cards.length > 0}
                      <div class="order-cards" aria-label="propagation traffic envelopes">
                        {#each cards as env, i (i)}
                          <div class="order-card">
                            <div class="order-card-head">
                              <strong>{env.title}</strong>
                              <span class="badge">{env.state}</span>
                              <span class="muted">{env.age} · from {env.from}{env.to ? ` to ${env.to}` : ""}</span>
                              {#if env.acknowledge?.offered}
                                <button
                                  type="button"
                                  class="buybtn sm"
                                  disabled={env.acknowledge.disabled}
                                  onclick={() => sendEnvelope(buildOrderAckCommand(env.id))}
                                >
                                  Acknowledge
                                </button>
                                {#if env.acknowledge.reason}<span class="muted">{env.acknowledge.reason}</span>{/if}
                              {/if}
                            </div>
                            <div class="muted">{env.words}</div>
                          </div>
                        {/each}
                      </div>
                      {#if cutLine(envelopes)}<p class="muted">{cutLine(envelopes)}</p>{/if}
                    {:else}
                      <p class="muted">{emptyLine(envelopes, "No traffic.")}</p>
                    {/if}
                  {/snippet}
                </PortSection>
              </section>
            {/if}

            {#if campaignOpsOpen || (parsedCampaignOps.hasData && !hiddenLines.has(app.tacsim.campaignForcesOpsLines))}
              <section class="card-section bay-panel" aria-label="declared operations desk">
                <div class="card-section-head">
                  <h3>Declared Operations (@op/declare · /terms · /activate · /join · /withdraw)</h3>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(formatOpListCommand())}>
                      List Operations
                    </button>
                    <button type="button" class="ghost sm" onclick={() => { campaignOpsOpen = false; hideLines(app.tacsim.campaignForcesOpsLines); }}>Hide</button>
                  </div>
                </div>

                {#if parsedCampaignOps.latestNotice}
                  <div class="bay-alert muted">{parsedCampaignOps.latestNotice}</div>
                {/if}

                <div class="act-row" aria-label="declare operation controls">
                  <input
                    type="text"
                    class="mini-input"
                    placeholder="Objective summary"
                    bind:value={opDeclareObjectiveDraft}
                  />
                  <button
                    type="button"
                    class="buybtn sm"
                    disabled={!formatOpDeclareCommand(opDeclareObjectiveDraft)}
                    onclick={() =>
                      sendNow(formatOpDeclareCommand(opDeclareObjectiveDraft))}
                  >
                    Declare Op
                  </button>
                  <input type="text" class="mini-input" placeholder="Op id (op1)" bind:value={opIdDraft} />
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!formatOpShowCommand(effectiveOpId, "full")}
                    onclick={() => {
                      const c = formatOpShowCommand(effectiveOpId, "full");
                      if (c) runQuery(c);
                    }}
                  >
                    Inspect Full
                  </button>
                  <button
                    type="button"
                    class="buybtn sm"
                    disabled={!formatOpActivateCommand(effectiveOpId)}
                    onclick={() =>
                      sendTwice(formatOpActivateCommand(effectiveOpId))}
                  >
                    {twice.armed(formatOpActivateCommand(effectiveOpId)) ? "Confirm Freeze & Bond" : "Activate Op"}
                  </button>
                  <button
                    type="button"
                    class="sellbtn sm"
                    disabled={!formatOpConcedeFailureCommand(effectiveOpId)}
                    onclick={() =>
                      sendTwice(formatOpConcedeFailureCommand(effectiveOpId))}
                  >
                    {twice.armed(formatOpConcedeFailureCommand(effectiveOpId)) ? "Confirm Concede" : "Concede Failure"}
                  </button>
                </div>

                <div class="act-row" aria-label="operation terms and roster controls">
                  <select class="mini-input" aria-label="operation term field" bind:value={opTermFieldDraft}>
                    {#each OPERATION_TERM_FIELDS as fld (fld)}
                      <option value={fld}>Term: {fld}</option>
                    {/each}
                  </select>
                  <input type="text" class="mini-input" placeholder="Term value" bind:value={opTermValueDraft} />
                  <button
                    type="button"
                    class="ghost sm"
                    disabled={!formatOpTermsCommand(effectiveOpId, opTermFieldDraft, opTermValueDraft)}
                    onclick={() => {
                      const c = formatOpTermsCommand(effectiveOpId, opTermFieldDraft, opTermValueDraft);
                      if (c) onCmd(c);
                    }}
                  >
                    Set Term
                  </button>
                  <input
                    type="text"
                    class="mini-input"
                    placeholder="Join #unit"
                    bind:value={opJoinTargetDraft}
                  />
                  <button
                    type="button"
                    class="buybtn sm"
                    disabled={!formatOpJoinCommand(effectiveOpId, opJoinTargetDraft)}
                    onclick={() => {
                      const c = formatOpJoinCommand(effectiveOpId, opJoinTargetDraft);
                      if (c) onCmd(c);
                    }}
                  >
                    Join Op
                  </button>
                  <input type="text" class="mini-input" placeholder="Withdraw #unit" bind:value={opWithdrawUnitDraft} />
                  <button
                    type="button"
                    class="sellbtn sm"
                    disabled={!formatOpWithdrawCommand(effectiveOpId, opWithdrawUnitDraft)}
                    onclick={() =>
                      sendTwice(formatOpWithdrawCommand(effectiveOpId, opWithdrawUnitDraft))}
                  >
                    {twice.armed(formatOpWithdrawCommand(effectiveOpId, opWithdrawUnitDraft))
                      ? "Confirm Withdraw"
                      : "Withdraw Unit"}
                  </button>
                </div>

                {#if parsedCampaignOps.operations.length > 0}
                  <div class="order-cards" aria-label="declared operations list">
                    {#each parsedCampaignOps.operations as op (`op-${op.id}`)}
                      <div class="order-card">
                        <div class="order-card-head">
                          <strong>{op.id}</strong>
                          {#if op.state}
                            <span class="badge">{op.state}</span>
                          {:else if op.noticeOnly}
                            <span class="badge">Defender Notice</span>
                          {/if}
                          <span class="muted">
                            window {op.windowOpen}–{op.windowClose} · notice {op.noticeAt}{#if op.declaredBy} · by{" "}
                              {op.declaredBy}{/if}
                          </span>
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => {
                              opIdDraft = op.id;
                              runQuery(op.showFullCommand);
                            }}
                          >
                            Full Plan
                          </button>
                          {#if op.activateCommand}
                            <button
                              type="button"
                              class="buybtn sm"
                              onclick={() =>
                                sendTwice(op.activateCommand)}
                            >
                              {twice.armed(op.activateCommand) ? "Confirm Activate" : "Activate"}
                            </button>
                          {/if}
                          {#if op.concedeCommand}
                            <button
                              type="button"
                              class="sellbtn sm"
                              onclick={() =>
                                sendTwice(op.concedeCommand)}
                            >
                              {twice.armed(op.concedeCommand) ? "Confirm Concede" : "Concede"}
                            </button>
                          {/if}
                        </div>
                        {#if op.objective}
                          <div><strong>Objective:</strong> {op.objective}</div>
                        {/if}
                        {#if op.participantsText || op.bondText || op.legalTargetsText}
                          <div class="muted">
                            {#if op.participantsText}Participants: {op.participantsText}{/if}
                            {#if op.stakesCount !== null}{" "}· Stakes: {op.stakesCount}{/if}
                            {#if op.bondText}{" "}· Bond: {op.bondText}{/if}
                            {#if op.legalTargetsText}{" "}· Targets: {op.legalTargetsText}{/if}
                          </div>
                        {/if}
                        {#if op.resolvingText}
                          <div class="muted">Resolving: {op.resolvingText}</div>
                        {/if}
                        {#if op.noticeOnly}
                          <div class="muted">
                            You are entitled to defend within that window. No further detail is disclosed.
                          </div>
                        {/if}
                      </div>
                    {/each}
                  </div>
                {:else if parsedCampaignOps.operationsEmpty}
                  <p class="muted">No declared operations visible.</p>
                {/if}
              </section>
            {/if}

            {#if profitAdvisorOpen}
              <section class="card-section bay-panel" aria-label="refining profit analyzer and corridor risk trade matrix">
                <div class="card-section-head">
                  <h3>Smelt vs Sell Raw &amp; Corridor Risk Advisor</h3>
                  <button type="button" class="ghost sm" onclick={() => (profitAdvisorOpen = false)}>Hide</button>
                </div>

                <div class="order-cards" aria-label="refining margin comparison">
                  {#each liveRefiningMargins as rm (`rm-${rm.recipeId}`)}
                    <div class="order-card">
                      <div class="order-card-head">
                        <strong>{rm.label}</strong>
                        <span
                          class="badge"
                          data-tone={rm.verdict === "sell_raw" ? "warn" : "neutral"}
                        >
                          {rm.verdict === "ask_fee"
                            ? "Quote Works Fee"
                            : rm.verdict === "sell_raw"
                              ? "Sell Raw"
                              : "No Quote"}
                        </span>
                        <span class="muted">
                          {rm.inputsSummary} → {rm.outputSummary} ({rm.workUnits} WU)
                          {#if rm.stowedBatches > 0} · <strong>{rm.stowedBatches} batch(es) stowed</strong>{/if}
                        </span>
                        <button type="button" class="ghost sm" onclick={() => runQuery(rm.quoteCommand)}>
                          Quote ×{rm.recommendedBatches}
                        </button>
                        <button
                          type="button"
                          class="buybtn sm"
                          onclick={() => sendTwice(rm.orderCommand)}
                        >
                          {twice.armed(rm.orderCommand)
                            ? `Confirm Order ×${rm.recommendedBatches}`
                            : `Order ×${rm.recommendedBatches}`}
                        </button>
                      </div>
                      <div class="muted">
                        {#if rm.smeltVsRawDeltaMinor !== null}
                          Smelt vs Raw: <strong>{rm.smeltVsRawDeltaMinor >= 0 ? "+" : ""}{formatMinorCreditsCompact(rm.smeltVsRawDeltaMinor)}/batch</strong>
                          {#if rm.valuePerWorkUnitMinor !== null} ({formatMinorCreditsCompact(rm.valuePerWorkUnitMinor)}/WU){/if} {BEFORE_WORKS_FEE}
                        {:else}
                          Awaiting live market bids for raw input / output spread.
                        {/if}
                        {#if rm.bestOutputPort} · Best buyer: {rm.bestOutputPort}{/if}
                        {#if rm.buyAndSmeltDeltaMinor !== null}
                          {" "}· Buy-Input Margin: {rm.buyAndSmeltDeltaMinor >= 0 ? "+" : ""}{formatMinorCreditsCompact(rm.buyAndSmeltDeltaMinor)} {BEFORE_WORKS_FEE}
                        {/if}
                      </div>
                    </div>
                  {/each}
                </div>

                {#if liveCorridorTradeOpps.length > 0}
                  <div class="card-section-head" style="margin-top: 0.6rem;">
                    <h4>Hazard-Adjusted Corridor Trade Opportunities</h4>
                  </div>
                  <div class="order-cards" aria-label="corridor trade risk matrix">
                    {#each liveCorridorTradeOpps as opp (`ctrade-${opp.goodId}-${opp.destPortId}`)}
                      <div class="order-card">
                        <div class="order-card-head">
                          <strong>{opp.itemLabel}</strong>
                          <span class="muted">→ {opp.destPortName}</span>
                          <span
                            class="badge"
                            data-tone={opp.riskTier === "high" ? "warn" : opp.riskTier === "moderate" ? "neutral" : "ok"}
                          >
                            {opp.riskTier.toUpperCase()} RISK · {opp.hazardHint}
                          </span>
                          <span class="muted">
                            ×{opp.recommendedQty} · <strong>+{formatMinorCreditsCompact(opp.tripProfitMinor)}</strong> ({opp.roiPct}% ROI)
                          </span>
                          {#if opp.inspectCorridorCommand}
                            <button
                              type="button"
                              class="ghost sm"
                              onclick={() => runQuery(opp.inspectCorridorCommand!)}
                            >
                              Corridor Rules
                            </button>
                          {/if}
                          {#if opp.plotRouteCommand}
                            <button
                              type="button"
                              class="buybtn sm"
                              onclick={() => onCmd(opp.plotRouteCommand!)}
                            >
                              Plot Route
                            </button>
                          {/if}
                        </div>
                      </div>
                    {/each}
                  </div>
                {:else}
                  <p class="muted" style="margin-top: 0.4rem;">
                    No profitable remote port spreads detected from current market bulletins.
                  </p>
                {/if}

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Multi-Stage Ore Haul Refining Pipeline &amp; Hold Compression</h4>
                </div>
                <div class="order-cards" aria-label="multi-stage ore haul pipeline planner">
                  {#each liveOreHaulPipelines as pipe (`orepipe-${pipe.id}`)}
                    <div class="order-card">
                      <div class="order-card-head">
                        <strong>{pipe.label}</strong>
                        <span
                          class="badge"
                          data-tone={pipe.bestStage === "raw" ? "warn" : "neutral"}
                        >
                          {pipe.bestStageLabel}
                        </span>
                        <span class="muted">
                          {#if pipe.isPreview}
                            Preview {pipe.evaluatedQty} t {pipe.sourceGood} (0 batches stowed)
                          {:else}
                            <strong>{pipe.stowedQty} t stowed</strong> ({pipe.stage1Batches} Stage-1 batch(es))
                          {/if}
                        </span>
                        <button type="button" class="ghost sm" onclick={() => runQuery(pipe.stage1QuoteCommand)}>
                          Quote Stage 1 ×{pipe.stage1Batches}
                        </button>
                        <button
                          type="button"
                          class="buybtn sm"
                          onclick={() => sendTwice(pipe.stage1OrderCommand)}
                        >
                          {twice.armed(pipe.stage1OrderCommand)
                            ? `Confirm Stage 1 ×${pipe.stage1Batches}`
                            : `Order Stage 1 ×${pipe.stage1Batches}`}
                        </button>
                        {#if pipe.stage2QuoteCommand && pipe.stage2Batches > 0}
                          <button type="button" class="ghost sm" onclick={() => runQuery(pipe.stage2QuoteCommand!)}>
                            Quote Stage 2 ×{pipe.stage2Batches}
                          </button>
                        {/if}
                      </div>
                      <div class="muted">
                        Stage 1 ({pipe.stage1OutputQty} t {pipe.stage1OutputGood}, {pipe.stage1WorkUnits} WU):
                        <strong>{pipe.stage1MassSavedTonnes >= 0 ? `-${pipe.stage1MassSavedTonnes} t mass` : `+${Math.abs(pipe.stage1MassSavedTonnes)} t mass`}</strong>,
                        {pipe.stage1VolumeSavedLiters >= 0
                          ? `-${pipe.stage1VolumeSavedLiters.toLocaleString("en-US")} L volume`
                          : `+${Math.abs(pipe.stage1VolumeSavedLiters).toLocaleString("en-US")} L volume`}
                        {#if pipe.stage1DeltaVsRawMinor !== null}
                          {" "}· vs Raw: <strong>{pipe.stage1DeltaVsRawMinor >= 0 ? "+" : ""}{formatMinorCreditsCompact(pipe.stage1DeltaVsRawMinor)}</strong> {BEFORE_WORKS_FEE}
                        {/if}
                        {#if pipe.stage2RecipeId && pipe.stage2Batches > 0}
                          {" "}· Stage 2 ({pipe.stage2OutputQty} t {pipe.stage2OutputGood}, {pipe.stage2TotalWorkUnits} WU total{#if pipe.stage2AuxInputNote} {pipe.stage2AuxInputNote}{/if}):
                          <strong>{pipe.stage2MassSavedTonnes >= 0 ? `-${pipe.stage2MassSavedTonnes} t` : `+${Math.abs(pipe.stage2MassSavedTonnes)} t`}</strong> /
                          {pipe.stage2VolumeSavedLiters >= 0
                            ? `-${pipe.stage2VolumeSavedLiters.toLocaleString("en-US")} L`
                            : `+${Math.abs(pipe.stage2VolumeSavedLiters).toLocaleString("en-US")} L`}
                          {#if pipe.stage2DeltaVsRawMinor !== null}
                            {" "}· vs Raw: <strong>{pipe.stage2DeltaVsRawMinor >= 0 ? "+" : ""}{formatMinorCreditsCompact(pipe.stage2DeltaVsRawMinor)}</strong> {BEFORE_WORKS_FEE}
                          {/if}
                        {/if}
                      </div>
                    </div>
                  {/each}
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Shipyard Hull &amp; Refit Part BOM Procurement Calculator</h4>
                </div>
                <div class="act-row" aria-label="bom procurement selector">
                  <select class="mini-input" aria-label="Procurement recipe" bind:value={bomRecipeIdDraft}>
                    <optgroup label="Shipyard Hulls">
                      {#each YARD_RECIPES as yr (`bom-y-${yr.id}`)}
                        <option value={yr.id}>{yr.label}{yr.heavyYardOnly ? " (Heavy Yard)" : ""}</option>
                      {/each}
                    </optgroup>
                    <optgroup label="Works Parts, Modules & Munitions">
                      {#each WORKS_RECIPES as wr (`bom-w-${wr.id}`)}
                        <option value={wr.id}>{wr.label} ({wr.category})</option>
                      {/each}
                    </optgroup>
                  </select>
                  {#if liveBomProcurementPlan && !liveBomProcurementPlan.isYard}
                    <input
                      type="number"
                      min="1"
                      max="99"
                      class="mini-input"
                      style="max-width: 5rem;"
                      aria-label="Procurement batches"
                      bind:value={bomBatchesDraft}
                    />
                  {/if}
                  {#each liveTopProcurementPlans as topP (`top-bom-${topP.recipeId}`)}
                    <button
                      type="button"
                      class="ghost sm"
                      onclick={() => {
                        bomRecipeIdDraft = topP.recipeId;
                        bomBatchesDraft = "1";
                      }}
                    >
                      {topP.label} ({topP.readinessPct}%{topP.isYard ? " of bulk" : ""})
                    </button>
                  {/each}
                </div>

                {#if liveBomProcurementPlan}
                  <div class="order-card" style="margin-top: 0.35rem;" aria-label="active bom procurement plan">
                    <div class="order-card-head">
                      <strong>{liveBomProcurementPlan.label}</strong>
                      <span
                        class="badge"
                        data-tone={liveBomProcurementPlan.allStowed && !liveBomProcurementPlan.isYard ? "ok" : liveBomProcurementPlan.allLocallyBuyable && liveBomProcurementPlan.affordable ? "neutral" : "warn"}
                      >
                        {liveBomProcurementPlan.readinessPct}% {liveBomProcurementPlan.isYard ? "of Bulk Materials" : ""} Stowed
                      </span>
                      <span class="muted">
                        {liveBomProcurementPlan.totalWorkUnits} WU · {liveBomProcurementPlan.outputSummary}
                        {#if liveBomProcurementPlan.allStowed}
                          {" "}· {liveBomProcurementPlan.isYard ? "Bulk materials" : "All materials"} stowed
                        {:else if liveBomProcurementPlan.estimatedShortfallCostMinor !== null}
                          {" "}· Shortfall buy est: <strong>{formatMinorCreditsCompact(liveBomProcurementPlan.estimatedShortfallCostMinor)}</strong>
                          {#if !liveBomProcurementPlan.affordable}
                            {" "}(short {formatMinorCreditsCompact(liveBomProcurementPlan.creditShortfallMinor)})
                          {/if}
                          {#if liveBomProcurementPlan.soldHere}
                            {" "}· {liveBomProcurementPlan.soldHere}
                          {/if}
                        {:else}
                          {" "}· Missing local ask quotes
                        {/if}
                        {" "}({liveBomProcurementPlan.leavesOut})
                      </span>
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveBomProcurementPlan.quoteRecipeCommand)}>
                        Quote Build
                      </button>
                      <button
                        type="button"
                        class="buybtn sm"
                        onclick={() => sendTwice(liveBomProcurementPlan.orderRecipeCommand)}
                      >
                        {twice.armed(liveBomProcurementPlan.orderRecipeCommand)
                          ? "Confirm Build Order"
                          : "Order Build"}
                      </button>
                    </div>
                    <div class="order-cards" style="margin-top: 0.35rem;">
                      {#each liveBomProcurementPlan.ingredients as ing (`bom-ing-${liveBomProcurementPlan.recipeId}-${ing.goodId}`)}
                        <div class="act-row muted">
                          <strong>{ing.goodId}</strong>:
                          <span>{ing.stowedQty}/{ing.requiredQty} stowed</span>
                          {#if ing.shortfallQty > 0}
                            <span>
                              · Need <strong>{ing.shortfallQty}</strong>
                              {#if ing.estimatedBuyCostMinor !== null}
                                ({formatMinorCreditsCompact(ing.estimatedBuyCostMinor)}, {ing.localAvailableQty} avail locally)
                              {:else}
                                (no local asks)
                              {/if}
                            </span>
                            {#if ing.marketQuoteCommand}
                              <button
                                type="button"
                                class="ghost sm"
                                onclick={() => runQuery(ing.marketQuoteCommand!)}
                              >
                                Quote Buy ×{ing.quoteShortfallQty}
                              </button>
                            {/if}
                          {:else}
                            <span>· Covered</span>
                          {/if}
                        </div>
                      {/each}
                    </div>
                  </div>
                {/if}

                {#if featureSwitches.tradeLoops}
                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Round-Trip Cargo Circuits (Volume &amp; Charter Share)</h4>
                </div>
                {#if liveRoundTripCircuits.length > 0}
                  <p class="muted">{PASSAGE_NOT_KNOWN}</p>
                  <div class="order-cards" aria-label="round-trip net profit circuits">
                    {#each liveRoundTripCircuits as cir (`rtcir-${cir.id}`)}
                      <div class="order-card">
                        <div class="order-card-head">
                          <strong>{cir.originPortName} ⇄ {cir.destPortName}</strong>
                          <span class="badge" data-tone="neutral">
                            Cargo +{formatMinorCreditsCompact(cir.grossLoopProfitMinor)} before the passage
                          </span>
                          {#if cir.coopShareDeductionMinor > 0}
                            <span class="muted">
                              Co-op {cir.coopSharePermille}‰ (-{formatMinorCreditsCompact(cir.coopShareDeductionMinor)})
                            </span>
                          {/if}
                          {#if cir.outbound.marketQuoteCommand}
                            <button type="button" class="ghost sm" onclick={() => runQuery(cir.outbound.marketQuoteCommand!)}>
                              Quote Out ×{cir.outbound.recommendedQty}
                            </button>
                          {/if}
                          {#if cir.inspectCorridorCommand}
                            <button type="button" class="ghost sm" onclick={() => runQuery(cir.inspectCorridorCommand!)}>
                              Rules
                            </button>
                          {/if}
                          {#if cir.plotRouteCommand}
                            <button type="button" class="buybtn sm" onclick={() => onCmd(cir.plotRouteCommand!)}>
                              Plot Circuit
                            </button>
                          {/if}
                        </div>
                        <div class="muted">
                          Outbound: <strong>{cir.outbound.recommendedQty}t {cir.outbound.itemLabel}</strong> ({cir.outbound.limitReason}-limited, +{formatMinorCreditsCompact(cir.outbound.legGrossProfitMinor)})
                          {#if cir.backhaul}
                            {" "}· Backhaul: <strong>{cir.backhaul.recommendedQty}t {cir.backhaul.itemLabel}</strong> ({cir.backhaul.limitReason}-limited, +{formatMinorCreditsCompact(cir.backhaul.legGrossProfitMinor)})
                          {:else}
                            {" "}· Backhaul: Empty return
                          {/if}
                        </div>
                      </div>
                    {/each}
                  </div>
                {:else}
                  <p class="muted" style="margin-top: 0.35rem;">
                    No profitable round-trip circuits computed from current port asks and published bulletins.
                  </p>
                {/if}
                {/if}

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Co-op Charter Buyout Progress Forecaster</h4>
                  <button type="button" class="ghost sm" onclick={() => runQuery(liveCoopBuyoutForecast.statementCommand)}>
                    Refresh Charter
                  </button>
                </div>
                <div class="order-card" aria-label="coop charter buyout forecaster">
                  <div class="order-card-head">
                    {#if liveCoopBuyoutForecast.hasCharter}
                      <strong>
                        {liveCoopBuyoutForecast.hullName || "Charter Hull"}{liveCoopBuyoutForecast.mark ? ` (${liveCoopBuyoutForecast.mark})` : ""}
                      </strong>
                      <span
                        class="badge"
                        data-tone={liveCoopBuyoutForecast.readyForBuyout || liveCoopBuyoutForecast.charterStatus === "bought_out" ? "ok" : "neutral"}
                      >
                        {liveCoopBuyoutForecast.progressPct}% Paid · {liveCoopBuyoutForecast.charterStatusLabel}
                      </span>
                      <span class="muted">
                        Cash {formatMinorCreditsCompact(liveCoopBuyoutForecast.availableCashMinor)} / Buyout {formatMinorCreditsCompact(liveCoopBuyoutForecast.buyoutMinor)}
                        {#if liveCoopBuyoutForecast.remainingShortfallMinor > 0}
                          {" "}· Shortfall <strong>{formatMinorCreditsCompact(liveCoopBuyoutForecast.remainingShortfallMinor)}</strong>
                        {/if}
                      </span>
                      {#if liveCoopBuyoutForecast.buyoutCommand}
                        <button
                          type="button"
                          class="buybtn sm"
                          onclick={() => sendTwice(liveCoopBuyoutForecast.buyoutCommand, `pays ${formatMinorCredits(liveCoopBuyoutForecast.buyoutMinor)} and takes the hull's title`)}
                        >
                          {twice.armed(liveCoopBuyoutForecast.buyoutCommand, `pays ${formatMinorCredits(liveCoopBuyoutForecast.buyoutMinor)} and takes the hull's title`) ? "Confirm Buyout" : "Buy Out Charter"}
                        </button>
                      {/if}
                    {:else}
                      <strong>No Active Co-op Charter Loaded</strong>
                      <span class="muted">Click Refresh Charter (+coop/statement) to read what the buyout still needs.</span>
                    {/if}
                  </div>
                  {#if liveCoopBuyoutForecast.readyForBuyout}
                    <div class="muted">Ready to sign buyout at the Registry &amp; Co-op desk!</div>
                  {/if}
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Refit Hardware Sourcing Matrix (Stowed vs Buy Local vs Craft at Works)</h4>
                </div>
                {#if bayPartsUnnamed.length > 0}
                  <p class="muted" style="margin: 0.25rem 0;">
                    The hull in the bay also needs a part for: {bayPartsUnnamed.join(", ")}. The report does not say which one fits.
                  </p>
                {/if}
                <div class="order-cards" aria-label="refit hardware sourcing matrix">
                  {#each liveBayRefitParts as rp (`refitpart-${rp.partId}`)}
                    <div class="order-card">
                      <div class="order-card-head">
                        <strong>{rp.label}</strong>
                        <span
                          class="badge"
                          data-tone={rp.verdict === "stowed" ? "ok" : rp.neededByCurrentBay ? "warn" : "neutral"}
                        >
                          {rp.verdictLabel}
                        </span>
                        {#if rp.neededByCurrentBay}
                          <span class="badge" data-tone="warn">Needed in Bay</span>
                        {/if}
                        <span class="muted">
                          {rp.massKg.toLocaleString("en-US")} kg · Stowed {rp.stowedQty}
                          {#if rp.localAskUnitMinor !== null}
                            {" "}· Local {formatMinorCreditsCompact(rp.localAskUnitMinor)} ({rp.localAskQty} avail)
                          {/if}
                          {" "}· Works {rp.worksBomReadinessPct}% BOM ({rp.worksWorkUnits} WU{#if rp.worksEstimatedCostMinor !== null}, {formatMinorCreditsCompact(rp.worksEstimatedCostMinor)} buy-in {BEFORE_WORKS_FEE}{/if})
                        </span>
                        {#if rp.fitCommand}
                          <button type="button" class="buybtn sm" onclick={() => onCmd(rp.fitCommand!)}>
                            Fit to {rp.matchingBaySlot}
                          </button>
                        {/if}
                        {#if rp.marketQuoteCommand}
                          <button type="button" class="ghost sm" onclick={() => runQuery(rp.marketQuoteCommand!)}>
                            Quote Buy
                          </button>
                        {/if}
                        <button type="button" class="ghost sm" onclick={() => runQuery(rp.worksQuoteCommand)}>
                          Quote Craft
                        </button>
                      </div>
                    </div>
                  {/each}
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Mining Haul &amp; Deposit Yield Advisor</h4>
                  <button type="button" class="ghost sm" onclick={() => runQuery(liveMiningYieldAdvisor.refreshClaimsCommand)}>
                    Refresh Claims
                  </button>
                </div>
                {#if liveMiningYieldAdvisor.claimsUrgency.totalClaims > 0}
                  <div class="bay-alert muted" aria-label="mining claims urgency summary">
                    <strong>Active Claims ({liveMiningYieldAdvisor.claimsUrgency.totalClaims}):</strong>
                    {" "}{liveMiningYieldAdvisor.claimsUrgency.workFloorRemainingTonnes}t work floor remaining
                    {#if liveMiningYieldAdvisor.claimsUrgency.renewalReadyCount > 0}
                      {" "}· <strong>{liveMiningYieldAdvisor.claimsUrgency.renewalReadyCount} ready to renew</strong>
                    {/if}
                    {#if liveMiningYieldAdvisor.claimsUrgency.topClaimPlotCommand}
                      <button
                        type="button"
                        class="ghost sm"
                        style="margin-left: 0.4rem;"
                        onclick={() => runQuery(liveMiningYieldAdvisor.claimsUrgency.topClaimPlotCommand!)}
                      >
                        Plot {liveMiningYieldAdvisor.claimsUrgency.topClaimSite}
                      </button>
                    {/if}
                    {#if liveMiningYieldAdvisor.claimsUrgency.topClaimRenewCommand}
                      <button
                        type="button"
                        class="buybtn sm"
                        style="margin-left: 0.3rem;"
                        onclick={() => onCmd(liveMiningYieldAdvisor.claimsUrgency.topClaimRenewCommand!)}
                      >
                        Renew {liveMiningYieldAdvisor.claimsUrgency.topClaimBlock}
                      </button>
                    {/if}
                  </div>
                {/if}
                <div class="order-cards" aria-label="mining ore full-hold valuation">
                  {#each liveMiningYieldAdvisor.ores as ore (`mineore-${ore.oreGood}`)}
                    <div class="order-card">
                      <div class="order-card-head">
                        <strong>{ore.label}</strong>
                        <span class="badge" data-tone="neutral">
                          Raw {formatMinorCreditsCompact(ore.fullHoldRawValueMinor)}/hold
                        </span>
                        <span class="muted">
                          {formatMinorCreditsCompact(ore.liveBidUnitMinor)}/t ({ore.bestBuyerPort}) · Max {ore.maxFullHoldTonnes}t ({ore.volumeLPerTonne} L/t)
                          {#if ore.fullHoldRefinedValueMinor !== null}
                            {" "}· Refined {formatMinorCreditsCompact(ore.fullHoldRefinedValueMinor)}/hold {BEFORE_WORKS_FEE}
                          {/if}
                          {#if ore.stowedTonnes > 0}
                            {" "}· <strong>{ore.stowedTonnes}t stowed ({formatMinorCreditsCompact(ore.stowedRawValueMinor)})</strong>
                          {/if}
                        </span>
                        {#if ore.worksQuoteCommand}
                          <button type="button" class="ghost sm" onclick={() => runQuery(ore.worksQuoteCommand!)}>
                            Quote Smelt
                          </button>
                        {/if}
                      </div>
                    </div>
                  {/each}
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Ordnance &amp; Munitions Restock Planner</h4>
                  {#if liveMunitionsRestock.bayRearmCommand}
                    <button type="button" class="buybtn sm" onclick={() => onCmd(liveMunitionsRestock.bayRearmCommand!)}>
                      Order Bay Rearm
                    </button>
                  {/if}
                </div>
                <div class="order-cards" aria-label="munitions restock planner">
                  {#each liveMunitionsRestock.rows as mun (`munrestock-${mun.goodId}`)}
                    <div class="order-card">
                      <div class="order-card-head">
                        <strong>{mun.label}</strong>
                        <span
                          class="badge"
                          data-tone={mun.verdict === "stowed" ? "ok" : mun.shortfallUnits > 0 ? "warn" : "neutral"}
                        >
                          {mun.verdictLabel}
                        </span>
                        {#if mun.unitsNeededForBay > 0}
                          <span class="badge" data-tone={mun.shortfallUnits > 0 ? "warn" : "ok"}>
                            Bay Needs {mun.unitsNeededForBay} {mun.ledgerUnit}(s) ({mun.missingRoundsInBay} rds)
                          </span>
                        {/if}
                        <span class="muted">
                          Stowed {mun.stowedUnits}
                          {#if mun.localAskUnitMinor !== null}
                            {" "}· Ask {formatMinorCreditsCompact(mun.localAskUnitMinor)}/{mun.ledgerUnit} ({mun.localAskQty} avail)
                          {/if}
                          {" "}· Works {mun.worksOutputUnitsTotal} {mun.ledgerUnit}(s) ({mun.worksWorkUnits} WU, {mun.worksBomReadinessPct}% BOM)
                        </span>
                        {#if mun.marketQuoteCommand}
                          <button type="button" class="ghost sm" onclick={() => runQuery(mun.marketQuoteCommand!)}>
                            Quote Buy
                          </button>
                        {/if}
                        <button type="button" class="ghost sm" onclick={() => runQuery(mun.worksQuoteCommand)}>
                          Quote Craft ×{mun.worksBatchesNeeded}
                        </button>
                      </div>
                    </div>
                  {/each}
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Stowed Cargo Liquidation &amp; Cross-Port Arbitrage</h4>
                  {#if liveCargoLiquidation.rows.length > 0}
                    <span class="muted">
                      Local {formatMinorCreditsCompact(liveCargoLiquidation.totalLocalValueMinor)} · Best {formatMinorCreditsCompact(liveCargoLiquidation.totalBestStrategyValueMinor)}
                      {#if liveCargoLiquidation.totalUnrealizedUpliftMinor > 0}
                        {" "}(<strong>+{formatMinorCreditsCompact(liveCargoLiquidation.totalUnrealizedUpliftMinor)} uplift</strong>)
                      {/if}
                    </span>
                  {/if}
                </div>
                {#if liveCargoLiquidation.rows.length > 0}
                  <div class="order-cards" aria-label="cargo portfolio liquidation advisor">
                    {#each liveCargoLiquidation.rows as cr (`cargoliq-${cr.goodId}`)}
                      <div class="order-card">
                        <div class="order-card-head">
                          <strong>{cr.label}</strong>
                          <span
                            class="badge"
                            data-tone={cr.bestAction === "haul_remote" ? "ok" : cr.bestAction === "sell_local" ? "neutral" : "warn"}
                          >
                            {cr.bestActionLabel} · {formatMinorCreditsCompact(cr.bestValueMinor)}
                          </span>
                          <span class="muted">
                            {cr.totalQty}t ({cr.holdQty} hold{#if cr.lockerQty > 0}, {cr.lockerQty} locker{/if})
                            {#if cr.localValueMinor > 0}
                              {" "}· Local {formatMinorCreditsCompact(cr.localValueMinor)}{#if cr.localUnsoldQty > 0}{" "}({cr.localUnsoldQty} unsold){/if}
                            {/if}
                            {#if cr.remoteBestPortName && cr.remoteValueMinor !== null}
                              {" "}· {cr.remoteBestPortName} {formatMinorCreditsCompact(cr.remoteValueMinor)}{#if cr.remoteUnsoldQty > 0}{" "}({cr.remoteUnsoldQty} unsold){/if}
                            {/if}
                            {#if cr.refinedValueMinor !== null}
                              {" "}· Refined {formatMinorCreditsCompact(cr.refinedValueMinor)} {BEFORE_WORKS_FEE}
                            {/if}
                          </span>
                          {#if cr.sellLocalCommand}
                            <button
                              type="button"
                              class={twice.armed(cr.sellLocalCommand) ? "sellbtn sm" : "ghost sm"}
                              onclick={() => sendTwice(cr.sellLocalCommand)}
                            >
                              {twice.armed(cr.sellLocalCommand) ? `Confirm Sell ×${cr.localSellQty}` : `Sell Local ×${cr.localSellQty}`}
                            </button>
                          {/if}
                          {#if cr.sellLockerCommand}
                            <button
                              type="button"
                              class={twice.armed(cr.sellLockerCommand) ? "sellbtn sm" : "ghost sm"}
                              onclick={() => sendTwice(cr.sellLockerCommand)}
                            >
                              {twice.armed(cr.sellLockerCommand) ? `Confirm Sell Locker ×${cr.lockerSellQty}` : `Sell Locker ×${cr.lockerSellQty}`}
                            </button>
                          {/if}
                          {#if cr.loadLockerCommand}
                            <button
                              type="button"
                              class="ghost sm"
                              title={HOUSE_NEEDS_HOLD_HINT}
                              onclick={() => {
                                onCmd(cr.loadLockerCommand!);
                                app.tacsim.requestPortTrade();
                              }}
                            >
                              Load ×{cr.loadLockerQty} to Sell
                            </button>
                          {/if}
                          {#if cr.refineQuoteCommand}
                            <button type="button" class="ghost sm" onclick={() => runQuery(cr.refineQuoteCommand!)}>
                              Quote Smelt ×{cr.refineBatches}
                            </button>
                          {/if}
                          {#if cr.plotHaulCommand}
                            <button type="button" class="buybtn sm" onclick={() => onCmd(cr.plotHaulCommand!)}>
                              Plot {cr.remoteBestPortName}
                            </button>
                          {/if}
                        </div>
                      </div>
                    {/each}
                  </div>
                {:else}
                  <p class="muted" style="margin-top: 0.35rem;">
                    No trade cargo currently stowed in your Hold or Open Locker.
                  </p>
                {/if}

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Port Locker Rent &amp; Break-Even Advisor</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={showLocker}>
                      Check Locker
                    </button>
                    {#if liveLockerEconomics.openLockerCommand}
                      <button type="button" class="buybtn sm" onclick={openLocker}>
                        Open Locker
                      </button>
                    {/if}
                    {#if liveLockerEconomics.arrearsMinor > 0}
                      <button type="button" class="ghost sm" onclick={() => openTrade("history")}>
                        Check Debts
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="port locker economics advisor">
                  <div class="order-card-head">
                    <strong>Port Locker</strong>
                    <span
                      class="badge"
                      data-tone={liveLockerEconomics.status === "arrears" || liveLockerEconomics.status === "high_drag" ? "warn" : liveLockerEconomics.status === "healthy" ? "ok" : "neutral"}
                    >
                      {liveLockerEconomics.statusLabel}
                    </span>
                    <span class="muted">
                      {#if liveLockerEconomics.isOpen}
                        {liveLockerEconomics.utilizationPct}% ({liveLockerEconomics.bindingConstraint}) · Rent {formatMinorCreditsCompact(liveLockerEconomics.dailyRentMinor)}/day
                        {#if liveLockerEconomics.arrearsMinor > 0}
                          {" "}· Arrears <strong>{formatMinorCreditsCompact(liveLockerEconomics.arrearsMinor)}</strong>
                        {/if}
                        {#if liveLockerEconomics.totalLockerValueMinor > 0}
                          {" "}· Value {formatMinorCreditsCompact(liveLockerEconomics.totalLockerValueMinor)}
                        {/if}
                        {#if liveLockerEconomics.breakEvenHoldDays !== null}
                          {" "}· Break-even {liveLockerEconomics.breakEvenHoldDays}d
                        {/if}
                      {:else if !lockerUnread}
                        Not open at this venue
                      {/if}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.2rem 0 0;">{liveLockerEconomics.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Active Works &amp; Yard Queue Aggregator</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveIndustryQueueTracker.refreshWorksCommand)}>
                      Refresh Works
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveIndustryQueueTracker.refreshYardCommand)}>
                      Refresh Yard
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="active industry queue aggregator">
                  <div class="order-card-head">
                    <strong>Active Queue ({liveIndustryQueueTracker.activeOrderCount})</strong>
                    <span class="muted">
                      Ready {liveIndustryQueueTracker.readyCount} · Needs Bill {liveIndustryQueueTracker.needsBillCount} · Running {liveIndustryQueueTracker.runningCount} · Queued {liveIndustryQueueTracker.queuedCount}
                      {#if liveIndustryQueueTracker.consolidatedShortfalls.length > 0 && liveIndustryQueueTracker.totalEstimatedShortfallCostMinor !== null}
                        {" "}· Queue Shortfall Buy Est. <strong>{formatMinorCreditsCompact(liveIndustryQueueTracker.totalEstimatedShortfallCostMinor)}</strong>
                        {#if !liveIndustryQueueTracker.affordable}
                          {" "}(short {formatMinorCreditsCompact(liveIndustryQueueTracker.creditShortfallMinor)})
                        {/if}
                      {/if}
                    </span>
                    {#if liveIndustryQueueTracker.priorityActionCommand && liveIndustryQueueTracker.priorityActionLabel}
                      <button
                        type="button"
                        class="buybtn sm"
                        onclick={() =>
                          sendPriority(liveIndustryQueueTracker.priorityActionCommand, liveIndustryQueueTracker.priorityRequiresConfirm)}
                      >
                        {liveIndustryQueueTracker.priorityRequiresConfirm && twice.armed(liveIndustryQueueTracker.priorityActionCommand)
                          ? `Confirm ${liveIndustryQueueTracker.priorityActionLabel}`
                          : liveIndustryQueueTracker.priorityActionLabel}
                      </button>
                    {/if}
                  </div>
                  {#if liveIndustryQueueTracker.consolidatedShortfalls.length > 0}
                    <div class="order-cards" style="margin-top: 0.35rem;">
                      {#each liveIndustryQueueTracker.consolidatedShortfalls as qsf (`qsf-${qsf.goodId}`)}
                        <div class="act-row muted">
                          <strong>{qsf.goodId}</strong>: {qsf.stowedQty}/{qsf.totalNeededQty} stowed
                          {#if qsf.netShortfallQty > 0}
                            <span>
                              · Net Need <strong>{qsf.netShortfallQty}</strong>
                              {#if qsf.estimatedBuyCostMinor !== null}
                                ({formatMinorCreditsCompact(qsf.estimatedBuyCostMinor)}, {qsf.localAvailableQty} avail)
                              {/if}
                            </span>
                            {#if qsf.marketQuoteCommand}
                              <button type="button" class="ghost sm" onclick={() => runQuery(qsf.marketQuoteCommand!)}>
                                Quote Buy ×{qsf.quoteQty}
                              </button>
                            {/if}
                          {:else}
                            <span>· Covered in Hold/Locker</span>
                          {/if}
                        </div>
                      {/each}
                    </div>
                  {/if}
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Local Market-Making Spread Advisor</h4>
                </div>
                {#if liveMarketMakerSpreads.length > 0}
                  <div class="order-cards" aria-label="local market making spread advisor">
                    {#each liveMarketMakerSpreads as mm (`mmspread-${mm.goodId}`)}
                      <div class="order-card">
                        <div class="order-card-head">
                          <strong>{mm.label}</strong>
                          <span
                            class="badge"
                            data-tone={mm.tier === "wide" ? "ok" : mm.tier === "moderate" ? "neutral" : "warn"}
                          >
                            {mm.tierLabel} · +{mm.netFlipRoiPct}% Flip ROI
                          </span>
                          <span class="muted">
                            Book {formatMinorCreditsCompact(mm.bestLocalBidMinor)} / {formatMinorCreditsCompact(mm.lowestLocalAskMinor)} ·
                            Inside Quote: Bid <strong>{mm.suggestedBidCrText}cr</strong> / Ask <strong>{mm.suggestedAskCrText}cr</strong> (+{formatMinorCreditsCompact(mm.netFlipMarginMinor)}/u)
                            {#if mm.stowedQty > 0}
                              {" "}· {mm.stowedQty} stowed
                            {/if}
                          </span>
                          <button type="button" class="ghost sm" onclick={() => showDepth(mm.goodId)}>
                            Depth
                          </button>
                          <button type="button" class="ghost sm" onclick={() => showHistory(mm.goodId)}>
                            History
                          </button>
                        </div>
                      </div>
                    {/each}
                  </div>
                {:else}
                  <p class="muted" style="margin-top: 0.35rem;">
                    No two-sided local bid/ask spreads currently open at this port.
                  </p>
                {/if}

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Voyage Pre-Flight Fuel, Stores &amp; Hull Readiness</h4>
                  <div class="act-row">
                    <select class="mini-input" aria-label="Preflight destination" bind:value={preflightDestDraft}>
                      <option value="stickney">Stickney Yards</option>
                      <option value="ceres">Ceres Freeport</option>
                      <option value="luna">Luna Aitken</option>
                      <option value="deimos">Deimos Voltaire</option>
                      <option value="titan">Titan Ligeia</option>
                      <option value="rheasilvia">Vesta Rheasilvia</option>
                      <option value="commons">Freeport Commons</option>
                      <option value="occator">Occator Rim</option>
                    </select>
                  </div>
                </div>
                <div class="order-card" aria-label="voyage preflight supply checklist">
                  <div class="order-card-head">
                    <strong>{liveVoyagePreflight.destPortName}</strong>
                    <span class="badge" data-tone="warn">
                      {liveVoyagePreflight.statusLabel}
                    </span>
                    <span class="muted">
                      Fuel aboard {liveVoyagePreflight.havePropellantTonnes}/{liveVoyagePreflight.maxPropellantTonnes}t ·
                      Stores aboard {liveVoyagePreflight.haveProvisionsDays}/{liveVoyagePreflight.maxProvisionsDays}d
                    </span>
                    {#if liveVoyagePreflight.inspectBayCommand}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveVoyagePreflight.inspectBayCommand!)}>
                        Inspect Bay
                      </button>
                    {/if}
                    {#if liveVoyagePreflight.rearmBayCommand}
                      <button type="button" class="ghost sm" onclick={() => onCmd(liveVoyagePreflight.rearmBayCommand!)}>
                        Rearm
                      </button>
                    {/if}
                    {#if liveVoyagePreflight.plotRouteCommand}
                      <button type="button" class="buybtn sm" onclick={() => onCmd(liveVoyagePreflight.plotRouteCommand!)}>
                        Plot Departure
                      </button>
                    {/if}
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveVoyagePreflight.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Debt &amp; Credit Solvency Paydown Planner</h4>
                  <button type="button" class="ghost sm" onclick={() => askFinance("obligations")}>
                    Refresh Debts
                  </button>
                </div>
                <div class="order-card" aria-label="debt solvency paydown planner">
                  <div class="order-card-head">
                    <strong>Obligations ({liveDebtSolvency.debtCount} note(s))</strong>
                    <span
                      class="badge"
                      data-tone={liveDebtSolvency.status === "debt_free" || liveDebtSolvency.status === "clearable_now" ? "ok" : "warn"}
                    >
                      {liveDebtSolvency.statusLabel}
                    </span>
                    <span class="muted">
                      Total {formatMinorCreditsCompact(liveDebtSolvency.totalObligationsMinor)}
                      {#if liveDebtSolvency.delinquentCount > 0}
                        {" "}· <strong>{liveDebtSolvency.delinquentCount} delinquent ({formatMinorCreditsCompact(liveDebtSolvency.delinquentTotalMinor)})</strong>
                      {/if}
                      {#if liveDebtSolvency.lockerArrearsMinor > 0}
                        {" "}· Locker arrears {formatMinorCreditsCompact(liveDebtSolvency.lockerArrearsMinor)}
                      {/if}
                      {#if liveDebtSolvency.canClearAllNow && liveDebtSolvency.totalObligationsMinor > 0}
                        {" "}· Post-pay cash {formatMinorCreditsCompact(liveDebtSolvency.postClearanceCashMinor)}
                      {/if}
                    </span>
                    {#if liveDebtSolvency.priorityDebt}
                      {@render payButton(liveDebtSolvency.priorityDebt, `Pay Priority #${liveDebtSolvency.priorityDebt.id}`)}
                    {/if}
                  </div>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Optimal Dense/Bulky Cargo Mix &amp; Contract Stacker ({liveOptimalCargoMix.destPortName})</h4>
                  <button type="button" class="ghost sm" onclick={() => runQuery(liveJobAndTradeStack.refreshJobsCommand)}>
                    Refresh Jobs
                  </button>
                </div>
                <div class="order-card" aria-label="optimal cargo mix and contract stacker">
                  <div class="order-card-head">
                    <strong>Hold Loadout Optimizer</strong>
                    <span class="badge" data-tone={liveOptimalCargoMix.mixProfitBonusMinor > 0 ? "ok" : "neutral"}>
                      {liveOptimalCargoMix.massUtilizationPct}% Mass · {liveOptimalCargoMix.volumeUtilizationPct}% Vol
                    </span>
                    <span class="muted">
                      Est. Profit <strong>+{formatMinorCreditsCompact(liveOptimalCargoMix.totalExpectedProfitMinor)}</strong>
                      {#if liveOptimalCargoMix.mixProfitBonusMinor > 0}
                        {" "}(<strong>+{formatMinorCreditsCompact(liveOptimalCargoMix.mixProfitBonusMinor)} mix bonus</strong> vs single good)
                      {/if}
                      {#if liveJobAndTradeStack.matchedJobCount > 0}
                        {" "}· With {liveJobAndTradeStack.matchedJobCount} stacked job(s): <strong>+{formatMinorCreditsCompact(liveJobAndTradeStack.combinedVoyageGrossMinor)}</strong> combined
                      {/if}
                    </span>
                    {#if liveOptimalCargoMix.plotRouteCommand}
                      <button type="button" class="buybtn sm" onclick={() => onCmd(liveOptimalCargoMix.plotRouteCommand!)}>
                        Plot {liveOptimalCargoMix.destPortName}
                      </button>
                    {/if}
                  </div>
                  {#if liveOptimalCargoMix.allocations.length > 0}
                    <div class="order-cards" style="margin-top: 0.35rem;">
                      {#each liveOptimalCargoMix.allocations as al (`cargomix-${al.goodId}`)}
                        <div class="act-row muted">
                          <strong>{al.allocatedQty}t {al.label}</strong>:
                          <span>+{formatMinorCreditsCompact(al.expectedProfitMinor)} (Spend {formatMinorCreditsCompact(al.spendMinor)}, {(al.volumeUsedL / 1000).toFixed(1)} m³)</span>
                          {#if al.marketQuoteCommand}
                            <button type="button" class="ghost sm" onclick={() => runQuery(al.marketQuoteCommand!)}>
                              Quote ×{al.allocatedQty}
                            </button>
                          {/if}
                        </div>
                      {/each}
                    </div>
                  {:else}
                    <p class="muted" style="margin: 0.25rem 0 0;">
                      No profitable local asks matched remote bids for {liveOptimalCargoMix.destPortName}.
                    </p>
                  {/if}
                  {#if liveJobAndTradeStack.stackedJobs.length > 0}
                    <div class="order-cards" style="margin-top: 0.35rem;">
                      {#each liveJobAndTradeStack.stackedJobs as sj (`stackjob-${sj.key}`)}
                        <div class="act-row muted">
                          <strong>[{sj.kind}]</strong> {sj.subject} · Pays <strong>{sj.payText}</strong>
                          {#if sj.primaryCommand}
                            {@const takeCmd = resolveJobCommandWithHull(sj.primaryCommand, app.tacsim.activeHullRef)}
                            <button
                              type="button"
                              class="ghost sm"
                              disabled={takeCmd === null}
                              title={takeCmd ?? "Board or charter a hull before accepting an escort contract"}
                              onclick={() => {
                                if (takeCmd && isPageTo(takeCmd)) writePage(takeCmd);
                                else if (takeCmd && !bindsPlayer(takeCmd)) onCmd(takeCmd);
                                else sendTwice(takeCmd);
                              }}
                            >
                              {twice.armed(takeCmd) ? `Confirm ${sj.primaryLabel}` : sj.primaryLabel}
                            </button>
                          {/if}
                        </div>
                      {/each}
                    </div>
                  {/if}
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Salvage Claims &amp; Restored Hull Deal Advisor</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSalvageAdvisor.refreshClaimsCommand)}>
                      Refresh Claims
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSalvageAdvisor.refreshForSaleCommand)}>
                      Hulls for Sale
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="salvage portfolio and restored hull deal advisor">
                  <div class="order-card-head">
                    <strong>Salvage Desk</strong>
                    <span class="muted">
                      Claims: {liveSalvageAdvisor.claimCount} ({liveSalvageAdvisor.unfiledClaimCount} unfiled, {liveSalvageAdvisor.contestedClaimCount} contested) ·
                      Restored Hulls: {liveSalvageAdvisor.forSaleCount} ({liveSalvageAdvisor.affordableDealCount} affordable)
                    </span>
                  </div>
                  {#if liveSalvageAdvisor.claims.length > 0}
                    <div class="order-cards" style="margin-top: 0.35rem;">
                      {#each liveSalvageAdvisor.claims as sc (`sclaim-${sc.hullRef}`)}
                        <div class="act-row muted">
                          <strong>{sc.hullName} ({sc.hullRef})</strong> [{sc.urgencyLabel}] · {sc.site}
                          <button type="button" class="ghost sm" onclick={() => runQuery(sc.inspectCommand)}>Inspect</button>
                          <button type="button" class="ghost sm" onclick={() => runQuery(sc.blackBoxCommand)}>Black Box</button>
                          {#if sc.claimCommand}
                            {@const fileCmd = formatSalvageClaimCommand(sc.hullRef, true)}
                            <button type="button" class="buybtn sm" onclick={() => sendTwice(fileCmd, "", sc.claimCommand!)}>
                              {twice.armed(fileCmd) ? "Confirm File Claim" : "File Claim"}
                            </button>
                          {/if}
                        </div>
                      {/each}
                    </div>
                  {/if}
                  {#if liveSalvageAdvisor.forSaleDeals.length > 0}
                    <div class="order-cards" style="margin-top: 0.35rem;">
                      {#each liveSalvageAdvisor.forSaleDeals as hd (`hdeal-${hd.hullRef}`)}
                        <div class="act-row muted">
                          <strong>{hd.hullName} ({hd.hullRef})</strong>
                          <span class="badge" data-tone="neutral">{hd.priceText}</span>
                          {#if hd.estNewBuildMaterialMinor !== null}
                            <span>
                              A new build takes {formatMinorCreditsCompact(hd.estNewBuildMaterialMinor)} of {BULK_MATERIALS_ONLY}
                            </span>
                          {/if}
                          <button type="button" class="ghost sm" onclick={() => runQuery(hd.previewCommand)}>Preview</button>
                          <button
                            type="button"
                            class={twice.armed(hd.buyCommand, `pays ${hd.priceText}`) ? "sellbtn sm" : "buybtn sm"}
                            onclick={() => sendTwice(hd.buyCommand, `pays ${hd.priceText}`)}
                          >
                            {twice.armed(hd.buyCommand, `pays ${hd.priceText}`) ? `Confirm Buy ${hd.hullRef}` : `Buy ${hd.hullRef}`}
                          </button>
                        </div>
                      {/each}
                    </div>
                  {/if}
                </div>

                {#if featureSwitches.tradeLoops}
                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>3-Port Triangle Trade Loop Finder</h4>
                  <span class="muted">Closed A → B → C → A circuits. {PASSAGE_NOT_KNOWN}</span>
                </div>
                {#if liveTriangleTradeLoops.length === 0}
                  <p class="muted empty">
                    Need published asks &amp; bids across at least 3 ports to compute multi-hop triangle loops.
                  </p>
                {:else}
                  <div class="order-cards">
                    {#each liveTriangleTradeLoops as tri (`tri-${tri.id}`)}
                      <div class="order-card" aria-label={`triangle loop ${tri.routeLabel}`}>
                        <div class="order-card-head">
                          <strong>{tri.routeLabel}</strong>
                          <span class="badge" data-tone="neutral">
                            Cargo +{formatMinorCreditsCompact(tri.grossLoopProfitMinor)} before the passage
                          </span>
                          <span class="muted">
                            {tri.loadedLegsCount}/3 loaded
                            {#if tri.coopShareDeductionMinor > 0}
                              {" "}· Share -{formatMinorCreditsCompact(tri.coopShareDeductionMinor)}
                            {/if}
                          </span>
                        </div>
                        <div class="muted" style="margin-top: 0.2rem; font-size: 0.78rem;">
                          Leg 1: {tri.leg1.recommendedQty}t {tri.leg1.itemLabel} (+{formatMinorCreditsCompact(tri.leg1.legGrossProfitMinor)})
                          {#if tri.leg2}
                            {" "}· Leg 2: {tri.leg2.recommendedQty}t {tri.leg2.itemLabel} (+{formatMinorCreditsCompact(tri.leg2.legGrossProfitMinor)})
                          {/if}
                          {#if tri.leg3}
                            {" "}· Leg 3: {tri.leg3.recommendedQty}t {tri.leg3.itemLabel} (+{formatMinorCreditsCompact(tri.leg3.legGrossProfitMinor)})
                          {/if}
                        </div>
                        <div class="act-row" style="margin-top: 0.3rem;">
                          {#if tri.leg1QuoteCommand}
                            <button type="button" class="buybtn sm" onclick={() => runQuery(tri.leg1QuoteCommand!)}>
                              Quote Leg 1 ({tri.leg1.recommendedQty}t)
                            </button>
                          {/if}
                          {#if tri.leg1CorridorRulesCommand}
                            <button type="button" class="ghost sm" onclick={() => runQuery(tri.leg1CorridorRulesCommand!)}>
                              Leg 1 Rules
                            </button>
                          {/if}
                          {#if tri.leg1PlotCommand}
                            <button type="button" class="ghost sm" onclick={() => runQuery(tri.leg1PlotCommand!)}>
                              Plot to {tri.portBName}
                            </button>
                          {/if}
                        </div>
                      </div>
                    {/each}
                  </div>
                {/if}
                {/if}

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>24-Week Mean-Reversion Price Signal</h4>
                  <div class="act-row">
                    {#each liveHistoryPriceSignal.quickScanGoods as qg (`hscan-${qg.goodId}`)}
                      <button type="button" class="ghost sm" onclick={() => (historyGood = qg.goodId)}>
                        Scan {qg.label}
                      </button>
                    {/each}
                  </div>
                </div>
                <div class="order-card" aria-label="price history mean reversion advisor">
                  <div class="order-card-head">
                    <strong>{liveHistoryPriceSignal.goodLabel}</strong>
                    <span
                      class="badge"
                      data-tone={liveHistoryPriceSignal.verdict === "buy_dip" || liveHistoryPriceSignal.verdict === "sell_peak" ? "ok" : "neutral"}
                    >
                      {liveHistoryPriceSignal.verdictLabel}
                    </span>
                    {#if liveHistoryPriceSignal.hasHistory}
                      <span class="muted">
                        {liveHistoryPriceSignal.sampledWeeks}w series
                        {#if liveHistoryPriceSignal.askAvgMinor !== null}
                          {" "}· Ask Avg {formatMinorCreditsCompact(liveHistoryPriceSignal.askAvgMinor)}
                        {/if}
                        {#if liveHistoryPriceSignal.bidAvgMinor !== null}
                          {" "}· Bid Avg {formatMinorCreditsCompact(liveHistoryPriceSignal.bidAvgMinor)}
                        {/if}
                        {#if liveHistoryPriceSignal.askBandPositionPct !== null}
                          {" "}· Band {liveHistoryPriceSignal.askBandPositionPct}%
                        {/if}
                        {#if liveHistoryPriceSignal.stowedQty > 0}
                          {" "}· Stowed {liveHistoryPriceSignal.stowedQty}
                        {/if}
                      </span>
                    {/if}
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveHistoryPriceSignal.advisoryNote}</p>
                  <div class="act-row" style="margin-top: 0.35rem;">
                    <button type="button" class="ghost sm" onclick={() => askFinance("market_history")}>
                      Refresh History
                    </button>
                    {#if liveHistoryPriceSignal.hasHistory}
                      <button type="button" class="ghost sm" onclick={() => showDepth(historyGood)}>
                        Order Depth
                      </button>
                    {/if}
                    {#if liveHistoryPriceSignal.buyDipQuoteCommand}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveHistoryPriceSignal.buyDipQuoteCommand!)}>
                        Quote Buy Dip x{liveHistoryPriceSignal.recommendedBuyQty}
                      </button>
                    {/if}
                    {#if liveHistoryPriceSignal.sellPeakCommand}
                      <button
                        type="button"
                        class={twice.armed(liveHistoryPriceSignal.sellPeakCommand) ? "sellbtn sm" : "buybtn sm"}
                        onclick={() => sendTwice(liveHistoryPriceSignal.sellPeakCommand)}
                      >
                        {twice.armed(liveHistoryPriceSignal.sellPeakCommand)
                          ? `Confirm Sell Peak x${liveHistoryPriceSignal.recommendedSellQty}`
                          : `Sell Peak x${liveHistoryPriceSignal.recommendedSellQty}`}
                      </button>
                    {/if}
                    {#if liveHistoryPriceSignal.sellLockerCommand}
                      <button
                        type="button"
                        class={twice.armed(liveHistoryPriceSignal.sellLockerCommand) ? "sellbtn sm" : "buybtn sm"}
                        onclick={() => sendTwice(liveHistoryPriceSignal.sellLockerCommand)}
                      >
                        {twice.armed(liveHistoryPriceSignal.sellLockerCommand)
                          ? `Confirm Sell Locker x${liveHistoryPriceSignal.lockerSellQty}`
                          : `Sell Locker x${liveHistoryPriceSignal.lockerSellQty}`}
                      </button>
                    {/if}
                    {#if liveHistoryPriceSignal.loadLockerCommand}
                      <button
                        type="button"
                        class="buybtn sm"
                        title={HOUSE_NEEDS_HOLD_HINT}
                        onclick={() => {
                          onCmd(liveHistoryPriceSignal.loadLockerCommand!);
                          app.tacsim.requestPortTrade();
                        }}
                      >
                        Load x{liveHistoryPriceSignal.loadLockerQty} to Sell
                      </button>
                    {/if}
                  </div>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Crew Payroll &amp; Passage Burn Advisor</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveCrewPayrollBurn.refreshCrewCommand)}>
                      Refresh Crew
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveCrewPayrollBurn.refreshPassagesCommand)}>
                      Refresh Passages
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="crew payroll and passage burn economics">
                  <div class="order-card-head">
                    <strong>{liveCrewPayrollBurn.totalSoulsAboard} Aboard ({liveCrewPayrollBurn.crewCount} crew · {liveCrewPayrollBurn.activePassengerCount} pax)</strong>
                    <span
                      class="badge"
                      data-tone={liveCrewPayrollBurn.status === "solo" ? "ok" : "neutral"}
                    >
                      {liveCrewPayrollBurn.statusLabel}
                    </span>
                    <span class="muted">
                      Burn {formatMinorCreditsCompact(liveCrewPayrollBurn.dailyOperatingBurnMinor)}/d (Wages {formatMinorCreditsCompact(liveCrewPayrollBurn.dailyCrewWageMinor)} + Stores {formatMinorCreditsCompact(liveCrewPayrollBurn.dailyProvisionsCostMinor)}) · Galley {liveCrewPayrollBurn.provisionsRunwayDays}d
                      {#if liveCrewPayrollBurn.pendingPassengerFareMinor > 0}
                        {" "}· Fares +{formatMinorCreditsCompact(liveCrewPayrollBurn.pendingPassengerFareMinor)}
                      {/if}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveCrewPayrollBurn.advisoryNote}</p>
                  <div class="act-row" style="margin-top: 0.35rem;">
                    {#if liveCrewPayrollBurn.boardNextPassengerCommand}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveCrewPayrollBurn.boardNextPassengerCommand!)}>
                        Board Passenger ({liveCrewPayrollBurn.readyToBoardPassengerCount})
                      </button>
                    {/if}
                    {#if liveCrewPayrollBurn.topUpProvisionsCommand}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveCrewPayrollBurn.topUpProvisionsCommand!)}>
                        Quote Provisions (+{liveCrewPayrollBurn.missingProvisionsDays}d)
                      </button>
                    {/if}
                  </div>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Governed Core Upgrade &amp; End-User Registry Planner</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveCoreUpgradePlanner.refreshCoreShopCommand)}>
                      Core Counter
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveCoreUpgradePlanner.refreshCoreOffersCommand)}>
                      Offers ({liveCoreUpgradePlanner.standingOffersCount})
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveCoreUpgradePlanner.checkEndUserCommand)}>
                      Registry
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="governed core shop upgrade and end user planner">
                  <div class="order-card-head">
                    <strong>Core Desk{liveCoreUpgradePlanner.shopLocation ? ` · ${liveCoreUpgradePlanner.shopLocation}` : ""}</strong>
                    <span
                      class="badge"
                      data-tone={liveCoreUpgradePlanner.endUserRegistered ? "ok" : liveCoreUpgradePlanner.endUserState === "suspended" ? "warn" : "neutral"}
                    >
                      {liveCoreUpgradePlanner.endUserLabel}
                    </span>
                    <span class="muted">
                      In Hand: {liveCoreUpgradePlanner.coresInHandCount}
                      {#if liveCoreUpgradePlanner.buyBackQuoteMinor > 0}
                        {" "}· Trade-In Credit {formatMinorCreditsCompact(liveCoreUpgradePlanner.buyBackQuoteMinor)}
                      {/if}
                    </span>
                    {#if liveCoreUpgradePlanner.applyEndUserCommand}
                      <button
                        type="button"
                        class={liveCoreUpgradePlanner.applyEndUserRequiresConfirm && twice.armed(liveCoreUpgradePlanner.applyEndUserCommand) ? "sellbtn sm" : "buybtn sm"}
                        onclick={() =>
                          sendPriority(liveCoreUpgradePlanner.applyEndUserCommand, liveCoreUpgradePlanner.applyEndUserRequiresConfirm)}
                      >
                        {liveCoreUpgradePlanner.applyEndUserRequiresConfirm && twice.armed(liveCoreUpgradePlanner.applyEndUserCommand)
                          ? "Confirm Register Class III"
                          : liveCoreUpgradePlanner.applyEndUserRequiresConfirm
                            ? "Register Class III"
                            : "Quote Class III Reg"}
                      </button>
                    {/if}
                    {#if liveCoreUpgradePlanner.quoteTradeInCommand}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveCoreUpgradePlanner.quoteTradeInCommand!)}>
                        Quote Buy-Back ({liveCoreUpgradePlanner.firstCoreInHandRef})
                      </button>
                    {/if}
                    {#if liveCoreUpgradePlanner.buyBackConfirmCommand}
                      <button
                        type="button"
                        class={twice.armed(liveCoreUpgradePlanner.buyBackConfirmCommand, `sells the core for ${formatMinorCredits(liveCoreUpgradePlanner.buyBackQuoteMinor)}`) ? "sellbtn sm" : "buybtn sm"}
                        onclick={() => sendTwice(liveCoreUpgradePlanner.buyBackConfirmCommand, `sells the core for ${formatMinorCredits(liveCoreUpgradePlanner.buyBackQuoteMinor)}`)}
                      >
                        {twice.armed(liveCoreUpgradePlanner.buyBackConfirmCommand, `sells the core for ${formatMinorCredits(liveCoreUpgradePlanner.buyBackQuoteMinor)}`) ? `Confirm Sell #${liveCoreUpgradePlanner.buyBackQuoteCoreId}` : `Trade-In #${liveCoreUpgradePlanner.buyBackQuoteCoreId}`}
                      </button>
                    {/if}
                    {#if liveCoreUpgradePlanner.previewFitCommand}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveCoreUpgradePlanner.previewFitCommand!)}>
                        Preview Fit
                      </button>
                    {/if}
                  </div>
                  <div class="order-cards" style="margin-top: 0.35rem;">
                    {#each liveCoreUpgradePlanner.tiers as tier (`coretier-${tier.coreClass}`)}
                      <div class="act-row muted">
                        <strong>{tier.title}</strong>
                        {#if tier.heldInHand}
                          <span class="badge" data-tone="ok">In Hand</span>
                        {/if}
                        {#if tier.blockedByEndUser}
                          <span class="badge" data-tone="warn">End-User Required</span>
                        {/if}
                        {#if tier.quotedPriceMinor !== null}
                          <span>
                            Quote {formatMinorCreditsCompact(tier.quotedPriceMinor)}
                            {#if liveCoreUpgradePlanner.buyBackQuoteMinor > 0 && tier.netOutlayAfterBuyBackMinor !== null}
                              {" "}(Net {formatMinorCreditsCompact(tier.netOutlayAfterBuyBackMinor)})
                            {/if}
                            {#if !tier.affordableNow && tier.shortfallMinor > 0}
                              {" "}· Short {formatMinorCreditsCompact(tier.shortfallMinor)}
                            {/if}
                          </span>
                        {/if}
                        <button type="button" class="ghost sm" onclick={() => runQuery(tier.previewBuyCommand)}>
                          Quote Class {tier.coreClass}
                        </button>
                        {#if tier.buyConfirmCommand}
                          {@const tierNames = `pays ${formatMinorCredits(tier.quotedPriceMinor ?? 0)}`}
                          <button
                            type="button"
                            class={twice.armed(tier.buyConfirmCommand, tierNames) ? "sellbtn sm" : "buybtn sm"}
                            onclick={() => sendTwice(tier.buyConfirmCommand, tierNames)}
                          >
                            {twice.armed(tier.buyConfirmCommand, tierNames) ? `Confirm Order ${tier.coreClass}` : `Order ${tier.coreClass}`}
                          </button>
                        {/if}
                      </div>
                    {/each}
                  </div>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Prospector Rig Hopper &amp; Carrier Fill Cycle Planner</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveMiningRigCycles.refreshClaimsCommand)}>
                      Claims
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveMiningRigCycles.bayAccessOutCommand)}>
                      Deploy Bay
                    </button>
                    {#if liveMiningRigCycles.pendingLoanOfferCommand}
                      <button
                        type="button"
                        class={twice.armed(liveMiningRigCycles.pendingLoanOfferCommand) ? "sellbtn sm" : "buybtn sm"}
                        onclick={() => sendTwice(liveMiningRigCycles.pendingLoanOfferCommand)}
                      >
                        {twice.armed(liveMiningRigCycles.pendingLoanOfferCommand) ? "Confirm Rig Loans" : "Accept Rig Loans"}
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="mining rig hopper cycle planner">
                  <div class="order-card-head">
                    <strong>Best Per-Trip Ore: {liveMiningRigCycles.bestOreLabel}</strong>
                    <span class="badge" data-tone="ok">
                      {formatMinorCreditsCompact(liveMiningRigCycles.bestRigTripRevenueMinor)}/trip
                    </span>
                    <span class="muted">
                      Free Hold {liveMiningRigCycles.carrierFreeMassTonnes}t / {(liveMiningRigCycles.carrierFreeVolumeL / 1000).toFixed(1)} m3 · Rigs {liveMiningRigCycles.trackedRigCount}
                      {#if liveMiningRigCycles.jammedRigCount > 0}
                        {" "}({liveMiningRigCycles.jammedRigCount} jammed)
                      {/if}
                      {#if liveMiningRigCycles.activeRigLoanCount > 0}
                        {" "}· {liveMiningRigCycles.activeRigLoanCount} loan(s)
                      {/if}
                    </span>
                  </div>
                  <div class="order-cards" style="margin-top: 0.35rem;">
                    {#each liveMiningRigCycles.ores as ore (`rigore-${ore.oreGood}`)}
                      <div class="act-row muted">
                        <strong>{ore.label}</strong>: {ore.rigHopperTonnes}t/trip ({ore.hopperConstraintLabel}) · {formatMinorCreditsCompact(ore.rigTripRevenueMinor)}/trip · {ore.tripsToFillCarrier} trips to fill ({formatMinorCreditsCompact(ore.carrierFillRevenueMinor)})
                      </div>
                    {/each}
                  </div>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Fleet Custody &amp; Carrier Bay Readiness</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveFleetBayReadiness.refreshAssetsCommand)}>
                      Fleet Assets
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveFleetBayReadiness.inspectBayCommand)}>
                      Inspect Bay
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveFleetBayReadiness.checkMindCommand)}>
                      Ship Mind
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="fleet custody and carrier bay readiness">
                  <div class="order-card-head">
                    <strong>
                      {liveFleetBayReadiness.readinessScorePct === null ? "Readiness not known" : `Readiness ${liveFleetBayReadiness.readinessScorePct}%`}
                    </strong>
                    <span
                      class="badge"
                      data-tone={liveFleetBayReadiness.verdict === "fleet_ready" ? "ok" : "warn"}
                    >
                      {liveFleetBayReadiness.verdictLabel}
                    </span>
                    <span class="muted">
                      Assets {liveFleetBayReadiness.totalAssets} ({liveFleetBayReadiness.frozenAssetCount} frozen) · Vaults {liveFleetBayReadiness.activeVaultCount} · Grants {liveFleetBayReadiness.activeGrantCount} · {liveFleetBayReadiness.shipMindSummary}
                    </span>
                  </div>
                  {#if liveFleetBayReadiness.blockers.length > 0}
                    <p class="muted" style="margin: 0.25rem 0 0;">
                      Blockers: {liveFleetBayReadiness.blockers.join(" · ")}
                    </p>
                  {/if}
                  <div class="act-row" style="margin-top: 0.35rem;">
                    {#if liveFleetBayReadiness.rearmBayCommand}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveFleetBayReadiness.rearmBayCommand!)}>
                        Rearm Bay
                      </button>
                    {/if}
                    {#if liveFleetBayReadiness.unsealMindPreviewCommand}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveFleetBayReadiness.unsealMindPreviewCommand!)}>
                        Preview Unseal
                      </button>
                    {/if}
                    {#if liveFleetBayReadiness.unsealMindConfirmCommand}
                      <button
                        type="button"
                        class={twice.armed(liveFleetBayReadiness.unsealMindConfirmCommand) ? "sellbtn sm" : "buybtn sm"}
                        onclick={() => sendTwice(liveFleetBayReadiness.unsealMindConfirmCommand)}
                      >
                        {twice.armed(liveFleetBayReadiness.unsealMindConfirmCommand) ? "Confirm Unseal Mind" : "Unseal Mind"}
                      </button>
                    {/if}
                  </div>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Personal Order Book Competitiveness Auditor</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={showMine}>
                      My Listings
                    </button>
                    <button type="button" class="ghost sm" onclick={showMine}>
                      Open Quotes ({livePersonalOrderBook.openQuoteCount})
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="personal order book competitiveness advisor">
                  <div class="order-card-head">
                    <strong>Active Listings: {livePersonalOrderBook.listingCount}</strong>
                    <span
                      class="badge"
                      data-tone={livePersonalOrderBook.undercutCount + livePersonalOrderBook.notComparedCount > 0 ? "warn" : "ok"}
                    >
                      {livePersonalOrderBook.undercutCount > 0
                        ? `${livePersonalOrderBook.undercutCount} Undercut / Outbid`
                        : livePersonalOrderBook.notComparedCount > 0
                          ? `${livePersonalOrderBook.notComparedCount} Not Compared`
                          : "All Top of Book"}
                    </span>
                    <span class="muted">
                      Asks {formatMinorCreditsCompact(livePersonalOrderBook.totalAskInventoryMinor)} · Bid Escrow {formatMinorCreditsCompact(livePersonalOrderBook.totalEscrowedBidMinor)}
                    </span>
                  </div>
                  {#if livePersonalOrderBook.rows.length > 0}
                    <div class="order-cards" style="margin-top: 0.35rem;">
                      {#each livePersonalOrderBook.rows as pl (`plaud-${pl.listingId}`)}
                        <div class="act-row muted">
                          <strong>#{pl.listingId} {pl.side.toUpperCase()} {pl.quantity}× {pl.itemName}</strong>
                          <span class="badge" data-tone={pl.status === "competitive" ? "ok" : "warn"}>
                            {pl.statusLabel}
                          </span>
                          <span>
                            Yours {formatMinorCreditsCompact(pl.unitPriceMinor)}
                            {#if pl.suggestedPriceMinor !== null}
                              {" "}· Beat @ {formatMinorCreditsCompact(pl.suggestedPriceMinor)}
                            {/if}
                          </span>
                          {#if pl.goodId}
                            <button type="button" class="ghost sm" onclick={() => showDepth(pl.goodId!, pl.depthVenue)}>
                              Depth
                            </button>
                          {/if}
                          {#if pl.withdraw.offered}
                            <button
                              type="button"
                              class={twice.armed(pl.withdrawCommand, FORFEITS_LISTING_FEE) ? "sellbtn sm" : "ghost sm"}
                              title={pl.withdraw.reason ?? undefined}
                              disabled={pl.withdraw.disabled || withdrawing.out}
                              onclick={() => handleWithdrawSingleListing(pl.withdrawCommand)}
                            >
                              {twice.armed(pl.withdrawCommand, FORFEITS_LISTING_FEE) ? `Confirm Withdraw #${pl.listingId}` : "Withdraw"}
                            </button>
                          {/if}
                        </div>
                      {/each}
                    </div>
                  {/if}
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Field Repair Bale &amp; Workshop Spares Planner</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveFieldRepairBale.inspectBayCommand)}>
                      Inspect Bay
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveFieldRepairBale.craftAlloysCommand)}>
                      Craft Alloys
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveFieldRepairBale.craftPartsCommand)}>
                      Craft Parts
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="field repair bale and workshop spares planner">
                  <div class="order-card-head">
                    <strong>Field Spares ({liveFieldRepairBale.hullRef})</strong>
                    <span
                      class="badge"
                      data-tone={liveFieldRepairBale.status === "ready" ? "ok" : "warn"}
                    >
                      {liveFieldRepairBale.statusLabel}
                    </span>
                    <span class="muted">
                      Stowed {liveFieldRepairBale.stowedAlloysTonnes}t alloys / {liveFieldRepairBale.stowedPartsTonnes}t parts
                      {#if liveFieldRepairBale.hasBale}
                        {" "}· Open Bale {liveFieldRepairBale.baleAlloysKg}kg/{liveFieldRepairBale.baleFittingsKg}kg ({formatMinorCreditsCompact(liveFieldRepairBale.baleLiquidationMinor)})
                      {/if}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveFieldRepairBale.advisoryNote}</p>
                  <div class="act-row" style="margin-top: 0.35rem;">
                    {#if liveFieldRepairBale.takeBerthCommand}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveFieldRepairBale.takeBerthCommand!)}>
                        Take Workshop Berth
                      </button>
                    {/if}
                    {#if liveFieldRepairBale.returnBaleCommand}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveFieldRepairBale.returnBaleCommand!)}>
                        Return Bale to Hold
                      </button>
                    {/if}
                    {#if liveFieldRepairBale.quoteAlloysCommand}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveFieldRepairBale.quoteAlloysCommand!)}>
                        Quote Alloys (+{liveFieldRepairBale.missingAlloysTonnes}t)
                      </button>
                    {/if}
                    {#if liveFieldRepairBale.quotePartsCommand}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveFieldRepairBale.quotePartsCommand!)}>
                        Quote Parts (+{liveFieldRepairBale.missingPartsTonnes}t)
                      </button>
                    {/if}
                  </div>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Mind License &amp; AI Fleet Operating Economics</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveMindLicenseAdvisor.refreshHoldingsCommand)}>
                      My Licenses
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveMindLicenseAdvisor.browseMarketCommand)}>
                      Mind Market
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="mind license economics and renewal urgency">
                  <div class="order-card-head">
                    <strong>Mind Portfolio ({liveMindLicenseAdvisor.holdingsCount} held)</strong>
                    <span
                      class="badge"
                      data-tone={liveMindLicenseAdvisor.status === "healthy" ? "ok" : liveMindLicenseAdvisor.status === "empty" ? "neutral" : "warn"}
                    >
                      {liveMindLicenseAdvisor.statusLabel}
                    </span>
                    <span class="muted">
                      Escrows {liveMindLicenseAdvisor.waitingEscrowCount} · Private Offers {liveMindLicenseAdvisor.privateOfferCount} · Listed {liveMindLicenseAdvisor.marketListingsCount}
                    </span>
                    {#if liveMindLicenseAdvisor.priorityActionCommand && liveMindLicenseAdvisor.priorityActionLabel}
                      <button
                        type="button"
                        class={liveMindLicenseAdvisor.priorityRequiresConfirm && twice.armed(liveMindLicenseAdvisor.priorityActionCommand) ? "sellbtn sm" : "buybtn sm"}
                        onclick={() =>
                          sendPriority(liveMindLicenseAdvisor.priorityActionCommand, liveMindLicenseAdvisor.priorityRequiresConfirm)}
                      >
                        {liveMindLicenseAdvisor.priorityRequiresConfirm && twice.armed(liveMindLicenseAdvisor.priorityActionCommand)
                          ? `Confirm ${liveMindLicenseAdvisor.priorityActionLabel}`
                          : liveMindLicenseAdvisor.priorityActionLabel}
                      </button>
                    {/if}
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveMindLicenseAdvisor.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Active Contract Portfolio &amp; Escort Risk</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveContractPortfolioAdvisor.refreshHaulsCommand)}>
                      Hauls
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveContractPortfolioAdvisor.refreshEscortsCommand)}>
                      Escorts
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveContractPortfolioAdvisor.findEscortsCommand)}>
                      Hire Escort
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="active contract portfolio">
                  <div class="order-card-head">
                    <strong>Active Commitments ({liveContractPortfolioAdvisor.totalActiveCount})</strong>
                    <span
                      class="badge"
                      data-tone={liveContractPortfolioAdvisor.totalActiveCount > 0 ? "ok" : "neutral"}
                    >
                      {liveContractPortfolioAdvisor.statusLabel}
                    </span>
                    <span class="muted">
                      Haul {liveContractPortfolioAdvisor.haulCount} · Escort {liveContractPortfolioAdvisor.escortCount} · Survey {liveContractPortfolioAdvisor.surveyCount} · Retrieval {liveContractPortfolioAdvisor.retrievalCount}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveContractPortfolioAdvisor.advisoryNote}</p>
                  <div class="act-row" style="margin-top: 0.35rem;">
                    {#if liveContractPortfolioAdvisor.priorityContractCommand && liveContractPortfolioAdvisor.priorityContractLabel}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveContractPortfolioAdvisor.priorityContractCommand!)}>
                        {liveContractPortfolioAdvisor.priorityContractLabel}
                      </button>
                    {/if}
                  </div>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Treasury Liquidity &amp; Governance Action Desk</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveTreasuryLiquidity.refreshAccountsCommand)}>
                      Accounts
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveTreasuryLiquidity.refreshApprovalsCommand)}>
                      Approvals ({liveTreasuryLiquidity.actionableApprovalCount})
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveTreasuryLiquidity.refreshObligationsCommand)}>
                      Obligations
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="treasury liquidity and governance advisor">
                  <div class="order-card-head">
                    <strong>Treasury ({liveTreasuryLiquidity.accountCount} acct)</strong>
                    <span
                      class="badge"
                      data-tone={liveTreasuryLiquidity.status === "liquid" ? "ok" : liveTreasuryLiquidity.status === "empty" ? "neutral" : "warn"}
                    >
                      {liveTreasuryLiquidity.statusLabel}
                    </span>
                    <span class="muted">
                      Total {formatMinorCreditsCompact(liveTreasuryLiquidity.totalTreasuryBalanceMinor)} · Held {formatMinorCreditsCompact(liveTreasuryLiquidity.totalHeldCapitalMinor)} · Free {formatMinorCreditsCompact(liveTreasuryLiquidity.freeLiquidCapitalMinor)}
                    </span>
                    {#if liveTreasuryLiquidity.priorityActionCommand && liveTreasuryLiquidity.priorityActionLabel}
                      <button
                        type="button"
                        class={liveTreasuryLiquidity.priorityRequiresConfirm && twice.armed(liveTreasuryLiquidity.priorityActionCommand) ? "sellbtn sm" : "buybtn sm"}
                        onclick={() =>
                          sendPriority(liveTreasuryLiquidity.priorityActionCommand, liveTreasuryLiquidity.priorityRequiresConfirm)}
                      >
                        {liveTreasuryLiquidity.priorityRequiresConfirm && twice.armed(liveTreasuryLiquidity.priorityActionCommand)
                          ? `Confirm ${liveTreasuryLiquidity.priorityActionLabel}`
                          : liveTreasuryLiquidity.priorityActionLabel}
                      </button>
                    {/if}
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveTreasuryLiquidity.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Wreck Salvage Recovery &amp; Pool Quarantine Logistics</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveWreckRecovery.refreshWrecksCommand)}>
                      Scan Wrecks
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveWreckRecovery.refreshVaultsCommand)}>
                      Vaults
                    </button>
                    {#if liveWreckRecovery.inspectDestPoolCommand}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveWreckRecovery.inspectDestPoolCommand!)}>
                        Inspect Dest #{liveWreckRecovery.recommendedDestEndpointId}
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="wreck salvage recovery and pool quarantine advisor">
                  <div class="order-card-head">
                    <strong>Wreck Logistics</strong>
                    <span
                      class="badge"
                      data-tone={liveWreckRecovery.quarantined ? "warn" : liveWreckRecovery.wreckSiteCount > 0 ? "ok" : "neutral"}
                    >
                      {liveWreckRecovery.statusLabel}
                    </span>
                    <span class="muted">
                      Pools {liveWreckRecovery.activePoolCount} · Reserves {liveWreckRecovery.heldReservationCount}
                      {#if liveWreckRecovery.recommendedDestEndpointId}
                        {" "}· Dest Vault #{liveWreckRecovery.recommendedDestEndpointId}
                      {/if}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveWreckRecovery.advisoryNote}</p>
                  {#if liveWreckRecovery.sites.length > 0}
                    <div class="order-cards" style="margin-top: 0.35rem;">
                      {#each liveWreckRecovery.sites as ws (`wrksite-${ws.wreckId}-${ws.endpointId}`)}
                        <div class="act-row muted">
                          <strong>Wreck #{ws.wreckId}</strong> (in #{ws.siteId}) · Endpoint #{ws.endpointId}
                          <button type="button" class="buybtn sm" onclick={() => runQuery(ws.listLotsCommand)}>
                            List Wreck Lots
                          </button>
                        </div>
                      {/each}
                    </div>
                  {/if}
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Dray ↔ Prospector Variant Refit Economics</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveHullVariantRefit.inspectBayCommand)}>
                      Inspect Bay
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="hull variant refit drydock economics">
                  <div class="order-card-head">
                    <strong>Hull Variant: {liveHullVariantRefit.currentVariant.toUpperCase()}</strong>
                    <span
                      class="badge"
                      data-tone={liveHullVariantRefit.allDrydockChecksGreen ? "ok" : "warn"}
                    >
                      {liveHullVariantRefit.recommendationLabel} ({liveHullVariantRefit.passedCheckCount}/{liveHullVariantRefit.totalCheckCount} gates)
                    </span>
                    <span class="muted">
                      Mine Hold {formatMinorCreditsCompact(liveHullVariantRefit.bestMiningHoldRevenueMinor)}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveHullVariantRefit.advisoryNote}</p>
                  <div class="act-row" style="margin-top: 0.35rem;">
                    {#if liveHullVariantRefit.refitProspectorCommand}
                      <button
                        type="button"
                        class={twice.armed(liveHullVariantRefit.refitProspectorCommand) ? "sellbtn sm" : "buybtn sm"}
                        onclick={() => sendTwice(liveHullVariantRefit.refitProspectorCommand)}
                      >
                        {twice.armed(liveHullVariantRefit.refitProspectorCommand) ? "Confirm Refit Prospector" : "Refit to Prospector"}
                      </button>
                    {/if}
                    {#if liveHullVariantRefit.refitStandardCommand}
                      <button
                        type="button"
                        class={twice.armed(liveHullVariantRefit.refitStandardCommand) ? "sellbtn sm" : "buybtn sm"}
                        onclick={() => sendTwice(liveHullVariantRefit.refitStandardCommand)}
                      >
                        {twice.armed(liveHullVariantRefit.refitStandardCommand) ? "Confirm Refit Standard" : "Refit to Standard"}
                      </button>
                    {/if}
                  </div>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Carrier Journey &amp; Departure Readiness</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveCarrierJourneyAdvisor.refreshJourneysCommand)}>
                      Journeys ({liveCarrierJourneyAdvisor.activeJourneyCount})
                    </button>
                    {#if liveCarrierJourneyAdvisor.showTopJourneyCommand}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveCarrierJourneyAdvisor.showTopJourneyCommand!)}>
                        Show Active
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="carrier journey departure readiness advisor">
                  <div class="order-card-head">
                    <strong>{liveCarrierJourneyAdvisor.currentCarrier || "Carrier Journey"}</strong>
                    <span
                      class="badge"
                      data-tone={liveCarrierJourneyAdvisor.status === "en_route" ? "ok" : liveCarrierJourneyAdvisor.status === "idle" ? "neutral" : "warn"}
                    >
                      {liveCarrierJourneyAdvisor.statusLabel}
                    </span>
                    {#if liveCarrierJourneyAdvisor.totalLegs > 0}
                      <span class="muted">
                        Leg {liveCarrierJourneyAdvisor.cursorLeg}/{liveCarrierJourneyAdvisor.totalLegs} · Remaining ~{Math.round(liveCarrierJourneyAdvisor.remainingTransitSeconds / 60)}m
                      </span>
                    {/if}
                    {#if liveCarrierJourneyAdvisor.commitDepartCommand}
                      <button
                        type="button"
                        class={twice.armed(liveCarrierJourneyAdvisor.commitDepartCommand) ? "sellbtn sm" : "buybtn sm"}
                        onclick={() => sendTwice(liveCarrierJourneyAdvisor.commitDepartCommand)}
                      >
                        {twice.armed(liveCarrierJourneyAdvisor.commitDepartCommand) ? "Confirm Depart" : "Commit Depart"}
                      </button>
                    {/if}
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveCarrierJourneyAdvisor.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>System Commodity Spread Matrix &amp; Sourcing</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => app.tacsim.requestPortTrade()}>
                      Refresh Board
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="system commodity spread matrix advisor">
                  <div class="order-card-head">
                    <strong>Commodity Matrix ({liveCommoditySpreadMatrix.totalGoodsScanned})</strong>
                    <span
                      class="badge"
                      data-tone={liveCommoditySpreadMatrix.status === "arbitrage_ready" ? "ok" : liveCommoditySpreadMatrix.status === "sourcing_only" ? "neutral" : "warn"}
                    >
                      {liveCommoditySpreadMatrix.statusLabel}
                    </span>
                    {#if liveCommoditySpreadMatrix.cheapestOreSummary}
                      <span class="muted">Ore: {liveCommoditySpreadMatrix.cheapestOreSummary}</span>
                    {/if}
                    {#if liveCommoditySpreadMatrix.cheapestRefitSummary}
                      <span class="muted">Refit: {liveCommoditySpreadMatrix.cheapestRefitSummary}</span>
                    {/if}
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveCommoditySpreadMatrix.advisoryNote}</p>
                  {#if liveCommoditySpreadMatrix.rows.length > 0}
                    <div class="stack-list" style="margin-top: 0.35rem;">
                      {#each liveCommoditySpreadMatrix.rows.slice(0, 6) as row (`spread-${row.goodSlug}`)}
                        <div class="order-card-head">
                          <span>
                            <strong>{row.goodSlug}</strong> ({row.roleLabel}) ·
                            {#if row.cheapestAskMinor !== null}
                              Buy {formatMinorCreditsCompact(row.cheapestAskMinor)} @ {row.cheapestAskPortName || row.cheapestAskPortId}
                            {:else}
                              No ask
                            {/if}
                            {#if row.bestBidMinor !== null}
                              {" "}→ Sell {formatMinorCreditsCompact(row.bestBidMinor)} @ {row.bestBidPortName || row.bestBidPortId}
                            {/if}
                            {#if row.unitSpreadMinor > 0}
                              {" "}· <strong>+{formatMinorCreditsCompact(row.unitSpreadMinor)}/t</strong> (+{row.spreadPct}%, ~{formatMinorCreditsCompact(row.estExecutableProfitMinor)} for {row.executableUnits}t)
                            {/if}
                          </span>
                          <div class="act-row">
                            <button type="button" class="ghost sm" onclick={() => showDepth(row.goodSlug)}>
                              Depth
                            </button>
                            {#if row.plotSourceCommand}
                              <button type="button" class="buybtn sm" onclick={() => runQuery(row.plotSourceCommand!)}>
                                Plan Source
                              </button>
                            {/if}
                            {#if row.plotSellCommand && row.unitSpreadMinor > 0}
                              <button type="button" class="ghost sm" onclick={() => runQuery(row.plotSellCommand!)}>
                                Plan Sell
                              </button>
                            {/if}
                          </div>
                        </div>
                      {/each}
                    </div>
                  {/if}
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Industrial Supply-Chain &amp; Refit Material Audit</h4>
                  <div class="act-row">
                    {#if liveSupplyChainBottleneck.topAction}
                      {@const top = liveSupplyChainBottleneck.topAction}
                      <button type="button" class="buybtn sm" onclick={() => getMaterial(top)}>
                        {top.actionLabel}
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="industrial supply chain bottleneck advisor">
                  <div class="order-card-head">
                    <strong>BOM Coverage ({liveSupplyChainBottleneck.readinessPct}%)</strong>
                    <span
                      class="badge"
                      data-tone={liveSupplyChainBottleneck.status === "all_covered" ? "ok" : liveSupplyChainBottleneck.status === "no_demand" ? "neutral" : "warn"}
                    >
                      {liveSupplyChainBottleneck.statusLabel}
                    </span>
                    {#if liveSupplyChainBottleneck.totalMaterialsCount > 0}
                      <span class="muted">
                        Hold {liveSupplyChainBottleneck.coveredCount} · Locker {liveSupplyChainBottleneck.needsLockerStageCount} · Short {liveSupplyChainBottleneck.shortfallMaterialCount}
                        {#if liveSupplyChainBottleneck.totalLocalProcurementMinor > 0}
                          {" "}· Est Buy {formatMinorCreditsCompact(liveSupplyChainBottleneck.totalLocalProcurementMinor)}
                        {/if}
                      </span>
                    {/if}
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveSupplyChainBottleneck.advisoryNote}</p>
                  {#if liveSupplyChainBottleneck.materials.length > 0}
                    <div class="stack-list" style="margin-top: 0.35rem;">
                      {#each liveSupplyChainBottleneck.materials.slice(0, 6) as mat (`sc-${mat.goodSlug}`)}
                        <div class="order-card-head">
                          <span>
                            <strong>{mat.goodSlug}</strong>: need {mat.requiredQty}t (hold {mat.holdQty}t, locker {mat.lockerQty}t) · <em>{mat.coverageLabel}</em>
                            {#if mat.estLocalFillCostMinor !== null && mat.shortfallQty > 0}
                              {" "}· ~{formatMinorCreditsCompact(mat.estLocalFillCostMinor)}
                            {/if}
                          </span>
                          {#if mat.actionCommand || mat.actionOpens}
                            <button type="button" class="ghost sm" onclick={() => getMaterial(mat)}>
                              {mat.actionLabel}
                            </button>
                          {/if}
                        </div>
                      {/each}
                    </div>
                  {/if}
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Mining Claim Work-Floor &amp; Renewal Reserve</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveClaimWorkFloorReserve.refreshClaimsCommand)}>
                      Claims ({liveClaimWorkFloorReserve.claimsCount}/{liveClaimWorkFloorReserve.claimsCap})
                    </button>
                    {#if liveClaimWorkFloorReserve.topActionCommand && liveClaimWorkFloorReserve.topActionLabel}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveClaimWorkFloorReserve.topActionCommand!)}>
                        {liveClaimWorkFloorReserve.topActionLabel}
                      </button>
                    {/if}
                    {#if liveClaimWorkFloorReserve.topRenewCommitCommand}
                      <button
                        type="button"
                        class={twice.armed(liveClaimWorkFloorReserve.topRenewCommitCommand) ? "sellbtn sm" : "buybtn sm"}
                        onclick={() => sendTwice(liveClaimWorkFloorReserve.topRenewCommitCommand)}
                      >
                        {twice.armed(liveClaimWorkFloorReserve.topRenewCommitCommand) ? "Confirm Renew" : "Renew Now"}
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="mining claim work floor and renewal reserve planner">
                  <div class="order-card-head">
                    <strong>Claim Reserve: {formatMinorCreditsCompact(liveClaimWorkFloorReserve.totalRenewalReserveMinor)}</strong>
                    <span
                      class="badge"
                      data-tone={liveClaimWorkFloorReserve.status === "renew_ready" ? "ok" : liveClaimWorkFloorReserve.status === "no_claims" ? "neutral" : "warn"}
                    >
                      {liveClaimWorkFloorReserve.statusLabel}
                    </span>
                    <span class="muted">
                      Open Slots {liveClaimWorkFloorReserve.openClaimSlots} · Remaining {liveClaimWorkFloorReserve.totalRemainingTonnes}t (~{liveClaimWorkFloorReserve.totalProspectorTripsRemaining} rig trips)
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveClaimWorkFloorReserve.advisoryNote}</p>
                  {#if liveClaimWorkFloorReserve.claims.length > 0}
                    <div class="stack-list" style="margin-top: 0.35rem;">
                      {#each liveClaimWorkFloorReserve.claims as cl (`cw-${cl.site}-${cl.block}`)}
                        <div class="order-card-head">
                          <span>
                            <strong>{cl.site} {cl.block}</strong> ({cl.workedT}/{cl.floorT}t, {cl.workedPct}%{#if cl.isPaperedFloor} · Papered 100t{/if}) ·
                            {#if cl.canRenew}
                              Ready to renew ({formatMinorCreditsCompact(cl.renewalFeeMinor)})
                            {:else}
                              {cl.remainingTonnes}t left (~{cl.estProspectorTrips} trips)
                            {/if}
                          </span>
                          <div class="act-row">
                            {#if cl.plotCommand}
                              <button type="button" class="ghost sm" onclick={() => runQuery(cl.plotCommand)}>
                                Plot
                              </button>
                            {/if}
                            {#if cl.canRenew}
                              <button
                                type="button"
                                class={twice.armed(cl.renewCommitCommand, `pays ${formatMinorCredits(cl.renewalFeeMinor)}`) ? "sellbtn sm" : "buybtn sm"}
                                onclick={() => sendTwice(cl.renewCommitCommand, `pays ${formatMinorCredits(cl.renewalFeeMinor)}`)}
                              >
                                {twice.armed(cl.renewCommitCommand, `pays ${formatMinorCredits(cl.renewalFeeMinor)}`) ? "Confirm Renew" : "Renew"}
                              </button>
                            {/if}
                          </div>
                        </div>
                      {/each}
                    </div>
                  {/if}
                </div>

                {#if featureSwitches.tradeLoops}
                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Multi-Leg Trade Loop Autopilot Sequencer</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveLoopAutopilotSequence.refreshOrdersCommand)}>
                      Orders ({16 - liveLoopAutopilotSequence.remainingQueueSlots}/16)
                    </button>
                    {#if liveLoopAutopilotSequence.resumePlanCommand}
                      <button type="button" class="buybtn sm" onclick={() => onCmd(liveLoopAutopilotSequence.resumePlanCommand!)}>
                        Resume Plan
                      </button>
                    {/if}
                    {#if liveLoopAutopilotSequence.canQueueAll}
                      <button
                        type="button"
                        class={twice.armed(liveLoopAutopilotSequence.commands) ? "sellbtn sm" : "buybtn sm"}
                        onclick={queueLoopAutopilot}
                      >
                        {twice.armed(liveLoopAutopilotSequence.commands)
                          ? `Confirm Queue (${liveLoopAutopilotSequence.orderCount})`
                          : `Queue Loop (${liveLoopAutopilotSequence.orderCount})`}
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="multi leg trade loop autopilot sequencer">
                  <div class="order-card-head">
                    <strong>{liveLoopAutopilotSequence.routeLabel || "Autopilot Loop"}</strong>
                    <span
                      class="badge"
                      data-tone={liveLoopAutopilotSequence.status === "ready_to_queue" ? "ok" : liveLoopAutopilotSequence.status === "no_loop" ? "neutral" : "warn"}
                    >
                      {liveLoopAutopilotSequence.statusLabel}
                    </span>
                    {#if liveLoopAutopilotSequence.orderCount > 0}
                      <span class="muted">
                        Cargo +{formatMinorCreditsCompact(liveLoopAutopilotSequence.grossProfitMinor)} before the passage · Leg 1 Cash {formatMinorCreditsCompact(liveLoopAutopilotSequence.leg1CapitalNeededMinor)}
                      </span>
                    {/if}
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveLoopAutopilotSequence.advisoryNote}</p>
                </div>
                {/if}

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Portfolio Net Worth &amp; Capital Allocation</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => openTrade("history")}>
                      Debts
                    </button>
                    <button type="button" class="ghost sm" onclick={showLocker}>
                      Locker
                    </button>
                    <button type="button" class="ghost sm" onclick={showMine}>
                      Listings
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveNetWorthAllocation.checkAccountsCommand)}>
                      Treasury
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="portfolio net worth and capital allocation ledger">
                  <div class="order-card-head">
                    <strong>Net Worth: {formatMinorCreditsCompact(liveNetWorthAllocation.netWorthMinor)}</strong>
                    <span
                      class="badge"
                      data-tone={liveNetWorthAllocation.status === "balanced" ? "ok" : liveNetWorthAllocation.status === "empty" ? "neutral" : "warn"}
                    >
                      {liveNetWorthAllocation.statusLabel}
                    </span>
                    <span class="muted">
                      Cash {formatMinorCreditsCompact(liveNetWorthAllocation.liquidCashMinor)} · Hold {formatMinorCreditsCompact(liveNetWorthAllocation.holdCargoMinor)} · Locker {formatMinorCreditsCompact(liveNetWorthAllocation.lockerCargoMinor)} · Book {formatMinorCreditsCompact(liveNetWorthAllocation.personalBookMinor)} · Debt {formatMinorCreditsCompact(liveNetWorthAllocation.liabilitiesMinor)}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveNetWorthAllocation.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Bay Repair &amp; Refit Cashflow Sequencer</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveRefitCashflowSequence.inspectBayCommand)}>
                      Inspect Bay
                    </button>
                    {#if liveRefitCashflowSequence.maxAffordableOrderCommand}
                      <button
                        type="button"
                        class={twice.armed(liveRefitCashflowSequence.maxAffordableOrderCommand) ? "sellbtn sm" : "buybtn sm"}
                        onclick={() => sendTwice(liveRefitCashflowSequence.maxAffordableOrderCommand)}
                      >
                        {twice.armed(liveRefitCashflowSequence.maxAffordableOrderCommand)
                          ? `Confirm Order (${liveRefitCashflowSequence.affordableJobCount})`
                          : `Order Funded (${liveRefitCashflowSequence.affordableJobCount})`}
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="bay repair and refit cashflow sequencer">
                  <div class="order-card-head">
                    <strong>Repair Budget ({liveRefitCashflowSequence.affordableJobCount}/{liveRefitCashflowSequence.totalJobCount})</strong>
                    <span
                      class="badge"
                      data-tone={liveRefitCashflowSequence.status === "all_funded" ? "ok" : liveRefitCashflowSequence.status === "no_quotes" ? "neutral" : "warn"}
                    >
                      {liveRefitCashflowSequence.statusLabel}
                    </span>
                    {#if liveRefitCashflowSequence.totalJobCount > 0}
                      <span class="muted">
                        Funded {formatMinorCreditsCompact(liveRefitCashflowSequence.affordableBatchCostMinor)} / Total {formatMinorCreditsCompact(liveRefitCashflowSequence.totalSequenceCostMinor)} · Left {formatMinorCreditsCompact(liveRefitCashflowSequence.remainingCashAfterAffordableMinor)}
                      </span>
                    {/if}
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveRefitCashflowSequence.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Workshop Tariff Multiplier Audit</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveWorkshopTariffAudit.inspectBayCommand)}>
                      Inspect Bay
                    </button>
                    {#if liveWorkshopTariffAudit.altWorkshopPlanCommand}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveWorkshopTariffAudit.altWorkshopPlanCommand!)}>
                        Plan Alt Workshop
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="workshop tariff multiplier auditor">
                  <div class="order-card-head">
                    <strong>Tariff Audit: {liveWorkshopTariffAudit.impliedMultiplierLabel}</strong>
                    <span
                      class="badge"
                      data-tone={liveWorkshopTariffAudit.verdict === "bargain" || liveWorkshopTariffAudit.verdict === "standard" ? "ok" : liveWorkshopTariffAudit.verdict === "undamaged" ? "neutral" : "warn"}
                    >
                      {liveWorkshopTariffAudit.verdictLabel}
                    </span>
                    {#if liveWorkshopTariffAudit.baselineTariffMinor > 0}
                      <span class="muted">
                        1.0x Base {formatMinorCreditsCompact(liveWorkshopTariffAudit.baselineTariffMinor)} (Band {formatMinorCreditsCompact(liveWorkshopTariffAudit.minBandMinor)}–{formatMinorCreditsCompact(liveWorkshopTariffAudit.maxBandMinor)})
                      </span>
                    {/if}
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveWorkshopTariffAudit.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Order-Book Depth VWAP &amp; Slippage Calculator</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => askFinance("order_depth")}>
                      Scan Depth
                    </button>
                    {#if liveMarketDepthSlippage.safeBuyQuoteCommand}
                      <button type="button" class="buybtn sm" onclick={() => onCmd(liveMarketDepthSlippage.safeBuyQuoteCommand!)}>
                        Quote Safe {Math.max(1, liveMarketDepthSlippage.lowSlippageQty)}t
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="order book depth vwap slippage calculator">
                  <div class="order-card-head">
                    <strong>{liveMarketDepthSlippage.goodSlug || "Depth Book"} Slippage</strong>
                    <span
                      class="badge"
                      data-tone={liveMarketDepthSlippage.liquidityGrade === "deep" ? "ok" : liveMarketDepthSlippage.liquidityGrade === "no_depth" ? "neutral" : "warn"}
                    >
                      {liveMarketDepthSlippage.gradeLabel}
                    </span>
                    {#if liveMarketDepthSlippage.hasDepth}
                      <span class="muted">
                        Top {formatMinorCreditsCompact(liveMarketDepthSlippage.topPriceMinor)} · VWAP {formatMinorCreditsCompact(liveMarketDepthSlippage.vwapMinor)} · Low-Slip {liveMarketDepthSlippage.lowSlippageQty}t/{liveMarketDepthSlippage.targetHoldQty}t
                      </span>
                    {/if}
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveMarketDepthSlippage.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Shipyard Hull Self-Smelt vs Buy-BOM</h4>
                  <div class="act-row">
                    {#if liveHullSelfSmelt.bestProspectorRow}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveHullSelfSmelt.bestProspectorRow!.yardQuoteCommand)}>
                        Quote Prospector
                      </button>
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveHullSelfSmelt.bestProspectorRow!.smeltMetalsCommand)}>
                        Smelt Metals ({liveHullSelfSmelt.bestProspectorRow.metalsBatches}x)
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="shipyard hull self smelt vs buy bom advisor">
                  <div class="order-card-head">
                    <strong>Self-Smelt BOM</strong>
                    <span class="badge" data-tone="neutral">
                      {liveHullSelfSmelt.statusLabel}
                    </span>
                    {#if liveHullSelfSmelt.bestProspectorRow}
                      <span class="muted">
                        Prospector: {formatMinorCreditsCompact(liveHullSelfSmelt.bestProspectorRow.buyRawOreSmeltMinor)} of ore {BEFORE_WORKS_FEE} vs {formatMinorCreditsCompact(liveHullSelfSmelt.bestProspectorRow.buyFinishedBomMinor)} BOM ({liveHullSelfSmelt.bestProspectorRow.prospectorTripsToMine} trips)
                      </span>
                    {/if}
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveHullSelfSmelt.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Workshop Recipe Throughput (cr / Work Unit)</h4>
                  <div class="act-row">
                    {#if liveWorkshopThroughput.topCraftableNow}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveWorkshopThroughput.topCraftableNow!.quoteCommand)}>
                        Quote Ready ({liveWorkshopThroughput.topCraftableNow.recipeId})
                      </button>
                    {:else if liveWorkshopThroughput.topRecipe}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveWorkshopThroughput.topRecipe!.quoteCommand)}>
                        Quote Top ({liveWorkshopThroughput.topRecipe.recipeId})
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="workshop recipe throughput optimizer">
                  <div class="order-card-head">
                    <strong>Works cr/WU ({liveWorkshopThroughput.aboveInputCount} above input cost)</strong>
                    <span
                      class="badge"
                      data-tone={liveWorkshopThroughput.status === "below_input_cost" ? "warn" : "neutral"}
                    >
                      {liveWorkshopThroughput.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveWorkshopThroughput.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Refit Module Craft-vs-Buy (16 Parts)</h4>
                  <div class="act-row">
                    {#if liveModuleCraftVsBuy.topCraftableNow}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveModuleCraftVsBuy.topCraftableNow!.quoteCommand)}>
                        Quote Ready ({liveModuleCraftVsBuy.topCraftableNow.recipeId})
                      </button>
                    {:else if liveModuleCraftVsBuy.topBuybackModule}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveModuleCraftVsBuy.topBuybackModule!.quoteCommand)}>
                        Quote Top ({liveModuleCraftVsBuy.topBuybackModule.recipeId})
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="refit module craft vs buy margin advisor">
                  <div class="order-card-head">
                    <strong>Part Manufacturing ({liveModuleCraftVsBuy.aboveInputCount}/16 above input cost)</strong>
                    <span class="badge" data-tone="neutral">
                      {liveModuleCraftVsBuy.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveModuleCraftVsBuy.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Multi-Port Fuel &amp; Stores Bunkering</h4>
                  <div class="act-row">
                    {#if liveFuelBunkering.buyFuelCommand}
                      <button type="button" class="buybtn sm" onclick={() => onCmd(liveFuelBunkering.buyFuelCommand!)}>
                        Quote Fuel
                      </button>
                    {/if}
                    {#if liveFuelBunkering.buyStoresCommand}
                      <button type="button" class="ghost sm" onclick={() => onCmd(liveFuelBunkering.buyStoresCommand!)}>
                        Quote Stores
                      </button>
                    {/if}
                    {#if liveFuelBunkering.planCheapestFuelPortCommand}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveFuelBunkering.planCheapestFuelPortCommand!)}>
                        {planLabel(liveFuelBunkering.planCheapestFuelPortCommand)}
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="multi port fuel bunkering optimizer">
                  <div class="order-card-head">
                    <strong>Fuel {liveFuelBunkering.fuelCurrentT}/{liveFuelBunkering.fuelMaxT}t · Stores {liveFuelBunkering.storesCurrentDays}/{liveFuelBunkering.storesMaxDays}d</strong>
                    <span
                      class="badge"
                      data-tone={liveFuelBunkering.verdict === "tanks_full" || liveFuelBunkering.verdict === "bunker_now" ? "ok" : "warn"}
                    >
                      {liveFuelBunkering.verdictLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveFuelBunkering.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Prospector Battery Endurance &amp; Richness ROI</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveRigBatteryEndurance.quietSoundPreviewCommand)}>
                      Quiet Sound
                    </button>
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveRigBatteryEndurance.bestMinePreviewCommand)}>
                      Preview Best Mine
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="prospector battery endurance and richness roi planner">
                  <div class="order-card-head">
                    <strong>Drill Endurance</strong>
                    <span class="badge" data-tone="ok">{liveRigBatteryEndurance.statusLabel}</span>
                    {#if liveRigBatteryEndurance.bestRichProfile}
                      <span class="muted">
                        Safe Radius {liveRigBatteryEndurance.bestRichProfile.maxSafeOneWayKm} km · Rich {(liveRigBatteryEndurance.richVsLeanSpeedupPct / 100).toFixed(1)}x Lean
                      </span>
                    {/if}
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveRigBatteryEndurance.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Relay Entanglement Manufacturing Chain</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => showDepth("relay_blank")}>
                      Blank Depth
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="relay entanglement manufacturing advisor">
                  <div class="order-card-head">
                    <strong>Relay Chain (48 + 120 WU)</strong>
                    <span
                      class="badge"
                      data-tone={liveRelayManufacturing.status === "ready_to_craft" ? "ok" : liveRelayManufacturing.status === "buy_inputs" ? "neutral" : "warn"}
                    >
                      {liveRelayManufacturing.statusLabel}
                    </span>
                    <span class="muted">
                      Blank BOM {formatMinorCreditsCompact(liveRelayManufacturing.blankCraftInputMinor)} · Pair {formatMinorCreditsCompact(liveRelayManufacturing.pairTotalChainInputMinor)}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveRelayManufacturing.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Rig Lease vs Shipyard Build</h4>
                  <div class="act-row">
                    {#if liveRigLeaseVsBuild.prospectorRow}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveRigLeaseVsBuild.prospectorRow!.leasePreviewCommand)}>
                        Preview Lease
                      </button>
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveRigLeaseVsBuild.prospectorRow!.yardQuoteCommand)}>
                        Quote Build
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="rig lease vs shipyard build advisor">
                  <div class="order-card-head">
                    <strong>Rig CapEx vs Lease</strong>
                    <span class="badge" data-tone="neutral">
                      {liveRigLeaseVsBuild.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveRigLeaseVsBuild.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Instant Bid vs Personal Ask Break-Even (5% Fee + Co-op)</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={showMine}>
                      My Listings
                    </button>
                    {#if liveBidVsAskProceeds.topPostAskRow}
                      <button type="button" class="buybtn sm" onclick={() => showDepth(liveBidVsAskProceeds.topPostAskRow!.goodSlug)}>
                        Depth ({liveBidVsAskProceeds.topPostAskRow.goodSlug})
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="instant bid vs personal ask net proceeds calculator">
                  <div class="order-card-head">
                    <strong>Sale Execution</strong>
                    <span
                      class="badge"
                      data-tone={liveBidVsAskProceeds.status === "post_ask_edge" ? "ok" : liveBidVsAskProceeds.status === "hit_bids" ? "warn" : "neutral"}
                    >
                      {liveBidVsAskProceeds.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveBidVsAskProceeds.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Polity Customs, Transit &amp; Import Duty Auditor</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(livePolityCustomsDuty.checkTerritoryCommand)}>
                      Territory
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(livePolityCustomsDuty.checkLawCommand)}>
                      Law Receipts
                    </button>
                    {#if livePolityCustomsDuty.strategicOreQty > 0}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(livePolityCustomsDuty.checkLicenseCommand)}>
                        License
                      </button>
                      <button type="button" class="ghost sm" onclick={() => runQuery(livePolityCustomsDuty.checkClaimsCommand)}>
                        Claims
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="polity customs transit and import duty auditor">
                  <div class="order-card-head">
                    <strong>Customs Exposure</strong>
                    <span
                      class="badge"
                      data-tone={livePolityCustomsDuty.status === "restricted_risk" ? "danger" : livePolityCustomsDuty.status === "duty_exposure" ? "warn" : "ok"}
                    >
                      {livePolityCustomsDuty.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{livePolityCustomsDuty.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Emergency Stockout &amp; Orbital Reach Premium Scanner</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveEmergencyReachPremium.checkChartCommand)}>
                      Sky Chart
                    </button>
                    <button type="button" class="ghost sm" onclick={() => app.tacsim.requestPortTrade()}>
                      Bulletins
                    </button>
                    {#if liveEmergencyReachPremium.topOpportunity?.planRouteCommand}
                      <button
                        type="button"
                        class="buybtn sm"
                        onclick={() => runQuery(liveEmergencyReachPremium.topOpportunity!.planRouteCommand)}
                      >
                        Plan ({liveEmergencyReachPremium.topOpportunity.portId})
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="emergency stockout and orbital reach premium scanner">
                  <div class="order-card-head">
                    <strong>Reach Spikes</strong>
                    <span
                      class="badge"
                      data-tone={liveEmergencyReachPremium.status === "emergency_spike" ? "ok" : liveEmergencyReachPremium.status === "elevated_reach" ? "warn" : "neutral"}
                    >
                      {liveEmergencyReachPremium.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveEmergencyReachPremium.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Vendor Mill Ore Intake &amp; Daily Quota Tracker</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveVendorOreIntake.checkVendorsCommand)}>
                      Vendors
                    </button>
                    {#if liveVendorOreIntake.topAttentionRow}
                      <button type="button" class="ghost sm" onclick={() => showDepth(liveVendorOreIntake.topAttentionRow!.oreSlug, liveVendorOreIntake.topAttentionRow!.depthVenue)}>
                        Depth ({liveVendorOreIntake.topAttentionRow.oreSlug})
                      </button>
                      {#if liveVendorOreIntake.topAttentionRow.worksQuoteCommand}
                        <button type="button" class="buybtn sm" onclick={() => runQuery(liveVendorOreIntake.topAttentionRow!.worksQuoteCommand)}>
                          Refine ({liveVendorOreIntake.topAttentionRow.worksRecipeId})
                        </button>
                      {/if}
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="vendor mill ore intake and daily quota tracker">
                  <div class="order-card-head">
                    <strong>Ore Intake Quotas</strong>
                    <span
                      class="badge"
                      data-tone={liveVendorOreIntake.status === "overflow_blocked" ? "danger" : liveVendorOreIntake.status === "intake_tight" ? "warn" : "ok"}
                    >
                      {liveVendorOreIntake.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveVendorOreIntake.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Space Hull Ordnance &amp; Defensive Screen Readiness</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSpaceOrdnanceReadiness.inspectBayCommand)}>
                      Bay Ship
                    </button>
                    {#if liveSpaceOrdnanceReadiness.topBuyPreviewCommand}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveSpaceOrdnanceReadiness.topBuyPreviewCommand)}>
                        Preview Buy
                      </button>
                    {/if}
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveSpaceOrdnanceReadiness.topCraftQuoteCommand)}>
                      Quote Works
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="space hull ordnance and defensive screen readiness planner">
                  <div class="order-card-head">
                    <strong>{liveSpaceOrdnanceReadiness.fitLabel}</strong>
                    <span
                      class="badge"
                      data-tone={liveSpaceOrdnanceReadiness.status === "reload_ready" ? "ok" : "warn"}
                    >
                      {liveSpaceOrdnanceReadiness.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveSpaceOrdnanceReadiness.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Orbital Asteroid Cluster &amp; Bloom-Heat Planner</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveOrbitalClusterMining.mineStatusCommand)}>
                      Mine Status
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveOrbitalClusterMining.minePingCommand)}>
                      Ping Rocks
                    </button>
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveOrbitalClusterMining.topAutopilotCommand)}>
                      Autopilot ({liveOrbitalClusterMining.bestStrategicCluster?.clusterId ?? "ceres_halo"})
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="orbital asteroid cluster and bloom heat yield planner">
                  <div class="order-card-head">
                    <strong>Orbital Clusters</strong>
                    <span
                      class="badge"
                      data-tone={liveOrbitalClusterMining.status === "prospector_ready" ? "ok" : "warn"}
                    >
                      {liveOrbitalClusterMining.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveOrbitalClusterMining.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Refit Power-Plant &amp; Mind Core Budget Matrix</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveRefitPlantAndCore.coreShopCommand)}>
                      Core Shop
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveRefitPlantAndCore.inspectBayCommand)}>
                      Bay Ship
                    </button>
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveRefitPlantAndCore.topPlantQuoteCommand)}>
                      Quote Plant
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="refit power plant and mind core compatibility matrix">
                  <div class="order-card-head">
                    <strong>Plants &amp; Cores</strong>
                    <span
                      class="badge"
                      data-tone="neutral"
                    >
                      {liveRefitPlantAndCore.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveRefitPlantAndCore.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>NPC Hauler Competition &amp; Lane Margin Radar</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveNpcHaulerCompetition.refreshMarketCommand)}>
                      Market
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveNpcHaulerCompetition.checkChartCommand)}>
                      Chart
                    </button>
                    {#if liveNpcHaulerCompetition.topPlanCommand}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveNpcHaulerCompetition.topPlanCommand)}>
                        Plan Route
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="npc hauler competition and lane margin radar">
                  <div class="order-card-head">
                    <strong>Vesta Hauler Radar</strong>
                    <span
                      class="badge"
                      data-tone={liveNpcHaulerCompetition.status === "player_niche_open" ? "ok" : liveNpcHaulerCompetition.status === "npc_front_run_alert" ? "warn" : "neutral"}
                    >
                      {liveNpcHaulerCompetition.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveNpcHaulerCompetition.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Facility Ownership Upkeep &amp; Mothball Reserve</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveFacilityUpkeepOwnership.listAccountsCommand)}>
                      Accounts
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="facility ownership daily upkeep and mothball reserve calculator">
                  <div class="order-card-head">
                    <strong>Facility Burn &amp; Reserve</strong>
                    <span
                      class="badge"
                      data-tone={liveFacilityUpkeepOwnership.status === "reserve_funded" ? "ok" : "warn"}
                    >
                      {liveFacilityUpkeepOwnership.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveFacilityUpkeepOwnership.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Surface Mining Site Directory &amp; Bonded Paper Planner</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSurfaceMiningSites.checkClaimsCommand)}>
                      Claims
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSurfaceMiningSites.checkLicenseCommand)}>
                      License
                    </button>
                    {#if liveSurfaceMiningSites.recommendedPlanCommand}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveSurfaceMiningSites.recommendedPlanCommand)}>
                        Plan ({liveSurfaceMiningSites.recommendedSite?.portWord})
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="surface mining site directory and bonded paper planner">
                  <div class="order-card-head">
                    <strong>7 Surface Sites</strong>
                    <span
                      class="badge"
                      data-tone={liveSurfaceMiningSites.status === "bonded_tier_ready" ? "ok" : liveSurfaceMiningSites.status === "open_claim_ready" ? "warn" : "neutral"}
                    >
                      {liveSurfaceMiningSites.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveSurfaceMiningSites.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Player-to-Player Hull Resale Admission Checklist</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveHullResaleReadiness.listAssetsCommand)}>
                      Assets
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveHullResaleReadiness.inspectBayCommand)}>
                      Bay Ship
                    </button>
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveHullResaleReadiness.checkCoreCommand)}>
                      Core Check
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="player to player hull resale readiness checklist">
                  <div class="order-card-head">
                    <strong>Hull Resale Gates</strong>
                    <span
                      class="badge"
                      data-tone={liveHullResaleReadiness.status === "ready_to_price" ? "ok" : "danger"}
                    >
                      {liveHullResaleReadiness.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveHullResaleReadiness.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>System Export Faucet &amp; Permanent Demand Sinks</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveExportFaucetSinks.refreshMarketCommand)}>
                      Market
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveExportFaucetSinks.checkChartCommand)}>
                      Chart
                    </button>
                    {#if liveExportFaucetSinks.topPlanCommand}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveExportFaucetSinks.topPlanCommand)}>
                        Plan Sink
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="system export faucet and permanent consumer demand sinks">
                  <div class="order-card-head">
                    <strong>Export Faucet Sinks</strong>
                    <span
                      class="badge"
                      data-tone={liveExportFaucetSinks.status === "stowed_sink_match" ? "ok" : "neutral"}
                    >
                      {liveExportFaucetSinks.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveExportFaucetSinks.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Surface Landing TWR &amp; Throttle Fuel Optimizer</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveLandingTwrThrottle.checkChartCommand)}>
                      Chart
                    </button>
                    {#if liveLandingTwrThrottle.planCeresSafeCommand}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveLandingTwrThrottle.planCeresSafeCommand)}>
                        Ceres Safe ({liveLandingTwrThrottle.ceresMinThrottlePermille}‰)
                      </button>
                    {/if}
                    {#if liveLandingTwrThrottle.planEcoOrbitalCommand}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveLandingTwrThrottle.planEcoOrbitalCommand)}>
                        Eco 250‰
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="surface landing twr and brachistochrone throttle fuel optimizer">
                  <div class="order-card-head">
                    <strong>Landing TWR &amp; Throttle</strong>
                    <span
                      class="badge"
                      data-tone={liveLandingTwrThrottle.status === "heavy_throttle_floor" ? "warn" : "ok"}
                    >
                      {liveLandingTwrThrottle.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveLandingTwrThrottle.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Entanglement Relay Service Tariff &amp; Payback</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveRelayServiceTariff.relayPairCommand)}>
                      Relay Pairs
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveRelayServiceTariff.relayStockCommand)}>
                      Relay Stock
                    </button>
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveRelayServiceTariff.relayFleetCommand)}>
                      Relay Fleet
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="entanglement relay service tariff and payback advisor">
                  <div class="order-card-head">
                    <strong>Relay Tariff ROI</strong>
                    <span
                      class="badge"
                      data-tone="neutral"
                    >
                      {liveRelayServiceTariff.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveRelayServiceTariff.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Passenger Cabin Berth &amp; Provisions Margin</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(livePassengerBerthEconomics.checkPassageCommand)}>
                      Passages
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(livePassengerBerthEconomics.checkShipCommand)}>
                      Ship Berths
                    </button>
                    {#if livePassengerBerthEconomics.buyProvisionsPreviewCommand}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(livePassengerBerthEconomics.buyProvisionsPreviewCommand)}>
                        Top Up Stores
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="passenger cabin berth and provisions margin advisor">
                  <div class="order-card-head">
                    <strong>Passenger Cabin</strong>
                    <span
                      class="badge"
                      data-tone={livePassengerBerthEconomics.status === "local_traveler_ready" ? "ok" : livePassengerBerthEconomics.status === "top_up_provisions" ? "warn" : "neutral"}
                    >
                      {livePassengerBerthEconomics.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{livePassengerBerthEconomics.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Surface Sortie Crew &amp; Tender Support Roster</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSortieCrewSupport.checkCrewCommand)}>
                      Crew Terms
                    </button>
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveSortieCrewSupport.checkTvCommand)}>
                      Rig Status
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="surface sortie crew and tender support roster advisor">
                  <div class="order-card-head">
                    <strong>Sortie Crew &amp; TVs</strong>
                    <span
                      class="badge"
                      data-tone={liveSortieCrewSupport.status === "ceres_full_support_ready" ? "ok" : liveSortieCrewSupport.status === "ceres_crew_ready" ? "warn" : "neutral"}
                    >
                      {liveSortieCrewSupport.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveSortieCrewSupport.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Port Release Reserve, Locker Arrears &amp; Workshop Tariffs</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(livePortServicesRelease.checkBayCommand)}>
                      Inspect Bay
                    </button>
                    <button type="button" class="ghost sm" onclick={showLocker}>
                      Locker Rent
                    </button>
                    {#if livePortServicesRelease.planWorkshopPortCommand}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(livePortServicesRelease.planWorkshopPortCommand)}>
                        {planLabel(livePortServicesRelease.planWorkshopPortCommand)}
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="port release fee locker arrears and workshop tariff advisor">
                  <div class="order-card-head">
                    <strong>Port Services &amp; Tariffs</strong>
                    <span
                      class="badge"
                      data-tone={livePortServicesRelease.status === "services_covered" ? "ok" : livePortServicesRelease.status === "arrears_or_reserve_short" ? "danger" : "warn"}
                    >
                      {livePortServicesRelease.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{livePortServicesRelease.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Ground Combat Munitions &amp; Works Craft Estimator</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveGroundMunitionsRefit.quoteWorksCommand)}>
                      Quote Works
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveGroundMunitionsRefit.checkMarketCommand)}>
                      Ammo Market
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveGroundMunitionsRefit.checkBayCommand)}>
                      Inspect Bay
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="ground combat munitions and works craft estimator">
                  <div class="order-card-head">
                    <strong>Ground Munitions</strong>
                    <span
                      class="badge"
                      data-tone={liveGroundMunitionsRefit.status === "stowed_ready" ? "ok" : "warn"}
                    >
                      {liveGroundMunitionsRefit.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveGroundMunitionsRefit.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Co-op Charter Dormancy &amp; Release Forfeit Guard</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveCoopDormancyGuard.checkCoopCommand)}>
                      Co-op Desk
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveCoopDormancyGuard.checkOrdersCommand)}>
                      Ship Orders
                    </button>
                    {#if liveCoopDormancyGuard.planCeresCommand}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveCoopDormancyGuard.planCeresCommand)}>
                        Plan Ceres
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="co-op charter dormancy and release forfeit guard">
                  <div class="order-card-head">
                    <strong>Charter Recall Guard</strong>
                    <span
                      class="badge"
                      data-tone={liveCoopDormancyGuard.status === "graduated_or_owned" || liveCoopDormancyGuard.status === "release_ready_low_forfeit" ? "ok" : liveCoopDormancyGuard.status === "no_active_charter" ? "neutral" : "warn"}
                    >
                      {liveCoopDormancyGuard.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveCoopDormancyGuard.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Multi-Port Process Mill Feedstock Arbitrage</h4>
                  <div class="act-row">
                    {#if liveProcessMillFeedstock.planBestMillCommand}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveProcessMillFeedstock.planBestMillCommand)}>
                        Plan Mill Run
                      </button>
                    {/if}
                    <button type="button" class="ghost sm" onclick={() => showDepth(liveProcessMillFeedstock.depthGood)}>
                      Feedstock Depth
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveProcessMillFeedstock.checkMarketCommand)}>
                      Market
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="multi-port process mill feedstock arbitrage advisor">
                  <div class="order-card-head">
                    <strong>Process Mill Arbitrage</strong>
                    <span
                      class="badge"
                      data-tone={liveProcessMillFeedstock.status === "stowed_mill_match" ? "ok" : "neutral"}
                    >
                      {liveProcessMillFeedstock.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveProcessMillFeedstock.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Sensor &amp; EW Refit Pod Comparison</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveSensorEwRefit.quoteTopPodCommand)}>
                      Quote Top Pod
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSensorEwRefit.checkBayCommand)}>
                      Inspect Bay
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSensorEwRefit.checkVendorsCommand)}>
                      Buyback Desk
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="sensor and ew refit pod comparison advisor">
                  <div class="order-card-head">
                    <strong>Sensor &amp; EW Pods</strong>
                    <span
                      class="badge"
                      data-tone={liveSensorEwRefit.status === "stowed_pods_liquidate" ? "ok" : "warn"}
                    >
                      {liveSensorEwRefit.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveSensorEwRefit.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Bulk Cargo Density Cube-Out vs Weigh-Out Optimizer</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveCargoDensityCubeOut.checkShipCommand)}>
                      Hold Limits
                    </button>
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveCargoDensityCubeOut.checkMarketCommand)}>
                      Pair Market
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveCargoDensityCubeOut.checkChartCommand)}>
                      Chart
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="bulk cargo density cube-out vs weigh-out optimizer">
                  <div class="order-card-head">
                    <strong>Hold Density Optimizer</strong>
                    <span
                      class="badge"
                      data-tone={liveCargoDensityCubeOut.status === "hold_balanced" || liveCargoDensityCubeOut.status === "empty_pairing_ready" ? "ok" : "warn"}
                    >
                      {liveCargoDensityCubeOut.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveCargoDensityCubeOut.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Heavy Recovery &amp; Salvage Fleet Comparison</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveHeavyRecoveryFleet.checkSalvageCommand)}>
                      Salvage Desk
                    </button>
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveHeavyRecoveryFleet.quoteCrawlerCommand)}>
                      Quote Crawler
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveHeavyRecoveryFleet.checkTvCommand)}>
                      Rig Leases
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="heavy recovery and salvage fleet comparison advisor">
                  <div class="order-card-head">
                    <strong>Recovery Fleet</strong>
                    <span
                      class="badge"
                      data-tone="neutral"
                    >
                      {liveHeavyRecoveryFleet.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveHeavyRecoveryFleet.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Workshop Labor Tariff Schedule &amp; Rebuild Estimator</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveWorkshopLaborSchedule.inspectBayCommand)}>
                      Inspect Bay
                    </button>
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveWorkshopLaborSchedule.quoteBayCommand)}>
                      Quote Work
                    </button>
                    {#if liveWorkshopLaborSchedule.planWorkshopCommand}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveWorkshopLaborSchedule.planWorkshopCommand)}>
                        {planLabel(liveWorkshopLaborSchedule.planWorkshopCommand)}
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="workshop labor tariff schedule and rebuild estimator">
                  <div class="order-card-head">
                    <strong>Workshop Labor Schedule</strong>
                    <span
                      class="badge"
                      data-tone={liveWorkshopLaborSchedule.status === "tariff_reference_ready" ? "ok" : "warn"}
                    >
                      {liveWorkshopLaborSchedule.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveWorkshopLaborSchedule.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Governed Core Integration &amp; Monthly Die Quota</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveGovernedCoreDieChain.checkCoreCommand)}>
                      Core Shop
                    </button>
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveGovernedCoreDieChain.quoteModuleCommand)}>
                      Quote Module
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveGovernedCoreDieChain.checkMindsCommand)}>
                      Mind Market
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="governed core integration and monthly die quota advisor">
                  <div class="order-card-head">
                    <strong>Governed Core Quotas</strong>
                    <span
                      class="badge"
                      data-tone={liveGovernedCoreDieChain.status === "class_iii_funded" || liveGovernedCoreDieChain.status === "class_ii_funded" ? "ok" : liveGovernedCoreDieChain.status === "class_i_funded" ? "warn" : "neutral"}
                    >
                      {liveGovernedCoreDieChain.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveGovernedCoreDieChain.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Surface Raider Threat &amp; Raid Director Trigger</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSurfaceRaiderThreat.checkGroundChartCommand)}>
                      Ground Chart
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSurfaceRaiderThreat.checkTvCommand)}>
                      Rig Fleet
                    </button>
                    {#if liveSurfaceRaiderThreat.planSafeSiteCommand}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveSurfaceRaiderThreat.planSafeSiteCommand)}>
                        {planLabel(liveSurfaceRaiderThreat.planSafeSiteCommand)}
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="surface raider threat and raid director trigger advisor">
                  <div class="order-card-head">
                    <strong>Surface Raider Intel</strong>
                    <span
                      class="badge"
                      data-tone={liveSurfaceRaiderThreat.status === "at_raided_site" ? "danger" : liveSurfaceRaiderThreat.status === "safe_mining_site" ? "ok" : "warn"}
                    >
                      {liveSurfaceRaiderThreat.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveSurfaceRaiderThreat.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Core Drill Richness &amp; Survey Mast Energy Planner</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveCoreDrillMastEnergy.checkTvCommand)}>
                      Rig Battery
                    </button>
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveCoreDrillMastEnergy.checkSurveyCommand)}>
                      Surveys
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveCoreDrillMastEnergy.checkGroundChartCommand)}>
                      Ground Chart
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="core drill richness and survey mast energy planner">
                  <div class="order-card-head">
                    <strong>Drill &amp; Mast Energy</strong>
                    <span class="badge" data-tone="ok">
                      {liveCoreDrillMastEnergy.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveCoreDrillMastEnergy.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Space Interdiction Threat &amp; Kirkwood Route Advisor</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSpaceInterdictionThreat.checkChartCommand)}>
                      Sky Chart
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSpaceInterdictionThreat.checkShipCommand)}>
                      Ship Fit
                    </button>
                    {#if liveSpaceInterdictionThreat.planDirectCommand}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveSpaceInterdictionThreat.planDirectCommand)}>
                        {planLabel(liveSpaceInterdictionThreat.planDirectCommand)}
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="space interdiction threat and kirkwood route advisor">
                  <div class="order-card-head">
                    <strong>Space Threat &amp; Route</strong>
                    <span
                      class="badge"
                      data-tone={liveSpaceInterdictionThreat.status === "kirkwood_exposure" ? "danger" : liveSpaceInterdictionThreat.status === "direct_recommended" ? "ok" : "warn"}
                    >
                      {liveSpaceInterdictionThreat.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveSpaceInterdictionThreat.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Shipyard Light vs Heavy Hull Commission Scheduler</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveShipyardHullCommission.quoteBestHullCommand)}>
                      Quote Hull
                    </button>
                    <button type="button" class="ghost sm" onclick={() => showDepth("structural_alloys")}>
                      Alloys Book
                    </button>
                    {#if liveShipyardHullCommission.planHeavyYardCommand}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveShipyardHullCommission.planHeavyYardCommand)}>
                        {planLabel(liveShipyardHullCommission.planHeavyYardCommand)}
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="shipyard light vs heavy hull commission scheduler">
                  <div class="order-card-head">
                    <strong>Hull Commission Queue</strong>
                    <span
                      class="badge"
                      data-tone={liveShipyardHullCommission.status === "heavy_yard_ready" ? "ok" : liveShipyardHullCommission.status === "light_yard_only" ? "warn" : "danger"}
                    >
                      {liveShipyardHullCommission.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveShipyardHullCommission.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Ground Weapon Mount Craft-vs-Buyback &amp; Beam Refit</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveGroundWeaponMountCraft.quoteTopMarginCommand)}>
                      Quote Top Mount
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveGroundWeaponMountCraft.quoteLaserMountCommand)}>
                      Quote Laser
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveGroundWeaponMountCraft.checkBayCommand)}>
                      Check Bay
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="ground weapon mount craft vs buyback and beam refit advisor">
                  <div class="order-card-head">
                    <strong>Weapon Mount Economics</strong>
                    <span class="badge" data-tone="neutral">
                      {liveGroundWeaponMountCraft.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveGroundWeaponMountCraft.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Interplanetary Corridor Matrix &amp; Provisions Endurance</h4>
                  <div class="act-row">
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveInterplanetaryCorridors.checkChartCommand)}>
                      Sky Chart
                    </button>
                    {#if liveInterplanetaryCorridors.planCoreLegCommand}
                      <button type="button" class="buybtn sm" onclick={() => runQuery(liveInterplanetaryCorridors.planCoreLegCommand)}>
                        {planLabel(liveInterplanetaryCorridors.planCoreLegCommand)}
                      </button>
                    {/if}
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveInterplanetaryCorridors.checkShipCommand)}>
                      Ship Stores
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="interplanetary corridor matrix and provisions endurance planner">
                  <div class="order-card-head">
                    <strong>Corridor Endurance</strong>
                    <span
                      class="badge"
                      data-tone={liveInterplanetaryCorridors.status === "stores_deep_ready" ? "ok" : liveInterplanetaryCorridors.status === "stores_low" ? "danger" : "warn"}
                    >
                      {liveInterplanetaryCorridors.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveInterplanetaryCorridors.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Two-Stage Entanglement Relay Chain &amp; Exchange Coverage</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveTwoStageRelayChain.checkRelayPairCommand)}>
                      Relay Pairs
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveTwoStageRelayChain.checkRelayStockCommand)}>
                      Relay Stock
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveTwoStageRelayChain.checkRelayFleetCommand)}>
                      Relay Fleet
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="two-stage entanglement relay chain and exchange coverage planner">
                  <div class="order-card-head">
                    <strong>Relay Foundry Chain</strong>
                    <span class="badge" data-tone={liveTwoStageRelayChain.atLunaFoundry ? "ok" : "warn"}>
                      {liveTwoStageRelayChain.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveTwoStageRelayChain.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Power Plant Works Production &amp; Refit Economics</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(livePowerPlantWorks.quoteTopPlantCommand)}>
                      Quote Top Plant
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(livePowerPlantWorks.quoteVehiclePlantCommand)}>
                      Quote Vehicle
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(livePowerPlantWorks.checkBayCommand)}>
                      Check Bay
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="power plant works production and refit economics advisor">
                  <div class="order-card-head">
                    <strong>Power Plant Economics</strong>
                    <span class="badge" data-tone="neutral">
                      {livePowerPlantWorks.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{livePowerPlantWorks.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Space Ordnance Works Production &amp; Reload Estimator</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveSpaceOrdnanceWorks.quotePdBoxCommand)}>
                      Quote PD Boxes
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSpaceOrdnanceWorks.quoteTorpedoCommand)}>
                      Quote Torpedoes
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSpaceOrdnanceWorks.checkBayCommand)}>
                      Check Bay
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="space ordnance works production and reload cost estimator">
                  <div class="order-card-head">
                    <strong>Space Ordnance Works</strong>
                    <span class="badge" data-tone="neutral">
                      {liveSpaceOrdnanceWorks.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveSpaceOrdnanceWorks.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Corridor Passenger Fares &amp; Follow-Up Directory</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveCorridorPassengers.checkPassageCommand)}>
                      Passage Desk
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveCorridorPassengers.checkQuestCommand)}>
                      Quest Log
                    </button>
                    {#if liveCorridorPassengers.planPassageLegCommand}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveCorridorPassengers.planPassageLegCommand)}>
                        {planLabel(liveCorridorPassengers.planPassageLegCommand)}
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="order-card" aria-label="corridor passenger fares and follow-up opportunity directory">
                  <div class="order-card-head">
                    <strong>Passenger Opportunities</strong>
                    <span class="badge" data-tone={liveCorridorPassengers.localTraveler ? "ok" : "warn"}>
                      {liveCorridorPassengers.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveCorridorPassengers.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Dray-P Vehicle Bay Fit &amp; Surface Sortie Pairings</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveDrayPBayPairings.checkTvCommand)}>
                      Rig Fleet
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveDrayPBayPairings.checkShipCommand)}>
                      Ship Bay
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveDrayPBayPairings.checkCoopCommand)}>
                      Co-op Refit
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="dray-p vehicle bay fit and surface sortie pairing planner">
                  <div class="order-card-head">
                    <strong>Vehicle Bay Pairings</strong>
                    <span class="badge" data-tone={liveDrayPBayPairings.isDrayP ? "ok" : "warn"}>
                      {liveDrayPBayPairings.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveDrayPBayPairings.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Outer-System Grand Arbitrage &amp; Concord Relief Planner</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveOuterSystemArbitrage.checkMarketCommand)}>
                      Market
                    </button>
                    {#if liveOuterSystemArbitrage.planTopRunCommand}
                      <button type="button" class="ghost sm" onclick={() => runQuery(liveOuterSystemArbitrage.planTopRunCommand)}>
                        {planLabel(liveOuterSystemArbitrage.planTopRunCommand)}
                      </button>
                    {/if}
                    <button type="button" class="ghost sm" onclick={() => showDepth("instrument_boards")}>
                      Boards Depth
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="outer-system grand arbitrage and concord relief planner">
                  <div class="order-card-head">
                    <strong>Outer-System Arbitrage</strong>
                    <span class="badge" data-tone="ok">
                      {liveOuterSystemArbitrage.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveOuterSystemArbitrage.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Five-Port Bunkering, Provisions &amp; Emergency Scarcity Atlas</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveFivePortPriceAtlas.checkMarketVendorsCommand)}>
                      Port Vendors
                    </button>
                    <button type="button" class="ghost sm" onclick={() => showDepth("propellant")}>
                      Fuel Depth
                    </button>
                    <button type="button" class="ghost sm" onclick={() => showDepth("provisions")}>
                      Stores Depth
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="five-port bunkering provisions and emergency scarcity atlas">
                  <div class="order-card-head">
                    <strong>Port Price Atlas</strong>
                    <span class="badge" data-tone={liveFivePortPriceAtlas.status === "titan_provisions_premium" ? "warn" : "ok"}>
                      {liveFivePortPriceAtlas.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveFivePortPriceAtlas.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Slack Line Persistent Crew Hiring &amp; Duty Scope Directory</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveSlackLineCrew.checkSortieCrewCommand)}>
                      Crew Offers
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSlackLineCrew.checkTvCommand)}>
                      Rig Fleet
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="slack line persistent crew hiring and duty scope directory">
                  <div class="order-card-head">
                    <strong>Slack Line Crew</strong>
                    <span class="badge" data-tone={liveSlackLineCrew.atCeresSlackLinePort ? "ok" : "warn"}>
                      {liveSlackLineCrew.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveSlackLineCrew.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Space Combat Mount Performance &amp; Point-Defense Screen Planner</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveSpaceCombatScreen.checkShipCommand)}>
                      Ship Fit
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSpaceCombatScreen.quotePdBoxCommand)}>
                      Quote PD Box
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSpaceCombatScreen.quoteTorpedoCommand)}>
                      Quote Torpedo
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="space combat mount performance and point-defense screen planner">
                  <div class="order-card-head">
                    <strong>Space PD Screen</strong>
                    <span class="badge" data-tone={liveSpaceCombatScreen.status === "warship_screen_sealed" ? "ok" : "warn"}>
                      {liveSpaceCombatScreen.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveSpaceCombatScreen.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Six-Port Institutional Liquidity &amp; Buyer Solvency Atlas</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(livePortOrgLiquidity.checkMarketCommand)}>
                      Market
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(livePortOrgLiquidity.checkVendorsCommand)}>
                      Vendors
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(livePortOrgLiquidity.checkChartCommand)}>
                      Chart
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="six-port institutional liquidity and buyer solvency atlas">
                  <div class="order-card-head">
                    <strong>Port Buyer Liquidity</strong>
                    <span class="badge" data-tone={livePortOrgLiquidity.status === "shallow_buyer_warning" ? "warn" : "ok"}>
                      {livePortOrgLiquidity.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{livePortOrgLiquidity.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Six-Port Signatory, Official &amp; Lounge NPC Directory</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveSixPortCast.checkVendorsCommand)}>
                      Port Desks
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSixPortCast.checkQuestCommand)}>
                      Quests
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSixPortCast.checkPassageCommand)}>
                      Passage
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="six-port signatory official and lounge npc directory">
                  <div class="order-card-head">
                    <strong>Port Staff Directory</strong>
                    <span class="badge" data-tone="ok">
                      {liveSixPortCast.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveSixPortCast.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Outer Solar System Bodies &amp; Frontier Belt Gravity Atlas</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveOuterSystemBodies.checkChartCommand)}>
                      Chart
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveOuterSystemBodies.checkShipCommand)}>
                      Ship
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveOuterSystemBodies.checkSurveyCommand)}>
                      Survey
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="outer solar system bodies and frontier belt gravity atlas">
                  <div class="order-card-head">
                    <strong>Outer System Gravity</strong>
                    <span class="badge" data-tone={liveOuterSystemBodies.status === "outer_moons_landable" ? "ok" : "warn"}>
                      {liveOuterSystemBodies.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveOuterSystemBodies.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Ship Interior Compartments, Berths &amp; Stowage Layout Atlas</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveShipInteriorAndStowage.checkShipCommand)}>
                      Ship
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveShipInteriorAndStowage.checkBayCommand)}>
                      Ship Bay
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveShipInteriorAndStowage.checkPassageCommand)}>
                      Passage
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="ship interior compartments berths and stowage layout atlas">
                  <div class="order-card-head">
                    <strong>Ship Interior &amp; Holds</strong>
                    <span class="badge" data-tone="ok">
                      {liveShipInteriorAndStowage.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveShipInteriorAndStowage.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Bay Workshop Labor Tariff &amp; Repair/Refit Schedule</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveWorkshopLaborTariff.checkBayCommand)}>
                      Ship Bay
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveWorkshopLaborTariff.quoteBayCommand)}>
                      Bay Quote
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveWorkshopLaborTariff.checkMarketCommand)}>
                      Market
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="bay workshop labor tariff and repair refit schedule">
                  <div class="order-card-head">
                    <strong>Workshop Labor Tariff</strong>
                    <span class="badge" data-tone={liveWorkshopLaborTariff.status === "base_rate_workshop" ? "ok" : "warn"}>
                      {liveWorkshopLaborTariff.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveWorkshopLaborTariff.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>Malapert Relay Trunk Network &amp; Station Room Coverage Atlas</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveRelayTrunkCoverage.checkRelayPairCommand)}>
                      Relay Pair
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveRelayTrunkCoverage.checkRelayFleetCommand)}>
                      Relay Fleet
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveRelayTrunkCoverage.checkChartCommand)}>
                      Chart
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="malapert relay trunk network and station room coverage atlas">
                  <div class="order-card-head">
                    <strong>Relay Trunk Coverage</strong>
                    <span class="badge" data-tone={liveRelayTrunkCoverage.status === "covered_by_fixed_trunk" ? "ok" : "warn"}>
                      {liveRelayTrunkCoverage.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveRelayTrunkCoverage.advisoryNote}</p>
                </div>

                <div class="card-section-head" style="margin-top: 0.7rem;">
                  <h4>6-DOF Space RCS Maneuvering &amp; Ordnance Magazine Budget Atlas</h4>
                  <div class="act-row">
                    <button type="button" class="buybtn sm" onclick={() => runQuery(liveSpaceRcsAndMagazines.checkShipCommand)}>
                      Ship
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSpaceRcsAndMagazines.checkBayCommand)}>
                      Ship Bay
                    </button>
                    <button type="button" class="ghost sm" onclick={() => runQuery(liveSpaceRcsAndMagazines.checkMarketCommand)}>
                      Market
                    </button>
                  </div>
                </div>
                <div class="order-card" aria-label="6-dof space rcs maneuvering and ordnance magazine budget atlas">
                  <div class="order-card-head">
                    <strong>Space RCS &amp; Magazines</strong>
                    <span class="badge" data-tone="ok">
                      {liveSpaceRcsAndMagazines.statusLabel}
                    </span>
                  </div>
                  <p class="muted" style="margin: 0.25rem 0 0;">{liveSpaceRcsAndMagazines.advisoryNote}</p>
                </div>

              </section>
            {/if}

            {#if parsedBayReport.hasReport}
              <!-- The reply to an order or a berth names no hull, and then no button here acts on the default one. -->
              {@const bayTarget = parsedBayReport.hullRef ?? ""}
              {@const selectiveBayCmd = buildBaySelectiveOrderCommand(bayTarget, selectedBayWorkTokens)}
              {@const fullService = buildBayBulkOrder(parsedBayReport, bayTarget)}
              {@const fullServiceCmd = buildQuotedBayOrder(parsedBayReport)}
              {@const rebuildReplace = buildBayBulkOrder(parsedBayReport, bayTarget, ["rebuild", "replace"])}
              {@const rearm = buildQuotedBayOrder(parsedBayReport, ["rearm"])}
              {@const repairArmor = buildQuotedBayOrder(parsedBayReport, ["armor"])}
              {@const mendUnjam = buildQuotedBayOrder(parsedBayReport, ["mend", "unjam"])}
              {@const bayBerthCmd = buildBayBerthCommand(bayTarget)}
              {@const bayStowCmd = buildBayStowCommand(
                bayTarget,
                parsedBayReport.berthState === "yard_floor" ? app.tacsim.trade.hullId : null,
              )}
              {@const bayReturnCmd = buildBayReturnBaleCommand(bayTarget)}
              {@const bayScrapCmd = buildBayScrapCommand(bayTarget)}
              {@const bayFitCmd = buildBayFitCommand(bayTarget, bayFitSlotDraft, bayFitPartDraft)}
              <section class="card-section bay-panel" aria-label="ship bay and ordnance status">
                <div class="card-section-head">
                  <h3>
                    Ship Bay &amp; Ordnance{#if bayTarget}{" "}— {parsedBayReport.hullName ?? bayTarget} ({bayTarget}){/if}
                  </h3>
                  <div class="act-row">
                    {#if parsedBayReport.conditionState}
                      <span
                        class="bay-cond-pill"
                        class:nominal={!parsedBayReport.hasDamage}
                        class:warn={parsedBayReport.hasDamage}
                      >
                        {parsedBayReport.conditionState}
                      </span>
                    {/if}
                    {#if parsedBayReport.facilitySummary}
                      <span class="pill-info">{parsedBayReport.facilitySummary}</span>
                    {/if}
                    {#if parsedBayReport.berthState === "yard_floor"}
                      <span class="works-pill batch">Built on Yard Floor</span>
                    {:else if parsedBayReport.berthState === "workshop"}
                      <span class="works-pill batch">Berthed in Workshop</span>
                    {/if}
                  </div>
                </div>

                {#if parsedBayReport.salvorAtRisk}
                  <div class="bay-alert warn-txt" role="alert">
                    At your risk: salvage claim on this hull is open — failed claim repays nothing.
                  </div>
                {/if}
                {#if parsedBayReport.heldForOwner}
                  <div class="bay-alert muted">Held for {parsedBayReport.heldForOwner}.</div>
                {/if}
                {#if parsedBayReport.isScrapped}
                  <div class="bay-alert warn-txt">Scrapped: irrecoverable shell.</div>
                {/if}
                {#if parsedBayReport.isSettling}
                  <div class="bay-alert muted">Bay stores are still settling previous work.</div>
                {/if}
                {#if parsedBayReport.actionNotice}
                  <div class="bay-alert ready-txt">{parsedBayReport.actionNotice}</div>
                {/if}

                {#if parsedBayReport.activeOrderSummary}
                  <div class="bay-order-strip">
                    <span>{parsedBayReport.activeOrderSummary}</span>
                    {#if bayTarget && parsedBayReport.activeOrderStatus === "open"}
                      <button
                        type="button"
                        class="sellbtn sm"
                        onclick={() => {
                          onCmd(`+bay/cancel ${bayTarget}`);
                          runQuery(`+bay ${bayTarget}`);
                        }}
                      >
                        Cancel Bay Order
                      </button>
                    {/if}
                  </div>
                {/if}

                {#if parsedBayReport.sections.length > 0}
                  <div class="bay-sections-grid">
                    {#each parsedBayReport.sections as sec (sec.name)}
                      {@const secSelected = selectedBayWorkTokens.includes(sec.name)}
                      <button
                        type="button"
                        class="bay-sec-card bay-sec-btn"
                        class:bay-sec-selected={secSelected}
                        title={`Toggle ${sec.name} in selective bay repair order`}
                        onclick={() => toggleBayWorkToken(sec.name)}
                      >
                        <div class="bay-sec-head">
                          <strong>{sec.name}</strong>
                          <span class="muted">{sec.condition} · {sec.current}/{sec.max} ({sec.pct}%)</span>
                        </div>
                        <div class="bay-meter">
                          <div
                            class="bay-meter-fill"
                            class:low={sec.pct < 50}
                            class:mid={sec.pct >= 50 && sec.pct < 95}
                            style={`width: ${sec.pct}%`}
                          ></div>
                        </div>
                      </button>
                    {/each}
                  </div>
                {/if}

                {#if parsedBayReport.components.length > 0}
                  <div class="bay-comp-list">
                    {#each parsedBayReport.components as comp (`${comp.section ?? "hull"}-${comp.name}`)}
                      {@const compStripCmd = buildBayStripCommand(bayTarget, comp.name)}
                      <div class="bay-comp-chip" class:warn={!isSoundCondition(comp.condition) || (comp.ammoPct !== null && comp.ammoPct < 100)}>
                        <strong>{comp.name}</strong>
                        <span class="muted">{comp.condition}</span>
                        {#if comp.ammoCurrent !== null && comp.ammoMax !== null}
                          <span class="bay-ammo-badge">{comp.ammoCurrent}/{comp.ammoMax} rds</span>
                        {/if}
                        {#if parsedBayReport.inWorkshop && !parsedBayReport.isScrapped && compStripCmd}
                          <button
                            type="button"
                            class={twice.armed(compStripCmd) ? "sellbtn sm" : "ghost sm"}
                            title={twice.armed(compStripCmd) ? `Confirm strip ${comp.name} (${compStripCmd})` : `Strip ${comp.name} to carrier hold`}
                            onclick={() => {
                              sendTwice(compStripCmd);
                            }}
                          >
                            {twice.armed(compStripCmd) ? "Confirm Strip?" : "Strip"}
                          </button>
                        {/if}
                      </div>
                    {/each}
                  </div>
                {/if}

                {#if parsedBayReport.quotedJobs.length > 0}
                  <div class="bay-jobs-box" aria-label="bay quoted jobs">
                    <div class="bay-jobs-head">
                      <strong>Itemized Work Quote ({parsedBayReport.quotedJobs.length})</strong>
                      <div class="act-row" aria-label="bay work selection">
                        <button
                          type="button"
                          class="ghost sm"
                          disabled={liveBayTriagePlan.fullOverhaul.jobCount === 0}
                          onclick={() => (selectedBayWorkTokens = [...liveBayTriagePlan.fullOverhaul.tokens])}
                        >
                          All ({liveBayTriagePlan.fullOverhaul.jobCount} · {liveBayTriagePlan.fullOverhaul.estimatedCostText}{leavesOut(liveBayTriagePlan.fullOverhaul)})
                        </button>
                        {#if selectedBayWorkTokens.length > 0}
                          <button type="button" class="ghost sm" onclick={() => (selectedBayWorkTokens = [])}>
                            Clear
                          </button>
                        {/if}
                        {#if selectiveBayCmd}
                          <button
                            type="button"
                            class="buybtn sm"
                            title={selectiveBayCmd}
                            onclick={() => {
                              onCmd(selectiveBayCmd);
                              selectedBayWorkTokens = [];
                            }}
                          >
                            Order Selected ({selectedBayWorkTokens.length})
                          </button>
                        {/if}
                      </div>
                    </div>
                    {#if liveBayTriagePlan.selected.jobCount > 0}
                      <div
                        class="bay-alert"
                        class:warn={(bayBalanceKnown && !liveBayTriagePlan.selected.affordable) || liveBayTriagePlan.selected.missingStorePartsCount > 0 || liveBayTriagePlan.selected.laterStorePartsCount > 0}
                        aria-label="selected repair budget summary"
                      >
                        <strong>Selected Triage:</strong> {liveBayTriagePlan.selected.jobCount} job(s) · Est.{" "}
                        {liveBayTriagePlan.selected.estimatedCostText} · {liveBayTriagePlan.selected.estimatedTimeText}
                        {#if bayBalanceKnown && liveBayTriagePlan.selected.affordable}
                          {" "}· Fits credits
                        {:else if bayBalanceKnown}
                          {" "}· Short {formatMinorCreditsCompact(liveBayTriagePlan.selected.shortfallMinor)}
                        {/if}
                        {#if liveBayTriagePlan.selected.missingStorePartsCount > 0}
                          {" "}· {liveBayTriagePlan.selected.missingStorePartsCount} job(s) missing store part
                        {/if}
                        {#if liveBayTriagePlan.selected.laterStorePartsCount > 0}
                          {" "}· one store part an order: order the other {liveBayTriagePlan.selected.laterStorePartsCount} after it
                        {/if}
                      </div>
                    {/if}
                    <div class="bay-jobs-list">
                      {#each parsedBayReport.quotedJobs as job (`${job.kind}-${job.target}-${job.description}`)}
                        {@const checked = selectedBayWorkTokens.includes(job.orderToken)}
                        <label class="bay-job-row" class:selected={checked}>
                          <input
                            type="checkbox"
                            checked={checked}
                            onchange={() => toggleBayWorkToken(job.orderToken)}
                          />
                          <span class="bay-job-desc">{job.description}</span>
                          <span class="works-pill batch">{job.costText} · {job.hoursText}</span>
                          {#if job.storePartCostText}
                            <span class="works-pill ready">Part in stores: {job.storePartCostText}</span>
                          {:else if job.storePartUnavailable}
                            <span class="works-pill neg">NO_PART in stores</span>
                          {/if}
                        </label>
                      {/each}
                    </div>
                  </div>
                {/if}

                {#if parsedBayReport.elsewhereNotices.length > 0}
                  <div class="bay-elsewhere-box" aria-label="workshop only jobs">
                    <span class="warn-txt">Requires port workshop: {parsedBayReport.elsewhereNotices.join(" · ")}</span>
                    {#if bayBerthCmd && parsedBayReport.inCarrierBay && !parsedBayReport.awayFromPort}
                      <button type="button" class="buybtn sm" onclick={() => onCmd(bayBerthCmd)}>
                        Berth in Workshop
                      </button>
                    {/if}
                  </div>
                {/if}

                {#if parsedBayReport.floorCostText || parsedBayReport.holdDrawSummary || parsedBayReport.magazineSplitSummary || parsedBayReport.baleAlloysKg !== null}
                  <div class="bay-telemetry-strip" aria-label="bay bale and materials">
                    {#if parsedBayReport.floorCostText}
                      <span class="muted">Berth floor: {parsedBayReport.floorCostText}</span>
                    {/if}
                    {#if parsedBayReport.holdDrawSummary}
                      <span class="muted">Hold draw: {parsedBayReport.holdDrawSummary}</span>
                    {/if}
                    {#if parsedBayReport.magazineSplitSummary}
                      <span class="muted">{parsedBayReport.magazineSplitSummary}</span>
                    {/if}
                    {#if parsedBayReport.baleAlloysKg !== null && parsedBayReport.baleFittingsKg !== null}
                      <span class="works-pill ready">
                        Bale after: {parsedBayReport.baleAlloysKg} kg alloys · {parsedBayReport.baleFittingsKg} kg fittings
                      </span>
                    {/if}
                  </div>
                {/if}

                <div class="bay-drydock-bar" aria-label="bay drydock and fitting controls">
                  <div class="ind-ctrl-group">
                    {#if bayBerthCmd && parsedBayReport.inCarrierBay && !parsedBayReport.awayFromPort}
                      <button type="button" class="ghost sm" onclick={() => onCmd(bayBerthCmd)}>
                        Berth in Workshop
                      </button>
                    {/if}
                    {#if bayStowCmd && (parsedBayReport.berthState === "workshop" || parsedBayReport.berthState === "yard_floor")}
                      <button type="button" class="buybtn sm" title={bayStowCmd} onclick={() => onCmd(bayStowCmd)}>
                        Stow to Carrier
                      </button>
                    {/if}
                    {#if bayReturnCmd && parsedBayReport.inWorkshop && !parsedBayReport.isScrapped}
                      <button type="button" class="ghost sm" title={bayReturnCmd} onclick={() => onCmd(bayReturnCmd)}>
                        Return Bale
                      </button>
                    {/if}
                    {#if bayScrapCmd && parsedBayReport.inWorkshop && parsedBayReport.hasTitleRight && !parsedBayReport.isScrapped}
                      {@const bayScrapNames = `breaks up ${bayTarget} for good`}
                      <button
                        type="button"
                        class={twice.armed(bayScrapCmd, bayScrapNames) ? "sellbtn sm" : "ghost sm"}
                        title={twice.armed(bayScrapCmd, bayScrapNames) ? `Click again to permanently scrap ${bayTarget} (${bayScrapCmd})` : `Break up ${bayTarget} into alloys & parts`}
                        onclick={() => {
                          sendTwice(bayScrapCmd, bayScrapNames);
                        }}
                      >
                        {twice.armed(bayScrapCmd, bayScrapNames) ? "Confirm Scrap?" : "Scrap Hull"}
                      </button>
                    {/if}
                  </div>
                  {#if (parsedBayReport.inWorkshop || parsedBayReport.awayFromPort) && !parsedBayReport.isScrapped}
                    <div class="ind-ctrl-group">
                      <input
                        type="text"
                        class="mini-input slot-mini"
                        aria-label="bay fit slot"
                        placeholder="Slot (e.g. plant)"
                        list="bay-slot-options"
                        bind:value={bayFitSlotDraft}
                      />
                      <datalist id="bay-slot-options">
                        {#each parsedBayReport.components as c (c.name)}
                          <option value={c.name}></option>
                        {/each}
                      </datalist>
                      <input
                        type="text"
                        class="mini-input part-mini"
                        aria-label="bay fit part or lot"
                        placeholder="Part or lot#..."
                        list="bay-part-options"
                        bind:value={bayFitPartDraft}
                      />
                      <datalist id="bay-part-options">
                        {#each holdTracedPartSlugs as slug (slug)}
                          <option value={slug}></option>
                        {/each}
                      </datalist>
                      <button
                        type="button"
                        class="buybtn sm"
                        disabled={!bayFitCmd}
                        title={bayFitCmd ?? "Enter slot and traced part/lot from hold"}
                        onclick={() => {
                          if (!bayFitCmd) return;
                          onCmd(bayFitCmd);
                        }}
                      >
                        Fit Part
                      </button>
                    </div>
                  {/if}
                </div>

                {#if liveBayStripVsRepair.parts.length > 0 || liveBayStripVsRepair.totalBaleMetalsValueMinor > 0}
                  <div class="order-card" style="margin-top: 0.45rem;" aria-label="bay strip versus repair hardware appraisal">
                    <div class="order-card-head">
                      <strong>Strip vs Repair Hardware Appraisal</strong>
                      <span
                        class="badge"
                        data-tone={liveBayStripVsRepair.verdict === "strip_first" ? "warn" : liveBayStripVsRepair.verdict === "unknown" ? "neutral" : "ok"}
                      >
                        {liveBayStripVsRepair.verdictLabel}
                      </span>
                      <span class="muted">
                        Repair Est. {formatMinorCreditsCompact(liveBayStripVsRepair.totalRepairCostMinor)} · Intact Parts ~{formatMinorCreditsCompact(liveBayStripVsRepair.totalIntactPartsValueMinor)}
                        {#if liveBayStripVsRepair.totalBaleMetalsValueMinor > 0}
                          {" "}· Bale Metal ~{formatMinorCreditsCompact(liveBayStripVsRepair.totalBaleMetalsValueMinor)}
                        {/if}
                      </span>
                    </div>
                    <p class="muted" style="margin: 0.2rem 0 0.35rem;">{liveBayStripVsRepair.verdictNote}</p>
                    <div class="order-cards">
                      {#each liveBayStripVsRepair.parts as sp (`baystrip-${sp.componentName}`)}
                        <div class="act-row muted">
                          <strong>{sp.componentName}</strong> ({sp.condition})
                          {#if sp.estimatedValueMinor > 0}
                            <span>· Est. ~{formatMinorCreditsCompact(sp.estimatedValueMinor)} ({sp.massKg.toLocaleString("en-US")} kg)</span>
                          {/if}
                          {#if sp.stripCommand}
                            <button
                              type="button"
                              class={twice.armed(sp.stripCommand) ? "sellbtn sm" : "ghost sm"}
                              onclick={() => sendTwice(sp.stripCommand)}
                            >
                              {twice.armed(sp.stripCommand) ? `Confirm Strip ${sp.componentName}` : `Strip ${sp.componentName}`}
                            </button>
                          {/if}
                        </div>
                      {/each}
                    </div>
                  </div>
                {/if}

                <div class="bay-footer-row">
                  <span class="muted">
                    {#if parsedBayReport.nothingNeedsDoing}
                      Hull &amp; magazines nominal — nothing needs doing.
                    {:else if parsedBayReport.allQuoteCost}
                      Full service quote: <strong>{parsedBayReport.allQuoteCost}</strong> ({parsedBayReport.allQuoteHours ?? "—"})
                    {:else if parsedBayReport.rightSummary}
                      Right: {parsedBayReport.rightSummary}
                    {:else}
                      Bay inspection active
                    {/if}
                  </span>
                  <div class="act-row">
                    {#if rearm}
                      <button
                        type="button"
                        class="qbtn-gold"
                        onclick={() => onCmd(rearm)}
                      >
                        Rearm ({bayTarget})
                      </button>
                    {/if}
                    {#if repairArmor}
                      <button
                        type="button"
                        class="buybtn sm"
                        onclick={() => onCmd(repairArmor)}
                      >
                        Repair Armor
                      </button>
                    {/if}
                    {#if mendUnjam}
                      <button
                        type="button"
                        class="ghost sm"
                        onclick={() => onCmd(mendUnjam)}
                      >
                        Mend &amp; Unjam
                      </button>
                    {/if}
                    {#if parsedBayReport.hasDamage && parsedBayReport.inWorkshop}
                      <button
                        type="button"
                        class="ghost sm"
                        disabled={!rebuildReplace.command}
                        title={rebuildReplace.leftOut ? `Leaves out ${rebuildReplace.leftOut}` : "Order the rebuilds and the replacements"}
                        onclick={() => rebuildReplace.command && onCmd(rebuildReplace.command)}
                      >
                        Rebuild &amp; Replace
                      </button>
                    {/if}
                    <button
                      type="button"
                      class="buybtn sm"
                      disabled={!fullServiceCmd}
                      title={bayTarget ? "Order all the work" : "The last reply names no hull. Read Bay & Magazines again."}
                      onclick={() => fullServiceCmd && onCmd(fullServiceCmd)}
                    >
                      {#if fullService.leftOut}
                        Full Service ({liveBayTriagePlan.fullOverhaul.estimatedCostText}{leavesOut(fullService)})
                      {:else}
                        {parsedBayReport.allQuoteCost ? `Full Service (${parsedBayReport.allQuoteCost})` : "Full Service"}
                      {/if}
                    </button>
                    <button
                      type="button"
                      class="ghost sm"
                      onclick={() => runQuery(`+bay ${bayTarget || effectiveBayInspectTarget}`)}
                    >
                      Refresh Bay
                    </button>
                  </div>
                </div>
              </section>
            {/if}

            <section class="card-section coop-drydock-card" aria-label="coop drydock refit">
              <div class="card-section-head">
                <h3>
                  Co-op Drydock — Dray ↔ Dray-P Re-Dress
                  {#if coopDrydockReadiness.currentVariant === "prospector"}
                    <span class="works-pill batch">Current: Dray-P Prospector</span>
                  {:else if coopDrydockReadiness.currentVariant === "standard"}
                    <span class="works-pill batch">Current: Standard Dray</span>
                  {/if}
                </h3>
                <div class="act-row">
                  <button
                    type="button"
                    class={twice.armed(buildCoopRefitCommand("prospector")) ? "sellbtn sm" : "buybtn sm"}
                    disabled={!coopDrydockReadiness.canRefitProspector}
                    title={coopDrydockReadiness.canRefitProspector
                      ? "+coop/refit prospector (86 t hold + 2-rig vehicle bay)"
                      : coopDrydockReadiness.currentVariant === "prospector"
                        ? "Ship is already configured as a Dray-P Prospector"
                        : "Clear cargo and bay damage at Co-op desk first"}
                    onclick={() => {
                      if (!coopDrydockReadiness.canRefitProspector) return;
                      sendTwice(buildCoopRefitCommand("prospector"));
                    }}
                  >
                    {twice.armed(buildCoopRefitCommand("prospector")) ? "Confirm Dray-P Refit?" : "Refit to Prospector (Dray-P)"}
                  </button>
                  <button
                    type="button"
                    class={twice.armed(buildCoopRefitCommand("standard")) ? "sellbtn sm" : "ghost sm"}
                    disabled={!coopDrydockReadiness.canRefitStandard}
                    title={coopDrydockReadiness.canRefitStandard
                      ? "+coop/refit standard (100 t / 120 m³ bulk hold, sealed bay)"
                      : coopDrydockReadiness.currentVariant === "standard"
                        ? "Ship is already configured as a Standard Dray"
                        : "Clear cargo, bay rigs, and damage at Co-op desk first"}
                    onclick={() => {
                      if (!coopDrydockReadiness.canRefitStandard) return;
                      sendTwice(buildCoopRefitCommand("standard"));
                    }}
                  >
                    {twice.armed(buildCoopRefitCommand("standard")) ? "Confirm Standard Refit?" : "Refit to Standard Dray"}
                  </button>
                </div>
              </div>
              <div class="drydock-checks">
                {#each coopDrydockReadiness.checks as chk (chk.label)}
                  <span class="works-pill {chk.ok ? 'ready' : 'neg'}" title={chk.detail}>
                    {chk.ok ? "✓" : "✕"} {chk.label}: {chk.detail}
                  </span>
                {/each}
              </div>
            </section>

            {#if coreShopOpen || parsedCoreDesk.hasData}
              <section class="card-section core-shop-panel" aria-label="governed core shop">
                <div class="card-section-head">
                  <h3>
                    Governed Core Shop{#if parsedCoreDesk.shopName}{" "}— {parsedCoreDesk.shopName}{/if}
                  </h3>
                  <div class="act-row">
                    {#if parsedCoreDesk.shopLocation}
                      <span class="pill-info">{parsedCoreDesk.shopLocation}</span>
                    {/if}
                    <button type="button" class="ghost sm" onclick={() => runQuery("+core")}>Refresh Shop</button>
                    <button type="button" class="ghost sm" onclick={() => runQuery("+core/offers")}>Check Offers</button>
                    <button type="button" class="ghost sm" onclick={() => runQuery("+enduser/show")}>End-User Status</button>
                  </div>
                </div>

                {#if parsedCoreDesk.endUserStatus}
                  {@const eu = parsedCoreDesk.endUserStatus}
                  <div class="bay-order-strip" class:ready={eu.state === "registered"} aria-label="class III end-user registration">
                    <span>
                      <span class="kind-pill" class:ready={eu.state === "registered"}>
                        {eu.state === "registered"
                          ? "Class III Registered"
                          : eu.state === "suspended"
                            ? "End-User Suspended"
                            : "Class III Gate"}
                      </span>
                      {" "}{eu.detailText}
                    </span>
                    {#if eu.state === "unlisted" || eu.state === "preview"}
                      <div class="act-row">
                        <button
                          type="button"
                          class="ghost sm"
                          onclick={() => runQuery("+enduser/apply")}
                        >
                          Preview Fee
                        </button>
                        <button
                          type="button"
                          class="buybtn sm"
                          onclick={() => sendTwice("+enduser/apply go")}
                        >
                          {twice.armed("+enduser/apply go")
                            ? "Confirm Register End-User"
                            : "Register End-User"}
                        </button>
                      </div>
                    {/if}
                  </div>
                {:else}
                  <div class="bay-order-strip" aria-label="class III end-user registration">
                    <span class="muted">
                      Class III Command Cores require Registry end-user registration (one-time fee).
                    </span>
                    <div class="act-row">
                      <button type="button" class="ghost sm" onclick={() => runQuery("+enduser/apply")}>
                        Preview Registration
                      </button>
                      <button
                        type="button"
                        class="buybtn sm"
                        onclick={() => sendTwice("+enduser/apply go")}
                      >
                        {twice.armed("+enduser/apply go")
                          ? "Confirm Register End-User"
                          : "Register Class III"}
                      </button>
                    </div>
                  </div>
                {/if}

                {#if parsedCoreDesk.counterStatus}
                  <div class="bay-order-strip">
                    <span>Counter: <strong>{parsedCoreDesk.counterStatus}</strong></span>
                  </div>
                {/if}

                {#if parsedCoreDesk.offerStatusNotice}
                  <div class="bay-order-strip ready">
                    <span>{parsedCoreDesk.offerStatusNotice}</span>
                  </div>
                {/if}

                {#if parsedCoreDesk.buyPreview}
                  <div class="bay-order-strip ready">
                    <span>
                      Quote — Class {parsedCoreDesk.buyPreview.coreClass} Core: <strong>{parsedCoreDesk.buyPreview.priceText}</strong> ({parsedCoreDesk.buyPreview.hoursText} IC hrs)
                    </span>
                    <button
                      type="button"
                      class="buybtn sm"
                      onclick={() => onCmd(`+core/buy ${parsedCoreDesk.buyPreview!.coreClass} go`)}
                    >
                      Confirm Class {parsedCoreDesk.buyPreview.coreClass} Order
                    </button>
                  </div>
                {/if}

                {#if parsedCoreDesk.sellQuote}
                  {@const sq = parsedCoreDesk.sellQuote}
                  <div class="bay-order-strip ready" aria-label="core buy-back quote">
                    <span>
                      Buy-Back Quote — Core #{sq.coreId}: <strong>{sq.priceText}</strong>
                    </span>
                    <button
                      type="button"
                      class="sellbtn sm"
                      onclick={() => sendTwice(sq.confirmCommand, `sells the core for ${sq.priceText}`)}
                    >
                      {twice.armed(sq.confirmCommand, `sells the core for ${sq.priceText}`)
                        ? `Confirm Sell Core #${sq.coreId}`
                        : `Sell Core #${sq.coreId}`}
                    </button>
                  </div>
                {/if}

                {#if parsedCoreDesk.fitPreviewText}
                  <div class="bay-order-strip">
                    <span>{parsedCoreDesk.fitPreviewText}</span>
                  </div>
                {/if}

                <div class="core-tier-grid">
                  {#each CORE_CATALOGUE_TIERS as tier (tier.coreClass)}
                    <div class="core-tier-card">
                      <div class="core-tier-meta">
                        <strong>{tier.title}</strong>
                        <span class="muted">{tier.roleSummary}</span>
                      </div>
                      <div class="act-row">
                        <button
                          type="button"
                          class="ghost sm"
                          onclick={() => runQuery(`+core/buy ${tier.coreClass}`)}
                        >
                          Quote Class {tier.coreClass}
                        </button>
                        <button
                          type="button"
                          class="buybtn sm"
                          onclick={() =>
                            sendTwice(`+core/buy ${tier.coreClass} go`, "", `+core/buy ${tier.coreClass}`)}
                        >
                          {twice.armed(`+core/buy ${tier.coreClass} go`)
                            ? `Confirm Order Class ${tier.coreClass}`
                            : `Order Class ${tier.coreClass}`}
                        </button>
                      </div>
                    </div>
                  {/each}
                </div>

                {#if parsedCoreDesk.coresInHand.length > 0}
                  <div class="bay-order-strip" aria-label="core fit target">
                    <span class="muted">Fit target hull or rig:</span>
                    <input
                      type="text"
                      class="mini-input bay-target-mini"
                      aria-label="core fit target hull"
                      placeholder={`Hull (${effectiveBayInspectTarget})`}
                      bind:value={coreFitTargetDraft}
                    />
                  </div>
                  <div class="action-cards" aria-label="governed cores in hand">
                    {#each parsedCoreDesk.coresInHand as core (core.coreRef)}
                      {@const sellQuoteCmd = formatCoreSellCommand(core.coreRef, false)}
                      {@const sellConfirmCmd = formatCoreSellCommand(core.coreRef, true)}
                      <div class="action-card ready-card">
                        <div class="ac-main">
                          <div class="ac-top">
                            <span class="kind-pill ready">Class {core.coreClass}</span>
                            <strong>{core.label}</strong>
                          </div>
                          <span class="muted">In your hands · target {effectiveCoreFitTarget}</span>
                        </div>
                        <div class="ac-btns">
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => runQuery(`+core/fit ${core.coreRef}=${effectiveCoreFitTarget}`)}
                          >
                            Quote Fit
                          </button>
                          <button
                            type="button"
                            class="buybtn sm"
                            onclick={() =>
                              sendTwice(`+core/fit ${core.coreRef}=${effectiveCoreFitTarget} go`)}
                          >
                            {twice.armed(`+core/fit ${core.coreRef}=${effectiveCoreFitTarget} go`)
                              ? "Confirm Fit to Hull"
                              : "Fit to Hull"}
                          </button>
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => runQuery(sellQuoteCmd)}
                          >
                            Quote Sell
                          </button>
                          <button
                            type="button"
                            class="sellbtn sm"
                            onclick={() => sendTwice(sellConfirmCmd)}
                          >
                            {twice.armed(sellConfirmCmd)
                              ? "Confirm Sell Core"
                              : "Sell Core"}
                          </button>
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => {
                              coreOfferTargetDraft = core.coreRef;
                            }}
                          >
                            Offer
                          </button>
                        </div>
                      </div>
                    {/each}
                  </div>
                {/if}

                <div class="bay-order-strip" aria-label="private core resale offer composer">
                  <div class="act-row">
                    <strong>Private Offer</strong>
                    <input
                      type="text"
                      class="mini-input bay-target-mini"
                      aria-label="core offer target"
                      placeholder={`#core or ${effectiveCoreFitTarget}`}
                      bind:value={coreOfferTargetDraft}
                    />
                    <input
                      type="text"
                      class="mini-input"
                      aria-label="core offer buyer"
                      placeholder="Buyer name"
                      bind:value={coreOfferBuyerDraft}
                    />
                    <input
                      type="number"
                      min="1"
                      step="1"
                      class="mini-input"
                      aria-label="core offer price credits"
                      placeholder="Price (cr)"
                      bind:value={coreOfferPriceCreditsDraft}
                    />
                    <button
                      type="button"
                      class="buybtn sm"
                      disabled={!coreOfferDraftCommand}
                      title={coreOfferDraftCommand || "Enter target #core/#hull, buyer name, and price in cr (3% venue + 1% Registry cut)"}
                      onclick={() => {
                        if (!coreOfferDraftCommand) return;
                        sendTwice(coreOfferDraftCommand);
                      }}
                    >
                      {twice.armed(coreOfferDraftCommand) && coreOfferDraftCommand
                        ? "Confirm Post Offer"
                        : "Post Private Offer"}
                    </button>
                  </div>
                  {#if coreOfferDraftCommand && Number.isFinite(coreOfferDraftPriceNum) && coreOfferDraftPriceNum > 0}
                    <span class="muted">
                      28d standing offer · est. net ~{((coreOfferDraftPriceNum * (1000 - PERSONAL_SALE_CUT_PERMILLE - PERSONAL_SALE_LEVY_PERMILLE)) / 1000).toFixed(2)}cr after {PERSONAL_SALE_CUT_PERMILLE / 10}% venue + {PERSONAL_SALE_LEVY_PERMILLE / 10}% Registry
                    </span>
                  {/if}
                </div>

                {#if parsedCoreDesk.offers.length > 0}
                  <div class="action-cards" aria-label="private core resale offers">
                    {#each parsedCoreDesk.offers as offer (offer.coreId)}
                      {@const withdrawCmd = offer.withdrawCommand ?? formatCoreOfferWithdrawCommand(offer.coreId)}
                      <div class="action-card">
                        <div class="ac-main">
                          <div class="ac-top">
                            <span class="kind-pill">Core #{offer.coreId}</span>
                            <strong>{offer.priceText}</strong>
                            {#if offer.withHull}
                              <span class="muted">({offer.withHull})</span>
                            {/if}
                          </div>
                          <span class="muted">{offer.seller} → {offer.buyer} · {offer.daysLeft}d left</span>
                        </div>
                        <div class="ac-btns">
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => runQuery(offer.inspectCommand)}
                          >
                            Inspect
                          </button>
                          <button
                            type="button"
                            class="buybtn sm"
                            onclick={() =>
                              sendTwice(offer.acceptCommand, `pays ${offer.priceText}`, offer.inspectCommand)}
                          >
                            {twice.armed(offer.acceptCommand, `pays ${offer.priceText}`)
                              ? "Confirm Accept Offer"
                              : "Accept Offer"}
                          </button>
                          <button
                            type="button"
                            class="sellbtn sm"
                            onclick={() => sendTwice(withdrawCmd)}
                          >
                            {twice.armed(withdrawCmd)
                              ? "Confirm Withdraw"
                              : "Withdraw"}
                          </button>
                        </div>
                      </div>
                    {/each}
                  </div>
                {:else if parsedCoreDesk.noOffers}
                  <p class="muted">No private core resale offers currently stand to or from you.</p>
                {/if}
              </section>
            {/if}

            {#if parsedIndustryBoard.commissionedHull}
              {@const comm = parsedIndustryBoard.commissionedHull}
              {@const stowCmd = buildBayStowCommand(comm.mark, app.tacsim.trade.hullId)}
              <section class="card-section industry-callout ready-card" aria-label="commissioned hull handoff">
                <div class="card-section-head">
                  <h3>Hull Commissioned — {comm.mark} (Order #{comm.orderId})</h3>
                  <div class="industry-head-right">
                    {#if stowCmd}
                      <button
                        type="button"
                        class="buybtn sm"
                        title={stowCmd}
                        onclick={() => onCmd(stowCmd)}
                      >
                        Stow to Carrier Bay
                      </button>
                    {/if}
                    <button
                      type="button"
                      class="ghost sm"
                      onclick={() => onCmd(`+bay ${comm.mark}`)}
                    >
                      Inspect in Bay
                    </button>
                  </div>
                </div>
                <p class="muted">
                  Commissioned onto the yard floor. Use <code>{stowCmd ?? `+bay/stow ${comm.mark}`}</code> to load a ground rig directly into your docked carrier bay.
                </p>
              </section>
            {/if}

            {#if parsedIndustryBoard.latestQuote}
              {@const q = parsedIndustryBoard.latestQuote}
              {@const bookQuotedCmd =
                q.facility === "yard"
                  ? buildYardOrderCommand(q.recipe, trimmedIndustryOrg)
                  : buildWorksOrderCommand(q.recipe, q.quantity, trimmedIndustryOrg)}
              <section class="card-section industry-quote-card" aria-label="industry bill of materials quote">
                <div class="card-section-head">
                  <h3>
                    BoM Quote: {q.recipe} ×{q.quantity}
                    <span class="kind-pill">{q.facility === "yard" ? "SHIPYARD" : "WORKS"}</span>
                  </h3>
                  <div class="industry-head-right">
                    <span class="pill-info">{q.icDaysText} ICd ({q.workUnits} WU)</span>
                    <span class="muted">Fee {q.feeText} · Booking {q.bookingFeeText}</span>
                    <button
                      type="button"
                      class="buybtn sm"
                      title={bookQuotedCmd}
                      onclick={() => onCmd(bookQuotedCmd)}
                    >
                      Book Quoted{trimmedIndustryOrg ? ` (${trimmedIndustryOrg})` : ""}
                    </button>
                  </div>
                </div>
                <div class="bom-chips">
                  {#each q.billItems as bi (`${bi.goodSlug}-${bi.requiredQty}`)}
                    {@const held = holdQtyForSlug(bi.goodSlug)}
                    <span class="works-pill {held >= bi.requiredQty ? 'ready' : held > 0 ? 'partial' : 'neg'}">
                      {bi.isPart ? "[PART] " : ""}{bi.goodSlug}: {held}/{bi.requiredQty}
                    </span>
                  {/each}
                </div>
              </section>
            {/if}

            {#if parsedIndustryBoard.privateAskNotice}
              {@const pa = parsedIndustryBoard.privateAskNotice}
              {@const takeCmd = buildIndustryBuyShortfallCommand(parsedIndustryBoard.facilityKind, pa.orderId, pa.goodSlug)}
              <section class="card-section industry-callout" aria-label="private ask listed notice">
                <div class="card-section-head">
                  <span>
                    <strong>{pa.seller}</strong> listed <strong>{pa.quantity} {pa.goodSlug}</strong> at {pa.priceText} for Order #{pa.orderId}
                  </span>
                  {#if takeCmd}
                    <button type="button" class="buybtn sm" title={takeCmd} onclick={() => onCmd(takeCmd)}>
                      Take Listed Ask
                    </button>
                  {/if}
                </div>
              </section>
            {/if}

            {#if parsedIndustryBoard.slotsSummary || parsedIndustryBoard.orders.length > 0}
              {@const readyIndustryOrders = parsedIndustryBoard.orders.filter((o) => o.phase === "ready")}
              <div class="card-section" aria-label="active industry orders">
                <div class="card-section-head">
                  <h3>Active Works &amp; Shipyard Orders</h3>
                  <div class="industry-head-right">
                    {#if parsedIndustryBoard.slotsSummary}
                      <span class="pill-info">{parsedIndustryBoard.slotsSummary}</span>
                    {/if}
                    {#if readyIndustryOrders.length >= 2}
                      <button
                        type="button"
                        class="sellbtn sm"
                        onclick={() => {
                          dispatchPacedBatch(readyIndustryOrders.map((rOrd) => rOrd.collectCommand));
                        }}
                      >
                        Collect All Ready ({readyIndustryOrders.length})
                      </button>
                    {/if}
                  </div>
                </div>
                {#if parsedIndustryBoard.orders.length === 0}
                  <p class="muted">No active orders booked here yet — start a recipe or hull below.</p>
                {:else}
                  <div class="action-cards">
                    {#each parsedIndustryBoard.orders as ord (`${ord.facility}-${ord.orderId}`)}
                      {@const pct =
                        ord.progressTotal && ord.progressTotal > 0 && ord.progressDone !== null
                          ? Math.min(100, Math.round((ord.progressDone / ord.progressTotal) * 100))
                          : ord.phase === "ready" ||
                              (ord.phase === "running" && ord.stateText.toLowerCase().includes("delivering"))
                            ? 100
                            : 0}
                      {@const orderKey = `${ord.facility}-${ord.orderId}`}
                      {@const orderAudit = auditIndustryOrder(
                        ord,
                        deskStockLines(app.tacsim.trade),
                        app.tacsim.trade.asks,
                        app.tacsim.trade.creditsMinor,
                        hasKnownTradeBalance,
                      )}
                      <div class="action-card" class:ready-card={ord.phase === "ready"}>
                        <div class="ac-main">
                          <div class="ac-top">
                            <span class="kind-pill" class:ready={ord.phase === "ready"}>
                              {ord.facility === "yard" ? "YARD" : "WORKS"} #{ord.orderId}
                            </span>
                            <strong>{ord.recipe} ×{ord.quantity}</strong>
                          </div>
                          <span class="muted">{ord.stateText}</span>
                          {#if orderAudit.summaryBadge}
                            <span class={orderAudit.canAffordNextLine && !orderAudit.isCancelPastHalf ? "muted" : "warn-txt"}>
                              {orderAudit.summaryBadge}
                            </span>
                          {/if}
                          {#if ord.phase === "needs_bill" && ord.shortfalls.length > 0}
                            <div class="shortfall-chip-row" aria-label={`shortfalls for order ${ord.orderId}`}>
                              {#each ord.shortfalls as sf (`${ord.orderId}-${sf.goodSlug}`)}
                                {@const lineBuyCmd = buildIndustryBuyShortfallCommand(ord.facility, ord.orderId, sf.goodSlug)}
                                {#if lineBuyCmd}
                                  <button
                                    type="button"
                                    class="ghost sm shortfall-buy-btn"
                                    title={`Buy ${sf.goodSlug} directly into order #${ord.orderId} escrow (${lineBuyCmd})`}
                                    onclick={() => onCmd(lineBuyCmd)}
                                  >
                                    Buy {sf.requiredQty} {sf.goodSlug}
                                  </button>
                                {/if}
                              {/each}
                            </div>
                          {/if}
                          {#if ord.phase === "running" || ord.phase === "ready"}
                            <div class="ord-bar"><div class="ord-fill" style={`width: ${pct}%`}></div></div>
                          {/if}
                        </div>
                        <div class="ac-btns">
                          {#if orderAudit.deliverAllLabel && orderAudit.deliverAllCommands.length > 0}
                            <button
                              type="button"
                              class="buybtn sm deliver-hold-btn"
                              title={`Deliver from the hold docked here, or from your locker without one (${orderAudit.deliverAllCommands.join(" · ")})`}
                              onclick={() => {
                                dispatchPacedBatch(orderAudit.deliverAllCommands);
                              }}
                            >
                              {orderAudit.deliverAllLabel}
                            </button>
                          {/if}
                          {#if ord.phase === "needs_bill"}
                            <button
                              type="button"
                              class="buybtn sm"
                              disabled={!orderAudit.canAffordNextLine}
                              title={!orderAudit.canAffordNextLine
                                ? `Short ${(orderAudit.nextLineShortfallMinor / 100).toFixed(2)}cr for next bill line`
                                : orderAudit.hasPricedShortfall
                                  ? `Estimated bill ~${(orderAudit.fullBillAskMinor / 100).toFixed(2)}cr (${ord.buyCommand})`
                                  : ord.buyCommand}
                              onclick={() => {
                                if (!orderAudit.canAffordNextLine) return;
                                onCmd(ord.buyCommand);
                              }}
                            >
                              {orderAudit.canAffordNextLine ? "Pay Bill" : "Short Bill"}
                            </button>
                          {/if}
                          {#if ord.phase === "ready" || ord.phase === "closed"}
                            <button
                              type="button"
                              class="sellbtn sm"
                              onclick={() => onCmd(ord.collectCommand)}
                            >
                              {ord.phase === "closed"
                                ? "Collect Returned Goods"
                                : ord.facility === "yard" ? "Commission Hull" : "Collect Output"}
                            </button>
                          {/if}
                          {#if ord.phase !== "ready" && ord.phase !== "closed"}
                            {#if orderAudit.isCancelPastHalf}
                              <button
                                type="button"
                                class="ghost sm"
                                disabled={true}
                                title="Past 50% work units — server refuses cancel after halfway"
                              >
                                Past Half
                              </button>
                            {:else}
                              <button
                                type="button"
                                class={twice.armed(ord.cancelCommand, FORFEITS_ORDER) ? "sellbtn sm" : "ghost sm"}
                                title={twice.armed(ord.cancelCommand, FORFEITS_ORDER)
                                  ? "Click again to cancel (forfeits booking fee & elapsed work)"
                                  : "Cancel order (forfeits booking fee & elapsed work)"}
                                onclick={() => {
                                  sendTwice(ord.cancelCommand, FORFEITS_ORDER);
                                }}
                              >
                                {twice.armed(ord.cancelCommand, FORFEITS_ORDER) ? "Confirm Cancel?" : "Cancel"}
                              </button>
                            {/if}
                          {/if}
                        </div>
                      </div>
                    {/each}
                  </div>
                {/if}
              </div>
            {/if}

            <details class="manual-fallback">
              <summary class="muted">Manual order ID fallback</summary>
              <div class="act-row">
                <input
                  type="text"
                  class="mini-input"
                  aria-label="work or yard order id"
                  bind:value={workOrderIdDraft}
                  placeholder="Order #"
                />
                <button
                  type="button"
                  class="buybtn sm"
                  disabled={!/^\d+$/.test(workOrderIdDraft.trim())}
                  onclick={() => {
                    const id = workOrderIdDraft.trim();
                    if (/^\d+$/.test(id)) onCmd(`+works/buy ${id}`);
                  }}
                >
                  Pay Works Bill
                </button>
                <button
                  type="button"
                  class="sellbtn sm"
                  disabled={!/^\d+$/.test(workOrderIdDraft.trim())}
                  onclick={() => {
                    const id = workOrderIdDraft.trim();
                    if (/^\d+$/.test(id)) onCmd(`+works/collect ${id}`);
                  }}
                >
                  Collect Works
                </button>
                <button
                  type="button"
                  class="buybtn sm"
                  disabled={!/^\d+$/.test(workOrderIdDraft.trim())}
                  onclick={() => {
                    const id = workOrderIdDraft.trim();
                    if (/^\d+$/.test(id)) onCmd(`+yard/buy ${id}`);
                  }}
                >
                  Pay Yard Bill
                </button>
                <button
                  type="button"
                  class="sellbtn sm"
                  disabled={!/^\d+$/.test(workOrderIdDraft.trim())}
                  onclick={() => {
                    const id = workOrderIdDraft.trim();
                    if (/^\d+$/.test(id)) onCmd(`+yard/collect ${id}`);
                  }}
                >
                  Commission Hull
                </button>
              </div>
            </details>

            <section class="card-section refining-chains-card" aria-label="ore refining chains">
              <div class="card-section-head">
                <h3>Ore-to-Goods Refining Value Chains</h3>
                <span class="muted">Compare raw ore sale vs milling &amp; alloy smelting, {BEFORE_WORKS_FEE}</span>
              </div>
              <div class="chain-grid">
                {#each oreRefiningChains as ch (ch.oreSlug)}
                  <div class="chain-card" class:chain-ready={ch.craftableBatches > 0}>
                    <div class="chain-head">
                      <strong>{ch.oreLabel} ({ch.batchOreTonnes}t batch)</strong>
                      {#if ch.heldOreTonnes > 0}
                        <span class="works-pill {ch.craftableBatches > 0 ? 'ready' : 'partial'}">
                          Hold {ch.heldOreTonnes}t{ch.craftableBatches > 0 ? ` (${ch.craftableBatches}x)` : ""}
                        </span>
                      {/if}
                    </div>
                    <div class="chain-stages">
                      {#each ch.stages as st, idx (st.stageLabel)}
                        <span>
                          {#if idx > 0}→ {/if}{st.stageLabel}: <strong>{formatMinorCredits(st.valueMinor)}</strong>
                          {#if st.upliftVsRawMinor !== 0}
                            <span class:neg-txt={st.upliftVsRawMinor < 0}>
                              ({st.upliftVsRawMinor > 0 ? "+" : "−"}{formatMinorCredits(Math.abs(st.upliftVsRawMinor))})
                            </span>
                          {/if}
                        </span>
                      {/each}
                    </div>
                    <div class="chain-foot">
                      <span class="muted">Highest sale @ {ch.bestStage.bestPortName}</span>
                      <div class="chain-btns">
                        <button
                          type="button"
                          class="ghost sm"
                          onclick={() => onCmd(buildWorksQuoteCommand(ch.primaryRecipeId, Math.max(1, ch.craftableBatches)))}
                        >
                          Quote {ch.craftableBatches >= 2 ? `${ch.craftableBatches}x` : "1x"}
                        </button>
                        <button
                          type="button"
                          class="buybtn sm"
                          onclick={() =>
                            onCmd(
                              buildWorksOrderCommand(
                                ch.primaryRecipeId,
                                Math.max(1, ch.craftableBatches),
                                trimmedIndustryOrg,
                              ),
                            )}
                        >
                          Mill {ch.craftableBatches >= 2 ? `${ch.craftableBatches}x` : "1x"}
                        </button>
                      </div>
                    </div>
                  </div>
                {/each}
              </div>
            </section>

            <div class="industry-controls-bar" aria-label="industry batch and organization controls">
              <div class="ind-ctrl-group">
                <span class="muted">Works Batch:</span>
                {#each [1, 2, 5, 10] as presetQty (presetQty)}
                  <button
                    type="button"
                    class="ghost sm"
                    class:active-chip={normalizedWorksBatchQty === presetQty}
                    onclick={() => (worksBatchQtyDraft = presetQty)}
                  >
                    {presetQty}x
                  </button>
                {/each}
                <input
                  type="number"
                  min="1"
                  max="99"
                  class="mini-input qty-mini"
                  aria-label="works batch quantity"
                  bind:value={worksBatchQtyDraft}
                />
              </div>
              <div class="ind-ctrl-group">
                <span class="muted">Beneficiary Org (optional):</span>
                <input
                  type="text"
                  class="mini-input org-mini"
                  aria-label="industry organization beneficiary"
                  placeholder="e.g. HouseVane"
                  bind:value={industryOrgDraft}
                />
                {#if trimmedIndustryOrg}
                  <span class="works-pill batch">
                    {isAtStickneyYard ? "Org Order & Stickney Treasury Fund Ready" : "Org Beneficiary Active"}
                  </span>
                {/if}
              </div>
            </div>

            <div class="tables">
              <section class="tcol">
                <div class="col-filter-head">
                  <h3>Port Works — Milling, Munitions &amp; Parts ({filteredWorksRecipes.length}/{WORKS_RECIPES.length})</h3>
                  <div class="chip-bar" role="group" aria-label="works category filters">
                    <button type="button" class="ghost sm" class:active-chip={worksCategoryFilter === "all"} onclick={() => (worksCategoryFilter = "all")}>All ({WORKS_RECIPES.length})</button>
                    <button type="button" class="ghost sm" class:active-chip={worksCategoryFilter === "refining"} onclick={() => (worksCategoryFilter = "refining")}>Refining (5)</button>
                    <button type="button" class="ghost sm" class:active-chip={worksCategoryFilter === "munitions"} onclick={() => (worksCategoryFilter = "munitions")}>Munitions (7)</button>
                    <button type="button" class="ghost sm" class:active-chip={worksCategoryFilter === "parts"} onclick={() => (worksCategoryFilter = "parts")}>Parts (13)</button>
                    <button type="button" class="ghost sm" class:active-chip={worksCategoryFilter === "modules"} onclick={() => (worksCategoryFilter = "modules")}>Modules (3)</button>
                    <button type="button" class="ghost sm" class:active-chip={worksCategoryFilter === "ready"} onclick={() => (worksCategoryFilter = "ready")}>Ready in Hold</button>
                  </div>
                </div>
                <div class="rows">
                  {#if filteredWorksRecipes.length === 0}
                    <p class="muted">No works recipes match the current filter.</p>
                  {/if}
                  {#each filteredWorksRecipes as r (r.id)}
                    {@const margin = evaluateWorksRecipeMargin(r, app.tacsim.trade, app.tacsim.trade.stowage)}
                    {@const quoteCmd = buildWorksQuoteCommand(r.id, normalizedWorksBatchQty)}
                    {@const orderCmd = buildWorksOrderCommand(r.id, normalizedWorksBatchQty, trimmedIndustryOrg)}
                    <div class="lrow">
                      <div class="lmeta">
                        <strong>{r.label} <span class="muted">({r.workUnits} WU)</span></strong>
                        <span class="muted">{r.inputsSummary} → {r.outputSummary}</span>
                        {#if margin && (margin.hasOutputValuation || margin.inputsReadyInHold || margin.holdProgressText || margin.inputValueMinor > 0)}
                          <div class="works-margin-row" aria-label={`refining margin for ${r.id}`}>
                            {#if margin.inputsReadyInHold}
                              <span class="works-pill ready">Inputs Ready</span>
                              {#if margin.maxCraftableBatches >= 2}
                                <span class="works-pill batch">
                                  Hold fits {margin.maxCraftableBatches}x{#if margin.hasOutputValuation && margin.maxBatchValueAddMinor > 0}{" "}(+{formatMinorCredits(margin.maxBatchValueAddMinor)} total {BEFORE_WORKS_FEE}){/if}
                                </span>
                              {/if}
                            {:else if margin.holdProgressText}
                              <span class="works-pill partial">{margin.holdProgressText}</span>
                            {/if}
                            {#if margin.hasOutputValuation}
                              <span class="works-pill {margin.valueAddMinor >= 0 ? 'batch' : 'neg'}">
                                {margin.valueAddMinor >= 0 ? "+" : "−"}{formatMinorCredits(Math.abs(margin.valueAddMinor))} {BEFORE_WORKS_FEE}
                              </span>
                              <span class="muted">
                                ({formatMinorCredits(margin.inputValueMinor)} in → {formatMinorCredits(margin.outputValueMinor)} @ {margin.bestSellPortName})
                              </span>
                            {:else if margin.inputValueMinor > 0}
                              <span class="muted">Est. inputs ~{formatMinorCredits(margin.inputValueMinor)}</span>
                            {/if}
                          </div>
                        {/if}
                      </div>
                      <div class="lact">
                        <button type="button" class="ghost sm" title={quoteCmd} onclick={() => onCmd(quoteCmd)}>
                          Quote{normalizedWorksBatchQty > 1 ? ` ${normalizedWorksBatchQty}x` : ""}
                        </button>
                        <button type="button" class="buybtn" title={orderCmd} onclick={() => onCmd(orderCmd)}>
                          Book{normalizedWorksBatchQty > 1 ? ` ${normalizedWorksBatchQty}x` : ""}
                        </button>
                        {#if margin && margin.maxCraftableBatches >= 2}
                          <button
                            type="button"
                            class="ghost sm"
                            aria-label={`Quote ${margin.maxCraftableBatches} batches of ${r.label}`}
                            title={`+works/quote ${r.id} ${margin.maxCraftableBatches}`}
                            onclick={() => onCmd(buildWorksQuoteCommand(r.id, margin.maxCraftableBatches))}
                          >
                            Quote {margin.maxCraftableBatches}x
                          </button>
                          <button
                            type="button"
                            class="buybtn batch-max"
                            aria-label={`Book max ${margin.maxCraftableBatches} batches of ${r.label}`}
                            title={buildWorksOrderCommand(r.id, margin.maxCraftableBatches, trimmedIndustryOrg)}
                            onclick={() => onCmd(buildWorksOrderCommand(r.id, margin.maxCraftableBatches, trimmedIndustryOrg))}
                          >
                            Book {margin.maxCraftableBatches}x
                          </button>
                        {/if}
                      </div>
                    </div>
                  {/each}
                </div>
              </section>

              <section class="tcol">
                <div class="col-filter-head">
                  <h3>Shipyard — Light &amp; Heavy Hulls ({filteredYardRecipes.length}/{YARD_RECIPES.length})</h3>
                  <div class="chip-bar" role="group" aria-label="shipyard category filters">
                    <button type="button" class="ghost sm" class:active-chip={yardCategoryFilter === "all"} onclick={() => (yardCategoryFilter = "all")}>All ({YARD_RECIPES.length})</button>
                    <button type="button" class="ghost sm" class:active-chip={yardCategoryFilter === "light_yard"} onclick={() => (yardCategoryFilter = "light_yard")}>Light Yard (6)</button>
                    <button type="button" class="ghost sm" class:active-chip={yardCategoryFilter === "heavy_yard"} onclick={() => (yardCategoryFilter = "heavy_yard")}>Stickney Heavy (11)</button>
                  </div>
                </div>
                <div class="rows">
                  {#each filteredYardRecipes as y (y.id)}
                    {@const yMargin = evaluateWorksRecipeMargin(y, app.tacsim.trade, app.tacsim.trade.stowage)}
                    {@const yOrderCmd = buildYardOrderCommand(y.id, trimmedIndustryOrg)}
                    {@const yFundCmd = trimmedIndustryOrg ? buildYardFundCommand(y.id, trimmedIndustryOrg) : null}
                    <div class="lrow">
                      <div class="lmeta">
                        <strong>
                          {y.label}
                          <span class="muted">({y.workUnits} WU)</span>
                          {#if y.heavyYardOnly}
                            <span class="works-pill partial">Heavy Yard</span>
                          {/if}
                        </strong>
                        <span class="muted">{y.inputsSummary} · {y.outputSummary}</span>
                        {#if yMargin && (yMargin.inputsReadyInHold || yMargin.holdProgressText || yMargin.inputValueMinor > 0)}
                          <div class="works-margin-row">
                            {#if yMargin.inputsReadyInHold}
                              <span class="works-pill ready">Structural Bill Ready</span>
                            {:else if yMargin.holdProgressText}
                              <span class="works-pill partial">{yMargin.holdProgressText}</span>
                            {/if}
                            {#if yMargin.inputValueMinor > 0}
                              <span class="muted">Est. bulk ~{formatMinorCredits(yMargin.inputValueMinor)} (+ parts)</span>
                            {/if}
                          </div>
                        {/if}
                      </div>
                      <div class="lact">
                        <button type="button" class="ghost sm" onclick={() => onCmd(`+yard/quote ${y.id}`)}>
                          Quote
                        </button>
                        <button type="button" class="sellbtn" title={yOrderCmd} onclick={() => onCmd(yOrderCmd)}>
                          Order Hull
                        </button>
                        {#if yFundCmd}
                          <button
                            type="button"
                            class={twice.armed(yFundCmd) ? "buybtn sm" : "ghost sm"}
                            disabled={!isAtStickneyYard}
                            title={!isAtStickneyYard
                              ? "Org treasury hull funding (+yard/fund) is available at Stickney Yards only"
                              : twice.armed(yFundCmd)
                                ? `Click again to fund ${y.label} from ${trimmedIndustryOrg} treasury (${yFundCmd})`
                                : yFundCmd}
                            onclick={() => {
                              if (!isAtStickneyYard) return;
                              sendTwice(yFundCmd);
                            }}
                          >
                            {twice.armed(yFundCmd) ? "Confirm Org Fund?" : "Fund Org"}
                          </button>
                        {/if}
                      </div>
                    </div>
                  {/each}
                </div>
              </section>
            </div>
          </div>
        {:else}
          <div class="sailing-body">
            {#if questDestPort}
              {#if questArrivedAtDest}
                <div class="quest-banner" role="status" aria-label="active quest destination">
                  <div class="qb-text">
                    <span class="qtag">[QUEST ARRIVED]{questStepTag}</span>
                    {#if app.tacsim.isAboardShip && !portAshoreBlocked}
                      <strong>DOCKED AT {questDestPort.portLabel.toUpperCase()}</strong>
                      <span class="muted">— Step ashore (+ship/leave) for {questDestPort.questTitle}</span>
                    {:else if app.tacsim.isAboardShip}
                      <strong>AT {questDestPort.portLabel.toUpperCase()}</strong>
                      <span class="muted">— {questDestPort.questTitle}</span>
                    {:else if questReadyTurnIn && !questReadyTurnIn.isSecondary}
                      <strong>AT {questDestPort.portLabel.toUpperCase()}</strong>
                      <span class="muted">
                        {#if questReadyTurnIn.canFinishNow}
                          — Ready to turn in to {questReadyTurnIn.turnInName} here
                        {:else}
                          — Return to {questReadyTurnIn.turnInName}{questReadyTurnIn.nextRoomName
                            ? ` (${questReadyTurnIn.nextRoomName})`
                            : ""}
                        {/if}
                      </span>
                    {:else if questTradeNeed}
                      <strong>AT {questDestPort.portLabel.toUpperCase()}</strong>
                      <span class="muted">
                        — {questTradeNeed.wantsSell ? "Sell" : "Buy"} {questTradeNeed.targetQuantity} × {questTradeNeed.commoditySlug.replaceAll("_", " ").toUpperCase()} at Exchange
                      </span>
                    {:else}
                      <strong>AT {questDestPort.portLabel.toUpperCase()}</strong>
                      <span class="muted">— {questDestPort.questTitle}</span>
                    {/if}
                  </div>
                  <div class="qb-text">
                    {#if app.tacsim.isAboardShip && !portAshoreBlocked}
                      <button
                        type="button"
                        class="buybtn"
                        onclick={() => {
                          onCmd("+ship/leave");
                          app.tacsim.closeModal();
                        }}
                      >
                        Step Ashore (+ship/leave)
                      </button>
                    {:else if app.tacsim.isAboardShip}
                      <button
                        type="button"
                        class="qbtn-gold"
                        onclick={() => app.tacsim.closeModal()}
                      >
                        Close
                      </button>
                    {:else if questReadyTurnIn && !questReadyTurnIn.isSecondary}
                      {#if questReadyTurnIn.canFinishNow}
                        <button
                          type="button"
                          class="buybtn"
                          onclick={() => {
                            onCmd(questReadyTurnIn.finishCmd);
                            app.tacsim.closeModal();
                          }}
                        >
                          Turn In Now (?)
                        </button>
                      {/if}
                      <button
                        type="button"
                        class="qbtn-gold"
                        onclick={() => {
                          app.tacsim.closeModal();
                          app.quests.openQuestDialog(questReadyTurnIn.key);
                        }}
                      >
                        Open Quest Dialog
                      </button>
                    {:else if questTradeNeed}
                      <button
                        type="button"
                        class="buybtn"
                        onclick={() => openTrade()}
                      >
                        Open Exchange
                      </button>
                    {:else}
                      <button
                        type="button"
                        class="qbtn-gold"
                        onclick={() => app.tacsim.closeModal()}
                      >
                        Close &amp; Walk
                      </button>
                    {/if}
                  </div>
                </div>
              {:else if questMining && questMiningHoldState === "recover"}
              <div class="quest-banner recover" role="status" aria-label="active quest rig recovery guard">
                <div class="qb-text">
                  <span class="qtag">[RECOVER RIG FIRST]{questStepTag}</span>
                  <strong>STOW {questMining.targetOreSlug.replaceAll("_", " ").toUpperCase()} BEFORE DEPARTURE</strong>
                  <span class="muted">— recover your rig into ship hold before returning to {questDestPort.portLabel}</span>
                </div>
                <div class="qb-text">
                  <button
                    type="button"
                    class="qbtn-gold recover"
                    onclick={() => onCmd("+tv/1 recover go")}
                  >
                    Recover Rig (+tv/1 recover go)
                  </button>
                  <button
                    type="button"
                    class="ghost"
                    onclick={() => (app.tacsim.activeModal = "rig")}
                  >
                    Open Vehicle Bay
                  </button>
                </div>
              </div>
              {:else}
              <div
                class="quest-banner"
                class:ready={questMiningHoldState === "stowed"}
                role="status"
                aria-label="active quest destination"
              >
                <div class="qb-text">
                  <span class="qtag">{#if questMiningHoldState === "stowed"}[ORE HOLD READY]{:else}[QUEST]{/if}{questStepTag}</span>
                  <strong>{#if questMiningHoldState === "stowed"}RETURN TO{:else}DESTINATION{/if}: {questDestPort.portLabel.toUpperCase()}</strong>
                  <span class="muted">— {questDestPort.questTitle}</span>
                </div>
                <button
                  type="button"
                  class="qbtn-gold"
                  onclick={() => (app.tacsim.selectedDestination = questDestPort.portId)}
                >
                  Select Quest Port ({questDestPort.portId})
                </button>
              </div>
              {#if sailingPreflight}
                <div
                  class="refit-check-strip"
                  aria-label="sailing pre-flight readiness"
                >
                  <span class="qtag">
                    {preflightTag(sailingPreflight.stocked)}
                  </span>
                  <span>
                    {sailingPreflight.propellantOk
                      ? `Propellant ${sailingPreflight.propellantTonnes} t`
                      : "✗ Propellant 0 t"}
                  </span>
                  <span>
                    {sailingPreflight.provisionsOk
                      ? `Stores ${sailingPreflight.provisionsDays} d`
                      : "✗ Stores 0 d"}
                  </span>
                  {#if sailingPreflight.cargoRequired}
                    <span class:ok={sailingPreflight.cargoOk}>
                      {sailingPreflight.cargoOk
                        ? `✓ ${sailingPreflight.cargoLabel} ${sailingPreflight.cargoQty}/${sailingPreflight.cargoTarget}`
                        : `✗ ${sailingPreflight.cargoLabel} ${sailingPreflight.cargoQty}/${sailingPreflight.cargoTarget}`}
                    </span>
                  {/if}
                  {#if !sailingPreflight.stocked}
                    {#if !sailingPreflight.cargoOk && !sailingPreflight.cargoNeedsBuy}
                      <span class="muted">
                        · Stow/mine {sailingPreflight.cargoLabel} (+tv/1 recover go or +chart/ground) before undocking
                      </span>
                      <button
                        type="button"
                        class="qbtn-gold"
                        onclick={() => onCmd("+tv/1 recover go")}
                      >
                        Recover Rig (+tv/1 recover go)
                      </button>
                      <button
                        type="button"
                        class="ghost sm"
                        onclick={() => onCmd("+chart/ground")}
                      >
                        Ground Chart (+chart/ground)
                      </button>
                    {:else if app.tacsim.ambient?.settledPad}
                      <span class="muted">
                        · Surface pad has no market — return to {questDestPort.portLabel} to restock
                      </span>
                    {:else if !sailingPreflight.cargoOk}
                      <span class="muted">· Buy {sailingPreflight.cargoLabel} before undocking</span>
                    {:else if sailingRestockNeed}
                      <span class="muted">· Restock {sailingRestockNeed.commoditySlug} at {sailingRestockNeed.roomName}</span>
                    {/if}
                    {#if app.tacsim.isAboardShip && !app.tacsim.ambient?.settledPad && !portAshoreBlocked && (sailingPreflight.cargoOk || sailingPreflight.cargoNeedsBuy)}
                      <button
                        type="button"
                        class="qbtn-gold"
                        onclick={() => {
                          onCmd("+ship/leave");
                          app.tacsim.closeModal();
                        }}
                      >
                        Step Ashore (+ship/leave)
                      </button>
                    {/if}
                    {#if !app.tacsim.ambient?.settledPad && (sailingPreflight.cargoOk || sailingPreflight.cargoNeedsBuy || !sailingPreflight.propellantOk || !sailingPreflight.provisionsOk)}
                      <button
                        type="button"
                        class="qbtn-gold"
                        onclick={() => openTrade()}
                      >
                        Open Exchange
                      </button>
                    {/if}
                  {/if}
                </div>
              {/if}
              {/if}
            {:else if questMining && !questMining.mineDone}
              <div class="quest-banner" role="status" aria-label="active quest surface expedition">
                <div class="qb-text">
                  <span class="qtag">[QUEST]{questStepTag}</span>
                  <strong>SURFACE EXTRACTION: {questMining.targetOreSlug.replace("_", " ").toUpperCase()}</strong>
                  <span class="muted">— pick a Ceres landing site or survey Ground Chart</span>
                </div>
                <div class="qb-text">
                  <button
                    type="button"
                    class="qbtn-gold"
                    onclick={() => (app.tacsim.selectedDestination = "commons")}
                  >
                    Select Freeport Commons (commons)
                  </button>
                  <button
                    type="button"
                    class="ghost"
                    onclick={() => onCmd("+chart/ground")}
                  >
                    Ground Chart (+chart/ground)
                  </button>
                </div>
              </div>
              {#if preExpeditionSailingPreflight}
                <div
                  class="refit-check-strip"
                  aria-label="sailing pre-flight readiness"
                >
                  <span class="qtag">
                    {preflightTag(preExpeditionSailingPreflight.stocked)}
                  </span>
                  <span>
                    {preExpeditionSailingPreflight.propellantOk
                      ? `Propellant ${preExpeditionSailingPreflight.propellantTonnes} t`
                      : "✗ Propellant 0 t"}
                  </span>
                  <span>
                    {preExpeditionSailingPreflight.provisionsOk
                      ? `Stores ${preExpeditionSailingPreflight.provisionsDays} d`
                      : "✗ Stores 0 d"}
                  </span>
                  {#if !preExpeditionSailingPreflight.stocked}
                    {#if preExpeditionSailingPreflight.restockNeed}
                      <span class="muted">
                        · Restock {preExpeditionSailingPreflight.restockNeed.commoditySlug} at {preExpeditionSailingPreflight.restockNeed.roomName}
                      </span>
                    {/if}
                    {#if app.tacsim.isAboardShip && !app.tacsim.ambient?.settledPad && !portAshoreBlocked}
                      <button
                        type="button"
                        class="qbtn-gold"
                        onclick={() => {
                          onCmd("+ship/leave");
                          app.tacsim.closeModal();
                        }}
                      >
                        Step Ashore (+ship/leave)
                      </button>
                    {/if}
                    <button
                      type="button"
                      class="qbtn-gold"
                      onclick={() => openTrade()}
                    >
                      Open Exchange
                    </button>
                  {/if}
                </div>
              {/if}
            {:else if questMining && questMining.mineDone && questMiningReturnDest}
              {#if questMiningHoldState === "recover"}
                <div class="quest-banner recover" role="status" aria-label="active quest rig recovery guard">
                  <div class="qb-text">
                    <span class="qtag">[RECOVER RIG FIRST]{questStepTag}</span>
                    <strong>STOW {questMining.targetOreSlug.replaceAll("_", " ").toUpperCase()} BEFORE DEPARTURE</strong>
                    <span class="muted">— recover your rig into ship hold before returning to {questMiningReturnDest.portLabel}</span>
                  </div>
                  <div class="qb-text">
                    <button
                      type="button"
                      class="qbtn-gold recover"
                      onclick={() => onCmd("+tv/1 recover go")}
                    >
                      Recover Rig (+tv/1 recover go)
                    </button>
                    <button
                      type="button"
                      class="ghost"
                      onclick={() => (app.tacsim.activeModal = "rig")}
                    >
                      Open Vehicle Bay
                    </button>
                  </div>
                </div>
              {:else}
                <div class="quest-banner ready" role="status" aria-label="active quest destination">
                  <div class="qb-text">
                    <span class="qtag">[ORE HOLD READY]{questStepTag}</span>
                    <strong>RETURN TO: {questMiningReturnDest.portLabel.toUpperCase()}</strong>
                    <span class="muted">— {questMiningHoldQty}t {questMining.targetOreSlug.replaceAll("_", " ")} stowed · {questMining.questTitle}</span>
                  </div>
                  <button
                    type="button"
                    class="qbtn-gold"
                    onclick={() => (app.tacsim.selectedDestination = questMiningReturnDest.portId)}
                  >
                    Select Quest Port ({questMiningReturnDest.portId})
                  </button>
                </div>
              {/if}
            {/if}
            <h3>Select Corridor Destination Port</h3>
            <div class="dest-grid">
              {#each orderedDestinations as dest (dest.id)}
                {@const isQuestDest =
                  questDestPort?.portId === dest.id ||
                  (!questDestPort && questMining && !questMining.mineDone && dest.id === "commons")}
                {@const isCurrentPort = currentVenueId === dest.id}
                {@const rt = !isCurrentPort ? routeTelemetryByPort.get(dest.id) : null}
                <button
                  type="button"
                  class="dest-card"
                  class:on={app.tacsim.selectedDestination === dest.id}
                  class:quest-match={isQuestDest}
                  class:here={isCurrentPort}
                  onclick={() => {
                    app.tacsim.selectedDestination = dest.id;
                    if (!supportsKirkwoodViaOption(currentVenueId, dest.id)) {
                      sailViaKirkwood = false;
                    }
                  }}
                >
                  <strong>
                    {#if isQuestDest}<span class="qtag">[QUEST]</span> {/if}{dest.label}{#if isCurrentPort} <span class="htag">[HERE]</span>{/if}
                  </strong>
                  <span>{dest.body}</span>
                  {#if rt}
                    <span class="dest-telemetry" class:warn={!rt.ready}>
                      {rt.realEta} · empty hull {rt.burnT}t · {rt.crewDays}d · {rt.ready ? preflightTag(true) : (rt.lowFuel ? "Low fuel" : "Low stores").toUpperCase()}
                    </span>
                  {/if}
                </button>
              {/each}
            </div>
            {#if selectedRouteAllowsKirkwood}
              <div class="via-route-row" role="group" aria-label="corridor routing mode">
                <span class="via-label">Corridor Route:</span>
                <button
                  type="button"
                  class="via-pill"
                  class:on={!effectiveSailViaKirkwood}
                  aria-pressed={!effectiveSailViaKirkwood}
                  onclick={() => (sailViaKirkwood = false)}
                >
                  Direct Torch (1 leg · faster)
                </button>
                <button
                  type="button"
                  class="via-pill"
                  class:on={effectiveSailViaKirkwood}
                  aria-pressed={effectiveSailViaKirkwood}
                  onclick={() => (sailViaKirkwood = true)}
                >
                  Via Kirkwood Depot (2 legs · customs picket)
                </button>
              </div>
            {/if}
            {#if selectedRouteTelemetry}
              <div
                class="refit-check-strip"
                role="status"
                aria-label="selected route preflight summary"
              >
                <span class="qtag">
                  {selectedRouteTelemetry.ready ? preflightTag(true) : "[CHECK SUPPLIES]"}
                </span>
                <span>
                  {effectiveSailViaKirkwood ? "Via Kirkwood (2 legs)" : `Direct (${selectedRouteTelemetry.legs} leg)`} · {selectedRouteTelemetry.realEta} ({selectedRouteTelemetry.icDays}d IC)
                </span>
                <span>
                  Empty hull: Fuel {Math.floor(Math.max(0, st.propellantKg) / 1000)}/{selectedRouteTelemetry.burnT}t
                </span>
                <span>
                  Stores {Math.max(0, Math.floor(st.provisionsCrewDays))}/{selectedRouteTelemetry.crewDays}d
                </span>
                {#if selectedRouteTripEcon && selectedRouteTelemetry.burnT > 0 && !selectedRouteTelemetry.lowFuel && !selectedRouteTripEcon.roundTripFuelReady}
                  <span class="trip-rt-badge warn">
                    Round trip short (+{selectedRouteTripEcon.roundTripFuelDeficit}t)
                  </span>
                {/if}
                {#if selectedDestCargoPayout}
                  <span class="ok">
                    Cargo: {selectedDestCargoPayout.itemSummary} → Est. ~{Math.floor(selectedDestCargoPayout.estGrossMinor / 100)}cr{#if selectedDestCargoNetPnl}{" "}({formatCargoNetPnl(selectedDestCargoNetPnl)}){/if} at {selectedDestCargoPayout.destLabel}
                  </span>
                  {#if selectedRouteTripEcon && selectedRouteTripEcon.totalBurnCostMinor > 0}
                    <span
                      class="trip-margin-badge"
                      class:profit={selectedRouteTripEcon.netTripProfitMinor > 0}
                      class:loss={selectedRouteTripEcon.netTripProfitMinor < 0}
                    >
                      Burn ~{Math.floor(selectedRouteTripEcon.totalBurnCostMinor / 100)}cr → {selectedDestCargoNetPnl?.hasBasis ? "Net Trip" : "Gross − Burn"} {selectedRouteTripEcon.netTripProfitMinor > 0 ? "+" : selectedRouteTripEcon.netTripProfitMinor < 0 ? "-" : ""}{Math.floor(Math.abs(selectedRouteTripEcon.netTripProfitMinor) / 100)}cr
                    </span>
                  {/if}
                {:else if selectedRouteEmptyHoldArb}
                  {@const arb = selectedRouteEmptyHoldArb}
                  {@const arbAsk = trade.asks.find((ask) => ask.listingId === arb.listingId)}
                  <span class="trip-empty-arb" aria-label="empty hold outbound trade prompt">
                    Empty Hold: Load <strong>{arb.itemLabel}</strong> @ {Math.floor(arb.askUnitMinor / 100)}cr → {arb.destLabel} @ {Math.floor(arb.destBidMinor / 100)}cr (+{Math.floor(arb.unitSpreadMinor / 100)}cr/t{#if arb.loadableQty > 0}, est. +{Math.floor(arb.estTotalProfitMinor / 100)}cr for {arb.loadableQty}t{/if})
                    {#if !app.tacsim.isAboardShip && arbAsk && arb.loadableQty > 0}
                      {@const arbArmed = twice.armed(arb.buyCommand, buyNames(arbAsk, arb.loadableQty))}
                      <button
                        type="button"
                        class="buybtn sm"
                        class:armed={arbArmed}
                        title={arbArmed
                          ? `Confirm spending ${Math.floor(arb.totalCostMinor / 100)}cr (${arb.buyCommand})`
                          : `Click twice to buy ${arb.loadableQty}t for ${Math.floor(arb.totalCostMinor / 100)}cr`}
                        disabled={buyOut}
                        onclick={() => buy(arbAsk, arb.loadableQty)}
                      >
                        {buying.words !== null && buying.words === arb.buyCommand
                          ? SENT
                          : arbArmed
                            ? `Confirm Buy ${arb.loadableQty}t (${Math.floor(arb.totalCostMinor / 100)}cr)`
                            : `Load ${arb.loadableQty}t ${arb.itemLabel}`}
                      </button>
                    {:else if !app.tacsim.isAboardShip}
                      <button
                        type="button"
                        class="ghost sm"
                        onclick={() => {
                          openTrade();
                        }}
                      >
                        Open Exchange
                      </button>
                    {/if}
                  </span>
                {:else if isHoldEmptyForCorridor}
                  <span class="muted">
                    Hold empty — load cargo at Exchange before departing
                  </span>
                {/if}
                {#if !selectedRouteTelemetry.ready && !portAshoreBlocked}
                  {#if app.tacsim.isAboardShip}
                    <button
                      type="button"
                      class="qbtn-gold"
                      onclick={() => {
                        app.tacsim.closeModal();
                        onCmd("+ship/leave");
                      }}
                    >
                      Step Ashore to Resupply (+ship/leave)
                    </button>
                  {:else}
                    {#if selectedRouteTopUpPlan && selectedRouteTopUpPlan.items.length > 0}
                      {#if selectedRouteTopUpPlan.canBuyAll}
                        {@render buyButton(selectedRouteTopUpPlan.items, `Top Up All (${selectedRouteTopUpPlan.totalCostText})`)}
                      {:else}
                        {#each selectedRouteTopUpPlan.items as tu (tu.slug)}
                          {@render buyButton([tu], `${tu.label} (${tu.costText})`)}
                        {/each}
                      {/if}
                    {/if}
                    <button
                      type="button"
                      class="qbtn-gold"
                      onclick={() => {
                        openTrade();
                      }}
                    >
                      Open Exchange (Top Up)
                    </button>
                  {/if}
                {/if}
              </div>
            {/if}
            {#if selectedDestBackhaul}
              <div
                class="sailing-backhaul-bar"
                role="status"
                aria-label="destination market and backhaul brief"
              >
                <div class="sbh-copy">
                  {#if selectedDestBackhaul.topBids.length > 0}
                    <span class="sbh-bids">
                      <strong>Top Bids ({selectedDestBackhaul.destPortName}):</strong>{" "}
                      {selectedDestBackhaul.topBids
                        .map((b) => `${b.goodLabel} ${Math.floor(b.bestBidMinor / 100)}cr`)
                        .join(" · ")}
                    </span>
                  {/if}
                  {#if selectedDestBackhaul.bestBackhaul}
                    {@const bh = selectedDestBackhaul.bestBackhaul}
                    <span class="sbh-leg">
                      <span class="sbh-badge">Backhaul</span>
                      Buy <strong>{bh.goodLabel}</strong> @ {Math.floor(bh.buyAskMinor / 100)}cr → <strong>{bh.sellPortName}</strong> @ {Math.floor(bh.sellBidMinor / 100)}cr (+{Math.floor(bh.unitSpreadMinor / 100)}cr/t · +{bh.roiPct}% · Est. +{Math.round(bh.estProfitMinor / 100)}cr for {bh.loadableQty}t)
                    </span>
                  {/if}
                </div>
                {#if selectedDestBackhaul.bestBackhaul}
                  {@const bh = selectedDestBackhaul.bestBackhaul}
                  {@const planTerminalPort = resolveSailingPlanTerminalPortId(
                    parsedSailingPlan.orders,
                    currentVenueId || trade.venueId || trade.hullPort,
                  )}
                  {@const needsPreDepart =
                    resolveCanonicalVenuePortId(selectedDestBackhaul.destPortId) !== planTerminalPort}
                  {@const bhNeedSlots = needsPreDepart ? 4 : 3}
                  {@const bhCmds = buildArbitrageLoopCommands({
                    goodSlug: bh.goodSlug,
                    quantity: bh.loadableQty,
                    askUnitPriceMinor: bh.buyAskMinor,
                    destPortId: bh.sellPortId,
                    remoteUnitBidMinor: bh.sellBidMinor,
                    includeConsumableFill: false,
                    viaKirkwood: false,
                    preDepartPortId: needsPreDepart ? selectedDestBackhaul.destPortId : null,
                    preDepartViaKirkwood: needsPreDepart ? effectiveSailViaKirkwood : false,
                  })}
                  {@const bhArmed = twice.armed(bhCmds)}
                  {@const bhInsufficientSlots = parsedSailingPlan.remainingSlots < bhNeedSlots}
                  <button
                    type="button"
                    class="sbh-queue-btn"
                    class:armed={bhArmed}
                    disabled={sailingPlanBlock !== null || bhInsufficientSlots}
                    title={sailingPlanBlock?.reason ??
                      (bhInsufficientSlots
                        ? `Need ${bhNeedSlots} free sailing plan slots (${parsedSailingPlan.remainingSlots} remaining)`
                        : needsPreDepart
                          ? `Click twice to queue depart to ${selectedDestBackhaul.destPortName} + backhaul buy/depart/sell legs to ${bh.sellPortName}`
                          : `Click twice to queue backhaul buy/depart/sell legs from ${selectedDestBackhaul.destPortName} to ${bh.sellPortName}`)}
                    onclick={() => {
                      if (sailingPlanBlock || bhInsufficientSlots) return;
                      if (twice.press(bhCmds)) fileSailingRun(bhCmds);
                    }}
                  >
                    {#if bhArmed}
                      {needsPreDepart
                        ? `Confirm Depart + Backhaul (+${Math.round(bh.estProfitMinor / 100)}cr)`
                        : `Confirm Backhaul (+${Math.round(bh.estProfitMinor / 100)}cr)`}
                    {:else}
                      Queue Backhaul (+{Math.round(bh.estProfitMinor / 100)}cr)
                    {/if}
                  </button>
                {/if}
              </div>
            {/if}
            <div class="act-row">
              <button
                type="button"
                class="buybtn"
                disabled={sailingPlanBlock !== null}
                title={sailingPlanBlock?.reason ?? selectedPlanCmd}
                onclick={() => {
                  if (sailingPlanBlock) return;
                  onCmd(
                    formatCorridorPlanCommand(
                      "plan",
                      app.tacsim.selectedDestination,
                      effectiveSailViaKirkwood,
                      currentVenueId,
                    ),
                  );
                }}
              >
                File Sailing Plan ({selectedPlanCmd})
              </button>
              <button type="button" class="ghost" onclick={() => onCmd("+ship/orders")}>
                Inspect Orders (+ship/orders)
              </button>
              <button
                type="button"
                class="sellbtn"
                class:warn-undock={Boolean(!sailingUndockBlock && selectedRouteTelemetry && !selectedRouteTelemetry.ready)}
                disabled={sailingUndockBlock !== null}
                title={sailingUndockBlock?.reason ?? selectedUndockCmd}
                onclick={() => {
                  if (sailingUndockBlock) return;
                  onCmd(
                    formatCorridorPlanCommand(
                      "undock",
                      app.tacsim.selectedDestination,
                      effectiveSailViaKirkwood,
                      currentVenueId,
                    ),
                  );
                }}
              >
                {#if sailingUndockBlock}
                  {sailingUndockBlock.label}
                {:else if selectedRouteTelemetry && !selectedRouteTelemetry.ready}
                  {selectedRouteTelemetry.lowFuel ? "Low Fuel — " : "Low Stores — "}Clear & Undock ({selectedUndockCmd})
                {:else}
                  Clear & Undock ({selectedUndockCmd})
                {/if}
              </button>
            </div>
            <section class="sailing-itinerary" aria-label="filed sailing plan orders">
              <div class="sailing-itinerary-head">
                <div class="sailing-itinerary-title">
                  <strong>Filed Sailing Plan Itinerary</strong>
                  {#if parsedSailingPlan.orders.length > 0}
                    <span
                      class="plan-state-pill"
                      class:paused={parsedSailingPlan.planState === "paused"}
                      class:held={parsedSailingPlan.planState === "held"}
                    >
                      {parsedSailingPlan.planState}
                    </span>
                    {#if parsedSailingPlan.revision > 0}
                      <span class="muted">Rev {parsedSailingPlan.revision}</span>
                    {/if}
                    <span class="muted">
                      ({parsedSailingPlan.activeOrderCount}/{MAX_SAILING_PLAN_ORDERS} {parsedSailingPlan.activeOrderCount === 1 ? "leg" : "legs"}{#if parsedSailingPlan.orders.length > parsedSailingPlan.activeOrderCount}{" "}· {parsedSailingPlan.orders.length - parsedSailingPlan.activeOrderCount} done{/if})
                    </span>
                    {#if parsedSailingPlan.isQueueFull}
                      <span class="plan-state-pill held">Queue Full</span>
                    {/if}
                  {/if}
                </div>
                <div class="act-row">
                  {#if parsedSailingPlan.orders.length > 0}
                    {#if parsedSailingPlan.planState === "paused" || parsedSailingPlan.planState === "held"}
                      <button
                        type="button"
                        class="buybtn sm"
                        onclick={() => {
                          onCmd("+ship/order resume");
                        }}
                      >
                        Resume Plan
                      </button>
                    {:else}
                      <button
                        type="button"
                        class="ghost sm"
                        onclick={() => {
                          onCmd("+ship/order pause");
                        }}
                      >
                        Pause Plan
                      </button>
                    {/if}
                    <button
                      type="button"
                      class={twice.armed("+ship/order clear", clearPlanNames) ? "sellbtn sm" : "ghost sm"}
                      onclick={() => {
                        if (!twice.press("+ship/order clear", clearPlanNames)) return;
                        onCmd("+ship/order clear");
                        runQuery("+ship/orders");
                      }}
                    >
                      {twice.armed("+ship/order clear", clearPlanNames) ? "Confirm Clear?" : "Clear Plan"}
                    </button>
                  {/if}
                  <button
                    type="button"
                    class="ghost sm"
                    onclick={() => {
                      runQuery("+ship/orders");
                    }}
                  >
                    Refresh Orders
                  </button>
                </div>
              </div>
              {#if sailingPlanPnl}
                <div
                  class="sailing-pnl-bar"
                  class:neg={sailingPlanPnl.buyLegs > 0 && sailingPlanPnl.sellLegs > 0 && sailingPlanPnl.estNetMarginMinor < 0}
                  role="status"
                  aria-label="filed sailing plan profit forecast"
                >
                  <span>{sailingPlanPnl.summaryText}</span>
                </div>
              {/if}
              {#if parsedSailingPlan.nextDue || parsedSailingPlan.holdReason}
                <div class="sailing-itinerary-notice">
                  {#if parsedSailingPlan.nextDue}
                    <span>Next due: <strong>{parsedSailingPlan.nextDue}</strong></span>
                  {/if}
                  {#if parsedSailingPlan.holdReason}
                    <span class="warn-txt">{parsedSailingPlan.holdReason}</span>
                  {/if}
                </div>
              {/if}
              {#if parsedSailingPlan.orders.length > 0}
                <div class="sailing-order-list">
                  {#each parsedSailingPlan.orders as ord (ord.orderId)}
                    <div
                      class="sailing-order-card"
                      class:next={ord.isNext}
                      class:terminal={ord.isTerminal}
                      class:held={ord.status === "held"}
                    >
                      <div class="sailing-order-meta">
                        <span class="order-seq">#{ord.orderId}</span>
                        <strong>{ord.summary}</strong>
                        {#if ord.portLabel}
                          <span class="muted">@ {ord.portLabel}</span>
                        {/if}
                        <span class="order-status-pill" data-status={ord.status}>
                          {ord.status}
                        </span>
                      </div>
                      {#if !ord.isTerminal && !ord.isInflight}
                        <div class="act-row">
                          <button
                            type="button"
                            class="ghost sm"
                            aria-label={`Move order #${ord.orderId} up`}
                            disabled={!ord.canMoveUp}
                            title={ord.moveUpCommand ?? "Cannot move earlier in queue"}
                            onclick={() => {
                              if (!ord.moveUpCommand) return;
                              onCmd(ord.moveUpCommand);
                              runQuery("+ship/orders");
                            }}
                          >
                            Up
                          </button>
                          <button
                            type="button"
                            class="ghost sm"
                            aria-label={`Move order #${ord.orderId} down`}
                            disabled={!ord.canMoveDown}
                            title={ord.moveDownCommand ?? "Already at end of queue"}
                            onclick={() => {
                              if (!ord.moveDownCommand) return;
                              onCmd(ord.moveDownCommand);
                              runQuery("+ship/orders");
                            }}
                          >
                            Down
                          </button>
                          <button
                            type="button"
                            class="ghost sm"
                            onclick={() => {
                              onCmd(ord.skipCommand);
                              runQuery("+ship/orders");
                            }}
                          >
                            Skip
                          </button>
                          <button
                            type="button"
                            class="sellbtn sm"
                            onclick={() => sendTwice(ord.strikeCommand, `strikes "${ord.summary}"`)}
                          >
                            {twice.armed(ord.strikeCommand, `strikes "${ord.summary}"`) ? "Confirm Strike" : "Strike"}
                          </button>
                        </div>
                      {/if}
                    </div>
                  {/each}
                </div>
              {:else}
                <p class="muted sailing-empty-hint">
                  No standing sailing orders filed yet. Pick a destination above and click File Sailing Plan, or click Refresh Orders to sync from the port registry.
                </p>
              {/if}
              <div class="leg-builder" aria-label="sailing order leg builder">
                <div class="leg-builder-top">
                  <strong>+ Add Standing Order Leg</strong>
                  <div class="act-row">
                    {#if topSailingBulletinLoop}
                      <button
                        type="button"
                        class="buybtn sm"
                        disabled={sailingPlanBlock !== null || parsedSailingPlan.remainingSlots < 3}
                        title={sailingPlanBlock?.reason ??
                          (parsedSailingPlan.remainingSlots < 3
                            ? `Need 3 free queue slots (${parsedSailingPlan.activeOrderCount}/${MAX_SAILING_PLAN_ORDERS} active)`
                            : `Queue full buy -> depart -> sell loop for ${topSailingBulletinLoop.goodLabel}`)}
                        onclick={() => {
                          if (!sailingPlanBlock && parsedSailingPlan.remainingSlots >= 3 && topSailingBulletinLoop) {
                            const cmds = buildArbitrageLoopCommands({
                              goodSlug: topSailingBulletinLoop.goodSlug,
                              quantity: topSailingBulletinLoop.holdLoadQty,
                              askUnitPriceMinor: topSailingBulletinLoop.buyAskMinor,
                              destPortId: topSailingBulletinLoop.sellPortId,
                              remoteUnitBidMinor: topSailingBulletinLoop.sellBidMinor,
                            });
                            fileSailingRun(cmds);
                          }
                        }}
                      >
                        {sailingPlanBlock
                          ? sailingPlanBlock.label
                          : parsedSailingPlan.remainingSlots < 3
                            ? `Need 3 Slots (${parsedSailingPlan.activeOrderCount}/${MAX_SAILING_PLAN_ORDERS})`
                            : `Queue Top Loop: ${topSailingBulletinLoop.holdLoadQty}t ${topSailingBulletinLoop.goodLabel} → ${topSailingBulletinLoop.sellPortName} (+${Math.round(topSailingBulletinLoop.estLoadProfitMinor / 100)}cr)`}
                      </button>
                    {/if}
                    {#each [
                      { id: "buy", label: "Buy" },
                      { id: "sell", label: "Sell" },
                      { id: "depart", label: "Depart" },
                      { id: "await", label: "Await Rigs" },
                      { id: "stop", label: "Stop" },
                    ] as const as act (act.id)}
                      <button
                        type="button"
                        class="qchip"
                        class:on={legActionDraft === act.id}
                        onclick={() => {
                          legActionDraft = act.id;
                          if (act.id === "buy" && legQtyModeDraft === "all") legQtyModeDraft = "count";
                          if (act.id === "sell" && legQtyModeDraft === "fill") legQtyModeDraft = "all";
                        }}
                      >
                        {act.label}
                      </button>
                    {/each}
                    <button
                      type="button"
                      class="ghost sm"
                      disabled={parsedSailingPlan.remainingSlots < 2}
                      title={parsedSailingPlan.remainingSlots < 2
                        ? `Need 2 free queue slots (${parsedSailingPlan.activeOrderCount}/${MAX_SAILING_PLAN_ORDERS} active)`
                        : "Queue propellant + provisions fill orders"}
                      onclick={() => {
                        if (parsedSailingPlan.remainingSlots < 2) return;
                        fileSailingRun([
                          "+ship/order buy propellant fill short=partial",
                          "+ship/order buy provisions fill short=partial",
                        ]);
                      }}
                    >
                      + Auto-Refuel &amp; Stores
                    </button>
                  </div>
                </div>
                <div class="leg-builder-controls">
                  {#if legActionDraft === "buy" || legActionDraft === "sell"}
                    <select
                      class="mini-select"
                      aria-label="order leg commodity"
                      bind:value={legGoodDraft}
                      onchange={() => {
                        if (legQtyModeDraft === "fill" && !legBuilderIsConsumable) {
                          legQtyModeDraft = "count";
                        }
                      }}
                    >
                      {#each HISTORY_GOODS as g (g.code)}
                        <option value={g.code}>{g.label}</option>
                      {/each}
                    </select>
                    <div class="act-row">
                      <button
                        type="button"
                        class="qchip"
                        class:on={legQtyModeDraft === "count"}
                        onclick={() => (legQtyModeDraft = "count")}
                      >
                        Qty
                      </button>
                      {#if legActionDraft === "buy" && legBuilderIsConsumable}
                        <button
                          type="button"
                          class="qchip"
                          class:on={legQtyModeDraft === "fill"}
                          onclick={() => (legQtyModeDraft = "fill")}
                        >
                          Fill
                        </button>
                      {/if}
                      {#if legActionDraft === "sell"}
                        <button
                          type="button"
                          class="qchip"
                          class:on={legQtyModeDraft === "all"}
                          onclick={() => (legQtyModeDraft = "all")}
                        >
                          All
                        </button>
                      {/if}
                    </div>
                    {#if legQtyModeDraft === "count"}
                      <input
                        type="number"
                        min="1"
                        step="1"
                        class="mini-input num"
                        aria-label="order leg quantity"
                        bind:value={legQtyDraft}
                      />
                    {/if}
                    <input
                      type="number"
                      min="1"
                      step="1"
                      class="mini-input num"
                      aria-label="order leg price limit credits"
                      bind:value={legPriceLimitDraft}
                      placeholder={legActionDraft === "buy" ? "Max cr" : "Min cr"}
                    />
                    <select
                      class="mini-select"
                      aria-label="order leg short policy"
                      bind:value={legShortPolicyDraft}
                    >
                      <option value="partial">Short: Partial</option>
                      <option value="skip">Short: Skip</option>
                      <option value="hold">Short: Hold</option>
                    </select>
                  {:else if legActionDraft === "depart"}
                    <span class="muted">
                      Destination: <strong>{app.tacsim.selectedDestination}</strong>{#if effectiveSailViaKirkwood}{" "}(via Kirkwood){/if}
                    </span>
                    <select
                      class="mini-select"
                      aria-label="depart schedule at preset"
                      bind:value={legDepartAtDraft}
                    >
                      {#each DEPART_AT_PRESETS as p (p.value)}
                        <option value={p.value}>{p.label}</option>
                      {/each}
                    </select>
                    <input
                      type="text"
                      class="mini-input"
                      aria-label="depart schedule custom at"
                      bind:value={legDepartAtDraft}
                      placeholder="at= HH:MM | +Nh"
                    />
                    <select
                      class="mini-select"
                      aria-label="depart window until preset"
                      bind:value={legDepartUntilDraft}
                    >
                      {#each DEPART_UNTIL_PRESETS as p (p.value)}
                        <option value={p.value}>{p.label}</option>
                      {/each}
                    </select>
                    <select
                      class="mini-select"
                      aria-label="depart cruise throttle"
                      bind:value={legDepartThrottleDraft}
                    >
                      {#each DEPART_THROTTLE_PRESETS as p (p.permille)}
                        <option value={p.permille}>{p.label}</option>
                      {/each}
                    </select>
                  {:else if legActionDraft === "await"}
                    <select
                      class="mini-select"
                      aria-label="await rig target"
                      bind:value={legAwaitRigSlotDraft}
                    >
                      <option value={0}>All Surface Rigs</option>
                      {#each Array.from({ length: MAX_BAY_RIG_SLOTS }, (_, i) => i + 1) as slotNo (slotNo)}
                        <option value={slotNo}>Rig #{slotNo}</option>
                      {/each}
                    </select>
                    <input
                      type="number"
                      min="1"
                      max={MAX_AWAIT_RIG_IC_HOURS}
                      step="1"
                      class="mini-input num"
                      aria-label="await rig max IC hours"
                      bind:value={legAwaitUntilHoursDraft}
                      placeholder={`Cap h (${MAX_AWAIT_RIG_IC_HOURS})`}
                    />
                    <span class="muted">
                      Wait for {legAwaitRigSlotDraft > 0 ? `Rig #${legAwaitRigSlotDraft}` : "all rigs"} to park in bay before departing.
                    </span>
                  {:else}
                    <span class="muted">Halt execution at this stop point in the itinerary.</span>
                  {/if}
                  <button
                    type="button"
                    class="buybtn sm"
                    disabled={parsedSailingPlan.isQueueFull || legBuilderPreviewCmd === null || departLegBlocked}
                    title={parsedSailingPlan.isQueueFull
                      ? `Queue full (${parsedSailingPlan.activeOrderCount}/${MAX_SAILING_PLAN_ORDERS} active orders max)`
                      : departLegBlocked
                        ? sailingUndockBlock?.reason
                        : legBuilderPreviewCmd ?? undefined}
                    onclick={() => {
                      if (parsedSailingPlan.isQueueFull || departLegBlocked || !legBuilderPreviewCmd) return;
                      onCmd(legBuilderPreviewCmd);
                      runQuery("+ship/orders");
                    }}
                  >
                    {parsedSailingPlan.isQueueFull
                      ? `Queue Full (${parsedSailingPlan.activeOrderCount}/${MAX_SAILING_PLAN_ORDERS})`
                      : "Queue Leg"}
                  </button>
                </div>
                {#if sailingLegPreview}
                  <div
                    class="leg-preview-strip"
                    class:warn={sailingLegPreview.hasWarning}
                    role="status"
                    aria-label="order leg budget and margin preview"
                  >
                    <span class="lps-pill" class:warn={sailingLegPreview.hasWarning}>
                      {sailingLegPreview.hasWarning ? "Leg Check" : "Leg Fit"}
                    </span>
                    <span class="lps-text">{sailingLegPreview.summaryText}</span>
                    {#if sailingLegPreview.recommendedClampQty > 0}
                      {@const clampTarget = sailingLegPreview.recommendedClampQty}
                      <button
                        type="button"
                        class="ghost sm lps-clamp-btn"
                        onclick={() => {
                          legQtyModeDraft = "count";
                          legQtyDraft = clampTarget;
                        }}
                      >
                        Clamp to {clampTarget}
                      </button>
                    {/if}
                  </div>
                {/if}
              </div>
            </section>
          </div>
        {/if}

      {:else if modal === "coop"}
        <header class="mhead">
          <h2>CO-OP FIRST CAPTAIN PROGRAMME DESK</h2>
          <button type="button" class="ghost" onclick={() => app.tacsim.closeModal()}>✕</button>
        </header>
        {#if questCoopAction}
          <div
            class="quest-banner"
            class:ready={Boolean(questCoopAction.kind === "refit" && refitHoldReadiness?.ready)}
            role="status"
            aria-label="active quest coop guidance"
          >
            <div class="qb-text">
              <span class="qtag">
                {#if questCoopAction.kind === "refit" && refitHoldReadiness && !refitHoldReadiness.ready}
                  [CLEAR HOLD FIRST]
                {:else if questCoopAction.kind === "refit" && refitHoldReadiness?.ready}
                  [READY TO REFIT]
                {:else}
                  [QUEST]
                {/if}{questStepTag}
              </span>
              <strong>{questCoopAction.label.toUpperCase()}</strong>
              <span class="muted">— {questCoopAction.questTitle}</span>
            </div>
            {#if questCoopAction.kind === "refit"}
              {#if refitHoldReadiness && !refitHoldReadiness.ready}
                <button
                  type="button"
                  class="qbtn-gold"
                  onclick={() => {
                    openTrade();
                  }}
                >
                  Open Exchange to Clear Hold
                </button>
              {:else}
                <button
                  type="button"
                  class="qbtn-gold"
                  onclick={() => onCmd(questCoopAction.command)}
                >
                  Refit Dray-P Now
                </button>
              {/if}
            {:else}
              <button
                type="button"
                class="qbtn-gold"
                onclick={submitCoopEnroll}
              >
                Enroll Now
              </button>
            {/if}
          </div>
          {#if refitHoldReadiness}
            <div class="refit-check-strip" class:ready={refitHoldReadiness.ready} aria-label="refit hold readiness">
              <span class="qtag">{refitHoldReadiness.ready ? "[READY TO REFIT]" : "[CLEAR HOLD FIRST]"}</span>
              <span class:ok={refitHoldReadiness.cargoEmpty}>
                {refitHoldReadiness.cargoEmpty
                  ? "✓ Cargo empty"
                  : `✗ Cargo ${(refitHoldReadiness.cargoKg / 1000).toFixed(1)} t`}
              </span>
              <span class="muted">Stores {refitHoldReadiness.provisionsCrewDays} d OK</span>
              <span class="muted">Propellant {refitHoldReadiness.propellantTonnes} t OK</span>
            </div>
          {/if}
        {:else if questMiningHoldState === "recover" && questMining}
          <div class="quest-banner recover" role="status" aria-label="active quest rig recovery required">
            <div class="qb-text">
              <span class="qtag">[RECOVER RIG FIRST]{questStepTag}</span>
              <strong>STOW MINED {questMining.targetOreSlug.replaceAll("_", " ").toUpperCase()}</strong>
              <span class="muted">— Recover surface rig (+tv/1 recover go) before returning to turn in</span>
            </div>
            <button
              type="button"
              class="qbtn-gold recover"
              onclick={() => {
                onCmd("+tv/1 recover go");
                app.tacsim.closeModal();
              }}
            >
              Recover Rig (+tv/1 recover go)
            </button>
          </div>
        {:else if questReadyTurnIn}
          <div class="quest-banner ready" role="status" aria-label="active quest coop ready to turn in">
            <div class="qb-text">
              <span class="qtag">[QUEST READY]{questReadyTurnIn.stepTag}</span>
              <strong>{questReadyTurnIn.title}</strong>
              <span class="muted">
                {#if questReadyTurnIn.canFinishNow}
                  — Ready to turn in to {questReadyTurnIn.turnInName} here
                {:else}
                  — Return to {questReadyTurnIn.turnInName}{questReadyTurnIn.nextRoomName
                    ? ` (${questReadyTurnIn.nextRoomName})`
                    : ""}
                {/if}
              </span>
            </div>
            <div class="qb-text">
              {#if questReadyTurnIn.canFinishNow}
                <button
                  type="button"
                  class="buybtn"
                  onclick={() => {
                    onCmd(questReadyTurnIn.finishCmd);
                    app.tacsim.closeModal();
                  }}
                >
                  Turn In Now (?)
                </button>
              {/if}
              <button
                type="button"
                class="qbtn-gold"
                onclick={() => {
                  app.tacsim.closeModal();
                  app.quests.openQuestDialog(questReadyTurnIn.key);
                }}
              >
                Open Quest Dialog
              </button>
            </div>
          </div>
        {/if}
        {#if showPostEnrollCharterCard}
          <div class="coop-charter-card ready" role="status" aria-label="active charter hull status">
            <div class="cc-copy">
              <span class="cc-badge">Active Charter</span>
              <strong>{activeCharterHullName}</strong>
              {#if st}
                <span class="cc-vitals">
                  · Fuel {Math.floor(Math.max(0, st.propellantKg ?? 0) / 1000)}/{Math.round(Math.max(0, st.propellantMaxKg ?? 0) / 1000)}t · Stores {Math.max(0, Math.floor(st.provisionsCrewDays ?? 0))}d · Hold {Math.floor(Math.max(0, st.cargoKg ?? 0) / 1000)}/{Math.round(Math.max(0, st.cargoMaxKg ?? 0) / 1000)}t
                </span>
              {/if}
            </div>
            <div class="cc-btns">
              <button
                type="button"
                class="buybtn"
                onclick={() => {
                  openTrade();
                }}
              >
                Open Exchange (Fuel &amp; Cargo)
              </button>
              {#if !app.tacsim.isAboardShip}
                <button
                  type="button"
                  class="ghost"
                  onclick={() => {
                    app.tacsim.closeModal();
                    onCmd("+ship/board");
                  }}
                >
                  Board Ship (+ship/board)
                </button>
              {:else}
                <button
                  type="button"
                  class="ghost"
                  onclick={() => {
                    app.tacsim.activeModal = "sailing";
                  }}
                >
                  Sailing Plan
                </button>
              {/if}
            </div>
          </div>
        {:else}
          <div class="coop-charter-card specs" role="region" aria-label="starter dray charter specs">
            <div class="cc-copy">
              <span class="cc-badge">Starter Dray</span>
              <strong>Dray Bulk Hauler</strong>
              <span class="cc-vitals">
                · {UNITS.dray.cargo_kg / 1000}t cargo hold · {UNITS.dray.propellant_kg / 1000}t propellant tank
              </span>
            </div>
            <div class="cc-sub">
              0 cr upfront · Co-op takes its lay from settled cargo sales until buyout.
            </div>
          </div>
        {/if}
        <section class="standing-strip" aria-label="credit and prospecting license badges">
          <div class="standing-card">
            <div class="standing-head">
              <strong>Credit Line</strong>
              <button type="button" class="ghost sm" onclick={() => askFinance("credit")}>Refresh</button>
            </div>
            {#if creditView.state === "not_here"}
              <span class="muted">No credit account open yet — enroll to open Ceres Clearing credit.</span>
            {:else}
              <PortSection view={creditView} onRefresh={() => askFinance("credit")}>
                {#snippet children(section)}
                  {@const credit = creditLine(section)}
                  <div class="standing-body">
                    <span class="cr">{credit.available} available</span>
                    <span class="muted">
                      Posted {credit.posted} · Held {credit.held}
                    </span>
                  </div>
                {/snippet}
              </PortSection>
            {/if}
          </div>

          <div class="standing-card">
            <div class="standing-head">
              <strong>Prospecting License</strong>
              {#if parsedAccountStanding.license}
                <span
                  class="lic-pill"
                  class:active={parsedAccountStanding.license.state === "active"}
                  class:warn={parsedAccountStanding.license.state === "grace" || parsedAccountStanding.license.state === "preview"}
                  class:bad={parsedAccountStanding.license.state === "none" || parsedAccountStanding.license.state === "lapsed" || parsedAccountStanding.license.state === "suspended"}
                >
                  {parsedAccountStanding.license.badgeLabel}
                </span>
              {:else}
                <span class="lic-pill">Unchecked</span>
              {/if}
            </div>
            <div class="standing-body">
              <span class="muted">
                {parsedAccountStanding.license
                  ? parsedAccountStanding.license.detailText
                  : "Freeport Registry mining license — check status or renew anywhere."}
              </span>
              <div class="act-row">
                <button type="button" class="ghost sm" onclick={() => runQuery("+license")}>Check License</button>
                <button type="button" class="ghost sm" onclick={() => runQuery("+license/buy")}>Quote Fee</button>
                {#if parsedAccountStanding.license?.state !== "suspended"}
                  <button
                    type="button"
                    class="buybtn sm"
                    onclick={buyLicense}
                  >
                    {twice.armed(LICENSE_BUY)
                      ? "Confirm License"
                      : parsedAccountStanding.license?.state === "active" || parsedAccountStanding.license?.state === "grace"
                        ? "Extend License"
                        : "Buy License"}
                  </button>
                {/if}
              </div>
            </div>
          </div>
        </section>

        <section class="standing-card treasury-desk" aria-label="org treasury, escrow holds, obligations, and contracts governance">
          <div class="standing-head">
            <strong>Treasury, Escrow &amp; Contracts Governance</strong>
            <div class="act-row">
              <button type="button" class="ghost sm" onclick={() => runQuery(formatAccountListCommand())}>
                Accounts
              </button>
              <button type="button" class="ghost sm" onclick={() => runQuery(formatEconApprovalsCommand())}>
                Approvals
              </button>
              <button type="button" class="ghost sm" onclick={() => runQuery(formatHoldListCommand())}>
                Holds
              </button>
              <button type="button" class="ghost sm" onclick={() => runQuery(formatObligationListCommand())}>
                Obligations
              </button>
              <button type="button" class="ghost sm" onclick={() => runQuery(formatContractListCommand())}>
                Contracts
              </button>
            </div>
          </div>
          <div class="act-row" role="group" aria-label="treasury transfer and escrow hold composer">
            <input
              type="text"
              class="mini-input"
              aria-label="treasury source account id"
              bind:value={treasuryFromAcctDraft}
              placeholder="From acct #id"
            />
            <input
              type="text"
              class="mini-input"
              aria-label="treasury destination account id"
              bind:value={treasuryToAcctDraft}
              placeholder="To acct #id"
            />
            <input
              type="number"
              class="mini-input num"
              aria-label="treasury amount credits"
              bind:value={treasuryAmountCrDraft}
              min="0.01"
              step="1"
            />
            <input
              type="text"
              class="mini-input"
              aria-label="treasury asset dbref or hold reason"
              bind:value={treasuryAssetOrReasonDraft}
              placeholder="Asset #id or hold note"
            />
            <button
              type="button"
              class="buybtn sm"
              class:armed={twice.armed(treasuryPayPreviewCmd)}
              disabled={treasuryPayPreviewCmd === null}
              title={treasuryPayPreviewCmd ?? "Enter source acct #, destination acct #, and positive credit amount"}
              onclick={() => sendTwice(treasuryPayPreviewCmd)}
            >
              {twice.armed(treasuryPayPreviewCmd)
                ? `Confirm Pay (${creditsToMinorInt(treasuryAmountCrDraft)} minor)`
                : "Pay (@econ/pay)"}
            </button>
            <button
              type="button"
              class="sellbtn sm"
              class:armed={twice.armed(treasuryHoldPreviewCmd)}
              disabled={treasuryHoldPreviewCmd === null}
              title={treasuryHoldPreviewCmd ?? "Enter source acct # and positive credit amount"}
              onclick={() => sendTwice(treasuryHoldPreviewCmd)}
            >
              {twice.armed(treasuryHoldPreviewCmd) ? "Confirm Hold" : "Place Hold"}
            </button>
          </div>
          {#if parsedTreasuryDesk.latestNotice}
            <div class="muted" role="status">{parsedTreasuryDesk.latestNotice}</div>
          {/if}
          {#if parsedTreasuryDesk.accounts.length > 0}
            <div class="treasury-sublist" aria-label="visible treasury accounts">
              {#each parsedTreasuryDesk.accounts as acct (acct.id)}
                <div class="act-row">
                  <span>
                    <strong>#{acct.id} {acct.name}</strong> ({acct.instrument}) · <span class="cr">{acct.balanceText}</span> · [{acct.status}]{#if acct.hasApprovalRule}{" "}· Approval Rule{/if}
                  </span>
                  <button type="button" class="ghost sm" onclick={() => (treasuryFromAcctDraft = `#${acct.id}`)}>From</button>
                  <button type="button" class="ghost sm" onclick={() => (treasuryToAcctDraft = `#${acct.id}`)}>To</button>
                  <button type="button" class="ghost sm" onclick={() => runQuery(acct.showCommand)}>Inspect</button>
                  <button type="button" class="ghost sm" onclick={() => runQuery(acct.historyCommand)}>History</button>
                  <button type="button" class="ghost sm" onclick={() => runQuery(acct.holdsCommand)}>Holds</button>
                </div>
              {/each}
              {@render notShown(parsedTreasuryDesk.notShown.accounts)}
            </div>
          {/if}
          {#if parsedTreasuryDesk.approvals.length > 0}
            <div class="treasury-sublist" aria-label="pending treasury approvals">
              {#each parsedTreasuryDesk.approvals as req (req.id)}
                <div class="act-row">
                  <span>
                    <strong>Approval #{req.id}</strong> · by {req.requester} · {req.approvalCount} signed · {req.accountsText}{#if req.isYours}{" "}· (Yours — 4-eyes){/if}{#if req.alreadyApproved}{" "}· [Approved]{/if}
                  </span>
                  <button
                    type="button"
                    class="buybtn sm"
                    class:armed={twice.armed(formatEconApprovalDecisionCommand(req.id, true))}
                    disabled={!req.canDecide}
                    title={req.canDecide ? req.approveCommand : "Four-eyes rule: cannot approve own or already-signed request"}
                    onclick={() => sendTwice(formatEconApprovalDecisionCommand(req.id, true))}
                  >
                    {twice.armed(formatEconApprovalDecisionCommand(req.id, true)) ? "Confirm Approve" : "Approve"}
                  </button>
                  <button
                    type="button"
                    class="sellbtn sm"
                    class:armed={twice.armed(formatEconApprovalDecisionCommand(req.id, false))}
                    disabled={!req.canDecide}
                    title={req.canDecide ? req.denyCommand : "Cannot deny own or already-signed request"}
                    onclick={() => sendTwice(formatEconApprovalDecisionCommand(req.id, false))}
                  >
                    {twice.armed(formatEconApprovalDecisionCommand(req.id, false)) ? "Confirm Deny" : "Deny"}
                  </button>
                </div>
              {/each}
              {@render notShown(parsedTreasuryDesk.notShown.approvals)}
            </div>
          {/if}
          {#if parsedTreasuryDesk.holds.length > 0}
            <div class="treasury-sublist" aria-label="escrow holds">
              {#each parsedTreasuryDesk.holds as h (h.id)}
                {@const captureCmd = formatHoldCaptureCommand(h.id, treasuryToAcctDraft, treasuryAmountCrDraft)}
                <div class="act-row">
                  <span>
                    <strong>Hold #{h.id}</strong> · {h.accountText} · {h.amountText} · [{h.status}]
                  </span>
                  <button type="button" class="ghost sm" onclick={() => runQuery(h.showCommand)}>Inspect</button>
                  {#if h.isActive}
                    <button
                      type="button"
                      class="sellbtn sm"
                      class:armed={twice.armed(h.releaseCommand)}
                      onclick={() => sendTwice(h.releaseCommand)}
                    >
                      {twice.armed(h.releaseCommand) ? "Confirm Release" : "Release"}
                    </button>
                    <button
                      type="button"
                      class="buybtn sm"
                      class:armed={twice.armed(captureCmd)}
                      disabled={captureCmd === null}
                      title={captureCmd ?? "Set To acct # and credit amount above to capture"}
                      onclick={() => sendTwice(captureCmd)}
                    >
                      {twice.armed(captureCmd) ? "Confirm Capture" : "Capture"}
                    </button>
                  {/if}
                </div>
              {/each}
              {@render notShown(parsedTreasuryDesk.notShown.holds)}
            </div>
          {/if}
          {#if parsedTreasuryDesk.obligations.length > 0}
            <div class="treasury-sublist" aria-label="recurring obligations">
              {#each parsedTreasuryDesk.obligations as ob (ob.id)}
                <div class="act-row">
                  <span>
                    <strong>Obligation #{ob.id}</strong> · {ob.debitAccount} → {ob.creditAccount} · {ob.amountText} · [{ob.status}]
                  </span>
                  <button type="button" class="ghost sm" onclick={() => runQuery(ob.showCommand)}>Inspect</button>
                  {#if ob.isDelinquent}
                    <button
                      type="button"
                      class="buybtn sm"
                      class:armed={twice.armed(ob.reinstateCommand)}
                      onclick={() => sendTwice(ob.reinstateCommand)}
                    >
                      {twice.armed(ob.reinstateCommand) ? "Confirm Reinstate" : "Reinstate"}
                    </button>
                  {/if}
                  <button
                    type="button"
                    class="ghost sm"
                    class:armed={twice.armed(ob.advanceCommand)}
                    onclick={() => sendTwice(ob.advanceCommand)}
                  >
                    {twice.armed(ob.advanceCommand) ? "Confirm Advance" : "Advance"}
                  </button>
                  <button
                    type="button"
                    class="sellbtn sm"
                    class:armed={twice.armed(ob.cancelCommand)}
                    onclick={() => sendTwice(ob.cancelCommand)}
                  >
                    {twice.armed(ob.cancelCommand) ? "Confirm Cancel" : "Cancel"}
                  </button>
                </div>
              {/each}
              {@render notShown(parsedTreasuryDesk.notShown.obligations)}
            </div>
          {/if}
          {#if parsedTreasuryDesk.contracts.length > 0}
            <div class="treasury-sublist" aria-label="bilateral contracts">
              {#each parsedTreasuryDesk.contracts as c (c.id)}
                {@const lowState = c.state.toLowerCase()}
                <div class="act-row">
                  <span>
                    <strong>Contract #{c.id}</strong> "{c.name}" · {c.state}{#if c.partyCount !== null}{" "}({c.partyCount} {c.partyCount === 1 ? "party" : "parties"}){/if}
                  </span>
                  <button type="button" class="ghost sm" onclick={() => runQuery(c.showCommand)}>Inspect</button>
                  {#if lowState.includes("offered")}
                    <button
                      type="button"
                      class="buybtn sm"
                      class:armed={twice.armed(c.acceptCommand)}
                      onclick={() => sendTwice(c.acceptCommand)}
                    >
                      {twice.armed(c.acceptCommand) ? "Confirm Accept" : "Accept"}
                    </button>
                  {/if}
                  {#if lowState.includes("active")}
                    <input
                      type="number"
                      class="mini-input num"
                      aria-label="contract attest condition index"
                      bind:value={treasuryContractCondDraft}
                      min="0"
                      step="1"
                    />
                    <button
                      type="button"
                      class="buybtn sm"
                      class:armed={twice.armed(formatContractActionCommand(c.id, "attest", treasuryContractCondDraft))}
                      disabled={!formatContractActionCommand(c.id, "attest", treasuryContractCondDraft)}
                      onclick={() => sendTwice(formatContractActionCommand(c.id, "attest", treasuryContractCondDraft))}
                    >
                      {twice.armed(formatContractActionCommand(c.id, "attest", treasuryContractCondDraft)) ? `Confirm Attest #${treasuryContractCondDraft}` : "Attest"}
                    </button>
                    <button
                      type="button"
                      class="sellbtn sm"
                      class:armed={twice.armed(c.disputeCommand)}
                      onclick={() => sendTwice(c.disputeCommand)}
                    >
                      {twice.armed(c.disputeCommand) ? "Confirm Dispute" : "Dispute"}
                    </button>
                  {/if}
                  {#if lowState.includes("disput")}
                    <button
                      type="button"
                      class="buybtn sm"
                      class:armed={twice.armed(c.agreeSettleCommand)}
                      onclick={() => sendTwice(c.agreeSettleCommand)}
                    >
                      {twice.armed(c.agreeSettleCommand) ? "Confirm Settle" : "Agree Settle"}
                    </button>
                    <button
                      type="button"
                      class="sellbtn sm"
                      class:armed={twice.armed(c.agreeRefundCommand)}
                      onclick={() => sendTwice(c.agreeRefundCommand)}
                    >
                      {twice.armed(c.agreeRefundCommand) ? "Confirm Refund" : "Agree Refund"}
                    </button>
                  {/if}
                  {#if lowState.includes("draft") || lowState.includes("offered")}
                    <button
                      type="button"
                      class="sellbtn sm"
                      class:armed={twice.armed(c.cancelCommand)}
                      onclick={() => sendTwice(c.cancelCommand)}
                    >
                      {twice.armed(c.cancelCommand) ? "Confirm Cancel" : "Cancel"}
                    </button>
                  {/if}
                </div>
              {/each}
              {@render notShown(parsedTreasuryDesk.notShown.contracts)}
            </div>
          {/if}
        </section>
        <!-- Wave OF: Fleet Asset Custody, Title Transfer, Upkeep Payer, Vaults & Hull Unit-Grants -->
        <section class="standing-card treasury-strip" aria-label="fleet asset custody vaults and unit grants">
          <div class="standing-head">
            <strong>Fleet Assets, Vault Custody &amp; Hull Unit-Grants</strong>
            <div class="act-row">
              <button type="button" class="ghost sm" onclick={() => runQuery(formatAssetListCommand())}>
                Assets
              </button>
              {#if parsedFleetCustody.assetsNextAfter}
                <button
                  type="button"
                  class="ghost sm"
                  onclick={() => runQuery(formatAssetListCommand({ afterId: parsedFleetCustody.assetsNextAfter }))}
                >
                  More Assets
                </button>
              {/if}
              <button type="button" class="ghost sm" onclick={() => runQuery(formatVaultListCommand())}>
                Vaults
              </button>
              <button type="button" class="ghost sm" onclick={() => runQuery(formatUnitGrantListCommand())}>
                Unit Grants
              </button>
              {#if parsedFleetCustody.grantsNextAfter}
                <button
                  type="button"
                  class="ghost sm"
                  onclick={() => runQuery(formatUnitGrantListCommand(parsedFleetCustody.grantsNextAfter))}
                >
                  More Grants
                </button>
              {/if}
            </div>
          </div>
          <div class="standing-body">
            {#if parsedFleetCustody.permissionCheckNotice}
              <span class="muted"><strong>Check:</strong> {parsedFleetCustody.permissionCheckNotice}</span>
            {/if}
            {#if parsedFleetCustody.latestNotice && parsedFleetCustody.latestNotice !== parsedFleetCustody.permissionCheckNotice}
              <span class="muted">{parsedFleetCustody.latestNotice}</span>
            {:else if !parsedFleetCustody.hasData}
              <span class="muted">
                Query titled assets, vaults, or unit permission grants to transfer title, assign custodians, point upkeep payers, deposit/withdraw vault holdings, or issue revocable hull grants.
              </span>
            {/if}
          </div>

          <div class="act-row" aria-label="asset title and vault custody composer">
            <input type="text" class="mini-input" placeholder="Obj/Hull #" bind:value={custodyObjIdDraft} />
            <input type="text" class="mini-input" placeholder="Principal (#id / org:slug)" bind:value={custodyPrincipalDraft} />
            <input type="text" class="mini-input" placeholder="Purpose / Reason" bind:value={custodyDetailDraft} />
            <input type="text" class="mini-input" placeholder="Upkeep Acct # or none" bind:value={custodyUpkeepAcctDraft} />
            <select class="mini-input" aria-label="stolen visibility" bind:value={custodyStolenVisDraft}>
              <option value="public">Stolen: Public</option>
              <option value="restricted">Stolen: Restricted</option>
              <option value="covert">Stolen: Covert</option>
            </select>
            <input type="text" class="mini-input" placeholder="Vault #" bind:value={custodyVaultIdDraft} />
            <button
              type="button"
              class="buybtn sm"
              class:armed={twice.armed(custodyTransferPreviewCmd)}
              disabled={custodyTransferPreviewCmd === null}
              title={custodyTransferPreviewCmd ?? "Enter Obj # and recipient principal"}
              onclick={() => sendTwice(custodyTransferPreviewCmd)}
            >
              {twice.armed(custodyTransferPreviewCmd) ? "Confirm Transfer" : "Transfer Title"}
            </button>
            <button
              type="button"
              class="ghost sm"
              disabled={custodyAssignPreviewCmd === null}
              title={custodyAssignPreviewCmd ?? "Enter Obj # and custodian principal"}
              onclick={() => custodyAssignPreviewCmd && onCmd(custodyAssignPreviewCmd)}
            >
              Assign
            </button>
            <button
              type="button"
              class="ghost sm"
              disabled={custodyUpkeepPreviewCmd === null}
              title={custodyUpkeepPreviewCmd ?? "Enter Obj # and upkeep account # (or blank for none)"}
              onclick={() => custodyUpkeepPreviewCmd && onCmd(custodyUpkeepPreviewCmd)}
            >
              Set Upkeep
            </button>
            <button
              type="button"
              class="sellbtn sm"
              class:armed={twice.armed(custodyStolenPreviewCmd)}
              disabled={custodyStolenPreviewCmd === null}
              title={custodyStolenPreviewCmd ?? "Enter Obj # to report stolen"}
              onclick={() => sendTwice(custodyStolenPreviewCmd)}
            >
              {twice.armed(custodyStolenPreviewCmd) ? "Confirm Stolen" : "Report Stolen"}
            </button>
            <button
              type="button"
              class="sellbtn sm"
              class:armed={twice.armed(custodyWriteoffPreviewCmd)}
              disabled={custodyWriteoffPreviewCmd === null}
              title={custodyWriteoffPreviewCmd ?? "Enter Obj # and reason for terminal write-off"}
              onclick={() => sendTwice(custodyWriteoffPreviewCmd)}
            >
              {twice.armed(custodyWriteoffPreviewCmd) ? "Confirm Write-Off" : "Write Off"}
            </button>
            <button
              type="button"
              class="buybtn sm"
              disabled={custodyDepositPreviewCmd === null}
              title={custodyDepositPreviewCmd ?? "Enter Obj # and Vault #"}
              onclick={() => custodyDepositPreviewCmd && onCmd(custodyDepositPreviewCmd)}
            >
              Deposit -> Vault
            </button>
          </div>

          {#if parsedFleetCustody.assetDetail}
            {@const ad = parsedFleetCustody.assetDetail}
            <div class="standing-body">
              <strong>Asset #{ad.id}</strong> · Title: {ad.titleOwner} · [{ad.lifecycle}] · Custody: {ad.assignmentText} · Encumbrances: {ad.encumbranceCount}
              {#if ad.stolenText}
                {" "}· <strong class="warn">STOLEN: {ad.stolenText}</strong>
              {/if}
              {#each { length: hiddenLines.has(app.tacsim.fleetCustodyLines) ? 0 : ad.encumbranceCount }, i}
                {@const releaseCmd = formatAssetReleaseCommand(ad.id, i + 1)}
                <button
                  type="button"
                  class="sellbtn sm"
                  class:armed={twice.armed(releaseCmd)}
                  onclick={() => releaseClaim(ad.id, releaseCmd)}
                >
                  {twice.armed(releaseCmd) ? `Confirm Release #${i + 1}` : `Release Claim #${i + 1}`}
                </button>
              {/each}
            </div>
          {/if}

          {#if parsedFleetCustody.assets.length > 0}
            <div class="treasury-sublist" aria-label="titled fleet assets">
              {#each parsedFleetCustody.assets as a (a.id)}
                <div class="act-row">
                  <span>
                    <strong>#{a.id} {a.name}</strong> · {a.owner} · [{a.lifecycle}]{#if a.frozen}{" "}<strong>FROZEN</strong>{/if}
                  </span>
                  <button type="button" class="ghost sm" onclick={() => { custodyObjIdDraft = a.id; grantUnitIdDraft = a.id; }}>Select</button>
                  <button type="button" class="ghost sm" onclick={() => runQuery(a.showCommand)}>Inspect</button>
                  <button type="button" class="ghost sm" onclick={() => onCmd(a.unassignCommand)}>Unassign</button>
                </div>
              {/each}
            </div>
          {/if}

          {#if parsedFleetCustody.vaults.length > 0}
            <div class="treasury-sublist" aria-label="custody vaults">
              {#each parsedFleetCustody.vaults as v (v.id)}
                <div class="act-row">
                  <span>
                    <strong>Vault #{v.id} {v.name}</strong> · owner {v.owner} · [{v.status}]
                  </span>
                  <button type="button" class="ghost sm" onclick={() => (custodyVaultIdDraft = v.id)}>Use Vault</button>
                  <button type="button" class="ghost sm" onclick={() => runQuery(v.showCommand)}>Contents</button>
                  {#if v.isActive}
                    <button
                      type="button"
                      class="sellbtn sm"
                      class:armed={twice.armed(v.closeCommand)}
                      onclick={() => sendTwice(v.closeCommand)}
                    >
                      {twice.armed(v.closeCommand) ? "Confirm Close" : "Close"}
                    </button>
                  {/if}
                </div>
              {/each}
            </div>
          {/if}

          {#if parsedFleetCustody.vaultDetail}
            {@const vd = parsedFleetCustody.vaultDetail}
            <div class="treasury-sublist" aria-label="vault contents detail">
              <div class="standing-body">
                <strong>Vault #{vd.id} "{vd.name}"</strong> · {vd.owner} · [{vd.status}]
                {#if vd.backingText}{" "}· Backing {vd.backingText}{/if}
                {#if vd.isEmpty}{" "}· Empty{/if}
              </div>
              {#each vd.heldObjects as item (item.id)}
                <div class="act-row">
                  <span>Holds <strong>#{item.id}</strong> ({item.name})</span>
                  <button type="button" class="buybtn sm" onclick={() => onCmd(item.withdrawCommand)}>Withdraw</button>
                  <button type="button" class="ghost sm" onclick={() => onCmd(item.withdrawHereCommand)}>Withdraw Here</button>
                </div>
              {/each}
            </div>
          {/if}

          <div class="act-row" aria-label="hull unit-grant issuer">
            <input type="text" class="mini-input" placeholder="Unit #" bind:value={grantUnitIdDraft} />
            <input type="text" class="mini-input" placeholder="Grantee Char #" bind:value={grantCharIdDraft} />
            <select class="mini-input" aria-label="unit grant capability" bind:value={grantCapDraft}>
              {#each UNIT_GRANT_CAPABILITIES as cap (cap.id)}
                <option value={cap.id}>{cap.label}</option>
              {/each}
            </select>
            <label class="muted">
              <input type="checkbox" bind:checked={grantDelegableDraft} /> Delegate
            </label>
            <label class="muted">
              <input type="checkbox" bind:checked={grantReturnOnlyDraft} /> Return-Only
            </label>
            <button
              type="button"
              class="ghost sm"
              disabled={unitGrantCheckPreviewCmd === null}
              title={unitGrantCheckPreviewCmd ?? "Enter Unit # and capability"}
              onclick={() => unitGrantCheckPreviewCmd && runQuery(unitGrantCheckPreviewCmd)}
            >
              Check Access
            </button>
            <button
              type="button"
              class="buybtn sm"
              class:armed={twice.armed(unitGrantIssuePreviewCmd)}
              disabled={unitGrantIssuePreviewCmd === null}
              title={unitGrantIssuePreviewCmd ?? "Enter Unit #, Grantee Char #, and capability"}
              onclick={() => sendTwice(unitGrantIssuePreviewCmd)}
            >
              {twice.armed(unitGrantIssuePreviewCmd) ? "Confirm Issue Grant" : "Issue Grant"}
            </button>
          </div>

          {#if parsedFleetCustody.unitGrants.length > 0}
            <div class="treasury-sublist" aria-label="active unit grants">
              {#each parsedFleetCustody.unitGrants as g (g.id)}
                <div class="act-row">
                  <span>
                    <strong>Grant #{g.id}</strong> · {g.capability} · {g.scopeLabel} · {g.grantor} → {g.granteeLabel}
                    {#if g.delegable}{" "}[delegable]{/if}
                    {#if g.returnOnly}{" "}[return-only]{/if}
                    {" "}[{g.status}]
                  </span>
                  {#if g.isActive}
                    <button
                      type="button"
                      class="sellbtn sm"
                      class:armed={twice.armed(g.revokeCommand)}
                      onclick={() => sendTwice(g.revokeCommand)}
                    >
                      {twice.armed(g.revokeCommand) ? "Confirm Revoke" : "Revoke"}
                    </button>
                  {/if}
                </div>
              {/each}
            </div>
          {/if}
        </section>
        <section class="standing-card medical-strip" aria-label="pilot medical and condition status">
          <div class="standing-head">
            <strong>Pilot Medical &amp; Field Condition</strong>
            <div class="act-row">
              {#if parsedPilotCondition.hasStatus}
                <span
                  class="lic-pill"
                  class:active={parsedPilotCondition.severity === "fit"}
                  class:warn={parsedPilotCondition.severity === "injured" || parsedPilotCondition.severity === "processing"}
                  class:bad={parsedPilotCondition.severity === "incapacitated" || parsedPilotCondition.severity === "stranded" || parsedPilotCondition.severity === "captured"}
                >
                  {parsedPilotCondition.badgeLabel}
                </span>
              {:else}
                <span class="lic-pill">Unchecked</span>
              {/if}
              <button type="button" class="ghost sm" onclick={() => runQuery("+sortie/condition")}>
                Check Condition
              </button>
              {#if parsedPilotCondition.canRequestExtract}
                <button type="button" class="sellbtn sm" onclick={() => onCmd("+sortie/extract")}>
                  Request Extraction
                </button>
              {/if}
            </div>
          </div>
          <div class="standing-body">
            {#if parsedPilotCondition.hasStatus}
              <span class="muted">
                {parsedPilotCondition.locationText}
                {#if parsedPilotCondition.treatmentPort}
                  {" "}· Under treatment at {parsedPilotCondition.treatmentPort}{#if parsedPilotCondition.inMedicalRoom}'s medical room{/if}{#if parsedPilotCondition.waitingForBed} (waiting for bed){/if} — fit in {parsedPilotCondition.treatmentHoursText ?? "—"}
                {:else if parsedPilotCondition.needsPortForTreatment}
                  {" "}· Stand in any IC port room (Ceres or Stickney Medical Room for faster care) to begin treatment.
                {/if}
                {#if parsedPilotCondition.extractionPort}
                  {" "}· Extraction inbound to {parsedPilotCondition.extractionPort} ({parsedPilotCondition.extractionHoursText ?? "—"})
                {/if}
              </span>
            {:else}
              <span class="muted">Check injury, recovery timer, medical room bed status, or stranded extraction state.</span>
            {/if}
          </div>
        </section>
        {#if parsedCoopStatement.hasStatement}
          {@const coopForecast = evaluateCoopBuyoutForecast(
            parsedCoopStatement,
            app.tacsim.trade,
            app.tacsim.goodsById,
          )}
          <section class="coop-buyout-card" aria-label="coop charter buyout progress">
            <div class="buyout-head">
              <div class="buyout-title">
                <strong>
                  {parsedCoopStatement.hullName ?? activeCharterHullName}{#if parsedCoopStatement.mark}{" "}({parsedCoopStatement.mark}){/if}
                </strong>
                <span
                  class="plan-state-pill"
                  class:paused={parsedCoopStatement.charterStatus === "buyout_pending"}
                  class:held={parsedCoopStatement.charterStatus === "ended"}
                >
                  {parsedCoopStatement.charterStatusLabel}
                </span>
              </div>
              <span class="buyout-pct">
                {#if parsedCoopStatement.charterStatus === "bought_out"}
                  100% · Hull Owned
                {:else}
                  {parsedCoopStatement.progressPct}% to Buyout
                {/if}
              </span>
            </div>
            <div class="buyout-bar-track" role="progressbar" aria-valuenow={parsedCoopStatement.progressPct} aria-valuemin={0} aria-valuemax={100}>
              <div
                class="buyout-bar-fill"
                class:ready={parsedCoopStatement.canBuyout || parsedCoopStatement.charterStatus === "bought_out"}
                style={`width: ${parsedCoopStatement.progressPct}%`}
              ></div>
            </div>
            <div class="buyout-stats">
              <span>
                Cash: <strong>{parsedCoopStatement.cashAvailableText ?? "—"}</strong> / Buyout <strong>{parsedCoopStatement.buyoutText ?? "—"}</strong>
                {#if parsedCoopStatement.shortfallMinor > 0 && parsedCoopStatement.charterStatus === "in_force"}
                  <span class="muted">({(parsedCoopStatement.shortfallMinor / 100).toFixed(2)}cr remaining)</span>
                {/if}
              </span>
              <span class="muted">
                Sales: {parsedCoopStatement.salesCount} · Lay {parsedCoopStatement.sharePermille}‰ · Paid {parsedCoopStatement.sharePaidText ?? "0.00cr"}{#if parsedCoopStatement.marginText}{" "}· Margin {parsedCoopStatement.marginText}{/if}
              </span>
            </div>
            {#if coopForecast}
              <div
                class="coop-forecast-bar"
                class:closes={coopForecast.holdClosesBuyout}
                role="status"
                aria-label="coop charter buyout forecast"
              >
                <span>{coopForecast.summaryText}</span>
                {#if coopForecast.holdClosesBuyout && coopForecast.holdBestPortId}
                  <button
                    type="button"
                    class="buybtn sm"
                    disabled={sailingPlanBlock !== null}
                    title={sailingPlanBlock?.reason ?? `Plot course to ${coopForecast.holdBestPortLabel}`}
                    onclick={() => {
                      if (!sailingPlanBlock && coopForecast.holdBestPortId) {
                        app.tacsim.selectedDestination = coopForecast.holdBestPortId;
                        onCmd(`+ship/plan ${coopForecast.holdBestPortId}`);
                      }
                    }}
                  >
                    {sailingPlanBlock ? sailingPlanBlock.label : `Plot ${coopForecast.holdBestPortLabel}`}
                  </button>
                {/if}
              </div>
            {/if}
            <div class="act-row">
              {#if parsedCoopStatement.charterStatus === "in_force"}
                <button
                  type="button"
                  class="buybtn"
                  disabled={!parsedCoopStatement.canBuyout}
                  title={parsedCoopStatement.canBuyout ? "Pay off Co-op charter and take full title" : "Earn more available cash to reach buyout price"}
                  onclick={() => sendTwice("+coop/buyout", coopBuyoutNames)}
                >
                  {twice.armed("+coop/buyout", coopBuyoutNames)
                    ? `Confirm Buyout: ${parsedCoopStatement.buyoutText ?? "price on the statement"}`
                    : parsedCoopStatement.canBuyout ? "Buy Out Hull" : `Buy Out Hull (${parsedCoopStatement.progressPct}%)`}
                </button>
              {/if}
              <button
                type="button"
                class="ghost sm"
                onclick={() => runQuery("+coop/statement")}
              >
                Refresh Statement
              </button>
              {#if parsedCoopStatement.charterStatus === "in_force"}
                <button
                  type="button"
                  class="sellbtn sm"
                  onclick={() => sendTwice("+coop/release", COOP_RELEASE_NAMES)}
                >
                  {twice.armed("+coop/release", COOP_RELEASE_NAMES) ? "Confirm Release: Give Up the Ship" : "Release Charter"}
                </button>
              {/if}
            </div>
          </section>
        {/if}
        <p class="prose">
          The Co-op stakes a Stickney-built Dray bulk hauler and your initial hold; it takes its lay
          from settled cargo sales until buyout. Choose a unique hull registry name:
        </p>
        <div class="form-row">
          <input
            type="text"
            aria-label="charter hull name"
            bind:value={hullNameDraft}
            placeholder="Hull registry name..."
          />
          <button
            type="button"
            class="ghost"
            aria-label="roll suggested hull name"
            onclick={rollHullName}
          >
            Roll Name
          </button>
          <button type="button" class="buybtn" onclick={submitCoopEnroll}>
            Enroll Charter Hull
          </button>
        </div>
        <div class="act-row">
          <button type="button" class="ghost" onclick={() => onCmd("+coop")}>Read Terms (+coop)</button>
          <button type="button" class="ghost" onclick={() => onCmd("+coop/statement")}>Statement (+coop/statement)</button>
          <button
            type="button"
            class={questCoopAction?.kind === "refit" && (!refitHoldReadiness || refitHoldReadiness.ready) ? "qbtn-gold" : "ghost"}
            onclick={() => onCmd("+coop/refit prospector")}
          >
            Refit Dray-P (+coop/refit prospector)
          </button>
        </div>

      {:else if modal === "npc" && app.tacsim.focusedNpc}
        {@const npc = app.tacsim.focusedNpc}
        {@const npcNameLow = npc.name.trim().toLowerCase()}
        {@const npcMarks = app.quests.prioritizedRoomMarkers.filter(
          (m) => m.npcId === npc.id || m.npcName.trim().toLowerCase() === npcNameLow,
        )}
        {@const npcQuestMarker = npcMarks.find(isQuestMark) ?? null}
        {@const npcServiceMark = npcMarks.find((m) => !isQuestMark(m)) ?? null}
        {@const npcOffer =
          app.quests.available.find(
            (q) => q.giverId === npc.id || q.giverName.trim().toLowerCase() === npcNameLow,
          ) ?? null}
        {@const npcMatchingActives = app.quests.active.filter(
          (q) =>
            q.turnInId === npc.id ||
            q.giverId === npc.id ||
            q.turnInName.trim().toLowerCase() === npcNameLow ||
            q.giverName.trim().toLowerCase() === npcNameLow,
        )}
        {@const npcActive =
          npcMatchingActives.find((q) => q.canFinishNow || q.readyToFinish) ??
          npcMatchingActives[0] ??
          null}
        {@const npcDistinctQuestKeys = new Set([
          ...npcMarks
            .filter(isQuestMark)
            .map((m) => m.questKey || `${m.marker}:${m.questTitle}`),
          ...app.quests.available
            .filter((q) => q.giverId === npc.id || q.giverName.trim().toLowerCase() === npcNameLow)
            .map((q) => q.key),
          ...npcMatchingActives.map((q) => q.key),
        ])}
        {@const extraNpcQuests = Math.max(0, npcDistinctQuestKeys.size - 1)}
        {@const npcStowage =
          app.tacsim.ambient?.ownStowage ?? app.tacsim.ambient?.stowage ?? st}
        {@const npcActiveHold = npcActive
          ? formatQuestHoldReadinessSummary(npcActive, npcStowage)
          : null}
        {@const npcRecoverRig = npcActiveHold?.tag === "[RECOVER RIG FIRST]"}
        {@const npcTurnInUrgent =
          !npcRecoverRig &&
          (npcQuestMarker?.marker === "turn_in" ||
            Boolean(npcActive?.canFinishNow || npcActive?.readyToFinish))}
        {@const npcActiveSug =
          npcActive && !npcRecoverRig && !npcTurnInUrgent
            ? extractQuestSuggestedAction(npcActive)
            : null}
        {@const npcNeedsCoopEnroll = Boolean(npcActiveSug?.command.startsWith("+coop/enroll"))}
        {@const npcActiveTradeNeed =
          npcActive && !npcRecoverRig && !npcTurnInUrgent
            ? extractActiveTradeNeed([npcActive], npcActive.key)
            : null}
        {@const npcRawDest =
          npcActive && !npcRecoverRig && !npcTurnInUrgent
            ? extractActiveDestinationPort([npcActive], npcActive.key)
            : null}
        {@const npcActiveDest =
          npcActive && !npcRecoverRig && !npcTurnInUrgent
            ? resolveQuestPreflightDestination(
                npcActive,
                currentVenueId,
                Boolean(app.tacsim.ambient?.settledPad),
              )
            : null}
        {@const npcAtDestPort = Boolean(
          npcRawDest &&
            currentVenueId &&
            currentVenueId === npcRawDest.portId &&
            !app.tacsim.ambient?.settledPad,
        )}
        {@const npcActivePreflight =
          npcActive && npcActiveDest && !npcAtDestPort
            ? evaluateSailingPreflightReadiness(
                npcActiveDest,
                npcActiveTradeNeed,
                npcStowage,
              )
            : null}
        {@const npcActiveRestock =
          npcActive && npcActivePreflight && !npcActivePreflight.stocked
            ? resolveOriginPortRestockNeed([npcActive], npcActive.key, npcStowage, currentVenueId)
            : null}
        {@const npcNeedsExchangeBuy = Boolean(
          npcActiveHold?.kind === "trade" &&
            !npcActiveHold.ready &&
            npcActiveTradeNeed?.wantsBuy &&
            !app.tacsim.ambient?.settledPad,
        )}
        {@const npcAtDestSell = Boolean(
          npcActiveHold?.kind === "trade" &&
            npcActiveHold.ready &&
            npcActiveTradeNeed?.wantsSell &&
            npcAtDestPort,
        )}
        {@const npcReadyToSail = Boolean(
          npcActiveDest &&
            npcActiveDest.portId !== "commons" &&
            npcActivePreflight?.stocked &&
            !npcAtDestPort &&
            !app.tacsim.ambient?.settledPad,
        )}
        {@const npcHasQuest = npcQuestMarker !== null || npcOffer !== null || npcActive !== null}
        {@const npcOfferFirstStep = npcOffer?.checkpoints?.[0]?.title ?? ""}
        {@const isVendorNpc =
          npcNameLow.includes("dov") ||
          npcNameLow.includes("akintola") ||
          npcNameLow.includes("margit") ||
          npcNameLow.includes("søndergaard") ||
          npcNameLow.includes("sondergaard") ||
          npcNameLow.includes("rosalind") ||
          npcNameLow.includes("qureshi") ||
          npcNameLow.includes("jonas") ||
          npcNameLow.includes("achterberg") ||
          npcNameLow.includes("wren") ||
          npcNameLow.includes("castillo") ||
          npcNameLow.includes("okonkwo")}
        {@const vendorPreferredSlug =
          npcNameLow.includes("dov") || npcNameLow.includes("okonkwo")
            ? "provisions"
            : npcNameLow.includes("rosalind") || npcNameLow.includes("qureshi")
              ? "propellant"
              : npcNameLow.includes("margit")
                ? "metals"
                : npcNameLow.includes("wren")
                  ? "industrial_parts"
                  : ""}
        {@const vendorQuickAsk = isVendorNpc
          ? ((questTradeNeed?.wantsBuy
              ? pickCheapestVendorAsk(trade.asks, questTradeNeed.commoditySlug)
              : null) ??
            (vendorPreferredSlug
              ? pickCheapestVendorAsk(trade.asks, vendorPreferredSlug)
              : null))
          : null}
        {@const vendorQuickBid = isVendorNpc && holdSellsHere
          ? pickBestFundedVendorBid(
              trade.bids,
              st,
              questTradeNeed?.wantsSell && !questTradeNeed.wantsBuy
                ? questTradeNeed.commoditySlug
                : null,
            )
          : null}
        <header class="mhead">
          <div>
            <h2>{npc.name.toUpperCase()}</h2>
            {#if npc.bio}<span class="sub">{npc.bio}</span>{/if}
          </div>
          <button type="button" class="ghost" onclick={() => app.tacsim.closeModal()}>✕</button>
        </header>
        {#if isVendorNpc}
          <div class="act-row">
            {#if vendorQuickBid}
              <button
                type="button"
                class="sellbtn"
                onclick={() => app.tacsim.sellListing(vendorQuickBid.bid, vendorQuickBid.qty)}
              >
                {vendorQuickBid.isQuest ? "[Q] " : ""}Sell {vendorQuickBid.qty} {vendorQuickBid.bid.itemName} (+{((vendorQuickBid.bid.unitPriceMinor * vendorQuickBid.qty) / 100).toFixed(2)}cr)
              </button>
            {/if}
            {#if vendorQuickAsk && vendorQuickAsk.quantity > 0}
              {@const vSlug = normalizeGoodSlug(vendorQuickAsk.goodId)}
              {@const vIsQuestTarget = Boolean(
                questTradeNeed?.wantsBuy &&
                  questTradeNeed.commoditySlug === vSlug &&
                  questTradeNeed.targetQuantity > 0,
              )}
              {@const vPlan = computeVendorQuickBuyPlan({
                ask: vendorQuickAsk,
                slug: vSlug,
                isQuestTarget: vIsQuestTarget,
                questTargetQty: vIsQuestTarget && questTradeNeed ? questTradeNeed.targetQuantity : 0,
                routes: app.chart?.frame?.chart?.routes ?? [],
                targetPort: questDestPort?.portId || app.tacsim.selectedDestination || "stickney",
                asks: trade.asks,
                goodsById: app.tacsim.goodsById,
                stowage: st,
                creditsMinor: trade.creditsMinor,
              })}
              {#if vPlan.qty > 0}
                {@render buyButton([{ ask: vendorQuickAsk, qty: vPlan.qty }], vPlan.buttonLabel)}
              {:else if vPlan.capacityFull}
                <span class="muted" role="status" aria-label="vendor capacity full">
                  {vSlug === "propellant" ? "Fuel tank full" : vSlug === "provisions" ? "Provisions locker full" : "Cargo hold full"}
                </span>
              {:else if vPlan.reservedFuelMinor > 0}
                <span class="muted" role="status" aria-label="vendor fuel reserve held">
                  Holding {(vPlan.reservedFuelMinor / 100).toFixed(0)}cr for route fuel/stores
                </span>
              {/if}
            {/if}
            <button
              type="button"
              class="sellbtn"
              onclick={() => app.tacsim.openModal("trade")}
            >
              Open Shop (Buy & Sell)
            </button>
          </div>
        {/if}
        {#if npcHasQuest}
          <div class="act-row">
            <button
              type="button"
              class={npcQuestMarker?.marker === "in_progress" && !npcTurnInUrgent && !npcOffer && !npcActive?.canCheckNow ? "ghost" : "sellbtn"}
              onclick={() => {
                app.tacsim.closeModal();
                const targetNpcId =
                  npcQuestMarker?.npcId ||
                  (npcTurnInUrgent ? npcActive?.turnInId || npcActive?.giverId : "") ||
                  npcOffer?.giverId ||
                  npcActive?.turnInId ||
                  npcActive?.giverId ||
                  npc.id;
                if (targetNpcId) {
                  app.quests.openNpcDialog(targetNpcId);
                } else if (npcActive) {
                  app.quests.openQuestDialog(npcActive.key);
                } else if (npcOffer) {
                  app.quests.openQuestDialog(npcOffer.key);
                }
              }}
            >
              {#if npcTurnInUrgent}
                {@const turnInKey =
                  (npcQuestMarker?.marker === "turn_in" ? npcQuestMarker.questKey : "") ||
                  npcActive?.key ||
                  npcQuestMarker?.questKey ||
                  ""}
                {@const turnInStepIdx = turnInKey ? GUIDED_TOUR_KEYS.indexOf(turnInKey) : -1}
                {@const turnInStepTag = turnInStepIdx >= 0 ? ` [Step ${turnInStepIdx + 1}/7]` : ""}
                {@const turnInTitle =
                  (npcQuestMarker?.marker === "turn_in" ? npcQuestMarker.questTitle : "") ||
                  npcActive?.title ||
                  npcQuestMarker?.questTitle ||
                  ""}
                [?] Turn In Quest{turnInTitle ? `: ${turnInTitle}` : ""}{extraNpcQuests > 0 ? ` (+${extraNpcQuests} more)` : ""}{turnInStepTag}
              {:else if npcQuestMarker?.marker === "available" || npcOffer}
                {@const offerKey = npcQuestMarker?.questKey || npcOffer?.key || ""}
                {@const offerStepIdx = offerKey ? GUIDED_TOUR_KEYS.indexOf(offerKey) : -1}
                {@const offerStepTag = offerStepIdx >= 0 ? ` [Step ${offerStepIdx + 1}/7]` : ""}
                {@const offerTitle = npcQuestMarker?.questTitle || npcOffer?.title || ""}
                [!] Open Quest Dialog{offerTitle ? `: ${offerTitle}` : ""}{extraNpcQuests > 0 ? ` (+${extraNpcQuests} more)` : ""}{offerStepTag}
              {:else}
                {@const activeStepIdx = npcActive?.key ? GUIDED_TOUR_KEYS.indexOf(npcActive.key) : -1}
                {@const activeStepTag = activeStepIdx >= 0 ? ` [Step ${activeStepIdx + 1}/7]` : ""}
                [?] Open Quest Dialog{npcActive?.title ? `: ${npcActive.title}` : ""}{extraNpcQuests > 0 ? ` (+${extraNpcQuests} more)` : ""}{activeStepTag}
              {/if}
            </button>
            {#if npcRecoverRig}
              <button
                type="button"
                class="qbtn-gold recover"
                onclick={() => {
                  onCmd("+tv/1 recover go");
                  app.tacsim.closeModal();
                }}
              >
                Recover Rig (+tv/1 recover go)
              </button>
            {:else if npcActive?.canFinishNow && npcActive.finishCmd}
              <button
                type="button"
                class="buybtn"
                onclick={() => {
                  app.quests.armNextStepChain(npcActive.key, npcActive.turnInId || npc.id);
                  onCmd(npcActive.finishCmd);
                  app.tacsim.closeModal();
                }}
              >
                [?] Complete Now
              </button>
            {:else if npcActive?.canCheckNow && npcActive.checkCmd}
              <button
                type="button"
                class="buybtn"
                onclick={() => {
                  app.quests.armVerifyAndFinish(npcActive.key, npcActive.turnInId || npc.id);
                  onCmd(npcActive.checkCmd);
                  app.tacsim.closeModal();
                }}
              >
                [◆] Verify &amp; Turn In
              </button>
            {:else if npcOffer?.acceptCmd}
              <button
                type="button"
                class="buybtn"
                onclick={() => {
                  onCmd(npcOffer.acceptCmd);
                  app.tacsim.closeModal();
                }}
              >
                [!] Accept Now
              </button>
            {:else if npcActiveRestock}
              <button
                type="button"
                class="qbtn-gold"
                onclick={() => openTrade()}
              >
                Open Exchange
              </button>
            {:else if npcActiveHold?.kind === "refit"}
              {#if !npcActiveHold.ready}
                <button
                  type="button"
                  class="qbtn-gold"
                  onclick={() => openTrade()}
                >
                  Clear Hold at Exchange
                </button>
              {:else}
                <button
                  type="button"
                  class="buybtn"
                  onclick={() => {
                    onCmd("+coop/refit prospector");
                    app.tacsim.closeModal();
                  }}
                >
                  Refit Dray-P (+coop/refit prospector)
                </button>
              {/if}
            {:else if npcNeedsCoopEnroll}
              <button
                type="button"
                class="buybtn"
                onclick={() => (app.tacsim.activeModal = "coop")}
              >
                Open Co-op Desk (+coop)
              </button>
            {:else if npcNeedsExchangeBuy}
              <button
                type="button"
                class="qbtn-gold"
                onclick={() => openTrade()}
              >
                Open Exchange
              </button>
            {:else if npcAtDestSell}
              <button
                type="button"
                class="buybtn"
                onclick={() => openTrade()}
              >
                Sell at Exchange
              </button>
            {:else if npcReadyToSail && npcActiveDest}
              <button
                type="button"
                class="buybtn"
                onclick={() => {
                  app.tacsim.selectedDestination = npcActiveDest.portId;
                  app.tacsim.activeModal = "sailing";
                }}
              >
                Sailing Plan → {npcActiveDest.portLabel}
              </button>
            {/if}
          </div>
          {#if npcActive && (npcActive.nextStep || npcActiveHold || npcActivePreflight)}
            <div
              class="refit-check-strip"
              class:recover={npcRecoverRig}
              class:ready={!npcRecoverRig &&
                (npcTurnInUrgent || Boolean(npcActiveHold?.ready))}
              role="status"
              aria-label="npc quest status"
            >
              {#if npcActive.nextStep}
                <span>Next: {npcActive.nextStep}</span>
              {/if}
              {#if npcActiveHold}
                <span class="qtag">{npcActiveHold.tag}</span>
                <span>{npcActiveHold.text}</span>
              {/if}
              {#if npcActivePreflight && npcActiveDest}
                <span class="qtag">
                  {preflightTag(npcActivePreflight.stocked)}
                </span>
                <span>
                  Fuel {npcActivePreflight.propellantTonnes}t · Provisions {npcActivePreflight.provisionsDays}d → {npcActiveDest.portLabel}{#if npcActiveRestock}{" "}· Restock {npcActiveRestock.commoditySlug} at {npcActiveRestock.roomName}{/if}
                </span>
              {/if}
            </div>
          {:else if npcOffer && (npcOfferFirstStep || npcOffer.rewardSummary)}
            <div class="refit-check-strip" role="status" aria-label="npc quest offer preview">
              {#if npcOfferFirstStep}
                <span>Objective: {npcOfferFirstStep}</span>
              {/if}
              {#if npcOffer.rewardSummary}
                <span class="muted">Reward: {npcOffer.rewardSummary}</span>
              {/if}
            </div>
          {/if}
        {/if}
        {#if npcServiceMark}
          <p class="muted">[{npcServiceMark.symbol}] {npcServiceMark.questTitle}</p>
          <div class="act-row">
            <!-- A quote or the crew terms book nothing and spend nothing, so one press sends it. -->
            <button
              type="button"
              class="buybtn"
              onclick={() => onCmd(npcServiceMark.command)}
            >
              [{npcServiceMark.symbol}] {npcServiceMark.marker === "passenger" ? "Ask for a fare" : "Crew terms"}
            </button>
          </div>
        {/if}
        {#if (npcNameLow.includes("ilse") || npcNameLow.includes("oduya")) && !app.tacsim.activeHullRef && !app.tacsim.trade.hullId && !npcNeedsCoopEnroll}
          <div class="act-row">
            <button
              type="button"
              class="buybtn"
              onclick={() => (app.tacsim.activeModal = "coop")}
            >
              Charter Dray Ship (Enroll Co-op)
            </button>
          </div>
        {/if}
        {#if (npcNameLow.includes("qureshi") || npcNameLow.includes("rosalind")) && ((questMining && !questMining.mineDone) || Boolean(app.tacsim.shipTemplate?.compartments?.has("bay")))}
          <div class="act-row" aria-label="prospector prep actions">
            <button
              type="button"
              class="buybtn"
              onclick={buyLicense}
            >
              {twice.armed(LICENSE_BUY) ? "Confirm" : "Buy"} Mining License (+license/buy go)
            </button>
            <button
              type="button"
              class="buybtn"
              onclick={leaseRig}
            >
              {twice.armed(RIG_LEASE) ? "Confirm Lease of" : "Lease"} Surface Rig (+tv/lease go)
            </button>
            <button
              type="button"
              class="ghost"
              onclick={() => onCmd("+chart/ground")}
            >
              Ground Chart (+chart/ground)
            </button>
          </div>
        {/if}
        <div class="topic-list">
          {#each buildNpcTopics(npc.name) as t (t.label)}
            <button type="button" class="topic-btn" onclick={() => onCmd(t.command)}>
              {t.label}
            </button>
          {/each}
        </div>
        <form
          class="form-row"
          onsubmit={(ev) => {
            ev.preventDefault();
            submitNpcSay();
          }}
        >
          <input
            type="text"
            aria-label="say to NPC"
            bind:value={npcSayDraft}
            placeholder="Speak directly to {npc.name}..."
          />
          <button type="submit" class="buybtn">Say</button>
        </form>

      {:else if modal === "sim"}
        {@const isShipSimBay = Boolean(trade.simulator?.isShipSim || app.tacsim.ambient.hasShipSim)}
        {@const shipRigName = trade.simulator?.rigName ?? app.tacsim.ambient.shipSimRigName ?? "Onboard Engineering Simulator"}
        {@const shipHullName = trade.simulator?.hullName ?? app.tacsim.ambient.hullName ?? ""}
        {@const relayDelayS = trade.simulator?.relayDelayS ?? app.tacsim.ambient.shipSimRelayDelayS ?? 0}
        {@const tourDrills = trade.simulator?.tournaments ?? []}
        {@const simCareer = summarizeShipSimCareer(tourDrills)}
        {@const lastDebrief = trade.simulator?.lastDebrief ?? app.tacsim.ambient.shipSimLastDebrief ?? null}
        {@const simMatchStateRaw = trade.simulator?.matchState ?? app.tacsim.ambient.simMatchState ?? "idle"}
        {@const simMatchRunning = simMatchStateRaw.trim().toLowerCase() === "running"}
        {@const simShipWrecked = isShipSimBay && isSpaceHullDisabled(app.tacsim.spaceFire)}
        {@const simLaunchBlocked = simMatchRunning || simShipWrecked}
        {@const simLaunchBlockReason = simShipWrecked
          ? "Ship hull wrecked — Engineering simulator bay offline"
          : "Finish or abort the active match first"}
        {@const serverSimTeam = (trade.simulator?.myTeam ?? "").trim().toLowerCase()}
        {@const effectiveSimTeam = selectedSimTeamOverride ?? (serverSimTeam === "red" || serverSimTeam === "blue" ? serverSimTeam : null)}
        {@const serverSimUnitRaw = (trade.simulator?.myUnit ?? "").trim().replace(/^tacsim\.unit\./i, "")}
        {@const serverSimUnit = SIM_UNIT_CHASSIS.some((u) => u.id === serverSimUnitRaw) ? serverSimUnitRaw : null}
        {@const effectiveSimUnit = selectedSimUnitOverride ?? serverSimUnit ?? selectedSimUnit}
        {@const activeSimMindProfile = simMindTargetAiFill ? selectedSimAiMindProfile : selectedSimOwnMindProfile}
        <header class="mhead">
          <div>
            <h2>
              {#if isShipSimBay}
                {shipRigName.toUpperCase()}{shipHullName ? ` — ${shipHullName.toUpperCase()}` : ""}
              {:else}
                OOC TACTICAL SIMULATOR CONSOLE (6v6)
              {/if}
            </h2>
            <span class="sub">
              State: <strong>{trade.simulator?.matchState ?? app.tacsim.ambient.simMatchState ?? "idle"}</strong>
              · AI Fill: <strong>{trade.simulator?.aiFill ?? app.tacsim.ambient.simAiFill}</strong>
              {#if simSlots.length > 0}
                {@const redSlotCount = simSlots.filter((s) => s.team === "red").length}
                {@const blueSlotCount = simSlots.filter((s) => s.team !== "red").length}
                · <span aria-label="simulator roster tally"><strong>Red {redSlotCount} vs Blue {blueSlotCount}</strong></span>
              {/if}
              {#if isShipSimBay}
                · {relayDelayS > 0 ? `~${relayDelayS} IC s light delay (hull-isolated · async relay)` : "Docked (0 IC s local relay)"}
              {/if}
            </span>
          </div>
          <button type="button" class="ghost" onclick={() => app.tacsim.closeModal()}>✕</button>
        </header>
        {#if lastDebrief}
          {@const accPct = lastDebrief.shots > 0 ? Math.min(100, Math.max(0, Math.round((lastDebrief.hits * 100) / lastDebrief.shots))) : 0}
          {@const pbDelta = lastDebrief.previousBestScore !== null && lastDebrief.score > lastDebrief.previousBestScore ? lastDebrief.score - lastDebrief.previousBestScore : 0}
          {@const isWin = lastDebrief.outcome.toLowerCase() === "win"}
          {@const debriefDrill = tourDrills.find((d) => d.id.toLowerCase() === lastDebrief.drillId.toLowerCase()) ?? null}
          {@const debriefPace = debriefDrill ? formatSimSplitPaceDelta(lastDebrief.elapsedMs, debriefDrill.targetS) : ""}
          <div
            class="sim-debrief-card"
            class:pb={lastDebrief.isNewPb}
            class:loss={!lastDebrief.isNewPb && !isWin}
            role="status"
            aria-label="last drill debrief"
          >
            <div class="sim-debrief-copy">
              <div class="sim-debrief-head">
                {#if lastDebrief.isNewPb}
                  <span class="sim-debrief-badge pb">★ NEW PERSONAL BEST{lastDebrief.rank ? ` #${lastDebrief.rank}` : ""}{pbDelta > 0 ? ` (+${pbDelta} pts)` : ""}</span>
                {:else}
                  <span class="sim-debrief-badge">LAST DRILL · {lastDebrief.outcome.toUpperCase()}</span>
                {/if}
                <strong>{lastDebrief.drillTitle}</strong>
                {#if lastDebrief.medal && lastDebrief.medal !== "None"}
                  <span class="sim-medal-pill" data-medal={lastDebrief.medal.toLowerCase()}>
                    {lastDebrief.medal}
                  </span>
                {/if}
              </div>
              <div class="sim-debrief-stats">
                <strong class="ok">{lastDebrief.score} pts</strong>
                {#if lastDebrief.nextMedal && lastDebrief.nextMedalScore && lastDebrief.nextMedalScore > lastDebrief.score}
                  · <span class="muted">+{lastDebrief.nextMedalScore - lastDebrief.score} to {lastDebrief.nextMedal}</span>
                {/if}
                · {Math.floor(lastDebrief.elapsedMs / 60000)}:{String(Math.floor((lastDebrief.elapsedMs % 60000) / 1000)).padStart(2, "0")}
                {#if debriefPace}
                  <span class="sim-pace-pill" class:ahead={debriefPace.startsWith("-") || debriefPace === "ON PAR"}>{debriefPace}</span>
                {/if}
                · {lastDebrief.kills} kills
                · {lastDebrief.hits}/{lastDebrief.shots} hits ({accPct}%)
                · {lastDebrief.integrityPct}% hull
                {#if lastDebrief.digest}
                  · <code>{lastDebrief.digest}</code> ({lastDebrief.relayDelayS > 0 ? `+${lastDebrief.relayDelayS}s lag` : "port LAN"})
                {/if}
              </div>
            </div>
            <div class="sim-debrief-actions">
              <!-- B-471: the server flies a drill only in a ship's own simulator bay. -->
              {#if isShipSimBay}
              <button
                type="button"
                class="buybtn"
                disabled={simLaunchBlocked}
                title={simLaunchBlocked ? simLaunchBlockReason : undefined}
                onclick={() => { if (!simLaunchBlocked) { app.tacsim.closeModal(); onCmd(`SIM DRILL ${lastDebrief.drillId}`); } }}
              >
                Re-fly Drill
              </button>
              {#if lastDebrief.nextDrillId}
                <button
                  type="button"
                  class="qchip"
                  disabled={simLaunchBlocked}
                  title={simLaunchBlocked ? simLaunchBlockReason : undefined}
                  onclick={() => { if (!simLaunchBlocked) { app.tacsim.closeModal(); onCmd(`SIM DRILL ${lastDebrief.nextDrillId}`); } }}
                >
                  Next: {lastDebrief.nextDrillId.replaceAll("_", " ").toUpperCase()}
                </button>
              {/if}
              {/if}
              <button
                type="button"
                class="qchip"
                data-sim-copy-receipt
                onclick={() => copySimReceipt(formatShipSimRunReceipt(lastDebrief))}
              >
                {copiedSimReceipt ? "Copied!" : "Copy Receipt"}
              </button>
              <button
                type="button"
                class="qchip"
                data-sim-share-receipt
                onclick={() => {
                  const receipt = formatShipSimRunReceipt(lastDebrief);
                  app.tacsim.closeModal();
                  app.focusComposer(`say ${receipt}`);
                }}
              >
                Share in Chat
              </button>
            </div>
          </div>
        {/if}
        {#if simCareer}
          <div class="sim-career-bar" class:all-ace={simCareer.allAce} role="region" aria-label="simulator career medals">
            <div class="sim-career-copy">
              <span class="sim-career-head">{simCareer.allAce ? "★ ALL ACE CAREER" : "SIM CAREER"}</span>
              <strong>{simCareer.clearedDrills}/{simCareer.totalDrills} Cleared</strong>
              {#if simCareer.aceCount > 0}<span class="sim-medal-pill" data-medal="ace">{simCareer.aceCount} Ace</span>{/if}
              {#if simCareer.goldCount > 0}<span class="sim-medal-pill" data-medal="gold">{simCareer.goldCount} Gold</span>{/if}
              {#if simCareer.silverCount > 0}<span class="sim-medal-pill" data-medal="silver">{simCareer.silverCount} Silver</span>{/if}
              {#if simCareer.bronzeCount > 0}<span class="sim-medal-pill" data-medal="bronze">{simCareer.bronzeCount} Bronze</span>{/if}
              {#if simCareer.careerScore > 0}
                <span class="muted">· <strong class="ok">{simCareer.careerScore} pts</strong></span>
              {:else}
                <span class="muted">· Run your first transit drill</span>
              {/if}
            </div>
            {#if isShipSimBay && simCareer.recommendedDrillId}
              <button
                type="button"
                class="qbtn-gold"
                disabled={simLaunchBlocked}
                title={simLaunchBlocked ? simLaunchBlockReason : undefined}
                onclick={() => {
                  if (simLaunchBlocked) return;
                  app.tacsim.closeModal();
                  onCmd(`SIM DRILL ${simCareer.recommendedDrillId}`);
                }}
              >
                {simCareer.recommendedActionLabel}
              </button>
            {/if}
          </div>
        {/if}
        <div class="act-row" aria-label="async tournament drills">
          <span class="muted">Async Drills:</span>
          {#if isShipSimBay}
          <button type="button" class="buybtn" disabled={simLaunchBlocked} title={simLaunchBlocked ? simLaunchBlockReason : undefined} onclick={() => { if (!simLaunchBlocked) { app.tacsim.closeModal(); onCmd("SIM DRILL gunnery"); } }}>Drill: Gunnery (1v3)</button>
          <button type="button" class="buybtn" disabled={simLaunchBlocked} title={simLaunchBlocked ? simLaunchBlockReason : undefined} onclick={() => { if (!simLaunchBlocked) { app.tacsim.closeModal(); onCmd("SIM DRILL gauntlet"); } }}>Drill: Gauntlet (1v2)</button>
          <button type="button" class="ghost" disabled={simLaunchBlocked} title={simLaunchBlocked ? simLaunchBlockReason : undefined} onclick={() => { if (!simLaunchBlocked) { app.tacsim.closeModal(); onCmd("SIM DRILL ford_hold"); } }}>Drill: Hold Ford (2v2)</button>
          <button type="button" class="ghost" disabled={simLaunchBlocked} title={simLaunchBlocked ? simLaunchBlockReason : undefined} onclick={() => { if (!simLaunchBlocked) { app.tacsim.closeModal(); onCmd("SIM DRILL biped_duel"); } }}>Drill: Biped Duel (1v1)</button>
          {:else}
          <span class="muted">Drills launch from the simulator bay in your ship's Engineering.</span>
          {/if}
          <button type="button" class="qchip" onclick={() => onCmd("SIM TOURNAMENT")}>Leaderboard</button>
        </div>
        {#if tourDrills.length > 0}
          {@const activeTourDrill = selectedSimTourDrill === "all" ? null : (tourDrills.find((d) => d.id === selectedSimTourDrill) ?? null)}
          <div class="sim-tour-board" aria-label="async tournament leaderboard">
            <div class="sim-tour-controls">
              <div class="sim-tour-tabs" role="tablist" aria-label="tournament drill filter">
                <button
                  type="button"
                  role="tab"
                  aria-selected={selectedSimTourDrill === "all"}
                  class="qchip"
                  class:active={selectedSimTourDrill === "all"}
                  onclick={() => (selectedSimTourDrill = "all")}
                >
                  ALL LEADERS
                </button>
                {#each tourDrills as d (d.id)}
                  <button
                    type="button"
                    role="tab"
                    aria-selected={selectedSimTourDrill === d.id}
                    class="qchip"
                    class:active={selectedSimTourDrill === d.id}
                    onclick={() => (selectedSimTourDrill = d.id)}
                  >
                    {d.id.toUpperCase()}
                  </button>
                {/each}
              </div>
              <div class="sim-tour-scope" role="group" aria-label="tournament scope filter">
                <button
                  type="button"
                  class="qchip"
                  class:active={selectedSimTourScope === "all"}
                  aria-pressed={selectedSimTourScope === "all"}
                  onclick={() => (selectedSimTourScope = "all")}
                >
                  ALL HULLS
                </button>
                <button
                  type="button"
                  class="qchip"
                  class:active={selectedSimTourScope === "this_hull"}
                  aria-pressed={selectedSimTourScope === "this_hull"}
                  onclick={() => (selectedSimTourScope = "this_hull")}
                >
                  THIS HULL
                </button>
                <button
                  type="button"
                  class="qchip"
                  class:active={selectedSimTourScope === "my_best"}
                  aria-pressed={selectedSimTourScope === "my_best"}
                  onclick={() => (selectedSimTourScope = "my_best")}
                >
                  MY BEST
                </button>
              </div>
            </div>
            {#if activeTourDrill === null}
              <div class="sim-roster">
                {#each tourDrills as d (d.id)}
                  {@const filteredRows = filterTournamentRows(d.leaderboard, selectedSimTourScope, shipHullName, d.myBestRank, d.myBestScore)}
                  {@const leader = filteredRows[0]}
                  {@const topOverallScore = d.leaderboard[0]?.score ?? null}
                  {@const leaderGap = formatSimLeaderGap(d.myBestScore, topOverallScore)}
                  {#if selectedSimTourScope !== "my_best" || d.myBestScore !== null || filteredRows.length > 0}
                    <button
                      type="button"
                      class="slot-chip tour-chip"
                      onclick={() => (selectedSimTourDrill = d.id)}
                    >
                      <strong>{d.id.toUpperCase()}</strong>:
                      {#if leader}
                        {leader.pilotName} ({leader.score} pts)
                      {:else}
                        {selectedSimTourScope === "all" ? "open" : "no match"}
                      {/if}
                      {#if d.myBestScore !== null}
                        {@const chipMedal = classifyShipSimMedal(d.myBestScore, d.myBestMedal)}
                        · You #{d.myBestRank} ({d.myBestScore}){#if leaderGap} · {leaderGap}{/if}
                        {#if chipMedal !== "None"}
                          <span class="sim-medal-pill" data-medal={chipMedal.toLowerCase()}>{chipMedal}</span>
                        {/if}
                      {/if}
                    </button>
                  {/if}
                {/each}
              </div>
            {:else}
              {@const filteredDetailRows = filterTournamentRows(activeTourDrill.leaderboard, selectedSimTourScope, shipHullName, activeTourDrill.myBestRank, activeTourDrill.myBestScore)}
              {@const detailLeaderGap = formatSimLeaderGap(activeTourDrill.myBestScore, activeTourDrill.leaderboard[0]?.score ?? null)}
              <div class="sim-tour-detail">
                <div class="sim-tour-head">
                  <strong>{activeTourDrill.title}</strong>
                  <span class="muted">
                    PAR {formatTourClock(activeTourDrill.targetS * 1000)}
                    {#if activeTourDrill.myBestScore !== null && activeTourDrill.myBestRank !== null}
                      · <strong class="cr">Your PB #{activeTourDrill.myBestRank} ({activeTourDrill.myBestScore} pts){#if detailLeaderGap} · {detailLeaderGap}{/if}</strong>
                    {/if}
                  </span>
                </div>
                {#if filteredDetailRows.length === 0}
                  <p class="muted">
                    {selectedSimTourScope === "all"
                      ? `No verified runs posted yet.${isShipSimBay ? " Launch this drill above to post the first cryptographic digest." : ""}`
                      : `No verified runs matching ${selectedSimTourScope === "this_hull" ? "This Hull" : "My Best"} yet. Switch scope${isShipSimBay ? " or launch this drill above" : ""}.`}
                  </p>
                {:else}
                  <table class="sim-tour-table">
                    <thead>
                      <tr>
                        <th>#</th>
                        <th>Pilot</th>
                        <th>Vessel</th>
                        <th>Score</th>
                        <th>Time</th>
                        <th>Digest</th>
                        <th>Relay</th>
                      </tr>
                    </thead>
                    <tbody>
                      {#each filteredDetailRows as row (`${activeTourDrill.id}-${row.rank}-${row.pilotName}`)}
                        {@const rowPace = formatSimSplitPaceDelta(row.elapsedMs, activeTourDrill.targetS)}
                        <tr>
                          <td><strong>#{row.rank}</strong></td>
                          <td>{row.pilotName}</td>
                          <td>{row.hullName}{row.shipClass ? ` (${row.shipClass})` : ""}</td>
                          <td class="cr">
                            <strong>{row.score}</strong>
                            {#if row.medal && row.medal !== "None"}
                              <span class="sim-medal-pill" data-medal={row.medal.toLowerCase()}>{row.medal}</span>
                            {/if}
                          </td>
                          <td>
                            {formatTourClock(row.elapsedMs)}
                            {#if rowPace}
                              <span class="sim-pace-pill" class:ahead={rowPace.startsWith("-") || rowPace === "ON PAR"}>{rowPace}</span>
                            {/if}
                          </td>
                          <td class="mono">{row.digest}</td>
                          <td class="muted">{row.relayDelayS > 0 ? `+${row.relayDelayS}s` : "LAN"}</td>
                        </tr>
                      {/each}
                    </tbody>
                  </table>
                {/if}
              </div>
            {/if}
          </div>
        {/if}
        {#if simSlots.length > 0}
          <div class="sim-roster">
            {#each simSlots as s (`${s.team}-${s.index}`)}
              <span class="slot-chip" class:red={s.team === "red"} class:blue={s.team !== "red"}>
                {s.team === "red" ? "R" : "B"}{s.index} · {s.pilotName} ({s.unit.replace("tacsim.unit.", "")}){s.seated ? " [POD]" : ""}
              </span>
            {/each}
          </div>
        {/if}
        <div class="act-row">
          <button
            type="button"
            class="sellbtn"
            class:active-sim-chip={effectiveSimTeam === "red"}
            aria-pressed={effectiveSimTeam === "red"}
            onclick={() => { selectedSimTeamOverride = "red"; onCmd("SIM TEAM red"); }}
          >Join Red Team</button>
          <button
            type="button"
            class="buybtn"
            class:active-sim-chip={effectiveSimTeam === "blue"}
            aria-pressed={effectiveSimTeam === "blue"}
            onclick={() => { selectedSimTeamOverride = "blue"; onCmd("SIM TEAM blue"); }}
          >Join Blue Team</button>
          <button
            type="button"
            class="ghost"
            disabled={simLaunchBlocked}
            title={simShipWrecked
              ? simLaunchBlockReason
              : (simMatchRunning ? "A simulator match is already running" : undefined)}
            onclick={() => {
              if (simLaunchBlocked) return;
              if (isShipSimBay) app.tacsim.closeModal();
              onCmd("SIM START");
            }}
          >
            {simShipWrecked
              ? "Hull Wrecked"
              : (simMatchRunning
                ? "Match Running"
                : (isShipSimBay ? "Jack In & Launch (SIM START)" : "Start Match (SIM START)"))}
          </button>
          {#if isShipSimBay}
            <button
              type="button"
              class="ghost"
              disabled={simLaunchBlocked}
              title={simShipWrecked
                ? simLaunchBlockReason
                : (simMatchRunning ? "Finish or abort the active match before launching the range" : undefined)}
              onclick={() => { if (!simLaunchBlocked) onCmd("SIM RANGE 3"); }}
            >Target Range (3)</button>
          {:else}
            <button type="button" class="ghost" onclick={() => onCmd("board")}>Board Pod (board)</button>
          {/if}
        </div>
        <div class="act-row">
          <span class="muted">Unit Chassis:</span>
          {#each SIM_UNIT_CHASSIS as u (u.id)}
            <button
              type="button"
              class="qchip"
              class:active-sim-chip={effectiveSimUnit === u.id}
              aria-pressed={effectiveSimUnit === u.id}
              onclick={() => {
                selectedSimUnit = u.id;
                selectedSimUnitOverride = u.id;
                onCmd(`SIM UNIT ${u.id}`);
              }}>{u.label}</button
            >
          {/each}
          <span class="muted">Match Mode:</span>
          {#each ["skirmish", "hold"] as mode (mode)}
            <button
              type="button"
              class="qchip"
              class:active-sim-chip={selectedSimMode === mode}
              aria-pressed={selectedSimMode === mode}
              disabled={simLaunchBlocked}
              title={simLaunchBlocked ? simLaunchBlockReason : undefined}
              onclick={() => {
                if (simLaunchBlocked) return;
                selectedSimMode = mode as "skirmish" | "hold";
                onCmd(`SIM MODE ${mode}`);
              }}>{mode}</button
            >
          {/each}
          <button
            type="button"
            class="qchip"
            disabled={simLaunchBlocked}
            title={simShipWrecked
              ? simLaunchBlockReason
              : (simMatchRunning ? "Finish or abort the active match before launching the range" : undefined)}
            onclick={() => { if (!simLaunchBlocked) onCmd("SIM RANGE 1"); }}
          >Range 1</button>
        </div>
        {@const chassisSpec = resolveSimChassisDossier(effectiveSimUnit)}
        {@const simMaxAi = isShipSimBay ? Math.max(1, trade.simulator?.maxAiPerSide ?? 3) : 6}
        {@const simAiFillOptions = computeSimAiFillOptions(simMaxAi)}
        {@const activeSimAiFill = selectedSimAiFillOverride ?? trade.simulator?.aiFill ?? app.tacsim.ambient.simAiFill ?? 0}
        <div class="sim-chassis-dossier" role="status" aria-label="simulator chassis dossier">
          <strong class="sim-chassis-title">{chassisSpec.title}</strong>
          <span class="sim-chassis-stat">Armor: {chassisSpec.armorSummary}</span>
          <span class="sim-chassis-stat">Weapons: {chassisSpec.weaponsSummary}</span>
          <span class="sim-chassis-stat">Optics: {chassisSpec.opticsSummary}</span>
          <span class="muted">{chassisSpec.roleSummary}</span>
        </div>
        <div class="act-row" role="group" aria-label="simulator ai fill and core class">
          <span class="muted">AI Fill:</span>
          {#each simAiFillOptions as aiN (aiN)}
            <button
              type="button"
              class="qchip"
              class:active-sim-chip={activeSimAiFill === aiN}
              aria-pressed={activeSimAiFill === aiN}
              disabled={simLaunchBlocked}
              title={simLaunchBlocked ? simLaunchBlockReason : undefined}
              onclick={() => {
                if (simLaunchBlocked) return;
                selectedSimAiFillOverride = aiN;
                onCmd(`sim ai ${aiN}`);
              }}>{aiN}v{aiN}</button
            >
          {/each}
          <span class="muted">AI Core Class:</span>
          {#each SIM_AI_CLASS_TIERS as tier (tier.tier)}
            <button
              type="button"
              class="qchip"
              class:active-sim-chip={selectedSimAiClass === tier.tier}
              aria-pressed={selectedSimAiClass === tier.tier}
              disabled={simLaunchBlocked}
              title={simLaunchBlocked ? simLaunchBlockReason : undefined}
              onclick={() => {
                if (simLaunchBlocked) return;
                selectedSimAiClass = tier.tier;
                onCmd(buildSimAiClassCommand(tier.tier));
              }}>{tier.label}</button
            >
          {/each}
        </div>
        <div class="act-row" role="group" aria-label="simulator doctrine mind profile">
          <span class="muted">Doctrine Mind:</span>
          <button
            type="button"
            class="qchip"
            class:active-sim-chip={simMindTargetAiFill}
            aria-pressed={simMindTargetAiFill}
            onclick={() => (simMindTargetAiFill = true)}>AI Fill</button
          >
          <button
            type="button"
            class="qchip"
            class:active-sim-chip={!simMindTargetAiFill}
            aria-pressed={!simMindTargetAiFill}
            onclick={() => (simMindTargetAiFill = false)}>My Slot</button
          >
          {#each SIM_DOCTRINE_PROFILES as prof (prof)}
            <button
              type="button"
              class="qchip"
              class:active-sim-chip={activeSimMindProfile === prof}
              aria-pressed={activeSimMindProfile === prof}
              onclick={() => {
                if (simMindTargetAiFill) selectedSimAiMindProfile = prof;
                else selectedSimOwnMindProfile = prof;
                onCmd(buildSimMindProfileCommand(prof, simMindTargetAiFill));
              }}>{prof}</button
            >
          {/each}
          <button
            type="button"
            class="qchip"
            onclick={() => {
              if (simMindTargetAiFill) selectedSimAiMindProfile = null;
              else selectedSimOwnMindProfile = null;
              onCmd(buildSimMindProfileCommand("none", simMindTargetAiFill));
            }}>Reset Mind</button
          >
        </div>
        <div class="act-row" role="group" aria-label="simulator quick presets and lifecycle">
          <span class="muted">Quick Presets:</span>
          {#each SIM_QUICK_PRESETS as preset (preset.id)}
            {@const effectiveAi = Math.min(preset.aiCount, simMaxAi)}
            {@const presetLabel =
              effectiveAi < preset.aiCount
                ? `${effectiveAi}v${effectiveAi} ${preset.mode === "hold" ? "Hold" : "Skirmish"}`
                : preset.label}
            <button
              type="button"
              class="qchip"
              disabled={simLaunchBlocked}
              title={simLaunchBlocked ? simLaunchBlockReason : undefined}
              onclick={() => {
                if (simLaunchBlocked) return;
                selectedSimMode = preset.mode;
                selectedSimAiFillOverride = effectiveAi;
                const [modeCmd, aiCmd] = buildSimQuickPresetCommands(
                  preset.aiCount,
                  preset.mode,
                  simMaxAi,
                );
                onCmd(modeCmd);
                onCmd(aiCmd);
              }}>{presetLabel}</button
            >
          {/each}
          <span class="muted">Match:</span>
          <button type="button" class="qchip" onclick={() => onCmd("sim status")}>Status</button>
          <button type="button" class="qchip" onclick={() => onCmd("sim report")}>My Debrief</button>
          <button type="button" class="qchip" onclick={() => onCmd("sim leave")}>Leave Slot</button>
          <button type="button" class="qchip" onclick={() => sendTwice("sim concede", CONCEDE_NAMES)}>{twice.armed("sim concede", CONCEDE_NAMES) ? "Confirm Concede" : "Concede"}</button>
          <button type="button" class="qchip" onclick={() => sendTwice("sim abort", ABORT_NAMES)}>{twice.armed("sim abort", ABORT_NAMES) ? "Confirm Abort" : "Abort"}</button>
        </div>
        <section aria-label="last simulator matches">
          <PortSection
            view={app.portFeeds.view(PORT_TRADE_FEED, "simulator_history")}
            onRefresh={() => app.portFeeds.refresh(PORT_TRADE_FEED, ["simulator_history"])}
          >
            {#snippet children(section)}
              {@const last = simHistory(section)}
              <div class="act-row">
                <span class="muted">{last.title}:</span>
                <button
                  type="button"
                  class="qchip"
                  onclick={() => app.portFeeds.refresh(PORT_TRADE_FEED, ["simulator_history"])}>Refresh</button
                >
              </div>
              <div class="action-cards">
                {#each last.rows ?? [] as row, i (i)}
                  <div class="action-card">
                    <div class="ac-main">
                      <span>{row.line}</span>
                      {#if row.replay?.reason}<span class="muted">{row.replay.reason}</span>{/if}
                    </div>
                    {#if row.replay?.offered}
                      <div class="ac-btns">
                        <button
                          type="button"
                          class="qchip"
                          disabled={row.replay.disabled}
                          title={row.replayCommand}
                          onclick={() => {
                            app.tacsim.closeModal();
                            onCmd(row.replayCommand);
                          }}>Replay</button
                        >
                      </div>
                    {/if}
                  </div>
                {:else}
                  <p class="muted">{last.none}</p>
                {/each}
              </div>
            {/snippet}
          </PortSection>
        </section>

      {:else if modal === "rig"}
        <header class="mhead">
          <h2>DRAY-P VEHICLE BAY — PROSPECTOR RIG CRADLE</h2>
          <button type="button" class="ghost" onclick={() => app.tacsim.closeModal()}>✕</button>
        </header>
        {#if questMining}
          <div
            class="quest-banner"
            class:recover={questMiningHoldState === "recover"}
            class:ready={questMiningHoldState === "stowed"}
            role="status"
            aria-label="active quest rig bay guidance"
          >
            <div class="qb-text">
              <span class="qtag">
                {#if questMiningHoldState === "stowed"}
                  [ORE HOLD READY]
                {:else if questMiningHoldState === "recover"}
                  [RECOVER RIG FIRST]
                {:else if rigDockedPreflight}
                  {preflightTag(rigDockedPreflight.stocked)}
                {:else}
                  [QUEST]
                {/if}{questStepTag}
              </span>
              <strong>{questMining.questTitle}</strong>
              <span class="muted">
                {questMining.scanDone ? "[✓]" : "[ ]"} Scan · {questMining.soundDone ? "[✓]" : "[ ]"} Sound · {questMining.mineDone ? "[✓]" : "[ ]"} Mine {questMining.targetOreSlug}
                · Hold: {questMiningHoldQty}t {questMining.targetOreSlug.replaceAll("_", " ")}{#if questMiningHoldState === "stowed" && rigVitals?.bestPayout} · Est. ~{Math.round(rigVitals.bestPayout.payout.estGrossMinor / 100)}cr at {rigVitals.bestPayout.payout.destLabel}{/if}
              </span>
            </div>
            <div class="act-row">
              {#if questMiningHoldState === "stowed"}
                {#if questReadyTurnIn && !questReadyTurnIn.isSecondary && questReadyTurnIn.canFinishNow}
                  <button
                    type="button"
                    class="buybtn"
                    onclick={() => {
                      onCmd(questReadyTurnIn.finishCmd);
                      app.tacsim.closeModal();
                    }}
                  >
                    Turn In Now (?)
                  </button>
                {:else if questMiningReturnDest && !portSailBlocked}
                  <button
                    type="button"
                    class="qbtn-gold"
                    onclick={() => onCmd(`+ship/plan ${questMiningReturnDest.portId}`)}
                  >
                    Return → {questMiningReturnDest.portLabel} (+ship/plan {questMiningReturnDest.portId})
                  </button>
                {/if}
                {#if questReadyTurnIn && !questReadyTurnIn.isSecondary && !questReadyTurnIn.canFinishNow && app.tacsim.isAboardShip && !portAshoreBlocked}
                  <button
                    type="button"
                    class="buybtn sm"
                    onclick={() => {
                      onCmd("+ship/leave");
                      app.tacsim.closeModal();
                    }}
                  >
                    Step Ashore (+ship/leave)
                  </button>
                {/if}
                {#if questReadyTurnIn && !questReadyTurnIn.isSecondary}
                  <button
                    type="button"
                    class="ghost sm"
                    onclick={() => {
                      app.tacsim.closeModal();
                      app.quests.openQuestDialog(questReadyTurnIn.key);
                    }}
                  >
                    Open Quest Dialog
                  </button>
                {/if}
              {:else if questMiningHoldState === "recover"}
                <button
                  type="button"
                  class="qbtn-gold recover"
                  onclick={() => onCmd("+tv/1 recover go")}
                >
                  Recover Rig First (+tv/1 recover go)
                </button>
              {:else if rigDockedPreflight && !rigDockedPreflight.stocked}
                {#if app.tacsim.isAboardShip && !portAshoreBlocked}
                  <button
                    type="button"
                    class="qbtn-gold"
                    onclick={() => {
                      onCmd("+ship/leave");
                      app.tacsim.closeModal();
                    }}
                  >
                    Step Ashore (+ship/leave)
                  </button>
                {/if}
                <button
                  type="button"
                  class="ghost sm"
                  onclick={() => openTrade()}
                >
                  Open Exchange
                </button>
              {:else if rigDockedPreflight?.stocked}
                {#if !portSailBlocked}
                  <button
                    type="button"
                    class="qbtn-gold"
                    onclick={() => onCmd("+ship/plan commons")}
                  >
                    Plan: Freeport Commons (+ship/plan commons)
                  </button>
                {/if}
                <button
                  type="button"
                  class="ghost sm"
                  onclick={() => onCmd("+chart/ground")}
                >
                  Ground Chart (+chart/ground)
                </button>
              {:else}
                {#if questRigNextCmd}
                  <button
                    type="button"
                    class="qbtn-gold"
                    onclick={() => onCmd(questRigNextCmd.command)}
                  >
                    {questRigNextCmd.label}
                  </button>
                {/if}
                {#if questMiningReturnDest && !portSailBlocked}
                  <button
                    type="button"
                    class="buybtn sm"
                    onclick={() => onCmd(`+ship/plan ${questMiningReturnDest.portId}`)}
                  >
                    Return → {questMiningReturnDest.portLabel} (+ship/plan {questMiningReturnDest.portId})
                  </button>
                {/if}
              {/if}
            </div>
          </div>
          {#if questMiningHoldState === null && rigDockedPreflight}
            <div
              class="refit-check-strip"
              aria-label="rig bay pre-flight readiness"
            >
              <span class="qtag">
                {preflightTag(rigDockedPreflight.stocked)}
              </span>
              <span>
                {rigDockedPreflight.propellantOk
                  ? `Propellant ${rigDockedPreflight.propellantTonnes} t`
                  : "✗ Propellant 0 t"}
              </span>
              <span>
                {rigDockedPreflight.provisionsOk
                  ? `Stores ${rigDockedPreflight.provisionsDays} d`
                  : "✗ Stores 0 d"}
              </span>
              {#if !rigDockedPreflight.stocked && rigDockedPreflight.restockNeed && !portAshoreBlocked}
                <span class="muted">
                  · Restock {rigDockedPreflight.restockNeed.commoditySlug} at {rigDockedPreflight.restockNeed.roomName}
                </span>
              {:else if rigDockedPreflight.stocked}
                <span class="muted">· Sail to a Ceres landing site before launching rig</span>
              {/if}
            </div>
          {/if}
          {#if questMiningPrep.length > 0 && questMiningHoldState === null}
            <div class="act-row" aria-label="rig bay prospecting prep actions">
              {#each questMiningPrep as act (act.command)}
                <button type="button" class="ghost sm" onclick={() => onCmd(act.command)}>
                  {act.label} ({act.command})
                </button>
              {/each}
            </div>
          {/if}
        {:else if rigVitals}
          <div
            class="coop-charter-card"
            class:ready={rigVitals.ready && !rigVitals.settledPad}
            class:warn={!rigVitals.ready}
            role="status"
            aria-label="vehicle bay ship vitals and ore status"
          >
            <div class="cc-copy">
              <span class="cc-badge">
                {#if !rigVitals.ready}
                  {rigVitals.settledPad ? "Check Return Supplies" : "Check Supplies"}
                {:else}
                  {rigVitals.settledPad ? preflightTag(true) : "Bay Ready"}
                {/if}
              </span>
              <span class="cc-vitals">
                Fuel {rigVitals.fuelT}/{rigVitals.fuelMaxT}t · Stores {rigVitals.storesD}d · Hold {rigVitals.holdT}/{rigVitals.holdMaxT}t
              </span>
            </div>
            {#if rigVitals.bestPayout}
              <div class="cc-sub">
                Stowed Cargo: {rigVitals.bestPayout.payout.itemSummary} · Est. ~{Math.round(rigVitals.bestPayout.payout.estGrossMinor / 100)}cr at {rigVitals.bestPayout.payout.destLabel}
              </div>
            {/if}
            <div class="cc-btns">
              {#if rigVitals.settledPad}
                <button type="button" class="ghost sm" onclick={() => onCmd("+tv/1 recover go")}>
                  Recover Rig 1 (+tv/1 recover go)
                </button>
                {#if !portSailBlocked}
                  {#if rigVitals.bestPayout}
                    <button
                      type="button"
                      class="buybtn sm"
                      onclick={() => onCmd(`+ship/plan ${rigVitals.bestPayout!.portId}`)}
                    >
                      Return → {rigVitals.bestPayout.payout.destLabel} (+ship/plan {rigVitals.bestPayout.portId})
                    </button>
                  {:else}
                    <button type="button" class="ghost sm" onclick={() => onCmd("+ship/plan ceres")}>
                      Return → Ceres Freeport (+ship/plan ceres)
                    </button>
                  {/if}
                {/if}
              {:else if !rigVitals.ready}
                {#if app.tacsim.isAboardShip && !portAshoreBlocked}
                  <button
                    type="button"
                    class="qbtn-gold"
                    onclick={() => {
                      onCmd("+ship/leave");
                      app.tacsim.closeModal();
                    }}
                  >
                    Step Ashore (+ship/leave)
                  </button>
                {/if}
                <button
                  type="button"
                  class="ghost sm"
                  onclick={() => openTrade()}
                >
                  Open Exchange
                </button>
              {:else}
                <button type="button" class="buybtn sm" onclick={() => onCmd("+chart/ground")}>
                  Ground Chart (+chart/ground)
                </button>
                <button
                  type="button"
                  class="ghost sm"
                  onclick={() => (app.tacsim.activeModal = "sailing")}
                >
                  Sailing Plan
                </button>
              {/if}
            </div>
          </div>
        {/if}
        <p class="prose">
          Deploy a tracked Prospector Rig down the stern ramp onto a planetary surface site
          (Occator Rim, Rheasilvia, Ahuna Flank), or switch to the Quarry screen (hotkey <code>q</code>):
        </p>
        <div class="act-row">
          <button type="button" class="buybtn" onclick={() => onCmd("+tv/1 launch go")}>
            Launch Rig 1
          </button>
          <button type="button" class="ghost" onclick={buyLicense}>
            {twice.armed(LICENSE_BUY) ? "Confirm" : "Buy"} Mining License
          </button>
          <button type="button" class="ghost" onclick={leaseRig}>
            {twice.armed(RIG_LEASE) ? "Confirm Lease of" : "Lease"} Surface Rig
          </button>
          <button type="button" class="ghost" onclick={() => onCmd("+tv/bay out")}>
            Return to Hold
          </button>
        </div>

      {:else if modal === "inventory"}
        <header class="mhead">
          <div>
            <h2>{(activeCharterHullName || "Active Vessel").toUpperCase()} — CARGO HOLD &amp; INVENTORY</h2>
            <span class="sub">
              Liquid Balance: <strong class="cr">{trade.creditsText}</strong>
              {#if trade.portName || trade.venueLabel}
                {" "}· Location: {trade.portName || trade.venueLabel}
              {/if}
              {" "}· <span class="inv-bulletin-tag">{bulletinAgeText}</span>
            </span>
          </div>
          <div class="tab-switch">
            <button
              type="button"
              class="tbtn"
              onclick={() => {
                openTrade();
              }}
            >
              Commodity Exchange
            </button>
            <button
              type="button"
              class="tbtn active"
              aria-current="page"
            >
              Cargo &amp; Hold [I]
            </button>
            <button
              type="button"
              class="tbtn"
              onclick={() => {
                app.tacsim.activeModal = "sailing";
                onCmd("+ship/orders");
              }}
            >
              Sailing Plan
            </button>
            <button type="button" class="ghost" onclick={() => app.tacsim.requestPortTrade()}>
              Refresh
            </button>
            <button type="button" class="ghost" onclick={() => app.tacsim.closeModal()}>✕</button>
          </div>
        </header>

        {@render tradeTroubleLine()}

        <div class="gauges" aria-label="inventory capacity gauges">
          <div class="gauge">
            <div class="gtop">
              <span>Hold Mass</span>
              <span>{noHold ?? `${(st.cargoKg / 1000).toFixed(1)} / ${(st.cargoMaxKg / 1000).toFixed(0)} t`}</span>
            </div>
            <div class="gbar"><div class="gfill mass" style="width: {massPct}%"></div></div>
          </div>
          <div class="gauge">
            <div class="gtop">
              <span>Packed Vol</span>
              <span>{noHold ?? `${(st.cargoL / 1000).toFixed(1)} / ${(st.cargoMaxL / 1000).toFixed(0)} m³`}</span>
            </div>
            <div class="gbar"><div class="gfill vol" style="width: {volPct}%"></div></div>
          </div>
          <div class="gauge">
            <div class="gtop">
              <span>Reaction Tank</span>
              <span>{noHold ?? `${(st.propellantKg / 1000).toFixed(1)} / ${(st.propellantMaxKg / 1000).toFixed(0)} t`}</span>
            </div>
            <div class="gbar"><div class="gfill tank" style="width: {tankPct}%"></div></div>
          </div>
          <div class="gauge">
            <div class="gtop">
              <span>Crew Stores</span>
              <span>{noHold ?? `${st.provisionsCrewDays} / ${st.provisionsMaxCrewDays} d`}</span>
            </div>
            <div class="gbar"><div class="gfill stores" style="width: {storesPct}%"></div></div>
          </div>
        </div>

        <section class="hold-crate-strip" aria-label="visual hold bay crates">
          <div class="hold-crate-head">
            <strong>Visual Hold Bay</strong>
            <span class="muted">
              {#if noHold !== null}
                {noHold}
              {:else}
                {(st.cargoKg / 1000).toFixed(1)} / {(st.cargoMaxKg / 1000).toFixed(0)} t ({massPct}% full · {holdCrateSegments.length} {holdCrateSegments.length === 1 ? "cargo lot" : "cargo lots"} · Free: {Math.max(0, (st.cargoMaxKg - st.cargoKg) / 1000).toFixed(1)} t)
              {/if}
            </span>
          </div>
          <div class="hold-crate-track">
            {#if holdCrateSegments.length === 0}
              <span class="hold-crate-empty">{noHold ?? "Empty hold bay — buy commodities or mine ore to fill crates"}</span>
            {:else}
              {#each holdCrateSegments as seg (`crate-${seg.lot.good}`)}
                <button
                  type="button"
                  class="hold-crate-seg"
                  class:selected={activeInventoryItem?.good === seg.lot.good}
                  data-tone={seg.badge.tone}
                  style="width: {seg.widthPct}%"
                  title={`${seg.lot.label}: ${seg.lot.qty} ${seg.lot.unit} (${formatMassKg(seg.lot.massKg)})`}
                  onclick={() => {
                    invCategory = "all";
                    selectedInvGood = seg.lot.good;
                  }}
                >
                  <span class="crate-lbl">{seg.lot.label} ×{seg.lot.qty}</span>
                </button>
              {/each}
            {/if}
          </div>
        </section>

        <section class="turnaround-strip" aria-label="docked turnaround bar">
          <div class="turnaround-left">
            {#if portHullWrecked}
              <span class="turn-label">Hull Wrecked — turnaround unavailable</span>
            {:else if portDockingActive}
              <span class="turn-label">Docking Active — turnaround unavailable</span>
            {:else if portUnderWay}
              <span class="turn-label">Under Way — turnaround unavailable</span>
            {:else if noHold !== null}
              <span class="turn-label">Docked Turnaround: {noHold}</span>
            {:else if inventoryTurnaroundPlan.bothReady}
              <span class="turn-ready-pill">✓ Fuel &amp; Stores Topped Up</span>
            {:else}
              <span class="turn-label">Docked Turnaround:</span>
              {#if inventoryTurnaroundPlan.fuel.missingQty > 0}
                {#if turnaroundFuel.length > 0}
                  {@render buyButton(
                    turnaroundFuel,
                    `Top Up Fuel (+${inventoryTurnaroundPlan.fuel.buyQty}t · ${inventoryTurnaroundPlan.fuel.costText})`,
                    "turn-btn fuel",
                  )}
                {:else}
                  <button
                    type="button"
                    class="turn-btn ghost-turn"
                    onclick={() => {
                      openTrade();
                    }}
                  >
                    Fuel -{inventoryTurnaroundPlan.fuel.missingQty}t (Open Exchange)
                  </button>
                {/if}
              {/if}
              {#if inventoryTurnaroundPlan.stores.missingQty > 0}
                {#if turnaroundStores.length > 0}
                  {@render buyButton(
                    turnaroundStores,
                    `Top Up Stores (+${inventoryTurnaroundPlan.stores.buyQty}d · ${inventoryTurnaroundPlan.stores.costText})`,
                    "turn-btn stores",
                  )}
                {:else}
                  <button
                    type="button"
                    class="turn-btn ghost-turn"
                    onclick={() => {
                      openTrade();
                    }}
                  >
                    Stores -{inventoryTurnaroundPlan.stores.missingQty}d (Open Exchange)
                  </button>
                {/if}
              {/if}
              {#if inventoryTurnaroundPlan.canBuyAll}
                {@render buyButton(
                  [...turnaroundFuel, ...turnaroundStores],
                  `Turnaround All (${inventoryTurnaroundPlan.totalCostText})`,
                  "turn-btn all",
                )}
              {/if}
            {/if}
          </div>
          <div class="turnaround-systems" aria-label="ship systems quick links">
            <button
              type="button"
              class="sys-jump-btn"
              onclick={() => {
                app.tacsim.activeModal = "coop";
                runQuery("+coop/statement");
              }}
            >
              Co-op &amp; Refit
            </button>
            <button
              type="button"
              class="sys-jump-btn"
              onclick={() => {
                openTrade("industry");
                fillTab("+works");
              }}
            >
              Works &amp; Shipyard
            </button>
            <button
              type="button"
              class="sys-jump-btn"
              onclick={() => {
                openTrade("jobs");
                fillTab("+market/jobs");
              }}
            >
              Crew Roster
            </button>
            <button
              type="button"
              class="sys-jump-btn"
              class:active-sys={invSubView === "locker"}
              onclick={() => {
                invSubView = invSubView === "locker" ? "hold" : "locker";
              }}
            >
              {invSubView === "locker"
                ? "Hold & Offers"
                : `Port Locker${trade.locker?.items?.length ? ` (${trade.locker.items.length})` : ""}`}
            </button>
          </div>
        </section>

        {#if invSubView === "locker"}
          {@const lk = trade.locker ?? null}
          {@const lkMassPct = lk ? Math.min(100, Math.round((lk.massKg / Math.max(1, lk.massLimitKg)) * 100)) : 0}
          {@const lkVolPct = lk ? Math.min(100, Math.round((lk.volumeL / Math.max(1, lk.volumeLimitL)) * 100)) : 0}
          {@const lkVal = evaluatePortLockerValuation(lk, trade)}
          {@const lkQ = lockerSearchQuery.trim().toLowerCase()}
          {@const filteredHoldItems = lkQ
            ? allStowedItems.filter(
                (item) =>
                  item.label.toLowerCase().includes(lkQ) ||
                  item.good.toLowerCase().includes(lkQ),
              )
            : allStowedItems}
          {@const filteredLockerItems = lk
            ? lkQ
              ? lk.items.filter(
                  (item) =>
                    item.label.toLowerCase().includes(lkQ) ||
                    item.good.toLowerCase().includes(lkQ),
                )
              : lk.items
            : []}
          {@const lkBulk = planPortLockerBulkMoves(
            st,
            lk,
            filteredHoldItems.filter((item) => !item.isSupply),
            filteredLockerItems,
          )}
          <section class="locker-transfer-deck" aria-label="ship hold and port locker transfer">
            <div class="locker-head">
              <div class="locker-head-meta">
                <strong>Port Storage Locker — {trade.portName || trade.venueLabel || "Current Port"}</strong>
                {#if lk?.open}
                  <span class="muted">
                    {(lk.massKg / 1000).toFixed(1)}/{(lk.massLimitKg / 1000).toFixed(0)} t ({lkMassPct}%) · {(lk.volumeL / 1000).toFixed(1)}/{(lk.volumeLimitL / 1000).toFixed(0)} m³ ({lkVolPct}%) · Rent {lk.rateText}/day · Arrears {lk.arrearsText}
                  </span>
                {:else if lockerUnread}
                  <span class="muted" role="status">{LOCKER_UNREAD}</span>
                {:else}
                  <span class="muted">{CONSTANTS.locker_kg / 1000} t · {CONSTANTS.locker_l / 1000} m³ port storage vault · {(CONSTANTS.locker_minor_per_t_day / 100).toFixed(2)}cr/t per IC day</span>
                {/if}
              </div>
              <div class="act-row">
                {#if lk?.open}
                  <input
                    type="search"
                    class="locker-filter-input"
                    aria-label="filter port locker and hold"
                    placeholder="Filter hold & locker..."
                    bind:value={lockerSearchQuery}
                  />
                  <span class="muted">Move Qty:</span>
                  {#each [1, 5, "all"] as const as q (q)}
                    <button
                      type="button"
                      class="qchip"
                      class:on={lockerTransferQty === q}
                      onclick={() => (lockerTransferQty = q)}
                    >
                      {q === "all" ? "All" : `${q}`}
                    </button>
                  {/each}
                {:else if !lockerUnread}
                  <button
                    type="button"
                    class="buybtn"
                    onclick={openLocker}
                  >
                    Open Port Locker
                  </button>
                {/if}
              </div>
            </div>
            {#if lk?.open}
              {#if lkVal.totalEstValueMinor > 0 || lkVal.hasArrears || lkBulk.weeklyRentMinor > 0}
                <div
                  class="locker-valuation-bar"
                  class:arrears={lkVal.hasArrears}
                  role="status"
                  aria-label="port locker valuation and arrears"
                >
                  <div class="locker-val-metrics">
                    {#if lkVal.totalEstValueMinor > 0}
                      <span>
                        Est. Locker Value: <strong>{formatMinorCredits(lkVal.totalEstValueMinor)}</strong>
                      </span>
                      {#if lkVal.bestPortLabel}
                        <span class="muted">Best Sell: <strong>{lkVal.bestPortLabel}</strong></span>
                      {/if}
                    {/if}
                    {#if lkBulk.weeklyRentMinor > 0}
                      <span class="locker-rent-pill">
                        7d Rent: ~{formatMinorCredits(lkBulk.weeklyRentMinor)}
                      </span>
                    {/if}
                    {#if lkVal.hasArrears}
                      <span class="locker-arrears-pill">Arrears Due: {lkVal.arrearsText}</span>
                    {/if}
                  </div>
                  {#if lkVal.hasArrears}
                    <button
                      type="button"
                      class="sellbtn sm"
                      onclick={() => openTrade("history")}
                    >
                      Check Debts
                    </button>
                  {/if}
                </div>
              {/if}
              {#if st.charterLocked}
                <div class="locker-charter-note" role="status">
                  Chartered hull cargo must be sold from your hold (buy out your hull to stash cargo into a port locker; loading from locker into hold is always allowed).
                </div>
              {/if}
              <div class="locker-dual-panes">
                <div class="locker-pane" aria-label="ship hold transfer list">
                  <div class="locker-pane-head">
                    <h4>Ship Hold ({filteredHoldItems.length} {filteredHoldItems.length === 1 ? "lot" : "lots"})</h4>
                    {#if filteredHoldItems.length > 0}
                      <button
                        type="button"
                        class="buybtn sm locker-bulk-btn"
                        disabled={Boolean(st.charterLocked) || sailingPlanBlock !== null || lkBulk.stowCommands.length === 0}
                        title={st.charterLocked
                          ? "Chartered hold cargo cannot be moved to locker"
                          : sailingPlanBlock
                            ? sailingPlanBlock.reason
                            : lkBulk.stowCommands.length === 0
                              ? "No loose goods in the hold fit into the port locker"
                              : `Stow ${lkBulk.stowLotCount} fitting lot(s) (${lkBulk.stowTonnes}t) into port locker`}
                        onclick={() => {
                          if (st.charterLocked || sailingPlanBlock || lkBulk.stowCommands.length === 0) return;
                          dispatchPacedBatch(lkBulk.stowCommands, () => app.tacsim.requestPortTrade());
                        }}
                      >
                        {st.charterLocked
                          ? "Charter Locked"
                          : lkBulk.stowCommands.length > 0
                            ? `Stow All (${lkBulk.stowLotCount} · ${lkBulk.stowTonnes}t) →`
                            : "Nothing to Stow"}
                      </button>
                    {/if}
                  </div>
                  {#if filteredHoldItems.length === 0}
                    <p class="muted sailing-empty-hint">{lkQ ? "No matching hold lots." : "Cargo hold is empty."}</p>
                  {:else}
                    {#each filteredHoldItems as item (`lk-hold-${item.isSupply ? "s" : "c"}-${item.good}`)}
                      {@const movableQty = item.movableQty ?? 0}
                      {@const moveQty = lockerTransferQty === "all" ? movableQty : Math.min(movableQty, lockerTransferQty)}
                      {@const moveCmd = formatVaultMoveCommand(st.vaultId, lk.vaultId, item.good, moveQty)}
                      <div class="locker-row">
                        <div class="locker-row-meta">
                          <strong>{item.label}</strong>
                          <span class="muted">{item.qty} {item.unit} ({(item.massKg / 1000).toFixed(1)} t)</span>
                        </div>
                        <button
                          type="button"
                          class="buybtn sm"
                          disabled={Boolean(st.charterLocked) || moveCmd === null}
                          title={st.charterLocked
                            ? "Chartered hold cargo cannot be moved to locker"
                            : movableQty <= 0
                              ? CANNOT_MOVE_HINT
                              : "Move cargo to port locker"}
                          onclick={() => {
                            if (moveCmd) {
                              onCmd(moveCmd);
                              app.tacsim.requestPortTrade();
                            }
                          }}
                        >
                          Store {moveQty} →
                        </button>
                      </div>
                    {/each}
                  {/if}
                </div>
                <div class="locker-pane" aria-label="port locker transfer list">
                  <div class="locker-pane-head">
                    <h4>Port Locker ({filteredLockerItems.length} {filteredLockerItems.length === 1 ? "lot" : "lots"})</h4>
                    {#if filteredLockerItems.length > 0}
                      <button
                        type="button"
                        class="buybtn sm locker-bulk-btn load"
                        disabled={sailingPlanBlock !== null || lkBulk.loadCommands.length === 0}
                        title={sailingPlanBlock
                          ? sailingPlanBlock.reason
                          : lkBulk.loadCommands.length === 0
                            ? "Dock with free hold capacity to load loose goods from the locker"
                            : `Load ${lkBulk.loadLotCount} fitting lot(s) (${lkBulk.loadTonnes}t) into ship hold`}
                        onclick={() => {
                          if (sailingPlanBlock || lkBulk.loadCommands.length === 0) return;
                          dispatchPacedBatch(lkBulk.loadCommands, () => app.tacsim.requestPortTrade());
                        }}
                      >
                        {lkBulk.loadCommands.length > 0
                          ? `← Load All (${lkBulk.loadLotCount} · ${lkBulk.loadTonnes}t)`
                          : "Nothing to Load"}
                      </button>
                    {/if}
                  </div>
                  {#if filteredLockerItems.length === 0}
                    <p class="muted sailing-empty-hint">{lkQ ? "No matching locker lots." : "Port locker is empty."}</p>
                  {:else}
                    {#each filteredLockerItems as item (`lk-vault-${item.good}`)}
                      {@const movableQty = item.movableQty ?? 0}
                      {@const moveQty = lockerTransferQty === "all" ? movableQty : Math.min(movableQty, lockerTransferQty)}
                      {@const moveCmd = formatVaultMoveCommand(lk.vaultId, st.vaultId, item.good, moveQty)}
                      {@const lotVal = lkVal.byGood.get(item.good)}
                      {@const lockerBid = findLocalFundedBidForItem(item)}
                      <div class="locker-row">
                        <div class="locker-row-meta">
                          <strong>{item.label}</strong>
                          <span class="muted">
                            {item.qty} {item.unit} ({(item.massKg / 1000).toFixed(1)} t){#if lotVal && lotVal.estValueMinor > 0}{" "}· ~{formatMinorCredits(lotVal.estValueMinor)}{#if lotVal.bestPortName}{" "}@ {lotVal.bestPortName}{/if}{/if}
                          </span>
                        </div>
                        <div class="act-row">
                          {#if lockerBid?.isPersonal && lk.vaultId && sellableUnits(item) > 0}
                            <button
                              type="button"
                              class="sellbtn sm"
                              title={`Sell directly from port locker #${lk.vaultId} into #${lockerBid.listingId} (${lockerBid.unitPriceText})`}
                              onclick={() => app.tacsim.sellListing(lockerBid, Math.min(sellableUnits(item), lockerBid.quantity), true, lk.vaultId)}
                            >
                              Sell Locker
                            </button>
                          {/if}
                          <button
                            type="button"
                            class="buybtn sm"
                            disabled={moveCmd === null}
                            title={movableQty <= 0
                              ? CANNOT_MOVE_HINT
                              : moveCmd === null
                                ? "Dock your ship at this port to load into hold"
                                : "Load cargo into ship hold"}
                            onclick={() => {
                              if (moveCmd) {
                                onCmd(moveCmd);
                                app.tacsim.requestPortTrade();
                              }
                            }}
                          >
                            ← Load {moveQty}
                          </button>
                        </div>
                      </div>
                    {/each}
                  {/if}
                </div>
              </div>
            {:else if !lockerUnread}
              <p class="muted sailing-empty-hint">
                Open a port locker here to store cargo off-ship, stage materials for Works/Shipyard orders, or receive goods when undocked.
              </p>
            {/if}
          </section>
        {:else}

        {#if inventoryPortfolio.lotCount > 0}
          <section class="portfolio-bar" aria-label="cargo portfolio valuation">
            <div class="portfolio-metrics">
              <span class="portfolio-tag">Cargo Portfolio</span>
              {#if inventoryPortfolio.hasCostBasis}
                <span>Paid: <strong>{formatMinorCredits(inventoryPortfolio.totalCostBasisMinor)}</strong></span>
              {:else}
                <span><strong>{inventoryPortfolio.totalTonnes} t</strong> commercial cargo</span>
              {/if}
              {#if inventoryPortfolio.estimatedBestMarketValueMinor > 0}
                <span>Est. Best Value: <strong>{formatMinorCredits(inventoryPortfolio.estimatedBestMarketValueMinor)}</strong></span>
              {/if}
              {#if inventoryPortfolio.hasNetPnl}
                <span class="pnl-pill" data-tone={inventoryPortfolio.estimatedNetPnlMinor > 0 ? "profit" : inventoryPortfolio.estimatedNetPnlMinor < 0 ? "loss" : "even"}>
                  Est. Net {inventoryPortfolio.estimatedNetPnlMinor >= 0 ? "+" : "-"}{formatMinorCredits(Math.abs(inventoryPortfolio.estimatedNetPnlMinor))}
                </span>
              {/if}
              {#if inventoryPortfolio.unknownCostLotCount > 0}
                <span class="muted">Cost unknown for {inventoryPortfolio.unknownCostLotCount} of {inventoryPortfolio.lotCount}</span>
              {/if}
              {#if inventoryPortfolio.bestPort}
                <span class="muted">
                  Best Sell Port: <strong>{inventoryPortfolio.bestPort.payout.destLabel}</strong> (~{formatMinorCredits(inventoryPortfolio.bestPort.payout.estGrossMinor)})
                </span>
              {/if}
            </div>
            {#if inventoryPortfolio.bestPort}
              <button
                type="button"
                class="buybtn sm"
                disabled={sailingPlanBlock !== null}
                title={sailingPlanBlock?.reason ?? `Plot course to ${inventoryPortfolio.bestPort.payout.destLabel}`}
                onclick={() => {
                  if (sailingPlanBlock || !inventoryPortfolio.bestPort) return;
                  const portId = inventoryPortfolio.bestPort.portId;
                  app.tacsim.selectedDestination = portId;
                  app.tacsim.activeModal = "sailing";
                  onCmd(formatCorridorPlanCommand("plan", portId, false, currentVenueId));
                }}
              >
                {sailingPlanBlock ? sailingPlanBlock.label : `Plot → ${inventoryPortfolio.bestPort.payout.destLabel}`}
              </button>
            {/if}
          </section>
        {/if}

        <div class="qty-row" role="tablist" aria-label="inventory categories">
          <span class="muted">Filter:</span>
          {#each [
            { id: "all", label: "All" },
            { id: "cargo", label: "Cargo" },
            { id: "supplies", label: "Supplies" },
            { id: "ores", label: "Ores" },
            { id: "parts", label: "Parts & Ammo" },
          ] as const as cat (cat.id)}
            <button
              type="button"
              role="tab"
              aria-selected={invCategory === cat.id}
              class="qchip"
              class:on={invCategory === cat.id}
              onclick={() => (invCategory = cat.id)}
            >
              {cat.label}
            </button>
          {/each}
          <button
            type="button"
            class="qchip sell-here-chip"
            class:on={invSellHereOnly}
            aria-pressed={invSellHereOnly}
            onclick={() => (invSellHereOnly = !invSellHereOnly)}
          >
            Sell Here{sellableHereCount > 0 ? ` (${sellableHereCount})` : ""}
          </button>
          <span class="muted inv-count-hint">
            {filteredInventoryItems.length} {filteredInventoryItems.length === 1 ? "lot" : "lots"} stowed
          </span>
        </div>

        <div class="exchange-filter-row" role="region" aria-label="inventory search and sort">
          <input
            type="search"
            class="mini-input exchange-search-input"
            aria-label="filter inventory items"
            placeholder="Filter hold by commodity, category, or note..."
            bind:value={invSearchQuery}
          />
          {#if invSearchQuery.trim().length > 0}
            <button
              type="button"
              class="ghost sm"
              aria-label="clear inventory filter"
              onclick={() => (invSearchQuery = "")}
            >
              Clear
            </button>
          {/if}
          <div class="exchange-quick-chips" role="group" aria-label="inventory sort order">
            <span class="muted">Sort:</span>
            {#each [
              { id: "default" as const, label: "Default" },
              { id: "value" as const, label: "Value" },
              { id: "profit" as const, label: "Profit" },
              { id: "mass" as const, label: "Mass" },
              { id: "name" as const, label: "Name" },
            ] as sOpt (sOpt.id)}
              <button
                type="button"
                class="qchip"
                class:on={invSortMode === sOpt.id}
                aria-pressed={invSortMode === sOpt.id}
                onclick={() => (invSortMode = sOpt.id)}
              >
                {sOpt.label}
              </button>
            {/each}
          </div>
        </div>

        <div class="inv-split">
          <section class="inv-list-pane" aria-label="stowed inventory list">
            {#if filteredInventoryItems.length === 0}
              <div class="inv-empty">
                <p class="muted">{noHold ?? "No stowed items in this category."}</p>
                <button
                  type="button"
                  class="buybtn"
                  onclick={() => {
                    openTrade();
                  }}
                >
                  Open Commodity Exchange
                </button>
              </div>
            {:else}
              {#each filteredInventoryItems as item (`inv-${item.isSupply ? "s" : "c"}-${item.good}`)}
                {@const badge = getCommodityBadge(item.good, item.category, item.stowage)}
                {@const isSelected = activeInventoryItem?.good === item.good}
                {@const bestBid = getBestBulletinBid(trade, item.good, false, item.qty)}
                <button
                  type="button"
                  class="inv-card"
                  class:selected={isSelected}
                  onclick={() => (selectedInvGood = item.good)}
                >
                  <span class="item-badge" data-tone={badge.tone} aria-hidden="true">{badge.glyph}</span>
                  <div class="inv-card-body">
                    <div class="inv-card-top">
                      <strong>{item.label}</strong>
                      <span class="inv-qty-pill">{item.qty} {item.unit}</span>
                    </div>
                    <div class="inv-card-sub">
                      <span>{formatMassKg(item.massKg)} · {formatVolumeL(item.volumeL ?? 0)}</span>
                      {#if item.costSource === "mined"}
                        <span class="inv-paid-tag mined">Mined (0cr)</span>
                      {:else if item.avgCostText}
                        <span class="inv-paid-tag">Paid {item.avgCostText}/u</span>
                      {:else}
                        <span class="inv-paid-tag">Cost unknown</span>
                      {/if}
                    </div>
                    {#if bestBid && bestBid.bestBidMinor !== null}
                      {@const unitCostMinor = cargoLineUnitCostMinor(item)}
                      {@const unitDelta = unitCostMinor !== null ? bestBid.bestBidMinor - unitCostMinor : null}
                      <div class="inv-card-offer">
                        Best bid: {bestBid.portName} {bestBid.bestBidText ?? formatMinorCredits(bestBid.bestBidMinor)}
                        {#if unitDelta !== null}
                          <span class:pnl-pos={unitDelta >= 0} class:pnl-neg={unitDelta < 0}>
                            ({unitDelta >= 0 ? "+" : ""}{(unitDelta / 100).toFixed(0)}cr/u)
                          </span>
                        {/if}
                      </div>
                    {/if}
                  </div>
                </button>
              {/each}
            {/if}
          </section>

          <section class="inv-detail-pane" aria-label="selected item details and port offers">
            {#if activeInventoryItem}
              {@const item = activeInventoryItem}
              {@const badge = getCommodityBadge(item.good, item.category, item.stowage)}
              {@const bestAnyBid = getBestBulletinBid(trade, item.good, false, item.qty)}
              {@const itemUnitCostMinor = cargoLineUnitCostMinor(item)}
              {@const bestStackPnlMinor = bestAnyBid ? estimateCargoLineNetProfitMinor(item, trade) : null}
              <div class="inv-detail-head">
                <span class="item-badge lg" data-tone={badge.tone} aria-hidden="true">{badge.glyph}</span>
                <div>
                  <h3>{item.label}</h3>
                  <div class="muted">
                    <code>{item.good}</code> · {item.qty} {item.unit} stowed
                    {#if item.category}· {item.category}{/if}
                    {#if item.stowage}· {item.stowage}{/if}
                  </div>
                  {#if item.note}
                    <p class="inv-note">{item.note}</p>
                  {/if}
                </div>
              </div>

              <div class="inv-metrics-grid">
                <div class="inv-metric-card">
                  <span class="inv-metric-k">Weight &amp; Space</span>
                  <strong>{formatMassKg(item.massKg)} · {formatVolumeL(item.volumeL ?? 0)}</strong>
                  <span class="muted">
                    Per {item.unit}: {formatMassKg(item.unitMassKg ?? 0)} · {formatVolumeL(item.unitVolumeL ?? 0)}
                  </span>
                  <span class="inv-share-line">{computeItemCapacityShare(item)}</span>
                </div>

                <div class="inv-metric-card">
                  <span class="inv-metric-k">Acquisition Cost Basis</span>
                  {#if itemUnitCostMinor !== null && item.avgCostMinor !== null && item.avgCostMinor !== undefined}
                    <strong>
                      {item.avgCostText ?? formatMinorCredits(item.avgCostMinor)} / {item.unit}
                    </strong>
                    <span class="muted">
                      Total paid: {item.totalCostText ?? formatMinorCredits(item.totalCostMinor ?? item.avgCostMinor * item.qty)}
                      · <span class="basis-pill">{formatCostBasisSourceLabel(item.costSource)}</span>
                    </span>
                  {:else}
                    <strong>Cost unknown</strong>
                    <span class="muted">
                      {#if item.referenceMinor && item.referenceMinor > 0}
                        Catalog ref: {formatMinorCredits(item.referenceMinor)}/{item.unit}
                      {:else}
                        No purchase record on ledger
                      {/if}
                    </span>
                  {/if}
                  {#if bestStackPnlMinor !== null && bestAnyBid}
                    <span class="inv-pnl-summary" class:pnl-pos={bestStackPnlMinor >= 0} class:pnl-neg={bestStackPnlMinor < 0}>
                      Est. vs {bestAnyBid.portName}: {bestStackPnlMinor >= 0 ? "+" : "-"}{formatMinorCredits(Math.abs(bestStackPnlMinor))}
                    </span>
                  {/if}
                </div>
              </div>

              {#if activeItemRefining}
                {@const refOpp = activeItemRefining}
                <div
                  class="inv-refining-bar"
                  role="status"
                  aria-label="ore refining value-add advisor"
                >
                  <div class="irb-copy">
                    <span class="irb-tag">Refining ({refOpp.ratioIn}:{refOpp.ratioOut})</span>
                    {#if refOpp.needsMoreForLot > 0}
                      <span>Need +{refOpp.needsMoreForLot}t more for {refOpp.outputLabel} mill lot</span>
                    {:else if refOpp.hasMarketComparison}
                      <span>
                        {refOpp.convertibleInputQty}t → <strong>{refOpp.refinedOutputQty}t {refOpp.outputLabel}</strong> (~{Math.round(refOpp.refinedSaleMinor / 100)}cr @ {refOpp.refinedBestPortName} vs ~{Math.round(refOpp.rawSaleMinor / 100)}cr raw)
                      </span>
                      <span class="irb-delta" class:neg={refOpp.valueAddMinor < 0}>
                        {refOpp.valueAddMinor > 0
                          ? `+${Math.round(refOpp.valueAddMinor / 100)}cr ${BEFORE_WORKS_FEE}`
                          : refOpp.valueAddMinor < 0
                            ? `−${Math.round(Math.abs(refOpp.valueAddMinor) / 100)}cr (Sell Raw)`
                            : `Even ${BEFORE_WORKS_FEE}`}
                      </span>
                    {:else}
                      <span>{refOpp.convertibleInputQty}t → <strong>{refOpp.refinedOutputQty}t {refOpp.outputLabel}</strong> at Port Works</span>
                    {/if}
                  </div>
                  {#if refOpp.valueAddMinor > 0}
                    <button
                      type="button"
                      class="buybtn sm"
                      onclick={() => {
                        openTrade("industry");
                        fillTab("+works");
                      }}
                    >
                      Open Works
                    </button>
                  {/if}
                </div>
              {/if}

              <div class="inv-offers-block">
                <div class="inv-offers-head">
                  <h4>Daily Published Port Offers</h4>
                  <span class="muted">{bulletinAgeText}</span>
                </div>
                {#if activeItemBulletins.length === 0}
                  <p class="muted">
                    No public port bids or asks published in the latest daily bulletin for {item.label}.
                  </p>
                {:else}
                  <table class="inv-offers-table" aria-label="daily published port offers">
                    <thead>
                      <tr>
                        <th>Port</th>
                        <th>Port Bid (Sell)</th>
                        <th>Port Ask (Buy)</th>
                        <th>Est. P/L</th>
                        <th>Action</th>
                      </tr>
                    </thead>
                    <tbody>
                      {#each activeItemBulletins as quote (`${quote.portId}-${quote.venue}`)}
                        {@const unitPnl =
                          quote.bestBidMinor !== null && itemUnitCostMinor !== null
                            ? quote.bestBidMinor - itemUnitCostMinor
                            : null}
                        {@const wantedQty = Math.min(item.qty, quote.bidQty)}
                        {@const stackPnl = unitPnl !== null ? unitPnl * wantedQty : null}
                        <tr class:here-row={quote.isCurrentPort}>
                          <td>
                            <strong>{quote.portName}</strong>
                            {#if quote.isCurrentPort}
                              <span class="htag">[HERE]</span>
                            {/if}
                          </td>
                          <td>
                            {#if quote.bestBidMinor !== null && quote.bidQty > 0}
                              <span class="price bid">{quote.bestBidText ?? formatMinorCredits(quote.bestBidMinor)}</span>
                              <span class="muted"> ({quote.bidQty})</span>
                            {:else}
                              <span class="muted">—</span>
                            {/if}
                          </td>
                          <td>
                            {#if quote.bestAskMinor !== null && quote.askQty > 0}
                              <span class="price">{quote.bestAskText ?? formatMinorCredits(quote.bestAskMinor)}</span>
                              <span class="muted"> ({quote.askQty})</span>
                            {:else}
                              <span class="muted">—</span>
                            {/if}
                          </td>
                          <td>
                            {#if unitPnl !== null && stackPnl !== null}
                              <span class:pnl-pos={unitPnl >= 0} class:pnl-neg={unitPnl < 0}>
                                {unitPnl >= 0 ? "+" : "-"}{formatMinorCredits(Math.abs(unitPnl))}/u
                              </span>
                              <div class="muted small-pnl">
                                ({stackPnl >= 0 ? "+" : "-"}{formatMinorCredits(Math.abs(stackPnl))})
                              </div>
                            {:else if quote.bestBidMinor !== null}
                              <span class="muted">Gross {formatMinorCredits(quote.bestBidMinor * wantedQty)}</span>
                            {:else}
                              <span class="muted">—</span>
                            {/if}
                          </td>
                          <td>
                            {#if quote.isCurrentPort && quote.bestBidMinor !== null && quote.bidQty > 0}
                              <button
                                type="button"
                                class="sellbtn sm"
                                onclick={() => {
                                  openTrade();
                                }}
                              >
                                Sell Here
                              </button>
                            {:else if !quote.isCurrentPort}
                              <button
                                type="button"
                                class="buybtn sm"
                                onclick={() => {
                                  app.tacsim.selectedDestination = quote.portId || quote.venue;
                                  app.tacsim.activeModal = "sailing";
                                  onCmd("+ship/orders");
                                }}
                              >
                                Plot Course
                              </button>
                            {:else}
                              <span class="muted">Docked</span>
                            {/if}
                          </td>
                        </tr>
                      {/each}
                    </tbody>
                  </table>
                {/if}
              </div>
            {:else}
              <p class="muted">Select a stowed item on the left to inspect its weight, volume, cost basis, and daily published port offers.</p>
            {/if}
          </section>
        </div>
        {/if}

      {:else if modal === "detail" && app.tacsim.detailModal}
        <header class="mhead">
          <h2>{app.tacsim.detailModal.title}</h2>
          <div class="tab-switch">
            {#if app.tacsim.detailModal.title.toLowerCase().includes("cargo hold")}
              <button type="button" class="tbtn" onclick={() => openItemInInventory("")}>
                Open Visual Cargo Manifest [I]
              </button>
            {/if}
            <button type="button" class="ghost" onclick={() => app.tacsim.closeModal()}>✕</button>
          </div>
        </header>
        <p class="prose">{app.tacsim.detailModal.body}</p>
      {/if}

      <!-- The cards above can be longer than the window, so what waits and what the server answered stay in view. -->
      <div class="reply-dock">
        <SecondPressLine {twice} />
        {@render serverLines()}
      </div>
    </div>
    {/if}
  </div>
{/if}

<style>
  .reply-dock {
    position: sticky;
    bottom: 0;
    z-index: 2;
  }
  .tac-backdrop {
    position: fixed;
    inset: 0;
    background: rgb(0 0 0 / 62%);
    display: flex;
    align-items: center;
    justify-content: center;
    z-index: 48;
    padding: 1rem;
  }

  .tac-modal {
    background: linear-gradient(180deg, rgba(12, 24, 38, 0.98), rgba(7, 14, 24, 0.99));
    border: 1px solid rgba(56, 189, 248, 0.42);
    border-radius: 3px;
    clip-path: polygon(12px 0, 100% 0, 100% calc(100% - 12px), calc(100% - 12px) 100%, 0 100%, 0 12px);
    padding: 1rem 1.2rem;
    width: min(34rem, calc(100vw - 2rem));
    max-height: 86vh;
    overflow-y: auto;
    display: flex;
    flex-direction: column;
    gap: 0.75rem;
    box-shadow:
      0 14px 40px rgb(0 0 0 / 68%),
      inset 0 1px 0 rgba(125, 211, 252, 0.24),
      inset 0 -1px 0 rgba(15, 32, 52, 0.9);
  }

  .tac-modal.wide {
    width: min(74rem, calc(100vw - 2rem));
  }

  .mhead {
    display: flex;
    align-items: flex-start;
    justify-content: space-between;
    gap: 0.75rem;
    flex-wrap: wrap;
    padding: 0.52rem 0.68rem;
    border: 1px solid rgba(56, 189, 248, 0.34);
    border-top: 2px solid rgba(56, 189, 248, 0.78);
    border-radius: 5px;
    background: linear-gradient(180deg, rgba(14, 30, 48, 0.92), rgba(8, 18, 30, 0.86));
  }

  .mhead h2 {
    margin: 0;
    font-size: 0.98rem;
    letter-spacing: 0.03em;
  }

  .sub {
    font-size: 0.8rem;
    color: var(--fg-muted);
  }

  .cr {
    color: #66eeaa;
    font-family: var(--font-mono);
  }

  .tab-switch {
    display: flex;
    gap: 0.35rem;
    flex-wrap: wrap;
  }

  .tbtn {
    background: linear-gradient(180deg, rgba(16, 30, 46, 0.96), rgba(9, 18, 29, 0.98));
    border: 1px solid rgba(71, 120, 165, 0.45);
    border-radius: 2px;
    clip-path: polygon(5px 0, 100% 0, 100% calc(100% - 5px), calc(100% - 5px) 100%, 0 100%, 0 5px);
    color: var(--fg-muted);
    font: inherit;
    font-size: 0.8rem;
    font-weight: 600;
    padding: 0.28rem 0.72rem;
    cursor: pointer;
    box-shadow: inset 0 1px 0 rgba(148, 210, 255, 0.12);
    transition: border-color 110ms ease, filter 110ms ease;
  }

  .tbtn:hover {
    border-color: rgba(56, 189, 248, 0.7);
    color: #e6f6ff;
  }

  .tbtn.active {
    background: linear-gradient(180deg, #1b5a82, #103b57);
    border-color: #4cc2ff;
    color: #f0faff;
    box-shadow: inset 0 1px 0 rgba(186, 230, 253, 0.3);
  }

  .gauges {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(10.5rem, 1fr));
    gap: 0.5rem;
    padding: 0.55rem;
    background: var(--bg);
    border: 1px solid var(--border);
    border-radius: 8px;
  }

  .gauge {
    display: flex;
    flex-direction: column;
    gap: 0.22rem;
  }

  .gtop {
    display: flex;
    justify-content: space-between;
    font-size: 0.73rem;
    font-family: var(--font-mono);
    color: var(--fg-muted);
  }

  .gbar {
    height: 7px;
    background: var(--bg-input);
    border-radius: 999px;
    overflow: hidden;
  }

  .gfill {
    height: 100%;
  }

  .gfill.mass { background: #3da8f5; }
  .gfill.vol { background: #9b72f2; }
  .gfill.tank { background: #3dd68c; }
  .gfill.stores { background: #f5b642; }

  .qty-row, .act-row, .foot-row {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.4rem;
  }

  .qchip {
    background: var(--bg);
    border: 1px solid var(--border);
    border-radius: 999px;
    color: var(--fg-muted);
    font-family: var(--font-mono);
    font-size: 0.74rem;
    padding: 0.14rem 0.58rem;
    cursor: pointer;
  }

  .qchip.on {
    background: #174c70;
    border-color: #44b0ef;
    color: #fff;
  }

  .tables {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(22rem, 1fr));
    gap: 0.75rem;
  }

  .tcol h3, .sailing-body h3 {
    margin: 0 0 0.4rem 0;
    font-size: 0.84rem;
    color: var(--fg-muted);
    text-transform: uppercase;
    letter-spacing: 0.04em;
  }

  .rows {
    display: flex;
    flex-direction: column;
    gap: 0.35rem;
    max-height: 16rem;
    overflow-y: auto;
  }

  .lrow {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
    padding: 0.4rem 0.55rem;
    border: 1px solid var(--border);
    border-radius: 6px;
    background: var(--bg);
  }

  .lmeta {
    display: flex;
    flex-direction: column;
    font-size: 0.82rem;
  }

  .lact {
    display: flex;
    align-items: center;
    gap: 0.35rem;
    flex: none;
  }

  .price {
    font-family: var(--font-mono);
    font-size: 0.8rem;
    color: #77d8ff;
  }

  .price.bid {
    color: #ffd077;
  }

  .buybtn, .sellbtn, .ghost {
    border-radius: 2px;
    clip-path: polygon(5px 0, 100% 0, 100% calc(100% - 5px), calc(100% - 5px) 100%, 0 100%, 0 5px);
    font: inherit;
    font-size: 0.78rem;
    font-weight: 700;
    padding: 0.3rem 0.72rem;
    cursor: pointer;
    box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.14);
    transition: filter 110ms ease, transform 80ms ease;
  }

  .buybtn:hover, .sellbtn:hover, .ghost:hover {
    filter: brightness(1.14);
  }

  .buybtn:active, .sellbtn:active, .ghost:active {
    transform: translateY(1px);
  }

  .buybtn {
    background: linear-gradient(180deg, #1c7053, #114734);
    border: 1px solid #3dd69b;
    color: #eafff5;
  }

  .sellbtn {
    background: linear-gradient(180deg, #75461d, #4b2c12);
    border: 1px solid #e59946;
    color: #fff5e8;
  }

  .ghost {
    background: linear-gradient(180deg, rgba(19, 34, 52, 0.9), rgba(11, 20, 32, 0.94));
    border: 1px solid rgba(78, 130, 178, 0.5);
    color: #c2dff5;
  }

  .ghost.sm {
    padding: 0.22rem 0.48rem;
  }

  .muted {
    color: var(--fg-muted);
    font-size: 0.78rem;
  }

  .prose {
    margin: 0;
    font-size: 0.88rem;
    line-height: 1.45;
    color: var(--fg);
  }

  .form-row {
    display: flex;
    gap: 0.45rem;
  }

  .form-row input {
    flex: 1;
    background: var(--bg-input);
    border: 1px solid var(--border);
    border-radius: 6px;
    color: var(--fg);
    font: inherit;
    font-size: 0.86rem;
    padding: 0.38rem 0.6rem;
  }

  .topic-list {
    display: flex;
    flex-wrap: wrap;
    gap: 0.4rem;
  }

  .topic-btn {
    background: var(--bg);
    border: 1px solid var(--border);
    border-radius: 6px;
    color: #9ad8ff;
    font: inherit;
    font-size: 0.8rem;
    padding: 0.3rem 0.65rem;
    cursor: pointer;
  }

  .dest-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(10rem, 1fr));
    gap: 0.45rem;
    margin-bottom: 0.65rem;
  }

  .dest-card {
    display: flex;
    flex-direction: column;
    align-items: flex-start;
    gap: 0.15rem;
    padding: 0.5rem 0.65rem;
    border-radius: 7px;
    border: 1px solid var(--border);
    background: var(--bg);
    color: var(--fg);
    font: inherit;
    font-size: 0.8rem;
    cursor: pointer;
    text-align: left;
  }

  .dest-card span {
    font-size: 0.72rem;
    color: var(--fg-muted);
  }

  .dest-card.on {
    background: #144262;
    border-color: #44b2f0;
  }

  .dest-card .dest-telemetry {
    font-family: var(--font-mono);
    font-size: 0.68rem;
    margin-top: 0.1rem;
  }

  .dest-card .dest-telemetry.warn {
    color: #fbbf24;
  }

  .via-route-row {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.45rem;
    margin: 0.4rem 0 0.55rem;
    padding: 0.42rem 0.6rem;
    border-radius: 7px;
    border: 1px solid var(--border);
    background: color-mix(in srgb, var(--bg) 82%, #13283d);
  }

  .via-label {
    font-family: var(--font-mono);
    font-size: 0.72rem;
    font-weight: 700;
    color: var(--fg-muted);
    text-transform: uppercase;
    letter-spacing: 0.04em;
  }

  .via-pill {
    font-family: var(--font-mono);
    font-size: 0.72rem;
    padding: 0.25rem 0.55rem;
    border-radius: 5px;
    border: 1px solid var(--border);
    background: var(--bg);
    color: var(--fg-muted);
    cursor: pointer;
  }

  .via-pill.on {
    background: #144262;
    border-color: #44b2f0;
    color: #eaf7ff;
    font-weight: 700;
  }

  .sim-roster {
    display: flex;
    flex-wrap: wrap;
    gap: 0.35rem;
  }

  .slot-chip {
    font-family: var(--font-mono);
    font-size: 0.75rem;
    padding: 0.15rem 0.5rem;
    border-radius: 6px;
    border: 1px solid var(--border);
  }

  .slot-chip.red { color: #ff8877; border-color: #883328; }
  .slot-chip.blue { color: #77bbff; border-color: #285588; }

  .sim-chassis-dossier {
    display: flex;
    flex-wrap: wrap;
    align-items: baseline;
    gap: 0.35rem 0.65rem;
    padding: 0.4rem 0.6rem;
    border-radius: 6px;
    border: 1px solid rgba(56, 189, 248, 0.3);
    border-left: 3px solid #38bdf8;
    background: rgba(8, 20, 34, 0.72);
    font-size: 0.75rem;
  }

  .sim-chassis-title {
    color: #7dd3fc;
  }

  .sim-chassis-stat {
    font-family: var(--font-mono);
    color: var(--fg);
  }

  .qchip.active-sim-chip {
    border-color: #38bdf8;
    background: rgba(56, 189, 248, 0.22);
    color: #e0f2fe;
  }

  .book-acct-btns {
    display: flex;
    flex-wrap: wrap;
    gap: 0.3rem;
    margin-left: auto;
  }

  .econ-pane {
    display: flex;
    flex-direction: column;
    gap: 0.65rem;
  }

  .mini-input {
    width: 5.5rem;
    background: var(--bg-input);
    border: 1px solid var(--border);
    border-radius: 6px;
    color: var(--fg);
    font: inherit;
    font-family: var(--font-mono);
    font-size: 0.78rem;
    padding: 0.25rem 0.45rem;
  }

  .mini-select {
    background: var(--bg-input);
    border: 1px solid var(--border);
    border-radius: 6px;
    color: var(--fg);
    font: inherit;
    font-family: var(--font-mono);
    font-size: 0.76rem;
    padding: 0.25rem 0.45rem;
  }

  .sellbtn:disabled {
    opacity: 0.45;
    cursor: not-allowed;
  }

  .spark-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(18rem, 1fr));
    gap: 0.6rem;
  }

  .spark-card {
    display: flex;
    flex-direction: column;
    gap: 0.25rem;
    padding: 0.55rem 0.7rem;
    border-radius: 8px;
    border: 1px solid var(--border);
    background: var(--bg);
  }

  .spark-line {
    font-family: var(--font-mono);
    font-size: 1.05rem;
    letter-spacing: 0.08em;
  }

  .spark-line.ask {
    color: #66d8ff;
  }

  .spark-line.bid {
    color: #ffd077;
  }

  /* The desk gives up height to the server lines under it. */
  .desk {
    display: flex;
    flex-direction: column;
    max-height: calc(100vh - 2rem);
  }
  .desk > :global(*) {
    min-height: 0;
  }
  /* The World and Squad windows are where the longest answers are read. */
  .desk > .modal-log {
    max-height: 35vh;
  }

  .modal-log {
    flex: none;
    background: #070d16;
    border: 1px solid var(--border);
    border-radius: 6px;
    padding: 0.45rem 0.6rem;
    font-family: var(--font-mono);
    font-size: 0.75rem;
    color: #b8d8f0;
    max-height: 7.5rem;
    overflow-y: auto;
    white-space: pre-wrap;
  }

  .help-page {
    flex: none;
  }
  .help-page pre {
    margin: 0;
    max-height: 45vh;
    overflow-y: auto;
    padding: 0.6rem 0.8rem;
    border: 1px solid var(--border);
    border-radius: 6px;
    background: #070d16;
    color: #b8d8f0;
    font-family: var(--font-mono);
    font-size: 0.78rem;
    white-space: pre-wrap;
    overflow-wrap: anywhere;
  }

  .quest-banner {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.6rem;
    flex-wrap: wrap;
    padding: 0.45rem 0.7rem;
    border-radius: 7px;
    border: 1px solid #d4a634;
    background: rgba(62, 46, 12, 0.9);
    color: #fff2c4;
    font-size: 0.8rem;
  }

  .quest-banner.recover {
    border-color: rgba(248, 113, 113, 0.82);
    background: rgba(127, 29, 29, 0.56);
    color: #fecaca;
  }

  .quest-banner.ready {
    border-color: rgba(52, 211, 153, 0.72);
    background: rgba(16, 74, 52, 0.52);
    color: #d1fae5;
  }

  .quest-banner.sell-payday {
    border-color: rgba(245, 193, 66, 0.85);
    background: rgba(74, 52, 12, 0.78);
    color: #fef3c7;
  }

  .quest-banner.sell-payday .qtag {
    color: #fbbf24;
  }

  .qb-text {
    display: flex;
    align-items: center;
    gap: 0.4rem;
    flex-wrap: wrap;
  }

  .qtag {
    color: #ffd84d;
    font-weight: 700;
    font-family: var(--font-mono);
  }

  .quest-banner.recover .qtag {
    color: #f87171;
  }

  .quest-banner.ready .qtag {
    color: #6ee7b7;
  }

  .htag {
    color: #66d8ff;
    font-weight: 700;
    font-family: var(--font-mono);
    font-size: 0.72rem;
  }

  .dest-card.here {
    border-color: rgba(102, 216, 255, 0.55);
  }

  .qbtn-gold {
    padding: 0.25rem 0.65rem;
    border-radius: 6px;
    border: 1px solid #ffd84d;
    background: #7a5410;
    color: #ffffff;
    font: inherit;
    font-size: 0.76rem;
    font-weight: 700;
    cursor: pointer;
  }

  .qbtn-gold.recover {
    border-color: #f87171;
    background: #991b1b;
    color: #fee2e2;
  }

  .lrow.quest-match {
    border-color: #d4a634;
    background: rgba(62, 48, 14, 0.55);
  }

  .lrow.unfunded {
    opacity: 0.62;
  }

  .sellbtn.warn-undock {
    background: rgba(154, 72, 16, 0.85);
    border-color: #f97316;
    color: #ffedd5;
  }

  .dest-card.quest-match,
  .qchip.quest-match {
    border-color: #d4a634;
    box-shadow: inset 0 0 0 1px rgba(255, 216, 77, 0.35);
    color: #fef3c7;
  }

  .gauge.quest-target {
    border-color: #d4a634;
    background: rgba(62, 48, 14, 0.45);
  }

  .gauge.quest-ready {
    border-color: #34d399;
    background: rgba(16, 74, 52, 0.45);
  }

  .hold-readiness-strip {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.4rem;
    padding: 0.25rem 0.1rem;
    font-family: var(--font-mono);
    font-size: 0.74rem;
  }

  .hold-quest-pill {
    padding: 0.15rem 0.55rem;
    border-radius: 999px;
    border: 1px solid #d4a634;
    background: rgba(62, 46, 12, 0.78);
    color: #fff2c4;
    font-weight: 700;
  }

  .hold-quest-pill.ready {
    border-color: #34d399;
    background: rgba(12, 64, 45, 0.85);
    color: #a7f3d0;
  }

  .hold-lot-chip {
    padding: 0.12rem 0.48rem;
    border-radius: 6px;
    border: 1px solid var(--border);
    background: var(--bg);
    color: var(--fg-muted);
  }

  .hold-lot-chip.quest-lot {
    border-color: #d4a634;
    background: rgba(62, 48, 14, 0.48);
    color: #fef3c7;
    font-weight: 600;
  }

  .refit-check-strip {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.55rem;
    padding: 0.35rem 0.65rem;
    border-radius: 6px;
    border: 1px solid rgba(212, 166, 52, 0.65);
    background: rgba(54, 40, 10, 0.72);
    color: #fde68a;
    font-family: var(--font-mono);
    font-size: 0.74rem;
  }

  .refit-check-strip.ready {
    border-color: #34d399;
    background: rgba(12, 64, 45, 0.78);
    color: #a7f3d0;
  }

  .refit-check-strip.ready .qtag,
  .refit-check-strip .ok {
    color: #6ee7b7;
  }

  .refit-check-strip.recover {
    border-color: rgba(248, 113, 113, 0.82);
    background: rgba(127, 29, 29, 0.56);
    color: #fecaca;
  }

  .refit-check-strip.recover .qtag {
    color: #fca5a5;
  }

  .trip-rt-badge,
  .trip-margin-badge {
    display: inline-block;
    padding: 0.04rem 0.36rem;
    border-radius: 4px;
    font-weight: 700;
  }

  .trip-margin-badge.profit {
    color: #6ee7b7;
    background: rgba(16, 74, 52, 0.56);
    border: 1px solid rgba(52, 211, 153, 0.55);
  }

  .trip-rt-badge.warn {
    color: #fde68a;
    background: rgba(113, 63, 18, 0.52);
    border: 1px solid rgba(250, 204, 21, 0.58);
  }

  .trip-margin-badge.loss {
    color: #fca5a5;
    background: rgba(127, 29, 29, 0.55);
    border: 1px solid rgba(248, 113, 113, 0.65);
  }

  .trip-empty-arb {
    display: inline-flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.4rem;
    color: #a7f3d0;
  }

  .corridor-margin-badge {
    display: inline-block;
    width: fit-content;
    margin-top: 0.14rem;
    padding: 0.04rem 0.38rem;
    border-radius: 4px;
    border: 1px solid rgba(52, 211, 153, 0.48);
    background: rgba(12, 64, 45, 0.56);
    color: #6ee7b7;
    font-family: var(--font-mono);
    font-size: 0.69rem;
    font-weight: 600;
  }

  .fits-hint {
    color: #7dd3fc;
    font-weight: 600;
  }

  .coop-charter-card {
    display: flex;
    flex-direction: column;
    gap: 0.35rem;
    padding: 0.5rem 0.7rem;
    border-radius: 7px;
    border: 1px solid rgba(56, 189, 248, 0.45);
    background: rgba(12, 34, 54, 0.65);
    color: #e0f2fe;
    font-family: var(--font-mono);
    font-size: 0.75rem;
  }

  .coop-charter-card.ready {
    border-color: rgba(52, 211, 153, 0.55);
    background: rgba(10, 44, 34, 0.72);
    color: #dcfce7;
  }

  .coop-charter-card.warn {
    border-color: rgba(251, 191, 36, 0.58);
    background: rgba(64, 42, 10, 0.68);
    color: #fef3c7;
  }

  .cc-copy {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.42rem;
  }

  .cc-badge {
    display: inline-block;
    font-size: 0.64rem;
    font-weight: 800;
    text-transform: uppercase;
    letter-spacing: 0.05em;
    padding: 0.06rem 0.42rem;
    border-radius: 4px;
    color: #082f49;
    background: #38bdf8;
  }

  .coop-charter-card.ready .cc-badge {
    color: #052e16;
    background: #34d399;
  }

  .coop-charter-card.warn .cc-badge {
    color: #451a03;
    background: #fbbf24;
  }

  .cc-vitals {
    color: #bae6fd;
  }

  .coop-charter-card.ready .cc-vitals {
    color: #a7f3d0;
  }

  .coop-charter-card.warn .cc-vitals {
    color: #fde68a;
  }

  .cc-sub {
    color: var(--fg-muted);
    font-size: 0.71rem;
  }

  .cc-btns {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.4rem;
  }

  .sim-debrief-card {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
    padding: 0.55rem 0.7rem;
    border: 1px solid rgba(56, 189, 248, 0.4);
    border-left: 3px solid #38bdf8;
    border-radius: 6px;
    background: linear-gradient(90deg, rgba(14, 34, 52, 0.92), rgba(10, 18, 30, 0.88));
  }

  .sim-debrief-card.pb {
    border-color: rgba(251, 191, 36, 0.6);
    border-left-color: #fbbf24;
    background: linear-gradient(90deg, rgba(66, 46, 12, 0.9), rgba(16, 22, 34, 0.9));
  }

  .sim-debrief-card.loss {
    border-color: rgba(248, 113, 113, 0.45);
    border-left-color: #f87171;
  }

  .sim-debrief-copy {
    display: flex;
    flex-direction: column;
    gap: 0.2rem;
    min-width: 0;
  }

  .sim-debrief-head {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.4rem;
    font-size: 0.84rem;
  }

  .sim-debrief-badge {
    display: inline-block;
    padding: 0.1rem 0.42rem;
    border-radius: 4px;
    font-size: 0.72rem;
    font-weight: 700;
    background: rgba(56, 189, 248, 0.18);
    color: #7dd3fc;
    border: 1px solid rgba(56, 189, 248, 0.4);
  }

  .sim-debrief-badge.pb {
    background: rgba(251, 191, 36, 0.22);
    color: #fde68a;
    border-color: rgba(251, 191, 36, 0.6);
  }

  .sim-debrief-stats {
    font-size: 0.78rem;
    color: #cbd5e1;
  }

  .sim-debrief-actions {
    display: flex;
    flex-wrap: wrap;
    gap: 0.35rem;
  }

  .sim-tour-board {
    display: flex;
    flex-direction: column;
    gap: 0.42rem;
    padding: 0.5rem 0.65rem;
    border: 1px solid rgba(251, 191, 36, 0.35);
    border-left: 3px solid #fbbf24;
    border-radius: 6px;
    background: rgba(12, 20, 32, 0.85);
  }

  .sim-tour-tabs {
    display: flex;
    flex-wrap: wrap;
    gap: 0.3rem;
  }

  .sim-tour-tabs .qchip.active {
    background: rgba(217, 119, 6, 0.35);
    border-color: #fbbf24;
    color: #fef3c7;
  }

  .tour-chip {
    cursor: pointer;
    font: inherit;
  }

  .sim-tour-head {
    display: flex;
    flex-wrap: wrap;
    justify-content: space-between;
    align-items: center;
    gap: 0.35rem;
    margin-bottom: 0.3rem;
    font-size: 0.78rem;
  }

  .sim-tour-table {
    width: 100%;
    border-collapse: collapse;
    font-size: 0.74rem;
  }

  .sim-tour-table th,
  .sim-tour-table td {
    text-align: left;
    padding: 0.2rem 0.35rem;
    border-bottom: 1px solid rgba(148, 163, 184, 0.16);
  }

  .sim-tour-table th {
    color: var(--fg-muted);
    font-weight: 700;
    font-size: 0.68rem;
    text-transform: uppercase;
  }

  .sim-tour-table .mono {
    font-family: var(--font-mono);
    font-size: 0.7rem;
  }

  .sim-medal-pill {
    display: inline-flex;
    align-items: center;
    padding: 0.05rem 0.36rem;
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 800;
    letter-spacing: 0.04em;
    border-radius: 3px;
    border: 1px solid rgba(229, 154, 92, 0.55);
    color: #f6c496;
    background: rgba(74, 42, 16, 0.72);
    margin-left: 0.25rem;
  }

  .sim-medal-pill[data-medal="silver"] {
    border-color: rgba(203, 213, 225, 0.65);
    color: #e2e8f0;
    background: rgba(51, 65, 85, 0.78);
  }

  .sim-medal-pill[data-medal="gold"] {
    border-color: rgba(251, 191, 36, 0.75);
    color: #fde047;
    background: rgba(84, 58, 10, 0.82);
  }

  .sim-medal-pill[data-medal="ace"] {
    border-color: rgba(56, 189, 248, 0.85);
    color: #7dd3fc;
    background: rgba(12, 64, 92, 0.86);
  }

  .sim-career-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.45rem;
    padding: 0.45rem 0.65rem;
    border-radius: 6px;
    border: 1px solid rgba(56, 189, 248, 0.4);
    border-left: 3px solid #38bdf8;
    background: rgba(10, 22, 36, 0.88);
    font-size: 0.78rem;
  }

  .sim-career-bar.all-ace {
    border-color: rgba(56, 189, 248, 0.75);
    background: rgba(8, 36, 54, 0.92);
  }

  .sim-career-copy {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.35rem;
  }

  .sim-career-head {
    font-family: var(--font-mono);
    font-size: 0.7rem;
    font-weight: 800;
    letter-spacing: 0.05em;
    color: #fde047;
  }

  .sim-career-bar.all-ace .sim-career-head {
    color: #7dd3fc;
  }

  .sim-tour-controls {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.4rem;
  }

  .sim-tour-scope {
    display: flex;
    flex-wrap: wrap;
    gap: 0.25rem;
  }

  .sim-pace-pill {
    display: inline-block;
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 700;
    padding: 0.04rem 0.34rem;
    border-radius: 3px;
    margin-left: 0.25rem;
    border: 1px solid rgba(251, 146, 60, 0.55);
    color: #fed7aa;
    background: rgba(124, 45, 18, 0.45);
  }

  .sim-pace-pill.ahead {
    border-color: rgba(52, 211, 153, 0.6);
    color: #6ee7b7;
    background: rgba(16, 74, 52, 0.48);
  }

  .vendor-split {
    display: grid;
    grid-template-columns: minmax(0, 1.9fr) minmax(16rem, 1fr);
    gap: 0.75rem;
    align-items: start;
  }

  @media (max-width: 980px) {
    .vendor-split {
      grid-template-columns: minmax(0, 1fr);
    }
  }

  .lrow-head {
    display: flex;
    align-items: flex-start;
    gap: 0.5rem;
    min-width: 0;
  }

  .item-badge {
    width: 1.8rem;
    height: 1.8rem;
    flex: none;
    display: inline-flex;
    align-items: center;
    justify-content: center;
    border-radius: 4px;
    border: 1px solid rgba(94, 165, 224, 0.55);
    background: linear-gradient(180deg, rgba(20, 40, 62, 0.94), rgba(10, 22, 36, 0.96));
    color: #93c5fd;
    font-size: 0.9rem;
    box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.14);
  }

  .item-badge.sm {
    width: 1.45rem;
    height: 1.45rem;
    font-size: 0.76rem;
  }

  .item-badge.lg {
    width: 2.6rem;
    height: 2.6rem;
    font-size: 1.3rem;
  }

  .item-badge[data-tone="ore"] { border-color: #d97706; color: #fcd34d; background: rgba(78, 42, 12, 0.78); }
  .item-badge[data-tone="metal"] { border-color: #38bdf8; color: #bae6fd; background: rgba(12, 54, 82, 0.78); }
  .item-badge[data-tone="ice"] { border-color: #67e8f9; color: #cffafe; background: rgba(12, 66, 86, 0.78); }
  .item-badge[data-tone="alloy"] { border-color: #a78bfa; color: #ddd6fe; background: rgba(46, 26, 88, 0.78); }
  .item-badge[data-tone="part"] { border-color: #fb923c; color: #fed7aa; background: rgba(82, 38, 12, 0.78); }
  .item-badge[data-tone="fuel"] { border-color: #34d399; color: #a7f3d0; background: rgba(10, 62, 44, 0.78); }
  .item-badge[data-tone="stores"] { border-color: #facc15; color: #fef08a; background: rgba(72, 54, 10, 0.78); }
  .item-badge[data-tone="ammo"] { border-color: #f87171; color: #fecaca; background: rgba(88, 20, 26, 0.78); }

  .owned-pill {
    display: inline-block;
    margin-left: 0.35rem;
    padding: 0.03rem 0.36rem;
    border-radius: 999px;
    border: 1px solid rgba(52, 211, 153, 0.65);
    background: rgba(12, 68, 48, 0.78);
    color: #a7f3d0;
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 700;
    vertical-align: middle;
  }

  .price-stack {
    display: flex;
    flex-direction: column;
    align-items: flex-end;
    line-height: 1.15;
  }

  .line-total {
    font-family: var(--font-mono);
    font-size: 0.66rem;
    color: var(--fg-muted);
  }

  .line-total.bid-rev {
    color: #86efac;
  }

  .exchange-filter-row {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.45rem;
    padding: 0.35rem 0.5rem;
    border: 1px solid rgba(56, 130, 186, 0.28);
    border-radius: 6px;
    background: rgba(8, 17, 29, 0.72);
  }

  .exchange-search-input {
    flex: 1 1 12rem;
    min-width: 9rem;
  }

  .exchange-quick-chips {
    display: inline-flex;
    align-items: center;
    gap: 0.3rem;
  }

  .spread-matrix-panel {
    display: flex;
    flex-direction: column;
    gap: 0.5rem;
    padding: 0.55rem 0.65rem;
    border: 1px solid rgba(52, 211, 153, 0.36);
    border-radius: 7px;
    background: rgba(6, 22, 28, 0.86);
  }

  .spread-matrix-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 0.45rem;
  }

  .spread-matrix-head h3 {
    margin: 0;
    font-size: 0.88rem;
    color: #a7f3d0;
  }

  .spread-matrix-rows {
    display: flex;
    flex-direction: column;
    gap: 0.4rem;
    max-height: 18rem;
    overflow-y: auto;
  }

  .spread-matrix-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 0.5rem;
    padding: 0.4rem 0.55rem;
    border: 1px solid rgba(56, 130, 186, 0.28);
    border-radius: 6px;
    background: rgba(9, 19, 32, 0.85);
  }

  .spread-matrix-row.buy-here {
    border-color: rgba(52, 211, 153, 0.55);
    background: rgba(6, 44, 34, 0.42);
  }

  .spread-row-main {
    display: flex;
    align-items: center;
    gap: 0.5rem;
    min-width: 0;
  }

  .spread-row-copy {
    display: flex;
    flex-direction: column;
    gap: 0.14rem;
  }

  .spread-row-title {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.38rem;
    font-size: 0.84rem;
  }

  .spread-here-pill {
    font-family: var(--mono, monospace);
    font-size: 0.68rem;
    font-weight: 700;
    padding: 0.04rem 0.32rem;
    border-radius: 4px;
    color: #6ee7b7;
    background: rgba(16, 74, 52, 0.65);
    border: 1px solid rgba(52, 211, 153, 0.65);
  }

  .spread-margin {
    font-family: var(--mono, monospace);
    font-size: 0.78rem;
    font-weight: 700;
    color: #6ee7b7;
  }

  .spread-row-sub {
    font-size: 0.76rem;
  }

  .spread-load {
    color: #fde68a;
  }

  .lmeta-badges {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.3rem;
    margin-top: 0.14rem;
  }

  .pnl-pill {
    display: inline-block;
    padding: 0.04rem 0.38rem;
    border-radius: 999px;
    font-family: var(--font-mono);
    font-size: 0.66rem;
    font-weight: 700;
  }

  .pnl-pill[data-tone="profit"] {
    background: rgba(16, 86, 54, 0.72);
    border: 1px solid rgba(74, 222, 128, 0.42);
    color: #a7f3d0;
  }

  .pnl-pill[data-tone="loss"] {
    background: rgba(102, 28, 28, 0.72);
    border: 1px solid rgba(248, 113, 113, 0.42);
    color: #fecaca;
  }

  .pnl-pill[data-tone="even"] {
    background: rgba(48, 66, 88, 0.72);
    border: 1px solid rgba(148, 163, 184, 0.38);
    color: #cbd5e1;
  }

  .short-pill {
    display: inline-block;
    padding: 0.04rem 0.38rem;
    border-radius: 999px;
    font-family: var(--font-mono);
    font-size: 0.66rem;
    font-weight: 700;
    background: rgba(112, 28, 28, 0.78);
    border: 1px solid rgba(248, 113, 113, 0.48);
    color: #fecaca;
  }

  .fits-hint.tight {
    color: #fbbf24;
    font-weight: 700;
  }

  .none-in-hold {
    margin-left: 0.3rem;
    font-size: 0.72rem;
    font-weight: 400;
  }

  .hold-pnl-line {
    display: block;
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 600;
  }

  .hold-pnl-line[data-tone="profit"] {
    color: #86efac;
  }

  .hold-pnl-line[data-tone="loss"] {
    color: #fca5a5;
  }

  .hold-pnl-line[data-tone="even"] {
    color: var(--fg-muted);
  }

  .portfolio-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 0.45rem;
    padding: 0.42rem 0.6rem;
    border: 1px solid rgba(52, 211, 153, 0.36);
    border-radius: 6px;
    background: rgba(8, 28, 26, 0.88);
    font-size: 0.78rem;
  }

  .portfolio-metrics {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.55rem;
  }

  .portfolio-tag {
    font-size: 0.66rem;
    font-weight: 800;
    text-transform: uppercase;
    letter-spacing: 0.04em;
    padding: 0.08rem 0.4rem;
    border-radius: 4px;
    background: rgba(16, 86, 62, 0.85);
    color: #a7f3d0;
  }

  .qty-stepper {
    display: inline-flex;
    align-items: center;
    border: 1px solid rgba(78, 130, 178, 0.5);
    border-radius: 4px;
    background: rgba(8, 16, 28, 0.9);
    overflow: hidden;
  }

  .step-btn {
    background: transparent;
    border: none;
    color: #cbe7ff;
    font-family: var(--font-mono);
    font-size: 0.72rem;
    font-weight: 700;
    padding: 0.16rem 0.36rem;
    cursor: pointer;
  }

  .step-btn:hover:not(:disabled) {
    background: rgba(56, 189, 248, 0.22);
    color: #ffffff;
  }

  .step-btn:disabled {
    opacity: 0.38;
    cursor: not-allowed;
  }

  .step-btn.max {
    border-left: 1px solid rgba(78, 130, 178, 0.35);
    color: #7dd3fc;
    font-size: 0.66rem;
  }

  .step-val {
    min-width: 1.5rem;
    text-align: center;
    font-family: var(--font-mono);
    font-size: 0.74rem;
    color: #f8fafc;
    padding: 0 0.2rem;
  }

  .hold-pane {
    display: flex;
    flex-direction: column;
    gap: 0.45rem;
    padding: 0.6rem;
    border: 1px solid rgba(56, 189, 248, 0.36);
    border-top: 2px solid rgba(52, 211, 153, 0.72);
    border-radius: 6px;
    background: rgba(8, 18, 30, 0.88);
  }

  .hold-pane-head {
    display: flex;
    align-items: flex-start;
    justify-content: space-between;
    gap: 0.4rem;
  }

  .hold-pane-head h3 {
    margin: 0;
    font-size: 0.84rem;
    text-transform: uppercase;
    letter-spacing: 0.04em;
    color: #a7f3d0;
  }

  .hold-pane-bulletin {
    font-family: var(--font-mono);
    font-size: 0.68rem;
    color: #7dd3fc;
    padding: 0.18rem 0.42rem;
    border-radius: 4px;
    background: rgba(14, 42, 66, 0.6);
    border: 1px solid rgba(56, 189, 248, 0.28);
  }

  .hold-empty-msg {
    font-size: 0.78rem;
    margin: 0.25rem 0;
  }

  .hold-rows {
    display: flex;
    flex-direction: column;
    gap: 0.38rem;
    max-height: 22rem;
    overflow-y: auto;
  }

  .hold-row {
    display: flex;
    flex-direction: column;
    gap: 0.32rem;
    padding: 0.42rem 0.5rem;
    border: 1px solid rgba(71, 120, 165, 0.38);
    border-radius: 5px;
    background: rgba(12, 24, 38, 0.9);
  }

  .hold-row-top {
    display: flex;
    align-items: flex-start;
    gap: 0.45rem;
  }

  .hold-row-meta {
    display: flex;
    flex-direction: column;
    font-size: 0.76rem;
    min-width: 0;
  }

  .hold-cost-line {
    font-family: var(--font-mono);
    font-size: 0.69rem;
    color: #bae6fd;
  }

  .hold-cost-line.mined {
    color: #fde68a;
  }

  .hold-bid-hint {
    font-family: var(--font-mono);
    font-size: 0.68rem;
    color: #6ee7b7;
  }

  .hold-row-acts {
    display: flex;
    flex-wrap: wrap;
    gap: 0.3rem;
  }

  .inv-bulletin-tag {
    font-family: var(--font-mono);
    color: #7dd3fc;
  }

  .inv-count-hint {
    margin-left: auto;
    font-family: var(--font-mono);
    font-size: 0.74rem;
  }

  .inv-split {
    display: grid;
    grid-template-columns: minmax(17rem, 1fr) minmax(0, 1.55fr);
    gap: 0.75rem;
    align-items: start;
  }

  @media (max-width: 860px) {
    .inv-split {
      grid-template-columns: minmax(0, 1fr);
    }
  }

  .inv-list-pane {
    display: flex;
    flex-direction: column;
    gap: 0.4rem;
    max-height: 26rem;
    overflow-y: auto;
    padding-right: 0.15rem;
  }

  .inv-empty {
    display: flex;
    flex-direction: column;
    align-items: flex-start;
    gap: 0.5rem;
    padding: 0.85rem;
    border: 1px dashed rgba(78, 130, 178, 0.45);
    border-radius: 6px;
  }

  .inv-card {
    display: flex;
    align-items: flex-start;
    gap: 0.55rem;
    width: 100%;
    text-align: left;
    padding: 0.5rem 0.6rem;
    border-radius: 6px;
    border: 1px solid rgba(71, 120, 165, 0.42);
    background: rgba(11, 22, 36, 0.92);
    color: var(--fg);
    cursor: pointer;
    font: inherit;
    transition: border-color 100ms ease, background 100ms ease;
  }

  .inv-card:hover {
    border-color: rgba(56, 189, 248, 0.75);
  }

  .inv-card.selected {
    border-color: #38bdf8;
    background: linear-gradient(90deg, rgba(16, 52, 82, 0.92), rgba(11, 26, 44, 0.95));
    box-shadow: inset 2px 0 0 #38bdf8;
  }

  .inv-card-body {
    flex: 1;
    min-width: 0;
    display: flex;
    flex-direction: column;
    gap: 0.18rem;
  }

  .inv-card-top {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.4rem;
    font-size: 0.84rem;
  }

  .inv-qty-pill {
    font-family: var(--font-mono);
    font-size: 0.74rem;
    font-weight: 700;
    color: #e0f2fe;
    padding: 0.04rem 0.36rem;
    border-radius: 4px;
    background: rgba(20, 56, 86, 0.85);
    border: 1px solid rgba(56, 189, 248, 0.45);
  }

  .inv-card-sub {
    display: flex;
    flex-wrap: wrap;
    justify-content: space-between;
    gap: 0.35rem;
    font-size: 0.72rem;
    color: var(--fg-muted);
    font-family: var(--font-mono);
  }

  .inv-paid-tag {
    color: #bae6fd;
  }

  .inv-paid-tag.mined {
    color: #fde68a;
  }

  .inv-card-offer {
    font-family: var(--font-mono);
    font-size: 0.7rem;
    color: #94a3b8;
  }

  .inv-detail-pane {
    display: flex;
    flex-direction: column;
    gap: 0.65rem;
    padding: 0.7rem 0.8rem;
    border: 1px solid rgba(56, 189, 248, 0.36);
    border-radius: 6px;
    background: rgba(8, 17, 29, 0.9);
  }

  .inv-detail-head {
    display: flex;
    align-items: flex-start;
    gap: 0.65rem;
  }

  .inv-detail-head h3 {
    margin: 0 0 0.15rem 0;
    font-size: 1rem;
  }

  .inv-note {
    margin: 0.3rem 0 0 0;
    font-size: 0.78rem;
    color: #cbd5e1;
  }

  .inv-metrics-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(13.5rem, 1fr));
    gap: 0.55rem;
  }

  .inv-metric-card {
    display: flex;
    flex-direction: column;
    gap: 0.16rem;
    padding: 0.5rem 0.62rem;
    border-radius: 6px;
    border: 1px solid rgba(71, 120, 165, 0.38);
    background: rgba(13, 25, 40, 0.92);
    font-size: 0.78rem;
  }

  .inv-metric-k {
    font-family: var(--font-mono);
    font-size: 0.68rem;
    text-transform: uppercase;
    letter-spacing: 0.04em;
    color: #7dd3fc;
  }

  .inv-share-line {
    font-family: var(--font-mono);
    font-size: 0.7rem;
    color: #93c5fd;
  }

  .basis-pill {
    display: inline-block;
    padding: 0.02rem 0.34rem;
    border-radius: 3px;
    border: 1px solid rgba(125, 211, 252, 0.45);
    color: #e0f2fe;
    font-family: var(--font-mono);
    font-size: 0.68rem;
  }

  .inv-pnl-summary {
    font-family: var(--font-mono);
    font-size: 0.73rem;
    font-weight: 700;
    margin-top: 0.1rem;
  }

  .pnl-pos {
    color: #6ee7b7;
  }

  .pnl-neg {
    color: #fca5a5;
  }

  .inv-offers-block {
    display: flex;
    flex-direction: column;
    gap: 0.4rem;
  }

  .inv-offers-head {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.4rem;
  }

  .inv-offers-head h4 {
    margin: 0;
    font-size: 0.8rem;
    text-transform: uppercase;
    letter-spacing: 0.04em;
    color: #fde68a;
  }

  .inv-offers-table {
    width: 100%;
    border-collapse: collapse;
    font-size: 0.76rem;
  }

  .inv-offers-table th,
  .inv-offers-table td {
    text-align: left;
    padding: 0.3rem 0.4rem;
    border-bottom: 1px solid rgba(148, 163, 184, 0.16);
    vertical-align: middle;
  }

  .inv-offers-table th {
    font-family: var(--font-mono);
    font-size: 0.67rem;
    text-transform: uppercase;
    color: var(--fg-muted);
  }

  .inv-offers-table tr.here-row {
    background: rgba(16, 56, 86, 0.34);
  }

  .small-pnl {
    font-family: var(--font-mono);
    font-size: 0.67rem;
  }

  .buybtn.sm, .sellbtn.sm {
    font-size: 0.72rem;
    padding: 0.18rem 0.48rem;
  }

  .card-section {
    display: flex;
    flex-direction: column;
    gap: 0.4rem;
    padding: 0.55rem 0.65rem;
    border-radius: 6px;
    border: 1px solid rgba(56, 189, 248, 0.34);
    background: rgba(9, 19, 32, 0.88);
  }

  .card-section-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.4rem;
    flex-wrap: wrap;
  }

  .card-section-head h3 {
    margin: 0;
    font-size: 0.8rem;
    text-transform: uppercase;
    letter-spacing: 0.04em;
    color: #93c5fd;
  }

  .action-cards {
    display: flex;
    flex-direction: column;
    gap: 0.36rem;
    max-height: 15rem;
    overflow-y: auto;
  }

  .action-card {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.6rem;
    flex-wrap: wrap;
    padding: 0.42rem 0.58rem;
    border-radius: 5px;
    border: 1px solid rgba(71, 120, 165, 0.45);
    background: rgba(13, 26, 42, 0.92);
  }

  .action-card.ready-card {
    border-color: rgba(52, 211, 153, 0.65);
    background: rgba(12, 48, 36, 0.75);
  }

  .action-card.warn-card {
    border-color: rgba(248, 113, 113, 0.72);
    background: rgba(74, 20, 24, 0.65);
  }

  .action-card.synergy {
    border-color: rgba(52, 211, 153, 0.65);
    background: rgba(10, 44, 34, 0.84);
  }

  .action-card.over-hold {
    border-color: rgba(251, 191, 36, 0.68);
    background: rgba(68, 42, 14, 0.78);
  }

  .jobs-synergy-bar {
    padding: 0.34rem 0.6rem;
    margin-bottom: 0.42rem;
    border-radius: 5px;
    border: 1px solid rgba(52, 211, 153, 0.58);
    background: rgba(6, 78, 59, 0.42);
    color: #a7f3d0;
    font-family: var(--font-mono);
    font-size: 0.74rem;
    font-weight: 700;
  }

  .job-pill {
    font-family: var(--font-mono);
    font-size: 0.66rem;
    font-weight: 700;
    padding: 0.08rem 0.36rem;
    border-radius: 4px;
  }

  .job-pill.synergy,
  .job-pill.fit {
    color: #6ee7b7;
    background: rgba(6, 78, 59, 0.5);
    border: 1px solid rgba(52, 211, 153, 0.52);
  }

  .job-pill.yield {
    color: #bae6fd;
    background: rgba(12, 74, 110, 0.5);
    border: 1px solid rgba(56, 189, 248, 0.5);
  }

  .job-pill.warn {
    color: #fde68a;
    background: rgba(120, 53, 15, 0.52);
    border: 1px solid rgba(251, 191, 36, 0.55);
  }

  .ac-main {
    display: flex;
    flex-direction: column;
    gap: 0.16rem;
    min-width: 0;
    flex: 1;
    font-size: 0.79rem;
  }

  .ac-top {
    display: flex;
    align-items: center;
    gap: 0.4rem;
    flex-wrap: wrap;
  }

  .ac-btns {
    display: flex;
    align-items: center;
    gap: 0.3rem;
    flex: none;
  }

  .kind-pill {
    display: inline-block;
    padding: 0.04rem 0.38rem;
    border-radius: 3px;
    border: 1px solid rgba(56, 189, 248, 0.55);
    background: rgba(14, 46, 74, 0.85);
    color: #bae6fd;
    font-family: var(--font-mono);
    font-size: 0.66rem;
    font-weight: 800;
    letter-spacing: 0.04em;
  }

  .kind-pill.ready {
    border-color: #34d399;
    background: rgba(12, 74, 52, 0.85);
    color: #a7f3d0;
  }

  .kind-pill.danger {
    border-color: #f87171;
    background: rgba(127, 29, 29, 0.82);
    color: #fecaca;
  }

  .pill-ok {
    padding: 0.08rem 0.48rem;
    border-radius: 999px;
    border: 1px solid rgba(52, 211, 153, 0.65);
    background: rgba(12, 64, 46, 0.8);
    color: #a7f3d0;
    font-family: var(--font-mono);
    font-size: 0.7rem;
    font-weight: 700;
  }

  .pill-info {
    padding: 0.06rem 0.45rem;
    border-radius: 4px;
    border: 1px solid rgba(56, 189, 248, 0.45);
    background: rgba(12, 42, 66, 0.72);
    color: #bae6fd;
    font-family: var(--font-mono);
    font-size: 0.7rem;
  }

  .ord-bar {
    height: 6px;
    width: 100%;
    max-width: 16rem;
    background: rgba(15, 23, 42, 0.9);
    border-radius: 999px;
    overflow: hidden;
    margin-top: 0.14rem;
  }

  .ord-fill {
    height: 100%;
    background: linear-gradient(90deg, #38bdf8, #34d399);
  }

  .manual-fallback {
    font-size: 0.74rem;
    padding: 0.25rem 0.45rem;
    border-radius: 5px;
    border: 1px dashed rgba(71, 120, 165, 0.35);
    background: rgba(7, 14, 24, 0.6);
  }

  .manual-fallback summary {
    cursor: pointer;
    user-select: none;
  }

  .manual-fallback[open] summary {
    margin-bottom: 0.35rem;
  }

  .chart-card {
    display: flex;
    flex-direction: column;
    gap: 0.35rem;
    padding: 0.55rem 0.7rem;
    border-radius: 6px;
    border: 1px solid rgba(56, 189, 248, 0.38);
    background: rgba(7, 16, 28, 0.94);
  }

  .chart-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
    flex-wrap: wrap;
    font-size: 0.8rem;
  }

  .chart-title-group {
    display: flex;
    align-items: center;
    gap: 0.45rem;
    flex-wrap: wrap;
  }

  .hist-signal {
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 700;
    padding: 0.12rem 0.42rem;
    border-radius: 999px;
    border: 1px solid rgba(125, 211, 252, 0.45);
    color: #bae6fd;
    background: rgba(14, 116, 144, 0.25);
  }

  .hist-signal.buy {
    border-color: rgba(52, 211, 153, 0.65);
    color: #6ee7b7;
    background: rgba(6, 78, 59, 0.48);
  }

  .hist-signal.sell {
    border-color: rgba(251, 191, 36, 0.65);
    color: #fde68a;
    background: rgba(120, 53, 15, 0.48);
  }

  .history-live-strip {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.6rem;
    flex-wrap: wrap;
    padding: 0.45rem 0.65rem;
    border-radius: 6px;
    border: 1px solid rgba(56, 189, 248, 0.42);
    border-left: 3px solid #38bdf8;
    background: rgba(8, 22, 36, 0.94);
    font-size: 0.78rem;
  }

  .hls-meta {
    display: flex;
    align-items: center;
    gap: 0.5rem;
    flex-wrap: wrap;
    color: #e2e8f0;
  }

  .hls-tag {
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 700;
    letter-spacing: 0.04em;
    text-transform: uppercase;
    padding: 0.1rem 0.36rem;
    border-radius: 4px;
    background: rgba(56, 189, 248, 0.18);
    color: #7dd3fc;
  }

  .hls-item.hold {
    color: #fde68a;
  }

  .hls-delta {
    font-family: var(--font-mono);
    font-size: 0.72rem;
    font-weight: 700;
    color: #bae6fd;
  }

  .hls-delta.good {
    color: #6ee7b7;
  }

  .hls-delta.warn {
    color: #fca5a5;
  }

  .hls-actions {
    display: flex;
    align-items: center;
    gap: 0.4rem;
    flex-wrap: wrap;
  }

  .listing-audit-pill {
    font-family: var(--font-mono);
    font-size: 0.66rem;
    font-weight: 700;
    padding: 0.08rem 0.36rem;
    border-radius: 999px;
    border: 1px solid rgba(148, 163, 184, 0.45);
    color: #cbd5e1;
    background: rgba(30, 41, 59, 0.6);
  }

  .listing-audit-pill.top {
    border-color: rgba(52, 211, 153, 0.65);
    color: #6ee7b7;
    background: rgba(6, 78, 59, 0.5);
  }

  .listing-audit-pill.tied {
    border-color: rgba(56, 189, 248, 0.55);
    color: #bae6fd;
    background: rgba(12, 74, 110, 0.48);
  }

  .listing-audit-pill.stale {
    border-color: rgba(251, 146, 60, 0.72);
    color: #fed7aa;
    background: rgba(124, 45, 18, 0.58);
  }

  .depth-ladder-card {
    display: flex;
    flex-direction: column;
    gap: 0.4rem;
    padding: 0.5rem 0.65rem;
    border-radius: 6px;
    border: 1px solid rgba(52, 211, 153, 0.42);
    border-left: 3px solid #34d399;
    background: rgba(6, 18, 30, 0.94);
    font-size: 0.76rem;
  }

  .depth-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
    flex-wrap: wrap;
  }

  .depth-tape {
    display: flex;
    align-items: center;
    gap: 0.5rem;
    flex-wrap: wrap;
    color: #cbd5e1;
  }

  .depth-vwap {
    font-family: var(--font-mono);
    font-size: 0.7rem;
    font-weight: 700;
    padding: 0.08rem 0.36rem;
    border-radius: 4px;
    background: rgba(16, 185, 129, 0.18);
    color: #6ee7b7;
  }

  .depth-levels {
    display: flex;
    flex-direction: column;
    gap: 0.22rem;
  }

  .depth-row {
    display: grid;
    grid-template-columns: 5.5rem 1fr 3.6rem 4.6rem;
    align-items: center;
    gap: 0.45rem;
    font-family: var(--font-mono);
    font-size: 0.72rem;
  }

  .depth-price {
    color: #7dd3fc;
    font-weight: 700;
  }

  .depth-bar-track {
    height: 8px;
    border-radius: 4px;
    background: rgba(30, 41, 59, 0.88);
    overflow: hidden;
  }

  .depth-bar-fill {
    height: 100%;
    border-radius: 4px;
    background: linear-gradient(90deg, rgba(16, 185, 129, 0.82), rgba(56, 189, 248, 0.88));
  }

  .depth-qty {
    text-align: right;
    color: #e2e8f0;
    font-weight: 700;
  }

  .depth-cum {
    text-align: right;
    font-size: 0.68rem;
  }

  .depth-empty {
    margin: 0;
  }

  .works-margin-row {
    display: flex;
    align-items: center;
    gap: 0.35rem;
    flex-wrap: wrap;
    margin-top: 0.15rem;
    font-size: 0.72rem;
  }

  .works-pill {
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 700;
    padding: 0.08rem 0.35rem;
    border-radius: 4px;
  }

  .works-pill.ready {
    color: #6ee7b7;
    background: rgba(6, 78, 59, 0.48);
    border: 1px solid rgba(52, 211, 153, 0.5);
  }

  .works-pill.partial {
    color: #fde68a;
    background: rgba(120, 53, 15, 0.42);
    border: 1px solid rgba(251, 191, 36, 0.45);
  }

  .works-pill.neg {
    color: #fca5a5;
    background: rgba(127, 29, 29, 0.42);
    border: 1px solid rgba(248, 113, 113, 0.45);
  }

  .works-pill.batch {
    color: #bae6fd;
    background: rgba(14, 74, 110, 0.56);
    border: 1px solid rgba(56, 189, 248, 0.55);
  }

  .buybtn.batch-max {
    background: rgba(14, 116, 144, 0.86);
    border-color: rgba(56, 189, 248, 0.72);
    color: #f0f9ff;
  }

  .industry-head-right {
    display: flex;
    align-items: center;
    gap: 0.45rem;
    flex-wrap: wrap;
  }

  .industry-quote-card,
  .industry-callout,
  .refining-chains-card {
    margin-bottom: 0.55rem;
  }

  .bom-chips,
  .shortfall-chip-row,
  .chip-bar {
    display: flex;
    flex-wrap: wrap;
    gap: 0.35rem;
    margin-top: 0.3rem;
  }

  .shortfall-buy-btn {
    font-family: var(--font-mono);
    font-size: 0.7rem;
  }

  .chain-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
    gap: 0.5rem;
    margin-top: 0.35rem;
  }

  .chain-card {
    padding: 0.5rem 0.6rem;
    border-radius: 6px;
    border: 1px solid rgba(100, 148, 180, 0.25);
    background: rgba(8, 22, 36, 0.65);
    display: flex;
    flex-direction: column;
    gap: 0.3rem;
  }

  .chain-card.chain-ready {
    border-color: rgba(52, 211, 153, 0.52);
    background: rgba(6, 48, 38, 0.35);
  }

  .chain-head,
  .chain-foot {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.4rem;
    flex-wrap: wrap;
  }

  .chain-stages {
    display: flex;
    flex-wrap: wrap;
    gap: 0.3rem;
    font-size: 0.74rem;
  }

  .neg-txt {
    color: #fca5a5;
  }

  .chain-btns,
  .ind-ctrl-group {
    display: flex;
    align-items: center;
    gap: 0.35rem;
    flex-wrap: wrap;
  }

  .industry-controls-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.75rem;
    flex-wrap: wrap;
    padding: 0.45rem 0.6rem;
    margin-bottom: 0.55rem;
    border-radius: 6px;
    border: 1px solid rgba(100, 148, 180, 0.24);
    background: rgba(8, 20, 34, 0.55);
  }

  .qty-mini {
    width: 3.4rem;
  }

  .org-mini {
    width: 9.5rem;
  }

  .col-filter-head {
    display: flex;
    flex-direction: column;
    gap: 0.3rem;
    margin-bottom: 0.45rem;
  }

  .active-chip {
    border-color: rgba(56, 189, 248, 0.8) !important;
    background: rgba(14, 74, 110, 0.65) !important;
    color: #f0f9ff !important;
  }

  .bay-target-mini {
    width: 7.5rem;
  }

  .slot-mini {
    width: 7.5rem;
  }

  .part-mini {
    width: 11rem;
  }

  .bay-sec-btn {
    text-align: left;
    cursor: pointer;
    color: inherit;
    width: 100%;
  }

  .bay-sec-btn.bay-sec-selected {
    border-color: rgba(56, 189, 248, 0.85);
    box-shadow: 0 0 0 1px rgba(56, 189, 248, 0.45);
  }

  .bay-alert {
    font-size: 0.78rem;
    padding: 0.25rem 0.45rem;
    margin-bottom: 0.35rem;
    border-radius: 4px;
    background: rgba(15, 23, 42, 0.55);
  }

  .ready-txt {
    color: #6ee7b7;
  }

  .bay-jobs-box {
    margin: 0.45rem 0;
    padding: 0.45rem 0.55rem;
    border-radius: 6px;
    border: 1px solid rgba(100, 148, 180, 0.25);
    background: rgba(8, 22, 36, 0.55);
  }

  .bay-jobs-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
    margin-bottom: 0.3rem;
  }

  .bay-jobs-list {
    display: flex;
    flex-direction: column;
    gap: 0.28rem;
  }

  .bay-job-row {
    display: flex;
    align-items: center;
    gap: 0.45rem;
    flex-wrap: wrap;
    font-size: 0.78rem;
    padding: 0.2rem 0.35rem;
    border-radius: 4px;
    cursor: pointer;
  }

  .bay-job-row.selected {
    background: rgba(14, 74, 110, 0.45);
  }

  .bay-job-desc {
    font-family: var(--font-mono);
  }

  .bay-elsewhere-box,
  .bay-telemetry-strip,
  .bay-drydock-bar,
  .drydock-checks {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 0.4rem;
    margin-top: 0.38rem;
    font-size: 0.76rem;
  }

  .coop-drydock-card {
    margin-bottom: 0.55rem;
  }

  .deliver-hold-btn {
    background: rgba(16, 128, 84, 0.88);
    border-color: rgba(52, 211, 153, 0.75);
    color: #ecfdf5;
  }

  .chart-legend {
    display: flex;
    gap: 0.65rem;
    font-family: var(--font-mono);
    font-size: 0.72rem;
  }

  .chart-legend .leg.ask { color: #66d8ff; }
  .chart-legend .leg.bid { color: #ffd077; }

  .price-svg {
    width: 100%;
    height: 7.2rem;
    display: block;
    background: rgba(4, 10, 18, 0.85);
    border-radius: 4px;
    border: 1px solid rgba(56, 189, 248, 0.2);
  }

  .price-svg .grid-line {
    stroke: rgba(148, 163, 184, 0.16);
    stroke-width: 1;
    stroke-dasharray: 3 3;
  }

  .price-svg .series-line {
    fill: none;
    stroke-width: 2;
    stroke-linejoin: round;
    stroke-linecap: round;
  }

  .price-svg .series-line.ask { stroke: #38bdf8; }
  .price-svg .series-line.bid { stroke: #fbbf24; }
  .price-svg .series-dot.ask { fill: #7dd3fc; }
  .price-svg .series-dot.bid { fill: #fde047; }

  .chart-axis {
    display: flex;
    justify-content: space-between;
    font-family: var(--font-mono);
    font-size: 0.69rem;
    color: var(--fg-muted);
  }

  /* Wave C (P2): Visual Hold Bay Crate Bar & 1-Click Docked Turnaround Strip */
  .hold-crate-strip {
    display: flex;
    flex-direction: column;
    gap: 0.3rem;
    padding: 0.45rem 0.65rem;
    border-radius: 6px;
    border: 1px solid rgba(56, 189, 248, 0.28);
    background: rgba(8, 17, 29, 0.92);
  }

  .hold-crate-head {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: 0.5rem;
    flex-wrap: wrap;
    font-size: 0.78rem;
  }

  .hold-crate-track {
    display: flex;
    align-items: stretch;
    gap: 2px;
    min-height: 1.7rem;
    padding: 2px;
    border-radius: 5px;
    border: 1px solid rgba(71, 85, 105, 0.55);
    background: repeating-linear-gradient(
      -45deg,
      rgba(15, 23, 42, 0.9),
      rgba(15, 23, 42, 0.9) 6px,
      rgba(30, 41, 59, 0.45) 6px,
      rgba(30, 41, 59, 0.45) 12px
    );
    overflow: hidden;
  }

  .hold-crate-empty {
    margin: auto;
    font-size: 0.74rem;
    color: var(--fg-muted);
    font-style: italic;
  }

  .hold-crate-seg {
    display: flex;
    align-items: center;
    justify-content: center;
    min-width: 2.2rem;
    padding: 0 0.35rem;
    border: 1px solid rgba(255, 255, 255, 0.18);
    border-radius: 3px;
    background: rgba(14, 116, 144, 0.8);
    color: #f8fafc;
    font: inherit;
    font-size: 0.72rem;
    font-weight: 700;
    cursor: pointer;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .hold-crate-seg[data-tone="ore"] { background: rgba(180, 83, 9, 0.85); }
  .hold-crate-seg[data-tone="fuel"] { background: rgba(194, 65, 12, 0.85); }
  .hold-crate-seg[data-tone="food"] { background: rgba(109, 40, 217, 0.82); }
  .hold-crate-seg[data-tone="metal"] { background: rgba(2, 132, 199, 0.85); }
  .hold-crate-seg[data-tone="part"] { background: rgba(15, 118, 110, 0.85); }

  .hold-crate-seg.selected {
    outline: 2px solid #fde047;
    outline-offset: -1px;
    filter: brightness(1.18);
  }

  .crate-lbl {
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .turnaround-strip {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: 0.55rem;
    flex-wrap: wrap;
    padding: 0.45rem 0.65rem;
    border-radius: 6px;
    border: 1px solid rgba(251, 191, 36, 0.3);
    background: rgba(10, 20, 34, 0.94);
  }

  .turnaround-left,
  .turnaround-systems {
    display: flex;
    align-items: center;
    gap: 0.4rem;
    flex-wrap: wrap;
  }

  .turn-label {
    font-size: 0.76rem;
    font-weight: 700;
    color: #fcd34d;
  }

  .turn-ready-pill {
    font-family: var(--font-mono);
    font-size: 0.75rem;
    font-weight: 700;
    color: #6ee7b7;
    background: rgba(16, 74, 52, 0.55);
    border: 1px solid rgba(52, 211, 153, 0.6);
    border-radius: 4px;
    padding: 0.18rem 0.5rem;
  }

  .turn-btn {
    border-radius: 4px;
    padding: 0.22rem 0.55rem;
    font: inherit;
    font-size: 0.75rem;
    font-weight: 700;
    cursor: pointer;
    border: 1px solid rgba(148, 163, 184, 0.4);
    color: #f8fafc;
  }

  .turn-btn.fuel {
    background: rgba(180, 83, 9, 0.78);
    border-color: rgba(251, 146, 60, 0.7);
  }

  .turn-btn.stores {
    background: rgba(109, 40, 217, 0.72);
    border-color: rgba(196, 181, 253, 0.65);
  }

  .turn-btn.all {
    background: rgba(16, 128, 84, 0.85);
    border-color: rgba(52, 211, 153, 0.75);
  }

  .turn-btn.ghost-turn {
    background: rgba(30, 41, 59, 0.82);
    color: #fde68a;
    border-color: rgba(251, 191, 36, 0.45);
  }

  .sys-jump-btn {
    border-radius: 4px;
    padding: 0.22rem 0.5rem;
    font: inherit;
    font-size: 0.74rem;
    font-weight: 600;
    cursor: pointer;
    background: rgba(22, 46, 70, 0.9);
    border: 1px solid rgba(56, 189, 248, 0.42);
    color: #bae6fd;
  }

  .sys-jump-btn:hover {
    background: rgba(30, 68, 102, 0.95);
  }

  /* Wave E: Bulletin Arbitrage Trade Runs & Interactive Sailing Plan Itinerary */
  .arb-banner {
    flex-direction: column;
    align-items: stretch;
    gap: 0.45rem;
  }

  .arb-primary-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
    flex-wrap: wrap;
  }

  .arb-alt-list {
    display: flex;
    flex-direction: column;
    gap: 0.28rem;
    padding-top: 0.35rem;
    border-top: 1px solid rgba(56, 189, 248, 0.24);
  }

  .arb-alt-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
    flex-wrap: wrap;
    font-size: 0.78rem;
  }

  .arb-alt-meta {
    display: flex;
    align-items: center;
    gap: 0.45rem;
    flex-wrap: wrap;
  }

  .sailing-itinerary {
    display: flex;
    flex-direction: column;
    gap: 0.45rem;
    margin-top: 0.65rem;
    padding: 0.6rem 0.75rem;
    border-radius: 6px;
    border: 1px solid rgba(56, 189, 248, 0.32);
    background: rgba(7, 16, 28, 0.92);
  }

  .sailing-itinerary-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
    flex-wrap: wrap;
  }

  .sailing-itinerary-title {
    display: flex;
    align-items: center;
    gap: 0.45rem;
    flex-wrap: wrap;
    font-size: 0.84rem;
  }

  .plan-state-pill {
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 700;
    text-transform: uppercase;
    padding: 0.1rem 0.42rem;
    border-radius: 999px;
    border: 1px solid rgba(52, 211, 153, 0.65);
    background: rgba(16, 84, 58, 0.55);
    color: #6ee7b7;
  }

  .plan-state-pill.paused {
    border-color: rgba(251, 191, 36, 0.65);
    background: rgba(120, 74, 14, 0.55);
    color: #fde68a;
  }

  .plan-state-pill.held {
    border-color: rgba(248, 113, 113, 0.7);
    background: rgba(127, 29, 29, 0.55);
    color: #fecaca;
  }

  .sailing-itinerary-notice {
    display: flex;
    gap: 0.75rem;
    flex-wrap: wrap;
    font-size: 0.76rem;
    color: #cbd5e1;
  }

  .sailing-itinerary-notice .warn-txt {
    color: #fca5a5;
  }

  .sailing-pnl-bar {
    padding: 0.34rem 0.56rem;
    border-radius: 5px;
    border: 1px solid rgba(52, 211, 153, 0.52);
    background: rgba(6, 78, 59, 0.45);
    color: #a7f3d0;
    font-family: var(--font-mono);
    font-size: 0.74rem;
    font-weight: 700;
  }

  .sailing-pnl-bar.neg {
    border-color: rgba(248, 113, 113, 0.6);
    background: rgba(127, 29, 29, 0.48);
    color: #fecaca;
  }

  .sailing-order-list {
    display: flex;
    flex-direction: column;
    gap: 0.32rem;
  }

  .sailing-order-card {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
    flex-wrap: wrap;
    padding: 0.38rem 0.55rem;
    border-radius: 5px;
    border: 1px solid rgba(71, 85, 105, 0.55);
    background: rgba(11, 22, 36, 0.9);
    font-size: 0.8rem;
  }

  .sailing-order-card.next {
    border-color: rgba(52, 211, 153, 0.65);
    background: rgba(11, 34, 34, 0.92);
  }

  .sailing-order-card.held {
    border-color: rgba(248, 113, 113, 0.65);
  }

  .sailing-order-card.terminal {
    opacity: 0.62;
  }

  .sailing-order-meta {
    display: flex;
    align-items: center;
    gap: 0.45rem;
    flex-wrap: wrap;
  }

  .order-seq {
    font-family: var(--font-mono);
    font-weight: 700;
    color: #7dd3fc;
  }

  .order-status-pill {
    font-family: var(--font-mono);
    font-size: 0.67rem;
    text-transform: uppercase;
    padding: 0.08rem 0.38rem;
    border-radius: 4px;
    background: rgba(30, 58, 86, 0.75);
    color: #bae6fd;
  }

  .order-status-pill[data-status="next"],
  .order-status-pill[data-status="at the counter"] {
    background: rgba(16, 84, 58, 0.75);
    color: #6ee7b7;
  }

  .order-status-pill[data-status="held"] {
    background: rgba(127, 29, 29, 0.75);
    color: #fecaca;
  }

  .sailing-empty-hint {
    margin: 0;
    font-size: 0.78rem;
  }

  /* Wave F: Visual Co-op Buyout Progress Meter & Active Crew/Passenger Roster */
  .coop-buyout-card {
    display: flex;
    flex-direction: column;
    gap: 0.45rem;
    padding: 0.65rem 0.8rem;
    border-radius: 6px;
    border: 1px solid rgba(56, 189, 248, 0.36);
    background: rgba(8, 19, 33, 0.94);
  }

  .buyout-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
    flex-wrap: wrap;
    font-size: 0.85rem;
  }

  .buyout-title {
    display: flex;
    align-items: center;
    gap: 0.45rem;
    flex-wrap: wrap;
  }

  .buyout-pct {
    font-family: var(--font-mono);
    font-size: 0.78rem;
    font-weight: 700;
    color: #6ee7b7;
  }

  .buyout-bar-track {
    height: 0.65rem;
    border-radius: 999px;
    overflow: hidden;
    background: rgba(15, 23, 42, 0.95);
    border: 1px solid rgba(71, 85, 105, 0.6);
  }

  .buyout-bar-fill {
    height: 100%;
    background: linear-gradient(90deg, #0284c7, #38bdf8);
    transition: width 180ms ease-out;
  }

  .buyout-bar-fill.ready {
    background: linear-gradient(90deg, #059669, #34d399);
  }

  .buyout-stats {
    display: flex;
    flex-direction: column;
    gap: 0.18rem;
    font-size: 0.78rem;
  }

  .coop-forecast-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 0.45rem;
    padding: 0.34rem 0.56rem;
    border-radius: 5px;
    border: 1px solid rgba(56, 189, 248, 0.45);
    background: rgba(10, 28, 44, 0.85);
    color: #bae6fd;
    font-size: 0.74rem;
    font-weight: 600;
  }

  .coop-forecast-bar.closes {
    border-color: rgba(52, 211, 153, 0.65);
    background: rgba(6, 78, 59, 0.55);
    color: #a7f3d0;
  }

  .roster-section {
    border-color: rgba(52, 211, 153, 0.34);
  }

  .action-card.roster-crew {
    border-color: rgba(56, 189, 248, 0.45);
  }

  .action-card.roster-passenger.aboard {
    border-color: rgba(52, 211, 153, 0.6);
    background: rgba(10, 34, 30, 0.92);
  }

  /* Wave G: Active Contracts Portfolio & Player Market Desk */
  .personal-desk {
    display: flex;
    flex-direction: column;
    gap: 0.45rem;
    padding: 0.55rem 0.7rem;
    border-radius: 6px;
    border: 1px solid rgba(56, 189, 248, 0.34);
    background: rgba(7, 17, 29, 0.94);
  }

  .post-listing-row {
    display: flex;
    align-items: center;
    gap: 0.45rem;
    flex-wrap: wrap;
    padding: 0.38rem 0.5rem;
    border-radius: 5px;
    background: rgba(12, 26, 42, 0.9);
    border: 1px solid rgba(71, 85, 105, 0.5);
  }

  .post-pricing-assistant {
    display: flex;
    flex-direction: column;
    gap: 0.32rem;
    padding: 0.38rem 0.55rem;
    border-radius: 5px;
    border: 1px solid rgba(56, 189, 248, 0.36);
    background: rgba(8, 22, 36, 0.92);
    font-size: 0.74rem;
  }

  .ppa-row {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.38rem;
  }

  .ppa-pill {
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 700;
    padding: 0.08rem 0.36rem;
    border-radius: 4px;
    border: 1px solid rgba(125, 211, 252, 0.45);
    color: #bae6fd;
    background: rgba(14, 74, 110, 0.42);
  }

  .ppa-pill.competitive,
  .ppa-pill.instant {
    border-color: rgba(52, 211, 153, 0.55);
    color: #6ee7b7;
    background: rgba(6, 78, 59, 0.48);
  }

  .ppa-pill.high {
    border-color: rgba(251, 191, 36, 0.55);
    color: #fde68a;
    background: rgba(120, 53, 15, 0.48);
  }

  .post-num-field {
    display: inline-flex;
    align-items: center;
    gap: 0.3rem;
    font-size: 0.76rem;
  }

  .mini-input.num {
    width: 4.8rem;
  }

  .contracts-section {
    border-color: rgba(251, 191, 36, 0.34);
  }

  .action-card.contract-active {
    border-color: rgba(52, 211, 153, 0.58);
    background: rgba(9, 30, 31, 0.92);
  }

  /* Wave H: Port Storage Locker & Dual-Pane Hold <-> Locker Transfer */
  .sys-jump-btn.active-sys {
    background: rgba(16, 94, 74, 0.92);
    border-color: rgba(52, 211, 153, 0.75);
    color: #ecfdf5;
  }

  .locker-transfer-deck {
    display: flex;
    flex-direction: column;
    gap: 0.55rem;
    padding: 0.65rem 0.8rem;
    border-radius: 6px;
    border: 1px solid rgba(52, 211, 153, 0.36);
    background: rgba(7, 17, 29, 0.94);
  }

  .locker-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
    flex-wrap: wrap;
  }

  .locker-head-meta {
    display: flex;
    flex-direction: column;
    gap: 0.15rem;
    font-size: 0.8rem;
  }

  .locker-charter-note {
    padding: 0.42rem 0.6rem;
    border-radius: 5px;
    border: 1px solid rgba(251, 191, 36, 0.48);
    background: rgba(92, 56, 12, 0.42);
    color: #fde68a;
    font-size: 0.77rem;
  }

  .locker-filter-input {
    width: 10.5rem;
    padding: 0.22rem 0.48rem;
    border-radius: 4px;
    border: 1px solid rgba(56, 189, 248, 0.42);
    background: rgba(8, 18, 32, 0.92);
    color: #e2e8f0;
    font-size: 0.76rem;
  }

  .locker-valuation-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 0.45rem;
    padding: 0.36rem 0.6rem;
    border-radius: 5px;
    border: 1px solid rgba(52, 211, 153, 0.48);
    background: rgba(8, 40, 32, 0.56);
    font-size: 0.76rem;
  }

  .locker-valuation-bar.arrears {
    border-color: rgba(248, 113, 113, 0.65);
    background: rgba(74, 20, 24, 0.58);
  }

  .locker-val-metrics {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.55rem;
  }

  .locker-arrears-pill {
    font-family: var(--font-mono);
    font-size: 0.7rem;
    font-weight: 700;
    padding: 0.1rem 0.42rem;
    border-radius: 4px;
    border: 1px solid rgba(248, 113, 113, 0.68);
    background: rgba(127, 29, 29, 0.65);
    color: #fecaca;
  }

  .locker-dual-panes {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 0.65rem;
  }

  @media (max-width: 720px) {
    .locker-dual-panes {
      grid-template-columns: 1fr;
    }
  }

  .locker-pane {
    display: flex;
    flex-direction: column;
    gap: 0.35rem;
    padding: 0.5rem 0.6rem;
    border-radius: 5px;
    border: 1px solid rgba(71, 85, 105, 0.55);
    background: rgba(9, 20, 34, 0.9);
  }

  .locker-pane h4 {
    margin: 0;
    font-size: 0.82rem;
    color: #7dd3fc;
  }

  .locker-pane-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.4rem;
    margin-bottom: 0.35rem;
  }

  .locker-rent-pill {
    font-family: var(--font-mono);
    font-size: 0.72rem;
    font-weight: 700;
    padding: 0.08rem 0.38rem;
    border-radius: 4px;
    background: rgba(14, 74, 110, 0.56);
    border: 1px solid rgba(56, 189, 248, 0.5);
    color: #bae6fd;
  }

  .locker-bulk-btn.load {
    background: rgba(14, 116, 144, 0.85);
    border-color: rgba(56, 189, 248, 0.72);
  }

  .locker-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.45rem;
    padding: 0.35rem 0.45rem;
    border-radius: 4px;
    border: 1px solid rgba(56, 189, 248, 0.22);
    background: rgba(12, 26, 42, 0.9);
    font-size: 0.79rem;
  }

  .locker-row-meta {
    display: flex;
    flex-direction: column;
    gap: 0.1rem;
  }

  /* Wave I: Visual Standing Order Leg Builder */
  .leg-builder {
    display: flex;
    flex-direction: column;
    gap: 0.4rem;
    margin-top: 0.35rem;
    padding-top: 0.45rem;
    border-top: 1px solid rgba(56, 189, 248, 0.24);
  }

  .leg-builder-top,
  .leg-builder-controls {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.45rem;
    flex-wrap: wrap;
    font-size: 0.78rem;
  }

  /* Wave J: Ship Bay & Ordnance, Governed Core Shop, and Credit/License Badges */
  .bay-cond-pill,
  .lic-pill {
    display: inline-flex;
    align-items: center;
    padding: 0.12rem 0.5rem;
    border-radius: 999px;
    font-size: 0.72rem;
    font-weight: 700;
    text-transform: uppercase;
    letter-spacing: 0.04em;
    background: rgba(51, 65, 85, 0.75);
    color: #cbd5e1;
  }

  .bay-cond-pill.nominal,
  .lic-pill.active {
    background: rgba(20, 83, 45, 0.72);
    color: #86efac;
  }

  .bay-cond-pill.warn,
  .lic-pill.warn {
    background: rgba(120, 53, 15, 0.72);
    color: #fde68a;
  }

  .lic-pill.bad {
    background: rgba(127, 29, 29, 0.72);
    color: #fca5a5;
  }

  .bay-order-strip {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
    flex-wrap: wrap;
    padding: 0.4rem 0.6rem;
    border-radius: 4px;
    border: 1px solid rgba(56, 189, 248, 0.35);
    background: rgba(12, 30, 50, 0.86);
    font-size: 0.8rem;
  }

  .bay-order-strip.ready {
    border-color: rgba(52, 211, 153, 0.5);
    background: rgba(10, 44, 34, 0.86);
  }

  .bay-sections-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(175px, 1fr));
    gap: 0.4rem;
  }

  .bay-sec-card {
    display: flex;
    flex-direction: column;
    gap: 0.25rem;
    padding: 0.38rem 0.5rem;
    border-radius: 4px;
    border: 1px solid rgba(71, 85, 105, 0.55);
    background: rgba(9, 20, 34, 0.88);
    font-size: 0.77rem;
  }

  .bay-sec-head {
    display: flex;
    justify-content: space-between;
    gap: 0.35rem;
  }

  .bay-meter {
    height: 6px;
    border-radius: 999px;
    background: rgba(30, 41, 59, 0.9);
    overflow: hidden;
  }

  .bay-meter-fill {
    height: 100%;
    background: #34d399;
  }

  .bay-meter-fill.mid {
    background: #f59e0b;
  }

  .bay-meter-fill.low {
    background: #ef4444;
  }

  .bay-comp-list {
    display: flex;
    flex-wrap: wrap;
    gap: 0.35rem;
  }

  .bay-comp-chip {
    display: inline-flex;
    align-items: center;
    gap: 0.35rem;
    padding: 0.22rem 0.5rem;
    border-radius: 4px;
    border: 1px solid rgba(56, 189, 248, 0.28);
    background: rgba(12, 24, 38, 0.9);
    font-size: 0.75rem;
  }

  .bay-comp-chip.warn {
    border-color: rgba(245, 158, 11, 0.58);
    background: rgba(66, 36, 10, 0.55);
  }

  .bay-ammo-badge {
    padding: 0.06rem 0.32rem;
    border-radius: 3px;
    background: rgba(30, 64, 175, 0.45);
    color: #bae6fd;
    font-weight: 700;
  }

  .bay-footer-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
    flex-wrap: wrap;
    font-size: 0.78rem;
  }

  .core-tier-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(210px, 1fr));
    gap: 0.45rem;
  }

  .core-tier-card {
    display: flex;
    flex-direction: column;
    justify-content: space-between;
    gap: 0.45rem;
    padding: 0.5rem 0.6rem;
    border-radius: 5px;
    border: 1px solid rgba(129, 140, 248, 0.35);
    background: rgba(15, 22, 42, 0.92);
    font-size: 0.78rem;
  }

  .core-tier-meta {
    display: flex;
    flex-direction: column;
    gap: 0.15rem;
  }

  .standing-strip {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 0.55rem;
  }

  @media (max-width: 680px) {
    .standing-strip {
      grid-template-columns: 1fr;
    }
  }

  .standing-card {
    display: flex;
    flex-direction: column;
    gap: 0.35rem;
    padding: 0.55rem 0.65rem;
    border-radius: 5px;
    border: 1px solid rgba(56, 189, 248, 0.28);
    background: rgba(10, 22, 36, 0.9);
    font-size: 0.8rem;
  }

  .standing-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.4rem;
  }

  .standing-body {
    display: flex;
    flex-direction: column;
    gap: 0.35rem;
  }

  /* Wave K: Visual Sortie Roster & Launch Board + Medical Strip */
  .medical-strip {
    margin-top: 0.1rem;
  }

  .liq-pnl-pill,
  .liq-total-pill,
  .liq-holdback-pill {
    display: inline-flex;
    align-items: center;
    padding: 0.08rem 0.38rem;
    border-radius: 4px;
    font-family: var(--font-mono);
    font-size: 0.7rem;
    font-weight: 700;
    margin-left: 0.25rem;
  }

  .liq-pnl-pill.pos {
    background: rgba(16, 84, 52, 0.72);
    border: 1px solid rgba(52, 211, 153, 0.55);
    color: #a7f3d0;
  }

  .liq-pnl-pill.neg {
    background: rgba(112, 28, 28, 0.75);
    border: 1px solid rgba(248, 113, 113, 0.55);
    color: #fecaca;
  }

  .liq-total-pill {
    background: rgba(14, 58, 86, 0.72);
    border: 1px solid rgba(56, 189, 248, 0.55);
    color: #bae6fd;
  }

  .liq-holdback-pill {
    background: rgba(114, 58, 12, 0.82);
    border: 1px solid rgba(251, 146, 60, 0.72);
    color: #ffedd5;
  }

  .sell-all-lots-btn {
    border-radius: 4px;
    padding: 0.26rem 0.58rem;
    font: inherit;
    font-size: 0.74rem;
    font-weight: 800;
    cursor: pointer;
    border: 1px solid rgba(52, 211, 153, 0.72);
    background: rgba(16, 94, 62, 0.92);
    color: #ecfdf5;
  }

  .sell-all-lots-btn.armed {
    border-color: rgba(251, 146, 60, 0.88);
    background: rgba(154, 42, 24, 0.94);
    color: #fff7ed;
  }

  .sell-all-lots-btn:disabled {
    opacity: 0.48;
    cursor: not-allowed;
  }

  .round-trip-loop-banner {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.45rem;
    padding: 0.48rem 0.65rem;
    margin-bottom: 0.5rem;
    border-radius: 6px;
    border: 1px solid rgba(250, 204, 21, 0.58);
    background: linear-gradient(90deg, rgba(14, 52, 46, 0.92), rgba(74, 52, 12, 0.72));
    color: #f0fdf4;
    font-size: 0.78rem;
  }

  .rtl-copy {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.35rem;
  }

  .rtl-badge {
    padding: 0.08rem 0.38rem;
    border-radius: 4px;
    background: rgba(161, 98, 7, 0.85);
    color: #fef08a;
    font-size: 0.68rem;
    font-weight: 800;
  }

  .rtl-leg {
    font-family: var(--font-mono);
    font-size: 0.72rem;
    color: #bae6fd;
  }

  .rtl-total {
    padding: 0.08rem 0.4rem;
    border-radius: 4px;
    background: rgba(16, 84, 52, 0.82);
    border: 1px solid rgba(52, 211, 153, 0.55);
    color: #a7f3d0;
    font-family: var(--font-mono);
    font-size: 0.72rem;
    font-weight: 800;
  }

  .rtl-queue-btn {
    border-radius: 5px;
    padding: 0.28rem 0.62rem;
    font: inherit;
    font-size: 0.74rem;
    font-weight: 800;
    cursor: pointer;
    border: 1px solid rgba(250, 204, 21, 0.78);
    background: rgba(133, 77, 14, 0.94);
    color: #fef9c3;
  }

  .rtl-queue-btn:disabled {
    opacity: 0.48;
    cursor: not-allowed;
  }

  .sailing-backhaul-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.45rem;
    padding: 0.46rem 0.65rem;
    margin: 0.45rem 0;
    border-radius: 6px;
    border: 1px solid rgba(56, 189, 248, 0.48);
    background: linear-gradient(90deg, rgba(12, 34, 52, 0.92), rgba(14, 52, 46, 0.85));
    color: #e0f2fe;
    font-size: 0.77rem;
  }

  .sbh-copy {
    display: flex;
    flex-direction: column;
    gap: 0.24rem;
  }

  .sbh-bids {
    color: #bae6fd;
  }

  .sbh-leg {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.3rem;
    color: #d1fae5;
  }

  .sbh-badge {
    padding: 0.06rem 0.34rem;
    border-radius: 4px;
    background: rgba(16, 102, 74, 0.85);
    color: #a7f3d0;
    font-size: 0.67rem;
    font-weight: 800;
  }

  .sbh-queue-btn {
    border-radius: 5px;
    padding: 0.28rem 0.62rem;
    font: inherit;
    font-size: 0.74rem;
    font-weight: 800;
    cursor: pointer;
    border: 1px solid rgba(52, 211, 153, 0.72);
    background: rgba(14, 92, 66, 0.92);
    color: #ecfdf5;
  }

  .sbh-queue-btn:disabled {
    opacity: 0.48;
    cursor: not-allowed;
  }

  .inv-refining-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.4rem;
    padding: 0.44rem 0.6rem;
    margin: 0.45rem 0;
    border-radius: 6px;
    border: 1px solid rgba(251, 191, 36, 0.45);
    background: rgba(52, 34, 12, 0.78);
    color: #fef3c7;
    font-size: 0.76rem;
  }

  .irb-copy {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.34rem;
  }

  .irb-tag {
    padding: 0.06rem 0.34rem;
    border-radius: 4px;
    background: rgba(15, 23, 42, 0.72);
    color: #7dd3fc;
    font-size: 0.67rem;
    font-weight: 800;
  }

  .irb-delta {
    font-family: var(--font-mono);
    font-weight: 800;
  }

  .irb-delta.neg {
    color: #fca5a5;
  }

  .haul-readiness-box {
    margin-top: 0.45rem;
    padding: 0.48rem 0.62rem;
    border-radius: 6px;
    border: 1px solid rgba(52, 211, 153, 0.45);
    background: rgba(10, 44, 38, 0.78);
    color: #d1fae5;
    font-size: 0.76rem;
    display: flex;
    flex-direction: column;
    gap: 0.28rem;
  }

  .haul-readiness-box.blocked {
    border-color: rgba(251, 191, 36, 0.52);
    background: rgba(58, 28, 16, 0.82);
    color: #fef3c7;
  }

  .hrb-top {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.42rem;
  }

  .hrb-pill {
    padding: 0.08rem 0.38rem;
    border-radius: 4px;
    font-size: 0.67rem;
    font-weight: 800;
    background: rgba(180, 83, 9, 0.86);
    color: #fef3c7;
  }

  .hrb-pill.ready {
    background: rgba(16, 102, 74, 0.9);
    color: #a7f3d0;
  }

  .hrb-status {
    flex: 1 1 auto;
  }

  .hrb-fix-btn {
    margin-left: auto;
  }

  .hrb-econ {
    display: flex;
    flex-wrap: wrap;
    gap: 0.32rem;
    font-family: var(--font-mono);
    font-size: 0.72rem;
    color: #bae6fd;
  }

  .hrb-econ strong.pos {
    color: #6ee7b7;
  }

  .hrb-econ strong.neg {
    color: #fca5a5;
  }

  .leg-preview-strip {
    margin-top: 0.42rem;
    padding: 0.36rem 0.56rem;
    border-radius: 5px;
    border: 1px solid rgba(52, 211, 153, 0.45);
    background: rgba(10, 44, 38, 0.78);
    color: #d1fae5;
    font-size: 0.74rem;
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.42rem;
  }

  .leg-preview-strip.warn {
    border-color: rgba(251, 191, 36, 0.55);
    background: rgba(58, 28, 16, 0.84);
    color: #fef3c7;
  }

  .lps-pill {
    padding: 0.06rem 0.34rem;
    border-radius: 4px;
    font-size: 0.66rem;
    font-weight: 800;
    background: rgba(16, 102, 74, 0.9);
    color: #a7f3d0;
  }

  .lps-pill.warn {
    background: rgba(180, 83, 9, 0.88);
    color: #fef3c7;
  }

  .lps-text {
    flex: 1 1 auto;
    font-family: var(--font-mono);
    font-size: 0.72rem;
  }

  .lps-clamp-btn {
    margin-left: auto;
    border-color: rgba(251, 191, 36, 0.65);
    color: #fef08a;
  }

  .open-quotes-audit-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.45rem;
    padding: 0.38rem 0.56rem;
    margin-bottom: 0.45rem;
    border-radius: 5px;
    border: 1px solid rgba(52, 211, 153, 0.45);
    background: rgba(10, 44, 38, 0.78);
    color: #d1fae5;
    font-family: var(--font-mono);
    font-size: 0.74rem;
  }

  .open-quotes-audit-bar.short {
    border-color: rgba(251, 191, 36, 0.55);
    background: rgba(58, 28, 16, 0.84);
    color: #fef3c7;
  }

  .quote-afford-pill {
    padding: 0.05rem 0.34rem;
    border-radius: 4px;
    font-size: 0.66rem;
    font-weight: 800;
    background: rgba(16, 102, 74, 0.88);
    color: #a7f3d0;
  }

  .quote-afford-pill.short {
    background: rgba(153, 27, 27, 0.88);
    color: #fecaca;
  }
</style>
