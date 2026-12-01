using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Goryujin.AI.Tests
{
    public sealed class NormalRecoveryManagementTests
    {
        private static readonly string A = new string('A', 64);
        private static readonly string B = new string('B', 64);
        private static readonly string C = new string('C', 64);
        private static readonly string D = new string('D', 64);
        private static readonly string E = new string('E', 64);
        private static readonly string F = new string('F', 64);
        private readonly List<string> temporaryDirectories = new List<string>();

        [TearDown]
        public void TearDown()
        {
            foreach (string path in temporaryDirectories)
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            temporaryDirectories.Clear();
        }

        [Test]
        public void Progress_DefinesFifteenStagesAndDistinctNotRequiredState()
        {
            Assert.That(Enum.GetValues(typeof(NormalLearningStage)).Length, Is.EqualTo(15));
            NormalIterationRecoveryProgress progress = Progress();
            progress.MarkNotRequired(NormalLearningStage.ConfirmationEvaluation, "preliminary failed");
            Assert.That(progress.Stages[NormalLearningStage.ConfirmationEvaluation].Status,
                Is.EqualTo(NormalWorkStatus.NotRequired));
            Assert.That(progress.Stages[NormalLearningStage.ConfirmationEvaluation].Status,
                Is.Not.EqualTo(NormalWorkStatus.Completed));
        }

        [Test]
        public void Progress_InterruptResumeAndAbnormalRecoveryAreExplicit()
        {
            NormalIterationRecoveryProgress progress = Progress();
            progress.Start(NormalLearningStage.SelfPlayGeneration);
            progress.Interrupt(NormalLearningStage.SelfPlayGeneration, "stop");
            progress.AwaitResume(NormalLearningStage.SelfPlayGeneration, "ready");
            progress.Start(NormalLearningStage.SelfPlayGeneration);
            progress.MarkAbnormal(NormalLearningStage.CandidateModelGeneration, "broken output");
            progress.AwaitRecovery(NormalLearningStage.CandidateModelGeneration, "restore required");
            Assert.That(progress.Stages[NormalLearningStage.SelfPlayGeneration].Status,
                Is.EqualTo(NormalWorkStatus.Running));
            Assert.That(progress.Stages[NormalLearningStage.CandidateModelGeneration].Status,
                Is.EqualTo(NormalWorkStatus.RecoveryPending));
        }

        [Test]
        public void Progress_FinalizationRequiresAllStagesAndIsIdempotent()
        {
            NormalIterationRecoveryProgress progress = Progress();
            Assert.Throws<InvalidOperationException>(() => progress.TryFinalize("finish-51"));
            foreach (NormalLearningStage stage in Enum.GetValues(typeof(NormalLearningStage)))
            {
                if (stage != NormalLearningStage.IterationCompletion)
                {
                    progress.MarkNotRequired(stage, "mock verification");
                }
            }
            Assert.That(progress.TryFinalize("finish-51"), Is.True);
            Assert.That(progress.TryFinalize("finish-51"), Is.False);
            Assert.Throws<InvalidOperationException>(() => progress.TryFinalize("different"));
        }

        [Test]
        public void Progress_CountsDoNotDoubleIncrement()
        {
            NormalIterationRecoveryProgress progress = Progress();
            Assert.That(progress.RecordSelfPlayCompletion("sp-1"), Is.True);
            Assert.That(progress.RecordSelfPlayCompletion("sp-1"), Is.False);
            Assert.That(progress.RecordEvaluationPairCompletion(NormalEvaluationPhase.Preliminary, "pair-1"), Is.True);
            Assert.That(progress.RecordEvaluationPairCompletion(NormalEvaluationPhase.Preliminary, "pair-1"), Is.False);
            Assert.That(progress.CompletedSelfPlayCount, Is.EqualTo(1));
            Assert.That(progress.CompletedPreliminaryPairCount, Is.EqualTo(1));
        }

        [Test]
        public void ProgressRepository_SaveLoadAndReplacePreserveConfirmedState()
        {
            string directory = TempDirectory();
            string path = Path.Combine(directory, "iteration-progress.safe");
            NormalRecoveryContext context = Context();
            NormalIterationRecoveryProgress progress = new NormalIterationRecoveryProgress(context);
            progress.Start(NormalLearningStage.Preparation);
            progress.Complete(NormalLearningStage.Preparation, "ready");
            progress.RecordSelfPlayCompletion("sp-1");
            var repository = new NormalIterationRecoveryRepository(
                path,
                Path.Combine(directory, "backups"));
            repository.SaveNew(progress);

            NormalIterationRecoveryProgress loaded = repository.Load(context);
            Assert.That(loaded.Stages[NormalLearningStage.Preparation].Status,
                Is.EqualTo(NormalWorkStatus.Completed));
            Assert.That(loaded.CompletedSelfPlayCount, Is.EqualTo(1));

            loaded.Start(NormalLearningStage.BaseModelVerification);
            loaded.Complete(NormalLearningStage.BaseModelVerification, "verified");
            repository.Replace(loaded, NormalSafeFileStore.FileSha256(path));
            Assert.That(repository.Load(context).Stages[NormalLearningStage.BaseModelVerification].Status,
                Is.EqualTo(NormalWorkStatus.Completed));
        }

        [Test]
        public void ResumeValidator_AllMatchingConditionsAllowResume()
        {
            NormalRecoveryContext context = Context();
            NormalIterationRecoveryProgress progress = new NormalIterationRecoveryProgress(context);
            NormalResumeValidationResult result = NormalResumeValidator.Validate(context, Context(), progress);
            Assert.That(result.CanResume, Is.True);
            Assert.That(result.NextStage, Is.EqualTo(NormalLearningStage.Preparation));
        }

        [Test]
        public void ResumeValidator_ModelSuiteAndSeedMismatchBlockResume()
        {
            NormalRecoveryContext expected = Context();
            NormalIterationRecoveryProgress progress = new NormalIterationRecoveryProgress(expected);
            NormalRecoveryContext actual = Context(baseSha: B, suiteSha: C, seedSha: D);
            NormalResumeValidationResult result = NormalResumeValidator.Validate(expected, actual, progress);
            Assert.That(result.CanResume, Is.False);
            Assert.That(result.Mismatches.Count, Is.GreaterThanOrEqualTo(3));
        }

        [Test]
        public void ResumeValidator_AbnormalStageBlocksAutomaticResume()
        {
            NormalRecoveryContext context = Context();
            NormalIterationRecoveryProgress progress = new NormalIterationRecoveryProgress(context);
            progress.MarkAbnormal(NormalLearningStage.BaseModelVerification, "sha mismatch");
            Assert.That(NormalResumeValidator.Validate(context, context, progress).CanResume, Is.False);
        }

        [Test]
        public void SelfPlayLedger_ReusesOnlyValidatedCompleteArtifacts()
        {
            NormalSelfPlayResumeLedger ledger = new NormalSelfPlayResumeLedger(new[]
            {
                new NormalSelfPlayWorkItem("sp-1", 101, A),
                new NormalSelfPlayWorkItem("sp-2", 102, A),
            });
            Assert.That(ledger.Record(new NormalSelfPlayArtifact("sp-1", 101, A, B, true, true)), Is.True);
            Assert.That(ledger.Record(new NormalSelfPlayArtifact("sp-1", 101, A, B, true, true)), Is.False);
            Assert.That(ledger.ValidatedCount, Is.EqualTo(1));
            Assert.That(ledger.GetPendingWork().Single().WorkId, Is.EqualTo("sp-2"));
        }

        [Test]
        public void SelfPlayLedger_RejectsChangedSeedOrConditions()
        {
            NormalSelfPlayResumeLedger ledger = new NormalSelfPlayResumeLedger(new[]
            {
                new NormalSelfPlayWorkItem("sp-1", 101, A),
            });
            Assert.Throws<InvalidOperationException>(() =>
                ledger.Record(new NormalSelfPlayArtifact("sp-1", 999, A, B, true, true)));
            Assert.Throws<InvalidOperationException>(() =>
                ledger.Record(new NormalSelfPlayArtifact("sp-1", 101, C, B, true, true)));
        }

        [Test]
        public void TrainingPlanner_RerunsCandidateFromVerifiedDataWhenPythonStateIsNotRecoverable()
        {
            NormalTrainingResumeDecision decision = NormalTrainingRecoveryPlanner.Decide(
                true, true, true, false, true);
            Assert.That(decision.Action, Is.EqualTo(NormalTrainingResumeAction.RegenerateCandidateFromVerifiedData));
            Assert.That(NormalTrainingRecoveryPlanner.Decide(false, false, false, false, true).Action,
                Is.EqualTo(NormalTrainingResumeAction.RegenerateIncompleteSelfPlay));
            Assert.That(NormalTrainingRecoveryPlanner.Decide(true, true, false, false, false).Action,
                Is.EqualTo(NormalTrainingResumeAction.ManualRecoveryRequired));
        }

        [Test]
        public void PairLedger_CompletePairIsSavedAndNotScheduledAgain()
        {
            NormalPairRecoveryIdentity identity = Pair("pair-01", 5001);
            NormalPairResumeLedger ledger = new NormalPairResumeLedger(new[] { identity });
            Assert.That(ledger.RecordAttempt(Attempt("try-1", identity, true, true, true, true, 0)), Is.True);
            Assert.That(ledger.PendingPairs(), Is.Empty);
            Assert.That(ledger.CompletedPairsForFormalAggregation().Count, Is.EqualTo(1));
            Assert.Throws<InvalidOperationException>(() =>
                ledger.RecordAttempt(Attempt("try-2", identity, true, true, true, true, 0)));
        }

        [Test]
        public void PairLedger_IncompletePairRerunsBothGamesWithSameIdentity()
        {
            NormalPairRecoveryIdentity identity = Pair("pair-01", 5001);
            NormalPairResumeLedger ledger = new NormalPairResumeLedger(new[] { identity });
            ledger.RecordAttempt(Attempt("try-1", identity, true, true, false, false, 0));
            NormalPairRecoveryIdentity pending = ledger.PendingPairs().Single();
            Assert.That(pending.Fingerprint(), Is.EqualTo(identity.Fingerprint()));
            Assert.That(ledger.CompletedPairsForFormalAggregation(), Is.Empty);
        }

        [Test]
        public void PairLedger_RejectsChangedSeedAndDuplicateAttemptMutation()
        {
            NormalPairRecoveryIdentity identity = Pair("pair-01", 5001);
            NormalPairResumeLedger ledger = new NormalPairResumeLedger(new[] { identity });
            NormalPairAttemptRecord attempt = Attempt("try-1", identity, true, true, false, false, 0);
            Assert.That(ledger.RecordAttempt(attempt), Is.True);
            Assert.That(ledger.RecordAttempt(attempt), Is.False);
            Assert.Throws<InvalidOperationException>(() =>
                ledger.RecordAttempt(Attempt("try-1", identity, false, false, false, false, 1)));
            Assert.Throws<InvalidOperationException>(() =>
                ledger.RecordAttempt(Attempt("try-2", Pair("pair-01", 9999), true, true, true, true, 0)));
        }

        [Test]
        public void PairLedger_AbnormalHistoryCannotBeErasedBySuccessfulRetry()
        {
            NormalPairRecoveryIdentity identity = Pair("pair-01", 5001);
            NormalPairResumeLedger ledger = new NormalPairResumeLedger(new[] { identity });
            ledger.RecordAttempt(Attempt("try-1", identity, true, false, false, false, 1));
            ledger.RecordAttempt(Attempt("try-2", identity, true, true, true, true, 0));
            Assert.That(ledger.HasHistoricalAbnormality("pair-01"), Is.True);
            Assert.That(ledger.AttemptHistory().Count, Is.EqualTo(2));
            Assert.That(ledger.CompletedPairsForFormalAggregation(), Is.Empty);
        }

        [Test]
        public void PairLedger_OrderDoesNotAffectFormalPairOrdering()
        {
            NormalPairRecoveryIdentity first = Pair("pair-01", 5001);
            NormalPairRecoveryIdentity second = Pair("pair-02", 5002);
            NormalPairResumeLedger ledger = new NormalPairResumeLedger(new[] { second, first });
            ledger.RecordAttempt(Attempt("try-2", second, true, true, true, true, 0));
            ledger.RecordAttempt(Attempt("try-1", first, true, true, true, true, 0));
            CollectionAssert.AreEqual(
                new[] { "pair-01", "pair-02" },
                ledger.CompletedPairsForFormalAggregation().Select(x => x.Identity.PairId));
        }

        [Test]
        public void PairRepository_AttemptRecordsAreAppendOnlyAndIntegrityChecked()
        {
            NormalPairRecoveryIdentity identity = Pair("pair-01", 5001);
            NormalPairAttemptRecord attempt = Attempt("try-1", identity, true, true, false, false, 0);
            NormalPairRecoveryRepository repository = new NormalPairRecoveryRepository(TempDirectory());
            Assert.That(repository.SaveAttempt(attempt), Is.True);
            Assert.That(repository.SaveAttempt(attempt), Is.False);
            StringAssert.Contains(attempt.Fingerprint(), repository.ReadAttemptPayload(attempt));
            Assert.Throws<InvalidDataException>(() => repository.SaveAttempt(
                Attempt("try-1", identity, true, true, true, true, 0)));
        }

        [Test]
        public void SafeStore_WriteReadAndExistingFileProtection()
        {
            string directory = TempDirectory();
            string path = Path.Combine(directory, "progress.safe");
            NormalSafeFileStore.WriteNewEnvelope(path, "state-1");
            Assert.That(NormalSafeFileStore.ReadEnvelope(path), Is.EqualTo("state-1"));
            Assert.Throws<IOException>(() => NormalSafeFileStore.WriteNewEnvelope(path, "state-2"));
        }

        [Test]
        public void SafeStore_DetectsCorruption()
        {
            string path = Path.Combine(TempDirectory(), "progress.safe");
            NormalSafeFileStore.WriteNewEnvelope(path, "state-1");
            string text = File.ReadAllText(path).Replace("c3RhdGUtMQ==", "c3RhdGUtMg==");
            File.WriteAllText(path, text);
            Assert.Throws<InvalidDataException>(() => NormalSafeFileStore.ReadEnvelope(path));
        }

        [Test]
        public void SafeStore_TemporaryWriteFailurePreservesPriorState()
        {
            string directory = TempDirectory();
            string path = Path.Combine(directory, "progress.safe");
            NormalSafeFileStore.WriteNewEnvelope(path, "before");
            string beforeSha = NormalSafeFileStore.FileSha256(path);
            Assert.Throws<InvalidOperationException>(() => NormalSafeFileStore.ReplaceEnvelope(
                path,
                "after",
                beforeSha,
                Path.Combine(directory, "backup"),
                point =>
                {
                    if (point == NormalSafeWritePoint.AfterReplacement)
                    {
                        throw new InvalidOperationException("simulated");
                    }
                }));
            Assert.That(NormalSafeFileStore.ReadEnvelope(path), Is.EqualTo("before"));
        }

        [Test]
        public void SafeStore_FileLeaseBlocksConcurrentWriter()
        {
            string path = Path.Combine(TempDirectory(), "progress.safe");
            using (NormalSafeFileStore.AcquireLease(path))
            {
                Assert.Throws<IOException>(() => NormalSafeFileStore.AcquireLease(path));
            }
            using (NormalSafeFileStore.AcquireLease(path))
            {
                Assert.Pass();
            }
        }

        [Test]
        public void MultiFileTransaction_SuccessCommitsAllFiles()
        {
            TransactionFixture fixture = Transaction();
            fixture.Coordinator.Execute("tx-success", fixture.Updates);
            Assert.That(File.ReadAllText(fixture.Target1), Is.EqualTo("after-1"));
            Assert.That(File.ReadAllText(fixture.Target2), Is.EqualTo("after-2"));
            Assert.That(fixture.Coordinator.Recover("tx-success"), Is.EqualTo(NormalTransactionRecoveryResult.Committed));
        }

        [Test]
        public void MultiFileTransaction_MidUpdateCrashRollsBackAllFiles()
        {
            TransactionFixture fixture = Transaction();
            Assert.Throws<NormalSimulatedCrashException>(() => fixture.Coordinator.Execute(
                "tx-mid",
                fixture.Updates,
                (point, index) =>
                {
                    if (point == NormalTransactionFaultPoint.AfterFileReplaced && index == 0)
                    {
                        throw new NormalSimulatedCrashException("simulated crash");
                    }
                }));
            Assert.That(fixture.Coordinator.Recover("tx-mid"), Is.EqualTo(NormalTransactionRecoveryResult.RolledBack));
            Assert.That(File.ReadAllText(fixture.Target1), Is.EqualTo("before-1"));
            Assert.That(File.ReadAllText(fixture.Target2), Is.EqualTo("before-2"));
        }

        [Test]
        public void MultiFileTransaction_CrashAfterAllVerifiedCommitsForward()
        {
            TransactionFixture fixture = Transaction();
            Assert.Throws<NormalSimulatedCrashException>(() => fixture.Coordinator.Execute(
                "tx-forward",
                fixture.Updates,
                (point, index) =>
                {
                    if (point == NormalTransactionFaultPoint.AfterAllVerified)
                    {
                        throw new NormalSimulatedCrashException("simulated crash");
                    }
                }));
            Assert.That(fixture.Coordinator.Recover("tx-forward"), Is.EqualTo(NormalTransactionRecoveryResult.Committed));
            Assert.That(File.ReadAllText(fixture.Target1), Is.EqualTo("after-1"));
            Assert.That(File.ReadAllText(fixture.Target2), Is.EqualTo("after-2"));
        }

        [Test]
        public void AlphaReservation_InterruptedResumeDoesNotConsumeAgain()
        {
            NormalAlphaReservationLedger ledger = new NormalAlphaReservationLedger();
            Assert.That(ledger.Reserve("eval-1", A, 1, 0.025d), Is.True);
            ledger.MarkInterrupted("eval-1");
            Assert.That(ledger.Reserve("eval-1", A, 1, 0.025d), Is.False);
            Assert.That(ledger.Reservations.Count, Is.EqualTo(1));
        }

        [Test]
        public void AlphaReservation_CompletedAndAttemptNumberCannotBeReused()
        {
            NormalAlphaReservationLedger ledger = new NormalAlphaReservationLedger();
            ledger.Reserve("eval-1", A, 1, 0.025d);
            ledger.MarkCompleted("eval-1");
            Assert.Throws<InvalidOperationException>(() => ledger.Reserve("eval-1", A, 1, 0.025d));
            Assert.Throws<InvalidOperationException>(() => ledger.Reserve("eval-2", B, 1, 0.025d));
        }

        [Test]
        public void AlphaReservation_AbandonedOrRenamedEvaluationCannotReuseAlpha()
        {
            NormalAlphaReservationLedger ledger = new NormalAlphaReservationLedger();
            ledger.Reserve("eval-1", A, 1, 0.025d);
            ledger.MarkAbandoned("eval-1");
            Assert.Throws<InvalidOperationException>(() => ledger.Reserve("eval-1", A, 1, 0.025d));
            Assert.Throws<InvalidOperationException>(() => ledger.Reserve("eval-new", A, 2, 0.0125d));
        }

        [Test]
        public void ProtectedCommit_PreventsDuplicateIterationGenerationSeedAndAlphaUpdates()
        {
            NormalProtectedCommitLedger ledger = new NormalProtectedCommitLedger();
            foreach (NormalProtectedCommitKind kind in Enum.GetValues(typeof(NormalProtectedCommitKind)))
            {
                NormalProtectedCommit commit = new NormalProtectedCommit(
                    "op-" + kind,
                    kind,
                    "iteration-51",
                    1,
                    A);
                Assert.That(ledger.TryCommit(commit), Is.True);
                Assert.That(ledger.TryCommit(commit), Is.False);
                Assert.That(ledger.Sum(kind), Is.EqualTo(1));
            }
        }

        [Test]
        public void StatusFormatter_ShowsCountsResumeDecisionAndNextStage()
        {
            NormalRecoveryContext context = Context();
            NormalIterationRecoveryProgress progress = new NormalIterationRecoveryProgress(context);
            progress.RecordSelfPlayCompletion("sp-1");
            progress.RecordEvaluationPairCompletion(NormalEvaluationPhase.Preliminary, "pair-1");
            string status = NormalRecoveryStatusFormatter.Format(
                progress,
                NormalResumeValidator.Validate(context, context, progress),
                100,
                20);
            StringAssert.Contains("1/100", status);
            StringAssert.Contains("1/20", status);
            StringAssert.Contains(NormalLearningStage.Preparation.ToString(), status);
        }

        [Test]
        public void Stage5E_RemainsDisconnectedFromExistingTrainingWindow()
        {
            string path = Path.Combine(
                Directory.GetParent(Application.dataPath).FullName,
                "Assets", "Editor", "AI", "IterativeLearningWindow.cs");
            string source = File.ReadAllText(path);
            StringAssert.DoesNotContain("NormalIterationRecoveryProgress", source);
            StringAssert.DoesNotContain("NormalMultiFileUpdateCoordinator", source);
            StringAssert.DoesNotContain("NormalPairResumeLedger", source);
        }

        private NormalIterationRecoveryProgress Progress()
        {
            return new NormalIterationRecoveryProgress(Context());
        }

        private static NormalRecoveryContext Context(
            string baseSha = null,
            string suiteSha = null,
            string seedSha = null)
        {
            return new NormalRecoveryContext(
                51,
                "iteration-51",
                "base",
                baseSha ?? A,
                "champion",
                B,
                "checkpoint",
                C,
                D,
                "formal-evaluation-v1",
                E,
                "stage5b2-confirmation",
                suiteSha ?? F,
                seedSha ?? A,
                "normal-adoption-decision-v1",
                "normal-checkpoint-management-v1",
                0,
                B);
        }

        private static NormalPairRecoveryIdentity Pair(string pairId, long seed)
        {
            return new NormalPairRecoveryIdentity(
                "evaluation-51",
                pairId,
                "opening-" + pairId,
                A,
                seed,
                "candidate",
                B,
                "champion",
                C,
                "formal-evaluation-v1",
                D);
        }

        private static NormalPairAttemptRecord Attempt(
            string attemptId,
            NormalPairRecoveryIdentity identity,
            bool firstCompleted,
            bool firstValid,
            bool secondCompleted,
            bool secondValid,
            int abnormalities)
        {
            return new NormalPairAttemptRecord(
                attemptId,
                identity,
                firstCompleted,
                firstValid,
                secondCompleted,
                secondValid,
                abnormalities,
                E);
        }

        private string TempDirectory()
        {
            string path = Path.Combine(Path.GetTempPath(), "goryujin-stage5e-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            temporaryDirectories.Add(path);
            return path;
        }

        private TransactionFixture Transaction()
        {
            string directory = TempDirectory();
            string target1 = Path.Combine(directory, "champion.mock");
            string target2 = Path.Combine(directory, "checkpoint.mock");
            string prepared1 = Path.Combine(directory, "champion.prepared");
            string prepared2 = Path.Combine(directory, "checkpoint.prepared");
            File.WriteAllText(target1, "before-1");
            File.WriteAllText(target2, "before-2");
            File.WriteAllText(prepared1, "after-1");
            File.WriteAllText(prepared2, "after-2");
            var updates = new List<NormalPlannedFileUpdate>
            {
                new NormalPlannedFileUpdate("champion", target1, prepared1),
                new NormalPlannedFileUpdate("checkpoint", target2, prepared2),
            };
            return new TransactionFixture(
                target1,
                target2,
                updates,
                new NormalMultiFileUpdateCoordinator(Path.Combine(directory, "journal")));
        }

        private sealed class TransactionFixture
        {
            public string Target1 { get; }
            public string Target2 { get; }
            public IReadOnlyList<NormalPlannedFileUpdate> Updates { get; }
            public NormalMultiFileUpdateCoordinator Coordinator { get; }

            public TransactionFixture(
                string target1,
                string target2,
                IReadOnlyList<NormalPlannedFileUpdate> updates,
                NormalMultiFileUpdateCoordinator coordinator)
            {
                Target1 = target1;
                Target2 = target2;
                Updates = updates;
                Coordinator = coordinator;
            }
        }
    }
}
