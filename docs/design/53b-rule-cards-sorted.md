# 53b. The rule cards, sorted and deleted — unit CL.5

**Read at:** `036fbf34b` (2026-12-22). **Unit:** CL.5 of [53](53-clients-and-studio-retrospective.md),
"Rules text goes home". This page is the sorting list that the unit's test asks for. The second half
deleted the cards and gave each trade tab a help link. It was done on 2026-12-22, and §6 has its counts.
Sections 1 to 5 describe the cards as they were before that.

## 1. What the cards were

A rule card was a function in `web/src/lib/tacsim/economy.ts` that ignored its argument and returned
fixed text about a server rule. There are 510, each with a C# twin in
`unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs`. 441 are named `build…RulesAdvisor`
and 69 have older names. All of them sit behind one closed toggle in the trade panel. Doc 53 §3.4 has
the full account.

## 2. What was ruled

- **Q-53-3:** the help pages own rules text. Each card is sorted once, what is missing and wanted is
  written into the help from the code, and then the cards are deleted. A number in the help is pinned
  by a test, or the page names the verb that prints the live value.
- **Q-53-4:** a player may be told any rule they can act on or be hurt by. Storage, recovery, digests
  and staff procedures stay out. A short list of things is learned in play, and a card about one of
  them says only that in the tables below.

## 3. How they were sorted

Each card was read against the help and the Rust source. A card was not taken as evidence for its own
rule. Each has one verdict:

| Verdict | Meaning | Cards |
| --- | --- | ---: |
| in the help | a page already said what a player needs | 182 |
| written | the rule was wanted and missing, or partly missing, and is now on the page named | 105 |
| internals | storage, recovery, caps, digests or a staff procedure: no page | 191 |
| learned in play | Q-53-4 keeps it off the pages | 8 |
| no rule in play | the card describes something no player can meet today | 24 |
| | **All** | **510** |

`buildRigMindDispatchRulesAdvisor` is sorted "written", but a part of it is learned in play and is on
no page.

Several cards often shared one missing rule. It was written once, and each of those cards names the
same page.

**58 of the 510 cards were false** in at least one statement. 35 of them match a finding in
[53a](53a-review-findings-2026-12-21.md), and the tables give its number. The other 23 are new and
read "yes". A card with an empty last column was read and no false statement was found. That is no
proof for a card about internals, where only the constants that looked doubtful were checked.

## 4. What changed in the help

**Four new pages**, so that no older page grew by much more than a tenth:

| Page | What it holds |
| --- | --- |
| [`law`](../help/law.md) | restricted goods, private sales, who answers for an offense, standing, duties, seized goods, and what the Registry may do about a core |
| [`bay`](../help/bay.md) | repairs, fitting, stripping and scrap: `+bay` had no page |
| [`mindcraft-reference`](../help/mindcraft-reference.md) | what each core class gives, the calls a mind can make, what they cost, and its memory |
| [`mind-licenses`](../help/mind-licenses.md) | terms and Grace, what a rating tests, forks and royalties, and the three House minds |

**Statements the help had wrong**, each corrected from the code:

| Page | It said | The code |
| --- | --- | --- |
| `cockpit` | a jammed sight keeps 60% of its reach | 15% inside the shipped pod (`content/sensors/ecm_mk1.json`) |
| `simulator` | six first-time hints; the `SIM` words work only in the center | seven (`match_/tutorial.rs`); most also work in a ship's Engineering (`match_/ship_sim.rs`) |
| `hardware` | a core offer stands 28 days | 28 IC days (`hardware/sale/resale.rs`) |
| `house-minds` | a House's own license has 3 days of Grace | 28 (`launch/content.rs`) |
| `space` | the backup mind never fires | it never fires first, and returns fire (`space/backup.rs`) |
| `detachments` | a missed wage never ends a hire | it ends once the wage is delinquent (`detachment/crew/discharge.rs`) |
| `trade` | a bid's price holds until it lapses | it also steps once an IC week (`port/price.rs`) |
| `trade`, `mining` | ore sells only at Ceres | three other ports buy a little (`content/lane/ceres_phobos.json`) |
| `trade`, `coop`, `mining` | the reference price of all ore is half the bid | only for metal and ice ore, which no port sells |
| `trade` | the Townships' lines fill and stay shut | they open again each IC day |
| `ports`, `ooc`, `getting-started`, `npc` | five ports | six; Isidis is reached from Stickney (`ic_return.rs`) |
| `ports` | one lane from Ceres to Stickney | two each way, direct and by the depot |
| `exchange` | a bond only on jobs over 10,000 cr; the hauler runs two Drays | a retrieval and a haul always ask one; three Drays |
| `field` | no launch goes down into a running field | a detachment unit does, one a carrier each 60 s (`field/carrier.rs`) |
| `field` | salvage fines bind at Stickney and hold a carrier at once | only at ports the Freeport holds, and after 28 IC days (`surface/security.rs`) |
| `field` | a unit with a lost link fires nothing | a rule left armed at `FIRE FREE` still fires (`arena/intents.rs`) |
| `field` | five ports take captives | six |
| `field`, `mining` | a wrecked leased rig is written off only at the counter | also after 28 IC days left out (`port/tv.rs`) |
| `field`, `ships`, `coop` | a damaged leased rig goes back with no repair charge | its restoration comes out of the deposit, and the rest is a debt (`port/tv.rs`) |
| `mining`, `ships`, `travel` | six mining sites | seven; Urvara Reach is twice as wide (`surface/address.rs`) |
| `travel` | mining arrives in later cuts | it is in play |
| `quests` | abandoning is always final | the guided series can be taken up again |

**The figures are pinned.** A test named `help_figures` in `tacsim`, `mush-roll`, `mush-economy`,
`mush-market`, `mush-mind` and `mush-atlas` builds each sentence from the constants and looks for it on
the page. When a constant moves, the test prints the sentence the page should now carry.

Two lines that gave away what Q-53-4 keeps for play were taken off `hardware` and `mining`.

**Two server lines are wrong and were not changed here.** Both are in
`crates/tacsim/src/surface/retrieval.rs`. `TOLD_LAPSED` tells a lapsed taker of a retrieval "Nothing
is charged", while the lapse gives their bond to the poster. `POST_PREVIEW` says that Tycho Mutual
takes any job nobody accepts, while it takes only those bound for Ceres.

**For the second half.** Fifteen more builders read only the port or the hull class, so most of their
text is fixed too. Doc 53 counts them as planners and they are not in these tables. §6 says which two
went. Raids run only where a server turns the raid director on, and Houses buy only where a server
names a policy; the pages say so.

## 5. The cards

### 5.1 Combat and hardware

101 cards: 22 in the help, 25 written, 49 internals, 4 learned in play, 1 with no rule in play.

| Card | Verdict | Page that owns the rule | False |
| --- | --- | --- | --- |
| `buildHullArmorConsequenceMatrix` | written | [`cockpit`](../help/cockpit.md) | yes |
| `buildSensorEcmConcealmentCalculator` | in the help | [`cockpit`](../help/cockpit.md) | yes |
| `buildDirectFireBallisticsCalculator` | written | [`cockpit`](../help/cockpit.md) | yes |
| `buildGroundAmmoKillMatrix` | written | [`cockpit`](../help/cockpit.md) |  |
| `buildGroundWeaponCycleAndHeatMatrix` | written | [`simulator`](../help/simulator.md) | yes |
| `buildArenaWreckCoverSlopeHeatAdvisor` | written | [`cockpit`](../help/cockpit.md) |  |
| `buildOrderWatchAttributionRulesAdvisor` | internals |  |  |
| `buildArenaMotorPathRulesAdvisor` | internals |  |  |
| `buildConditionSlotsLawRulesAdvisor` | written | [`cockpit`](../help/cockpit.md) |  |
| `buildSensorEcmMeshRulesAdvisor` | written | [`cockpit`](../help/cockpit.md) |  |
| `buildArenaControlIntentRulesAdvisor` | written | [`simulator`](../help/simulator.md) | yes |
| `buildPartConditionEffectsRulesAdvisor` | written | [`cockpit`](../help/cockpit.md) |  |
| `buildArenaMotionCarryRulesAdvisor` | in the help | [`cockpit`](../help/cockpit.md) |  |
| `buildArenaImpactDamageRulesAdvisor` | written | [`cockpit`](../help/cockpit.md) |  |
| `buildWeaponFireRefusalRulesAdvisor` | written | [`cockpit`](../help/cockpit.md) | B-299 |
| `buildMicroradianResolutionRulesAdvisor` | written | [`cockpit`](../help/cockpit.md) |  |
| `buildTargetConditionScanRulesAdvisor` | in the help | [`cockpit`](../help/cockpit.md) |  |
| `buildSquadSignalContactsRulesAdvisor` | internals |  |  |
| `buildMountStableRefitFamilyRulesAdvisor` | no rule in play |  | B-114 |
| `buildJammedDamagedPartEffectsRulesAdvisor` | written | [`cockpit`](../help/cockpit.md) | yes |
| `buildGroundWeaponCycleBoundsRulesAdvisor` | internals |  |  |
| `buildSensorEwSignatureBoundsRulesAdvisor` | internals |  |  |
| `buildAmmunitionDamageBoundsRulesAdvisor` | internals |  |  |
| `buildAuthoredPowerPlantRulesAdvisor` | internals |  |  |
| `buildAuthoredUnitSpecSchemasRulesAdvisor` | written | [`cockpit`](../help/cockpit.md) |  |
| `buildClassCabTemplatesRulesAdvisor` | internals |  |  |
| `buildHitCurveResolutionTableRulesAdvisor` | internals |  |  |
| `buildArenaSensorPerceptionRulesAdvisor` | written | [`cockpit`](../help/cockpit.md) |  |
| `buildArenaBoundedAstarPathfindingRulesAdvisor` | internals |  |  |
| `buildArenaShotAcceptanceRulesAdvisor` | written | [`cockpit`](../help/cockpit.md) | B-299 |
| `buildArenaKeyedHashRngRulesAdvisor` | internals |  |  |
| `buildTacticsContactLifecycleRulesAdvisor` | internals |  |  |
| `buildTacticsMobilityProfileRulesAdvisor` | internals |  |  |
| `buildTacticsSensorIngressRulesAdvisor` | internals |  |  |
| `buildTacticsUnitStatusRulesAdvisor` | internals |  |  |
| `buildSimSpatialWindowArcRulesAdvisor` | internals |  |  |
| `buildTacticsGroundDriverRulesAdvisor` | internals |  |  |
| `buildTacticsUnitBoundsRulesAdvisor` | internals |  |  |
| `buildTacticsUnitViewProjectionRulesAdvisor` | internals |  |  |
| `buildTacticsSensorPolicyIngressRulesAdvisor` | internals |  |  |
| `buildLineTankVariantRefitAdvisor` | in the help | [`simulator`](../help/simulator.md) | yes |
| `buildArenaMobilityAndObjectiveAtlas` | in the help | [`simulator`](../help/simulator.md) |  |
| `buildGroundFleetMobilityMatrix` | written | [`cockpit`](../help/cockpit.md) |  |
| `buildArenaCatchupReportRulesAdvisor` | in the help | [`simulator`](../help/simulator.md) |  |
| `buildRuntimeCardCatalogRulesAdvisor` | internals |  |  |
| `buildSnapshotCapacityBudgetRulesAdvisor` | internals |  |  |
| `buildArenaTempoClockRulesAdvisor` | internals |  |  |
| `buildLabelKeyedRngRulesAdvisor` | internals |  |  |
| `buildStaffObserverFeedRulesAdvisor` | internals |  |  |
| `buildMatchLedgerStreamRulesAdvisor` | internals |  | B-285 |
| `buildArenaPostureSyncRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildArenaRuntimeFloorsRulesAdvisor` | learned in play | | |
| `buildSquadDeliberationBoundaryRulesAdvisor` | internals |  |  |
| `buildFirstTimeTutorialHintsRulesAdvisor` | in the help | [`simulator`](../help/simulator.md) |  |
| `buildBootMatchResumeRulesAdvisor` | in the help | [`simulator`](../help/simulator.md) |  |
| `buildSquadOrderSemanticsRulesAdvisor` | internals |  |  |
| `buildAuthoredArenaGroundBoundsRulesAdvisor` | internals |  |  |
| `buildArenaAbsentPlayerMindRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildDeliberationSquadDealingRulesAdvisor` | internals |  |  |
| `buildDeliberationCostGuardRulesAdvisor` | internals |  | B-298 |
| `buildSimulatorCenterIdentityLaddersRulesAdvisor` | in the help | [`simulator`](../help/simulator.md) |  |
| `buildArenaStateHashFoldRulesAdvisor` | internals |  |  |
| `buildMatchRecordLifecycleRulesAdvisor` | internals |  |  |
| `buildMatchSelectionPinRetentionRulesAdvisor` | internals |  |  |
| `buildMatchLobbyClassCapsRulesAdvisor` | written | [`minds`](../help/minds.md) |  |
| `buildCenterComputePoolRulesAdvisor` | in the help | [`minds`](../help/minds.md) |  |
| `buildStockTankResetRulesAdvisor` | in the help | [`simulator`](../help/simulator.md) |  |
| `buildArenaDefinitionSeamRulesAdvisor` | internals |  |  |
| `buildMatchSideNetsRulesAdvisor` | in the help | [`cockpit`](../help/cockpit.md) |  |
| `buildSimLobbySurfaceRulesAdvisor` | written | [`simulator`](../help/simulator.md) |  |
| `buildTacticsUnitCustodyRulesAdvisor` | internals |  |  |
| `buildDoctrineRoleRulesAdvisor` | in the help | [`cockpit`](../help/cockpit.md) |  |
| `buildArenaStockCardSliderRulesAdvisor` | in the help | [`minds`](../help/minds.md) |  |
| `buildMindDoctrineTeachingLibraryRulesAdvisor` | in the help | [`doctrine`](../help/doctrine.md) |  |
| `buildCabAndCoreSpecMatrixAdvisor` | written | [`mindcraft-reference`](../help/mindcraft-reference.md) |  |
| `buildGovernedCoresAndHeavySlipwayAtlas` | in the help | [`hardware`](../help/hardware.md) |  |
| `buildCoreClassHierarchyRulesAdvisor` | written | [`mindcraft-reference`](../help/mindcraft-reference.md) |  |
| `buildGovernedCoreResaleRulesAdvisor` | written | [`hardware`](../help/hardware.md) | B-290 |
| `buildFiniteCoreFittingFamiliesRulesAdvisor` | learned in play | | |
| `buildAuthoredCoreDefinitionsRulesAdvisor` | internals |  |  |
| `buildCoreFittingCounterPacerRulesAdvisor` | in the help | [`hardware`](../help/hardware.md) |  |
| `buildHardwarePublishedRecipesRulesAdvisor` | internals |  |  |
| `buildCoreDieCertificateProvenanceRulesAdvisor` | learned in play | | |
| `buildCoreBuybackSaleRulesAdvisor` | in the help | [`hardware`](../help/hardware.md) |  |
| `buildTacticsComponentReplacementRulesAdvisor` | internals |  |  |
| `buildIndustryCoreDieOriginRulesAdvisor` | learned in play | | |
| `buildEconomyCoreIntegrationMoneyRulesAdvisor` | internals |  |  |
| `buildEconomyCoreRefitMoneyRulesAdvisor` | in the help | [`hardware`](../help/hardware.md) |  |
| `buildInventoryCoreInputCustodyRulesAdvisor` | internals |  |  |
| `buildBenchInputTapeRulesAdvisor` | internals |  |  |
| `buildGroundReplayTapeBoundsRulesAdvisor` | internals |  |  |
| `buildMindVerifiedResimulationRulesAdvisor` | internals |  |  |
| `buildMindOrderLossProbesRulesAdvisor` | internals |  |  |
| `buildMindInputTapeStoreRulesAdvisor` | internals |  |  |
| `buildTrialPhysicalMeterRulesAdvisor` | internals |  |  |
| `buildOnboardShipSimBayRulesAdvisor` | written | [`simulator`](../help/simulator.md) | yes |
| `buildRollConductTrialBoundsRulesAdvisor` | internals |  | B-300 |
| `buildOwnedHullProvenanceRulesAdvisor` | written | [`unit-grants`](../help/unit-grants.md) |  |
| `buildEconomyUnitAuthorityFactsRulesAdvisor` | written | [`unit-grants`](../help/unit-grants.md) |  |
| `buildOrgUnitAuthorityValidatorRulesAdvisor` | in the help | [`unit-grants`](../help/unit-grants.md) |  |
| `buildOrgMissionAuthorityBoundsRulesAdvisor` | internals |  |  |

### 5.2 Minds, the ledger and the Registry

99 cards: 25 in the help, 25 written, 45 internals, 3 learned in play, 1 with no rule in play.

| Card | Verdict | Page that owns the rule | False |
| --- | --- | --- | --- |
| `buildStockAiDoctrineMatrix` | in the help | [`ships`](../help/ships.md) |  |
| `buildRegistryFineAndSeizureRulesAdvisor` | written | [`law`](../help/law.md) |  |
| `buildUngovernedMindSealRulesAdvisor` | learned in play | | |
| `buildUnwarrantedRegistryChronicleRulesAdvisor` | internals |  | yes |
| `buildProfileRuntimeSwitchRulesAdvisor` | in the help | [`minds`](../help/minds.md) |  |
| `buildMatchFiledExecutableRulesAdvisor` | written | [`minds`](../help/minds.md) |  |
| `buildMatchOriginalAccessLensRulesAdvisor` | internals |  |  |
| `buildMindEarnedContactsRingRulesAdvisor` | in the help | [`personal-minds`](../help/personal-minds.md) |  |
| `buildMindSealLicenseStateRulesAdvisor` | written | [`mind-licenses`](../help/mind-licenses.md) |  |
| `buildMindHoldingsSeamRulesAdvisor` | in the help | [`minds`](../help/minds.md) |  |
| `buildRollRegistryRecallFenceRulesAdvisor` | in the help | [`personal-minds`](../help/personal-minds.md) |  |
| `buildRollSealMarkRingRulesAdvisor` | learned in play | | |
| `buildRollIcClaimsHullAuthorityRulesAdvisor` | written | [`ships`](../help/ships.md) |  |
| `buildRollRegistryRevocationFenceRulesAdvisor` | in the help | [`personal-minds`](../help/personal-minds.md) |  |
| `buildRollClosedServiceGuardsRulesAdvisor` | internals |  |  |
| `buildRollRegistryInspectionCapabilitiesRulesAdvisor` | internals |  |  |
| `buildMindAuthorRulesAndRetirementAdvisor` | written | [`mindcraft-reference`](../help/mindcraft-reference.md) |  |
| `buildMindKernelFeeScheduleAdvisor` | written | [`mindcraft-reference`](../help/mindcraft-reference.md) |  |
| `buildBoundProfileRulesAdvisor` | written | [`mindcraft-reference`](../help/mindcraft-reference.md) |  |
| `buildMindMemoryBoundRulesAdvisor` | written | [`mindcraft-reference`](../help/mindcraft-reference.md) |  |
| `buildAuthorTraceBoundsRulesAdvisor` | in the help | [`minds`](../help/minds.md) |  |
| `buildMindTraceLifecycleRulesAdvisor` | internals |  |  |
| `buildMindParameterSchemaRulesAdvisor` | in the help | [`mindcraft`](../help/mindcraft.md) |  |
| `buildPilotMindViewParityRulesAdvisor` | in the help | [`mindcraft`](../help/mindcraft.md) |  |
| `buildWorkshopForkMaterialReaderRulesAdvisor` | internals |  |  |
| `buildWorkshopAuthoredDraftAccessRulesAdvisor` | in the help | [`mindcraft`](../help/mindcraft.md) |  |
| `buildTypedMindWorkshopTransportRulesAdvisor` | internals |  |  |
| `buildMindWorkshopRetirementGateRulesAdvisor` | internals |  |  |
| `buildMindFiledSourceReaderRulesAdvisor` | written | [`personal-minds`](../help/personal-minds.md) |  |
| `buildMindStationVerbsRulesAdvisor` | written | [`mindcraft-reference`](../help/mindcraft-reference.md) |  |
| `buildMindTraceFeedRulesAdvisor` | in the help | [`minds`](../help/minds.md) |  |
| `buildMindStandardStarterRulesAdvisor` | in the help | [`mindcraft`](../help/mindcraft.md) |  |
| `buildMindMeteredStockHelpersRulesAdvisor` | written | [`mindcraft-reference`](../help/mindcraft-reference.md) |  |
| `buildMindSealedRunnerInstallRulesAdvisor` | internals |  |  |
| `buildArenaMindSeamLifecycleRulesAdvisor` | in the help | [`minds`](../help/minds.md) |  |
| `buildArenaNativeStockMindRulesAdvisor` | internals |  |  |
| `buildMindNativeKernelWrappersRulesAdvisor` | internals |  |  |
| `buildMindSourceNormalizationRulesAdvisor` | in the help | [`mindcraft`](../help/mindcraft.md) |  |
| `buildMindMetadataSandboxRulesAdvisor` | internals |  |  |
| `buildMindRuleSampleSidecarRulesAdvisor` | written | [`mindcraft-reference`](../help/mindcraft-reference.md) |  |
| `buildMindCanonicalCardSchemaRulesAdvisor` | written | [`mindcraft-reference`](../help/mindcraft-reference.md) |  |
| `buildMindRhaiRunnerRulesAdvisor` | in the help | [`minds`](../help/minds.md) |  |
| `buildMindThinkContextRulesAdvisor` | internals |  |  |
| `buildDraftHoldingsRulesAdvisor` | in the help | [`minds`](../help/minds.md) |  |
| `buildMindThinkPoolRulesAdvisor` | internals |  |  |
| `buildMindAuthorChecksRulesAdvisor` | in the help | [`mindcraft`](../help/mindcraft.md) |  |
| `buildMindAuthoringBoundaryRulesAdvisor` | internals |  |  |
| `buildHouseMindProvingPlanner` | written | [`mind-licenses`](../help/mind-licenses.md) |  |
| `buildHouseMindEnvelopesCatalog` | written | [`mind-licenses`](../help/mind-licenses.md) |  |
| `buildMindProcurementRankingAdvisor` | written | [`mind-licenses`](../help/mind-licenses.md) |  |
| `buildHouseMindAttestationRulesAdvisor` | internals |  |  |
| `buildHouseProcurementTickRulesAdvisor` | internals |  |  |
| `buildCopratesVenueAdmissionRulesAdvisor` | written | [`house-minds`](../help/house-minds.md) |  |
| `buildProcurementLedgerIndexRulesAdvisor` | internals |  |  |
| `buildEconomyManagedHousePurchaseRulesAdvisor` | internals |  |  |
| `buildMarketMindHouseProtocolRulesAdvisor` | internals |  |  |
| `buildRollRatingScoreTallyRulesAdvisor` | written | [`mind-licenses`](../help/mind-licenses.md) |  |
| `buildProfileSealCertificateRulesAdvisor` | internals |  |  |
| `buildEconomyManagedEntitlementRulesAdvisor` | internals |  |  |
| `buildEconomyManagedCoverageRulesAdvisor` | no rule in play |  | yes |
| `buildEconomyCharterTransferPendingRulesAdvisor` | in the help | [`personal-minds`](../help/personal-minds.md) |  |
| `buildEconomyManagedPaidResaleRulesAdvisor` | in the help | [`personal-minds`](../help/personal-minds.md) |  |
| `buildEconomyMindRenewalTwinRulesAdvisor` | written | [`mind-licenses`](../help/mind-licenses.md) |  |
| `buildEconomyRegistryFilingParticipantRulesAdvisor` | internals |  |  |
| `buildEconomyManagedOriginalPurchaseRulesAdvisor` | internals |  |  |
| `buildEconomyMindHolderScopeRulesAdvisor` | in the help | [`personal-minds`](../help/personal-minds.md) |  |
| `buildMarketOriginalMindTradeProtocolRulesAdvisor` | in the help | [`personal-minds`](../help/personal-minds.md) |  |
| `buildRollAuthoredForkQuotaRulesAdvisor` | written | [`mind-licenses`](../help/mind-licenses.md) |  |
| `buildRollGrossProceedsSplitRulesAdvisor` | written | [`mind-licenses`](../help/mind-licenses.md) |  |
| `buildRollOwnerQualificationFenceRulesAdvisor` | internals |  |  |
| `buildRollAuthorWithdrawalFenceRulesAdvisor` | written | [`mind-licenses`](../help/mind-licenses.md) |  |
| `buildRollDependentParentRightsRulesAdvisor` | written | [`mind-licenses`](../help/mind-licenses.md) |  |
| `buildRollDependentFilingFenceRulesAdvisor` | internals |  |  |
| `buildNpcGroundingCheckRulesAdvisor` | in the help | [`npc`](../help/npc.md) |  |
| `buildEconomyCanonAttestationRulesAdvisor` | internals |  |  |
| `buildMatterCensusConservationAdvisor` | internals |  |  |
| `buildEconomyMoneyCensusRulesAdvisor` | internals |  |  |
| `buildEconomyEscalationLadderRulesAdvisor` | internals |  |  |
| `buildEconomyRecurringObligationsRulesAdvisor` | in the help | [`exchange`](../help/exchange.md) | yes |
| `buildEconomySweepTickRulesAdvisor` | internals |  |  |
| `buildEconomyClockDeadlinesRulesAdvisor` | internals |  |  |
| `buildEconomyConsentContractsRulesAdvisor` | written | [`exchange`](../help/exchange.md) |  |
| `buildEconomyOfflineNoticesRulesAdvisor` | internals |  |  |
| `buildEconomyAssetOpOrdinalsRulesAdvisor` | internals |  |  |
| `buildEconomyManagedTitleBirthRulesAdvisor` | learned in play | | |
| `buildEconomyPostingEngineBoundsRulesAdvisor` | internals |  |  |
| `buildInventoryRecordLineageRulesAdvisor` | internals |  |  |
| `buildInventoryPoolGuardRulesAdvisor` | internals |  |  |
| `buildEconomyLedgerAccountRecordRulesAdvisor` | internals |  |  |
| `buildInventoryPreparedProviderRulesAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildEconomyDeclaredCadenceRulesAdvisor` | internals |  |  |
| `buildEconomyCheckpointDriftRulesAdvisor` | internals |  |  |
| `buildInventoryIndivisibleLotHoldRulesAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildEconomyIdempotencyBloomRulesAdvisor` | internals |  |  |
| `buildEconomyConfigLimitsRulesAdvisor` | internals |  | yes |
| `buildEconomyEventObserverRulesAdvisor` | internals |  |  |
| `buildEconomyJournalFoldRulesAdvisor` | internals |  |  |
| `buildEconomyBootReplayRulesAdvisor` | internals |  |  |
| `buildEconomyLiveContractSeamRulesAdvisor` | written | [`exchange`](../help/exchange.md) |  |

### 5.3 Space, ships, crew and housing

103 cards: 41 in the help, 7 written, 42 internals, 0 learned in play, 13 with no rule in play.

| Card | Verdict | Page that owns the rule | False |
| --- | --- | --- | --- |
| `buildPicketAndProvingScenariosAdvisor` | in the help | [`space`](../help/space.md) |  |
| `buildOrbitalClusterMatchAndClaimAdvisor` | written | [`space`](../help/space.md) |  |
| `buildSixDofDockingEnvelopeAdvisor` | written | [`space`](../help/space.md) | B-292 |
| `buildSpaceBubbleAndWeaponsRulesAdvisor` | in the help | [`space`](../help/space.md) |  |
| `buildSpaceMagazineRearmAdvisor` | in the help | [`space`](../help/space.md) |  |
| `buildSpaceAsteroidMiningRulesAdvisor` | in the help | [`space`](../help/space.md) | yes |
| `buildCollectorDroneSortieRulesAdvisor` | in the help | [`space`](../help/space.md) |  |
| `buildSpaceBackupMindSeatRulesAdvisor` | in the help | [`ships`](../help/ships.md) |  |
| `buildSpaceCombatCustodyRulesAdvisor` | in the help | [`space`](../help/space.md) |  |
| `buildSpaceThinkPoolRulesAdvisor` | internals |  |  |
| `buildSpaceIntentApplierRulesAdvisor` | in the help | [`ships`](../help/ships.md) |  |
| `buildSpaceMindViewRulesAdvisor` | written | [`mindcraft-reference`](../help/mindcraft-reference.md) |  |
| `buildBubbleIncrementalSaveRulesAdvisor` | internals |  |  |
| `buildStationRuleGrammarRulesAdvisor` | in the help | [`cockpit`](../help/cockpit.md) |  |
| `buildSixDofDockingGatesRulesAdvisor` | written | [`space`](../help/space.md) | B-292 |
| `buildNativeStationRuleGrammarRulesAdvisor` | in the help | [`cockpit`](../help/cockpit.md) |  |
| `buildSpaceWeaponsMountsRulesAdvisor` | in the help | [`space`](../help/space.md) |  |
| `buildAuthoredSpaceMountBoundsRulesAdvisor` | internals |  |  |
| `buildSimStationTopologyRulesAdvisor` | internals |  |  |
| `buildSimActiveStationFocusRulesAdvisor` | internals |  |  |
| `buildCrewWagesAndSynodicReachAdvisor` | in the help | [`detachments`](../help/detachments.md) | B-109 |
| `buildPassagePlannerPhysicsAdvisor` | written | [`space`](../help/space.md) |  |
| `buildVoyageClearanceAndLaunchRulesAdvisor` | in the help | [`ships`](../help/ships.md) |  |
| `buildShipMindSealRulesAdvisor` | written | [`ships`](../help/ships.md) |  |
| `buildShipRoomGaugesRulesAdvisor` | no rule in play |  |  |
| `buildDepartureBurnBundleRulesAdvisor` | in the help | [`ships`](../help/ships.md) |  |
| `buildShipVoyageEpochRulesAdvisor` | internals |  |  |
| `buildStowageDualCapacityRulesAdvisor` | in the help | [`ships`](../help/ships.md) |  |
| `buildCarrierDamageConsequenceRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildHullBlackBoxLedgerRulesAdvisor` | internals |  |  |
| `buildCrewDischargeSettlementRulesAdvisor` | in the help | [`detachments`](../help/detachments.md) |  |
| `buildHiredCrewBoardingRulesAdvisor` | in the help | [`detachments`](../help/detachments.md) |  |
| `buildEphemerisConstantSkyRulesAdvisor` | in the help | [`ships`](../help/ships.md) | B-291 |
| `buildKeplerElementPropagationRulesAdvisor` | internals |  |  |
| `buildShipVoyageSealEpochRulesAdvisor` | internals |  |  |
| `buildUnifiedSkySeamRulesAdvisor` | internals |  |  |
| `buildAtomicDepartureBurnRulesAdvisor` | in the help | [`ships`](../help/ships.md) |  |
| `buildCrewDailyWagesRulesAdvisor` | written | [`detachments`](../help/detachments.md) |  |
| `buildSkyChartPanelRulesAdvisor` | in the help | [`ships`](../help/ships.md) |  |
| `buildHullLogisticsInteriorBoundsRulesAdvisor` | internals |  |  |
| `buildSimCarrierJourneyRulesAdvisor` | internals |  |  |
| `buildSimSeatActivationGateRulesAdvisor` | internals |  |  |
| `buildSimControlHandoffRulesAdvisor` | internals |  |  |
| `buildSimRouteLegHazardsRulesAdvisor` | internals |  |  |
| `buildSailingOrdersQueueRulesAdvisor` | in the help | [`orders`](../help/orders.md) | B-286 |
| `buildQueuedDepartureTimingRulesAdvisor` | in the help | [`orders`](../help/orders.md) |  |
| `buildPassengerPurseAndEscrowAdvisor` | in the help | [`passengers`](../help/passengers.md) |  |
| `buildPassengerBilateralEscrowRulesAdvisor` | internals |  |  |
| `buildTychoRecoveryAndRelayRiskAdvisor` | in the help | [`relay`](../help/relay.md) |  |
| `buildRelayServiceTariffAndSlaAdvisor` | in the help | [`relay`](../help/relay.md) |  |
| `buildRelayLossAndConcordReliefAdvisor` | in the help | [`relay`](../help/relay.md) |  |
| `buildRelayBillingGraceRulesAdvisor` | in the help | [`relay`](../help/relay.md) |  |
| `buildRelayCommerceReservationRulesAdvisor` | in the help | [`relay`](../help/relay.md) |  |
| `buildRelayFoundryBlanksRulesAdvisor` | in the help | [`relay`](../help/relay.md) |  |
| `buildConcordHalcyonMobileProgramRulesAdvisor` | in the help | [`relay`](../help/relay.md) |  |
| `buildRelayWorldTermsFrontRulesAdvisor` | in the help | [`relay`](../help/relay.md) |  |
| `buildStrategicRelayRadioMetricRulesAdvisor` | internals |  |  |
| `buildLunaStarRelayContentRulesAdvisor` | internals |  |  |
| `buildSimRelayTopologyRulesAdvisor` | internals |  |  |
| `buildPropagationRelayRoutingRulesAdvisor` | internals |  |  |
| `buildPropagationAdmissionPoolsRulesAdvisor` | in the help | [`relay`](../help/relay.md) | B-304 |
| `buildPropagationServicePolicyRulesAdvisor` | in the help | [`relay`](../help/relay.md) |  |
| `buildPropagationDispatchQueueRulesAdvisor` | internals |  |  |
| `buildPropagationDomainPassesRulesAdvisor` | internals |  |  |
| `buildPropagationPrivateAccessRulesAdvisor` | in the help | [`relay`](../help/relay.md) |  |
| `buildPropagationLinkScheduleRulesAdvisor` | in the help | [`relay`](../help/relay.md) |  |
| `buildPropagationSensorPolicyRulesAdvisor` | internals |  |  |
| `buildTychoUnderwritingTermsAdvisor` | no rule in play |  |  |
| `buildUnderwritingPolicyChainRulesAdvisor` | no rule in play |  |  |
| `buildUnderwritingPreMoneyCapacityRulesAdvisor` | no rule in play |  |  |
| `buildUnderwritingPrecommitFenceRulesAdvisor` | no rule in play |  |  |
| `buildUnderwritingConductQualificationRulesAdvisor` | no rule in play |  |  |
| `buildUnderwritingCoverageWindowRulesAdvisor` | no rule in play |  |  |
| `buildUnderwritingProductDeclarationsRulesAdvisor` | no rule in play |  |  |
| `buildUnderwritingPublicationAuthorityRulesAdvisor` | no rule in play |  |  |
| `buildUnderwritingBootAuditRulesAdvisor` | no rule in play |  |  |
| `buildOnboardingChargenGateRulesAdvisor` | in the help | [`chargen`](../help/chargen.md) |  |
| `buildServerSyncedAvatarProfilesRulesAdvisor` | internals |  |  |
| `buildPilotSheetSchemaRulesAdvisor` | in the help | [`chargen`](../help/chargen.md) |  |
| `buildStrictDiceRollRulesAdvisor` | in the help | [`timestop`](../help/timestop.md) |  |
| `buildDiceExpressionRollRulesAdvisor` | in the help | [`timestop`](../help/timestop.md) |  |
| `buildIcCorridorReturnRulesAdvisor` | in the help | [`ooc`](../help/ooc.md) |  |
| `buildSimIcExclusionRulesAdvisor` | internals |  |  |
| `buildSimPersonnelCaptureRulesAdvisor` | internals |  |  |
| `buildSimDomainPromotionRulesAdvisor` | internals |  |  |
| `buildSimPhysicalTransitionsRulesAdvisor` | internals |  |  |
| `buildSimDeployedCustodyRulesAdvisor` | internals |  |  |
| `buildSimSpatialInteriorCustodyRulesAdvisor` | internals |  |  |
| `buildTacticsIcCustodyRulesAdvisor` | internals |  |  |
| `buildSimMovementCustodyPreimageRulesAdvisor` | internals |  |  |
| `buildSimStructuralTransitionDriverRulesAdvisor` | internals |  |  |
| `buildSimDomainPulseStandingOrdersRulesAdvisor` | internals |  |  |
| `buildTacticsMovementCustodyReaderRulesAdvisor` | internals |  |  |
| `buildCompiledContentCatalogRulesAdvisor` | internals |  | B-297 |
| `buildHousingSupportAssessmentRulesAdvisor` | no rule in play |  |  |
| `buildHousingTenancyLadderRulesAdvisor` | no rule in play |  |  |
| `buildHousingQuarantineRulesAdvisor` | internals |  |  |
| `buildHousingAccessPredicateRulesAdvisor` | no rule in play |  |  |
| `buildHousingHomeInvariantRulesAdvisor` | internals |  |  |
| `buildHousingExactLeaseMirrorRulesAdvisor` | internals |  |  |
| `buildHousingAssessTickRulesAdvisor` | internals |  |  |
| `buildHousingOfflineNoticeQueueRulesAdvisor` | internals |  |  |
| `buildHousingAccessHooksRulesAdvisor` | internals |  |  |

### 5.4 Trade, ports, law and works

104 cards: 41 in the help, 24 written, 32 internals, 1 learned in play, 6 with no rule in play.

| Card | Verdict | Page that owns the rule | False |
| --- | --- | --- | --- |
| `buildSystemExportSinksAtlas` | written | [`exchange`](../help/exchange.md) |  |
| `buildPortMillThroughputAtlas` | in the help | [`trade`](../help/trade.md) |  |
| `buildHaulContractBondAndCustodyAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildEscortContractPresenceAndGraceAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildFacilitySaleEligibilityAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildOwnStockMillCadenceAdvisor` | in the help | [`trade`](../help/trade.md) |  |
| `buildNpcConsumptionAndExportFaucetAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildHaulerHouseDispatchRulesAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildBulletinCostBasisAndJobsAdvisor` | in the help | [`trade`](../help/trade.md) |  |
| `buildSynodicReachBidPremiumAdvisor` | in the help | [`trade`](../help/trade.md) | B-109 |
| `buildStorefrontHaulSquaringAdvisor` | internals |  |  |
| `buildVendorStorefrontVaultRulesAdvisor` | internals |  |  |
| `buildHaulEscortRulesAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildRetrievalContractRulesAdvisor` | written | [`exchange`](../help/exchange.md) | yes |
| `buildHaulBondRulesAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildPlayerHullSaleRulesAdvisor` | written | [`exchange`](../help/exchange.md) |  |
| `buildHaulStorefrontAskSquaringRulesAdvisor` | internals |  |  |
| `buildPortTypedFamiliesRulesAdvisor` | internals |  | B-293 |
| `buildNpcDailyConsumptionRulesAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildPortHouseConsumeSinkRulesAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildPortFacilitySaleRulesAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildMarketPriceHistoryRulesAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildMarketExchangeFeesRulesAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildMarketPersonalSellerRulesAdvisor` | written | [`exchange`](../help/exchange.md) |  |
| `buildMarketOneStepBuyRulesAdvisor` | in the help | [`trade`](../help/trade.md) |  |
| `buildInventoryHaulCarriageRulesAdvisor` | internals |  |  |
| `buildMarketQuoteDrawCutoffsRulesAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildMarketPublicDepthProjectionRulesAdvisor` | internals |  |  |
| `buildMarketStorefrontTapeBoundsRulesAdvisor` | internals |  |  |
| `buildMarketDelegatedLotSettlementRulesAdvisor` | internals |  |  |
| `buildMarketServiceBoardRulesAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildMarketPersonalSellerStandingRulesAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildMasterGoodsDensityAndStowageTable` | in the help | [`trade`](../help/trade.md) | B-234 |
| `buildGoodsTableMeasuresRulesAdvisor` | in the help | [`ships`](../help/ships.md) |  |
| `buildTenCommodityFamiliesRulesAdvisor` | internals |  |  |
| `buildCustomsTransitAndSeizedAuctionAdvisor` | written | [`law`](../help/law.md) |  |
| `buildPortLawAndSecurityJurisdictionAdvisor` | written | [`law`](../help/law.md) |  |
| `buildPortIntakeDripAndHoldReleaseAdvisor` | in the help | [`trade`](../help/trade.md) |  |
| `buildKirkwoodPicketTriadRulesAdvisor` | written | [`space`](../help/space.md) |  |
| `buildPublicTrafficAndWalletRulesAdvisor` | in the help | [`ports`](../help/ports.md) |  |
| `buildPublicDeskAffiliationsAdvisor` | internals |  |  |
| `buildPortContrabandAuditRulesAdvisor` | learned in play | | |
| `buildPicketCustomsRulingRulesAdvisor` | written | [`space`](../help/space.md) |  |
| `buildKirkwoodTransitDutyRulesAdvisor` | written | [`law`](../help/law.md) | B-108 |
| `buildIsidisOpSidesRulesAdvisor` | written | [`faction`](../help/faction.md) |  |
| `buildPortSecurityOffenseRulesAdvisor` | written | [`law`](../help/law.md) |  |
| `buildRecordStandingPenaltyRulesAdvisor` | written | [`law`](../help/law.md) |  |
| `buildPortReadinessBindingsRulesAdvisor` | internals |  |  |
| `buildIsidisStockpileArmRulesAdvisor` | written | [`ports`](../help/ports.md) |  |
| `buildPortSecurityProvenOffensesRulesAdvisor` | in the help | [`field`](../help/field.md) | yes |
| `buildPrivateSaleLawReportRulesAdvisor` | written | [`law`](../help/law.md) |  |
| `buildPolityOffenseLedgerRulesAdvisor` | internals |  | B-310 |
| `buildPortPublicDeskAffiliationsRulesAdvisor` | internals |  |  |
| `buildPortSeizedGoodsRulesAdvisor` | written | [`law`](../help/law.md) |  |
| `buildInventoryPoolSeizureRulesAdvisor` | internals |  |  |
| `buildWorksRefiningAndAmmoMatrix` | in the help | [`works`](../help/works.md) | yes |
| `buildWorks28RecipeCatalog` | in the help | [`works`](../help/works.md) |  |
| `buildHullScrapAndStripRecoveryAdvisor` | written | [`bay`](../help/bay.md) |  |
| `buildFacilityUpkeepAndMothballAdvisor` | in the help | [`exchange`](../help/exchange.md) |  |
| `buildYardCommissionPipelineAdvisor` | in the help | [`works`](../help/works.md) |  |
| `buildWorksOrderContractRulesAdvisor` | in the help | [`works`](../help/works.md) |  |
| `buildPortFacilityCapabilitiesAdvisor` | in the help | [`works`](../help/works.md) |  |
| `buildHullDesignBillRulesAdvisor` | in the help | [`works`](../help/works.md) |  |
| `buildBayFacilityClassesRulesAdvisor` | written | [`bay`](../help/bay.md) | B-296 |
| `buildHouseHullPoolRulesAdvisor` | internals |  |  |
| `buildBayPartProvenanceRulesAdvisor` | internals |  |  |
| `buildWorksHouseSupplyRulesAdvisor` | internals |  |  |
| `buildWorkshopScrapBuybackRulesAdvisor` | written | [`bay`](../help/bay.md) |  |
| `buildWorkshopStripHotPartRulesAdvisor` | written | [`bay`](../help/bay.md) | B-289 |
| `buildTitledPortPlantsRulesAdvisor` | internals |  |  |
| `buildWorkshopTariffScheduleRulesAdvisor` | internals |  |  |
| `buildHullMassBudgetPartitionRulesAdvisor` | internals |  | B-295 |
| `buildRefitBayPartCatalogRulesAdvisor` | no rule in play |  |  |
| `buildBayFacilityJobClassesRulesAdvisor` | written | [`bay`](../help/bay.md) | B-296 |
| `buildHullBayRecordAuthorityRulesAdvisor` | written | [`bay`](../help/bay.md) |  |
| `buildPortDesignBillRulesAdvisor` | in the help | [`works`](../help/works.md) |  |
| `buildBayScrapCeilingRulesAdvisor` | written | [`bay`](../help/bay.md) |  |
| `buildIndustryFacilityCostRulesAdvisor` | internals |  |  |
| `buildTacticsComponentRefitRulesAdvisor` | no rule in play |  |  |
| `buildInventoryLotHoldRulesAdvisor` | internals |  |  |
| `buildIndustryWorkOrderCadenceRulesAdvisor` | internals |  |  |
| `buildInventoryBayPartCustodyRulesAdvisor` | no rule in play |  | B-114 |
| `buildTacticsWorkshopContrabandRulesAdvisor` | no rule in play |  | B-307 |
| `buildIndustryFacilityCapacityBookRulesAdvisor` | internals |  |  |
| `buildIndustryBayRefitProviderRulesAdvisor` | no rule in play |  | B-114 |
| `buildIndustryWorkOrderMoneyHoldRulesAdvisor` | internals |  |  |
| `buildEconomyBayRefitFeeRulesAdvisor` | no rule in play |  |  |
| `buildIndustryPreparedProviderRulesAdvisor` | internals |  |  |
| `buildCoopFleetAndVestaCompetitionAdvisor` | in the help | [`coop`](../help/coop.md) |  |
| `buildBuyoutAndHullResaleGateAdvisor` | in the help | [`coop`](../help/coop.md) |  |
| `buildProspectingLicenseGraceAdvisor` | in the help | [`coop`](../help/coop.md) |  |
| `buildCoopDormancyRecallAdvisor` | in the help | [`coop`](../help/coop.md) |  |
| `buildCoopDrayRefitGateAdvisor` | in the help | [`coop`](../help/coop.md) |  |
| `buildCoopProceedsShareRulesAdvisor` | in the help | [`coop`](../help/coop.md) | yes |
| `buildFreeportProspectingLicenseRulesAdvisor` | in the help | [`coop`](../help/coop.md) |  |
| `buildCorridorQuestRoadmapAdvisor` | written | [`quests`](../help/quests.md) | yes |
| `buildQuestOwnerReceiptEvidenceRulesAdvisor` | internals |  |  |
| `buildFrozenQuestCatalogBoundsRulesAdvisor` | internals |  |  |
| `buildPolityRegionsTermsRulesAdvisor` | written | [`law`](../help/law.md) |  |
| `buildOrgAuthorizationEngineRulesAdvisor` | internals |  |  |
| `buildOrgScopeTreeRecordRulesAdvisor` | internals |  |  |
| `buildOrgMutationPlanRulesAdvisor` | internals |  | B-305 |
| `buildOrgBootPolarityRulesAdvisor` | internals |  |  |
| `buildFactionControlWriteRulesAdvisor` | in the help | [`faction`](../help/faction.md) |  |

### 5.5 The field, mining and organizations

103 cards: 53 in the help, 24 written, 23 internals, 0 learned in play, 3 with no rule in play.

| Card | Verdict | Page that owns the rule | False |
| --- | --- | --- | --- |
| `buildSurfaceTowAndSalvageCustodyAdvisor` | written | [`ships`](../help/ships.md) | yes |
| `buildFieldTenderSupportAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildEjectionMedicalAndBlackBoxAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildFieldRampWithdrawalAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildRecoveryHouseSweepRulesAdvisor` | written | [`field`](../help/field.md) |  |
| `buildRecoveryHouseResaleRulesAdvisor` | written | [`field`](../help/field.md) |  |
| `buildAbsentMindPostureRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildSurfaceFieldTowRulesAdvisor` | written | [`field`](../help/field.md) | yes |
| `buildFieldPartyRelationsRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildSurfaceRaidDirectorRulesAdvisor` | written | [`field`](../help/field.md) |  |
| `buildRunningFieldJoinRulesAdvisor` | written | [`field`](../help/field.md) |  |
| `buildRecoveryHouseArmRulesAdvisor` | written | [`exchange`](../help/exchange.md) |  |
| `buildNpcDetachmentCommanderRulesAdvisor` | in the help | [`detachments`](../help/detachments.md) |  |
| `buildFieldRampWithdrawalRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildAbsentPlayerRoeRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildCoupledFieldTowRulesAdvisor` | written | [`field`](../help/field.md) |  |
| `buildFieldAdmissionAbsentRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildFieldDemotionVoidRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildFieldEjectionCaptureRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildFixtureRaiderLifecycleRulesAdvisor` | written | [`field`](../help/field.md) |  |
| `buildPortMedicalFacilityRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildFieldCarrierAdmissionRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildFieldCrewCustodyExtractionRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildFieldNpcOrdersLapseRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildFieldDemotionStandingVoidRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildFieldRecoveryExitStepsRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildFieldPostureSyncRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildFieldOwnSensorTestimonyRulesAdvisor` | internals |  |  |
| `buildArenaAtomicMidFieldJoinRulesAdvisor` | written | [`field`](../help/field.md) |  |
| `buildInventorySalvageRecoveryRulesAdvisor` | no rule in play |  |  |
| `buildTacticsFieldEngineeringRulesAdvisor` | in the help | [`field`](../help/field.md) | B-111 |
| `buildTacticsTowRecoveryRulesAdvisor` | in the help | [`field`](../help/field.md) | B-110 |
| `buildTacticsSalvageTitleRulesAdvisor` | written | [`field`](../help/field.md) | B-308 |
| `buildTacticsFieldConditionRulesAdvisor` | internals |  | B-308 |
| `buildSimCrewHelmLeaseQueryRulesAdvisor` | internals |  |  |
| `buildMiningSiteTenureAtlas` | written | [`mining`](../help/mining.md) | yes |
| `buildRigBatteryAndMastBudgetPlanner` | written | [`mining`](../help/mining.md) |  |
| `buildRigLeasePoolAndFacilityCapexAdvisor` | in the help | [`ships`](../help/ships.md) |  |
| `buildSurfaceFieldTerrainAndRaidAtlas` | written | [`field`](../help/field.md) |  |
| `buildGeologyLatticeAndClaimRulesAdvisor` | written | [`mining`](../help/mining.md) |  |
| `buildSurfaceReadingFootingAdvisor` | in the help | [`mining`](../help/mining.md) |  |
| `buildSurfaceMiningCyclesAdvisor` | in the help | [`mining`](../help/mining.md) |  |
| `buildSurfaceFillPlanBoundsAdvisor` | in the help | [`mining`](../help/mining.md) |  |
| `buildSurfaceDrivePlannerRulesAdvisor` | written | [`mining`](../help/mining.md) |  |
| `buildOccatorSurveyBoardTermsAdvisor` | in the help | [`mining`](../help/mining.md) |  |
| `buildRigLoanCapabilitiesAdvisor` | in the help | [`detachments`](../help/detachments.md) |  |
| `buildRigMindDispatchRulesAdvisor` | written | [`mining`](../help/mining.md) |  |
| `buildRigExcursionRulesAdvisor` | in the help | [`mining`](../help/mining.md) |  |
| `buildSiteOpeningSpoilRulesAdvisor` | written | [`mining`](../help/mining.md) |  |
| `buildClaimTenureEvidenceRulesAdvisor` | in the help | [`mining`](../help/mining.md) |  |
| `buildOccatorRigPoolRulesAdvisor` | internals |  | yes |
| `buildSalvageScanCustodyRulesAdvisor` | written | [`field`](../help/field.md) |  |
| `buildSiteRecordBoundsRulesAdvisor` | in the help | [`field`](../help/field.md) |  |
| `buildSurfaceActProtocolRulesAdvisor` | in the help | [`mining`](../help/mining.md) |  |
| `buildRigBoardingConsoleRulesAdvisor` | in the help | [`detachments`](../help/detachments.md) |  |
| `buildSiteAddressGeometryRulesAdvisor` | written | [`mining`](../help/mining.md) |  |
| `buildHorizonPyramidRulesAdvisor` | internals |  |  |
| `buildSurfacePresenceBandsRulesAdvisor` | written | [`field`](../help/field.md) |  |
| `buildHopperUnloadSplitRulesAdvisor` | in the help | [`mining`](../help/mining.md) |  |
| `buildRigMindClaimArmRulesAdvisor` | internals |  |  |
| `buildStaffSurfaceRecoveryRulesAdvisor` | internals |  |  |
| `buildPocketCursorRerollRulesAdvisor` | written | [`mining`](../help/mining.md) |  |
| `buildSiteMinedRingRulesAdvisor` | internals |  |  |
| `buildSiteGroundCacheRulesAdvisor` | internals |  |  |
| `buildScopedSurveyFactsRulesAdvisor` | internals |  |  |
| `buildBlockClaimTenureLogRulesAdvisor` | in the help | [`mining`](../help/mining.md) |  |
| `buildScalableSiteAddressGridRulesAdvisor` | written | [`mining`](../help/mining.md) |  |
| `buildSurfaceRigToolSpecsRulesAdvisor` | internals |  |  |
| `buildBodyGroundChartFeedRulesAdvisor` | in the help | [`mining`](../help/mining.md) |  |
| `buildSiteMapObserverFeedRulesAdvisor` | in the help | [`mining`](../help/mining.md) |  |
| `buildSurveyStandingReceiptsRulesAdvisor` | in the help | [`mining`](../help/mining.md) |  |
| `buildSurfaceMineYieldPaceRulesAdvisor` | in the help | [`mining`](../help/mining.md) |  |
| `buildRigBayBoardingRulesAdvisor` | in the help | [`detachments`](../help/detachments.md) |  |
| `buildIndustryExtractionRightsRulesAdvisor` | in the help | [`mining`](../help/mining.md) | B-113 |
| `buildIndustryDepositCustodyRulesAdvisor` | internals |  |  |
| `buildIndustryOreDepositSurveyRulesAdvisor` | in the help | [`mining`](../help/mining.md) | B-112 |
| `buildIndustryCompositionSeamsRulesAdvisor` | internals |  |  |
| `buildDetachmentPreflightRulesAdvisor` | in the help | [`detachments`](../help/detachments.md) |  |
| `buildSortieSeatingAndConsoleRulesAdvisor` | in the help | [`detachments`](../help/detachments.md) |  |
| `buildDetachmentCommandFenceRulesAdvisor` | in the help | [`detachments`](../help/detachments.md) |  |
| `buildDetachmentChatGateRulesAdvisor` | in the help | [`detachments`](../help/detachments.md) |  |
| `buildPracticeDetachmentHostRulesAdvisor` | in the help | [`cockpit`](../help/cockpit.md) |  |
| `buildDetachmentPersonnelReadinessRulesAdvisor` | in the help | [`detachments`](../help/detachments.md) |  |
| `buildPlanningPhysicalStationProofRulesAdvisor` | in the help | [`detachments`](../help/detachments.md) |  |
| `buildSortieFieldWorkReceiptsRulesAdvisor` | in the help | [`detachments`](../help/detachments.md) |  |
| `buildTacticsDetachmentPlanningRulesAdvisor` | in the help | [`detachments`](../help/detachments.md) |  |
| `buildTacticsDetachmentRosterRulesAdvisor` | in the help | [`detachments`](../help/detachments.md) |  |
| `buildTacticsDetachmentOrderBookRulesAdvisor` | in the help | [`detachments`](../help/detachments.md) |  |
| `buildPropagationFieldTransportRulesAdvisor` | internals |  |  |
| `buildIsidisConcessionFrontsRulesAdvisor` | written | [`clocks`](../help/clocks.md) | yes |
| `buildOperationFrameCloseProbeRulesAdvisor` | in the help | [`faction`](../help/faction.md) |  |
| `buildIsidisOpPageRulesAdvisor` | in the help | [`faction`](../help/faction.md) |  |
| `buildCampaignOperationBondRulesAdvisor` | internals |  |  |
| `buildCampaignFormationHierarchyRulesAdvisor` | internals |  |  |
| `buildCampaignTerminalSettlementRulesAdvisor` | internals |  |  |
| `buildCampaignRecoveryPoolRulesAdvisor` | no rule in play |  | B-306 |
| `buildCampaignProxySeatMusterRulesAdvisor` | no rule in play |  | B-302 |
| `buildCampaignOperationTermsHashRulesAdvisor` | internals |  |  |
| `buildCampaignCompiledDeclareRulesAdvisor` | internals |  |  |
| `buildCampaignSeatAuditMusterRulesAdvisor` | internals |  |  |
| `buildCampaignOperationsTickRulesAdvisor` | internals |  |  |
| `buildCampaignDefenderNoticeRulesAdvisor` | internals |  |  |
| `buildCampaignBoundaryFactRulesAdvisor` | internals |  |  |

## 6. The second half: the cards are gone

**Done 2026-12-22, on `64b9b80c8`.** The 510 cards of §5 and two more were deleted on both clients, with
their rows, buttons, types and tests.

| | Before | After |
| --- | ---: | ---: |
| `web/src/lib/tacsim/economy.ts`, lines | 64,476 | 29,769 |
| `web/src/lib/tacsim/economy.test.ts`, lines | 14,742 | 6,146 |
| `TacSimEconomyParsers.cs`, lines | 54,498 | 28,562 |
| `TacSimEconomyPanels.cs`, lines | 28,971 | 13,298 |
| Unity test files | 424 | 174 |
| The web's main script | 6,653.51 kB | 5,407.27 kB |
| The same, compressed | 1,958.90 kB | 1,534.16 kB |

251 wave test files held only card text and are gone, and one new test file was added. Ten more keep the
part that tests a planner. `rulesCards.ts` and `RulesReference.svelte`, which only held the cards, went too.

**The fifteen builders that read only the port or the hull class.** Each was called for every port, or
for every hull class, and what it shows was compared. Two showed the same words each time, and were
deleted:

| Card | Page that owns the rule |
| --- | --- |
| `buildBerthLockerAndImportDutyAdvisor` | [`exchange`](../help/exchange.md), and [`law`](../help/law.md) for the import duty |
| `buildSpacecraftHullComparisonMatrix` | [`ships`](../help/ships.md), "Settling at a site" |

Thirteen show other words, or at least another label, at another port or for another hull, and stay:
`buildSurfaceRaiderThreatAdvisor`, `buildOuterSystemArbitragePlanner`, `buildFivePortPriceAtlas`,
`buildSlackLineCrewDirectory`, `buildPortOrgLiquidityAtlas`, `buildSixPortCastDirectory`,
`buildWorkshopLaborTariffSchedule`, `buildRelayTrunkCoverageAtlas`, `buildDrayPBayPairingPlanner`,
`buildSpaceCombatMountAndScreenPlanner`, `buildOuterSystemBodiesAtlas`,
`buildShipInteriorAndStowageAtlas` and `buildSpaceRcsAndMagazineAtlas`. Their figures are still typed
into both clients by hand. Unit CL.6 is the place to end that.

**The help links.** Each trade tab has one, and it sends `help <page>`: `trade` for the exchange book,
`exchange` for the price history and for the jobs, `works` for the works and the yard, and `orders` for
the sailing plan. A test on each client reads that the page exists. On the web, a test fails if any
function in `economy.ts` takes arguments and uses none of them. The trade window shows the whole page in a
panel of its own, on the web under the header and in Unity over the open tab. The page stays out of the
tab's lines, so the tab keeps its cards and its picks.

**B-108.** Two planners that stay also gave the Kirkwood duty. The interdiction card named an amount with no
regard to who holds the approach, and 50 cr for an empty hold. It names none now, on both clients, and
points to `+ship/plan` and [`law`](../help/law.md). It values the cargo at risk at the catalog price where
the board has none. `buildPolityCustomsDutyAdvisor` keeps its two amounts, and says that they apply only
while the Republic holds the place. No feed tells a client who holds it.

**B-107.** Unity's Industry tab now compares the data that it draws with what it drew last, and leaves
its cards alone when a line changes none of it.
