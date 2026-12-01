using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Goryujin.AI.Tests
{
    public sealed class NormalIntegrationStage5F3RevalidationTests
    {
        private const string ModelSha = "934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E";
        private const string CandidateSha = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";
        private const string DecisionSha = "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC";
        private const string SeedSha = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        private const string ConfirmationSeedSha = "DDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDD";

        public static IEnumerable<NormalIntegratedStage> AllStages =>
            NormalIntegratedLearningPipeline.StageOrder;

        public static IEnumerable<int> TenRoleIndexes => Enumerable.Range(0, 10);

        [TestCaseSource(nameof(AllStages))]
        public void EachStage_OneCrashThenResume_CompletesExactlyOneIteration(
            NormalIntegratedStage faultStage)
        {
            NormalIntegratedLearningContext context = Context("resume-" + faultStage);
            var operations = new IntegratedOperations
            {
                CandidateWins = 22,
                CrashOnceAt = faultStage,
            };
            var pipeline = new NormalIntegratedLearningPipeline();

            Assert.Throws<NormalSimulatedCrashException>(() =>
                pipeline.RunIsolated(context, operations));
            NormalIntegratedLearningRunResult resumed = pipeline.RunIsolated(context, operations);

            Assert.That(resumed.PreliminaryRejected, Is.False);
            Assert.That(resumed.StageStates.Values.All(x =>
                x == NormalIntegratedStageExecutionState.Completed), Is.True);
            Assert.That(context.State.ConfirmationAttemptCount, Is.EqualTo(1));
            Assert.That(context.AlphaLedger.Receipts.Count, Is.EqualTo(1));
            Assert.That(operations.CompletionCount, Is.EqualTo(1));
            Assert.That(operations.ProgressCommitCount, Is.EqualTo(1));
            Assert.That(operations.LeaseBalance, Is.Zero);
        }

        [TestCaseSource(nameof(AllStages))]
        public void EachStage_ReportedFailure_StopsWithoutCompletionAndReleasesLease(
            NormalIntegratedStage failureStage)
        {
            NormalIntegratedLearningContext context = Context("failure-" + failureStage);
            var operations = new IntegratedOperations
            {
                CandidateWins = 22,
                FailAt = failureStage,
            };
            var pipeline = new NormalIntegratedLearningPipeline();

            Assert.Throws<InvalidOperationException>(() =>
                pipeline.RunIsolated(context, operations));
            int committedBeforeResume = failureStage == NormalIntegratedStage.ReadOnlyPostflight ? 1 : 0;
            Assert.That(operations.CompletionCount, Is.EqualTo(committedBeforeResume));
            Assert.That(operations.ProgressCommitCount, Is.EqualTo(committedBeforeResume));
            Assert.That(operations.LeaseBalance, Is.Zero);

            operations.FailAt = null;
            NormalIntegratedLearningRunResult resumed = pipeline.RunIsolated(context, operations);
            Assert.That(resumed.StageStates.Values.All(x =>
                x == NormalIntegratedStageExecutionState.Completed), Is.True);
            Assert.That(operations.CompletionCount, Is.EqualTo(1));
            Assert.That(operations.ProgressCommitCount, Is.EqualTo(1));
            Assert.That(operations.LeaseBalance, Is.Zero);
        }

        [Test]
        public void PreliminaryRejection_CompletesAllRequiredStagesAndNoConfirmationResources()
        {
            NormalIntegratedLearningContext context = Context("reject-complete");
            var operations = new IntegratedOperations { CandidateWins = 21 };
            NormalIntegratedLearningRunResult result =
                new NormalIntegratedLearningPipeline().RunIsolated(context, operations);

            Assert.That(result.PreliminaryRejected, Is.True);
            Assert.That(operations.Count(NormalIntegratedStage.RunConfirmationPairs), Is.Zero);
            Assert.That(operations.Count(NormalIntegratedStage.DecideAdoptionStatistics), Is.Zero);
            Assert.That(context.AlphaLedger.Receipts, Is.Empty);
            Assert.That(context.State.ConfirmationAttemptCount, Is.Zero);
            Assert.That(operations.ConfirmationSeedUseCount, Is.Zero);
            Assert.That(operations.ChampionAdoptionCount, Is.Zero);
            Assert.That(operations.CheckpointDecisionCount, Is.EqualTo(1));
            Assert.That(operations.TransactionCommitCount, Is.EqualTo(1));
            Assert.That(operations.CompletionCount, Is.EqualTo(1));
            Assert.That(operations.ProgressCommitCount, Is.EqualTo(1));
            Assert.That(operations.PostflightCount, Is.EqualTo(1));
            Assert.That(result.StageStates[NormalIntegratedStage.RunConfirmationPairs],
                Is.EqualTo(NormalIntegratedStageExecutionState.NotRequired));
            Assert.That(result.StageStates[NormalIntegratedStage.DecideAdoptionStatistics],
                Is.EqualTo(NormalIntegratedStageExecutionState.NotRequired));
            Assert.That(context.SuiteRegistry.Assignments.Single(x =>
                x.Phase == NormalEvaluationPhase.Confirmation).State,
                Is.EqualTo(NormalSuiteAssignmentState.AbandonedBeforeStart));
        }

        [Test]
        public void SamePipeline_ReentrantSameIteration_IsRejected()
        {
            NormalIntegratedLearningContext context = Context("reentrant");
            var pipeline = new NormalIntegratedLearningPipeline();
            var operations = new IntegratedOperations { CandidateWins = 21 };
            operations.ReentrantAction = () => pipeline.RunIsolated(context, operations);
            pipeline.RunIsolated(context, operations);
            Assert.That(operations.ReentrantException, Is.TypeOf<InvalidOperationException>());
            Assert.That(operations.CompletionCount, Is.EqualTo(1));
        }

        [Test]
        public void CompletedIteration_SecondRunIsRejectedWithoutSecondCommit()
        {
            NormalIntegratedLearningContext context = Context("completed-rerun");
            var pipeline = new NormalIntegratedLearningPipeline();
            var operations = new IntegratedOperations { CandidateWins = 21 };
            pipeline.RunIsolated(context, operations);
            Assert.Throws<InvalidOperationException>(() => pipeline.RunIsolated(context, operations));
            Assert.That(operations.TransactionCommitCount, Is.EqualTo(1));
            Assert.That(operations.ProgressCommitCount, Is.EqualTo(1));
        }

        [Test]
        public void Transaction_StopAfterPrepared_RecoversAllBefore()
        {
            WithTempDirectory(root =>
            {
                TransactionFixture fixture = Transaction(root, "tx-prepared");
                Assert.Throws<NormalSimulatedCrashException>(() => fixture.Coordinator.ExecuteIsolated(
                    "iteration-51", fixture.TransactionId, DecisionSha, fixture.AlphaReceiptSha,
                    fixture.Payloads, (point, index) =>
                    {
                        if (point == NormalTransactionFaultPoint.AfterJournalPrepared)
                            throw new NormalSimulatedCrashException("after prepared");
                    }));
                string completion = fixture.Raw.ReadBinding(fixture.TransactionId).CompletionId;
                Assert.That(fixture.Coordinator.RecoverIsolated(fixture.TransactionId, completion),
                    Is.EqualTo(NormalTransactionRecoveryResult.RolledBack));
                fixture.AssertAllBefore();
            });
        }

        [TestCaseSource(nameof(TenRoleIndexes))]
        public void Transaction_StopAfterEachRoleReplacement_RecoversAtomicState(int stopIndex)
        {
            WithTempDirectory(root =>
            {
                TransactionFixture fixture = Transaction(root, "tx-role-" + stopIndex);
                Assert.Throws<NormalSimulatedCrashException>(() => fixture.Coordinator.ExecuteIsolated(
                    "iteration-51", fixture.TransactionId, DecisionSha, fixture.AlphaReceiptSha,
                    fixture.Payloads, (point, index) =>
                    {
                        if (point == NormalTransactionFaultPoint.AfterFileReplaced && index == stopIndex)
                            throw new NormalSimulatedCrashException("after role");
                    }));
                string completion = fixture.Raw.ReadBinding(fixture.TransactionId).CompletionId;
                NormalTransactionRecoveryResult result = fixture.Coordinator.RecoverIsolated(
                    fixture.TransactionId, completion);
                if (stopIndex == 9)
                {
                    Assert.That(result, Is.EqualTo(NormalTransactionRecoveryResult.Committed));
                    fixture.AssertAllAfter();
                }
                else
                {
                    Assert.That(result, Is.EqualTo(NormalTransactionRecoveryResult.RolledBack));
                    fixture.AssertAllBefore();
                }
            });
        }

        [Test]
        public void Transaction_StopAfterAllVerified_CommitsForward()
        {
            WithTempDirectory(root =>
            {
                TransactionFixture fixture = Transaction(root, "tx-verified");
                Assert.Throws<NormalSimulatedCrashException>(() => fixture.Coordinator.ExecuteIsolated(
                    "iteration-51", fixture.TransactionId, DecisionSha, fixture.AlphaReceiptSha,
                    fixture.Payloads, (point, index) =>
                    {
                        if (point == NormalTransactionFaultPoint.AfterAllVerified)
                            throw new NormalSimulatedCrashException("after verified");
                    }));
                string completion = fixture.Raw.ReadBinding(fixture.TransactionId).CompletionId;
                Assert.That(fixture.Coordinator.RecoverIsolated(fixture.TransactionId, completion),
                    Is.EqualTo(NormalTransactionRecoveryResult.Committed));
                fixture.AssertAllAfter();
            });
        }

        [Test]
        public void Transaction_NormalReturn_IsCommittedAndRepeatRecoveryIsIdempotent()
        {
            WithTempDirectory(root =>
            {
                TransactionFixture fixture = Transaction(root, "tx-committed");
                NormalIntegratedTransactionResult result = fixture.Coordinator.ExecuteIsolated(
                    "iteration-51", fixture.TransactionId, DecisionSha, fixture.AlphaReceiptSha,
                    fixture.Payloads);
                Assert.That(fixture.Coordinator.RecoverIsolated(
                    fixture.TransactionId, result.CompletionId),
                    Is.EqualTo(NormalTransactionRecoveryResult.Committed));
                Assert.That(fixture.Coordinator.RecoverIsolated(
                    fixture.TransactionId, result.CompletionId),
                    Is.EqualTo(NormalTransactionRecoveryResult.Committed));
                fixture.AssertAllAfter();
            });
        }

        [TestCaseSource(nameof(TenRoleIndexes))]
        public void Recovery_StopAfterEachBackupRestore_CanRecoverAgain(int stopIndex)
        {
            WithTempDirectory(root =>
            {
                TransactionFixture fixture = MixedTransaction(root, "recover-role-" + stopIndex);
                string completion = fixture.Raw.ReadBinding(fixture.TransactionId).CompletionId;
                Assert.Throws<NormalSimulatedCrashException>(() => fixture.Coordinator.RecoverIsolated(
                    fixture.TransactionId, completion, (point, index) =>
                    {
                        if (point == NormalTransactionRecoveryFaultPoint.AfterBackupRestored
                            && index == stopIndex)
                            throw new NormalSimulatedCrashException("recovery stop");
                    }));
                Assert.That(fixture.Coordinator.RecoverIsolated(fixture.TransactionId, completion),
                    Is.EqualTo(NormalTransactionRecoveryResult.RolledBack));
                fixture.AssertAllBefore();
            });
        }

        [Test]
        public void Recovery_StopAfterAllBackups_CanRecoverAgain()
        {
            WithTempDirectory(root =>
            {
                TransactionFixture fixture = MixedTransaction(root, "recover-all");
                string completion = fixture.Raw.ReadBinding(fixture.TransactionId).CompletionId;
                Assert.Throws<NormalSimulatedCrashException>(() => fixture.Coordinator.RecoverIsolated(
                    fixture.TransactionId, completion, (point, index) =>
                    {
                        if (point == NormalTransactionRecoveryFaultPoint.AfterAllBackupsRestored)
                            throw new NormalSimulatedCrashException("after all backups");
                    }));
                Assert.That(fixture.Coordinator.RecoverIsolated(fixture.TransactionId, completion),
                    Is.EqualTo(NormalTransactionRecoveryResult.RolledBack));
                fixture.AssertAllBefore();
            });
        }

        [TestCase("state.safe")]
        [TestCase("plan.safe")]
        [TestCase("binding.safe")]
        public void Recovery_MissingJournalComponent_StopsSafely(string relativePath)
        {
            WithTempDirectory(root =>
            {
                TransactionFixture fixture = MixedTransaction(root, "missing-" + relativePath.Replace('.', '-'));
                string completion = fixture.Raw.ReadBinding(fixture.TransactionId).CompletionId;
                File.Delete(Path.Combine(fixture.Journal, fixture.TransactionId, relativePath));
                Assert.Catch<Exception>(() => fixture.Coordinator.RecoverIsolated(
                    fixture.TransactionId, completion));
            });
        }

        [TestCase("state.safe")]
        [TestCase("plan.safe")]
        [TestCase("binding.safe")]
        public void Recovery_CorruptJournalComponent_StopsSafely(string relativePath)
        {
            WithTempDirectory(root =>
            {
                TransactionFixture fixture = MixedTransaction(root, "corrupt-" + relativePath.Replace('.', '-'));
                string completion = fixture.Raw.ReadBinding(fixture.TransactionId).CompletionId;
                File.WriteAllText(Path.Combine(fixture.Journal, fixture.TransactionId, relativePath), "corrupt");
                Assert.Catch<Exception>(() => fixture.Coordinator.RecoverIsolated(
                    fixture.TransactionId, completion));
            });
        }

        [TestCaseSource(nameof(TenRoleIndexes))]
        public void Recovery_MissingEachBackup_StopsSafely(int backupIndex)
        {
            WithTempDirectory(root =>
            {
                TransactionFixture fixture = MixedTransaction(root, "missing-backup-" + backupIndex);
                string completion = fixture.Raw.ReadBinding(fixture.TransactionId).CompletionId;
                File.Delete(Path.Combine(fixture.Journal, fixture.TransactionId, "backups",
                    backupIndex.ToString("D4") + ".bak"));
                Assert.Throws<InvalidDataException>(() => fixture.Coordinator.RecoverIsolated(
                    fixture.TransactionId, completion));
            });
        }

        [Test]
        public void Recovery_WrongCompletionId_StopsBeforeMutation()
        {
            WithTempDirectory(root =>
            {
                TransactionFixture fixture = MixedTransaction(root, "wrong-completion");
                Assert.Throws<InvalidOperationException>(() => fixture.Coordinator.RecoverIsolated(
                    fixture.TransactionId, new string('F', 64)));
            });
        }

        [Test]
        public void Transaction_ReusedIdIsRejected()
        {
            WithTempDirectory(root =>
            {
                TransactionFixture fixture = Transaction(root, "reused-id");
                fixture.Coordinator.ExecuteIsolated(
                    "iteration-51", fixture.TransactionId, DecisionSha, fixture.AlphaReceiptSha,
                    fixture.Payloads);
                Assert.Throws<IOException>(() => fixture.Coordinator.ExecuteIsolated(
                    "iteration-51", fixture.TransactionId, DecisionSha, fixture.AlphaReceiptSha,
                    fixture.Payloads));
            });
        }

        [Test]
        public void AlphaAuthority_IsNeverPartOfRollbackPayloads()
        {
            WithTempDirectory(root =>
            {
                string path = Path.Combine(root, "alpha.mock");
                File.WriteAllText(path, "before");
                Assert.Throws<InvalidOperationException>(() =>
                    new NormalIntegratedPreparedPayload("alpha-authority", path, "after"));
            });
        }

        private static TransactionFixture Transaction(string root, string transactionId)
        {
            return new TransactionFixture(root, transactionId);
        }

        private static TransactionFixture MixedTransaction(string root, string transactionId)
        {
            TransactionFixture fixture = Transaction(root, transactionId);
            Assert.Throws<NormalSimulatedCrashException>(() => fixture.Coordinator.ExecuteIsolated(
                "iteration-51", fixture.TransactionId, DecisionSha, fixture.AlphaReceiptSha,
                fixture.Payloads, (point, index) =>
                {
                    if (point == NormalTransactionFaultPoint.AfterFileReplaced && index == 0)
                        throw new NormalSimulatedCrashException("mixed");
                }));
            return fixture;
        }

        private sealed class TransactionFixture
        {
            public string Root { get; }
            public string Journal { get; }
            public string TransactionId { get; }
            public string AlphaReceiptSha { get; }
            public NormalIntegratedPreparedPayload[] Payloads { get; }
            public NormalIntegratedTransactionCoordinator Coordinator { get; }
            public NormalMultiFileUpdateCoordinator Raw { get; }

            public TransactionFixture(string root, string transactionId)
            {
                Root = root;
                Journal = Path.Combine(root, "journal");
                TransactionId = transactionId;
                Payloads = NormalIntegratedTransactionCoordinator.RequiredRoles.Select(role =>
                {
                    string path = Path.Combine(root, role + ".mock");
                    File.WriteAllText(path, "before-" + role);
                    return new NormalIntegratedPreparedPayload(role, path, "after-" + role);
                }).ToArray();
                Coordinator = new NormalIntegratedTransactionCoordinator(root, Journal);
                Raw = new NormalMultiFileUpdateCoordinator(Journal);
                var ledger = new NormalMonotonicAlphaLedger();
                AlphaReceiptSha = ledger.Reserve(
                    "eval-" + transactionId, CandidateSha, 1, 0.025d).ReceiptSha256;
            }

            public void AssertAllBefore()
            {
                foreach (NormalIntegratedPreparedPayload payload in Payloads)
                    Assert.That(File.ReadAllText(payload.TargetPath), Is.EqualTo("before-" + payload.Role));
            }

            public void AssertAllAfter()
            {
                foreach (NormalIntegratedPreparedPayload payload in Payloads)
                    Assert.That(File.ReadAllText(payload.TargetPath), Does.EndWith("after-" + payload.Role));
            }
        }

        private static NormalIntegratedLearningContext Context(string iterationId)
        {
            return new NormalIntegratedLearningContext(
                iterationId,
                NormalIntegratedLearningSettings.CreateStage5F2Simulation(),
                NormalIntegrationState.CreateApprovedStage5F2Initial(ModelSha),
                new NormalEvaluationSuiteRegistry(),
                new NormalMonotonicAlphaLedger(),
                new NormalInMemoryPreliminaryBranchStore());
        }

        private static NormalEvaluationSuiteAssignment Assignment(
            string id, NormalEvaluationPhase phase, string seedSha)
        {
            bool preliminary = phase == NormalEvaluationPhase.Preliminary;
            NormalIntegratedLearningSettings settings =
                NormalIntegratedLearningSettings.CreateStage5F2Simulation();
            return new NormalEvaluationSuiteAssignment(
                id,
                51,
                CandidateSha,
                preliminary ? NormalIntegratedLearningSettings.PreliminarySuiteId
                    : NormalIntegratedLearningSettings.ConfirmationSuiteId,
                preliminary ? NormalIntegratedLearningSettings.PreliminarySuiteSha256
                    : NormalIntegratedLearningSettings.ConfirmationSuiteSha256,
                phase,
                true,
                seedSha,
                settings.FormalEvaluationProfile.Fingerprint);
        }

        private static PairedEvaluationSummary PreliminarySummary(int candidateWins)
        {
            const int pairs = 20;
            List<string> pairIds = Enumerable.Range(0, pairs)
                .Select(i => "f3-pair-" + i.ToString("D2")).ToList();
            List<int> seeds = Enumerable.Range(0, pairs).Select(i => 520000000 + i).ToList();
            var games = new List<PairedEvaluationGameObservation>();
            int gameIndex = 0;
            for (int pairIndex = 0; pairIndex < pairs; pairIndex++)
            {
                for (int seatIndex = 0; seatIndex < 2; seatIndex++)
                {
                    string pair = pairIds[pairIndex];
                    PairedEvaluationOutcome outcome = gameIndex < candidateWins
                        ? PairedEvaluationOutcome.CandidateWin
                        : PairedEvaluationOutcome.IncumbentWin;
                    games.Add(new PairedEvaluationGameObservation(
                        pair,
                        pair + "-" + seatIndex,
                        (PairedEvaluationSeat)seatIndex,
                        outcome,
                        true,
                        true,
                        pair + "-" + seatIndex));
                    gameIndex++;
                }
            }
            var identity = new PairedEvaluationDatasetIdentity(
                "preliminary-eval-f3",
                "candidate-f3",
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

        private sealed class IntegratedOperations : INormalIntegratedLearningOperations
        {
            public int CandidateWins = 22;
            public NormalIntegratedStage? CrashOnceAt;
            public NormalIntegratedStage? FailAt;
            public Action ReentrantAction;
            public Exception ReentrantException;
            public readonly List<NormalIntegratedStage> Calls = new List<NormalIntegratedStage>();
            public int LeaseBalance;
            public int ConfirmationSeedUseCount;
            public int ChampionAdoptionCount;
            public int CheckpointDecisionCount;
            public int TransactionCommitCount;
            public int CompletionCount;
            public int ProgressCommitCount;
            public int PostflightCount;
            private bool crashed;
            private bool reentered;
            private bool transactionCommitted;
            private bool completionCommitted;

            public bool IsIsolatedSimulation => true;

            public int Count(NormalIntegratedStage stage) => Calls.Count(x => x == stage);

            public void AcquireSingleRunLease(string iterationId)
            {
                LeaseBalance++;
            }

            public void ReleaseSingleRunLease(string iterationId)
            {
                LeaseBalance--;
            }

            public NormalIntegratedStageResult Execute(
                NormalIntegratedStage stage,
                NormalIntegratedLearningContext context)
            {
                Calls.Add(stage);
                if (ReentrantAction != null && !reentered)
                {
                    reentered = true;
                    try { ReentrantAction(); }
                    catch (Exception ex) { ReentrantException = ex; }
                }
                if (CrashOnceAt == stage && !crashed)
                {
                    crashed = true;
                    throw new NormalSimulatedCrashException("stage crash " + stage);
                }
                if (FailAt == stage)
                    return new NormalIntegratedStageResult(false, "stage failure " + stage);

                if (stage == NormalIntegratedStage.ReserveEvaluationSuites)
                {
                    if (context.SuiteRegistry.Assignments.Count == 0)
                    {
                        context.SuiteRegistry.Reserve(Assignment(
                            "preliminary-eval-f3", NormalEvaluationPhase.Preliminary, SeedSha));
                        context.SuiteRegistry.Reserve(Assignment(
                            "confirmation-eval-f3", NormalEvaluationPhase.Confirmation,
                            ConfirmationSeedSha));
                    }
                    return NormalIntegratedStageResult.Success("reserved");
                }
                if (stage == NormalIntegratedStage.RunPreliminaryPairs)
                {
                    PairedEvaluationSummary summary = PreliminarySummary(CandidateWins);
                    return new NormalIntegratedStageResult(
                        true,
                        "preliminary",
                        completePairCount: summary.CompletePairCount,
                        preliminaryDecision: new NormalAdoptionDecisionEngine().DecidePreliminary(summary));
                }
                if (stage == NormalIntegratedStage.RunConfirmationPairs)
                {
                    ConfirmationSeedUseCount++;
                    return new NormalIntegratedStageResult(
                        true, "confirmation", completePairCount: 100);
                }
                if (stage == NormalIntegratedStage.DecideAdoptionStatistics)
                {
                    ChampionAdoptionCount++;
                    return new NormalIntegratedStageResult(
                        true, "adoption", adoptionRequested: true);
                }
                if (stage == NormalIntegratedStage.DecideCheckpoint)
                    CheckpointDecisionCount++;
                if (stage == NormalIntegratedStage.ExecuteBoundTransaction && !transactionCommitted)
                {
                    transactionCommitted = true;
                    TransactionCommitCount++;
                }
                if (stage == NormalIntegratedStage.FinalizeCompletion && !completionCommitted)
                {
                    completionCommitted = true;
                    CompletionCount++;
                    ProgressCommitCount++;
                }
                if (stage == NormalIntegratedStage.ReadOnlyPostflight)
                    PostflightCount++;
                return NormalIntegratedStageResult.Success(stage.ToString());
            }
        }

        private static void WithTempDirectory(Action<string> action)
        {
            string path = Path.Combine(
                Path.GetTempPath(), "goryujin-stage5f3-revalidation-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            try { action(path); }
            finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
        }
    }
}
