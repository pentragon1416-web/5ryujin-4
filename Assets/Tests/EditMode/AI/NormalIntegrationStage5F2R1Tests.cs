using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Goryujin.AI.Tests
{
    public sealed class NormalIntegrationStage5F2R1Tests
    {
        private const string ModelSha = "934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E";
        private const string CandidateSha = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";
        private const string SeedSha = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        private const string ConfirmationSeedSha = "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC";
        private const string CheckpointSha = "DDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDD";

        [Test]
        public void PreliminaryFailure_MustNotInvokeConfirmationEvaluation()
        {
            var operations = new TestOperations { CandidateWins = 21 };
            NormalIntegratedLearningRunResult result = Run(Context(), operations);
            Assert.That(operations.Count(NormalIntegratedStage.RunConfirmationPairs), Is.Zero);
            Assert.That(result.PreliminaryRejected, Is.True);
        }

        [Test]
        public void PreliminaryBelow55_ConfirmationCallCountIsZero()
        {
            var operations = new TestOperations { CandidateWins = 21 };
            Run(Context(), operations);
            Assert.That(operations.Count(NormalIntegratedStage.RunConfirmationPairs), Is.Zero);
            Assert.That(operations.Count(NormalIntegratedStage.DecideAdoptionStatistics), Is.Zero);
        }

        [Test]
        public void PreliminaryExactly55_StartsConfirmation()
        {
            var operations = new TestOperations { CandidateWins = 22 };
            NormalIntegratedLearningContext context = Context();
            Run(context, operations);
            Assert.That(operations.Count(NormalIntegratedStage.RunConfirmationPairs), Is.EqualTo(1));
            Assert.That(context.ConfirmationBinding, Is.Not.Null);
        }

        [Test]
        public void PreliminaryAbove55_StartsConfirmation()
        {
            var operations = new TestOperations { CandidateWins = 23 };
            Run(Context(), operations);
            Assert.That(operations.Count(NormalIntegratedStage.RunConfirmationPairs), Is.EqualTo(1));
        }

        [Test]
        public void PreliminaryNineteenPairs_CannotDecideBranch()
        {
            var operations = new TestOperations { ExpectedPairs = 19, ActualPairs = 19 };
            Assert.Throws<InvalidDataException>(() => Run(Context(), operations));
            Assert.That(operations.Count(NormalIntegratedStage.RunConfirmationPairs), Is.Zero);
        }

        [Test]
        public void PreliminaryIncompletePair_IsRejected()
        {
            var operations = new TestOperations { MissingSecondGame = true };
            Assert.Throws<InvalidDataException>(() => Run(Context(), operations));
            Assert.That(operations.Count(NormalIntegratedStage.RunConfirmationPairs), Is.Zero);
        }

        [Test]
        public void PreliminaryAbnormalGame_StopsSafely()
        {
            var operations = new TestOperations { AbnormalGame = true };
            Assert.Throws<InvalidDataException>(() => Run(Context(), operations));
            Assert.That(operations.Count(NormalIntegratedStage.DecideCheckpoint), Is.Zero);
        }

        [Test]
        public void PreliminaryRejection_DoesNotReserveOrConsumeAlpha()
        {
            NormalIntegratedLearningContext context = Context();
            Run(context, new TestOperations { CandidateWins = 21 });
            Assert.That(context.AlphaLedger.Receipts, Is.Empty);
        }

        [Test]
        public void PreliminaryRejection_DoesNotIncrementConfirmationAttempt()
        {
            NormalIntegratedLearningContext context = Context();
            Run(context, new TestOperations { CandidateWins = 21 });
            Assert.That(context.State.ConfirmationAttemptCount, Is.Zero);
        }

        [Test]
        public void PreliminaryRejection_AbandonsUnusedConfirmationSuiteBeforeStart()
        {
            NormalIntegratedLearningContext context = Context();
            Run(context, new TestOperations { CandidateWins = 21 });
            NormalEvaluationSuiteAssignment value = context.SuiteRegistry.Assignments.Single(
                x => x.Phase == NormalEvaluationPhase.Confirmation);
            Assert.That(value.State, Is.EqualTo(NormalSuiteAssignmentState.AbandonedBeforeStart));
            Assert.That(context.SuiteRegistry.Assignments.Single(
                x => x.Phase == NormalEvaluationPhase.Preliminary).State,
                Is.EqualTo(NormalSuiteAssignmentState.Completed));
        }

        [Test]
        public void InterruptionImmediatelyBeforeDecisionPersist_CanResumeSameBranch()
        {
            int faultCount = 0;
            var store = new NormalInMemoryPreliminaryBranchStore(point =>
            {
                if (point == NormalPreliminaryPersistencePoint.BeforePersist && faultCount++ == 0)
                    throw new NormalSimulatedCrashException("before persist");
            });
            NormalIntegratedLearningContext context = Context(store);
            var operations = new TestOperations { CandidateWins = 21 };
            var pipeline = new NormalIntegratedLearningPipeline();
            Assert.Throws<NormalSimulatedCrashException>(() => pipeline.RunIsolated(context, operations));
            NormalIntegratedLearningRunResult resumed = pipeline.RunIsolated(context, operations);
            Assert.That(resumed.PreliminaryRejected, Is.True);
            Assert.That(operations.Count(NormalIntegratedStage.RunPreliminaryPairs), Is.EqualTo(2));
            Assert.That(operations.Count(NormalIntegratedStage.RunConfirmationPairs), Is.Zero);
        }

        [Test]
        public void InterruptionImmediatelyAfterDecisionPersist_ResumesWithoutRecalculation()
        {
            int faultCount = 0;
            var store = new NormalInMemoryPreliminaryBranchStore(point =>
            {
                if (point == NormalPreliminaryPersistencePoint.AfterPersist && faultCount++ == 0)
                    throw new NormalSimulatedCrashException("after persist");
            });
            NormalIntegratedLearningContext context = Context(store);
            var operations = new TestOperations { CandidateWins = 21 };
            var pipeline = new NormalIntegratedLearningPipeline();
            Assert.Throws<NormalSimulatedCrashException>(() => pipeline.RunIsolated(context, operations));
            NormalIntegratedLearningRunResult resumed = pipeline.RunIsolated(context, operations);
            Assert.That(resumed.PreliminaryRejected, Is.True);
            Assert.That(operations.Count(NormalIntegratedStage.RunPreliminaryPairs), Is.EqualTo(1));
        }

        [Test]
        public void RejectedBranchInterruption_ResumesWithoutConfirmationOrAlpha()
        {
            NormalIntegratedLearningContext context = Context();
            var operations = new TestOperations
            {
                CandidateWins = 21,
                ThrowOnceAt = NormalIntegratedStage.DecideCheckpoint,
            };
            var pipeline = new NormalIntegratedLearningPipeline();
            Assert.Throws<NormalSimulatedCrashException>(() => pipeline.RunIsolated(context, operations));
            NormalIntegratedLearningRunResult resumed = pipeline.RunIsolated(context, operations);
            Assert.That(resumed.PreliminaryRejected, Is.True);
            Assert.That(operations.Count(NormalIntegratedStage.RunConfirmationPairs), Is.Zero);
            Assert.That(context.AlphaLedger.Receipts, Is.Empty);
            Assert.That(operations.TransactionCommitCount, Is.EqualTo(1));
        }

        [Test]
        public void PassedBranchInterruption_ResumesSameAlphaAndAttempt()
        {
            NormalIntegratedLearningContext context = Context();
            var operations = new TestOperations
            {
                CandidateWins = 22,
                ThrowOnceAt = NormalIntegratedStage.RunConfirmationPairs,
            };
            var pipeline = new NormalIntegratedLearningPipeline();
            Assert.Throws<NormalSimulatedCrashException>(() => pipeline.RunIsolated(context, operations));
            pipeline.RunIsolated(context, operations);
            Assert.That(context.State.ConfirmationAttemptCount, Is.EqualTo(1));
            Assert.That(context.AlphaLedger.Receipts.Count, Is.EqualTo(1));
            Assert.That(context.AlphaLedger.Receipts.Single().State,
                Is.EqualTo(NormalAlphaReservationState.Completed));
        }

        [Test]
        public void CheckpointRules_RemainIndependentAtBoundariesGenerationLimitAndParentMismatch()
        {
            AssertCheckpoint(19, 1, false, NormalCheckpointAction.MaintainCheckpoint); // 47.5%; next test uses draw
            AssertCheckpoint(19, 1, true, NormalCheckpointAction.MaintainCheckpoint);  // 48.75%
            AssertCheckpoint(20, 1, false, NormalCheckpointAction.CheckpointUpdateCandidate); // 50%
            AssertCheckpoint(20, 1, true, NormalCheckpointAction.CheckpointUpdateCandidate);  // 51.25%
            AssertCheckpoint(20, 5, false, NormalCheckpointAction.RestartFromChampion);
            AssertCheckpoint(20, 1, false, NormalCheckpointAction.UpdateProhibitedAbnormal, parentMismatch: true);
        }

        [Test]
        public void NormalRejection_StillCommitsTransaction()
        {
            var operations = new TestOperations { CandidateWins = 21 };
            Run(Context(), operations);
            Assert.That(operations.TransactionCommitCount, Is.EqualTo(1));
        }

        [Test]
        public void NormalRejection_StillFinalizesCompletion()
        {
            var operations = new TestOperations { CandidateWins = 21 };
            Run(Context(), operations);
            Assert.That(operations.CompletionCount, Is.EqualTo(1));
        }

        [Test]
        public void NormalRejection_StillFinalizesProgressOnce()
        {
            var operations = new TestOperations { CandidateWins = 21 };
            Run(Context(), operations);
            Assert.That(operations.ProgressCommitCount, Is.EqualTo(1));
        }

        [Test]
        public void CompletedIteration_RejectsSecondProgressFinalization()
        {
            NormalIntegratedLearningContext context = Context();
            var operations = new TestOperations { CandidateWins = 21 };
            var pipeline = new NormalIntegratedLearningPipeline();
            pipeline.RunIsolated(context, operations);
            Assert.Throws<InvalidOperationException>(() => pipeline.RunIsolated(context, operations));
            Assert.That(operations.ProgressCommitCount, Is.EqualTo(1));
        }

        [Test]
        public void CorruptPersistedPreliminaryDecision_StopsBeforeOperations()
        {
            WithTempDirectory(root =>
            {
                string path = Path.Combine(root, "branch.safe");
                var repository = new NormalPreliminaryBranchRepository(path);
                Run(Context(repository), new TestOperations { CandidateWins = 21 });
                File.WriteAllText(path, "corrupt");
                var operations = new TestOperations { CandidateWins = 21 };
                Assert.Throws<InvalidDataException>(() =>
                    new NormalIntegratedLearningPipeline().RunIsolated(Context(repository), operations));
                Assert.That(operations.Calls, Is.Empty);
            });
        }

        [Test]
        public void ReportedPassFlagContradictingActualScore_IsRejected()
        {
            var operations = new TestOperations
            {
                CandidateWins = 21,
                UseUnapprovedFiftyPercentDecisionThreshold = true,
            };
            Assert.Throws<InvalidDataException>(() => Run(Context(), operations));
            Assert.That(operations.Count(NormalIntegratedStage.RunConfirmationPairs), Is.Zero);
        }

        [Test]
        public void RejectedBranch_MarksSkippedStagesNotRequiredAndKeepsResumePosition()
        {
            NormalIntegratedLearningRunResult result = Run(
                Context(), new TestOperations { CandidateWins = 21 });
            Assert.That(result.StageStates[NormalIntegratedStage.RunConfirmationPairs],
                Is.EqualTo(NormalIntegratedStageExecutionState.NotRequired));
            Assert.That(result.StageStates[NormalIntegratedStage.DecideAdoptionStatistics],
                Is.EqualTo(NormalIntegratedStageExecutionState.NotRequired));
            Assert.That(result.StageStates[NormalIntegratedStage.DecideCheckpoint],
                Is.EqualTo(NormalIntegratedStageExecutionState.Completed));
        }

        [Test]
        public void Abandonment_DistinguishesNeverStartedFromStartedSuite()
        {
            var registry = new NormalEvaluationSuiteRegistry();
            var before = Assignment("before", NormalEvaluationPhase.Confirmation, CandidateSha);
            var after = Assignment("after", NormalEvaluationPhase.Preliminary, CandidateSha);
            registry.Reserve(before);
            registry.Reserve(after);
            registry.Abandon(before.AssignmentId);
            registry.Start(after.AssignmentId);
            registry.Abandon(after.AssignmentId);
            Assert.That(before.State, Is.EqualTo(NormalSuiteAssignmentState.AbandonedBeforeStart));
            Assert.That(after.State, Is.EqualTo(NormalSuiteAssignmentState.AbandonedAfterStart));
        }

        [Test]
        public void MissingTypedPreliminaryDecision_IsRejectedWithoutMessageInference()
        {
            var operations = new TestOperations { ReturnNoTypedDecision = true };
            Assert.Throws<InvalidDataException>(() => Run(Context(), operations));
            Assert.That(operations.Count(NormalIntegratedStage.RunConfirmationPairs), Is.Zero);
        }

        [Test]
        public void WrongPreliminarySeedBinding_IsRejected()
        {
            var operations = new TestOperations { UseWrongPreliminarySeedAssignment = true };
            Assert.Throws<InvalidDataException>(() => Run(Context(), operations));
        }

        [Test]
        public void PassingBranch_BindsEvaluationAttemptAlphaCandidateSuiteSeedAndProfileBeforeConfirmation()
        {
            NormalIntegratedLearningContext context = Context();
            Run(context, new TestOperations { CandidateWins = 22 });
            NormalConfirmationEvaluationBinding binding = context.ConfirmationBinding;
            Assert.That(binding, Is.Not.Null);
            Assert.That(binding.AttemptNumber, Is.EqualTo(1));
            Assert.That(binding.AssignedAlpha, Is.EqualTo(0.025d));
            Assert.That(binding.CandidateSha256, Is.EqualTo(CandidateSha));
            Assert.That(binding.SuiteSha256, Is.EqualTo(NormalIntegratedLearningSettings.ConfirmationSuiteSha256));
            Assert.That(binding.SeedManifestSha256, Is.EqualTo(ConfirmationSeedSha));
            Assert.That(binding.SearchProfileFingerprint,
                Is.EqualTo(context.Settings.FormalEvaluationProfile.Fingerprint));
            Assert.That(binding.BindingSha256, Has.Length.EqualTo(64));
        }

        [Test]
        public void RealWorkReport_RemainsBlockedAfterCorrection()
        {
            var operations = new TestOperations
            {
                CandidateWins = 21,
                ReportRealWorkAt = NormalIntegratedStage.GenerateCandidate,
            };
            Assert.Throws<InvalidOperationException>(() => Run(Context(), operations));
        }

        private static NormalIntegratedLearningRunResult Run(
            NormalIntegratedLearningContext context,
            TestOperations operations)
        {
            return new NormalIntegratedLearningPipeline().RunIsolated(context, operations);
        }

        private static NormalIntegratedLearningContext Context(
            INormalPreliminaryBranchStore store = null)
        {
            return new NormalIntegratedLearningContext(
                "iteration-51-r1",
                NormalIntegratedLearningSettings.CreateStage5F2Simulation(),
                NormalIntegrationState.CreateApprovedStage5F2Initial(ModelSha),
                new NormalEvaluationSuiteRegistry(),
                new NormalMonotonicAlphaLedger(),
                store);
        }

        private static NormalEvaluationSuiteAssignment Assignment(
            string id,
            NormalEvaluationPhase phase,
            string candidate,
            string seedSha = SeedSha)
        {
            bool preliminary = phase == NormalEvaluationPhase.Preliminary;
            return new NormalEvaluationSuiteAssignment(
                id,
                51,
                candidate,
                preliminary ? NormalIntegratedLearningSettings.PreliminarySuiteId : NormalIntegratedLearningSettings.ConfirmationSuiteId,
                preliminary ? NormalIntegratedLearningSettings.PreliminarySuiteSha256 : NormalIntegratedLearningSettings.ConfirmationSuiteSha256,
                phase,
                true,
                seedSha,
                NormalIntegratedLearningSettings.CreateStage5F2Simulation().FormalEvaluationProfile.Fingerprint);
        }

        private static PairedEvaluationSummary Summary(
            int candidateWins,
            int draws,
            int expectedPairs,
            int actualPairs,
            bool missingSecondGame,
            bool abnormalGame)
        {
            var pairIds = Enumerable.Range(0, expectedPairs)
                .Select(i => "pre-pair-" + i.ToString("D2")).ToList();
            var seeds = Enumerable.Range(0, expectedPairs).Select(i => 510000000 + i).ToList();
            var games = new List<PairedEvaluationGameObservation>();
            int gameIndex = 0;
            for (int pairIndex = 0; pairIndex < actualPairs; pairIndex++)
            {
                for (int seatIndex = 0; seatIndex < 2; seatIndex++)
                {
                    if (missingSecondGame && pairIndex == actualPairs - 1 && seatIndex == 1) continue;
                    string pair = pairIds[pairIndex];
                    bool abnormal = abnormalGame && gameIndex == 0;
                    PairedEvaluationOutcome outcome = gameIndex < candidateWins
                        ? PairedEvaluationOutcome.CandidateWin
                        : gameIndex < candidateWins + draws
                            ? PairedEvaluationOutcome.Draw
                            : PairedEvaluationOutcome.IncumbentWin;
                    games.Add(abnormal
                        ? new PairedEvaluationGameObservation(
                            pair, pair + "-" + seatIndex, (PairedEvaluationSeat)seatIndex,
                            null, true, false, "abnormal", abnormalTerminationDetected: true)
                        : new PairedEvaluationGameObservation(
                            pair, pair + "-" + seatIndex, (PairedEvaluationSeat)seatIndex,
                            outcome, true, true, pair + "-" + seatIndex));
                    gameIndex++;
                }
            }
            var identity = new PairedEvaluationDatasetIdentity(
                "preliminary-eval-r1",
                "candidate-r1",
                CandidateSha,
                NormalIntegratedLearningSettings.ApprovedChampionId,
                ModelSha,
                NormalIntegratedLearningSettings.PreliminarySuiteId,
                NormalIntegratedLearningSettings.PreliminarySuiteSha256,
                SeedSha,
                NormalSearchProfile.FormalAdoptionEvaluationV1.ProfileId,
                NormalSearchProfile.FormalAdoptionEvaluationV1.SettingsSha256);
            return PairedEvaluationStatistics.BuildSummary(
                new PairedEvaluationDataset(identity, pairIds, games, seeds));
        }

        private static void AssertCheckpoint(
            int candidateWins,
            int generation,
            bool oneDraw,
            NormalCheckpointAction expected,
            bool parentMismatch = false)
        {
            PairedEvaluationSummary summary = Summary(candidateWins, oneDraw ? 1 : 0, 20, 20, false, false);
            NormalManagedModelRecord champion = Model(
                NormalIntegratedLearningSettings.ApprovedChampionId,
                ModelSha,
                NormalManagedModelState.Champion,
                0,
                string.Empty,
                string.Empty);
            NormalManagedModelRecord checkpoint = Model(
                "checkpoint-r1",
                CheckpointSha,
                NormalManagedModelState.Checkpoint,
                generation,
                "checkpoint-parent",
                new string('E', 64));
            NormalManagedModelRecord candidate = Model(
                "candidate-r1",
                CandidateSha,
                NormalManagedModelState.Candidate,
                generation + 1,
                checkpoint.ModelId,
                parentMismatch ? new string('F', 64) : checkpoint.Sha256);
            var input = new NormalCheckpointDecisionInput(
                51,
                candidate,
                champion,
                checkpoint,
                summary,
                new NormalCheckpointEvaluationContract(
                    NormalIntegratedLearningSettings.PreliminarySuiteId,
                    NormalIntegratedLearningSettings.PreliminarySuiteSha256,
                    NormalSearchProfile.FormalAdoptionEvaluationV1.ProfileId,
                    NormalSearchProfile.FormalAdoptionEvaluationV1.SettingsSha256),
                true,
                true);
            Assert.That(new NormalCheckpointManagementEngine().Decide(input).Action, Is.EqualTo(expected));
        }

        private static NormalManagedModelRecord Model(
            string id,
            string sha,
            NormalManagedModelState state,
            int generation,
            string parentId,
            string parentSha)
        {
            return new NormalManagedModelRecord(
                id,
                sha,
                new DateTimeOffset(2026, 11, 27, 0, 0, 0, TimeSpan.Zero),
                51,
                parentId,
                parentSha,
                NormalIntegratedLearningSettings.ApprovedChampionId,
                ModelSha,
                generation,
                state,
                "stage5f2r1",
                "isolated/" + id + ".json");
        }

        private static void WithTempDirectory(Action<string> action)
        {
            string path = Path.Combine(Path.GetTempPath(), "goryujin-stage5f2r1-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            try { action(path); }
            finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
        }

        private sealed class TestOperations : INormalIntegratedLearningOperations
        {
            public int CandidateWins = 21;
            public int Draws;
            public int ExpectedPairs = 20;
            public int ActualPairs = 20;
            public bool MissingSecondGame;
            public bool AbnormalGame;
            public bool ReturnNoTypedDecision;
            public bool UseUnapprovedFiftyPercentDecisionThreshold;
            public bool UseWrongPreliminarySeedAssignment;
            public NormalIntegratedStage? ThrowOnceAt;
            public NormalIntegratedStage? ReportRealWorkAt;
            public List<NormalIntegratedStage> Calls { get; } = new List<NormalIntegratedStage>();
            public int TransactionCommitCount { get; private set; }
            public int CompletionCount { get; private set; }
            public int ProgressCommitCount { get; private set; }
            private bool thrown;

            public bool IsIsolatedSimulation => true;
            public int Count(NormalIntegratedStage stage) => Calls.Count(x => x == stage);
            public void AcquireSingleRunLease(string iterationId) { }
            public void ReleaseSingleRunLease(string iterationId) { }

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
                if (ThrowOnceAt == stage && !thrown)
                {
                    thrown = true;
                    throw new NormalSimulatedCrashException("injected " + stage);
                }
                if (stage == NormalIntegratedStage.RunPreliminaryPairs)
                {
                    PairedEvaluationSummary summary = Summary(
                        CandidateWins, Draws, ExpectedPairs, ActualPairs,
                        MissingSecondGame, AbnormalGame);
                    NormalAdoptionDecisionRecord decision = null;
                    if (!ReturnNoTypedDecision)
                    {
                        NormalAdoptionDecisionEngine engine = UseUnapprovedFiftyPercentDecisionThreshold
                            ? new NormalAdoptionDecisionEngine(new NormalAdoptionDecisionSettings(
                                "unapproved-test", 20, 50, 100, 0.50d, 0.5d, 100,
                                1, 0.95d, NormalAlphaSpendingPolicy.Default))
                            : new NormalAdoptionDecisionEngine();
                        decision = engine.DecidePreliminary(summary);
                    }
                    return new NormalIntegratedStageResult(
                        true,
                        "typed preliminary",
                        completePairCount: summary.CompletePairCount,
                        preliminaryDecision: decision);
                }
                if (stage == NormalIntegratedStage.RunConfirmationPairs)
                    return new NormalIntegratedStageResult(true, "confirmation", completePairCount: 100);
                if (stage == NormalIntegratedStage.DecideAdoptionStatistics)
                    return new NormalIntegratedStageResult(true, "adopt", adoptionRequested: true);
                if (stage == NormalIntegratedStage.ExecuteBoundTransaction) TransactionCommitCount++;
                if (stage == NormalIntegratedStage.FinalizeCompletion)
                {
                    CompletionCount++;
                    ProgressCommitCount++;
                }
                return NormalIntegratedStageResult.Success(stage.ToString());
            }

            private void EnsureSuites(NormalIntegratedLearningContext context)
            {
                if (context.SuiteRegistry.Assignments.Count != 0) return;
                context.SuiteRegistry.Reserve(Assignment(
                    "preliminary-eval-r1",
                    NormalEvaluationPhase.Preliminary,
                    CandidateSha,
                    UseWrongPreliminarySeedAssignment ? new string('9', 64) : SeedSha));
                context.SuiteRegistry.Reserve(Assignment(
                    "confirmation-eval-r1",
                    NormalEvaluationPhase.Confirmation,
                    CandidateSha,
                    ConfirmationSeedSha));
            }
        }
    }
}
