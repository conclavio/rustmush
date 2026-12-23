// @vitest-environment jsdom
//
// Unit & component integration tests for Track 6 (Doc 48 Economy, 24-Week Price
// History Sparklines, Open Jobs & Crew Board, Works, Shipyard, Bay & Lockers).

import { existsSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { describe, expect, it, vi } from "vitest";

import Game from "../../components/Game.svelte";
import { GameApp } from "../game.svelte";
import type { Envelope, OutputEvent } from "../proto";
import type { WebSocketLike } from "../ws";
import {
  auditIndustryOrder,
  buildArbitrageLoopCommands,
  computeDeclaredHaulBondMinor,
  creditsToMinorInt,
  ESCORT_FIELD_SITES,
  evaluateAndRankJobBoardCards,
  evaluateCoopDrydockReadiness,
  foldTreasuryGovernanceLines,
  foldFleetCustodyLines,
  formatAssetAssignCommand,
  formatAssetListCommand,
  formatAssetMaintenanceCommand,
  formatAssetReleaseCommand,
  formatAssetShowCommand,
  formatAssetStolenCommand,
  formatAssetTransferCommand,
  formatAssetUnassignCommand,
  formatAssetWriteoffCommand,
  formatUnitGrantCheckCommand,
  formatUnitGrantIssueCommand,
  formatUnitGrantListCommand,
  formatUnitGrantRevokeCommand,
  formatVaultCloseCommand,
  formatVaultDepositCommand,
  formatVaultListCommand,
  formatVaultShowCommand,
  formatVaultWithdrawCommand,
  parseFleetCustodyLines,
  foldFacilityWorkOrderLines,
  formatFacilityListCommand,
  formatFacilityShowCommand,
  formatFacilityTermsCommand,
  formatWorkOrderCancelCommand,
  formatWorkOrderDeliverCommand,
  formatWorkOrderDraftCommand,
  formatWorkOrderListCommand,
  formatWorkOrderQuoteCommand,
  formatWorkOrderReclaimCommand,
  formatWorkOrderRestampCommand,
  formatWorkOrderShowCommand,
  formatWorkOrderSubmitCommand,
  normalizeWorkOrderId,
  parseFacilityWorkOrderLines,
  foldExtractionDeskLines,
  formatDepositListCommand,
  formatDepositShowCommand,
  formatDepositSurveyCommand,
  formatExtractCycleCommand,
  formatExtractStartCommand,
  formatExtractStopCommand,
  formatIndustryClaimEnforceCommand,
  formatIndustryClaimFileCommand,
  formatIndustryClaimPledgeCommand,
  formatIndustryClaimShowCommand,
  formatIndustryClaimTransferCommand,
  formatLicenseShowCommand,
  normalizeIndustryClaimId,
  normalizeOreDepositId,
  parseExtractionDeskLines,
  foldWreckAndLedgerLines,
  formatInvReservationsCommand,
  formatInvSalvageRecoverCommand,
  formatInvSalvageStatusCommand,
  formatInvShowCommand,
  formatShipMindSealCommand,
  formatShipMindStatusCommand,
  formatShipMindUnsealCommand,
  normalizeInventoryLotId,
  parseWreckAndLedgerLines,
  foldAutonomyAndCaptivesLines,
  formatShipCaptivesCommand,
  formatShipPostureCommand,
  formatShipReleaseCaptiveCommand,
  formatStationFocusCommand,
  formatStationHandoffCommand,
  formatTvBayAccessCommand,
  formatTvBoardCommand,
  formatTvLaunchMindCommand,
  formatTvLeaveCommand,
  formatTvPermissionsCommand,
  formatTvPostureCommand,
  parseAutonomyAndCaptivesLines,
  foldCorridorAtlasAndClockLines,
  formatCorridorDomainCommand,
  formatCorridorRulesCommand,
  formatCorridorShowCommand,
  formatRulesPackListCommand,
  formatRulesPackShowCommand,
  formatVendorCustodySellCommand,
  formatWorldTimeShowCommand,
  parseCorridorAtlasAndClockLines,
  SHIPPED_CORRIDOR_PRESETS,
  foldMindMarketLines,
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
  foldSortiePlanningAndStationLines,
  formatSortieActivateCommand,
  formatSortieActiveCommand,
  formatSortieDeactivateCommand,
  formatSortieDiscardDraftCommand,
  formatSortieHistoryCommand,
  formatSortieInvitationsCommand,
  formatSortieOperationCommand,
  formatSortiePlanInspectCommand,
  formatSortiePlansCommand,
  formatSortiePreflightCommand,
  formatSortieSavePresetCommand,
  formatSortieSlotActionCommand,
  formatSortieWorkpointCommand,
  formatStationCancelCommand,
  formatStationReleaseCommand,
  formatStationShowCommand,
  formatStationsListCommand,
  parseSortiePlanningAndStationLines,
  foldJourneyAndMindWorkshopLines,
  formatJourneyDepartCommand,
  formatJourneyListCommand,
  formatJourneyPlanCommand,
  formatJourneyShowCommand,
  formatMindCancelCommand,
  formatMindCheckCommand,
  formatMindClaimCommand,
  formatMindDoctrineCommand,
  formatMindFileCommand,
  formatMindForgetCommand,
  formatMindInfoCommand,
  formatMindLaunchCommand,
  formatMindListCommand,
  formatMindLocalcopyCommand,
  formatMindNewCommand,
  formatMindProveCommand,
  formatMindProvesCommand,
  formatMindProvingCommand,
  formatMindPruneCommand,
  formatMindRateCommand,
  formatMindRemoveCommand,
  formatMindRenameCommand,
  formatMindReportCommand,
  formatMindSaveCommand,
  formatMindUpdateCommand,
  formatMindWithdrawCommand,
  parseJourneyAndMindWorkshopLines,
  foldRecoveryAndContactsLines,
  formatContactInspectCommand,
  formatContactsListCommand,
  formatOrderReportCommand,
  formatPropEnvelopesCommand,
  formatRecoveryApplyCommand,
  formatRecoveryReturnCommand,
  formatRecoveryStatusCommand,
  parseRecoveryAndContactsLines,
  foldCampaignForcesAndOpsLines,
  formatForceAssignCommand,
  formatForceAttachCommand,
  formatForceCreateCommand,
  formatForceDetachCommand,
  formatFormationListCommand,
  formatFormationShowCommand,
  formatOpActivateCommand,
  formatOpConcedeFailureCommand,
  formatOpDeclareCommand,
  formatOpJoinCommand,
  formatOpListCommand,
  formatOpShowCommand,
  formatOpTermsCommand,
  formatOpWithdrawCommand,
  parseCampaignForcesAndOpsLines,
  analyzeRefiningMargins,
  buildActiveContractPortfolioAdvisor,
  buildBayTriagePlan,
  buildBidVsAskNetProceedsAdvisor,
  buildEmergencyReachPremiumAdvisor,
  buildExportFaucetDemandSinkAdvisor,
  buildFacilityUpkeepOwnershipAdvisor,
  buildHullResaleReadinessAdvisor,
  buildLandingTwrAndThrottleOptimizer,
  buildNpcHaulerCompetitionAdvisor,
  buildOrbitalClusterMiningPlanner,
  buildPassengerBerthEconomicsAdvisor,
  buildCargoDensityCubeOutOptimizer,
  buildArenaMobilityAndObjectiveAtlas,
  buildCabAndCoreSpecMatrixAdvisor,
  buildCoopDormancyAndReleaseGuard,
  buildCoopFleetAndVestaCompetitionAdvisor,
  buildCoreDrillAndMastEnergyPlanner,
  buildCorridorPassengerDirectoryAdvisor,
  buildCorridorQuestRoadmapAdvisor,
  buildDirectFireBallisticsCalculator,
  buildDrayPBayPairingPlanner,
  buildFivePortPriceAtlas,
  buildGovernedCoreDieChainAdvisor,
  buildGroundAmmoKillMatrix,
  buildGroundMunitionsRefitAdvisor,
  buildGroundWeaponMountCraftAdvisor,
  buildHeavyRecoveryFleetAdvisor,
  buildHouseMindProvingPlanner,
  buildHullArmorConsequenceMatrix,
  buildInterplanetaryCorridorMatrixPlanner,
  buildGovernedCoresAndHeavySlipwayAtlas,
  buildGroundFleetMobilityMatrix,
  buildGroundWeaponCycleAndHeatMatrix,
  buildHouseMindEnvelopesCatalog,
  buildArenaWreckCoverSlopeHeatAdvisor,
  buildBerthLockerAndImportDutyAdvisor,
  buildBuyoutAndHullResaleGateAdvisor,
  buildCoopDormancyRecallAdvisor,
  buildCoopDrayRefitGateAdvisor,
  buildCrewWagesAndSynodicReachAdvisor,
  buildDepartureBurnBundleRulesAdvisor,
  buildHullDesignBillRulesAdvisor,
  buildCustomsTransitAndSeizedAuctionAdvisor,
  buildEjectionMedicalAndBlackBoxAdvisor,
  buildEscortContractPresenceAndGraceAdvisor,
  buildFacilitySaleEligibilityAdvisor,
  buildFacilityUpkeepAndMothballAdvisor,
  buildFieldRampWithdrawalAdvisor,
  buildFieldTenderSupportAdvisor,
  buildGeologyLatticeAndClaimRulesAdvisor,
  buildHaulContractBondAndCustodyAdvisor,
  buildHullScrapAndStripRecoveryAdvisor,
  buildMindAuthorRulesAndRetirementAdvisor,
  buildMindKernelFeeScheduleAdvisor,
  buildMindProcurementRankingAdvisor,
  buildOccatorSurveyBoardTermsAdvisor,
  buildOwnStockMillCadenceAdvisor,
  buildPassagePlannerPhysicsAdvisor,
  buildPortFacilityCapabilitiesAdvisor,
  buildPortLawAndSecurityJurisdictionAdvisor,
  buildProspectingLicenseGraceAdvisor,
  buildPublicTrafficAndWalletRulesAdvisor,
  buildPublicDeskAffiliationsAdvisor,
  buildVendorStorefrontVaultRulesAdvisor,
  buildPortContrabandAuditRulesAdvisor,
  buildBayFacilityClassesRulesAdvisor,
  buildSpaceCombatCustodyRulesAdvisor,
  buildPicketCustomsRulingRulesAdvisor,
  buildRigMindDispatchRulesAdvisor,
  buildRigExcursionRulesAdvisor,
  buildKirkwoodTransitDutyRulesAdvisor,
  buildSiteOpeningSpoilRulesAdvisor,
  buildClaimTenureEvidenceRulesAdvisor,
  buildHaulEscortRulesAdvisor,
  buildAbsentMindPostureRulesAdvisor,
  buildArenaMotorPathRulesAdvisor,
  buildConditionSlotsLawRulesAdvisor,
  buildProfileSealCertificateRulesAdvisor,
  buildHouseHullPoolRulesAdvisor,
  buildBayPartProvenanceRulesAdvisor,
  buildSensorEcmMeshRulesAdvisor,
  buildArenaControlIntentRulesAdvisor,
  buildIsidisOpSidesRulesAdvisor,
  buildSpaceThinkPoolRulesAdvisor,
  buildSurfaceFieldTowRulesAdvisor,
  buildRetrievalContractRulesAdvisor,
  buildOccatorRigPoolRulesAdvisor,
  buildSalvageScanCustodyRulesAdvisor,
  buildHaulBondRulesAdvisor,
  buildSiteRecordBoundsRulesAdvisor,
  buildWorksHouseSupplyRulesAdvisor,
  buildRuntimeCardCatalogRulesAdvisor,
  buildDoctrineRoleRulesAdvisor,
  buildBoundProfileRulesAdvisor,
  buildSpaceIntentApplierRulesAdvisor,
  buildShipVoyageEpochRulesAdvisor,
  buildSpaceMindViewRulesAdvisor,
  buildQueuedDepartureTimingRulesAdvisor,
  buildSurfaceActProtocolRulesAdvisor,
  buildRigBoardingConsoleRulesAdvisor,
  buildPartConditionEffectsRulesAdvisor,
  buildPortSecurityOffenseRulesAdvisor,
  buildSiteAddressGeometryRulesAdvisor,
  buildHorizonPyramidRulesAdvisor,
  buildStowageDualCapacityRulesAdvisor,
  buildMindMemoryBoundRulesAdvisor,
  buildSurfacePresenceBandsRulesAdvisor,
  buildHopperUnloadSplitRulesAdvisor,
  buildSnapshotCapacityBudgetRulesAdvisor,
  buildBubbleIncrementalSaveRulesAdvisor,
  buildAuthorTraceBoundsRulesAdvisor,
  buildFieldPartyRelationsRulesAdvisor,
  buildRecordStandingPenaltyRulesAdvisor,
  buildArenaTempoClockRulesAdvisor,
  buildSurfaceRaidDirectorRulesAdvisor,
  buildBenchInputTapeRulesAdvisor,
  buildRunningFieldJoinRulesAdvisor,
  buildLabelKeyedRngRulesAdvisor,
  buildRecoveryHouseArmRulesAdvisor,
  buildStaffObserverFeedRulesAdvisor,
  buildDetachmentCommandFenceRulesAdvisor,
  buildMatchLedgerStreamRulesAdvisor,
  buildRigMindClaimArmRulesAdvisor,
  buildStaffSurfaceRecoveryRulesAdvisor,
  buildArenaPostureSyncRulesAdvisor,
  buildMindTraceLifecycleRulesAdvisor,
  buildArenaMotionCarryRulesAdvisor,
  buildArenaImpactDamageRulesAdvisor,
  buildWeaponFireRefusalRulesAdvisor,
  buildMicroradianResolutionRulesAdvisor,
  buildStationRuleGrammarRulesAdvisor,
  buildPocketCursorRerollRulesAdvisor,
  buildSiteMinedRingRulesAdvisor,
  buildPortReadinessBindingsRulesAdvisor,
  buildNpcDetachmentCommanderRulesAdvisor,
  buildFieldRampWithdrawalRulesAdvisor,
  buildAbsentPlayerRoeRulesAdvisor,
  buildCoupledFieldTowRulesAdvisor,
  buildWorkshopScrapBuybackRulesAdvisor,
  buildWorkshopStripHotPartRulesAdvisor,
  buildUngovernedMindSealRulesAdvisor,
  buildMindParameterSchemaRulesAdvisor,
  buildTargetConditionScanRulesAdvisor,
  buildCoreClassHierarchyRulesAdvisor,
  buildPlayerHullSaleRulesAdvisor,
  buildOwnedHullProvenanceRulesAdvisor,
  buildCarrierDamageConsequenceRulesAdvisor,
  buildGovernedCoreResaleRulesAdvisor,
  buildSquadSignalContactsRulesAdvisor,
  buildGroundReplayTapeBoundsRulesAdvisor,
  buildHullBlackBoxLedgerRulesAdvisor,
  buildFieldAdmissionAbsentRulesAdvisor,
  buildFieldDemotionVoidRulesAdvisor,
  buildFieldEjectionCaptureRulesAdvisor,
  buildFixtureRaiderLifecycleRulesAdvisor,
  buildDetachmentChatGateRulesAdvisor,
  buildPracticeDetachmentHostRulesAdvisor,
  buildSiteGroundCacheRulesAdvisor,
  buildScopedSurveyFactsRulesAdvisor,
  buildPilotMindViewParityRulesAdvisor,
  buildIsidisStockpileArmRulesAdvisor,
  buildIsidisConcessionFrontsRulesAdvisor,
  buildHouseMindAttestationRulesAdvisor,
  buildIcCorridorReturnRulesAdvisor,
  buildCrewDischargeSettlementRulesAdvisor,
  buildPortMedicalFacilityRulesAdvisor,
  buildArenaRuntimeFloorsRulesAdvisor,
  buildUnderwritingPolicyChainRulesAdvisor,
  buildUnderwritingPreMoneyCapacityRulesAdvisor,
  buildRelayBillingGraceRulesAdvisor,
  buildUnderwritingPrecommitFenceRulesAdvisor,
  buildUnderwritingConductQualificationRulesAdvisor,
  buildRelayCommerceReservationRulesAdvisor,
  buildRelayFoundryBlanksRulesAdvisor,
  buildFieldCarrierAdmissionRulesAdvisor,
  buildFieldCrewCustodyExtractionRulesAdvisor,
  buildFieldNpcOrdersLapseRulesAdvisor,
  buildFieldDemotionStandingVoidRulesAdvisor,
  buildFieldRecoveryExitStepsRulesAdvisor,
  buildFieldPostureSyncRulesAdvisor,
  buildFieldOwnSensorTestimonyRulesAdvisor,
  buildMindVerifiedResimulationRulesAdvisor,
  buildMindOrderLossProbesRulesAdvisor,
  buildUnwarrantedRegistryChronicleRulesAdvisor,
  buildWorkshopForkMaterialReaderRulesAdvisor,
  buildWorkshopAuthoredDraftAccessRulesAdvisor,
  buildHiredCrewBoardingRulesAdvisor,
  buildDetachmentPersonnelReadinessRulesAdvisor,
  buildPlanningPhysicalStationProofRulesAdvisor,
  buildSortieFieldWorkReceiptsRulesAdvisor,
  buildHaulStorefrontAskSquaringRulesAdvisor,
  buildPassengerBilateralEscrowRulesAdvisor,
  buildBlockClaimTenureLogRulesAdvisor,
  buildPortSecurityProvenOffensesRulesAdvisor,
  buildEphemerisConstantSkyRulesAdvisor,
  buildKeplerElementPropagationRulesAdvisor,
  buildPolityRegionsTermsRulesAdvisor,
  buildMountStableRefitFamilyRulesAdvisor,
  buildQuestOwnerReceiptEvidenceRulesAdvisor,
  buildStrictDiceRollRulesAdvisor,
  buildOperationFrameCloseProbeRulesAdvisor,
  buildIsidisOpPageRulesAdvisor,
  buildOnboardingChargenGateRulesAdvisor,
  buildUnderwritingCoverageWindowRulesAdvisor,
  buildFiniteCoreFittingFamiliesRulesAdvisor,
  buildScalableSiteAddressGridRulesAdvisor,
  buildPrivateSaleLawReportRulesAdvisor,
  buildShipVoyageSealEpochRulesAdvisor,
  buildSixDofDockingGatesRulesAdvisor,
  buildUnifiedSkySeamRulesAdvisor,
  buildAtomicDepartureBurnRulesAdvisor,
  buildCrewDailyWagesRulesAdvisor,
  buildMindInputTapeStoreRulesAdvisor,
  buildFreeportProspectingLicenseRulesAdvisor,
  buildHouseProcurementTickRulesAdvisor,
  buildSquadDeliberationBoundaryRulesAdvisor,
  buildPortTypedFamiliesRulesAdvisor,
  buildNpcDailyConsumptionRulesAdvisor,
  buildNativeStationRuleGrammarRulesAdvisor,
  buildJammedDamagedPartEffectsRulesAdvisor,
  buildServerSyncedAvatarProfilesRulesAdvisor,
  buildPolityOffenseLedgerRulesAdvisor,
  buildFirstTimeTutorialHintsRulesAdvisor,
  buildBootMatchResumeRulesAdvisor,
  buildProfileRuntimeSwitchRulesAdvisor,
  buildSquadOrderSemanticsRulesAdvisor,
  buildTrialPhysicalMeterRulesAdvisor,
  buildSkyChartPanelRulesAdvisor,
  buildFrozenQuestCatalogBoundsRulesAdvisor,
  buildSpaceWeaponsMountsRulesAdvisor,
  buildAuthoredSpaceMountBoundsRulesAdvisor,
  buildTitledPortPlantsRulesAdvisor,
  buildConcordHalcyonMobileProgramRulesAdvisor,
  buildUnderwritingProductDeclarationsRulesAdvisor,
  buildTypedMindWorkshopTransportRulesAdvisor,
  buildCopratesVenueAdmissionRulesAdvisor,
  buildGroundWeaponCycleBoundsRulesAdvisor,
  buildSensorEwSignatureBoundsRulesAdvisor,
  buildAmmunitionDamageBoundsRulesAdvisor,
  buildSurfaceRigToolSpecsRulesAdvisor,
  buildGoodsTableMeasuresRulesAdvisor,
  buildAuthoredPowerPlantRulesAdvisor,
  buildAuthoredArenaGroundBoundsRulesAdvisor,
  buildWorkshopTariffScheduleRulesAdvisor,
  buildTenCommodityFamiliesRulesAdvisor,
  buildHullLogisticsInteriorBoundsRulesAdvisor,
  buildAuthoredUnitSpecSchemasRulesAdvisor,
  buildHullMassBudgetPartitionRulesAdvisor,
  buildClassCabTemplatesRulesAdvisor,
  buildHitCurveResolutionTableRulesAdvisor,
  buildAuthoredCoreDefinitionsRulesAdvisor,
  buildCompiledContentCatalogRulesAdvisor,
  buildBodyGroundChartFeedRulesAdvisor,
  buildSiteMapObserverFeedRulesAdvisor,
  buildRefitBayPartCatalogRulesAdvisor,
  buildProcurementLedgerIndexRulesAdvisor,
  buildRelayWorldTermsFrontRulesAdvisor,
  buildUnderwritingPublicationAuthorityRulesAdvisor,
  buildUnderwritingBootAuditRulesAdvisor,
  buildCoreFittingCounterPacerRulesAdvisor,
  buildBayFacilityJobClassesRulesAdvisor,
  buildHullBayRecordAuthorityRulesAdvisor,
  buildStrategicRelayRadioMetricRulesAdvisor,
  buildLunaStarRelayContentRulesAdvisor,
  buildPilotSheetSchemaRulesAdvisor,
  buildDiceExpressionRollRulesAdvisor,
  buildArenaSensorPerceptionRulesAdvisor,
  buildArenaBoundedAstarPathfindingRulesAdvisor,
  buildNpcGroundingCheckRulesAdvisor,
  buildArenaShotAcceptanceRulesAdvisor,
  buildArenaKeyedHashRngRulesAdvisor,
  buildArenaAbsentPlayerMindRulesAdvisor,
  buildDeliberationSquadDealingRulesAdvisor,
  buildDeliberationCostGuardRulesAdvisor,
  buildMindWorkshopRetirementGateRulesAdvisor,
  buildMindFiledSourceReaderRulesAdvisor,
  buildSimulatorCenterIdentityLaddersRulesAdvisor,
  buildArenaAtomicMidFieldJoinRulesAdvisor,
  buildMindStationVerbsRulesAdvisor,
  buildMindTraceFeedRulesAdvisor,
  buildMindStandardStarterRulesAdvisor,
  buildMindMeteredStockHelpersRulesAdvisor,
  buildMindSealedRunnerInstallRulesAdvisor,
  buildArenaStateHashFoldRulesAdvisor,
  buildArenaMindSeamLifecycleRulesAdvisor,
  buildArenaStockCardSliderRulesAdvisor,
  buildArenaNativeStockMindRulesAdvisor,
  buildMatchFiledExecutableRulesAdvisor,
  buildOnboardShipSimBayRulesAdvisor,
  buildMatchRecordLifecycleRulesAdvisor,
  buildMatchSelectionPinRetentionRulesAdvisor,
  buildMatchOriginalAccessLensRulesAdvisor,
  buildHardwarePublishedRecipesRulesAdvisor,
  buildMatchLobbyClassCapsRulesAdvisor,
  buildPortDesignBillRulesAdvisor,
  buildPortHouseConsumeSinkRulesAdvisor,
  buildMindNativeKernelWrappersRulesAdvisor,
  buildSurveyStandingReceiptsRulesAdvisor,
  buildSurfaceMineYieldPaceRulesAdvisor,
  buildPortPublicDeskAffiliationsRulesAdvisor,
  buildCoreDieCertificateProvenanceRulesAdvisor,
  buildMindSourceNormalizationRulesAdvisor,
  buildMindEarnedContactsRingRulesAdvisor,
  buildMindSealLicenseStateRulesAdvisor,
  buildMindDoctrineTeachingLibraryRulesAdvisor,
  buildMindMetadataSandboxRulesAdvisor,
  buildMindRuleSampleSidecarRulesAdvisor,
  buildMindCanonicalCardSchemaRulesAdvisor,
  buildMindRhaiRunnerRulesAdvisor,
  buildMindThinkContextRulesAdvisor,
  buildDraftHoldingsRulesAdvisor,
  buildMindThinkPoolRulesAdvisor,
  buildMindAuthorChecksRulesAdvisor,
  buildCenterComputePoolRulesAdvisor,
  buildMindAuthoringBoundaryRulesAdvisor,
  buildStockTankResetRulesAdvisor,
  buildMindHoldingsSeamRulesAdvisor,
  buildArenaDefinitionSeamRulesAdvisor,
  buildMatchSideNetsRulesAdvisor,
  buildSimLobbySurfaceRulesAdvisor,
  buildCoreBuybackSaleRulesAdvisor,
  buildBayScrapCeilingRulesAdvisor,
  buildPortFacilitySaleRulesAdvisor,
  buildPortSeizedGoodsRulesAdvisor,
  buildRigBayBoardingRulesAdvisor,
  buildMarketPriceHistoryRulesAdvisor,
  buildIndustryFacilityCostRulesAdvisor,
  buildTacticsComponentRefitRulesAdvisor,
  buildInventoryLotHoldRulesAdvisor,
  buildInventorySalvageRecoveryRulesAdvisor,
  buildIndustryExtractionRightsRulesAdvisor,
  buildTacticsContactLifecycleRulesAdvisor,
  buildMarketExchangeFeesRulesAdvisor,
  buildIndustryWorkOrderCadenceRulesAdvisor,
  buildMarketPersonalSellerRulesAdvisor,
  buildIndustryDepositCustodyRulesAdvisor,
  buildMarketOneStepBuyRulesAdvisor,
  buildTacticsComponentReplacementRulesAdvisor,
  buildInventoryBayPartCustodyRulesAdvisor,
  buildInventoryHaulCarriageRulesAdvisor,
  buildTacticsFieldEngineeringRulesAdvisor,
  buildTacticsTowRecoveryRulesAdvisor,
  buildTacticsSalvageTitleRulesAdvisor,
  buildInventoryPoolSeizureRulesAdvisor,
  buildTacticsFieldConditionRulesAdvisor,
  buildTacticsWorkshopContrabandRulesAdvisor,
  buildTacticsMobilityProfileRulesAdvisor,
  buildTacticsSensorIngressRulesAdvisor,
  buildTacticsUnitStatusRulesAdvisor,
  buildTacticsDetachmentPlanningRulesAdvisor,
  buildSimCarrierJourneyRulesAdvisor,
  buildSimRelayTopologyRulesAdvisor,
  buildSimSeatActivationGateRulesAdvisor,
  buildSimControlHandoffRulesAdvisor,
  buildSimRouteLegHazardsRulesAdvisor,
  buildSimPersonnelCaptureRulesAdvisor,
  buildEconomyMoneyCensusRulesAdvisor,
  buildEconomyEscalationLadderRulesAdvisor,
  buildEconomyRecurringObligationsRulesAdvisor,
  buildEconomySweepTickRulesAdvisor,
  buildEconomyClockDeadlinesRulesAdvisor,
  buildEconomyConsentContractsRulesAdvisor,
  buildEconomyOfflineNoticesRulesAdvisor,
  buildSimIcExclusionRulesAdvisor,
  buildSimDomainPromotionRulesAdvisor,
  buildSimPhysicalTransitionsRulesAdvisor,
  buildSimStationTopologyRulesAdvisor,
  buildSimDeployedCustodyRulesAdvisor,
  buildEconomyCanonAttestationRulesAdvisor,
  buildEconomyAssetOpOrdinalsRulesAdvisor,
  buildSimActiveStationFocusRulesAdvisor,
  buildSimSpatialInteriorCustodyRulesAdvisor,
  buildEconomyManagedTitleBirthRulesAdvisor,
  buildEconomyPostingEngineBoundsRulesAdvisor,
  buildSimSpatialWindowArcRulesAdvisor,
  buildSimCrewHelmLeaseQueryRulesAdvisor,
  buildTacticsGroundDriverRulesAdvisor,
  buildTacticsDetachmentRosterRulesAdvisor,
  buildTacticsDetachmentOrderBookRulesAdvisor,
  buildTacticsIcCustodyRulesAdvisor,
  buildInventoryRecordLineageRulesAdvisor,
  buildInventoryPoolGuardRulesAdvisor,
  buildTacticsUnitBoundsRulesAdvisor,
  buildTacticsUnitViewProjectionRulesAdvisor,
  buildSimMovementCustodyPreimageRulesAdvisor,
  buildSimStructuralTransitionDriverRulesAdvisor,
  buildSimDomainPulseStandingOrdersRulesAdvisor,
  buildIndustryFacilityCapacityBookRulesAdvisor,
  buildMarketQuoteDrawCutoffsRulesAdvisor,
  buildMarketPublicDepthProjectionRulesAdvisor,
  buildMarketStorefrontTapeBoundsRulesAdvisor,
  buildIndustryOreDepositSurveyRulesAdvisor,
  buildIndustryBayRefitProviderRulesAdvisor,
  buildMarketDelegatedLotSettlementRulesAdvisor,
  buildIndustryCoreDieOriginRulesAdvisor,
  buildIndustryWorkOrderMoneyHoldRulesAdvisor,
  buildEconomyLedgerAccountRecordRulesAdvisor,
  buildMarketServiceBoardRulesAdvisor,
  buildEconomyManagedEntitlementRulesAdvisor,
  buildEconomyManagedCoverageRulesAdvisor,
  buildEconomyCharterTransferPendingRulesAdvisor,
  buildEconomyManagedPaidResaleRulesAdvisor,
  buildTacticsUnitCustodyRulesAdvisor,
  buildTacticsSensorPolicyIngressRulesAdvisor,
  buildEconomyManagedHousePurchaseRulesAdvisor,
  buildEconomyMindRenewalTwinRulesAdvisor,
  buildEconomyCoreIntegrationMoneyRulesAdvisor,
  buildEconomyCoreRefitMoneyRulesAdvisor,
  buildEconomyRegistryFilingParticipantRulesAdvisor,
  buildInventoryPreparedProviderRulesAdvisor,
  buildEconomyBayRefitFeeRulesAdvisor,
  buildEconomyManagedOriginalPurchaseRulesAdvisor,
  buildMarketPersonalSellerStandingRulesAdvisor,
  buildEconomyUnitAuthorityFactsRulesAdvisor,
  buildEconomyDeclaredCadenceRulesAdvisor,
  buildEconomyMindHolderScopeRulesAdvisor,
  buildEconomyCheckpointDriftRulesAdvisor,
  buildInventoryIndivisibleLotHoldRulesAdvisor,
  buildIndustryCompositionSeamsRulesAdvisor,
  buildIndustryPreparedProviderRulesAdvisor,
  buildInventoryCoreInputCustodyRulesAdvisor,
  buildEconomyIdempotencyBloomRulesAdvisor,
  buildEconomyConfigLimitsRulesAdvisor,
  buildEconomyEventObserverRulesAdvisor,
  buildEconomyJournalFoldRulesAdvisor,
  buildEconomyBootReplayRulesAdvisor,
  buildEconomyLiveContractSeamRulesAdvisor,
  buildTacticsMovementCustodyReaderRulesAdvisor,
  buildMarketMindHouseProtocolRulesAdvisor,
  buildMarketOriginalMindTradeProtocolRulesAdvisor,
  buildCampaignOperationBondRulesAdvisor,
  buildCampaignFormationHierarchyRulesAdvisor,
  buildCampaignTerminalSettlementRulesAdvisor,
  buildCampaignRecoveryPoolRulesAdvisor,
  buildCampaignProxySeatMusterRulesAdvisor,
  buildCampaignOperationTermsHashRulesAdvisor,
  buildHousingSupportAssessmentRulesAdvisor,
  buildHousingTenancyLadderRulesAdvisor,
  buildHousingQuarantineRulesAdvisor,
  buildPropagationRelayRoutingRulesAdvisor,
  buildPropagationAdmissionPoolsRulesAdvisor,
  buildOrgAuthorizationEngineRulesAdvisor,
  buildOrgScopeTreeRecordRulesAdvisor,
  buildOrgUnitAuthorityValidatorRulesAdvisor,
  buildPropagationServicePolicyRulesAdvisor,
  buildPropagationFieldTransportRulesAdvisor,
  buildRollConductTrialBoundsRulesAdvisor,
  buildRollRatingScoreTallyRulesAdvisor,
  buildOrgMissionAuthorityBoundsRulesAdvisor,
  buildRollAuthoredForkQuotaRulesAdvisor,
  buildRollGrossProceedsSplitRulesAdvisor,
  buildRollRegistryRecallFenceRulesAdvisor,
  buildHousingAccessPredicateRulesAdvisor,
  buildPropagationDispatchQueueRulesAdvisor,
  buildCampaignCompiledDeclareRulesAdvisor,
  buildHousingHomeInvariantRulesAdvisor,
  buildHousingExactLeaseMirrorRulesAdvisor,
  buildCampaignSeatAuditMusterRulesAdvisor,
  buildRollSealMarkRingRulesAdvisor,
  buildRollOwnerQualificationFenceRulesAdvisor,
  buildRollIcClaimsHullAuthorityRulesAdvisor,
  buildRollAuthorWithdrawalFenceRulesAdvisor,
  buildRollRegistryRevocationFenceRulesAdvisor,
  buildRollClosedServiceGuardsRulesAdvisor,
  buildRollRegistryInspectionCapabilitiesRulesAdvisor,
  buildRollDependentParentRightsRulesAdvisor,
  buildOrgMutationPlanRulesAdvisor,
  buildOrgBootPolarityRulesAdvisor,
  buildHousingAssessTickRulesAdvisor,
  buildCampaignOperationsTickRulesAdvisor,
  buildCampaignDefenderNoticeRulesAdvisor,
  buildHousingOfflineNoticeQueueRulesAdvisor,
  buildPropagationDomainPassesRulesAdvisor,
  buildRollDependentFilingFenceRulesAdvisor,
  buildPropagationPrivateAccessRulesAdvisor,
  buildPropagationLinkScheduleRulesAdvisor,
  buildCampaignBoundaryFactRulesAdvisor,
  buildHousingAccessHooksRulesAdvisor,
  buildPropagationSensorPolicyRulesAdvisor,
  buildFactionControlWriteRulesAdvisor,
  buildRecoveryHouseResaleRulesAdvisor,
  buildRecoveryHouseSweepRulesAdvisor,
  buildRegistryFineAndSeizureRulesAdvisor,
  buildRelayLossAndConcordReliefAdvisor,
  buildRigLoanCapabilitiesAdvisor,
  buildSailingOrdersQueueRulesAdvisor,
  buildShipMindSealRulesAdvisor,
  buildShipRoomGaugesRulesAdvisor,
  buildSixDofDockingEnvelopeAdvisor,
  buildSpaceAsteroidMiningRulesAdvisor,
  buildSpaceBackupMindSeatRulesAdvisor,
  buildSpaceBubbleAndWeaponsRulesAdvisor,
  buildArenaCatchupReportRulesAdvisor,
  buildBulletinCostBasisAndJobsAdvisor,
  buildCollectorDroneSortieRulesAdvisor,
  buildCoopProceedsShareRulesAdvisor,
  buildDetachmentPreflightRulesAdvisor,
  buildHaulerHouseDispatchRulesAdvisor,
  buildKirkwoodPicketTriadRulesAdvisor,
  buildMatterCensusConservationAdvisor,
  buildNpcConsumptionAndExportFaucetAdvisor,
  buildOrderWatchAttributionRulesAdvisor,
  buildPassengerPurseAndEscrowAdvisor,
  buildPortIntakeDripAndHoldReleaseAdvisor,
  buildSortieSeatingAndConsoleRulesAdvisor,
  buildSpaceMagazineRearmAdvisor,
  buildStorefrontHaulSquaringAdvisor,
  buildSurfaceDrivePlannerRulesAdvisor,
  buildSurfaceFillPlanBoundsAdvisor,
  buildSurfaceMiningCyclesAdvisor,
  buildSurfaceReadingFootingAdvisor,
  buildSurfaceTowAndSalvageCustodyAdvisor,
  buildSynodicReachBidPremiumAdvisor,
  buildTychoUnderwritingTermsAdvisor,
  buildVoyageClearanceAndLaunchRulesAdvisor,
  buildWorksOrderContractRulesAdvisor,
  buildYardCommissionPipelineAdvisor,
  buildLineTankVariantRefitAdvisor,
  buildMasterGoodsDensityAndStowageTable,
  buildMiningSiteTenureAtlas,
  buildOrbitalClusterMatchAndClaimAdvisor,
  buildOuterSystemArbitragePlanner,
  buildOuterSystemBodiesAtlas,
  buildPicketAndProvingScenariosAdvisor,
  buildPortMillThroughputAtlas,
  buildPortOrgLiquidityAtlas,
  buildRelayServiceTariffAndSlaAdvisor,
  buildRelayTrunkCoverageAtlas,
  buildRigBatteryAndMastBudgetPlanner,
  buildRigLeasePoolAndFacilityCapexAdvisor,
  buildSensorEcmConcealmentCalculator,
  buildShipInteriorAndStowageAtlas,
  buildSixPortCastDirectory,
  buildSlackLineCrewDirectory,
  buildSpaceCombatMountAndScreenPlanner,
  buildSpaceRcsAndMagazineAtlas,
  buildSpacecraftHullComparisonMatrix,
  buildStockAiDoctrineMatrix,
  buildSurfaceFieldTerrainAndRaidAtlas,
  buildSystemExportSinksAtlas,
  buildTychoRecoveryAndRelayRiskAdvisor,
  buildWorkshopLaborTariffSchedule,
  buildWorks28RecipeCatalog,
  buildWorksRefiningAndAmmoMatrix,
  evaluateResolutionHitPermille,
  buildTwoStageRelayChainPlanner,
  buildPolityCustomsDutyAdvisor,
  buildSurfaceRaiderThreatAdvisor,
  buildWorkshopLaborScheduleAdvisor,
  buildPortServicesAndReleaseFeeAdvisor,
  buildPowerPlantWorksAdvisor,
  buildProcessMillFeedstockAdvisor,
  buildRefitPlantAndCoreBudgetAdvisor,
  buildRelayServiceTariffAdvisor,
  buildSensorEwRefitAdvisor,
  buildShipyardHullCommissionScheduler,
  buildSortieCrewAndSupportAdvisor,
  buildSpaceInterdictionThreatAdvisor,
  buildSpaceOrdnanceReadinessAdvisor,
  buildSpaceOrdnanceWorksEstimator,
  buildSurfaceMiningSiteDirectoryAdvisor,
  buildVendorOreIntakeSaturationAdvisor,
  buildCarrierJourneyAdvisor,
  buildClaimWorkFloorReserveAdvisor,
  buildCommoditySpreadMatrixAdvisor,
  buildCoreUpgradePlanner,
  buildCrewPayrollBurnAdvisor,
  buildFieldRepairBalePlanner,
  buildFleetBayReadinessAdvisor,
  buildFuelBunkeringAdvisor,
  buildHistoryPriceSignalAdvisor,
  buildHullSelfSmeltAdvisor,
  buildHullVariantRefitAdvisor,
  buildLoopAutopilotSequencer,
  buildMarketDepthSlippageAdvisor,
  buildMindLicenseEconomicsAdvisor,
  buildMiningRigCyclePlanner,
  buildModuleCraftVsBuyAdvisor,
  buildNetWorthAllocationAdvisor,
  buildPersonalOrderBookAdvisor,
  buildRefitCashflowSequencer,
  buildRelayManufacturingAdvisor,
  buildRigBatteryEndurancePlanner,
  buildRigLeaseVsBuildAdvisor,
  buildSupplyChainBottleneckAdvisor,
  buildTreasuryLiquidityAdvisor,
  buildTriangleTradeLoopPlan,
  buildWorkshopTariffAuditor,
  buildWorkshopThroughputOptimizer,
  buildWreckRecoveryLogisticsAdvisor,
  rankCorridorTradeOpportunities,
  formatAccountListCommand,
  formatAccountShowCommand,
  formatContractActionCommand,
  formatContractListCommand,
  formatCoreOfferCommand,
  formatCoreOfferWithdrawCommand,
  formatCoreSellCommand,
  formatEconApprovalDecisionCommand,
  formatEconApprovalsCommand,
  formatEconHistoryCommand,
  formatEconPayCommand,
  formatEscortAcceptCommand,
  formatEscortPostByModeCommand,
  formatEscortPostCommand,
  formatHaulAcceptCommand,
  formatHaulPostCommand,
  formatHoldCaptureCommand,
  formatHoldListCommand,
  formatHoldPlaceCommand,
  formatHoldReleaseCommand,
  formatHoldShowCommand,
  formatObligationActionCommand,
  formatObligationListCommand,
  parseTreasuryGovernanceLines,
  formatInvCrystallizeCommand,
  formatInvDissolveCommand,
  formatInvLotInspectCommand,
  formatInvLotsCommand,
  formatInvMergeCommand,
  formatInvSplitCommand,
  formatJobCommand,
  formatMarketDepthCommand,
  formatMarketHistoryCommand,
  formatMarketJobsCommand,
  formatMarketQuoteCommand,
  formatPersonalBidCommand,
  formatPersonalPostCommand,
  formatSailingOrderLegCommand,
  normalizeDepartAtToken,
  normalizeDepartUntilToken,
  formatSalvageAskConsentCommand,
  formatSalvageAuthorizeCommand,
  formatSalvageBuyCommand,
  formatSalvageClaimCommand,
  formatSalvageContestCommand,
  formatSalvageInspectCommand,
  formatSalvageRefuseConsentCommand,
  formatSalvageRegistryLogCommand,
  formatSalvageReportCommand,
  formatSalvageRetrieveCommand,
  formatClaimContestCommand,
  formatSurfaceFieldRecoveryCommand,
  formatSurfaceForgetCommand,
  formatSurfaceMindLaunchCommand,
  formatSurfacePermissionsCommand,
  formatSurfacePlanShowCommand,
  formatSurfacePostureCommand,
  formatSurfaceQuietAlertsCommand,
  formatSurfaceQuietSoundCommand,
  formatSurfaceRoutePlanCommand,
  formatSurfaceTargetedMineCommand,
  formatSurveyAcceptCommand,
  foldAccountStandingLines,
  foldActiveContractsLines,
  foldActiveRosterLines,
  foldBayLines,
  buildBayBulkOrder,
  foldCoopStatementLines,
  foldCoreLines,
  foldInventoryLotsLines,
  foldMarketDirectoryLines,
  foldMiningClaimsLines,
  foldPersonalMarketLines,
  foldPilotConditionLines,
  SequentialBatchDispatcher,
  foldSailingOrderLines,
  foldSalvageDeskLines,
  foldSortieBoardLines,
  HISTORY_GOODS,
  isIndustryOrderCancelPastHalf,
  isStandingOrderEligibleGood,
  isValidHullDbref,
  isValidPersonalPostTarget,
  normalizeJobPortToken,
  parseAccountStandingLines,
  parseActiveContractsLines,
  parseActiveRosterLines,
  parseBayLines,
  parseCoopStatementLines,
  parseCoreLines,
  parseDebtLines,
  parseIndustryOrderLines,
  parseInventoryLotsLines,
  parseJobBoardLines,
  parseMarketDepthLines,
  parseMarketDirectoryLines,
  parseMarketHistoryLines,
  parseMiningClaimsLines,
  parsePersonalMarketLines,
  parsePilotConditionLines,
  parseSailingPlanLines,
  parseSalvageDeskLines,
  parseSortieBoardLines,
  resolveJobCommandWithHull,
  SIM_UNIT_CHASSIS,
  SIMULATOR_CHASSIS_IDS,
  SURVEY_OFFERS,
  WORKS_RECIPES,
  YARD_RECIPES,
  buildBayStowCommand,
  buildIndustryBuyShortfallCommand,
  buildWorksOrderCommand,
  buildWorksQuoteCommand,
  buildYardFundCommand,
  buildYardOrderCommand,
  buildBayRefitPartsPlan,
  buildBayStripVsRepairPlan,
  buildCargoLiquidationPlan,
  buildCoopBuyoutForecast,
  buildDebtSolvencyPlan,
  buildFacilityWorkOrderRouter,
  buildIndustryQueueTracker,
  buildJobAndTradeStackPlan,
  buildLockerEconomicsAdvisor,
  buildMarketMakerSpreadAdvisor,
  buildMiningYieldAdvisor,
  buildMunitionsRestockPlan,
  buildOptimalCargoMixPlan,
  buildOreHaulPipelinePlan,
  buildRecipeProcurementPlan,
  buildRoundTripCircuitPlan,
  buildSalvagePortfolioAdvisor,
  buildVoyagePreflightChecklist,
  SHIPPED_MINING_ORES,
  SHIPPED_MUNITIONS,
  SHIPPED_REFIT_PARTS,
  parseRecipeInputsSummary,
  rankProcurementReadyRecipes,
  foldIndustryOrderLines,
  parseIndustryQuoteLine,
} from "./economy";
import {
  computeBestRoundTripBulletinLoops,
  computeBulletinArbitrageOpportunities,
  computeDockedTurnaroundPlan,
  computeRouteSupplyTopUps,
  computeSmartVendorQuickBuy,
  decodePortTradeFeed,
  emptyPortTradeSnapshot,
  emptyStowageSnapshot,
  evaluateSailingPlanPnl,
  findBestOutboundArbitrageForPort,
  PORT_TRADE_FEED,
  resolveSailingPlanTerminalPortId,
  TACSIM_CONTENT_FEED,
} from "./trade";

class FakeSocket implements WebSocketLike {
  readyState = 0;
  sent: string[] = [];
  onopen: (() => void) | null = null;
  onclose: ((ev: { code: number; wasClean: boolean }) => void) | null = null;
  onerror: (() => void) | null = null;
  onmessage: ((ev: { data: unknown }) => void) | null = null;

  constructor(public url: string) {}
  send(data: string): void {
    this.sent.push(data);
  }
  close(code = 1000): void {
    this.readyState = 3;
    this.onclose?.({ code, wasClean: true });
  }
  deliver(event: OutputEvent, seq: number): void {
    const env = { seq, ts: 1756300000000 + seq, ...event } as Envelope;
    this.onmessage?.({ data: JSON.stringify(env) });
  }
}

HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
  this.open = true;
};
HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) {
  this.open = false;
};

/** The ports that each port clears a ship for: the shipped lane's own routes, as the sky chart sends them. */
const CLEARED: Record<string, string[]> = {};
for (const entry of Object.values(
  (JSON.parse(readFileSync(resolve(process.cwd(), "../crates/tacsim/content/lane/ceres_phobos.json"), "utf8")) as {
    entries: Record<string, { kind: string; def: { venue: string; routes: Record<string, string[]> } }>;
  }).entries,
)) {
  if (entry.kind === "port") CLEARED[entry.def.venue] = Object.keys(entry.def.routes);
}

describe("Track 6 Doc 48 Economy, Jobs, Shipyards & Parts Market UI", () => {
  it("parses canonical 24-week +market/history series into sparklines and ranges", () => {
    const parsed = parseMarketHistoryLines([
      "House prices of Volatiles here, by IC week, newest first (4):",
      "  this IC week: ask 120.00 cr, bid 100.00 cr",
      "  last IC week: ask 110.00 cr, bid 92.00 cr",
      "  2 IC weeks ago: ask 100.00 cr, bid 84.00 cr",
      "  3 IC weeks ago: ask 95.00 cr, bid none",
    ]);

    expect(parsed.goodLabel).toBe("Volatiles");
    expect(parsed.rowsNewestFirst).toHaveLength(4);
    expect(parsed.latestAsk).toBe("120.00 cr");
    expect(parsed.latestBid).toBe("100.00 cr");
    expect(parsed.askRange).toBe("95.00 – 120.00");
    expect(parsed.bidRange).toBe("84.00 – 100.00");
    expect(parsed.askSparkline).toHaveLength(4);
    expect(parsed.bidSparkline).toContain("·");

    expect(formatMarketHistoryCommand("metals")).toBe("+market/history tacsim:metals");
    expect(formatMarketDepthCommand("tacsim:volatiles")).toBe("+market/depth tacsim:volatiles");
    expect(formatHaulPostCommand(12, "metals", "stickney", 340, true)).toBe(
      "+haul/post 12 metals to=stickney fee=340 go",
    );
    // C-21 & 48e L8 (clients:G4): +escort/post requires a real `#<u32>` hull dbref, rejecting hull names / `"ship"` / null
    expect(isValidHullDbref("#99")).toBe(true);
    expect(isValidHullDbref("Salt Moth")).toBe(false);
    expect(isValidHullDbref("ship")).toBe(false);
    expect(formatEscortPostCommand("Salt Moth", "stickney", 500, true)).toBeNull();
    expect(formatEscortPostCommand("ship", "stickney", 500, true)).toBeNull();
    expect(formatEscortPostCommand(null, "stickney", 500, true)).toBeNull();
    expect(formatEscortPostCommand("#99", "stickney", 500, true)).toBe(
      "+escort/post #99 to=stickney fee=500 go",
    );
    expect(formatEscortPostCommand("#812", "stickney", 500, true)).toBe(
      "+escort/post #812 to=stickney fee=500 go",
    );
    // H-42: Survey acceptance emits real survey offer ID + `go`
    expect(SURVEY_OFFERS.map((s) => s.id)).toEqual(["ahuna-a", "kerwan-f", "juling-k", "occator-p"]);
    expect(formatSurveyAcceptCommand("ahuna-a", true)).toBe("+survey/accept ahuna-a go");
    expect(formatSurveyAcceptCommand("kerwan-f", false)).toBe("+survey/accept kerwan-f");
    // H-41: Simulator chassis list only includes server-valid SIM UNIT IDs
    expect(SIMULATOR_CHASSIS_IDS.map((u) => u.id)).toEqual([
      "line_tank",
      "line_tank_laser",
      "heavy_mk1",
      "biped_mk1",
      "biped_mk2",
      "scout_mk1",
    ]);
  });

  it("builds job lines only on a typed id, with a separate survey confirm (48e L8, clients:G6)", () => {
    expect(formatJobCommand("+survey/accept", "", false)).toBeNull();
    expect(formatJobCommand("+survey/accept", "  ", true)).toBeNull();
    expect(formatJobCommand("+survey/accept", "12", false)).toBe("+survey/accept 12");
    expect(formatJobCommand("+survey/accept", " 12 ", true)).toBe("+survey/accept 12 go");
    expect(formatJobCommand("+haul/accept", "7", true)).toBe("+haul/accept 7 go");
  });

  it("offers every works recipe and only real goods (48e L8, clients:G11)", () => {
    const content = resolve(__dirname, "../../../../crates/tacsim/content");
    const recipes = JSON.parse(readFileSync(resolve(content, "industry/recipes-v2.json"), "utf-8")) as {
      entries: Record<string, { kind: string; def: { label: string } }>;
    };
    const ids = Object.keys(recipes.entries).filter((k) => recipes.entries[k]!.kind === "recipe");
    expect(WORKS_RECIPES.map((r) => r.id).sort()).toEqual(ids.sort());
    for (const r of WORKS_RECIPES) {
      const def = recipes.entries[r.id]!.def as { label: string; work_units: number };
      expect(r.label).toBe(def.label);
      expect(r.workUnits).toBe(def.work_units);
    }

    // Wave NV: Pin every Shipyard hull recipe directly against crates/tacsim/content/industry/hulls-v2.json
    const hulls = JSON.parse(readFileSync(resolve(content, "industry/hulls-v2.json"), "utf-8")) as {
      entries: Record<string, { kind: string; def: { label: string; work_units: number; requires: string[] } }>;
    };
    const hullIds = Object.keys(hulls.entries).filter((k) => hulls.entries[k]!.kind === "recipe");
    expect(YARD_RECIPES.map((h) => h.id).sort()).toEqual(hullIds.sort());
    for (const h of YARD_RECIPES) {
      const def = hulls.entries[h.id]!.def;
      expect(h.label).toBe(def.label);
      expect(h.workUnits).toBe(def.work_units);
      expect(Boolean(h.heavyYardOnly)).toBe(def.requires.includes("tacsim.yard.heavy"));
    }

    // Wave NV: Verify BoM quote, hull commission, private ask listing, and command builders
    const q = parseIndustryQuoteLine(
      "tv_prospector x1: bill 5 structural_alloys, 2 industrial_parts, 1 tacsim.part.plant.light_mk1; 2 IC days (48 work units); fee 480.00cr; booking fee 50.00cr.",
    );
    expect(q).not.toBeNull();
    expect(q!.facility).toBe("yard");
    expect(q!.workUnits).toBe(48);
    expect(q!.billItems).toEqual([
      { goodSlug: "structural_alloys", requiredQty: 5, isPart: false },
      { goodSlug: "industrial_parts", requiredQty: 2, isPart: false },
      { goodSlug: "tacsim.part.plant.light_mk1", requiredQty: 1, isPart: true },
    ]);
    let folded = foldIndustryOrderLines([], "The yard here: 2 slots, 1 free.");
    expect(folded).not.toBeNull();
    folded = foldIndustryOrderLines(
      folded!,
      "Order 12: the yard commissions her as PROS-09; she is handed over when the work is done.",
    );
    folded = foldIndustryOrderLines(
      folded!,
      "Freeport Clerk lists you 2 industrial_parts at 120.00cr each for order 12; buy again to take it.",
    );
    const parsedBoard = parseIndustryOrderLines(folded!);
    expect(parsedBoard.commissionedHull).toEqual({ orderId: "12", mark: "PROS-09" });
    expect(parsedBoard.privateAskNotice).toEqual({
      seller: "Freeport Clerk",
      quantity: 2,
      goodSlug: "industrial_parts",
      priceText: "120.00cr",
      orderId: "12",
    });
    expect(buildWorksOrderCommand("metals", 4, "HouseVane")).toBe("+works/order metals 4=HouseVane");
    expect(buildWorksQuoteCommand("metals", 4)).toBe("+works/quote metals 4");
    expect(buildYardOrderCommand("tv_prospector", "HouseVane")).toBe("+yard/order tv_prospector=HouseVane");
    expect(buildYardFundCommand("line_tank", "HouseVane")).toBe("+yard/fund line_tank=HouseVane");
    expect(buildIndustryBuyShortfallCommand("yard", "12", "tacsim.part.plant.light_mk1")).toBe(
      "+yard/buy 12=tacsim.part.plant.light_mk1",
    );
    expect(buildBayStowCommand("PROS-09", "#10")).toBe("+bay/stow PROS-09=#10");

    const goods = JSON.parse(readFileSync(resolve(content, "market/goods.json"), "utf-8")) as {
      goods: Array<{ id: string }>;
    };
    const goodIds = new Set(goods.goods.map((g) => g.id));
    for (const g of HISTORY_GOODS) expect(goodIds.has(g.code), g.code).toBe(true);
  });

  it("offers only simulator chassis that exist as unit files (48e L8, clients:G8)", () => {
    const unitsDir = resolve(__dirname, "../../../../crates/tacsim/content/units");
    for (const u of SIM_UNIT_CHASSIS) {
      expect(existsSync(resolve(unitsDir, `${u.id}.json`)), u.id).toBe(true);
    }
  });

  it("renders 24-Week History (H-39), Jobs & Crew (C-21/H-42), Works & Yard, Simulator (H-41), and unfocused Esc (W3D-M7)", async () => {
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (url) => (ws = new FakeSocket(url)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED],
        },
      } as OutputEvent,
      0,
    );

    render(Game, { props: { app } });
    await tick();

    socket.deliver(
      {
        t: "room",
        d: {
          id: "#107",
          name: "Exchange Hall",
          desc: [{ text: "Busy commodity floor." }],
          contents: [],
          exits: [],
          ambient: {
            atlas: { pack: "neighborhood.ceres_freeport", entry: "room.c07_exchange", surface: "station" },
            tacsim: { own_hull: "#99", own_hull_name: "Salt Moth", own_hull_docked_here: true },
          },
        },
      } as OutputEvent,
      1,
    );
    await tick();

    await fireEvent.click(screen.getByRole("button", { name: "Port Exchange" }));
    await tick();

    // Preserves single `"command input"` invariant across all Doc 48 inputs!
    expect(screen.getAllByRole("textbox", { name: "command input" })).toHaveLength(1);

    // 1. H-39: Switch to 24-Week History tab & feed a full 25-line (header + 24 IC weeks) server table
    await fireEvent.click(screen.getByRole("button", { name: "24-Week History" }));
    await tick();
    expect(socket.sent.some((raw) => raw.includes("+market/history tacsim:volatiles"))).toBe(true);

    app.tacsim.observeSys("House prices of Volatiles here, by IC week, newest first (24):");
    app.tacsim.observeSys("  this IC week: ask 124.00 cr, bid 104.00 cr");
    app.tacsim.observeSys("  last IC week: ask 123.00 cr, bid 103.00 cr");
    for (let w = 2; w < 24; w++) {
      const ask = (124 - w).toFixed(2);
      const bid = (104 - w).toFixed(2);
      app.tacsim.observeSys(`  ${w} IC weeks ago: ask ${ask} cr, bid ${bid} cr`);
    }
    await tick();

    // Header + all 24 IC weeks survive inside both marketHistoryLines (clients:G5) and modalLog!
    const parsedHistory = parseMarketHistoryLines(app.tacsim.marketHistoryLines);
    expect(parsedHistory.goodLabel).toBe("Volatiles");
    expect(parsedHistory.rowsNewestFirst).toHaveLength(24);
    expect(parseMarketHistoryLines(app.tacsim.modalLog).rowsNewestFirst).toHaveLength(24);
    expect(screen.getByText(/101\.00 – 124\.00/)).toBeTruthy();

    // 2. C-21, H-42 & G6: Switch to Jobs & Crew tab & verify Crew Terms, disabled empty haul, Survey preview+confirm, and Escort `#99`
    await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));
    await tick();
    expect(socket.sent.some((raw) => raw.includes("+market/jobs"))).toBe(true);

    expect((screen.getByRole("button", { name: "Accept Haul" }) as HTMLButtonElement).disabled).toBe(
      true,
    );
    await fireEvent.click(screen.getByRole("button", { name: "Crew Terms" }));
    expect(socket.sent.some((raw) => raw.includes("+sortie/crew"))).toBe(true);

    await fireEvent.click(screen.getByRole("button", { name: "Preview Survey" }));
    expect(socket.sent.some((raw) => raw.includes("+survey/accept ahuna-a\""))).toBe(true);
    await fireEvent.click(screen.getByRole("button", { name: "Accept Survey" }));
    expect(socket.sent.some((raw) => raw.includes("+survey/accept ahuna-a go"))).toBe(true);

    await fireEvent.click(screen.getByRole("button", { name: /Post Escort \(Salt Moth/ }));
    expect(socket.sent.some((raw) => raw.includes("+escort/post #99 to=stickney fee=250 go"))).toBe(true);

    // 3. Switch to Works & Yard tab & verify Works / Yard / Rearm dispatch with `#99`
    await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
    await tick();
    expect(socket.sent.some((raw) => raw.includes("+works"))).toBe(true);

    await fireEvent.click(screen.getByRole("button", { name: "Rearm Magazines" }));
    expect(socket.sent.some((raw) => raw.includes("+bay/order #99=rearm"))).toBe(true);

    // 4. W3D-M7: Pressing Escape on window closes the modal even when body (not modal) has focus
    (document.body as HTMLElement).focus();
    await fireEvent.keyDown(window, { key: "Escape" });
    await tick();
    expect(app.tacsim.activeModal).toBeNull();

    // 5. H-41: Simulator Console modal emits valid server chassis IDs (`scout_mk1`, `heavy_mk1`), never bogus IDs
    app.tacsim.openModal("sim");
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: "Scout Mk1" }));
    await fireEvent.click(screen.getByRole("button", { name: "Heavy Mk1" }));
    expect(socket.sent.some((raw) => raw.includes("SIM UNIT scout_mk1"))).toBe(true);
    expect(socket.sent.some((raw) => raw.includes("SIM UNIT heavy_mk1"))).toBe(true);
    expect(screen.queryByRole("button", { name: /^scout$/i })).toBeNull();
    expect(screen.queryByRole("button", { name: /missile_carrier/i })).toBeNull();
    expect(screen.queryByRole("button", { name: /heavy_mech/i })).toBeNull();

    // 6. Active Step 5 refit quest surfaces golden [QUEST] banner in both Co-op Desk & Works/Yard
    app.quests.applyFrame({
      schema: 1,
      room_id: "#105",
      room_name: "Registry & Co-op Desk",
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector",
          title: "Refit the Dray for Surface Mining",
          category: "guided",
          next_step: "Run +coop/refit prospector",
          checkpoints: [
            {
              id: "refit_dray_p",
              title: "Refit your Dray into a Dray-P prospector",
              instructions: "Run +coop/refit prospector.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });
    app.tacsim.openModal("coop");
    await tick();
    const refitBtn = screen.getByRole("button", { name: "Refit Dray-P Now" });
    await fireEvent.click(refitBtn);
    expect(socket.sent.some((raw) => raw.includes("+coop/refit prospector"))).toBe(true);

    app.tacsim.openModal("trade");
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
    await tick();
    expect(screen.getByRole("status", { name: "active quest refit guidance" })).toBeTruthy();

    // 7. Active cargo/provisions/propellant quest highlights matching stowage gauge & live hold readiness
    app.quests.applyFrame({
      schema: 1,
      room_id: "#105",
      room_name: "Exchange Hall",
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
          title: "Metals Down the Corridor",
          category: "guided",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5 tonnes of metals and deliver them to Stickney Yards",
              instructions: "Buy 5 metals and sell at Stickney.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });
    app.tacsim.trade = {
      ...app.tacsim.trade,
      stowage: {
        ...app.tacsim.trade.stowage,
        cargoKg: 5000,
        cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 5, unit: "t", massKg: 5000 }],
      },
    };
    await tick();
    const readiness = screen.getByLabelText("quest cargo readiness");
    expect(readiness.textContent).toContain("METALS");
    expect(readiness.textContent).toContain("5 / 5");
    expect(readiness.textContent).toContain("[READY]");
  }, 15_000);

  it("Wave E: folds and parses +ship/orders header, rows, pause/resume, strike, and clear", () => {
    let lines: string[] = [];
    for (const raw of [
      "The Salt Moth's sailing plan (DR-01), revision 3: running.",
      "  1. buy 10t metals — next, at Ceres Freeport",
      "  2. depart stickney — pending",
      "Next due: order 1 at Ceres Freeport",
    ]) {
      const next = foldSailingOrderLines(lines, raw);
      if (next !== null) lines = next;
    }
    let parsed = parseSailingPlanLines(lines);
    expect(parsed.hullLabel).toBe("Salt Moth");
    expect(parsed.revision).toBe(3);
    expect(parsed.planState).toBe("running");
    expect(parsed.nextDue).toBe("order 1 at Ceres Freeport");
    expect(parsed.orders).toHaveLength(2);
    expect(parsed.orders[0]!.isNext).toBe(true);
    expect(parsed.orders[0]!.portLabel).toBe("Ceres Freeport");
    expect(parsed.orders[1]!.strikeCommand).toBe("+ship/order del 2");
    expect(parsed.orders[1]!.skipCommand).toBe("+ship/order skip 2");

    // Striking order 2 drops only order 2
    lines = foldSailingOrderLines(lines, "Order 2 is struck from the sailing plan.") ?? lines;
    parsed = parseSailingPlanLines(lines);
    expect(parsed.orders).toHaveLength(1);
    expect(parsed.orders[0]!.orderId).toBe(1);

    // Pause notice sets paused state
    lines = foldSailingOrderLines(lines, "The sailing plan is paused; nothing more runs until +ship/order resume.") ?? lines;
    parsed = parseSailingPlanLines(lines);
    expect(parsed.planState).toBe("paused");

    // Clearing empties orders
    lines = foldSailingOrderLines(lines, "Sailing plan cleared.") ?? lines;
    parsed = parseSailingPlanLines(lines);
    expect(parsed.orders).toHaveLength(0);
    expect(parsed.planState).toBe("empty");
  });

  it("Wave F: folds and parses +coop/statement buyout progress and +sortie/contract + +passage roster", () => {
    let stmtLines: string[] = [];
    for (const raw of [
      "Statement: the Salt Moth (DR-01), First Captain program.",
      "  Terms: stake 25,000.00cr; 150‰ of trading margin; buyout 25,000.00cr.",
      "  Sales: 6; margin 10,000.00cr; Co-op share paid 1,500.00cr.",
      "  Cash: 25,000.00cr available; the buyout is 25,000.00cr.",
      "  Charter: in force.",
    ]) {
      stmtLines = foldCoopStatementLines(stmtLines, raw) ?? stmtLines;
    }
    const stmt = parseCoopStatementLines(stmtLines);
    expect(stmt.hasStatement).toBe(true);
    expect(stmt.hullName).toBe("Salt Moth");
    expect(stmt.mark).toBe("DR-01");
    expect(stmt.sharePermille).toBe(150);
    expect(stmt.salesCount).toBe(6);
    expect(stmt.progressPct).toBe(100);
    expect(stmt.canBuyout).toBe(true);
    expect(stmt.shortfallMinor).toBe(0);

    let rosterLines: string[] = [];
    for (const raw of [
      "Crew contract — NPC #802; employer #12; unit operator; duties: scout; hiring port: ceres.",
      "Wage: 120.00cr an IC day to Ceres Port Watch, from the employer's account; 0.00cr in arrears.",
      "Leila Mensah-Kovács: aboard. Passage to ceres aboard Phoenix; agreed fare 300.00cr.",
    ]) {
      rosterLines = foldActiveRosterLines(rosterLines, raw) ?? rosterLines;
    }
    const roster = parseActiveRosterLines(rosterLines);
    expect(roster.crew).toHaveLength(1);
    expect(roster.crew[0]!.boardCommand).toBe("+sortie/board #802");
    expect(roster.crew[0]!.dischargeCommand).toBe("+sortie/discharge #802");
    expect(roster.passengers).toHaveLength(1);
    expect(roster.passengers[0]!.phase).toBe("aboard");
    expect(roster.passengers[0]!.canBoard).toBe(false);
    expect(roster.passengers[0]!.canCancel).toBe(false);
  });

  it("Wave G: folds and parses active contracts (+haul/+escort/+survey/+salvage) and personal market desk", () => {
    let cLines: string[] = [];
    for (const raw of [
      "Your hauls, posted and taken:",
      "  H-42  10 metals on hire from Ceres Freeport to Stickney Yards: aboard, held for the job",
      "Your escorts:",
      "  E-11  Salt Moth, escorted on Ceres to Stickney: posted, waiting for an escort",
    ]) {
      cLines = foldActiveContractsLines(cLines, raw) ?? cLines;
    }
    expect(parseActiveContractsLines(cLines).contracts).toHaveLength(2);
    // Withdrawal prunes E-11 immediately
    cLines = foldActiveContractsLines(cLines, "Escort E-11 is withdrawn; your fee is back in your account.") ?? cLines;
    expect(parseActiveContractsLines(cLines).contracts).toHaveLength(1);

    let mLines: string[] = [];
    for (const raw of [
      "Your listings:",
      "#301 Metal Concentrate — 10 × 240.00cr [ceres] at Captain",
      "You hold 1 of the 12 listings a seller may.",
      "#88 5 × 200.00cr = 1000.00cr — open until 999999",
    ]) {
      mLines = foldPersonalMarketLines(mLines, raw) ?? mLines;
    }
    const desk = parsePersonalMarketLines(mLines);
    expect(desk.listings).toHaveLength(1);
    expect(desk.quotes).toHaveLength(1);
    expect(desk.slotSummary).toBe("1/12 listings");
    // Withdrawing #301 prunes it immediately
    mLines = foldPersonalMarketLines(mLines, "Withdrew #301; its goods are yours to use again.") ?? mLines;
    expect(parsePersonalMarketLines(mLines).listings).toHaveLength(0);
    expect(formatPersonalPostCommand("#99", 250.5, 5, "Maren")).toBe("+market/post #99 price=25050 days=5 to=Maren");
  });

  it("Wave I: formats canonical +ship/order legs and multi-leg arbitrage trade loops", () => {
    expect(
      formatSailingOrderLegCommand({
        action: "buy",
        goodSlug: "propellant",
        qtyMode: "fill",
        shortPolicy: "partial",
      }),
    ).toBe("+ship/order buy propellant fill short=partial");
    // Non-consumables cannot use `fill`
    expect(
      formatSailingOrderLegCommand({
        action: "buy",
        goodSlug: "metals",
        qtyMode: "fill",
      }),
    ).toBeNull();
    expect(
      formatSailingOrderLegCommand({
        action: "sell",
        goodSlug: "metals",
        qtyMode: "all",
        priceLimitMajor: 260,
        shortPolicy: "hold",
      }),
    ).toBe("+ship/order sell metals all min=260 short=hold");
    expect(
      buildArbitrageLoopCommands({
        goodSlug: "metals",
        quantity: 10,
        askUnitPriceMinor: 20_000,
        destPortId: "stickney",
        remoteUnitBidMinor: 30_000,
        includeConsumableFill: true,
      }),
    ).toEqual([
      "+ship/order buy metals 10 max=210 short=hold",
      "+ship/order buy propellant fill short=partial",
      "+ship/order buy provisions fill short=partial",
      "+ship/order depart stickney",
      "+ship/order sell metals all min=270 short=partial",
    ]);
  });

  it("Wave J: parses verbatim +bay, +core, +core/offers, +credit, and +license server outputs", () => {
    // 1. +bay report with sections, magazines, full-service quote, and active bay order
    let bayLines: string[] = [];
    for (const raw of [
      "Salt Moth (#99) stands in a workshop.",
      "  Condition: operational.",
      "    hull_front                   damaged       40/100",
      "      autocannon_30mm            nominal 120/200 rounds",
      "      drive_core                 damaged",
      "  all                                 120.00cr  4h00",
      "  Your right: title (everything).",
      "  Order 5: workshop for 120.00cr, open, done in 3h30.",
    ]) {
      bayLines = foldBayLines(bayLines, raw) ?? bayLines;
    }
    const bay = parseBayLines(bayLines);
    expect(bay.hasReport).toBe(true);
    expect(bay.hullName).toBe("Salt Moth");
    expect(bay.hullRef).toBe("#99");
    expect(bay.conditionState).toBe("operational");
    expect(bay.sections).toHaveLength(1);
    expect(bay.sections[0]?.pct).toBe(40);
    expect(bay.components).toHaveLength(2);
    expect(bay.components[0]?.ammoCurrent).toBe(120);
    expect(bay.components[0]?.ammoMax).toBe(200);
    expect(bay.hasDamage).toBe(true);
    expect(bay.hasShortAmmo).toBe(true);
    expect(bay.allQuoteCost).toBe("120.00cr");
    expect(bay.activeOrderSeq).toBe(5);
    expect(bay.activeOrderStatus).toBe("open");

    // 2. +core & +core/offers
    let coreLines: string[] = [];
    for (const raw of [
      "The Stickney Fitting Shop stands at Berth Gallery.",
      "In your hands: Governed Core #412, a governed Class II core.",
      "A governed Class I core: 1800.00cr, made in 12 IC hours from a certified die.",
      "Core #510 (with Dray): Maren to Pilot, 2400.00cr; 14 days left to accept it.",
    ]) {
      coreLines = foldCoreLines(coreLines, raw) ?? coreLines;
    }
    const core = parseCoreLines(coreLines);
    expect(core.hasData).toBe(true);
    expect(core.shopName).toBe("Stickney Fitting Shop");
    expect(core.shopLocation).toBe("Berth Gallery");
    expect(core.buyPreview?.coreClass).toBe("I");
    expect(core.buyPreview?.priceText).toBe("1800.00cr");
    expect(core.coresInHand).toHaveLength(1);
    expect(core.coresInHand[0]?.coreRef).toBe("#412");
    expect(core.offers).toHaveLength(1);
    expect(core.offers[0]?.acceptCommand).toBe("+core/accept #510=go");

    // 3. +credit & +license
    let acctLines: string[] = [];
    for (const raw of [
      "Credit: 3200.00cr posted, 400.00cr held, 2800.00cr available.",
      "Your prospecting license from the Freeport Registry, account #77: in force until Day 210 (94 IC days left), then 28 IC days' grace.",
    ]) {
      acctLines = foldAccountStandingLines(acctLines, raw) ?? acctLines;
    }
    const standing = parseAccountStandingLines(acctLines);
    expect(standing.credit?.hasAccount).toBe(true);
    expect(standing.credit?.availableText).toBe("2800.00cr");
    expect(standing.credit?.heldText).toBe("400.00cr");
    expect(standing.license?.state).toBe("active");
    expect(standing.license?.daysLeft).toBe(94);
    expect(standing.license?.badgeLabel).toBe("Active · 94d left");
  });

  it("Wave K: parses verbatim +sortie plans, active roster, preflight lights, operation flights, and pilot medical condition", () => {
    let lines: string[] = [];
    for (const raw of [
      "Draft 4, revision 2, organizer #12 — +sortie/plan 12:4",
      "Discard: +sortie/discard 4:2",
      "Work point: cell 120,84. An NPC commander advances the detachment there if the cell is on the site.",
      "Prepared detachment for draft 4, activation revision 3 (source draft revision 2, duty Mining).",
      "Slot 1: unit #201 — player #12.",
      "Slot 2: unit #202 — NPC #802.",
      "Arrange NPC station: +sortie/seat 4:3=2",
      "Launch preflight for draft 4, activation revision 3 (accepted draft revision 2, Mining).",
      "Accepted unit/person reservations intact: yes.",
      "Carrier surface berth: Freeport Commons; Pad Ramp A.",
      "Slot 1: unit #201; operator #12.",
      "  Unit currently aboard selected carrier: yes.",
      "  Your Deploy authority: allowed now.",
      "  Operator OperateCrew authority: allowed now.",
      "  Unit condition: nominal; power yes; control yes; self movement yes; weapons yes.",
      "  Player currently aboard selected carrier: yes; accepted physical helm station present: yes.",
      "Slot 2: unit #202; operator #802.",
      "  Unit currently aboard selected carrier: yes.",
      "  NPC personnel: aboard now; accepted contract and duty still match.",
    ]) {
      lines = foldSortieBoardLines(lines, raw) ?? lines;
    }
    const board = parseSortieBoardLines(lines);
    expect(board.hasData).toBe(true);
    expect(board.drafts).toHaveLength(1);
    expect(board.drafts[0]?.own?.activateMiningCommand).toBe("+sortie/activate 4:2=mining");
    expect(board.activeDraftId).toBe(4);
    expect(board.activationRev).toBe(3);
    expect(board.reservationsOk).toBe(true);
    expect(board.berthReady).toBe(true);
    expect(board.preflightCommand).toBe("+sortie/preflight 4:3");
    expect(board.launchAllCommand).toBe("+sortie/launch 4:3=all");
    expect(board.slots).toHaveLength(2);
    expect(board.slots[0]?.personnelOk).toBe(true);
    expect(board.slots[1]?.seatCommand).toBe("+sortie/seat 4:3=2");
    expect(board.slots[1]?.personnelOk).toBe(true);

    // Operation state with slot in field -> enables recover
    let opLines = foldSortieBoardLines(
      lines,
      "Open operation 12:4:3; accepted draft revision 2.\nSlot 1: unit #201 — last confirmed field; history: +sortie/history #201:1.",
    )!;
    const opBoard = parseSortieBoardLines(opLines);
    expect(opBoard.activeState).toBe("open_op");
    expect(opBoard.slots[0]?.flightPhase).toBe("field");
    expect(opBoard.slots[0]?.recoverCommand).toBe("+sortie/recover 12:4:3=1");
    expect(opBoard.endOperationCommand).toBe("+sortie/end 12:4:3");

    // B-035: another organizer's operation names that organizer, and offers only the slot's own act.
    const theirs = parseSortieBoardLines(foldSortieBoardLines(
      opLines,
      "Open operation 42:4:3; accepted draft revision 2.\nSlot 1: unit #301 — last confirmed field; history: +sortie/history #301:1.",
    )!);
    expect(theirs.slots[0]?.recoverCommand).toBe("+sortie/recover 42:4:3=1");
    expect(theirs.operationCommand).toBe("+sortie/operation 42:4:3");
    expect([theirs.endOperationCommand, theirs.launchAllCommand, theirs.preflightCommand]).toEqual([null, null, null]);
    expect(theirs.slots[0]?.launchCommand).toBeNull();

    // Pilot medical & condition parser
    const injured = parsePilotConditionLines(
      foldPilotConditionLines(
        [],
        "Crew: injured, at Ceres Freeport; under treatment at Ceres Freeport's medical room, fit again in about 2.5 IC h.",
      )!,
    );
    expect(injured.severity).toBe("injured");
    expect(injured.treatmentPort).toBe("Ceres Freeport");
    expect(injured.inMedicalRoom).toBe(true);
    expect(injured.treatmentHoursText).toBe("2.5 IC h");
    expect(injured.canRequestExtract).toBe(false);

    const stranded = parsePilotConditionLines(
      foldPilotConditionLines(
        [],
        "Crew: incapacitated, stranded on Ahuna Flank in #201; treatment begins at the next port you stand in.",
      )!,
    );
    expect(stranded.severity).toBe("incapacitated");
    expect(stranded.canRequestExtract).toBe(true);
    expect(stranded.needsPortForTreatment).toBe(true);
  });

  it("Wave M: parses verbatim +claim/list and +registry outputs into visual claims portfolio", () => {
    let lines: string[] = [];
    for (const raw of [
      "Your claims (1 of 2):",
      "  Ahuna Flank block C: term to Day 196; worked 40 of 40 t.",
      "The Freeport Registry's claims at Ahuna Flank:",
      "  Block C: Pilot; term to Day 196; epoch 1; carbon_ore; first reading Day 10; worked 40 of 40 t; uncontested.",
      "  Block D: the Pallas Syndicate's paper, contested.",
      "  12 open, 2 commons, unclaimed.",
    ]) {
      lines = foldMiningClaimsLines(lines, raw) ?? lines;
    }
    const portfolio = parseMiningClaimsLines(lines);
    expect(portfolio.hasData).toBe(true);
    expect(portfolio.claimsCount).toBe(1);
    expect(portfolio.claimsCap).toBe(2);
    expect(portfolio.claims).toHaveLength(1);
    expect(portfolio.claims[0]?.workedPct).toBe(100);
    expect(portfolio.claims[0]?.canRenew).toBe(true);
    expect(portfolio.claims[0]?.plotCommand).toBe("+ship/plan ahuna");
    expect(portfolio.claims[0]?.renewCommand).toBe("+claim/renew ahuna_flank C");
    expect(portfolio.registrySite).toBe("Ahuna Flank");
    expect(portfolio.registryBlocks).toHaveLength(2);
    expect(portfolio.registryOpenSummary).toBe("12 open · 2 commons");
  });

  it("Review PR 2: real server formats for escort <hull>, fines in grace, sailing plan, personal desk isolation, bay headers, and B-55 market guards", () => {
    // B-14: Escort take command substitutes active hull and never emits unresolved `<hull>`
    expect(resolveJobCommandWithHull("+escort/accept 42 with=<hull>", "#99")).toBe(
      "+escort/accept 42 with=#99",
    );
    expect(resolveJobCommandWithHull("+escort/accept 42 with=<hull>", null)).toBeNull();
    expect(resolveJobCommandWithHull("+escort/accept 42 with=<hull>", "<bad>")).toBeNull();

    // B-18: Real fine in grace line with `(about N real hours)` (`tacsim/src/port/record.rs:350`)
    const debts = parseDebtLines([
      "  Martian Republic: smuggling, proven by the Registry, 05-14 08:00 IC; fine #14 of 250.00cr, due; its grace runs to 06-14 08:00 IC (about 12 real hours) (+debts/pay 14).",
    ]);
    expect(debts.debts).toHaveLength(1);
    expect(debts.debts[0]).toMatchObject({
      id: "14",
      state: "due",
      amountText: "250.00cr",
      payCommand: "+debts/pay 14",
    });

    // B-19: Real sailing plan clear, no-plan, and resume replies (`tacsim/src/port/orders.rs`)
    let sLines: string[] = [];
    for (const raw of [
      "The Salt Moth's sailing plan (DR-01), revision 3: paused.",
      "  1. buy 10t metals — next, at Ceres Freeport",
      "The sailing plan runs again from order 1.",
    ]) {
      sLines = foldSailingOrderLines(sLines, raw) ?? sLines;
    }
    expect(parseSailingPlanLines(sLines).planState).toBe("running");

    sLines = foldSailingOrderLines(sLines, "The sailing plan is cleared.") ?? sLines;
    expect(parseSailingPlanLines(sLines).orders).toHaveLength(0);
    expect(parseSailingPlanLines(sLines).planState).toBe("empty");

    sLines = foldSailingOrderLines(sLines, "The Salt Moth's sailing plan (DR-01), revision 4: running.") ?? sLines;
    sLines = foldSailingOrderLines(sLines, "  1. depart stickney — next") ?? sLines;
    sLines = foldSailingOrderLines(sLines, "No sailing plan is filed for the Salt Moth.") ?? sLines;
    expect(parseSailingPlanLines(sLines).orders).toHaveLength(0);
    expect(parseSailingPlanLines(sLines).planState).toBe("empty");

    // B-20 & B-55: Personal market desk ignores other sellers' +market/list rows and withdraw preserves quote #id
    let mLines: string[] = [];
    expect(foldPersonalMarketLines(mLines, "#901 Metals — 50 × 200.00cr [ceres] at OtherSeller")).toBeNull();
    for (const raw of [
      "Your listings:",
      "#88 Metal Concentrate — 10 × 240.00cr [ceres] at Captain",
      "You hold 1 of the 12 listings a seller may.",
      "#88 5 × 200.00cr = 1000.00cr — open until 999999",
    ]) {
      mLines = foldPersonalMarketLines(mLines, raw) ?? mLines;
    }
    expect(foldPersonalMarketLines(mLines, "#902 Metals — 25 × 210.00cr [ceres] at OtherSeller")).toBeNull();
    mLines = foldPersonalMarketLines(mLines, "Withdrew #88; its goods are yours to use again.") ?? mLines;
    const desk = parsePersonalMarketLines(mLines);
    expect(desk.listings).toHaveLength(0);
    expect(desk.quotes).toHaveLength(1);
    expect(desk.quotes[0]!.quoteId).toBe("88");

    // B-42: `+sortie/crew` header must not overwrite active `+bay` report
    let bayLines: string[] = [];
    for (const raw of [
      "Salt Moth (#99) stands in a workshop.",
      "  Condition: operational.",
      "    hull_front damaged 40/100",
    ]) {
      bayLines = foldBayLines(bayLines, raw) ?? bayLines;
    }
    expect(foldBayLines(bayLines, "Salt Moth (#99) — crew slot 1: Pilot")).toBeNull();
    expect(parseBayLines(bayLines).sections).toHaveLength(1);

    // B-55: Exhausted remote bid (`bidQty: 0`) is never treated as unlimited arbitrage; `creditsMinor === 0` caps buy qty to 0
    const askRow = {
      listingId: 10,
      side: "ask" as const,
      goodId: "tacsim:metals",
      itemName: "Metals",
      vendorName: "Ceres House",
      venue: "ceres",
      quantity: 20,
      unit: "t",
      unitPriceMinor: 10_000,
      unitPriceText: "100.00cr",
      funded: true,
    };
    const stow = { ...emptyStowageSnapshot(), cargoMaxKg: 100_000, cargoMaxL: 100_000, propellantMaxKg: 80_000, provisionsMaxCrewDays: 120 };
    const arbs = computeBulletinArbitrageOpportunities({
      venue: "ceres",
      asks: [askRow],
      marketBulletins: {
        publishedIcDay: 10,
        publishedIcSecs: 864_000,
        ageIcHours: 1,
        cadence: "daily",
        byGood: {
          "tacsim:metals": [
            {
              venue: "stickney",
              portId: "stickney",
              portName: "Stickney Yards",
              bestBidMinor: 30_000,
              bestBidText: "300.00cr",
              bidQty: 0,
              bestAskMinor: null,
              bestAskText: null,
              askQty: 0,
              isCurrentPort: false,
            },
          ],
        },
      },
      goodsById: new Map(),
      stowage: stow,
      creditsMinor: 500_000,
    });
    expect(arbs).toHaveLength(0);

    const brokeQuick = computeSmartVendorQuickBuy(askRow, "metals", 5, false, new Map(), stow, 0);
    expect(brokeQuick.qty).toBe(0);
    expect(brokeQuick.affordableLimited).toBe(true);

    const fuelAsk = { ...askRow, listingId: 11, goodId: "tacsim:propellant", itemName: "Propellant" };
    const provAsk = { ...askRow, listingId: 12, goodId: "tacsim:provisions", itemName: "Provisions" };
    const brokeTurnaround = computeDockedTurnaroundPlan({
      asks: [fuelAsk, provAsk],
      goodsById: new Map(),
      stowage: stow,
      creditsMinor: 0,
      targetFuelTonnes: 10,
      targetStoresDays: 10,
    });
    expect(brokeTurnaround.canBuyAll).toBe(false);
    expect(brokeTurnaround.fuel.buyQty).toBe(0);

    const brokeTopUps = computeRouteSupplyTopUps(
      [{ venue: "stickney", body: "phobos", to: "Stickney", loaded: { burn_t: 10, crew_days: 10 } }],
      [fuelAsk, provAsk],
      new Map(),
      stow,
      0,
      "stickney",
    );
    expect(brokeTopUps).toBeNull();
  });

  it("Review LQ-NR PR 1: server-authentic B-58 lot validation, B-63 bid_qty cap, B-64 order eligibility & pre-depart, B-65 real order rows, B-66 real haul subjects", () => {
    // B-58: Reject bare goods slugs, accept 16-hex lot IDs and #hull refs, and parse server usage notice
    expect(isValidPersonalPostTarget("metals")).toBe(false);
    expect(formatPersonalPostCommand("metals", 240, 7)).toBeNull();
    expect(isValidPersonalPostTarget("lot#0123456789abcdef")).toBe(true);
    expect(isValidPersonalPostTarget("0123456789abcdef")).toBe(true);
    expect(isValidPersonalPostTarget("#99")).toBe(true);
    expect(formatPersonalPostCommand("lot#0123456789abcdef", 240, 7)).toBe(
      "+market/post lot#0123456789abcdef price=24000 days=7",
    );
    const usageLines = foldPersonalMarketLines(
      [],
      "Usage: +market/post <lot|#object> price=<minor> [days=<N>] [to=<who>]",
    );
    expect(usageLines).not.toBeNull();
    expect(parsePersonalMarketLines(usageLines!).notice).toContain("Usage: +market/post");

    // B-63: No live bulletin -> null (no hardcoded Stickney/Ceres fallback bids); with bid_qty=12, loadableQty is capped at 12
    const stow = {
      ...emptyStowageSnapshot(),
      cargoMaxKg: 100_000,
      cargoMaxL: 120_000,
      propellantMaxKg: 80_000,
      provisionsMaxCrewDays: 120,
    };
    const oreAsk = {
      listingId: 701,
      side: "ask" as const,
      goodId: "tacsim:strategic_ore",
      itemName: "strategic ore, run-of-mine",
      vendorName: "Exchange",
      venue: "ceres",
      quantity: 50,
      unit: "t",
      unitPriceMinor: 50_000,
      unitPriceText: "500.00cr",
      funded: true,
    };
    expect(
      findBestOutboundArbitrageForPort({
        destPort: "stickney",
        asks: [oreAsk],
        marketBulletins: null,
        goodsById: new Map(),
        stowage: stow,
        creditsMinor: 5_000_000,
      }),
    ).toBeNull();
    const capped = findBestOutboundArbitrageForPort({
      destPort: "stickney",
      asks: [oreAsk],
      marketBulletins: {
        publishedIcDay: 45,
        publishedIcSecs: 3_888_000,
        ageIcHours: 1,
        cadence: "daily",
        byGood: {
          strategic_ore: [
            {
              venue: "stickney",
              portId: "stickney",
              portName: "Stickney Yards",
              bestBidMinor: 70_000,
              bestBidText: "700.00cr",
              bidQty: 12,
              bestAskMinor: null,
              bestAskText: null,
              askQty: 0,
              isCurrentPort: false,
            },
          ],
        },
      },
      goodsById: new Map(),
      stowage: stow,
      creditsMinor: 5_000_000,
    });
    expect(capped).not.toBeNull();
    expect(capped!.loadableQty).toBe(12);
    expect(capped!.destBidQty).toBe(12);
    expect(capped!.totalCostMinor).toBe(600_000);
    expect(capped!.buyCommand).toBe("+market/buy #701=12 go max=600000");

    // B-64: Parts/kits rejected from standing orders & round-trip loops; preDepartPortId prepends depart leg
    expect(isStandingOrderEligibleGood("tacsim.part.weapon.cannon_105")).toBe(false);
    expect(isStandingOrderEligibleGood("tacsim.hull_kit.dray")).toBe(false);
    expect(
      buildArbitrageLoopCommands({
        goodSlug: "tacsim.part.weapon.cannon_105",
        quantity: 2,
        askUnitPriceMinor: 10_000,
        destPortId: "stickney",
        remoteUnitBidMinor: 20_000,
      }),
    ).toEqual([]);
    const withPreDepart = buildArbitrageLoopCommands({
      goodSlug: "industrial_parts",
      quantity: 10,
      askUnitPriceMinor: 20_000,
      destPortId: "ceres",
      remoteUnitBidMinor: 32_000,
      preDepartPortId: "stickney",
    });
    expect(withPreDepart[0]).toBe("+ship/order depart stickney");
    expect(withPreDepart[1]).toMatch(/^\+ship\/order buy industrial_parts 10/);
    expect(
      computeBestRoundTripBulletinLoops([
        {
          goodSlug: "tacsim.part.weapon.cannon_105",
          goodLabel: "105mm Cannon",
          buyPortId: "ceres",
          buyPortName: "Ceres Freeport",
          buyAskMinor: 10_000,
          buyAskQty: 5,
          isBuyAtCurrentPort: true,
          sellPortId: "stickney",
          sellPortName: "Stickney Yards",
          sellBidMinor: 25_000,
          sellBidQty: 5,
          unitSpreadMinor: 15_000,
          roiPct: 150,
          bookDepthQty: 5,
          holdLoadQty: 5,
          estLoadProfitMinor: 75_000,
        },
        {
          goodSlug: "metals",
          goodLabel: "Metals",
          buyPortId: "stickney",
          buyPortName: "Stickney Yards",
          buyAskMinor: 10_000,
          buyAskQty: 10,
          isBuyAtCurrentPort: false,
          sellPortId: "ceres",
          sellPortName: "Ceres Freeport",
          sellBidMinor: 20_000,
          sellBidQty: 10,
          unitSpreadMinor: 10_000,
          roiPct: 100,
          bookDepthQty: 10,
          holdLoadQty: 10,
          estLoadProfitMinor: 100_000,
        },
      ]),
    ).toHaveLength(0);

    // B-65: Server-rendered +ship/orders rows with comma labels & `depart for <Venue Name> now`
    const realOrders = [
      { summary: "buy metal concentrate, 20 t, not over 200.00cr/t" },
      { summary: "depart for Stickney Yards now" },
      { summary: "sell metal concentrate, all, not under 250.00cr/t" },
      { summary: "buy yard fittings, crated, 10 t" },
      { summary: "depart for Ceres Freeport daily at 08:00 UTC" },
      { summary: "sell yard fittings, crated, all" },
    ];
    const planPnl = evaluateSailingPlanPnl(
      realOrders,
      {
        venueId: "ceres",
        hullPort: "ceres",
        asks: [],
        bids: [],
        marketBulletins: {
          publishedIcDay: 45,
          publishedIcSecs: 3_888_000,
          ageIcHours: 1,
          cadence: "daily",
          byGood: {
            metals: [
              { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestAskMinor: 18_000, bestAskText: "180.00cr", askQty: 50, bestBidMinor: null, bestBidText: null, bidQty: 0, isCurrentPort: true },
              { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestAskMinor: null, bestAskText: null, askQty: 0, bestBidMinor: 29_000, bestBidText: "290.00cr", bidQty: 50, isCurrentPort: false },
            ],
            industrial_parts: [
              { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestAskMinor: 30_000, bestAskText: "300.00cr", askQty: 20, bestBidMinor: null, bestBidText: null, bidQty: 0, isCurrentPort: false },
              { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestAskMinor: null, bestAskText: null, askQty: 0, bestBidMinor: 42_000, bestBidText: "420.00cr", bidQty: 20, isCurrentPort: true },
            ],
          },
        },
      },
      stow,
    );
    expect(planPnl).not.toBeNull();
    expect(planPnl!.buyLegs).toBe(2);
    expect(planPnl!.sellLegs).toBe(2);
    expect(planPnl!.departLegs).toBe(2);
    expect(planPnl!.estBuyOutlayMinor).toBe(660_000);
    expect(planPnl!.estSellRevenueMinor).toBe(1_000_000);
    expect(planPnl!.estNetMarginMinor).toBe(340_000);
    expect(resolveSailingPlanTerminalPortId(realOrders, "ceres")).toBe("ceres");

    // B-66: Real venue table (all 6 ports + 7 sites, no bogus non-venues) + unit-count-to-mass conversion
    expect(normalizeJobPortToken("Aitken Highport")?.id).toBe("luna");
    expect(normalizeJobPortToken("Voltaire Anchorage")?.id).toBe("deimos");
    expect(normalizeJobPortToken("Isidis Concession")?.id).toBe("isidis");
    expect(normalizeJobPortToken("Ligeia Terminal")?.id).toBe("titan");
    expect(normalizeJobPortToken("Vesta")).toBeNull();
    expect(normalizeJobPortToken("Kirkwood")).toBeNull();
    const parsedHauls = parseJobBoardLines([
      "Haul: carry 500 voyage provisions to Voltaire Anchorage (duty 5%). Pays 1,200.00cr, bond 400.00cr.",
      "  3d left; posted by Station. Take it: +haul/take 11 go",
      "Haul: carry 10 yard fittings, crated to Aitken Highport [OP]. Pays 3,000.00cr, bond 900.00cr.",
      "  5d left; posted by Guild. Take it: +haul/take 12 go",
    ]);
    const rankedHauls = evaluateAndRankJobBoardCards({
      cards: parsedHauls,
      selectedDestPort: "deimos",
      bestCargoDestPort: null,
      freeHoldTonnes: 8,
      hasHoldCapacity: true,
      availCreditsMinor: 100_000,
    });
    expect(rankedHauls.cards[0]!.economics.destinationPortId).toBe("deimos");
    expect(rankedHauls.cards[0]!.economics.haulTonnes).toBe(2);
    expect(rankedHauls.cards[0]!.economics.payPerTonneCr).toBe(600);
    expect(rankedHauls.cards[0]!.economics.fitsHold).toBe(true);
    expect(rankedHauls.cards[1]!.economics.destinationPortId).toBe("luna");
    expect(rankedHauls.cards[1]!.economics.haulTonnes).toBe(10);
    expect(rankedHauls.cards[1]!.economics.fitsHold).toBe(false);
  });

  it("Review T-14 / B-150 / B-172: SequentialBatchDispatcher ignores pre-Queued lines & Queued., advances on Done., aborts on refusal, chains onComplete, and recovers on watchdog timeout", () => {
    vi.useFakeTimers();
    try {
      const sent: string[] = [];
      let completedCount = 0;
      const aborts: Array<{ reason: string; dropped: number }> = [];
      const disp = new SequentialBatchDispatcher(500);

      // 1. Authoritative commands hold through handler info + "Queued." and advance on "Done."
      disp.enqueue(
        ["+market/sell 801=all", "+market/sell 802=all"],
        (cmd) => sent.push(cmd),
        () => {
          completedCount += 1;
        },
        (reason, dropped) => aborts.push({ reason, dropped }),
      );
      expect(sent).toEqual(["+market/sell 801=all"]);
      expect(disp.isInFlight).toBe(true);

      // Local echo & room speech & synchronous handler info do NOT advance
      expect(disp.observeServerLine("> +market/sell 801=all")).toBe("ignored");
      expect(disp.observeServerLine("Mitya arrives from the concourse.")).toBe("ignored");
      expect(disp.observeServerLine("Selling 10 metals into listing #801.")).toBe("ignored");
      expect(disp.observeServerLine("Queued.")).toBe("queued");
      expect(sent).toEqual(["+market/sell 801=all"]);

      // Re-entrant enqueue preserves both onComplete callbacks
      disp.enqueue(["+market/sell 803=all"], (cmd) => sent.push(cmd), () => {
        completedCount += 1;
      });
      expect(disp.pendingCount).toBe(2);

      // "Done." commits cmd 0 and dispatches cmd 1
      expect(disp.observeServerLine("Done.")).toBe("advanced");
      expect(sent).toEqual(["+market/sell 801=all", "+market/sell 802=all"]);

      // Server refusal aborts remaining cmd 2 instead of firing blindly
      expect(
        disp.observeServerLine("Insufficient stock to cover listing #802.", false),
      ).toBe("aborted");
      expect(disp.isInFlight).toBe(false);
      expect(disp.pendingCount).toBe(0);
      expect(aborts).toEqual([
        { reason: "Insufficient stock to cover listing #802.", dropped: 1 },
      ]);
      expect(completedCount).toBe(0);

      // 2. Clean 2-step completion invokes chained onComplete callbacks
      sent.length = 0;
      disp.enqueue(["+market/buy #42=10 go max=1000", "+market/buy #44=3 go max=300"], (c) => sent.push(c), () => {
        completedCount += 1;
      });
      expect(disp.observeServerLine("Queued.")).toBe("queued");
      expect(disp.observeServerLine("Done.")).toBe("advanced");
      expect(disp.observeServerLine("Queued.")).toBe("queued");
      expect(disp.observeServerLine("Done.")).toBe("completed");
      expect(sent).toEqual(["+market/buy #42=10 go max=1000", "+market/buy #44=3 go max=300"]);
      expect(completedCount).toBe(1);

      // 3. Watchdog timeout releases wedged #inFlight
      sent.length = 0;
      aborts.length = 0;
      disp.enqueue(
        ["+claim/renew commons A go", "+claim/renew commons B go"],
        (c) => sent.push(c),
        undefined,
        (reason, dropped) => aborts.push({ reason, dropped }),
      );
      expect(disp.isInFlight).toBe(true);
      vi.advanceTimersByTime(600);
      expect(disp.isInFlight).toBe(false);
      expect(disp.pendingCount).toBe(0);
      expect(aborts).toHaveLength(1);
      expect(aborts[0]!.dropped).toBe(1);
    } finally {
      vi.useRealTimers();
    }
  });

  it("Review PR 3 / T-22: Waves NS-NU alignment (B-156..B-159, B-173..B-180)", () => {
    // 1. B-156 + B-173 + B-179 + B-180: +yard dotted tacsim.part.* shortfalls, AwaitingDelivery cancel lock,
    //    fresh header reset + latest-wins dedup, and single-L "canceled" phase
    const board = parseIndustryOrderLines([
      "The works here: 2 slots, 1 free.",
      "  Order 5: metals x1, running, 1 of 10 work units.",
      "The yard here: 2 slots, 0 free.",
      "  Order 9: dray x1, booked, short 1 tacsim.part.plant.hauler_mk1, 2 tacsim.part.sensor.lidar_s1.",
      "  Order 10: dray x1, done, delivering.",
      "  Order 11: dray x1, canceled.",
    ]);
    expect(board.facilityKind).toBe("yard");
    expect(board.orders).toHaveLength(3); // works Order 5 cleared on fresh yard header (B-179)
    expect(board.orders[0]!.shortfalls).toEqual([
      { goodSlug: "tacsim.part.plant.hauler_mk1", requiredQty: 1 },
      { goodSlug: "tacsim.part.sensor.lidar_s1", requiredQty: 2 },
    ]);
    expect(isIndustryOrderCancelPastHalf(board.orders[1]!)).toBe(true); // B-173 done, delivering
    expect(board.orders[2]!.phase).toBe("closed"); // B-180 single-L canceled

    // B-178 + B-180: shortfalls[0] missing ask does NOT steal shortfalls[1]'s price; ask depth caps buyable qty;
    //                hasKnownBalance=false does NOT disable Pay Bill at 0cr, hasKnownBalance=true DOES
    const yardOrder = board.orders[0]!;
    const auditNoFirstAsk = auditIndustryOrder(
      yardOrder,
      [{ good: "tacsim.part.plant.hauler_mk1", qty: 1 }],
      [{ goodId: "tacsim.part.sensor.lidar_s1", unitPriceMinor: 50_000, quantity: 1 }],
      10_000,
      true,
    );
    expect(auditNoFirstAsk.deliveries[0]?.command).toBe("+yard/deliver 9=tacsim.part.plant.hauler_mk1 1");
    expect(auditNoFirstAsk.nextLineAskMinor).toBe(0); // B-178: did NOT steal shortfalls[1]!
    expect(auditNoFirstAsk.canAffordNextLine).toBe(true);
    expect(auditNoFirstAsk.fullBillAskMinor).toBe(50_000); // capped at qty 1 available, not qty 2

    const auditThinFirstAsk = auditIndustryOrder(
      parseIndustryOrderLines([
        "The works here: 2 slots, 1 free.",
        "  Order 21: fittings x1, booked, short 20 metals.",
      ]).orders[0]!,
      [],
      [{ goodId: "metals", unitPriceMinor: 20_000, quantity: 2 }],
      50_000, // affords 2t (40_000), would NOT afford 20t (400_000)
      true,
    );
    expect(auditThinFirstAsk.nextLineAskMinor).toBe(40_000);
    expect(auditThinFirstAsk.canAffordNextLine).toBe(true);

    const auditPreHydration = auditIndustryOrder(
      parseIndustryOrderLines([
        "The works here: 2 slots, 1 free.",
        "  Order 22: fittings x1, booked, short 5 metals.",
      ]).orders[0]!,
      [],
      [{ goodId: "metals", unitPriceMinor: 20_000, quantity: 10 }],
      0,
      false,
    );
    expect(auditPreHydration.canAffordNextLine).toBe(true);

    // 2. B-157 + B-158 + B-175 + B-176: 0cr known balance fails bond; Escort rejects hull name & missing hull excluded;
    //    Haul checks volume, ore stowage, provisions locker, and sub-tonne mass
    expect(resolveJobCommandWithHull("+escort/accept 4 with=<hull> go", "Slack Water")).toBeNull();
    expect(resolveJobCommandWithHull("+escort/accept 4 with=<hull> go", "#402")).toBe("+escort/accept 4 with=#402 go");

    const jobCards = parseJobBoardLines([
      "Haul: carry 40 30 mm AP rounds to Stickney Yards. Pays 200.00cr, bond 50.00cr.",
      "  3 IC days; posted by Armorer. Take it: +haul/accept 301",
      "Haul: carry 40 yard fittings, crated to Stickney Yards. Pays 4,000.00cr.",
      "  5 IC days; posted by Yard. Take it: +haul/accept 302",
      "Haul: carry 10 metal ore, run-of-mine to Ceres Freeport. Pays 900.00cr.",
      "  5 IC days; posted by Miner. Take it: +haul/accept 303",
      "Haul: carry 80 voyage provisions to Voltaire Anchorage. Pays 600.00cr.",
      "  3 IC days; posted by Station. Take it: +haul/accept 304",
      "Escort: escort Slack Water to Stickney Yards. Pays 1,500.00cr, bond 300.00cr.",
      "  4 IC days; posted by Captain. Take it: +escort/accept 305 with=<hull>",
    ]);
    const rankedZeroCr = evaluateAndRankJobBoardCards({
      cards: jobCards,
      freeHoldTonnes: 50,
      freeHoldKg: 50_000,
      freeHoldL: 60_000, // 40 industrial_parts = 92,000 L -> Over volume!
      freeStoresDays: 90, // 80 provisions -> Fits locker!
      hasHoldCapacity: true,
      hullClass: "Dray", // rejects stow.ore!
      activeHullRef: "", // missing hull -> Escort NOT takeable!
      availCreditsMinor: 0,
      hasKnownBalance: true,
    });
    const bySubject = (needle: string) => rankedZeroCr.cards.find((c) => c.card.subject.includes(needle))!;
    expect(bySubject("40 30 mm AP rounds").economics.fitsHold).toBe(true);
    expect(bySubject("40 30 mm AP rounds").economics.holdFitText).toContain("0.04/50t free"); // sub-tonne precision
    expect(bySubject("40 30 mm AP rounds").economics.affordsBond).toBe(false); // B-157 0cr known balance
    expect(bySubject("40 30 mm AP rounds").economics.isTakeable).toBe(false);
    expect(bySubject("40 yard fittings").economics.fitsHold).toBe(false); // B-176 packed volume
    expect(bySubject("40 yard fittings").economics.holdFitText).toContain("Over volume");
    expect(bySubject("10 metal ore").economics.fitsHold).toBe(false); // B-176 stow.ore on Dray
    expect(bySubject("10 metal ore").economics.holdFitText).toContain("Ore hold required");
    expect(bySubject("80 voyage provisions").economics.fitsHold).toBe(true); // B-176 provisions locker
    expect(bySubject("80 voyage provisions").economics.holdFitText).toBe("Fits locker (80/90d free)");
    expect(bySubject("escort Slack Water").economics.missingHull).toBe(true); // B-175
    expect(bySubject("escort Slack Water").economics.isTakeable).toBe(false);
    expect(rankedZeroCr.takeableCount).toBe(1); // ONLY the unbonded 80 voyage provisions haul!

    // 3. B-174: decodePortTradeFeed with ship: null yields hasAuthoritativeStowage=false & 0 cargoMaxKg
    const noShipTrade = decodePortTradeFeed(
      { enabled: true, venue: "ceres", credits_minor: 0, balance_text: "0.00cr", ship: null },
      new Map(),
      emptyPortTradeSnapshot(),
    );
    expect(noShipTrade.hasCreditBalance).toBe(true);
    expect(noShipTrade.hasAuthoritativeStowage).toBe(false);
    expect(noShipTrade.stowage.cargoMaxKg).toBe(0);

    // 4. B-159: 16-order sailing plan with 12 done/skipped + 4 pending has 12 remaining slots
    const mixedPlan = parseSailingPlanLines([
      "The Slack Water's sailing plan (DR-02), revision 12: running.",
      ...Array.from({ length: 12 }, (_, i) => `  ${i + 1}. stop — ${i % 2 === 0 ? "done" : "skipped"}`),
      ...Array.from({ length: 4 }, (_, i) => `  ${i + 13}. stop — ${i === 0 ? "next" : "pending"}`),
    ]);
    expect(mixedPlan.orders).toHaveLength(16);
    expect(mixedPlan.activeOrderCount).toBe(4);
    expect(mixedPlan.remainingSlots).toBe(12);
    expect(mixedPlan.isQueueFull).toBe(false);
  });

  it("Wave NX: formats buy bids, OTC/org asks, @inv lot ops, parses lot lineage, listing show, vendors, and bid withdrawal", () => {
    // 1. Upgraded Post Ask with private OTC, org seller, and venue override
    expect(
      formatPersonalPostCommand("lot#0123456789abcdef", 250, 14, "Vex", "house_kestrel", "stickney"),
    ).toBe("+market/post lot#0123456789abcdef price=25000 days=14 to=Vex as=house_kestrel market=stickney");

    // 2. Player Buy Bid (`+market/bid`) formatter
    expect(
      formatPersonalBidCommand("metal_ore", 20, 65, 202, 5, "#19", "ceres"),
    ).toBe("+market/bid tacsim:metal_ore qty=20 price=6500 into=202 days=5 to=#19 market=ceres");
    expect(formatPersonalBidCommand("metals", 0, 100, 202)).toBeNull();
    expect(formatPersonalBidCommand("metals", 5, 100, null)).toBeNull();

    // 3. Inventory lot operation formatters
    expect(formatInvLotsCommand(101, "tacsim:metals")).toBe("@inv/lots 101 metals");
    expect(formatInvLotInspectCommand("0123456789abcdef")).toBe("@inv/lot lot#0123456789abcdef");
    expect(formatInvSplitCommand("lot#0123456789abcdef", 4)).toBe("@inv/split lot#0123456789abcdef=4");
    expect(formatInvMergeCommand(["lot#0123456789abcdef", "fedcba9876543210"])).toBe(
      "@inv/merge lot#0123456789abcdef,lot#fedcba9876543210",
    );
    expect(formatInvDissolveCommand("lot#0123456789abcdef")).toBe("@inv/dissolve lot#0123456789abcdef");
    expect(formatInvCrystallizeCommand(101, "metals", 6, 80)).toBe("@inv/crystallize 101/metals=6/80");
    expect(formatInvCrystallizeCommand(101, "metals", 6, 0)).toBe("@inv/crystallize 101/metals=6");

    // 4. Lot Inspector fold & parse (including continuation + @inv/lot lineage)
    let lotAcc: string[] = [];
    for (const line of [
      "Lots at vault#101:",
      "  lot#0123456789abcdef — 10 metals (grade 75)",
      "  lot#fedcba9876543210 — 4 metals (grade 75)",
      "  … 64 records visited and more remain; continue with @inv/lots 101 after=cursor99",
      "lot#0123456789abcdef — 10 metals (grade 75) at vault#101, lineage depth 2",
      "  origin: tacsim/extract/abcd1234",
    ]) {
      const next = foldInventoryLotsLines(lotAcc, line);
      if (next) lotAcc = next;
    }
    const parsedLots = parseInventoryLotsLines(lotAcc);
    expect(parsedLots.vaultId).toBe(101);
    expect(parsedLots.lots).toHaveLength(2);
    expect(parsedLots.continuationCmd).toBe("@inv/lots 101 after=cursor99");
    expect(parsedLots.inspectedDetail?.lineageDepth).toBe(2);
    expect(parsedLots.inspectedDetail?.lineageLines).toEqual(["origin: tacsim/extract/abcd1234"]);

    // 5. Listing detail (`+market/show`) & Vendor directory (`+market/vendors`) fold & parse
    let dirAcc: string[] = [];
    for (const line of [
      "#77 Refined Metals — wanted 25 × 240.00cr [ceres] at Occator Smelter (private offer)",
      "  supply: a standing bid, escrowed; the bidder buys this",
      "#12 Occator Smelter — ceres",
      "#15 Stickney Yard Factor — stickney",
    ]) {
      const next = foldMarketDirectoryLines(dirAcc, line);
      if (next) dirAcc = next;
    }
    const parsedDir = parseMarketDirectoryLines(dirAcc);
    expect(parsedDir.listingDetail?.side).toBe("bid");
    expect(parsedDir.listingDetail?.isPrivate).toBe(true);
    expect(parsedDir.listingDetail?.shopName).toBe("Occator Smelter");
    expect(parsedDir.listingDetail?.supplyText).toBe("a standing bid, escrowed; the bidder buys this");
    expect(parsedDir.vendors).toHaveLength(2);
    expect(parsedDir.vendors[1]?.name).toBe("Stickney Yard Factor");

    // 6. Bid withdrawal pruning ("Withdrew bid #901; what it still held is yours again.") & org/private tags
    let pmAcc: string[] = [];
    for (const line of [
      "Your listings:",
      "#901 Refined Metals — wanted 10 × 200.00cr [ceres] (private offer)",
      "You hold 1 of the 8 listings a seller may.",
      "Listed as House Kestrel:",
      "#902 Structural Alloys — 5 × 420.00cr [stickney]",
    ]) {
      const next = foldPersonalMarketLines(pmAcc, line);
      if (next) pmAcc = next;
    }
    const beforeWithdraw = parsePersonalMarketLines(pmAcc);
    expect(beforeWithdraw.listings).toHaveLength(2);
    expect(beforeWithdraw.listings[0]?.isPrivate).toBe(true);
    expect(beforeWithdraw.listings[1]?.orgLabel).toBe("House Kestrel");
    const afterWithdrawAcc = foldPersonalMarketLines(
      pmAcc,
      "Withdrew bid #901; what it still held is yours again.",
    );
    expect(afterWithdrawAcc).not.toBeNull();
    const afterWithdraw = parsePersonalMarketLines(afterWithdrawAcc!);
    expect(afterWithdraw.listings.map((l) => l.listingId)).toEqual(["902"]);
  });

  it("Wave NY: expands HISTORY_GOODS with raw ores & munitions, supports multi-venue history/jobs, remote quotes, and route+refining arbitrage economics", () => {
    // 1. All 4 raw ores & 7 munitions are in HISTORY_GOODS (and pinned against market/goods.json by existing test)
    const codes = new Set(HISTORY_GOODS.map((g) => g.code));
    for (const expected of [
      "metal_ore",
      "ice_ore",
      "carbon_ore",
      "strategic_ore",
      "ammo_ap_30",
      "ammo_he_105",
      "ammo_ball_762",
      "ammo_missile",
      "pd_box",
      "spinal_round",
      "torpedo",
    ]) {
      expect(codes.has(expected), `HISTORY_GOODS missing ${expected}`).toBe(true);
    }

    // 2. Multi-venue history, multi-venue jobs (incl. crew), & remote quote formatters
    expect(formatMarketHistoryCommand("metal_ore", "stickney")).toBe("+market/history tacsim:metal_ore market=stickney");
    expect(formatMarketHistoryCommand("torpedo")).toBe("+market/history tacsim:torpedo");
    expect(formatMarketJobsCommand("crew", "ceres")).toBe("+market/jobs crew market=ceres");
    expect(formatMarketJobsCommand("all", "stickney")).toBe("+market/jobs market=stickney");
    expect(formatMarketJobsCommand("haul", "")).toBe("+market/jobs haul");
    expect(formatMarketQuoteCommand(42, 5, true)).toBe("+market/quote 42=5 remote");
    expect(formatMarketQuoteCommand(42, null, true)).toBe("+market/quote 42 remote");
  });

  it("Wave NZ: formats governed core buy-back (=go), private offers (centicredits), withdraw, and parses end-user/sell/offer lifecycle", () => {
    expect(formatCoreSellCommand("#512", false)).toBe("+core/sell #512");
    expect(formatCoreSellCommand("#512", true)).toBe("+core/sell #512=go");
    expect(formatCoreOfferCommand("#512", "Maren", 12500.5)).toBe("+core/offer #512=Maren price=1250050");
    expect(formatCoreOfferCommand("#42", "Maren", 0)).toBe("");
    expect(formatCoreOfferWithdrawCommand("512")).toBe("+core/offer #512=withdraw");
    expect(formatCoreOfferWithdrawCommand("#512")).toBe("+core/offer #512=withdraw");

    let coreLines: string[] = [];
    for (const raw of [
      "The Fitting Shop stands at Stickney Yards.",
      "In your hands: Core #512, a governed Class II core.",
      "The Registry does not list you as a Class III end user. +enduser/apply registers you: 2500.00cr, once.",
      "The fitting shop pays 4200.00cr for core #512 and takes its title. To sell it, type: +core/sell #512=go",
      "Core #512: Pilot to Maren, 5500.00cr; 28 days left to accept it.",
    ]) {
      coreLines = foldCoreLines(coreLines, raw) ?? coreLines;
    }
    const parsed = parseCoreLines(coreLines);
    expect(parsed.hasData).toBe(true);
    expect(parsed.endUserStatus?.state).toBe("unlisted");
    expect(parsed.endUserStatus?.feeText).toBe("2500.00cr");
    expect(parsed.sellQuote).toEqual({
      coreId: "512",
      priceText: "4200.00cr",
      confirmCommand: "+core/sell #512=go",
    });
    expect(parsed.offers).toHaveLength(1);
    expect(parsed.offers[0]?.withdrawCommand).toBe("+core/offer #512=withdraw");

    // Registration preview -> registered -> offer withdrawal -> buy-back submission updates state cleanly.
    coreLines =
      foldCoreLines(
        coreLines,
        "The Registry registers you as a Class III end user for 2500.00cr, once. To register, type: +enduser/apply go",
      ) ?? coreLines;
    expect(parseCoreLines(coreLines).endUserStatus?.state).toBe("preview");

    coreLines =
      foldCoreLines(
        coreLines,
        "The Registry lists you as a Class III end user: 2500.00cr paid, account #901.",
      ) ?? coreLines;
    const regParsed = parseCoreLines(coreLines);
    expect(regParsed.endUserStatus?.state).toBe("registered");
    expect(regParsed.endUserStatus?.accountId).toBe("901");

    coreLines =
      foldCoreLines(coreLines, "Your offer of core #512 is withdrawn.") ?? coreLines;
    const afterWd = parseCoreLines(coreLines);
    expect(afterWd.offers).toHaveLength(0);
    expect(afterWd.offerStatusNotice).toContain("withdrawn");

    coreLines =
      foldCoreLines(coreLines, "You hand core #512 across the counter.") ?? coreLines;
    const afterSell = parseCoreLines(coreLines);
    expect(afterSell.coresInHand).toHaveLength(0);
    expect(afterSell.sellQuote).toBeNull();
  });

  it("Wave OA: formats all 10 +salvage/* legal recovery & dealership verbs and parses claims, black-box inspect, and restored hulls", () => {
    expect(formatSalvageClaimCommand("801", false)).toBe("+salvage/claim #801");
    expect(formatSalvageClaimCommand("#801", true)).toBe("+salvage/claim #801 go");
    expect(formatSalvageContestCommand("801", "", false)).toBe("+salvage/contest #801");
    expect(formatSalvageContestCommand("#801", "procedure", true)).toBe("+salvage/contest #801=procedure go");
    expect(formatSalvageContestCommand("801", "right", false)).toBe("+salvage/contest #801=right");
    expect(formatSalvageInspectCommand("801")).toBe("+salvage/inspect #801");
    expect(formatSalvageReportCommand("#801", "Maren", true)).toBe("+salvage/report #801=Maren go");
    expect(formatSalvageRegistryLogCommand("occator", "#801")).toBe("+salvage/report occator=#801 registry");
    expect(formatSalvageRegistryLogCommand("occator")).toBe("+salvage/report occator registry");
    expect(formatSalvageAuthorizeCommand("801", "Maren", 1800000000, true)).toBe(
      "+salvage/authorize #801=Maren until=1800000000 go",
    );
    expect(formatSalvageAuthorizeCommand("occator/A1", "Maren", null, false)).toBe(
      "+salvage/authorize occator/A1=Maren",
    );
    expect(formatSalvageAskConsentCommand("occator/A1", true)).toBe("+salvage/ask occator/A1 go");
    expect(formatSalvageAskConsentCommand("invalid_no_slash", true)).toBe("");
    expect(formatSalvageRefuseConsentCommand("occator/A1", "Vex", true)).toBe(
      "+salvage/refuse occator/A1=Vex go",
    );
    expect(formatSalvageRetrieveCommand("801", "ceres", 450, true)).toBe(
      "+salvage/retrieve #801=ceres fee=450 go",
    );
    expect(formatSalvageRetrieveCommand("#801", "", null, false)).toBe("+salvage/retrieve #801");
    expect(formatSalvageBuyCommand("904", false)).toBe("+salvage/buy #904");
    expect(formatSalvageBuyCommand("#904", true)).toBe("+salvage/buy #904 go");

    let lines: string[] = [];
    for (const raw of [
      "#801 the Dust Devil — recovered at Occator Crater, in the Slack Water's bay; a claim owed; custodian, you hold evidence.",
      "#802 the Iron Moth — recovered at Ceres Halo, in the Red Kite's bay; filed as contract #44, its window closing in 12 days, 1 contest(s); answers for the title.",
      "Hulls for sale by the recovery houses:\n  #904  Dray-P, restored by Tycho Mutual at Ceres Freeport: 18500.00cr.",
      "You read the Dust Devil's black box: 04-12 08:15 disabled by overload. What you read is your evidence of its recovery.",
      "Tycho Mutual sells the Dray-P, berthed in its workshop at Ceres Freeport, for 18500.00cr. Her title passes to you at the next settlement; she stays berthed until you stow her. Add go to buy her.",
    ]) {
      lines = foldSalvageDeskLines(lines, raw) ?? lines;
    }

    const desk = parseSalvageDeskLines(lines);
    expect(desk.hasData).toBe(true);
    expect(desk.claims).toHaveLength(2);
    expect(desk.claims[0]).toMatchObject({
      hullId: "801",
      hullRef: "#801",
      hullName: "Dust Devil",
      site: "Occator Crater",
      carrier: "Slack Water",
      claimStage: "owed",
      isCustodian: true,
      holdsEvidence: true,
    });
    // A custodian with no other role may file too: the row's full stop is not part of the role.
    const only = parseSalvageDeskLines(["#31 the Wren — recovered at Occator Rim, in the Starling's bay; a claim owed; custodian."]);
    expect(only.claims[0]?.isCustodian).toBe(true);
    expect(desk.claims[1]).toMatchObject({
      hullId: "802",
      claimStage: "filed",
      contractId: "44",
      contestCount: 1,
      answersForTitle: true,
    });
    expect(desk.forSaleHulls).toHaveLength(1);
    expect(desk.forSaleHulls[0]).toMatchObject({
      hullId: "904",
      hullName: "Dray-P",
      house: "Tycho Mutual",
      port: "Ceres Freeport",
      priceText: "18500.00cr",
      buyCommand: "+salvage/buy #904 go",
    });
    expect(desk.blackBoxReadout?.hullName).toBe("Dust Devil");
    expect(desk.buyPreview?.priceText).toBe("18500.00cr");

    // Empty stock notice clears previous listings cleanly.
    lines = foldSalvageDeskLines(lines, "No recovery house has a hull for sale.") ?? lines;
    const afterEmpty = parseSalvageDeskLines(lines);
    expect(afterEmpty.noForSale).toBe(true);
    expect(afterEmpty.forSaleHulls).toHaveLength(0);
    expect(afterEmpty.claims).toHaveLength(2);
  });

  it("Wave OB: formats stealth sounding, targeted mining, custom route plans, mind-sealed launch, field recovery & claim contestation", () => {
    expect(formatSurfaceQuietSoundCommand(2, false)).toBe("+tv/2 sound quiet");
    expect(formatSurfaceQuietSoundCommand(2, true)).toBe("+tv/2 sound quiet go");
    expect(formatSurfaceQuietAlertsCommand(true)).toBe("+tv/quiet on");
    expect(formatSurfaceQuietAlertsCommand(false)).toBe("+tv/quiet off");
    expect(formatSurfaceTargetedMineCommand(1, "metals", 4, true)).toBe("+tv/1 mine metals 4 go");
    expect(formatSurfaceTargetedMineCommand(1, "auto", 12, false)).toBe("+tv/1 mine 8");
    expect(formatSurfaceRoutePlanCommand(2, ["c117", "C118", "c117", "b"], "volatiles", true)).toBe(
      "+tv/2 plan C117,C118,B family=volatiles go",
    );
    expect(formatSurfaceRoutePlanCommand(1, [], "metals", true)).toBe("");
    // B-130: the server takes blocks and pockets, and one field name would sink the whole plan.
    expect(formatSurfaceRoutePlanCommand(1, ["C117", "C-NW"], "auto", true)).toBe("+tv/1 plan C117 go");
    expect(formatSurfaceRoutePlanCommand(1, ["C-NW"], "auto", true)).toBe("");
    expect(formatSurfacePlanShowCommand(3)).toBe("+tv/3 plan show");
    expect(formatSurfaceMindLaunchCommand(1, "filed:kestrel_1", "house_kestrel", true)).toBe(
      "+tv/1 launch mind=filed:kestrel_1 org=house_kestrel go",
    );
    expect(formatSurfaceMindLaunchCommand(1, "draft:prospector_v2", "", false)).toBe(
      "+tv/1 launch mind=draft:prospector_v2",
    );
    expect(formatSurfacePostureCommand(2, "guard")).toBe("+tv/2 posture guard");
    expect(formatSurfacePostureCommand(2, "")).toBe("+tv/2 posture");
    expect(formatSurfacePermissionsCommand(1, true)).toBe("+tv/1/permissions go");
    expect(formatSurfaceForgetCommand("occator", true)).toBe("+tv/forget occator go");
    expect(formatSurfaceFieldRecoveryCommand(1, "tow", "801", true)).toBe("+tv/1 tow #801 go");
    expect(formatSurfaceFieldRecoveryCommand(1, "release", "", true)).toBe("+tv/1 release go");
    expect(formatSurfaceFieldRecoveryCommand(1, "load", "", true)).toBe("+tv/1 load go");
    expect(formatSurfaceFieldRecoveryCommand(1, "pickup", "#44", true)).toBe("+tv/1 pickup 44 go");
    expect(formatSurfaceFieldRecoveryCommand(1, "scrap", "44", true)).toBe("+tv/1 scrap 44 go");
    expect(formatClaimContestCommand("c", false)).toBe("+claim/contest C");
    expect(formatClaimContestCommand("C", true)).toBe("+claim/contest C go");
    expect(formatClaimContestCommand("Z", true)).toBe("");

    // Registry block parsing flags contestable player claims and omits org-held or closed claims.
    let claimLines: string[] = [];
    for (const raw of [
      "The Freeport Registry's claims at Occator Rim:",
      "  Block C: Maren; term to 2027-01-15; epoch 2; metals; first reading 04-10; worked 4 of 10 t; contestable until 2026-12-28.",
      "  Block D: Vex; term to 2027-01-01; epoch 1; volatiles; first reading 04-01; worked 10 of 10 t; contest window closed.",
      "  Block E: held by Occator Mining.",
    ]) {
      claimLines = foldMiningClaimsLines(claimLines, raw) ?? claimLines;
    }
    const parsed = parseMiningClaimsLines(claimLines);
    expect(parsed.registryBlocks).toHaveLength(3);
    expect(parsed.registryBlocks[0]).toMatchObject({
      block: "C",
      contestable: true,
      contestCommand: "+claim/contest C",
      contestGoCommand: "+claim/contest C go",
    });
    expect(parsed.registryBlocks[1]?.contestable).toBe(false);
    expect(parsed.registryBlocks[2]?.contestable).toBeUndefined();
  });

  it("Wave OD: formats declared-value org hauls, 3-mode escorts, and scheduled sailing departures", () => {
    // Haul declared value + 25% bond + org posting (`as=` / `into=`)
    expect(computeDeclaredHaulBondMinor(4000)).toBe(100_000);
    expect(
      formatHaulPostCommand(12, "metals", "stickney", 340, false, {
        valueCredits: 4000,
        asOrg: "house_kestrel",
        intoOrg: "freeport_guild",
      }),
    ).toBe("+haul/post 12 metals to=stickney fee=340 value=4000 as=house_kestrel into=freeport_guild");
    expect(
      formatHaulPostCommand(12, "metals", "stickney", 340, true, {
        valueCredits: 4000,
        asOrg: "house_kestrel",
      }),
    ).toBe("+haul/post 12 metals to=stickney fee=340 value=4000 as=house_kestrel go");
    // `into=` is ignored unless `as=` is set (matching `haul.rs`).
    expect(
      formatHaulPostCommand(10, "volatiles", "ceres", 200, true, {
        intoOrg: "freeport_guild",
      }),
    ).toBe("+haul/post 10 volatiles to=ceres fee=200 go");
    expect(formatHaulAcceptCommand("42", true, "house_kestrel")).toBe(
      "+haul/accept #42 as=house_kestrel go",
    );

    // 3-mode escort composer (`passage`, `field`, `haul`) + org accept
    expect(ESCORT_FIELD_SITES.map((s) => s.id)).toContain("occator");
    expect(
      formatEscortPostByModeCommand({
        mode: "passage",
        hullDbref: "#99",
        destPort: "stickney",
        feeCredits: 500,
        asOrg: "house_kestrel",
        commit: false,
      }),
    ).toBe("+escort/post #99 to=stickney fee=500 as=house_kestrel");
    expect(
      formatEscortPostByModeCommand({
        mode: "field",
        hullDbref: "#99",
        fieldSite: "occator",
        feeCredits: 450,
        commit: true,
      }),
    ).toBe("+escort/post #99 field=occator fee=450 go");
    expect(
      formatEscortPostByModeCommand({
        mode: "haul",
        haulJobId: "#77",
        feeCredits: 600,
        asOrg: "house_kestrel",
        commit: true,
      }),
    ).toBe("+escort/post haul=#77 fee=600 as=house_kestrel go");
    expect(
      formatEscortPostByModeCommand({
        mode: "haul",
        haulJobId: "bad",
        feeCredits: 600,
      }),
    ).toBeNull();
    expect(formatEscortAcceptCommand("77", "#108", true, "house_kestrel")).toBe(
      "+escort/accept #77 with=#108 as=house_kestrel go",
    );

    // Scheduled sailing departures (`at=`, `until=`, `via=`, `throttle=250..1000`)
    expect(normalizeDepartAtToken("now")).toBe("");
    expect(normalizeDepartAtToken("+2h")).toBe("+2h");
    expect(normalizeDepartAtToken("daily 08:30")).toBe("daily 08:30");
    expect(normalizeDepartAtToken("25:00")).toBeNull();
    expect(normalizeDepartUntilToken("+4h")).toBe("+4h");
    expect(normalizeDepartUntilToken("+30h")).toBeNull();

    expect(
      formatSailingOrderLegCommand({
        action: "depart",
        destPortId: "stickney",
        departAt: "+1h",
        departUntil: "+4h",
        viaKirkwood: true,
        throttlePermille: 500,
      }),
    ).toBe("+ship/order depart stickney at=+1h until=+4h via=kirkwood throttle=500");
    expect(
      formatSailingOrderLegCommand({
        action: "depart",
        destPortId: "ceres",
        departAt: "daily 20:00",
        throttlePermille: 1000,
      }),
    ).toBe("+ship/order depart ceres at=daily 20:00");
    expect(
      formatSailingOrderLegCommand({
        action: "depart",
        destPortId: "ceres",
        throttlePermille: 100,
      }),
    ).toBeNull();
  });

  it("Wave OE: formats minor-unit treasury transfers/holds/contracts and parses governance lists with 4-eyes enforcement", () => {
    // Minor centicredit conversion matching `mush-economy::commands::parse_amount`
    expect(creditsToMinorInt(250.5)).toBe(25050);
    expect(creditsToMinorInt(0)).toBe(0);
    expect(formatAccountListCommand()).toBe("@account/list");
    expect(formatAccountShowCommand("#12")).toBe("@account/show #12");
    expect(formatEconPayCommand("12", "#34", 250.5)).toBe("@econ/pay #12=#34 25050");
    expect(formatEconPayCommand("#12", "34", 100, "#801")).toBe("@econ/pay #12=#34 10000 asset=#801");
    expect(formatEconHistoryCommand("12", 25)).toBe("@econ/history #12 20");
    expect(formatEconApprovalsCommand()).toBe("@econ/approvals");
    expect(formatEconApprovalDecisionCommand("#7", true)).toBe("@econ/approve #7");
    expect(formatEconApprovalDecisionCommand(7, false)).toBe("@econ/deny #7");
    expect(formatHoldListCommand()).toBe("@hold/list");
    expect(formatHoldListCommand("12")).toBe("@hold/list account=#12");
    expect(formatHoldShowCommand("5")).toBe("@hold/show #5");
    expect(formatHoldPlaceCommand("12", 500, "org:house_kestrel", "ic:86400", "dock retainer")).toBe(
      "@hold/place #12=50000 for=org:house_kestrel expires=ic:86400 dock retainer",
    );
    expect(formatHoldReleaseCommand("5")).toBe("@hold/release #5");
    expect(formatHoldCaptureCommand("5", "34", 250)).toBe("@hold/capture #5=#34 25000");
    expect(formatObligationListCommand()).toBe("@obligation/list");
    expect(formatObligationActionCommand("9", "reinstate")).toBe("@obligation/reinstate #9");
    expect(formatContractListCommand()).toBe("@contract/list");
    expect(formatContractActionCommand("14", "accept")).toBe("@contract/accept #14");
    expect(formatContractActionCommand("14", "agree_settle")).toBe("@contract/agree #14=settle");
    expect(formatContractActionCommand("14", "attest", 2)).toBe("@contract/attest #14=2");

    // Parse exact server list outputs across all 5 governance lists
    const rawLines = [
      "#12 House Kestrel Treasury credits = 48500.00cr [Active] (approval rule)",
      "#7 — requested by Maren, 1 approval(s) so far, account(s) #12",
      "#8 — requested by Pilot, 0 approval(s) so far, account(s) #12 (yours)",
      "#5 #12 500.00cr [held]",
      "#9 #12 → #34 1200.00cr [Delinquent]",
      '#14 "Ceres Alloy Supply" — Offered (2 parties)',
    ];
    let folded: string[] = [];
    for (const line of rawLines) {
      const next = foldTreasuryGovernanceLines(folded, line);
      expect(next).not.toBeNull();
      folded = next!;
    }
    const desk = parseTreasuryGovernanceLines(folded);
    expect(desk.hasData).toBe(true);
    expect(desk.accounts).toHaveLength(1);
    expect(desk.accounts[0]?.hasApprovalRule).toBe(true);
    expect(desk.accounts[0]?.historyCommand).toBe("@econ/history #12");
    expect(desk.approvals).toHaveLength(2);
    expect(desk.approvals[0]?.canDecide).toBe(true);
    expect(desk.approvals[1]?.isYours).toBe(true);
    expect(desk.approvals[1]?.canDecide).toBe(false);
    expect(desk.holds[0]?.isActive).toBe(true);
    expect(desk.obligations[0]?.isDelinquent).toBe(true);
    expect(desk.contracts[0]?.name).toBe("Ceres Alloy Supply");
    expect(desk.contracts[0]?.partyCount).toBe(2);
  });

  it("Wave OF: formats fleet asset custody, vault operations, and unit grants and parses JSON grant + vault/asset replies", () => {
    expect(formatAssetListCommand({ owner: "org:house_kestrel", scope: 4, afterId: "#100" })).toBe(
      "@asset/list owner=org:house_kestrel scope=4 after=#100",
    );
    expect(formatAssetShowCommand("412")).toBe("@asset/show #412");
    expect(formatAssetTransferCommand("412", "org:house_kestrel", 9)).toBe(
      "@asset/transfer #412=org:house_kestrel scope=9",
    );
    expect(formatAssetAssignCommand("#412", "#88", "mining charter", 1800000000)).toBe(
      "@asset/assign #412=#88 mining charter until=1800000000",
    );
    expect(formatAssetUnassignCommand("412")).toBe("@asset/unassign #412");
    expect(formatAssetMaintenanceCommand("412", "#12")).toBe("@asset/maintenance #412=#12");
    expect(formatAssetMaintenanceCommand("412", "none")).toBe("@asset/maintenance #412=none");
    expect(formatAssetStolenCommand("412", "restricted", "boarded at kirkwood")).toBe(
      "@asset/stolen #412=restricted boarded at kirkwood",
    );
    expect(formatAssetReleaseCommand("412", 2)).toBe("@asset/release #412=2");
    expect(formatAssetWriteoffCommand("412", "total hull loss")).toBe("@asset/writeoff #412=total hull loss");
    expect(formatAssetWriteoffCommand("412", "   ")).toBeNull();

    expect(formatVaultListCommand()).toBe("@vault/list");
    expect(formatVaultShowCommand("7")).toBe("@vault/show #7");
    expect(formatVaultDepositCommand("#55", "#7")).toBe("@vault/deposit #55=#7");
    expect(formatVaultWithdrawCommand("55", "7", false)).toBe("@vault/withdraw #55=#7");
    expect(formatVaultWithdrawCommand("55", "7", true)).toBe("@vault/withdraw #55=#7 to=here");
    expect(formatVaultCloseCommand("7")).toBe("@vault/close #7");

    expect(formatUnitGrantListCommand()).toBe("@unitgrant/list");
    expect(formatUnitGrantListCommand("12")).toBe("@unitgrant/list 12");
    expect(formatUnitGrantCheckCommand("412", "unit.operate_crew", true)).toBe(
      "@unitgrant/check #412=operate_crew delegate",
    );
    expect(
      formatUnitGrantIssueCommand("#412", "#88", "maintain_refit", {
        delegate: true,
        untilUnix: 1900000000,
        parentGrantId: 5,
        returnOnly: true,
      }),
    ).toBe("@unitgrant/issue #412=#88 maintain_refit delegate until=1900000000 parent=5 return-only");
    expect(formatUnitGrantRevokeCommand("#19")).toBe("@unitgrant/revoke 19");

    const rawLines = [
      "#412 M/V Kestrel — org:house_kestrel [Active] FROZEN",
      "(more — @asset/list after=#412)",
      "asset #412 — title org:house_kestrel [Active]",
      "  assigned to Alice (mining charter)",
      "  encumbrances: 1",
      "  REPORTED STOLEN (public) by Alice at 1796226000 — hijacked",
      "#7 Main Locker — owner Alice [Active]",
      'vault #7 "Main Locker" — owner Alice [Active]',
      "  backing #201 (Ceres Bay Locker)",
      "  holds #55 (Core Module)",
      '{"id":19,"revision":1,"grantor":42,"grantee":{"Character":88},"capability":"maintain_refit","scope":{"Units":{"units":[412]}},"valid_from":null,"valid_until":1900000000,"delegable":true,"recovery":"return_only","parent":{"PersonalTitle":{"unit":412,"owner":42,"lineage":{"journal_seq":1,"effect_index":0}}},"status":"active"}',
      "More: @unitgrant/list 19",
      "Unit permission is currently allowed.",
    ];
    let folded: string[] = [];
    for (const line of rawLines) {
      const next = foldFleetCustodyLines(folded, line);
      expect(next).not.toBeNull();
      folded = next!;
    }
    const desk = parseFleetCustodyLines(folded);
    expect(desk.hasData).toBe(true);
    expect(desk.assets).toHaveLength(1);
    expect(desk.assets[0]?.frozen).toBe(true);
    expect(desk.assetsNextAfter).toBe("412");
    expect(desk.assetDetail?.encumbranceCount).toBe(1);
    expect(desk.assetDetail?.stolenText).toContain("hijacked");
    expect(desk.vaults).toHaveLength(1);
    expect(desk.vaults[0]?.isActive).toBe(true);
    expect(desk.vaultDetail?.heldObjects).toHaveLength(1);
    expect(desk.vaultDetail?.heldObjects[0]?.withdrawHereCommand).toBe("@vault/withdraw #55=#7 to=here");
    expect(desk.unitGrants).toHaveLength(1);
    expect(desk.unitGrants[0]?.capability).toBe("maintain_refit");
    expect(desk.unitGrants[0]?.granteeLabel).toBe("#88");
    expect(desk.unitGrants[0]?.scopeLabel).toBe("#412");
    expect(desk.unitGrants[0]?.delegable).toBe(true);
    expect(desk.unitGrants[0]?.returnOnly).toBe(true);
    expect(desk.grantsNextAfter).toBe("19");
    expect(desk.permissionCheckNotice).toBe("Unit permission is currently allowed.");
  });

  it("Wave OG: formats facility terms & @wo work-order commands and parses facility/order/quote outputs", () => {
    expect(normalizeWorkOrderId("00000000000000ab")).toBe("wo#00000000000000ab");
    expect(normalizeWorkOrderId("WO#DEADBEEF01234567")).toBe("wo#deadbeef01234567");
    expect(normalizeWorkOrderId("bad")).toBe("");

    expect(formatFacilityListCommand()).toBe("@facility/list");
    expect(formatFacilityListCommand("#40")).toBe("@facility/list =40");
    // Bare u32 without `#` matching `cmd_facility` show handler
    expect(formatFacilityShowCommand("#40")).toBe("@facility/show 40");
    expect(formatFacilityTermsCommand("#40", "public", 150)).toBe("@facility/terms 40=public margin=150");
    expect(formatFacilityTermsCommand("40", "owner")).toBe("@facility/terms 40=owner");

    expect(formatWorkOrderListCommand()).toBe("@wo/list");
    expect(formatWorkOrderListCommand("wo#0000000000000009")).toBe("@wo/list =wo#0000000000000009");
    expect(formatWorkOrderShowCommand("0000000000000009")).toBe("@wo/show wo#0000000000000009");
    expect(formatWorkOrderQuoteCommand("wo#0000000000000009")).toBe("@wo/quote wo#0000000000000009");
    expect(
      formatWorkOrderDraftCommand({
        pack: "tacsim.industry",
        recipe: "refine_metals",
        version: 2,
        facilityId: "#40",
        quantity: 5,
        accountId: "#12",
        sourceVaultId: "#7",
        destVaultId: "#8",
        beneficiary: "org:3",
      }),
    ).toBe("@wo/draft tacsim.industry/refine_metals/2=40 5 12 7 8 org:3");
    expect(formatWorkOrderSubmitCommand("0000000000000009")).toBe("@wo/submit wo#0000000000000009");
    expect(formatWorkOrderDeliverCommand("wo#0000000000000009")).toBe("@wo/deliver wo#0000000000000009");
    expect(formatWorkOrderCancelCommand("wo#0000000000000009")).toBe("@wo/cancel wo#0000000000000009");
    expect(formatWorkOrderRestampCommand("wo#0000000000000009", "emergency-restart")).toBe(
      "@wo/restamp wo#0000000000000009=emergency-restart",
    );
    expect(formatWorkOrderReclaimCommand("#40")).toBe("@wo/reclaim 40");

    const rawLines = [
      "Facility #40: 4 slots (2 available)",
      "Facility #40: 4 slots (2 available), owner org:3, capabilities [refine, fabricate]",
      "Facility #40: customers public, margin 150 per mille; policy revision 7.",
      "(more: @facility/list =40)",
      "wo#0000000000000009: Draft",
      "wo#0000000000000009: Draft at facility #40, quantity 5.",
      "wo#0000000000000009: fee 320 cr, duration 18 work units.",
      "wo#000000000000000a: Completed",
      'wo#000000000000000b: Interrupted { reason: "drift" }',
      "(more: @wo/list =wo#000000000000000b)",
    ];
    let folded: string[] = [];
    for (const line of rawLines) {
      const next = foldFacilityWorkOrderLines(folded, line);
      expect(next).not.toBeNull();
      folded = next!;
    }
    const desk = parseFacilityWorkOrderLines(folded);
    expect(desk.hasData).toBe(true);
    expect(desk.facilities).toHaveLength(1);
    expect(desk.facilities[0]?.owner).toBe("org:3");
    expect(desk.facilities[0]?.capabilities).toEqual(["refine", "fabricate"]);
    expect(desk.facilities[0]?.marginPermille).toBe(150);
    expect(desk.facilitiesNextAfter).toBe("40");
    expect(desk.workOrders).toHaveLength(3);
    expect(desk.workOrders[0]?.isDraft).toBe(true);
    expect(desk.workOrders[0]?.facilityId).toBe("40");
    expect(desk.workOrders[0]?.quantity).toBe(5);
    expect(desk.workOrders[0]?.quoteSummary).toBe("fee 320 cr, duration 18 work units");
    expect(desk.workOrders[1]?.isTerminal).toBe(true);
    expect(desk.workOrders[2]?.isInterrupted).toBe(true);
    expect(desk.workOrdersNextAfter).toBe("wo#000000000000000b");
  });

  it("Wave OH: formats @deposit, @survey, @claim, @extract, & @license commands and parses server replies", () => {
    expect(normalizeOreDepositId("00000000000000f1")).toBe("deposit#00000000000000f1");
    expect(normalizeIndustryClaimId("CLAIM#00000000000000C2")).toBe("claim#00000000000000c2");

    expect(formatDepositListCommand()).toBe("@deposit/list");
    expect(formatDepositListCommand("#305", "00000000000000f1")).toBe(
      "@deposit/list #305=deposit#00000000000000f1",
    );
    expect(formatDepositShowCommand("00000000000000f1")).toBe("@deposit/show deposit#00000000000000f1");
    expect(formatDepositSurveyCommand("deposit#00000000000000f1")).toBe("@survey deposit#00000000000000f1");
    expect(formatLicenseShowCommand()).toBe("@license/show");
    expect(formatLicenseShowCommand("org:3")).toBe("@license/show org:3");

    expect(formatExtractStartCommand("00000000000000f1", "#12")).toBe(
      "@extract/start deposit#00000000000000f1=12",
    );
    expect(formatExtractCycleCommand("deposit#00000000000000f1")).toBe(
      "@extract/cycle deposit#00000000000000f1",
    );
    expect(formatExtractStopCommand("deposit#00000000000000f1")).toBe(
      "@extract/stop deposit#00000000000000f1",
    );

    expect(formatIndustryClaimShowCommand("00000000000000c2")).toBe("@claim/show claim#00000000000000c2");
    expect(
      formatIndustryClaimFileCommand({
        subject: "deposit#00000000000000f1",
        issuer: "sys:ceres_registry",
        holder: "org:3",
        exclusivity: "exclusive",
        priority: 2,
        termSecs: 604800,
        transferability: "transferable",
      }),
    ).toBe("@claim/file deposit#00000000000000f1=sys:ceres_registry/org:3/exclusive/2/604800/transferable");
    expect(formatIndustryClaimTransferCommand("00000000000000c2", "obj:88")).toBe(
      "@claim/transfer claim#00000000000000c2=obj:88",
    );
    expect(formatIndustryClaimPledgeCommand("claim#00000000000000c2", "#14")).toBe(
      "@claim/pledge claim#00000000000000c2=14",
    );
    expect(formatIndustryClaimEnforceCommand("claim#00000000000000c2", "contest", "14")).toBe(
      "@claim/contest claim#00000000000000c2=14",
    );

    const rawLines = [
      "deposit#00000000000000f1 - metal_ore at #305",
      "  grade band high | reserve band rich",
      "(more: @deposit/list #305=deposit#00000000000000f1)",
      "claim#00000000000000c2 - an ore body | issuer sys:ceres_registry | holder org:3 | priority 2 | uncontested",
      "claim#00000000000000c2 is pledged.",
      "Extraction license in tacsim:extract: Active.",
    ];
    let folded: string[] = [];
    for (const line of rawLines) {
      const next = foldExtractionDeskLines(folded, line);
      expect(next).not.toBeNull();
      folded = next!;
    }
    const desk = parseExtractionDeskLines(folded);
    expect(desk.hasData).toBe(true);
    expect(desk.deposits).toHaveLength(1);
    expect(desk.deposits[0]?.gradeBand).toBe("high");
    expect(desk.deposits[0]?.reserveBand).toBe("rich");
    expect(desk.depositsNextAfter).toBe("deposit#00000000000000f1");
    expect(desk.claims).toHaveLength(1);
    expect(desk.claims[0]?.holder).toBe("org:3");
    expect(desk.claims[0]?.isPledged).toBe(true);
    expect(desk.licenseStatus).toBe("Extraction license in tacsim:extract: Active.");
  });

  it("Wave OI: formats @salvage/*, @inv/show|reservations, & +ship/mind commands and parses server replies", () => {
    expect(normalizeInventoryLotId("00000000000000a9")).toBe("lot#00000000000000a9");
    expect(formatInvSalvageStatusCommand()).toBe("@salvage/status");
    expect(formatInvSalvageStatusCommand("412")).toBe("@salvage/status #412");
    expect(formatInvSalvageRecoverCommand("#412", "#7", "00000000000000a9", "#9")).toBe(
      "@salvage/recover 412/7/lot#00000000000000a9=9",
    );
    expect(formatInvSalvageRecoverCommand("412", "7", "00000000000000a9", "7")).toBeNull();

    expect(formatInvShowCommand("#9")).toBe("@inv/show 9");
    expect(formatInvShowCommand("9", "cur_abc")).toBe("@inv/show 9 after=cur_abc");
    expect(formatInvReservationsCommand("#9")).toBe("@inv/reservations 9");
    expect(formatInvReservationsCommand("9", "cur_xyz")).toBe("@inv/reservations 9 after=cur_xyz");

    expect(formatShipMindStatusCommand()).toBe("+ship/mind");
    expect(formatShipMindSealCommand("21", "house_kestrel", false)).toBe(
      "+ship/mind filed:21 org=house_kestrel",
    );
    expect(formatShipMindSealCommand("21", "house_kestrel", true)).toBe(
      "+ship/mind filed:21 org=house_kestrel go",
    );
    expect(formatShipMindUnsealCommand(false)).toBe("+ship/mind off");
    expect(formatShipMindUnsealCommand(true)).toBe("+ship/mind off go");

    const rawLines = [
      "Wreck #412 (in #305): endpoint 7 — @salvage/recover 412/7/<lot>=<endpoint>",
      "vault#9 — Active",
      "  tacsim:metals — 2 held reservation(s)",
      "  … 64 records visited and more remain; continue with @inv/show 9 after=cur_abc",
      "Reservations at vault#9:",
      "  tacsim:metals 12 × 0123abcd — Held",
      "  … 64 records visited and more remain; continue with @inv/reservations 9 after=cur_xyz",
      "Vanguard-IV is sealed aboard the M/V Kestrel under license 21, at Class II.",
    ];
    let folded: string[] = [];
    for (const line of rawLines) {
      const next = foldWreckAndLedgerLines(folded, line);
      expect(next).not.toBeNull();
      folded = next!;
    }
    const desk = parseWreckAndLedgerLines(folded);
    expect(desk.hasData).toBe(true);
    expect(desk.wreckSites).toHaveLength(1);
    expect(desk.wreckSites[0]?.listLotsCommand).toBe("@inv/lots 7");
    expect(desk.endpointHeader).toBe("Vault #9 — Active");
    expect(desk.poolRows).toHaveLength(1);
    expect(desk.poolRows[0]?.heldReservations).toBe(2);
    expect(desk.poolNextAfter).toBe("cur_abc");
    expect(desk.reservations).toHaveLength(1);
    expect(desk.reservations[0]?.reservationHex).toBe("0123abcd");
    expect(desk.reservationsNextAfter).toBe("cur_xyz");
    expect(desk.shipMind.state).toBe("sealed");
    expect(desk.shipMind.refitBlocked).toBe(true);
    expect(desk.shipMind.licenseId).toBe("21");
    expect(desk.shipMind.coreClass).toBe("II");
  });

  it("Wave OJ: formats ship/rig posture, mind-guided launch, cab/permissions & captives commands and parses server replies", () => {
    expect(formatShipPostureCommand()).toBe("+ship/posture");
    expect(formatShipPostureCommand("guard")).toBe("+ship/posture guard");
    expect(formatTvPostureCommand(2)).toBe("+tv/2 posture");
    expect(formatTvPostureCommand(2, "hold")).toBe("+tv/2 posture hold");
    expect(formatTvPostureCommand(5, "hold")).toBeNull();

    expect(formatTvLaunchMindCommand(1, "42", "house_kestrel", false)).toBe(
      "+tv/1/launch mind=filed:42 org=house_kestrel",
    );
    expect(formatTvLaunchMindCommand(1, "draft:Escort_v2", null, true)).toBe(
      "+tv/1/launch mind=draft:Escort_v2 go",
    );
    expect(formatTvLaunchMindCommand(1, "bad mind", null, true)).toBeNull();

    expect(formatTvPermissionsCommand(1, false)).toBe("+tv/1/permissions");
    expect(formatTvPermissionsCommand(1, true)).toBe("+tv/1/permissions go");
    expect(formatTvBayAccessCommand("in")).toBe("+tv/bay in");
    expect(formatTvBayAccessCommand("out")).toBe("+tv/bay out");
    expect(formatTvBoardCommand(2)).toBe("+tv/2 board");
    expect(formatTvLeaveCommand(2)).toBe("+tv/2 leave");
    expect(formatShipCaptivesCommand()).toBe("+ship/captives");
    expect(formatShipReleaseCaptiveCommand("905")).toBe("+ship/release #905");
    expect(formatStationFocusCommand("88", "helm")).toBe("+focus #88/helm");
    expect(formatStationHandoffCommand("88", "helm")).toBe("@station/handoff #88/helm");

    const rawLines = [
      "M/V Kestrel now holds GUARD.",
      "Your order reaches Rig 1 over the relay: it now holds HOLD.",
      "Your order does not reach Rig 2: the relay to it is jammed. It still holds RETURN.",
      "Occator offers rig 1 operational loans while this exact lease is active: operate/crew and command with onward delegation; deploy and recover/load without it. No title or refit right and no additional charge. To request the agreement, type: +tv/1/permissions go",
      "Rig 1 loan 701: unit.operate_crew allowed now; delegable within this lease.",
      "Rig 1 loan 702: unit.deploy inactive; no onward delegation.",
      "You are at rig 1's helm console. Choose +focus #88/helm then @station/handoff #88/helm to request control.",
      "Vex Orlov (#905): held aboard the M/V Kestrel, injured, for 14 IC h.",
    ];
    let folded: string[] = [];
    for (const line of rawLines) {
      const next = foldAutonomyAndCaptivesLines(folded, line);
      expect(next).not.toBeNull();
      folded = next!;
    }
    const desk = parseAutonomyAndCaptivesLines(folded);
    expect(desk.hasData).toBe(true);
    expect(desk.shipPosture.unitName).toBe("M/V Kestrel");
    expect(desk.shipPosture.posture).toBe("GUARD");
    expect(desk.rigPostures).toHaveLength(2);
    expect(desk.rigPostures[0]?.delivery).toBe("relayed");
    expect(desk.rigPostures[0]?.posture).toBe("HOLD");
    expect(desk.rigPostures[1]?.delivery).toBe("jammed");
    expect(desk.rigPostures[1]?.posture).toBe("RETURN");
    expect(desk.rigLoans).toHaveLength(2);
    expect(desk.rigLoans[0]?.allowed).toBe(true);
    expect(desk.rigLoans[0]?.delegable).toBe(true);
    expect(desk.rigLoans[1]?.allowed).toBe(false);
    expect(desk.pendingLoanOffer).toBeNull(); // Cleared once Rig 1 loans arrived
    expect(desk.activeCabConsole?.focusCommand).toBe("+focus #88/helm");
    expect(desk.activeCabConsole?.handoffCommand).toBe("@station/handoff #88/helm");
    expect(desk.captives).toHaveLength(1);
    expect(desk.captives[0]?.condition).toBe("injured");
    expect(desk.captives[0]?.releaseCommand).toBe("+ship/release #905");

    // Stepping into bay clears activeCabConsole and releasing removes captive
    const afterLeave = foldAutonomyAndCaptivesLines(
      foldAutonomyAndCaptivesLines(folded, "You step into the vehicle bay and give back your rig billet.")!,
      "You release Vex Orlov.",
    )!;
    const afterDesk = parseAutonomyAndCaptivesLines(afterLeave);
    expect(afterDesk.activeCabConsole).toBeNull();
    expect(afterDesk.captives).toHaveLength(0);
  });

  it("Wave OK: formats @corridor/*, direct vendor custody sell, & @tacsim/time|pack commands and parses server replies", () => {
    expect(SHIPPED_CORRIDOR_PRESETS.some((p) => p.id === "ceres_stickney")).toBe(true);
    expect(formatCorridorShowCommand("ceres_stickney")).toBe("@corridor/show ceres_stickney");
    expect(formatCorridorRulesCommand("ceres_stickney")).toBe("@corridor/rules ceres_stickney");
    expect(formatCorridorDomainCommand("ceres_stickney")).toBe("@corridor/domain ceres_stickney");
    expect(formatCorridorShowCommand("bad route")).toBeNull();

    // Bare digits prefixed with '#' so direct custody sell never collides with listing-id sales
    expect(formatVendorCustodySellCommand("412", "Freeport Exchange")).toBe(
      "+market/sell #412=Freeport Exchange",
    );
    expect(formatVendorCustodySellCommand("mining_drill", "#88")).toBe(
      "+market/sell mining_drill=#88",
    );
    expect(formatVendorCustodySellCommand("bad=obj", "vendor")).toBeNull();

    expect(formatWorldTimeShowCommand()).toBe("@tacsim/time show");
    expect(formatRulesPackListCommand()).toBe("@tacsim/pack list");
    expect(formatRulesPackShowCommand("tacsim.lane.ceres_phobos@1", "ceres_stickney")).toBe(
      "@tacsim/pack show tacsim.lane.ceres_phobos@1 ceres_stickney",
    );

    const rawLines = [
      "Corridor ceres_stickney: #10 -> #20, 2 legs, drive class coast_hauler, propellant 0. Held by unclaimed.",
      "  direct chord at the epoch: 210000000 km (1.404 AU) between ceres and phobos; the kepler sky at epoch 2314-01-01 (doc 19).",
      "  leg 1: -> #15 (61776s unladen); ceres to kirkwood, 0.210 AU at the epoch.",
      "  leg 2: -> #20 (942997s unladen)",
      "Corridor ceres_stickney: interdicted.",
      "  leg 1: hazard 4, interdiction 3 — crossing this boundary raises an interception",
      "  leg 2: hazard 0, interdiction 0",
      "Corridor ceres_stickney: 2 legs.",
      "  leg 1: #15 is a domain host; an interception here can promote",
      "  leg 2: #20 hosts no domain; an interception here raises nothing",
      "Offered. Contract #551 already holds the vendor's payment — the money is committed before the goods move. Accept it (@contract/accept #551), then hand the goods over with @vault/deposit. The vendor buys CUSTODY: your title record, and anything recorded against it, survives the sale.",
      "World time: generation 3, 24 IC seconds per real second (anchored at IC 1796200000).",
      "  journeys: catch_up",
      "  production: catch_up",
      "tacsim.lane.ceres_phobos@1 [rules] 92 entries, digest deadbeef1234",
      "tacsim.lane.ceres_phobos@1 [rules]",
      "  ceres_stickney (route) ceres_freeport -> stickney_yards",
      "(60 more entries; @tacsim/pack show tacsim.lane.ceres_phobos@1 ceres_stickney_direct)",
    ];
    let folded: string[] = [];
    for (const line of rawLines) {
      const next = foldCorridorAtlasAndClockLines(folded, line);
      expect(next).not.toBeNull();
      folded = next!;
    }
    const desk = parseCorridorAtlasAndClockLines(folded);
    expect(desk.hasData).toBe(true);
    expect(desk.corridorId).toBe("ceres_stickney");
    expect(desk.interdictedVerdict).toBe("interdicted");
    expect(desk.legs).toHaveLength(2);
    expect(desk.legs[0]?.hazard).toBe(4);
    expect(desk.legs[0]?.interdiction).toBe(3);
    expect(desk.legs[0]?.raisesInterception).toBe(true);
    expect(desk.legs[0]?.domainStatus).toBe("promotes");
    expect(desk.legs[1]?.domainStatus).toBe("no_domain");
    expect(desk.vendorCustodyOffer?.contractId).toBe("551");
    expect(desk.vendorCustodyOffer?.acceptCommand).toBe("@contract/accept #551");
    expect(desk.worldTime.generation).toBe(3);
    expect(desk.worldTime.icSecondsPerRealSecond).toBe(24);
    expect(desk.worldTime.policies).toHaveLength(2);
    expect(desk.packs).toHaveLength(1);
    expect(desk.packs[0]?.showCommand).toBe("@tacsim/pack show tacsim.lane.ceres_phobos@1");
    expect(desk.packEntries).toHaveLength(1);
    expect(desk.packNextShowCommand).toBe(
      "@tacsim/pack show tacsim.lane.ceres_phobos@1 ceres_stickney_direct",
    );
  });

  it("Wave OL: formats +minds/* and @mind/publish|attest|fork commands and parses marketplace, renewal & resale replies", () => {
    expect(formatMindsListCommand()).toBe("+minds");
    expect(formatMindsListCommand("ab12cd34")).toBe("+minds ab12cd34");
    expect(formatMindsNextCommand("ab12cd34")).toBe("+minds/next ab12cd34");
    expect(formatMindsHoldingsCommand("house_kestrel")).toBe("+minds/holdings org=house_kestrel");
    expect(formatMindsBuyStepCommand("ab12cd34", "quote", "house_kestrel")).toBe(
      "+minds/buy ab12cd34 org=house_kestrel",
    );
    expect(formatMindsBuyStepCommand("ab12cd34", "pay")).toBe("+minds/buy/pay ab12cd34");
    expect(formatMindsBuyStepCommand("ab12cd34", "complete")).toBe("+minds/buy/complete ab12cd34");
    expect(formatMindsBuyStepCommand("ab12cd34", "refund")).toBe("+minds/buy/refund ab12cd34");

    expect(formatMindsRenewCommand("77", "check")).toBe("+minds/renew 77");
    expect(formatMindsRenewCommand("77", "pay", "house_kestrel")).toBe(
      "+minds/renew/pay 77 org=house_kestrel",
    );
    expect(formatMindsRenewCommand("77", "decline")).toBe("+minds/renew/decline 77");

    expect(formatMindsResellOfferCommand("77", "Vex", "125.50")).toBe(
      "+minds/resell 77=Vex price=125.50",
    );
    expect(formatMindsResellAcceptCommand("77")).toBe("+minds/resell/accept 77");
    expect(formatMindsResellAcceptCommand("77", "125.50")).toBe(
      "+minds/resell/accept 77 price=125.50",
    );
    expect(formatMindsCharterOfferCommand("14", "Vex", "900")).toBe(
      "+minds/charter 14=Vex price=900",
    );
    expect(formatMindsCharterAcceptCommand("14", "900")).toBe(
      "+minds/charter/accept 14 price=900",
    );

    expect(formatMindPublishCommand("14", "sealed", 0, true)).toBe("@mind/publish 14 form=sealed");
    expect(formatMindPublishCommand("14", "sealed", 50, true)).toBeNull();
    expect(formatMindPublishCommand("14", "open-resale", 150, false)).toBe(
      "@mind/publish 14 form=open-resale royalty=150 transfer=no",
    );
    expect(formatMindAttestCommand("14", "house_kestrel")).toBe("@mind/attest 14 org=house_kestrel");
    expect(formatMindForkCommand("77", "Escort_V2")).toBe("@mind/fork 77=Escort_V2");

    const rawLines = [
      "Minds for sale here (term and Grace in IC days):",
      "  ab12cd34  Vanguard Escort           open-resale  class II        450.00cr  30+7 days  royalty 10%",
      "More: +minds/next ab12cd34",
      "Listing ab12cd34: Vanguard Escort, open-resale, class II and above.",
      "One seat for 30 IC days plus 7 days of Grace; the license may be resold.",
      "Price 450.00cr: Registry 5%, charter owner the rest.",
      "Your quote: 450.00cr, good for 540 more seconds. Pay it with +minds/buy/pay ab12cd34.",
      "Your mind licenses:",
      "  filed 14        original   Kestrel Doctrine      active",
      "  license 77        paid       Vanguard Escort       open-resale  active",
      "Purchases waiting:",
      "  listing ef56gh78  paid into escrow: +minds/buy/complete ef56gh78 or +minds/buy/refund ef56gh78",
      "Licence 77 renews for 220.00cr (30+7 IC days); the offer is open 48 more IC hours.",
      "License 77 is offered to you for 125.50cr; the offer is open 60 more minutes.",
      "Accept it with +minds/resell/accept 77 price=125.50.",
    ];
    let folded: string[] = [];
    for (const line of rawLines) {
      const next = foldMindMarketLines(folded, line);
      expect(next).not.toBeNull();
      folded = next!;
    }
    const desk = parseMindMarketLines(folded);
    expect(desk.hasData).toBe(true);
    expect(desk.listings).toHaveLength(1);
    expect(desk.listings[0]?.code).toBe("ab12cd34");
    expect(desk.listings[0]?.coreClass).toBe("II");
    expect(desk.listingsNextCode).toBe("ab12cd34");
    expect(desk.detail?.quoteState).toBe("live");
    expect(desk.holdings).toHaveLength(2);
    expect(desk.waitingPurchases).toHaveLength(1);
    expect(desk.waitingPurchases[0]?.completeCommand).toBe("+minds/buy/complete ef56gh78");
    expect(desk.renewalOffer?.licenseId).toBe("77");
    expect(desk.renewalOffer?.payCommand).toBe("+minds/renew/pay 77");
    expect(desk.privateTradeOffers).toHaveLength(1);
    expect(desk.privateTradeOffers[0]?.acceptCommand).toBe("+minds/resell/accept 77 price=125.50");
  });

  it("Wave OM: formats +sortie/* planning/operation & +stations/@station/* commands and parses server replies", () => {
    expect(formatSortiePlansCommand()).toBe("+sortie/plans");
    expect(formatSortieInvitationsCommand()).toBe("+sortie/invitations");
    expect(formatSortieHistoryCommand()).toBe("+sortie/history");
    expect(formatSortiePlanInspectCommand("42:1")).toBe("+sortie/plan 42:1");
    expect(formatSortieActiveCommand("42:1")).toBe("+sortie/active 42:1");
    expect(formatSortieWorkpointCommand("1:2", 120, 88, false)).toBe("+sortie/workpoint 1:2=120,88");
    expect(formatSortieWorkpointCommand("1:2", 600, 10, false)).toBeNull();
    expect(formatSortieWorkpointCommand("1:2", null, null, true)).toBe("+sortie/workpoint 1:2=none");
    expect(formatSortieSavePresetCommand("1:2", "Mining Escort")).toBe("+sortie/save 1:2=Mining Escort");
    expect(formatSortieDiscardDraftCommand("1:2")).toBe("+sortie/discard 1:2");
    expect(formatSortieActivateCommand("1:2", "mining")).toBe("+sortie/activate 1:2=mining");
    expect(formatSortieDeactivateCommand("1:3")).toBe("+sortie/deactivate 1:3");
    expect(formatSortiePreflightCommand("1:3")).toBe("+sortie/preflight 1:3");
    expect(formatSortieOperationCommand("1:3", "operation")).toBe("+sortie/operation 1:3");
    expect(formatSortieOperationCommand("1:3", "command-grants")).toBe("+sortie/command-grants 1:3");
    expect(formatSortieOperationCommand("1:3", "end")).toBe("+sortie/end 1:3");
    expect(formatSortieSlotActionCommand("1:3", "launch", "all")).toBe("+sortie/launch 1:3=all");
    expect(formatSortieSlotActionCommand("1:3", "recover", 2)).toBe("+sortie/recover 1:3=2");
    expect(formatSortieSlotActionCommand("1:3", "recover", "all")).toBeNull();
    expect(formatStationsListCommand()).toBe("+stations");
    expect(formatStationShowCommand()).toBe("@station/show");
    expect(formatStationReleaseCommand("88", "helm")).toBe("@station/release #88/helm");
    expect(formatStationCancelCommand("88", "helm")).toBe("@station/cancel #88/helm");

    const rawLines = [
      "Preset 5: Escort Wing (revision 2) — +sortie/load 5:2; +sortie/copy 5:2=<new name>; +sortie/drop-preset 5:2",
      "Draft 1, revision 2, organizer #42 — +sortie/plan 42:1",
      "Work point: cell 120,88. An NPC commander advances the detachment there if the cell is on the site.",
      "Discard: +sortie/discard 1:2",
      "+sortie/accept 42:1:2:abcdef1234",
      "+sortie/ready 42:1:2:abcdef1234",
      "+sortie/decline 42:1:2:abcdef1234",
      "Prepared detachment for draft 1, activation revision 3 (source draft revision 2, duty Mining).",
      "Slot 1: unit #88 — NPC #501.",
      "Arrange NPC station: +sortie/seat 1:3=1",
      "Inspect launch: +sortie/preflight 1:3",
      "Release: +sortie/deactivate 1:3",
      "Your billets:",
      "  Occator Rig — `helm` (operator) [FOCUSED]",
      "You are driving `helm` on Occator Rig.",
    ];
    let folded: string[] = [];
    for (const line of rawLines) {
      const next = foldSortiePlanningAndStationLines(folded, line);
      expect(next).not.toBeNull();
      folded = next!;
    }
    const desk = parseSortiePlanningAndStationLines(folded);
    expect(desk.hasData).toBe(true);
    expect(desk.presets).toHaveLength(1);
    expect(desk.presets[0]?.loadCommand).toBe("+sortie/load 5:2");
    expect(desk.drafts).toHaveLength(1);
    expect(desk.drafts[0]?.planCommand).toBe("+sortie/plan 42:1");
    expect(desk.editableDraftRev).toBe("1:2");
    expect(desk.consentFences.acceptCommand).toBe("+sortie/accept 42:1:2:abcdef1234");
    expect(desk.consentFences.readyCommand).toBe("+sortie/ready 42:1:2:abcdef1234");
    expect(desk.consentFences.declineCommand).toBe("+sortie/decline 42:1:2:abcdef1234");
    expect(desk.activeRoster?.slots).toHaveLength(1);
    expect(desk.activeRoster?.slots[0]?.seatCommand).toBe("+sortie/seat 1:3=1");
    expect(desk.activeRoster?.deactivateCommand).toBe("+sortie/deactivate 1:3");
    expect(desk.billets).toHaveLength(1);
    expect(desk.billets[0]?.focused).toBe(true);
    expect(desk.billets[0]?.releaseCommand).toBe("@station/release Occator Rig/helm");
    expect(desk.drivingUnit).toBe("Occator Rig");
    expect(desk.drivingStation).toBe("helm");
  });

  it("Wave ON: formats @journey/* & @mind/* workshop/proving/doctrine commands and parses server replies", () => {
    expect(formatJourneyListCommand()).toBe("@journey");
    expect(formatJourneyShowCommand("#77")).toBe("@journey/show #77");
    expect(formatJourneyPlanCommand("#77", "ceres_stickney", "stickney:3600")).toBe(
      "@journey/plan #77=ceres_stickney stickney:3600",
    );
    expect(formatJourneyDepartCommand("#77", "ceres_stickney", "stickney:3600")).toBe(
      "@journey/depart #77=ceres_stickney stickney:3600",
    );
    expect(formatMindListCommand()).toBe("@mind/list");
    expect(formatMindInfoCommand("scout")).toBe("@mind/info scout");
    expect(formatMindNewCommand("scout", "Standard")).toBe("@mind/new scout FROM Standard");
    expect(formatMindLocalcopyCommand("scout@2", "scout-v2")).toBe("@mind/localcopy scout@2=scout-v2");
    expect(formatMindRenameCommand("scout", "scout-mk2")).toBe("@mind/rename scout=scout-mk2");
    expect(formatMindRemoveCommand("scout")).toBe("@mind/remove scout");
    expect(formatMindCheckCommand("scout")).toBe("@mind/check scout");
    expect(formatMindSaveCommand("scout", "tuned firing odds")).toBe("@mind/save scout=tuned firing odds");
    expect(formatMindPruneCommand(200)).toBe("@mind/prune 128");
    expect(formatMindLaunchCommand("meridiani", "merid-1")).toBe("@mind/launch meridiani=merid-1");
    expect(formatMindRateCommand("scout", 4)).toBe("@mind/rate scout@4");
    expect(formatMindFileCommand("scout", 4, "Belt Scout")).toBe("@mind/file scout@4=Belt Scout");
    expect(formatMindUpdateCommand("12", "scout", 5)).toBe("@mind/update 12 scout@5");
    expect(formatMindWithdrawCommand("12")).toBe("@mind/withdraw 12");
    expect(formatMindClaimCommand("77, #91, 77", "Matches my Line quirk")).toBe(
      "@mind/claim #77 #91 Matches my Line quirk",
    );
    expect(formatMindDoctrineCommand("hunter")).toBe("@mind/doctrine Hunter");
    expect(formatMindDoctrineCommand()).toBe("@mind/doctrine");
    expect(formatMindProvesCommand()).toBe("@mind/proves");
    expect(formatMindProvingCommand(9)).toBe("@mind/proving 9");
    expect(formatMindReportCommand(9, 2)).toBe("@mind/report 9 2");
    expect(formatMindProveCommand("my scout@2", "Standard/Hunter", 31, "HOLD", 3, "42")).toBe(
      '@mind/prove "my scout@2" VS Standard/Hunter 32 HOLD 3v3 SEED 42',
    );
    expect(formatMindCancelCommand(9)).toBe("@mind/cancel 9");
    expect(formatMindForgetCommand(9)).toBe("@mind/forget 9");

    const rawLines = [
      "Carrier journeys:",
      "  #4 Phoenix on `ceres_stickney` — Cruising, leg 1/2",
      "Planned journey #0 for Phoenix on route `ceres_stickney` — Cruising, leg 0/2.",
      "  * leg 1 → Kirkwood Relay (1200s, IC 51200)",
      "    leg 2 → Stickney Dock (2400s, IC 53600)",
      "  destination: Stickney Dock (#88)",
      "  ANOMALY: Gravity well shear",
      "Nothing was written. @journey/depart #77=ceres_stickney stickney:3600 commits it.",
      "scout, patrol-v2",
      "scout: 1842 bytes; class II; edit 5; revision 4; 2 named versions.",
      "Muster armed: ops 420; fees 12; 3 intents; fault none.",
      "Reserving a charter for this filing first. Once that is confirmed, type @mind/file scout@4=Belt Scout again.",
      "Run 9: Complete; 30 games; 4.250 unit-minutes.",
      "Run 9 report, page 1/2.",
      "Win rate: 63.3% (19-11)",
      "Stickney teaching library: Standard Doctrine",
      "  Hunter: Pairs its range band with a short hunting delay and permissive firing odds.",
      "Stickney teaching library: Standard Doctrine / Hunter",
      "Pairs its range band with a short hunting delay and permissive firing odds.",
      "Current configured card, armed example:",
      "range_band = close [inert]",
      "This page only reads teaching content; it does not change your choice, draft or running sortie.",
    ];
    let folded: string[] = [];
    for (const line of rawLines) {
      const next = foldJourneyAndMindWorkshopLines(folded, line);
      expect(next).not.toBeNull();
      folded = next!;
    }
    expect(foldJourneyAndMindWorkshopLines(folded, "Random chatter in room.")).toBeNull();

    const desk = parseJourneyAndMindWorkshopLines(folded);
    expect(desk.hasData).toBe(true);
    expect(desk.journeys).toHaveLength(1);
    expect(desk.journeys[0]?.routeId).toBe("ceres_stickney");
    expect(desk.journeyDetail?.isPlanned).toBe(true);
    expect(desk.journeyDetail?.legs).toHaveLength(2);
    expect(desk.journeyDetail?.legs[0]?.completed).toBe(true);
    expect(desk.journeyDetail?.anomaly).toBe("Gravity well shear");
    expect(desk.journeyDetail?.commitDepartCommand).toBe(
      "@journey/depart #77=ceres_stickney stickney:3600",
    );
    expect(desk.draftNames).toEqual(["scout", "patrol-v2"]);
    expect(desk.draftInfo?.revision).toBe("4");
    expect(desk.checkReports).toHaveLength(1);
    expect(desk.checkReports[0]?.ops).toBe(420);
    expect(desk.pendingReserveFileCommand).toBe("@mind/file scout@4=Belt Scout");
    expect(desk.provingRuns).toHaveLength(1);
    expect(desk.provingRuns[0]?.reportCommand).toBe("@mind/report 9");
    expect(desk.provingRuns[0]?.cancelCommand).toBeNull();
    expect(desk.provingReport?.page).toBe(1);
    expect(desk.provingReport?.nextCommand).toBe("@mind/report 9 2");
    expect(desk.provingReport?.lines).toContain("Win rate: 63.3% (19-11)");
    expect(desk.doctrineLessons).toHaveLength(1);
    expect(desk.doctrinePage?.preset).toBe("Hunter");
    expect(desk.doctrinePage?.cardLines).toContain("range_band = close [inert]");
  });

  it("Wave OO: formats @recovery/* & +contacts/+order/report/@prop/envelopes commands and parses replies", () => {
    expect(formatRecoveryStatusCommand()).toBe("@recovery/status");
    expect(formatRecoveryApplyCommand()).toBe("@recovery/apply");
    expect(formatRecoveryApplyCommand("freighter")).toBe("@recovery/apply freighter");
    expect(formatRecoveryReturnCommand()).toBe("@recovery/return");
    expect(formatContactsListCommand()).toBe("+contacts");
    expect(formatContactInspectCommand("A1B2C3D4")).toBe("+contact a1b2c3d4");
    expect(formatContactInspectCommand("xyz")).toBeNull();
    expect(formatOrderReportCommand("#55", "a1b2c3d4e5f6")).toBe("+order/report #55=a1b2c3d4e5f6");
    expect(formatPropEnvelopesCommand("me")).toBe("@prop/envelopes me");

    const rawLines = [
      "Recovery: 3 waiting, 5 loaners out, tiers [skiff, freighter].",
      "You applied for `freighter` and are #2 in the queue.",
      "You hold loaner #120 on tier `freighter`, leased under contract #45.",
      "That loss was recorded as an approved-operation loss, so no cooldown applies to it.",
      "You are eligible (0 accessible operational assets).",
      "Your cooldown runs to IC second 95000.",
      "2 contact(s):",
      "a1b2c3d4e5f6  gen 2 rev 7  held  12s  radar  local",
      "998877665544  gen 1 rev 3  lost  stale  -  reported, 45s old",
      '#14 rev 2 Delivered hops 1/6 age 30s from Fleet Command  "Hold orbit at Ceres"',
      '#15 rev 1 Transmitted age 10s from You  "Contact sighted"',
      "4 older record(s) not shown.",
    ];
    let folded: string[] = [];
    for (const line of rawLines) {
      const next = foldRecoveryAndContactsLines(folded, line);
      expect(next).not.toBeNull();
      folded = next!;
    }
    expect(foldRecoveryAndContactsLines(folded, "Random chat line")).toBeNull();

    const desk = parseRecoveryAndContactsLines(folded);
    expect(desk.hasData).toBe(true);
    expect(desk.waitingCount).toBe(3);
    expect(desk.loanersOut).toBe(5);
    expect(desk.tiers).toEqual(["skiff", "freighter"]);
    expect(desk.queuePosition).toBe(2);
    expect(desk.activeLoaner?.loanerId).toBe("120");
    expect(desk.activeLoaner?.contractShowCommand).toBe("@contract/show 45");
    expect(desk.lossCovered).toBe(true);
    expect(desk.eligible).toBe(true);
    expect(desk.cooldownUntilIc).toBe("95000");
    expect(desk.contacts).toHaveLength(2);
    expect(desk.contacts[0]?.state).toBe("held");
    expect(desk.contacts[1]?.state).toBe("lost");
    expect(desk.envelopes).toHaveLength(2);
    expect(desk.envelopes[0]?.ackCommand).toBe("+orders/ack 14");
    expect(desk.envelopes[1]?.ackCommand).toBeNull();
    expect(desk.olderEnvelopesHidden).toBe(4);
  });

  it("Wave OP: formats @formation/@force/@op commands and parses OOB and operation replies", () => {
    expect(formatFormationListCommand()).toBe("@formation/list");
    expect(formatFormationShowCommand("7")).toBe("@formation/show fm7");
    expect(formatForceCreateCommand("lance", 3)).toBe("@force/create lance=3");
    expect(formatForceAttachCommand("fm7", "fm2")).toBe("@force/attach fm7=fm2");
    expect(formatForceAttachCommand("fm7", "fm7")).toBeNull();
    expect(formatForceDetachCommand("7")).toBe("@force/detach fm7");
    expect(formatForceAssignCommand("fm7", "88", false)).toBe("@force/assign fm7=#88");
    expect(formatForceAssignCommand("fm7", "#88", true)).toBe("@force/assign fm7=-#88");
    expect(formatOpListCommand()).toBe("@op/list");
    expect(formatOpShowCommand("4", "full")).toBe("@op/full op4");
    expect(formatOpDeclareCommand("Secure Kirkwood Relay")).toBe("@op/declare Secure Kirkwood Relay");
    expect(formatOpTermsCommand("op4", "bond", "12:50000")).toBe("@op/terms op4/bond=12:50000");
    expect(formatOpActivateCommand("4")).toBe("@op/activate op4");
    expect(formatOpJoinCommand("op4", "fm7")).toBe("@op/join op4=fm7");
    expect(formatOpJoinCommand("op4", "88")).toBe("@op/join op4=#88");
    expect(formatOpWithdrawCommand("op4", "88")).toBe("@op/withdraw op4=#88");
    expect(formatOpConcedeFailureCommand("op4")).toBe("@op/resolve op4=failure");

    const rawLines = [
      "Formation fm7: lance in scope 3, 2 member(s), parent fm2.",
      "  creation: understrength (2 of 4) — it still exists and still deploys",
      "  doctrine: understrength (2 of 4) — it still exists and still deploys",
      "Operation op4 declared by #42: window 1000-2000, notice 500.",
      "State: Declared.",
      "Objective: Secure Kirkwood Relay.",
      "Participants: 2 of 32.",
      "Legal targets: relay, escort.",
      "Stakes: 1.",
      "Bond: reserved on account #12 (not yet placed).",
      "Operation op5: window 3000-4000, notice 2500.",
      "You are entitled to defend within that window. No further detail is disclosed.",
    ];
    let folded: string[] = [];
    for (const line of rawLines) {
      const next = foldCampaignForcesAndOpsLines(folded, line);
      expect(next).not.toBeNull();
      folded = next!;
    }
    expect(foldCampaignForcesAndOpsLines(folded, "Random room chatter")).toBeNull();

    const desk = parseCampaignForcesAndOpsLines(folded);
    expect(desk.hasData).toBe(true);
    expect(desk.formations).toHaveLength(1);
    expect(desk.formations[0]?.parentId).toBe("fm2");
    expect(desk.formations[0]?.detachCommand).toBe("@force/detach fm7");
    expect(desk.formations[0]?.qualifications).toHaveLength(2);
    expect(desk.operations).toHaveLength(2);
    expect(desk.operations[0]?.activateCommand).toBe("@op/activate op4");
    expect(desk.operations[0]?.concedeCommand).toBeNull();
    expect(desk.operations[0]?.bondText).toContain("account #12");
    expect(desk.operations[1]?.noticeOnly).toBe(true);
  });

  it("Wave OQ: computes refining margins, corridor hazard trade opportunities, and bay damage triage presets", () => {
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      portName: "Ceres Freeport",
      creditsMinor: 250_000,
      asks: [
        { goodId: "metals", itemName: "Refined Metals", quantity: 30, unitPriceMinor: 10_000, funded: true },
        { goodId: "carbon_ore", itemName: "Carbon Ore", quantity: 20, unitPriceMinor: 4_000, funded: true },
      ],
      bids: [
        { goodId: "metal_ore", itemName: "Metal Ore", quantity: 50, unitPriceMinor: 3_000, funded: true },
        { goodId: "metals", itemName: "Refined Metals", quantity: 40, unitPriceMinor: 11_000, funded: true },
        { goodId: "structural_alloys", itemName: "Structural Alloys", quantity: 20, unitPriceMinor: 20_000, funded: true },
      ],
      stowage: {
        cargoKg: 20_000,
        cargoMaxKg: 100_000,
        cargoLines: [
          { good: "metal_ore", qty: 25 },
          { good: "metals", qty: 10 },
        ],
      },
      locker: {
        open: true,
        items: [{ good: "metal_ore", qty: 5 }],
      },
      marketBulletins: {
        byGood: {
          metals: [
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 15_000, bidQty: 40, bestAskMinor: null, askQty: 0, isCurrentPort: false },
          ],
          structural_alloys: [
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 22_000, bidQty: 25, bestAskMinor: null, askQty: 0, isCurrentPort: false },
          ],
        },
      },
    };

    const margins = analyzeRefiningMargins(trade);
    const metalsRow = margins.find((r) => r.recipeId === "metals");
    expect(metalsRow).toBeDefined();
    expect(metalsRow?.stowedBatches).toBe(3); // 25 hold + 5 locker = 30 metal_ore -> 3 batches of 10
    expect(metalsRow?.verdict).toBe("ask_fee"); // 4 * 150cr = 600cr vs 10 * 30cr = 300cr -> +300cr/batch before the fee
    expect(metalsRow?.smeltVsRawDeltaMinor).toBe(30_000);
    expect(metalsRow?.quoteCommand).toBe("+works/quote metals 3");
    expect(metalsRow?.orderCommand).toBe("+works/order metals 3");

    const opps = rankCorridorTradeOpportunities(trade, 6);
    expect(opps.length).toBeGreaterThanOrEqual(1);
    expect(opps[0]?.goodId).toBe("metals");
    expect(opps[0]?.corridorId).toBe("ceres_stickney");
    expect(opps[0]?.riskTier).toBe("high");
    expect(opps[0]?.recommendedQty).toBe(25); // 2500cr / 100cr = 25 (clamped by credits)
    expect(opps[0]?.tripProfitMinor).toBe(125_000);
    expect(opps[0]?.inspectCorridorCommand).toBe("@corridor/rules ceres_stickney");
    expect(opps[0]?.plotRouteCommand).toBe("+ship/plan stickney");

    const bayReport = parseBayLines([
      "Phoenix (#77) stands in a workshop.",
      "Condition: operational.",
      "armor hull  400.00cr  2h00",
      "mend reactor  650.00cr  3h30",
      "unjam autocannon  150.00cr  0h30",
      "rearm pdc  200.00cr  1h00",
      "replace sight  500.00cr  2h00",
      "The workshop has no visual sight, mark 1 in its stores; +market/list the yard, or bring one in the hold.",
      "all  10,900.00cr  9h00",
    ]);
    const triage = buildBayTriagePlan(bayReport, 100_000, ["hull", "reactor"]);
    expect(triage.flightReady.jobCount).toBe(2);
    expect(triage.flightReady.estimatedCostMinor).toBe(105_000);
    expect(triage.flightReady.affordable).toBe(false);
    expect(triage.flightReady.shortfallMinor).toBe(5_000);
    expect(triage.flightReady.estimatedTimeText).toBe("5h30");
    expect(triage.combatReady.jobCount).toBe(2);
    expect(triage.combatReady.estimatedCostMinor).toBe(35_000);
    expect(triage.combatReady.leftOut).toBe("1 without a part in the stores");
    expect(triage.combatReady.tokens).toEqual(["autocannon", "pdc"]);
    expect(triage.combatReady.missingStorePartsCount).toBe(1);
    expect(triage.fullOverhaul.jobCount).toBe(4);
    // The server's own total, with the sight at its list price.
    expect(buildBayStripVsRepairPlan(bayReport, null).totalRepairCostMinor).toBe(1_090_000);
    expect(triage.selected.jobCount).toBe(2);
    expect(triage.selected.orderCommand).toBe("+bay/order #77=hull,reactor");
  });

  it("reads the server's own words for a part the stores lack, and orders one store part at a time (B-091)", () => {
    const source = readFileSync(resolve(process.cwd(), "../crates/tacsim/src/port/bay_work/mod.rs"), "utf8");
    const noPart = /NO_PART: &str =\s*"([^"]+)"/.exec(source)?.[1]?.replace("{part}", "visual sight, mark 1") ?? "";
    const noStores = /stores_of\(ctx\.w, facility\)\.ok_or\("([^"]+)"\)/.exec(source)?.[1] ?? "";
    expect(noPart).toContain("The workshop has no visual sight");
    expect(noStores).toContain("keeps no stores");

    // As `show` in `bay_work/command.rs` prints a job and the line of its part.
    const quote = (sightLine: string): ReturnType<typeof parseBayLines> =>
      parseBayLines([
        "Phoenix (#77) stands in a workshop.",
        "  replace sight                          400.00cr  4h00",
        `    ${sightLine}`,
        "  replace radar                          400.00cr  4h00",
        "    the part                         9,000.00cr  from the workshop's stores",
        "  replace pdc                            400.00cr  4h00",
        "    the part                         7,000.00cr  from the workshop's stores",
        "  unjam autocannon                       150.00cr  0h30",
      ]);
    for (const sentence of [noPart, noStores]) {
      const bay = quote(sentence);
      expect(bay.quotedJobs.map((j) => j.storePartUnavailable)).toEqual([sentence, null, null, null]);
      expect(foldBayLines(["Phoenix (#77) stands in a workshop."], `    ${sentence}`)).toHaveLength(2);

      // The server refuses an order with the missing part, and one with two parts from its stores.
      const plan = buildBayTriagePlan(bay, 5_000_000, ["sight", "radar", "pdc"]);
      expect(plan.fullOverhaul.orderCommand).toBe("+bay/order #77=radar,autocannon");
      expect(plan.fullOverhaul.jobCount).toBe(2);
      expect(plan.fullOverhaul.estimatedCostMinor).toBe(40_000 + 900_000 + 15_000);
      expect(plan.fullOverhaul.leftOut).toBe("1 without a part in the stores, 1 for a later order");
      expect(buildBayBulkOrder(bay, "phoenix").command).toBe("+bay/order phoenix=radar,autocannon");
      expect(buildBayBulkOrder(bay, "#77", ["rebuild", "replace"]).command).toBe("+bay/order #77=radar");
      expect(buildBayBulkOrder(bay, "#78")).toEqual({ command: "+bay/order #78=all", leftOut: "" });
      expect(plan.selected.missingStorePartsCount).toBe(1);
      expect(plan.selected.laterStorePartsCount).toBe(1);

      const steps = buildRefitCashflowSequencer(bay, 5_000_000, "#77");
      expect(steps.maxAffordableOrderCommand).toBe("+bay/order #77=autocannon,pdc");
      expect(steps.blockedByPartCount).toBe(2);

      // The refusal of an order is the same sentence, with no job above it and no indent.
      const lines = [
        "Phoenix (#77) stands in a workshop.",
        "  replace sight                          400.00cr  4h00",
        `    ${sentence}`,
        "  rearm pdc                              150.00cr  0h30",
      ];
      expect(foldBayLines(lines, sentence)).toBeNull();
      const refused = parseBayLines([...lines, sentence]);
      expect(refused.quotedJobs.map((j) => j.storePartUnavailable)).toEqual([sentence, null]);
      expect(buildBayTriagePlan(refused, 0).fullOverhaul.orderCommand).toBe("+bay/order #77=pdc");
    }
  });

  it("Wave OR: computes multi-stage ore haul compression pipelines and shipyard/refit BOM procurement plans", () => {
    // Every single shipped Yard + Works recipe must parse cleanly into >= 1 BOM ingredient.
    for (const r of [...YARD_RECIPES, ...WORKS_RECIPES]) {
      const parsed = parseRecipeInputsSummary(r.inputsSummary);
      expect(parsed.length, `recipe ${r.id}`).toBeGreaterThanOrEqual(1);
    }

    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      portName: "Ceres Freeport",
      creditsMinor: 350_000,
      asks: [
        { listingId: 501, goodId: "structural_alloys", itemName: "Structural Alloys", quantity: 3, unitPriceMinor: 38_000, funded: true },
        { listingId: 502, goodId: "structural_alloys", itemName: "Structural Alloys", quantity: 10, unitPriceMinor: 42_000, funded: true },
        { listingId: 503, goodId: "industrial_parts", itemName: "Industrial Parts", quantity: 10, unitPriceMinor: 45_000, funded: true },
        { listingId: 504, goodId: "instrument_boards", itemName: "Instrument Boards", quantity: 2, unitPriceMinor: 90_000, funded: true },
        { listingId: 505, goodId: "carbon_ore", itemName: "Carbon Ore", quantity: 20, unitPriceMinor: 5_000, funded: true },
      ],
      bids: [
        { goodId: "metal_ore", itemName: "Metal Ore", quantity: 100, unitPriceMinor: 7_000, funded: true },
        { goodId: "metals", itemName: "Refined Metals", quantity: 100, unitPriceMinor: 21_000, funded: true },
        { goodId: "structural_alloys", itemName: "Structural Alloys", quantity: 100, unitPriceMinor: 42_000, funded: true },
        { goodId: "industrial_parts", itemName: "Industrial Parts", quantity: 100, unitPriceMinor: 48_000, funded: true },
      ],
      stowage: {
        cargoKg: 75_000,
        cargoMaxKg: 100_000,
        cargoLines: [
          { good: "metal_ore", qty: 50 },
          { good: "metals", qty: 25 },
          { good: "structural_alloys", qty: 2 },
        ],
      },
      locker: {
        open: true,
        items: [{ good: "industrial_parts", qty: 1 }],
      },
    };

    const pipelines = buildOreHaulPipelinePlan(trade);
    const metalPipe = pipelines.find((p) => p.id === "metal_ore_chain");
    expect(metalPipe).toBeDefined();
    expect(metalPipe?.isPreview).toBe(false);
    expect(metalPipe?.stowedQty).toBe(50);
    expect(metalPipe?.stage1Batches).toBe(5); // 50 metal_ore -> 20 metals (10 WU)
    expect(metalPipe?.stage1OutputQty).toBe(20);
    expect(metalPipe?.stage1MassSavedTonnes).toBe(30); // 50t - 20t
    expect(metalPipe?.stage1VolumeSavedLiters).toBe(17_000); // 50*500 - 20*400 = 25000 - 8000
    expect(metalPipe?.stage2Batches).toBe(4); // 20 metals -> 16 structural_alloys (+36 WU = 46 WU)
    expect(metalPipe?.stage2OutputQty).toBe(16);
    expect(metalPipe?.stage2TotalWorkUnits).toBe(46);
    expect(metalPipe?.stage2MassSavedTonnes).toBe(34); // 50t - 16t
    expect(metalPipe?.stage2VolumeSavedLiters).toBe(20_200); // 25000 - 16*300
    expect(metalPipe?.bestStage).toBe("stage2"); // 16*420cr=6720cr vs 20*210cr=4200cr vs 50*70cr=3500cr
    expect(metalPipe?.stage2DeltaVsRawMinor).toBe(322_000);
    expect(metalPipe?.stage1QuoteCommand).toBe("+works/quote metals 5");
    expect(metalPipe?.stage1OrderCommand).toBe("+works/order metals 5");
    expect(metalPipe?.stage2QuoteCommand).toBe("+works/quote structural_alloys 4");

    // Verify fittings chain accurately accounts for carbon_ore aux input and bulky crated volume expansion
    const fittingsPipe = pipelines.find((p) => p.id === "metals_fittings_chain");
    expect(fittingsPipe).toBeDefined();
    expect(fittingsPipe?.stage1Batches).toBe(5); // 25 metals -> 20 structural_alloys
    expect(fittingsPipe?.stage2Batches).toBe(4); // 20 structural_alloys + 4 carbon_ore -> 20 industrial_parts
    expect(fittingsPipe?.stage2AuxInputNote).toContain("4 carbon_ore");
    expect(fittingsPipe?.stage2VolumeSavedLiters).toBeLessThan(0); // 20t industrial_parts = 46,000 L >> input 14,800 L

    // Shipyard hull BOM: tv_prospector needs 5 structural_alloys + 2 industrial_parts
    // Stowed: 2 structural_alloys (hold) + 1 industrial_parts (locker) -> 3/7 = 43% ready
    // Shortfall: 3 structural_alloys (@380cr on listing 501 = 1140cr) + 1 industrial_parts (@450cr on listing 503 = 450cr) = 1590cr
    const prospectorPlan = buildRecipeProcurementPlan(trade, "tv_prospector", 1);
    expect(prospectorPlan).not.toBeNull();
    expect(prospectorPlan?.isYard).toBe(true);
    expect(prospectorPlan?.readinessPct).toBe(43);
    expect(prospectorPlan?.allStowed).toBe(false);
    expect(prospectorPlan?.allLocallyBuyable).toBe(true);
    expect(prospectorPlan?.estimatedShortfallCostMinor).toBe(159_000);
    expect(prospectorPlan?.affordable).toBe(true);
    expect(prospectorPlan?.quoteRecipeCommand).toBe("+yard/quote tv_prospector");
    expect(prospectorPlan?.orderRecipeCommand).toBe("+yard/order tv_prospector");
    const alloysIng = prospectorPlan?.ingredients.find((i) => i.goodId === "structural_alloys");
    expect(alloysIng?.shortfallQty).toBe(3);
    expect(alloysIng?.marketQuoteCommand).toBe("+market/quote 501=3");

    // Multi-batch Works BOM with tiered asks & credit shortfall: 2x mount_laser
    // Needs 4 structural_alloys (have 2 -> need 2 @380cr=760cr), 4 industrial_parts (have 1 -> need 3 @450cr=1350cr), 2 instrument_boards (have 0 -> need 2 @900cr=1800cr) = 3910cr > 3500cr
    const laserPlan = buildRecipeProcurementPlan(trade, "mount_laser", 2);
    expect(laserPlan?.isYard).toBe(false);
    expect(laserPlan?.batches).toBe(2);
    expect(laserPlan?.totalWorkUnits).toBe(320);
    expect(laserPlan?.estimatedShortfallCostMinor).toBe(391_000);
    expect(laserPlan?.affordable).toBe(false);
    expect(laserPlan?.creditShortfallMinor).toBe(41_000);
    expect(laserPlan?.quoteRecipeCommand).toBe("+works/quote mount_laser 2");
    expect(laserPlan?.orderRecipeCommand).toBe("+works/order mount_laser 2");

    // Ranked procurement list surfaces fully stowed builds (mount_mg needs 1 industrial_parts -> 100% stowed!) first
    const ranked = rankProcurementReadyRecipes(trade, "all", 5);
    expect(ranked.length).toBe(5);
    expect(ranked[0]?.recipeId).toBe("mount_mg");
    expect(ranked[0]?.allStowed).toBe(true);
    expect(ranked[0]?.readinessPct).toBe(100);
  });

  it("Wave OS: computes volume-clamped round-trip net profit circuits and Co-op buyout progress forecast", () => {
    const coop = parseCoopStatementLines([
      "Statement: the Phoenix (CR-77), First Captain program.",
      "Terms: stake 5,000.00cr; 250‰ of trading margin; buyout 50,000.00cr.",
      "Sales: 4; margin 8,000.00cr; Co-op share paid 2,000.00cr.",
      "Cash: 20,000.00cr available; the buyout is 50,000.00cr.",
      "Charter: in force.",
    ]);
    expect(coop.hasStatement).toBe(true);
    expect(coop.sharePermille).toBe(250);
    expect(coop.buyoutMinor).toBe(5_000_000);

    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      portName: "Ceres Freeport",
      creditsMinor: 2_000_000, // 20,000cr
      asks: [
        { listingId: 701, goodId: "metals", itemName: "Refined Metals", quantity: 120, unitPriceMinor: 15_000, funded: true },
        { listingId: 702, goodId: "propellant", itemName: "Reaction Mass", quantity: 100, unitPriceMinor: 4_000, funded: true },
        { listingId: 703, goodId: "provisions", itemName: "Crew Provisions", quantity: 200, unitPriceMinor: 1_000, funded: true },
      ],
      bids: [
        { goodId: "industrial_parts", itemName: "Yard Fittings", quantity: 100, unitPriceMinor: 48_000, funded: true },
      ],
      stowage: {
        cargoKg: 0,
        cargoMaxKg: 100_000, // 100 t mass limit
        cargoL: 0,
        cargoMaxL: 120_000, // 120,000 L volume limit
      },
      marketBulletins: {
        byGood: {
          metals: [
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 23_000, bidQty: 120, bestAskMinor: null, askQty: 0, isCurrentPort: false },
          ],
          industrial_parts: [
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: null, bidQty: 0, bestAskMinor: 38_000, askQty: 100, isCurrentPort: false },
          ],
        },
      },
    };

    const circuits = buildRoundTripCircuitPlan(trade, coop, 2, 5);
    expect(circuits).toHaveLength(1);
    const c = circuits[0]!;
    expect(c.destPortId).toBe("stickney");
    expect(c.corridorId).toBe("ceres_stickney");
    expect(c.riskTier).toBe("high");
    // Outbound metals: 100t mass-limited (100 * 400L = 40,000L <= 120,000L; 20,000cr / 150cr = 133t)
    expect(c.outbound.recommendedQty).toBe(100);
    expect(c.outbound.limitReason).toBe("mass");
    expect(c.outbound.legGrossProfitMinor).toBe(800_000); // 100 * 80cr
    expect(c.outbound.marketQuoteCommand).toBe("+market/quote 701=100");
    // Backhaul industrial_parts: 2,300 L/t -> cubes out at floor(120,000 / 2,300) = 52t!
    expect(c.backhaul).not.toBeNull();
    expect(c.backhaul?.recommendedQty).toBe(52);
    expect(c.backhaul?.limitReason).toBe("volume");
    expect(c.backhaul?.legGrossProfitMinor).toBe(520_000); // 52 * 100cr
    // Gross loop = 1,320,000 (13,200cr)
    // Operating (ceres<->stickney 24d, 24t prop, 2 crew): 24*4000 (96,000) + 48*1000 (48,000) = 144,000 (1,440cr)
    // Co-op share (250‰ of 1,320,000) = 330,000 (3,300cr)
    // Net take-home = 1,320,000 - 144,000 - 330,000 = 846,000 (8,460cr)
    expect(c.grossLoopProfitMinor).toBe(1_320_000);
    expect(c.operatingCostMinor).toBe(144_000);
    expect(c.coopShareDeductionMinor).toBe(330_000);
    expect(c.netTakeHomeMinor).toBe(846_000);
    expect(c.plotRouteCommand).toBe("+ship/plan stickney");
    expect(c.inspectCorridorCommand).toBe("@corridor/rules ceres_stickney");

    // Buyout forecaster: shortfall = 50,000cr - 20,000cr = 30,000cr (3,000,000 minor)
    // ceil(3,000,000 / 846,000) = 4 trips * 24d = 96 IC days
    const forecast = buildCoopBuyoutForecast(coop, trade, circuits);
    expect(forecast.hasCharter).toBe(true);
    expect(forecast.progressPct).toBe(40);
    expect(forecast.remainingShortfallMinor).toBe(3_000_000);
    expect(forecast.readyForBuyout).toBe(false);
    expect(forecast.tripsToBuyout).toBe(4);
    expect(forecast.estIcDaysToBuyout).toBe(96);
    expect(forecast.buyoutCommand).toBeNull();

    // Once captain has 50,000cr+, buyout becomes ready and emits +coop/buyout
    const readyForecast = buildCoopBuyoutForecast(coop, { ...trade, creditsMinor: 5_200_000 }, circuits);
    expect(readyForecast.readyForBuyout).toBe(true);
    expect(readyForecast.tripsToBuyout).toBe(0);
    expect(readyForecast.estIcDaysToBuyout).toBe(0);
    expect(readyForecast.buyoutCommand).toBe("+coop/buyout");
  });

  it("Wave OT: computes refit parts sourcing matrix (stowed vs buy vs craft) and bay strip-vs-repair appraisal", () => {
    expect(SHIPPED_REFIT_PARTS.length).toBe(16);
    for (const part of SHIPPED_REFIT_PARTS) {
      expect(WORKS_RECIPES.some((r) => r.id === part.worksRecipeId), part.partId).toBe(true);
    }

    const bayReport = parseBayLines([
      "Vanguard (#88) stands in a workshop.",
      "Condition: wreck.",
      "hull  damaged  120/400",
      "      laser  destroyed",
      "      thermal_sensor  intact",
      "      cannon  intact",
      "      ecm_pod  destroyed",
      "rebuild hull  45,000.00cr  18h00",
      "replace thermal_sensor  15,000.00cr  4h00",
      "The workshop has no thermal sight, mark 1 in its stores; +market/list the yard, or bring one in the hold.",
      "all  78,000.00cr  22h00",
      "Her bale after it: 2000 kg of alloys and 1000 kg of fittings left.",
    ]);

    const trade = {
      venueId: "stickney", clearedVenues: CLEARED.stickney,
      portName: "Stickney Yards",
      creditsMinor: 5_000_000,
      asks: [
        { listingId: 901, goodId: "tacsim.part.weapon.cannon_105", itemName: "105 mm cannon mount", quantity: 2, unitPriceMinor: 2_800_000, funded: true },
        { listingId: 902, goodId: "tacsim.part.sensor.thermal_mk1", itemName: "thermal sight, mark 1", quantity: 1, unitPriceMinor: 1_800_000, funded: true },
        { listingId: 903, goodId: "structural_alloys", itemName: "Structural Alloys", quantity: 50, unitPriceMinor: 40_000, funded: true },
        { listingId: 904, goodId: "industrial_parts", itemName: "Industrial Parts", quantity: 50, unitPriceMinor: 45_000, funded: true },
        { listingId: 905, goodId: "instrument_boards", itemName: "Instrument Boards", quantity: 20, unitPriceMinor: 90_000, funded: true },
        { listingId: 906, goodId: "strategic_ore", itemName: "Strategic Ore", quantity: 20, unitPriceMinor: 60_000, funded: true },
      ],
      bids: [
        { goodId: "structural_alloys", itemName: "Structural Alloys", quantity: 50, unitPriceMinor: 40_000, funded: true },
        { goodId: "industrial_parts", itemName: "Industrial Parts", quantity: 50, unitPriceMinor: 45_000, funded: true },
      ],
      stowage: {
        cargoKg: 5_000,
        cargoMaxKg: 100_000,
        cargoLines: [
          { good: "tacsim.part.weapon.laser_mk1", qty: 1 },
        ],
      },
    };

    const refitParts = buildBayRefitPartsPlan(trade, bayReport, "#88", 16);
    // The destroyed laser and ecm_pod and the thermal sight that the quote replaces are all needed.
    const laserRow = refitParts.find((p) => p.partId === "tacsim.part.weapon.laser_mk1");
    expect(laserRow).toBeDefined();
    expect(laserRow?.neededByCurrentBay).toBe(true);
    expect(laserRow?.verdict).toBe("stowed");
    expect(laserRow?.fitCommand).toBe("+bay/fit #88=laser tacsim.part.weapon.laser_mk1");

    const thermalRow = refitParts.find((p) => p.partId === "tacsim.part.sensor.thermal_mk1");
    expect(thermalRow?.neededByCurrentBay).toBe(true);
    expect(thermalRow?.verdict).toBe("ask_fee"); // 3*600 + 2*900 + 3*450 = 4,950cr of inputs < 18,000cr local ask
    expect(thermalRow?.marketQuoteCommand).toBe("+market/quote 902=1");
    expect(thermalRow?.worksQuoteCommand).toBe("+works/quote sight_thermal");

    const cannonRow = refitParts.find((p) => p.partId === "tacsim.part.weapon.cannon_105");
    expect(cannonRow?.verdict).toBe("ask_fee");
    expect(cannonRow?.marketQuoteCommand).toBe("+market/quote 901=1");
    expect(cannonRow?.worksQuoteCommand).toBe("+works/quote mount_105");

    // Strip vs Repair appraisal: crippled hull with 78,000cr repair vs 46,000cr of intact parts -> strip_first!
    const stripPlan = buildBayStripVsRepairPlan(bayReport, trade, "#88");
    expect(stripPlan.verdict).toBe("strip_first");
    expect(stripPlan.strippableCount).toBe(2); // thermal_sensor and cannon; laser and ecm_pod are destroyed
    expect(stripPlan.totalRepairCostMinor).toBe(7_800_000);
    expect(stripPlan.totalIntactPartsValueMinor).toBe(4_600_000); // 18,000cr + 28,000cr
    const cannonStrip = stripPlan.parts.find((p) => p.componentName === "cannon");
    expect(cannonStrip?.stripCommand).toBe("+bay/strip #88=cannon");
    const ecmStrip = stripPlan.parts.find((p) => p.componentName === "ecm_pod");
    expect(ecmStrip?.strippable).toBe(false);
    expect(ecmStrip?.stripCommand).toBeNull();

    // Lightly damaged hull -> repair worthwhile!
    const lightBay = parseBayLines([
      "Vanguard (#88) stands in a workshop.",
      "Condition: operational.",
      "hull  damaged  360/400",
      "      cannon  intact",
      "armor hull  500.00cr  1h00",
      "all  500.00cr  1h00",
    ]);
    const lightPlan = buildBayStripVsRepairPlan(lightBay, trade, "#88");
    expect(lightPlan.verdict).toBe("repair");
  });

  it("Wave OU: computes mining full-hold ore yield rankings, claim urgency, and Bay munitions restock plans", () => {
    expect(SHIPPED_MINING_ORES.length).toBe(4);
    expect(SHIPPED_MUNITIONS.length).toBe(7);
    for (const mun of SHIPPED_MUNITIONS) {
      expect(WORKS_RECIPES.some((r) => r.id === mun.worksRecipeId), mun.goodId).toBe(true);
    }

    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      portName: "Ceres Freeport",
      creditsMinor: 2_000_000,
      asks: [
        { listingId: 1001, goodId: "ammo_he_105", itemName: "105 mm HE rounds", quantity: 100, unitPriceMinor: 15_000, funded: true },
        { listingId: 1002, goodId: "ammo_ball_762", itemName: "7.62 mm ball, boxed", quantity: 50, unitPriceMinor: 2_500, funded: true },
        { listingId: 1003, goodId: "structural_alloys", itemName: "Structural Alloys", quantity: 50, unitPriceMinor: 40_000, funded: true },
        { listingId: 1004, goodId: "carbon_ore", itemName: "Carbon Ore", quantity: 50, unitPriceMinor: 5_000, funded: true },
        { listingId: 1005, goodId: "volatiles", itemName: "Water Ice", quantity: 50, unitPriceMinor: 10_000, funded: true },
      ],
      bids: [
        { goodId: "metal_ore", itemName: "Metal Ore", quantity: 200, unitPriceMinor: 7_000, funded: true },
        { goodId: "metals", itemName: "Refined Metals", quantity: 200, unitPriceMinor: 22_000, funded: true },
        { goodId: "strategic_ore", itemName: "Strategic Ore", quantity: 100, unitPriceMinor: 60_000, funded: true },
      ],
      stowage: {
        cargoKg: 20_000,
        cargoMaxKg: 100_000,
        cargoL: 10_000,
        cargoMaxL: 120_000,
        cargoLines: [
          { good: "metal_ore", qty: 20 },
          { good: "ammo_he_105", qty: 10 },
          { good: "ammo_ball_762", qty: 5 },
        ],
      },
    };

    const extDesk = parseExtractionDeskLines([
      "deposit#0123456789abcdef - metal_ore at #42",
      "deposit#0123456789abcdef: grade band rich | reserve band deep",
    ]);
    const claims = parseMiningClaimsLines([
      "Your claims (2 of 4):",
      "kerwan block A: term to day 90; worked 20 of 20 t.",
      "kerwan block B: term to day 95; worked 5 of 20 t.",
    ]);

    const mining = buildMiningYieldAdvisor(trade, extDesk, claims);
    expect(mining.ores).toHaveLength(4);
    expect(mining.bestOreGood).toBe("strategic_ore"); // 100t * 600cr = 60,000cr/hold
    expect(mining.bestFullHoldRevenueMinor).toBe(6_000_000);
    const metalOre = mining.ores.find((o) => o.oreGood === "metal_ore");
    expect(metalOre?.fullHoldRawValueMinor).toBe(700_000);
    expect(metalOre?.fullHoldRefinedValueMinor).toBe(880_000); // 100t -> 40t metals @ 220cr, before the fee
    expect(metalOre?.stowedTonnes).toBe(20);
    expect(metalOre?.matchingDepositCount).toBe(1);
    expect(metalOre?.topDepositGradeBand).toBe("rich");
    expect(metalOre?.surveyCommand).toBe("@survey deposit#0123456789abcdef");
    expect(metalOre?.cycleCommand).toBe("@extract/cycle deposit#0123456789abcdef");
    expect(metalOre?.worksQuoteCommand).toBe("+works/quote metals 2");
    expect(mining.claimsUrgency.totalClaims).toBe(2);
    expect(mining.claimsUrgency.renewalReadyCount).toBe(1);
    expect(mining.claimsUrgency.workFloorRemainingTonnes).toBe(15);
    expect(mining.refreshClaimsCommand).toBe("+claim/list");

    const bayReport = parseBayLines([
      "Vanguard (#88) stands in a workshop.",
      "Condition: operational.",
      "hull  intact  400/400",
      "      cannon_105  intact  15/40 rounds",
      "      coax_mg  intact  1250/2000 rounds",
      "rearm cannon_105 (25 rounds, 25 ammo_he_105)  6.25cr  0h30",
    ]);
    const munPlan = buildMunitionsRestockPlan(trade, bayReport, "#88");
    expect(munPlan.hasAnyBayAmmoShortage).toBe(true);
    expect(munPlan.bayRearmCommand).toBe("+bay/order #88=rearm");

    // 105mm: missing 25 rounds (1 rd/unit) -> needs 25, stowed 10 -> shortfall 15
    const he105 = munPlan.rows.find((r) => r.goodId === "ammo_he_105");
    expect(he105?.missingRoundsInBay).toBe(25);
    expect(he105?.unitsNeededForBay).toBe(25);
    expect(he105?.stowedUnits).toBe(10);
    expect(he105?.shortfallUnits).toBe(15);
    expect(he105?.verdict).toBe("ask_fee"); // 1 batch (40 rounds) costs 550cr inputs vs 40*150cr=6000cr ask
    expect(he105?.marketQuoteCommand).toBe("+market/quote 1001=15");
    expect(he105?.worksQuoteCommand).toBe("+works/quote he_105");

    // 7.62mm ball: missing 750 rounds (100 rds/box) -> ceil(750/100) = 8 boxes needed, stowed 5 -> shortfall 3
    const ball762 = munPlan.rows.find((r) => r.goodId === "ammo_ball_762");
    expect(ball762?.missingRoundsInBay).toBe(750);
    expect(ball762?.unitsNeededForBay).toBe(8);
    expect(ball762?.shortfallUnits).toBe(3);
    expect(ball762?.marketQuoteCommand).toBe("+market/quote 1002=3");
  });

  it("Wave OV: computes cargo portfolio liquidation vs haul vs refine and Port Locker rent break-even", () => {
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      hullDocked: true,
      hullPort: "ceres_port",
      portName: "Ceres Freeport",
      creditsMinor: 100_000,
      bids: [
        { listingId: 1101, goodId: "metal_ore", itemName: "Metal Ore", quantity: 40, unitPriceMinor: 7_000, funded: true },
        { listingId: 1102, goodId: "metals", itemName: "Refined Metals", quantity: 40, unitPriceMinor: 20_000, funded: true },
        { listingId: 1103, goodId: "volatiles", itemName: "Water Ice", quantity: 30, unitPriceMinor: 11_000, funded: true },
      ],
      stowage: {
        cargoKg: 30_000,
        cargoMaxKg: 100_000,
        cargoLines: [
          { good: "metal_ore", qty: 20, movableQty: 20 },
          { good: "volatiles", qty: 10, movableQty: 10 },
        ],
      },
      locker: {
        open: true,
        massKg: 10_000,
        massLimitKg: 20_000,
        volumeL: 14_000,
        volumeLimitL: 40_000,
        rateMinor: 1_000, // 10cr/day for 10t
        arrearsMinor: 0,
        items: [
          { good: "metals", qty: 10, movableQty: 10 },
        ],
      },
      marketBulletins: {
        byGood: {
          metals: [
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 28_000, bidQty: 40, bestAskMinor: null, askQty: 0, isCurrentPort: false },
          ],
          volatiles: [
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 9_000, bidQty: 40, bestAskMinor: null, askQty: 0, isCurrentPort: false },
          ],
        },
      },
    };

    const liq = buildCargoLiquidationPlan(trade);
    expect(liq.rows).toHaveLength(3);

    // metal_ore (20t in hold): local 20*70cr=1400cr vs refine 2 batches -> 8t metals @280cr (Stickney) = 2240cr before the works fee, so it is no part of the plan
    const oreRow = liq.rows.find((r) => r.goodId === "metal_ore");
    expect(oreRow?.bestAction).toBe("sell_local");
    expect(oreRow?.bestValueMinor).toBe(140_000);
    expect(oreRow?.refineBatches).toBe(2);
    expect(oreRow?.refinedValueMinor).toBe(224_000);
    expect(oreRow?.sellLocalCommand).toBe("+market/sell 1101=20");
    expect(oreRow?.refineQuoteCommand).toBe("+works/quote metals 2");

    // metals (10t in locker): local 2000cr vs Stickney 2800cr (+800cr uplift!) -> haul_remote!
    const metRow = liq.rows.find((r) => r.goodId === "metals");
    expect(metRow?.lockerQty).toBe(10);
    expect(metRow?.bestAction).toBe("haul_remote");
    expect(metRow?.haulUpliftMinor).toBe(80_000);
    expect(metRow?.plotHaulCommand).toBe("+ship/plan stickney");
    expect(metRow?.sellLocalCommand).toBeNull(); // a sale takes from the hold, and all 10t are in the locker

    // volatiles (10t in hold): local 1100cr > Stickney 900cr -> sell_local!
    const volRow = liq.rows.find((r) => r.goodId === "volatiles");
    expect(volRow?.bestAction).toBe("sell_local");
    expect(volRow?.sellLocalCommand).toBe("+market/sell 1103=10");

    // Locker economics: 10t / 20t = 50% Mass-bound, 10cr/day rent, 800cr uplift -> 80 IC days break-even!
    const lk = buildLockerEconomicsAdvisor(trade, liq);
    expect(lk.isOpen).toBe(true);
    expect(lk.status).toBe("healthy");
    expect(lk.utilizationPct).toBe(50);
    expect(lk.bindingConstraint).toBe("Mass");
    expect(lk.dailyRentMinor).toBe(1_000);
    expect(lk.breakEvenHoldDays).toBe(80);
    expect(lk.checkLockerCommand).toBe("+locker");
    expect(lk.openLockerCommand).toBeNull();

    // Arrears alert + checkDebtsCommand when arrears > 0
    const arrearsLk = buildLockerEconomicsAdvisor(
      { ...trade, locker: { ...trade.locker, arrearsMinor: 2_500 } },
      liq,
    );
    expect(arrearsLk.status).toBe("arrears");
    expect(arrearsLk.checkDebtsCommand).toBe("+debts");
  });

  it("Wave OW: aggregates active Works/Yard order shortfalls and computes local market-making spreads", () => {
    const orders: Parameters<typeof buildIndustryQueueTracker>[0] = [
      {
        orderId: "12",
        facility: "works",
        recipe: "mount_laser",
        quantity: 1,
        stateText: "needs bill",
        phase: "needs_bill",
        progressDone: null,
        progressTotal: null,
        buyCommand: "+works/buy 12",
        collectCommand: "+works/collect 12",
        cancelCommand: "+works/cancel 12",
        shortfalls: [
          { goodSlug: "structural_alloys", requiredQty: 2 },
          { goodSlug: "industrial_parts", requiredQty: 2 },
          { goodSlug: "instrument_boards", requiredQty: 1 },
        ],
      },
      {
        orderId: "14",
        facility: "yard",
        recipe: "tv_escort",
        quantity: 1,
        stateText: "needs bill",
        phase: "needs_bill",
        progressDone: null,
        progressTotal: null,
        buyCommand: "+yard/buy 14",
        collectCommand: "+yard/collect 14",
        cancelCommand: "+yard/cancel 14",
        shortfalls: [
          { goodSlug: "structural_alloys", requiredQty: 3 },
          { goodSlug: "industrial_parts", requiredQty: 1 },
        ],
      },
      {
        orderId: "9",
        facility: "works",
        recipe: "metals",
        quantity: 2,
        stateText: "ready to collect",
        phase: "ready",
        progressDone: 4,
        progressTotal: 4,
        buyCommand: "+works/buy 9",
        collectCommand: "+works/collect 9",
        cancelCommand: "+works/cancel 9",
        shortfalls: [],
      },
    ];

    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      hullDocked: true,
      hullPort: "ceres_port",
      portName: "Ceres Freeport",
      creditsMinor: 300_000,
      asks: [
        { listingId: 1201, goodId: "structural_alloys", itemName: "Structural Alloys", quantity: 10, unitPriceMinor: 40_000, funded: true },
        { listingId: 1202, goodId: "industrial_parts", itemName: "Industrial Parts", quantity: 10, unitPriceMinor: 45_000, funded: true },
        { listingId: 1203, goodId: "instrument_boards", itemName: "Instrument Boards", quantity: 5, unitPriceMinor: 110_000, funded: true },
        { listingId: 1204, goodId: "metals", itemName: "Refined Metals", quantity: 50, unitPriceMinor: 26_000, funded: true },
      ],
      bids: [
        { listingId: 1210, goodId: "instrument_boards", itemName: "Instrument Boards", quantity: 5, unitPriceMinor: 80_000, funded: true },
        { listingId: 1211, goodId: "metals", itemName: "Refined Metals", quantity: 50, unitPriceMinor: 20_000, funded: true },
      ],
      stowage: {
        cargoKg: 2_000,
        cargoMaxKg: 100_000,
        cargoLines: [
          { good: "structural_alloys", qty: 2, movableQty: 2 },
          { good: "industrial_parts", qty: 1, movableQty: 1 },
        ],
      },
    };

    const queue = buildIndustryQueueTracker(orders, trade);
    expect(queue.activeOrderCount).toBe(3);
    expect(queue.readyCount).toBe(1);
    expect(queue.needsBillCount).toBe(2);
    expect(queue.deliverableOrderCount).toBe(2);
    // Priority action selects Collect #9 before Deliver or Buy
    expect(queue.priorityActionCommand).toBe("+works/collect 9");
    expect(queue.priorityRequiresConfirm).toBe(false);
    // Order #12 has 2 deliverables (structural_alloys + industrial_parts) -> +works/deliver 12=all
    expect(queue.orders.find((o) => o.orderId === "12")?.deliverCommand).toBe("+works/deliver 12=all");
    // Consolidated shortfalls across #12 + #14:
    // structural_alloys: need 5, stowed 2 -> net 3 @ 400cr = 1200cr
    // industrial_parts: need 3, stowed 1 -> net 2 @ 450cr = 900cr
    // instrument_boards: need 1, stowed 0 -> net 1 @ 1100cr = 1100cr
    // Total = 3200cr > 3000cr credits -> short 200cr
    expect(queue.totalEstimatedShortfallCostMinor).toBe(320_000);
    expect(queue.affordable).toBe(false);
    expect(queue.creditShortfallMinor).toBe(20_000);
    const alloyQsf = queue.consolidatedShortfalls.find((s) => s.goodId === "structural_alloys");
    expect(alloyQsf?.totalNeededQty).toBe(5);
    expect(alloyQsf?.netShortfallQty).toBe(3);
    expect(alloyQsf?.marketQuoteCommand).toBe("+market/quote 1201=3");

    // Market-maker spreads:
    // instrument_boards: bid 800cr / ask 1100cr -> inside bid 801cr / ask 1099cr (+298cr, 37% ROI -> wide!)
    // metals: bid 200cr / ask 260cr -> inside bid 201cr / ask 259cr (+58cr, 29% ROI -> wide!)
    const spreads = buildMarketMakerSpreadAdvisor(trade, 6);
    expect(spreads).toHaveLength(2);
    expect(spreads[0]?.goodId).toBe("instrument_boards");
    expect(spreads[0]?.suggestedBidMinor).toBe(80_100);
    expect(spreads[0]?.suggestedAskMinor).toBe(109_900);
    expect(spreads[0]?.suggestedBidCrText).toBe("801");
    expect(spreads[0]?.suggestedAskCrText).toBe("1099");
    expect(spreads[0]?.tier).toBe("wide");
    expect(spreads[0]?.depthCommand).toBe("+market/depth tacsim:instrument_boards");
    expect(spreads[0]?.historyCommand).toBe("+market/history tacsim:instrument_boards");
  });

  it("Wave OX: computes voyage pre-flight supply readiness and delinquent-first debt solvency paydown plan", () => {
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      portName: "Ceres Freeport",
      creditsMinor: 250_000, // 2,500cr
      asks: [
        { listingId: 1301, goodId: "propellant", itemName: "Reaction Mass", quantity: 100, unitPriceMinor: 4_000, funded: true },
        { listingId: 1302, goodId: "provisions", itemName: "Crew Provisions", quantity: 200, unitPriceMinor: 1_000, funded: true },
      ],
      stowage: {
        propellantKg: 10_000, // 10t on board
        propellantMaxKg: 80_000,
        provisionsCrewDays: 20, // 20d on board
        provisionsMaxCrewDays: 120,
      },
      locker: {
        open: true,
        arrearsMinor: 10_000, // 100cr locker arrears
      },
    };

    const bayReport = parseBayLines([
      "Phoenix (#77) stands in a workshop.",
      "Condition: operational.",
      "hull  damaged  300/400",
      "      cannon_105  intact  10/40 rounds",
      "armor hull  400.00cr  2h00",
      "rearm cannon_105 (30 rounds, 30 ammo_he_105)  7.50cr  0h30",
    ]);

    const preflight = buildVoyagePreflightChecklist(trade, "stickney", bayReport, "#77");
    expect(preflight.status).toBe("needs_repair");
    expect(preflight.havePropellantTonnes).toBe(10);
    expect(preflight.haveProvisionsDays).toBe(20);
    expect(preflight.hullDamaged).toBe(true);
    expect(preflight.ordnanceShort).toBe(true);
    expect(preflight.inspectBayCommand).toBe("+bay #77");
    expect(preflight.rearmBayCommand).toBe("+bay/order #77=rearm");
    expect(preflight.plotRouteCommand).toBe("+ship/plan stickney");
    expect(preflight.advisoryNote).toContain("Run +ship/plan stickney");

    // B-027: a full tank, full stores and a sound hull still clear nothing. The client has no true burn.
    const fueled = buildVoyagePreflightChecklist(
      { ...trade, stowage: { ...trade.stowage, propellantKg: 80_000, provisionsCrewDays: 120 } },
      "stickney",
      null,
      "#77",
    );
    expect(fueled.status).toBe("plan_required");
    expect(fueled.statusLabel).toBe("Run +ship/plan");

    // Debt solvency plan: delinquent debt #42 (3,000cr) + normal debt #19 (1,000cr) = 4,000cr total vs 2,500cr cash: the list holds the locker's rent -> delinquent_urgent!
    const debts = [
      { id: "19", amountText: "1,000.00cr", creditor: "Ceres Port", state: "due" as const, payCommand: "+debts/pay 19" },
      { id: "42", amountText: "3,000.00cr", creditor: "Co-op Trust", state: "delinquent" as const, payCommand: "+debts/pay 42" },
    ];
    const mockCircuit = {
      id: "ceres_stickney",
      originPortId: "ceres",
      originPortName: "Ceres Freeport",
      destPortId: "stickney",
      destPortName: "Stickney Yards",
      corridorId: "ceres_stickney",
      riskTier: "high" as const,
      hazardHint: "hazard 4",
      roundTripIcDays: 24,
      estPropellantTonnes: 24,
      estProvisionsCrewDays: 48,
      propellantCostMinor: 96_000,
      provisionsCostMinor: 48_000,
      operatingCostMinor: 144_000,
      outbound: { goodId: "metals", itemLabel: "Metals", buyPortName: "Ceres", sellPortName: "Stickney", buyUnitMinor: 15_000, sellUnitMinor: 23_000, unitMarginMinor: 8_000, recommendedQty: 100, limitReason: "mass" as const, volumePerUnitL: 400, legGrossProfitMinor: 800_000, buyListingId: null, marketQuoteCommand: null },
      backhaul: null,
      grossLoopProfitMinor: 800_000,
      coopSharePermille: 0,
      coopShareDeductionMinor: 0,
      netTakeHomeMinor: 80_000, // 800cr/trip
      netMinorPerIcDay: 3_333,
      plotRouteCommand: "+ship/plan stickney",
      inspectCorridorCommand: "@corridor/rules ceres_stickney",
    };

    const solvency = buildDebtSolvencyPlan(debts, trade, [mockCircuit]);
    expect(solvency.status).toBe("delinquent_urgent");
    expect(solvency.delinquentCount).toBe(1);
    expect(solvency.totalObligationsMinor).toBe(400_000);
    expect(solvency.shortfallToDebtFreeMinor).toBe(150_000);
    // Delinquent #42 MUST sort first!
    expect(solvency.priorityDebt?.id).toBe("42");
    expect(solvency.priorityDebt?.payCommand).toBe("+debts/pay 42");
    // 150,000 / 80,000 -> 2 trips * 24d = 48 IC days
    expect(solvency.tripsToDebtFree).toBe(2);
    expect(solvency.estIcDaysToDebtFree).toBe(48);
  });

  it("Wave OY: solves optimal dense+bulky cargo mix bonus and stacks same-destination haulage contracts", () => {
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      portName: "Ceres Freeport",
      creditsMinor: 10_000_000, // 100,000cr (unconstrained by cash so mass/volume optimization shines)
      asks: [
        { listingId: 1401, goodId: "instrument_boards", itemName: "Instrument Boards", quantity: 80, unitPriceMinor: 85_000, funded: true },
        { listingId: 1402, goodId: "structural_alloys", itemName: "Structural Alloys", quantity: 100, unitPriceMinor: 35_000, funded: true },
      ],
      stowage: {
        cargoKg: 0,
        cargoMaxKg: 100_000, // 100 t
        cargoL: 0,
        cargoMaxL: 120_000, // 120,000 L
      },
      marketBulletins: {
        byGood: {
          instrument_boards: [
            // +250cr/t margin, 2,550 L/t -> cubes out alone at 47t (11,750cr)
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 110_000, bidQty: 80, bestAskMinor: null, askQty: 0, isCurrentPort: false },
          ],
          structural_alloys: [
            // +120cr/t margin, 300 L/t -> weighs out alone at 100t (12,000cr)
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 47_000, bidQty: 100, bestAskMinor: null, askQty: 0, isCurrentPort: false },
          ],
        },
      },
    };

    // Exact 2-good dense+bulky vertex: 40t instrument_boards (102,000 L) + 60t structural_alloys (18,000 L)
    // = 100t mass (100%) + 120,000 L volume (100%) = 17,200cr vs single-good best 12,000cr (+5,200cr mix bonus!)
    const mix = buildOptimalCargoMixPlan(trade, "stickney");
    expect(mix.massUtilizationPct).toBe(100);
    expect(mix.volumeUtilizationPct).toBe(100);
    expect(mix.singleGoodBestProfitMinor).toBe(1_200_000);
    expect(mix.totalExpectedProfitMinor).toBe(1_720_000);
    expect(mix.mixProfitBonusMinor).toBe(520_000);
    expect(mix.allocations).toHaveLength(2);
    const boardsAlloc = mix.allocations.find((a) => a.goodId === "instrument_boards");
    const alloysAlloc = mix.allocations.find((a) => a.goodId === "structural_alloys");
    expect(boardsAlloc?.allocatedQty).toBe(40);
    expect(boardsAlloc?.marketQuoteCommand).toBe("+market/quote 1401=40");
    expect(alloysAlloc?.allocatedQty).toBe(60);
    expect(alloysAlloc?.marketQuoteCommand).toBe("+market/quote 1402=60");

    // Stack a 20t Stickney haulage job (pays 4,000cr, bond 500cr) + ignore a Luna job
    const jobs = [
      { id: "h1", kind: "haul", subject: "20 t alloys to Stickney Yards", payText: "4,000.00cr", bondText: "500.00cr", termText: "10d", poster: "Exchange", takeCommand: "+haul/accept #501", primaryLabel: "Take Haul", primaryCommand: "+haul/accept #501", previewCommand: null },
      { id: "h2", kind: "haul", subject: "carry 30 water ice to Aitken Highport", payText: "5,000.00cr", bondText: "500.00cr", termText: "14d", poster: "Exchange", takeCommand: "+haul/accept #502", primaryLabel: "Take Haul", primaryCommand: "+haul/accept #502", previewCommand: null },
    ];
    const stacked = buildJobAndTradeStackPlan(jobs, trade, "stickney");
    expect(stacked.matchedJobCount).toBe(1);
    expect(stacked.guaranteedJobPayMinor).toBe(400_000);
    expect(stacked.reservedJobMassKg).toBe(20_000);
    expect(stacked.speculativeCargoProfitMinor).toBeGreaterThan(1_000_000);
    expect(stacked.combinedVoyageGrossMinor).toBe(stacked.guaranteedJobPayMinor + stacked.speculativeCargoProfitMinor);
  });

  it("Wave OZ: routes facility slots by lowest margin and compares restored salvage hulls against new-build BOM", () => {
    const facDesk = parseFacilityWorkOrderLines([
      "Facility #41: 4 slots (0 available)",
      "Facility #41: customers public, margin 20 per mille; policy revision 1.",
      "Facility #42: 6 slots (3 available)",
      "Facility #42: customers public, margin 80 per mille; policy revision 2.",
      "Facility #43: 4 slots (2 available)",
      "Facility #43: customers public, margin 35 per mille; policy revision 1.",
      "wo#1111222233334444: AwaitingDelivery at facility #43, quantity 2.",
      "wo#5555666677778888: Draft at facility #42, quantity 1.",
    ]);
    const router = buildFacilityWorkOrderRouter(facDesk);
    expect(router.facilityCount).toBe(3);
    expect(router.totalSlots).toBe(14);
    expect(router.availableSlots).toBe(5);
    // Facility #43 has open slots (2) and lower margin (35‰) than #42 (80‰); #41 is full (0 avail)
    expect(router.bestFacilityId).toBe("43");
    expect(router.bestFacilityMarginPermille).toBe(35);
    expect(router.readyWorkOrderCount).toBe(1);
    expect(router.draftWorkOrderCount).toBe(1);
    expect(router.priorityActionCommand).toBe("@wo/deliver wo#1111222233334444");
    expect(router.priorityRequiresConfirm).toBe(false);

    const salvageDesk = parseSalvageDeskLines([
      "#901 the Prospector Alpha — recovered at Kerwan, in the Phoenix's bay; unfiled; salvor.",
      "#902 the Line Tank Bravo — recovered at Stickney, in the Phoenix's bay; filed as contract #88, open 12h, 1 contest(s); salvor.",
      "Hulls for sale by the recovery houses:",
      "#950 Dray Freighter, restored by Ceres Recovery at Ceres: 50,000.00cr.",
      "#951 Escort Mk1, restored by Ceres Recovery at Ceres: 2,500.00cr.",
    ]);
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      portName: "Ceres Freeport",
      creditsMinor: 6_000_000, // 60,000cr
      asks: [
        { goodId: "structural_alloys", quantity: 200, unitPriceMinor: 40_000, funded: true },
        { goodId: "industrial_parts", quantity: 100, unitPriceMinor: 45_000, funded: true },
      ],
    };

    const salvage = buildSalvagePortfolioAdvisor(salvageDesk, trade);
    expect(salvage.claimCount).toBe(2);
    expect(salvage.unfiledClaimCount).toBe(1);
    expect(salvage.contestedClaimCount).toBe(1);
    // Unfiled wreck sorts first with +salvage/claim #901
    expect(salvage.claims[0]?.hullRef).toBe("#901");
    expect(salvage.claims[0]?.claimCommand).toBe("+salvage/claim #901");
    expect(salvage.claims[0]?.blackBoxCommand).toBe("+hull/box #901");

    // Dray BOM: 163*400cr + 55*450cr = 65,200 + 24,750 = 89,950cr of bulk materials vs restored 50,000cr. The parts and the yard fee are not known here.
    expect(salvage.forSaleCount).toBe(2);
    expect(salvage.affordableDealCount).toBe(2);
    const drayDeal = salvage.forSaleDeals.find((d) => d.hullRef === "#950");
    expect(drayDeal?.matchedYardRecipeId).toBe("dray");
    expect(drayDeal?.estNewBuildMaterialMinor).toBe(8_995_000);
    expect(drayDeal?.affordableNow).toBe(true);
    expect(salvage.refreshClaimsCommand).toBe("+salvage");
    expect(salvage.refreshForSaleCommand).toBe("+salvage/forsale");
  });

  it("Wave PA: discovers 3-port triangle trade loops net of fuel/provisions/share and scores 24-week mean-reversion signals", () => {
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      hullDocked: true,
      hullPort: "ceres_port",
      portName: "Ceres Freeport",
      creditsMinor: 5_000_000, // 50,000cr
      asks: [
        { listingId: 1601, goodId: "metals", itemName: "Metals", quantity: 80, unitPriceMinor: 15_000, funded: true },
        { listingId: 1602, goodId: "propellant", itemName: "Propellant", quantity: 200, unitPriceMinor: 4_000, funded: true },
        { listingId: 1603, goodId: "provisions", itemName: "Provisions", quantity: 200, unitPriceMinor: 1_000, funded: true },
      ],
      bids: [
        { listingId: 1610, goodId: "instrument_boards", itemName: "Instrument Boards", quantity: 50, unitPriceMinor: 120_000, funded: true },
      ],
      stowage: {
        cargoKg: 0,
        cargoMaxKg: 100_000,
        cargoL: 0,
        cargoMaxL: 120_000,
        cargoLines: [{ good: "instrument_boards", qty: 10, movableQty: 10 }],
      },
      marketBulletins: {
        byGood: {
          // Leg 1: Ceres -> Stickney (metals 150cr -> 260cr = +110cr/t)
          metals: [
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 26_000, bidQty: 80, bestAskMinor: null, askQty: 0, isCurrentPort: false },
          ],
          // Leg 2: Stickney -> Luna (structural_alloys 350cr -> 500cr = +150cr/t)
          structural_alloys: [
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: null, bidQty: 0, bestAskMinor: 35_000, askQty: 60, isCurrentPort: false },
            { venue: "luna", portId: "luna", portName: "Luna Aitken", bestBidMinor: 50_000, bidQty: 60, bestAskMinor: null, askQty: 0, isCurrentPort: false },
          ],
          // Leg 3: Luna -> Ceres (instrument_boards 800cr -> 1,200cr local bid = +400cr/t)
          instrument_boards: [
            { venue: "luna", portId: "luna", portName: "Luna Aitken", bestBidMinor: null, bidQty: 0, bestAskMinor: 80_000, askQty: 40, isCurrentPort: false },
          ],
        },
      },
    };

    const coop = parseCoopStatementLines([
      "Statement: the Phoenix (CR-77), First Captain program.",
      "Terms: stake 5,000.00cr; 250‰ of trading margin; buyout 50,000.00cr.",
      "Sales: 4; margin 8,000.00cr; Co-op share paid 2,000.00cr.",
      "Cash: 20,000.00cr available; the buyout is 50,000.00cr.",
      "Charter: in force.",
    ]);

    const loops = buildTriangleTradeLoopPlan(trade, coop, 1, 4);
    expect(loops.length).toBeGreaterThanOrEqual(1);
    const best = loops[0]!;
    expect(best.portBId).toBe("stickney");
    expect(best.portCId).toBe("luna");
    expect(best.loadedLegsCount).toBe(3);
    expect(best.leg1.goodId).toBe("metals");
    expect(best.leg2?.goodId).toBe("structural_alloys");
    expect(best.leg3?.goodId).toBe("instrument_boards");
    expect(best.coopSharePermille).toBe(250);
    expect(best.coopShareDeductionMinor).toBeGreaterThan(0);
    expect(best.netTakeHomeMinor).toBeGreaterThan(0);
    expect(best.leg1QuoteCommand).toBe("+market/quote 1601=80");
    expect(best.leg1PlotCommand).toBe("+ship/plan stickney");
    expect(best.leg1CorridorRulesCommand).toBe("@corridor/rules ceres_stickney");

    // 24w Mean-Reversion Signal: Buy Dip when live Metals ask (150cr) is 25% below 200cr avg
    const dipHistory = parseMarketHistoryLines([
      "House prices of Metals here, by IC week, newest first (3):",
      "  this IC week: ask 190.00 cr, bid 170.00 cr",
      "  last IC week: ask 200.00 cr, bid 180.00 cr",
      "  2 IC weeks ago: ask 210.00 cr, bid 190.00 cr",
    ]);
    const dipSig = buildHistoryPriceSignalAdvisor(dipHistory, trade);
    expect(dipSig.hasHistory).toBe(true);
    expect(dipSig.verdict).toBe("buy_dip");
    expect(dipSig.liveAskVsAvgPct).toBe(-25);
    expect(dipSig.buyDipQuoteCommand).toBe("+market/quote 1601=10");
    expect(dipSig.depthCommand).toBe("+market/depth tacsim:metals");

    // 24w Mean-Reversion Signal: Sell Peak when live Instrument Boards bid (1,200cr) is +20% above 1,000cr avg & 10 stowed!
    const peakHistory = parseMarketHistoryLines([
      "House prices of Instrument Boards here, by IC week, newest first (3):",
      "  this IC week: ask 1050.00 cr, bid 1000.00 cr",
      "  last IC week: ask 1040.00 cr, bid 990.00 cr",
      "  2 IC weeks ago: ask 1060.00 cr, bid 1010.00 cr",
    ]);
    const peakSig = buildHistoryPriceSignalAdvisor(peakHistory, trade);
    expect(peakSig.verdict).toBe("sell_peak");
    expect(peakSig.liveBidVsAvgPct).toBe(20);
    expect(peakSig.stowedQty).toBe(10);
    expect(peakSig.sellPeakCommand).toBe("+market/sell 1610=10");
  });

  it("Wave PB: computes crew payroll burn vs circuit income and governed core upgrade net outlay with end-user gating", () => {
    const roster = parseActiveRosterLines([
      "Crew contract — NPC #301; employer #10; gunner on Phoenix.",
      "Wage: 200.00cr per IC day.",
      "Leila Mensah: fare reserved; ready to board. Passage to stickney aboard Phoenix; agreed fare 300.00cr.",
    ]);
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      portName: "Ceres Freeport",
      creditsMinor: 1_500_000, // 15,000cr
      asks: [
        { listingId: 1701, goodId: "provisions", itemName: "Provisions", quantity: 100, unitPriceMinor: 1_000, funded: true },
      ],
      stowage: {
        provisionsCrewDays: 18, // 18 / 3 souls = 6d runway (< 14d -> needs 42 - 18 = 24d top-up)
      },
    };
    const mockCircuit = {
      id: "ceres_stickney",
      originPortId: "ceres",
      originPortName: "Ceres",
      destPortId: "stickney",
      destPortName: "Stickney",
      corridorId: "ceres_stickney",
      riskTier: "high" as const,
      hazardHint: "hazard 4",
      roundTripIcDays: 24,
      estPropellantTonnes: 24,
      estProvisionsCrewDays: 72,
      propellantCostMinor: 96_000,
      provisionsCostMinor: 72_000,
      operatingCostMinor: 168_000,
      outbound: { goodId: "metals", itemLabel: "Metals", buyPortName: "Ceres", sellPortName: "Stickney", buyUnitMinor: 15_000, sellUnitMinor: 25_000, unitMarginMinor: 10_000, recommendedQty: 100, limitReason: "mass" as const, volumePerUnitL: 400, legGrossProfitMinor: 1_000_000, buyListingId: null, marketQuoteCommand: null },
      backhaul: null,
      grossLoopProfitMinor: 1_000_000,
      coopSharePermille: 0,
      coopShareDeductionMinor: 0,
      netTakeHomeMinor: 832_000,
      netMinorPerIcDay: 35_000, // 350cr/d > 200cr/d crew wages -> +150cr/d net surplus!
      plotRouteCommand: "+ship/plan stickney",
      inspectCorridorCommand: "@corridor/rules ceres_stickney",
    };

    const payroll = buildCrewPayrollBurnAdvisor(roster, trade, [mockCircuit]);
    expect(payroll.crewCount).toBe(1);
    expect(payroll.activePassengerCount).toBe(1);
    expect(payroll.readyToBoardPassengerCount).toBe(1);
    expect(payroll.totalSoulsAboard).toBe(3);
    expect(payroll.dailyCrewWageMinor).toBe(20_000);
    expect(payroll.dailyProvisionsCostMinor).toBe(3_000);
    expect(payroll.dailyOperatingBurnMinor).toBe(23_000);
    expect(payroll.pendingPassengerFareMinor).toBe(30_000);
    expect(payroll.provisionsRunwayDays).toBe(6);
    expect(payroll.missingProvisionsDays).toBe(24);
    expect(payroll.topUpProvisionsCommand).toBe("+market/quote 1701=24");
    expect(payroll.boardNextPassengerCommand).toBeTruthy();
    expect(payroll.status).toBe("profitable");
    expect(payroll.dailyNetCashflowMinor).toBe(15_000);

    // Core upgrade planner: Class I in hand (#401), buy-back quoted at 5,000cr, Class II buy quoted at 18,000cr -> net 13,000cr <= 15,000cr cash!
    // Class III blocked because end-user status is unlisted!
    const coreDesk = parseCoreLines([
      "The Ceres Fitting Shop stands at Ceres Freeport.",
      "In your hands: Core #401, a governed Class I core.",
      "A governed Class II core: 18,000.00cr, made in 48 IC hours.",
      "The fitting shop pays 5,000.00cr for core #401 and takes its title.",
      "The Registry does not list you as a Class III end user. +enduser/apply registers you: 2,500.00cr, once.",
    ]);
    const corePlan = buildCoreUpgradePlanner(coreDesk, trade, "#77");
    expect(corePlan.coresInHandCount).toBe(1);
    expect(corePlan.buyBackQuoteMinor).toBe(500_000);
    expect(corePlan.buyBackConfirmCommand).toBe("+core/sell #401=go");
    expect(corePlan.previewFitCommand).toBe("+core/fit #401=#77");
    expect(corePlan.endUserRegistered).toBe(false);
    expect(corePlan.applyEndUserCommand).toBe("+enduser/apply");

    const tier2 = corePlan.tiers.find((t) => t.coreClass === "II");
    expect(tier2?.quotedPriceMinor).toBe(1_800_000);
    expect(tier2?.netOutlayAfterBuyBackMinor).toBe(1_300_000);
    expect(tier2?.affordableNow).toBe(true);
    expect(tier2?.buyConfirmCommand).toBe("+core/buy II go");

    const tier3 = corePlan.tiers.find((t) => t.coreClass === "III");
    expect(tier3?.blockedByEndUser).toBe(true);
    expect(tier3?.buyConfirmCommand).toBeNull();
  });

  it("Wave PC: models Prospector hopper mass/volume constraints per ore and aggregates fleet custody + bay readiness", () => {
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      portName: "Ceres Freeport",
      creditsMinor: 1_000_000,
      bids: [
        { listingId: 1801, goodId: "metal_ore", itemName: "Metal Ore", quantity: 200, unitPriceMinor: 6_000, funded: true },
        { listingId: 1802, goodId: "carbon_ore", itemName: "Carbon Ore", quantity: 200, unitPriceMinor: 5_000, funded: true },
        { listingId: 1803, goodId: "strategic_ore", itemName: "Strategic Ore", quantity: 100, unitPriceMinor: 25_000, funded: true },
      ],
      stowage: {
        cargoKg: 0,
        cargoMaxKg: 120_000, // 120t free hold
        cargoL: 0,
        cargoMaxL: 120_000, // 120,000 L free hold
      },
    };
    const extDesk = parseExtractionDeskLines([
      "deposit#0123456789abcdef - strategic_ore at #55",
      "deposit#0123456789abcdef: grade band Rich | reserve band Large",
    ]);
    const autoDesk = parseAutonomyAndCaptivesLines([
      "Rig 1 now holds GUARD.",
      "Your order does not reach Rig 2: the relay to it is jammed. It still holds RETURN.",
      "Occator offers rig 1 operational loans under the recorded agreement. Confirm with +tv/1/permissions go",
    ]);

    const rigPlan = buildMiningRigCyclePlanner(trade, extDesk, autoDesk);
    expect(rigPlan.trackedRigCount).toBe(2);
    expect(rigPlan.jammedRigCount).toBe(1);
    expect(rigPlan.pendingLoanOfferCommand).toBe("+tv/1/permissions go");
    expect(rigPlan.bestOreGood).toBe("strategic_ore");
    expect(rigPlan.bestRigTripRevenueMinor).toBe(300_000); // 12t * 250cr

    const carbon = rigPlan.ores.find((o) => o.oreGood === "carbon_ore");
    expect(carbon?.rigHopperTonnes).toBe(11); // 13,200 L / 1,200 L/t = 11t volume-limited!
    expect(carbon?.hopperConstraint).toBe("volume");
    expect(carbon?.tripsToFillCarrier).toBe(10); // 100t carrier cap (120,000 L / 1,200) -> ceil(100/11) = 10 trips!

    const strat = rigPlan.ores.find((o) => o.oreGood === "strategic_ore");
    expect(strat?.rigHopperTonnes).toBe(12); // 12t mass-limited!
    expect(strat?.hopperConstraint).toBe("mass");
    expect(strat?.tripsToFillCarrier).toBe(10); // 120t / 12t = 10 trips!
    expect(strat?.surveyCommand).toBe("@survey deposit#0123456789abcdef");
    expect(strat?.cycleCommand).toBe("@extract/cycle deposit#0123456789abcdef");

    const custodyDesk = parseFleetCustodyLines([
      "#77 Phoenix — player [Active]",
      "#88 Hauler B — player [Active] FROZEN",
      "#501 Ceres Locker — owner player [Active]",
    ]);
    const bayReport = parseBayLines([
      "Phoenix (#77) stands in a workshop.",
      "Condition: operational.",
      "hull  damaged  300/400",
      "      cannon_105  intact  10/40 rounds",
      "armor hull  400.00cr  2h00",
      "rearm cannon_105 (30 rounds, 30 ammo_he_105)  7.50cr  0h30",
    ]);
    const wrkDesk = parseWreckAndLedgerLines([
      "Sentinel is sealed aboard the Phoenix under license 12, at Class II.",
    ]);
    const recDesk = parseRecoveryAndContactsLines([
      "You hold loaner #605 on tier `Starter`, leased under contract #99.",
    ]);

    const readiness = buildFleetBayReadinessAdvisor(custodyDesk, bayReport, wrkDesk, recDesk, "#77");
    expect(readiness.totalAssets).toBe(2);
    expect(readiness.frozenAssetCount).toBe(1);
    expect(readiness.activeVaultCount).toBe(1);
    expect(readiness.hullDamaged).toBe(true);
    expect(readiness.ordnanceShort).toBe(true);
    expect(readiness.shipMindSealed).toBe(true);
    expect(readiness.activeRecoveryLoanerId).toBe("605");
    expect(readiness.verdict).toBe("asset_frozen");
    expect(readiness.readinessScorePct).toBe(0);
    expect(readiness.unsealMindConfirmCommand).toBe("+ship/mind off go");
    expect(readiness.returnLoanerCommand).toBe("@recovery/return");
    expect(readiness.rearmBayCommand).toBe("+bay/order #77=rearm");
  });

  it("Wave PD: flags undercut/outbid personal listings and plans field repair bale return or spares restock", () => {
    const personalDesk = parsePersonalMarketLines([
      "Your listings:",
      "#2001 Metals — 20 × 180.00cr [ceres]",
      "#2002 Volatiles — wanted 10 × 90.00cr [ceres]",
      "You hold 2 of the 6 listings a seller may.",
    ]);
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      portName: "Ceres Freeport",
      creditsMinor: 2_000_000,
      asks: [
        { listingId: 2001, goodId: "metals", itemName: "Metals", quantity: 20, unitPriceMinor: 18_000, funded: true },
        { listingId: 2099, goodId: "metals", itemName: "Metals", quantity: 50, unitPriceMinor: 16_000, funded: true }, // undercuts #2001!
        { listingId: 2101, goodId: "structural_alloys", itemName: "Structural Alloys", quantity: 20, unitPriceMinor: 40_000, funded: true },
        { listingId: 2102, goodId: "industrial_parts", itemName: "Industrial Parts", quantity: 20, unitPriceMinor: 45_000, funded: true },
      ],
      bids: [
        { listingId: 2002, goodId: "volatiles", itemName: "Volatiles", quantity: 10, unitPriceMinor: 9_000, funded: true },
        { listingId: 2098, goodId: "volatiles", itemName: "Volatiles", quantity: 30, unitPriceMinor: 11_000, funded: true }, // outbids #2002!
        { listingId: 2103, goodId: "structural_alloys", itemName: "Structural Alloys", quantity: 50, unitPriceMinor: 38_000, funded: true },
      ],
      stowage: {
        cargoLines: [],
      },
    };

    const book = buildPersonalOrderBookAdvisor(personalDesk, trade);
    expect(book.listingCount).toBe(2);
    expect(book.undercutCount).toBe(2);
    expect(book.totalAskInventoryMinor).toBe(360_000);
    expect(book.totalEscrowedBidMinor).toBe(90_000);

    const askRow = book.rows.find((r) => r.listingId === "2001");
    expect(askRow?.status).toBe("undercut");
    expect(askRow?.gapMinor).toBe(2_000);
    expect(askRow?.suggestedPriceMinor).toBe(15_900);
    expect(askRow?.withdrawCommand).toBe("+market/withdraw 2001");

    const bidRow = book.rows.find((r) => r.listingId === "2002");
    expect(bidRow?.status).toBe("outbid");
    expect(bidRow?.suggestedPriceMinor).toBe(11_100);

    // No bale and 0 stowed spares -> stock_bale with quote commands for 2t alloys & 1t parts!
    const cleanBay = parseBayLines([
      "Phoenix (#77) stands in a workshop.",
      "Condition: operational.",
      "Nothing needs doing.",
    ]);
    const stockPlan = buildFieldRepairBalePlanner(cleanBay, trade, "#77");
    expect(stockPlan.status).toBe("stock_bale");
    expect(stockPlan.missingAlloysTonnes).toBe(2);
    expect(stockPlan.missingPartsTonnes).toBe(1);
    expect(stockPlan.quoteAlloysCommand).toBe("+market/quote 2101=2");
    expect(stockPlan.quotePartsCommand).toBe("+market/quote 2102=1");

    // Intact ship with an opened unused bale -> return_bale with +bay/return #77!
    const baleBay = parseBayLines([
      "Phoenix (#77) stands in a workshop.",
      "Condition: operational.",
      "Her bale after it: 1500 kg of alloys and 500 kg of fittings left.",
    ]);
    const returnPlan = buildFieldRepairBalePlanner(baleBay, trade, "#77");
    expect(returnPlan.hasBale).toBe(true);
    expect(returnPlan.status).toBe("return_bale");
    expect(returnPlan.baleAlloysKg).toBe(1500);
    expect(returnPlan.baleFittingsKg).toBe(500);
    expect(returnPlan.returnBaleCommand).toBe("+bay/return #77");
  });

  it("Wave PE: tracks mind license renewal urgency/escrows and flags unescorted hauls on interdicted corridors", () => {
    const mindDesk = parseMindMarketLines([
      "Your mind licenses:",
      "license 77  pilot-alpha  Pilot Alpha  sealed  active",
      "License 77 renews for 4,000.00cr (30+7 IC days); the offer is open 18 more IC hours.",
    ]);
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      portName: "Ceres Freeport",
      creditsMinor: 600_000, // 6,000cr >= 4,000cr renewal
    };
    const mindPlan = buildMindLicenseEconomicsAdvisor(mindDesk, trade, null);
    expect(mindPlan.holdingsCount).toBe(1);
    expect(mindPlan.status).toBe("renewal_urgent");
    expect(mindPlan.renewalLicenseId).toBe("77");
    expect(mindPlan.renewalHoursLeft).toBe(18);
    expect(mindPlan.renewalCostMinor).toBe(400_000);
    expect(mindPlan.renewalAffordable).toBe(true);
    expect(mindPlan.priorityActionCommand).toBe("+minds/renew/pay 77");
    expect(mindPlan.priorityRequiresConfirm).toBe(true);

    const escrowDesk = parseMindMarketLines([
      "Purchases waiting:",
      "listing ab12cd34 paid into escrow: claim with +minds/buy/complete ab12cd34",
    ]);
    const escrowPlan = buildMindLicenseEconomicsAdvisor(escrowDesk, trade, null);
    expect(escrowPlan.status).toBe("escrow_waiting");
    expect(escrowPlan.waitingEscrowCount).toBe(1);
    expect(escrowPlan.priorityActionCommand).toBe("+minds/buy/complete ab12cd34");

    const contracts = parseActiveContractsLines([
      "Your hauls:",
      "#501 20 structural_alloys on hire from Ceres to Stickney: loaded, ready to sail",
    ]);
    const corridor = parseCorridorAtlasAndClockLines([
      "Corridor ceres_stickney: interdicted.",
      "leg 1: hazard 4, interdiction 3 — crossing this boundary raises an interception",
    ]);
    const portPlan = buildActiveContractPortfolioAdvisor(contracts, corridor);
    expect(portPlan.totalActiveCount).toBe(1);
    expect(portPlan.haulCount).toBe(1);
    expect(portPlan.escortCount).toBe(0);
    expect(portPlan.corridorInterdicted).toBe(true);
    expect(portPlan.unescortedHaulRisk).toBe(true);
    expect(portPlan.status).toBe("unescorted_interdicted");
    expect(portPlan.findEscortsCommand).toBe("+market/jobs escort");
    expect(portPlan.inspectCorridorRulesCommand).toBe("@corridor/rules ceres_stickney");
  });

  it("Wave PF: computes treasury free liquidity with governance priority and plans wreck recovery destination endpoints", () => {
    const treasuryDesk = parseTreasuryGovernanceLines([
      "#101 Operating Account cr = 25,000.00cr [Active] (approval rule)",
      "#102 Reserve Vault cr = 15,000.00cr [Active]",
      "#201 #101 10,000.00cr [held]",
      "#301 — requested by Maren, 1 approval(s) so far, account(s) #101",
      "#401 #101 -> #999 5,000.00cr [delinquent]",
    ]);

    const tPlan = buildTreasuryLiquidityAdvisor(treasuryDesk);
    expect(tPlan.accountCount).toBe(2);
    expect(tPlan.totalTreasuryBalanceMinor).toBe(4_000_000);
    expect(tPlan.activeHoldCount).toBe(1);
    expect(tPlan.totalHeldCapitalMinor).toBe(1_000_000);
    expect(tPlan.freeLiquidCapitalMinor).toBe(3_000_000);
    expect(tPlan.actionableApprovalCount).toBe(1);
    expect(tPlan.delinquentObligationCount).toBe(1);
    // Delinquent obligation takes top priority over approval
    expect(tPlan.status).toBe("delinquent_obligation");
    expect(tPlan.priorityActionCommand).toBe("@obligation/reinstate #401");
    expect(tPlan.priorityRequiresConfirm).toBe(true);

    const approvalOnlyDesk = parseTreasuryGovernanceLines([
      "#101 Operating Account cr = 25,000.00cr [Active] (approval rule)",
      "#301 — requested by Maren, 1 approval(s) so far, account(s) #101",
    ]);
    const apPlan = buildTreasuryLiquidityAdvisor(approvalOnlyDesk);
    expect(apPlan.status).toBe("approval_waiting");
    expect(apPlan.priorityActionCommand).toBe("@econ/approve #301");

    const wrkDesk = parseWreckAndLedgerLines([
      "Wreck #701 (in #55): endpoint 810 — @salvage/recover 701/810/<lot>=<endpoint>",
      "metals — 2 held reservation(s)",
    ]);
    const custodyDesk = parseFleetCustodyLines([
      "#501 Ceres Vault — owner player [Active]",
    ]);
    const wrkPlan = buildWreckRecoveryLogisticsAdvisor(wrkDesk, custodyDesk, null);
    expect(wrkPlan.wreckSiteCount).toBe(1);
    expect(wrkPlan.activePoolCount).toBe(1);
    expect(wrkPlan.recommendedDestEndpointId).toBe("501");
    expect(wrkPlan.status).toBe("wrecks_available");
    expect(wrkPlan.inspectDestPoolCommand).toBe("@inv/show 501");
    expect(wrkPlan.topWreckListLotsCommand).toBe("@inv/lots 810");
    expect(wrkPlan.refreshWrecksCommand).toBe("@salvage/status");
  });

  it("reads the server's report of a sound hull as sound, and lets the yard refit her (B-034)", () => {
    // The lines of `bay_work/command.rs` for a hull that needs nothing.
    const bay = parseBayLines([
      "Salt Moth (#99) stands in a workshop.",
      "  Condition: operational.",
      "    hull                         intact       100/100",
      "      drive                      intact",
      "  Nothing needs doing.",
      "  Your right: title (everything).",
    ]);
    expect(bay.hasDamage).toBe(false);
    const refit = (bayReport: ReturnType<typeof parseBayLines>) =>
      evaluateCoopDrydockReadiness({
        hullClass: "dray",
        hullDocked: true,
        voyageUnderWay: false,
        hold: { cargoEmpty: true, cargoKg: 0 },
        bayReport,
      }).canRefitProspector;
    expect(refit(bay)).toBe(true);
    // A damaged section stops the refit, whatever the condition word says.
    const hurt = parseBayLines(["  Condition: operational.", "    hull                         damaged       40/100"]);
    expect(hurt.hasDamage).toBe(true);
    expect(refit(hurt)).toBe(false);
  });

  it("Wave PG: evaluates Dray <-> Prospector variant refit gates/ROI and carrier journey departure preflight", () => {
    const drydock = evaluateCoopDrydockReadiness({
      hullClass: "dray",
      hullUnit: "tacsim.unit.dray",
      hullDocked: true,
      voyageUnderWay: false,
      hold: { cargoEmpty: true, cargoKg: 0 },
      bayReport: null,
    });
    const mockMining = {
      bestOreGood: "strategic_ore",
      bestOreLabel: "Strategic Ore",
      bestFullHoldRevenueMinor: 3_000_000, // 30,000cr mining hold
      totalStowedOreValueMinor: 0,
      claimsUrgency: { totalClaims: 0, renewalReadyCount: 0, workFloorRemainingTonnes: 0, topClaimSite: null, topClaimBlock: null, topClaimWorkedPct: 0, topClaimPlotCommand: null, topClaimRenewCommand: null },
      ores: [],
      refreshClaimsCommand: "+claim/list",
    };
    const refitPlan = buildHullVariantRefitAdvisor(drydock, mockMining, [], "#77");
    expect(refitPlan.currentVariant).toBe("standard");
    expect(refitPlan.allDrydockChecksGreen).toBe(true);
    expect(refitPlan.recommendedVariant).toBe("prospector");
    expect(refitPlan.canRefitProspector).toBe(true);
    expect(refitPlan.refitProspectorCommand).toBe("+coop/refit prospector");
    expect(refitPlan.refitStandardCommand).toBeNull();

    // With freight not priced there is nothing to compare, so the permanent refit is not recommended.
    const uncompared = buildHullVariantRefitAdvisor(drydock, mockMining, null, "#77");
    expect(uncompared.recommendedVariant).toBe("keep");
    expect(uncompared.recommendationLabel).toBe("Not Compared");
    expect(uncompared.bestFreightLoopNetMinor).toBeNull();

    const journeyDesk = parseJourneyAndMindWorkshopLines([
      "Planned journey #44 for Phoenix on route `ceres_stickney` — planned, leg 0/2.",
      "leg 1 -> Kirkwood (1800s, IC 10000)",
      "leg 2 -> Stickney (2400s, IC 12400)",
      "Nothing was written. @journey/depart #44=ceres_stickney commits it.",
    ]);
    const planned = buildCarrierJourneyAdvisor(journeyDesk);
    expect(planned.hasPlannedJourney).toBe(true);
    expect(planned.remainingLegs).toBe(2);
    expect(planned.remainingTransitSeconds).toBe(4200);
    expect(planned.commitDepartCommand).toBe("@journey/depart #44=ceres_stickney");
    // B-027: the client cannot clear a departure, so a planned journey never reads as ready.
    expect(planned.status).toBe("planned_unchecked");
    expect(planned.advisoryNote).toContain("+ship/plan");
  });

  it("Wave PH: ranks system-wide commodity spreads with volume caps and audits industrial supply-chain bottlenecks", () => {
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      hullDocked: true,
      hullPort: "ceres_port",
      creditsMinor: 100_000, // 1,000.00cr
      stowage: {
        vaultId: 201,
        cargoMaxKg: 60_000, // 60t
        cargoMaxL: 80_000, // 80 m3 -> industrial_parts (2,300 L/t) caps at 34t!
        cargoLines: [{ good: "metals", qty: 10, movableQty: 10 }],
      },
      locker: {
        open: true,
        vaultId: 501,
        items: [{ good: "volatiles", qty: 6, movableQty: 6 }],
      },
      asks: [
        { listingId: 11, goodId: "structural_alloys", unitPriceMinor: 40_000, quantity: 5 },
      ],
      marketBulletins: {
        byGood: {
          industrial_parts: [
            { venue: "ceres", portId: "ceres", portName: "Ceres", bestAskMinor: 50_000, askQty: 40, bestBidMinor: 46_000, bidQty: 20, isCurrentPort: true },
            { venue: "stickney", portId: "stickney", portName: "Stickney", bestAskMinor: 64_000, askQty: 10, bestBidMinor: 60_000, bidQty: 20, isCurrentPort: false },
          ],
          metal_ore: [
            { venue: "ceres", portId: "ceres", portName: "Ceres", bestAskMinor: 3_000, askQty: 100, bestBidMinor: 2_800, bidQty: 80, isCurrentPort: true },
            { venue: "luna", portId: "luna", portName: "Luna", bestAskMinor: 4_500, askQty: 50, bestBidMinor: 4_200, bidQty: 50, isCurrentPort: false },
          ],
          carbon_feedstock: [
            { venue: "deimos", portId: "deimos", portName: "Deimos", bestAskMinor: 22_000, askQty: 15, bestBidMinor: 20_000, bidQty: 15, isCurrentPort: false },
          ],
        },
      },
    };

    const matrix = buildCommoditySpreadMatrixAdvisor(trade);
    expect(matrix.status).toBe("arbitrage_ready");
    expect(matrix.totalGoodsScanned).toBe(3);
    expect(matrix.profitableGoodCount).toBe(2);
    expect(matrix.bestOpportunity?.goodSlug).toBe("industrial_parts");
    expect(matrix.bestOpportunity?.maxHoldUnits).toBe(34); // 80,000 / 2,300 = 34t volume cap
    expect(matrix.bestOpportunity?.executableUnits).toBe(20); // capped by Stickney bidQty 20
    expect(matrix.bestOpportunity?.unitSpreadMinor).toBe(10_000);
    expect(matrix.bestOpportunity?.spreadPct).toBe(20);
    expect(matrix.bestOpportunity?.estExecutableProfitMinor).toBe(200_000);
    // The source is the port here, so there is no passage to plan to it.
    expect(matrix.bestOpportunity?.plotSourceCommand).toBeNull();
    expect(matrix.bestOpportunity?.plotSellCommand).toBe("+ship/plan stickney");
    expect(matrix.bestOpportunity?.depthCommand).toBe("+market/depth tacsim:industrial_parts");
    expect(matrix.cheapestOreSummary).toContain("metal_ore");
    expect(matrix.cheapestRefitSummary).toContain("industrial_parts");

    // Supply chain audit combining quote BOM + bay damage spares
    const industryBoard = {
      facilityKind: "works" as const,
      slotsSummary: "1/2 slots",
      orders: [],
      latestQuote: {
        recipe: "alloy_bundle",
        quantity: 1,
        facility: "works" as const,
        billText: "10 metals, 5 volatiles, 4 structural_alloys, 3 carbon_feedstock, 8 strategic_ore",
        billItems: [
          { goodSlug: "metals", requiredQty: 10, isPart: false }, // covered in hold (10t)
          { goodSlug: "volatiles", requiredQty: 5, isPart: false }, // covered in locker (6t) -> @inv/move 501/volatiles:5=201
          { goodSlug: "structural_alloys", requiredQty: 3, isPart: false }, // +1 from bay damage = 4t, buy locally @ 400cr = 1,600cr > 1,000cr cash!
          { goodSlug: "carbon_feedstock", requiredQty: 3, isPart: false }, // no local ask, source @ kirkwood
          { goodSlug: "strategic_ore", requiredQty: 8, isPart: false }, // raw ore, no bulletin -> @deposit/list
        ],
        icDaysText: "1.0 IC days",
        workUnits: 2,
        feeText: "200.00cr",
        bookingFeeText: "20.00cr",
      },
      commissionedHull: null,
      privateAskNotice: null,
    };
    const bay = parseBayLines([
      "Phoenix (#77) stands in a workshop.",
      "Condition: operational.",
      "hull  damaged  60/100",
      "Her bale after it: 0 kg of alloys and 500 kg of fittings left.",
    ]);
    const supply = buildSupplyChainBottleneckAdvisor(trade, industryBoard, bay);
    expect(supply.totalMaterialsCount).toBe(5);
    expect(supply.coveredCount).toBe(1);
    expect(supply.needsLockerStageCount).toBe(1);
    expect(supply.shortfallMaterialCount).toBe(3);
    expect(supply.totalLocalProcurementMinor).toBe(160_000); // 4t * 40,000 minor
    expect(supply.cashGapMinor).toBe(60_000); // 160,000 - 100,000
    expect(supply.status).toBe("cash_shortfall");

    const bySlug = new Map(supply.materials.map((m) => [m.goodSlug, m]));
    expect(bySlug.get("metals")?.coverageStatus).toBe("covered_hold");
    expect(bySlug.get("volatiles")?.coverageStatus).toBe("stage_from_locker");
    expect(bySlug.get("volatiles")?.actionCommand).toBe("@inv/move 501/volatiles:5=201");
    expect(bySlug.get("structural_alloys")?.requiredQty).toBe(4); // 3 quote + 1 bay repair spare
    expect(bySlug.get("structural_alloys")?.coverageStatus).toBe("buy_local");
    expect(bySlug.get("structural_alloys")?.actionCommand).toBe("+market/buy structural_alloys 4");
    expect(bySlug.get("carbon_feedstock")?.coverageStatus).toBe("source_remote");
    // Ceres clears no ship for Deimos, so the card names the source and offers no plan.
    expect(bySlug.get("carbon_feedstock")?.actionCommand).toBeNull();
    expect(bySlug.get("strategic_ore")?.coverageStatus).toBe("mine_or_craft");
    expect(bySlug.get("strategic_ore")?.actionCommand).toBe("@deposit/list");
  });

  it("Wave PI: plans mining claim work-floor trips/renewal reserves and compiles multi-leg autopilot sailing order sequences", () => {
    const claimsPortfolio = parseMiningClaimsLines([
      "Your claims (2 of 2):",
      "Ahuna Mons block A: term to IC day 400; worked 52 of 50 t.",
      "Occator Rim block C: term to IC day 420; worked 40 of 100 t.",
    ]);
    const lowCashPlan = buildClaimWorkFloorReserveAdvisor(claimsPortfolio, { creditsMinor: 250_000 }); // 2,500cr -> can renew 1, short 1,500cr for 2-claim reserve
    expect(lowCashPlan.claimsCount).toBe(2);
    expect(lowCashPlan.readyToRenewCount).toBe(1);
    expect(lowCashPlan.needsWorkCount).toBe(1);
    expect(lowCashPlan.totalRenewalReserveMinor).toBe(400_000); // 2 * 2,000cr
    expect(lowCashPlan.reserveCashGapMinor).toBe(150_000); // 4,000 - 2,500 = 1,500cr
    expect(lowCashPlan.totalRemainingTonnes).toBe(60); // 100 - 40
    expect(lowCashPlan.totalProspectorTripsRemaining).toBe(5); // ceil(60 / 12)
    expect(lowCashPlan.status).toBe("renew_ready");
    expect(lowCashPlan.claims[0]?.block).toBe("A");
    expect(lowCashPlan.claims[0]?.canRenew).toBe(true);
    expect(lowCashPlan.claims[1]?.block).toBe("C");
    expect(lowCashPlan.claims[1]?.isPaperedFloor).toBe(true);
    expect(lowCashPlan.topActionCommand).toBe("+claim/renew ahuna_mons A");
    expect(lowCashPlan.topRenewCommitCommand).toBe("+claim/renew ahuna_mons A go");

    // Multi-leg autopilot sequencer comparing round-trip circuit vs sailing plan slots
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      portName: "Ceres",
      creditsMinor: 2_000_000, // 20,000cr
      stowage: { cargoMaxKg: 60_000, cargoMaxL: 80_000, cargoKg: 0, cargoL: 0 },
      asks: [
        { listingId: 1, goodId: "metals", itemName: "Metals", unitPriceMinor: 15_000, quantity: 30 },
      ],
      bids: [
        { listingId: 2, goodId: "volatiles", itemName: "Volatiles", unitPriceMinor: 14_000, quantity: 30, funded: true },
      ],
      marketBulletins: {
        byGood: {
          metals: [
            { venue: "ceres", portId: "ceres", portName: "Ceres", bestAskMinor: 15_000, askQty: 30, bestBidMinor: 14_000, bidQty: 30, isCurrentPort: true },
            { venue: "stickney", portId: "stickney", portName: "Stickney", bestAskMinor: 28_000, askQty: 30, bestBidMinor: 25_000, bidQty: 30, isCurrentPort: false },
          ],
          volatiles: [
            { venue: "ceres", portId: "ceres", portName: "Ceres", bestAskMinor: 15_000, askQty: 30, bestBidMinor: 14_000, bidQty: 30, isCurrentPort: true },
            { venue: "stickney", portId: "stickney", portName: "Stickney", bestAskMinor: 9_000, askQty: 30, bestBidMinor: 8_000, bidQty: 30, isCurrentPort: false },
          ],
        },
      },
    };
    const circuits = buildRoundTripCircuitPlan(trade);
    expect(circuits.length).toBeGreaterThan(0);

    const emptyPlan = parseSailingPlanLines([]);
    const seqReady = buildLoopAutopilotSequencer(trade, emptyPlan, circuits, [], true);
    expect(seqReady.sourceKind).toBe("round_trip");
    expect(seqReady.status).toBe("ready_to_queue");
    expect(seqReady.canQueueAll).toBe(true);
    // Outbound: buy metals + buy propellant fill + buy provisions fill + depart stickney + sell metals all (5)
    // Backhaul: buy volatiles + depart ceres + sell volatiles all (3) => 8 orders total!
    expect(seqReady.orderCount).toBe(8);
    expect(seqReady.commands[0]).toContain("+ship/order buy metals");
    expect(seqReady.commands[0]).toContain("short=hold");
    expect(seqReady.commands).toContain("+ship/order buy propellant fill short=partial");
    expect(seqReady.commands).toContain("+ship/order depart stickney");
    expect(seqReady.commands).toContain("+ship/order depart ceres");

    // Held sailing plan blocks automatic queueing and offers resume command
    const heldPlan = parseSailingPlanLines([
      "The Phoenix's sailing plan (DR-01), revision 4: held.",
      "  1. buy 10t metals — held, at Ceres Freeport",
    ]);
    const seqHeld = buildLoopAutopilotSequencer(trade, heldPlan, circuits, [], true);
    expect(seqHeld.status).toBe("plan_held");
    expect(seqHeld.canQueueAll).toBe(false);
    expect(seqHeld.resumePlanCommand).toBe("+ship/order resume");
  });

  it("Wave PJ: computes full net-worth capital allocation without double-counting locker and sequences priority bay repairs by cashflow", () => {
    // 3t in the hold and 6t in the locker, against a bid of 1,000cr for all 9t: 9,000cr combined
    const cargo = buildCargoLiquidationPlan({
      bids: [{ listingId: 1, goodId: "metals", quantity: 9, unitPriceMinor: 100_000, funded: true }],
      stowage: { cargoLines: [{ good: "metals", qty: 3 }] },
      locker: { open: true, items: [{ good: "metals", qty: 6 }] },
    });
    const nw = buildNetWorthAllocationAdvisor(
      { creditsMinor: 500_000 }, // 5,000cr cash
      cargo,
      {
        isOpen: true, massKg: 6000, massLimitKg: 20000, volumeL: 8000, volumeLimitL: 40000,
        utilizationPct: 30, bindingConstraint: "Mass", startedTonnes: 6, dailyRentMinor: 600,
        arrearsMinor: 0, totalLockerValueMinor: 600_000, lockerUnrealizedUpliftMinor: 0,
        monthlyRentDragPct: 3, breakEvenHoldDays: null, status: "healthy", statusLabel: "Healthy",
        advisoryNote: "", checkLockerCommand: "+locker", openLockerCommand: null, checkDebtsCommand: null,
      },
      {
        listingCount: 1, undercutCount: 1, openQuoteCount: 0,
        totalAskInventoryMinor: 400_000, totalEscrowedBidMinor: 100_000, slotSummary: "1/6",
        refreshMineCommand: "+market/mine", refreshOrdersCommand: "+market/orders",
        rows: [
          {
            listingId: "77", side: "ask", goodId: "metals", itemName: "Metals", quantity: 20,
            unitPriceMinor: 20_000, totalExposureMinor: 400_000, bestCompetitorMinor: 19_000,
            gapMinor: 1_000, suggestedPriceMinor: 18_900, status: "undercut", statusLabel: "Undercut",
            withdrawCommand: "+market/withdraw 77", depthCommand: "+market/depth tacsim:metals",
          },
        ],
      },
      {
        debtCount: 1, delinquentCount: 0, totalDebtMinor: 100_000, delinquentTotalMinor: 0,
        lockerArrearsMinor: 0, totalObligationsMinor: 100_000, creditsMinor: 500_000,
        canClearDelinquentNow: true, canClearAllNow: true, shortfallToDebtFreeMinor: 0,
        postClearanceCashMinor: 400_000, tripsToDebtFree: 0, estIcDaysToDebtFree: 0,
        status: "clearable_now", statusLabel: "Clearable", priorityDebt: null, orderedDebts: [],
        refreshDebtsCommand: "+debts",
      },
      {
        accountCount: 1, totalTreasuryBalanceMinor: 200_000, activeHoldCount: 0,
        totalHeldCapitalMinor: 0, freeLiquidCapitalMinor: 200_000, actionableApprovalCount: 0,
        delinquentObligationCount: 0, openContractCount: 0, status: "liquid", statusLabel: "Liquid",
        advisoryNote: "", refreshAccountsCommand: "@account/list", refreshApprovalsCommand: "@econ/approvals",
        refreshObligationsCommand: "@econ/obligations", priorityActionLabel: null,
        priorityActionCommand: null, priorityRequiresConfirm: false,
      },
      null,
    );
    // holdCargo = 900k - 600k = 300k (no double-counting!)
    // gross = 500k cash + 300k hold + 600k locker + 500k book + 200k treasury = 2,100,000
    expect(nw.holdCargoMinor).toBe(300_000);
    expect(nw.lockerCargoMinor).toBe(600_000);
    expect(nw.grossAssetsMinor).toBe(2_100_000);
    expect(nw.netWorthMinor).toBe(2_000_000); // 2,100k - 100k debt
    expect(nw.idleCapitalMinor).toBe(1_000_000); // 600k locker + 400k undercut ask
    expect(nw.idleCapitalPct).toBe(48); // round(1000/2100*100) = 48% >= 40%
    expect(nw.status).toBe("capital_trapped");

    // Bay repair cashflow sequencer: flight-critical first, skips missing-part jobs, caps at cash limit
    const bay = parseBayLines([
      "Phoenix (#77) stands in a workshop.",
      "Condition: operational.",
      "hull  damaged  60/100",
      "rebuild hull  400.00cr  2h00",
      "mend drive  300.00cr  1h30",
      "rearm autocannon  250.00cr  0h30",
      "replace radar  500.00cr  1h00",
      "The workshop has no radar, mark 1 in its stores; +market/list the yard, or bring one in the hold.",
      "mend paint  150.00cr  0h30",
    ]);
    // Cash 800.00cr (80,000 minor):
    // Priority order:
    //  1. mend drive (Flight Critical, 300cr) -> cum 300cr (FUNDED)
    //  2. rebuild hull (Flight Critical, 400cr) -> cum 700cr (FUNDED)
    //  3. rearm autocannon (Combat/Sensors, 250cr) -> cum 950cr > 800cr (CASH BREAK!)
    //  4. replace radar (Combat/Sensors, 500cr, BLOCKED by missing store part)
    //  5. mend paint (Utility, 150cr) -> cum 850cr > 800cr (UNFUNDED)
    const seq = buildRefitCashflowSequencer(bay, 80_000, "#77");
    expect(seq.totalJobCount).toBe(5);
    expect(seq.affordableJobCount).toBe(2);
    expect(seq.blockedByPartCount).toBe(1);
    expect(seq.unaffordableJobCount).toBe(2);
    expect(seq.affordableBatchCostMinor).toBe(70_000);
    expect(seq.remainingCashAfterAffordableMinor).toBe(10_000);
    expect(seq.status).toBe("partial_funded");
    expect(seq.firstLiquidityBreakJob).toContain("autocannon");
    expect(seq.maxAffordableOrderCommand).toBe("+bay/order #77=drive,hull");
  });

  it("Wave PK: benchmarks bay quotes against workshop_tariff.json 0.5x-2.0x schedule and computes order-book VWAP slippage", () => {
    // 40 missing hull points (40*100 = 4,000 minor) + 1 damaged component (20,000 minor) = 24,000 minor (240.00cr) 1.0x baseline
    // Workshop quotes 420.00cr (42,000 minor) => 1.75x (1750 permille) High Markup!
    const highMarkupBay = parseBayLines([
      "Phoenix (#77) stands in a workshop.",
      "Condition: operational.",
      "hull  damaged  60/100",
      "      thruster  damaged",
      "mend hull  120.00cr  1h00",
      "mend thruster  300.00cr  2h00",
    ]);
    const audit = buildWorkshopTariffAuditor(highMarkupBay, { venueId: "ceres", clearedVenues: CLEARED.ceres }, "#77");
    expect(audit.structuralPointsMissing).toBe(40);
    expect(audit.damagedComponentsCount).toBe(1);
    expect(audit.baselineTariffMinor).toBe(24_000);
    expect(audit.minBandMinor).toBe(12_000);
    expect(audit.maxBandMinor).toBe(48_000);
    expect(audit.actualQuotedLaborMinor).toBe(42_000);
    expect(audit.impliedMultiplierPermille).toBe(1750);
    expect(audit.verdict).toBe("markup");
    expect(audit.altWorkshopPlanCommand).toBe("+ship/plan stickney");

    // Order-book VWAP slippage: 60t hold for metals (400 L/t -> 60t mass cap)
    // Levels: 10t @ 180cr, 15t @ 183cr (+1.67% <= +2%), 40t @ 215cr (+19.4% wall!)
    // Filling 60t: 10*18000 + 15*18300 + 35*21500 = 180,000 + 274,500 + 752,500 = 1,207,000 => VWAP = 20,117 minor (+11.76% = 1176 bps!)
    const depthBook = parseMarketDepthLines([
      "tacsim:metals in ceres",
      "last trade: 180.00cr  band: 170.00cr..215.00cr  volume (7d): 12,400.00cr",
      "depth: 180.00cr×10 183.00cr×15 215.00cr×40",
    ]);
    const slip = buildMarketDepthSlippageAdvisor(depthBook, {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      stowage: { cargoMaxKg: 60_000, cargoMaxL: 80_000 },
    });
    expect(slip.hasDepth).toBe(true);
    expect(slip.targetHoldQty).toBe(60);
    expect(slip.filledQty).toBe(60);
    expect(slip.bookExhausted).toBe(false);
    expect(slip.topPriceMinor).toBe(18_000);
    expect(slip.vwapMinor).toBe(20_117);
    expect(slip.slippageBps).toBe(1176);
    expect(slip.lowSlippageQty).toBe(25); // 10t @ 180 + 15t @ 183 <= 183.60cr
    expect(slip.liquidityGrade).toBe("thin_slippage");
    expect(slip.refreshDepthCommand).toBe("+market/depth tacsim:metals");
    expect(slip.safeBuyQuoteCommand).toBe("+market/buy metals 25");
  });

  it("Wave PL: computes hull self-smelt raw-ore savings/trips and ranks Works recipes by credits per work unit", () => {
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      creditsMinor: 500_000, // 5,000cr
      stowage: { cargoLines: [{ good: "metal_ore", qty: 30 }] }, // 3 craftable batches of metals!
      asks: [
        { listingId: 1, goodId: "structural_alloys", unitPriceMinor: 45_000, quantity: 20 },
        { listingId: 2, goodId: "industrial_parts", unitPriceMinor: 52_000, quantity: 20 },
        { listingId: 3, goodId: "metal_ore", unitPriceMinor: 3_500, quantity: 100 },
        { listingId: 4, goodId: "carbon_ore", unitPriceMinor: 4_000, quantity: 50 },
      ],
      bids: [
        { listingId: 5, goodId: "metals", unitPriceMinor: 21_000, quantity: 100, funded: true },
        { listingId: 6, goodId: "structural_alloys", unitPriceMinor: 44_000, quantity: 50, funded: true },
      ],
    };

    const smelt = buildHullSelfSmeltAdvisor(trade);
    expect(smelt.status).toBe("ask_fee");
    expect(smelt.rows.length).toBe(8);
    // tv_prospector: 5 alloys + 2 parts -> fittings=1 (+5 alloys, 1 carbon_ore), totalAlloys=10 -> alloyBatches=3 (15 metals) -> metalsBatches=4 (40 metal_ore)
    const prosp = smelt.bestProspectorRow!;
    expect(prosp.fittingsBatches).toBe(1);
    expect(prosp.alloyBatches).toBe(3);
    expect(prosp.metalsBatches).toBe(4);
    expect(prosp.metalOreTonnes).toBe(40);
    expect(prosp.carbonOreTonnes).toBe(1);
    expect(prosp.prospectorTripsToMine).toBe(5); // ceil(40/12)=4 + ceil(1/11)=1
    expect(prosp.buyFinishedBomMinor).toBe(329_000); // 5*45k + 2*52k
    expect(prosp.buyRawOreSmeltMinor).toBe(144_000); // 40*3.5k + 1*4k
    expect(prosp.yardQuoteCommand).toBe("+yard/quote tv_prospector");
    expect(prosp.smeltMetalsCommand).toBe("+works/quote metals 4");

    // Workshop throughput cr/WU: metals = 10*3.5k = 35k input -> 4*21k = 84k output => +49k / 2 WU = +24,500 minor/WU!
    const wt = buildWorkshopThroughputOptimizer(trade);
    expect(wt.status).toBe("inputs_ready");
    expect(wt.rows.length).toBe(12);
    expect(wt.topCraftableNow?.recipeId).toBe("metals");
    expect(wt.topCraftableNow?.stowedCraftableBatches).toBe(3);
    expect(wt.topCraftableNow?.netMarginMinor).toBe(49_000);
    expect(wt.topCraftableNow?.netMinorPerWorkUnit).toBe(24_500);
    expect(wt.topCraftableNow?.quoteCommand).toBe("+works/quote metals 3");
  });

  it("Wave PM: ranks all 16 craftable refit modules at Dockmaster buyback floor and optimizes multi-port fuel bunkering", () => {
    const trade = {
      venueId: "stickney", clearedVenues: CLEARED.stickney,
      portName: "Stickney",
      creditsMinor: 1_000_000,
      stowage: {
        propellantKg: 20_000, // 20/80t -> 60t missing
        propellantMaxKg: 80_000,
        provisionsCrewDays: 60, // 60/120d -> 60d missing
        provisionsMaxCrewDays: 120,
        cargoLines: [
          { good: "industrial_parts", qty: 5 },
          { good: "structural_alloys", qty: 5 },
        ],
      },
      asks: [
        { listingId: 1, goodId: "propellant", unitPriceMinor: 6_000, quantity: 100 }, // 60cr/t (+50% markup vs Ceres 40cr/t!)
        { listingId: 2, goodId: "provisions", unitPriceMinor: 1_200, quantity: 200 },
        { listingId: 3, goodId: "industrial_parts", unitPriceMinor: 40_000, quantity: 20 },
        { listingId: 4, goodId: "structural_alloys", unitPriceMinor: 40_000, quantity: 20 },
      ],
      marketBulletins: {
        byGood: {
          propellant: [
            { venue: "ceres", portId: "ceres", portName: "Ceres", bestAskMinor: 4_000, askQty: 500, bestBidMinor: 3_600, bidQty: 200, isCurrentPort: false },
            { venue: "stickney", portId: "stickney", portName: "Stickney", bestAskMinor: 6_000, askQty: 100, bestBidMinor: 5_000, bidQty: 100, isCurrentPort: true },
          ],
        },
      },
    };

    const mods = buildModuleCraftVsBuyAdvisor(trade);
    expect(mods.rows.length).toBe(16);
    expect(mods.status).toBe("inputs_ready");
    // mount_mg: 1 industrial_parts (40k) => 10x mg_coax @ 60% buyback (150k ea = 1.5M) => +1.46M / 24 WU = +60,833 minor/WU!
    expect(mods.topCraftableNow?.recipeId).toBe("mount_mg");
    expect(mods.topCraftableNow?.stowedCraftableBatches).toBe(5);
    expect(mods.topCraftableNow?.quoteCommand).toBe("+works/quote mount_mg 1");

    const fuel = buildFuelBunkeringAdvisor(trade);
    expect(fuel.fuelMissingT).toBe(60);
    expect(fuel.storesMissingDays).toBe(60);
    expect(fuel.localFuelMarkupPct).toBe(50);
    expect(fuel.fuelFillSavingsMinor).toBe(120_000); // 60t * 20cr = 1,200cr saved bunkering at Ceres!
    expect(fuel.verdict).toBe("buy_minimum_only");
    expect(fuel.buyFuelCommand).toBe("+market/buy propellant 20"); // 25% of 80t cap = 20t transit minimum
    expect(fuel.buyStoresCommand).toBe("+market/buy provisions 60");
    expect(fuel.planCheapestFuelPortCommand).toBe("+ship/plan ceres");
  });

  it("Wave PN: models Prospector drill battery endurance/safe radius and relay entanglement manufacturing margins", () => {
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      creditsMinor: 800_000,
      stowage: {
        cargoLines: [
          { good: "structural_alloys", qty: 4 },
          { good: "instrument_boards", qty: 2 },
          { good: "relay_blank", qty: 1 },
        ],
      },
      asks: [
        { listingId: 1, goodId: "structural_alloys", unitPriceMinor: 40_000, quantity: 20 },
        { listingId: 2, goodId: "instrument_boards", unitPriceMinor: 90_000, quantity: 20 },
      ],
      bids: [
        { listingId: 3, goodId: "strategic_ore", unitPriceMinor: 60_000, quantity: 50, funded: true },
        { listingId: 4, goodId: "relay_blank", unitPriceMinor: 220_000, quantity: 10, funded: true },
      ],
    };

    // Prospector battery endurance: strategic_ore rich = 4 cycles (8,000 cu, 120m drill + 10m recharge = 130m)
    // Safe drive budget = 95,000 - 8,000 - 2,000 = 85,000 cu -> floor(85,000 / 4,500) = 18 km safe 1-way radius!
    const end = buildRigBatteryEndurancePlanner(trade, 1);
    expect(end.rows.length).toBe(12); // 4 ores * 3 grades
    expect(end.bestRichProfile?.oreSlug).toBe("strategic_ore");
    expect(end.bestRichProfile?.cyclesToFill).toBe(4);
    expect(end.bestRichProfile?.drillEnergyCu).toBe(8_000);
    expect(end.bestRichProfile?.maxSafeOneWayKm).toBe(18);
    expect(end.bestRichProfile?.hopperRevenueMinor).toBe(720_000);
    expect(end.quietSoundPreviewCommand).toBe("+tv/1 sound quiet");
    expect(end.bestMinePreviewCommand).toBe("+tv/1 mine strategic 4");
    expect(end.richVsLeanSpeedupPct).toBeGreaterThanOrEqual(280);

    // Relay chain: 2*40k + 90k = 170k blank BOM vs 220k bid => +50k margin (+1,042/WU); pair chain = 170k + 180k = 350k
    const rel = buildRelayManufacturingAdvisor(trade);
    expect(rel.blankCraftInputMinor).toBe(170_000);
    expect(rel.blankCraftMarginMinor).toBe(50_000);
    expect(rel.pairTotalChainInputMinor).toBe(350_000);
    expect(rel.craftableBlanksNow).toBe(2); // min(floor(4/2), 2) = 2
    expect(rel.craftablePairsNow).toBe(1); // min(1 blank, floor(2/2) boards) = 1
    expect(rel.status).toBe("ready_to_craft");
    expect(rel.listFacilitiesCommand).toBe("@facility/list");
    expect(rel.relayBlankDepthCommand).toBe("+market/depth tacsim:relay_blank");
  });

  it("Wave PO: compares rig lease deposits vs build BOM and computes exact 5%-fee + Co-op Bid vs Personal Ask break-even", () => {
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      creditsMinor: 700_000,
      stowage: {
        cargoLines: [
          { good: "metals", qty: 10 }, // wide spread: bid 200cr, ask 240cr -> undercut 239cr beats 5% fee!
          { good: "volatiles", qty: 10 }, // tight spread: bid 100cr, ask 104cr -> undercut 103cr loses after 5% fee -> hit bid!
        ],
      },
      asks: [
        { listingId: 1, goodId: "structural_alloys", unitPriceMinor: 45_000, quantity: 20 },
        { listingId: 2, goodId: "industrial_parts", unitPriceMinor: 52_000, quantity: 20 },
        { listingId: 3, goodId: "metals", unitPriceMinor: 24_000, quantity: 50 },
        { listingId: 4, goodId: "volatiles", unitPriceMinor: 10_400, quantity: 50 },
      ],
      bids: [
        { listingId: 5, goodId: "metals", unitPriceMinor: 20_000, quantity: 50, funded: true },
        { listingId: 6, goodId: "volatiles", unitPriceMinor: 10_000, quantity: 50, funded: true },
      ],
    };

    const leaseVsBuild = buildRigLeaseVsBuildAdvisor(trade);
    expect(leaseVsBuild.rows.length).toBe(4);
    // Prospector: lease 140k + 500k deposit = 640k vs 5*45k + 2*52k = 329k of bulk materials
    expect(leaseVsBuild.prospectorRow?.leaseUpfrontCashMinor).toBe(640_000);
    expect(leaseVsBuild.prospectorRow?.buildFinishedBomMinor).toBe(329_000);
    expect(leaseVsBuild.prospectorRow?.leasePreviewCommand).toBe("+tv/lease");
    expect(leaseVsBuild.prospectorRow?.yardQuoteCommand).toBe("+yard/quote tv_prospector");

    // Bid vs Personal Ask with active 25% Co-op charter (metals ref 200cr, volatiles ref 100cr):
    const coop = parseCoopStatementLines([
      "The Slack Water (FPC-D-04-01).",
      "Charter: in force.",
      "Terms: stake 25,000.00cr; 250‰ of trading margin; buyout 90,000.00cr.",
    ]);
    const bva = buildBidVsAskNetProceedsAdvisor(trade, coop);
    expect(bva.coopSharePermille).toBe(250);
    expect(bva.status).toBe("post_ask_edge");
    expect(bva.postAskWinsCount).toBe(1);
    expect(bva.hitBidNowCount).toBe(1);
    expect(bva.topPostAskRow?.goodSlug).toBe("metals");
    // metals @ bid 20,000 (== ref) -> netBidTotal = 200,000.
    // undercut ask 23,900: gross 239,000 - 5% fees (2390+7170+2390=11,950) - 25% Co-op margin on 39,000 (9,750) = 217,300 (+17,300 gain!)
    expect(bva.topPostAskRow?.netBidTotalMinor).toBe(200_000);
    expect(bva.topPostAskRow?.netSuggestedAskTotalMinor).toBe(217_300);
    expect(bva.topPostAskRow?.extraNetFromAskMinor).toBe(17_300);
    const volRow = bva.rows.find((r) => r.goodSlug === "volatiles")!;
    expect(volRow.decision).toBe("hit_bid_now");
    expect(volRow.breakEvenAskUnitMinor).toBeGreaterThan(10_400);
  });

  it("Wave PP: audits Kirkwood/Isidis customs duties + restricted strategic_ore papers and scans emergency reach premium spikes", () => {
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      portName: "Ceres Freeport",
      creditsMinor: 500_000,
      stowage: {
        cargoLines: [
          { good: "metals", qty: 10 }, // 10 * 20,000 = 200,000 non-store
          { good: "strategic_ore", qty: 2 }, // 2 * 60,000 = 120,000 non-store + restricted + Isidis Belt export
        ],
        supplyLines: [
          { good: "propellant", qty: 20 }, // consumable: excluded from Kirkwood hold duty, included in Isidis 5% Belt export
          { good: "provisions", qty: 30 }, // consumable: excluded from both
        ],
      },
      locker: {
        items: [
          { good: "volatiles", qty: 10 }, // not in hold (excluded from Kirkwood transit), included in Isidis 5% Belt export
        ],
      },
      asks: [
        { listingId: 1, goodId: "provisions", unitPriceMinor: 1_000, quantity: 200 },
        { listingId: 2, goodId: "volatiles", unitPriceMinor: 10_000, quantity: 200 },
      ],
      bids: [],
      marketBulletins: {
        byGood: {
          volatiles: [
            { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestBidMinor: null, bidQty: 0, bestAskMinor: 10_000, askQty: 200, isCurrentPort: true },
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 15_000, bidQty: 100, bestAskMinor: null, askQty: 0, isCurrentPort: false },
          ],
          metals: [
            { venue: "luna", portId: "luna", portName: "Luna Port", bestBidMinor: 25_000, bidQty: 50, bestAskMinor: null, askQty: 0, isCurrentPort: false },
          ],
          propellant: [
            // Titan emergency list is provisions-only, so +45% on propellant at Titan is elevated_premium (not emergency_cap)
            { venue: "titan", portId: "titan", portName: "Titan Port", bestBidMinor: 5_800, bidQty: 80, bestAskMinor: null, askQty: 0, isCurrentPort: false },
          ],
        },
      },
    };

    // 1. Customs & restricted papers audit without license
    const blocked = buildPolityCustomsDutyAdvisor(trade, "none", []);
    // Hold dutiable catalog = 200,000 (metals) + 120,000 (strategic_ore) = 320,000 (propellant & provisions excluded!)
    // Kirkwood 2% = 6,400 (> 5,000 floor)
    expect(blocked.holdDutiableUnits).toBe(12);
    expect(blocked.holdDutiableCatalogMinor).toBe(320_000);
    expect(blocked.kirkwoodTransitDutyMinor).toBe(6_400);
    // Isidis 5% Belt exports: strategic_ore 2*60k*5%=6,000 + propellant 20*4k*5%=4,000 + volatiles 10*10k*5%=5,000 = 15,000
    expect(blocked.isidisDutiableUnits).toBe(32);
    expect(blocked.isidisImportDutyMinor).toBe(15_000);
    expect(blocked.restrictedStatus).toBe("blocked");
    expect(blocked.status).toBe("restricted_risk");
    expect(blocked.checkTerritoryCommand).toBe("+territory");
    expect(blocked.checkLawCommand).toBe("+law");
    expect(blocked.checkLicenseCommand).toBe("+license");

    // With active license + registered claim -> papers_ready, duty_exposure status
    const cleared = buildPolityCustomsDutyAdvisor(trade, "active", [
      {
        site: "ahuna_mons",
        block: "A",
        untilText: "140 IC days",
        workedT: 100,
        floorT: 100,
        workedPct: 100,
        canRenew: true,
        plotCommand: "+claim/plot ahuna_mons A",
        renewCommand: "+claim/renew ahuna_mons A",
        releaseCommand: "+claim/release ahuna_mons A",
      },
    ]);
    expect(cleared.restrictedStatus).toBe("papers_ready");
    expect(cleared.status).toBe("duty_exposure");

    // Small hold hits 50.00cr (5,000 minor) Kirkwood floor
    const smallHold = buildPolityCustomsDutyAdvisor({ stowage: { cargoLines: [{ good: "metals", qty: 1 }] } });
    expect(smallHold.kirkwoodTransitDutyMinor).toBe(5_000);

    // 2. Emergency Stockout & Reach Premium Scanner
    const spikes = buildEmergencyReachPremiumAdvisor(trade);
    expect(spikes.status).toBe("emergency_spike");
    expect(spikes.emergencyCount).toBe(1);
    expect(spikes.elevatedCount).toBe(2);
    expect(spikes.topOpportunity?.portId).toBe("stickney");
    expect(spikes.topOpportunity?.goodSlug).toBe("volatiles");
    expect(spikes.topOpportunity?.tier).toBe("emergency_cap");
    expect(spikes.topOpportunity?.premiumPermille).toBe(500);
    expect(spikes.topOpportunity?.unitSpreadMinor).toBe(5_000);
    expect(spikes.topOpportunity?.estimatedProfitMinor).toBe(500_000);
    expect(spikes.topOpportunity?.planRouteCommand).toBe("+ship/plan stickney");
    const titanProp = spikes.rows.find((r) => r.portId === "titan" && r.goodSlug === "propellant")!;
    expect(titanProp.isEmergencyLifeSupport).toBe(false);
    expect(titanProp.tier).toBe("elevated_premium");

    // Calm sky fallback
    const calm = buildEmergencyReachPremiumAdvisor({ venueId: "ceres", clearedVenues: CLEARED.ceres, asks: [], bids: [] });
    expect(calm.status).toBe("calm_sky");
    expect(calm.checkChartCommand).toBe("+chart");
    expect(calm.refreshBulletinCommand).toBe("+market");
  });

  it("Wave PQ: tracks Ceres vendor ore intake saturation + overflow refining and plans space hull ordnance reloads + screen defense", () => {
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      hullClass: "Dray-P",
      hullUnit: "tacsim.unit.dray_p",
      creditsMinor: 900_000,
      stowage: {
        cargoLines: [
          { good: "metal_ore", qty: 50 }, // exceeds live 20t intake -> +30t overflow!
          { good: "pd_box", qty: 3 }, // Dray-P needs 8 pd_box -> missing 5!
        ],
      },
      asks: [
        { listingId: 1, goodId: "structural_alloys", unitPriceMinor: 40_000, quantity: 50 },
        { listingId: 2, goodId: "carbon_ore", unitPriceMinor: 5_000, quantity: 50 },
        { listingId: 3, goodId: "volatiles", unitPriceMinor: 10_000, quantity: 50 },
        { listingId: 4, goodId: "pd_box", unitPriceMinor: 25_000, quantity: 50 },
      ],
      bids: [
        { listingId: 10, goodId: "metal_ore", unitPriceMinor: 7_000, quantity: 20, funded: true },
        { listingId: 11, goodId: "ice_ore", unitPriceMinor: 3_500, quantity: 200, funded: true },
        { listingId: 12, goodId: "carbon_ore", unitPriceMinor: 5_000, quantity: 100, funded: true },
        { listingId: 13, goodId: "strategic_ore", unitPriceMinor: 60_000, quantity: 2, funded: true }, // 17% of 12t cap -> tight!
        { listingId: 14, goodId: "metals", unitPriceMinor: 22_000, quantity: 100, funded: true }, // 4/10 * 22k = 8,800/t ore > 7,000 raw bid
      ],
    };

    // 1. Vendor Mill Ore Intake Saturation Tracker
    const intake = buildVendorOreIntakeSaturationAdvisor(trade);
    expect(intake.rows.length).toBe(4);
    expect(intake.status).toBe("overflow_blocked");
    expect(intake.overflowCount).toBe(1);
    expect(intake.saturatedCount).toBe(1); // strategic_ore 2/12 = 17% < 25%
    expect(intake.totalOverflowTonnes).toBe(30);
    expect(intake.topAttentionRow?.oreSlug).toBe("metal_ore");
    expect(intake.topAttentionRow?.dumpableNowQty).toBe(20);
    expect(intake.topAttentionRow?.overflowQty).toBe(30);
    expect(intake.topAttentionRow?.daysWaitForOverflow).toBe(1); // 30 / 40t/day = 1 day
    expect(intake.topAttentionRow?.worksRefinedValuePerOreMinor).toBe(8_800);
    expect(intake.topAttentionRow?.refinePremiumPerOreMinor).toBe(1_800);
    expect(intake.topAttentionRow?.worksQuoteCommand).toBe("+works/quote metals");
    expect(intake.checkVendorsCommand).toBe("+market/vendors");

    // 2. Space Hull Ordnance & Defensive Screen Readiness Planner
    const drayOrd = buildSpaceOrdnanceReadinessAdvisor(trade);
    expect(drayOrd.fitId).toBe("dray_p");
    expect(drayOrd.pdcRoundsCap).toBe(4_000);
    expect(drayOrd.screenStopsLoneSalvoDefault).toBe(false);
    expect(drayOrd.status).toBe("restock_needed");
    expect(drayOrd.lines.length).toBe(1);
    expect(drayOrd.lines[0]!.goodSlug).toBe("pd_box");
    expect(drayOrd.lines[0]!.missingUnits).toBe(5);
    expect(drayOrd.missingReloadBuyCostMinor).toBe(125_000); // 5 * 25,000
    expect(drayOrd.lines[0]!.worksBatchInputMinor).toBe(55_000); // 40k + 5k + 10k
    expect(drayOrd.topBuyPreviewCommand).toBe("+market/buy pd_box 5");
    expect(drayOrd.topCraftQuoteCommand).toBe("+works/quote pd_box");

    // Corvette fit checks all 3 munitions (12 pd_box, 24 spinal_round, 8 torpedo) + warship screen
    const corvOrd = buildSpaceOrdnanceReadinessAdvisor({ ...trade, hullUnit: "tacsim.unit.corvette" });
    expect(corvOrd.fitId).toBe("corvette");
    expect(corvOrd.screenStopsLoneSalvoDefault).toBe(true);
    expect(corvOrd.lines.length).toBe(3);
    // Full reload: 12*25k (300k) + 24*60k (1,440k) + 8*400k (3,200k) = 4,940,000
    expect(corvOrd.fullReloadBuyCostMinor).toBe(4_940_000);
    // Highest missing buy cost is torpedo (8 * 400k = 3,200k)
    expect(corvOrd.topBuyPreviewCommand).toBe("+market/buy torpedo 8");
    expect(corvOrd.topCraftQuoteCommand).toBe("+works/quote torpedo");
  });

  it("Wave PR: plans orbital asteroid cluster yields + frontier bloom heat and compares refit power-plant craft ROI + mind core tiers", () => {
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      hullClass: "Dray-P",
      hullUnit: "tacsim.unit.dray_p",
      creditsMinor: 800_000,
      stowage: {
        cargoLines: [
          { good: "structural_alloys", qty: 3 },
          { good: "industrial_parts", qty: 2 },
          { good: "carbon_ore", qty: 2 },
        ],
      },
      asks: [
        { listingId: 1, goodId: "structural_alloys", unitPriceMinor: 40_000, quantity: 50 },
        { listingId: 2, goodId: "industrial_parts", unitPriceMinor: 40_000, quantity: 50 },
        { listingId: 3, goodId: "carbon_ore", unitPriceMinor: 5_000, quantity: 50 },
      ],
      bids: [
        { listingId: 10, goodId: "strategic_ore", unitPriceMinor: 60_000, quantity: 12, funded: true },
        { listingId: 11, goodId: "metal_ore", unitPriceMinor: 7_000, quantity: 200, funded: true },
      ],
    };

    // 1. Orbital Asteroid Cluster Mining & Bloom-Heat Planner
    const orb = buildOrbitalClusterMiningPlanner(trade);
    expect(orb.isProspectorHull).toBe(true);
    expect(orb.status).toBe("prospector_ready");
    expect(orb.maxCollectorDrones).toBe(4);
    expect(orb.rows.length).toBe(4);
    expect(orb.bestStrategicCluster?.clusterId).toBe("kirkwood_gap_3_1");
    expect(orb.bestStrategicCluster?.hasOpenStrategicRock).toBe(true);
    expect(orb.bestStrategicCluster?.heatPerCycleClaimed).toBe(6);
    expect(orb.bestStrategicCluster?.heatPerCycleUnclaimed).toBe(24);
    expect(orb.bestStrategicCluster?.laserCyclesToFill).toBe(22);
    expect(orb.bestStrategicCluster?.fullHoldGrossMinor).toBe(720_000); // the bid wants 12 of 86: 12 * 60,000
    expect(orb.topAutopilotCommand).toBe("+helm/autopilot kirkwood_gap_3_1");
    expect(orb.mineStatusCommand).toBe("+mine");
    expect(orb.minePingCommand).toBe("+mine/ping");

    // Standard Dray gets refit warning
    const stdDray = buildOrbitalClusterMiningPlanner({ ...trade, hullClass: "Dray", hullUnit: "tacsim.unit.dray" });
    expect(stdDray.isProspectorHull).toBe(false);
    expect(stdDray.status).toBe("need_dray_p_refit");

    // 2. Refit Power-Plant & Mind Core Budget Matrix
    const plants = buildRefitPlantAndCoreBudgetAdvisor(trade);
    expect(plants.plantRows.length).toBe(4);
    expect(plants.coreTiers.length).toBe(3);
    expect(plants.status).toBe("inputs_ready");
    expect(plants.craftableNowCount).toBe(3); // light, vehicle, walker all craftable from stowed 3 alloys + 2 parts + 2 carbon!
    // plant_light: inputs 40k + 5k = 45k for 5 units (2.5M retail -> 2,455,000 savings / 60 WU = 40,916 minor/WU!)
    expect(plants.topPlantCraftRow?.recipeId).toBe("plant_light");
    expect(plants.topPlantCraftRow?.batchInputCostMinor).toBe(45_000);
    expect(plants.topPlantCraftRow?.batchSavingsMinor).toBe(2_455_000);
    expect(plants.topPlantCraftRow?.savingsPerWuMinor).toBe(40_916);
    expect(plants.coreShopCommand).toBe("+core");
    expect(plants.topPlantQuoteCommand).toBe("+works/quote plant_light");
  });

  it("Wave PS: detects Vesta NPC hauler contested lanes vs player-only niches and computes exact facility daily upkeep + 7d reopen reserves", () => {
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      portName: "Ceres Freeport",
      creditsMinor: 120_000, // 1,200cr covers Workshop (860.09cr 7d idle reserve) and Refinery (1,073.59cr) -> 2/5 facilities
      asks: [
        { listingId: 1, goodId: "volatiles", unitPriceMinor: 10_000, quantity: 100 },
        { listingId: 2, goodId: "metals", unitPriceMinor: 20_000, quantity: 100 },
      ],
      bids: [],
      marketBulletins: {
        byGood: {
          volatiles: [
            { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestBidMinor: null, bidQty: 0, bestAskMinor: 10_000, askQty: 100, isCurrentPort: true },
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 12_500, bidQty: 80, bestAskMinor: null, askQty: 0, isCurrentPort: false },
          ],
          metals: [
            { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestBidMinor: null, bidQty: 0, bestAskMinor: 20_000, askQty: 100, isCurrentPort: true },
            { venue: "luna", portId: "luna", portName: "Luna Port", bestBidMinor: 24_000, bidQty: 60, bestAskMinor: null, askQty: 0, isCurrentPort: false },
          ],
        },
      },
    };

    // 1. NPC Hauler Competition Radar
    const radar = buildNpcHaulerCompetitionAdvisor(trade);
    expect(radar.rows.length).toBe(2);
    expect(radar.status).toBe("npc_front_run_alert");
    expect(radar.npcContestedCount).toBe(1);
    expect(radar.playerUncontestedCount).toBe(1);
    expect(radar.topContestedRow?.goodSlug).toBe("volatiles");
    expect(radar.topContestedRow?.grossMarginPermille).toBe(250);
    expect(radar.topContestedRow?.lotProfitMinor).toBe(100_000); // 40 * 2,500
    expect(radar.topUncontestedRow?.goodSlug).toBe("metals");
    expect(radar.topUncontestedRow?.lotProfitMinor).toBe(160_000); // 40 * 4,000
    expect(radar.topPlanCommand).toBe("+ship/plan luna");

    // 2. Facility Ownership Daily Upkeep & 7d Reopen Reserve Calculator
    const upkeep = buildFacilityUpkeepOwnershipAdvisor(trade);
    expect(upkeep.rows.length).toBe(5);
    expect(upkeep.status).toBe("reserve_funded");
    expect(upkeep.lowestUpkeepFacility?.facilityId).toBe("workshop");
    // Exact crates/mush-industry/src/cost.rs math for Occator Workshop:
    // writeOff=20,548 + upkeep=12,329 + payroll=90,000 = 122,877; idle 10% = 12,287; 7d reopen = 86,009
    expect(upkeep.lowestUpkeepFacility?.dailyCostMinor).toBe(122_877);
    expect(upkeep.lowestUpkeepFacility?.idleDailyCostMinor).toBe(12_287);
    expect(upkeep.lowestUpkeepFacility?.reopenReserve7dMinor).toBe(86_009);
    expect(upkeep.cashCoversReopenCount).toBe(3); // workshop (86,009) + refinery (93,681) + works (118,517) <= 120,000; yard & recovery > 120,000
    expect(upkeep.listFacilitiesCommand).toBe("@facility/list");
    expect(upkeep.listWorkOrdersCommand).toBe("@wo/list");
    expect(upkeep.listAccountsCommand).toBe("@account/list");
  });

  it("Wave PT: ranks all 7 surface mining sites by bankroll tier and audits hull resale admission gates + fuel/stores transfer value", () => {
    // 1. Surface Mining Site Directory
    const rich = buildSurfaceMiningSiteDirectoryAdvisor({ venueId: "ceres", clearedVenues: CLEARED.ceres, creditsMinor: 800_000 }, "active");
    expect(rich.rows.length).toBe(7);
    expect(rich.status).toBe("bonded_tier_ready");
    expect(rich.affordableCount).toBe(7);
    expect(rich.recommendedSite?.portWord).toBe("occator");
    expect(rich.recommendedSite?.upfrontMinor).toBe(700_000);
    expect(rich.recommendedSite?.workFloorTonnes).toBe(100);
    expect(rich.recommendedPlanCommand).toBe("+ship/plan occator");

    const starter = buildSurfaceMiningSiteDirectoryAdvisor({ venueId: "ceres", clearedVenues: CLEARED.ceres, creditsMinor: 50_000 }, "none");
    expect(starter.status).toBe("commons_starter");
    expect(starter.affordableCount).toBe(2); // commons + rheasilvia
    expect(starter.recommendedSite?.portWord).toBe("rheasilvia");
    expect(starter.recommendedPlanCommand).toBe("+ship/plan rheasilvia");

    // 2. Hull Resale Readiness Checklist
    const coop = parseCoopStatementLines([
      "The Slack Water (FPC-D-04-01).",
      "Charter: in force.",
      "Terms: stake 25,000.00cr; 250‰ of trading margin; buyout 90,000.00cr.",
    ]);
    const bay = parseBayLines(["Phoenix (#77) stands in a workshop.", "Condition: operational."]);
    const blocked = buildHullResaleReadinessAdvisor(
      {
        venueId: "ceres", clearedVenues: CLEARED.ceres,
        hullId: "#77",
        stowage: {
          propellantKg: 40_000,
          provisionsCrewDays: 50,
          cargoLines: [{ good: "metals", qty: 5 }],
        },
        asks: [
          { listingId: 1, goodId: "propellant", unitPriceMinor: 4_000, quantity: 100 },
          { listingId: 2, goodId: "provisions", unitPriceMinor: 1_000, quantity: 100 },
        ],
      },
      bay,
      coop,
    );
    expect(blocked.status).toBe("blocked");
    expect(blocked.blockerCount).toBe(3); // charter + hold laden + workshop bay
    expect(blocked.isCharterLocked).toBe(true);
    expect(blocked.inWorkshopBay).toBe(true);
    expect(blocked.nonConsumableCargoUnits).toBe(5);
    expect(blocked.fuelAndStoresForfeitMinor).toBe(210_000); // 40*4k + 50*1k

    const ready = buildHullResaleReadinessAdvisor(
      {
        venueId: "ceres", clearedVenues: CLEARED.ceres,
        hullId: "#77",
        stowage: { propellantKg: 20_000, provisionsCrewDays: 10, cargoLines: [] },
      },
      null,
      null,
    );
    expect(ready.status).toBe("ready_to_price");
    expect(ready.blockerCount).toBe(0);
    expect(ready.fuelAndStoresForfeitMinor).toBe(90_000); // 20*4k + 10*1k
    expect(ready.listAssetsCommand).toBe("@asset/list");
    expect(ready.inspectBayCommand).toBe("+bay ship");
    expect(ready.checkCoreCommand).toBe("+core");
  });

  it("Wave PU: tracks 73,130cr/day system export faucet sinks and computes exact Dray surface landing throttle floors + 250‰ eco fuel savings", () => {
    const trade = {
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      portName: "Ceres Freeport",
      creditsMinor: 600_000,
      stowage: {
        cargoKg: 100_000, // 100t cargo + 80t prop + 480kg stores + 100kg crew -> capped at 181,000 kg full rated payload!
        propellantKg: 80_000,
        provisionsCrewDays: 120,
        cargoLines: [{ good: "structural_alloys", qty: 20 }],
      },
      asks: [
        { listingId: 1, goodId: "instrument_boards", unitPriceMinor: 90_000, quantity: 50 },
        { listingId: 2, goodId: "structural_alloys", unitPriceMinor: 40_000, quantity: 50 },
      ],
      bids: [],
    };

    // 1. System Export Faucet Demand Sinks
    const sinks = buildExportFaucetDemandSinkAdvisor(trade);
    expect(sinks.rows.length).toBe(8);
    expect(sinks.totalSystemFaucetMinorPerDay).toBe(7_313_000); // 73,130cr/IC day exact sum!
    expect(sinks.status).toBe("stowed_sink_match");
    // 20t structural_alloys stowed: Titan pays 760cr (1,520,000) > Deimos 460cr (920,000) -> matchedStowedSink = Titan!
    expect(sinks.matchedStowedSink?.portId).toBe("titan");
    expect(sinks.matchedStowedSink?.stowedSinkValueMinor).toBe(1_520_000);
    // Ceres clears no ship for Titan, so there is no plan to press.
    expect(sinks.topPlanCommand).toBe("");
    // Highest daily margin sink: Deimos Syrtis Bonded instrument_boards (26 * 20,000 = 520,000/day)
    expect(sinks.topFaucetSink?.portId).toBe("deimos");
    expect(sinks.topFaucetSink?.goodSlug).toBe("instrument_boards");
    expect(sinks.topFaucetSink?.dailyMarginMinor).toBe(520_000);

    // 2. Surface Landing TWR & Brachistochrone Throttle Optimizer (100t cargo + 80t prop + 480kg stores + 100kg crew = 180,580 kg)
    const laden = buildLandingTwrAndThrottleOptimizer(trade);
    expect(laden.payloadKg).toBe(180_580);
    expect(laden.totalDepartureMassKg).toBe(420_580);
    // Exact crates/tacsim/src/port/passage.rs::least_landing_throttle:
    // Full rated 421t @ Ceres 28 mg -> ceil(1200 * 28 / 50) = 672‰; @ Vesta 25 mg -> 600‰; Luna 165 mg -> cannot land!
    expect(laden.ceresMinThrottlePermille).toBe(672);
    expect(laden.vestaMinThrottlePermille).toBe(600);
    expect(laden.status).toBe("heavy_throttle_floor");
    const luna = laden.bodyRows.find((b) => b.bodyId === "luna")!;
    expect(luna.canLand).toBe(false);
    expect(luna.minSafeThrottlePermille).toBeNull();
    expect(laden.planCeresSafeCommand).toBe("+ship/plan ahuna throttle=672");
    expect(laden.planEcoOrbitalCommand).toBe("+ship/plan stickney throttle=250");
    // 250‰ cruise saves 50% fuel at 200% transit time, unsafe for Ceres landing
    const ecoTier = laden.throttleTiers.find((t) => t.throttlePermille === 250)!;
    expect(ecoTier.fuelSavedPct).toBe(50);
    expect(ecoTier.timeMultiplierPct).toBe(200);
    expect(ecoTier.ceresLandingSafe).toBe(false);

    // Light empty Dray (100 kg crew only) drops Ceres landing floor to 384‰
    const light = buildLandingTwrAndThrottleOptimizer({ venueId: "ceres", clearedVenues: CLEARED.ceres });
    expect(light.ceresMinThrottlePermille).toBe(384);
    expect(light.status).toBe("light_eco_ready");
  });

  it("Wave PV: computes relay service tariff payback days and passenger cabin berth net fare + provisions top-up", () => {
    const trade = {
      venueId: "stickney", clearedVenues: CLEARED.stickney,
      portName: "Stickney Yards",
      creditsMinor: 300_000,
      stowage: {
        provisionsCrewDays: 10, // needs 14 for 2 souls * 7d -> missing 4d!
      },
      asks: [
        { listingId: 1, goodId: "structural_alloys", unitPriceMinor: 40_000, quantity: 50 },
        { listingId: 2, goodId: "instrument_boards", unitPriceMinor: 90_000, quantity: 50 },
        { listingId: 3, goodId: "provisions", unitPriceMinor: 1_000, quantity: 100 },
      ],
      bids: [],
    };

    // 1. Entanglement Relay Service Tariff & Payback
    const relay = buildRelayServiceTariffAdvisor(trade);
    expect(relay.pairInputBomMinor).toBe(170_000); // 2*40k + 90k
    expect(relay.relayPairCommand).toBe("+relaypair");
    expect(relay.relayStockCommand).toBe("+relaypair");
    expect(relay.relayFleetCommand).toBe("+relayfleet");

    // 2. Passenger Cabin Berth & Provisions Margin (at Stickney -> Leila needs 4 more crew-days!)
    const paxShort = buildPassengerBerthEconomicsAdvisor(trade);
    expect(paxShort.status).toBe("top_up_provisions");
    expect(paxShort.localTraveler?.id).toBe("leila");
    expect(paxShort.localTraveler?.hasFollowUpQuest).toBe(true);
    expect(paxShort.localTraveler?.openingNetMarginMinor).toBe(23_000); // 30k - 7k
    expect(paxShort.localTraveler?.maxNetMarginMinor).toBe(43_000); // 50k - 7k
    expect(paxShort.missingProvisionsDays).toBe(4);
    expect(paxShort.buyProvisionsPreviewCommand).toBe("+market/buy provisions 4");
    expect(paxShort.checkPassageCommand).toBe("+passage");
    expect(paxShort.checkShipCommand).toBe("+ship");

    // With 20d provisions at Ceres -> Nadia ready to board!
    const paxReady = buildPassengerBerthEconomicsAdvisor({
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      stowage: { provisionsCrewDays: 20 },
    });
    expect(paxReady.status).toBe("local_traveler_ready");
    expect(paxReady.localTraveler?.id).toBe("nadia");
    expect(paxReady.missingProvisionsDays).toBe(0);
    expect(paxReady.buyProvisionsPreviewCommand).toBe("");
  });

  it("Wave PW: plans Ceres sortie crew & tender leases and compares port release fees, locker arrears & workshop tariffs", () => {
    // 1. Surface Sortie Crew & Tender Support Roster (at Ceres with 10,000cr -> Prospector 6,400cr + Tender 8,800cr funded!)
    const ceresReady = buildSortieCrewAndSupportAdvisor({
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      portName: "Ceres Freeport",
      creditsMinor: 1_000_000,
    });
    expect(ceresReady.isAtCeres).toBe(true);
    expect(ceresReady.crewRows).toHaveLength(3);
    expect(ceresReady.miningCrewCount).toBe(2);
    expect(ceresReady.combatCrewCount).toBe(1);
    expect(ceresReady.fleetRows).toHaveLength(4);
    expect(ceresReady.affordableFleetCount).toBe(2); // prospector 640k + tender 880k
    expect(ceresReady.canAffordTender).toBe(true);
    expect(ceresReady.tenderUpfrontMinor).toBe(880_000);
    expect(ceresReady.tenderServiceReachMeters).toBe(15);
    expect(ceresReady.status).toBe("ceres_full_support_ready");
    expect(ceresReady.checkCrewCommand).toBe("+sortie/crew");
    expect(ceresReady.checkPlansCommand).toBe("+sortie/plans");
    expect(ceresReady.checkTvCommand).toBe("+tv");

    // Low cash at Ceres -> crew still 0cr, flags deposit gap to Tender
    const ceresLowCash = buildSortieCrewAndSupportAdvisor({
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      creditsMinor: 300_000,
    });
    expect(ceresLowCash.status).toBe("ceres_crew_ready");
    expect(ceresLowCash.canAffordTender).toBe(false);

    // 2. Port Release Fee, Locker Arrears & Workshop Tariff Comparison
    // At Ceres (1.20x workshop) with a 1,200cr repair quote -> Stickney (1.00x) saves exactly 200cr!
    const ceresBayReport = parseBayLines([
      "Salt Moth (#12) stands in a workshop.",
      "all  1,200.00cr  6h00",
    ]);
    const ceresDivert = buildPortServicesAndReleaseFeeAdvisor(
      {
        venueId: "ceres", clearedVenues: CLEARED.ceres,
        creditsMinor: 500_000,
        locker: { open: true, massKg: 3_500, rateMinor: 400, arrearsMinor: 0 },
      },
      ceresBayReport,
    );
    expect(ceresDivert.releaseFeeMinor).toBe(150_000);
    expect(ceresDivert.lockerDailyRentMinor).toBe(400);
    expect(ceresDivert.lockerRent7dMinor).toBe(2_800);
    expect(ceresDivert.liveRepairQuoteMinor).toBe(120_000);
    expect(ceresDivert.stickneyEquivalentRepairMinor).toBe(100_000);
    expect(ceresDivert.stickneyRepairSavingsMinor).toBe(20_000);
    expect(ceresDivert.status).toBe("divert_stickney_saves");
    expect(ceresDivert.checkBayCommand).toBe("+bay ship");
    expect(ceresDivert.checkLockerCommand).toBe("+locker");
    expect(ceresDivert.planWorkshopPortCommand).toBe("+ship/plan stickney");

    // Unpaid locker arrears triggers arrears_or_reserve_short warning
    const arrearsCase = buildPortServicesAndReleaseFeeAdvisor({
      venueId: "stickney", clearedVenues: CLEARED.stickney,
      creditsMinor: 500_000,
      locker: { open: true, massKg: 2_000, rateMinor: 200, arrearsMinor: 1_200 },
    });
    expect(arrearsCase.status).toBe("arrears_or_reserve_short");
    expect(arrearsCase.totalCashReserveNeededMinor).toBe(151_200);
    expect(arrearsCase.planWorkshopPortCommand).toBe("+ship/plan ceres");

    // Outer port (Luna) with sufficient cash -> flags no_local_workshop (0 berths)
    const lunaCase = buildPortServicesAndReleaseFeeAdvisor({
      venueId: "luna", clearedVenues: CLEARED.luna,
      creditsMinor: 300_000,
    });
    expect(lunaCase.status).toBe("no_local_workshop");
    expect(lunaCase.localWorkshopBerths).toBe(0);
    // Luna clears for Deimos and Titan alone, and neither has a workshop.
    expect(lunaCase.planWorkshopPortCommand).toBe("");
  });

  it("Wave PX: estimates ground vehicle munitions craft savings and audits Co-op dormancy recall forfeit exposure", () => {
    // 1. Ground Combat Munitions & Works Craft Estimator
    const ammoPlan = buildGroundMunitionsRefitAdvisor({
      venueId: "stickney", clearedVenues: CLEARED.stickney,
      asks: [
        { listingId: 1, goodId: "structural_alloys", unitPriceMinor: 40_000, quantity: 20 },
        { listingId: 2, goodId: "carbon_ore", unitPriceMinor: 5_000, quantity: 20 },
        { listingId: 3, goodId: "volatiles", unitPriceMinor: 10_000, quantity: 20 },
      ],
    });
    expect(ammoPlan.worksBatchBomMinor).toBe(55_000); // 40k + 5k + 10k
    expect(ammoPlan.scoutFullLoadMarketMinor).toBe(338_000); // 240*12cr + 20*25cr = 3,380cr
    expect(ammoPlan.lineTankFullLoadMarketMinor).toBe(650_000); // 40*150cr + 20*25cr = 6,500cr
    expect(ammoPlan.heavyTankFullLoadMarketMinor).toBe(1_550_000); // 6,000 + 500 + 9,000 = 15,500cr
    expect(ammoPlan.bestCraftAmmo.batchSavingsMinor).toBe(545_000); // 600k - 55k
    expect(ammoPlan.status).toBe("restock");
    expect(ammoPlan.quoteWorksCommand).toBe(`+works/quote ${ammoPlan.bestCraftAmmo.worksRecipeId}`);
    expect(ammoPlan.checkMarketCommand).toBe("+market");
    expect(ammoPlan.checkBayCommand).toBe("+bay ship");

    // 2. Co-op Charter Dormancy & Release Forfeit Guard
    // At Ceres with empty hold & 50t propellant + 30d stores -> 230,000 minor (2,300cr) forfeit risk!
    const activeCoop = parseCoopStatementLines([
      "Statement: the Salt Moth (FPC-D-01-01), First Captain program.",
      "Charter: in force.",
      "Terms: stake 25,000.00cr; 250‰ of trading margin; buyout 90,000.00cr.",
    ]);
    const highForfeit = buildCoopDormancyAndReleaseGuard(
      {
        venueId: "ceres", clearedVenues: CLEARED.ceres,
        stowage: { propellantKg: 50_000, provisionsCrewDays: 30, cargoLines: [] },
      },
      activeCoop,
      null,
    );
    expect(highForfeit.dormancyRealDays).toBe(7);
    expect(highForfeit.dormancyIcDays).toBe(168);
    expect(highForfeit.blockerCount).toBe(0);
    expect(highForfeit.forfeitValueMinor).toBe(230_000); // 50*4,000 + 30*1,000
    expect(highForfeit.status).toBe("high_forfeit_exposure");
    expect(highForfeit.checkCoopCommand).toBe("+coop");
    expect(highForfeit.checkOrdersCommand).toBe("+ship/orders");
    expect(highForfeit.planCeresCommand).toBe("");

    // Away from Ceres with cargo -> release_blocked + planCeresCommand
    const blockedAway = buildCoopDormancyAndReleaseGuard(
      {
        venueId: "stickney", clearedVenues: CLEARED.stickney,
        stowage: { propellantKg: 10_000, provisionsCrewDays: 5, cargoLines: [{ good: "metals", qty: 10 }] },
      },
      activeCoop,
      null,
    );
    expect(blockedAway.status).toBe("release_blocked");
    expect(blockedAway.blockerCount).toBe(2);
    expect(blockedAway.planCeresCommand).toBe("+ship/plan ceres");

    // Bought out -> graduated_or_owned (dormancy immune)
    const graduatedCoop = parseCoopStatementLines([
      "Statement: the Salt Moth (FPC-D-01-01), First Captain program.",
      "Charter: bought out — the hull is yours.",
    ]);
    const owned = buildCoopDormancyAndReleaseGuard({ venueId: "stickney", clearedVenues: CLEARED.stickney }, graduatedCoop, null);
    expect(owned.status).toBe("graduated_or_owned");
  });

  it("Wave PY: ranks multi-port process mill feedstock spreads and compares sensor/EW refit pod Works BOM vs buyback", () => {
    // 1. Multi-Port Process Mill Feedstock Arbitrage
    const stowedOre = buildProcessMillFeedstockAdvisor({
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      stowage: { cargoLines: [{ good: "strategic_ore", qty: 10 }] },
    });
    expect(stowedOre.rows).toHaveLength(7);
    expect(stowedOre.status).toBe("stowed_mill_match");
    // Stickney Yards pays 700cr/t (70k minor) > Luna 650cr/t -> 700k minor total!
    expect(stowedOre.matchedStowedRow?.portId).toBe("stickney");
    expect(stowedOre.matchedStowedRow?.effectiveBidMinor).toBe(70_000);
    expect(stowedOre.matchedStowedRow?.stowedRevenueMinor).toBe(700_000);
    expect(stowedOre.planBestMillCommand).toBe("+ship/plan stickney");
    expect(stowedOre.checkDepthCommand).toBe("+market/depth tacsim:strategic_ore");
    expect(stowedOre.checkMarketCommand).toBe("+market");

    // Empty hold -> ranks by daily spread (Stickney volatiles 40t/d * 100cr = 400k/d > Stickney metals 40t/d * 80cr = 320k/d)
    const emptyHold = buildProcessMillFeedstockAdvisor({ venueId: "ceres", clearedVenues: CLEARED.ceres });
    expect(emptyHold.status).toBe("mill_arbitrage_open");
    expect(emptyHold.topArbitrageRow.id).toBe("stickney_volatiles");
    expect(emptyHold.topArbitrageRow.dailySpreadValueMinor).toBe(400_000);

    // 2. Sensor & EW Refit Pod Comparison
    const ewPlan = buildSensorEwRefitAdvisor({
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      asks: [
        { listingId: 1, goodId: "strategic_ore", unitPriceMinor: 60_000, quantity: 10 },
        { listingId: 2, goodId: "instrument_boards", unitPriceMinor: 90_000, quantity: 10 },
        { listingId: 3, goodId: "industrial_parts", unitPriceMinor: 40_000, quantity: 10 },
      ],
    });
    expect(ewPlan.rows).toHaveLength(4);
    // pod_ecm BOM = 3*60k + 2*90k + 2*40k = 440,000 minor for 10 pods (44k/pod) vs 14,400cr buyback (14.4M minor/10)!
    expect(ewPlan.topCraftPod.worksRecipeId).toBe("pod_ecm");
    expect(ewPlan.topCraftPod.batchBomMinor).toBe(440_000);
    expect(ewPlan.topCraftPod.unitCraftBomMinor).toBe(44_000);
    expect(ewPlan.topCraftPod.batchBuybackMarginMinor).toBe(13_960_000);
    expect(ewPlan.status).toBe("works_pod_margin");
    expect(ewPlan.quoteTopPodCommand).toBe("+works/quote pod_ecm");
    expect(ewPlan.checkBayCommand).toBe("+bay ship");
    expect(ewPlan.checkVendorsCommand).toBe("+market/vendors");

    // Stowed ECM pod flags 14,400cr buyback liquidation value
    const stowedPod = buildSensorEwRefitAdvisor({
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      stowage: { cargoLines: [{ good: "tacsim.part.sensor.ecm_mk1", qty: 2 }] },
    });
    expect(stowedPod.status).toBe("stowed_pods_liquidate");
    expect(stowedPod.totalStowedPods).toBe(2);
    expect(stowedPod.stowedBuybackValueMinor).toBe(2_880_000);
  });

  it("Wave PZ: solves exact bulk density cube-out/weigh-out pairings and compares heavy recovery fleet tiers", () => {
    // 1. Bulk Cargo Density Cube-Out vs Weigh-Out Optimizer (100t / 120,000L Dray = 1,200 L/t neutral)
    const emptyDray = buildCargoDensityCubeOutOptimizer({
      venueId: "stickney", clearedVenues: CLEARED.stickney,
      hullClass: "dray",
      stowage: { cargoKg: 0, cargoMaxKg: 100_000, cargoL: 0, cargoMaxL: 120_000 },
    });
    expect(emptyDray.holdCapTonnes).toBe(100);
    expect(emptyDray.holdNeutralLPerT).toBe(1_200);
    expect(emptyDray.status).toBe("empty_pairing_ready");
    // Ceres -> Stickney: 20t metals (400 L/t) + 80t volatiles (1,400 L/t) = 100t / 120,000L!
    const outPair = emptyDray.pairSplits.find((p) => p.pairId === "ceres_stickney")!;
    expect(outPair.denseTonnes).toBe(20);
    expect(outPair.bulkyTonnes).toBe(80);
    expect(outPair.totalVolumeL).toBe(120_000);
    // Stickney -> Ceres: 55t alloys (300 L/t) + 45t industrial_parts (2,300 L/t) = 100t / 120,000L!
    const retPair = emptyDray.pairSplits.find((p) => p.pairId === "stickney_ceres")!;
    expect(retPair.denseTonnes).toBe(55);
    expect(retPair.bulkyTonnes).toBe(45);
    expect(retPair.soloBulkyMaxTonnes).toBe(52);
    expect(retPair.extraTonnesUtilized).toBe(48);
    // Luna -> Deimos: 60t alloys (300 L/t) + 40t instrument_boards (2,550 L/t) = 100t / 120,000L!
    const lunaPair = emptyDray.pairSplits.find((p) => p.pairId === "luna_deimos")!;
    expect(lunaPair.denseTonnes).toBe(60);
    expect(lunaPair.bulkyTonnes).toBe(40);
    expect(lunaPair.soloBulkyMaxTonnes).toBe(47);

    // Cubing-out hold (50t industrial_parts = 115,000L -> 2,300 L/t) flags hold_cubing_out
    const cubing = buildCargoDensityCubeOutOptimizer({
      stowage: { cargoKg: 50_000, cargoMaxKg: 100_000, cargoL: 115_000, cargoMaxL: 120_000 },
    });
    expect(cubing.status).toBe("hold_cubing_out");
    expect(cubing.liveDensityLPerT).toBe(2_300);

    // 2. Heavy Recovery & Salvage Fleet Comparison
    const recPlan = buildHeavyRecoveryFleetAdvisor({
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      creditsMinor: 6_000_000, // 60,000cr is more than the Crawler's bulk materials (53,600cr), and still short of her bill
      asks: [
        { listingId: 1, goodId: "structural_alloys", unitPriceMinor: 40_000, quantity: 500 },
        { listingId: 2, goodId: "industrial_parts", unitPriceMinor: 40_000, quantity: 200 },
      ],
    });
    expect(recPlan.rows).toHaveLength(5);
    expect(recPlan.wreckerLeaseMinor).toBe(1_120_000);
    expect(recPlan.tychoCrawlerBomMinor).toBe(5_360_000);
    expect(recPlan.tychoLifterBomMinor).toBe(23_520_000); // (441 + 147) * 40k
    expect(recPlan.status).toBe("wrecker_lease_funded");
    expect(recPlan.checkSalvageCommand).toBe("+salvage");
    expect(recPlan.quoteCrawlerCommand).toBe("+yard/quote tycho_crawler");
    expect(recPlan.checkTvCommand).toBe("+tv");
  });

  it("Wave QA: bills workshop labor tariff schedule from bay damage and computes governed core integration & die quotas", () => {
    // 1. Workshop Labor Tariff Schedule Estimator
    const damagedBay = parseBayLines([
      "Line Tank (#44) stands in a workshop.",
      "  hull      damaged    100/200",
      "  turret    destroyed  0/100",
      "      cannon    damaged  20/40 rounds",
      "      sensor    destroyed",
    ]);
    // Missing pts = 100 + 100 = 200 (20k); 1 shell rebuild (80k); 1 comp repair (20k); 1 comp replace (40k); 20 rds rearm (500)
    // Total base = 160,500 minor; at Ceres 1.20x = 192,600 minor -> Stickney saves 32,100 minor!
    const labor = buildWorkshopLaborScheduleAdvisor({ venueId: "ceres", clearedVenues: CLEARED.ceres }, damagedBay);
    expect(labor.localMultiplierPermille).toBe(1_200);
    expect(labor.missingStructuralPoints).toBe(200);
    expect(labor.destroyedSectionsCount).toBe(1);
    expect(labor.damagedComponentsCount).toBe(1);
    expect(labor.destroyedComponentsCount).toBe(1);
    expect(labor.missingAmmoRounds).toBe(20);
    expect(labor.estimatedBaseLaborMinor).toBe(160_500);
    expect(labor.estimatedLocalLaborMinor).toBe(192_600);
    expect(labor.estimatedStickneySavingsMinor).toBe(32_100);
    expect(labor.status).toBe("active_damage_billed");
    expect(labor.inspectBayCommand).toBe("+bay ship");
    expect(labor.quoteBayCommand).toBe("+bay/quote ship");
    expect(labor.planWorkshopCommand).toBe("+ship/plan stickney");

    // 2. Governed Hardware Core Integration & Monthly Die Quota
    const cores = buildGovernedCoreDieChainAdvisor({
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      creditsMinor: 3_000_000, // 30,000cr -> covers Class III turnkey (25k + 2.5k + 100cr = 27,600cr = 2.76M minor)!
      asks: [
        { listingId: 1, goodId: "instrument_boards", unitPriceMinor: 90_000, quantity: 10 },
        { listingId: 2, goodId: "strategic_ore", unitPriceMinor: 60_000, quantity: 10 },
      ],
    });
    expect(cores.rows).toHaveLength(3);
    expect(cores.totalMonthlySystemDies).toBe(84); // 64 + 16 + 4
    expect(cores.highestAffordableClass).toBe("III");
    expect(cores.status).toBe("class_iii_funded");
    const c3 = cores.rows[2]!;
    expect(c3.totalTurnkeyMinor).toBe(2_760_000);
    expect(c3.dieChainBomMinor).toBe(480_000); // 4*90k + 2*60k
    expect(cores.checkCoreCommand).toBe("+core");
    expect(cores.quoteModuleCommand).toBe("+works/quote module_command");
    expect(cores.checkMindsCommand).toBe("+minds");
  });

  it("Wave QB: flags surface raider fixtures & director triggers and plans core drill richness + survey mast battery budgets", () => {
    // 1. Surface Raider Threat & Raid Director Trigger Advisor
    const atAhuna = buildSurfaceRaiderThreatAdvisor({ venueId: "ahuna", clearedVenues: CLEARED.ahuna });
    expect(atAhuna.isAtRaidedSite).toBe(true);
    expect(atAhuna.status).toBe("at_raided_site");
    expect(atAhuna.activeSiteRaider?.organization).toBe("Skulk Syndicate");
    expect(atAhuna.activeSiteRaider?.resolvePermille).toBe(400);
    expect(atAhuna.directorFlightsTrigger).toBe(3);
    expect(atAhuna.directorOreTriggerKg).toBe(1_000);
    expect(atAhuna.directorCooldownIcHours).toBe(12);
    expect(atAhuna.checkGroundChartCommand).toBe("+chart/ground");
    expect(atAhuna.checkTvCommand).toBe("+tv");
    // A mining site clears for Ceres alone.
    expect(atAhuna.planSafeSiteCommand).toBe("");

    const atKerwan = buildSurfaceRaiderThreatAdvisor({ venueId: "kerwan", clearedVenues: CLEARED.kerwan });
    expect(atKerwan.isAtSafeMiningSite).toBe(true);
    expect(atKerwan.status).toBe("safe_mining_site");
    expect(atKerwan.planSafeSiteCommand).toBe("");

    // 2. Core Drill Richness & Survey Mast Energy Planner
    const drill = buildCoreDrillAndMastEnergyPlanner({
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      bids: [
        { listingId: 1, goodId: "metal_ore", unitPriceMinor: 7_000, quantity: 240 },
        { listingId: 2, goodId: "strategic_ore", unitPriceMinor: 60_000, quantity: 12 },
      ],
    });
    expect(drill.usableBatteryCu).toBe(95_000);
    expect(drill.unloadRegainCu).toBe(8_300);
    expect(drill.richnessRows).toHaveLength(3);
    // Rich: 4 cycles * 2,000 = 8,000 cu <= 8,300 unload regain (+300 cu self-sustaining!)
    expect(drill.richnessRows[0]!.cyclesPerFullHopper).toBe(4);
    expect(drill.richnessRows[0]!.cuPerFullHopper).toBe(8_000);
    expect(drill.richnessRows[0]!.netBatteryDeltaAfterUnloadCu).toBe(300);
    expect(drill.richnessRows[0]!.selfSustainingOnUnload).toBe(true);
    expect(drill.richnessRows[0]!.metalOreHourlyValueMinor).toBe(42_000); // 12*7k / 2.0h
    // Lean: 12 cycles * 2,000 = 24,000 cu (-15,700 cu deficit)
    expect(drill.richnessRows[2]!.cyclesPerFullHopper).toBe(12);
    expect(drill.richnessRows[2]!.selfSustainingOnUnload).toBe(false);
    expect(drill.bestOreSlug).toBe("strategic_ore");
    expect(drill.bestOreRichHopperMinor).toBe(720_000);
    expect(drill.checkTvCommand).toBe("+tv");
    expect(drill.checkSurveyCommand).toBe("+survey");
    expect(drill.checkGroundChartCommand).toBe("+chart/ground");
  });

  it("Wave QC: evaluates space interdiction threats & Kirkwood route exposure and schedules light vs heavy shipyard hull commissions", () => {
    // 1. Space Interdiction Threat & Kirkwood Route Advisor
    const highRisk = buildSpaceInterdictionThreatAdvisor({
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      stowage: {
        cargoLines: [
          { good: "instrument_boards", qty: 12 }, // 12 * 90,000 = 1,080,000 minor (10,800cr)
        ],
      },
    });
    expect(highRisk.status).toBe("kirkwood_exposure");
    expect(highRisk.stowedCargoValueMinor).toBe(1_080_000);
    expect(highRisk.estimatedKirkwoodDutyMinor).toBe(21_600); // 2% of 1,080,000
    expect(highRisk.directTimeSavedHoursTenths).toBe(145); // 14.5h saved
    expect(highRisk.encounterCast).toHaveLength(3);
    expect(highRisk.encounterCast[0]!.commander).toBe("Kaelen Vane");
    expect(highRisk.encounterCast[0]!.spinalMuzzleKps).toBe(12);
    expect(highRisk.encounterCast[1]!.laserMaxDamage).toBe(45);
    expect(highRisk.encounterCast[2]!.spawnRangeKm).toBe(18);
    expect(highRisk.checkChartCommand).toBe("+chart");
    expect(highRisk.checkShipCommand).toBe("+ship");
    expect(highRisk.planDirectCommand).toBe("+ship/plan stickney");

    const fromStickney = buildSpaceInterdictionThreatAdvisor({ venueId: "stickney", clearedVenues: CLEARED.stickney });
    expect(fromStickney.status).toBe("direct_recommended");
    expect(fromStickney.estimatedKirkwoodDutyMinor).toBe(5_000); // 50cr floor
    expect(fromStickney.planDirectCommand).toBe("+ship/plan ceres");

    // 2. Shipyard Light vs Heavy Hull Commission Scheduler
    const ceresYard = buildShipyardHullCommissionScheduler({
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      creditsMinor: 300_000, // 3,000cr -> covers tv_escort (1,600cr) and tv_prospector (2,800cr)
      stowage: {
        cargoLines: [
          { good: "structural_alloys", qty: 5 },
          { good: "industrial_parts", qty: 2 },
        ],
      },
    });
    expect(ceresYard.localYardCapability).toBe("light");
    expect(ceresYard.status).toBe("light_yard_only");
    expect(ceresYard.lightHullCount).toBe(6);
    expect(ceresYard.heavyHullCount).toBe(8);
    expect(ceresYard.eligibleHereCount).toBe(6);
    expect(ceresYard.recommendedHullId).toBe("tv_prospector");
    expect(ceresYard.quoteBestHullCommand).toBe("+yard/quote tv_prospector");
    expect(ceresYard.planHeavyYardCommand).toBe("+ship/plan stickney");
    const prospectorRow = ceresYard.rows.find((r) => r.hullId === "tv_prospector")!;
    expect(prospectorRow.holdCanSupply).toBe(true);
    expect(prospectorRow.leadTimeDaysTenths).toBe(20); // 48 WU = 2.0d
    const drayRow = ceresYard.rows.find((r) => r.hullId === "dray")!;
    expect(drayRow.bomCostMinor).toBe(8_720_000); // (163+55)*40,000 = 87,200cr
    expect(drayRow.leadTimeDaysTenths).toBe(120); // 288 WU = 12.0d

    const stickneyYard = buildShipyardHullCommissionScheduler({
      venueId: "stickney", clearedVenues: CLEARED.stickney,
      creditsMinor: 30_000_000, // 300,000cr is more than tycho_lifter's bulk materials (235,200cr), and no verdict
    });
    expect(stickneyYard.localYardCapability).toBe("heavy");
    expect(stickneyYard.status).toBe("heavy_yard_ready");
    expect(stickneyYard.eligibleHereCount).toBe(14);
    expect(stickneyYard.recommendedHullId).toBe("tv_escort");
    const lifterRow = stickneyYard.rows.find((r) => r.hullId === "tycho_lifter")!;
    expect(lifterRow.bomCostMinor).toBe(23_520_000); // (441+147)*40,000 = 235,200cr
    expect(lifterRow.leadTimeDaysTenths).toBe(300); // 720 WU = 30.0d
    expect(stickneyYard.checkAlloysDepthCommand).toBe("+market/depth tacsim:structural_alloys");
  });

  it("Wave QD: ranks ground weapon mount Works margins & beam armor rule and plans house mind proving packages", () => {
    // 1. Ground Weapon Mount Craft-vs-Buyback & Beam Refit Advisor
    const mounts = buildGroundWeaponMountCraftAdvisor({
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      creditsMinor: 500_000, // 5,000cr
    });
    expect(mounts.rows).toHaveLength(5);
    expect(mounts.topPerWuRecipeId).toBe("mount_mg");
    expect(mounts.topBatchRecipeId).toBe("mount_laser");
    expect(mounts.beamArmorMultiplierPct).toBe(20);
    expect(mounts.beamInternalMultiplierPct).toBe(100);
    expect(mounts.laserHeatPerShot).toBe(20);
    expect(mounts.laserHeatCeiling).toBe(60);

    const mg = mounts.rows.find((r) => r.recipeId === "mount_mg")!;
    expect(mg.bomCostMinor).toBe(40_000); // 1 industrial_part = 400cr
    expect(mg.sellableQty).toBe(4); // the port buys 4 of the 10
    expect(mg.batchBuybackMinor).toBe(600_000); // 4 * 1,500cr = 6,000cr
    expect(mg.batchOverInputsMinor).toBe(560_000); // 5,600cr before the works fee
    expect(mg.overInputsPerWuMinor).toBe(23_333); // ~233.33cr/WU

    const laser = mounts.rows.find((r) => r.recipeId === "mount_laser")!;
    expect(laser.bomCostMinor).toBe(250_000); // 2*400 + 2*400 + 900 = 2,500cr
    expect(laser.batchBuybackMinor).toBe(2_160_000); // 21,600cr
    expect(laser.batchOverInputsMinor).toBe(1_910_000); // 19,100cr before the works fee
    expect(mounts.quoteTopMarginCommand).toBe("+works/quote mount_mg");
    expect(mounts.quoteLaserMountCommand).toBe("+works/quote mount_laser");
    expect(mounts.checkBayCommand).toBe("+bay ship");

    // 2. House Mind Packages & Proving Ground Certification Planner
    const proving = buildHouseMindProvingPlanner({ venueId: "ceres", clearedVenues: CLEARED.ceres });
    expect(proving.housePackages).toHaveLength(3);
    expect(proving.housePackages[0]!.name).toBe("Coprates Drill");
    expect(proving.housePackages[1]!.form).toBe("sealed");
    expect(proving.housePackages[2]!.profiles).toEqual(["Escort", "Transit"]);
    expect(proving.classIIIChassis).toBe("heavy_mk1");
    expect(proving.provingScenarios).toEqual(["duel", "muster", "hold"]);
    expect(proving.conductTotalCases).toBe(8);
    expect(proving.conductSeedCount).toBe(5);
    expect(proving.checkMindsCommand).toBe("+minds");
    expect(proving.checkCoreCommand).toBe("+core");
    expect(proving.checkShipCommand).toBe("+ship");
  });

  it("Wave QE: maps all 9 interplanetary corridors vs stores endurance and plans the 2-stage Luna relay manufacturing chain", () => {
    // 1. Interplanetary Corridor Matrix & Provisions Endurance
    const corridors = buildInterplanetaryCorridorMatrixPlanner({
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      stowage: { provisionsCrewDays: 30 },
    });
    expect(corridors.rows).toHaveLength(9);
    expect(corridors.status).toBe("stores_core_ready");
    expect(corridors.soloClearedCount).toBe(6); // clears everything except Vesta (37d) & 2 Titan legs (75d, 79d)
    expect(corridors.vestaTransitDaysTenths).toBe(362); // 36.2d
    expect(corridors.titanReturnSavingsDaysTenths).toBe(38); // 3.8d saved via Voltaire
    const titanOut = corridors.rows.find((r) => r.routeId === "aitken_ligeia")!;
    expect(titanOut.soloProvisionsNeededDays).toBe(79);
    expect(titanOut.twoCrewExceedsDrayLocker).toBe(true); // 158 > 120d
    expect(corridors.checkChartCommand).toBe("+chart");
    expect(corridors.planCoreLegCommand).toBe("+ship/plan stickney");
    expect(corridors.checkShipCommand).toBe("+ship");

    // 2. Two-Stage Entanglement Relay Chain & Exchange Coverage
    const relay = buildTwoStageRelayChainPlanner({ venueId: "luna", clearedVenues: CLEARED.luna });
    expect(relay.atLunaFoundry).toBe(true);
    expect(relay.status).toBe("luna_foundry_ready");
    expect(relay.stage1BlankBomMinor).toBe(170_000); // 2*40k + 90k = 1,700cr
    expect(relay.stage2AdditionalBomMinor).toBe(180_000); // 2*90k = 1,800cr
    expect(relay.totalChainBomMinor).toBe(350_000); // 3,500cr total
    expect(relay.totalChainWorkUnits).toBe(168); // 7.0d
    expect(relay.nodes).toHaveLength(5);
    expect(relay.titanHasPublicRelay).toBe(false);
    expect(relay.checkRelayPairCommand).toBe("+relaypair");
    expect(relay.checkRelayStockCommand).toBe("+relaypair");
    expect(relay.checkRelayFleetCommand).toBe("+relayfleet");
  });

  it("Wave QF: compares power plant Works batch margins and models armor/walker cab lockers + Class I/II/III core specs", () => {
    // 1. Power Plant Works Production & Refit Economics
    const plants = buildPowerPlantWorksAdvisor({
      venueId: "ceres", clearedVenues: CLEARED.ceres,
      creditsMinor: 200_000, // 2,000cr
    });
    expect(plants.rows).toHaveLength(4);
    expect(plants.nonBuildablePlantCount).toBe(2);
    expect(plants.topPerWuRecipeId).toBe("plant_light");

    const light = plants.rows.find((r) => r.recipeId === "plant_light")!;
    expect(light.bomCostMinor).toBe(44_500); // 400 + 45 = 445cr
    expect(light.sellableQty).toBe(4); // the port buys 4 of the 5
    expect(light.batchBuybackMinor).toBe(1_200_000); // 4 * 3,000cr = 12,000cr
    expect(light.batchOverInputsMinor).toBe(1_155_500); // 11,555cr before the works fee
    expect(light.overInputsPerWuMinor).toBe(19_258); // ~192.58cr/WU

    const hauler = plants.rows.find((r) => r.recipeId === "plant_hauler")!;
    expect(hauler.bomCostMinor).toBe(1_329_000); // 25*40k + 8*40k + 2*4.5k = 13,290cr
    expect(hauler.batchOverInputsMinor).toBe(471_000); // 18,000 - 13,290 = 4,710cr before the works fee
    expect(hauler.overInputsPerWuMinor).toBe(981); // ~9.81cr/WU
    expect(plants.quoteTopPlantCommand).toBe("+works/quote plant_light");
    expect(plants.quoteVehiclePlantCommand).toBe("+works/quote plant_vehicle");
    expect(plants.checkBayCommand).toBe("+bay ship");

    // 2. Armor/Walker Cab Logistics & Compute Core Spec Matrix
    const matrix = buildCabAndCoreSpecMatrixAdvisor({ venueId: "stickney", clearedVenues: CLEARED.stickney });
    expect(matrix.armorCabHullCount).toBe(7);
    expect(matrix.walkerCabHullCount).toBe(2);
    expect(matrix.cabLockerMassKg).toBe(120);
    expect(matrix.cabLockerVolumeL).toBe(300);
    expect(matrix.cabProvisionsEnduranceDays).toBe(30);
    expect(matrix.cabPayloadCeilingKg).toBe(220);
    expect(matrix.coreTiers).toHaveLength(3);
    expect(matrix.coreTiers[0]!.opsPerThink).toBe(1_500);
    expect(matrix.coreTiers[1]!.opsPerThink).toBe(3_000);
    expect(matrix.coreTiers[2]!.thinkIntervalMs).toBe(250);
    expect(matrix.coreTiers[2]!.memoryKeys).toBe(128);
    expect(matrix.hardwareRaisesLicenseClass).toBe(false);
    expect(matrix.coresIssueOrders).toBe(false);
    expect(matrix.checkCoreCommand).toBe("+core");
    expect(matrix.checkMindsCommand).toBe("+minds");
    expect(matrix.checkBayCommand).toBe("+bay ship");
  });

  it("Wave QG: estimates space ordnance Works reload savings and tracks corridor passenger fare margins & follow-ups", () => {
    // 1. Space Ordnance Works Production & Reload Cost Estimator
    const ord = buildSpaceOrdnanceWorksEstimator({ venueId: "ceres", clearedVenues: CLEARED.ceres });
    expect(ord.rows).toHaveLength(3);
    expect(ord.sharedBatchBomMinor).toBe(60_500); // 400 + 45 + 160 = 605cr
    expect(ord.drayFullPdVendorMinor).toBe(200_000); // 8 * 250cr = 2,000cr
    expect(ord.drayFullPdCraftedMinor).toBe(20_167); // ~201.67cr
    expect(ord.corvetteFullReloadVendorMinor).toBe(4_940_000); // 3k + 14.4k + 32k = 49,400cr
    const torp = ord.rows.find((r) => r.recipeId === "torpedo")!;
    expect(torp.batchRefValueMinor).toBe(800_000); // 2 * 4,000cr = 8,000cr
    expect(ord.quotePdBoxCommand).toBe("+works/quote pd_box");
    expect(ord.quoteTorpedoCommand).toBe("+works/quote torpedo");
    expect(ord.checkBayCommand).toBe("+bay ship");

    // 2. Corridor Passenger Fare Negotiation & Follow-Up Directory
    const atCeres = buildCorridorPassengerDirectoryAdvisor({ venueId: "ceres", clearedVenues: CLEARED.ceres });
    expect(atCeres.status).toBe("local_traveler_available");
    expect(atCeres.localTraveler?.name).toBe("Nadia Okafor-Sato");
    expect(atCeres.localTraveler?.openingNetMarginMinor).toBe(19_000); // 300 - 110 = 190cr
    expect(atCeres.localTraveler?.maxNetMarginMinor).toBe(39_000); // 500 - 110 = 390cr
    expect(atCeres.roundTripMaxNetMinor).toBe(78_000); // 780cr round-trip max net
    expect(atCeres.checkPassageCommand).toBe("+passage");
    expect(atCeres.checkQuestCommand).toBe("+quest");
    expect(atCeres.planPassageLegCommand).toBe("+ship/plan stickney");

    const atStickney = buildCorridorPassengerDirectoryAdvisor({ venueId: "stickney", clearedVenues: CLEARED.stickney });
    expect(atStickney.localTraveler?.name).toBe("Leila Mensah-Kovács");
    expect(atStickney.planPassageLegCommand).toBe("+ship/plan ceres");
  });

  it("Wave QH: validates Dray-P 20t/70m3 vehicle bay pairings and models combat hull armor & section consequence triage", () => {
    // 1. Dray-P Vehicle Bay Fit & Surface Sortie Pairing Planner
    const drayP = buildDrayPBayPairingPlanner({ hullClass: "Dray-P", hullUnit: "tacsim.unit.dray_p" });
    expect(drayP.isDrayP).toBe(true);
    expect(drayP.status).toBe("bay_equipped");
    expect(drayP.drayPHoldTonnes).toBe(86);
    expect(drayP.bayMassLimitTonnes).toBe(20);
    expect(drayP.bayVolumeLimitM3).toBe(70);
    expect(drayP.drayPRailHeadroomKg).toBe(2_320);
    expect(drayP.pairings).toHaveLength(7);
    expect(drayP.validPairingCount).toBe(6);

    const escortWrecker = drayP.pairings.find((p) => p.id === "escort_wrecker")!;
    expect(escortWrecker.fitsBay).toBe(true);
    expect(escortWrecker.massMarginTonnes).toBe(0); // exact 20t ceiling
    expect(escortWrecker.volumeMarginM3).toBe(2); // 68/70 m3
    expect(escortWrecker.maxTowTonnes).toBe(36);

    const twoWreckers = drayP.pairings.find((p) => p.id === "2x_wrecker")!;
    expect(twoWreckers.fitsBay).toBe(false);
    expect(twoWreckers.massMarginTonnes).toBe(-4);
    expect(twoWreckers.volumeMarginM3).toBe(-2);
    expect(drayP.checkTvCommand).toBe("+tv");
    expect(drayP.checkShipCommand).toBe("+ship");
    expect(drayP.checkCoopCommand).toBe("+coop");

    // 2. Combat Hull Armor & Section Consequence Triage
    const anatomy = buildHullArmorConsequenceMatrix({});
    expect(anatomy.rows).toHaveLength(7);
    expect(anatomy.turretCoreDestructionHulls).toBe(2); // scout_mk1, line_tank
    expect(anatomy.headLethalHulls).toBe(2); // biped_mk1, biped_mk2
    const heavy = anatomy.rows.find((r) => r.hullId === "heavy_mk1")!;
    expect(heavy.frontArmor).toBe(700);
    expect(heavy.turretDestroysCore).toBe(false);
    const biped2 = anatomy.rows.find((r) => r.hullId === "biped_mk2")!;
    expect(biped2.headDestroysUnit).toBe(true);
    expect(biped2.turretOrHeadFrontArmor).toBe(170);
    expect(anatomy.checkBayCommand).toBe("+bay ship");
    expect(anatomy.quoteBayCommand).toBe("+bay/quote ship");
    expect(anatomy.checkCoreCommand).toBe("+core");
  });

  it("Wave QI: models visual vs thermal concealment, ECM/ECCM bubble math, and direct-fire ballistics hit curves", () => {
    // 1. Sensor Concealment & ECM/ECCM Detection Range Calculator
    const ew = buildSensorEcmConcealmentCalculator({});
    expect(ew.visualMaxRangeMeters).toBe(600);
    expect(ew.thermalMaxRangeMeters).toBe(450);
    expect(ew.ecmRadiusMeters).toBe(60);
    expect(ew.ecmAttenuationCost).toBe(25);
    expect(ew.ecmSignaturePermille).toBe(150);
    expect(ew.eccmSignatureRecoveryPermille).toBe(75);
    expect(ew.terrainRows).toHaveLength(6);

    const lightWoods = ew.terrainRows.find((r) => r.terrainClass === "woods_light")!;
    expect(lightWoods.visualStoppedMeters).toBe(390);
    expect(lightWoods.thermalStoppedMeters).toBe(414);
    expect(lightWoods.thermalAdvantageMeters).toBe(24);

    const heavyWoods = ew.terrainRows.find((r) => r.terrainClass === "woods_heavy")!;
    expect(heavyWoods.visualStoppedMeters).toBe(300);
    expect(heavyWoods.thermalStoppedMeters).toBe(396);
    expect(heavyWoods.thermalAdvantageMeters).toBe(96);
    expect(ew.heavyWoodsThermalAdvantageMeters).toBe(96);

    const ecm1 = ew.ecmScenarios.find((s) => s.id === "ecm_1")!;
    expect(ecm1.visualGroundStoppedMeters).toBe(81);
    expect(ecm1.visualAttenuationBudget).toBe(15);
    expect(ecm1.seesThroughLightWoods).toBe(false);

    const ecm1Eccm = ew.ecmScenarios.find((s) => s.id === "ecm_1_eccm")!;
    expect(ecm1Eccm.effectiveSignaturePermille).toBe(225);
    expect(ecm1Eccm.visualGroundStoppedMeters).toBe(121);
    expect(ecm1Eccm.visualAttenuationBudget).toBe(40);
    expect(ecm1Eccm.seesThroughLightWoods).toBe(true);

    const ecm2 = ew.ecmScenarios.find((s) => s.id === "ecm_2")!;
    expect(ecm2.effectiveSignaturePermille).toBe(22);
    expect(ecm2.visualGroundStoppedMeters).toBe(11);

    const ecm2Eccm = ew.ecmScenarios.find((s) => s.id === "ecm_2_eccm")!;
    expect(ecm2Eccm.effectiveSignaturePermille).toBe(97);
    expect(ecm2Eccm.visualGroundStoppedMeters).toBe(52);
    expect(ew.quoteThermalSightCommand).toBe("+works/quote sight_thermal");
    expect(ew.quoteEccmPodCommand).toBe("+works/quote pod_eccm");
    expect(ew.checkBayCommand).toBe("+bay ship");

    // 2. Direct-Fire Ballistics Hit-Probability & Range-Band Calculator
    expect(evaluateResolutionHitPermille(350, 1000, 3)).toBe(391);
    expect(evaluateResolutionHitPermille(350, 2000, 6)).toBe(66);
    const bal = buildDirectFireBallisticsCalculator({});
    expect(bal.rows).toHaveLength(5);
    expect(bal.pMinPermille).toBe(10);
    expect(bal.pMaxPermille).toBe(950);
    expect(bal.targetLateralWeight).toBe(800);

    const cannon = bal.rows.find((r) => r.weaponId === "cannon_105")!;
    expect(cannon.hitPermilleAt500m).toBe(636);
    expect(cannon.hitPermilleAt1000m).toBe(391);
    expect(cannon.hitPermilleAt2000m).toBe(66);

    const laser = bal.rows.find((r) => r.weaponId === "laser_mk1")!;
    expect(laser.hitPermilleAt1000m).toBe(537);
    expect(laser.flightTimeSecAt1000mTenths).toBe(0);
    expect(laser.heatPerShot).toBe(20);

    const missile = bal.rows.find((r) => r.weaponId === "missile_lr")!;
    expect(missile.hitPermilleAt500m).toBe(183);
    expect(missile.hitPermilleAt1000m).toBe(537);
    expect(missile.hitPermilleAt2000m).toBe(300);
    expect(missile.flightTimeSecAt1000mTenths).toBe(40); // 4.0s at 250 m/s

    const mg = bal.rows.find((r) => r.weaponId === "mg_coax")!;
    expect(mg.hitPermilleAt500m).toBe(300);
    expect(mg.hitPermilleAt2000m).toBe(0); // out of 1.2 km range
    expect(bal.checkBayCommand).toBe("+bay ship");
    expect(bal.quoteCannonMountCommand).toBe("+works/quote mount_105");
    expect(bal.quoteMissileRackCommand).toBe("+works/quote rack_lr");
  });

  it("Wave QJ: computes outer-system density-mix arbitrage loops, Concord Relief, and five-port bunkering/provisions price atlas", () => {
    // 1. Outer-System Grand Arbitrage & Concord Relief Planner
    const atLuna = buildOuterSystemArbitragePlanner({ venueId: "luna", clearedVenues: CLEARED.luna });
    expect(atLuna.atLunaReliefOffice).toBe(true);
    expect(atLuna.status).toBe("luna_relief_and_outbound");
    expect(atLuna.concordReliefHullName).toBe("Long Vigil");
    expect(atLuna.concordReliefUnit).toBe("halcyon");
    expect(atLuna.concordReliefStakeMinor).toBe(100);
    expect(atLuna.concordReliefSharePermille).toBe(0);
    expect(atLuna.legs).toHaveLength(5);

    const lunaDeimos = atLuna.legs.find((l) => l.id === "luna_deimos_mixed")!;
    expect(lunaDeimos.grossMarginMinor).toBe(1_160_000); // 11,600cr (40t boards + 60t alloys)
    expect(lunaDeimos.mixBonusMinor).toBe(220_000); // +2,200cr over pure boards
    expect(lunaDeimos.marginPerIcDayMinor).toBe(138_095); // ~1,381 cr/IC-day

    const lunaTitan = atLuna.legs.find((l) => l.id === "luna_titan_mixed")!;
    expect(lunaTitan.grossMarginMinor).toBe(4_560_000); // 45,600cr
    expect(lunaTitan.mixBonusMinor).toBe(960_000); // +9,600cr over pure alloys

    const titanDeimos = atLuna.legs.find((l) => l.id === "titan_deimos_mixed")!;
    expect(titanDeimos.grossMarginMinor).toBe(1_450_000); // 14,500cr (75t volatiles + 25t carbon)
    expect(atLuna.checkMarketCommand).toBe("+market");
    expect(atLuna.planTopRunCommand).toBe("+ship/plan deimos");
    expect(atLuna.checkDepthBoardsCommand).toBe("+market/depth tacsim:instrument_boards");

    // 2. Five-Port Bunkering, Provisions & Emergency Scarcity Atlas
    const atTitan = buildFivePortPriceAtlas({ venueId: "titan", clearedVenues: CLEARED.titan });
    expect(atTitan.status).toBe("titan_provisions_premium");
    expect(atTitan.ports).toHaveLength(6);
    expect(atTitan.cheapestPropellantPortId).toBe("titan");
    expect(atTitan.cheapestPropellantAskMinor).toBe(3_000); // 30cr
    expect(atTitan.costliestProvisionsPortId).toBe("titan");
    expect(atTitan.costliestProvisionsAskMinor).toBe(2_000); // 20cr (2x)
    expect(atTitan.locker120dFillSavingsVsTitanMinor).toBe(120_000); // 1,200cr
    expect(atTitan.tank40tBunkerSavingsAtTitanMinor).toBe(120_000); // 1,200cr
    expect(atTitan.uniformImpoundReleaseFeeMinor).toBe(150_000); // 1,500cr

    const isidis = atTitan.ports.find((p) => p.portId === "isidis")!;
    expect(isidis.propellantAskMinor).toBeNull();
    expect(isidis.provisionsAskMinor).toBeNull();
    expect(atTitan.checkMarketVendorsCommand).toBe("+market/vendors");
    expect(atTitan.checkPropellantDepthCommand).toBe("+market/depth tacsim:propellant");
    expect(atTitan.checkProvisionsDepthCommand).toBe("+market/depth tacsim:provisions");
  });

  it("Wave QK: models Works refining/ground-ammo batch economics and Co-op roster vs Vesta NPC trade competition", () => {
    // 1. Works Refining & Ground Munitions Batch Economics
    const works = buildWorksRefiningAndAmmoMatrix({});
    expect(works.rows).toHaveLength(9);
    expect(works.refiningCount).toBe(5);
    expect(works.groundAmmoCount).toBe(4);
    expect(works.sharedAmmoBomMinor).toBe(60_000); // 600cr
    expect(works.sharedAmmoVendorValueMinor).toBe(600_000); // 6,000cr
    expect(works.sharedAmmoWorkUnits).toBe(122);

    const fittings = works.rows.find((r) => r.recipeId === "fittings")!;
    expect(fittings.volumeDeltaLiters).toBe(8_800); // expands volume!
    const he105 = works.rows.find((r) => r.recipeId === "he_105")!;
    expect(he105.outputQty).toBe(40);
    expect(works.quoteMetalsCommand).toBe("+works/quote metals");
    expect(works.quoteAlloysCommand).toBe("+works/quote structural_alloys");
    expect(works.quoteHe105Command).toBe("+works/quote he_105");

    // 2. Co-op First Captain Fleet Roster & Vesta Carriers Competition
    const comp = buildCoopFleetAndVestaCompetitionAdvisor({});
    expect(comp.coopPoolCount).toBe(8);
    expect(comp.coopHullNames).toContain("Slack Water");
    expect(comp.coopHullNames).toContain("Tally Ho");
    expect(comp.coopStakeMinor).toBe(2_500_000);
    expect(comp.coopBuyoutMinor).toBe(9_000_000);
    expect(comp.coopNetBuyoutDeltaMinor).toBe(6_500_000);
    expect(comp.coopLayBreakEvenProfitMinor).toBe(36_000_000);
    expect(comp.coopIceOreRefMinor).toBe(1_750);
    expect(comp.coopMetalOreRefMinor).toBe(3_500);
    expect(comp.vestaHullCount).toBe(3);
    expect(comp.vestaLotTonnes).toBe(40);
    expect(comp.vestaMinMarginPermille).toBe(100);
    expect(comp.vestaCompetedGoods).toHaveLength(4);
    expect(comp.npcFreeGoods).toContain("metals");
    expect(comp.npcFreeGoods).toContain("industrial_parts");
    expect(comp.checkCoopCommand).toBe("+coop");
    expect(comp.checkMarketCommand).toBe("+market");
    expect(comp.checkChartCommand).toBe("+chart");
  });

  it("Wave QL: maps 7 mining sites, Occator 5k bond prospectivity, regional duties, and 3 Slack Line crew offers", () => {
    // 1. Surface Mining Site Tenure, Block Prospectivity & Regional Customs Duty Atlas
    const atlas = buildMiningSiteTenureAtlas({});
    expect(atlas.siteCount).toBe(7);
    expect(atlas.ceresLicenseFeeMinor).toBe(250_000);
    expect(atlas.claimStakeMinor).toBe(200_000);
    expect(atlas.occatorOuterBondMinor).toBe(500_000);
    expect(atlas.occatorBonusBlocks).toBe(12);
    expect(atlas.occatorHeldBlocks).toBe(4);
    expect(atlas.isidisImportDutyPermille).toBe(50);
    expect(atlas.ceresRestrictedGood).toBe("strategic_ore");

    const commons = atlas.sites.find((s) => s.siteId === "commons")!;
    expect(commons.preWorkedPermille).toBe(400);
    const occator = atlas.sites.find((s) => s.siteId === "occator")!;
    expect(occator.paperIssuer).toBe("pallas_syndicate");
    expect(occator.bonusProspectivityBlockCount).toBe(12);
    const vesta = atlas.sites.find((s) => s.siteId === "rheasilvia")!;
    expect(vesta.transitFromCeresLabel).toBe("36.2d");
    expect(atlas.checkGroundChartCommand).toBe("+chart/ground");
    expect(atlas.planCommonsCommand).toBe("+ship/plan commons");
    expect(atlas.planOccatorCommand).toBe("+ship/plan occator");

    // 2. Slack Line Persistent Crew Directory
    const atCeres = buildSlackLineCrewDirectory({ venueId: "ceres", clearedVenues: CLEARED.ceres });
    expect(atCeres.atCeresSlackLinePort).toBe(true);
    expect(atCeres.status).toBe("at_slack_line_port");
    expect(atCeres.crewCount).toBe(3);
    expect(atCeres.miningCapableCount).toBe(2);
    expect(atCeres.commanderCapableCount).toBe(1);
    expect(atCeres.combatEscortCount).toBe(1);

    const sana = atCeres.crew.find((c) => c.name === "Sana Okonkwo")!;
    expect(sana.missionScope).toBe("detachment_commander");
    const rook = atCeres.crew.find((c) => c.name === "Rook Adeyemi")!;
    expect(rook.canMine).toBe(false);
    expect(rook.canEscortCombat).toBe(true);
    expect(atCeres.checkSortieCrewCommand).toBe("+sortie/crew");
    expect(atCeres.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(atCeres.checkTvCommand).toBe("+tv");
  });

  it("Wave QM: compares spacecraft landing-gravity ceilings across 8 bodies and computes ground ammo shots-to-kill", () => {
    // 1. Spacecraft Hull & Landing-Gravity Capability Matrix
    const ships = buildSpacecraftHullComparisonMatrix({ hullClass: "Dray-P", hullUnit: "tacsim.unit.dray_p" });
    expect(ships.activeHullClass).toBe("dray_p");
    expect(ships.hulls).toHaveLength(4);
    expect(ships.bodies).toHaveLength(8);
    expect(ships.corvetteMarsHeadroomMg).toBe(121);
    expect(ships.halcyonRelayRangeKm).toBe(300_000);

    const drayP = ships.hulls.find((h) => h.hullId === "dray_p")!;
    expect(drayP.acceptsOreHold).toBe(true);
    expect(drayP.landingAccelMg).toBe(50);
    expect(drayP.landableBodyCount).toBe(5);
    expect(drayP.canLandMarsIsidis).toBe(false);

    const corvette = ships.hulls.find((h) => h.hullId === "corvette")!;
    expect(corvette.flipAccelMg).toBe(3000);
    expect(corvette.landingAccelMg).toBe(500);
    expect(corvette.landableBodyCount).toBe(8);
    expect(corvette.canLandMarsIsidis).toBe(true);

    const halcyon = ships.hulls.find((h) => h.hullId === "halcyon")!;
    expect(halcyon.tankMassTonnes).toBe(1800);
    expect(halcyon.provisionsDays).toBe(1200);
    expect(halcyon.bayMassTonnes).toBe(40);
    expect(halcyon.hasMobileRelaySocket).toBe(true);
    expect(ships.checkShipCommand).toBe("+ship");
    expect(ships.checkChartCommand).toBe("+chart");

    // 2. Ground Ammunition Shots-to-Kill Matrix
    const ammo = buildGroundAmmoKillMatrix({});
    expect(ammo.rows).toHaveLength(5);
    expect(ammo.laserArmorEfficiencyPct).toBe(20);

    const he105 = ammo.rows.find((r) => r.ammoId === "he_105")!;
    expect(he105.rawDamage).toBe(120);
    expect(he105.hitsToBreachLineTankFront400).toBe(4);
    expect(he105.hitsToKillLineTankFront600).toBe(5);
    expect(he105.hitsToKillDrone60_60).toBe(1);

    const missile = ammo.rows.find((r) => r.ammoId === "missile_round")!;
    expect(missile.rawDamage).toBe(350);
    expect(missile.hitsToKillLineTankFront600).toBe(2);
    expect(missile.hitsToBreachHeavyFront700).toBe(2);

    const laser = ammo.rows.find((r) => r.ammoId === "laser_charge")!;
    expect(laser.armorDamagePerHit).toBe(24);
    expect(laser.internalDamagePerHit).toBe(120);
    expect(laser.hitsToBreachLineTankFront400).toBe(17);
    expect(laser.hitsToKillDrone60_60).toBe(3);
    expect(ammo.checkBayCommand).toBe("+bay ship");
    expect(ammo.quoteHe105Command).toBe("+works/quote he_105");
    expect(ammo.quoteMissileCommand).toBe("+works/quote missile");
  });

  it("Wave QN: blueprints all 5 Line Tank refit variants and maps all 16 corridor progression quests", () => {
    // 1. Line Tank Refit Variant Blueprint Advisor
    const refits = buildLineTankVariantRefitAdvisor({});
    expect(refits.variantCount).toBe(5);
    expect(refits.baseHullArmorFront).toBe(400);
    expect(refits.baseCoreClass).toBe("II");
    expect(refits.variants.every((v) => v.keepsCannon105)).toBe(true);

    const ecm = refits.variants.find((v) => v.unitId === "line_tank_ecm")!;
    expect(ecm.worksRecipeId).toBe("pod_ecm");
    expect(ecm.vendorBuybackUnitMinor).toBe(1_440_000);

    const laser = refits.variants.find((v) => v.unitId === "line_tank_laser")!;
    expect(laser.worksRecipeId).toBe("mount_laser");
    expect(laser.worksWorkUnits).toBe(160);

    const thermal = refits.variants.find((v) => v.unitId === "line_tank_thermal")!;
    expect(thermal.replacesVisualSight).toBe(true);
    expect(refits.checkBayCommand).toBe("+bay ship");
    expect(refits.quoteEcmPodCommand).toBe("+works/quote pod_ecm");
    expect(refits.quoteLaserMountCommand).toBe("+works/quote mount_laser");

    // 2. Corridor Quest & Progression Roadmap Advisor
    const road = buildCorridorQuestRoadmapAdvisor({});
    expect(road.totalShippedQuests).toBe(16);
    expect(road.guidedStepCount).toBe(7);
    expect(road.guidedTotalTrustGain).toBe(70);
    expect(road.guidedTotalDispositionGain).toBe(35);
    expect(road.leilaBranchChoiceCount).toBe(2);
    expect(road.leilaChoiceGroupId).toBe("tacsim.leila_next_work");
    expect(road.tracks).toHaveLength(4);
    expect(road.tracks.find((t) => t.trackId === "leila_branch")!.mutuallyExclusive).toBe(true);
    expect(road.checkQuestCommand).toBe("+quest");
    expect(road.checkCoopCommand).toBe("+coop");
    expect(road.checkPassageCommand).toBe("+passage");
  });

  it("Wave QO: evaluates space PD torpedo screen leakage and computes rig battery/drill/mast sortie range budgets", () => {
    // 1. Space Combat Mount & Point-Defense Screen Planner
    const drayScreen = buildSpaceCombatMountAndScreenPlanner({ hullClass: "Dray", hullUnit: "tacsim.unit.dray" });
    expect(drayScreen.status).toBe("hauler_screen_leaks");
    expect(drayScreen.fits).toHaveLength(6);
    expect(drayScreen.torpedoSalvoSize).toBe(2);
    expect(drayScreen.torpedoWarheadDamage).toBe(180);
    expect(drayScreen.laserDefenseRangeKm).toBe(45);
    expect(drayScreen.rotaryEnvelopeMeters).toBe(4000);
    expect(drayScreen.spinalStandardMuzzleKms).toBe(20);
    expect(drayScreen.spinalRaiderMuzzleKms).toBe(12);
    expect(drayScreen.fits.find((f) => f.fitId === "dray")!.stopsLoneTorpedoSalvoDefault).toBe(false);
    expect(drayScreen.fits.find((f) => f.fitId === "halcyon")!.rotaryCount).toBe(4);
    expect(drayScreen.fits.find((f) => f.fitId === "halcyon")!.stopsLoneTorpedoSalvoDefault).toBe(true);
    expect(drayScreen.checkShipCommand).toBe("+ship");
    expect(drayScreen.quotePdBoxCommand).toBe("+works/quote pd_box");
    expect(drayScreen.quoteTorpedoCommand).toBe("+works/quote torpedo");

    const corvScreen = buildSpaceCombatMountAndScreenPlanner({ hullUnit: "tacsim.unit.corvette" });
    expect(corvScreen.status).toBe("warship_screen_sealed");

    // 2. Rig Battery, Core Drill & Survey Mast Sortie Budget
    const rig = buildRigBatteryAndMastBudgetPlanner({});
    expect(rig.batteryCapacityCu).toBe(100_000);
    expect(rig.reserveFloorCu).toBe(5_000);
    expect(rig.usableBudgetCu).toBe(95_000);
    expect(rig.regolithCuPerKm).toBe(2_250);
    expect(rig.wideScanRadiusCells).toBe(48);
    expect(rig.soundingRadiusCells).toBe(16);
    expect(rig.quietSoundingRadiusCells).toBe(8);
    expect(rig.richnessRows).toHaveLength(3);

    const rich = rig.richnessRows.find((r) => r.richness === "rich")!;
    expect(rich.cyclesFor12tHopper).toBe(4);
    expect(rich.hoursFor12tHopperTenths).toBe(20); // 2.0h
    expect(rich.drillEnergyCu).toBe(8_000);
    expect(rich.remainingDriveCuAfterScanSound).toBe(84_000);
    expect(rich.maxOneWayRadiusKmTenths).toBe(186); // 18.6 km

    const lean = rig.richnessRows.find((r) => r.richness === "lean")!;
    expect(lean.cyclesFor12tHopper).toBe(12);
    expect(lean.drillEnergyCu).toBe(24_000);
    expect(lean.maxOneWayRadiusKmTenths).toBe(151); // 15.1 km
    expect(rig.checkTvCommand).toBe("+tv");
    expect(rig.checkGroundChartCommand).toBe("+chart/ground");
    expect(rig.checkSurveyCommand).toBe("+survey");
  });

  it("Wave QP: models Tycho 400t/430t heavy recovery & permanent relay core loss plus 3 ground arena mobility profiles", () => {
    // 1. Tycho Heavy Recovery & Relay Destruction Risk Advisor
    const tycho = buildTychoRecoveryAndRelayRiskAdvisor({});
    expect(tycho.lifterMark).toBe("TMA-LF-01");
    expect(tycho.lifterDryMassTonnes).toBe(600);
    expect(tycho.lifterBayMassTonnes).toBe(430);
    expect(tycho.lifterBayVolumeM3).toBe(1_600);
    expect(tycho.lifterCasualtyMassTonnes).toBe(300);
    expect(tycho.lifterRequiresHeavyYard).toBe(true);
    expect(tycho.crawlerMark).toBe("TMA-CR-01");
    expect(tycho.crawlerTowCapTonnes).toBe(400);
    expect(tycho.relayCoreLossPermanent).toBe(true);
    expect(tycho.relayPowerLossRepairable).toBe(true);
    expect(tycho.checkSalvageCommand).toBe("+salvage");
    expect(tycho.quoteLifterCommand).toBe("+yard/quote tycho_lifter");
    expect(tycho.quoteCrawlerCommand).toBe("+yard/quote tycho_crawler");

    // 2. Ground Combat Arena Mobility & Hold-Objective Tactical Atlas
    const arenas = buildArenaMobilityAndObjectiveAtlas({});
    expect(arenas.arenaCount).toBe(3);
    expect(arenas.teamSlotsPerSide).toBe(6);
    expect(arenas.bluffHeightMeters).toBe(7);
    expect(arenas.bluffClimbedByLegsOnly).toBe(true);

    const winter = arenas.arenas.find((a) => a.arenaId === "winter_valley")!;
    expect(winter.wheeledPassablePct).toBe(88);
    expect(winter.trackedPassablePct).toBe(95);
    expect(winter.leggedPassablePct).toBe(100);
    expect(winter.roadGradePct).toBe(20);

    const mars = arenas.arenas.find((a) => a.arenaId === "mars_canyon")!;
    expect(mars.maxGradePct).toBe(80);
    expect(mars.holdDurationSeconds).toBe(120);
    expect(arenas.checkBayCommand).toBe("+bay ship");
    expect(arenas.checkMindsCommand).toBe("+minds");
    expect(arenas.checkCoreCommand).toBe("+core");
  });

  it("Wave QQ: models Malapert relay service tariffs/SLA and Occator 14-rig lease pool vs port facility capex", () => {
    // 1. Malapert Exchange Relay Service Tariff & SLA Analyzer
    const sla = buildRelayServiceTariffAndSlaAdvisor({});
    expect(sla.bytesPerUnit).toBe(128);
    expect(sla.shortMessageBytes).toBe(1024);
    expect(sla.burstUnits).toBe(8);
    expect(sla.standardDelaySeconds).toBe(60);
    expect(sla.deferredMinSeconds).toBe(7200);
    expect(sla.retailStandardMinor).toBe(100);
    expect(sla.retailPriorityMinor).toBe(500);
    expect(sla.dailyTariffStandardMinor).toBe(2500);
    expect(sla.dailyTariffPriorityMinor).toBe(10000);
    expect(sla.dailyTariffSovereignMinor).toBe(50000);
    expect(sla.governments).toHaveLength(4);
    expect(sla.checkRelayPairCommand).toBe("+relaypair");
    expect(sla.checkRelayFleetCommand).toBe("+relayfleet");
    expect(sla.checkChartCommand).toBe("+chart");

    // 2. Occator Rig Lease Pool & Port Facility Capex Atlas
    const capex = buildRigLeasePoolAndFacilityCapexAdvisor({});
    expect(capex.totalRigPoolCount).toBe(14);
    expect(capex.rigLeases).toHaveLength(4);
    expect(capex.escortPlusWreckerUpfrontMinor).toBe(2_870_000);
    expect(capex.escortPlusWreckerDepositMinor).toBe(2_400_000);
    expect(capex.ceresWorkshopMultiplierPermille).toBe(1200);
    expect(capex.stickneyWorkshopMultiplierPermille).toBe(1000);
    expect(capex.stickneyWorkshopDiscountPct).toBe(17);
    expect(capex.refineryMarginPermille).toBe(0);
    expect(capex.facilities).toHaveLength(7);
    expect(capex.checkTvCommand).toBe("+tv");
    expect(capex.quoteBayCommand).toBe("+bay/quote ship");
    expect(capex.checkCoopCommand).toBe("+coop");
  });

  it("Wave QR: totals 73.1k cr/d system export demand sinks and catalogs all 16 NPC port mill lines", () => {
    // 1. System-Wide Daily Export Demand Sinks Atlas
    const sinks = buildSystemExportSinksAtlas({});
    expect(sinks.sinkCount).toBe(8);
    expect(sinks.totalDailyExportCreditsMajor).toBe(73_130);
    expect(sinks.deimosDailyExportCreditsMajor).toBe(51_750);
    expect(sinks.deimosSharePct).toBe(71);
    expect(sinks.titanDailyExportCreditsMajor).toBe(21_120);
    expect(sinks.titanSharePct).toBe(29);
    expect(sinks.sinks.find((s) => s.portId === "titan" && s.goodId === "instrument_boards")!.daysToAbsorb40tLot).toBe(5);
    expect(sinks.checkMarketCommand).toBe("+market");
    expect(sinks.checkBoardsDepthCommand).toBe("+market/depth tacsim:instrument_boards");
    expect(sinks.checkAlloysDepthCommand).toBe("+market/depth tacsim:structural_alloys");

    // 2. NPC Port Mill Throughput & Restock Floor Atlas
    const mills = buildPortMillThroughputAtlas({});
    expect(mills.millLineCount).toBe(16);
    expect(mills.ceresMillCount).toBe(3);
    expect(mills.stickneyMillCount).toBe(8);
    expect(mills.lunaMillCount).toBe(2);
    expect(mills.titanMillCount).toBe(3);
    expect(mills.crisiumBoardsFloor).toBe(2080);
    expect(mills.occatorPropellantFloor).toBe(5000);
    expect(mills.stickneyTorpedoFloor).toBe(8);
    expect(mills.checkVendorsCommand).toBe("+market/vendors");
    expect(mills.quoteMetalsCommand).toBe("+works/quote metals");
    expect(mills.quoteAlloysCommand).toBe("+works/quote structural_alloys");
  });

  it("Wave QS: totals 16.57M institutional liquidity across 29 orgs and maps all 54 named NPCs across 6 ports", () => {
    // 1. Six-Port Institutional Liquidity Atlas
    const atStickney = buildPortOrgLiquidityAtlas({ venueId: "stickney", clearedVenues: CLEARED.stickney });
    expect(atStickney.status).toBe("shallow_buyer_warning");
    expect(atStickney.totalOrgCount).toBe(29);
    expect(atStickney.totalSystemCapitalMajor).toBe(16_570_000);
    expect(atStickney.ceresLiquiditySharePct).toBe(54);
    expect(atStickney.deepestSingleBuyerOrgId).toBe("freeport_exchange");
    expect(atStickney.ports).toHaveLength(6);
    expect(atStickney.checkMarketCommand).toBe("+market");
    expect(atStickney.checkVendorsCommand).toBe("+market/vendors");
    expect(atStickney.checkChartCommand).toBe("+chart");

    const atCeres = buildPortOrgLiquidityAtlas({ venueId: "ceres", clearedVenues: CLEARED.ceres });
    expect(atCeres.status).toBe("deep_liquidity_port");

    // 2. Six-Port Signatory & Desk NPC Directory
    const castTitan = buildSixPortCastDirectory({ venueId: "titan", clearedVenues: CLEARED.titan });
    expect(castTitan.totalNamedNpcs).toBe(54);
    expect(castTitan.ports).toHaveLength(6);
    expect(castTitan.currentPortEntry.portId).toBe("titan");
    expect(castTitan.currentPortEntry.npcCount).toBe(8);
    expect(castTitan.currentPortEntry.receivingContacts).toContain("Saoirse Tupou-Lindahl");
    expect(castTitan.checkVendorsCommand).toBe("+market/vendors");
    expect(castTitan.checkQuestCommand).toBe("+quest");
    expect(castTitan.checkPassageCommand).toBe("+passage");
  });

  it("Wave QT: audits 6 stock Class I doctrines plus Field Pilot Class II reference and maps 4 space pickets with Safe Conduct proving specs", () => {
    // 1. Stock AI Doctrine & Field Pilot Mind Spec Matrix
    const doctrines = buildStockAiDoctrineMatrix({});
    expect(doctrines.status).toBe("stock_doctrines_ready");
    expect(doctrines.stockDoctrineCount).toBe(6);
    expect(doctrines.stockApiVersion).toBe(10);
    expect(doctrines.stockBuildNumber).toBe(3);
    expect(doctrines.stockOpsCeiling).toBe(1500);
    expect(doctrines.hasLinkLossBackup).toBe(true);
    expect(doctrines.doctrines.some((d) => d.id === "linkdead_return" && d.role === "backup")).toBe(true);
    expect(doctrines.referenceMindName).toBe("Field Pilot");
    expect(doctrines.referenceMindClass).toBe("II");
    expect(doctrines.referenceMindBytes).toBe(19_313);
    expect(doctrines.referenceOpsLimit).toBe(3000);
    expect(doctrines.referenceThinkMs).toBe(500);
    expect(doctrines.referenceDefaultBandM).toBe(450);
    expect(doctrines.referenceTerrainLabelCount).toBe(18);
    expect(doctrines.checkMindsCommand).toBe("+minds");
    expect(doctrines.checkCoreCommand).toBe("+core");
    expect(doctrines.checkBayCommand).toBe("+bay ship");

    // 2. Space Picket Encounter Cast & Proving Ground Safe-Conduct Scenarios
    const pickets = buildPicketAndProvingScenariosAdvisor({});
    expect(pickets.status).toBe("picket_and_proving_ready");
    expect(pickets.picketActorCount).toBe(4);
    expect(pickets.pickets.find((p) => p.id === "corvette")?.spawnRangeKm).toBe(6.0);
    expect(pickets.pickets.find((p) => p.id === "interdictor")?.spawnRangeKm).toBe(18.0);
    expect(pickets.pickets.find((p) => p.id === "raider")?.commander).toBe("Kaelen Vane");
    expect(pickets.pickets.find((p) => p.id === "raider")?.spawnRangeKm).toBe(120.0);
    expect(pickets.provingScenarioCount).toBe(3);
    expect(pickets.safeConductName).toBe("safe_conduct.ground.v1");
    expect(pickets.safeConductSeedCount).toBe(5);
    expect(pickets.safeConductMaxSeconds).toBe(120);
    expect(pickets.safeConductTotalCases).toBe(8);
    expect(pickets.safeConductEscortCases).toBe(6);
    expect(pickets.safeConductTransitCases).toBe(6);
    expect(pickets.safeConductCarrierMassKg).toBe(2000);
    expect(pickets.safeConductCarrierVolumeL).toBe(4000);
    expect(pickets.classOneTwoChassis).toBe("line_tank");
    expect(pickets.classThreeChassis).toBe("heavy_mk1");
    expect(pickets.checkChartCommand).toBe("+chart");
    expect(pickets.checkShipCommand).toBe("+ship");
    expect(pickets.checkMindsCommand).toBe("+minds");
  });

  it("Wave QU: maps 11 outer-system bodies with 50 mg vs 500 mg landing ceilings and compares 12 ground chassis speeds/stowage", () => {
    // 1. Outer Solar System Bodies & Frontier Belt Gravity Atlas
    const drayOuter = buildOuterSystemBodiesAtlas({ hullClass: "Dray", hullUnit: "tacsim.unit.dray" });
    expect(drayOuter.status).toBe("clusters_only_ceiling");
    expect(drayOuter.totalBodyCount).toBe(11);
    expect(drayOuter.clusterCount).toBe(4);
    expect(drayOuter.outerMoonCount).toBe(5);
    expect(drayOuter.iceGiantCount).toBe(2);
    expect(drayOuter.drayLandableCount).toBe(4);
    expect(drayOuter.corvetteLandableCount).toBe(9);
    expect(drayOuter.currentHullLandableCount).toBe(4);
    expect(drayOuter.bodies.find((b) => b.id === "io")?.surfaceMg).toBe(180);
    expect(drayOuter.bodies.find((b) => b.id === "triton")?.surfaceMg).toBe(78);
    expect(drayOuter.bodies.find((b) => b.id === "neptune")?.surfaceMg).toBe(1115);
    expect(drayOuter.checkChartCommand).toBe("+chart");
    expect(drayOuter.checkShipCommand).toBe("+ship");
    expect(drayOuter.checkSurveyCommand).toBe("+survey");

    const corvOuter = buildOuterSystemBodiesAtlas({ hullUnit: "tacsim.unit.corvette" });
    expect(corvOuter.status).toBe("outer_moons_landable");
    expect(corvOuter.currentHullLandableCount).toBe(9);

    // 2. Ground Vehicle Fleet Mobility & Stowage Matrix
    const fleet = buildGroundFleetMobilityMatrix({});
    expect(fleet.status).toBe("ground_fleet_matrix_ready");
    expect(fleet.chassisCount).toBe(12);
    expect(fleet.fastestUnitId).toBe("scout_mk1");
    expect(fleet.fastestSpeedMs).toBe(30.0);
    expect(fleet.walkerCount).toBe(2);
    expect(fleet.escortToProspectorSpeedRatio).toBe(5);
    expect(fleet.prospectorHopperKg).toBe(12000);
    expect(fleet.prospectorHopperL).toBe(13200);
    expect(fleet.chassis.find((c) => c.unitId === "tycho_crawler")?.maxSpeedMs).toBe(2.0);
    expect(fleet.checkTvCommand).toBe("+tv");
    expect(fleet.checkGroundChartCommand).toBe("+chart/ground");
    expect(fleet.checkBayCommand).toBe("+bay ship");
  });

  it("Wave QV: maps all 6 spacecraft interior/stowage layouts and audits 45 catalog goods densities and cube-out traps", () => {
    // 1. Ship Interior Compartments & Stowage Layout Atlas
    const drayP = buildShipInteriorAndStowageAtlas({ hullClass: "Dray-P", hullUnit: "tacsim.unit.dray_p" });
    expect(drayP.status).toBe("bay_equipped_hull");
    expect(drayP.spacecraftCount).toBe(6);
    expect(drayP.activeEntry.hullId).toBe("dray_p");
    expect(drayP.activeEntry.cargoMassT).toBe(86);
    expect(drayP.activeEntry.cargoVolumeM3).toBe(103.2);
    expect(drayP.drayToDrayPCargoTradeoffT).toBe(14);
    expect(drayP.drayToDrayPCargoTradeoffM3).toBe(16.8);
    expect(drayP.halcyonCrewDays).toBe(1200);
    expect(drayP.halcyonBerths).toBe(8);
    expect(drayP.checkShipCommand).toBe("+ship");
    expect(drayP.checkBayCommand).toBe("+bay ship");
    expect(drayP.checkPassageCommand).toBe("+passage");

    const dray = buildShipInteriorAndStowageAtlas({ hullClass: "Dray", hullUnit: "tacsim.unit.dray" });
    expect(dray.status).toBe("bulk_only_hull");
    expect(dray.activeEntry.cargoMassT).toBe(100);

    // 2. Master Goods Density & Cube-Out Reference Table
    const goods = buildMasterGoodsDensityAndStowageTable({});
    expect(goods.status).toBe("goods_density_table_ready");
    expect(goods.totalCatalogGoods).toBe(45);
    expect(goods.stowageClassCount).toBe(5);
    expect(goods.bulkiestTradeGoodId).toBe("instrument_boards");
    expect(goods.bulkiestTradeVolumeLPerT).toBe(2550);
    expect(goods.boardsDrayCubeOutT).toBe(47);
    expect(goods.fittingsDrayCubeOutT).toBe(52);
    expect(goods.volatilesDrayCubeOutT).toBe(85);
    expect(goods.carbonOreHopperCubeOutT).toBe(11);
    expect(goods.densestTradeGoodId).toBe("structural_alloys");
    expect(goods.densestTradeVolumeLPerT).toBe(300);
    expect(goods.haulerPlantMassKg).toBe(30000);
    expect(goods.relayBlankStowageClass).toBe("stow.kit");
    expect(goods.checkMarketCommand).toBe("+market");
    expect(goods.checkBoardsDepthCommand).toBe("+market/depth tacsim:instrument_boards");
    expect(goods.checkAlloysDepthCommand).toBe("+market/depth tacsim:structural_alloys");
  });

  it("Wave QW: schedules workshop labor rates/turnarounds and catalogs all 3 Class II house mind envelopes with 6 profiles", () => {
    // 1. Bay Workshop Labor Tariff Schedule
    const stickneyTariff = buildWorkshopLaborTariffSchedule({ venueId: "stickney", clearedVenues: CLEARED.stickney });
    expect(stickneyTariff.status).toBe("base_rate_workshop");
    expect(stickneyTariff.localMultiplierPermille).toBe(1000);
    expect(stickneyTariff.baseHourlyRateCr).toBe(100);
    expect(stickneyTariff.minMultiplierPermille).toBe(500);
    expect(stickneyTariff.maxMultiplierPermille).toBe(2000);
    expect(stickneyTariff.bayRefitFeeCeilingCr).toBe(1000);
    expect(stickneyTariff.localRefitCostCr).toBe(400);
    expect(stickneyTariff.operations).toHaveLength(5);
    expect(stickneyTariff.operations.find((o) => o.id === "reconstruct_section")?.baseCostCr).toBe(800);
    expect(stickneyTariff.checkBayCommand).toBe("+bay ship");
    expect(stickneyTariff.quoteBayCommand).toBe("+bay/quote ship");
    expect(stickneyTariff.checkMarketCommand).toBe("+market");

    const ceresTariff = buildWorkshopLaborTariffSchedule({ venueId: "ceres", clearedVenues: CLEARED.ceres });
    expect(ceresTariff.status).toBe("premium_rate_workshop");
    expect(ceresTariff.localRefitCostCr).toBe(480);

    // 2. House Mind Envelopes Catalog
    const minds = buildHouseMindEnvelopesCatalog({});
    expect(minds.status).toBe("house_minds_catalog_ready");
    expect(minds.houseMindCount).toBe(3);
    expect(minds.totalProfileCount).toBe(6);
    expect(minds.declaredClass).toBe("II");
    expect(minds.mindAbi).toBe("rhai=1.26.0;api=10;stock=3");
    expect(minds.envelopes.find((e) => e.id === "meridiani_field")?.parameterCount).toBe(10);
    expect(minds.envelopes.find((e) => e.id === "safe_conduct")?.profileNames).toBe("Escort / Transit");
    expect(minds.checkMindsCommand).toBe("+minds");
    expect(minds.checkCoreCommand).toBe("+core");
    expect(minds.checkBayCommand).toBe("+bay ship");
  });

  it("Wave QX: audits 5 ground weapon cycle/heat rules and maps 4 Malapert relay trunks covering 57 rooms while flagging dark ports", () => {
    // 1. Ground Weapons Cycle-Floor & Heat Lockout Matrix
    const wpn = buildGroundWeaponCycleAndHeatMatrix({});
    expect(wpn.status).toBe("weapon_cycle_matrix_ready");
    expect(wpn.weaponCount).toBe(5);
    expect(wpn.minCycleFloorMs).toBe(5000);
    expect(wpn.laserHeatPerShot).toBe(20);
    expect(wpn.laserHeatCeiling).toBe(60);
    expect(wpn.laserShotsBeforeLockout).toBe(3);
    expect(wpn.missileSpeedMs).toBe(250);
    expect(wpn.missileInnerDispMrad).toBe(12);
    expect(wpn.missileOuterDispMrad).toBe(2);
    expect(wpn.weapons.find((w) => w.weaponId === "autocannon_30")?.burstRounds).toBe(3);
    expect(wpn.checkBayCommand).toBe("+bay ship");
    expect(wpn.checkMarketCommand).toBe("+market");
    expect(wpn.quoteHe105Command).toBe("+works/quote he_105");

    // 2. Malapert Relay Trunk Network Coverage Atlas
    const atTitan = buildRelayTrunkCoverageAtlas({ venueId: "titan", clearedVenues: CLEARED.titan });
    expect(atTitan.status).toBe("dark_port_private_relay_needed");
    expect(atTitan.isLocalPortCovered).toBe(false);
    expect(atTitan.fixedTrunkPairCount).toBe(4);
    expect(atTitan.fixedNodeCount).toBe(5);
    expect(atTitan.totalCoveredRooms).toBe(57);
    expect(atTitan.trunkBytesPerIcSec).toBe(1024);
    expect(atTitan.blankWorkUnits).toBe(48);
    expect(atTitan.privatePairWorkUnits).toBe(120);
    expect(atTitan.checkRelayPairCommand).toBe("+relaypair");
    expect(atTitan.checkRelayFleetCommand).toBe("+relayfleet");
    expect(atTitan.checkChartCommand).toBe("+chart");

    const atDeimos = buildRelayTrunkCoverageAtlas({ venueId: "deimos", clearedVenues: CLEARED.deimos });
    expect(atDeimos.status).toBe("covered_by_fixed_trunk");
    expect(atDeimos.isLocalPortCovered).toBe(true);
  });

  it("Wave QY: maps 7 extraction fields with terrain/raider specs and audits 3 core die tiers plus 11 heavy-slipway hulls", () => {
    // 1. Surface Extraction Field Terrain & Raid Director Atlas
    const fields = buildSurfaceFieldTerrainAndRaidAtlas({});
    expect(fields.status).toBe("field_terrain_atlas_ready");
    expect(fields.totalAtlasRegions).toBe(15);
    expect(fields.extractionSiteCount).toBe(7);
    expect(fields.largestSiteId).toBe("urvara_reach");
    expect(fields.largestSiteSideM).toBe(5120);
    expect(fields.iciestSiteId).toBe("juling_shadow");
    expect(fields.iciestSitePct).toBe(40);
    expect(fields.maxReliefCm).toBe(150);
    expect(fields.raidPresenceFlightsTrigger).toBe(3);
    expect(fields.raidOreKgTrigger).toBe(1000);
    expect(fields.raidCooldownIcHours).toBe(12);
    expect(fields.sites.find((s) => s.siteId === "urvara_reach")?.raiderResolvePermille).toBe(750);
    expect(fields.sites.find((s) => s.siteId === "ahuna_flank")?.raiderResolvePermille).toBe(400);
    expect(fields.checkGroundChartCommand).toBe("+chart/ground");
    expect(fields.checkTvCommand).toBe("+tv");
    expect(fields.checkSortieCrewCommand).toBe("+sortie/crew");

    // 2. Governed Cores & Heavy Slipway Gate Atlas
    const cores = buildGovernedCoresAndHeavySlipwayAtlas({});
    expect(cores.status).toBe("cores_and_slipway_ready");
    expect(cores.coreTierCount).toBe(3);
    expect(cores.totalMonthlyDies).toBe(84);
    expect(cores.fittingAndUngovernFeeCr).toBe(100);
    expect(cores.totalBuildableHulls).toBe(17);
    expect(cores.standardYardHullCount).toBe(6);
    expect(cores.heavySlipwayHullCount).toBe(11);
    expect(cores.armorCabTemplateCount).toBe(7);
    expect(cores.walkerCabTemplateCount).toBe(2);
    expect(cores.tychoLifterWorkUnits).toBe(720);
    expect(cores.checkCoreCommand).toBe("+core");
    expect(cores.quoteLineTankCommand).toBe("+yard/quote line_tank");
    expect(cores.quoteDrayCommand).toBe("+yard/quote dray");
  });

  it("Wave QZ: compares 6 space RCS/magazine fits and catalogs all 28 tacsim.works recipes across 6 tiers", () => {
    // 1. 6-DOF Space RCS & Magazine Budget Atlas
    const halcyon = buildSpaceRcsAndMagazineAtlas({ hullClass: "Halcyon", hullUnit: "tacsim.unit.halcyon" });
    expect(halcyon.status).toBe("warship_ordnance_fit");
    expect(halcyon.spaceFitCount).toBe(6);
    expect(halcyon.mostAgileFitId).toBe("corvette");
    expect(halcyon.halcyonSpinalMag).toBe(32);
    expect(halcyon.halcyonTorpedoMag).toBe(16);
    expect(halcyon.halcyonPdRoundsTotal).toBe(16000);
    expect(halcyon.activeEntry.kgPerPulseBatch).toBe(2);
    expect(halcyon.checkShipCommand).toBe("+ship");
    expect(halcyon.checkBayCommand).toBe("+bay ship");
    expect(halcyon.checkMarketCommand).toBe("+market");

    const drayP = buildSpaceRcsAndMagazineAtlas({ hullClass: "Dray-P", hullUnit: "tacsim.unit.dray_p" });
    expect(drayP.status).toBe("hauler_defense_fit");
    expect(drayP.activeEntry.transMmpsPerFrame).toBe(32);
    expect(drayP.drayPTransAdvantageMmps).toBe(2);

    // 2. Works 28-Recipe Complete Manufacturing Catalog
    const works = buildWorks28RecipeCatalog({});
    expect(works.status).toBe("works_catalog_ready");
    expect(works.totalRecipeCount).toBe(28);
    expect(works.categoryCount).toBe(6);
    expect(works.refiningCount).toBe(5);
    expect(works.munitionsCount).toBe(7);
    expect(works.mountsCount).toBe(5);
    expect(works.sensorsCount).toBe(4);
    expect(works.plantsCount).toBe(4);
    expect(works.coresCount).toBe(3);
    expect(works.fastestWorkUnits).toBe(2);
    expect(works.longestRecipeId).toBe("plant_hauler");
    expect(works.longestWorkUnits).toBe(480);
    expect(works.quoteAlloysCommand).toBe("+works/quote structural_alloys");
    expect(works.quoteTorpedoCommand).toBe("+works/quote torpedo");
    expect(works.quoteHaulerPlantCommand).toBe("+works/quote plant_hauler");
  });

  it("Wave RA: computes workshop scrap/strip payout caps and orbital cluster velocity-match and claim-jump rules", () => {
    // 1. Hull Scrap & Part Strip Recovery Calculator
    const scrap = buildHullScrapAndStripRecoveryAdvisor({});
    expect(scrap.status).toBe("scrap_recovery_ready");
    expect(scrap.intactPartUsedPermille).toBe(750);
    expect(scrap.wornPartUsedPermille).toBe(400);
    expect(scrap.structuralCeilingDivisor).toBe(5);
    expect(scrap.structuralCeilingPct).toBe(20);
    expect(scrap.scrapKgPerTonne).toBe(1000);
    expect(scrap.scrapAlloyGrade).toBe(50);
    expect(scrap.baleReturnHasCeiling).toBe(false);
    expect(scrap.blocksHotPartFit).toBe(true);
    expect(scrap.blocksUnderSaleStrip).toBe(true);
    expect(scrap.rules).toHaveLength(5);
    expect(scrap.checkBayCommand).toBe("+bay ship");
    expect(scrap.quoteBayCommand).toBe("+bay/quote ship");
    expect(scrap.checkSalvageCommand).toBe("+salvage");

    // 2. Orbital Asteroid Cluster Velocity-Match & Claim-Jump Envelope
    const orb = buildOrbitalClusterMatchAndClaimAdvisor({});
    expect(orb.status).toBe("orbital_mining_envelope_ready");
    expect(orb.clusterCount).toBe(4);
    expect(orb.blocksPerCluster).toBe(3);
    expect(orb.totalOrbitalBlocks).toBe(12);
    expect(orb.maxMatchRangeM).toBe(2000);
    expect(orb.maxMatchRelSpeedMmps).toBe(5000);
    expect(orb.licenceFeeCr).toBe(2500);
    expect(orb.claimTermIcDays).toBe(168);
    expect(orb.contestWindowIcDays).toBe(30);
    expect(orb.claimJumpHeatBloom).toBe(18);
    expect(orb.maxCollectorDrones).toBe(4);
    expect(orb.drayPHoldTonnes).toBe(86);
    expect(orb.checkChartCommand).toBe("+chart");
    expect(orb.checkShipCommand).toBe("+ship");
    expect(orb.checkSurveyCommand).toBe("+survey");
  });

  it("Wave RB: computes First Captain buyout/resale gate checklists and port berth/locker/import duty rules", () => {
    // 1. First Captain Buyout & Player Hull Resale Gates
    const gates = buildBuyoutAndHullResaleGateAdvisor({});
    expect(gates.status).toBe("buyout_resale_gates_ready");
    expect(gates.buyoutWindowSecs).toBe(3600);
    expect(gates.sweepSettleSecs).toBe(30);
    expect(gates.maxReletAttempts).toBe(6);
    expect(gates.maxReletBackoffFires).toBe(720);
    expect(gates.buyoutBlockerCount).toBe(6);
    expect(gates.resaleBlockerCount).toBe(6);
    expect(gates.rehomesHoldOnResale).toBe(true);
    expect(gates.coredHullRequiresPrivateOffer).toBe(true);
    expect(gates.blocksOccupiedResale).toBe(true);
    expect(gates.gates).toHaveLength(5);
    expect(gates.checkCoopCommand).toBe("+coop");
    expect(gates.checkShipCommand).toBe("+ship");
    expect(gates.checkMarketCommand).toBe("+market");

    // 2. Port Berth Fees, Locker Storage & Import Duty Schedule
    const fees = buildBerthLockerAndImportDutyAdvisor({ venueId: "isidis", clearedVenues: CLEARED.isidis });
    expect(fees.status).toBe("port_fee_schedule_ready");
    expect(fees.currentHubId).toBe("isidis");
    expect(fees.berthCrPerIcDay).toBe(5);
    expect(fees.minListingFeeCr).toBe(10);
    expect(fees.lockerMaxKg).toBe(20000);
    expect(fees.lockerMaxLitres).toBe(40000);
    expect(fees.lockerCrPerStartedTonneDay).toBe(1);
    expect(fees.freeportIsidisImportDutyPermille).toBe(0);
    expect(fees.republicIsidisImportDutyPermille).toBe(50);
    expect(fees.republicImportGoodsCount).toBe(6);
    expect(fees.berthBlocksUndock).toBe(false);
    expect(fees.berthCollectedAsSaleLien).toBe(true);
    expect(fees.houseHomePortFreeBerth).toBe(true);
    expect(fees.storedCargoPaysImportDuty).toBe(false);
    expect(fees.rules).toHaveLength(4);
    expect(fees.checkMarketCommand).toBe("+market");
    expect(fees.checkShipCommand).toBe("+ship");
    expect(fees.checkVendorsCommand).toBe("+market/vendors");
  });

  it("Wave RC: computes 6-DOF docking approach envelope gates and facility upkeep/mothball rules", () => {
    // 1. 6-DOF Docking Approach Envelope & Hard-Bounce Guard
    const dock = buildSixDofDockingEnvelopeAdvisor({});
    expect(dock.status).toBe("docking_envelope_ready");
    expect(dock.dockingFps).toBe(60);
    expect(dock.maxTapeFrames).toBe(3600);
    expect(dock.sessionTimeoutWallSecs).toBe(60);
    expect(dock.maxInitRangeM).toBe(500);
    expect(dock.maxInitRelSpeedMmps).toBe(15000);
    expect(dock.maxRangeZMm).toBe(500);
    expect(dock.maxLateralMm).toBe(250);
    expect(dock.maxLateralVelMmps).toBe(300);
    expect(dock.maxAttitudeMdeg).toBe(2000);
    expect(dock.maxRollMdeg).toBe(3000);
    expect(dock.maxAngRateMdegS).toBe(500);
    expect(dock.minClosureMmps).toBe(100);
    expect(dock.maxClosureMmps).toBe(800);
    expect(dock.collarScrapeFrontArmorDamage).toBe(15);
    expect(dock.towLineDryMassMultiple).toBe(2);
    expect(dock.gates).toHaveLength(5);
    expect(dock.checkShipCommand).toBe("+ship");
    expect(dock.checkBayCommand).toBe("+bay ship");
    expect(dock.checkSalvageCommand).toBe("+salvage");

    // 2. Facility Upkeep, Idle Slot Discount & Mothball Recovery
    const upkeep = buildFacilityUpkeepAndMothballAdvisor({});
    expect(upkeep.status).toBe("upkeep_mothball_ready");
    expect(upkeep.payrollPerHeadCr).toBe(150);
    expect(upkeep.idleSlotPermille).toBe(100);
    expect(upkeep.reopenStandingReserveDays).toBe(7);
    expect(upkeep.maxCatchUpDays).toBe(7);
    expect(upkeep.tallyCheckpointIcSecs).toBe(3600);
    expect(upkeep.arrearsAskThrottlePctPerIcWeek).toBe(10);
    expect(upkeep.customerEscrowRunsWhileMothballed).toBe(true);
    expect(upkeep.mothballPausesStandingShare).toBe(true);
    expect(upkeep.upkeepPaidToSink).toBe(true);
    expect(upkeep.rules).toHaveLength(4);
    expect(upkeep.checkMarketCommand).toBe("+market");
    expect(upkeep.checkVendorsCommand).toBe("+market/vendors");
    expect(upkeep.checkCoopCommand).toBe("+coop");
  });

  it("Wave RD: computes 3-level geology lattice/claim tenure constants and surface tow/salvage custody rules", () => {
    // 1. 3-Level Geology Lattice & Claim Renewal Rulebook
    const geo = buildGeologyLatticeAndClaimRulesAdvisor({});
    expect(geo.status).toBe("geology_claim_rules_ready");
    expect(geo.provinceCols).toBe(56);
    expect(geo.provinceRows).toBe(28);
    expect(geo.totalProvincesPerBody).toBe(1568);
    expect(geo.fieldEdgeM).toBe(320);
    expect(geo.pocketsPerFieldSide).toBe(8);
    expect(geo.pocketsPerField).toBe(64);
    expect(geo.pocketEdgeM).toBe(40);
    expect(geo.maxFieldOrePocketsPerFamily).toBe(16);
    expect(geo.maxFamiliesPerPocket).toBe(2);
    expect(geo.oreFamilyCount).toBe(4);
    expect(geo.maxLiveClaimsPerAccount).toBe(2);
    expect(geo.claimTermIcDays).toBe(168);
    expect(geo.coolingTermIcDays).toBe(168);
    expect(geo.renewalWorkedFloorT).toBe(50);
    expect(geo.registrarSyndicateSuspendT).toBe(100);
    expect(geo.contestWindowIcDays).toBe(30);
    expect(geo.planDiscoveriesQualifyStake).toBe(false);
    expect(geo.bands).toHaveLength(4);
    expect(geo.bands[3]).toMatchObject({ word: "rich", minPockets: 9, maxPockets: 16, minTonnes: 12, maxTonnes: 24 });
    expect(geo.checkGroundChartCommand).toBe("+chart/ground");
    expect(geo.checkSurveyCommand).toBe("+survey");
    expect(geo.checkTvCommand).toBe("+tv");

    // 2. Surface Casualty Tow, Coupled Drive & Salvage Custody
    const tow = buildSurfaceTowAndSalvageCustodyAdvisor({});
    expect(tow.status).toBe("surface_tow_custody_ready");
    expect(tow.towTonnageCapMultiple).toBe(2);
    expect(tow.towReachCm).toBe(1500);
    expect(tow.pickupReachCells).toBe(1);
    expect(tow.maxTowActsPerSite).toBe(64);
    expect(tow.maxCustodyPerSite).toBe(32);
    expect(tow.coupledDriveBlocksSurveyMine).toBe(true);
    expect(tow.friendlyLoadReturnsCrewCancelsExtract).toBe(true);
    expect(tow.writtenOffLeaseRigReturnsNoClaim).toBe(true);
    expect(tow.wholeUnloadNeverStrandsDeparture).toBe(true);
    expect(tow.rules).toHaveLength(4);
    expect(tow.checkTvCommand).toBe("+tv");
    expect(tow.checkSalvageCommand).toBe("+salvage");
    expect(tow.checkBayCommand).toBe("+bay ship");
  });

  it("Wave RE: computes customs transit duty / 75% seized-auction rules and crew wage / synodic reach pricing", () => {
    // 1. Customs Transit Duty & 75% Seized-Goods Auction Rules
    const cust = buildCustomsTransitAndSeizedAuctionAdvisor({});
    expect(cust.status).toBe("customs_seized_ready");
    expect(cust.republicTransitDutyPermille).toBe(20);
    expect(cust.republicTransitFloorCr).toBe(50);
    expect(cust.dutyGraceIcDays).toBe(28);
    expect(cust.seizedResalePermille).toBe(750);
    expect(cust.customsRetryAfterTicks).toBe(3);
    expect(cust.customsMaxAttempts).toBe(3);
    expect(cust.maxCustomsRulingHistory).toBe(16);
    expect(cust.maxPendingCustomsRulings).toBe(32);
    expect(cust.emptyHoldPaysDuty).toBe(false);
    expect(cust.lawfulCargoSeizedForDuty).toBe(false);
    expect(cust.dutyPinnedAtFiling).toBe(true);
    expect(cust.rules).toHaveLength(4);
    expect(cust.checkMarketCommand).toBe("+market");
    expect(cust.checkVendorsCommand).toBe("+market/vendors");
    expect(cust.checkShipCommand).toBe("+ship");

    // 2. Crew Wage Scale & Synodic Reach Premium Pricing
    const wage = buildCrewWagesAndSynodicReachAdvisor({});
    expect(wage.status).toBe("crew_wage_reach_ready");
    expect(wage.ratingCrPerIcDay).toBe(10);
    expect(wage.officerCrPerIcDay).toBe(20);
    expect(wage.ratingCrPerRealDay).toBe(240);
    expect(wage.officerCrPerRealDay).toBe(480);
    expect(wage.wageGraceIcDays).toBe(28);
    expect(wage.reachSlopeKPermille).toBe(300);
    expect(wage.reachCapPermille).toBe(500);
    expect(wage.maxSynodicScanDays).toBe(2000);
    expect(wage.maxSynodicScanSamples).toBe(400);
    expect(wage.unpaidWagesBlockNewHires).toBe(true);
    expect(wage.reachPremiumMintsCredits).toBe(false);
    expect(wage.rules).toHaveLength(4);
    expect(wage.checkCrewCommand).toBe("+sortie/crew");
    expect(wage.checkMarketCommand).toBe("+market");
    expect(wage.checkChartCommand).toBe("+chart");
  });

  it("Wave RF: computes haul contract bond/custody/late-return and armed escort presence/grace rules", () => {
    // 1. Player Haul Contract Bond, Hold Custody & Late-Return Rules
    const haul = buildHaulContractBondAndCustodyAdvisor({});
    expect(haul.status).toBe("haul_rules_ready");
    expect(haul.bondPermille).toBe(250);
    expect(haul.acceptWindowIcDays).toBe(28);
    expect(haul.haulTermIcDays).toBe(28);
    expect(haul.returnGraceIcDays).toBe(28);
    expect(haul.maxOpenHaulsPerActor).toBe(16);
    expect(haul.maxOpenHaulsGlobal).toBe(512);
    expect(haul.maxLegTries).toBe(8);
    expect(haul.heldLotCannotBeSoldOrBurned).toBe(true);
    expect(haul.lateReturnAutomaticAtNextPort).toBe(true);
    expect(haul.wreckReleasesGoodsIntoWreck).toBe(true);
    expect(haul.rules).toHaveLength(4);
    expect(haul.checkMarketCommand).toBe("+market");
    expect(haul.checkShipCommand).toBe("+ship");
    expect(haul.checkCoopCommand).toBe("+coop");

    // 2. Armed Escort Presence, Hop & Linkdead Grace Rules
    const escort = buildEscortContractPresenceAndGraceAdvisor({});
    expect(escort.status).toBe("escort_rules_ready");
    expect(escort.acceptWindowIcDays).toBe(28);
    expect(escort.escortTermIcDays).toBe(28);
    expect(escort.nearPresencePermille).toBe(900);
    expect(escort.togetherDepartureIcSecs).toBe(3600);
    expect(escort.launchGraceWallSecs).toBe(60);
    expect(escort.linkdeadGraceIcSecs).toBe(7200);
    expect(escort.decideLeadIcSecs).toBe(86400);
    expect(escort.maxOpenEscortsPerActor).toBe(16);
    expect(escort.maxOpenEscortsGlobal).toBe(512);
    expect(escort.hopDockingCountsNeitherTotal).toBe(true);
    expect(escort.supportsUnboundHaulEscort).toBe(true);
    expect(escort.rules).toHaveLength(4);
    expect(escort.checkShipCommand).toBe("+ship");
    expect(escort.checkCrewCommand).toBe("+sortie/crew");
    expect(escort.checkChartCommand).toBe("+chart");
  });

  it("Wave RG: computes facility sale eligibility gates and Freeport prospecting license grace continuity rules", () => {
    // 1. Port Facility Sale Eligibility Gate
    const sale = buildFacilitySaleEligibilityAdvisor({});
    expect(sale.status).toBe("facility_sale_gates_ready");
    expect(sale.sellableFacilityKindCount).toBe(3);
    expect(sale.nonSellableFacilityKindCount).toBe(4);
    expect(sale.requiresIdleNoOpenOrders).toBe(true);
    expect(sale.requiresEmptyStores).toBe(true);
    expect(sale.requiresZeroRunningDebt).toBe(true);
    expect(sale.requiresLocalPortSale).toBe(true);
    expect(sale.soldYardStaysPublic).toBe(true);
    expect(sale.rules).toHaveLength(4);
    expect(sale.checkMarketCommand).toBe("+market");
    expect(sale.checkVendorsCommand).toBe("+market/vendors");
    expect(sale.checkWorksQuoteCommand).toBe("+works/quote structural_alloys");

    // 2. Freeport Prospecting License Grace & Entitlement Rules
    const lic = buildProspectingLicenseGraceAdvisor({});
    expect(lic.status).toBe("license_grace_ready");
    expect(lic.feeCr).toBe(2500);
    expect(lic.termIcDays).toBe(168);
    expect(lic.graceIcDays).toBe(28);
    expect(lic.settleWindowSecs).toBe(3600);
    expect(lic.oneLicensePerAccount).toBe(true);
    expect(lic.graceStillAuthorizes).toBe(true);
    expect(lic.lapseReadPureNoTickWrite).toBe(true);
    expect(lic.expiryForfeitsEscrowToRegistry).toBe(true);
    expect(lic.unpaidResidueStaysFrozen).toBe(true);
    expect(lic.rules).toHaveLength(3);
    expect(lic.checkSurveyCommand).toBe("+survey");
    expect(lic.checkTvCommand).toBe("+tv");
    expect(lic.checkGroundChartCommand).toBe("+chart/ground");
  });

  it("Wave RH: computes Co-op dormancy recall terms and sailing-plan orders queue bounds and hold shapes", () => {
    // 1. Co-op Charter Dormancy Recall & Release Rulebook
    const recall = buildCoopDormancyRecallAdvisor({});
    expect(recall.status).toBe("coop_recall_rules_ready");
    expect(recall.dormancyIcDays).toBe(168);
    expect(recall.dormancyTicketScanDepth).toBe(16);
    expect(recall.recallRecheckFires).toBe(24);
    expect(recall.forfeitsFuelAndStoresOnRecall).toBe(true);
    expect(recall.pilotKeepsInitialStake).toBe(true);
    expect(recall.revokedPilotCanRecharter).toBe(false);
    expect(recall.dormancyRequiresCeresEmptyHold).toBe(true);
    expect(recall.rules).toHaveLength(4);
    expect(recall.checkCoopCommand).toBe("+coop");
    expect(recall.checkShipCommand).toBe("+ship");
    expect(recall.checkMarketCommand).toBe("+market");

    // 2. Automated Sailing-Plan Orders Queue & Hold Shapes
    const queue = buildSailingOrdersQueueRulesAdvisor({});
    expect(queue.status).toBe("orders_queue_rules_ready");
    expect(queue.maxOrdersPerPlan).toBe(16);
    expect(queue.maxLogLines).toBe(32);
    expect(queue.maxLogLineBytes).toBe(240);
    expect(queue.shownLogLines).toBe(8);
    expect(queue.maxDepartCrew).toBe(15);
    expect(queue.maxLimitPriceCr).toBe(1000000);
    expect(queue.holdShapeCount).toBe(4);
    expect(queue.orderVerbCount).toBe(4);
    expect(queue.stoppedHoldRequiresManualResume).toBe(true);
    expect(queue.editsWriteLogLines).toBe(false);
    expect(queue.rules).toHaveLength(3);
    expect(queue.checkShipCommand).toBe("+ship");
    expect(queue.checkChartCommand).toBe("+chart");
    expect(queue.checkMarketCommand).toBe("+market");
  });

  it("Wave RI: computes field tender 3x support/bale rules and arena wreck cover, slope, and heat dissipation rules", () => {
    // 1. Field Tender On-Site Repair, Unjam & Rearm Support Rules
    const tender = buildFieldTenderSupportAdvisor({});
    expect(tender.status).toBe("field_tender_rules_ready");
    expect(tender.workshopTimeFactor).toBe(1);
    expect(tender.carrierBayTimeFactor).toBe(2);
    expect(tender.tenderTimeFactor).toBe(3);
    expect(tender.tendReachCells).toBe(1);
    expect(tender.baleOpenTonnesPerLine).toBe(1);
    expect(tender.tendVerbCount).toBe(4);
    expect(tender.chargesCreditsForTend).toBe(false);
    expect(tender.pausesOnPromotedField).toBe(true);
    expect(tender.allowsTendingInTow).toBe(false);
    expect(tender.rules).toHaveLength(3);
    expect(tender.checkTvCommand).toBe("+tv");
    expect(tender.checkBayCommand).toBe("+bay ship");
    expect(tender.checkMarketCommand).toBe("+market");

    // 2. Arena Wreck Cover, Symmetric Slope & Thermal Dissipation
    const arena = buildArenaWreckCoverSlopeHeatAdvisor({});
    expect(arena.status).toBe("arena_physics_rules_ready");
    expect(arena.arenaCellEdgeM).toBe(10);
    expect(arena.substepMaxMs).toBe(250);
    expect(arena.diagonalRunPermille).toBe(1410);
    expect(arena.heatCarryMilliScale).toBe(1000);
    expect(arena.wreckReadsAsWall).toBe(true);
    expect(arena.slopeRefusalSymmetric).toBe(true);
    expect(arena.uphillSurchargeOnly).toBe(true);
    expect(arena.damagedPlantScalesHeatCeiling).toBe(true);
    expect(arena.refusesShotBeforeCrossingCeiling).toBe(true);
    expect(arena.rules).toHaveLength(3);
    expect(arena.checkGroundChartCommand).toBe("+chart/ground");
    expect(arena.checkCrewCommand).toBe("+sortie/crew");
    expect(arena.checkPlansCommand).toBe("+sortie/plans");
  });

  it("Wave RJ: computes space combat bubble/derelict/4-mount rules and port law/whistleblower/quarantine rules", () => {
    // 1. Space Combat Bubble, Derelict Window & 4-Mount Arsenal
    const space = buildSpaceBubbleAndWeaponsRulesAdvisor({});
    expect(space.status).toBe("space_bubble_rules_ready");
    expect(space.bubbleHalfExtentKm).toBe(100000);
    expect(space.maxSubstepMs).toBe(250);
    expect(space.derelictLifeSupportHours).toBe(48);
    expect(space.sectionCount).toBe(3);
    expect(space.facetBandCount).toBe(5);
    expect(space.mountFamilyCount).toBe(4);
    expect(space.shipsPermadeathOnDisable).toBe(false);
    expect(space.pdcStopsSpinalSlugs).toBe(false);
    expect(space.laserSupportsDefenseMode).toBe(true);
    expect(space.rules).toHaveLength(3);
    expect(space.checkShipCommand).toBe("+ship");
    expect(space.checkBayCommand).toBe("+bay ship");
    expect(space.checkChartCommand).toBe("+chart");

    // 2. Port Law, Private-Sale Whistleblower & Polity Quarantine
    const law = buildPortLawAndSecurityJurisdictionAdvisor({});
    expect(law.status).toBe("port_law_jurisdiction_ready");
    expect(law.maxReceiptsPerParty).toBe(16);
    expect(law.reportWindowIcHours).toBe(24);
    expect(law.reporterFineSharePermille).toBe(200);
    expect(law.maxOffenseRowsPerPolity).toBe(64);
    expect(law.maxMirroredClaims).toBe(256);
    expect(law.privateOffersBypassPublicBoardGate).toBe(true);
    expect(law.offenseBindsOnlyAtProvingPolity).toBe(true);
    expect(law.reporterIdentityProtected).toBe(true);
    expect(law.reportingBuyerHandsOverGoods).toBe(true);
    expect(law.rules).toHaveLength(3);
    expect(law.checkMarketCommand).toBe("+market");
    expect(law.checkSalvageCommand).toBe("+salvage");
    expect(law.checkSurveyCommand).toBe("+survey");
  });

  it("Wave RK: computes Co-op Dray refit prerequisites/carryover and port mill/own-stock propellant floor rules", () => {
    // 1. Co-op Dray <-> Dray-P Refit Gate & Magazine Carryover
    const refit = buildCoopDrayRefitGateAdvisor({});
    expect(refit.status).toBe("coop_refit_gates_ready");
    expect(refit.standardHoldTonnes).toBe(100);
    expect(refit.prospectorHoldTonnes).toBe(86);
    expect(refit.prospectorBayRigs).toBe(2);
    expect(refit.refitPrerequisiteCount).toBe(8);
    expect(refit.preservesIdentityAndVault).toBe(true);
    expect(refit.carriesExistingMagazines).toBe(true);
    expect(refit.refusesDamagedHull).toBe(true);
    expect(refit.refusesCoredHull).toBe(true);
    expect(refit.provisionsBlockRefit).toBe(false);
    expect(refit.gates).toHaveLength(3);
    expect(refit.checkCoopCommand).toBe("+coop");
    expect(refit.checkShipCommand).toBe("+ship");
    expect(refit.checkBayCommand).toBe("+bay ship");

    // 2. Port Mill Batch Cadence & Own-Stock Propellant Floor
    const mill = buildOwnStockMillCadenceAdvisor({});
    expect(mill.status).toBe("own_stock_mill_ready");
    expect(mill.oreMillBatchTonnes).toBe(20);
    expect(mill.oreMillDailyCapTonnes).toBe(40);
    expect(mill.oreMillInputRatio).toBe(5);
    expect(mill.oreMillOutputRatio).toBe(2);
    expect(mill.ownStockPropellantInputRatio).toBe(5);
    expect(mill.ownStockPropellantOutputRatio).toBe(4);
    expect(mill.ownStockPropellantFloorTonnes).toBe(5000);
    expect(mill.exchangeMetalSeedTonnes).toBe(4000);
    expect(mill.occatorWaterSeedTonnes).toBe(9600);
    expect(mill.maxBatchesPerMillPerIcDay).toBe(2);
    expect(mill.unsettledDrawDefersRestock).toBe(true);
    expect(mill.milledOutputHasLineageRoot).toBe(false);
    expect(mill.rules).toHaveLength(3);
    expect(mill.checkMarketCommand).toBe("+market");
    expect(mill.checkVendorsCommand).toBe("+market/vendors");
    expect(mill.checkDepthPropellantCommand).toBe("+market/depth tacsim:propellant");
  });

  it("Wave RL: computes relay destruction anathema / Concord relief milestones and mind procurement ranking rules", () => {
    // 1. Relay Node Destruction Anathema & Concord Relief Program
    const relay = buildRelayLossAndConcordReliefAdvisor({});
    expect(relay.status).toBe("relay_loss_concord_ready");
    expect(relay.concordMonthlyPaymentCr).toBe(10000);
    expect(relay.concordMonthIcDays).toBe(30);
    expect(relay.concordPaymentCount).toBe(6);
    expect(relay.concordTotalPaymentsCr).toBe(60000);
    expect(relay.concordLaunchMilestones).toBe(8);
    expect(relay.concordHullClass).toBe("halcyon");
    expect(relay.destroyingRelayOrphansRemoteHalves).toBe(true);
    expect(relay.exchangeDeclaresPermanentAnathema).toBe(true);
    expect(relay.tychoVoidsInsuranceCover).toBe(true);
    expect(relay.rules).toHaveLength(3);
    expect(relay.checkRelayPairCommand).toBe("+relaypair");
    expect(relay.checkRelayFleetCommand).toBe("+relayfleet");
    expect(relay.checkRelayStockCommand).toBe("+relaypair");

    // 2. House Mind Procurement Ranking & Fleet Diversity Cap
    const proc = buildMindProcurementRankingAdvisor({});
    expect(proc.status).toBe("mind_procurement_ready");
    expect(proc.scoreCacheScanBound).toBe(256);
    expect(proc.exampleDiversityCapPermille).toBe(400);
    expect(proc.listingFormCount).toBe(3);
    expect(proc.ranksByExactScorePerCredit).toBe(true);
    expect(proc.countsFundedRowsTowardCap).toBe(true);
    expect(proc.closesMonthWhenLedgerFull).toBe(true);
    expect(proc.rules).toHaveLength(3);
    expect(proc.checkMindsCommand).toBe("+minds");
    expect(proc.checkCoreCommand).toBe("+core");
    expect(proc.checkMarketCommand).toBe("+market");
  });

  it("Wave RM: computes combat ejection/medical/black-box rules and surface scan footing sharpness tiers", () => {
    // 1. Combat Ejection, Medical Beds & Black-Box Audit
    const eject = buildEjectionMedicalAndBlackBoxAdvisor({});
    expect(eject.status).toBe("ejection_medical_ready");
    expect(eject.blackBoxMaxLines).toBe(4096);
    expect(eject.openReservesLineCount).toBe(2);
    expect(eject.closeReservesLineCount).toBe(1);
    expect(eject.epochHostCount).toBe(2);
    expect(eject.remoteConsoleCanEject).toBe(false);
    expect(eject.captureDrawDeterministicFnv).toBe(true);
    expect(eject.medicalRoomAcceleratesTreatment).toBe(true);
    expect(eject.rules).toHaveLength(3);
    expect(eject.checkCrewCommand).toBe("+sortie/crew");
    expect(eject.checkPlansCommand).toBe("+sortie/plans");
    expect(eject.checkShipCommand).toBe("+ship");

    // 2. Surface Instrument Footing Sharpness (R0/R1/R2 Rulebook)
    const footing = buildSurfaceReadingFootingAdvisor({});
    expect(footing.status).toBe("reading_footing_ready");
    expect(footing.readingRuleVersion).toBe(1);
    expect(footing.instrumentTierCount).toBe(3);
    expect(footing.footingClassCount).toBe(3);
    expect(footing.rockSharpness).toBe(2);
    expect(footing.regolithSharpness).toBe(1);
    expect(footing.iceSharpness).toBe(0);
    expect(footing.repeatScanNarrowsRegolithBand).toBe(false);
    expect(footing.footingChangesScanRange).toBe(false);
    expect(footing.footings).toHaveLength(3);
    expect(footing.footings[2]).toMatchObject({ footing: "rock", sharpness: 2 });
    expect(footing.checkGroundChartCommand).toBe("+chart/ground");
    expect(footing.checkSurveyCommand).toBe("+survey");
    expect(footing.checkTvCommand).toBe("+tv");
  });

  it("Wave RN: computes 9-step shipyard commission pipeline and interplanetary passage physics/throttle floors", () => {
    // 1. Shipyard Hull Commission Pipeline & First-Load Magazine Rule
    const comm = buildYardCommissionPipelineAdvisor({});
    expect(comm.status).toBe("yard_commission_ready");
    expect(comm.commissionStepCount).toBe(9);
    expect(comm.builtMarkPrefix).toBe("SYB-");
    expect(comm.builtShipDomainRowStart).toBe(16);
    expect(comm.freshMagazinesStartEmpty).toBe(true);
    expect(comm.beamChargeStartsFull).toBe(true);
    expect(comm.stepsIdempotentOnRestart).toBe(true);
    expect(comm.rigsStartWorkshopBerthed).toBe(true);
    expect(comm.rules).toHaveLength(3);
    expect(comm.checkYardQuoteCommand).toBe("+yard/quote dray");
    expect(comm.checkBayCommand).toBe("+bay ship");
    expect(comm.checkMarketCommand).toBe("+market");

    // 2. Interplanetary Passage Physics, Throttle Floors & Solar Keep-Out
    const pass = buildPassagePlannerPhysicsAdvisor({});
    expect(pass.status).toBe("passage_physics_ready");
    expect(pass.interceptPasses).toBe(5);
    expect(pass.solarKeepOutAu).toBeCloseTo(0.3, 5);
    expect(pass.minRouteThrottlePermille).toBe(250);
    expect(pass.minExpeditionThrottlePermille).toBe(180);
    expect(pass.defaultThrottlePermille).toBe(1000);
    expect(pass.driveLawCount).toBe(2);
    expect(pass.planFrozenAtBurn).toBe(true);
    expect(pass.solarKeepOutClosesCorridor).toBe(false);
    expect(pass.lighterHullFliesFasterOnFlip).toBe(true);
    expect(pass.rules).toHaveLength(3);
    expect(pass.checkShipCommand).toBe("+ship");
    expect(pass.checkChartCommand).toBe("+chart");
    expect(pass.checkShipPlanCommand).toBe("+ship/plan ceres");
  });

  it("Wave RO: computes combat field ramp withdrawal guards and Tycho Mutual underwriting terms", () => {
    // 1. Combat Field Ramp Withdrawal & Absent-Mind Posture Rules
    const wd = buildFieldRampWithdrawalAdvisor({});
    expect(wd.status).toBe("field_withdrawal_ready");
    expect(wd.rampChebyshevCells).toBe(1);
    expect(wd.carrierPadOffsetCells).toBe(4);
    expect(wd.refusalKindCount).toBe(6);
    expect(wd.requiresPowerControlLocomotion).toBe(true);
    expect(wd.lostCarrierRefusesBoarding).toBe(true);
    expect(wd.guardOrHoldBlocksAutoHandover).toBe(true);
    expect(wd.rules).toHaveLength(3);
    expect(wd.checkGroundChartCommand).toBe("+chart/ground");
    expect(wd.checkCrewCommand).toBe("+sortie/crew");
    expect(wd.checkTvCommand).toBe("+tv");

    // 2. Tycho Mutual Hull Underwriting & Safe-Conduct Discount Terms
    const uw = buildTychoUnderwritingTermsAdvisor({});
    expect(uw.status).toBe("underwriting_terms_ready");
    expect(uw.basePremiumPermille).toBe(10);
    expect(uw.safeConductDiscountPermille).toBe(100);
    expect(uw.maxPayoutPermille).toBe(800);
    expect(uw.launchClaimDelayIcHours).toBe(24);
    expect(uw.maxTermIcDays).toBe(90);
    expect(uw.maxClaimDelayIcDays).toBe(30);
    expect(uw.policyMaxBytes).toBe(81920);
    expect(uw.liabilityReservedBeforeIncome).toBe(true);
    expect(uw.capturedTermsImmutable).toBe(true);
    expect(uw.rules).toHaveLength(3);
    expect(uw.checkShipCommand).toBe("+ship");
    expect(uw.checkMindsCommand).toBe("+minds");
    expect(uw.checkCoopCommand).toBe("+coop");
  });

  it("Wave RP: computes surface mining cycle yields/blind room and space magazine whole-unit rearm rules", () => {
    // 1. Surface Ore Extraction Cycles, Blind Room & Pocket Cursor
    const mine = buildSurfaceMiningCyclesAdvisor({});
    expect(mine.status).toBe("surface_mining_cycles_ready");
    expect(mine.mk1LeanYieldT).toBe(1);
    expect(mine.mk1FairYieldT).toBe(2);
    expect(mine.mk1RichYieldT).toBe(3);
    expect(mine.mk1BlindCoreRoomT).toBe(3);
    expect(mine.maxPocketTonnes).toBe(24);
    expect(mine.maxCursorRows).toBe(64);
    expect(mine.maxPocketNumber).toBe(1024);
    expect(mine.runEndPrecedenceCount).toBe(8);
    expect(mine.rockMultipliesCycleTime).toBe(true);
    expect(mine.workedOutDepositRerolls).toBe(true);
    expect(mine.rules).toHaveLength(3);
    expect(mine.checkTvCommand).toBe("+tv");
    expect(mine.checkGroundChartCommand).toBe("+chart/ground");
    expect(mine.checkSurveyCommand).toBe("+survey");

    // 2. Space Ship Magazine Rearm Rounding & Hold-Before-Stores Split
    const rearm = buildSpaceMagazineRearmAdvisor({});
    expect(rearm.status).toBe("space_rearm_rules_ready");
    expect(rearm.ammoFamilyCount).toBe(3);
    expect(rearm.pdBoxRounds).toBe(500);
    expect(rearm.spaceRearmWholeUnitsOnly).toBe(true);
    expect(rearm.drawsHoldBeforeWorkshopStores).toBe(true);
    expect(rearm.groundRearmRoundsUpUnit).toBe(true);
    expect(rearm.shortfallEscrowedAtCatalogPrice).toBe(true);
    expect(rearm.rules).toHaveLength(3);
    expect(rearm.checkBayCommand).toBe("+bay ship");
    expect(rearm.checkBayQuoteCommand).toBe("+bay/quote ship");
    expect(rearm.checkMarketCommand).toBe("+market");
  });

  it("Wave RQ: computes port intake drip / lapsed-hold release and co-op proceeds margin share rules", () => {
    // 1. Port Stock Clerk Intake Drip & Lapsed-Hold Release Rules
    const drip = buildPortIntakeDripAndHoldReleaseAdvisor({});
    expect(drip.status).toBe("port_intake_drip_ready");
    expect(drip.maxClerkRows).toBe(64);
    expect(drip.maxStockAttemptsPerBoot).toBe(3);
    expect(drip.maxDripsPerIcDay).toBe(1);
    expect(drip.maxBankedDripsAtCap).toBe(1);
    expect(drip.maxReleasingInFlight).toBe(64);
    expect(drip.releaseGraceFires).toBe(24);
    expect(drip.releaseWatchFires).toBe(240);
    expect(drip.lapsedHoldReleasedAsVaultOwner).toBe(true);
    expect(drip.downtimeAccruesAtMostOneDrip).toBe(true);
    expect(drip.rules).toHaveLength(3);
    expect(drip.checkMarketCommand).toBe("+market");
    expect(drip.checkVendorsCommand).toBe("+market/vendors");
    expect(drip.checkOreDepthCommand).toBe("+market/depth tacsim:metal_ore");

    // 2. Co-op Trading Margin Share & Reference Fallback Rules
    const share = buildCoopProceedsShareRulesAdvisor({});
    expect(share.status).toBe("coop_proceeds_share_ready");
    expect(share.defaultSharePermille).toBe(250);
    expect(share.kirkwoodHoldSharePermille).toBe(300);
    expect(share.referenceTiersCount).toBe(3);
    expect(share.floorRoundsInPilotFavor).toBe(true);
    expect(share.zeroShareAtOrBelowReference).toBe(true);
    expect(share.orgAskOfCharteredHoldRefused).toBe(true);
    expect(share.graduatedEnrollmentFoldsZeroShare).toBe(true);
    expect(share.buyoutPriceFrozenAtEnrollment).toBe(true);
    expect(share.rules).toHaveLength(3);
    expect(share.checkCoopCommand).toBe("+coop");
    expect(share.checkMarketCommand).toBe("+market");
    expect(share.checkShipCommand).toBe("+ship");
  });

  it("Wave RR: computes house storefront consumption faucet and passenger purse escrow rules", () => {
    // 1. House Storefront Consumption & Export Faucet Inflow
    const consume = buildNpcConsumptionAndExportFaucetAdvisor({});
    expect(consume.status).toBe("npc_consumption_faucet_ready");
    expect(consume.maxRecentActsRetained).toBe(16);
    expect(consume.maxActsPerRowPerIcDay).toBe(1);
    expect(consume.consumeIdMaxBytes).toBe(1024);
    expect(consume.shrinksStandingAskFirstForAskBackedGoods).toBe(true);
    expect(consume.exportFaucetPaysOnlyAsGoodsConsumed).toBe(true);
    expect(consume.auditTalliedInMatterCensus).toBe(true);
    expect(consume.rules).toHaveLength(3);
    expect(consume.checkMarketCommand).toBe("+market");
    expect(consume.checkVendorsCommand).toBe("+market/vendors");
    expect(consume.checkProvisionsDepthCommand).toBe("+market/depth tacsim:provisions");

    // 2. Passenger Purse Funding & Bilateral Fare Escrow
    const purse = buildPassengerPurseAndEscrowAdvisor({});
    expect(purse.status).toBe("passenger_escrow_rules_ready");
    expect(purse.lifetimeFundingObligationsPerKey).toBe(1);
    expect(purse.maxFundingCatchUpPeriods).toBe(1);
    expect(purse.creditOverdraftForbidden).toBe(true);
    expect(purse.exactBilateralEscrowOnArrival).toBe(true);
    expect(purse.noModelActionMovesCreditsDirectly).toBe(true);
    expect(purse.rules).toHaveLength(3);
    expect(purse.checkPassageCommand).toBe("+passage");
    expect(purse.checkShipCommand).toBe("+ship");
    expect(purse.checkChartCommand).toBe("+chart");
  });

  it("Wave RS: computes hauling house dispatch buffers and daily bulletin / cost basis / job board rules", () => {
    // 1. Hauling House Dispatch, Fuel Buffer & Interdiction
    const hauler = buildHaulerHouseDispatchRulesAdvisor({});
    expect(hauler.status).toBe("hauler_house_dispatch_ready");
    expect(hauler.fuelMarginPermille).toBe(1250);
    expect(hauler.purseFundPermille).toBe(1200);
    expect(hauler.maxWaitNoteBytes).toBe(480);
    expect(hauler.interdictableUnderWay).toBe(true);
    expect(hauler.lostHullNeverReSeeded).toBe(true);
    expect(hauler.carriesUntakenHouseHauls).toBe(true);
    expect(hauler.rules).toHaveLength(3);
    expect(hauler.checkMarketCommand).toBe("+market");
    expect(hauler.checkVendorsCommand).toBe("+market/vendors");
    expect(hauler.checkChartCommand).toBe("+chart");

    // 2. Daily Market Bulletin, Per-Vault Cost Basis & Port Jobs Board
    const bull = buildBulletinCostBasisAndJobsAdvisor({});
    expect(bull.status).toBe("bulletin_cost_basis_ready");
    expect(bull.maxBulletinEntries).toBe(512);
    expect(bull.maxCostBasisEntries).toBe(2048);
    expect(bull.portJobFeedFamilies).toBe(6);
    expect(bull.excludesPrivateHiddenAndForbidden).toBe(true);
    expect(bull.costBasisUsesWeightedAverage).toBe(true);
    expect(bull.bulletinPublishedOncePerIcDay).toBe(true);
    expect(bull.rules).toHaveLength(3);
    expect(bull.checkMarketCommand).toBe("+market");
    expect(bull.checkShipCommand).toBe("+ship");
    expect(bull.checkPassageCommand).toBe("+passage");
  });

  it("Wave RT: computes surface fill plan bounds and rig drive planner terrain/home reserve rules", () => {
    // 1. Automated Surface Fill Plan Bounds & Idle Park Recovery
    const fp = buildSurfaceFillPlanBoundsAdvisor({});
    expect(fp.status).toBe("surface_fill_plan_ready");
    expect(fp.planBoundIcHours).toBe(288);
    expect(fp.idleParkIcHours).toBe(24);
    expect(fp.maxPlanAddresses).toBe(16);
    expect(fp.maxPlanSteps).toBe(64);
    expect(fp.maxPlanNotes).toBe(8);
    expect(fp.planWaitCacheIcSecs).toBe(300);
    expect(fp.maxAwaitIcHours).toBe(288);
    expect(fp.maxBlockPassedPockets).toBe(256);
    expect(fp.truthStaysServerSide).toBe(true);
    expect(fp.rules).toHaveLength(3);
    expect(fp.checkTvCommand).toBe("+tv");
    expect(fp.checkGroundChartCommand).toBe("+chart/ground");
    expect(fp.checkSurveyCommand).toBe("+survey");

    // 2. Surface Rig Drive Planner, Terrain Costs & Return-Home Reserve
    const drv = buildSurfaceDrivePlannerRulesAdvisor({});
    expect(drv.status).toBe("surface_drive_planner_ready");
    expect(drv.shippedAStarBudgetCells).toBe(65536);
    expect(drv.maxBearingMeters256).toBe(3620);
    expect(drv.maxLegWaypoints).toBe(32);
    expect(drv.trackedRegolithCostPct).toBe(150);
    expect(drv.trackedIceCostPct).toBe(200);
    expect(drv.trackedRockCostPct).toBe(300);
    expect(drv.trackedSlopeLimitPct).toBe(45);
    expect(drv.homeBoundSafetyFactor).toBe(2);
    expect(drv.featuresDoNotBlockMovement).toBe(true);
    expect(drv.rules).toHaveLength(3);
    expect(drv.checkTvCommand).toBe("+tv");
    expect(drv.checkGroundChartCommand).toBe("+chart/ground");
    expect(drv.checkShipCommand).toBe("+ship");
  });

  it("Wave RU: computes detachment launch preflight and contracted crew sortie seating rules", () => {
    // 1. Detachment Launch Preflight & Carrier Clearance Guards
    const pre = buildDetachmentPreflightRulesAdvisor({});
    expect(pre.status).toBe("detachment_preflight_ready");
    expect(pre.requiredPreLaunchChecksCount).toBe(4);
    expect(pre.observationsOnlyNoCachedPermit).toBe(true);
    expect(pre.requiresOrganizerAboardCarrier).toBe(true);
    expect(pre.departureClearanceBlocksSurfaceLaunch).toBe(true);
    expect(pre.requiresLiveUnitAndPersonReservations).toBe(true);
    expect(pre.rules).toHaveLength(3);
    expect(pre.checkPlansCommand).toBe("+sortie/plans");
    expect(pre.checkCrewCommand).toBe("+sortie/crew");
    expect(pre.checkShipCommand).toBe("+ship");

    // 2. Contracted Crew Sortie Seating & Armed-Console Combat Gate
    const seat = buildSortieSeatingAndConsoleRulesAdvisor({});
    expect(seat.status).toBe("sortie_seating_rules_ready");
    expect(seat.combatDutyRequiredForFireConsole).toBe(true);
    expect(seat.refusesCrossUnitOrphanedBillets).toBe(true);
    expect(seat.playersTakeOwnStations).toBe(true);
    expect(seat.requiresExactlyOneHelmConsoleInBay).toBe(true);
    expect(seat.openFlightBlocksLeavingOrReseating).toBe(true);
    expect(seat.rules).toHaveLength(3);
    expect(seat.checkCrewCommand).toBe("+sortie/crew");
    expect(seat.checkPlansCommand).toBe("+sortie/plans");
    expect(seat.checkTvCommand).toBe("+tv");
  });

  it("Wave RV: computes arena linkdead catch-up baseline and squad order watch tombstone rules", () => {
    // 1. Arena Linkdead Catch-Up Report & Reclaim Baseline
    const catchup = buildArenaCatchupReportRulesAdvisor({});
    expect(catchup.status).toBe("arena_catchup_rules_ready");
    expect(catchup.linkdeadGraceSecs).toBe(300);
    expect(catchup.maxCatchupContactsPerList).toBe(12);
    expect(catchup.maxCatchupSections).toBe(6);
    expect(catchup.maxCatchupWeapons).toBe(6);
    expect(catchup.baselineCapturedOnFirstDrop).toBe(true);
    expect(catchup.measuredBeforeReclaimPulseMotion).toBe(true);
    expect(catchup.excludedFromMatchStateHash).toBe(true);
    expect(catchup.rules).toHaveLength(3);
    expect(catchup.checkCrewCommand).toBe("+sortie/crew");
    expect(catchup.checkMindsCommand).toBe("+minds");
    expect(catchup.checkTvCommand).toBe("+tv");

    // 2. Squad Order Watch Attribution & Snapshot Recovery Tombstones
    const watch = buildOrderWatchAttributionRulesAdvisor({});
    expect(watch.status).toBe("order_watch_rules_ready");
    expect(watch.trackedOrderObjectiveCount).toBe(6);
    expect(watch.tombstoneBlocksSupersededOrders).toBe(true);
    expect(watch.sha256RequestIdentity).toBe(true);
    expect(watch.recordOnlyNotCommandAuthority).toBe(true);
    expect(watch.boundedPairsRejectOverflow).toBe(true);
    expect(watch.rules).toHaveLength(3);
    expect(watch.checkPlansCommand).toBe("+sortie/plans");
    expect(watch.checkMindsCommand).toBe("+minds");
    expect(watch.checkCrewCommand).toBe("+sortie/crew");
  });

  it("Wave RW: computes mind profile rule authoring bounds and Registry fine / in-place core seizure terms", () => {
    // 1. Mind Profile Rule Authoring Grammar & Retirement Gate
    const auth = buildMindAuthorRulesAndRetirementAdvisor({});
    expect(auth.status).toBe("mind_author_rules_ready");
    expect(auth.maxRuleAsciiBytes).toBe(1024);
    expect(auth.maxRuleAndTerms).toBe(4);
    expect(auth.maxHitWithinSecs).toBe(300);
    expect(auth.maxHostilesThreshold).toBe(24);
    expect(auth.orderKindCount).toBe(7);
    expect(auth.symbolicAllUntilCheckout).toBe(true);
    expect(auth.markedRetirementBlocksFallback).toBe(true);
    expect(auth.rules).toHaveLength(3);
    expect(auth.checkMindsCommand).toBe("+minds");
    expect(auth.checkCoreCommand).toBe("+core");
    expect(auth.checkShipCommand).toBe("+ship");

    // 2. Registry Mind Fines & In-Place Core Seizure / Forfeit Rules
    const fine = buildRegistryFineAndSeizureRulesAdvisor({});
    expect(fine.status).toBe("registry_fine_seizure_ready");
    expect(fine.maxFineRecordBytes).toBe(2048);
    expect(fine.finesProcessedPerTick).toBe(32);
    expect(fine.fineAttachesToInspectedHolder).toBe(true);
    expect(fine.seizureImpoundsCoreInPlace).toBe(true);
    expect(fine.forfeitTransfersTitleAfterHold).toBe(true);
    expect(fine.rules).toHaveLength(3);
    expect(fine.checkCoreCommand).toBe("+core");
    expect(fine.checkMindsCommand).toBe("+minds");
    expect(fine.checkShipCommand).toBe("+ship");
  });

  it("Wave RX: computes mind kernel op fee schedule and Occator finite survey commission terms", () => {
    // 1. Mind Sandbox Kernel Operation Fee Schedule
    const fees = buildMindKernelFeeScheduleAdvisor({});
    expect(fees.status).toBe("mind_kernel_fees_ready");
    expect(fees.feeThinkSetup).toBe(20);
    expect(fees.feeReadPlot).toBe(1);
    expect(fees.feeHealthOrRangesOrRand).toBe(2);
    expect(fees.feeHostileBase).toBe(4);
    expect(fees.feeHostilePerRow).toBe(3);
    expect(fees.feeTerrainOrSpot).toBe(4);
    expect(fees.feeLineToTrace).toBe(20);
    expect(fees.feeNavPicker).toBe(30);
    expect(fees.maxTerrainReadsPerThink).toBe(16);
    expect(fees.gettersAndStationsFree).toBe(true);
    expect(fees.rules).toHaveLength(3);
    expect(fees.checkMindsCommand).toBe("+minds");
    expect(fees.checkCoreCommand).toBe("+core");
    expect(fees.checkPlansCommand).toBe("+sortie/plans");

    // 2. Occator Finite Survey Commission Board Terms
    const surv = buildOccatorSurveyBoardTermsAdvisor({});
    expect(surv.status).toBe("occator_survey_board_ready");
    expect(surv.shippedOfferCount).toBe(4);
    expect(surv.pocketsPerCommission).toBe(256);
    expect(surv.rewardMajorCredits).toBe(500);
    expect(surv.termIcDays).toBe(28);
    expect(surv.settlementGraceIcDays).toBe(1);
    expect(surv.occatorStandingGain).toBe(10);
    expect(surv.maxConcurrentPerAccount).toBe(1);
    expect(surv.workMustStartAfterAcceptance).toBe(true);
    expect(surv.paidOfferNeverReopens).toBe(true);
    expect(surv.rules).toHaveLength(3);
    expect(surv.checkSurveyCommand).toBe("+survey");
    expect(surv.checkGroundChartCommand).toBe("+chart/ground");
    expect(surv.checkTvCommand).toBe("+tv");
  });

  it("Wave RY: computes orbital asteroid field mining and Kirkwood customs picket triad rules", () => {
    // 1. Orbital Asteroid Field Mining, Velocity Match & Thermal Bloom
    const mine = buildSpaceAsteroidMiningRulesAdvisor({});
    expect(mine.status).toBe("space_asteroid_mining_ready");
    expect(mine.clusterCount).toBe(4);
    expect(mine.maxMatchRangeMeters).toBe(2000);
    expect(mine.maxMatchSpeedMmps).toBe(5000);
    expect(mine.laserCycleIcSecs).toBe(60);
    expect(mine.laserCycleYieldT).toBe(4);
    expect(mine.laserBaseHeat).toBe(6);
    expect(mine.frontierLaserBloomHeat).toBe(18);
    expect(mine.maxCollectorDronesPerDrayP).toBe(4);
    expect(mine.drayPHoldCapacityT).toBe(86);
    expect(mine.rules).toHaveLength(3);
    expect(mine.checkShipCommand).toBe("+ship");
    expect(mine.checkChartCommand).toBe("+chart");
    expect(mine.checkMarketCommand).toBe("+market");

    // 2. Kirkwood Customs Picket Triad, Heave-To & Contraband Fine
    const picket = buildKirkwoodPicketTriadRulesAdvisor({});
    expect(picket.status).toBe("kirkwood_picket_triad_ready");
    expect(picket.partyCount).toBe(3);
    expect(picket.corvetteStandoffMeters).toBe(6000);
    expect(picket.heaveToRelVelMmps).toBe(10000);
    expect(picket.picketRunBoundaryMeters).toBe(35000);
    expect(picket.raiderAmbushRangeMeters).toBe(120000);
    expect(picket.contrabandFineMajorPerT).toBe(500);
    expect(picket.contrabandFineMinMajor).toBe(1000);
    expect(picket.lightLaggedRadioHail).toBe(true);
    expect(picket.rules).toHaveLength(3);
    expect(picket.checkChartCommand).toBe("+chart");
    expect(picket.checkShipCommand).toBe("+ship");
    expect(picket.checkStrategicOreCommand).toBe("+market/depth tacsim:strategic_ore");
  });

  it("Wave RZ: computes works/yard contract limits and port facility capability rules", () => {
    // 1. Works & Yard Order Contracts, Storage Grace & Cancel Cutoff
    const works = buildWorksOrderContractRulesAdvisor({});
    expect(works.status).toBe("works_contract_ready");
    expect(works.maxOpenContractsPerActor).toBe(16);
    expect(works.maxBillLines).toBe(10);
    expect(works.maxMoveLots).toBe(32);
    expect(works.storageGraceIcDays).toBe(28);
    expect(works.cancelCutoffPct).toBe(50);
    expect(works.bookingFeeSlotDays).toBe(1);
    expect(works.supportsBatchDeliverAll).toBe(true);
    expect(works.rules).toHaveLength(3);
    expect(works.checkWorksCommand).toBe("+works");
    expect(works.checkYardCommand).toBe("+yard");
    expect(works.checkMarketCommand).toBe("+market");

    // 2. Port Industrial Plant Ownership, Refinery Mill & Heavy Yard Capabilities
    const fac = buildPortFacilityCapabilitiesAdvisor({});
    expect(fac.status).toBe("yard_plant_ready");
    expect(fac.facilityBlockTypesCount).toBe(3);
    expect(fac.refineryBookableSlots).toBe(1);
    expect(fac.ceresBuildsLightHullsOnly).toBe(true);
    expect(fac.stickneyHoldsHeavyYardCapability).toBe(true);
    expect(fac.ownerHeldSalePreservesBuyerTerms).toBe(true);
    expect(fac.rules).toHaveLength(3);
    expect(fac.checkYardCommand).toBe("+yard");
    expect(fac.checkWorksCommand).toBe("+works");
    expect(fac.checkShipCommand).toBe("+ship");
  });

  it("Wave SA: computes collector drone sortie standoff/endurance and space linkdead backup mind rules", () => {
    // 1. Autonomous Collector Drone Sortie Bubble, Standoff & Endurance
    const drone = buildCollectorDroneSortieRulesAdvisor({});
    expect(drone.status).toBe("collector_sortie_ready");
    expect(drone.droneHoldTonnes).toBe(4);
    expect(drone.collectorReachMeters).toBe(150);
    expect(drone.droneBayRangeMeters).toBe(60);
    expect(drone.droneLaunchStandoffMeters).toBe(250);
    expect(drone.droneStepWallMs).toBe(1000);
    expect(drone.droneEnduranceSteps).toBe(240);
    expect(drone.unlandedOreNeverDebitsDeposit).toBe(true);
    expect(drone.rules).toHaveLength(3);
    expect(drone.checkShipCommand).toBe("+ship");
    expect(drone.checkChartCommand).toBe("+chart");
    expect(drone.checkMindsCommand).toBe("+minds");

    // 2. Space Linkdead Backup Mind Seat, 3-Tier Fallback & Absent Postures
    const backup = buildSpaceBackupMindSeatRulesAdvisor({});
    expect(backup.status).toBe("space_backup_mind_ready");
    expect(backup.mindFallbackTiersCount).toBe(3);
    expect(backup.returnRetryWallSecs).toBe(60);
    expect(backup.absentPostureCount).toBe(3);
    expect(backup.sealedMindHasNoFireChannel).toBe(true);
    expect(backup.alwaysCompliesWithCustomsStops).toBe(true);
    expect(backup.guardDowngradesWhenUnarmedOrDisabled).toBe(true);
    expect(backup.rules).toHaveLength(3);
    expect(backup.checkShipCommand).toBe("+ship");
    expect(backup.checkMindsCommand).toBe("+minds");
    expect(backup.checkCoreCommand).toBe("+core");
  });

  it("Wave SB: computes synodic reach bid premium formula and voyage clearance/launch arm rules", () => {
    // 1. Synodic Reach Demand-Side Bid Premium Formula
    const reach = buildSynodicReachBidPremiumAdvisor({});
    expect(reach.status).toBe("synodic_reach_premium_ready");
    expect(reach.defaultSlopePermille).toBe(300);
    expect(reach.defaultCapPermille).toBe(500);
    expect(reach.maxScanIcDays).toBe(2000);
    expect(reach.maxScanSamples).toBe(400);
    expect(reach.floorRoundedMajorUnits).toBe(true);
    expect(reach.repricesOnBidExpiryNotLive).toBe(true);
    expect(reach.rules).toHaveLength(3);
    expect(reach.checkMarketCommand).toBe("+market");
    expect(reach.checkChartCommand).toBe("+chart");
    expect(reach.checkShipPlanCommand).toBe("+ship/plan ceres");

    // 2. Sailing Clearance, Launch Grace & Pending-Goods Hold Lock
    const voy = buildVoyageClearanceAndLaunchRulesAdvisor({});
    expect(voy.status).toBe("voyage_clearance_ready");
    expect(voy.launchGraceFires).toBe(24);
    expect(voy.launchWatchFires).toBe(24);
    expect(voy.planIsWriteNothingDryRun).toBe(true);
    expect(voy.undockChecksAllRefusalsBeforeWrite).toBe(true);
    expect(voy.pendingOrLeavingGoodsBlockUndock).toBe(true);
    expect(voy.burnSequenceNeverReused).toBe(true);
    expect(voy.rules).toHaveLength(3);
    expect(voy.checkShipCommand).toBe("+ship");
    expect(voy.checkShipPlanCommand).toBe("+ship/plan ceres");
    expect(voy.checkChartCommand).toBe("+chart");
  });

  it("Wave SC: computes recovery house wreck sweep thresholds and restored-hull resale rules", () => {
    // 1. Recovery House Abandoned-Wreck Sweep & Restore-vs-Scrap Assessment
    const sweep = buildRecoveryHouseSweepRulesAdvisor({});
    expect(sweep.status).toBe("house_sweep_rules_ready");
    expect(sweep.sweepDelayIcDays).toBe(56);
    expect(sweep.claimConsentSilenceIcDays).toBe(28);
    expect(sweep.claimRefusalCooldownIcDays).toBe(28);
    expect(sweep.resaleMarginPermille).toBe(200);
    expect(sweep.ownerlessWreckTitledBeforeTow).toBe(true);
    expect(sweep.rules).toHaveLength(3);
    expect(sweep.checkSalvageCommand).toBe("+salvage");
    expect(sweep.checkGroundChartCommand).toBe("+chart/ground");
    expect(sweep.checkBayCommand).toBe("+bay ship");

    // 2. Recovery House Restored-Hull Resale & Anti-Spoof Contract Rules
    const sale = buildRecoveryHouseResaleRulesAdvisor({});
    expect(sale.status).toBe("house_resale_rules_ready");
    expect(sale.saleWindowSecs).toBe(3600);
    expect(sale.pricedAtDesignReference).toBe(true);
    expect(sale.houseOfficersBlockedFromSelfBuy).toBe(true);
    expect(sale.pendingMatchedByContractShapeNotName).toBe(true);
    expect(sale.staysBerthedUntilStowed).toBe(true);
    expect(sale.rules).toHaveLength(3);
    expect(sale.checkSalvageCommand).toBe("+salvage");
    expect(sale.checkBayCommand).toBe("+bay ship");
    expect(sale.checkMarketCommand).toBe("+market");
  });

  it("Wave SD: computes ship-aboard filed mind sealing locks and Occator rig loan capabilities", () => {
    // 1. Ship-Aboard Filed Mind Sealing, Claim Epoch & Refit Hold
    const seal = buildShipMindSealRulesAdvisor({});
    expect(seal.status).toBe("hull_mind_claim_ready");
    expect(seal.maxOpenClaimTries).toBe(5);
    expect(seal.requiresBerthAndFiledLicense).toBe(true);
    expect(seal.sealedMindHoldsSeatUntilPortDock).toBe(true);
    expect(seal.blocksRefitStripScrapWhileSealed).toBe(true);
    expect(seal.autoVoidsOnCoreOrTitleChange).toBe(true);
    expect(seal.rules).toHaveLength(3);
    expect(seal.checkShipCommand).toBe("+ship");
    expect(seal.checkMindsCommand).toBe("+minds");
    expect(seal.checkCoreCommand).toBe("+core");

    // 2. Occator Leased Rig Operational Capability Grants
    const loan = buildRigLoanCapabilitiesAdvisor({});
    expect(loan.status).toBe("rig_loan_caps_ready");
    expect(loan.leasedCapabilityCount).toBe(4);
    expect(loan.leaseConsentAloneNotPermission).toBe(true);
    expect(loan.delegableLessorRootGrants).toBe(true);
    expect(loan.revokedGrantsNeverAutoRepaired).toBe(true);
    expect(loan.rules).toHaveLength(3);
    expect(loan.checkTvCommand).toBe("+tv");
    expect(loan.checkCrewCommand).toBe("+sortie/crew");
    expect(loan.checkCoopCommand).toBe("+coop");
  });

  it("Wave SE: computes matter census conservation terms and storefront haul ask squaring rules", () => {
    // 1. Economy Conservation-of-Matter Census & Kilogram Ledger
    const census = buildMatterCensusConservationAdvisor({});
    expect(census.status).toBe("matter_census_ready");
    expect(census.chainBulkGoodsCount).toBe(9);
    expect(census.extraCountedBulkCount).toBe(2);
    expect(census.sourceTermsCount).toBe(5);
    expect(census.holdingAndSinkTermsCount).toBe(14);
    expect(census.scanPageSize).toBe(256);
    expect(census.maxScanPages).toBe(4096);
    expect(census.zeroDriftWindowInvariant).toBe(true);
    expect(census.rules).toHaveLength(3);
    expect(census.checkMarketCommand).toBe("+market");
    expect(census.checkWorksCommand).toBe("+works");
    expect(census.checkYardCommand).toBe("+yard");

    // 2. Organization Haul Storefront Ask Squaring & Listing Floor
    const sq = buildStorefrontHaulSquaringAdvisor({});
    expect(sq.status).toBe("haul_square_ready");
    expect(sq.minStandingListingUnits).toBe(1);
    expect(sq.squaredInSameOutboxAsListing).toBe(true);
    expect(sq.waitsForUnsettledDrawQuotes).toBe(true);
    expect(sq.adjustsBothLoadAndDeliveryLegs).toBe(true);
    expect(sq.rules).toHaveLength(3);
    expect(sq.checkMarketCommand).toBe("+market");
    expect(sq.checkVendorsCommand).toBe("+market/vendors");
    expect(sq.checkShipCommand).toBe("+ship");
  });

  it("Wave SF: computes ship room gauge truncation rules and public berth traffic / wallet semantics", () => {
    // 1. Ship Room Gauges, Compartment Words & Truncated Capacity Display
    const gauges = buildShipRoomGaugesRulesAdvisor({});
    expect(gauges.status).toBe("ship_gauges_ready");
    expect(gauges.namedRoomInstrumentsCount).toBe(5);
    expect(gauges.namedCompartmentCount).toBe(3);
    expect(gauges.truncatesNeverRoundsUp).toBe(true);
    expect(gauges.darkReadOnCapacityError).toBe(true);
    expect(gauges.fullFlagsEveryBindingMeasure).toBe(true);
    expect(gauges.rules).toHaveLength(3);
    expect(gauges.checkShipCommand).toBe("+ship");
    expect(gauges.checkShipPlanCommand).toBe("+ship/plan ceres");
    expect(gauges.checkMarketCommand).toBe("+market");

    // 2. Public Berth/Departure Boards & Pilot Wallet Read Semantics
    const pub = buildPublicTrafficAndWalletRulesAdvisor({});
    expect(pub.status).toBe("public_traffic_wallet_ready");
    expect(pub.walletFieldsCount).toBe(3);
    expect(pub.onlyActiveHeadDeparturePublic).toBe(true);
    expect(pub.hiddenOrgShownAsPrivateRegistry).toBe(true);
    expect(pub.creditReadsAnywhereNoDebtColumn).toBe(true);
    expect(pub.rules).toHaveLength(3);
    expect(pub.checkCreditCommand).toBe("+credit");
    expect(pub.checkShipCommand).toBe("+ship");
    expect(pub.checkChartCommand).toBe("+chart");
  });

  it("Wave SG: computes hull design bill derivation and departure burn atomic matter-first rules", () => {
    // 1. Hull Design Bill Derivation, 30‰ Waste & Stock Core Module
    const bill = buildHullDesignBillRulesAdvisor({});
    expect(bill.status).toBe("hull_design_bill_ready");
    expect(bill.workUnitsPerYardDay).toBe(24);
    expect(bill.declaredWastePermille).toBe(30);
    expect(bill.tonnesPerYardDay).toBe(20);
    expect(bill.minYardDays).toBe(2);
    expect(bill.stockCoreBilledAsPartModule).toBe(true);
    expect(bill.derivedFromCatalogNeverDrifts).toBe(true);
    expect(bill.rules).toHaveLength(3);
    expect(bill.checkYardCommand).toBe("+yard");
    expect(bill.checkWorksCommand).toBe("+works");
    expect(bill.checkMarketCommand).toBe("+market");

    // 2. Departure Burn Atomic Matter-First Bundle Rules
    const burn = buildDepartureBurnBundleRulesAdvisor({});
    expect(burn.status).toBe("departure_burn_bundle_ready");
    expect(burn.propellantKgPerUnit).toBe(1000);
    expect(burn.recomputesPayloadAndBurnServerSide).toBe(true);
    expect(burn.clientCannotInjectPassageSeconds).toBe(true);
    expect(burn.matterDebitedBeforeTicketInsert).toBe(true);
    expect(burn.rules).toHaveLength(3);
    expect(burn.checkShipCommand).toBe("+ship");
    expect(burn.checkShipPlanCommand).toBe("+ship/plan ceres");
    expect(burn.checkChartCommand).toBe("+chart");
  });

  it("Wave SH: computes public station desk affiliation rules and vendor storefront vault grants", () => {
    // 1. Public Station Desk Affiliations & Survey Factor Attribution
    const desk = buildPublicDeskAffiliationsAdvisor({});
    expect(desk.status).toBe("public_desk_affiliations_ready");
    expect(desk.authoredCeresServiceRepsCount).toBe(2);
    expect(desk.oneTimeMarkerSurvivesStaffEdits).toBe(true);
    expect(desk.priorExplicitStaffAffiliationWins).toBe(true);
    expect(desk.onlyNamedSurveyFactorLearnsCompletion).toBe(true);
    expect(desk.rules).toHaveLength(3);
    expect(desk.checkSurveyCommand).toBe("+survey");
    expect(desk.checkCoopCommand).toBe("+coop");
    expect(desk.checkVendorsCommand).toBe("+market/vendors");

    // 2. Port Vendor Storefront Vaults & Direct Clerk Withdraw Grants
    const vault = buildVendorStorefrontVaultRulesAdvisor({});
    expect(vault.status).toBe("vendor_storefront_vaults_ready");
    expect(vault.catalogPacksLoadedOnApplyCount).toBe(4);
    expect(vault.clerksPerPort).toBe(1);
    expect(vault.directClerkWithdrawNoMembership).toBe(true);
    expect(vault.oneVaultPerBackingContainer).toBe(true);
    expect(vault.applierPostsNoDrawListings).toBe(true);
    expect(vault.rules).toHaveLength(3);
    expect(vault.checkMarketCommand).toBe("+market");
    expect(vault.checkVendorsCommand).toBe("+market/vendors");
    expect(vault.checkWorksCommand).toBe("+works");
  });

  it("Wave SI: computes docked port contraband audit odds and carrier bay vs workshop facility classes", () => {
    // 1. Docked Port Contraband Audit Chances & Standing-Band Rolls
    const audit = buildPortContrabandAuditRulesAdvisor({});
    expect(audit.status).toBe("port_audit_rules_ready");
    expect(audit.trustedChancePermille).toBe(0);
    expect(audit.friendlyChancePermille).toBe(125);
    expect(audit.neutralOrOrgChancePermille).toBe(250);
    expect(audit.unfriendlyChancePermille).toBe(500);
    expect(audit.hostileChancePermille).toBe(1000);
    expect(audit.goodsStayAboardFinedByTonne).toBe(true);
    expect(audit.rollsOncePerDockingKeyedHash).toBe(true);
    expect(audit.rules).toHaveLength(3);
    expect(audit.checkShipCommand).toBe("+ship");
    expect(audit.checkMarketCommand).toBe("+market");
    expect(audit.checkChartCommand).toBe("+chart");

    // 2. Carrier Bay vs Workshop Facility Classes & 7 Repair/Refit Job Kinds
    const bay = buildBayFacilityClassesRulesAdvisor({});
    expect(bay.status).toBe("bay_facility_classes_ready");
    expect(bay.carrierBayTimeFactor).toBe(2);
    expect(bay.totalBayJobKinds).toBe(7);
    expect(bay.carrierBayEligibleKindsCount).toBe(5);
    expect(bay.workshopOnlyKindsCount).toBe(2);
    expect(bay.selectorWordsCount).toBe(6);
    expect(bay.carrierBayDoublesTimeNotCost).toBe(true);
    expect(bay.holdFittedPartCostsZeroCatalogFee).toBe(true);
    expect(bay.rules).toHaveLength(3);
    expect(bay.checkBayCommand).toBe("+bay ship");
    expect(bay.checkBayQuoteCommand).toBe("+bay/quote ship");
    expect(bay.checkWorksCommand).toBe("+works");
  });

  it("Wave SJ: computes space combat custody magazine persistence and Kirkwood picket ruling queue rules", () => {
    // 1. Space Combat Custody & Separate Spent-Magazine Persistence
    const custody = buildSpaceCombatCustodyRulesAdvisor({});
    expect(custody.status).toBe("space_custody_rules_ready");
    expect(custody.persistedSubsystemCritsCount).toBe(4);
    expect(custody.persistedWeaponMagazineGroupsCount).toBe(3);
    expect(custody.repairClearsSubsystemsNotMagazines).toBe(true);
    expect(custody.fullMagazinesCarryZeroRecordBytes).toBe(true);
    expect(custody.spaceSalvageSharesGroundClaimWindow).toBe(true);
    expect(custody.rules).toHaveLength(3);
    expect(custody.checkBayCommand).toBe("+bay ship");
    expect(custody.checkShipCommand).toBe("+ship");
    expect(custody.checkSalvageCommand).toBe("+salvage");

    // 2. Kirkwood Customs Picket Atomic Ruling & Seizure Queue
    const picket = buildPicketCustomsRulingRulesAdvisor({});
    expect(picket.status).toBe("picket_ruling_rules_ready");
    expect(picket.rulingFindingsCount).toBe(4);
    expect(picket.maxLandedRulingsPerHull).toBe(16);
    expect(picket.maxPendingRulingsWorld).toBe(32);
    expect(picket.retryAfterTicks).toBe(3);
    expect(picket.maxRetryAttempts).toBe(3);
    expect(picket.seizureMovesOreInSameTxn).toBe(true);
    expect(picket.uncollectedFineOrLapseDeniesClearance).toBe(true);
    expect(picket.rules).toHaveLength(3);
    expect(picket.checkShipCommand).toBe("+ship");
    expect(picket.checkChartCommand).toBe("+chart");
    expect(picket.checkMarketCommand).toBe("+market");
  });

  it("Wave SK: computes surface rig mind dispatch sealing and excursion timing/cap rules", () => {
    // 1. Surface Rig Mind Dispatch Sealing & Standard-Doctrine Fallback
    const mind = buildRigMindDispatchRulesAdvisor({});
    expect(mind.status).toBe("rig_mind_dispatch_ready");
    expect(mind.maxMindWordBytes).toBe(96);
    expect(mind.governedCoreRefusesUnfiledDrafts).toBe(true);
    expect(mind.lapsedOrRevokedFallsToRom).toBe(true);
    expect(mind.pendingTransferRefusesSeal).toBe(true);
    expect(mind.checksSeatsAndHullAuthorityAtGo).toBe(true);
    expect(mind.rules).toHaveLength(3);
    expect(mind.checkTvCommand).toBe("+tv");
    expect(mind.checkMindsCommand).toBe("+minds");
    expect(mind.checkCoreCommand).toBe("+core");

    // 2. Surface Rig Excursion Timings, Caps & Lazy Umbilical Charge
    const exc = buildRigExcursionRulesAdvisor({});
    expect(exc.status).toBe("rig_excursion_rules_ready");
    expect(exc.launchAndRecoverIcSecs).toBe(300);
    expect(exc.unloadIcSecs).toBe(600);
    expect(exc.dumpIcSecs).toBe(0);
    expect(exc.maxExcursionsPerOperator).toBe(4);
    expect(exc.maxExcursionsWorld).toBe(1024);
    expect(exc.closedActKindsCount).toBe(8);
    expect(exc.maxLegWaypointsStandard).toBe(32);
    expect(exc.maxLegWaypointsWide).toBe(64);
    expect(exc.maxTvLogLines).toBe(16);
    expect(exc.fivePercentReserveRecoverExempt).toBe(true);
    expect(exc.rules).toHaveLength(3);
    expect(exc.checkTvCommand).toBe("+tv");
    expect(exc.checkGroundChartCommand).toBe("+chart/ground");
    expect(exc.checkCrewCommand).toBe("+sortie/crew");
  });

  it("Wave SL: computes Kirkwood transit duty valuation/grace rules and site opening deposit/spoil rules", () => {
    // 1. Kirkwood Transit Duty Valuation, Pinned Terms & 28-Day Grace
    const duty = buildKirkwoodTransitDutyRulesAdvisor({});
    expect(duty.status).toBe("transit_duty_rules_ready");
    expect(duty.dutyGraceIcDays).toBe(28);
    expect(duty.strategicOreCatalogMajor).toBe(600);
    expect(duty.debitPriorityTiersCount).toBe(3);
    expect(duty.termsPinnedAtPassageFiling).toBe(true);
    expect(duty.lawfulCargoNeverSeizedForDuty).toBe(true);
    expect(duty.rules).toHaveLength(3);
    expect(duty.checkShipPlanCommand).toBe("+ship/plan ceres");
    expect(duty.checkChartCommand).toBe("+chart");
    expect(duty.checkMarketCommand).toBe("+market");

    // 2. Surface Site Opening Plan, 4 Ore Families & Worked-Share Spoil
    const site = buildSiteOpeningSpoilRulesAdvisor({});
    expect(site.status).toBe("site_opening_rules_ready");
    expect(site.maxDepositsPerBlock).toBe(4);
    expect(site.maxDepositsPerSite).toBe(64);
    expect(site.pocketsPerBlockStandard).toBe(256);
    expect(site.pocketsPerBlockWide).toBe(1024);
    expect(site.oreDepositAccessibility).toBe(100);
    expect(site.workedSharePerPocketToSpoil).toBe(true);
    expect(site.uninformativeSurfaceSurveyBand).toBe(true);
    expect(site.rules).toHaveLength(3);
    expect(site.checkGroundChartCommand).toBe("+chart/ground");
    expect(site.checkTvCommand).toBe("+tv");
    expect(site.checkSurveyCommand).toBe("+survey");
  });

  it("Wave SM: computes claim tenure hand-evidence rules and haul-bound escort contract terms", () => {
    // 1. Surface Claim Tenure Hand-Evidence, Work-Floor & Cooling
    const tenure = buildClaimTenureEvidenceRulesAdvisor({});
    expect(tenure.status).toBe("claim_tenure_rules_ready");
    expect(tenure.claimTermIcDays).toBe(168);
    expect(tenure.coolingTermIcDays).toBe(168);
    expect(tenure.contestWindowIcDays).toBe(30);
    expect(tenure.workedFloorTonnes).toBe(50);
    expect(tenure.registrarPaperSuspendTonnes).toBe(100);
    expect(tenure.maxLiveClaimsPerAccount).toBe(2);
    expect(tenure.claimFeeWindowRealSecs).toBe(3600);
    expect(tenure.maxHeardScanRows).toBe(512);
    expect(tenure.automatedPlanEvidenceNeverQualifies).toBe(true);
    expect(tenure.rules).toHaveLength(3);
    expect(tenure.checkGroundChartCommand).toBe("+chart/ground");
    expect(tenure.checkTvCommand).toBe("+tv");
    expect(tenure.checkSurveyCommand).toBe("+survey");

    // 2. Haul-Bound Escort Contracts, Multi-Hop Continuity & 2h Linkdead Cap
    const escort = buildHaulEscortRulesAdvisor({});
    expect(escort.status).toBe("haul_escort_rules_ready");
    expect(escort.acceptAndTermIcDays).toBe(28);
    expect(escort.nearPresencePermille).toBe(900);
    expect(escort.departTogetherIcSecs).toBe(3600);
    expect(escort.launchGraceWallSecs).toBe(60);
    expect(escort.linkdeadGraceCapIcSecs).toBe(7200);
    expect(escort.maxOpenEscortsPerActor).toBe(16);
    expect(escort.maxOpenEscortsGlobal).toBe(512);
    expect(escort.bondThresholdMajorCr).toBe(10000);
    expect(escort.dockedBetweenHopsCountsNeitherTotal).toBe(true);
    expect(escort.rules).toHaveLength(3);
    expect(escort.checkMarketCommand).toBe("+market");
    expect(escort.checkShipCommand).toBe("+ship");
    expect(escort.checkChartCommand).toBe("+chart");
  });

  it("Wave SN: computes absent-player mind posture/leash rules and ground arena motor path budgets", () => {
    // 1. Absent-Player Mind Engagement, 10-Cell Guard Leash & Postures
    const absent = buildAbsentMindPostureRulesAdvisor({});
    expect(absent.status).toBe("absent_mind_rules_ready");
    expect(absent.guardLeashCells).toBe(10);
    expect(absent.postureModesCount).toBe(3);
    expect(absent.neverOpensFireFirst).toBe(true);
    expect(absent.neverMinesOrTradesWhileAbsent).toBe(true);
    expect(absent.seatFireHoldDoesNotBindMind).toBe(true);
    expect(absent.rules).toHaveLength(3);
    expect(absent.checkMindsCommand).toBe("+minds");
    expect(absent.checkCoreCommand).toBe("+core");
    expect(absent.checkBayCommand).toBe("+bay ship");

    // 2. Ground Arena Motor Path Budgets & Obstacle Avoid Memory
    const motor = buildArenaMotorPathRulesAdvisor({});
    expect(motor.status).toBe("arena_motor_rules_ready");
    expect(motor.pathCellsPerWindow).toBe(48128);
    expect(motor.pathCellsPerUnitWindow).toBe(21504);
    expect(motor.pathCellsPerTeamWindow).toBe(24064);
    expect(motor.arriveCells).toBe(1);
    expect(motor.standOffMarginCells).toBe(3);
    expect(motor.steerLookaheadCells).toBe(8);
    expect(motor.avoidMemoryMaxCells).toBe(8);
    expect(motor.avoidMemoryTtlMs).toBe(30000);
    expect(motor.readsZeroContactsOrOtherPoses).toBe(true);
    expect(motor.rules).toHaveLength(3);
    expect(motor.checkBayCommand).toBe("+bay ship");
    expect(motor.checkMindsCommand).toBe("+minds");
    expect(motor.checkTvCommand).toBe("+tv");
  });

  it("Wave SO: computes arena condition slot core ladder/odds law and mind profile seal certificate rules", () => {
    // 1. Ground Arena Condition Slots, Core Capacity (1/2/4/6) & Refuse-Not-Clamp Law
    const slots = buildConditionSlotsLawRulesAdvisor({});
    expect(slots.status).toBe("cond_slot_rules_ready");
    expect(slots.class0Slots).toBe(1);
    expect(slots.class1Slots).toBe(2);
    expect(slots.class2Slots).toBe(4);
    expect(slots.class3Slots).toBe(6);
    expect(slots.maxPredicatesPerRule).toBe(4);
    expect(slots.heldNoticeCooldownMs).toBe(10000);
    expect(slots.refuseNotClampOddsFloor).toBe(true);
    expect(slots.reserveBypassedAnsweringFire).toBe(true);
    expect(slots.rules).toHaveLength(3);
    expect(slots.checkCoreCommand).toBe("+core");
    expect(slots.checkMindsCommand).toBe("+minds");
    expect(slots.checkBayCommand).toBe("+bay ship");

    // 2. Mind Origin Provenance, Filed Certificate Digests & Profile Seal Validation
    const seal = buildProfileSealCertificateRulesAdvisor({});
    expect(seal.status).toBe("profile_seal_rules_ready");
    expect(seal.mindOriginKindsCount).toBe(3);
    expect(seal.certificateDigestFieldsCount).toBe(6);
    expect(seal.maxIdentityWordBytes).toBe(128);
    expect(seal.minimumClassAtLeastDeclared).toBe(true);
    expect(seal.previewAndCheckoutNeverClamp).toBe(true);
    expect(seal.rules).toHaveLength(3);
    expect(seal.checkMindsCommand).toBe("+minds");
    expect(seal.checkCoreCommand).toBe("+core");
    expect(seal.checkShipCommand).toBe("+ship");
  });

  it("Wave SP: computes house hull pool restocking/private ask rules and bay part provenance ledger", () => {
    // 1. House Hull Pool Restocking, Private Ask TTL/Cooldown & Yard Agent Pipeline
    const pool = buildHouseHullPoolRulesAdvisor({});
    expect(pool.status).toBe("house_pool_rules_ready");
    expect(pool.trustFreeDrayFloor).toBe(2);
    expect(pool.ferryMarginPermille).toBe(1250);
    expect(pool.ferryAllowanceTonnes).toBe(120);
    expect(pool.passageAllowanceIcDays).toBe(4);
    expect(pool.playerPrivateAskTtlSecs).toBe(600);
    expect(pool.maxHouseOrdersConcurrent).toBe(8);
    expect(pool.orderPipelinePhasesCount).toBe(7);
    expect(pool.houseFundHandsOverAtYardNoFerry).toBe(true);
    expect(pool.rules).toHaveLength(3);
    expect(pool.checkYardCommand).toBe("+yard");
    expect(pool.checkCoopCommand).toBe("+coop");
    expect(pool.checkWorksCommand).toBe("+works");

    // 2. Bay Work Inventory Ledger & Traced Part Provenance Rules
    const prov = buildBayPartProvenanceRulesAdvisor({});
    expect(prov.status).toBe("bay_ledger_rules_ready");
    expect(prov.maxActRetryTries).toBe(3);
    expect(prov.maxRecentActsAuditTail).toBe(16);
    expect(prov.maxRowsPerAct).toBe(32);
    expect(prov.partOriginKindsCount).toBe(3);
    expect(prov.onlyStrippedPartsCanBeHot).toBe(true);
    expect(prov.provenanceFollowsLotForLife).toBe(true);
    expect(prov.rules).toHaveLength(3);
    expect(prov.checkBayCommand).toBe("+bay ship");
    expect(prov.checkSalvageCommand).toBe("+salvage");
    expect(prov.checkMarketCommand).toBe("+market");
  });

  it("Wave SQ: computes arena 5-step sensor/ECM mesh rules and control epoch/intent split rules", () => {
    // 1. Ground Arena 5-Step Sensor Pass, ECM/ECCM Inverse Bubble & Continuous Mesh
    const sensor = buildSensorEcmMeshRulesAdvisor({});
    expect(sensor.status).toBe("sensor_mesh_rules_ready");
    expect(sensor.sensorPassStepsCount).toBe(5);
    expect(sensor.fullSignaturePermille).toBe(1000);
    expect(sensor.lightWoodsAttenuation).toBe(25);
    expect(sensor.heavyWoodsAttenuation).toBe(60);
    expect(sensor.opticsWorkWithoutPower).toBe(true);
    expect(sensor.eccmInverseNeverBeatsUnjammed).toBe(true);
    expect(sensor.rules).toHaveLength(3);
    expect(sensor.checkBayCommand).toBe("+bay ship");
    expect(sensor.checkMindsCommand).toBe("+minds");
    expect(sensor.checkTvCommand).toBe("+tv");

    // 2. Ground Arena Control Epochs & Continuous-vs-Discrete Intent Rules
    const intent = buildArenaControlIntentRulesAdvisor({});
    expect(intent.status).toBe("arena_intent_rules_ready");
    expect(intent.controlStatesCount).toBe(3);
    expect(intent.continuousOrdersLatestWins).toBe(true);
    expect(intent.epochRaisePurgesStaleIntents).toBe(true);
    expect(intent.linkdeadKeepsContinuousBlocksDiscrete).toBe(true);
    expect(intent.ordersOnlyApplyToMachines).toBe(true);
    expect(intent.rules).toHaveLength(3);
    expect(intent.checkMindsCommand).toBe("+minds");
    expect(intent.checkBayCommand).toBe("+bay ship");
    expect(intent.checkCoreCommand).toBe("+core");
  });

  it("Wave SR: computes Isidis operation carrier side rules and space think-pool fallback rules", () => {
    // 1. Isidis Operation Carrier Side Attribution & Dual-Side Neutrality
    const sides = buildIsidisOpSidesRulesAdvisor({});
    expect(sides.status).toBe("op_sides_rules_ready");
    expect(sides.sideAttributionPathsCount).toBe(2);
    expect(sides.requiresRunningPhaseAndCarrierTarget).toBe(true);
    expect(sides.dualSideHullFliesForNone).toBe(true);
    expect(sides.opposingSidesHostileWithBreakOff).toBe(true);
    expect(sides.rules).toHaveLength(3);
    expect(sides.checkChartCommand).toBe("+chart");
    expect(sides.checkShipCommand).toBe("+ship");
    expect(sides.checkMarketCommand).toBe("+market");

    // 2. Space Mind Think-Pool Fallback Chain, Step-Hold Determinism & Cache Bounds
    const thinks = buildSpaceThinkPoolRulesAdvisor({});
    expect(thinks.status).toBe("space_thinks_rules_ready");
    expect(thinks.ownerClassesCount).toBe(3);
    expect(thinks.thinkerSeatRolesCount).toBe(5);
    expect(thinks.backupFallbackSourcesCount).toBe(3);
    expect(thinks.heldWarnTicks).toBe(5);
    expect(thinks.maxCachedRunners).toBe(256);
    expect(thinks.maxCachedSealedMinds).toBe(512);
    expect(thinks.lateStepHeldDeterministic).toBe(true);
    expect(thinks.rules).toHaveLength(3);
    expect(thinks.checkMindsCommand).toBe("+minds");
    expect(thinks.checkCoreCommand).toBe("+core");
    expect(thinks.checkShipCommand).toBe("+ship");
  });

  it("Wave SS: computes surface field tow/yielded escort rules and retrieval contract windows/floor", () => {
    // 1. Surface Field Tow, Yielded Escort & Promoted-Field Load Rules
    const tow = buildSurfaceFieldTowRulesAdvisor({});
    expect(tow.status).toBe("field_tow_rules_ready");
    expect(tow.towReachCm).toBe(1500);
    expect(tow.maxTowActsPerSite).toBe(64);
    expect(tow.towVerbsCount).toBe(5);
    expect(tow.towTonnageCapMultiplier).toBe(2);
    expect(tow.yieldedHullEscortsSelfDrives).toBe(true);
    expect(tow.inTowRestrictsToDriveLoadRelease).toBe(true);
    expect(tow.rules).toHaveLength(3);
    expect(tow.checkTvCommand).toBe("+tv");
    expect(tow.checkSalvageCommand).toBe("+salvage");
    expect(tow.checkGroundChartCommand).toBe("+chart/ground");

    // 2. Hull Retrieval Contracts, 28-Day Windows & Tycho Mutual Floor Rules
    const ret = buildRetrievalContractRulesAdvisor({});
    expect(ret.status).toBe("retrieval_job_rules_ready");
    expect(ret.acceptWindowIcDays).toBe(28);
    expect(ret.performWindowIcDays).toBe(28);
    expect(ret.maxConfigWindowIcDays).toBe(365);
    expect(ret.debtGraceIcDays).toBe(28);
    expect(ret.handoverModesCount).toBe(4);
    expect(ret.tychoQuoteIsPostingFloor).toBe(true);
    expect(ret.retrievalCustodyNotSalvageClaim).toBe(true);
    expect(ret.rules).toHaveLength(3);
    expect(ret.checkSalvageCommand).toBe("+salvage");
    expect(ret.checkMarketCommand).toBe("+market");
    expect(ret.checkTvCommand).toBe("+tv");
  });

  it("Wave ST: computes Occator rig pool shed/console rules and surface salvage scan/custody rules", () => {
    // 1. Occator Rig Pool Shed, System Hopper Vault & Armed Pilot Console
    const pool = buildOccatorRigPoolRulesAdvisor({});
    expect(pool.status).toBe("occator_pool_rules_ready");
    expect(pool.occatorPoolRigsCount).toBe(8);
    expect(pool.rigRoomsPerVehicleCount).toBe(2);
    expect(pool.hopperOwnedBySystemNoPlayerTake).toBe(true);
    expect(pool.armedRigConsoleAddsSensorsAndFire).toBe(true);
    expect(pool.rigsNeverRetiredByPortUpdate).toBe(true);
    expect(pool.rules).toHaveLength(3);
    expect(pool.checkTvCommand).toBe("+tv");
    expect(pool.checkCoopCommand).toBe("+coop");
    expect(pool.checkGroundChartCommand).toBe("+chart/ground");

    // 2. Surface Salvage Scan Reach, 32-Slot Custody Eviction & Ground Crate Pickup
    const scan = buildSalvageScanCustodyRulesAdvisor({});
    expect(scan.status).toBe("salvage_scan_rules_ready");
    expect(scan.pickupReachCells).toBe(1);
    expect(scan.maxCustodySlotsPerSite).toBe(32);
    expect(scan.filedClaimsNeverEvicted).toBe(true);
    expect(scan.writtenOffLeaseRigVoidsCustody).toBe(true);
    expect(scan.cratePickupMovesFromSpoilNotMinted).toBe(true);
    expect(scan.rules).toHaveLength(3);
    expect(scan.checkSalvageCommand).toBe("+salvage");
    expect(scan.checkTvCommand).toBe("+tv");
    expect(scan.checkGroundChartCommand).toBe("+chart/ground");
  });

  it("Wave SU: computes haul contract 25% bond/28d rules and site record 100-unit/privacy bounds", () => {
    // 1. Haul Contract 25% Bond, 28d Accept/Term/Grace & Loss/Seizure
    const haul = buildHaulBondRulesAdvisor({});
    expect(haul.status).toBe("haul_bond_rules_ready");
    expect(haul.acceptWindowIcDays).toBe(28);
    expect(haul.haulTermIcDays).toBe(28);
    expect(haul.returnGraceIcDays).toBe(28);
    expect(haul.haulBondPermille).toBe(250);
    expect(haul.maxLegTries).toBe(8);
    expect(haul.maxOpenHaulsPerActor).toBe(16);
    expect(haul.heldGoodsCannotBeSoldOrBurned).toBe(true);
    expect(haul.lossOrSeizureForfeitsBondAndReturnsFee).toBe(true);
    expect(haul.rules).toHaveLength(3);
    expect(haul.checkMarketCommand).toBe("+market");
    expect(haul.checkShipCommand).toBe("+ship");
    expect(haul.checkChartCommand).toBe("+chart");

    // 2. Site Record 100-Unit Field Cap, 64 Ground Objects & Sight-Only Privacy
    const site = buildSiteRecordBoundsRulesAdvisor({});
    expect(site.status).toBe("site_record_rules_ready");
    expect(site.fieldMaxUnits).toBe(100);
    expect(site.maxGroundObjects).toBe(64);
    expect(site.maxLeftUnits).toBe(128);
    expect(site.maxManifestGoods).toBe(8);
    expect(site.maxKnownPrincipals).toBe(24);
    expect(site.maxKnownItemsPerPrincipal).toBe(32);
    expect(site.maxSiteRecordBytes).toBe(65536);
    expect(site.promotedSiteRefusesSurfaceActs).toBe(true);
    expect(site.rules).toHaveLength(3);
    expect(site.checkGroundChartCommand).toBe("+chart/ground");
    expect(site.checkTvCommand).toBe("+tv");
    expect(site.checkSalvageCommand).toBe("+salvage");
  });

  it("Wave SV: computes works house storefront auto-buy supply rules and arena runtime card catalog bounds", () => {
    // 1. Works House Storefront Auto-Buy & Ask-First Supply
    const sup = buildWorksHouseSupplyRulesAdvisor({});
    expect(sup.status).toBe("works_house_supply_rules_ready");
    expect(sup.lotsPerIcDayPerRow).toBe(1);
    expect(sup.maxExcessOverFloorLots).toBe(1);
    expect(sup.lowersAskBeforeMovingLot).toBe(true);
    expect(sup.waitsForUnsettledDrawQuote).toBe(true);
    expect(sup.neverBuysForPlayersOrSoldWorks).toBe(true);
    expect(sup.restartRederivesInFlightWithoutDoublePay).toBe(true);
    expect(sup.rules).toHaveLength(3);
    expect(sup.checkWorksCommand).toBe("+works");
    expect(sup.checkMarketCommand).toBe("+market");
    expect(sup.checkVendorsCommand).toBe("+market/vendors");

    // 2. Immutable Arena Runtime Card Catalog Sharing & 2 MiB / 512-Def Bounds
    const cat = buildRuntimeCardCatalogRulesAdvisor({});
    expect(cat.status).toBe("runtime_card_catalog_rules_ready");
    expect(cat.maxCardDefinitions).toBe(512);
    expect(cat.maxCardCatalogBytes).toBe(2097152);
    expect(cat.canonicalDigestDomain).toBe("tacsim.card-program.v1");
    expect(cat.deduplicatedAcrossMatchingHulls).toBe(true);
    expect(cat.missingOrTamperedCardRefusesAdmission).toBe(true);
    expect(cat.neverReconstructsPresetOrDefault).toBe(true);
    expect(cat.rules).toHaveLength(3);
    expect(cat.checkMindsCommand).toBe("+minds");
    expect(cat.checkCoreCommand).toBe("+core");
    expect(cat.checkShipCommand).toBe("+ship");
  });

  it("Wave SW: computes ground doctrine role constants and bound profile rule lease constraints", () => {
    // 1. Ground Doctrine 7-State Machine, Cornered Stand, Screen Arc & Support Leash
    const doc = buildDoctrineRoleRulesAdvisor({});
    expect(doc.status).toBe("doctrine_role_rules_ready");
    expect(doc.machineStatesCount).toBe(7);
    expect(doc.corneredWithdrawStandTicks).toBe(3);
    expect(doc.screenHalfArcDeg).toBe(60);
    expect(doc.supportLeashCells).toBe(15);
    expect(doc.supportStationCells).toBe(5);
    expect(doc.exposureFrontPermille).toBe(1000);
    expect(doc.exposureFlankPermille).toBe(600);
    expect(doc.exposureRearPermille).toBe(200);
    expect(doc.nonStandardMindReportsUnknownState).toBe(true);
    expect(doc.rules).toHaveLength(3);
    expect(doc.checkMindsCommand).toBe("+minds");
    expect(doc.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(doc.checkSortieCrewCommand).toBe("+sortie/crew");

    // 2. Bound Profile Rules, 4-Predicate Cap, Atomic ALL Expansion & Think Lease
    const bound = buildBoundProfileRulesAdvisor({});
    expect(bound.status).toBe("bound_profile_rules_ready");
    expect(bound.maxBoundRuleRows).toBe(6);
    expect(bound.maxAndPredicatesPerRule).toBe(4);
    expect(bound.boundRulesDigestMaxBytes).toBe(65536);
    expect(bound.allWeaponFireStationOnly).toBe(true);
    expect(bound.absentStationInertNeverFailsAdmission).toBe(true);
    expect(bound.thinkPredicatesNeverStrippedNeedLiveLease).toBe(true);
    expect(bound.rules).toHaveLength(3);
    expect(bound.checkMindsCommand).toBe("+minds");
    expect(bound.checkCoreCommand).toBe("+core");
    expect(bound.checkBayCommand).toBe("+bay ship");
  });

  it("Wave SX: computes space mind intent applier rules and ship voyage seal epoch lifecycle", () => {
    // 1. Space Mind Intent Applier, 65% Heat Blowdown, 8-Torp Salvo & Seat Caps
    const app = buildSpaceIntentApplierRulesAdvisor({});
    expect(app.status).toBe("space_applier_rules_ready");
    expect(app.blowdownHeatPermille).toBe(650);
    expect(app.maxTorpedoesPerSalvo).toBe(8);
    expect(app.cuttingDriveAlwaysAllowed).toBe(true);
    expect(app.shotWithoutLockDropped).toBe(true);
    expect(app.absentDroneKeepsHelmDropsCollector).toBe(true);
    expect(app.sealedBackupLocksNoFireHouseAnswers).toBe(true);
    expect(app.rules).toHaveLength(3);
    expect(app.checkShipCommand).toBe("+ship");
    expect(app.checkMindsCommand).toBe("+minds");
    expect(app.checkCoreCommand).toBe("+core");

    // 2. Ship Voyage Seal Epoch Lifecycle & Black-Box Reconciliation
    const ep = buildShipVoyageEpochRulesAdvisor({});
    expect(ep.status).toBe("ship_epoch_rules_ready");
    expect(ep.maxEpochAttemptsPerBoot).toBe(3);
    expect(ep.epochFamilyName).toBe("tacsim.ship_epoch");
    expect(ep.opensOnDepartClosesAtHangarPort).toBe(true);
    expect(ep.instantUsesDepartedAtNeverFireTime).toBe(true);
    expect(ep.writesBlackBoxMindSealedAndSortieClosed).toBe(true);
    expect(ep.rules).toHaveLength(3);
    expect(ep.checkShipCommand).toBe("+ship");
    expect(ep.checkChartCommand).toBe("+chart");
    expect(ep.checkMindsCommand).toBe("+minds");
  });

  it("Wave SY: computes space mind 3D view/ContactBook rules and queued departure UTC timing rules", () => {
    // 1. Space Mind 3D View, 360k-mdeg Elevation Helm Word, ContactBook & Stop States
    const view = buildSpaceMindViewRulesAdvisor({});
    expect(view.status).toBe("space_mind_view_rules_ready");
    expect(view.helmTurnMdeg).toBe(360000);
    expect(view.stopStatesCount).toBe(5);
    expect(view.emconPosturesCount).toBe(4);
    expect(view.contactIdsPrivatePerObserver).toBe(true);
    expect(view.openRadioHeardWithoutContacts).toBe(true);
    expect(view.rules).toHaveLength(3);
    expect(view.checkShipCommand).toBe("+ship");
    expect(view.checkMindsCommand).toBe("+minds");
    expect(view.checkChartCommand).toBe("+chart");

    // 2. Queued Departure UTC Timing, 7-Day Ahead / 24h Window & Reach-Time Daily Resolution
    const when = buildQueuedDepartureTimingRulesAdvisor({});
    expect(when.status).toBe("queued_departure_timing_rules_ready");
    expect(when.maxAheadDays).toBe(7);
    expect(when.maxWindowHours).toBe(24);
    expect(when.acceptedAtFormatsCount).toBe(5);
    expect(when.storesRealUtcOnlyNoIcRelabel).toBe(true);
    expect(when.dailyResolvesAtReachNeverMissed).toBe(true);
    expect(when.rules).toHaveLength(3);
    expect(when.checkShipCommand).toBe("+ship");
    expect(when.checkChartCommand).toBe("+chart");
    expect(when.checkMarketCommand).toBe("+market");
  });

  it("Wave SZ: computes two-action surface act protocol rules and physical rig boarding console gates", () => {
    // 1. Two-Action Surface Act Protocol, Implied Bay Launch & 5% Reserve
    const act = buildSurfaceActProtocolRulesAdvisor({});
    expect(act.status).toBe("surface_act_protocol_rules_ready");
    expect(act.surfaceActionPairCount).toBe(2);
    expect(act.batteryReserveFloorPercent).toBe(5);
    expect(act.scanOrSoundFromBayPrependsLaunch).toBe(true);
    expect(act.onlyMiningReadsLicenseAndTenure).toBe(true);
    expect(act.livePlanBlocksHandStart).toBe(true);
    expect(act.unloadReadsNoLicenseTenureOrBattery).toBe(true);
    expect(act.rules).toHaveLength(3);
    expect(act.checkTvCommand).toBe("+tv");
    expect(act.checkGroundChartCommand).toBe("+chart/ground");
    expect(act.checkSurveyCommand).toBe("+survey");

    // 2. Physical Rig Boarding, Single Helm Console & Open-Flight Release Gate
    const brd = buildRigBoardingConsoleRulesAdvisor({});
    expect(brd.status).toBe("rig_boarding_console_rules_ready");
    expect(brd.requiredAuthoredHelmConsoles).toBe(1);
    expect(brd.armedRigConsoleAddsSensorsAndFire).toBe(true);
    expect(brd.mustBeInSelectedCarrierBay).toBe(true);
    expect(brd.refusesIfAnotherOccupiesHelm).toBe(true);
    expect(brd.leavingBlocksOnOpenFlightOrHeldControl).toBe(true);
    expect(brd.rules).toHaveLength(3);
    expect(brd.checkTvCommand).toBe("+tv");
    expect(brd.checkBayCommand).toBe("+bay ship");
    expect(brd.checkSortieCrewCommand).toBe("+sortie/crew");
  });

  it("Wave TA: computes combat part jammed/damaged subsystem effects and polity-scoped port security rules", () => {
    // 1. Combat Part Jammed vs Damaged Effects Across 6 Subsystems
    const eff = buildPartConditionEffectsRulesAdvisor({});
    expect(eff.status).toBe("part_condition_effects_rules_ready");
    expect(eff.governedSubsystemsCount).toBe(6);
    expect(eff.jammedIsOffDamagedIsDegraded).toBe(true);
    expect(eff.jammedSightAgesOutContactsNotInstantWipe).toBe(true);
    expect(eff.jammedOrDamagedPodAndFilterBothOff).toBe(true);
    expect(eff.jammedMountPreservesRoundsOffFireTable).toBe(true);
    expect(eff.degradedCoreTrimsSlotsWithoutMutatingCell).toBe(true);
    expect(eff.rules).toHaveLength(3);
    expect(eff.checkBayCommand).toBe("+bay ship");
    expect(eff.checkCoreCommand).toBe("+core");
    expect(eff.checkMindsCommand).toBe("+minds");

    // 2. Proven Site Offenses, Polity Jurisdiction & Port Security Quarantine
    const sec = buildPortSecurityOffenseRulesAdvisor({});
    expect(sec.status).toBe("port_security_offense_rules_ready");
    expect(sec.siteUnlawfulRingRows).toBe(64);
    expect(sec.evidenceNeverEnforcesUntilProven).toBe(true);
    expect(sec.polityScopedJurisdiction).toBe(true);
    expect(sec.answererIsPilotOrOrgNeverCrewOrPassenger).toBe(true);
    expect(sec.quarantineBlocksOnlyPolityPortsNotSitePads).toBe(true);
    expect(sec.rules).toHaveLength(3);
    expect(sec.checkSalvageCommand).toBe("+salvage");
    expect(sec.checkCreditCommand).toBe("+credit");
    expect(sec.checkShipCommand).toBe("+ship");
  });

  it("Wave TB: computes site grid address/reach geometry and two-level terrain horizon LOS pyramid", () => {
    // 1. Site Grid Address Scaling & Per-Axis Instrument Reach Geometry
    const addr = buildSiteAddressGeometryRulesAdvisor({});
    expect(addr.status).toBe("site_address_geometry_rules_ready");
    expect(addr.cellsPerPocket).toBe(4);
    expect(addr.cellsPerField).toBe(32);
    expect(addr.blocksPerSide).toBe(4);
    expect(addr.scanRadiusCells).toBe(48);
    expect(addr.loudSoundingRadiusCells).toBe(16);
    expect(addr.quietSoundingRadiusCells).toBe(8);
    expect(addr.perAxisSquareReachIntegerExact).toBe(true);
    expect(addr.rules).toHaveLength(3);
    expect(addr.checkGroundChartCommand).toBe("+chart/ground");
    expect(addr.checkTvCommand).toBe("+tv");
    expect(addr.checkSurveyCommand).toBe("+survey");

    // 2. Two-Level Terrain Horizon LOS Pyramid & Zero Cross-Observer Cache
    const hor = buildHorizonPyramidRulesAdvisor({});
    expect(hor.status).toBe("horizon_pyramid_rules_ready");
    expect(hor.coarseBlockCells).toBe(16);
    expect(hor.fineBlockCells).toBe(4);
    expect(hor.maxLineCells).toBe(512);
    expect(hor.shippedWindowIndexBytes).toBe(26112);
    expect(hor.noCrossObserverCacheTerrainOnly).toBe(true);
    expect(hor.exactMatchToCellByCellWalk).toBe(true);
    expect(hor.rules).toHaveLength(3);
    expect(hor.checkGroundChartCommand).toBe("+chart/ground");
    expect(hor.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(hor.checkMindsCommand).toBe("+minds");
  });

  it("Wave TC: computes dual-measure stowage capacity rules and bounded mind memory retention rules", () => {
    // 1. Dual-Measure Stowage Capacity Function (Mass vs Packed Volume)
    const cap = buildStowageDualCapacityRulesAdvisor({});
    expect(cap.status).toBe("stowage_dual_capacity_rules_ready");
    expect(cap.holdLimitedMeasuresCount).toBe(2);
    expect(cap.admissionOutcomesCount).toBe(3);
    expect(cap.massAndPackedVolumeNeverCollapsed).toBe(true);
    expect(cap.volumeDisplayTruncatesNeverRoundsUp).toBe(true);
    expect(cap.checkedU64ArithmeticNoFloatDrift).toBe(true);
    expect(cap.rules).toHaveLength(3);
    expect(cap.checkShipCommand).toBe("+ship");
    expect(cap.checkMarketCommand).toBe("+market");
    expect(cap.checkBayCommand).toBe("+bay ship");

    // 2. Bounded Mind Memory Decoding & Degraded-Class Key Retention
    const mem = buildMindMemoryBoundRulesAdvisor({});
    expect(mem.status).toBe("mind_memory_bound_rules_ready");
    expect(mem.rigRecordMemoryMaxKiB).toBe(256);
    expect(mem.boundedBeforeAllocation).toBe(true);
    expect(mem.neverRunMindIsEmptyNotJsonBraces).toBe(true);
    expect(mem.degradedMindLawfullyRetainsEarlierKeys).toBe(true);
    expect(mem.nonCanonicalMemoryRejected).toBe(true);
    expect(mem.rules).toHaveLength(3);
    expect(mem.checkMindsCommand).toBe("+minds");
    expect(mem.checkCoreCommand).toBe("+core");
    expect(mem.checkTvCommand).toBe("+tv");
  });

  it("Wave TD: computes unpromoted surface presence bands and pure hopper-to-hold unload split rules", () => {
    // 1. Unpromoted Surface Presence Bands & Visual-Class Privacy
    const pres = buildSurfacePresenceBandsRulesAdvisor({});
    expect(pres.status).toBe("surface_presence_bands_rules_ready");
    expect(pres.sightCells).toBe(20);
    expect(pres.nearBandCells).toBe(50);
    expect(pres.farBandCells).toBe(100);
    expect(pres.rangeBandsCount).toBe(4);
    expect(pres.revealsNoIdentityPartyOrDamage).toBe(true);
    expect(pres.viewerMeasuredFromNearestRigOrPad).toBe(true);
    expect(pres.rules).toHaveLength(3);
    expect(pres.checkTvCommand).toBe("+tv");
    expect(pres.checkGroundChartCommand).toBe("+chart/ground");
    expect(pres.checkSurveyCommand).toBe("+survey");

    // 2. Pure Hopper-to-Hold Unload Split, Exact-Bound Part Refusal & Replay Markers
    const unld = buildHopperUnloadSplitRulesAdvisor({});
    expect(unld.status).toBe("hopper_unload_split_rules_ready");
    expect(unld.unloadModesCount).toBe(2);
    expect(unld.wholeLeavesOverflowInHopper).toBe(true);
    expect(unld.partUnloadNeverClampsNamedCount).toBe(true);
    expect(unld.previewOfferPrepareShareOneSplit).toBe(true);
    expect(unld.perCommodityTransferMarkerPreventsReplay).toBe(true);
    expect(unld.rules).toHaveLength(3);
    expect(unld.checkTvCommand).toBe("+tv");
    expect(unld.checkShipCommand).toBe("+ship");
    expect(unld.checkMarketCommand).toBe("+market");
  });

  it("Wave TE: computes arena snapshot capacity budget and incremental space bubble persistence rules", () => {
    // 1. Arena Opening Snapshot Capacity Budget & 16-480 MiB Storage Ceiling
    const cap = buildSnapshotCapacityBudgetRulesAdvisor({});
    expect(cap.status).toBe("snapshot_capacity_budget_rules_ready");
    expect(cap.snapshotMinMiB).toBe(16);
    expect(cap.snapshotMaxMiB).toBe(480);
    expect(cap.hullTableEnvelopeKiB).toBe(160);
    expect(cap.contactPairBytes).toBe(1344);
    expect(cap.projectileBytes).toBe(4096);
    expect(cap.dueEventBytes).toBe(256);
    expect(cap.admittedBeforeCheckoutPublication).toBe(true);
    expect(cap.rules).toHaveLength(3);
    expect(cap.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(cap.checkMindsCommand).toBe("+minds");
    expect(cap.checkCoreCommand).toBe("+core");

    // 2. Incremental Space Bubble Snapshot Splitting & Active-Slot Safety
    const save = buildBubbleIncrementalSaveRulesAdvisor({});
    expect(save.status).toBe("bubble_incremental_save_rules_ready");
    expect(save.snapshotStoreKeyPrefix).toBe("tacsim:space:bubble_snapshot:");
    expect(save.snapshotDocumentPartsCount).toBe(2);
    expect(save.eachSnapshotWrittenOnceNeverMutated).toBe(true);
    expect(save.slotNeverReusedWhileReferenced).toBe(true);
    expect(save.missingSnapshotHoldsDomainForStaff).toBe(true);
    expect(save.rules).toHaveLength(3);
    expect(save.checkShipCommand).toBe("+ship");
    expect(save.checkChartCommand).toBe("+chart");
    expect(save.checkMindsCommand).toBe("+minds");
  });

  it("Wave TF: computes bounded mind author trace diagnostics and multi-party field relations rules", () => {
    // 1. Bounded Mind Author Trace Diagnostics & Zero-Sim-Effect Retention
    const tr = buildAuthorTraceBoundsRulesAdvisor({});
    expect(tr.status).toBe("author_trace_bounds_rules_ready");
    expect(tr.retainedThinksPerHull).toBe(64);
    expect(tr.maxAuthorLinesPerThink).toBe(8);
    expect(tr.maxLineChars).toBe(120);
    expect(tr.maxKernelCallsPerThink).toBe(32);
    expect(tr.maxRuleRows).toBe(6);
    expect(tr.maxRuleTerms).toBe(4);
    expect(tr.maxIntents).toBe(16);
    expect(tr.publishIntervalMs).toBe(1000);
    expect(tr.neverAltersSimOrEntersStateHash).toBe(true);
    expect(tr.rules).toHaveLength(3);
    expect(tr.checkMindsCommand).toBe("+minds");
    expect(tr.checkCoreCommand).toBe("+core");
    expect(tr.checkSortiePlansCommand).toBe("+sortie/plans");

    // 2. Multi-Party Field 23-Letter Alphabet & Per-Party Relations Book
    const rel = buildFieldPartyRelationsRulesAdvisor({});
    expect(rel.status).toBe("field_party_relations_rules_ready");
    expect(rel.maxPartiesPerField).toBe(23);
    expect(rel.maxUnitsPerParty).toBe(23);
    expect(rel.relationKindsCount).toBe(5);
    expect(rel.beliefPrecedenceTiersCount).toBe(4);
    expect(rel.kernelNeverRefusesShotByRelation).toBe(true);
    expect(rel.rules).toHaveLength(3);
    expect(rel.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(rel.checkSortieCrewCommand).toBe("+sortie/crew");
    expect(rel.checkMindsCommand).toBe("+minds");
  });

  it("Wave TG: computes criminal record standing penalties and adaptive arena tempo clock rules", () => {
    // 1. Criminal Record Standing Penalties & Restricted-Goods / License Bars
    const rec = buildRecordStandingPenaltyRulesAdvisor({});
    expect(rec.status).toBe("record_standing_penalty_rules_ready");
    expect(rec.restrictedStandingThreshold).toBe(-10);
    expect(rec.witnessSaleStandingLoss).toBe(-5);
    expect(rec.picketRunStandingLoss).toBe(-10);
    expect(rec.unpaidAuditStandingLoss).toBe(-5);
    expect(rec.payingFineRestoresZeroStanding).toBe(true);
    expect(rec.neverRevealsReporterIdentity).toBe(true);
    expect(rec.transitDutyBindsOnlyPastGrace).toBe(true);
    expect(rec.rules).toHaveLength(3);
    expect(rec.checkMarketCommand).toBe("+market");
    expect(rec.checkCreditCommand).toBe("+credit");
    expect(rec.checkShipCommand).toBe("+ship");

    // 2. Adaptive Arena Combat Tempo Clock & Rate-Independent Substep Lattice
    const clk = buildArenaTempoClockRulesAdvisor({});
    expect(clk.status).toBe("arena_tempo_clock_rules_ready");
    expect(clk.tempoLevelsCount).toBe(3);
    expect(clk.minSubstepMs).toBe(50);
    expect(clk.maxTempoFloorMs).toBe(10000);
    expect(clk.tempoNeverAltersCombatOutcomes).toBe(true);
    expect(clk.lagClampedAndSkippedNeverStretched).toBe(true);
    expect(clk.rules).toHaveLength(3);
    expect(clk.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(clk.checkMindsCommand).toBe("+minds");
    expect(clk.checkCoreCommand).toBe("+core");
  });

  it("Wave TH: computes surface raid director triggers/attrition and deterministic bench input tape rules", () => {
    // 1. Surface Raid Director Triggers, Permanent Losses & 3-Trigger Withdrawal
    const raid = buildSurfaceRaidDirectorRulesAdvisor({});
    expect(raid.status).toBe("surface_raid_director_rules_ready");
    expect(raid.raidLandingConditionsCount).toBe(4);
    expect(raid.raidWithdrawalTriggersCount).toBe(3);
    expect(raid.raiderLossesArePermanentNoRespawn).toBe(true);
    expect(raid.landingBroadcastHidesRaiderIdentity).toBe(true);
    expect(raid.neverTouchesStaffLaunchedRaids).toBe(true);
    expect(raid.rules).toHaveLength(3);
    expect(raid.checkGroundChartCommand).toBe("+chart/ground");
    expect(raid.checkTvCommand).toBe("+tv");
    expect(raid.checkSortiePlansCommand).toBe("+sortie/plans");

    // 2. Deterministic Bench Input Tape Format, Chunk Caps & Engine Stamp
    const tape = buildBenchInputTapeRulesAdvisor({});
    expect(tape.status).toBe("bench_input_tape_rules_ready");
    expect(tape.tapeFormatVersion).toBe(2);
    expect(tape.replayEngineTag).toBe("tacsim-engine-cc3-v1");
    expect(tape.defaultMaxMiB).toBe(64);
    expect(tape.maxChunks).toBe(8192);
    expect(tape.maxEvents).toBe(250000);
    expect(tape.maxWitnesses).toBe(4096);
    expect(tape.neverFeedsRecordedMindOutputAsInput).toBe(true);
    expect(tape.tapeCursorExcludedFromStateHash).toBe(true);
    expect(tape.rules).toHaveLength(3);
    expect(tape.checkMindsCommand).toBe("+minds");
    expect(tape.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(tape.checkCoreCommand).toBe("+core");
  });

  it("Wave TI: computes running-field unit join rules and label-keyed deterministic arena RNG rules", () => {
    // 1. Running-Field Unit Join, Chebyshev Ring Placement & Atomic Copy-Swap
    const join = buildRunningFieldJoinRulesAdvisor({});
    expect(join.status).toBe("running_field_join_rules_ready");
    expect(join.icHostFieldsOnlyNoOocJoin).toBe(true);
    expect(join.refusesSquadsAndSourcelessScriptedMinds).toBe(true);
    expect(join.occupiedCellSpreadsNearestChebyshevRing).toBe(true);
    expect(join.allOrNothingCopySwapOnRefusal).toBe(true);
    expect(join.preservesExistingUnitCallsigns).toBe(true);
    expect(join.rules).toHaveLength(3);
    expect(join.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(join.checkSortieCrewCommand).toBe("+sortie/crew");
    expect(join.checkGroundChartCommand).toBe("+chart/ground");

    // 2. Label-Keyed Deterministic Arena RNG & 7 Pinned Draw Labels
    const rng = buildLabelKeyedRngRulesAdvisor({});
    expect(rng.status).toBe("label_keyed_rng_rules_ready");
    expect(rng.pinnedDrawLabelKindsCount).toBe(7);
    expect(rng.noStreamStateAddingDrawNeverShiftsOthers).toBe(true);
    expect(rng.impactRevalidationReusesSameHitDraw).toBe(true);
    expect(rng.platformAndPulseCountIndependent).toBe(true);
    expect(rng.rules).toHaveLength(3);
    expect(rng.checkMindsCommand).toBe("+minds");
    expect(rng.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(rng.checkCoreCommand).toBe("+core");
  });

  it("Wave TJ: computes Tycho Mutual recovery house arm rules and staff observer feed separation", () => {
    // 1. Tycho Mutual Autonomous Recovery House Arm & 17-Act Stateless Machine
    const hse = buildRecoveryHouseArmRulesAdvisor({});
    expect(hse.status).toBe("recovery_house_arm_rules_ready");
    expect(hse.houseActStatesCount).toBe(17);
    expect(hse.dispatcherSailFloatCr).toBe(20000);
    expect(hse.zeroStoredJobProgressStateless).toBe(true);
    expect(hse.buysAtRealPortCountersLikePlayers).toBe(true);
    expect(hse.asksClaimHolderConsentBeforeOwnedTow).toBe(true);
    expect(hse.rules).toHaveLength(3);
    expect(hse.checkSalvageCommand).toBe("+salvage");
    expect(hse.checkBayCommand).toBe("+bay ship");
    expect(hse.checkMarketCommand).toBe("+market");

    // 2. Staff Referee Observer Feed Separation & Rate-Independent Watching
    const obs = buildStaffObserverFeedRulesAdvisor({});
    expect(obs.status).toBe("staff_observer_feed_rules_ready");
    expect(obs.maxStaffWatchers).toBe(8);
    expect(obs.maxPublishRatePerArenaSec).toBe(1);
    expect(obs.wirePayloadCeilingBytes).toBe(16384);
    expect(obs.contractBlocksPathIntoPilotFeed).toBe(true);
    expect(obs.watchedMatchProducesIdenticalHash).toBe(true);
    expect(obs.rules).toHaveLength(3);
    expect(obs.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(obs.checkMindsCommand).toBe("+minds");
    expect(obs.checkGroundChartCommand).toBe("+chart/ground");
  });

  it("Wave TK: computes detachment command authority fences and 16 KiB match ledger stream bounds", () => {
    // 1. Fenced Detachment Command Authority & Standing Objective Persistence
    const det = buildDetachmentCommandFenceRulesAdvisor({});
    expect(det.status).toBe("detachment_command_fence_rules_ready");
    expect(det.maxOrderIdentityBytes).toBe(32);
    expect(det.standingOrdersNeedNoPeriodicRenewal).toBe(true);
    expect(det.leaderlessSuccessionRetainsObjective).toBe(true);
    expect(det.epochsIndependentOfHelmSurviveAsTombstones).toBe(true);
    expect(det.squadIdsMetadataOnlyNoAuthority).toBe(true);
    expect(det.rules).toHaveLength(3);
    expect(det.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(det.checkSortieCrewCommand).toBe("+sortie/crew");
    expect(det.checkMindsCommand).toBe("+minds");

    // 2. Streamed 16 KiB Match Ledger & 90% / 100% / Overflow Bounds
    const ldg = buildMatchLedgerStreamRulesAdvisor({});
    expect(ldg.status).toBe("match_ledger_stream_rules_ready");
    expect(ldg.chunkBytes).toBe(16384);
    expect(ldg.summaryCutoffPercent).toBe(90);
    expect(ldg.timeoutCapPercent).toBe(100);
    expect(ldg.eventKindsCount).toBe(35);
    expect(ldg.onlyUnflushedOverflowVoidsMatch).toBe(true);
    expect(ldg.rules).toHaveLength(3);
    expect(ldg.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(ldg.checkMindsCommand).toBe("+minds");
    expect(ldg.checkCoreCommand).toBe("+core");
  });

  it("Wave TL: computes rig mind-claim arm stale-open rules and staff surface recovery fences", () => {
    // 1. Surface Rig Mind-Claim Arm & Stale-Open Withdrawal
    const clm = buildRigMindClaimArmRulesAdvisor({});
    expect(clm.status).toBe("rig_mind_claim_arm_rules_ready");
    expect(clm.oneActPerPrincipalPerFire).toBe(true);
    expect(clm.ticketsRamOnlyRebootReOwesFromRecord).toBe(true);
    expect(clm.openTicketKeyedByEpochInstantNotRig).toBe(true);
    expect(clm.closeTicketKeyedByOpenCommitToken).toBe(true);
    expect(clm.releaseStaleRunsAtEveryFireStart).toBe(true);
    expect(clm.rules).toHaveLength(3);
    expect(clm.checkTvCommand).toBe("+tv");
    expect(clm.checkMindsCommand).toBe("+minds");
    expect(clm.checkGroundChartCommand).toBe("+chart/ground");

    // 2. Staff Surface Recovery Fence & Second-Carrier Home
    const rec = buildStaffSurfaceRecoveryRulesAdvisor({});
    expect(rec.status).toBe("staff_surface_recovery_rules_ready");
    expect(rec.operationKindsCount).toBe(3);
    expect(rec.maxRecoveriesPerSurfaceFire).toBe(4);
    expect(rec.neverRewritesLeaseOrMintsOre).toBe(true);
    expect(rec.forcedHomeTwoStepOrdinalFenced).toBe(true);
    expect(rec.secondCarrierRecoveryKeepsLeaseIntact).toBe(true);
    expect(rec.rules).toHaveLength(3);
    expect(rec.checkTvCommand).toBe("+tv");
    expect(rec.checkBayCommand).toBe("+bay ship");
    expect(rec.checkSalvageCommand).toBe("+salvage");
  });

  it("Wave TM: computes arena posture sync rules and diagnostic mind trace lifecycle bounds", () => {
    // 1. Arena Unit Posture Sync & Absent-Mind Standing Orders
    const pst = buildArenaPostureSyncRulesAdvisor({});
    expect(pst.status).toBe("arena_posture_sync_rules_ready");
    expect(pst.postureKindsCount).toBe(3);
    expect(pst.defaultPostureOmitsSnapshotKey).toBe(true);
    expect(pst.absentMindChangeLaysStandingOrderImmediately).toBe(true);
    expect(pst.postureChangeAloneTriggersImmediateFrame).toBe(true);
    expect(pst.playerFlownPostureIsFrameWordOnly).toBe(true);
    expect(pst.rules).toHaveLength(3);
    expect(pst.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(pst.checkMindsCommand).toBe("+minds");
    expect(pst.checkTvCommand).toBe("+tv");

    // 2. Diagnostic Mind Trace Lifecycle & Late-Cancellation Bounds
    const trc = buildMindTraceLifecycleRulesAdvisor({});
    expect(trc.status).toBe("mind_trace_lifecycle_rules_ready");
    expect(trc.cancellationReasonsCount).toBe(5);
    expect(trc.updatesPerSimSecond).toBe(1);
    expect(trc.maxRulePredicatesPerTraceReadback).toBe(4);
    expect(trc.lateCancelRetainsCoarseFaultWithoutInventingDetail).toBe(true);
    expect(trc.diagnosticJoinsNeverAlterExecutionOrState).toBe(true);
    expect(trc.rules).toHaveLength(3);
    expect(trc.checkMindsCommand).toBe("+minds");
    expect(trc.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(trc.checkCoreCommand).toBe("+core");
  });

  it("Wave TN: computes fixed-point motion carry rules and scheduled impact damage bounds", () => {
    // 1. Fixed-Point Arena Motion Carry, Slope Gate & Traffic Hold
    const mot = buildArenaMotionCarryRulesAdvisor({});
    expect(mot.status).toBe("arena_motion_carry_rules_ready");
    expect(mot.sineTableQuadrantSamples).toBe(181);
    expect(mot.sineStepMillidegrees).toBe(500);
    expect(mot.rateCarryScaleMs).toBe(1000);
    expect(mot.occupiedCellHoldsSpeedUntilStopTimer).toBe(true);
    expect(mot.steepSlopeRefusedBidirectionally).toBe(true);
    expect(mot.rules).toHaveLength(3);
    expect(mot.checkGroundChartCommand).toBe("+chart/ground");
    expect(mot.checkTvCommand).toBe("+tv");
    expect(mot.checkSortiePlansCommand).toBe("+sortie/plans");

    // 2. Scheduled Impact Re-Validation, 200‰ Beam Armor & Wreck Ops
    const dmg = buildArenaImpactDamageRulesAdvisor({});
    expect(dmg.status).toBe("arena_impact_damage_rules_ready");
    expect(dmg.missReasonsCount).toBe(7);
    expect(dmg.beamArmorSpendPermille).toBe(200);
    expect(dmg.revalidatesWithinOneCellFromLaunchEye).toBe(true);
    expect(dmg.singleAtomicPlanPerImpactNeverHalfApplies).toBe(true);
    expect(dmg.wreckRevokesPowerMobilityAndWeaponsStaysObstacle).toBe(true);
    expect(dmg.rules).toHaveLength(3);
    expect(dmg.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(dmg.checkCoreCommand).toBe("+core");
    expect(dmg.checkBayCommand).toBe("+bay ship");
  });

  it("Wave TO: computes weapon fire refusal order and microradian shot resolution bounds", () => {
    // 1. Weapon Fire Refusal Order, Blocked-Shot Anti-Probe & Launch-Eye Trace
    const wpn = buildWeaponFireRefusalRulesAdvisor({});
    expect(wpn.status).toBe("weapon_fire_refusal_rules_ready");
    expect(wpn.refusalChecksCount).toBe(4);
    expect(wpn.firedBySourcesCount).toBe(4);
    expect(wpn.blockedShotStillAcceptedNoFreeLosProbe).toBe(true);
    expect(wpn.impactTracesFromRecordedLaunchPoint).toBe(true);
    expect(wpn.bareFireDefaultsToCannonOrFirstWeapon).toBe(true);
    expect(wpn.rules).toHaveLength(3);
    expect(wpn.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(wpn.checkMindsCommand).toBe("+minds");
    expect(wpn.checkCoreCommand).toBe("+core");

    // 2. Microradian Shot Resolution, 5 Additive Error Terms & Facet Re-Resolution
    const res = buildMicroradianResolutionRulesAdvisor({});
    expect(res.status).toBe("microradian_resolution_rules_ready");
    expect(res.additiveErrorTermsCount).toBe(5);
    expect(res.referenceSpeedCms).toBe(1000);
    expect(res.termUnitMicroradians).toBe(1000);
    expect(res.minErrorConeMicroradians).toBe(1);
    expect(res.facetChangeReresolvesWithSameConeAndDraw).toBe(true);
    expect(res.rules).toHaveLength(3);
    expect(res.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(res.checkBayCommand).toBe("+bay ship");
    expect(res.checkGroundChartCommand).toBe("+chart/ground");
  });

  it("Wave TP: computes station-rule grammar bounds and ore pocket cursor re-roll rules", () => {
    // 1. Native Station-Rule Grammar & Lawful Compact Floor
    const rul = buildStationRuleGrammarRulesAdvisor({});
    expect(rul.status).toBe("station_rule_grammar_rules_ready");
    expect(rul.maxRulePredicates).toBe(4);
    expect(rul.maxRuleCommandBytes).toBe(1024);
    expect(rul.maxRuleRangeMeters).toBe(10000);
    expect(rul.maxRuleSlots).toBe(6);
    expect(rul.compactFloorRefusedNeverSilentlyClamped).toBe(true);
    expect(rul.rules).toHaveLength(3);
    expect(rul.checkMindsCommand).toBe("+minds");
    expect(rul.checkCoreCommand).toBe("+core");
    expect(rul.checkSortiePlansCommand).toBe("+sortie/plans");

    // 2. Ore Pocket Cursor Sidecar, 60 s Audit Invariant & Deposit Re-Roll Ledger
    const cur = buildPocketCursorRerollRulesAdvisor({});
    expect(cur.status).toBe("pocket_cursor_reroll_rules_ready");
    expect(cur.maxCursorRows).toBe(64);
    expect(cur.maxPocketTonnes).toBe(24);
    expect(cur.maxPocketNumberWideSite).toBe(1024);
    expect(cur.industrySweepAuditSeconds).toBe(60);
    expect(cur.rerollPreservesWorkedTonnesAndLockedPockets).toBe(true);
    expect(cur.rules).toHaveLength(3);
    expect(cur.checkGroundChartCommand).toBe("+chart/ground");
    expect(cur.checkTvCommand).toBe("+tv");
    expect(cur.checkSurveyCommand).toBe("+survey");
  });

  it("Wave TQ: computes site mined ring privacy rules and 22-binding port readiness gates", () => {
    // 1. Per-Site Mined Fact Ring & Barren-Core Privacy
    const rng = buildSiteMinedRingRulesAdvisor({});
    expect(rng.status).toBe("site_mined_ring_rules_ready");
    expect(rng.maxMinedRingEntries).toBe(64);
    expect(rng.minTonnesPerFact).toBe(1);
    expect(rng.outOfOrderInsertDeduplicatesByTvOrdinalCycle).toBe(true);
    expect(rng.writtenOnlyAfterProjectionWriteLands).toBe(true);
    expect(rng.rules).toHaveLength(3);
    expect(rng.checkGroundChartCommand).toBe("+chart/ground");
    expect(rng.checkTvCommand).toBe("+tv");
    expect(rng.checkSalvageCommand).toBe("+salvage");

    // 2. 22-Binding Port Readiness Report & Site Non-Gating
    const rdy = buildPortReadinessBindingsRulesAdvisor({});
    expect(rdy.status).toBe("port_readiness_bindings_rules_ready");
    expect(rdy.bindingKindsCount).toBe(22);
    expect(rdy.lineStatesCount).toBe(4);
    expect(rdy.worldPlayRateIcPerReal).toBe(24);
    expect(rdy.miningSitesNeverGateCoopEnroll).toBe(true);
    expect(rdy.exactPackVersionLookupOnly).toBe(true);
    expect(rdy.rules).toHaveLength(3);
    expect(rdy.checkCoopCommand).toBe("+coop");
    expect(rdy.checkChartCommand).toBe("+chart");
    expect(rdy.checkShipCommand).toBe("+ship");
  });

  it("Wave TR: computes NPC detachment commander rules and running-field ramp withdrawal gates", () => {
    // 1. Compiled Deterministic NPC Detachment Commander
    const cmd = buildNpcDetachmentCommanderRulesAdvisor({});
    expect(cmd.status).toBe("npc_detachment_commander_rules_ready");
    expect(cmd.defaultWorkPointCells).toBe(6);
    expect(cmd.withdrawAtHullLosses).toBe(1);
    expect(cmd.postureDwellWallSeconds).toBe(30);
    expect(cmd.postureKindsCount).toBe(3);
    expect(cmd.orderHistoryIsSoleMemorySurvivesRestart).toBe(true);
    expect(cmd.rules).toHaveLength(3);
    expect(cmd.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(cmd.checkSortieCrewCommand).toBe("+sortie/crew");
    expect(cmd.checkMindsCommand).toBe("+minds");

    // 2. Running-Field Ramp Withdrawal & 6 Refusal Gates
    const wth = buildFieldRampWithdrawalRulesAdvisor({});
    expect(wth.status).toBe("field_ramp_withdrawal_rules_ready");
    expect(wth.refusalKindsCount).toBe(6);
    expect(wth.maxRampDistanceCellsChebyshev).toBe(1);
    expect(wth.carrierLiftOffSkipsRampAndDriveTests).toBe(true);
    expect(wth.absentGuardOrHoldBlocksAutoWithdraw).toBe(true);
    expect(wth.homewardUnderWayHoldsQuietFieldOpen).toBe(true);
    expect(wth.rules).toHaveLength(3);
    expect(wth.checkTvCommand).toBe("+tv");
    expect(wth.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(wth.checkBayCommand).toBe("+bay ship");
  });

  it("Wave TS: computes absent-player ROE guard leash rules and coupled field tow rules", () => {
    // 1. Absent-Player ROE & 10-Cell Guard Leash
    const abs = buildAbsentPlayerRoeRulesAdvisor({});
    expect(abs.status).toBe("absent_player_roe_rules_ready");
    expect(abs.guardLeashCellsChebyshev).toBe(10);
    expect(abs.deniedKindsCount).toBe(4);
    expect(abs.seatFireHoldNeverBindsAbsentMind).toBe(true);
    expect(abs.unarmedGuardFliesHoldNotReturn).toBe(true);
    expect(abs.zeroAttackerLeak).toBe(true);
    expect(abs.rules).toHaveLength(3);
    expect(abs.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(abs.checkMindsCommand).toBe("+minds");
    expect(abs.checkTvCommand).toBe("+tv");

    // 2. Coupled Casualty Tow in Running Fields
    const tow = buildCoupledFieldTowRulesAdvisor({});
    expect(tow.status).toBe("coupled_field_tow_rules_ready");
    expect(tow.towSpreadCellsChebyshev).toBe(8);
    expect(tow.coupleEndCausesCount).toBe(3);
    expect(tow.casualtyZeroSpeedAndNoFireWhileCoupled).toBe(true);
    expect(tow.trailsVacatedTugCellOnTugHeading).toBe(true);
    expect(tow.coupledRampWithdrawClearsCasualtyBeforeTug).toBe(true);
    expect(tow.rules).toHaveLength(3);
    expect(tow.checkTvCommand).toBe("+tv");
    expect(tow.checkSalvageCommand).toBe("+salvage");
    expect(tow.checkBayCommand).toBe("+bay ship");
  });

  it("Wave TT: computes workshop scrap buy-back rules and component strip hot-part fence", () => {
    // 1. Workshop Scrap Ceiling & Board Buy-Back
    const scr = buildWorkshopScrapBuybackRulesAdvisor({});
    expect(scr.status).toBe("workshop_scrap_buyback_rules_ready");
    expect(scr.usedIntactPermille).toBe(750);
    expect(scr.usedWornPermille).toBe(400);
    expect(scr.structuralCeilingDivisor).toBe(5);
    expect(scr.baleExemptFromFifthCeiling).toBe(true);
    expect(scr.wholeTonneBoardBuybackOnly).toBe(true);
    expect(scr.rules).toHaveLength(3);
    expect(scr.checkBayCommand).toBe("+bay ship");
    expect(scr.checkBayQuoteCommand).toBe("+bay/quote ship");
    expect(scr.checkMarketCommand).toBe("+market");

    // 2. Workshop Component Strip & Hot-Part Fence
    const str = buildWorkshopStripHotPartRulesAdvisor({});
    expect(str.status).toBe("workshop_strip_hot_part_rules_ready");
    expect(str.scrapKgPerTonne).toBe(1000);
    expect(str.scrapGrade).toBe(50);
    expect(str.hullMutatesOnlyAfterMintLands).toBe(true);
    expect(str.baitAndStripBlockedUnderSale).toBe(true);
    expect(str.vacatedClaimFlagsPartHotRefusingFit).toBe(true);
    expect(str.rules).toHaveLength(3);
    expect(str.checkBayCommand).toBe("+bay ship");
    expect(str.checkBayQuoteCommand).toBe("+bay/quote ship");
    expect(str.checkSalvageCommand).toBe("+salvage");
  });

  it("Wave TU: computes ungoverned mind seal admissions and parameter schema widget bounds", () => {
    // 1. Ungoverned Mind Seal & 4 Black-Box Admissions
    const msl = buildUngovernedMindSealRulesAdvisor({});
    expect(msl.status).toBe("ungoverned_mind_seal_rules_ready");
    expect(msl.admissionKindsCount).toBe(4);
    expect(msl.onlyUngovernedCoreLiftsCompactFloor).toBe(true);
    expect(msl.podCoresAndNoCoreRomAlwaysGoverned).toBe(true);
    expect(msl.admissionsAreBlackBoxEvidenceOnly).toBe(true);
    expect(msl.romFallbackSkipsDraftAndLicenseAdmissions).toBe(true);
    expect(msl.rules).toHaveLength(3);
    expect(msl.checkMindsCommand).toBe("+minds");
    expect(msl.checkCoreCommand).toBe("+core");
    expect(msl.checkSortiePlansCommand).toBe("+sortie/plans");

    // 2. Mind Parameter Schema Bounds & 6 Integer Widget Kinds
    const sch = buildMindParameterSchemaRulesAdvisor({});
    expect(sch.status).toBe("mind_parameter_schema_rules_ready");
    expect(sch.maxSchemaBytes).toBe(65536);
    expect(sch.maxSections).toBe(16);
    expect(sch.maxFields).toBe(64);
    expect(sch.maxChoices).toBe(32);
    expect(sch.maxHitWithinMs).toBe(300000);
    expect(sch.widgetKindsCount).toBe(6);
    expect(sch.rules).toHaveLength(3);
    expect(sch.checkMindsCommand).toBe("+minds");
    expect(sch.checkCoreCommand).toBe("+core");
    expect(sch.checkSortiePlansCommand).toBe("+sortie/plans");
  });

  it("Wave TV: computes target condition scan zero-leak rules and core class live hardware hierarchy", () => {
    // 1. Target Condition Scan Bands & 13-Byte Zero-Leak Reading
    const scn = buildTargetConditionScanRulesAdvisor({});
    expect(scn.status).toBe("target_condition_scan_rules_ready");
    expect(scn.maxScannedSections).toBe(16);
    expect(scn.conditionBandsCount).toBe(4);
    expect(scn.conditionTiersCount).toBe(4);
    expect(scn.readingBytesSize).toBe(13);
    expect(scn.requiresClassifiedContactAndGoesStale).toBe(true);
    expect(scn.rules).toHaveLength(3);
    expect(scn.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(scn.checkTvCommand).toBe("+tv");
    expect(scn.checkMindsCommand).toBe("+minds");

    // 2. Core Class Hierarchy & Live Hardware Read Authority
    const cor = buildCoreClassHierarchyRulesAdvisor({});
    expect(cor.status).toBe("core_class_hierarchy_rules_ready");
    expect(cor.coreClassesCount).toBe(4);
    expect(cor.maxConditionSlots).toBe(6);
    expect(cor.readLiveOffUnitNeverCopiedAtCheckout).toBe(true);
    expect(cor.effectiveMindClassIsMinOfRatedAndCore).toBe(true);
    expect(cor.noCoreOfAnyClassIssuesDetachmentOrders).toBe(true);
    expect(cor.rules).toHaveLength(3);
    expect(cor.checkCoreCommand).toBe("+core");
    expect(cor.checkMindsCommand).toBe("+minds");
    expect(cor.checkBayCommand).toBe("+bay ship");
  });

  it("Wave TW: computes player-to-player hull sale gates and owned-hull provenance rules", () => {
    // 1. Player-to-Player Hull Sale, State Digest & Hold Re-Home
    const sal = buildPlayerHullSaleRulesAdvisor({});
    expect(sal.status).toBe("player_hull_sale_rules_ready");
    expect(sal.hullCatalogPack).toBe("tacsim.hulls");
    expect(sal.coredHullRoutedToPrivateCoreOffer).toBe(true);
    expect(sal.localDockedEmptyHoldAndNoOccupantsRequired).toBe(true);
    expect(sal.stateDigestBlocksPostQuoteStripOrFit).toBe(true);
    expect(sal.holdVaultRehomedToBuyerAtomically).toBe(true);
    expect(sal.rules).toHaveLength(3);
    expect(sal.checkMarketCommand).toBe("+market");
    expect(sal.checkShipCommand).toBe("+ship");
    expect(sal.checkCoreCommand).toBe("+core");

    // 2. Owned-Hull Register, Provenance & Org unit.deploy Helm
    const own = buildOwnedHullProvenanceRulesAdvisor({});
    expect(own.status).toBe("owned_hull_provenance_rules_ready");
    expect(own.maxProvenanceParts).toBe(16);
    expect(own.separateFromProgramSeedPool).toBe(true);
    expect(own.provenancePinsDesignDigestKitAndPartLots).toBe(true);
    expect(own.orgDeployGrantEnablesNonOfficerHelm).toBe(true);
    expect(own.singleOrgFlyerAtATime).toBe(true);
    expect(own.rules).toHaveLength(3);
    expect(own.checkShipCommand).toBe("+ship");
    expect(own.checkYardCommand).toBe("+yard");
    expect(own.checkCoopCommand).toBe("+coop");
  });

  it("Wave TX: computes carrier damage consequence table and governed core private resale rules", () => {
    // 1. Carrier Damage Consequence Table & 500‰ Tug Floor
    const dmg = buildCarrierDamageConsequenceRulesAdvisor({});
    expect(dmg.status).toBe("carrier_damage_consequence_rules_ready");
    expect(dmg.carrierPartsCount).toBe(2);
    expect(dmg.carrierLossKindsCount).toBe(4);
    expect(dmg.tugSharePermille).toBe(500);
    expect(dmg.hullLossWrecksBayRigsAndStrandsCrew).toBe(true);
    expect(dmg.unknownSchemaFailsClosedRefusingLift).toBe(true);
    expect(dmg.rules).toHaveLength(3);
    expect(dmg.checkShipCommand).toBe("+ship");
    expect(dmg.checkBayCommand).toBe("+bay ship");
    expect(dmg.checkSalvageCommand).toBe("+salvage");

    // 2. Governed Core Private Resale & 28-Day Offer Union
    const rsl = buildGovernedCoreResaleRulesAdvisor({});
    expect(rsl.status).toBe("governed_core_resale_rules_ready");
    expect(rsl.offerValidityIcDays).toBe(28);
    expect(rsl.venueCutPercent).toBe(3);
    expect(rsl.registryLevyPercent).toBe(1);
    expect(rsl.atomicThreeLegAcceptUnion).toBe(true);
    expect(rsl.storedCoreRequiresSameRoomLocalDelivery).toBe(true);
    expect(rsl.rules).toHaveLength(3);
    expect(rsl.checkCoreCommand).toBe("+core");
    expect(rsl.checkShipCommand).toBe("+ship");
    expect(rsl.checkMarketCommand).toBe("+market");
  });

  it("Wave TY: computes squad signal deliberation rules and self-contained ground replay tape bounds", () => {
    // 1. Squad Signal Contacts & Arena-Time Deliberation Floor
    const sig = buildSquadSignalContactsRulesAdvisor({});
    expect(sig.status).toBe("squad_signal_contacts_rules_ready");
    expect(sig.maxSignalContacts).toBe(12);
    expect(sig.signalReasonsCount).toBe(3);
    expect(sig.deliberationFloorEnforcedInArenaTime).toBe(true);
    expect(sig.neverBlocksPulseOnProviderFailure).toBe(true);
    expect(sig.memberOrdinalsHideRawObjectIdsAndObjectiveClock).toBe(true);
    expect(sig.rules).toHaveLength(3);
    expect(sig.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(sig.checkSortieCrewCommand).toBe("+sortie/crew");
    expect(sig.checkMindsCommand).toBe("+minds");

    // 2. Self-Contained Ground Replay Tape Bounds
    const rpl = buildGroundReplayTapeBoundsRulesAdvisor({});
    expect(rpl.status).toBe("ground_replay_tape_bounds_rules_ready");
    expect(rpl.maxCells).toBe(1048576);
    expect(rpl.maxNodes).toBe(4096);
    expect(rpl.maxHomes).toBe(26);
    expect(rpl.maxWordBytes).toBe(128);
    expect(rpl.zeroLiveContentLookupOnReplay).toBe(true);
    expect(rpl.rules).toHaveLength(3);
    expect(rpl.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(rpl.checkGroundChartCommand).toBe("+chart/ground");
    expect(rpl.checkTvCommand).toBe("+tv");
  });

  it("Wave TZ: computes hull black-box ledger reserve rules and field atomic admission handoff gates", () => {
    // 1. Hull Black-Box Ledger & Open/Close Pair Reserve
    const blk = buildHullBlackBoxLedgerRulesAdvisor({});
    expect(blk.status).toBe("hull_black_box_ledger_rules_ready");
    expect(blk.provisionalMaxLinesPerHull).toBe(4096);
    expect(blk.openNeedsTwoFreeLinesCloseNeedsOne).toBe(true);
    expect(blk.epochHostsCount).toBe(2);
    expect(blk.appendsRideAuthoritativeActBundle).toBe(true);
    expect(blk.poolAdmissionRecordedNeverRefused).toBe(true);
    expect(blk.rules).toHaveLength(3);
    expect(blk.checkTvCommand).toBe("+tv");
    expect(blk.checkShipCommand).toBe("+ship");
    expect(blk.checkMindsCommand).toBe("+minds");

    // 2. Field Atomic Admission, Absent Handoff & Closing Tombstone
    const adm = buildFieldAdmissionAbsentRulesAdvisor({});
    expect(adm.status).toBe("field_admission_absent_rules_ready");
    expect(adm.coarseFieldTickSeconds).toBe(1);
    expect(adm.linkLossGraceMinutes).toBe(5);
    expect(adm.zeroPartialAdmissionOnRefusal).toBe(true);
    expect(adm.durableClosingTombstonePreventsCrashReadmit).toBe(true);
    expect(adm.absentCheckoutsSeatFirstThenHandoverBeforePulse).toBe(true);
    expect(adm.rules).toHaveLength(3);
    expect(adm.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(adm.checkTvCommand).toBe("+tv");
    expect(adm.checkGroundChartCommand).toBe("+chart/ground");
  });

  it("Wave UA: computes field demotion IC void rules and cockpit ejection capture draw rules", () => {
    // 1. Field Demotion Condition Return, Remains & IC Void Snapshot Rule
    const cls = buildFieldDemotionVoidRulesAdvisor({});
    expect(cls.status).toBe("field_demotion_void_rules_ready");
    expect(cls.usesIcConditionPlanNeverOocDiff).toBe(true);
    expect(cls.irrecoverableRigDropsRemainsCarrierStaysWreck).toBe(true);
    expect(cls.voidEndReturnsLastWorldSnapshotZeroStandingWrite).toBe(true);
    expect(cls.friendlyFireStandingVoidableByShooterLeader).toBe(true);
    expect(cls.absentOwnersNotifiedAndMailedOnLoss).toBe(true);
    expect(cls.rules).toHaveLength(3);
    expect(cls.checkTvCommand).toBe("+tv");
    expect(cls.checkSalvageCommand).toBe("+salvage");
    expect(cls.checkSortiePlansCommand).toBe("+sortie/plans");

    // 2. Doomed-Unit Cockpit Ejection & Deterministic Capture Draw
    const ejc = buildFieldEjectionCaptureRulesAdvisor({});
    expect(ejc.status).toBe("field_ejection_capture_rules_ready");
    expect(ejc.seatedInsideCockpitRequiredRemoteRefused).toBe(true);
    expect(ejc.doomedRequiresUnableToReturnOrDamagedControl).toBe(true);
    expect(ejc.deterministicFnv1aCaptureDrawOverCarrierHolder).toBe(true);
    expect(ejc.releasesSeatImmediatelyAndHoldsBodyInCockpitUntilPickup).toBe(true);
    expect(ejc.restartDropsRamPendingRequestCleanly).toBe(true);
    expect(ejc.rules).toHaveLength(3);
    expect(ejc.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(ejc.checkSortieCrewCommand).toBe("+sortie/crew");
    expect(ejc.checkShipCommand).toBe("+ship");
  });

  it("Wave UB: computes fixture raider lifecycle rules and detachment roster chat gate rules", () => {
    // 1. Fixture Raider Deployment, Carrier Lift & Withdrawal Fence
    const rdr = buildFixtureRaiderLifecycleRulesAdvisor({});
    expect(rdr.status).toBe("fixture_raider_lifecycle_rules_ready");
    expect(rdr.launchSpreadCellsChebyshev).toBe(4);
    expect(rdr.rampReachCellsChebyshev).toBe(4);
    expect(rdr.noRespawnWhileAnyHullStands).toBe(true);
    expect(rdr.doctrineNeverOpensFieldWithoutExplicitMark).toBe(true);
    expect(rdr.carrierAutoLiftsOnceAllLaunchedUnitsAboardOrDown).toBe(true);
    expect(rdr.rules).toHaveLength(3);
    expect(rdr.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(rdr.checkGroundChartCommand).toBe("+chart/ground");
    expect(rdr.checkTvCommand).toBe("+tv");

    // 2. Detachment Roster Chat Gate, Slot Membership & Captive Gag
    const cht = buildDetachmentChatGateRulesAdvisor({});
    expect(cht.status).toBe("detachment_chat_gate_rules_ready");
    expect(cht.rosterChannelPrefix).toBe("dt:");
    expect(cht.captiveGaggedOnDetachmentRadioWithoutLosingMembership).toBe(true);
    expect(cht.slotHoldersOnlyOrganizerWithoutSlotRefused).toBe(true);
    expect(cht.firstCallRequestsChannelSetupBeforeSending).toBe(true);
    expect(cht.ordersAndWilcoRemainSeparateCommands).toBe(true);
    expect(cht.rules).toHaveLength(3);
    expect(cht.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(cht.checkSortieCrewCommand).toBe("+sortie/crew");
    expect(cht.checkTvCommand).toBe("+tv");
  });

  it("Wave UC: computes OOC practice detachment host rules and site ground LRU cache peek rules", () => {
    // 1. OOC Practice Detachment Host & 6-Unit Group Scope
    const prc = buildPracticeDetachmentHostRulesAdvisor({});
    expect(prc.status).toBe("practice_detachment_host_rules_ready");
    expect(prc.practiceGroupSizeUnits).toBe(6);
    expect(prc.ramOnlyFreshAdmissionNoncePerRestart).toBe(true);
    expect(prc.requiresLiveSeatedStationAndOptIn).toBe(true);
    expect(prc.failedRefreshClosesOldAuthorityAdmission).toBe(true);
    expect(prc.blueSideOffsetSeparatesDetachmentIds).toBe(true);
    expect(prc.rules).toHaveLength(3);
    expect(prc.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(prc.checkSortieCrewCommand).toBe("+sortie/crew");
    expect(prc.checkMindsCommand).toBe("+minds");

    // 2. Site Ground Composite LRU Cache & Non-Building Peek Rules
    const gnd = buildSiteGroundCacheRulesAdvisor({});
    expect(gnd.status).toBe("site_ground_cache_rules_ready");
    expect(gnd.siteCacheCapacity).toBe(16);
    expect(gnd.siteCellCm).toBe(1000);
    expect(gnd.structuralCaptureEqualityAvoidsRehashing).toBe(true);
    expect(gnd.nonBuildingPeekWarmsOneSitePerSurfaceTick).toBe(true);
    expect(gnd.siteTruthNeverSerializes).toBe(true);
    expect(gnd.rules).toHaveLength(3);
    expect(gnd.checkGroundChartCommand).toBe("+chart/ground");
    expect(gnd.checkTvCommand).toBe("+tv");
    expect(gnd.checkSurveyCommand).toBe("+survey");
  });

  it("Wave UD: computes scoped survey commission facts privacy and pilot/mind view parity rules", () => {
    // 1. Scoped Survey Commission Facts & Zero-Chart-Leak Provider
    const fct = buildScopedSurveyFactsRulesAdvisor({});
    expect(fct.status).toBe("scoped_survey_facts_rules_ready");
    expect(fct.providerNamespace).toBe("tacsim.survey");
    expect(fct.factKindsCount).toBe(2);
    expect(fct.alwaysRequiresExactContractScope).toBe(true);
    expect(fct.zeroChartDataExposedInFactDescriptor).toBe(true);
    expect(fct.producerAndEconomyReaderHandlesIsolated).toBe(true);
    expect(fct.rules).toHaveLength(3);
    expect(fct.checkSurveyCommand).toBe("+survey");
    expect(fct.checkGroundChartCommand).toBe("+chart/ground");
    expect(fct.checkTvCommand).toBe("+tv");

    // 2. Pilot/Mind Single-Formatter Parity & Hysteresis Range View
    const vw = buildPilotMindViewParityRulesAdvisor({});
    expect(vw.status).toBe("pilot_mind_view_parity_rules_ready");
    expect(vw.viewGlyphsCount).toBe(4);
    expect(vw.singleFormatterSharedByPilotAndMind).toBe(true);
    expect(vw.separateRangeHysteresisCadencesPerReader).toBe(true);
    expect(vw.hidesTargetObjIdNameAndUnknownTeam).toBe(true);
    expect(vw.includesAspectWordAndDefaultWeaponOdds).toBe(true);
    expect(vw.rules).toHaveLength(3);
    expect(vw.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(vw.checkMindsCommand).toBe("+minds");
    expect(vw.checkTvCommand).toBe("+tv");
  });

  it("Wave UE: computes Isidis propellant stockpile arm rules and Concession front clock rules", () => {
    // 1. Isidis Propellant Stockpile & Freeport Supply Arm
    const stk = buildIsidisStockpileArmRulesAdvisor({});
    expect(stk.status).toBe("isidis_stockpile_arm_rules_ready");
    expect(stk.stockpileThresholdTonnes).toBe(2905);
    expect(stk.armHaulTonnes).toBe(30);
    expect(stk.armHaulFeeCredits).toBe(600);
    expect(stk.armEscortFeeCredits).toBe(400);
    expect(stk.armMonthlyCapCredits).toBe(20000);
    expect(stk.fallbackIcDays).toBe(14);
    expect(stk.rules).toHaveLength(3);
    expect(stk.checkMarketCommand).toBe("+market");
    expect(stk.checkChartCommand).toBe("+chart");
    expect(stk.checkShipCommand).toBe("+ship");

    // 2. Isidis Concession Review & Hold the Concession Front Clocks
    const cnc = buildIsidisConcessionFrontsRulesAdvisor({});
    expect(cnc.status).toBe("isidis_concession_fronts_rules_ready");
    expect(cnc.concessionSegments).toBe(6);
    expect(cnc.concessionStartsAt).toBe(2);
    expect(cnc.icMonthDays).toBe(30);
    expect(cnc.assemblyTickSeconds).toBe(60);
    expect(cnc.freeportFlaggedSeizureAdvancesReview).toBe(true);
    expect(cnc.rules).toHaveLength(3);
    expect(cnc.checkChartCommand).toBe("+chart");
    expect(cnc.checkMarketCommand).toBe("+market");
    expect(cnc.checkCoopCommand).toBe("+coop");
  });

  it("Wave UF: computes unattended House mind attestation rules and IC corridor return anti-skip rules", () => {
    // 1. Unattended House Mind Attestation Tick & Unattestable Lapse
    const att = buildHouseMindAttestationRulesAdvisor({});
    expect(att.status).toBe("house_mind_attestation_rules_ready");
    expect(att.attestationTickSeconds).toBe(5);
    expect(att.maxReadsPerFire).toBe(4);
    expect(att.maxAttestTriesPerGeneration).toBe(3);
    expect(att.unattestableAndRevokedNeverSubmitted).toBe(true);
    expect(att.zeroDurableMemoryCuratorRaceSafe).toBe(true);
    expect(att.rules).toHaveLength(3);
    expect(att.checkMindsCommand).toBe("+minds");
    expect(att.checkCoreCommand).toBe("+core");
    expect(att.checkMarketCommand).toBe("+market");

    // 2. IC/OOC Corridor Return Rule & Anti-Passage-Skip Stamp
    const ret = buildIcCorridorReturnRulesAdvisor({});
    expect(ret.status).toBe("ic_corridor_return_rules_ready");
    expect(ret.corridorPortsCount).toBe(6);
    expect(ret.footRoutePortsCount).toBe(1);
    expect(ret.unregisteredMarkersPreventSetForgery).toBe(true);
    expect(ret.blocksGlobalLimboExitsAndPassageSkip).toBe(true);
    expect(ret.oocRefusedInPodRunningFieldShipOrCustody).toBe(true);
    expect(ret.rules).toHaveLength(3);
    expect(ret.checkChartCommand).toBe("+chart");
    expect(ret.checkShipCommand).toBe("+ship");
    expect(ret.checkPassageCommand).toBe("+passage");
  });

  it("Wave UG: computes crew discharge settlement rules and port medical room facility rules", () => {
    // 1. Hired Crew Discharge, Final-Day Wage Settlement & Debt Fallback
    const dsc = buildCrewDischargeSettlementRulesAdvisor({});
    expect(dsc.status).toBe("crew_discharge_settlement_rules_ready");
    expect(dsc.employerOnlyAtPortStation).toBe(true);
    expect(dsc.neverRefusedForWantOfMoneyDebtFallback).toBe(true);
    expect(dsc.wholeCurrentIcDayPlusArrearsSettled).toBe(true);
    expect(dsc.refusesCaptiveOpenFieldOrActiveSortie).toBe(true);
    expect(dsc.vacatesSeatsAndReturnsToHirePoolRoom).toBe(true);
    expect(dsc.rules).toHaveLength(3);
    expect(dsc.checkCrewCommand).toBe("+sortie/crew");
    expect(dsc.checkPlansCommand).toBe("+sortie/plans");
    expect(dsc.checkShipCommand).toBe("+ship");

    // 2. Port Medical Room Facility & Bed Capacity Rules
    const med = buildPortMedicalFacilityRulesAdvisor({});
    expect(med.status).toBe("port_medical_facility_rules_ready");
    expect(med.capabilityWord).toBe("medical");
    expect(med.bedsStoredAsFacilityMaximumSlots).toBe(true);
    expect(med.cannotShareWorkshopRoom).toBe(true);
    expect(med.zeroBedsReturnedWhenPortHasNone).toBe(true);
    expect(med.preflightRefusesMismatchedExistingFacility).toBe(true);
    expect(med.rules).toHaveLength(3);
    expect(med.checkCrewCommand).toBe("+sortie/crew");
    expect(med.checkShipCommand).toBe("+ship");
    expect(med.checkChartCommand).toBe("+chart");
  });

  it("Wave UH: computes arena runtime card/ROM floor rules and underwriting policy chain CloseProof rules", () => {
    // 1. Arena Runtime Separate Card/ROM Compact Floors & Deferred Renewal
    const rnt = buildArenaRuntimeFloorsRulesAdvisor({});
    expect(rnt.status).toBe("arena_runtime_floors_rules_ready");
    expect(rnt.maxManualRuleSlots).toBe(6);
    expect(rnt.ungovernedCardsFloorLiftsToZeroWhileRomHoldsFloor).toBe(true);
    expect(rnt.wreckedHullsNeverPermittedNonMindManualOnly).toBe(true);
    expect(rnt.renewalBoundaryStrictlyHalfOpenNoStaleTruth).toBe(true);
    expect(rnt.samplePeriodMustMatchLiveCoreCadence).toBe(true);
    expect(rnt.rules).toHaveLength(3);
    expect(rnt.checkMindsCommand).toBe("+minds");
    expect(rnt.checkCoreCommand).toBe("+core");
    expect(rnt.checkPlansCommand).toBe("+sortie/plans");

    // 2. Underwriting Policy Chain, Byte Bounds & Audited CloseProof
    const pol = buildUnderwritingPolicyChainRulesAdvisor({});
    expect(pol.status).toBe("underwriting_policy_chain_rules_ready");
    expect(pol.policyMaxBytes).toBe(81920);
    expect(pol.terminalMaxBytes).toBe(16384);
    expect(pol.receiptMaxBytes).toBe(8192);
    expect(pol.exposureAndHullMaxBytes).toBe(4096);
    expect(pol.monotonePerHullSequenceRetainedAfterRelease).toBe(true);
    expect(pol.closeProofRecheckedAndImmutableWindowEvaluated).toBe(true);
    expect(pol.rules).toHaveLength(3);
    expect(pol.checkShipCommand).toBe("+ship");
    expect(pol.checkCreditCommand).toBe("+credit");
    expect(pol.checkMarketCommand).toBe("+market");
  });

  it("Wave UI: computes underwriting pre-money capacity rules and relay billing grace/cure rules", () => {
    // 1. Underwriting Pre-Money Capacity Accounting Across 5 State Families
    const cap = buildUnderwritingPreMoneyCapacityRulesAdvisor({});
    expect(cap.status).toBe("underwriting_pre_money_capacity_rules_ready");
    expect(cap.checkedStateFamiliesCount).toBe(5);
    expect(cap.reservedCloseProofSlotBytes).toBe(4096);
    expect(cap.schemaVersionRequired).toBe(1);
    expect(cap.accountingRunsBeforeMoneyMoves).toBe(true);
    expect(cap.nullAccountingSlotsNeverPersisted).toBe(true);
    expect(cap.rules).toHaveLength(3);
    expect(cap.checkShipCommand).toBe("+ship");
    expect(cap.checkCreditCommand).toBe("+credit");
    expect(cap.checkMarketCommand).toBe("+market");

    // 2. Relay Billing Authority, 1-Period Grace & Cure Rules
    const bil = buildRelayBillingGraceRulesAdvisor({});
    expect(bil.status).toBe("relay_billing_grace_rules_ready");
    expect(bil.ownerNamespace).toBe("relay.billing");
    expect(bil.maxRecognizedGovernments).toBe(8);
    expect(bil.gracePeriodsCount).toBe(1);
    expect(bil.sovereignRequiresRecognizedGovernmentOrg).toBe(true);
    expect(bil.inactiveOrgPausesAndOrphanObligationRefusesBoot).toBe(true);
    expect(bil.rules).toHaveLength(3);
    expect(bil.checkRelayFleetCommand).toBe("+relayfleet");
    expect(bil.checkCreditCommand).toBe("+credit");
    expect(bil.checkCoopCommand).toBe("+coop");
  });

  it("Wave UJ: computes underwriting precommit custody fence rules and conduct qualification rules", () => {
    // 1. Underwriting Precommit Custody & Current-Issuer Fence
    const fnc = buildUnderwritingPrecommitFenceRulesAdvisor({});
    expect(fnc.status).toBe("underwriting_precommit_fence_rules_ready");
    expect(fnc.checkedIntentVariantsCount).toBe(3);
    expect(fnc.refusalOnlyReturnsStaleOnDrift).toBe(true);
    expect(fnc.rechecksDepartureOrCloseLiveAtPrecommit).toBe(true);
    expect(fnc.verifiesIssuerReferencesAndPayerAccountsFresh).toBe(true);
    expect(fnc.rechecksCurrentConductTrialProofWhenPresent).toBe(true);
    expect(fnc.rules).toHaveLength(3);
    expect(fnc.checkShipCommand).toBe("+ship");
    expect(fnc.checkCreditCommand).toBe("+credit");
    expect(fnc.checkMarketCommand).toBe("+market");

    // 2. Underwriting Conduct Qualification Selectors & Single-Profile Proof
    const qlf = buildUnderwritingConductQualificationRulesAdvisor({});
    expect(qlf.status).toBe("underwriting_conduct_qualification_rules_ready");
    expect(qlf.maxProductSelectionsAndApprovalsPerProduct).toBe(16);
    expect(qlf.safeConductRolesCount).toBe(2);
    expect(qlf.requiresSingleSelectedGovernedScriptedProfile).toBe(true);
    expect(qlf.decodedApprovalAloneNeverPublishesWithoutRollProof).toBe(true);
    expect(qlf.multiProfileCatalogPresenceInsufficient).toBe(true);
    expect(qlf.rules).toHaveLength(3);
    expect(qlf.checkMindsCommand).toBe("+minds");
    expect(qlf.checkShipCommand).toBe("+ship");
    expect(qlf.checkMarketCommand).toBe("+market");
  });

  it("Wave UK: computes relay message reservation rules and relay foundry blank/pair cap rules", () => {
    // 1. Relay Message Commerce Reservations & First-TX Capture
    const cmr = buildRelayCommerceReservationRulesAdvisor({});
    expect(cmr.status).toBe("relay_commerce_reservation_rules_ready");
    expect(cmr.reservationPurpose).toBe("relay.message");
    expect(cmr.operatingAccountName).toBe("Malapert Exchange/operating");
    expect(cmr.terminalHoldRetentionRealDays).toBe(7);
    expect(cmr.capturesAtFirstTransmissionOrReleasesUnconsumed).toBe(true);
    expect(cmr.bootRefusesOrphanReservationsAndSecondCapitalization).toBe(true);
    expect(cmr.rules).toHaveLength(3);
    expect(cmr.checkRelayFleetCommand).toBe("+relayfleet");
    expect(cmr.checkCreditCommand).toBe("+credit");
    expect(cmr.checkMarketCommand).toBe("+market");

    // 2. Relay Foundry Blank Stocking, Pair Cap & Cradle Retention
    const fnd = buildRelayFoundryBlanksRulesAdvisor({});
    expect(fnd.status).toBe("relay_foundry_blanks_rules_ready");
    expect(fnd.manufacturePackVersion).toBe(2);
    expect(fnd.initialStaffStockBlanks).toBe(8);
    expect(fnd.defaultInstallablePrivatePairs).toBe(13);
    expect(fnd.nodesConsumedPerPrivatePair).toBe(2);
    expect(fnd.dismountedFleetPairRetainsOriginalCradles).toBe(true);
    expect(fnd.rules).toHaveLength(3);
    expect(fnd.checkRelayPairCommand).toBe("+relaypair");
    expect(fnd.checkRelayStockCommand).toBe("+relaypair");
    expect(fnd.checkRelayFleetCommand).toBe("+relayfleet");
  });

  it("Wave UL: computes field carrier pad admission rules and crew custody/extraction/treatment rules", () => {
    // 1. Field Carrier Pad Admission, Cell Unstack & Live Leave-Behind Lift
    const car = buildFieldCarrierAdmissionRulesAdvisor({});
    expect(car.status).toBe("field_carrier_admission_rules_ready");
    expect(car.padSpreadRadiusCells).toBe(8);
    expect(car.admissionUnstackRadiusCells).toBe(4);
    expect(car.queuedDepartureBlockedRequiresLiveLeaveConfirm).toBe(true);
    expect(car.carrierMindAlwaysHoldsAndNeverLifts).toBe(true);
    expect(car.departureRefusalPreservesFogOfWar).toBe(true);
    expect(car.rules).toHaveLength(3);
    expect(car.checkShipCommand).toBe("+ship");
    expect(car.checkTvCommand).toBe("+tv");
    expect(car.checkPlansCommand).toBe("+sortie/plans");

    // 2. Field Crew Condition, Custody Gate, Extraction & Port Medical Treatment
    const crw = buildFieldCrewCustodyExtractionRulesAdvisor({});
    expect(crw.status).toBe("field_crew_custody_extraction_rules_ready");
    expect(crw.controlSectionsCount).toBe(3);
    expect(crw.locationVariantsCount).toBe(6);
    expect(crw.fallbackExtractionPort).toBe("stickney");
    expect(crw.leavingPortResetsTreatmentClockInFull).toBe(true);
    expect(crw.nonFriendLoadCapturesPcReturnsHiredNpcToPool).toBe(true);
    expect(crw.rules).toHaveLength(3);
    expect(crw.checkCrewCommand).toBe("+sortie/crew");
    expect(crw.checkShipCommand).toBe("+ship");
    expect(crw.checkChartCommand).toBe("+chart");
  });

  it("Wave UM: computes field NPC orders/lapse rules and demotion standing/friendly-fire void rules", () => {
    // 1. Field NPC Order Execution, Fire-Lease Gate & Absent-Leader Lapse
    const ord = buildFieldNpcOrdersLapseRulesAdvisor({});
    expect(ord.status).toBe("field_npc_orders_lapse_rules_ready");
    expect(ord.enforcesFireChannelLeaseHoldFireGate).toBe(true);
    expect(ord.repliesReadRecipientOwnFrameNeverObjectiveTruth).toBe(true);
    expect(ord.pressingOrdersLapseDurablyWhenLeaderGone).toBe(true);
    expect(ord.concentrateRevertsToPriorOrderOnTargetLoss).toBe(true);
    expect(ord.lapsedUnitStandsStillAndAnswersOnlyIfHit).toBe(true);
    expect(ord.rules).toHaveLength(3);
    expect(ord.checkCrewCommand).toBe("+sortie/crew");
    expect(ord.checkPlansCommand).toBe("+sortie/plans");
    expect(ord.checkTvCommand).toBe("+tv");

    // 2. Field Demotion Standing Cap & Friendly-Fire Void Windows
    const std = buildFieldDemotionStandingVoidRulesAdvisor({});
    expect(std.status).toBe("field_demotion_standing_void_rules_ready");
    expect(std.standingPerRoundDelta).toBe(-1);
    expect(std.standingPerPairFieldCap).toBe(-10);
    expect(std.connectedVoidWindowIcSeconds).toBe(600);
    expect(std.absentLeaderVoidWindowIcDays).toBe(28);
    expect(std.privateMarkAndVoidFieldWriteZeroStanding).toBe(true);
    expect(std.rules).toHaveLength(3);
    expect(std.checkCoopCommand).toBe("+coop");
    expect(std.checkPlansCommand).toBe("+sortie/plans");
    expect(std.checkShipCommand).toBe("+ship");
  });

  it("Wave UN: computes field 3-step recovery exit rules and field posture sync rules", () => {
    // 1. Field 3-Step Recovery Exit, Durable owed_exits & CarrierLost Gate
    const ext = buildFieldRecoveryExitStepsRulesAdvisor({});
    expect(ext.status).toBe("field_recovery_exit_steps_rules_ready");
    expect(ext.exitPipelineStepsCount).toBe(3);
    expect(ext.rampProximityMaxCells).toBe(1);
    expect(ext.continuationVariantsCount).toBe(8);
    expect(ext.owedExitsDurableAcrossRestart).toBe(true);
    expect(ext.carrierLostBlocksRampExitAndPadNeverExits).toBe(true);
    expect(ext.rules).toHaveLength(3);
    expect(ext.checkTvCommand).toBe("+tv");
    expect(ext.checkPlansCommand).toBe("+sortie/plans");
    expect(ext.checkShipCommand).toBe("+ship");

    // 2. Field Unit Posture Sync, 10 s Non-Default Refresh & Carrier Pad Hold
    const pst = buildFieldPostureSyncRulesAdvisor({});
    expect(pst.status).toBe("field_posture_sync_rules_ready");
    expect(pst.nonDefaultRefreshWallSeconds).toBe(10);
    expect(pst.carrierOnPadAlwaysToldHold).toBe(true);
    expect(pst.recordOverridesSnapshotAtResume).toBe(true);
    expect(pst.hiredNpcCrewCarriesNoPlayerTag).toBe(true);
    expect(pst.demotionLeavesUnitPostureRecordIntact).toBe(true);
    expect(pst.rules).toHaveLength(3);
    expect(pst.checkTvCommand).toBe("+tv");
    expect(pst.checkShipCommand).toBe("+ship");
    expect(pst.checkPlansCommand).toBe("+sortie/plans");
  });

  it("Wave UO: computes own-sensor field testimony rules and verified private mind replay rules", () => {
    // 1. Field Own-Sensor Contact Testimony & Admission-Pilot Attribution
    const tst = buildFieldOwnSensorTestimonyRulesAdvisor({});
    expect(tst.status).toBe("field_own_sensor_testimony_rules_ready");
    expect(tst.requiresOwnSensorClassifyDrawLabel).toBe(true);
    expect(tst.meshSharesAndDetectedBlipsEarnNothing).toBe(true);
    expect(tst.creditsAdmissionPilotElsePartyLeader).toBe(true);
    expect(tst.midFieldBoarderEarnsFromNextAdmission).toBe(true);
    expect(tst.persistsPerChunkLosingAtMostUnshippedTail).toBe(true);
    expect(tst.rules).toHaveLength(3);
    expect(tst.checkPlansCommand).toBe("+sortie/plans");
    expect(tst.checkTvCommand).toBe("+tv");
    expect(tst.checkMindsCommand).toBe("+minds");

    // 2. Verified Private Mind Replay, EngineStamp Lock & Settled-Barrier Fork
    const rsm = buildMindVerifiedResimulationRulesAdvisor({});
    expect(rsm.status).toBe("mind_verified_resimulation_rules_ready");
    expect(rsm.engineStampComponentsCount).toBe(5);
    expect(rsm.artifactHashDomain).toBe("tacsim-tape-artifact-v1");
    expect(rsm.rejectsExtraTailChunksAndEngineDrift).toBe(true);
    expect(rsm.hidesArenaDuringPartialPulseAndForksSettledOnly).toBe(true);
    expect(rsm.neverTouchesLiveWorldProviderHullOrLlm).toBe(true);
    expect(rsm.rules).toHaveLength(3);
    expect(rsm.checkMindsCommand).toBe("+minds");
    expect(rsm.checkCoreCommand).toBe("+core");
    expect(rsm.checkPlansCommand).toBe("+sortie/plans");
  });

  it("Wave UP: computes mind order-loss probe rules and unwarranted Registry chronicle rules", () => {
    // 1. Mind Rating Order-Loss Probes (Armed/Unarmed, 4 Phases & 64 Thinks)
    const lss = buildMindOrderLossProbesRulesAdvisor({});
    expect(lss.status).toBe("mind_order_loss_probes_rules_ready");
    expect(lss.observedPhasesCount).toBe(4);
    expect(lss.maximumThinksBudget).toBe(64);
    expect(lss.trackedFactBitsCount).toBe(8);
    expect(lss.creditsFactsOnlyAfterAnswerLands).toBe(true);
    expect(lss.expiryBudgetCoversTtlPlusOneFullPass).toBe(true);
    expect(lss.rules).toHaveLength(3);
    expect(lss.checkMindsCommand).toBe("+minds");
    expect(lss.checkCoreCommand).toBe("+core");
    expect(lss.checkPlansCommand).toBe("+sortie/plans");

    // 2. Unwarranted Core Inspection Chronicle & Red Dies Front Advance
    const unw = buildUnwarrantedRegistryChronicleRulesAdvisor({});
    expect(unw.status).toBe("unwarranted_registry_chronicle_rules_ready");
    expect(unw.tickIntervalSeconds).toBe(1);
    expect(unw.hullsPerTickLimit).toBe(64);
    expect(unw.findsRetainedPerHull).toBe(64);
    expect(unw.maxTrackedHulls).toBe(65536);
    expect(unw.publicCanonLineNamesNobodyAndAdvancesRedDies).toBe(true);
    expect(unw.rules).toHaveLength(3);
    expect(unw.checkMindsCommand).toBe("+minds");
    expect(unw.checkCoreCommand).toBe("+core");
    expect(unw.checkCoopCommand).toBe("+coop");
  });

  it("Wave UQ: computes workshop fork-material reader rules and authored draft connection-bound access rules", () => {
    // 1. Workshop Closed Roll Fork-Material Reader & Source Seam
    const frk = buildWorkshopForkMaterialReaderRulesAdvisor({});
    expect(frk.status).toBe("workshop_fork_material_reader_rules_ready");
    expect(frk.allowedRequesterOwner).toBe("roll");
    expect(frk.requiresActorSelfObjectPrincipal).toBe(true);
    expect(frk.rejectsPublicQueriesAndEditableSourceParams).toBe(true);
    expect(frk.builderRepeatsFullRevisionAndEnvelopeDigestCheck).toBe(true);
    expect(frk.sharesTacsimManifestOwnerReadValidator).toBe(true);
    expect(frk.rules).toHaveLength(3);
    expect(frk.checkMindsCommand).toBe("+minds");
    expect(frk.checkCoreCommand).toBe("+core");
    expect(frk.checkMarketCommand).toBe("+market");

    // 2. Workshop Fresh Marked-Draft & Saved-Revision Connection-Bound Access
    const acs = buildWorkshopAuthoredDraftAccessRulesAdvisor({});
    expect(acs.status).toBe("workshop_authored_draft_access_rules_ready");
    expect(acs.accessModesCount).toBe(3);
    expect(acs.savedRevisionEditAlwaysRefused).toBe(true);
    expect(acs.markedDraftsBoundToSameDispatchConnLease).toBe(true);
    expect(acs.markedRefusalNeverFallsBackToOriginalAccess).toBe(true);
    expect(acs.asyncJobsResolveFreshOperationReadAtCompletion).toBe(true);
    expect(acs.rules).toHaveLength(3);
    expect(acs.checkMindsCommand).toBe("+minds");
    expect(acs.checkCoreCommand).toBe("+core");
    expect(acs.checkPlansCommand).toBe("+sortie/plans");
  });

  it("Wave UR: computes hired crew boarding rules and 6-slot personnel readiness rules", () => {
    // 1. Hired Crew Ship Boarding & Pre-Clearance Locality Gate
    const brd = buildHiredCrewBoardingRulesAdvisor({});
    expect(brd.status).toBe("hired_crew_boarding_rules_ready");
    expect(brd.verifiesOwnLiveContractBeforeWhereaboutsCheck).toBe(true);
    expect(brd.endedOrPendingExitContractCannotReboard).toBe(true);
    expect(brd.requiresDockedShipAndBeforeDepartureClearance).toBe(true);
    expect(brd.requiresNpcAtSameDeparturePortStation).toBe(true);
    expect(brd.usesPassengerPhysicalBoardingPath).toBe(true);
    expect(brd.rules).toHaveLength(3);
    expect(brd.checkCrewCommand).toBe("+sortie/crew");
    expect(brd.checkShipCommand).toBe("+ship");
    expect(brd.checkPlansCommand).toBe("+sortie/plans");

    // 2. Detachment 6-Slot Personnel Readiness & Commander Scope Verification
    const prs = buildDetachmentPersonnelReadinessRulesAdvisor({});
    expect(prs.status).toBe("detachment_personnel_readiness_rules_ready");
    expect(prs.draftSlotCapacity).toBe(6);
    expect(prs.personnelIssueVariantsCount).toBe(5);
    expect(prs.commanderMustOccupyNpcSlotWithCommanderScope).toBe(true);
    expect(prs.contractCheckedBeforeWhereaboutsProbe).toBe(true);
    expect(prs.observationsGrantNoControlRecomputedAtLaunch).toBe(true);
    expect(prs.rules).toHaveLength(3);
    expect(prs.checkCrewCommand).toBe("+sortie/crew");
    expect(prs.checkPlansCommand).toBe("+sortie/plans");
    expect(prs.checkShipCommand).toBe("+ship");
  });

  it("Wave US: computes physical station proof projection rules and sortie field work receipt rules", () => {
    // 1. Detachment Physical Station Proof & Anti-Proxy Presence Projection
    const prj = buildPlanningPhysicalStationProofRulesAdvisor({});
    expect(prj.status).toBe("planning_physical_station_proof_rules_ready");
    expect(prj.presenceStatesCount).toBe(3);
    expect(prj.permissionStatesCount).toBe(3);
    expect(prj.remoteFocusAndProxyNeverProvePhysicalHelm).toBe(true);
    expect(prj.usesObjectIdsOnlyNeverLeaksInaccessibleNames).toBe(true);
    expect(prj.ephemeralPreimageRequiresFinalControlLeaseWitness).toBe(true);
    expect(prj.rules).toHaveLength(3);
    expect(prj.checkPlansCommand).toBe("+sortie/plans");
    expect(prj.checkTvCommand).toBe("+tv");
    expect(prj.checkShipCommand).toBe("+ship");

    // 2. Sortie NPC Field Work Causal Link & Source-Owned Completion Receipts
    const wrk = buildSortieFieldWorkReceiptsRulesAdvisor({});
    expect(wrk.status).toBe("sortie_field_work_receipts_rules_ready");
    expect(wrk.maxSequenceDigits).toBe(20);
    expect(wrk.fieldStepKindsCount).toBe(2);
    expect(wrk.advanceDriveMustMatchExactTargetCoords).toBe(true);
    expect(wrk.mineActMustMatchDeclaredOreFamilyWhenSet).toBe(true);
    expect(wrk.acknowledgmentNeverCountsAsExecutionReceipt).toBe(true);
    expect(wrk.rules).toHaveLength(3);
    expect(wrk.checkPlansCommand).toBe("+sortie/plans");
    expect(wrk.checkCrewCommand).toBe("+sortie/crew");
    expect(wrk.checkTvCommand).toBe("+tv");
  });

  it("Wave UT: computes storefront haul ask squaring rules and passenger bilateral escrow rules", () => {
    // 1. Storefront Haul Ask Squaring & Anti-Drift Accounting
    const car = buildHaulStorefrontAskSquaringRulesAdvisor({});
    expect(car.status).toBe("haul_storefront_ask_squaring_rules_ready");
    expect(car.adjustmentVariantsCount).toBe(3);
    expect(car.minimumStandingListingFloorUnits).toBe(1);
    expect(car.actsPerStockArmFire).toBe(1);
    expect(car.readsDurableLegsOnlyRestartIdempotent).toBe(true);
    expect(car.inFlightDrawWaitSuppressesFalseDriftPages).toBe(true);
    expect(car.rules).toHaveLength(3);
    expect(car.checkMarketCommand).toBe("+market");
    expect(car.checkVendorsCommand).toBe("+market/vendors");
    expect(car.checkShipCommand).toBe("+ship");

    // 2. Passenger Finite Purse Seed & Canonical Bilateral Escrow
    const psg = buildPassengerBilateralEscrowRulesAdvisor({});
    expect(psg.status).toBe("passenger_bilateral_escrow_rules_ready");
    expect(psg.maxCanonicalTermsBytes).toBe(4096);
    expect(psg.termsDigestDomain).toBe("tacsim.passenger_terms.v1");
    expect(psg.lifetimeTreasurySeedsPerPassengerKey).toBe(1);
    expect(psg.escrowOutcomeBranchesCount).toBe(2);
    expect(psg.noModelActionMovesMoneyDirect).toBe(true);
    expect(psg.rules).toHaveLength(3);
    expect(psg.checkPassageCommand).toBe("+passage");
    expect(psg.checkShipCommand).toBe("+ship");
    expect(psg.checkCreditCommand).toBe("+credit");
  });

  it("Wave UU: computes block claim tenure log rules and port security proven offense/quarantine rules", () => {
    // 1. Block-Level Claim Tenure & Non-Blocking Claim Log
    const ten = buildBlockClaimTenureLogRulesAdvisor({});
    expect(ten.status).toBe("block_claim_tenure_log_rules_ready");
    expect(ten.claimsFamilyId).toBe("tacsim.claims");
    expect(ten.maxClaimLogRowsPerSite).toBe(16);
    expect(ten.paperStatesCount).toBe(2);
    expect(ten.zeroDepositCountOrReserveLeakedPublicly).toBe(true);
    expect(ten.unreadableClaimLogDropsWithoutBlocking).toBe(true);
    expect(ten.rules).toHaveLength(3);
    expect(ten.checkGroundChartCommand).toBe("+chart/ground");
    expect(ten.checkSurveyCommand).toBe("+survey");
    expect(ten.checkTvCommand).toBe("+tv");

    // 2. Port Security Proven Offenses, Salvage Fines & Polity Quarantine
    const sec = buildPortSecurityProvenOffensesRulesAdvisor({});
    expect(sec.status).toBe("port_security_proven_offenses_rules_ready");
    expect(sec.finePickupMajorCredits).toBe(500);
    expect(sec.fineScrapMajorCredits).toBe(2000);
    expect(sec.fineRecoveryMajorCredits).toBe(5000);
    expect(sec.witnessReportSightIcSeconds).toBe(86400);
    expect(sec.reporterRewardPermille).toBe(200);
    expect(sec.unpaidFineGraceIcDays).toBe(28);
    expect(sec.rules).toHaveLength(3);
    expect(sec.checkSalvageCommand).toBe("+salvage");
    expect(sec.checkShipCommand).toBe("+ship");
    expect(sec.checkCreditCommand).toBe("+credit");
  });

  it("Wave UV: computes constant-sky ephemeris rules and Keplerian element propagation rules", () => {
    // 1. Campaign Ephemeris Constant Sky & Coherent Law-of-Cosines Separation
    const eph = buildEphemerisConstantSkyRulesAdvisor({});
    expect(eph.status).toBe("ephemeris_constant_sky_rules_ready");
    expect(eph.auKm).toBe(149597871);
    expect(eph.maxOrbitUau).toBe(100000000000);
    expect(eph.maxPeriodMdays).toBe(1000000000000);
    expect(eph.defaultRateIsZeroConstantSky).toBe(true);
    expect(eph.distancesRederivedNeverStored).toBe(true);
    expect(eph.rules).toHaveLength(3);
    expect(eph.checkChartCommand).toBe("+chart");
    expect(eph.checkShipCommand).toBe("+ship");
    expect(eph.checkPassageCommand).toBe("+passage");

    // 2. Keplerian Element Table Propagation & 16-Step Deterministic Newton Solver
    const kep = buildKeplerElementPropagationRulesAdvisor({});
    expect(kep.status).toBe("kepler_element_propagation_rules_ready");
    expect(kep.rowFieldsCount).toBe(8);
    expect(kep.maxElementRows).toBe(512);
    expect(kep.maxSemiMajorAxisNau).toBe(1000000000000);
    expect(kep.maxEccentricityNano).toBe(990000000);
    expect(kep.newtonSteps).toBe(16);
    expect(kep.civilYearDays).toBe(365);
    expect(kep.rules).toHaveLength(3);
    expect(kep.checkChartCommand).toBe("+chart");
    expect(kep.checkShipCommand).toBe("+ship");
    expect(kep.checkSurveyCommand).toBe("+survey");
  });

  it("Wave UW: computes polity region hold/terms rules and mount-stable refit family rules", () => {
    // 1. Six Polities, Region Control Holds & De Facto Polity Terms Schedule
    const pol = buildPolityRegionsTermsRulesAdvisor({});
    expect(pol.status).toBe("polity_regions_terms_rules_ready");
    expect(pol.politiesCount).toBe(6);
    expect(pol.maxRegionRows).toBe(64);
    expect(pol.maxPlacesPerRegion).toBe(32);
    expect(pol.maxHoldsPerRegion).toBe(16);
    expect(pol.holdKindsCount).toBe(4);
    expect(pol.maxTermsPermille).toBe(1000);
    expect(pol.maxTermsMajorCredits).toBe(1000000);
    expect(pol.rules).toHaveLength(3);
    expect(pol.checkChartCommand).toBe("+chart");
    expect(pol.checkMarketCommand).toBe("+market");
    expect(pol.checkCoopCommand).toBe("+coop");

    // 2. Mount-Stable Refit Families & Derived Heat-Cell Transitions
    const rft = buildMountStableRefitFamilyRulesAdvisor({});
    expect(rft.status).toBe("mount_stable_refit_family_rules_ready");
    expect(rft.maxRemovedComponentsPerRefit).toBe(1);
    expect(rft.maxInstalledComponentsPerRefit).toBe(1);
    expect(rft.derivedSectionCellsCount).toBe(2);
    expect(rft.discoversFamilyDynamicallyOnCopy).toBe(true);
    expect(rft.mountStableNotIdStable).toBe(true);
    expect(rft.rules).toHaveLength(3);
    expect(rft.checkBayCommand).toBe("+bay ship");
    expect(rft.checkBayQuoteCommand).toBe("+bay/quote ship");
    expect(rft.checkYardCommand).toBe("+yard");
  });

  it("Wave UX: computes quest owner-receipt evidence rules and strict generic dice roll rules", () => {
    // 1. Quest Owner-Receipt Evidence Books & Prune-Proof Trade Proof
    const qst = buildQuestOwnerReceiptEvidenceRulesAdvisor({});
    expect(qst.status).toBe("quest_owner_receipt_evidence_rules_ready");
    expect(qst.maxTradeBooks).toBe(8192);
    expect(qst.maxWatches).toBe(128);
    expect(qst.maxPurchaseHolds).toBe(8);
    expect(qst.maxCumulativeReceipts).toBe(32);
    expect(qst.maxTradeBytes).toBe(262144);
    expect(qst.maxUniqueMineCommodities).toBe(16);
    expect(qst.objectiveProofVariantsCount).toBe(11);
    expect(qst.rules).toHaveLength(3);
    expect(qst.checkQuestCommand).toBe("+quest");
    expect(qst.checkMarketCommand).toBe("+market");
    expect(qst.checkSurveyCommand).toBe("+survey");

    // 2. Strict Generic Dice Expression Roll & Turn-Scene Gate
    const rll = buildStrictDiceRollRulesAdvisor({});
    expect(rll.status).toBe("strict_dice_roll_rules_ready");
    expect(rll.usesPureDiceExpressionsZeroLegacyPools).toBe(true);
    expect(rll.enforcesLimitsBeforeEvaluation).toBe(true);
    expect(rll.combatUsesKeyedHashNeverDice).toBe(true);
    expect(rll.sceneClassTurnGatedInTimestop).toBe(true);
    expect(rll.sharesSeededStreamWithNpcChecks).toBe(true);
    expect(rll.rules).toHaveLength(3);
    expect(rll.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(rll.checkSortieCrewCommand).toBe("+sortie/crew");
    expect(rll.checkQuestCommand).toBe("+quest");
  });

  it("Wave UY: computes operation frame close-probe rules and Isidis operation status page rules", () => {
    // 1. Campaign Operation Frame Seam, Bonds & Close-Only Probes
    const frm = buildOperationFrameCloseProbeRulesAdvisor({});
    expect(frm.status).toBe("operation_frame_close_probe_rules_ready");
    expect(frm.phasesCount).toBe(5);
    expect(frm.outcomesCount).toBe(4);
    expect(frm.polaritiesCount).toBe(2);
    expect(frm.minNoticeIcDays).toBe(28);
    expect(frm.maxNoticeIcDays).toBe(84);
    expect(frm.closeProbesOnlyNeverCanon).toBe(true);
    expect(frm.rules).toHaveLength(3);
    expect(frm.checkChartCommand).toBe("+chart");
    expect(frm.checkCoopCommand).toBe("+coop");
    expect(frm.checkMarketCommand).toBe("+market");

    // 2. Isidis Operation Status Page, Republic Stickney Bid & Official Notices
    const pag = buildIsidisOpPageRulesAdvisor({});
    expect(pag.status).toBe("isidis_op_page_rules_ready");
    expect(pag.maxPastOperations).toBe(16);
    expect(pag.republicBidTonnes).toBe(200);
    expect(pag.republicBidPricePerTonneCredits).toBe(56);
    expect(pag.republicBidTotalCredits).toBe(11200);
    expect(pag.isidisFarmPriceCredits).toBe(50);
    expect(pag.kaseiStickneyAskCredits).toBe(60);
    expect(pag.rules).toHaveLength(3);
    expect(pag.checkChartCommand).toBe("+chart");
    expect(pag.checkMarketCommand).toBe("+market");
    expect(pag.checkShipCommand).toBe("+ship");
  });

  it("Wave UZ: computes onboarding chargen gate rules and underwriting coverage window rules", () => {
    // 1. Chargen Onboarding Command/Query Gate & Approval Lift
    const onb = buildOnboardingChargenGateRulesAdvisor({});
    expect(onb.status).toBe("onboarding_chargen_gate_rules_ready");
    expect(onb.allowedVerbsCount).toBe(19);
    expect(onb.allowedQueriesCount).toBe(6);
    expect(onb.runsBeforeComsysAliasStage).toBe(true);
    expect(onb.blocksAnyLineResolvingToExit).toBe(true);
    expect(onb.respectsOpenInputContextDepth).toBe(true);
    expect(onb.rules).toHaveLength(3);
    expect(onb.checkQuestCommand).toBe("+quest");
    expect(onb.checkShipCommand).toBe("+ship");
    expect(onb.checkCoopCommand).toBe("+coop");

    // 2. Underwriting Coverage Window, Generation Lock & Post-Expiry Claim Maturity
    const wnd = buildUnderwritingCoverageWindowRulesAdvisor({});
    expect(wnd.status).toBe("underwriting_coverage_window_rules_ready");
    expect(wnd.requiresNonzeroClockGeneration).toBe(true);
    expect(wnd.startInclusiveEndExclusive).toBe(true);
    expect(wnd.rollbackCannotPullPreStartLoss).toBe(true);
    expect(wnd.postExpiryClaimDelayStillMatures).toBe(true);
    expect(wnd.expiryNeverReleasesRetainedLiability).toBe(true);
    expect(wnd.rules).toHaveLength(3);
    expect(wnd.checkShipCommand).toBe("+ship");
    expect(wnd.checkCreditCommand).toBe("+credit");
    expect(wnd.checkMarketCommand).toBe("+market");
  });

  it("Wave VA: computes finite core fitting families rules and scalable site address/reach grid rules", () => {
    // 1. Finite I/II/III Core Fitting Families & Ungoverned Twins
    const cor = buildFiniteCoreFittingFamiliesRulesAdvisor({});
    expect(cor.status).toBe("finite_core_fitting_families_rules_ready");
    expect(cor.chassisFamiliesCount).toBe(3);
    expect(cor.rootsPerFamily).toBe(6);
    expect(cor.totalCoredRoots).toBe(18);
    expect(cor.fittingRecipesCount).toBe(2);
    expect(cor.recipesNeverDemoteToClassZero).toBe(true);
    expect(cor.surfaceChassisPreservesBaseLogistics).toBe(true);
    expect(cor.rules).toHaveLength(3);
    expect(cor.checkCoreCommand).toBe("+core");
    expect(cor.checkBayCommand).toBe("+bay ship");
    expect(cor.checkTvCommand).toBe("+tv");

    // 2. Scalable Site Address Grid (256/512) & Per-Axis Instrument Reach
    const adr = buildScalableSiteAddressGridRulesAdvisor({});
    expect(adr.status).toBe("scalable_site_address_grid_rules_ready");
    expect(adr.blocksPerSide).toBe(4);
    expect(adr.cellsPerPocket).toBe(4);
    expect(adr.cellsPerField).toBe(32);
    expect(adr.shippedSiteSideCells).toBe(256);
    expect(adr.widestSiteSideCells).toBe(512);
    expect(adr.scanReachCells).toBe(48);
    expect(adr.soundingReachCells).toBe(16);
    expect(adr.quietSoundingReachCells).toBe(8);
    expect(adr.rules).toHaveLength(3);
    expect(adr.checkGroundChartCommand).toBe("+chart/ground");
    expect(adr.checkSurveyCommand).toBe("+survey");
    expect(adr.checkTvCommand).toBe("+tv");
  });

  it("Wave VB: computes private-sale law report rules and ship voyage seal epoch rules", () => {
    // 1. Restricted Private-Sale Receipts & Anonymous Law Reporting
    const law = buildPrivateSaleLawReportRulesAdvisor({});
    expect(law.status).toBe("private_sale_law_report_rules_ready");
    expect(law.maxReceiptsPerParty).toBe(16);
    expect(law.reportWindowIcSeconds).toBe(86400);
    expect(law.maxOfferRows).toBe(16);
    expect(law.maxLandedCache).toBe(4096);
    expect(law.reporterFineSharePercent).toBe(20);
    expect(law.offenderNeverToldReporterIdentity).toBe(true);
    expect(law.rules).toHaveLength(3);
    expect(law.checkMarketCommand).toBe("+market");
    expect(law.checkCreditCommand).toBe("+credit");
    expect(law.checkShipCommand).toBe("+ship");

    // 2. Ship Voyage Seal Epoch & Pull-Tick Black-Box Reconciliation
    const epc = buildShipVoyageSealEpochRulesAdvisor({});
    expect(epc.status).toBe("ship_voyage_seal_epoch_rules_ready");
    expect(epc.epochFamilyId).toBe("tacsim.ship_epoch");
    expect(epc.maxEpochAttemptsPerBoot).toBe(3);
    expect(epc.staysOpenAcrossMiningAndFieldSites).toBe(true);
    expect(epc.lapsedBurnOpensNothing).toBe(true);
    expect(epc.timestampsAnchoredToDepartedAtNeverFire).toBe(true);
    expect(epc.rules).toHaveLength(3);
    expect(epc.checkShipCommand).toBe("+ship");
    expect(epc.checkChartCommand).toBe("+chart");
    expect(epc.checkMindsCommand).toBe("+minds");
  });

  it("Wave VC: computes 6-DOF docking collar gate rules and unified sky seam rules", () => {
    // 1. 60 Hz 6-DOF Docking Mini-Game, 5 Collar Gates & Input-Tape Verification
    const dck = buildSixDofDockingGatesRulesAdvisor({});
    expect(dck.status).toBe("six_dof_docking_gates_rules_ready");
    expect(dck.dockingFps).toBe(60);
    expect(dck.maxDockingTapeFrames).toBe(3600);
    expect(dck.maxInitRangeMeters).toBe(500);
    expect(dck.maxInitRelSpeedMmps).toBe(15000);
    expect(dck.alignmentGatesCount).toBe(5);
    expect(dck.collarScrapeFrontArmorDamage).toBe(15);
    expect(dck.pulsesPerKgPropellantBatch).toBe(12);
    expect(dck.rules).toHaveLength(3);
    expect(dck.checkShipCommand).toBe("+ship");
    expect(dck.checkSalvageCommand).toBe("+salvage");
    expect(dck.checkBayCommand).toBe("+bay ship");

    // 2. Unified Sky Seam (Circular vs 3D Kepler), Light-Lag Speed & Outer-Body Catalog
    const sky = buildUnifiedSkySeamRulesAdvisor({});
    expect(sky.status).toBe("unified_sky_seam_rules_ready");
    expect(sky.skyModelsCount).toBe(2);
    expect(sky.lightSpeedMetersPerSec).toBe(299792458);
    expect(sky.velocityHalfWindowSeconds).toBe(60);
    expect(sky.outerBodyKindsCount).toBe(3);
    expect(sky.realMotionRatePermille).toBe(1000);
    expect(sky.rules).toHaveLength(3);
    expect(sky.checkChartCommand).toBe("+chart");
    expect(sky.checkShipCommand).toBe("+ship");
    expect(sky.checkSurveyCommand).toBe("+survey");
  });

  it("Wave VD: computes atomic departure burn rules and daily crew wage/board rules", () => {
    // 1. Atomic Departure Burn & Whole-Tonne Propellant Invariant
    const brn = buildAtomicDepartureBurnRulesAdvisor({});
    expect(brn.status).toBe("atomic_departure_burn_rules_ready");
    expect(brn.burnActionId).toBe("tacsim_port_burn");
    expect(brn.propellantKgPerUnit).toBe(1000);
    expect(brn.matterFirstSingleBundle).toBe(true);
    expect(brn.planServerAuthenticatedNeverClientInjected).toBe(true);
    expect(brn.drivelessUnitsExcludedFromPassagePlanning).toBe(true);
    expect(brn.rules).toHaveLength(3);
    expect(brn.checkShipCommand).toBe("+ship");
    expect(brn.checkChartCommand).toBe("+chart");
    expect(brn.checkMarketCommand).toBe("+market");

    // 2. Daily Crew Wages, 28-Day Grace, Standing Gate & Crew-for-Hire Board
    const wge = buildCrewDailyWagesRulesAdvisor({});
    expect(wge.status).toBe("crew_daily_wages_rules_ready");
    expect(wge.ratingCreditsPerIcDay).toBe(10);
    expect(wge.officerCreditsPerIcDay).toBe(20);
    expect(wge.wageGraceIcDays).toBe(28);
    expect(wge.crewDutiesCount).toBe(4);
    expect(wge.requiresGoodStandingNoDelinquencyOrUnpaidWages).toBe(true);
    expect(wge.rules).toHaveLength(3);
    expect(wge.checkSortieCrewCommand).toBe("+sortie/crew");
    expect(wge.checkCreditCommand).toBe("+credit");
    expect(wge.checkSortiePlansCommand).toBe("+sortie/plans");
  });

  it("Wave VE: computes mind input tape store rules and Freeport prospecting license rules", () => {
    // 1. World-Side Input Tape Store, Pinning & Private Bench Lease
    const tap = buildMindInputTapeStoreRulesAdvisor({});
    expect(tap.status).toBe("mind_input_tape_store_rules_ready");
    expect(tap.defaultRetainedBytes).toBe(134217728);
    expect(tap.maxRetainedBytes).toBe(1073741824);
    expect(tap.markerReservationBytes).toBe(4096);
    expect(tap.failureReasonMaxChars).toBe(240);
    expect(tap.keepsPayloadsEncodedUntilAdmittedBench).toBe(true);
    expect(tap.activeLeasePinBlocksEviction).toBe(true);
    expect(tap.rules).toHaveLength(3);
    expect(tap.checkMindsCommand).toBe("+minds");
    expect(tap.checkCoreCommand).toBe("+core");
    expect(tap.checkSortiePlansCommand).toBe("+sortie/plans");

    // 2. Freeport Prospecting License (2,500 cr / 168 d + 28 d Grace, 1/Account, Frozen Until Paid)
    const lic = buildFreeportProspectingLicenseRulesAdvisor({});
    expect(lic.status).toBe("freeport_prospecting_license_rules_ready");
    expect(lic.licenseFeeCredits).toBe(2500);
    expect(lic.termIcDays).toBe(168);
    expect(lic.graceIcDays).toBe(28);
    expect(lic.settleWindowRealSeconds).toBe(3600);
    expect(lic.oneLicensePerGatewayAccount).toBe(true);
    expect(lic.neverActiveUnpaidFrozenUntilContractActivates).toBe(true);
    expect(lic.rules).toHaveLength(3);
    expect(lic.checkSurveyCommand).toBe("+survey");
    expect(lic.checkGroundChartCommand).toBe("+chart/ground");
    expect(lic.checkCreditCommand).toBe("+credit");
  });

  it("Wave VF: computes house procurement tick rules and squad deliberation boundary rules", () => {
    // 1. House Mind Procurement Tick Budgets & Rotating Scan
    const prc = buildHouseProcurementTickRulesAdvisor({});
    expect(prc.status).toBe("house_procurement_tick_rules_ready");
    expect(prc.maxListingPagesPerFire).toBe(4);
    expect(prc.maxTallyReadsPerFire).toBe(8);
    expect(prc.maxHoldingsReads).toBe(16);
    expect(prc.maxLedgerRows).toBe(256);
    expect(prc.maxQuoteWaits).toBe(6);
    expect(prc.maxHullAssets).toBe(4096);
    expect(prc.rules).toHaveLength(3);
    expect(prc.checkMindsCommand).toBe("+minds");
    expect(prc.checkMarketCommand).toBe("+market");
    expect(prc.checkCoopCommand).toBe("+coop");

    // 2. Squad Deliberation Tool Boundary & Reflex Doctrine Fallback
    const dlb = buildSquadDeliberationBoundaryRulesAdvisor({});
    expect(dlb.status).toBe("squad_deliberation_boundary_rules_ready");
    expect(dlb.forcedToolName).toBe("issue_order");
    expect(dlb.maxTokensPlaceholder).toBe(512);
    expect(dlb.orderObjectivesCount).toBe(6);
    expect(dlb.minOrderTtlMs).toBe(1000);
    expect(dlb.maxOrderTtlMs).toBe(600000);
    expect(dlb.fallsBackToReflexDoctrineNeverIdle).toBe(true);
    expect(dlb.rules).toHaveLength(3);
    expect(dlb.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(dlb.checkSortieCrewCommand).toBe("+sortie/crew");
    expect(dlb.checkMindsCommand).toBe("+minds");
  });

  it("Wave VG: computes port typed families rules and NPC daily consumption/export faucet rules", () => {
    // 1. 9 Unconditional Port Typed Families & Frozen Passage Tickets
    const fam = buildPortTypedFamiliesRulesAdvisor({});
    expect(fam.status).toBe("port_typed_families_rules_ready");
    expect(fam.productionFamiliesCount).toBe(9);
    expect(fam.maxManifestGoods).toBe(16);
    expect(fam.maxTicketOccupants).toBe(16);
    expect(fam.defaultFullThrottlePermille).toBe(1000);
    expect(fam.stockIssueMaxBytes).toBe(1024);
    expect(fam.keyDerivedFromValueAndRecheckedFailClosed).toBe(true);
    expect(fam.rules).toHaveLength(3);
    expect(fam.checkShipCommand).toBe("+ship");
    expect(fam.checkChartCommand).toBe("+chart");
    expect(fam.checkMarketCommand).toBe("+market");

    // 2. NPC Daily Storefront Consumption & tacsim.export Faucet Reimbursement
    const csm = buildNpcDailyConsumptionRulesAdvisor({});
    expect(csm.status).toBe("npc_daily_consumption_rules_ready");
    expect(csm.consumeActionId).toBe("tacsim_port_consume");
    expect(csm.consumeFamilyId).toBe("tacsim.port_consume");
    expect(csm.maxRecentAuditActs).toBe(16);
    expect(csm.exportFaucetAccountId).toBe("tacsim.export");
    expect(csm.shrinksOwnStandingAskBeforeConsume).toBe(true);
    expect(csm.durableDayAndOrdinalReplayGuard).toBe(true);
    expect(csm.rules).toHaveLength(3);
    expect(csm.checkMarketCommand).toBe("+market");
    expect(csm.checkWorksCommand).toBe("+works");
    expect(csm.checkCoopCommand).toBe("+coop");
  });

  it("Wave VH: computes native station-rule grammar rules and jammed/damaged part effect rules", () => {
    // 1. Native Station-Rule Grammar & Compact Floor Refusal
    const rul = buildNativeStationRuleGrammarRulesAdvisor({});
    expect(rul.status).toBe("native_station_rule_grammar_rules_ready");
    expect(rul.maxRuleTerms).toBe(4);
    expect(rul.maxRuleBytes).toBe(1024);
    expect(rul.maxRuleRangeMeters).toBe(10000);
    expect(rul.maxRuleSlot).toBe(6);
    expect(rul.lockSelectorsCount).toBe(5);
    expect(rul.refusesBelowCompactFloorNeverSilentlyClamps).toBe(true);
    expect(rul.rules).toHaveLength(3);
    expect(rul.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(rul.checkMindsCommand).toBe("+minds");
    expect(rul.checkCoreCommand).toBe("+core");

    // 2. Jammed vs Damaged Part Effects Across 6 Combat Subsystems
    const efx = buildJammedDamagedPartEffectsRulesAdvisor({});
    expect(efx.status).toBe("jammed_damaged_part_effects_rules_ready");
    expect(efx.derivedSubsystemsCount).toBe(6);
    expect(efx.jammedOfflineUntilUnjammed).toBe(true);
    expect(efx.damagedDegradesFromAuthoredNeverCompounds).toBe(true);
    expect(efx.wreckRestoresNothing).toBe(true);
    expect(efx.relayCapabilityId).toBe("tacsim.relay.mobile");
    expect(efx.rules).toHaveLength(3);
    expect(efx.checkBayCommand).toBe("+bay ship");
    expect(efx.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(efx.checkTvCommand).toBe("+tv");
  });

  it("Wave VI: computes server-synced 3D avatar profile rules and actor-by-polity offense ledger rules", () => {
    // 1. Server-Synced 3D Avatar Profiles
    const avt = buildServerSyncedAvatarProfilesRulesAdvisor({});
    expect(avt.status).toBe("server_synced_avatar_profiles_rules_ready");
    expect(avt.avatarFeedId).toBe("tacsim.avatar");
    expect(avt.playableArchetypesCount).toBe(6);
    expect(avt.maxAvatarSpecBytes).toBe(160);
    expect(avt.maxRoomAvatarsPerKeyframe).toBe(48);
    expect(avt.schemaVersion).toBe(1);
    expect(avt.keepsRoomAmbientInsideTwoKibBudget).toBe(true);
    expect(avt.rules).toHaveLength(3);
    expect(avt.checkQuestCommand).toBe("+quest");
    expect(avt.checkShipCommand).toBe("+ship");
    expect(avt.checkCoopCommand).toBe("+coop");

    // 2. Actor-by-Polity Offense Ledger
    const ofn = buildPolityOffenseLedgerRulesAdvisor({});
    expect(ofn.status).toBe("polity_offense_ledger_rules_ready");
    expect(ofn.maxOffenseRowsPerRecord).toBe(64);
    expect(ofn.offenderKindsCount).toBe(3);
    expect(ofn.closedOffenseKindsCount).toBe(7);
    expect(ofn.proofKindsCount).toBe(3);
    expect(ofn.evidenceVariantsCount).toBe(3);
    expect(ofn.accountOffenderHoldsNoMoneyPrincipal).toBe(true);
    expect(ofn.rules).toHaveLength(3);
    expect(ofn.checkSalvageCommand).toBe("+salvage");
    expect(ofn.checkCreditCommand).toBe("+credit");
    expect(ofn.checkShipCommand).toBe("+ship");
  });

  it("Wave VJ: computes first-time tutorial hints rules and two-phase boot match resume rules", () => {
    // 1. First-Time Simulator Tutorial Hints
    const tut = buildFirstTimeTutorialHintsRulesAdvisor({});
    expect(tut.status).toBe("first_time_tutorial_hints_rules_ready");
    expect(tut.hintPointsCount).toBe(7);
    expect(tut.maxHintLineColumns).toBe(120);
    expect(tut.scopedPerGatewayAccountNeverPerAlt).toBe(true);
    expect(tut.zeroInterpolationObserverSafe).toBe(true);
    expect(tut.onceMeansOnceToggleNeverRearms).toBe(true);
    expect(tut.rules).toHaveLength(3);
    expect(tut.checkQuestCommand).toBe("+quest");
    expect(tut.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(tut.checkMindsCommand).toBe("+minds");

    // 2. Two-Phase Boot Match Resume & Crash-Loop Guard
    const rsm = buildBootMatchResumeRulesAdvisor({});
    expect(rsm.status).toBe("boot_match_resume_rules_ready");
    expect(rsm.bootPhasesCount).toBe(2);
    expect(rsm.closedResumeRefusalsCount).toBe(21);
    expect(rsm.resumesAtMostOncePerSnapshot).toBe(true);
    expect(rsm.rewindsToLastSnapshotAndTruncatesAbandonedTape).toBe(true);
    expect(rsm.releasesSeatsToSealedMindOnResume).toBe(true);
    expect(rsm.rules).toHaveLength(3);
    expect(rsm.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(rsm.checkMindsCommand).toBe("+minds");
    expect(rsm.checkSortieCrewCommand).toBe("+sortie/crew");
  });

  it("Wave VK: exposes atomic profile runtime switch (10 s cooldown, 6-bit override, split floors) and closed 6-objective squad order semantics rules", () => {
    // 1. Atomic Profile Runtime Switch & Split Floors
    const prf = buildProfileRuntimeSwitchRulesAdvisor({});
    expect(prf.status).toBe("profile_runtime_switch_rules_ready");
    expect(prf.switchCooldownMs).toBe(10000);
    expect(prf.manualOverrideSlotMaskBits).toBe(6);
    expect(prf.bindsCatalogBeforeMutatingLiveState).toBe(true);
    expect(prf.preservesMemoryByteIdenticalAcrossSwitch).toBe(true);
    expect(prf.separateCardsAndRomFloorsSupported).toBe(true);
    expect(prf.rules).toHaveLength(3);
    expect(prf.checkMindsCommand).toBe("+minds");
    expect(prf.checkCoreCommand).toBe("+core");
    expect(prf.checkSortiePlansCommand).toBe("+sortie/plans");

    // 2. Closed 6-Objective Squad Order Semantics & 3 Fire-Cap Range Bands
    const ord = buildSquadOrderSemanticsRulesAdvisor({});
    expect(ord.status).toBe("squad_order_semantics_rules_ready");
    expect(ord.closedObjectivesCount).toBe(6);
    expect(ord.closedRangeBandsCount).toBe(3);
    expect(ord.minTtlMs).toBe(1000);
    expect(ord.maxTtlMs).toBe(600000);
    expect(ord.maxHorizonMs).toBe(600000);
    expect(ord.screenArcExclusiveMdeg).toBe(360000);
    expect(ord.doubleValidatedNoIoOrWallClock).toBe(true);
    expect(ord.rules).toHaveLength(3);
    expect(ord.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(ord.checkSortieCrewCommand).toBe("+sortie/crew");
    expect(ord.checkMindsCommand).toBe("+minds");
  });

  it("Wave VL: exposes trial-only physical meter (1-2 units, 128 KiB ROM cap, 3 think kinds) and sky.chart grid panel (60x28, 0.3 AU log knee, 16 body glyphs) rules", () => {
    // 1. Trial-Only Physical Meter & 128 KiB ROM Binding Cap
    const phy = buildTrialPhysicalMeterRulesAdvisor({});
    expect(phy.status).toBe("trial_physical_meter_rules_ready");
    expect(phy.minMeteredUnits).toBe(1);
    expect(phy.maxMeteredUnits).toBe(2);
    expect(phy.maxPendingPerUnit).toBe(64);
    expect(phy.romBindingCapBytes).toBe(131072);
    expect(phy.trackedThinkKindsCount).toBe(3);
    expect(phy.refusesCoreClassZeroAndDirtyInitialState).toBe(true);
    expect(phy.witnessNeverSubstitutesForTestedCoverage).toBe(true);
    expect(phy.rules).toHaveLength(3);
    expect(phy.checkMindsCommand).toBe("+minds");
    expect(phy.checkCoreCommand).toBe("+core");
    expect(phy.checkSortiePlansCommand).toBe("+sortie/plans");

    // 2. sky.chart Grid Panel & Shared Logarithmic Radial Scale
    const sky = buildSkyChartPanelRulesAdvisor({});
    expect(sky.status).toBe("sky_chart_panel_rules_ready");
    expect(sky.schemaVersion).toBe(1);
    expect(sky.gridWidth).toBe(60);
    expect(sky.gridHeight).toBe(28);
    expect(sky.orbitDotStepDeg).toBe(5);
    expect(sky.namedBodyGlyphsCount).toBe(16);
    expect(sky.radialKneeTenthsAu).toBe(3);
    expect(sky.pulledNeverPushedWithPerActorRateLimit).toBe(true);
    expect(sky.viewerVantageDrawnLastOverNeighbors).toBe(true);
    expect(sky.rules).toHaveLength(3);
    expect(sky.checkChartCommand).toBe("+chart");
    expect(sky.checkShipCommand).toBe("+ship");
    expect(sky.checkMarketCommand).toBe("+market");
  });

  it("Wave VM: exposes frozen quest catalog bounds (128 quests, 8 checkpoints, 32 restarts, 12 objectives) and 1:1 wall-time space weapons mounts rules", () => {
    // 1. Frozen Authored Quest Catalog Bounds
    const qst = buildFrozenQuestCatalogBoundsRulesAdvisor({});
    expect(qst.status).toBe("frozen_quest_catalog_bounds_rules_ready");
    expect(qst.schemaVersion).toBe(1);
    expect(qst.maxQuests).toBe(128);
    expect(qst.maxQuestsPerNpc).toBe(8);
    expect(qst.maxCheckpoints).toBe(8);
    expect(qst.maxRestarts).toBe(32);
    expect(qst.maxRevision).toBe(330);
    expect(qst.maxQuestCatalogBytes).toBe(65536);
    expect(qst.maxRecordBytes).toBe(24576);
    expect(qst.closedObjectiveKindsCount).toBe(12);
    expect(qst.closedPrerequisiteVariantsCount).toBe(3);
    expect(qst.rules).toHaveLength(3);
    expect(qst.checkQuestCommand).toBe("+quest");
    expect(qst.checkMarketCommand).toBe("+market");
    expect(qst.checkPassageCommand).toBe("+passage");

    // 2. 1:1 Wall-Time Space Combat Mounts
    const wpn = buildSpaceWeaponsMountsRulesAdvisor({});
    expect(wpn.status).toBe("space_weapons_mounts_rules_ready");
    expect(wpn.mountFamiliesCount).toBe(4);
    expect(wpn.laserModesCount).toBe(2);
    expect(wpn.defaultTorpedoMaxFlightMs).toBe(90000);
    expect(wpn.defaultTorpedoIntegrity).toBe(100);
    expect(wpn.defaultPdcCooldownMs).toBe(500);
    expect(wpn.defaultPdcDamagePerBurst).toBe(50);
    expect(wpn.runsOnOneToOneWallTime).toBe(true);
    expect(wpn.laserSwitchPreservesOffenseCycleFloor).toBe(true);
    expect(wpn.rules).toHaveLength(3);
    expect(wpn.checkShipCommand).toBe("+ship");
    expect(wpn.checkBayShipCommand).toBe("+bay ship");
    expect(wpn.checkMindsCommand).toBe("+minds");
  });

  it("Wave VN: exposes authored space mount/fit bounds (2,000 km, 250 ms/5 s floors, 16 mounts, 64 decoys) and titled port plants monotonic growth rules", () => {
    // 1. Authored Space Mount & Fit Bounds
    const mnt = buildAuthoredSpaceMountBoundsRulesAdvisor({});
    expect(mnt.status).toBe("authored_space_mount_bounds_rules_ready");
    expect(mnt.maxSpaceRangeM).toBe(2000000);
    expect(mnt.autoDefenseCycleFloorMs).toBe(250);
    expect(mnt.offensiveFireCycleFloorMs).toBe(5000);
    expect(mnt.maxSpaceCycleMs).toBe(3600000);
    expect(mnt.maxSpaceDamage).toBe(100000);
    expect(mnt.maxSalvo).toBe(8);
    expect(mnt.maxMagazine).toBe(60000);
    expect(mnt.maxPdMagazine).toBe(1000000);
    expect(mnt.maxFitMounts).toBe(16);
    expect(mnt.maxDecoys).toBe(64);
    expect(mnt.maxRcs).toBe(10000);
    expect(mnt.rules).toHaveLength(3);
    expect(mnt.checkShipCommand).toBe("+ship");
    expect(mnt.checkBayShipCommand).toBe("+bay ship");
    expect(mnt.checkYardCommand).toBe("+yard");

    // 2. Titled Port Plants & Monotonic Yard Capability Growth
    const pln = buildTitledPortPlantsRulesAdvisor({});
    expect(pln.status).toBe("titled_port_plants_rules_ready");
    expect(pln.facilityBlockKindsCount).toBe(3);
    expect(pln.refinerySlotsCount).toBe(1);
    expect(pln.refineryIsOwnerOnlyUnbooked).toBe(true);
    expect(pln.preservesOwnerHeldBuyerTermsAcrossLaneUpdates).toBe(true);
    expect(pln.allowsMonotonicCapabilityGrowthWithoutDrift).toBe(true);
    expect(pln.refusesDroppedCapabilityOrSlotCountDrift).toBe(true);
    expect(pln.rules).toHaveLength(3);
    expect(pln.checkWorksCommand).toBe("+works");
    expect(pln.checkYardCommand).toBe("+yard");
    expect(pln.checkMarketCommand).toBe("+market");
  });

  it("Wave VO: exposes Concord Relief Halcyon mobile program (8-segment front, 6x 10,000cr payments) and immutable underwriting product declarations rules", () => {
    // 1. Concord Relief Halcyon Mobile Program
    const mbl = buildConcordHalcyonMobileProgramRulesAdvisor({});
    expect(mbl.status).toBe("concord_halcyon_mobile_program_rules_ready");
    expect(mbl.fleetFrontSegments).toBe(8);
    expect(mbl.maxDistinctPayments).toBe(6);
    expect(mbl.monthlyPaymentMinor).toBe(1000000);
    expect(mbl.monthIntervalSecs).toBe(2592000);
    expect(mbl.launchRequiresFullEightSegments).toBe(true);
    expect(mbl.commanderBoundToActiveUnfrozenTrustAsset).toBe(true);
    expect(mbl.rules).toHaveLength(3);
    expect(mbl.checkRelayFleetCommand).toBe("+relayfleet");
    expect(mbl.checkRelayPairCommand).toBe("+relaypair");
    expect(mbl.checkShipCommand).toBe("+ship");

    // 2. Immutable Underwriting Product Declarations
    const prd = buildUnderwritingProductDeclarationsRulesAdvisor({});
    expect(prd.status).toBe("underwriting_product_declarations_rules_ready");
    expect(prd.formatVersion).toBe(1);
    expect(prd.maxProductBytes).toBe(65536);
    expect(prd.minQuoteSeconds).toBe(1);
    expect(prd.maxQuoteSeconds).toBe(3600);
    expect(prd.maxHullsPerProduct).toBe(32);
    expect(prd.maxZonesPerProduct).toBe(32);
    expect(prd.maxApprovalsPerProduct).toBe(16);
    expect(prd.maxExclusionsPerProduct).toBe(4);
    expect(prd.safeConductRolesCount).toBe(2);
    expect(prd.paidClaimConveysWreckTitleAtomically).toBe(true);
    expect(prd.ungovernedCoreInspectionVoidsCoverage).toBe(true);
    expect(prd.rules).toHaveLength(3);
    expect(prd.checkShipCommand).toBe("+ship");
    expect(prd.checkCreditCommand).toBe("+credit");
    expect(prd.checkMindsCommand).toBe("+minds");
  });

  it("Wave VP: exposes typed mind workshop transport (120 s TTL, lease binding, offline release) and Coprates eligibility / mind counter venue gate rules", () => {
    // 1. Typed Mind Workshop Transport
    const wrk = buildTypedMindWorkshopTransportRulesAdvisor({});
    expect(wrk.status).toBe("typed_mind_workshop_transport_rules_ready");
    expect(wrk.remoteJobTtlSecs).toBe(120);
    expect(wrk.connectionLeaseBoundInAdditionToPrincipal).toBe(true);
    expect(wrk.typedMarketActionsBypassAuthorSession).toBe(true);
    expect(wrk.offlineBareConnectionReleasesIdleSessionImmediately).toBe(true);
    expect(wrk.allResponsesStrictlyBounded).toBe(true);
    expect(wrk.rules).toHaveLength(3);
    expect(wrk.checkMindsCommand).toBe("+minds");
    expect(wrk.checkMarketCommand).toBe("+market");
    expect(wrk.checkCoreCommand).toBe("+core");

    // 2. Coprates Eligibility & Configured Mind Counter Venue Gate
    const adm = buildCopratesVenueAdmissionRulesAdvisor({});
    expect(adm.status).toBe("coprates_venue_admission_rules_ready");
    expect(adm.eligibilityFormatVersion).toBe(1);
    expect(adm.historicalPaidUseAllowed).toBe(false);
    expect(adm.requiresLiveRepublicFactionMembership).toBe(true);
    expect(adm.requiresPhysicalPresenceAtMindCatalogCounter).toBe(true);
    expect(adm.forwardsIndivisibleAndWornPartRefusalToPortGate).toBe(true);
    expect(adm.rules).toHaveLength(3);
    expect(adm.checkMindsCommand).toBe("+minds");
    expect(adm.checkMarketCommand).toBe("+market");
    expect(adm.checkCoopCommand).toBe("+coop");
  });

  it("Wave VQ: exposes ground weapon cycle/ballistic bounds (5 s floor, 100 km, 8 bands) and sensor/EW/thermal signature bounds rules", () => {
    // 1. Ground Weapon Cycle & Ballistic Bounds
    const wpn = buildGroundWeaponCycleBoundsRulesAdvisor({});
    expect(wpn.status).toBe("ground_weapon_cycle_bounds_rules_ready");
    expect(wpn.cycleFloorMs).toBe(5000);
    expect(wpn.automaticDefenseFloorMs).toBe(1000);
    expect(wpn.maxCycleMs).toBe(3600000);
    expect(wpn.maxRangeCm).toBe(10000000);
    expect(wpn.maxRangeBands).toBe(8);
    expect(wpn.maxDispersionMrad).toBe(10000);
    expect(wpn.maxBurstRounds).toBe(1000);
    expect(wpn.maxMuzzleSpeedCms).toBe(3000000000);
    expect(wpn.maxHeatPerShot).toBe(100000);
    expect(wpn.deliveryModesCount).toBe(2);
    expect(wpn.automaticDefenseGroundMountsRefusedAtLoad).toBe(true);
    expect(wpn.rules).toHaveLength(3);
    expect(wpn.checkWorksCommand).toBe("+works");
    expect(wpn.checkBayShipCommand).toBe("+bay ship");
    expect(wpn.checkSortiePlansCommand).toBe("+sortie/plans");

    // 2. Sensor Sight, Thermal Signature & EW Hook Bounds
    const sns = buildSensorEwSignatureBoundsRulesAdvisor({});
    expect(sns.status).toBe("sensor_ew_signature_bounds_rules_ready");
    expect(sns.maxRangeCells).toBe(1024);
    expect(sns.maxClassifyAfterMs).toBe(600000);
    expect(sns.maxShareRangeCells).toBe(256);
    expect(sns.maxSignaturePermille).toBe(1000);
    expect(sns.maxJamRadiusCells).toBe(256);
    expect(sns.maxAttenuationCost).toBe(100);
    expect(sns.shippedJamPodAttenuationCost).toBe(25);
    expect(sns.thermalSignatureStatesCount).toBe(3);
    expect(sns.jammingAndEmissionHooksRequiredPresentAtDecode).toBe(true);
    expect(sns.rules).toHaveLength(3);
    expect(sns.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(sns.checkMindsCommand).toBe("+minds");
    expect(sns.checkWorksCommand).toBe("+works");
  });

  it("Wave VR: exposes ammunition fixed damage/load bounds (1-100k, no wound roll) and surface rig tool specs (drill, mast, battery) rules", () => {
    // 1. Ammunition Damage & Load Bounds
    const amm = buildAmmunitionDamageBoundsRulesAdvisor({});
    expect(amm.status).toBe("ammunition_damage_bounds_rules_ready");
    expect(amm.minDamage).toBe(1);
    expect(amm.maxDamage).toBe(100000);
    expect(amm.minCountPerLoad).toBe(1);
    expect(amm.maxCountPerLoad).toBe(100000);
    expect(amm.fixedDamageZeroWoundRoll).toBe(true);
    expect(amm.checkedStrictlyAtLoadBeforeFirstShot).toBe(true);
    expect(amm.carriesPenetrationClassCanonicalId).toBe(true);
    expect(amm.rules).toHaveLength(3);
    expect(amm.checkWorksCommand).toBe("+works");
    expect(amm.checkMarketCommand).toBe("+market");
    expect(amm.checkSortiePlansCommand).toBe("+sortie/plans");

    // 2. Surface Rig Tool Specs (Drill, Scanner, Battery)
    const tol = buildSurfaceRigToolSpecsRulesAdvisor({});
    expect(tol.status).toBe("surface_rig_tool_specs_rules_ready");
    expect(tol.compiledToolRolesCount).toBe(3);
    expect(tol.wattHoursPerChargeUnit).toBe(4);
    expect(tol.maxToolCu).toBe(1000000);
    expect(tol.maxToolSeconds).toBe(86400);
    expect(tol.maxRockFactor).toBe(10);
    expect(tol.maxDrillYieldTonnes).toBe(24);
    expect(tol.maxRadiusCellsPerAxis).toBe(128);
    expect(tol.maxMastHeightCm).toBe(10000);
    expect(tol.maxBatteryReservePermille).toBe(999);
    expect(tol.rules).toHaveLength(3);
    expect(tol.checkTvCommand).toBe("+tv");
    expect(tol.checkGroundChartCommand).toBe("+chart/ground");
    expect(tol.checkSurveyCommand).toBe("+survey");
  });

  it("Wave VS: exposes goods table measures/rearm bounds (256 goods, dual mass/volume) and authored power plant interchangeable part rules", () => {
    // 1. Goods Table Measures & Munitions Rearm Bounds
    const gds = buildGoodsTableMeasuresRulesAdvisor({});
    expect(gds.status).toBe("goods_table_measures_rules_ready");
    expect(gds.maxGoodsCatalogRows).toBe(256);
    expect(gds.maxRegisteredMeasures).toBe(8);
    expect(gds.maxUnitWordBytes).toBe(16);
    expect(gds.maxReferenceMajor).toBe(1000000000);
    expect(gds.maxMunitionsRoundsPerUnit).toBe(10000);
    expect(gds.dualMassAndPackedVolumeNeverCollapsed).toBe(true);
    expect(gds.beamChargeRechargedByWorkshopPowerNotGood).toBe(true);
    expect(gds.rules).toHaveLength(3);
    expect(gds.checkMarketCommand).toBe("+market");
    expect(gds.checkShipCommand).toBe("+ship");
    expect(gds.checkWorksCommand).toBe("+works");

    // 2. Authored Power Plant Part Identity
    const pln = buildAuthoredPowerPlantRulesAdvisor({});
    expect(pln.status).toBe("authored_power_plant_rules_ready");
    expect(pln.minPlantMassKg).toBe(1);
    expect(pln.maxPlantMassKg).toBe(1000000);
    expect(pln.haulerReferencePlantKg).toBe(30000);
    expect(pln.standardPowerStatesCount).toBe(3);
    expect(pln.strippedPartInterchangeableAcrossHulls).toBe(true);
    expect(pln.refusesMissingPlantOrStateDivergenceAtBuild).toBe(true);
    expect(pln.rules).toHaveLength(3);
    expect(pln.checkBayShipCommand).toBe("+bay ship");
    expect(pln.checkWorksCommand).toBe("+works");
    expect(pln.checkShipCommand).toBe("+ship");
  });

  it("Wave VT: exposes authored arena ground bounds (16 tiles, 512 side, 22 spots, 10 s hold) and compiled workshop tariff schedule rules", () => {
    // 1. Authored Arena Ground Bounds
    const arn = buildAuthoredArenaGroundBoundsRulesAdvisor({});
    expect(arn.status).toBe("authored_arena_ground_bounds_rules_ready");
    expect(arn.maxArenaTiles).toBe(16);
    expect(arn.defaultWindowSideCells).toBe(256);
    expect(arn.maxArenaSideCells).toBe(512);
    expect(arn.maxOriginMeters).toBe(1000000);
    expect(arn.maxKeySpots).toBe(22);
    expect(arn.maxSpotNameBytes).toBe(40);
    expect(arn.maxWaypointNodes).toBe(256);
    expect(arn.maxWaypointEdges).toBe(1024);
    expect(arn.maxArenaUnits).toBe(24);
    expect(arn.maxHoldRadiusCells).toBe(32);
    expect(arn.minHoldMs).toBe(10000);
    expect(arn.maxHoldMs).toBe(3600000);
    expect(arn.rules).toHaveLength(3);
    expect(arn.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(arn.checkGroundChartCommand).toBe("+chart/ground");
    expect(arn.checkMindsCommand).toBe("+minds");

    // 2. Compiled Workshop Tariff Schedule
    const wrk = buildWorkshopTariffScheduleRulesAdvisor({});
    expect(wrk.status).toBe("workshop_tariff_schedule_rules_ready");
    expect(wrk.minDocumentVersion).toBe(1);
    expect(wrk.bayLaborBasisMinorPerIcHour).toBe(10000);
    expect(wrk.operatorsCarryMultiplierOnlyNeverRawFee).toBe(true);
    expect(wrk.maxMultiplierStaysUnderBayFeeCeiling).toBe(true);
    expect(wrk.digestPinnedReadOnlyNeverAppliedAsWorldState).toBe(true);
    expect(wrk.rules).toHaveLength(3);
    expect(wrk.checkBayShipCommand).toBe("+bay ship");
    expect(wrk.checkBayQuoteShipCommand).toBe("+bay/quote ship");
    expect(wrk.checkWorksCommand).toBe("+works");
  });

  it("Wave VU: exposes ten S4A commodity families (NegativePolicy::Forbid) and hull logistics/interior/tow-tender bounds rules", () => {
    // 1. Ten S4A Commodity Families
    const res = buildTenCommodityFamiliesRulesAdvisor({});
    expect(res.status).toBe("ten_commodity_families_rules_ready");
    expect(res.fixedCommodityFamiliesCount).toBe(10);
    expect(res.rawFamiliesCount).toBe(4);
    expect(res.refinedFamiliesCount).toBe(4);
    expect(res.operationalFamiliesCount).toBe(2);
    expect(res.maxCodeBytes).toBe(8);
    expect(res.maxMinorScale).toBe(4);
    expect(res.negativePolicyStrictlyForbidden).toBe(true);
    expect(res.registeredCreateOnlyAtBoot).toBe(true);
    expect(res.rules).toHaveLength(3);
    expect(res.checkMarketCommand).toBe("+market");
    expect(res.checkWorksCommand).toBe("+works");
    expect(res.checkGroundChartCommand).toBe("+chart/ground");

    // 2. Hull Logistics, Walkable Interior & Tow/Tender Bounds
    const log = buildHullLogisticsInteriorBoundsRulesAdvisor({});
    expect(log.status).toBe("hull_logistics_interior_bounds_rules_ready");
    expect(log.maxDryMassTonnes).toBe(1000000);
    expect(log.maxStowageCompartments).toBe(8);
    expect(log.maxCompartmentKeys).toBe(8);
    expect(log.maxBerths).toBe(16);
    expect(log.maxOccupantAllowanceKg).toBe(1000);
    expect(log.maxCoastKms).toBe(299792);
    expect(log.minInteriorRooms).toBe(2);
    expect(log.maxInteriorRooms).toBe(16);
    expect(log.maxInteriorExits).toBe(32);
    expect(log.maxInteriorDetailsPerRoom).toBe(32);
    expect(log.maxTenderReachCm).toBe(10000);
    expect(log.recoveryProfilesCount).toBe(3);
    expect(log.rules).toHaveLength(3);
    expect(log.checkShipCommand).toBe("+ship");
    expect(log.checkBayShipCommand).toBe("+bay ship");
    expect(log.checkTvCommand).toBe("+tv");
  });

  it("Wave VV: exposes authored UnitSpec schemas (3 mobility modes, 5% jam/10% dmg odds) and hull dry-mass partition (3% loss, 60% scrap, 25% yard margin) rules", () => {
    // 1. Authored UnitSpec Schemas & Default Component Hit Odds
    const unt = buildAuthoredUnitSpecSchemasRulesAdvisor({});
    expect(unt.status).toBe("authored_unit_spec_schemas_rules_ready");
    expect(unt.groundLocomotionSchemasCount).toBe(3);
    expect(unt.maxStowageVolumeLiters).toBe(1000000000);
    expect(unt.coreClassMaxOrdinal).toBe(3);
    expect(unt.defaultComponentJamPermille).toBe(50);
    expect(unt.defaultComponentDamagePermille).toBe(100);
    expect(unt.singleBindMintGuaranteesCatalogAgreement).toBe(true);
    expect(unt.rules).toHaveLength(3);
    expect(unt.checkBayShipCommand).toBe("+bay ship");
    expect(unt.checkCoreCommand).toBe("+core");
    expect(unt.checkSortiePlansCommand).toBe("+sortie/plans");

    // 2. Hull Mass-Budget Partition & Yard/Scrap Economics
    const mss = buildHullMassBudgetPartitionRulesAdvisor({});
    expect(mss.status).toBe("hull_mass_budget_partition_rules_ready");
    expect(mss.assemblyLossPermille).toBe(30);
    expect(mss.scrapRecoveryPermille).toBe(600);
    expect(mss.yardWorkUnitMinor).toBe(6875);
    expect(mss.yardMarginPermille).toBe(250);
    expect(mss.coreClassIKg).toBe(150);
    expect(mss.coreClassIIKg).toBe(250);
    expect(mss.coreClassIIIKg).toBe(500);
    expect(mss.armorVehicleHaulerStructureSharePermille).toBe(750);
    expect(mss.walkerStructureSharePermille).toBe(700);
    expect(mss.droneStructureSharePermille).toBe(650);
    expect(mss.repairsRoundUpScrapRoundsDown).toBe(true);
    expect(mss.rules).toHaveLength(3);
    expect(mss.checkYardCommand).toBe("+yard");
    expect(mss.checkWorksCommand).toBe("+works");
    expect(mss.checkSalvageCommand).toBe("+salvage");
  });

  it("Wave VW: exposes class cab templates (Armor/Walker post-bind) and integer monotone hit-curve resolution table rules", () => {
    // 1. Class Cab Templates
    const tpl = buildClassCabTemplatesRulesAdvisor({});
    expect(tpl.status).toBe("class_cab_templates_rules_ready");
    expect(tpl.cabTemplatesVersion).toBe(1);
    expect(tpl.knownCabTemplatesCount).toBe(2);
    expect(tpl.cabBerthsCount).toBe(1);
    expect(tpl.appliedPostBindingWithoutMovingMassBudget).toBe(true);
    expect(tpl.refusesDoubleTemplatedOrSelfAuthoredDesigns).toBe(true);
    expect(tpl.rules).toHaveLength(3);
    expect(tpl.checkYardCommand).toBe("+yard");
    expect(tpl.checkBayShipCommand).toBe("+bay ship");
    expect(tpl.checkShipCommand).toBe("+ship");

    // 2. Integer Monotone Hit-Curve Resolution Table
    const rsl = buildHitCurveResolutionTableRulesAdvisor({});
    expect(rsl.status).toBe("hit_curve_resolution_table_rules_ready");
    expect(rsl.probabilityPermilleUnit).toBe(1000);
    expect(rsl.maxHitCurvePoints).toBe(32);
    expect(rsl.maxHitCurveX).toBe(1000000);
    expect(rsl.maxErrorWeightPermille).toBe(10000);
    expect(rsl.defaultBeamAttenuationPermille).toBe(1000);
    expect(rsl.errorTermWeightsCount).toBe(5);
    expect(rsl.monotoneByValidationAndClampedToMinMax).toBe(true);
    expect(rsl.integerArithmeticSharedWithCockpitOdds).toBe(true);
    expect(rsl.rules).toHaveLength(3);
    expect(rsl.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(rsl.checkMindsCommand).toBe("+minds");
    expect(rsl.checkWorksCommand).toBe("+works");
  });

  it("Wave VX: exposes authored core definitions (I/II/III only, 10-key payload) and compiled content catalog (11 extension tables, unified loader) rules", () => {
    // 1. Authored Core Definitions
    const cor = buildAuthoredCoreDefinitionsRulesAdvisor({});
    expect(cor.status).toBe("authored_core_definitions_rules_ready");
    expect(cor.authoredCoreClassesCount).toBe(3);
    expect(cor.profilePayloadKeysCount).toBe(10);
    expect(cor.coreCellMaxOrdinal).toBe(3);
    expect(cor.classZeroRefusedAtLoadAsNoCore).toBe(true);
    expect(cor.governedDefaultsTrueWhenOmitted).toBe(true);
    expect(cor.liveThinkReadsCoreClassCellNotPayload).toBe(true);
    expect(cor.rules).toHaveLength(3);
    expect(cor.checkCoreCommand).toBe("+core");
    expect(cor.checkMindsCommand).toBe("+minds");
    expect(cor.checkBayShipCommand).toBe("+bay ship");

    // 2. Compiled Content Catalog & Extension Tiers
    const cnt = buildCompiledContentCatalogRulesAdvisor({});
    expect(cnt.status).toBe("compiled_content_catalog_rules_ready");
    expect(cnt.fieldedExtensionTablesCount).toBe(11);
    expect(cnt.compiledToolDocsCount).toBe(3);
    expect(cnt.unifiedLoaderWithIdVersionDedup).toBe(true);
    expect(cnt.builtInsStayOutOfOperatorPackLedger).toBe(true);
    expect(cnt.definitionPacksVerifiedOnlyNeverApplied).toBe(true);
    expect(cnt.rules).toHaveLength(3);
    expect(cnt.checkMarketCommand).toBe("+market");
    expect(cnt.checkShipCommand).toBe("+ship");
    expect(cnt.checkSortiePlansCommand).toBe("+sortie/plans");
  });

  it("Wave VY: exposes body.ground pulled survey grid (56x28 provinces, 4 HMAC glyphs) and site.map dual views (28x28 / 32x32, observer isolation) rules", () => {
    // 1. body.ground Pulled Survey Grid
    const gnd = buildBodyGroundChartFeedRulesAdvisor({});
    expect(gnd.status).toBe("body_ground_chart_feed_rules_ready");
    expect(gnd.schemaVersion).toBe(1);
    expect(gnd.provinceColumns).toBe(56);
    expect(gnd.provinceRows).toBe(28);
    expect(gnd.washGlyphWordsCount).toBe(4);
    expect(gnd.cellColumns).toBe(1);
    expect(gnd.sharedHmacSurveyIdenticalForAllViewers).toBe(true);
    expect(gnd.zeroWarmSitePureKeyedBestReading).toBe(true);
    expect(gnd.rules).toHaveLength(3);
    expect(gnd.checkGroundChartCommand).toBe("+chart/ground");
    expect(gnd.checkSurveyCommand).toBe("+survey");
    expect(gnd.checkShipCommand).toBe("+ship");

    // 2. site.map Dual Views & Observer Isolation
    const sit = buildSiteMapObserverFeedRulesAdvisor({});
    expect(sit.status).toBe("site_map_observer_feed_rules_ready");
    expect(sit.schemaVersion).toBe(1);
    expect(sit.driveViewCells).toBe(28);
    expect(sit.siteViewCells).toBe(32);
    expect(sit.driveCellEdgeCm).toBe(1000);
    expect(sit.siteViewCellCm256).toBe(8000);
    expect(sit.maxReadingRows).toBe(12);
    expect(sit.maxLineColumns).toBe(118);
    expect(sit.maxLogLines).toBe(6);
    expect(sit.pushedTvStatusTriggersPullRefresh).toBe(true);
    expect(sit.strictObserverChartIsolationAndAnonymousOtherRigs).toBe(true);
    expect(sit.rules).toHaveLength(3);
    expect(sit.checkTvCommand).toBe("+tv");
    expect(sit.checkGroundChartCommand).toBe("+chart/ground");
    expect(sit.checkSurveyCommand).toBe("+survey");
  });

  it("Wave VZ: exposes refit bay part catalog (bay_refit, grade 9/3, 4 IC h) and procurement ledger index (20-digit org, 3 phases, op-hex guard) rules", () => {
    // 1. Refit Bay Part Catalog & Return Grades
    const bay = buildRefitBayPartCatalogRulesAdvisor({});
    expect(bay.status).toBe("refit_bay_part_catalog_rules_ready");
    expect(bay.recipeId).toBe("bay_refit");
    expect(bay.intactReturnGrade).toBe(9);
    expect(bay.wornReturnGrade).toBe(3);
    expect(bay.bayWorkUnitsIcHours).toBe(4);
    expect(bay.defaultMaxFeeMinor).toBe(100000);
    expect(bay.partHardwareRowSharedAcrossHulls).toBe(true);
    expect(bay.coresExcludedFromBayPartCatalog).toBe(true);
    expect(bay.rules).toHaveLength(3);
    expect(bay.checkBayCommand).toBe("+bay ship");
    expect(bay.checkBayQuoteCommand).toBe("+bay/quote ship");
    expect(bay.checkMarketCommand).toBe("+market");

    // 2. House Procurement Ledger & Operation-Uniqueness Index
    const prc = buildProcurementLedgerIndexRulesAdvisor({});
    expect(prc.status).toBe("procurement_ledger_index_rules_ready");
    expect(prc.rowFormatVersion).toBe(1);
    expect(prc.orgPrefixDigits).toBe(20);
    expect(prc.ordinalDigits).toBe(6);
    expect(prc.monthMin).toBe(1);
    expect(prc.monthMax).toBe(12);
    expect(prc.phasesCount).toBe(3);
    expect(prc.refundedPhaseExcludedFromMonthlyBudget).toBe(true);
    expect(prc.operationUniquenessIndexPreventsStaleDuplicates).toBe(true);
    expect(prc.rules).toHaveLength(3);
    expect(prc.checkMindsCommand).toBe("+minds");
    expect(prc.checkMarketCommand).toBe("+market");
    expect(prc.checkCreditCommand).toBe("+credit");
  });

  it("Wave WA: exposes relay world Terms of Service front (Luna star v2+, 4-seg clock) and underwriting publication authority (64 sources, live fence) rules", () => {
    // 1. Relay World Terms of Service Front
    const rly = buildRelayWorldTermsFrontRulesAdvisor({});
    expect(rly.status).toBe("relay_world_terms_front_rules_ready");
    expect(rly.storyVersion).toBe(1);
    expect(rly.minFullStarVersion).toBe(2);
    expect(rly.publicNodesCount).toBe(5);
    expect(rly.publicPairsCount).toBe(4);
    expect(rly.clockSegments).toBe(4);
    expect(rly.throttledSegments).toBe(2);
    expect(rly.suspendedSegments).toBe(4);
    expect(rly.maxCaseFacts).toBe(2);
    expect(rly.maxSourceBytes).toBe(48);
    expect(rly.maxReasonBytes).toBe(160);
    expect(rly.historyOnlyNeverSecondBillingEngine).toBe(true);
    expect(rly.cancellationPreservesExistingServiceDebt).toBe(true);
    expect(rly.rules).toHaveLength(3);
    expect(rly.checkRelayPairCommand).toBe("+relaypair");
    expect(rly.checkRelayFleetCommand).toBe("+relayfleet");
    expect(rly.checkCreditCommand).toBe("+credit");

    // 2. Underwriting Publication Authority & Live Revision Fence
    const aut = buildUnderwritingPublicationAuthorityRulesAdvisor({});
    expect(aut.status).toBe("underwriting_publication_authority_rules_ready");
    expect(aut.capabilityId).toBe("economy.coverage.publish");
    expect(aut.maxPublicationSources).toBe(64);
    expect(aut.allowedSourceTagsCount).toBe(4);
    expect(aut.requiredReadyOwnersCount).toBe(4);
    expect(aut.livePrepareFenceReverifiesRevisions).toBe(true);
    expect(aut.serializedWitnessNeverGrantsAuthority).toBe(true);
    expect(aut.rules).toHaveLength(3);
    expect(aut.checkCreditCommand).toBe("+credit");
    expect(aut.checkShipCommand).toBe("+ship");
    expect(aut.checkMarketCommand).toBe("+market");
  });

  it("Wave WB: exposes underwriting 8-family boot audit inverse (128/page, 65,536 cap) and core counter pacer (2 s tick, 3 patience / 4 tries, go consent) rules", () => {
    // 1. Underwriting 8-Family Boot Audit Inverse
    const aud = buildUnderwritingBootAuditRulesAdvisor({});
    expect(aud.status).toBe("underwriting_boot_audit_rules_ready");
    expect(aud.auditedFamiliesCount).toBe(8);
    expect(aud.scanPageSize).toBe(128);
    expect(aud.maxRowsPerFamily).toBe(65536);
    expect(aud.hullKeyHexDigits).toBe(8);
    expect(aud.enforcesUniqueCommitsRequestsAndOpens).toBe(true);
    expect(aud.loadedBytesNeverMintDepartureOrLossAuthority).toBe(true);
    expect(aud.rules).toHaveLength(3);
    expect(aud.checkCreditCommand).toBe("+credit");
    expect(aud.checkShipCommand).toBe("+ship");
    expect(aud.checkMarketCommand).toBe("+market");

    // 2. Fitting Shop Core Counter Pacer
    const cnt = buildCoreFittingCounterPacerRulesAdvisor({});
    expect(cnt.status).toBe("core_fitting_counter_pacer_rules_ready");
    expect(cnt.tickPeriodSeconds).toBe(2);
    expect(cnt.stepPatienceFires).toBe(3);
    expect(cnt.maxStepTries).toBe(4);
    expect(cnt.maxConcurrentRequestsPerPlayer).toBe(1);
    expect(cnt.explicitGoConsentRequired).toBe(true);
    expect(cnt.durableProjectionResumesAcrossRestarts).toBe(true);
    expect(cnt.nonGodShopAgentOnly).toBe(true);
    expect(cnt.rules).toHaveLength(3);
    expect(cnt.checkCoreCommand).toBe("+core");
    expect(cnt.checkBayCommand).toBe("+bay ship");
    expect(cnt.checkCoopCommand).toBe("+coop");
  });

  it("Wave WC: exposes bay facility job classes (CarrierBay 2x time same labor, 7 jobs) and hull bay record (5 rights, 64 jobs, 1,000 kg/t bale) rules", () => {
    // 1. Bay Facility Job Classes
    const cls = buildBayFacilityJobClassesRulesAdvisor({});
    expect(cls.status).toBe("bay_facility_job_classes_rules_ready");
    expect(cls.facilityClassesCount).toBe(2);
    expect(cls.carrierBayTimeFactor).toBe(2);
    expect(cls.bayJobVariantsCount).toBe(7);
    expect(cls.orderSelectorWordsCount).toBe(6);
    expect(cls.carrierBayDoublesTimeSameLaborCost).toBe(true);
    expect(cls.rebuildAndReplaceRequireWorkshop).toBe(true);
    expect(cls.feeSplitsLaborAndStorePartPrice).toBe(true);
    expect(cls.rules).toHaveLength(3);
    expect(cls.checkBayCommand).toBe("+bay ship");
    expect(cls.checkBayQuoteCommand).toBe("+bay/quote ship");
    expect(cls.checkMarketCommand).toBe("+market");

    // 2. Hull Bay Record & 5 Authority Rights
    const hul = buildHullBayRecordAuthorityRulesAdvisor({});
    expect(hul.status).toBe("hull_bay_record_authority_rules_ready");
    expect(hul.schemaVersion).toBe(1);
    expect(hul.maxOrderJobs).toBe(64);
    expect(hul.maxClaimLots).toBe(16);
    expect(hul.authorityRightsCount).toBe(5);
    expect(hul.orderStatusesCount).toBe(3);
    expect(hul.kgPerMetricTon).toBe(1000);
    expect(hul.subTonBaleTravelsWithHull).toBe(true);
    expect(hul.unitRevisionAndFeeConsentPinned).toBe(true);
    expect(hul.rules).toHaveLength(3);
    expect(hul.checkBayCommand).toBe("+bay ship");
    expect(hul.checkBayQuoteCommand).toBe("+bay/quote ship");
    expect(hul.checkSalvageCommand).toBe("+salvage");
  });

  it("Wave WD: exposes strategic relay radio metric (32 ports / 64 hulls, capital socket) and Luna star content pack (6 geography packs, narrow v1 migration) rules", () => {
    // 1. Strategic Relay Radio Metric
    const met = buildStrategicRelayRadioMetricRulesAdvisor({});
    expect(met.status).toBe("strategic_relay_radio_metric_rules_ready");
    expect(met.maxStrategicPorts).toBe(32);
    expect(met.maxStrategicHulls).toBe(64);
    expect(met.readOnlySnapshotCreatesNoShipCoordinate).toBe(true);
    expect(met.oversizedMapsRefuseCleanlyWithoutSilentDrop).toBe(true);
    expect(met.mobileCoverageRequiresCommissionedCapitalSocket).toBe(true);
    expect(met.rules).toHaveLength(3);
    expect(met.checkRelayPairCommand).toBe("+relaypair");
    expect(met.checkRelayFleetCommand).toBe("+relayfleet");
    expect(met.checkChartCommand).toBe("+chart");

    // 2. Luna Star Relay Content Pack & Narrow v1 Migration
    const cnt = buildLunaStarRelayContentRulesAdvisor({});
    expect(cnt.status).toBe("luna_star_relay_content_rules_ready");
    expect(cnt.regionPacksCount).toBe(2);
    expect(cnt.stationNeighborhoodPacksCount).toBe(4);
    expect(cnt.geographyPacksCount).toBe(6);
    expect(cnt.maxOperatorNameBytes).toBe(80);
    expect(cnt.maxNodeLabelBytes).toBe(128);
    expect(cnt.maxPairCapacityPerIcSecond).toBe(1000000);
    expect(cnt.narrowV1MigrationPreservesPrivateExtrasAndLoss).toBe(true);
    expect(cnt.independentSanctionsSurviveArrearsCure).toBe(true);
    expect(cnt.rules).toHaveLength(3);
    expect(cnt.checkRelayPairCommand).toBe("+relaypair");
    expect(cnt.checkRelayStockCommand).toBe("+relaypair");
    expect(cnt.checkRelayFleetCommand).toBe("+relayfleet");
  });

  it("Wave WE: exposes pilot sheet schema (tacsim v1, 3 sections / 8 fields, zero vitals) and dice-expression roll (strict limits, turn-gated, shared RNG) rules", () => {
    // 1. Pilot Sheet Schema
    const sch = buildPilotSheetSchemaRulesAdvisor({});
    expect(sch.status).toBe("pilot_sheet_schema_rules_ready");
    expect(sch.rulesetId).toBe("tacsim");
    expect(sch.schemaVersion).toBe(1);
    expect(sch.sectionsCount).toBe(3);
    expect(sch.fieldsCount).toBe(8);
    expect(sch.ratingsCount).toBe(3);
    expect(sch.ratingMin).toBe(1);
    expect(sch.ratingMax).toBe(5);
    expect(sch.nameMaxLen).toBe(64);
    expect(sch.callsignMaxLen).toBe(24);
    expect(sch.conceptMaxLen).toBe(120);
    expect(sch.reputationMin).toBe(-5);
    expect(sch.reputationMax).toBe(5);
    expect(sch.standingFieldsStaffOnly).toBe(true);
    expect(sch.zeroVitalsOrHealthTrack).toBe(true);
    expect(sch.rules).toHaveLength(3);
    expect(sch.checkShipCommand).toBe("+ship");
    expect(sch.checkQuestCommand).toBe("+quest");
    expect(sch.checkCreditCommand).toBe("+credit");

    // 2. Generic Dice-Expression Roll Evaluator
    const rol = buildDiceExpressionRollRulesAdvisor({});
    expect(rol.status).toBe("dice_expression_roll_rules_ready");
    expect(rol.turnGatedInTimestopScenes).toBe(true);
    expect(rol.refusesOversizedRatherThanSilentCap).toBe(true);
    expect(rol.droppedDiceShownInParentheses).toBe(true);
    expect(rol.sharesSeededStreamWithNpcChecks).toBe(true);
    expect(rol.tacticalCombatNeverTouchesDice).toBe(true);
    expect(rol.rules).toHaveLength(3);
    expect(rol.checkQuestCommand).toBe("+quest");
    expect(rol.checkShipCommand).toBe("+ship");
    expect(rol.checkCrewCommand).toBe("+sortie/crew");
  });

  it("Wave WF: exposes arena 5-step sensor perception (1,000‰ signature, ECM/ECCM) and bounded integer A* pathfinding (65,536 cells, 181/128, 1,024-cell probe) rules", () => {
    // 1. Arena Sensor Perception & ECM/ECCM
    const prc = buildArenaSensorPerceptionRulesAdvisor({});
    expect(prc.status).toBe("arena_sensor_perception_rules_ready");
    expect(prc.passStepsCount).toBe(5);
    expect(prc.fullSignaturePermille).toBe(1000);
    expect(prc.lightWoodsAttenuation).toBe(25);
    expect(prc.heavyWoodsAttenuation).toBe(60);
    expect(prc.noCrossObserverCache).toBe(true);
    expect(prc.passiveOpticsWorkWithoutPower).toBe(true);
    expect(prc.observerCenteredEcmWithPassiveEccmInverse).toBe(true);
    expect(prc.rules).toHaveLength(3);
    expect(prc.checkPlansCommand).toBe("+sortie/plans");
    expect(prc.checkTvCommand).toBe("+tv");
    expect(prc.checkShipCommand).toBe("+ship");

    // 2. Arena Bounded Integer A* Pathfinding
    const pth = buildArenaBoundedAstarPathfindingRulesAdvisor({});
    expect(pth.status).toBe("arena_bounded_astar_pathfinding_rules_ready");
    expect(pth.maxBudgetCells).toBe(65536);
    expect(pth.diagonalNum).toBe(181);
    expect(pth.diagonalDen).toBe(128);
    expect(pth.pocketProbeCells).toBe(1024);
    expect(pth.neighborCount).toBe(8);
    expect(pth.failureKindsCount).toBe(3);
    expect(pth.generationStampedReusableScratch).toBe(true);
    expect(pth.safeDiagonalShoulderMatchesMotion).toBe(true);
    expect(pth.rules).toHaveLength(3);
    expect(pth.checkPlansCommand).toBe("+sortie/plans");
    expect(pth.checkTvCommand).toBe("+tv");
    expect(pth.checkGroundChartCommand).toBe("+chart/ground");
  });

  it("Wave WG: exposes NPC grounding check ability (diff 7 / 1–30, mod ±10, tag >= 3) and arena shot acceptance (lock->cycle->empty->power, pinned launch eye) rules", () => {
    // 1. NPC Grounding check Ability
    const agt = buildNpcGroundingCheckRulesAdvisor({});
    expect(agt.status).toBe("npc_grounding_check_rules_ready");
    expect(agt.abilityName).toBe("check");
    expect(agt.defaultDifficulty).toBe(7);
    expect(agt.maxDifficulty).toBe(30);
    expect(agt.modifierBound).toBe(10);
    expect(agt.capabilityTagMinDots).toBe(3);
    expect(agt.ratingsCount).toBe(3);
    expect(agt.engineRollsAfterModelTurnOnOwnSheetOnly).toBe(true);
    expect(agt.conceptNeverBecomesMachineTag).toBe(true);
    expect(agt.rules).toHaveLength(3);
    expect(agt.checkQuestCommand).toBe("+quest");
    expect(agt.checkCrewCommand).toBe("+sortie/crew");
    expect(agt.checkShipCommand).toBe("+ship");

    // 2. Arena Shot Acceptance & Launch-Eye Flight Time
    const wpn = buildArenaShotAcceptanceRulesAdvisor({});
    expect(wpn.status).toBe("arena_shot_acceptance_rules_ready");
    expect(wpn.refusalOrderStepsCount).toBe(4);
    expect(wpn.firedByOriginsCount).toBe(4);
    expect(wpn.defaultWeaponId).toBe("cannon");
    expect(wpn.beamFlightMs).toBe(0);
    expect(wpn.powerCheckedLastInRefusalOrder).toBe(true);
    expect(wpn.blockedOrFullCoverShotsAcceptedNoFreeProbe).toBe(true);
    expect(wpn.launchEyePinnedForInFlightResolution).toBe(true);
    expect(wpn.rules).toHaveLength(3);
    expect(wpn.checkPlansCommand).toBe("+sortie/plans");
    expect(wpn.checkBayCommand).toBe("+bay ship");
    expect(wpn.checkShipCommand).toBe("+ship");
  });

  it("Wave WH: exposes arena keyed-hash RNG (7 draw labels, SHA-256 contact PRF) and absent-player mind rule (10-cell guard leash, 3 postures, 4 denials) rules", () => {
    // 1. Arena Keyed-Hash RNG
    const rng = buildArenaKeyedHashRngRulesAdvisor({});
    expect(rng.status).toBe("arena_keyed_hash_rng_rules_ready");
    expect(rng.pinnedLabelKindsCount).toBe(7);
    expect(rng.statelessKeyedDrawNeverShiftsNeighbors).toBe(true);
    expect(rng.canonicalDecimalRoundTripExact).toBe(true);
    expect(rng.contactIdsDomainSeparatedSha256Prf).toBe(true);
    expect(rng.epochSaltedReacquisitionIsolation).toBe(true);
    expect(rng.rules).toHaveLength(3);
    expect(rng.checkPlansCommand).toBe("+sortie/plans");
    expect(rng.checkMindsCommand).toBe("+minds");
    expect(rng.checkShipCommand).toBe("+ship");

    // 2. Absent-Player Mind Rule & Guard Leash
    const abs = buildArenaAbsentPlayerMindRulesAdvisor({});
    expect(abs.status).toBe("arena_absent_player_mind_rules_ready");
    expect(abs.guardLeashCells).toBe(10);
    expect(abs.posturesCount).toBe(3);
    expect(abs.deniedReasonsCount).toBe(4);
    expect(abs.neverOpensFireFirstMinesOrTrades).toBe(true);
    expect(abs.guardDegradesToReturnWhenDefenseless).toBe(true);
    expect(abs.zeroPostureOrAbsentLeakToAttackers).toBe(true);
    expect(abs.rules).toHaveLength(3);
    expect(abs.checkPlansCommand).toBe("+sortie/plans");
    expect(abs.checkMindsCommand).toBe("+minds");
    expect(abs.checkTvCommand).toBe("+tv");
  });

  it("Wave WI: exposes balanced squad dealing (max 16/squad, 32/side, no cmdr handover) and deliberation cost guard (12 cols, worst-call pre-dispatch) rules", () => {
    // 1. Balanced Squad Dealing & Decapitation Fallback
    const sqd = buildDeliberationSquadDealingRulesAdvisor({});
    expect(sqd.status).toBe("deliberation_squad_dealing_rules_ready");
    expect(sqd.defaultSquadSize).toBe(4);
    expect(sqd.maxSquadSize).toBe(16);
    expect(sqd.maxSquadsPerSide).toBe(32);
    expect(sqd.dealtEvenlyNotChunked).toBe(true);
    expect(sqd.lowestUnitIdCommanderNoHandoverOnWreck).toBe(true);
    expect(sqd.seatedPlayerUnitsExcludedFromSquads).toBe(true);
    expect(sqd.rules).toHaveLength(3);
    expect(sqd.checkPlansCommand).toBe("+sortie/plans");
    expect(sqd.checkCrewCommand).toBe("+sortie/crew");
    expect(sqd.checkMindsCommand).toBe("+minds");

    // 2. Deliberation Unit-Minute Cost Table & CostGuard
    const cst = buildDeliberationCostGuardRulesAdvisor({});
    expect(cst.status).toBe("deliberation_cost_guard_rules_ready");
    expect(cst.routeKey).toBe("tacsim_deliberate");
    expect(cst.tableColumnsCount).toBe(12);
    expect(cst.budgetLedgerScopesCount).toBe(4);
    expect(cst.normalizesPerUnitMinute).toBe(true);
    expect(cst.preCallGuardUsesWorstSeenCost).toBe(true);
    expect(cst.ledgerTokensNeverEvictOnAuditWrap).toBe(true);
    expect(cst.rules).toHaveLength(3);
    expect(cst.checkPlansCommand).toBe("+sortie/plans");
    expect(cst.checkMindsCommand).toBe("+minds");
    expect(cst.checkCreditCommand).toBe("+credit");
  });

  it("Wave WJ: exposes mind workshop retirement gate (metadata-only, no fallback) and filed source reader (3 seams, <= 200 lines, sync physical conn) rules", () => {
    // 1. Mind Workshop Retirement Gate
    const ret = buildMindWorkshopRetirementGateRulesAdvisor({});
    expect(ret.status).toBe("mind_workshop_retirement_gate_rules_ready");
    expect(ret.metadataOnlyNeverReadsPaidOrSourceAuthority).toBe(true);
    expect(ret.markedRefusalNeverFallsBackToLifecycle).toBe(true);
    expect(ret.rechecksConnectionBindingAndQueueCapacity).toBe(true);
    expect(ret.observedAuthoritativeSubmissionOnly).toBe(true);
    expect(ret.rules).toHaveLength(3);
    expect(ret.checkMindsCommand).toBe("+minds");
    expect(ret.checkMarketCommand).toBe("+market");
    expect(ret.checkCreditCommand).toBe("+credit");

    // 2. Connection-Bound Filed Source Reader
    const src = buildMindFiledSourceReaderRulesAdvisor({});
    expect(src.status).toBe("mind_filed_source_reader_rules_ready");
    expect(src.ownerReadSeamsCount).toBe(3);
    expect(src.maxLinesPerReadSlice).toBe(200);
    expect(src.firstLineMin).toBe(1);
    expect(src.synchronousConnectionBoundNeverQueuedAsJob).toBe(true);
    expect(src.bypassesSessionResumeFeed).toBe(true);
    expect(src.dependentFailureNeverFallsBackToPaidReader).toBe(true);
    expect(src.rules).toHaveLength(3);
    expect(src.checkMindsCommand).toBe("+minds");
    expect(src.checkMarketCommand).toBe("+market");
    expect(src.checkPlansCommand).toBe("+sortie/plans");
  });

  it("Wave WK: exposes simulator center identity ladders (3 rooms, 12 pods, 2 ladders) and atomic mid-field join (Chebyshev rings, clone-and-swap) rules", () => {
    // 1. Simulator Center Identity Ladders
    const ctr = buildSimulatorCenterIdentityLaddersRulesAdvisor({});
    expect(ctr.status).toBe("simulator_center_identity_ladders_rules_ready");
    expect(ctr.centerRoomsCount).toBe(3);
    expect(ctr.podsPerSide).toBe(6);
    expect(ctr.totalPodEntries).toBe(12);
    expect(ctr.identityLaddersCount).toBe(2);
    expect(ctr.packEntryIdsReplaceNameMatching).toBe(true);
    expect(ctr.seatedPodPilotCountsInTeamRoom).toBe(true);
    expect(ctr.rules).toHaveLength(3);
    expect(ctr.checkPlansCommand).toBe("+sortie/plans");
    expect(ctr.checkShipCommand).toBe("+ship");
    expect(ctr.checkQuestCommand).toBe("+quest");

    // 2. Atomic Mid-Field Unit Join
    const jon = buildArenaAtomicMidFieldJoinRulesAdvisor({});
    expect(jon.status).toBe("arena_atomic_mid_field_join_rules_ready");
    expect(jon.icHostEndedFieldOnly).toBe(true);
    expect(jon.chebyshevRowMajorRingPlacement).toBe(true);
    expect(jon.atomicCloneAndSwapLeavesArenaUntouchedOnError).toBe(true);
    expect(jon.scriptedSealRequiresRetainedSourceAndNeverVoidsField).toBe(true);
    expect(jon.reclaimsUnusedCardsAndClearsWithdrawnTombstone).toBe(true);
    expect(jon.rules).toHaveLength(3);
    expect(jon.checkPlansCommand).toBe("+sortie/plans");
    expect(jon.checkCrewCommand).toBe("+sortie/crew");
    expect(jon.checkTvCommand).toBe("+tv");
  });

  it("Wave WL: exposes scripted mind station verbs (3 channels, 16 intents, 64 B weapon IDs) and source-free arena.mind trace feed (4,096 followers, 60 KiB, 64 thinks) rules", () => {
    // 1. Mind Station Verbs
    const stn = buildMindStationVerbsRulesAdvisor({});
    expect(stn.status).toBe("mind_station_verbs_rules_ready");
    expect(stn.stationChannelsCount).toBe(3);
    expect(stn.maxIntentsPerThink).toBe(16);
    expect(stn.maxWeaponIdBytes).toBe(64);
    expect(stn.armPermilleMax).toBe(1000);
    expect(stn.noOrderReleasePlaceBoardOrExitVerbs).toBe(true);
    expect(stn.ungrantedFireWritesTraceAndNeverFaults).toBe(true);
    expect(stn.rules).toHaveLength(3);
    expect(stn.checkMindsCommand).toBe("+minds");
    expect(stn.checkPlansCommand).toBe("+sortie/plans");
    expect(stn.checkShipCommand).toBe("+ship");

    // 2. Source-Free arena.mind Trace Feed
    const trc = buildMindTraceFeedRulesAdvisor({});
    expect(trc.status).toBe("mind_trace_feed_rules_ready");
    expect(trc.maxFollowers).toBe(4096);
    expect(trc.maxPayloadBytes).toBe(61440);
    expect(trc.maxThinksPerRead).toBe(64);
    expect(trc.sha256WatermarkSkipsUnchangedJson).toBe(true);
    expect(trc.newestFirstPackingCountsOmittedThinks).toBe(true);
    expect(trc.connectionBoundBypassResumeRing).toBe(true);
    expect(trc.rules).toHaveLength(3);
    expect(trc.checkMindsCommand).toBe("+minds");
    expect(trc.checkPlansCommand).toBe("+sortie/plans");
    expect(trc.checkShipCommand).toBe("+ship");
  });

  it("Wave WM: exposes compact standard mind starter (< 1 KiB, 24 Line fields, Class I) and metered stock::* helpers (7 public, 31 private, cap 40) rules", () => {
    // 1. Compact Editable Standard Starter
    const str = buildMindStandardStarterRulesAdvisor({});
    expect(str.status).toBe("mind_standard_starter_rules_ready");
    expect(str.maxStarterSourceBytes).toBe(1024);
    expect(str.lineProfileFieldCount).toBe(24);
    expect(str.declaredCoreClass).toBe("I");
    expect(str.defaultsCapturedWithoutClamping).toBe(true);
    expect(str.noPrivilegedNativeFallback).toBe(true);
    expect(str.rules).toHaveLength(3);
    expect(str.checkMindsCommand).toBe("+minds");
    expect(str.checkPlansCommand).toBe("+sortie/plans");
    expect(str.checkCoreCommand).toBe("+core");

    // 2. Metered stock::* Combat Helpers
    const stk = buildMindMeteredStockHelpersRulesAdvisor({});
    expect(stk.status).toBe("mind_metered_stock_helpers_rules_ready");
    expect(stk.publicHelpersCount).toBe(7);
    expect(stk.privateReferenceFunctionsCount).toBe(31);
    expect(stk.temporaryCompileFunctionCap).toBe(40);
    expect(stk.explicitMemoryPassingNoImplicitState).toBe(true);
    expect(stk.nonemptyRulesOverrideAutoArming).toBe(true);
    expect(stk.singleCallerBudgetFailClosed).toBe(true);
    expect(stk.rules).toHaveLength(3);
    expect(stk.checkMindsCommand).toBe("+minds");
    expect(stk.checkCoreCommand).toBe("+core");
    expect(stk.checkPlansCommand).toBe("+sortie/plans");
  });

  it("Wave WN: exposes sealed mind runner installation (3 engines, shared SHA-256 compile) and deterministic state hash v2 (8 B fold, 3 tempos) rules", () => {
    // 1. Sealed Mind Runner Installation
    const sld = buildMindSealedRunnerInstallRulesAdvisor({});
    expect(sld.status).toBe("mind_sealed_runner_install_rules_ready");
    expect(sld.sealEnginesCount).toBe(3);
    expect(sld.installErrorKindsCount).toBe(2);
    expect(sld.sharedCompilationBySourceSha256).toBe(true);
    expect(sld.allOrNothingNeverSwapsMind).toBe(true);
    expect(sld.singleHullInstallPreservesPeers).toBe(true);
    expect(sld.rules).toHaveLength(3);
    expect(sld.checkMindsCommand).toBe("+minds");
    expect(sld.checkPlansCommand).toBe("+sortie/plans");
    expect(sld.checkCoreCommand).toBe("+core");

    // 2. Deterministic State Hash v2 Fold
    const hsh = buildArenaStateHashFoldRulesAdvisor({});
    expect(hsh.status).toBe("arena_state_hash_fold_rules_ready");
    expect(hsh.hashVersion).toBe(2);
    expect(hsh.foldWordBytes).toBe(8);
    expect(hsh.crossTempoTestRatesCount).toBe(3);
    expect(hsh.quantizedIntegersOnlyNoFloatOrWallTime).toBe(true);
    expect(hsh.fieldWalkReplacesJsonForNoticesAndIntents).toBe(true);
    expect(hsh.fnv1aPreservedForRngAndDesignators).toBe(true);
    expect(hsh.rules).toHaveLength(3);
    expect(hsh.checkPlansCommand).toBe("+sortie/plans");
    expect(hsh.checkTvCommand).toBe("+tv");
    expect(hsh.checkMindsCommand).toBe("+minds");
  });

  it("Wave WO: exposes arena mind seam lifecycle (1,000 ms, 16 notices/intents, 3 strikes) and stock card sliders (6 presets, 350‰, 11 carried) rules", () => {
    // 1. Arena Mind Seam Lifecycle
    const mnd = buildArenaMindSeamLifecycleRulesAdvisor({});
    expect(mnd.status).toBe("arena_mind_seam_lifecycle_rules_ready");
    expect(mnd.stockThinkIntervalMs).toBe(1000);
    expect(mnd.mindNoticeBufferCapacity).toBe(16);
    expect(mnd.maxIntentsPerThink).toBe(16);
    expect(mnd.strikesToDropToDoctrine).toBe(3);
    expect(mnd.collectedAtTickSettledNextSubstep).toBe(true);
    expect(mnd.pendingAnswerPersistedInSnapshot).toBe(true);
    expect(mnd.rules).toHaveLength(3);
    expect(mnd.checkMindsCommand).toBe("+minds");
    expect(mnd.checkPlansCommand).toBe("+sortie/plans");
    expect(mnd.checkCoreCommand).toBe("+core");

    // 2. Standard Doctrine Stock Card Sliders
    const crd = buildArenaStockCardSliderRulesAdvisor({});
    expect(crd.status).toBe("arena_stock_card_slider_rules_ready");
    expect(crd.namedPresetsCount).toBe(6);
    expect(crd.readBackSectionsCount).toBe(5);
    expect(crd.lineDefaultMinOddsPermille).toBe(350);
    expect(crd.carriedM2SlidersCount).toBe(11);
    expect(crd.refusedNeverClamped).toBe(true);
    expect(crd.linePresetAnchorsReflexConfig).toBe(true);
    expect(crd.rules).toHaveLength(3);
    expect(crd.checkMindsCommand).toBe("+minds");
    expect(crd.checkPlansCommand).toBe("+sortie/plans");
    expect(crd.checkTvCommand).toBe("+tv");
  });

  it("Wave WP: exposes observer-pure native stock mind (15 keys, 7 stages, 4+slots) and filed executable (3 classes, certified minimum, Roll re-resolve) rules", () => {
    // 1. Observer-Pure Native Stock Mind Oracle
    const stk = buildArenaNativeStockMindRulesAdvisor({});
    expect(stk.status).toBe("arena_native_stock_mind_rules_ready");
    expect(stk.canonicalMemoryKeysCount).toBe(15);
    expect(stk.emissionOrderStagesCount).toBe(7);
    expect(stk.baseIntentsPlusSlotsOverhead).toBe(4);
    expect(stk.observerPureTotalOrderNoRngOrClock).toBe(true);
    expect(stk.emitsGoalOnlyWhenChanged).toBe(true);
    expect(stk.rules).toHaveLength(3);
    expect(stk.checkMindsCommand).toBe("+minds");
    expect(stk.checkPlansCommand).toBe("+sortie/plans");
    expect(stk.checkTvCommand).toBe("+tv");

    // 2. Filed Executable Holdings
    const fld = buildMatchFiledExecutableRulesAdvisor({});
    expect(fld.status).toBe("match_filed_executable_rules_ready");
    expect(fld.ratingClassesCount).toBe(3);
    expect(fld.separatesDeclaredAndCertifiedMinimum).toBe(true);
    expect(fld.reResolvesThroughRollAtCheckout).toBe(true);
    expect(fld.sourceNeverEntersPublicListingOrAcl).toBe(true);
    expect(fld.requiresHardwareAndCapAtLeastMinimum).toBe(true);
    expect(fld.rules).toHaveLength(3);
    expect(fld.checkMindsCommand).toBe("+minds");
    expect(fld.checkCoreCommand).toBe("+core");
    expect(fld.checkMarketCommand).toBe("+market");
  });

  it("Wave WQ: exposes onboard ship sim bay (2–4 pods, 20 drill ranks, 222 s delay) and match record lifecycle (8 states, 2 running docs, 4 disjoint keys) rules", () => {
    // 1. Onboard Ship Sim Bay
    const shp = buildOnboardShipSimBayRulesAdvisor({});
    expect(shp.status).toBe("onboard_ship_sim_bay_rules_ready");
    expect(shp.commercialMaxPods).toBe(2);
    expect(shp.navalMaxPods).toBe(4);
    expect(shp.maxEntriesPerDrillLeaderboard).toBe(20);
    expect(shp.maxLocalShipHistoryEntries).toBe(10);
    expect(shp.nominalBeltDelayIcSecs).toBe(222);
    expect(shp.ephemeralVirtualUnitsNeverRiskIcCustody).toBe(true);
    expect(shp.rules).toHaveLength(3);
    expect(shp.checkShipCommand).toBe("+ship");
    expect(shp.checkPlansCommand).toBe("+sortie/plans");
    expect(shp.checkCoopCommand).toBe("+coop");

    // 2. Match Record Lifecycle
    const rec = buildMatchRecordLifecycleRulesAdvisor({});
    expect(rec.status).toBe("match_record_lifecycle_rules_ready");
    expect(rec.lifecycleStatesCount).toBe(8);
    expect(rec.terminalStatesCount).toBe(3);
    expect(rec.runningDocumentsCount).toBe(2);
    expect(rec.disjointKeyParsersCount).toBe(4);
    expect(rec.bootOnlyReadableStrictUnknownKeyRefusal).toBe(true);
    expect(rec.rules).toHaveLength(3);
    expect(rec.checkPlansCommand).toBe("+sortie/plans");
    expect(rec.checkShipCommand).toBe("+ship");
    expect(rec.checkQuestCommand).toBe("+quest");
  });

  it("Wave WR: exposes lobby selection pin retention (2 choice states, slot/fill roots) and authenticated holding access lens (4 handles, zero cache) rules", () => {
    // 1. Atomic Lobby Selection Pin Retention
    const sel = buildMatchSelectionPinRetentionRulesAdvisor({});
    expect(sel.status).toBe("match_selection_pin_retention_rules_ready");
    expect(sel.activeChoiceStatesCount).toBe(2);
    expect(sel.referenceRecordPrefixesCount).toBe(2);
    expect(sel.followUsesOwnerRetainedHeadNoExtraRoot).toBe(true);
    expect(sel.synchronousAtomicPublishAfterValidation).toBe(true);
    expect(sel.dedupesSharedRevisionsAcrossHullsIncludingRom).toBe(true);
    expect(sel.rules).toHaveLength(3);
    expect(sel.checkMindsCommand).toBe("+minds");
    expect(sel.checkPlansCommand).toBe("+sortie/plans");
    expect(sel.checkShipCommand).toBe("+ship");

    // 2. Authenticated Owner-Read Holding Lens
    const org = buildMatchOriginalAccessLensRulesAdvisor({});
    expect(org.status).toBe("match_original_access_lens_rules_ready");
    expect(org.ownerReadSeamsCount).toBe(4);
    expect(org.zeroWorldCacheOfCommercialAuthority).toBe(true);
    expect(org.personalPaidAdmitsSealedPinOnly).toBe(true);
    expect(org.detachedLegacyContextCannotAuthorizeFiled).toBe(true);
    expect(org.checkoutBuildsFreshAccessFromCurrentRoster).toBe(true);
    expect(org.rules).toHaveLength(3);
    expect(org.checkMindsCommand).toBe("+minds");
    expect(org.checkCoreCommand).toBe("+core");
    expect(org.checkMarketCommand).toBe("+market");
  });

  it("Wave WS: exposes published hardware recipes (3 recipes, 4 pack entries, inert until published) and lobby class caps (2 teams, slot ownership, scoped disclosure) rules", () => {
    // 1. Published Governed Hardware Industry Recipes
    const rcp = buildHardwarePublishedRecipesRulesAdvisor({});
    expect(rcp.status).toBe("hardware_published_recipes_rules_ready");
    expect(rcp.publishedRecipesCount).toBe(3);
    expect(rcp.packEntriesCount).toBe(4);
    expect(rcp.inertUntilOwnerPublishesExactBytes).toBe(true);
    expect(rcp.exactRecipeValidatorPerOwner).toBe(true);
    expect(rcp.noActorAccountOrStockSynthesizedOnRegister).toBe(true);
    expect(rcp.rules).toHaveLength(3);
    expect(rcp.checkCoreCommand).toBe("+core");
    expect(rcp.checkWorksCommand).toBe("+works");
    expect(rcp.checkBayCommand).toBe("+bay ship");

    // 2. Prospective Lobby Class Caps
    const cap = buildMatchLobbyClassCapsRulesAdvisor({});
    expect(cap.status).toBe("match_lobby_class_caps_rules_ready");
    expect(cap.oocTeamsCount).toBe(2);
    expect(cap.selectionVolatileRunningCapsDurable).toBe(true);
    expect(cap.slotOwnershipDeterminesPilotVsDefault).toBe(true);
    expect(cap.doctrineOnlySubstitutesNonDoctrineWhenBothSidesPresent).toBe(true);
    expect(cap.disclosureScopedToOwnerLeadOrStaff).toBe(true);
    expect(cap.rules).toHaveLength(3);
    expect(cap.checkPlansCommand).toBe("+sortie/plans");
    expect(cap.checkMindsCommand).toBe("+minds");
    expect(cap.checkCoreCommand).toBe("+core");
  });

  it("Wave WT: exposes shipyard hull design bill (30‰ loss, 20 t/day, 24 work units/day) and port consumption sink (16-act ledger, export faucet) rules", () => {
    // 1. Shipyard Hull Design Bill of Materials
    const bll = buildPortDesignBillRulesAdvisor({});
    expect(bll.status).toBe("port_design_bill_rules_ready");
    expect(bll.fabricationLossPermille).toBe(30);
    expect(bll.tonnesPerBuildDay).toBe(20);
    expect(bll.minBuildDays).toBe(2);
    expect(bll.workUnitsPerDay).toBe(24);
    expect(bll.stockCoreBilledAsModuleLotOutsideDieQuota).toBe(true);
    expect(bll.derivedFromMassBudgetNeverDriftsFromPack).toBe(true);
    expect(bll.rules).toHaveLength(3);
    expect(bll.checkYardCommand).toBe("+yard");
    expect(bll.checkWorksCommand).toBe("+works");
    expect(bll.checkMarketCommand).toBe("+market");

    // 2. Port House Consumption Sink & Export Faucet
    const cns = buildPortHouseConsumeSinkRulesAdvisor({});
    expect(cns.status).toBe("port_house_consume_sink_rules_ready");
    expect(cns.maxRecentActsAuditTail).toBe(16);
    expect(cns.consumeIdMaxBytes).toBe(1024);
    expect(cns.shrinksStandingAskBeforeConsuming).toBe(true);
    expect(cns.exportFaucetPaysOnlyUnitsConsumed).toBe(true);
    expect(cns.durableDayAndOrdinalGuardRestartReplay).toBe(true);
    expect(cns.rules).toHaveLength(3);
    expect(cns.checkMarketCommand).toBe("+market");
    expect(cns.checkVendorsCommand).toBe("+market/vendors");
    expect(cns.checkCoopCommand).toBe("+coop");
  });

  it("Wave WU: exposes thin native mind kernel wrappers (360,000 mdeg, 6 free helpers) and paid survey standing receipts (64-hex digest, +10/+5 rep) rules", () => {
    // 1. Thin Native Mind Kernel Wrappers
    const krn = buildMindNativeKernelWrappersRulesAdvisor({});
    expect(krn.status).toBe("mind_native_kernel_wrappers_rules_ready");
    expect(krn.fullTurnMillidegrees).toBe(360000);
    expect(krn.freeIntegerHelpersCount).toBe(6);
    expect(krn.singleNativeFunctionNoSecondBody).toBe(true);
    expect(krn.flatCostContactLookupAndTrackedPickers).toBe(true);
    expect(krn.holdHelpersExposeZeroCaptureState).toBe(true);
    expect(krn.rules).toHaveLength(3);
    expect(krn.checkMindsCommand).toBe("+minds");
    expect(krn.checkPlansCommand).toBe("+sortie/plans");
    expect(krn.checkTvCommand).toBe("+tv");

    // 2. Paid Survey Standing Receipts
    const srv = buildSurveyStandingReceiptsRulesAdvisor({});
    expect(srv.status).toBe("survey_standing_receipts_rules_ready");
    expect(srv.termsDigestHexLength).toBe(64);
    expect(srv.representativeTrustBonus).toBe(10);
    expect(srv.representativeDispositionBonus).toBe(5);
    expect(srv.durableReceiptsRequiredExcludesCancellations).toBe(true);
    expect(srv.requiresActivePublicOrganizationAndSingleFaction).toBe(true);
    expect(srv.rules).toHaveLength(3);
    expect(srv.checkSurveyCommand).toBe("+survey");
    expect(srv.checkCoopCommand).toBe("+coop");
    expect(srv.checkChartCommand).toBe("+chart");
  });

  it("Wave WV: exposes pure surface mining yields (3 t blind room, 24 t cap, 8-step end) and public desk affiliations (2 desks, content-latch, one-time marker) rules", () => {
    // 1. Pure Surface Mining Yield & Pace
    const min = buildSurfaceMineYieldPaceRulesAdvisor({});
    expect(min.status).toBe("surface_mine_yield_pace_rules_ready");
    expect(min.mk1BlindRoomTonnes).toBe(3);
    expect(min.maxPocketTonnes).toBe(24);
    expect(min.boundStopCausesCount).toBe(4);
    expect(min.runEndPrecedenceLevelsCount).toBe(8);
    expect(min.terrainSetsPacePocketSetsTonnes).toBe(true);
    expect(min.rules).toHaveLength(3);
    expect(min.checkTvCommand).toBe("+tv");
    expect(min.checkGroundChartCommand).toBe("+chart/ground");
    expect(min.checkSurveyCommand).toBe("+survey");

    // 2. Public Desk Affiliations
    const rel = buildPortPublicDeskAffiliationsRulesAdvisor({});
    expect(rel.status).toBe("port_public_desk_affiliations_rules_ready");
    expect(rel.authoredCeresDesksCount).toBe(2);
    expect(rel.boundByContentLatchNotName).toBe(true);
    expect(rel.oneTimeMarkerSurvivesStaffEdits).toBe(true);
    expect(rel.independentOfIntelAndMembership).toBe(true);
    expect(rel.rules).toHaveLength(3);
    expect(rel.checkCoopCommand).toBe("+coop");
    expect(rel.checkSurveyCommand).toBe("+survey");
    expect(rel.checkMarketCommand).toBe("+market");
  });

  it("Wave WW: exposes core die-certificate provenance (4 outcomes, 3 classes, mismatch -> Unknown) and lexical source normalization (32 KiB, 6 modes) rules", () => {
    // 1. Core Die-Certificate Provenance Verification
    const prv = buildCoreDieCertificateProvenanceRulesAdvisor({});
    expect(prv.status).toBe("core_die_certificate_provenance_rules_ready");
    expect(prv.provenanceKindsCount).toBe(4);
    expect(prv.dieClassesCount).toBe(3);
    expect(prv.crossChecksEconomyBirthAndIndustryProof).toBe(true);
    expect(prv.mismatchOrMissingCertificateYieldsUnknown).toBe(true);
    expect(prv.readOnlyGrantsAndConsumesNothing).toBe(true);
    expect(prv.rules).toHaveLength(3);
    expect(prv.checkCoreCommand).toBe("+core");
    expect(prv.checkMindsCommand).toBe("+minds");
    expect(prv.checkMarketCommand).toBe("+market");

    // 2. Lexical Mind Source Identity Normalization
    const nrm = buildMindSourceNormalizationRulesAdvisor({});
    expect(nrm.status).toBe("mind_source_normalization_rules_ready");
    expect(nrm.maxSourceBytes).toBe(32768);
    expect(nrm.scannerModesCount).toBe(6);
    expect(nrm.normalizesCrlfOnlyOutsideLiterals).toBe(true);
    expect(nrm.retainsLoneCrPreservingLineCount).toBe(true);
    expect(nrm.lexicalBoundaryScannerNotSecondParser).toBe(true);
    expect(nrm.rules).toHaveLength(3);
    expect(nrm.checkMindsCommand).toBe("+minds");
    expect(nrm.checkPlansCommand).toBe("+sortie/plans");
    expect(nrm.checkCoreCommand).toBe("+core");
  });

  it("Wave WX: exposes earned-contacts ring (256 hulls, IC own-sensor only) and seal license state (32-row precedence, digest invariance) rules", () => {
    // 1. Author Earned-Contacts Sensor Ring
    const ern = buildMindEarnedContactsRingRulesAdvisor({});
    expect(ern.status).toBe("mind_earned_contacts_ring_rules_ready");
    expect(ern.maxEarnedHullsPerAuthor).toBe(256);
    expect(ern.recordFormatVersion).toBe(1);
    expect(ern.oocSimModesWriteNothing).toBe(true);
    expect(ern.meshAndDetectedBlipEarnNothing).toBe(true);
    expect(ern.ownerCheckedIndexLookup).toBe(true);
    expect(ern.rules).toHaveLength(3);
    expect(ern.checkMindsCommand).toBe("+minds");
    expect(ern.checkPlansCommand).toBe("+sortie/plans");
    expect(ern.checkTvCommand).toBe("+tv");

    // 2. Seal License State Precedence
    const lic = buildMindSealLicenseStateRulesAdvisor({});
    expect(lic.status).toBe("mind_seal_license_state_rules_ready");
    expect(lic.overrideFlagsCount).toBe(3);
    expect(lic.termPhasesCount).toBe(4);
    expect(lic.truthTableRowsCount).toBe(32);
    expect(lic.stateNeverMutatesMindSealDigest).toBe(true);
    expect(lic.originFallbackMapsDoctrineDraftFiled).toBe(true);
    expect(lic.rules).toHaveLength(3);
    expect(lic.checkMindsCommand).toBe("+minds");
    expect(lic.checkMarketCommand).toBe("+market");
    expect(lic.checkCoreCommand).toBe("+core");
  });

  it("Wave WY: exposes doctrine teaching library (6 preset pages, 32 B selector, 4 KiB cap) and disposable metadata sandbox (2,000 ops, 64 KiB, cleared statements) rules", () => {
    // 1. Standard Doctrine Teaching Library
    const doc = buildMindDoctrineTeachingLibraryRulesAdvisor({});
    expect(doc.status).toBe("mind_doctrine_teaching_library_rules_ready");
    expect(doc.publicPresetPagesCount).toBe(6);
    expect(doc.maxSelectorBytes).toBe(32);
    expect(doc.maxPageBytes).toBe(4096);
    expect(doc.zeroWorldActorOrAuthorityInput).toBe(true);
    expect(doc.pureTeachingReadNeverMutatesChoice).toBe(true);
    expect(doc.rules).toHaveLength(3);
    expect(doc.checkMindsCommand).toBe("+minds");
    expect(doc.checkPlansCommand).toBe("+sortie/plans");
    expect(doc.checkTvCommand).toBe("+tv");

    // 2. Disposable Mind Metadata Sandbox
    const mtd = buildMindMetadataSandboxRulesAdvisor({});
    expect(mtd.status).toBe("mind_metadata_sandbox_rules_ready");
    expect(mtd.maxMetadataOps).toBe(2000);
    expect(mtd.maxMetadataBytes).toBe(65536);
    expect(mtd.maxMetadataNodes).toBe(4096);
    expect(mtd.maxMetadataErrBytes).toBe(256);
    expect(mtd.maxSourceBytes).toBe(32768);
    expect(mtd.stripsStatementsAndOtherFunctions).toBe(true);
    expect(mtd.externalEnvelopeStaysAuthoritative).toBe(true);
    expect(mtd.rules).toHaveLength(3);
    expect(mtd.checkMindsCommand).toBe("+minds");
    expect(mtd.checkCoreCommand).toBe("+core");
    expect(mtd.checkPlansCommand).toBe("+sortie/plans");
  });

  it("Wave WZ: exposes metered rule sample sidecar (1/think, monotonic interval, zero intents) and canonical card schema (24 stock getters, 64 B .get cap) rules", () => {
    // 1. Metered Rule Sample Sidecar
    const smp = buildMindRuleSampleSidecarRulesAdvisor({});
    expect(smp.status).toBe("mind_rule_sample_sidecar_rules_ready");
    expect(smp.maxSamplesPerThink).toBe(1);
    expect(smp.emitsZeroStationIntents).toBe(true);
    expect(smp.checksProfileOwnerAndMonotonicInterval).toBe(true);
    expect(smp.chargesContactScaledSampleFee).toBe(true);
    expect(smp.bindsOffGridPictureTimestamp).toBe(true);
    expect(smp.rules).toHaveLength(3);
    expect(smp.checkMindsCommand).toBe("+minds");
    expect(smp.checkPlansCommand).toBe("+sortie/plans");
    expect(smp.checkCoreCommand).toBe("+core");

    // 2. Canonical Read-Only Card Schema
    const crd = buildMindCanonicalCardSchemaRulesAdvisor({});
    expect(crd.status).toBe("mind_canonical_card_schema_rules_ready");
    expect(crd.stockGetterCount).toBe(24);
    expect(crd.maxFieldNameBytes).toBe(64);
    expect(crd.valueVariantsCount).toBe(4);
    expect(crd.sharedImmutableTypeNoPerSourceEngine).toBe(true);
    expect(crd.stockGettersRequireStockShapedCard).toBe(true);
    expect(crd.rules).toHaveLength(3);
    expect(crd.checkMindsCommand).toBe("+minds");
    expect(crd.checkPlansCommand).toBe("+sortie/plans");
    expect(crd.checkTvCommand).toBe("+tv");
  });

  it("Wave XA: exposes Rhai runner ROM fallback (4 fault tiers, 8 trace lines) and think context lattice (16 fee-0 calls, 4 refusal words, 16 terrain reads) rules", () => {
    // 1. Rhai Runner ROM Fallback & Fault Precedence
    const run = buildMindRhaiRunnerRulesAdvisor({});
    expect(run.status).toBe("mind_rhai_runner_rom_fallback_rules_ready");
    expect(run.faultPrecedenceTiersCount).toBe(4);
    expect(run.maxTraceLinesPerThink).toBe(8);
    expect(run.droppedUsesNativeRomStandIn).toBe(true);
    expect(run.faultReturnsZeroIntentsAndPriorMemory).toBe(true);
    expect(run.recordingClockIsolatedFromArena).toBe(true);
    expect(run.rules).toHaveLength(3);
    expect(run.checkMindsCommand).toBe("+minds");
    expect(run.checkCoreCommand).toBe("+core");
    expect(run.checkPlansCommand).toBe("+sortie/plans");

    // 2. Thread-Local Think Context Lattice
    const ctx = buildMindThinkContextRulesAdvisor({});
    expect(ctx.status).toBe("mind_think_context_lattice_rules_ready");
    expect(ctx.zeroFeeContextFunctionsCount).toBe(16);
    expect(ctx.refusalCauseWordsCount).toBe(4);
    expect(ctx.maxTerrainCallsPerThink).toBe(16);
    expect(ctx.oneThinkPerThreadArcSharedViewAndMap).toBe(true);
    expect(ctx.firstRefusalLatchedUncatchableByTry).toBe(true);
    expect(ctx.rules).toHaveLength(3);
    expect(ctx.checkMindsCommand).toBe("+minds");
    expect(ctx.checkPlansCommand).toBe("+sortie/plans");
    expect(ctx.checkTvCommand).toBe("+tv");
  });

  it("Wave XB: exposes saved draft holdings (Follow/Pin, Class I-III, original access) and world mind think pool (2 workers, FIFO, panic void) rules", () => {
    // 1. Saved Draft Mind Holdings
    const drf = buildDraftHoldingsRulesAdvisor({});
    expect(drf.status).toBe("draft_mind_holdings_checkout_rules_ready");
    expect(drf.selectionModesCount).toBe(2);
    expect(drf.minimumAuthoredCoreClass).toBe(1);
    expect(drf.excludesMarkedDerivativesViaOriginalAccess).toBe(true);
    expect(drf.checkoutRevalidatesExactSavedPinUnderOwner).toBe(true);
    expect(drf.diagnosticAccessCheckedSeparatelyFromFrozenSeal).toBe(true);
    expect(drf.rules).toHaveLength(3);
    expect(drf.checkMindsCommand).toBe("+minds");
    expect(drf.checkPlansCommand).toBe("+sortie/plans");
    expect(drf.checkCoreCommand).toBe("+core");

    // 2. Process-Wide FIFO Mind Think Pool
    const pl = buildMindThinkPoolRulesAdvisor({});
    expect(pl.status).toBe("mind_think_pool_fifo_rules_ready");
    expect(pl.defaultWorkerThreadsCount).toBe(2);
    expect(pl.fifoBatchAndJobOrderPreserved).toBe(true);
    expect(pl.saturationDelaysWakeNeverChangesResult).toBe(true);
    expect(pl.escapedWorkerPanicVoidsMatchWholeBatch).toBe(true);
    expect(pl.arenaLibraryIsolatedFromPoolModule).toBe(true);
    expect(pl.rules).toHaveLength(3);
    expect(pl.checkMindsCommand).toBe("+minds");
    expect(pl.checkCoreCommand).toBe("+core");
    expect(pl.checkTvCommand).toBe("+tv");
  });

  it("Wave XC: exposes author picture checks (6 probes, 2 workers, 8 slots, 120s TTL) and center compute pool (500k/1k/120k, 12v12 Class III) rules", () => {
    // 1. Workshop Author Picture Checks
    const chk = buildMindAuthorChecksRulesAdvisor({});
    expect(chk.status).toBe("mind_author_picture_checks_rules_ready");
    expect(chk.isolatedPicturesCount).toBe(6);
    expect(chk.workshopWorkerCount).toBe(2);
    expect(chk.maxConcurrentJobs).toBe(8);
    expect(chk.resultTtlSeconds).toBe(120);
    expect(chk.disposableSandboxAndProbeArenaPerPicture).toBe(true);
    expect(chk.checksOperatorMaxClassAndBTreeFirstProfile).toBe(true);
    expect(chk.rules).toHaveLength(3);
    expect(chk.checkMindsCommand).toBe("+minds");
    expect(chk.checkPlansCommand).toBe("+sortie/plans");
    expect(chk.checkCoreCommand).toBe("+core");

    // 2. Center Compute Pool Admission
    const pol = buildCenterComputePoolRulesAdvisor({});
    expect(pol.status).toBe("center_compute_pool_admission_rules_ready");
    expect(pol.stockPoolBaseOpsPerSecond).toBe(500000);
    expect(pol.stockPoolPerUnitOpsPerSecond).toBe(1000);
    expect(pol.stockPoolFloorOpsPerSecond).toBe(120000);
    expect(pol.maxSlotsPerSide).toBe(12);
    expect(pol.stock12v12Class3SideLoadOps).toBe(216000);
    expect(pol.countsClassCeilingsNeverMeasuredUse).toBe(true);
    expect(pol.checkedAtChoiceAndLastCheckoutGate).toBe(true);
    expect(pol.rules).toHaveLength(3);
    expect(pol.checkMindsCommand).toBe("+minds");
    expect(pol.checkCoreCommand).toBe("+core");
    expect(pol.checkTvCommand).toBe("+tv");
  });

  it("Wave XD: exposes mind authoring save boundary (256 LRU cache, isolated sandbox) and stock tank idle/boot reset (5-op plan, evidence-preserving) rules", () => {
    // 1. Immutable Mind Save Boundary
    const ath = buildMindAuthoringBoundaryRulesAdvisor({});
    expect(ath.status).toBe("mind_authoring_save_boundary_rules_ready");
    expect(ath.maxRetainedCacheEntries).toBe(256);
    expect(ath.maxCachedErrBytes).toBe(256);
    expect(ath.dedicatedValidationSandboxIsolatedFromLiveCache).toBe(true);
    expect(ath.workingTextMayBeInvalidSaveRequiresCurrentAbi).toBe(true);
    expect(ath.retainedAuditGrantsNoCertificateOrAuthority).toBe(true);
    expect(ath.rules).toHaveLength(3);
    expect(ath.checkMindsCommand).toBe("+minds");
    expect(ath.checkPlansCommand).toBe("+sortie/plans");
    expect(ath.checkCoreCommand).toBe("+core");

    // 2. Stock Tank Idle & Boot Reset
    const rst = buildStockTankResetRulesAdvisor({});
    expect(rst.status).toBe("stock_tank_idle_boot_reset_rules_ready");
    expect(rst.mutationOpKindsCount).toBe(5);
    expect(rst.checkinPreservesFinalWreckAsMatchEvidence).toBe(true);
    expect(rst.compareFirstIdempotentZeroWriteWhenClean).toBe(true);
    expect(rst.skipsDeployedAndResumedTanksNeverTouchesStaffUnits).toBe(true);
    expect(rst.rules).toHaveLength(3);
    expect(rst.checkTvCommand).toBe("+tv");
    expect(rst.checkPlansCommand).toBe("+sortie/plans");
    expect(rst.checkBayCommand).toBe("+bay ship");
  });

  it("Wave XE: exposes character-keyed mind holdings seam (6 presets, draft: prefix) and arena definition geometry seam (256x256 @ 1,000 cm, 8-cell entries) rules", () => {
    // 1. Mind Holdings Seam
    const hld = buildMindHoldingsSeamRulesAdvisor({});
    expect(hld.status).toBe("match_mind_holdings_seam_rules_ready");
    expect(hld.defaultDoctrinePresetsCount).toBe(6);
    expect(hld.keyedByBoardingCharacterNeverAccount).toBe(true);
    expect(hld.draftPrefixDisambiguatesSavedMinds).toBe(true);
    expect(hld.lobbyRecordsChoiceCheckoutResolvesAndSeals).toBe(true);
    expect(hld.rules).toHaveLength(3);
    expect(hld.checkMindsCommand).toBe("+minds");
    expect(hld.checkPlansCommand).toBe("+sortie/plans");
    expect(hld.checkCoreCommand).toBe("+core");

    // 2. Arena Definition Geometry Seam
    const def = buildArenaDefinitionSeamRulesAdvisor({});
    expect(def.status).toBe("match_arena_definition_seam_rules_ready");
    expect(def.defaultWindowCells).toBe(256);
    expect(def.arenaCellCentimeters).toBe(1000);
    expect(def.entryZoneDepthCells).toBe(8);
    expect(def.missingPackAtlasRefusesNeverSubstitutesFlat).toBe(true);
    expect(def.standInFallbackAnswersOnlyTwoStockIds).toBe(true);
    expect(def.rules).toHaveLength(3);
    expect(def.checkChartCommand).toBe("+chart/ground");
    expect(def.checkTvCommand).toBe("+tv");
    expect(def.checkPlansCommand).toBe("+sortie/plans");
  });

  it("Wave XF: exposes closed side radio nets (RedNet/BlueNet, shut see lock, checkout sweep) and unified simulator lobby surface (16 selectors, 3 rooms, 1 s tick) rules", () => {
    // 1. Closed Side Radio Nets
    const net = buildMatchSideNetsRulesAdvisor({});
    expect(net.status).toBe("match_closed_side_radio_nets_rules_ready");
    expect(net.sideNetsCount).toBe(2);
    expect(net.closedSeeLockHidesDropoutsFromOpponents).toBe(true);
    expect(net.callsignIsAliasAndTitleWithZeroSystemTraffic).toBe(true);
    expect(net.sweptAtCheckoutAndPreservedAcrossLinkDeadDrop).toBe(true);
    expect(net.rules).toHaveLength(3);
    expect(net.checkTvCommand).toBe("+tv");
    expect(net.checkPlansCommand).toBe("+sortie/plans");
    expect(net.checkMindsCommand).toBe("+minds");

    // 2. Unified Simulator Lobby Surface
    const sim = buildSimLobbySurfaceRulesAdvisor({});
    expect(sim.status).toBe("match_sim_lobby_surface_rules_ready");
    expect(sim.lobbySelectorsCount).toBe(16);
    expect(sim.contextualCenterRoomsCount).toBe(3);
    expect(sim.boardingTickPeriodSeconds).toBe(1);
    expect(sim.switchAndLeadingWordShareOneParserPath).toBe(true);
    expect(sim.rules).toHaveLength(3);
    expect(sim.checkPlansCommand).toBe("+sortie/plans");
    expect(sim.checkTvCommand).toBe("+tv");
    expect(sim.checkMindsCommand).toBe("+minds");
  });

  it("Wave XG: exposes stored core buy-back (500 permille, 3 core codes, 2-leg union) and bay hull scrap ceiling (750/400 permille, 1/5 cap, escrowed board bids) rules", () => {
    // 1. Stored Core Fitting-Shop Buy-Back
    const sal = buildCoreBuybackSaleRulesAdvisor({});
    expect(sal.status).toBe("hardware_stored_core_buyback_rules_ready");
    expect(sal.defaultBuyBackPermille).toBe(500);
    expect(sal.governedCoreCatalogCodesCount).toBe(3);
    expect(sal.coordinatorUnionLegsCount).toBe(2);
    expect(sal.marketSellRefusesManagedCore).toBe(true);
    expect(sal.refusesFittedDestroyedImpoundedOrOffCounter).toBe(true);
    expect(sal.rules).toHaveLength(3);
    expect(sal.checkCoreCommand).toBe("+core");
    expect(sal.checkBayCommand).toBe("+bay ship");
    expect(sal.checkMarketCommand).toBe("+market");

    // 2. Bay Hull Scrap Ceiling & Bale Board Return
    const scp = buildBayScrapCeilingRulesAdvisor({});
    expect(scp.status).toBe("bay_hull_scrap_ceiling_bale_rules_ready");
    expect(scp.usedIntactPermille).toBe(750);
    expect(scp.usedWornPermille).toBe(400);
    expect(scp.structuralCeilingDivisor).toBe(5);
    expect(scp.wholeTonnesMintToUncappedScrapVaultSubTonneToShop).toBe(true);
    expect(scp.paidStrictlyViaEscrowedPrivateDeskBidsOnBoard).toBe(true);
    expect(scp.rules).toHaveLength(3);
    expect(scp.checkBayCommand).toBe("+bay ship");
    expect(scp.checkBayQuoteCommand).toBe("+bay/quote ship");
    expect(scp.checkMarketCommand).toBe("+market");
  });

  it("Wave XH: exposes port facility sale (3 kinds, idle/debt-free, public yard) and customs seized goods re-offer (750 permille, mass transfer, auto-vendor) rules", () => {
    // 1. Port Facility Asset Sale
    const fac = buildPortFacilitySaleRulesAdvisor({});
    expect(fac.status).toBe("port_facility_asset_sale_rules_ready");
    expect(fac.sellableFacilityKindsCount).toBe(3);
    expect(fac.requiresIdleEmptyStoresZeroDebtAndOwnPort).toBe(true);
    expect(fac.soldYardStaysPublicAndRehomesStoresAndPayee).toBe(true);
    expect(fac.stateDigestInvalidatesQuotesOnRetermOrDebt).toBe(true);
    expect(fac.rules).toHaveLength(3);
    expect(fac.checkWorksCommand).toBe("+works");
    expect(fac.checkYardCommand).toBe("+yard");
    expect(fac.checkMarketCommand).toBe("+market");

    // 2. Customs Seized Goods 75% Discount Re-Offer
    const szd = buildPortSeizedGoodsRulesAdvisor({});
    expect(szd.status).toBe("port_seized_goods_reoffer_rules_ready");
    expect(szd.seizedOfferPricePermille).toBe(750);
    expect(szd.seizureIsMassConservingTransferNeverSink).toBe(true);
    expect(szd.followsPolityControlFlipToEnforcingPayee).toBe(true);
    expect(szd.autoRegistersAuthorityVaultAndVendorOnFirstUse).toBe(true);
    expect(szd.rules).toHaveLength(3);
    expect(szd.checkMarketCommand).toBe("+market");
    expect(szd.checkVendorsCommand).toBe("+market/vendors");
    expect(szd.checkChartCommand).toBe("+chart");
  });

  it("Wave XI: exposes physical rig bay boarding (1 helm console, open-flight guard) and venue price history (24 IC weeks, 1,024 series, 500-2,000 permille) rules", () => {
    // 1. Physical Rig Bay Boarding
    const brd = buildRigBayBoardingRulesAdvisor({});
    expect(brd.status).toBe("port_rig_bay_boarding_rules_ready");
    expect(brd.requiredHelmConsolesCount).toBe(1);
    expect(brd.requiresUnitInCarrierVehicleBayUnquarantined).toBe(true);
    expect(brd.blocksLeaveWhileFlightOpenAndRequestsControlRelease).toBe(true);
    expect(brd.sanctionedInteriorPlacementRejectsExitlessMove).toBe(true);
    expect(brd.rules).toHaveLength(3);
    expect(brd.checkShipCommand).toBe("+ship");
    expect(brd.checkTvCommand).toBe("+tv");
    expect(brd.checkPlansCommand).toBe("+sortie/plans");

    // 2. Venue Price History Series
    const hst = buildMarketPriceHistoryRulesAdvisor({});
    expect(hst.status).toBe("market_price_history_series_rules_ready");
    expect(hst.periodIcSeconds).toBe(604800);
    expect(hst.historyPeriodsWindow).toBe(24);
    expect(hst.maxPriceSeries).toBe(1024);
    expect(hst.factorFloorPermille).toBe(500);
    expect(hst.factorCeilingPermille).toBe(2000);
    expect(hst.repostedListingsResumeFromLastFactor).toBe(true);
    expect(hst.rules).toHaveLength(3);
    expect(hst.checkMarketCommand).toBe("+market");
    expect(hst.checkVendorsCommand).toBe("+market/vendors");
    expect(hst.checkChartCommand).toBe("+chart");
  });

  it("Wave XJ: exposes integer facility cost model (3,600 IC s work unit, 24 slot-hr/day, 5x margin cap) and component refit participant (64 roots, 1 out/1 in, opaque patch) rules", () => {
    // 1. Integer Facility Cost Model & Slot-Hour Fee Floor
    const cst = buildIndustryFacilityCostRulesAdvisor({});
    expect(cst.status).toBe("industry_facility_cost_model_rules_ready");
    expect(cst.minorPerCredit).toBe(100);
    expect(cst.secsPerWorkUnit).toBe(3600);
    expect(cst.workUnitsPerDay).toBe(24);
    expect(cst.daysPerYear).toBe(365);
    expect(cst.maxCapitalMajor).toBe(10000000000);
    expect(cst.maxLifetimeYears).toBe(200);
    expect(cst.maxStaff).toBe(10000);
    expect(cst.maxWageMajor).toBe(100000);
    expect(cst.maxMarginPermille).toBe(5000);
    expect(cst.billsByWorkUnitNeverWholeSlotDay).toBe(true);
    expect(cst.millsExcludedFromCostModel).toBe(true);
    expect(cst.rules).toHaveLength(3);
    expect(cst.checkWorksCommand).toBe("+works");
    expect(cst.checkYardCommand).toBe("+yard");
    expect(cst.checkMarketCommand).toBe("+market");

    // 2. Tactics Prepared Component Refit Participant
    const rft = buildTacticsComponentRefitRulesAdvisor({});
    expect(rft.status).toBe("tactics_component_refit_participant_rules_ready");
    expect(rft.maxRefitRoots).toBe(64);
    expect(rft.maxComponentsOutPerRefit).toBe(1);
    expect(rft.maxComponentsInPerRefit).toBe(1);
    expect(rft.maxMountsPerRefit).toBe(1);
    expect(rft.separateParticipantFromCoreReplacement).toBe(true);
    expect(rft.policyCannotSupplyWritableUnitImage).toBe(true);
    expect(rft.rules).toHaveLength(3);
    expect(rft.checkBayCommand).toBe("+bay ship");
    expect(rft.checkQuoteCommand).toBe("+bay/quote ship");
    expect(rft.checkWorksCommand).toBe("+works");
  });

  it("Wave XK: exposes indivisible lot holds (96B holder, 1 holder/lot) and wreck salvage recovery (32 wrecks, 16 endpoints, 64 sites, relocate-only) rules", () => {
    // 1. Indivisible Part Lots & Single-Holder Custody Lot Holds
    const hld = buildInventoryLotHoldRulesAdvisor({});
    expect(hld.status).toBe("inventory_indivisible_lot_hold_rules_ready");
    expect(hld.maxHolderBytes).toBe(96);
    expect(hld.holdFormatVersion).toBe(1);
    expect(hld.maxHoldersPerLot).toBe(1);
    expect(hld.indivisiblePartsRefuseSplitMergeDissolve).toBe(true);
    expect(hld.onlyHolderMayReleaseRelocateOrConsume).toBe(true);
    expect(hld.ordinaryLotVerbsRefuseHeldLots).toBe(true);
    expect(hld.rules).toHaveLength(3);
    expect(hld.checkBayCommand).toBe("+bay ship");
    expect(hld.checkMarketCommand).toBe("+market");
    expect(hld.checkShipCommand).toBe("+ship");

    // 2. Stranded Wreck Lot Salvage Recovery
    const slv = buildInventorySalvageRecoveryRulesAdvisor({});
    expect(slv.status).toBe("inventory_wreck_salvage_recovery_rules_ready");
    expect(slv.maxSalvageWrecks).toBe(32);
    expect(slv.maxSalvageEndpointsPerWreck).toBe(16);
    expect(slv.maxSalvageSitesPerOffer).toBe(64);
    expect(slv.separateFromFiveInventoryVerbs).toBe(true);
    expect(slv.relocatesExistingLotNeverMints).toBe(true);
    expect(slv.movesCustodyOnlyNotTitleAndUniformRefusal).toBe(true);
    expect(slv.rules).toHaveLength(3);
    expect(slv.checkSalvageCommand).toBe("+salvage");
    expect(slv.checkShipCommand).toBe("+ship");
    expect(slv.checkChartCommand).toBe("+chart");
  });

  it("Wave XL: exposes extraction-rights predicate (3 parts, 10 refusals -> 1 public line) and private-contact lifecycle (6 ops, 8 KiB cap, hidden truth subject) rules", () => {
    // 1. Pure Extraction-Rights Predicate
    const lic = buildIndustryExtractionRightsRulesAdvisor({});
    expect(lic.status).toBe("industry_extraction_rights_predicate_rules_ready");
    expect(lic.conjoinedRequirementsCount).toBe(3);
    expect(lic.typedRefusalVariantsCount).toBe(10);
    expect(lic.publicRefusalMessagesCount).toBe(1);
    expect(lic.noStoredExtractionRightRecord).toBe(true);
    expect(lic.licenseCheckedAgainstActingPrincipalAtTxnTime).toBe(true);
    expect(lic.crossGenerationClockTermsFailClosed).toBe(true);
    expect(lic.rules).toHaveLength(3);
    expect(lic.checkSurveyCommand).toBe("+survey");
    expect(lic.checkChartCommand).toBe("+chart/ground");
    expect(lic.checkTvCommand).toBe("+tv");

    // 2. Authoritative 6-Operation Private-Contact Lifecycle
    const cnt = buildTacticsContactLifecycleRulesAdvisor({});
    expect(cnt.status).toBe("tactics_contact_lifecycle_rules_ready");
    expect(cnt.contactOperationsCount).toBe(6);
    expect(cnt.maxContactIdInputBytes).toBe(8192);
    expect(cnt.oneToOneObservationKindCursorMapping).toBe(true);
    expect(cnt.outcomeContainsTruthSubjectFalse).toBe(true);
    expect(cnt.zeroPublicLegalActionsUntilTrustedSensorIngress).toBe(true);
    expect(cnt.rules).toHaveLength(3);
    expect(cnt.checkChartCommand).toBe("+chart/ground");
    expect(cnt.checkTvCommand).toBe("+tv");
    expect(cnt.checkPlansCommand).toBe("+sortie/plans");
  });

  it("Wave XM: exposes exchange fees (10‰ listing, 30‰ cut, 10‰ levy) and work-order cadence (10 inputs, 12 reservations, 16 active, 3,600 IC s, 256 catch-up) rules", () => {
    // 1. Exchange Listing Fees, Sale Cut & Sink Levy
    const fee = buildMarketExchangeFeesRulesAdvisor({});
    expect(fee.status).toBe("market_exchange_fees_rules_ready");
    expect(fee.listingFeePermille).toBe(10);
    expect(fee.saleCutPermille).toBe(30);
    expect(fee.levyPermille).toBe(10);
    expect(fee.totalSaleDeductionPermille).toBe(40);
    expect(fee.chargedOncePerListingWithIdempotencyKey).toBe(true);
    expect(fee.lotHoldRenewalNotANewListing).toBe(true);
    expect(fee.houseAndVendorListingsExempt).toBe(true);
    expect(fee.rules).toHaveLength(3);
    expect(fee.checkMarketCommand).toBe("+market");
    expect(fee.checkVendorsCommand).toBe("+market/vendors");
    expect(fee.checkChartCommand).toBe("+chart");

    // 2. Work-Order Caps & Production Cadence
    const wko = buildIndustryWorkOrderCadenceRulesAdvisor({});
    expect(wko.status).toBe("industry_work_order_cadence_rules_ready");
    expect(wko.maxWorkOrderInputs).toBe(10);
    expect(wko.maxWorkOrderOutputs).toBe(16);
    expect(wko.maxReservationsPerOrder).toBe(12);
    expect(wko.maxWorkOrderRequires).toBe(16);
    expect(wko.maxActiveWorkOrdersPerRequester).toBe(16);
    expect(wko.maxWorkOrderQuantity).toBe(1000000);
    expect(wko.maxRecipeWorkUnits).toBe(1000000000);
    expect(wko.productionCadenceSecs).toBe(3600);
    expect(wko.productionUnitsPerOccurrence).toBe(1);
    expect(wko.productionMaxCatchUp).toBe(256);
    expect(wko.causalOrderIdAndDeterministicHolderKey).toBe(true);
    expect(wko.rules).toHaveLength(3);
    expect(wko.checkWorksCommand).toBe("+works");
    expect(wko.checkYardCommand).toBe("+yard");
    expect(wko.checkBayCommand).toBe("+bay ship");
  });

  it("Wave XN: exposes personal seller escrow (32/seller, 14 real-day TTL, standing acceptance) and ore deposit custody (1 vault/deposit, quantity-only) rules", () => {
    // 1. Personal Seller Listings, Bid Escrow & Standing Acceptance
    const slr = buildMarketPersonalSellerRulesAdvisor({});
    expect(slr.status).toBe("market_personal_seller_escrow_rules_ready");
    expect(slr.maxListingsPerSeller).toBe(32);
    expect(slr.maxStoreListings).toBe(1024);
    expect(slr.maxListingQuantity).toBe(100000);
    expect(slr.defaultListingTtlRealSecs).toBe(1209600);
    expect(slr.defaultListingTtlIcDays).toBe(336);
    expect(slr.bidEscrowsFullTotalAtPostingAndReceivesIntoVaultOnly).toBe(true);
    expect(slr.standingAcceptanceTradesWhileAbsentAndRevokesOnWithdraw).toBe(true);
    expect(slr.rules).toHaveLength(3);
    expect(slr.checkMarketCommand).toBe("+market");
    expect(slr.checkVendorsCommand).toBe("+market/vendors");
    expect(slr.checkShipCommand).toBe("+ship");

    // 2. Ore Deposit Registered Custody
    const cus = buildIndustryDepositCustodyRulesAdvisor({});
    expect(cus.status).toBe("industry_ore_deposit_custody_rules_ready");
    expect(cus.vaultsPerOreDeposit).toBe(1);
    expect(cus.claimsAnyWorldObject).toBe(false);
    expect(cus.refusesPhysicalObjectMovesIntoAndOutOfSeam).toBe(true);
    expect(cus.statelessBackingValidPreventsBootOrderDrift).toBe(true);
    expect(cus.contentsAlwaysEmptySomeNeverNone).toBe(true);
    expect(cus.rules).toHaveLength(3);
    expect(cus.checkSurveyCommand).toBe("+survey");
    expect(cus.checkChartCommand).toBe("+chart/ground");
    expect(cus.checkWorksCommand).toBe("+works");
  });

  it("Wave XO: exposes one-step market buy (4 pages, 12 refusal names, max cap) and core-exchange component replacement (24 roots, ObjectFence) rules", () => {
    // 1. One-Step Market Purchase & Cheapest-Ask Routing
    const buy = buildMarketOneStepBuyRulesAdvisor({});
    expect(buy.status).toBe("market_one_step_buy_routing_rules_ready");
    expect(buy.maxBoardPagesScanned).toBe(4);
    expect(buy.maxGoodNamesInRefusal).toBe(12);
    expect(buy.nameMatchRankExact).toBe(2);
    expect(buy.nameMatchRankWordOrTag).toBe(1);
    expect(buy.reusesAuthoritativeQuoteAndAcceptPath).toBe(true);
    expect(buy.excludesSelfListingsAndForeignPrivateOffers).toBe(true);
    expect(buy.supportsAtomicListingIdPurchaseWithMaxPriceCap).toBe(true);
    expect(buy.rules).toHaveLength(3);
    expect(buy.checkMarketCommand).toBe("+market");
    expect(buy.checkVendorsCommand).toBe("+market/vendors");
    expect(buy.checkShipCommand).toBe("+ship");

    // 2. Tactics Core-Exchange Component Replacement Participant
    const rep = buildTacticsComponentReplacementRulesAdvisor({});
    expect(rep.status).toBe("tactics_component_replacement_participant_rules_ready");
    expect(rep.maxReplacementRoots).toBe(24);
    expect(rep.componentsReplacedPerOperation).toBe(1);
    expect(rep.requiresThingKindNotGoingAndMatchingBindingVersion).toBe(true);
    expect(rep.policyAuthorizesTargetAndIncomingOnly).toBe(true);
    expect(rep.requiresTrustedCompositionForCustodyFeeTitleAndOrder).toBe(true);
    expect(rep.rules).toHaveLength(3);
    expect(rep.checkCoreCommand).toBe("+core");
    expect(rep.checkBayCommand).toBe("+bay ship");
    expect(rep.checkWorksCommand).toBe("+works");
  });

  it("Wave XP: exposes bay part custody (3 bound actions, 8,192 ops, displaced return) and haul carriage legs (1 write/pool, deadline return, replay guard) rules", () => {
    // 1. Bay Refit Part Custody Lifecycle
    const bay = buildInventoryBayPartCustodyRulesAdvisor({});
    expect(bay.status).toBe("inventory_bay_part_custody_rules_ready");
    expect(bay.boundIndustryActionsCount).toBe(3);
    expect(bay.maxBayPartOperations).toBe(8192);
    expect(bay.custodyStatesCount).toBe(3);
    expect(bay.custodyFormatVersion).toBe(1);
    expect(bay.installReturnsRemovedPartToSameStoresAsNewLot).toBe(true);
    expect(bay.heldPartCannotBeMovedSplitOrSoldByOrdinaryVerbs).toBe(true);
    expect(bay.rules).toHaveLength(3);
    expect(bay.checkBayCommand).toBe("+bay ship");
    expect(bay.checkQuoteCommand).toBe("+bay/quote ship");
    expect(bay.checkWorksCommand).toBe("+works");

    // 2. Haul Carriage Leg Transfer Under Job Holds
    const car = buildInventoryHaulCarriageRulesAdvisor({});
    expect(car.status).toBe("inventory_haul_carriage_leg_rules_ready");
    expect(car.writesPerPoolPerLeg).toBe(1);
    expect(car.rejectsSameSourceAndDestinationEndpoint).toBe(true);
    expect(car.lapsedHoldExpiresAndDebitsInSingleWrite).toBe(true);
    expect(car.destinationHoldOutlivesJobWorkPlusTtl).toBe(true);
    expect(car.callerDerivedTransferMarkerPreventsReplay).toBe(true);
    expect(car.mintsNothingAndCarriesLineageIntact).toBe(true);
    expect(car.rules).toHaveLength(3);
    expect(car.checkShipCommand).toBe("+ship");
    expect(car.checkMarketCommand).toBe("+market");
    expect(car.checkChartCommand).toBe("+chart");
  });

  it("Wave XQ: exposes field engineering tenders (10 m reach, 10 kg unjam, 25 kg/pt patch, 256 tenders) and universal tow recovery (2.0x mass ratio, 10 m attach, 1,024 ops) rules", () => {
    // 1. Field Engineering Tenders & Workshop Boundary
    const eng = buildTacticsFieldEngineeringRulesAdvisor({});
    expect(eng.status).toBe("tactics_field_engineering_tender_rules_ready");
    expect(eng.defaultMaxTenderServiceDistanceCm).toBe(1000);
    expect(eng.defaultSparePartsKgPerStructuralPoint).toBe(25);
    expect(eng.defaultUnjamSparePartsKg).toBe(10);
    expect(eng.maxFieldTenders).toBe(256);
    expect(eng.maxFieldEngineeringLogs).toBe(2048);
    expect(eng.refusesDestroyedSectionsDestroyedComponentsAndIrrecoverableWrecks).toBe(true);
    expect(eng.tenderMustBeOperationalOrUnarmedOutsideCombat).toBe(true);
    expect(eng.rules).toHaveLength(3);
    expect(eng.checkTvCommand).toBe("+tv");
    expect(eng.checkBayCommand).toBe("+bay ship");
    expect(eng.checkWorksCommand).toBe("+works");

    // 2. Universal Tow Coupling & Carrier Bay Recovery
    const tow = buildTacticsTowRecoveryRulesAdvisor({});
    expect(tow.status).toBe("tactics_tow_recovery_coupling_rules_ready");
    expect(tow.maxTowMassRatioPermille).toBe(2000);
    expect(tow.defaultMaxAttachDistanceCm).toBe(1000);
    expect(tow.maxRecoveryOperations).toBe(1024);
    expect(tow.requiresNonZeroDryMassAndPositiveDimensions).toBe(true);
    expect(tow.totalLadenMassIncludesDryPlusRetainedCargo).toBe(true);
    expect(tow.rules).toHaveLength(3);
    expect(tow.checkSalvageCommand).toBe("+salvage");
    expect(tow.checkTvCommand).toBe("+tv");
    expect(tow.checkShipCommand).toBe("+ship");
  });

  it("Wave XR: exposes salvage title contests (48 real hr, 64 entries, 256 black-box) and pool seizure (ordered hold release, 1 write/pool, lineage transfer) rules", () => {
    // 1. Salvage Title Contests & Black-Box Forensics
    const slv = buildTacticsSalvageTitleRulesAdvisor({});
    expect(slv.status).toBe("tactics_salvage_title_contest_rules_ready");
    expect(slv.contestWindowAvailableRealSecs).toBe(172800);
    expect(slv.maxAuthoritativeRecoveryRecords).toBe(1024);
    expect(slv.maxSalvageClaims).toBe(1024);
    expect(slv.maxClaimEntriesPerClaim).toBe(64);
    expect(slv.maxNonVacatingContestsPerClaim).toBe(32);
    expect(slv.maxBlackBoxEntriesPerHull).toBe(256);
    expect(slv.maxSettledBlackBoxHullsSoftCap).toBe(64);
    expect(slv.groundTenureLockedAtPhysicalAttachStart).toBe(true);
    expect(slv.rules).toHaveLength(3);
    expect(slv.checkSalvageCommand).toBe("+salvage");
    expect(slv.checkChartCommand).toBe("+chart/ground");
    expect(slv.checkShipCommand).toBe("+ship");

    // 2. Pool Seizure & Ordered Hold Release
    const szr = buildInventoryPoolSeizureRulesAdvisor({});
    expect(szr.status).toBe("inventory_pool_seizure_hold_release_rules_ready");
    expect(szr.writesPerEndpointPoolPair).toBe(1);
    expect(szr.releasesNamedHoldsOnlyUntilDrawCovered).toBe(true);
    expect(szr.returnsTakenCountAndOrderedReleasedHoldIds).toBe(true);
    expect(szr.transferModeCarriesLineageWithoutMintOrDestroy).toBe(true);
    expect(szr.rejectsSameSourceAndDestinationEndpoint).toBe(true);
    expect(szr.rules).toHaveLength(3);
    expect(szr.checkMarketCommand).toBe("+market");
    expect(szr.checkShipCommand).toBe("+ship");
    expect(szr.checkChartCommand).toBe("+chart");
  });

  it("Wave XS: exposes field-unit condition (6 states, 1,024 units, open epochs) and workshop contraband hot parts (2,048 caps, pending-title bay block) rules", () => {
    // 1. Field-Unit Condition & Hull Epoch Ledger
    const cnd = buildTacticsFieldConditionRulesAdvisor({});
    expect(cnd.status).toBe("tactics_field_unit_condition_rules_ready");
    expect(cnd.maxFieldCustodyUnits).toBe(1024);
    expect(cnd.componentConditionsCount).toBe(5);
    expect(cnd.sectionConditionsCount).toBe(5);
    expect(cnd.operationalStatesCount).toBe(6);
    expect(cnd.survivingSectionsKeepComponentsAcrossMissionKill).toBe(true);
    expect(cnd.recoverableDefeatsKeepHullEpochOpenUntilBaseRecovery).toBe(true);
    expect(cnd.refusesOocRollbackAndRevisionRegressionOnIcUnits).toBe(true);
    expect(cnd.rules).toHaveLength(3);
    expect(cnd.checkTvCommand).toBe("+tv");
    expect(cnd.checkSalvageCommand).toBe("+salvage");
    expect(cnd.checkBayCommand).toBe("+bay ship");

    // 2. Workshop Stripping & Contraband Hot-Part Rules
    const wks = buildTacticsWorkshopContrabandRulesAdvisor({});
    expect(wks.status).toBe("tactics_workshop_strip_contraband_rules_ready");
    expect(wks.maxStrippedComponents).toBe(2048);
    expect(wks.maxWorkshopOrders).toBe(2048);
    expect(wks.contrabandReasonsCount).toBe(2);
    expect(wks.stripAuthorizationModesCount).toBe(3);
    expect(wks.bayStripRefusedWhileSalvageTitlePending).toBe(true);
    expect(wks.contrabandHotPartsRefusedByLawfulWorkshopsUntilCleared).toBe(true);
    expect(wks.unlawfulFieldHotStripLogsBlackBoxSilently).toBe(true);
    expect(wks.rules).toHaveLength(3);
    expect(wks.checkBayCommand).toBe("+bay ship");
    expect(wks.checkWorksCommand).toBe("+works");
    expect(wks.checkSalvageCommand).toBe("+salvage");
  });

  it("Wave XT: exposes multimodal mobility profile (64B IDs, 4 media, clock-resolved switch) and trusted sensor ingress (16 intents/arm, 256/pass, 8 KiB job) rules", () => {
    // 1. Multimodal MobilityProfile
    const mob = buildTacticsMobilityProfileRulesAdvisor({});
    expect(mob.status).toBe("tactics_mobility_profile_rules_ready");
    expect(mob.mobilityIdMaxBytes).toBe(64);
    expect(mob.physicalMediaCount).toBe(4);
    expect(mob.modeStatesCount).toBe(2);
    expect(mob.nominalSpeedUsesIntegerCmPerSec).toBe(true);
    expect(mob.effectiveModeIsNoneMidSwitchUntilReadyAt).toBe(true);
    expect(mob.wireInputMustAlreadyBeCanonicalAsciiLowercase).toBe(true);
    expect(mob.rules).toHaveLength(3);
    expect(mob.checkTvCommand).toBe("+tv");
    expect(mob.checkChartCommand).toBe("+chart/ground");
    expect(mob.checkPlansCommand).toBe("+sortie/plans");

    // 2. Trusted Sensor-Policy Ingress
    const sns = buildTacticsSensorIngressRulesAdvisor({});
    expect(sns.status).toBe("tactics_sensor_policy_ingress_rules_ready");
    expect(sns.maxIntentsPerArm).toBe(16);
    expect(sns.maxObservationsPerPass).toBe(256);
    expect(sns.maxSensorJobBytes).toBe(8192);
    expect(sns.disjointScheduleSourcesCount).toBe(6);
    expect(sns.armActionHoldsNoContactStateHandle).toBe(true);
    expect(sns.refusesPastCapNeverSilentlyTruncates).toBe(true);
    expect(sns.rules).toHaveLength(3);
    expect(sns.checkChartCommand).toBe("+chart/ground");
    expect(sns.checkTvCommand).toBe("+tv");
    expect(sns.checkPlansCommand).toBe("+sortie/plans");
  });

  it("Wave XU: exposes read-time UnitStatus projection (4 sources, non-serializable, deployed exclusion) and detachment planning book (8 presets/drafts, 6 slots, 512 cells) rules", () => {
    // 1. Read-Time UnitStatus Projection
    const sts = buildTacticsUnitStatusRulesAdvisor({});
    expect(sts.status).toBe("tactics_unit_status_projection_rules_ready");
    expect(sts.composedSourceDomainsCount).toBe(4);
    expect(sts.neverSerializedOrPersisted).toBe(true);
    expect(sts.byteIdenticalUnknownForUnstationedAndMissingUnit).toBe(true);
    expect(sts.deployedZerosWorldFieldsAndPointsToCockpitOnly).toBe(true);
    expect(sts.contactCountReadsViewerOwnLedgerOnly).toBe(true);
    expect(sts.rules).toHaveLength(3);
    expect(sts.checkTvCommand).toBe("+tv");
    expect(sts.checkShipCommand).toBe("+ship");
    expect(sts.checkChartCommand).toBe("+chart/ground");

    // 2. Private Detachment Planning Book
    const pln = buildTacticsDetachmentPlanningRulesAdvisor({});
    expect(pln.status).toBe("tactics_detachment_planning_book_rules_ready");
    expect(pln.planningSchemaVersion).toBe(1);
    expect(pln.maxPresetsPerBook).toBe(8);
    expect(pln.maxDraftsPerBook).toBe(8);
    expect(pln.maxPlanSlots).toBe(6);
    expect(pln.maxMindProfilesPerChoice).toBe(8);
    expect(pln.maxPlanBytes).toBe(16384);
    expect(pln.maxPlanningBookBytes).toBe(131072);
    expect(pln.maxWorkPointCells).toBe(512);
    expect(pln.plansNeverReserveUnitsGrantPermissionOrAcquireStations).toBe(true);
    expect(pln.rules).toHaveLength(3);
    expect(pln.checkPlansCommand).toBe("+sortie/plans");
    expect(pln.checkCrewCommand).toBe("+sortie/crew");
    expect(pln.checkTvCommand).toBe("+tv");
  });

  it("Wave XV: exposes carrier journeys (512 world, 256 subtree, 1s tick 64/16, Promoted pause) and relay topology (32 nodes, 64 pairs, permanent NodeLoss) rules", () => {
    // 1. Carrier Journeys & Coarse Tick Budgets
    const jrn = buildSimCarrierJourneyRulesAdvisor({});
    expect(jrn.status).toBe("sim_carrier_journey_tick_rules_ready");
    expect(jrn.tickCadenceSecs).toBe(1);
    expect(jrn.maxCarrierSubtreeRecords).toBe(256);
    expect(jrn.maxJourneysVisitedPerFire).toBe(64);
    expect(jrn.maxJourneysWorkedPerFire).toBe(16);
    expect(jrn.maxJourneyAnomalyBytes).toBe(240);
    expect(jrn.maxCarrierJourneysPerWorld).toBe(512);
    expect(jrn.journeyStatesCount).toBe(6);
    expect(jrn.promotedPausesLegTimerAndShiftsScheduleOnResume).toBe(true);
    expect(jrn.legCursorIsIdempotencyKeyForCrashHealing).toBe(true);
    expect(jrn.rules).toHaveLength(3);
    expect(jrn.checkShipCommand).toBe("+ship");
    expect(jrn.checkChartCommand).toBe("+chart");
    expect(jrn.checkPassageCommand).toBe("+passage");

    // 2. Relay Registry Topology & Permanent NodeLoss
    const rly = buildSimRelayTopologyRulesAdvisor({});
    expect(rly.status).toBe("sim_relay_topology_loss_rules_ready");
    expect(rly.maxRelayNodes).toBe(32);
    expect(rly.maxRelayPairs).toBe(64);
    expect(rly.maxRelayCoverage).toBe(64);
    expect(rly.maxRelayRegistryBytes).toBe(131072);
    expect(rly.halvesPerRelayPair).toBe(2);
    expect(rly.linkStatesCount).toBe(3);
    expect(rly.nodeLossPermanentNeverRemovedByRepair).toBe(true);
    expect(rly.responsibleNodeLossIrrevocablyVoidsCover).toBe(true);
    expect(rly.rules).toHaveLength(3);
    expect(rly.checkPairCommand).toBe("+relaypair");
    expect(rly.checkStockCommand).toBe("+relaypair");
    expect(rly.checkFleetCommand).toBe("+relayfleet");
  });

  it("Wave XW: exposes seat activation K6 gate (1,024 mirror, no human eviction) and control handoff leases (4 actions, 4 KiB job, physical NPC console) rules", () => {
    // 1. Seat Activation K6 Gate
    const sat = buildSimSeatActivationGateRulesAdvisor({});
    expect(sat.status).toBe("sim_seat_activation_k6_gate_rules_ready");
    expect(sat.maxLeaseViewRecordsPerRefresh).toBe(1024);
    expect(sat.seatRequestTransitionsCount).toBe(3);
    expect(sat.k6GateLegsCount).toBe(3);
    expect(sat.liveHumanOperatorNeverEvictedByFallback).toBe(true);
    expect(sat.mirrorIsReadOnlyNeverAuthorityWithResumableCursor).toBe(true);
    expect(sat.rules).toHaveLength(3);
    expect(sat.checkCrewCommand).toBe("+sortie/crew");
    expect(sat.checkShipCommand).toBe("+ship");
    expect(sat.checkTvCommand).toBe("+tv");

    // 2. Control Handoff Leases & Physical NPC Presence
    const hnd = buildSimControlHandoffRulesAdvisor({});
    expect(hnd.status).toBe("sim_control_handoff_lease_rules_ready");
    expect(hnd.handoffLifecycleActionsCount).toBe(4);
    expect(hnd.maxHandoffJobBytes).toBe(4096);
    expect(hnd.reusableSchedulesPerSubjectChannel).toBe(1);
    expect(hnd.npcRequiresPhysicalPresenceAtDeclaredConsoleNoProxy).toBe(true);
    expect(hnd.multiChannelConsoleLeasesEachBilletChannel).toBe(true);
    expect(hnd.rules).toHaveLength(3);
    expect(hnd.checkShipCommand).toBe("+ship");
    expect(hnd.checkCrewCommand).toBe("+sortie/crew");
    expect(hnd.checkPlansCommand).toBe("+sortie/plans");
  });

  it("Wave XX: exposes route leg hazards (32 legs, 0..5 bands, zero-leg ban) and personnel capture facts (256 actors/crossings, 512 deps, 128 KiB) rules", () => {
    // 1. Route Definitions & Leg Hazard Bands
    const rte = buildSimRouteLegHazardsRulesAdvisor({});
    expect(rte.status).toBe("sim_route_leg_hazards_rules_ready");
    expect(rte.maxLegsPerRoute).toBe(32);
    expect(rte.defaultTravelSecsPerLeg).toBe(30);
    expect(rte.maxHazardBand).toBe(5);
    expect(rte.nominalThrustPermille).toBe(1000);
    expect(rte.zeroSecondLegRefusedNoInstantRelocation).toBe(true);
    expect(rte.overCapLegsAndHazardBandsRefusedNeverClamped).toBe(true);
    expect(rte.unbandedZeroOmitsWireFieldsForRollbackSafety).toBe(true);
    expect(rte.rules).toHaveLength(3);
    expect(rte.checkChartCommand).toBe("+chart");
    expect(rte.checkShipCommand).toBe("+ship");
    expect(rte.checkPassageCommand).toBe("+passage");

    // 2. Bounded Personnel Transition Capture Facts
    const cap = buildSimPersonnelCaptureRulesAdvisor({});
    expect(cap.status).toBe("sim_personnel_capture_facts_rules_ready");
    expect(cap.maxCaptureActors).toBe(256);
    expect(cap.maxCaptureCrossings).toBe(256);
    expect(cap.maxReadDependencies).toBe(512);
    expect(cap.maxTraversalSteps).toBe(8192);
    expect(cap.maxCaptureFactBytes).toBe(131072);
    expect(cap.verifiesLocationAndInverseContentsAgreement).toBe(true);
    expect(cap.rejectsGoingDependenciesDuplicatePlacementsAndRetire).toBe(true);
    expect(cap.rules).toHaveLength(3);
    expect(cap.checkShipCommand).toBe("+ship");
    expect(cap.checkCrewCommand).toBe("+sortie/crew");
    expect(cap.checkPassageCommand).toBe("+passage");
  });

  it("Wave XY: exposes zero-sum money census (168 IC days, 4 currencies, 262,144 scan, 5 classes) and 4-level escalation ladder (9 kinds, 16 boot cap, 7d GC) rules", () => {
    // 1. Zero-Sum Money Census
    const cns = buildEconomyMoneyCensusRulesAdvisor({});
    expect(cns.status).toBe("economy_money_census_rules_ready");
    expect(cns.censusSchemaVersion).toBe(1);
    expect(cns.icDaySecs).toBe(86400);
    expect(cns.maxRowsPerInstrument).toBe(168);
    expect(cns.maxTrackedInstruments).toBe(4);
    expect(cns.maxAccountsScannedPerReading).toBe(262144);
    expect(cns.maxSystemAccountsNamed).toBe(256);
    expect(cns.holdingClassesCount).toBe(5);
    expect(cns.defaultShownRows).toBe(7);
    expect(cns.maxShownRows).toBe(28);
    expect(cns.zeroSumHoldingsPlusSystemBalancesIdentity).toBe(true);
    expect(cns.rules).toHaveLength(3);
    expect(cns.checkMarketCommand).toBe("+market");
    expect(cns.checkCreditCommand).toBe("+credit");
    expect(cns.checkCoopCommand).toBe("+coop");

    // 2. Graded 4-Level Economy Escalation Ladder
    const esc = buildEconomyEscalationLadderRulesAdvisor({});
    expect(esc.status).toBe("economy_escalation_ladder_rules_ready");
    expect(esc.ladderLevelsCount).toBe(4);
    expect(esc.escalationKindsCount).toBe(9);
    expect(esc.maxEscalationContextBytes).toBe(1024);
    expect(esc.maxRecommendedCommands).toBe(4);
    expect(esc.escalationGcAfterRealSecs).toBe(604800);
    expect(esc.maxBootEscalations).toBe(16);
    expect(esc.level2SuspendsOnlyAffectedSubjectNeverWholeWorld).toBe(true);
    expect(esc.unreadableLeafEscalationSkippedLoudlyAtBoot).toBe(true);
    expect(esc.rules).toHaveLength(3);
    expect(esc.checkCreditCommand).toBe("+credit");
    expect(esc.checkMarketCommand).toBe("+market");
    expect(esc.checkCoopCommand).toBe("+coop");
  });

  it("Wave XZ: exposes recurring obligations (grace 1..254, 28-day player floor, 32 history, 64B suspension) and 30s coarse sweep tick (64 cadence/GC, 32 renotify, 3 refusal, 16 defer) rules", () => {
    // 1. Recurring Obligations, Grace Caps & Player-Owed Arrears
    const obl = buildEconomyRecurringObligationsRulesAdvisor({});
    expect(obl.status).toBe("economy_recurring_obligations_rules_ready");
    expect(obl.maxObligationHistory).toBe(32);
    expect(obl.defaultGracePeriods).toBe(1);
    expect(obl.maxGracePeriods).toBe(254);
    expect(obl.playerOwedMinGrace).toBe(28);
    expect(obl.maxSuspensionKeyBytes).toBe(64);
    expect(obl.backlogsBeyondCatchUpForgivenNeverCharged).toBe(true);
    expect(obl.playerOwedUnpaidAccruesOneTermArrears).toBe(true);
    expect(obl.deterministicPeriodKeyPreventsRestartDoubleCharge).toBe(true);
    expect(obl.rules).toHaveLength(3);
    expect(obl.checkCreditCommand).toBe("+credit");
    expect(obl.checkMarketCommand).toBe("+market");
    expect(obl.checkCoopCommand).toBe("+coop");

    // 2. Single 30s Coarse Economy Sweep Tick & Infallible Budgets
    const swp = buildEconomySweepTickRulesAdvisor({});
    expect(swp.status).toBe("economy_sweep_tick_budgets_rules_ready");
    expect(swp.sweepPeriodSecs).toBe(30);
    expect(swp.maxCadencesPerSweep).toBe(64);
    expect(swp.maxGcPerSweep).toBe(64);
    expect(swp.maxRenotifyPerSweep).toBe(32);
    expect(swp.maxHoldExpiryRefusals).toBe(3);
    expect(swp.maxConsecutiveDefers).toBe(16);
    expect(swp.level3FreezeTurnsSweepIntoNoOpWithoutAdvancingStamps).toBe(true);
    expect(swp.singleCoarseTickReplacesPerRecordTimersWithInfallibleMatch).toBe(true);
    expect(swp.rules).toHaveLength(3);
    expect(swp.checkCreditCommand).toBe("+credit");
    expect(swp.checkMarketCommand).toBe("+market");
    expect(swp.checkCoopCommand).toBe("+coop");
  });

  it("Wave YA: exposes named economic clocks (4 clocks, catch-up 1..8, 60s downtime gap) and hashed-consent contracts (16 parties, 100 live, 32 amendments, 7d/3d windows) rules", () => {
    // 1. Named Economic Clocks, Deadlines & Bounded Catch-Up
    const clk = buildEconomyClockDeadlinesRulesAdvisor({});
    expect(clk.status).toBe("economy_clock_deadlines_rules_ready");
    expect(clk.economicClockKindsCount).toBe(4);
    expect(clk.defaultCatchUp).toBe(3);
    expect(clk.maxCatchUpCap).toBe(8);
    expect(clk.sweepPeriodSecs).toBe(30);
    expect(clk.sweepGapDowntimeSecs).toBe(60);
    expect(clk.deadlinesCarryExplicitNamedClockNeverBareInt).toBe(true);
    expect(clk.backwardClockYieldsZeroDuePeriodsNeverCharges).toBe(true);
    expect(clk.rules).toHaveLength(3);
    expect(clk.checkCreditCommand).toBe("+credit");
    expect(clk.checkMarketCommand).toBe("+market");
    expect(clk.checkChartCommand).toBe("+chart");

    // 2. Hashed-Consent Economic Contracts & Party/Amendment Caps
    const cnt = buildEconomyConsentContractsRulesAdvisor({});
    expect(cnt.status).toBe("economy_consent_contracts_rules_ready");
    expect(cnt.maxParties).toBe(16);
    expect(cnt.maxOrgPartiesPerContract).toBe(2);
    expect(cnt.maxUnconsentedOrgParties).toBe(1);
    expect(cnt.maxUnacceptedContractsPerExternalOrg).toBe(2);
    expect(cnt.maxConditions).toBe(16);
    expect(cnt.maxDeliverables).toBe(16);
    expect(cnt.maxShares).toBe(32);
    expect(cnt.maxOutcomes).toBe(8);
    expect(cnt.maxAmendments).toBe(32);
    expect(cnt.maxDeposits).toBe(1);
    expect(cnt.maxOpenContractsPerIssuer).toBe(16);
    expect(cnt.maxLiveContractsPerParty).toBe(100);
    expect(cnt.maxSettleAttempts).toBe(8);
    expect(cnt.draftTtlSecs).toBe(604800);
    expect(cnt.disputeTtlSecs).toBe(259200);
    expect(cnt.staleContractAgeSecs).toBe(604800);
    expect(cnt.frozenConsentHashInvalidatesAcceptancesOnEdit).toBe(true);
    expect(cnt.conditionsReverifiedLiveAtSettlementWithoutStoredCredentials).toBe(true);
    expect(cnt.rules).toHaveLength(3);
    expect(cnt.checkMarketCommand).toBe("+market");
    expect(cnt.checkCreditCommand).toBe("+credit");
    expect(cnt.checkCoopCommand).toBe("+coop");
  });

  it("Wave YB: exposes bounded offline economy notices (32 pending, 240B, org standing re-check) and IC custody exclusion (1,024 active, 8,192 history, 32 bases, 3 anchors) rules", () => {
    // 1. Bounded Offline Economy Notices & Org Standing Re-Check
    const ntc = buildEconomyOfflineNoticesRulesAdvisor({});
    expect(ntc.status).toBe("economy_offline_notices_rules_ready");
    expect(ntc.maxPendingNotices).toBe(32);
    expect(ntc.maxNoticeBytes).toBe(240);
    expect(ntc.maxNoticeHolders).toBe(32);
    expect(ntc.maxNoticeDeliveriesPerSweep).toBe(32);
    expect(ntc.offlineRecipientsQueueDurablyWithDedupeAndOldestDrop).toBe(true);
    expect(ntc.aboutPrincipalRechecksOrgStandingAtDelivery).toBe(true);
    expect(ntc.systemPrincipalsReceiveNoPlayerNotices).toBe(true);
    expect(ntc.rules).toHaveLength(3);
    expect(ntc.checkCreditCommand).toBe("+credit");
    expect(ntc.checkCoopCommand).toBe("+coop");
    expect(ntc.checkMarketCommand).toBe("+market");

    // 2. Sim IC Mind Custody Exclusion & Admission Anchor Union
    const icx = buildSimIcExclusionRulesAdvisor({});
    expect(icx.status).toBe("sim_ic_exclusion_anchor_rules_ready");
    expect(icx.maxIcExclusions).toBe(1024);
    expect(icx.maxIcExclusionHistory).toBe(8192);
    expect(icx.maxIcExclusionBytes).toBe(8192);
    expect(icx.maxIcBases).toBe(32);
    expect(icx.maxBaseBytes).toBe(4096);
    expect(icx.admissionAnchorKindsCount).toBe(3);
    expect(icx.exactlyOneAdmissionAnchorPresentOmittingAbsentWireFields).toBe(true);
    expect(icx.publicIdentityOrCloseRefNeverGrantsCloseAuthority).toBe(true);
    expect(icx.rules).toHaveLength(3);
    expect(icx.checkTvCommand).toBe("+tv");
    expect(icx.checkShipCommand).toBe("+ship");
    expect(icx.checkPlansCommand).toBe("+sortie/plans");
  });

  it("Wave YC: exposes tactical domain promotion cadence (max 8 active, 4 triggers, 10s quiet) and closed structural physical transition bounds (64 pending, 16 KiB, 4,096 records / 4 MiB) rules", () => {
    // 1. Tactical Domain Promotion & Demotion Cadence
    const dom = buildSimDomainPromotionRulesAdvisor({});
    expect(dom.status).toBe("sim_domain_promotion_cadence_rules_ready");
    expect(dom.maxActiveDomains).toBe(8);
    expect(dom.quietBoundaryIcSecs).toBe(10);
    expect(dom.promotionTriggersCount).toBe(4);
    expect(dom.summaryWrittenBeforeDemotionClearsActivation).toBe(true);
    expect(dom.demotionChangesCadenceNeverStateByteIdentical).toBe(true);
    expect(dom.workflowRecordsStampedStrictlyOnWorldIcClock).toBe(true);
    expect(dom.rules).toHaveLength(3);
    expect(dom.checkTvCommand).toBe("+tv");
    expect(dom.checkShipCommand).toBe("+ship");
    expect(dom.checkChartCommand).toBe("+chart");

    // 2. Closed Structural Physical Transitions & Resident Bounds
    const phy = buildSimPhysicalTransitionsRulesAdvisor({});
    expect(phy.status).toBe("sim_physical_transition_bounds_rules_ready");
    expect(phy.maxPendingIntents).toBe(64);
    expect(phy.pendingWindowSecs).toBe(60);
    expect(phy.maxRequestBytes).toBe(16384);
    expect(phy.maxReadDependencies).toBe(512);
    expect(phy.maxRoomContents).toBe(512);
    expect(phy.maxFactBytes).toBe(2097152);
    expect(phy.maxResidentRecords).toBe(4096);
    expect(phy.maxResidentBytes).toBe(4194304);
    expect(phy.refusesOversizedWorldsWithoutTruncatingTopology).toBe(true);
    expect(phy.acceptsTransitionRequestsNeverCallerBuiltPlans).toBe(true);
    expect(phy.rules).toHaveLength(3);
    expect(phy.checkShipCommand).toBe("+ship");
    expect(phy.checkTvCommand).toBe("+tv");
    expect(phy.checkCrewCommand).toBe("+sortie/crew");
  });

  it("Wave YD: exposes station control-lease topology & fallback (64 seats, 1..32 channels, byte-identical refusal) and deployed custody exclusion (2 owners, silent listings) rules", () => {
    // 1. Station Control-Lease Topology & Immediate Fallback
    const stn = buildSimStationTopologyRulesAdvisor({});
    expect(stn.status).toBe("sim_station_topology_fallback_rules_ready");
    expect(stn.maxSeatsPerUnit).toBe(64);
    expect(stn.maxGrantedChannels).toBe(32);
    expect(stn.minGrantedChannels).toBe(1);
    expect(stn.declareStationIdempotentNoEpochBumpWhenUnchanged).toBe(true);
    expect(stn.cleanFocusSwitchFiresImmediateDeterministicFallback).toBe(true);
    expect(stn.unknownUnitAndUnheldStationRefusalByteIdentical).toBe(true);
    expect(stn.rules).toHaveLength(3);
    expect(stn.checkShipCommand).toBe("+ship");
    expect(stn.checkCrewCommand).toBe("+sortie/crew");
    expect(stn.checkTvCommand).toBe("+tv");

    // 2. Simulation Custody Index & World-Side Exclusion
    const dep = buildSimDeployedCustodyRulesAdvisor({});
    expect(dep.status).toBe("sim_deployed_custody_exclusion_rules_ready");
    expect(dep.custodyOwnersCount).toBe(2);
    expect(dep.icFieldMatchIdSentinel).toBe(0);
    expect(dep.ramProjectionRebuiltAtBootFromUnitRecords).toBe(true);
    expect(dep.listingExclusionSilentNeverLeaksOmittedUnits).toBe(true);
    expect(dep.icFieldsNeverVoidedToCheckoutSnapshot).toBe(true);
    expect(dep.rules).toHaveLength(3);
    expect(dep.checkTvCommand).toBe("+tv");
    expect(dep.checkPlansCommand).toBe("+sortie/plans");
    expect(dep.checkShipCommand).toBe("+ship");
  });

  it("Wave YE: exposes canon attestation observer (8 sync settlements, 64 tail, exact source+kind+party) and 11 frozen AssetOp ordinals (0..10, 4 axes, revisions off hash) rules", () => {
    // 1. Canon Attestation Observer & Bounded Recovery Rescan
    const att = buildEconomyCanonAttestationRulesAdvisor({});
    expect(att.status).toBe("economy_canon_attestation_observer_rules_ready");
    expect(att.maxObserverSettlementsPerEvent).toBe(8);
    expect(att.canonRamTailDepth).toBe(64);
    expect(att.rescanTriggerKindsCount).toBe(2);
    expect(att.requiresRegisteredOutcomeKindExactSourceAndPartyIntersection).toBe(true);
    expect(att.proseAloneCannotReleaseEscrow).toBe(true);
    expect(att.reentrancyLatchPreventsDuplicateRescanWalks).toBe(true);
    expect(att.rules).toHaveLength(3);
    expect(att.checkCreditCommand).toBe("+credit");
    expect(att.checkMarketCommand).toBe("+market");
    expect(att.checkCoopCommand).toBe("+coop");

    // 2. Economy Plan Revisions & AssetOp Canonical Ordinals
    const aop = buildEconomyAssetOpOrdinalsRulesAdvisor({});
    expect(aop.status).toBe("economy_asset_op_ordinals_rules_ready");
    expect(aop.assetOpVariantsCount).toBe(11);
    expect(aop.highestAssetOpOrdinal).toBe(10);
    expect(aop.independentAssetAxesCount).toBe(4);
    expect(aop.revisionGuardsExcludedFromPlanHashSoApprovalsSurvive).toBe(true);
    expect(aop.ordinalsNeverRenumberedToPreservePlanHashes).toBe(true);
    expect(aop.abandonRetainsTitleOwnerForProvenanceWithoutMovingCustody).toBe(true);
    expect(aop.rules).toHaveLength(3);
    expect(aop.checkMarketCommand).toBe("+market");
    expect(aop.checkCreditCommand).toBe("+credit");
    expect(aop.checkShipCommand).toBe("+ship");
  });

  it("Wave YF: exposes ephemeral active-station focus (64 billets, 2 ReachProofs, driver-bound proxy) and spatial interior vault custody (1,024 scan, depth 8, exact duals) rules", () => {
    // 1. Ephemeral Active-Station Focus & ReachProof
    const foc = buildSimActiveStationFocusRulesAdvisor({});
    expect(foc.status).toBe("sim_active_station_focus_rules_ready");
    expect(foc.maxBilletsListed).toBe(64);
    expect(foc.reachProofVariantsCount).toBe(2);
    expect(foc.ephemeralWorldMemoryNeverPersistedAcrossBoot).toBe(true);
    expect(foc.unwiredAccountOracleFailsClosedOnNone).toBe(true);
    expect(foc.proxySeatBoundToClaimingDriverNotAccountStable).toBe(true);
    expect(foc.rules).toHaveLength(3);
    expect(foc.checkShipCommand).toBe("+ship");
    expect(foc.checkCrewCommand).toBe("+sortie/crew");
    expect(foc.checkTvCommand).toBe("+tv");

    // 2. Spatial Interior Vault Custody Backend
    const cst = buildSimSpatialInteriorCustodyRulesAdvisor({});
    expect(cst.status).toBe("sim_spatial_interior_custody_rules_ready");
    expect(cst.maxDepositSubtreeScan).toBe(1024);
    expect(cst.maxSpatialDepth).toBe(8);
    expect(cst.refusesActorsNestedVaultsMultiRoomAndCycles).toBe(true);
    expect(cst.requiresSimParticipantBehaviorNeverAutoAttached).toBe(true);
    expect(cst.holdsAndContentsExactMathematicalDuals).toBe(true);
    expect(cst.rules).toHaveLength(3);
    expect(cst.checkBayCommand).toBe("+bay ship");
    expect(cst.checkShipCommand).toBe("+ship");
    expect(cst.checkMarketCommand).toBe("+market");
  });

  it("Wave YG: exposes managed title birth index (Charter/Core, 7 blocked generic ops, unpruned notes) and posting engine bounds (256 lines, 256 KiB, 64 holds, 13 capabilities) rules", () => {
    // 1. Managed Title Birth Index & Core Provenance Notes
    const mtb = buildEconomyManagedTitleBirthRulesAdvisor({});
    expect(mtb.status).toBe("economy_managed_title_birth_rules_ready");
    expect(mtb.titleBirthKindsCount).toBe(2);
    expect(mtb.blockedGenericAssetOpsCount).toBe(7);
    expect(mtb.unavailableIndexFailsClosedOnUnfreeze).toBe(true);
    expect(mtb.catalogOwnerLifecycleEditsCannotRemovePolicy).toBe(true);
    expect(mtb.ungovernedCoreNoteReplayVerifiedNeverPruned).toBe(true);
    expect(mtb.rules).toHaveLength(3);
    expect(mtb.checkCoreCommand).toBe("+core");
    expect(mtb.checkBayCommand).toBe("+bay ship");
    expect(mtb.checkCreditCommand).toBe("+credit");

    // 2. Pure Posting Engine Bounds & 13 Frozen Capabilities
    const eng = buildEconomyPostingEngineBoundsRulesAdvisor({});
    expect(eng.status).toBe("economy_posting_engine_bounds_rules_ready");
    expect(eng.maxLinesPerTx).toBe(256);
    expect(eng.maxMemoBytes).toBe(512);
    expect(eng.maxDescriptionBytes).toBe(4096);
    expect(eng.maxEntryBytes).toBe(262144);
    expect(eng.maxAssetOpsPerPlan).toBe(32);
    expect(eng.maxCustodyOpsPerPlan).toBe(32);
    expect(eng.maxEncumbrancesPerAsset).toBe(16);
    expect(eng.maxApproversPerRequest).toBe(8);
    expect(eng.approvalTtlSecs).toBe(86400);
    expect(eng.maxPendingPerRequester).toBe(4);
    expect(eng.maxPendingPerAccount).toBe(16);
    expect(eng.maxHoldOpsPerPlan).toBe(32);
    expect(eng.maxActiveHoldsPerAccount).toBe(64);
    expect(eng.maxPostsPerSweep).toBe(128);
    expect(eng.frozenCapabilitiesCount).toBe(13);
    expect(eng.liveAuthEvalDefaultsFalseWithFailClosedCustody).toBe(true);
    expect(eng.rules).toHaveLength(3);
    expect(eng.checkCreditCommand).toBe("+credit");
    expect(eng.checkMarketCommand).toBe("+market");
    expect(eng.checkCoopCommand).toBe("+coop");
  });

  it("Wave YH: exposes spatial tactical windows (max 8 windows, 3 hooks, 5,000 cm apex) and bounded crew helm lease query (max 6 units, tacsim-only read) rules", () => {
    // 1. Spatial Tactical Windows & Indirect-Fire Arcs
    const win = buildSimSpatialWindowArcRulesAdvisor({});
    expect(win.status).toBe("sim_spatial_window_arc_rules_ready");
    expect(win.maxOpenWindows).toBe(8);
    expect(win.compositionSingletonsCount).toBe(3);
    expect(win.defaultArcApexCm).toBe(5000);
    expect(win.requiresLivePresentationRoomAndUniqueDomainHost).toBe(true);
    expect(win.autoAttachesSimDomainWithoutManualAuthoring).toBe(true);
    expect(win.rules).toHaveLength(3);
    expect(win.checkChartGroundCommand).toBe("+chart/ground");
    expect(win.checkTvCommand).toBe("+tv");
    expect(win.checkShipCommand).toBe("+ship");

    // 2. Bounded Field Crew Helm Lease Read Service
    const crw = buildSimCrewHelmLeaseQueryRulesAdvisor({});
    expect(crw.status).toBe("sim_crew_helm_lease_query_rules_ready");
    expect(crw.maxUnitsPerQuery).toBe(6);
    expect(crw.definitionVersion).toBe(1);
    expect(crw.restrictedStrictlyToTacsimRequester).toBe(true);
    expect(crw.rejectsZeroUnitOrOperatorIds).toBe(true);
    expect(crw.readsLiveHelmLeaseHolderWithoutGrantingControl).toBe(true);
    expect(crw.rules).toHaveLength(3);
    expect(crw.checkCrewCommand).toBe("+sortie/crew");
    expect(crw.checkPlansCommand).toBe("+sortie/plans");
    expect(crw.checkTvCommand).toBe("+tv");
  });

  it("Wave YI: exposes ground tactical driver (1,000 cm square grid, 5 locomotions, 5,000 cm apex) and detachment roster succession (6 stable slots, 3,000ms hysteresis, redacted health) rules", () => {
    // 1. Ground Tactical Driver & 5-Locomotion Square Grid
    const gnd = buildTacticsGroundDriverRulesAdvisor({});
    expect(gnd.status).toBe("tactics_ground_driver_grid_rules_ready");
    expect(gnd.defaultGroundCellCm).toBe(1000);
    expect(gnd.groundLocomotionsCount).toBe(5);
    expect(gnd.indirectApexCm).toBe(5000);
    expect(gnd.groundDefinitionVersion).toBe(1);
    expect(gnd.squareGridWindowAnchoredAtHostRoomNeverHex).toBe(true);
    expect(gnd.placesPlayersNpcsAndThingsOnSharedWindowDomain).toBe(true);
    expect(gnd.rules).toHaveLength(3);
    expect(gnd.checkChartGroundCommand).toBe("+chart/ground");
    expect(gnd.checkTvCommand).toBe("+tv");
    expect(gnd.checkPlansCommand).toBe("+sortie/plans");

    // 2. Detachment Roster & Command Succession
    const rst = buildTacticsDetachmentRosterRulesAdvisor({});
    expect(rst.status).toBe("tactics_detachment_roster_succession_rules_ready");
    expect(rst.defaultSlotCount).toBe(6);
    expect(rst.defaultReturnHysteresisMs).toBe(3000);
    expect(rst.controllerKindsCount).toBe(3);
    expect(rst.connectionStatesCount).toBe(3);
    expect(rst.oneBasedSlotsRetainHolesNeverRenumberedOnSuccession).toBe(true);
    expect(rst.automatedMindNeverHumanPrincipalAndProjectionOmitsHealth).toBe(true);
    expect(rst.rules).toHaveLength(3);
    expect(rst.checkCrewCommand).toBe("+sortie/crew");
    expect(rst.checkPlansCommand).toBe("+sortie/plans");
    expect(rst.checkTvCommand).toBe("+tv");
  });

  it("Wave YJ: exposes detachment order book (Slot/All/Able, Wilco/Negative, standing orders) and dedicated Tactics hull custody (1,024 open, 8,192 history, chained checkpoint) rules", () => {
    // 1. Detachment Order Book & Standing Directives
    const ord = buildTacticsDetachmentOrderBookRulesAdvisor({});
    expect(ord.status).toBe("tactics_detachment_order_book_rules_ready");
    expect(ord.orderTargetModesCount).toBe(3);
    expect(ord.directiveKindsCount).toBe(2);
    expect(ord.responseKindsCount).toBe(2);
    expect(ord.executionObservationsCount).toBe(2);
    expect(ord.maxPendingAndDeliveredPerSlot).toBe(2);
    expect(ord.issuingIsNotAcknowledgmentAndCompletionNeverInventsAttempt).toBe(true);
    expect(ord.standingOrdersCarryNoArenaTtlAndDiscardKeepsDelivered).toBe(true);
    expect(ord.rules).toHaveLength(3);
    expect(ord.checkPlansCommand).toBe("+sortie/plans");
    expect(ord.checkCrewCommand).toBe("+sortie/crew");
    expect(ord.checkTvCommand).toBe("+tv");

    // 2. Tactics Dedicated Hull Custody & Checkpointed Compaction
    const icc = buildTacticsIcCustodyRulesAdvisor({});
    expect(icc.status).toBe("tactics_ic_custody_checkpoint_rules_ready");
    expect(icc.maxOpenCustodyRows).toBe(1024);
    expect(icc.maxHistoryRows).toBe(8192);
    expect(icc.maxUnitBytes).toBe(1048576);
    expect(icc.maxHistoryRecordBytes).toBe(8192);
    expect(icc.custodyFormatVersion).toBe(1);
    expect(icc.compactedClosedRowsChainCryptographicCheckpointDigest).toBe(true);
    expect(icc.decodedHistoryNeverGrantsHostCloseCapability).toBe(true);
    expect(icc.rules).toHaveLength(3);
    expect(icc.checkTvCommand).toBe("+tv");
    expect(icc.checkPlansCommand).toBe("+sortie/plans");
    expect(icc.checkShipCommand).toBe("+ship");
  });

  it("Wave YK: exposes inventory record lineage & marker-ring bounds (256 pools, 512 lots, depth 32, 128 ring) and atomic pool/guard causal rules (11 families, 80-hex marker, 2-lookup guard)", () => {
    // 1. Inventory Pool, Lot Lineage & Marker-Ring Bounds
    const rec = buildInventoryRecordLineageRulesAdvisor({});
    expect(rec.status).toBe("inventory_record_lineage_marker_ring_rules_ready");
    expect(rec.maxPoolsPerEndpoint).toBe(256);
    expect(rec.maxLotsPerEndpoint).toBe(512);
    expect(rec.maxLotParents).toBe(16);
    expect(rec.maxLineageDepth).toBe(32);
    expect(rec.reservationTtlIcDays).toBe(7);
    expect(rec.maxPoolQuantity).toBe(1000000000000);
    expect(rec.maxLotQuantity).toBe(1000000000);
    expect(rec.maxTrancheAbsorbed).toBe(256);
    expect(rec.maxTrancheInherited).toBe(64);
    expect(rec.maxTrancheGenerations).toBe(64);
    expect(rec.maxRetainedTerminalReservations).toBe(32);
    expect(rec.maxGrade).toBe(100);
    expect(rec.maxRetainedMarkersPerEndpoint).toBe(32);
    expect(rec.markerRetentionRealSecs).toBe(86400);
    expect(rec.maxMarkerRing).toBe(128);
    expect(rec.maxRingEvictionsPerPush).toBe(8);
    expect(rec.rules).toHaveLength(3);
    expect(rec.checkMarketCommand).toBe("+market");
    expect(rec.checkBayCommand).toBe("+bay ship");
    expect(rec.checkWorksCommand).toBe("+works");

    // 2. Inventory Pool Atomic Pair, Causal IDs & Reservation Guard
    const pol = buildInventoryPoolGuardRulesAdvisor({});
    expect(pol.status).toBe("inventory_pool_guard_causal_rules_ready");
    expect(pol.typedInventoryFamiliesCount).toBe(11);
    expect(pol.markerCausalMaxBytes).toBe(512);
    expect(pol.derivedMarkerIdHexLen).toBe(80);
    expect(pol.reservationGuardPointLookups).toBe(2);
    expect(pol.causalDerivationEnsuresIdenticalReplayPostImage).toBe(true);
    expect(pol.guardRejectsForeignProviderMissingOrTerminalReservation).toBe(true);
    expect(pol.rules).toHaveLength(3);
    expect(pol.checkMarketCommand).toBe("+market");
    expect(pol.checkWorksCommand).toBe("+works");
    expect(pol.checkBayCommand).toBe("+bay ship");
  });

  it("Wave YL: exposes TacticalUnit anatomy bounds (256 sections, 8,192 cells, 4,096 components, scratch-clone apply) and unified UnitView projection (256 KiB cap, 64 viewers) rules", () => {
    // 1. TacticalUnit Structural Bounds & Atomic Scratch-Clone Pipeline
    const unt = buildTacticsUnitBoundsRulesAdvisor({});
    expect(unt.status).toBe("tactics_unit_bounds_pipeline_rules_ready");
    expect(unt.tacticalIdMax).toBe(64);
    expect(unt.maxUnitCatalogDefinitions).toBe(4096);
    expect(unt.maxUnitCatalogBytes).toBe(33554432);
    expect(unt.maxUnitSpecBytes).toBe(1048576);
    expect(unt.maxUnitSections).toBe(256);
    expect(unt.maxUnitFacets).toBe(1024);
    expect(unt.maxUnitSlots).toBe(2048);
    expect(unt.maxUnitCells).toBe(8192);
    expect(unt.maxUnitComponents).toBe(4096);
    expect(unt.maxUnitCapabilities).toBe(4096);
    expect(unt.maxUnitMobilityModes).toBe(128);
    expect(unt.flatMutationPlanAppliesAtomicallyOnScratchClone).toBe(true);
    expect(unt.strictCanonicalWireRejectsNonCanonicalIds).toBe(true);
    expect(unt.rules).toHaveLength(3);
    expect(unt.checkBayCommand).toBe("+bay ship");
    expect(unt.checkTvCommand).toBe("+tv");
    expect(unt.checkYardCommand).toBe("+yard");

    // 2. Single-Source UnitView Projection & Existence-Hiding Refusal
    const viw = buildTacticsUnitViewProjectionRulesAdvisor({});
    expect(viw.status).toBe("tactics_unit_view_projection_rules_ready");
    expect(viw.maxUnitViewBytes).toBe(262144);
    expect(viw.maxUnitAudience).toBe(64);
    expect(viw.threeReadersShareOneProjection).toBe(true);
    expect(viw.authorityCheckedBeforeExistenceHidingUnauthorizedMissingDeployed).toBe(true);
    expect(viw.privateRulesAndAssetIdsStrippedFromWire).toBe(true);
    expect(viw.rules).toHaveLength(3);
    expect(viw.checkTvCommand).toBe("+tv");
    expect(viw.checkShipCommand).toBe("+ship");
    expect(viw.checkBayCommand).toBe("+bay ship");
  });

  it("Wave YM: exposes Tactics->Sim movement custody preimage (512 objects, 4,096 records, 128 KiB, 4 flags) and 7 structural transitions + 16 domain drivers rules", () => {
    // 1. Tactics-to-Sim Movement Custody Preimage Read
    const mcv = buildSimMovementCustodyPreimageRulesAdvisor({});
    expect(mcv.status).toBe("sim_movement_custody_preimage_rules_ready");
    expect(mcv.maxMovementCustodyObjects).toBe(512);
    expect(mcv.maxMovementCustodyRecords).toBe(4096);
    expect(mcv.maxMovementCustodyBytes).toBe(131072);
    expect(mcv.factBooleanFieldsCount).toBe(4);
    expect(mcv.maxTextBudgetBytes).toBe(65536);
    expect(mcv.maxSingleStringBytes).toBe(1024);
    expect(mcv.restrictedStrictlyToSimRequesterWithGuardDigestCheck).toBe(true);
    expect(mcv.refusesHeldOocDeployedOrIcCustodiedObjects).toBe(true);
    expect(mcv.rules).toHaveLength(3);
    expect(mcv.checkShipCommand).toBe("+ship");
    expect(mcv.checkTvCommand).toBe("+tv");
    expect(mcv.checkPlansCommand).toBe("+sortie/plans");

    // 2. Structural Transition Plan-Apply & 16 Domain Drivers
    const trn = buildSimStructuralTransitionDriverRulesAdvisor({});
    expect(trn.status).toBe("sim_structural_transition_driver_rules_ready");
    expect(trn.transitionKindsCount).toBe(7);
    expect(trn.maxDomainDrivers).toBe(16);
    expect(trn.planBeforeApplyGuaranteesZeroMutationOnRefusal).toBe(true);
    expect(trn.movingCarrierSubtreeSealedAgainstBoundaryCrossings).toBe(true);
    expect(trn.passiveDriverReservedAndDuplicateRegistrationRefused).toBe(true);
    expect(trn.rules).toHaveLength(3);
    expect(trn.checkShipCommand).toBe("+ship");
    expect(trn.checkTvCommand).toBe("+tv");
    expect(trn.checkChartCommand).toBe("+chart");
  });

  it("Wave YN: exposes deterministic domain pulse & standing orders (64 units, 64 commits, 4 channels) and facility capacity book (8 live slots, 32 capabilities, 3 holding modes) rules", () => {
    // 1. Deterministic Domain Pulse Driver & Continuous Standing Orders
    const pls = buildSimDomainPulseStandingOrdersRulesAdvisor({});
    expect(pls.status).toBe("sim_domain_pulse_standing_orders_rules_ready");
    expect(pls.pulseTickSecs).toBe(1);
    expect(pls.maxDomainsPerPulseFire).toBe(32);
    expect(pls.maxUnitsPerDomain).toBe(64);
    expect(pls.maxRetainedTickCommits).toBe(64);
    expect(pls.maxBoundaryFactsPerTick).toBe(64);
    expect(pls.maxTickCommitBytes).toBe(262144);
    expect(pls.maxStandingOrderBytes).toBe(4096);
    expect(pls.maxReapPerFire).toBe(64);
    expect(pls.maxReapScanRecords).toBe(256);
    expect(pls.persistentOrderChannelsCount).toBe(4);
    expect(pls.clockProviderRegistryFrozenAtComposition).toBe(true);
    expect(pls.rules).toHaveLength(3);
    expect(pls.checkTvCommand).toBe("+tv");
    expect(pls.checkShipCommand).toBe("+ship");
    expect(pls.checkChartCommand).toBe("+chart");

    // 2. Facility Capacity Book, Holding Modes & Customer Policy
    const fac = buildIndustryFacilityCapacityBookRulesAdvisor({});
    expect(fac.status).toBe("industry_facility_capacity_book_rules_ready");
    expect(fac.maxFacilitySlots).toBe(8);
    expect(fac.maxFacilityCapabilities).toBe(32);
    expect(fac.holdingModesCount).toBe(3);
    expect(fac.customerAccessModesCount).toBe(2);
    expect(fac.availabilityDerivedLiveFromReservationBookNoActiveSlotsCounter).toBe(true);
    expect(fac.capacityGuardValidatorOwnerScopedRefusesForeignProviders).toBe(true);
    expect(fac.rules).toHaveLength(3);
    expect(fac.checkWorksCommand).toBe("+works");
    expect(fac.checkYardCommand).toBe("+yard");
    expect(fac.checkBayCommand).toBe("+bay ship");
  });

  it("Wave YO: exposes buyer-as-issuer quote & Draw cutoffs (1h/24h TTL, 600s margin, whole-lot only) and viewer-free public depth projection (8 buckets, step 10, 7d settled, filter-then-take 256) rules", () => {
    // 1. Buyer-As-Issuer Market Quotes, Draw Cutoffs & Whole-Lot Sales
    const trd = buildMarketQuoteDrawCutoffsRulesAdvisor({});
    expect(trd.status).toBe("market_quote_draw_cutoff_rules_ready");
    expect(trd.quoteTtlLiveSecs).toBe(3600);
    expect(trd.quoteTtlRemoteSecs).toBe(86400);
    expect(trd.maxLapsedSweepPerCall).toBe(32);
    expect(trd.dealWindowSecs).toBe(86400);
    expect(trd.drawWindowSecs).toBe(3600);
    expect(trd.drawSettleMarginSecs).toBe(600);
    expect(trd.maxOpenSellsPerVendor).toBe(4);
    expect(trd.quotesReserveNothingUntilContractActivation).toBe(true);
    expect(trd.exactLotSellsWholeOnlyAndStaleQuoteRefusalByteIdentical).toBe(true);
    expect(trd.rules).toHaveLength(3);
    expect(trd.checkMarketCommand).toBe("+market");
    expect(trd.checkVendorsCommand).toBe("+market/vendors");
    expect(trd.checkCreditCommand).toBe("+credit");

    // 2. Viewer-Free Public Market Depth & Privacy Bucketing
    const prj = buildMarketPublicDepthProjectionRulesAdvisor({});
    expect(prj.status).toBe("market_public_depth_projection_rules_ready");
    expect(prj.depthBucketsCount).toBe(8);
    expect(prj.projectionWindowSecs).toBe(604800);
    expect(prj.depthQuantityStep).toBe(10);
    expect(prj.projectionVisitCap).toBe(256);
    expect(prj.viewerArgumentFreeGuaranteesByteIdenticalPublicOutput).toBe(true);
    expect(prj.onlyPublicListingsAndVerifiedSettledContractsCount).toBe(true);
    expect(prj.rules).toHaveLength(3);
    expect(prj.checkMarketCommand).toBe("+market");
    expect(prj.checkVendorsCommand).toBe("+market/vendors");
    expect(prj.checkChartCommand).toBe("+chart");
  });

  it("Wave YP: exposes Market Storefront/Catalog/Trade-Tape Ceilings and Ore Deposit Reserves/Survey Bands/Claim Tenure rules", () => {
    // 1. Market Storefront, Catalog & Trade-Tape Ceilings
    const rec = buildMarketStorefrontTapeBoundsRulesAdvisor({});
    expect(rec.status).toBe("market_storefront_tape_bounds_rules_ready");
    expect(rec.maxCatalogEntriesPerPack).toBe(512);
    expect(rec.maxCatalogEntries).toBe(4096);
    expect(rec.maxListingsPerVendor).toBe(64);
    expect(rec.maxListings).toBe(1024);
    expect(rec.maxListingsPerSeller).toBe(32);
    expect(rec.maxQuotes).toBe(2048);
    expect(rec.maxTradeRows).toBe(1024);
    expect(rec.maxOpenQuotesPerBuyer).toBe(8);
    expect(rec.maxVendors).toBe(64);
    expect(rec.maxSources).toBe(32);
    expect(rec.maxQuantity).toBe(100000);
    expect(rec.representationVariantsCount).toBe(5);
    expect(rec.tradeTapeNeverStarvesNewQuotes).toBe(true);
    expect(rec.corruptMarketDocsSkipWithoutFailingBoot).toBe(true);
    expect(rec.rules).toHaveLength(3);
    expect(rec.checkMarketCommand).toBe("+market");
    expect(rec.checkVendorsCommand).toBe("+market/vendors");
    expect(rec.checkCreditCommand).toBe("+credit");

    // 2. Ore Deposit Reserves, Survey Bands & Claim Tenure Caps
    const dep = buildIndustryOreDepositSurveyRulesAdvisor({});
    expect(dep.status).toBe("industry_ore_deposit_survey_rules_ready");
    expect(dep.maxOreDepositsPerPlace).toBe(8);
    expect(dep.maxSurveyBands).toBe(8);
    expect(dep.maxClaimsPerSubject).toBe(8);
    expect(dep.maxCurvePoints).toBe(16);
    expect(dep.maxAccessibility).toBe(100);
    expect(dep.maxOreReserve).toBe(1000000000);
    expect(dep.maxCycleYield).toBe(1000000);
    expect(dep.maxExtractionCycles).toBe(1000000);
    expect(dep.maxClaimPriority).toBe(1000);
    expect(dep.maxClaimTermSecs).toBe(315360000);
    expect(dep.maxStaffClaimTermSecs).toBe(31536000000);
    expect(dep.maxReasonBytes).toBe(240);
    expect(dep.maxListPages).toBe(128);
    expect(dep.maxListRows).toBe(64);
    expect(dep.maxAppliedMarkers).toBe(4096);
    expect(dep.unextractedReservesLiveInInventoryPoolsOnly).toBe(true);
    expect(dep.repeatedSurveysNeverNarrowRecordedBands).toBe(true);
    expect(dep.rules).toHaveLength(3);
    expect(dep.checkSurveyCommand).toBe("+survey");
    expect(dep.checkWorksCommand).toBe("+works");
    expect(dep.checkChartCommand).toBe("+chart");
  });

  it("Wave YQ: exposes Industry Bay Refit Protocol/Hull Lock Head and Delegated Market Lot Settlement rules", () => {
    // 1. Industry Bay Refit Protocol & Hull Lock Head
    const bay = buildIndustryBayRefitProviderRulesAdvisor({});
    expect(bay.status).toBe("industry_bay_refit_provider_rules_ready");
    expect(bay.actionsCount).toBe(6);
    expect(bay.kernelPinnedPaidActionsCount).toBe(4);
    expect(bay.cadenceSecs).toBe(3600);
    expect(bay.maxWorkUnits).toBe(167);
    expect(bay.offerSeconds).toBe(300);
    expect(bay.maxBaysPerPolicy).toBe(64);
    expect(bay.clockPolicy).toBe("bay.refit");
    expect(bay.hullLockHeadBlocksLaunchAndSecondBay).toBe(true);
    expect(bay.cancelReleasesAllFourHoldsCleanly).toBe(true);
    expect(bay.rules).toHaveLength(3);
    expect(bay.checkBayCommand).toBe("+bay ship");
    expect(bay.checkBayQuoteCommand).toBe("+bay/quote ship");
    expect(bay.checkWorksCommand).toBe("+works");

    // 2. Delegated Market Lot Settlement & Paid Contract Legs
    const lot = buildMarketDelegatedLotSettlementRulesAdvisor({});
    expect(lot.status).toBe("market_delegated_lot_settlement_rules_ready");
    expect(lot.lotOpsCount).toBe(5);
    expect(lot.paidLotOpsCount).toBe(3);
    expect(lot.custodianLotOpsCount).toBe(2);
    expect(lot.maxLotEndpointChoices).toBe(64);
    expect(lot.maxLotQuantity).toBe(1000000000);
    expect(lot.maxGrade).toBe(100);
    expect(lot.strictZeroMintMatterConservation).toBe(true);
    expect(lot.paidLegsBoundToContractWithDurableReceipts).toBe(true);
    expect(lot.rules).toHaveLength(3);
    expect(lot.checkMarketCommand).toBe("+market");
    expect(lot.checkVendorsCommand).toBe("+market/vendors");
    expect(lot.checkCreditCommand).toBe("+credit");
  });

  it("Wave YR: exposes Certified Core Die Origin/Uncertified Die and Work-Order Budget Hold/Sweep rules", () => {
    // 1. Certified Core Die Origin & Uncertified Heirloom/Gray Die Rules
    const cpr = buildIndustryCoreDieOriginRulesAdvisor({});
    expect(cpr.status).toBe("industry_core_die_origin_rules_ready");
    expect(cpr.maxCertificates).toBe(8192);
    expect(cpr.recordBytesLimit).toBe(8192);
    expect(cpr.maxChainLines).toBe(4);
    expect(cpr.maxChainUnits).toBe(1000);
    expect(cpr.maxOpeningLines).toBe(8);
    expect(cpr.maxOpeningUnits).toBe(100000);
    expect(cpr.maxMonthlyQuota).toBe(1024);
    expect(cpr.originAgentsCount).toBe(2);
    expect(cpr.dieClassesCount).toBe(3);
    expect(cpr.commodityQualityAloneIsNotCertification).toBe(true);
    expect(cpr.heirloomAndGrayDiesBypassQuotaAndVendorSale).toBe(true);
    expect(cpr.rules).toHaveLength(3);
    expect(cpr.checkCoreCommand).toBe("+core");
    expect(cpr.checkWorksCommand).toBe("+works");
    expect(cpr.checkMindsCommand).toBe("+minds");

    // 2. Work-Order Budget Holds, Attempt Terms & Bounded Sweep Settlement
    const mon = buildIndustryWorkOrderMoneyHoldRulesAdvisor({});
    expect(mon.status).toBe("industry_workorder_money_hold_rules_ready");
    expect(mon.workOrderPurpose).toBe("industry.workorder");
    expect(mon.maxWoSettlePerFire).toBe(8);
    expect(mon.maxWoVisitedPerFire).toBe(64);
    expect(mon.maxSettlePending).toBe(256);
    expect(mon.maxAttemptScan).toBe(1024);
    expect(mon.maxAttemptProbes).toBe(64);
    expect(mon.engineOwnedReservationBlocksPlayerRelease).toBe(true);
    expect(mon.attemptScopedKeysPreventBrickingAfterRelease).toBe(true);
    expect(mon.rules).toHaveLength(3);
    expect(mon.checkWorksCommand).toBe("+works");
    expect(mon.checkCreditCommand).toBe("+credit");
    expect(mon.checkBayCommand).toBe("+bay ship");
  });

  it("Wave YS: exposes Economy Ledger Accounts/Rolling Budgets and Market Exchange Service Board rules", () => {
    // 1. Economy Ledger Accounts, Rolling Budgets & Visibility Bounds
    const rec = buildEconomyLedgerAccountRecordRulesAdvisor({});
    expect(rec.status).toBe("economy_ledger_account_record_rules_ready");
    expect(rec.maxSymbolBytes).toBe(8);
    expect(rec.maxExternalRefFieldBytes).toBe(64);
    expect(rec.maxExternalRefIdBytes).toBe(128);
    expect(rec.maxAudience).toBe(32);
    expect(rec.maxApprovalWindowSecs).toBe(7776000);
    expect(rec.instrumentKindsCount).toBe(4);
    expect(rec.accountStatusesCount).toBe(4);
    expect(rec.visibilityModesCount).toBe(4);
    expect(rec.noImplicitExchangeBetweenInstruments).toBe(true);
    expect(rec.refundsNeverReopenRollingApprovalWindow).toBe(true);
    expect(rec.rules).toHaveLength(3);
    expect(rec.checkCreditCommand).toBe("+credit");
    expect(rec.checkMarketCommand).toBe("+market");
    expect(rec.checkCoopCommand).toBe("+coop");

    // 2. Market Exchange Service Board & Typed Job Projection Rules
    const srv = buildMarketServiceBoardRulesAdvisor({});
    expect(srv.status).toBe("market_service_board_rules_ready");
    expect(srv.maxServicesShown).toBe(32);
    expect(srv.serviceKindsCount).toBe(6);
    expect(srv.serviceTermsCount).toBe(4);
    expect(srv.icDaySecs).toBe(86400);
    expect(srv.readOnlyHostProjectionStoresNothingInMarket).toBe(true);
    expect(srv.withdrawnHoldAuthSurvivesCrashUntilGone).toBe(true);
    expect(srv.rules).toHaveLength(3);
    expect(srv.checkMarketCommand).toBe("+market");
    expect(srv.checkPassageCommand).toBe("+passage");
    expect(srv.checkQuestCommand).toBe("+quest");
  });

  it("Wave YT: exposes Closed Six-Recipient Entitlement Economics and Native Hull Coverage Owner rules", () => {
    // 1. Closed Six-Recipient Entitlement Economics
    const ent = buildEconomyManagedEntitlementRulesAdvisor({});
    expect(ent.status).toBe("economy_managed_entitlement_rules_ready");
    expect(ent.namespace).toBe("market.mind.entitlement.v1");
    expect(ent.maxPayouts).toBe(6);
    expect(ent.maxParentCuts).toBe(3);
    expect(ent.maxParentPermille).toBe(300);
    expect(ent.requestsCarryFactsNotAuthority).toBe(true);
    expect(ent.privateOutputWrapperPreventsCrossFlowMisuse).toBe(true);
    expect(ent.rules).toHaveLength(3);
    expect(ent.checkMindsCommand).toBe("+minds");
    expect(ent.checkMarketCommand).toBe("+market");
    expect(ent.checkCreditCommand).toBe("+credit");

    // 2. Native Hull Coverage Owner & Payload Bounds
    const cov = buildEconomyManagedCoverageRulesAdvisor({});
    expect(cov.status).toBe("economy_managed_coverage_rules_ready");
    expect(cov.namespace).toBe("tacsim.coverage.v1");
    expect(cov.coverageActionsCount).toBe(3);
    expect(cov.maxSubjectBytes).toBe(8192);
    expect(cov.maxDecisionBytes).toBe(4096);
    expect(cov.maxContractBytes).toBe(16384);
    expect(cov.maxTitleBytes).toBe(8192);
    expect(cov.maxCorrelationBytes).toBe(32768);
    expect(cov.maxHistoryBytes).toBe(65536);
    expect(cov.exactTacsimActionVersionPinningRequired).toBe(true);
    expect(cov.requestsAndReceiptsSupplyNoStandaloneAuthority).toBe(true);
    expect(cov.rules).toHaveLength(3);
    expect(cov.checkShipCommand).toBe("+ship");
    expect(cov.checkCreditCommand).toBe("+credit");
    expect(cov.checkYardCommand).toBe("+yard");
  });

  it("Wave YU: exposes Pending Mind Charter Transfer and Source-Free Paid License Resale rules", () => {
    // 1. Pending Mind Charter Transfer Rules
    const mch = buildEconomyCharterTransferPendingRulesAdvisor({});
    expect(mch.status).toBe("economy_charter_transfer_pending_rules_ready");
    expect(mch.namespace).toBe("roll.charter_pending.v1");
    expect(mch.charterActionsCount).toBe(4);
    expect(mch.maxSubjectBytes).toBe(4096);
    expect(mch.maxOfferSeconds).toBe(86400);
    expect(mch.maxSettlementIcSeconds).toBe(259200);
    expect(mch.maxOwnershipGeneration).toBe(65537);
    expect(mch.maxContractBytes).toBe(8192);
    expect(mch.maxCorrelationBytes).toBe(8192);
    expect(mch.maxHistoryBytes).toBe(32768);
    expect(mch.requiresPairedRollCustodyAndCoreCapacity).toBe(true);
    expect(mch.buyerFundingUsesExistingEconomyJournal).toBe(true);
    expect(mch.rules).toHaveLength(3);
    expect(mch.checkMindsCommand).toBe("+minds");
    expect(mch.checkCreditCommand).toBe("+credit");
    expect(mch.checkMarketCommand).toBe("+market");

    // 2. Source-Free Paid License Resale Rules
    const mpr = buildEconomyManagedPaidResaleRulesAdvisor({});
    expect(mpr.status).toBe("economy_managed_paid_resale_rules_ready");
    expect(mpr.namespace).toBe("market.paid_resale.v1");
    expect(mpr.resaleActionsCount).toBe(5);
    expect(mpr.maxOfferSeconds).toBe(100800);
    expect(mpr.settlementIcSeconds).toBe(259200);
    expect(mpr.maxHolderGeneration).toBe(65537);
    expect(mpr.maxSubjectBytes).toBe(8192);
    expect(mpr.maxCorrelationBytes).toBe(16384);
    expect(mpr.maxContractBytes).toBe(16384);
    expect(mpr.maxHistoryBytes).toBe(32768);
    expect(mpr.sourceFreeResaleRespectsRegistryTermRevocation).toBe(true);
    expect(mpr.offerFloorSharedWithKernelPlayerWaitAudit).toBe(true);
    expect(mpr.rules).toHaveLength(3);
    expect(mpr.checkMindsCommand).toBe("+minds");
    expect(mpr.checkMarketCommand).toBe("+market");
    expect(mpr.checkCreditCommand).toBe("+credit");
  });

  it("Wave YV: exposes Tactical Unit Arena Custody and Trusted Sensor-Policy Ingress rules", () => {
    // 1. Tactical Unit Arena Custody & Void Snapshot Restore
    const cst = buildTacticsUnitCustodyRulesAdvisor({});
    expect(cst.status).toBe("tactics_unit_custody_rules_ready");
    expect(cst.custodyErrorVariantsCount).toBe(6);
    expect(cst.singleWriterArenaDuringMatch).toBe(true);
    expect(cst.wholeUnitSnapshotRestoredOnVoid).toBe(true);
    expect(cst.placementFrozenNotRevokedDuringMatch).toBe(true);
    expect(cst.markersPersistAcrossServerBoot).toBe(true);
    expect(cst.matchCheckoutRefusesIcCustodiedHull).toBe(true);
    expect(cst.rules).toHaveLength(3);
    expect(cst.checkTvCommand).toBe("+tv");
    expect(cst.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(cst.checkShipCommand).toBe("+ship");

    // 2. Trusted Sensor-Policy Ingress & Six-Family Schedule Rules
    const sen = buildTacticsSensorPolicyIngressRulesAdvisor({});
    expect(sen.status).toBe("tactics_sensor_policy_ingress_rules_ready");
    expect(sen.observationKindsCount).toBe(6);
    expect(sen.maxObservationsPerPass).toBe(256);
    expect(sen.maxIntentsPerArm).toBe(16);
    expect(sen.maxSensorJobBytes).toBe(8192);
    expect(sen.maxSensorArmBytes).toBe(4096);
    expect(sen.tacticsIsSoleContactStateAuthority).toBe(true);
    expect(sen.armingActionHoldsNoContactStateHandle).toBe(true);
    expect(sen.rules).toHaveLength(3);
    expect(sen.checkTvCommand).toBe("+tv");
    expect(sen.checkChartCommand).toBe("+chart");
    expect(sen.checkSortiePlansCommand).toBe("+sortie/plans");
  });

  it("Wave YW: exposes Organization-Issued House Purchase and Shared Mind License Renewal Twin rules", () => {
    // 1. Organization-Issued Original House Purchase Rules
    const mhp = buildEconomyManagedHousePurchaseRulesAdvisor({});
    expect(mhp.status).toBe("economy_managed_house_purchase_rules_ready");
    expect(mhp.namespace).toBe("market.mind.house.v1");
    expect(mhp.maxPayouts).toBe(3);
    expect(mhp.requestsCarryFactsNotAuthority).toBe(true);
    expect(mhp.privateHouseOutputWrappersPreventSubstitution).toBe(true);
    expect(mhp.registersNoActionAndPublishesNoEntitlement).toBe(true);
    expect(mhp.rules).toHaveLength(3);
    expect(mhp.checkMindsCommand).toBe("+minds");
    expect(mhp.checkMarketCommand).toBe("+market");
    expect(mhp.checkCoopCommand).toBe("+coop");

    // 2. Shared Mind License Renewal Twin Rules
    const mrn = buildEconomyMindRenewalTwinRulesAdvisor({});
    expect(mrn.status).toBe("economy_mind_renewal_twin_rules_ready");
    expect(mrn.personalNamespace).toBe("market.mind.renewal.v1");
    expect(mrn.issuerFamiliesCount).toBe(2);
    expect(mrn.actionsPerIssuerCount).toBe(6);
    expect(mrn.attemptKindsCount).toBe(4);
    expect(mrn.defaultRenewalOfferIcSeconds).toBe(2419200);
    expect(mrn.maxRenewalOfferIcSeconds).toBe(2419200);
    expect(mrn.maxRenewalOfferBytes).toBe(8192);
    expect(mrn.maxRenewalReceiptBytes).toBe(1024);
    expect(mrn.retryPreservesOriginalOfferLineage).toBe(true);
    expect(mrn.defaultCompositionGrantsNoRenewalAction).toBe(true);
    expect(mrn.rules).toHaveLength(3);
    expect(mrn.checkMindsCommand).toBe("+minds");
    expect(mrn.checkMarketCommand).toBe("+market");
    expect(mrn.checkCreditCommand).toBe("+credit");
  });

  it("Wave YX: exposes Core Integration Money/Title and Paid Core Refit Money/Shop-Adjacency rules", () => {
    // 1. Industry Core Integration Money & Title Leg
    const cin = buildEconomyCoreIntegrationMoneyRulesAdvisor({});
    expect(cin.status).toBe("economy_core_integration_money_rules_ready");
    expect(cin.namespace).toBe("industry.core_integration.v1");
    expect(cin.holdPurpose).toBe("industry.core_integration");
    expect(cin.integrationActionsCount).toBe(3);
    expect(cin.errorVariantsCount).toBe(5);
    expect(cin.maxOrders).toBe(8192);
    expect(cin.subjectBytesLimit).toBe(8192);
    expect(cin.historyBytesLimit).toBe(16384);
    expect(cin.completionRequiresOpaqueReservedCoreOutput).toBe(true);
    expect(cin.cancellationTargetsImmutableAdmissionNotLiveConfig).toBe(true);
    expect(cin.rules).toHaveLength(3);
    expect(cin.checkCoreCommand).toBe("+core");
    expect(cin.checkWorksCommand).toBe("+works");
    expect(cin.checkCreditCommand).toBe("+credit");

    // 2. Paid Core Refit Money Leg & Unified Shop-Adjacency Rule
    const crf = buildEconomyCoreRefitMoneyRulesAdvisor({});
    expect(crf.status).toBe("economy_core_refit_money_rules_ready");
    expect(crf.namespace).toBe("industry.core_refit.v1");
    expect(crf.holdPurpose).toBe("industry.core_refit");
    expect(crf.refitActionsCount).toBe(4);
    expect(crf.fittingFeeMinor).toBe(10000);
    expect(crf.reservationSeconds).toBe(2419200);
    expect(crf.maxOrders).toBe(8192);
    expect(crf.subjectBytesLimit).toBe(8192);
    expect(crf.historyBytesLimit).toBe(16384);
    expect(crf.errorVariantsCount).toBe(5);
    expect(crf.unifiedAtShopPredicateSharedWithIndustry).toBe(true);
    expect(crf.catalogLabelsConferNoAuthority).toBe(true);
    expect(crf.rules).toHaveLength(3);
    expect(crf.checkBayCommand).toBe("+bay ship");
    expect(crf.checkCoreCommand).toBe("+core");
    expect(crf.checkCreditCommand).toBe("+credit");
  });

  it("Wave YY: exposes Closed Mind-Filing Economy Participant and Prepared Five-Verb Inventory Provider rules", () => {
    // 1. Closed Mind-Filing Economy Participant & 16 Optional Product Slots
    const rfl = buildEconomyRegistryFilingParticipantRulesAdvisor({});
    expect(rfl.status).toBe("economy_registry_filing_participant_rules_ready");
    expect(rfl.optionalProductSlotsCount).toBe(16);
    expect(rfl.policyFieldsHashedIntoDefinitionCount).toBe(4);
    expect(rfl.negativeFilingFeeRefused).toBe(true);
    expect(rfl.initialFilingOutputNotDeserializable).toBe(true);
    expect(rfl.ordinaryPostCallersGainNoAuthority).toBe(true);
    expect(rfl.rules).toHaveLength(3);
    expect(rfl.checkMindsCommand).toBe("+minds");
    expect(rfl.checkCreditCommand).toBe("+credit");
    expect(rfl.checkCoreCommand).toBe("+core");

    // 2. Prepared Five-Verb Inventory Provider & Endpoint Choice Rules
    const prv = buildInventoryPreparedProviderRulesAdvisor({});
    expect(prv.status).toBe("inventory_prepared_provider_rules_ready");
    expect(prv.inventoryVerbsCount).toBe(5);
    expect(prv.sharedOutcomeId).toBe("inv_result");
    expect(prv.maxEndpointChoices).toBe(64);
    expect(prv.maxCommodityBytes).toBe(64);
    expect(prv.maxLotListBytes).toBe(512);
    expect(prv.maxLotParents).toBe(16);
    expect(prv.zeroAmbientRngInProvider).toBe(true);
    expect(prv.offerRegeneratedBeforePrepareDropsStaleEndpoints).toBe(true);
    expect(prv.unreadablePoolRefusesNeverReadsAsZero).toBe(true);
    expect(prv.rules).toHaveLength(3);
    expect(prv.checkShipCommand).toBe("+ship");
    expect(prv.checkMarketCommand).toBe("+market");
    expect(prv.checkSalvageCommand).toBe("+salvage");
  });

  it("Wave YZ: exposes Facility Bay Refit Fee Leg and Closed Original Mind Purchase Preparation rules", () => {
    // 1. Facility Bay Refit Fee Leg & Operator Capability Rules
    const bay = buildEconomyBayRefitFeeRulesAdvisor({});
    expect(bay.status).toBe("economy_bay_refit_fee_rules_ready");
    expect(bay.namespace).toBe("industry.bay_refit.v1");
    expect(bay.holdPurpose).toBe("industry.bay_refit");
    expect(bay.operatorCapability).toBe("industry.bay.refit");
    expect(bay.bayRefitActionsCount).toBe(4);
    expect(bay.reservationSeconds).toBe(2419200);
    expect(bay.maxOrders).toBe(8192);
    expect(bay.subjectBytesLimit).toBe(8192);
    expect(bay.historyBytesLimit).toBe(16384);
    expect(bay.errorVariantsCount).toBe(5);
    expect(bay.neverTouchesHullTitleOrCustody).toBe(true);
    expect(bay.catalogLabelsConferNoAuthority).toBe(true);
    expect(bay.rules).toHaveLength(3);
    expect(bay.checkBayCommand).toBe("+bay ship");
    expect(bay.checkBayQuoteCommand).toBe("+bay/quote ship");
    expect(bay.checkCreditCommand).toBe("+credit");

    // 2. Closed Original Personal Purchase Economic Preparation
    const mpu = buildEconomyManagedOriginalPurchaseRulesAdvisor({});
    expect(mpu.status).toBe("economy_managed_original_purchase_rules_ready");
    expect(mpu.namespace).toBe("market.mind.purchase.v1");
    expect(mpu.closedPurchaseNamespacesCount).toBe(3);
    expect(mpu.maxPayouts).toBe(3);
    expect(mpu.maxQuoteLifetimeSecs).toBe(600);
    expect(mpu.admittedActionVersionsCount).toBe(2);
    expect(mpu.strictlyAscendingPayoutAccountsExcludingPayer).toBe(true);
    expect(mpu.nonDeserializableSourceFreeRequest).toBe(true);
    expect(mpu.payoutSumMustMatchExactPriceIncludingSeller).toBe(true);
    expect(mpu.rules).toHaveLength(3);
    expect(mpu.checkMindsCommand).toBe("+minds");
    expect(mpu.checkMarketCommand).toBe("+market");
    expect(mpu.checkCreditCommand).toBe("+credit");
  });

  it("Wave ZA: exposes Personal Seller Standing Orders/Private Offers and Live Journal-Backed Unit Authority rules", () => {
    // 1. Personal Seller Asks, Escrowed Bids & Private Offer Rules
    const sel = buildMarketPersonalSellerStandingRulesAdvisor({});
    expect(sel.status).toBe("market_personal_seller_standing_rules_ready");
    expect(sel.personalListingTtlSecs).toBe(1209600);
    expect(sel.maxListingsPerSeller).toBe(32);
    expect(sel.maxStoreListings).toBe(1024);
    expect(sel.maxQuantity).toBe(100000);
    expect(sel.personalListingModesCount).toBe(3);
    expect(sel.tradesWhileSellerAwayViaStandingAcceptance).toBe(true);
    expect(sel.bulkBidsReceiveIntoVaultNeverHold).toBe(true);
    expect(sel.privateOffersRefusedToNonCounterparty).toBe(true);
    expect(sel.rules).toHaveLength(3);
    expect(sel.checkMarketCommand).toBe("+market");
    expect(sel.checkCreditCommand).toBe("+credit");
    expect(sel.checkShipCommand).toBe("+ship");

    // 2. Live Journal-Backed Unit Authority & Bay Hull Title Standing
    const uau = buildEconomyUnitAuthorityFactsRulesAdvisor({});
    expect(uau.status).toBe("economy_unit_authority_facts_rules_ready");
    expect(uau.bayGrantCapability).toBe("unit.maintain_refit");
    expect(uau.independentAxesCount).toBe(4);
    expect(uau.zeroAuthorityFactsCachedBetweenEvaluations).toBe(true);
    expect(uau.bayHullTitleMustBeActiveUnfrozenUnstolenUnencumbered).toBe(true);
    expect(uau.equipmentLeaseRecomputesConsentHashAndEncumbrance).toBe(true);
    expect(uau.systemIssuerDeniedAsOperationalActor).toBe(true);
    expect(uau.rules).toHaveLength(3);
    expect(uau.checkShipCommand).toBe("+ship");
    expect(uau.checkBayCommand).toBe("+bay ship");
    expect(uau.checkCoopCommand).toBe("+coop");
  });

  it("Wave ZB: exposes Declared Cadence Clocks and Dual-Arm Mind License Holder/Treasury Payer Scope rules", () => {
    // 1. Declared Cadence Clocks, Generation Fencing & Boot Reconciliation
    const dcl = buildEconomyDeclaredCadenceRulesAdvisor({});
    expect(dcl.status).toBe("economy_declared_cadence_rules_ready");
    expect(dcl.clockIdPrefix).toBe("cadence.");
    expect(dcl.clockFailureModesCount).toBe(3);
    expect(dcl.runtimeCreatedCadencesStayLegacy).toBe(true);
    expect(dcl.generationCheckedNeverRevision).toBe(true);
    expect(dcl.bootAdoptionNeverSilentlyRewritesRunningClock).toBe(true);
    expect(dcl.missingClockReturnsUnavailableNeverZero).toBe(true);
    expect(dcl.rules).toHaveLength(3);
    expect(dcl.checkCreditCommand).toBe("+credit");
    expect(dcl.checkCoopCommand).toBe("+coop");
    expect(dcl.checkMarketCommand).toBe("+market");

    // 2. Dual-Arm Mind License Holder & Organization Treasury Payer Scope
    const hld = buildEconomyMindHolderScopeRulesAdvisor({});
    expect(hld.status).toBe("economy_mind_holder_scope_rules_ready");
    expect(hld.holderArmsCount).toBe(2);
    expect(hld.orgActorCapability).toBe("roll.holder.org");
    expect(hld.keyPrefixWidthDigits).toBe(20);
    expect(hld.characterSerializesAsBareNumberZeroMigration).toBe(true);
    expect(hld.organizationHolderRequiresNonZeroActingCharacter).toBe(true);
    expect(hld.payerScopeMatchesPersonalUnscopedOrOrgActiveTreasury).toBe(true);
    expect(hld.rules).toHaveLength(3);
    expect(hld.checkMindsCommand).toBe("+minds");
    expect(hld.checkCoopCommand).toBe("+coop");
    expect(hld.checkCreditCommand).toBe("+credit");
  });

  it("Wave ZC: exposes Economy Journal Checkpoints/Drift Freeze and Indivisible Parts/Lot Hold rules", () => {
    // 1. Economy Journal Checkpoints, Bloom Parts & Write-Time Drift Freeze
    const chk = buildEconomyCheckpointDriftRulesAdvisor({});
    expect(chk.status).toBe("economy_checkpoint_drift_rules_ready");
    expect(chk.checkpointFormat).toBe(4);
    expect(chk.checkpointHashDomain).toBe("rustmush.economy.checkpoint.v1");
    expect(chk.maxPartRows).toBe(25000);
    expect(chk.defaultCheckpointEveryEntries).toBe(10000);
    expect(chk.checkpointIsNeverAuthorityInvalidReplaysWholeJournal).toBe(true);
    expect(chk.writtenPartsFirstHeadLastWithOrphanGc).toBe(true);
    expect(chk.writeTimeShadowDriftFreezesEconomy).toBe(true);
    expect(chk.rules).toHaveLength(3);
    expect(chk.checkCreditCommand).toBe("+credit");
    expect(chk.checkMarketCommand).toBe("+market");
    expect(chk.checkCoopCommand).toBe("+coop");

    // 2. Indivisible Parts & Exclusive Exact-Lot Hold Custody
    const lhd = buildInventoryIndivisibleLotHoldRulesAdvisor({});
    expect(lhd.status).toBe("inventory_indivisible_lot_hold_rules_ready");
    expect(lhd.maxHolderBytes).toBe(96);
    expect(lhd.refusedDivisibleOpsCount).toBe(3);
    expect(lhd.exclusiveHolderOpsCount).toBe(3);
    expect(lhd.maxHoldersPerLot).toBe(1);
    expect(lhd.ordinaryLotVerbsRefuseHeldLotWithExactInput).toBe(true);
    expect(lhd.relocateHeldPreservesExactLotIdForBuyer).toBe(true);
    expect(lhd.rules).toHaveLength(3);
    expect(lhd.checkBayCommand).toBe("+bay ship");
    expect(lhd.checkMarketCommand).toBe("+market");
    expect(lhd.checkShipCommand).toBe("+ship");
  });

  it("Wave ZD: exposes Industry Composition Seams/Block Tenure Acts and Prepared Industry Provider rules", () => {
    // 1. Industry Composition Seams & Block Tenure Acts
    const sea = buildIndustryCompositionSeamsRulesAdvisor({});
    expect(sea.status).toBe("industry_composition_seams_rules_ready");
    expect(sea.compositionSeamsCount).toBe(4);
    expect(sea.maxTenureClaimsPerBlock).toBe(4);
    expect(sea.maxTenureSummaryBytes).toBe(200);
    expect(sea.maxTenureGameBytes).toBe(1024);
    expect(sea.receiptMaxBytes).toBe(96);
    expect(sea.unwiredSeamsFailClosedOrNoOp).toBe(true);
    expect(sea.handleCellCarriesCapabilityNeverAuthority).toBe(true);
    expect(sea.systemOpeningReserveStaysStaffOnly).toBe(true);
    expect(sea.rules).toHaveLength(3);
    expect(sea.checkSurveyCommand).toBe("+survey");
    expect(sea.checkWorksCommand).toBe("+works");
    expect(sea.checkChartCommand).toBe("+chart");

    // 2. Prepared Industry Provider & Fog-of-War Choice Bounds
    const prv = buildIndustryPreparedProviderRulesAdvisor({});
    expect(prv.status).toBe("industry_prepared_provider_rules_ready");
    expect(prv.actionVerbsCount).toBe(16);
    expect(prv.outcomeSchemaId).toBe("industry_result");
    expect(prv.maxDepositChoices).toBe(64);
    expect(prv.maxContestEncumbrances).toBe(256);
    expect(prv.maxCommodityBytes).toBe(64);
    expect(prv.maxWoOfferFacilities).toBe(16);
    expect(prv.maxWoOfferEndpoints).toBe(16);
    expect(prv.maxWoOfferAccounts).toBe(16);
    expect(prv.maxOfferedRecipes).toBe(96);
    expect(prv.maxWoOfferBookBytes).toBe(16384);
    expect(prv.maxCurveBytes).toBe(256);
    expect(prv.liveOfferRegenerationEnforcesFogAndLegality).toBe(true);
    expect(prv.deterministicYieldCurveZeroAmbientRng).toBe(true);
    expect(prv.checkedRevisionsReverifiedBeforeWrite).toBe(true);
    expect(prv.rules).toHaveLength(3);
    expect(prv.checkWorksCommand).toBe("+works");
    expect(prv.checkSurveyCommand).toBe("+survey");
    expect(prv.checkYardCommand).toBe("+yard");
  });

  it("Wave ZE: exposes Core-Integration Input Custody and Scalable Idempotency Bloom Filter rules", () => {
    // 1. Exact Core-Integration Physical Input Custody
    const cin = buildInventoryCoreInputCustodyRulesAdvisor({});
    expect(cin.status).toBe("inventory_core_input_custody_rules_ready");
    expect(cin.pinnedIndustryActionsCount).toBe(3);
    expect(cin.maxOperations).toBe(8192);
    expect(cin.maxOperationBytes).toBe(12288);
    expect(cin.maxEnvelopeBytes).toBe(16384);
    expect(cin.errorVariantsCount).toBe(4);
    expect(cin.stackedLotHoldLayersCount).toBe(3);
    expect(cin.inventoryProvesQuantityIdentityHistoryNotCertOrPayment).toBe(true);
    expect(cin.ordinaryQuantityDelegatesNeverAcquireCoreInputs).toBe(true);
    expect(cin.rules).toHaveLength(3);
    expect(cin.checkCoreCommand).toBe("+core");
    expect(cin.checkWorksCommand).toBe("+works");
    expect(cin.checkShipCommand).toBe("+ship");

    // 2. Scalable Idempotency Bloom Filter
    const blm = buildEconomyIdempotencyBloomRulesAdvisor({});
    expect(blm.status).toBe("economy_idempotency_bloom_rules_ready");
    expect(blm.bitsPerKey).toBe(20);
    expect(blm.hashesPerLookup).toBe(14);
    expect(blm.firstSliceCapacity).toBe(65536);
    expect(blm.bloomFormat).toBe(1);
    expect(blm.negativeGuaranteesKeyNeverPosted).toBe(true);
    expect(blm.slicesDoubleWithoutRebuildOrDeletion).toBe(true);
    expect(blm.deterministicCrossMachineDoubleHashing).toBe(true);
    expect(blm.rules).toHaveLength(3);
    expect(blm.checkCreditCommand).toBe("+credit");
    expect(blm.checkMarketCommand).toBe("+market");
    expect(blm.checkCoopCommand).toBe("+coop");
  });

  it("Wave ZF: exposes Economy Config Limits and Post-Commit Event Observer rules", () => {
    // 1. Economy Config Caps & Declared Cadence Stanzas
    const cfg = buildEconomyConfigLimitsRulesAdvisor({});
    expect(cfg.status).toBe("economy_config_limits_rules_ready");
    expect(cfg.defaultMintObligationCapMajor).toBe(50000);
    expect(cfg.maxDeclaredCadences).toBe(32);
    expect(cfg.maxCadenceNameBytes).toBe(32);
    expect(cfg.defaultCatchUp).toBe(3);
    expect(cfg.maxCatchUpCap).toBe(8);
    expect(cfg.declaredClockSourcesCount).toBe(2);
    expect(cfg.mintCapReadLiveAtEverySettlement).toBe(true);
    expect(cfg.wholeTableValidatedRefusesStartOnInvalidOr33rd).toBe(true);
    expect(cfg.rules).toHaveLength(3);
    expect(cfg.checkCreditCommand).toBe("+credit");
    expect(cfg.checkCoopCommand).toBe("+coop");
    expect(cfg.checkMarketCommand).toBe("+market");

    // 2. Post-Commit Economy Event Observer Seam
    const obs = buildEconomyEventObserverRulesAdvisor({});
    expect(obs.status).toBe("economy_event_observer_rules_ready");
    expect(obs.maxObserverDepth).toBe(4);
    expect(obs.eventsCarryIdsAndKindsOnlyNoAmountsOrCause).toBe(true);
    expect(obs.emittedPostCommitAfterDurableAckGate).toBe(true);
    expect(obs.observerTableFrozenAtWiring).toBe(true);
    expect(obs.dropGuardRestoresDepthCounterEvenOnPanic).toBe(true);
    expect(obs.depthCapDropOpensDedupedLevel2Page).toBe(true);
    expect(obs.rules).toHaveLength(3);
    expect(obs.checkCreditCommand).toBe("+credit");
    expect(obs.checkMarketCommand).toBe("+market");
    expect(obs.checkCoopCommand).toBe("+coop");
  });

  it("Wave ZG: exposes Economy Journal Fold/Shadow and Directional Boot Replay rules", () => {
    // 1. Economy Journal Fold & Title-Lineage Shadow
    const fld = buildEconomyJournalFoldRulesAdvisor({});
    expect(fld.status).toBe("economy_journal_fold_rules_ready");
    expect(fld.titleChangingEffectKindsCount).toBe(2);
    expect(fld.boxedBootAuditFamiliesCount).toBe(2);
    expect(fld.bootAndLiveStoreShareOneFoldFunction).toBe(true);
    expect(fld.writeTimeShadowDriftCheckedBeforeCheckpoint).toBe(true);
    expect(fld.oldCheckpointsOmitSparseProofsRequiringFullReplayForCommerce).toBe(true);
    expect(fld.rules).toHaveLength(3);
    expect(fld.checkCreditCommand).toBe("+credit");
    expect(fld.checkMarketCommand).toBe("+market");
    expect(fld.checkCoopCommand).toBe("+coop");

    // 2. Directional Journal Boot Replay & Durable Freeze Floors
    const bot = buildEconomyBootReplayRulesAdvisor({});
    expect(bot.status).toBe("economy_boot_replay_rules_ready");
    expect(bot.bootExtraReconciliationPassesCount).toBe(4);
    expect(bot.laggingProjectionSilentlyReDerivedToJournalHead).toBe(true);
    expect(bot.driftAheadOrConservationBreakLatchesDurableFreeze).toBe(true);
    expect(bot.missingAssetDocRebuildsFrozenUnjournaledDocNotLoaded).toBe(true);
    expect(bot.custodyNoneWarnsNeverFreezesSomeFalseFreezes).toBe(true);
    expect(bot.metaPersistedEveryBootForDurableFreezeAndAllocatorFloors).toBe(true);
    expect(bot.rules).toHaveLength(3);
    expect(bot.checkCreditCommand).toBe("+credit");
    expect(bot.checkCoopCommand).toBe("+coop");
    expect(bot.checkMarketCommand).toBe("+market");
  });

  it("Wave ZH: exposes Economy Live Contract Seam and Tactics Movement Custody Reader rules", () => {
    // 1. Live Contract Escrow & Sealer Standing Seam
    const clv = buildEconomyLiveContractSeamRulesAdvisor({});
    expect(clv.status).toBe("economy_live_contract_seam_rules_ready");
    expect(clv.terminalKeyPrefixesCount).toBe(3);
    expect(clv.standingNamedRolesCount).toBe(4);
    expect(clv.debitAuthorityProvedIndependentlyOfAcceptRight).toBe(true);
    expect(clv.escrowBelongsToContractSystemBeneficiaryContractAuthOnly).toBe(true);
    expect(clv.planLandsBeforeStateChangeWithPendingTerminalRecovery).toBe(true);
    expect(clv.unviewableAndNonexistentRenderIdenticalNoSuchContract).toBe(true);
    expect(clv.rules).toHaveLength(3);
    expect(clv.checkCreditCommand).toBe("+credit");
    expect(clv.checkCoopCommand).toBe("+coop");
    expect(clv.checkMarketCommand).toBe("+market");

    // 2. Tactics Movement Custody Read Service
    const mvc = buildTacticsMovementCustodyReaderRulesAdvisor({});
    expect(mvc.status).toBe("tactics_movement_custody_reader_rules_ready");
    expect(mvc.allowedCallerOwnerId).toBe("sim");
    expect(mvc.digestDomain).toBe("tactics.movement.custody_preimage.v1");
    expect(mvc.maxSingleTextFieldBytes).toBe(1024);
    expect(mvc.totalTextBudgetBytes).toBe(65536);
    expect(mvc.factFlagsCount).toBe(4);
    expect(mvc.opaqueUnitCellsAndHistoryNeverLeaveService).toBe(true);
    expect(mvc.activeUnitRecordMismatchMarksHeldRecordFailClosed).toBe(true);
    expect(mvc.rules).toHaveLength(3);
    expect(mvc.checkShipCommand).toBe("+ship");
    expect(mvc.checkChartCommand).toBe("+chart");
    expect(mvc.checkBayCommand).toBe("+bay ship");
  });

  it("Wave ZI: exposes House Mind Purchase Protocol and Original Mind Trade Source-Form rules", () => {
    // 1. House Mind Purchase Closed Action Protocol
    const mhp = buildMarketMindHouseProtocolRulesAdvisor({});
    expect(mhp.status).toBe("market_mind_house_protocol_rules_ready");
    expect(mhp.protocolVersionsCount).toBe(2);
    expect(mhp.closedTransitionsCount).toBe(3);
    expect(mhp.contentDomainsCount).toBe(6);
    expect(mhp.manifestOwner).toBe("tacsim");
    expect(mhp.manifestKind).toBe("registry_manifest");
    expect(mhp.manifestId).toBe("combat");
    expect(mhp.manifestVersion).toBe(1);
    expect(mhp.dataRefsConferZeroParticipantGrant).toBe(true);
    expect(mhp.rules).toHaveLength(3);
    expect(mhp.checkMindsCommand).toBe("+minds");
    expect(mhp.checkMarketCommand).toBe("+market");
    expect(mhp.checkCreditCommand).toBe("+credit");

    // 2. Original Mind Trade Consent Protocol & Source Forms
    const mtp = buildMarketOriginalMindTradeProtocolRulesAdvisor({});
    expect(mtp.status).toBe("market_original_mind_trade_protocol_rules_ready");
    expect(mtp.protocolVersionsCount).toBe(2);
    expect(mtp.sourceFormVariantsCount).toBe(3);
    expect(mtp.contentDomainsPerVersionCount).toBe(3);
    expect(mtp.consentIdentityNeverConfersSourceAccessCapability).toBe(true);
    expect(mtp.v2SourceFormMapsExactlyToSignedPaidForm).toBe(true);
    expect(mtp.rules).toHaveLength(3);
    expect(mtp.checkMindsCommand).toBe("+minds");
    expect(mtp.checkMarketCommand).toBe("+market");
    expect(mtp.checkCoopCommand).toBe("+coop");
  });

  it("Wave ZJ: exposes Campaign Operation Bond and Formation Hierarchy rules", () => {
    // 1. Funded Campaign Operation Bond & Transient Retry Rules
    const bnd = buildCampaignOperationBondRulesAdvisor({});
    expect(bnd.status).toBe("campaign_operation_bond_rules_ready");
    expect(bnd.bondPurposeNamespace).toBe("campaign.operation");
    expect(bnd.placementKeyPrefix).toBe("campaign.op.bond");
    expect(bnd.settlementKeyPrefix).toBe("campaign.resolve");
    expect(bnd.transientWaitErrorsCount).toBe(3);
    expect(bnd.zeroMintPathUsesLiveHoldAmountOnly).toBe(true);
    expect(bnd.insufficientAvailableLeavesOperationDeclared).toBe(true);
    expect(bnd.liveHoldFoundByPurposeNotStoredId).toBe(true);
    expect(bnd.rules).toHaveLength(3);
    expect(bnd.checkCreditCommand).toBe("+credit");
    expect(bnd.checkCoopCommand).toBe("+coop");
    expect(bnd.checkPlansCommand).toBe("+sortie/plans");

    // 2. Persistent Formations & Operation Task-Force Overlay
    const frm = buildCampaignFormationHierarchyRulesAdvisor({});
    expect(frm.status).toBe("campaign_formation_hierarchy_rules_ready");
    expect(frm.maxFormationDepth).toBe(5);
    expect(frm.maxFormationMembers).toBe(64);
    expect(frm.maxCommandRoles).toBe(16);
    expect(frm.maxAllowedCategories).toBe(32);
    expect(frm.maxFormationsPerOperation).toBe(32);
    expect(frm.strictnessScopesCount).toBe(3);
    expect(frm.understrengthFormationMayAlwaysDeploy).toBe(true);
    expect(frm.taskForceAttachmentPreservesAdminParentage).toBe(true);
    expect(frm.rules).toHaveLength(3);
    expect(frm.checkCoopCommand).toBe("+coop");
    expect(frm.checkCrewCommand).toBe("+sortie/crew");
    expect(frm.checkPlansCommand).toBe("+sortie/plans");
  });

  it("Wave ZK: exposes Campaign Terminal Settlement and Funded Loaner Recovery Pool rules", () => {
    // 1. Campaign Terminal Settlement & Canon Fan-Out
    const set = buildCampaignTerminalSettlementRulesAdvisor({});
    expect(set.status).toBe("campaign_terminal_settlement_rules_ready");
    expect(set.settlementConsumersCount).toBe(5);
    expect(set.canonResolutionKindsCount).toBe(3);
    expect(set.maxSideContractScan).toBe(256);
    expect(set.requiredConsumerSetFrozenOnceAtResolving).toBe(true);
    expect(set.abandonedAndFailedNeverAttestContractsOrFlipFronts).toBe(true);
    expect(set.covertVisibilityMapsToSecretCanonScope).toBe(true);
    expect(set.rules).toHaveLength(3);
    expect(set.checkCoopCommand).toBe("+coop");
    expect(set.checkCreditCommand).toBe("+credit");
    expect(set.checkPlansCommand).toBe("+sortie/plans");

    // 2. Funded Loaner Recovery Pool & Cooldown Caps
    const rec = buildCampaignRecoveryPoolRulesAdvisor({});
    expect(rec.status).toBe("campaign_recovery_pool_rules_ready");
    expect(rec.maxRecoveryQueue).toBe(256);
    expect(rec.maxApplicationsPerPrincipal).toBe(1);
    expect(rec.maxRecoveryLossVisit).toBe(64);
    expect(rec.maxCompensatedWrecks).toBe(1024);
    expect(rec.maxRecoveryPerFire).toBe(8);
    expect(rec.maxRetainedRecoveryRecords).toBe(64);
    expect(rec.recoveryAcceptTtlSecs).toBe(2419200);
    expect(rec.recoveryCooldownSecs).toBe(1209600);
    expect(rec.fundedNeverMintsQueuesAndPagesOnPoolExhaustion).toBe(true);
    expect(rec.lowestObjIdOperationalHullDeterministicSelection).toBe(true);
    expect(rec.rules).toHaveLength(3);
    expect(rec.checkShipCommand).toBe("+ship");
    expect(rec.checkCreditCommand).toBe("+credit");
    expect(rec.checkSalvageCommand).toBe("+salvage");
  });

  it("Wave ZL: exposes Campaign Proxy Seat/Muster and Operation Terms Consent Hash rules", () => {
    // 1. Proxy Seat Consent Grants, Crew & Muster Ring
    const sea = buildCampaignProxySeatMusterRulesAdvisor({});
    expect(sea.status).toBe("campaign_proxy_seat_muster_rules_ready");
    expect(sea.consentDomain).toBe("campaign.seat.v1");
    expect(sea.maxSeatOffersPerOperation).toBe(32);
    expect(sea.seatOfferTtlSecs).toBe(604800);
    expect(sea.maxCrewNamed).toBe(16);
    expect(sea.maxSeatChannels).toBe(32);
    expect(sea.maxMusterSlots).toBe(64);
    expect(sea.maxSeatLabelBytes).toBe(240);
    expect(sea.maxRetainedMusters).toBe(8);
    expect(sea.proxySeatIsConsentGrantNeverEconomyContract).toBe(true);
    expect(sea.driverTokenDerivedFromSeatCoordsNeverAccount).toBe(true);
    expect(sea.rules).toHaveLength(3);
    expect(sea.checkCrewCommand).toBe("+sortie/crew");
    expect(sea.checkPlansCommand).toBe("+sortie/plans");
    expect(sea.checkCoopCommand).toBe("+coop");

    // 2. Domain-Separated Operation Terms Consent Hash
    const trm = buildCampaignOperationTermsHashRulesAdvisor({});
    expect(trm.status).toBe("campaign_operation_terms_hash_rules_ready");
    expect(trm.consentDigestBytes).toBe(32);
    expect(trm.domainSeparatedSpacesCount).toBe(3);
    expect(trm.bondHoldIdExcludedSoActivationFreezesHashCleanly).toBe(true);
    expect(trm.defendersSortedDedupedByPrincipalKeySidesStayOrdered).toBe(true);
    expect(trm.rosterEditsNeverMutateFrozenTermsHash).toBe(true);
    expect(trm.rules).toHaveLength(3);
    expect(trm.checkPlansCommand).toBe("+sortie/plans");
    expect(trm.checkCoopCommand).toBe("+coop");
    expect(trm.checkCreditCommand).toBe("+credit");
  });

  it("Wave ZM: exposes Housing Support Assessment and Tenancy Ladder anti-auto-eviction rules", () => {
    // 1. Best-Of Resident Housing Support Assessment
    const ass = buildHousingSupportAssessmentRulesAdvisor({});
    expect(ass.status).toBe("housing_support_assessment_rules_ready");
    expect(ass.unknownGracePeriods).toBe(1);
    expect(ass.planMaxAgePeriods).toBe(2);
    expect(ass.assessmentStatesCount).toBe(4);
    expect(ass.tierScalarMax).toBe(5);
    expect(ass.bestOfResidentRulePreventsCoTenantDrag).toBe(true);
    expect(ass.strainedOneBandShortKeepsTenancyActive).toBe(true);
    expect(ass.staleOrFormerTenantPlanTreatedAsAbsentNeverFreePass).toBe(true);
    expect(ass.rules).toHaveLength(3);
    expect(ass.checkCreditCommand).toBe("+credit");
    expect(ass.checkCoopCommand).toBe("+coop");
    expect(ass.checkPassageCommand).toBe("+passage");

    // 2. Housing Tenancy Ladder & Anti-Auto-Eviction Rules
    const ten = buildHousingTenancyLadderRulesAdvisor({});
    expect(ten.status).toBe("housing_tenancy_ladder_rules_ready");
    expect(ten.gracePeriods).toBe(1);
    expect(ten.delinquentPeriods).toBe(2);
    expect(ten.windowRenotifyPeriods).toBe(1);
    expect(ten.maxWindowNotices).toBe(3);
    expect(ten.windowEscalateQuietPeriods).toBe(2);
    expect(ten.windowEscalatedRenotifyPeriods).toBe(7);
    expect(ten.relapseWindowPeriods).toBe(2);
    expect(ten.noAutomaticPathToEndedWithoutExplicitResolution).toBe(true);
    expect(ten.sharedLeaseRequiresLandlordAndEveryNamedTenantAccept).toBe(true);
    expect(ten.rules).toHaveLength(3);
    expect(ten.checkCreditCommand).toBe("+credit");
    expect(ten.checkCoopCommand).toBe("+coop");
    expect(ten.checkPassageCommand).toBe("+passage");
  });

  it("Wave ZN: exposes Housing Boot Quarantine and Propagation Relay Routing rules", () => {
    // 1. Housing Boot Quarantine & Automatic Rent Suspension
    const qrn = buildHousingQuarantineRulesAdvisor({});
    expect(qrn.status).toBe("housing_quarantine_rules_ready");
    expect(qrn.containerInvariantsCount).toBe(3);
    expect(qrn.maxQuarantinePages).toBe(16);
    expect(qrn.quarantineKeyPrefix).toBe("housing.corrupt:");
    expect(qrn.recomputedInMemoryNeverPersisted).toBe(true);
    expect(qrn.rentSynchronouslySuspendedDuringQuarantine).toBe(true);
    expect(qrn.noReleaseVerbOnlyInvariantRepairLiftsQuarantine).toBe(true);
    expect(qrn.rules).toHaveLength(3);
    expect(qrn.checkCreditCommand).toBe("+credit");
    expect(qrn.checkCoopCommand).toBe("+coop");
    expect(qrn.checkPassageCommand).toBe("+passage");

    // 2. Relay Stationary Routing, Leg Caps & FIFO Serialization
    const rtg = buildPropagationRelayRoutingRulesAdvisor({});
    expect(rtg.status).toBe("propagation_relay_routing_rules_ready");
    expect(rtg.stateKey).toBe("relay_transport");
    expect(rtg.maxPendingRoutes).toBe(128);
    expect(rtg.maxLinkQueue).toBe(64);
    expect(rtg.maxForwardings).toBe(4);
    expect(rtg.maxPhysicalLegs).toBe(8);
    expect(rtg.bytesPerUnit).toBe(128);
    expect(rtg.maxSerializationUnits).toBe(8);
    expect(rtg.unknownStrategicLagNeverAssumesZeroLag).toBe(true);
    expect(rtg.movingCarrierRemainsOneEndpointAcrossInteriorRooms).toBe(true);
    expect(rtg.rules).toHaveLength(3);
    expect(rtg.checkRelayPairCommand).toBe("+relaypair");
    expect(rtg.checkRelayFleetCommand).toBe("+relayfleet");
    expect(rtg.checkShipCommand).toBe("+ship");
  });

  it("Wave ZO: exposes Propagation Admission Pools and Org Authorization Engine rules", () => {
    // 1. Propagation Traffic Admission Pools & Control Reserve
    const adm = buildPropagationAdmissionPoolsRulesAdvisor({});
    expect(adm.status).toBe("propagation_admission_pools_rules_ready");
    expect(adm.producerPoolsCount).toBe(4);
    expect(adm.maxPrincipalPending).toBe(32);
    expect(adm.maxPrincipalControlPending).toBe(16);
    expect(adm.maxPrincipalEnvelopes).toBe(256);
    expect(adm.maxOrgEnvelopes).toBe(512);
    expect(adm.maxProducerPending).toBe(48);
    expect(adm.maxExternalData).toBe(64);
    expect(adm.controlReserve).toBe(16);
    expect(adm.externalDataCannotConsumeTacticalOrControlReserve).toBe(true);
    expect(adm.sourceReservationChargedOnceThroughTerminalReceipt).toBe(true);
    expect(adm.rules).toHaveLength(3);
    expect(adm.checkRelayPairCommand).toBe("+relaypair");
    expect(adm.checkRelayFleetCommand).toBe("+relayfleet");
    expect(adm.checkCoopCommand).toBe("+coop");

    // 2. Org Default-Deny Authorization & Live Delegation Engine
    const aut = buildOrgAuthorizationEngineRulesAdvisor({});
    expect(aut.status).toBe("org_authorization_engine_rules_ready");
    expect(aut.denyReasonsCount).toBe(6);
    expect(aut.defaultDenyWithExplicitDenyAlwaysWinning).toBe(true);
    expect(aut.unresolvablePredicateSuppressesAllowAndSatisfiesDeny).toBe(true);
    expect(aut.delegationFullyReResolvesLiveSourceEveryCall).toBe(true);
    expect(aut.existenceRevealingDenialsCollapsedToNoAuthorityPublicly).toBe(true);
    expect(aut.inactiveOrgOrRetiredScopeDeniesBeforeGrantsOrPolicies).toBe(true);
    expect(aut.rules).toHaveLength(3);
    expect(aut.checkCoopCommand).toBe("+coop");
    expect(aut.checkCreditCommand).toBe("+credit");
    expect(aut.checkCrewCommand).toBe("+sortie/crew");
  });

  it("Wave ZP: exposes Org Scope Tree/Visibility and Live Unit-Use/Mission Revision Validator rules", () => {
    // 1. Org Scope Tree, Membership Visibility & Lifecycle Records
    const rec = buildOrgScopeTreeRecordRulesAdvisor({});
    expect(rec.status).toBe("org_scope_tree_record_rules_ready");
    expect(rec.maxScopeDepth).toBe(8);
    expect(rec.maxScopesPerOrg).toBe(64);
    expect(rec.orgStatusStatesCount).toBe(4);
    expect(rec.membershipVisibilityLevelsCount).toBe(3);
    expect(rec.cosmeticTitlesNeverConferAuthority).toBe(true);
    expect(rec.subtreeFrozenComparesScopeCreatedRev).toBe(true);
    expect(rec.suspendedMembershipBlocksRoleGrantResolution).toBe(true);
    expect(rec.rules).toHaveLength(3);
    expect(rec.checkCoopCommand).toBe("+coop");
    expect(rec.checkCreditCommand).toBe("+credit");
    expect(rec.checkCrewCommand).toBe("+sortie/crew");

    // 2. Live Unit-Use & Mission Grant Revision Validator
    const opr = buildOrgUnitAuthorityValidatorRulesAdvisor({});
    expect(opr.status).toBe("org_unit_authority_validator_rules_ready");
    expect(opr.unitUseRevisionKind).toBe("unit_use_authority_v1");
    expect(opr.missionLineageRevisionKind).toBe("mission_grant_lineage_v1");
    expect(opr.unitCapabilitiesCount).toBe(6);
    expect(opr.noStoredPermitsEvaluatedLivePerAction).toBe(true);
    expect(opr.checksExerciseNeverDelegationRights).toBe(true);
    expect(opr.missionLineageVerifiesTitleLoanDelegationAndPolicyBacking).toBe(true);
    expect(opr.rules).toHaveLength(3);
    expect(opr.checkCoopCommand).toBe("+coop");
    expect(opr.checkCrewCommand).toBe("+sortie/crew");
    expect(opr.checkBayCommand).toBe("+bay ship");
  });

  it("Wave ZQ: exposes Propagation Service Policy and Detachment Field Transport rules", () => {
    // 1. Relay Service Policy Classes, Sanctions & Window Bounds
    const svc = buildPropagationServicePolicyRulesAdvisor({});
    expect(svc.status).toBe("propagation_service_policy_rules_ready");
    expect(svc.serviceClassesCount).toBe(4);
    expect(svc.serviceStatesCount).toBe(3);
    expect(svc.maxRestrictions).toBe(256);
    expect(svc.maxGrants).toBe(256);
    expect(svc.maxReceipts).toBe(512);
    expect(svc.maxEvidence).toBe(64);
    expect(svc.maxAudit).toBe(128);
    expect(svc.bytesPerUnit).toBe(128);
    expect(svc.shortMessageBytes).toBe(1024);
    expect(svc.independentSanctionsComposeByGreatestSeverity).toBe(true);
    expect(svc.rules).toHaveLength(3);
    expect(svc.checkRelayPairCommand).toBe("+relaypair");
    expect(svc.checkRelayFleetCommand).toBe("+relayfleet");
    expect(svc.checkCoopCommand).toBe("+coop");

    // 2. Detachment Field Transport Handoff & Reply Cap
    const ftr = buildPropagationFieldTransportRulesAdvisor({});
    expect(ftr.status).toBe("propagation_field_transport_rules_ready");
    expect(ftr.participantId).toBe("detachment_transport");
    expect(ftr.schedulerId).toBe("propagation.delivery");
    expect(ftr.maxMessagesPerSend).toBe(6);
    expect(ftr.maxActorPendingFieldReplies).toBe(8);
    expect(ftr.replySuffixVariantsCount).toBe(2);
    expect(ftr.replyRequiresArrivedOriginalDeliveredOrAcknowledged).toBe(true);
    expect(ftr.acquiresNoContactOrUnitControlAuthority).toBe(true);
    expect(ftr.rules).toHaveLength(3);
    expect(ftr.checkPlansCommand).toBe("+sortie/plans");
    expect(ftr.checkCrewCommand).toBe("+sortie/crew");
    expect(ftr.checkRelayFleetCommand).toBe("+relayfleet");
  });

  it("Wave ZR: exposes Role-Trial Conduct Publication Bounds and Procurement Rating Score Tally rules", () => {
    // 1. Role-Trial Conduct Publication Bounds
    const cnd = buildRollConductTrialBoundsRulesAdvisor({});
    expect(cnd.status).toBe("roll_conduct_trial_bounds_rules_ready");
    expect(cnd.jobBytesLimit).toBe(8192);
    expect(cnd.executionBytesLimit).toBe(4096);
    expect(cnd.resultBytesLimit).toBe(4096);
    expect(cnd.maxTrials).toBe(4096);
    expect(cnd.maxResultArtifactBytes).toBe(262144);
    expect(cnd.repetitions).toBe(60);
    expect(cnd.maximumSimulationMs).toBe(120000);
    expect(cnd.wireRecordsCannotForgeConductTrialProof).toBe(true);
    expect(cnd.rules).toHaveLength(3);
    expect(cnd.checkMindsCommand).toBe("+minds");
    expect(cnd.checkMarketCommand).toBe("+market");
    expect(cnd.checkCoopCommand).toBe("+coop");

    // 2. Procurement Rating Score & Mergeable Page Tally
    const rtg = buildRollRatingScoreTallyRulesAdvisor({});
    expect(rtg.status).toBe("roll_rating_score_tally_rules_ready");
    expect(rtg.ratingClassesCount).toBe(3);
    expect(rtg.permilleScale).toBe(1000);
    expect(rtg.selectsLowestPassingClassZeroBudgetExceeded).toBe(true);
    expect(rtg.countsOnlyTrialCaseWinsComputedAtRankingTime).toBe(true);
    expect(rtg.orderIndependentMergeableAcrossDisjointOwnerPages).toBe(true);
    expect(rtg.rules).toHaveLength(3);
    expect(rtg.checkMindsCommand).toBe("+minds");
    expect(rtg.checkMarketCommand).toBe("+market");
    expect(rtg.checkCreditCommand).toBe("+credit");
  });

  it("Wave ZS: exposes Org Mission Role-Grant Authority and Authored Paid-Mind Fork Quota rules", () => {
    // 1. Org Mission Role-Grant Authority & Roster Bounds
    const mis = buildOrgMissionAuthorityBoundsRulesAdvisor({});
    expect(mis.status).toBe("org_mission_authority_bounds_rules_ready");
    expect(mis.maxMissionUnits).toBe(6);
    expect(mis.maxCrewChecks).toBe(6);
    expect(mis.exercisedCapability).toBe("CommandAssignedAi");
    expect(mis.roleGrantIsOrgRowNotAuthorityToken).toBe(true);
    expect(mis.leaderMustBeLiveMatchingPlayerOrNpcNonGoing).toBe(true);
    expect(mis.rules).toHaveLength(3);
    expect(mis.checkCoopCommand).toBe("+coop");
    expect(mis.checkCrewCommand).toBe("+sortie/crew");
    expect(mis.checkPlansCommand).toBe("+sortie/plans");

    // 2. Authored Paid-Mind Fork Quota & Personal Pin
    const frk = buildRollAuthoredForkQuotaRulesAdvisor({});
    expect(frk.status).toBe("roll_authored_fork_quota_rules_ready");
    expect(frk.actionId).toBe("fork_paid_mind");
    expect(frk.outcomeId).toBe("paid_mind_forked");
    expect(frk.maxDerivativeDraftsPerCharacter).toBe(64);
    expect(frk.countsBothActiveAndRetiredDrafts).toBe(true);
    expect(frk.originalPaidOpenParentOnly).toBe(true);
    expect(frk.personalPinEditingSeparate).toBe(true);
    expect(frk.rules).toHaveLength(3);
    expect(frk.checkMindsCommand).toBe("+minds");
    expect(frk.checkMarketCommand).toBe("+market");
    expect(frk.checkCreditCommand).toBe("+credit");
  });

  it("Wave ZT: exposes Gross-Based Proceeds Split and Filed-Revision Registry Recall Fence rules", () => {
    // 1. Gross-Based Proceeds Split & Ancestor Royalty Caps
    const prc = buildRollGrossProceedsSplitRulesAdvisor({});
    expect(prc.status).toBe("roll_gross_proceeds_split_rules_ready");
    expect(prc.maxParentCuts).toBe(3);
    expect(prc.maxParentPermille).toBe(300);
    expect(prc.maxExactPayees).toBe(6);
    expect(prc.permilleDenominator).toBe(1000);
    expect(prc.eachCutFlooredIndependentlyBeforeMerge).toBe(true);
    expect(prc.zeroGrossStillValidatesRateAndLineageLimits).toBe(true);
    expect(prc.rules).toHaveLength(3);
    expect(prc.checkMarketCommand).toBe("+market");
    expect(prc.checkCreditCommand).toBe("+credit");
    expect(prc.checkMindsCommand).toBe("+minds");

    // 2. Filed-Revision Registry Recall & Fence Recheck
    const rcl = buildRollRegistryRecallFenceRulesAdvisor({});
    expect(rcl.status).toBe("roll_registry_recall_fence_rules_ready");
    expect(rcl.recallCapability).toBe("roll.registry.recall");
    expect(rcl.requiredReason).toBe("RegistryReview");
    expect(rcl.sharedRatingAndCapturedSealsStayImmutable).toBe(true);
    expect(rcl.declaringCapabilityDoesNotGrantIt).toBe(true);
    expect(rcl.fenceRechecksLiveOrgAuthorityAtPrepare).toBe(true);
    expect(rcl.rules).toHaveLength(3);
    expect(rcl.checkMindsCommand).toBe("+minds");
    expect(rcl.checkCoopCommand).toBe("+coop");
    expect(rcl.checkMarketCommand).toBe("+market");
  });

  it("Wave ZU: exposes Fail-Closed Tenancy Access and Cross-Owner Dispatch Queue rules", () => {
    // 1. Fail-Closed Tenancy Access & Inspection Footing
    const acc = buildHousingAccessPredicateRulesAdvisor({});
    expect(acc.status).toBe("housing_access_predicate_rules_ready");
    expect(acc.accessFootingsCount).toBe(5);
    expect(acc.inspectionModesCount).toBe(2);
    expect(acc.noImpliedLandlordEntryTitleNeverAdmits).toBe(true);
    expect(acc.carryMirrorsEnterIdenticallyByConstruction).toBe(true);
    expect(acc.strictestCombinatorAlwaysFavorsRefused).toBe(true);
    expect(acc.rules).toHaveLength(3);
    expect(acc.checkCoopCommand).toBe("+coop");
    expect(acc.checkCreditCommand).toBe("+credit");
    expect(acc.checkMarketCommand).toBe("+market");

    // 2. Durable Cross-Owner Dispatch Queue & Reconciliation
    const dsp = buildPropagationDispatchQueueRulesAdvisor({});
    expect(dsp.status).toBe("propagation_dispatch_queue_rules_ready");
    expect(dsp.maxDispatches).toBe(256);
    expect(dsp.maxAcceptPerTick).toBe(16);
    expect(dsp.shortMessageBytes).toBe(1024);
    expect(dsp.maxContentBytes).toBe(66048);
    expect(dsp.maxDispatchKeyBytes).toBe(96);
    expect(dsp.withdrawalIsSourceDurableAcknowledgment).toBe(true);
    expect(dsp.rules).toHaveLength(3);
    expect(dsp.checkRelayPairCommand).toBe("+relaypair");
    expect(dsp.checkRelayFleetCommand).toBe("+relayfleet");
    expect(dsp.checkPlansCommand).toBe("+sortie/plans");
  });

  it("Wave ZV: exposes Compiled-Owner Operation Declare and Housing Obj.home Invariant rules", () => {
    // 1. Compiled-Owner Declare-and-Activate Operation Bond
    const dcl = buildCampaignCompiledDeclareRulesAdvisor({});
    expect(dcl.status).toBe("campaign_compiled_declare_rules_ready");
    expect(dcl.maxOperationsPerIssuer).toBe(32);
    expect(dcl.maxWorldOperations).toBe(512);
    expect(dcl.noticeMinDaysIc).toBe(28);
    expect(dcl.noticeMaxDaysIc).toBe(84);
    expect(dcl.minWindowSecs).toBe(1);
    expect(dcl.bornActivatedOnlyAfterBondPlaced).toBe(true);
    expect(dcl.allocatorPersistedAndNeverReissuedOnRefusal).toBe(true);
    expect(dcl.rules).toHaveLength(3);
    expect(dcl.checkPlansCommand).toBe("+sortie/plans");
    expect(dcl.checkCoopCommand).toBe("+coop");
    expect(dcl.checkCreditCommand).toBe("+credit");

    // 2. Housing Obj.home 1:1 Tenancy Invariant & Dispersal
    const hom = buildHousingHomeInvariantRulesAdvisor({});
    expect(hom.status).toBe("housing_home_invariant_rules_ready");
    expect(hom.enclosingRoomOutcomesCount).toBe(3);
    expect(hom.guestsNeverHomedOnActivate).toBe(true);
    expect(hom.outsideHomeCarveOutPreservesSecondLease).toBe(true);
    expect(hom.cycleOrDepthOverflowFailsClosedToAnchorForClear).toBe(true);
    expect(hom.rules).toHaveLength(3);
    expect(hom.checkCoopCommand).toBe("+coop");
    expect(hom.checkCreditCommand).toBe("+credit");
    expect(hom.checkShipCommand).toBe("+ship");
  });

  it("Wave ZW: exposes Housing Exact Lease Mirror and Campaign Seat Audit Muster rules", () => {
    // 1. Housing Exact-Mode Lease Mirror & Pending Obligation
    const ecn = buildHousingExactLeaseMirrorRulesAdvisor({});
    expect(ecn.status).toBe("housing_exact_lease_mirror_rules_ready");
    expect(ecn.bindEdgeKindsCount).toBe(2);
    expect(ecn.observedEconomyEventArmsCount).toBe(2);
    expect(ecn.housingMovesZeroMoneyEconomyOwnsRent).toBe(true);
    expect(ecn.pendingObligationSentinelUsesU64Max).toBe(true);
    expect(ecn.endingTenancyCancelsLeaseToPreventRentAfterEnd).toBe(true);
    expect(ecn.rules).toHaveLength(3);
    expect(ecn.checkCreditCommand).toBe("+credit");
    expect(ecn.checkCoopCommand).toBe("+coop");
    expect(ecn.checkMarketCommand).toBe("+market");

    // 2. Campaign Seat-Audit Attribution & Privacy-Safe Muster
    const aud = buildCampaignSeatAuditMusterRulesAdvisor({});
    expect(aud.status).toBe("campaign_seat_audit_muster_rules_ready");
    expect(aud.maxMusterSlots).toBe(64);
    expect(aud.auditVerdictsCount).toBe(3);
    expect(aud.unwiredAuditHolderFailsClosed).toBe(true);
    expect(aud.opaqueTokensNeverLeakAccountIdsToWorld).toBe(true);
    expect(aud.musterReadsNoContactStateOrUnitPositions).toBe(true);
    expect(aud.rules).toHaveLength(3);
    expect(aud.checkCrewCommand).toBe("+sortie/crew");
    expect(aud.checkPlansCommand).toBe("+sortie/plans");
    expect(aud.checkCoopCommand).toBe("+coop");
  });

  it("Wave ZX: exposes Per-License Seal Mark Ring and Owner Qualification Fence rules", () => {
    // 1. Per-License Seal Mark Ring & Ungoverned Evidence Retention
    const slm = buildRollSealMarkRingRulesAdvisor({});
    expect(slm.status).toBe("roll_seal_mark_ring_rules_ready");
    expect(slm.maxMarksPerLicense).toBe(64);
    expect(slm.maxRingBytes).toBe(16384);
    expect(slm.maxSortieBytes).toBe(64);
    expect(slm.sealMarkCapability).toBe("roll.registry.seal_mark");
    expect(slm.writerActionId).toBe("record_licence_seal_mark");
    expect(slm.evictsOldestGovernedBeforeAnyUngovernedMark).toBe(true);
    expect(slm.unifiedAttestationWindowMatchesUnattestableFact).toBe(true);
    expect(slm.rules).toHaveLength(3);
    expect(slm.checkMindsCommand).toBe("+minds");
    expect(slm.checkShipCommand).toBe("+ship");
    expect(slm.checkCoopCommand).toBe("+coop");

    // 2. Dependent Owner Qualification Replacement & Title Fence
    const qlf = buildRollOwnerQualificationFenceRulesAdvisor({});
    expect(qlf.status).toBe("roll_owner_qualification_fence_rules_ready");
    expect(qlf.originalRootAnchorsCount).toBe(2);
    expect(qlf.preservesSourceAncestryAcquisitionAndPaidGrants).toBe(true);
    expect(qlf.titleChecksRequireActiveUnfrozenUnstolenEconomyAsset).toBe(true);
    expect(qlf.qualificationFenceRechecksTitleRevisionAndParentFreshness).toBe(true);
    expect(qlf.rules).toHaveLength(3);
    expect(qlf.checkMindsCommand).toBe("+minds");
    expect(qlf.checkCreditCommand).toBe("+credit");
    expect(qlf.checkCoopCommand).toBe("+coop");
  });

  it("Wave ZY: exposes IC Mind Claims Hull Authority and Author Withdrawal Fence rules", () => {
    // 1. IC Mind Claims History & Three-Arm Hull Authority
    const icc = buildRollIcClaimsHullAuthorityRulesAdvisor({});
    expect(icc.status).toBe("roll_ic_claims_hull_authority_rules_ready");
    expect(icc.maxOpenIcClaims).toBe(1024);
    expect(icc.maxIcClaimHistory).toBe(8192);
    expect(icc.hullAuthorityArmsCount).toBe(3);
    expect(icc.hullRefusalArmsCount).toBe(3);
    expect(icc.staffAndAssignmentNeverSubstituteForHullAuthority).toBe(true);
    expect(icc.closeReadsNoAuthorityAndKeepsOpenClaimsIntact).toBe(true);
    expect(icc.rules).toHaveLength(3);
    expect(icc.checkShipCommand).toBe("+ship");
    expect(icc.checkMindsCommand).toBe("+minds");
    expect(icc.checkCoopCommand).toBe("+coop");

    // 2. Personal Author Metadata Withdrawal & Title Fence
    const wdr = buildRollAuthorWithdrawalFenceRulesAdvisor({});
    expect(wdr.status).toBe("roll_author_withdrawal_fence_rules_ready");
    expect(wdr.actionId).toBe("withdraw_authored_mind");
    expect(wdr.outcomeId).toBe("authored_mind_withdrawn");
    expect(wdr.protocolId).toBe("personal_author_withdrawal_v1");
    expect(wdr.hasZeroRecallOrSourcePower).toBe(true);
    expect(wdr.excludesHousesAndNonAuthorCharterHolders).toBe(true);
    expect(wdr.withdrawalFenceRechecksEconomyReadinessAndTitleRevision).toBe(true);
    expect(wdr.rules).toHaveLength(3);
    expect(wdr.checkMindsCommand).toBe("+minds");
    expect(wdr.checkMarketCommand).toBe("+market");
    expect(wdr.checkCreditCommand).toBe("+credit");
  });

  it("Wave ZZ: exposes Registry Revocation Fence and Closed Roll Service Guards rules", () => {
    // 1. Registry License Term Revocation & Active/Grace Fence
    const rev = buildRollRegistryRevocationFenceRulesAdvisor({});
    expect(rev.status).toBe("roll_registry_revocation_fence_rules_ready");
    expect(rev.revocationCapability).toBe("roll.registry.revoke");
    expect(rev.requiredReason).toBe("RegistryReview");
    expect(rev.revocableTermPhasesCount).toBe(2);
    expect(rev.oldEvidenceAndCapturedSortiesStayImmutable).toBe(true);
    expect(rev.newTermRequiresNormalFreshAdmission).toBe(true);
    expect(rev.rules).toHaveLength(3);
    expect(rev.checkMindsCommand).toBe("+minds");
    expect(rev.checkCoopCommand).toBe("+coop");
    expect(rev.checkCreditCommand).toBe("+credit");

    // 2. Closed Roll Capability Guard Validator
    const svg = buildRollClosedServiceGuardsRulesAdvisor({});
    expect(svg.status).toBe("roll_closed_service_guards_rules_ready");
    expect(svg.guardKind).toBe("Capability");
    expect(svg.closedServiceBranchesCount).toBe(4);
    expect(svg.eachBranchAcceptsOnlyOwnRetainedOpaqueIntent).toBe(true);
    expect(svg.noExtensibleValidatorListOrGenericBypass).toBe(true);
    expect(svg.rules).toHaveLength(3);
    expect(svg.checkMindsCommand).toBe("+minds");
    expect(svg.checkMarketCommand).toBe("+market");
    expect(svg.checkCoopCommand).toBe("+coop");
  });

  it("Wave AAA: exposes Registry Inspection Capabilities and Dependent Parent Rights rules", () => {
    // 1. Registry Hull Inspection & Five Disjoint Capabilities
    const ins = buildRollRegistryInspectionCapabilitiesRulesAdvisor({});
    expect(ins.status).toBe("roll_registry_inspection_capabilities_rules_ready");
    expect(ins.distinctCapabilitiesCount).toBe(5);
    expect(ins.actionOwner).toBe("tacsim");
    expect(ins.inspectionFamily).toBe("roll_registry_inspections");
    expect(ins.claimFamily).toBe("roll_mind_claims");
    expect(ins.inspectionIsReadOnlyOneWriteNeverSeizesOrRevokes).toBe(true);
    expect(ins.noRegistryCapabilityImpliesAnyOther).toBe(true);
    expect(ins.rules).toHaveLength(3);
    expect(ins.checkShipCommand).toBe("+ship");
    expect(ins.checkMindsCommand).toBe("+minds");
    expect(ins.checkCoopCommand).toBe("+coop");

    // 2. Dependent Parent Rights & Bounded Child Windows
    const rgt = buildRollDependentParentRightsRulesAdvisor({});
    expect(rgt.status).toBe("roll_dependent_parent_rights_rules_ready");
    expect(rgt.parentOperationsCount).toBe(8);
    expect(rgt.parentRightsArmsCount).toBe(3);
    expect(rgt.existingPaidCustomerAccessSurvivesIssuerParentLoss).toBe(true);
    expect(rgt.childWindowBoundedByParentTermAndGraceEnds).toBe(true);
    expect(rgt.issuingDuringParentGraceNeverFabricatesActiveTerm).toBe(true);
    expect(rgt.rules).toHaveLength(3);
    expect(rgt.checkMindsCommand).toBe("+minds");
    expect(rgt.checkMarketCommand).toBe("+market");
    expect(rgt.checkCreditCommand).toBe("+credit");
  });

  it("Wave AAB: exposes Org Atomic Mutation Plan and Org Boot Polarity rules", () => {
    // 1. Org Atomic Mutation Plan & Optimistic Revision Guard
    const pln = buildOrgMutationPlanRulesAdvisor({});
    expect(pln.status).toBe("org_mutation_plan_rules_ready");
    expect(pln.mutationOpsCount).toBe(14);
    expect(pln.entityKeyKindsCount).toBe(6);
    expect(pln.orgErrorKindsCount).toBe(7);
    expect(pln.maxCharterBytes).toBe(4096);
    expect(pln.atomicCloneValidateThenApplyRefuseNotClamp).toBe(true);
    expect(pln.rootScopeCannotBeRetiredEver).toBe(true);
    expect(pln.rules).toHaveLength(3);
    expect(pln.checkCoopCommand).toBe("+coop");
    expect(pln.checkCreditCommand).toBe("+credit");
    expect(pln.checkMarketCommand).toBe("+market");

    // 2. Org Boot Effect-Based Polarity & Dead-Object Scrub
    const bot = buildOrgBootPolarityRulesAdvisor({});
    expect(bot.status).toBe("org_boot_polarity_rules_ready");
    expect(bot.containerPrefixesCount).toBe(2);
    expect(bot.leafPrefixesCount).toBe(5);
    expect(bot.corruptContainerFailsBootNeverOrphansLeaves).toBe(true);
    expect(bot.deadGrantorDropsDelegationOnBoot).toBe(true);
    expect(bot.allocatorFlooredPastMaxParsedIncludingOrphans).toBe(true);
    expect(bot.rules).toHaveLength(3);
    expect(bot.checkCoopCommand).toBe("+coop");
    expect(bot.checkCrewCommand).toBe("+sortie/crew");
    expect(bot.checkPlansCommand).toBe("+sortie/plans");
  });

  it("Wave AAC: exposes Housing Assess Pull-Tick and Campaign Operations Four-Arm Tick rules", () => {
    // 1. Housing Coarse Pull-Tick & Idle Short-Circuit
    const htk = buildHousingAssessTickRulesAdvisor({});
    expect(htk.status).toBe("housing_assess_tick_rules_ready");
    expect(htk.tickTag).toBe("housing.assess");
    expect(htk.tickPeriodSecs).toBe(30);
    expect(htk.maxVisitedPerFire).toBe(256);
    expect(htk.maxWorkedPerFire).toBe(128);
    expect(htk.oneAssessedPeriodMaxPerTenancyRegardlessOfDowntime).toBe(true);
    expect(htk.idleShortCircuitKeyedOnPopulationVersionAndCadences).toBe(true);
    expect(htk.rules).toHaveLength(3);
    expect(htk.checkCreditCommand).toBe("+credit");
    expect(htk.checkCoopCommand).toBe("+coop");
    expect(htk.checkMarketCommand).toBe("+market");

    // 2. Campaign Operations 15-Second Four-Arm Pull-Tick
    const ctk = buildCampaignOperationsTickRulesAdvisor({});
    expect(ctk.status).toBe("campaign_operations_tick_rules_ready");
    expect(ctk.tickTag).toBe("campaign.operations");
    expect(ctk.tickPeriodSecs).toBe(15);
    expect(ctk.maxVisitedPerFire).toBe(64);
    expect(ctk.maxWorkedPerFire).toBe(16);
    expect(ctk.maxSeatsPerFire).toBe(32);
    expect(ctk.independentPullArmsCount).toBe(4);
    expect(ctk.makesZeroAuthoritativeSubmissionsAvoidingCadenceCollisions).toBe(true);
    expect(ctk.rules).toHaveLength(3);
    expect(ctk.checkPlansCommand).toBe("+sortie/plans");
    expect(ctk.checkCrewCommand).toBe("+sortie/crew");
    expect(ctk.checkCoopCommand).toBe("+coop");
  });

  it("Wave AAD: exposes Campaign Defender Notice Push and Housing Offline Notice Queue rules", () => {
    // 1. Campaign Defender Notice Push & Rate-Limit Seam
    const cnt = buildCampaignDefenderNoticeRulesAdvisor({});
    expect(cnt.status).toBe("campaign_defender_notice_rules_ready");
    expect(cnt.maxNoticeRecipients).toBe(256);
    expect(cnt.maxNoticesPerIssuerWindow).toBe(32);
    expect(cnt.noticeWindowSecs).toBe(3600);
    expect(cnt.pushesOnceAndMarksNoticedInSameBatch).toBe(true);
    expect(cnt.covertOperationsPushNothingMatchingLens).toBe(true);
    expect(cnt.neverRevealsObjectiveStakesRosterOrBond).toBe(true);
    expect(cnt.rules).toHaveLength(3);
    expect(cnt.checkPlansCommand).toBe("+sortie/plans");
    expect(cnt.checkCoopCommand).toBe("+coop");
    expect(cnt.checkCrewCommand).toBe("+sortie/crew");

    // 2. Housing Offline Private Notice Queue & Reconnect Drain
    const hnt = buildHousingOfflineNoticeQueueRulesAdvisor({});
    expect(hnt.status).toBe("housing_offline_notice_queue_rules_ready");
    expect(hnt.maxPendingNoticesPerObject).toBe(32);
    expect(hnt.maxNoticeBytes).toBe(240);
    expect(hnt.deduplicatesIdenticalQueuedLines).toBe(true);
    expect(hnt.utf8CharBoundaryClamping).toBe(true);
    expect(hnt.deletesDocumentOnConnectedDeliveryLeavingZeroHusks).toBe(true);
    expect(hnt.rules).toHaveLength(3);
    expect(hnt.checkCreditCommand).toBe("+credit");
    expect(hnt.checkCoopCommand).toBe("+coop");
    expect(hnt.checkShipCommand).toBe("+ship");
  });

  it("Wave AAE: exposes Propagation Domain Passes and Private Dependent Filing Fence rules", () => {
    // 1. Propagation Domain Detection & Delivery Pass Bounds
    const pas = buildPropagationDomainPassesRulesAdvisor({});
    expect(pas.status).toBe("propagation_domain_passes_rules_ready");
    expect(pas.maxEnvelopesPerPass).toBe(64);
    expect(pas.maxObserversPerPass).toBe(32);
    expect(pas.maxSubjectsPerObserver).toBe(32);
    expect(pas.maxDetectionVisits).toBe(1024);
    expect(pas.maxReapPerPass).toBe(64);
    expect(pas.refreshAfterSecs).toBe(10);
    expect(pas.defaultSignature).toBe(12);
    expect(pas.excludesArenaCustodyUnitsAndPayloadFromReports).toBe(true);
    expect(pas.rules).toHaveLength(3);
    expect(pas.checkRelayFleetCommand).toBe("+relayfleet");
    expect(pas.checkRelayPairCommand).toBe("+relaypair");
    expect(pas.checkChartCommand).toBe("+chart");

    // 2. Private Dependent Mind Filing & Saved-Parent Fence
    const dpf = buildRollDependentFilingFenceRulesAdvisor({});
    expect(dpf.status).toBe("roll_dependent_filing_fence_rules_ready");
    expect(dpf.actionId).toBe("dependent_initial_filing");
    expect(dpf.ownerReadId).toBe("dependent_filing_parent");
    expect(dpf.permittedFormsCount).toBe(2);
    expect(dpf.salesEnabledOnPrivateFiling).toBe(false);
    expect(dpf.fenceRequiresActiveOrGraceWindowAndFreshParentGrant).toBe(true);
    expect(dpf.rules).toHaveLength(3);
    expect(dpf.checkMindsCommand).toBe("+minds");
    expect(dpf.checkMarketCommand).toBe("+market");
    expect(dpf.checkCreditCommand).toBe("+credit");
  });

  it("Wave AAF: exposes Private Relay Access and Audited Link Schedule CAS rules", () => {
    // 1. Private Relay Carriage Grants & Representation Bounds
    const acc = buildPropagationPrivateAccessRulesAdvisor({});
    expect(acc.status).toBe("propagation_private_access_rules_ready");
    expect(acc.accessRightsCount).toBe(2);
    expect(acc.maxPrivateGrants).toBe(256);
    expect(acc.maxPublicCarriagePairs).toBe(64);
    expect(acc.maxRepresentedPrincipals).toBe(128);
    expect(acc.speakCapability).toBe("relay.speak");
    expect(acc.paymentClassMembershipNeverImplyUseGrant).toBe(true);
    expect(acc.changingRepresentationNeverMutatesAcceptedTraffic).toBe(true);
    expect(acc.rules).toHaveLength(3);
    expect(acc.checkRelayPairCommand).toBe("+relaypair");
    expect(acc.checkRelayFleetCommand).toBe("+relayfleet");
    expect(acc.checkCoopCommand).toBe("+coop");

    // 2. Audited Relay Link Schedules & CAS Revisions
    const sch = buildPropagationLinkScheduleRulesAdvisor({});
    expect(sch.status).toBe("propagation_link_schedule_rules_ready");
    expect(sch.manageCapability).toBe("relay.manage");
    expect(sch.maxStandardDelaySecs).toBe(86400);
    expect(sch.maxDeferredMinSecs).toBe(604800);
    expect(sch.maxWindowPeriodSecs).toBe(604800);
    expect(sch.minScheduleBytes).toBe(128);
    expect(sch.maxScheduleBytes).toBe(1024);
    expect(sch.maxReasonBytes).toBe(120);
    expect(sch.scheduleRateNeverExceedsInstalledHardwareCapacity).toBe(true);
    expect(sch.rules).toHaveLength(3);
    expect(sch.checkRelayPairCommand).toBe("+relaypair");
    expect(sch.checkRelayFleetCommand).toBe("+relayfleet");
    expect(sch.checkCreditCommand).toBe("+credit");
  });

  it("builds Wave AAG campaign boundary fact provider and housing access hooks rules advisors", () => {
    const fct = buildCampaignBoundaryFactRulesAdvisor({});
    expect(fct.status).toBe("campaign_boundary_fact_rules_ready");
    expect(fct.namespaceName).toBe("campaign");
    expect(fct.acceptedRevision).toBe(1);
    expect(fct.requiresAppliedRootWithCanon).toBe(true);
    expect(fct.covertStaffVisibilityReturnsNone).toBe(true);
    expect(fct.abandonedOrForfeitedReturnsNone).toBe(true);
    expect(fct.attributionActorIsNone).toBe(true);
    expect(fct.rules).toHaveLength(3);
    expect(fct.checkSortiePlansCommand).toBe("+sortie/plans");
    expect(fct.checkCoopCommand).toBe("+coop");
    expect(fct.checkCreditCommand).toBe("+credit");

    const hok = buildHousingAccessHooksRulesAdvisor({});
    expect(hok.status).toBe("housing_access_hooks_rules_ready");
    expect(hok.singleHookCoversMoveAndCarry).toBe(true);
    expect(hok.neutralRefusalVariantCount).toBe(3);
    expect(hok.liveTenancyGovernsOverLetLatch).toBe(true);
    expect(hok.checksSourceForThingsNotCharacters).toBe(true);
    expect(hok.conflictsQuarantineAndUnreadableClockFailClosed).toBe(true);
    expect(hok.destroyedRoomWithdrawsAndPagesKeepingTenancy).toBe(true);
    expect(hok.rules).toHaveLength(3);
    expect(hok.checkCoopCommand).toBe("+coop");
    expect(hok.checkCreditCommand).toBe("+credit");
    expect(hok.checkShipCommand).toBe("+ship");
  });

  it("builds Wave AAH propagation sensor policy and faction control write rules advisors", () => {
    const pol = buildPropagationSensorPolicyRulesAdvisor({});
    expect(pol.status).toBe("propagation_sensor_policy_rules_ready");
    expect(pol.holdsContactStateHandle).toBe(false);
    expect(pol.kernelBlocksCrossOwnerWrites).toBe(true);
    expect(pol.injectedWithoutTacticsPropagationEdge).toBe(true);
    expect(pol.usesScratchStoreCloneForPureRead).toBe(true);
    expect(pol.respectsMaxObservationsPerPassCap).toBe(true);
    expect(pol.rules).toHaveLength(3);
    expect(pol.checkRelayFleetCommand).toBe("+relayfleet");
    expect(pol.checkRelayPairCommand).toBe("+relaypair");
    expect(pol.checkChartCommand).toBe("+chart");

    const ctl = buildFactionControlWriteRulesAdvisor({});
    expect(ctl.status).toBe("faction_control_write_rules_ready");
    expect(ctl.deFactoIsExclusivePerRegion).toBe(true);
    expect(ctl.pluralHoldKindsCount).toBe(3);
    expect(ctl.maxFactionsCap).toBe(4096);
    expect(ctl.defaultHoldStrength).toBe(1);
    expect(ctl.preservesSinceIcOnRepeatedHoldWrite).toBe(true);
    expect(ctl.contestControlNonTogglingAndRefusesSelfContest).toBe(true);
    expect(ctl.rules).toHaveLength(3);
    expect(ctl.checkChartCommand).toBe("+chart");
    expect(ctl.checkCoopCommand).toBe("+coop");
    expect(ctl.checkMarketCommand).toBe("+market");
  });
});
