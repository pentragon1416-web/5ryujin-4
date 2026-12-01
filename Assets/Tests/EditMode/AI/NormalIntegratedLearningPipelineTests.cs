using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Goryujin.AI.Tests
{
    public sealed class NormalIntegratedLearningPipelineTests
    {
        private const string ModelSha = "934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E";
        private const string DecisionSha = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        private const string CandidateSha = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";

        [Test]
        public void Settings_ContainApprovedIterationSeedsProfilesAndSafetyGate()
        {
            NormalIntegratedLearningSettings value = NormalIntegratedLearningSettings.CreateStage5F2Simulation();
            Assert.That(value.IterationNumber, Is.EqualTo(51));
            Assert.That(value.SelfPlaySeedStart, Is.EqualTo(30610));
            Assert.That(value.SelfPlaySeedEnd, Is.EqualTo(30709));
            Assert.That(value.NextSelfPlaySeed, Is.EqualTo(30710));
            Assert.That(value.SelfPlayWorkers, Is.EqualTo(31));
            Assert.That(value.FormalEvaluationWorkers, Is.EqualTo(4));
            Assert.That(value.TrainingProfile.Fingerprint, Is.Not.EqualTo(value.FormalEvaluationProfile.Fingerprint));
            Assert.That(value.RealExecutionEnabled, Is.False);
            Assert.DoesNotThrow(value.RequireStage5F2Isolation);
        }

        [Test]
        public void Preflight_ReadOnlyChecksApprovedPcAState()
        {
            string root = Directory.GetParent(Application.dataPath).FullName;
            NormalIntegratedPreflightResult result = NormalIntegratedPreflight.Inspect(root);
            Assert.That(result.Errors, Is.Empty, string.Join("\n", result.Errors));
            Assert.That(result.Passed, Is.True);
            Assert.That(result.ChampionSha256, Is.EqualTo(ModelSha));
            Assert.That(result.CDriveFreeBytes, Is.GreaterThan(0));
        }

        [TestCase(1, 0.025d)]
        [TestCase(5, 0.0016666666666666668d)]
        [TestCase(10, 0.00045454545454545455d)]
        [TestCase(20, 0.00011904761904761905d)]
        [TestCase(50, 0.000019607843137254903d)]
        [TestCase(100, 0.000004950495049504951d)]
        [TestCase(200, 0.0000012437810945273632d)]
        public void AlphaSpending_UsesApprovedDevelopmentWideFormula(int attempt, double expected)
        {
            Assert.That(
                NormalAlphaSpendingPolicy.Default.GetAlpha(attempt),
                Is.EqualTo(expected).Within(1e-16));
        }

        [Test]
        public void PowerAudit_UsesEarlyScheduleAndNeverChangesPairCountAutomatically()
        {
            var settings = NormalIntegratedLearningSettings.CreateStage5F2Simulation();
            var audit = new NormalStatisticalPowerAudit(settings);
            var guarantees = new NormalStatisticalGuaranteeConditions(true, true, true, true, true);
            NormalStatisticalPowerAuditResult first = audit.Evaluate(1, 100, 0.455d, guarantees, false);
            NormalStatisticalPowerAuditResult tenth = audit.Evaluate(10, 100, 0.455d, guarantees, false);
            Assert.That(first.IsScheduledAudit, Is.True);
            Assert.That(first.PredictedPower, Is.GreaterThan(0.95d));
            Assert.That(tenth.IsScheduledAudit, Is.True);
            Assert.That(tenth.PredictedPower, Is.LessThan(0.85d));
            Assert.That(tenth.AutomaticPairCountChangeAllowed, Is.False);
            Assert.That(settings.IsPowerAuditDue(2), Is.False);
            Assert.That(settings.IsPowerAuditDue(5), Is.True);
            Assert.That(settings.IsPowerAuditDue(40), Is.True);
        }

        [Test]
        public void PowerAudit_RecordsStatisticalGuaranteeFailureAndTwoAuditWarning()
        {
            var audit = new NormalStatisticalPowerAudit(
                NormalIntegratedLearningSettings.CreateStage5F2Simulation());
            var invalid = new NormalStatisticalGuaranteeConditions(true, false, false, true, true);
            NormalStatisticalPowerAuditResult result = audit.Evaluate(20, 100, 0.455d, invalid, true);
            Assert.That(result.GuaranteeConditionsSatisfied, Is.False);
            Assert.That(result.PowerWarning, Is.True);
            Assert.That(result.RequiresRedesignProposal, Is.True);
        }

        [Test]
        public void SuiteRegistry_RequiresPreResultReservationAndPreventsCandidateReuse()
        {
            var registry = new NormalEvaluationSuiteRegistry();
            var first = Assignment("a-1", "candidate-a", NormalIntegratedLearningSettings.ConfirmationSuiteSha256, true);
            Assert.That(registry.Reserve(first), Is.True);
            Assert.That(registry.Reserve(Assignment(
                "a-1", "candidate-a", NormalIntegratedLearningSettings.ConfirmationSuiteSha256, true)), Is.False);
            Assert.Throws<InvalidOperationException>(() => registry.Reserve(Assignment(
                "a-2", "candidate-b", NormalIntegratedLearningSettings.ConfirmationSuiteSha256, true)));
            Assert.Throws<InvalidOperationException>(() => Assignment(
                "late", "candidate-c", DecisionSha, false));
        }

        [Test]
        public void IntegrationState_UsesApprovedChampionAsGenerationZero()
        {
            NormalIntegrationState state = NormalIntegrationState.CreateApprovedStage5F2Initial(ModelSha);
            Assert.That(state.IterationNumber, Is.EqualTo(51));
            Assert.That(state.CompletedIterations, Is.EqualTo(50));
            Assert.That(state.NextSelfPlaySeed, Is.EqualTo(30610));
            Assert.That(state.Lineage.ChampionId, Is.EqualTo(NormalIntegratedLearningSettings.ApprovedChampionId));
            Assert.That(state.Lineage.CheckpointGeneration, Is.Zero);
            Assert.That(state.RealExecutionArmed, Is.False);
        }

        [Test]
        public void Lineage_AllowsDifferentCheckpointOnlyWithValidGenerationAndParent()
        {
            Assert.DoesNotThrow(() => new NormalIntegrationModelLineage(
                "champion", ModelSha, 0, "checkpoint-1", CandidateSha, 1, "champion", ModelSha));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NormalIntegrationModelLineage(
                "champion", ModelSha, 0, "checkpoint-6", CandidateSha, 6, "checkpoint-5", DecisionSha));
            Assert.Throws<InvalidOperationException>(() => new NormalIntegrationModelLineage(
                "champion", ModelSha, 0, "other", CandidateSha, 0, "champion", ModelSha));
        }

        [Test]
        public void Pipeline_EnforcesOnlyOrderedIntegratedEntryAndCompletePairs()
        {
            var operations = new FakeOperations();
            NormalIntegratedLearningRunResult result = new NormalIntegratedLearningPipeline().RunIsolated(
                Context(), operations);
            Assert.That(result.CompletedStages, Is.EqualTo(NormalIntegratedLearningPipeline.StageOrder));
            Assert.That(operations.Calls, Is.EqualTo(NormalIntegratedLearningPipeline.StageOrder));
            Assert.That(result.AdoptionRequested, Is.True);
            Assert.That(result.RealWorkStarted, Is.False);
            Assert.That(NormalIntegratedLearningPipeline.LegacyDirectPathInvocationCount, Is.Zero);
        }

        [Test]
        public void Pipeline_RejectsIncompleteConfirmationAndIntermediateAdoption()
        {
            var incomplete = new FakeOperations { ConfirmationPairs = 99 };
            Assert.Throws<InvalidOperationException>(() =>
                new NormalIntegratedLearningPipeline().RunIsolated(Context(), incomplete));

            var intermediate = new FakeOperations { IntermediateAdoption = true };
            Assert.Throws<InvalidOperationException>(() =>
                new NormalIntegratedLearningPipeline().RunIsolated(Context(), intermediate));
        }

        [Test]
        public void Pipeline_RejectsRealOperationsBeforeAnyWorkStarts()
        {
            var operations = new FakeOperations { Isolated = false };
            Assert.Throws<InvalidOperationException>(() =>
                new NormalIntegratedLearningPipeline().RunIsolated(Context(), operations));
            Assert.That(operations.Calls, Is.Empty);
        }

        [Test]
        public void Pipeline_RejectsAnyReportedRealLearningEvaluationOrModelUpdate()
        {
            var operations = new FakeOperations { ReportRealWorkAt = NormalIntegratedStage.GenerateCandidate };
            Assert.Throws<InvalidOperationException>(() =>
                new NormalIntegratedLearningPipeline().RunIsolated(Context(), operations));
            Assert.That(operations.LeaseReleased, Is.True);
        }

        [Test]
        public void MonotonicAlphaLedger_OnlyInterruptedEvaluationCanResume()
        {
            var ledger = new NormalMonotonicAlphaLedger();
            ledger.Reserve("eval-1", CandidateSha, 1, 0.025d);
            ledger.MarkInterrupted("eval-1");
            Assert.DoesNotThrow(() => ledger.Reserve("eval-1", CandidateSha, 1, 0.025d));
            ledger.MarkCompleted("eval-1");
            Assert.Throws<InvalidOperationException>(() => ledger.Reserve("eval-1", CandidateSha, 1, 0.025d));
            Assert.Throws<InvalidOperationException>(() => ledger.Reserve("eval-2", DecisionSha, 1, 0.025d));
        }

        [Test]
        public void BoundTransaction_UsesNonCircularIdsAndUpdatesOnlyIsolationFiles()
        {
            WithTempDirectory(root =>
            {
                NormalIntegratedPreparedPayload[] payloads = CreateIntegratedPayloads(root);
                string target1 = payloads.Single(x => x.Role == "champion").TargetPath;
                string journal = Path.Combine(root, "journal");
                var coordinator = new NormalIntegratedTransactionCoordinator(root, journal);
                var alpha = new NormalMonotonicAlphaLedger();
                NormalMonotonicAlphaReceipt receipt = alpha.Reserve("eval-1", CandidateSha, 1, 0.025d);
                var alphaRepository = new NormalMonotonicAlphaLedgerRepository(
                    Path.Combine(root, "alpha-authority"));
                alphaRepository.AppendEvent("0001-reserved", receipt);
                alpha.MarkCompleted("eval-1");
                alphaRepository.AppendEvent("0002-completed", receipt);

                NormalIntegratedTransactionResult result = coordinator.ExecuteIsolated(
                    "iteration-51", "tx-1", DecisionSha, receipt.ReceiptSha256,
                    payloads);

                Assert.That(result.CompletionId, Has.Length.EqualTo(64));
                Assert.That(result.IntentDigest, Has.Length.EqualTo(64));
                Assert.That(result.AfterSetDigest, Has.Length.EqualTo(64));
                Assert.That(File.ReadAllText(target1), Does.Contain("completionId=" + result.CompletionId));
                Assert.That(coordinator.RecoverIsolated("tx-1", result.CompletionId),
                    Is.EqualTo(NormalTransactionRecoveryResult.Committed));
            });
        }

        [Test]
        public void BoundTransaction_CrashAndInterruptedRecoveryCanBeRecoveredAgain()
        {
            WithTempDirectory(root =>
            {
                NormalIntegratedPreparedPayload[] payloads = CreateIntegratedPayloads(root);
                string target1 = payloads.Single(x => x.Role == "champion").TargetPath;
                string target2 = payloads.Single(x => x.Role == "integration-state").TargetPath;
                string journal = Path.Combine(root, "journal");
                var coordinator = new NormalIntegratedTransactionCoordinator(root, journal);
                var alpha = new NormalMonotonicAlphaLedger();
                NormalMonotonicAlphaReceipt receipt = alpha.Reserve("eval-1", CandidateSha, 1, 0.025d);
                var alphaRepository = new NormalMonotonicAlphaLedgerRepository(
                    Path.Combine(root, "alpha-authority"));
                alphaRepository.AppendEvent("0001-reserved", receipt);
                alpha.MarkCompleted("eval-1");
                alphaRepository.AppendEvent("0002-completed", receipt);
                Assert.Throws<NormalSimulatedCrashException>(() => coordinator.ExecuteIsolated(
                    "iteration-51", "tx-crash", DecisionSha, receipt.ReceiptSha256,
                    payloads,
                    (point, index) =>
                    {
                        if (point == NormalTransactionFaultPoint.AfterFileReplaced && index == 0)
                            throw new NormalSimulatedCrashException("stop");
                    }));

                var raw = new NormalMultiFileUpdateCoordinator(journal);
                string completion = raw.ReadBinding("tx-crash").CompletionId;
                Assert.Throws<NormalSimulatedCrashException>(() => coordinator.RecoverIsolated(
                    "tx-crash", completion,
                    (point, index) =>
                    {
                        if (point == NormalTransactionRecoveryFaultPoint.AfterBackupRestored && index == 0)
                            throw new NormalSimulatedCrashException("stop recovery");
                    }));
                Assert.That(coordinator.RecoverIsolated("tx-crash", completion),
                    Is.EqualTo(NormalTransactionRecoveryResult.RolledBack));
                Assert.That(File.ReadAllText(target1), Is.EqualTo("before-champion"));
                Assert.That(File.ReadAllText(target2), Is.EqualTo("before-integration-state"));
                Assert.That(alpha.Receipts.Single().State, Is.EqualTo(NormalAlphaReservationState.Completed));
                Assert.That(alphaRepository.ReadAllEvents().Count, Is.EqualTo(2));
            });
        }

        [Test]
        public void IterativeLearningWindow_HasNoReachableLegacyRunButtonCalls()
        {
            string source = File.ReadAllText(Path.Combine(
                Application.dataPath, "Editor", "AI", "IterativeLearningWindow.cs"));
            Assert.That(source, Does.Not.Contain("RunIteration();"));
            Assert.That(source, Does.Not.Contain("RunIteration(LegacyTrainingCheckpointPath)"));
            Assert.That(source, Does.Contain("NormalIntegratedLearningPipeline.BuildStage5F2SafetyStatus"));
        }

        private static NormalIntegratedLearningContext Context()
        {
            return new NormalIntegratedLearningContext(
                "iteration-51",
                NormalIntegratedLearningSettings.CreateStage5F2Simulation(),
                NormalIntegrationState.CreateApprovedStage5F2Initial(ModelSha),
                new NormalEvaluationSuiteRegistry(),
                new NormalMonotonicAlphaLedger());
        }

        private static NormalEvaluationSuiteAssignment Assignment(
            string id,
            string candidate,
            string sha,
            bool beforeResult)
        {
            return new NormalEvaluationSuiteAssignment(
                id, 51, candidate, "suite", sha,
                NormalEvaluationPhase.Confirmation, beforeResult);
        }

        private static string CreateTarget(string root, string name, string content)
        {
            string path = Path.Combine(root, name);
            File.WriteAllText(path, content);
            return path;
        }

        private static NormalIntegratedPreparedPayload[] CreateIntegratedPayloads(string root)
        {
            return NormalIntegratedTransactionCoordinator.RequiredRoles
                .Select(role => new NormalIntegratedPreparedPayload(
                    role,
                    CreateTarget(root, role + ".mock", "before-" + role),
                    "after-" + role))
                .ToArray();
        }

        private static void WithTempDirectory(Action<string> action)
        {
            string path = Path.Combine(Path.GetTempPath(), "goryujin-stage5f2-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            try { action(path); }
            finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
        }

        private sealed class FakeOperations : INormalIntegratedLearningOperations
        {
            public bool Isolated = true;
            public int ConfirmationPairs = 100;
            public bool IntermediateAdoption;
            public NormalIntegratedStage? ReportRealWorkAt;
            public List<NormalIntegratedStage> Calls { get; } = new List<NormalIntegratedStage>();
            public bool LeaseReleased { get; private set; }

            public bool IsIsolatedSimulation => Isolated;
            public void AcquireSingleRunLease(string iterationId) { }
            public void ReleaseSingleRunLease(string iterationId) { LeaseReleased = true; }

            public NormalIntegratedStageResult Execute(
                NormalIntegratedStage stage,
                NormalIntegratedLearningContext context)
            {
                Calls.Add(stage);
                if (stage == NormalIntegratedStage.ReserveEvaluationSuites)
                {
                    EnsureSuites(context);
                    return NormalIntegratedStageResult.Success("reserved");
                }
                if (ReportRealWorkAt == stage)
                    return new NormalIntegratedStageResult(true, "forbidden", startedRealLearning: true);
                if (stage == NormalIntegratedStage.RunPreliminaryPairs)
                {
                    PairedEvaluationSummary summary = PassingPreliminarySummary();
                    return new NormalIntegratedStageResult(
                        true,
                        "pre",
                        completePairCount: 20,
                        preliminaryDecision: new NormalAdoptionDecisionEngine().DecidePreliminary(summary));
                }
                if (stage == NormalIntegratedStage.RunConfirmationPairs)
                    return new NormalIntegratedStageResult(true, "confirm", completePairCount: ConfirmationPairs);
                if (stage == NormalIntegratedStage.DecideAdoptionStatistics)
                    return new NormalIntegratedStageResult(
                        true, "decision", adoptionRequested: true, isIntermediateResult: IntermediateAdoption);
                return NormalIntegratedStageResult.Success(stage.ToString());
            }

            private static void EnsureSuites(NormalIntegratedLearningContext context)
            {
                if (context.SuiteRegistry.Assignments.Count != 0) return;
                string profile = context.Settings.FormalEvaluationProfile.Fingerprint;
                context.SuiteRegistry.Reserve(new NormalEvaluationSuiteAssignment(
                    "preliminary-eval-51",
                    51,
                    CandidateSha,
                    NormalIntegratedLearningSettings.PreliminarySuiteId,
                    NormalIntegratedLearningSettings.PreliminarySuiteSha256,
                    NormalEvaluationPhase.Preliminary,
                    true,
                    DecisionSha,
                    profile));
                context.SuiteRegistry.Reserve(new NormalEvaluationSuiteAssignment(
                    "confirmation-eval-51",
                    51,
                    CandidateSha,
                    NormalIntegratedLearningSettings.ConfirmationSuiteId,
                    NormalIntegratedLearningSettings.ConfirmationSuiteSha256,
                    NormalEvaluationPhase.Confirmation,
                    true,
                    ModelSha,
                    profile));
            }

            private static PairedEvaluationSummary PassingPreliminarySummary()
            {
                var pairIds = new List<string>();
                var games = new List<PairedEvaluationGameObservation>();
                var seeds = new List<int>();
                for (int i = 0; i < 20; i++)
                {
                    string pair = "pre-pair-" + i.ToString("D2");
                    pairIds.Add(pair);
                    seeds.Add(510000000 + i);
                    games.Add(new PairedEvaluationGameObservation(
                        pair, pair + "-A", PairedEvaluationSeat.CandidatePlayer1,
                        PairedEvaluationOutcome.CandidateWin, true, true, pair + "-A"));
                    games.Add(new PairedEvaluationGameObservation(
                        pair, pair + "-B", PairedEvaluationSeat.CandidatePlayer2,
                        PairedEvaluationOutcome.CandidateWin, true, true, pair + "-B"));
                }
                var identity = new PairedEvaluationDatasetIdentity(
                    "preliminary-eval-51",
                    "candidate",
                    CandidateSha,
                    NormalIntegratedLearningSettings.ApprovedChampionId,
                    ModelSha,
                    NormalIntegratedLearningSettings.PreliminarySuiteId,
                    NormalIntegratedLearningSettings.PreliminarySuiteSha256,
                    DecisionSha,
                    NormalSearchProfile.FormalAdoptionEvaluationV1.ProfileId,
                    NormalSearchProfile.FormalAdoptionEvaluationV1.SettingsSha256);
                return PairedEvaluationStatistics.BuildSummary(
                    new PairedEvaluationDataset(identity, pairIds, games, seeds));
            }
        }
    }
}
