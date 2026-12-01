using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Goryujin.AI.Tests
{
    public sealed class NormalCheckpointManagementTests
    {
        private const string CandidateId = "candidate-model";
        private const string ChampionId = "champion-model";
        private static readonly string CandidateSha = new string('A', 64);
        private static readonly string ChampionSha = new string('B', 64);
        private static readonly string CheckpointSha = new string('C', 64);
        private static readonly string SuiteSha = new string('D', 64);
        private static readonly string ConfirmationSuiteSha = new string('E', 64);

        private enum PairPattern
        {
            CandidateSweep,
            Split,
            IncumbentSweep,
            CandidateWinAndDraw,
            IncumbentWinAndDraw,
            Draws,
        }

        [Test]
        public void ModelStates_AreDistinctAndPreserveRequiredMetadata()
        {
            Array values = Enum.GetValues(typeof(NormalManagedModelState));
            Assert.That(values.Length, Is.EqualTo(7));
            Assert.That(values.Cast<NormalManagedModelState>().Distinct().Count(), Is.EqualTo(7));

            var evaluation = new NormalModelEvaluationReference(
                "eval-1",
                NormalDecisionStage.Preliminary,
                20,
                0.55d,
                new string('F', 64));
            NormalManagedModelRecord model = Model(
                CandidateId,
                CandidateSha,
                NormalManagedModelState.PreliminaryPassed,
                generation: 2,
                parentId: "checkpoint-model",
                parentSha: CheckpointSha,
                evaluations: new[] { evaluation });

            Assert.That(model.ModelId, Is.EqualTo(CandidateId));
            Assert.That(model.Sha256, Is.EqualTo(CandidateSha));
            Assert.That(model.TrainingIteration, Is.EqualTo(51));
            Assert.That(model.ParentModelId, Is.EqualTo("checkpoint-model"));
            Assert.That(model.TrainingStartChampionId, Is.EqualTo(ChampionId));
            Assert.That(model.Generation, Is.EqualTo(2));
            Assert.That(model.Evaluations.Single().CandidateWinRate, Is.EqualTo(0.55d));
            Assert.That(model.StateReason, Is.Not.Empty);
            Assert.That(model.StoragePath, Is.Not.Empty);
        }

        [Test]
        public void Settings_DefaultToFiftyPercentAndFiveGenerations_AndRejectInvalidValues()
        {
            NormalCheckpointManagementSettings settings = NormalCheckpointManagementSettings.Default;
            Assert.That(settings.MinimumCandidateWinRate, Is.EqualTo(0.50d));
            Assert.That(settings.MaximumConsecutiveGenerations, Is.EqualTo(5));
            Assert.That(settings.RequiredPreliminaryPairCount, Is.EqualTo(20));
            Assert.That(settings.CriteriaVersion, Is.EqualTo("normal-checkpoint-management-v1"));

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new NormalCheckpointManagementSettings("v", 0.49d, 5, 20));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new NormalCheckpointManagementSettings("v", 0.50d, 0, 20));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new NormalCheckpointManagementSettings("v", 0.50d, 5, 0));
            Assert.Throws<ArgumentException>(() =>
                new NormalManagedModelRecord(
                    "bad", "not-a-sha", DateTimeOffset.UtcNow, 1, string.Empty, string.Empty,
                    ChampionId, ChampionSha, 0, NormalManagedModelState.Candidate,
                    "reason", "model.json"));
        }

        [TestCase(49, NormalCheckpointAction.MaintainCheckpoint)]
        [TestCase(50, NormalCheckpointAction.CheckpointUpdateCandidate)]
        [TestCase(51, NormalCheckpointAction.CheckpointUpdateCandidate)]
        public void PreliminaryBoundary_ClosestRepresentableFortyGameRatesAreCorrect(
            int nominalPercent,
            NormalCheckpointAction expected)
        {
            List<PairPattern> patterns;
            if (nominalPercent == 49)
            {
                patterns = Repeat(PairPattern.CandidateSweep, 9)
                    .Concat(new[] { PairPattern.CandidateWinAndDraw })
                    .Concat(Repeat(PairPattern.IncumbentSweep, 10)).ToList(); // 48.75%
            }
            else if (nominalPercent == 50)
            {
                patterns = Repeat(PairPattern.CandidateSweep, 10)
                    .Concat(Repeat(PairPattern.IncumbentSweep, 10)).ToList(); // 50.00%
            }
            else
            {
                patterns = Repeat(PairPattern.CandidateSweep, 10)
                    .Concat(new[] { PairPattern.IncumbentWinAndDraw })
                    .Concat(Repeat(PairPattern.IncumbentSweep, 9)).ToList(); // 51.25%
            }

            PairedEvaluationSummary preliminary = BuildSummary(patterns, "pre-boundary", "pre-suite", SuiteSha);
            NormalCheckpointDecisionRecord decision = Engine().Decide(Input(preliminary));
            Assert.That(decision.Action, Is.EqualTo(expected));
            Assert.That(decision.CurrentGeneration, Is.EqualTo(1));
            Assert.That(decision.PlannedGeneration,
                Is.EqualTo(expected == NormalCheckpointAction.CheckpointUpdateCandidate ? 2 : 1));
        }

        [Test]
        public void IncompleteEvaluation_NeverAllowsCheckpointUpdate()
        {
            PairedEvaluationDataset dataset = CreateDataset(
                Repeat(PairPattern.CandidateSweep, 19),
                "incomplete",
                "pre-suite",
                SuiteSha,
                expectedPairCount: 20);
            PairedEvaluationSummary summary = PairedEvaluationStatistics.BuildSummary(dataset);
            NormalCheckpointDecisionRecord decision = Engine().Decide(Input(summary));
            Assert.That(decision.Action, Is.EqualTo(NormalCheckpointAction.PendingInsufficientEvaluation));
            Assert.That(decision.PlannedGeneration, Is.EqualTo(1));
        }

        [Test]
        public void AbnormalEvaluation_NeverAllowsCheckpointUpdate()
        {
            PairedEvaluationDataset dataset = CreateDataset(
                Repeat(PairPattern.CandidateSweep, 20),
                "abnormal",
                "pre-suite",
                SuiteSha,
                abnormalLastGame: true);
            PairedEvaluationSummary summary = PairedEvaluationStatistics.BuildSummary(dataset);
            NormalCheckpointDecisionRecord decision = Engine().Decide(Input(summary));
            Assert.That(summary.IllegalMoveCount, Is.EqualTo(1));
            Assert.That(decision.Action, Is.EqualTo(NormalCheckpointAction.UpdateProhibitedAbnormal));
        }

        [Test]
        public void ModelIdentityMismatch_NeverAllowsCheckpointUpdate()
        {
            PairedEvaluationSummary summary = BuildSummary(
                Repeat(PairPattern.CandidateSweep, 20),
                "identity",
                "pre-suite",
                SuiteSha,
                candidateSha: new string('9', 64));
            NormalCheckpointDecisionRecord decision = Engine().Decide(Input(summary));
            Assert.That(decision.Action, Is.EqualTo(NormalCheckpointAction.UpdateProhibitedAbnormal));
        }

        [Test]
        public void EvaluationContractMismatch_NeverAllowsCheckpointUpdate()
        {
            PairedEvaluationSummary summary = BuildSummary(
                Repeat(PairPattern.CandidateSweep, 20), "contract", "wrong-suite", SuiteSha);
            NormalCheckpointDecisionRecord decision = Engine().Decide(Input(summary));
            Assert.That(decision.Action, Is.EqualTo(NormalCheckpointAction.UpdateProhibitedAbnormal));
        }

        [Test]
        public void GenerationsOneThroughFiveAreDefined_AndSixIsPrevented()
        {
            for (int checkpointGeneration = 0; checkpointGeneration < 5; checkpointGeneration++)
            {
                PairedEvaluationSummary summary = BuildSummary(
                    Repeat(PairPattern.CandidateSweep, 20),
                    "generation-" + checkpointGeneration,
                    "pre-suite",
                    SuiteSha);
                NormalCheckpointDecisionRecord decision = Engine().Decide(
                    Input(summary, checkpointGeneration));
                Assert.That(decision.Action, Is.EqualTo(NormalCheckpointAction.CheckpointUpdateCandidate));
                Assert.That(decision.PlannedGeneration, Is.EqualTo(checkpointGeneration + 1));
            }

            NormalManagedModelRecord champion = Champion();
            NormalManagedModelRecord fifth = Checkpoint(5);
            NormalTrainingBaseDecision next = Engine().SelectNextTrainingBase(champion, fifth);
            Assert.That(next.RestartedFromChampion, Is.True);
            Assert.That(next.BaseModel, Is.SameAs(champion));
            Assert.That(next.NextGeneration, Is.EqualTo(1));

            PairedEvaluationSummary sixthSummary = BuildSummary(
                Repeat(PairPattern.CandidateSweep, 20), "generation-6", "pre-suite", SuiteSha);
            NormalCheckpointDecisionRecord sixth = Engine().Decide(Input(sixthSummary, 5));
            Assert.That(sixth.Action, Is.EqualTo(NormalCheckpointAction.RestartFromChampion));
            Assert.That(sixth.PlannedGeneration, Is.EqualTo(0));
        }

        [Test]
        public void ChampionChange_ResetsSeriesAndSelectsNewChampion()
        {
            NormalManagedModelRecord newChampion = Model(
                "new-champion",
                new string('1', 64),
                NormalManagedModelState.Champion,
                0,
                string.Empty,
                string.Empty,
                trainingChampionId: "new-champion",
                trainingChampionSha: new string('1', 64));
            NormalTrainingBaseDecision decision = Engine().SelectNextTrainingBase(newChampion, Checkpoint(3));
            Assert.That(decision.RestartedFromChampion, Is.True);
            Assert.That(decision.BaseModel.ModelId, Is.EqualTo("new-champion"));
            Assert.That(decision.NextGeneration, Is.EqualTo(1));
        }

        [Test]
        public void ReEvaluation_IsPureAndDoesNotDoubleIncrementGeneration()
        {
            PairedEvaluationSummary summary = BuildSummary(
                Repeat(PairPattern.CandidateSweep, 20), "repeat", "pre-suite", SuiteSha);
            NormalCheckpointDecisionInput input = Input(summary, checkpointGeneration: 3);
            NormalCheckpointDecisionRecord first = Engine().Decide(input);
            NormalCheckpointDecisionRecord second = Engine().Decide(input);
            Assert.That(first.PlannedGeneration, Is.EqualTo(4));
            Assert.That(second.PlannedGeneration, Is.EqualTo(4));
            Assert.That(second.CanonicalJson, Is.EqualTo(first.CanonicalJson));
            Assert.That(second.RecordSha256, Is.EqualTo(first.RecordSha256));
        }

        [Test]
        public void CompletedConfirmationBelowFiftyPercent_BlocksPreliminaryUpdate()
        {
            PairedEvaluationSummary preliminary = BuildSummary(
                Repeat(PairPattern.CandidateSweep, 20), "pre-good", "pre-suite", SuiteSha);
            PairedEvaluationSummary confirmation = BuildSummary(
                Repeat(PairPattern.CandidateSweep, 20)
                    .Concat(Repeat(PairPattern.IncumbentSweep, 30)),
                "confirm-decline",
                "confirm-suite",
                ConfirmationSuiteSha);
            NormalCheckpointDecisionRecord decision = Engine().Decide(
                Input(preliminary, confirmation: confirmation));
            Assert.That(confirmation.CandidateWinRate, Is.EqualTo(0.4d));
            Assert.That(decision.Action, Is.EqualTo(NormalCheckpointAction.MaintainCheckpoint));
        }

        [Test]
        public void FormalAdoptionPass_RemainsSeparateFromCheckpointAction()
        {
            PairedEvaluationSummary preliminary = BuildSummary(
                Repeat(PairPattern.CandidateSweep, 20), "pre-formal", "pre-suite", SuiteSha);
            PairedEvaluationSummary confirmation = BuildSummary(
                Repeat(PairPattern.CandidateSweep, 100),
                "confirm-formal",
                "confirm-suite",
                ConfirmationSuiteSha);
            var adoptionSettings = new NormalAdoptionDecisionSettings(
                "formal-test-v1", 20, 50, 100, 0.55d, 0.5d,
                500, 20261126, 0.95d, NormalAlphaSpendingPolicy.Default);
            var registry = new NormalEvaluationAttemptRegistry(
                "series", ChampionId, ChampionSha);
            NormalConfirmationAttempt attempt = registry.Reserve(confirmation.Identity);
            NormalAdoptionDecisionRecord formal =
                new NormalAdoptionDecisionEngine(adoptionSettings).DecideFinal(confirmation, attempt);
            Assert.That(formal.FormalAdoptionCriteriaMet, Is.True);

            NormalCheckpointDecisionRecord decision = Engine().Decide(
                Input(
                    preliminary,
                    confirmation: confirmation,
                    formal: formal,
                    candidateState: NormalManagedModelState.FormalAdoptionCriteriaPassed));
            Assert.That(decision.FormalAdoptionCriteriaMet, Is.True);
            Assert.That(decision.Action, Is.EqualTo(NormalCheckpointAction.CheckpointUpdateCandidate));
            Assert.That(decision.CanonicalJson, Does.Contain("formalAdoptionCriteriaMet"));
        }

        [Test]
        public void FormalAdoptionRecordWithoutConfirmation_IsRejected()
        {
            PairedEvaluationSummary preliminary = BuildSummary(
                Repeat(PairPattern.CandidateSweep, 20), "pre-missing-confirm", "pre-suite", SuiteSha);
            PairedEvaluationSummary confirmation = BuildSummary(
                Repeat(PairPattern.CandidateSweep, 100),
                "orphan-formal",
                "confirm-suite",
                ConfirmationSuiteSha);
            var adoptionSettings = new NormalAdoptionDecisionSettings(
                "formal-test-v1", 20, 50, 100, 0.55d, 0.5d,
                100, 20261126, 0.95d, NormalAlphaSpendingPolicy.Default);
            var registry = new NormalEvaluationAttemptRegistry(
                "series", ChampionId, ChampionSha);
            NormalAdoptionDecisionRecord formal = new NormalAdoptionDecisionEngine(adoptionSettings)
                .DecideFinal(confirmation, registry.Reserve(confirmation.Identity));

            NormalCheckpointDecisionRecord decision = Engine().Decide(
                Input(preliminary, formal: formal));
            Assert.That(decision.Action, Is.EqualTo(NormalCheckpointAction.UpdateProhibitedAbnormal));
        }

        [Test]
        public void AuthenticityOrIntegrityNotConfirmed_StaysPending()
        {
            PairedEvaluationSummary summary = BuildSummary(
                Repeat(PairPattern.CandidateSweep, 20), "auth", "pre-suite", SuiteSha);
            Assert.That(Engine().Decide(Input(summary, authentic: false)).Action,
                Is.EqualTo(NormalCheckpointAction.PendingInsufficientEvaluation));
            Assert.That(Engine().Decide(Input(summary, integrity: false)).Action,
                Is.EqualTo(NormalCheckpointAction.PendingInsufficientEvaluation));
        }

        [Test]
        public void DecisionRecord_IsReproducibleAndRefusesOverwrite()
        {
            PairedEvaluationSummary summary = BuildSummary(
                Repeat(PairPattern.CandidateSweep, 20), "record", "pre-suite", SuiteSha);
            NormalCheckpointDecisionRecord record = Engine().Decide(Input(summary));
            Assert.That(record.CanonicalJson, Does.Contain("checkpointModelSha256"));
            Assert.That(record.CanonicalJson, Does.Contain("criteriaVersion"));
            Assert.That(record.RecordSha256, Has.Length.EqualTo(64));

            string path = Path.Combine(Path.GetTempPath(), "stage5d-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                record.WriteNew(path);
                Assert.That(File.ReadAllText(path), Is.EqualTo(record.CanonicalJson));
                Assert.Throws<IOException>(() => record.WriteNew(path));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void ExistingChampionCheckpointAndProgressRemainCompatibleAndUnmodified()
        {
            string root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", ".."));
            string championPath = Path.Combine(root, "TrainingArtifacts", "champion.json");
            string checkpointPath = Path.Combine(root, "TrainingArtifacts", "symmetric_training_checkpoint.json");
            string progressPath = Path.Combine(root, "TrainingArtifacts", "iteration_state.json");
            PolicyValueModel champion = PolicyValueModel.Load(championPath);
            PolicyValueModel checkpoint = PolicyValueModel.Load(checkpointPath);

            Assert.That(champion.Id, Is.EqualTo("policy-value-20261123_095119_171"));
            Assert.That(checkpoint.Id, Is.EqualTo(champion.Id));
            Assert.That(NormalTrainingProgressStore.ComputeSha256(championPath),
                Is.EqualTo("934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E"));
            Assert.That(NormalTrainingProgressStore.ComputeSha256(checkpointPath),
                Is.EqualTo(NormalTrainingProgressStore.ComputeSha256(championPath)));
            Assert.That(File.ReadAllText(progressPath), Does.Contain("\"completedIterations\": 50"));
        }

        [Test]
        public void NewManagementEngine_IsNotConnectedToLegacyEvaluationOrUpdateAPIs()
        {
            Assert.That(typeof(ModelEvaluationRunner).GetMethods()
                .Any(x => x.ReturnType == typeof(NormalCheckpointDecisionRecord)), Is.False);
            Assert.That(typeof(NormalTrainingProgressStore).GetMethods()
                .Any(x => x.ReturnType == typeof(NormalCheckpointDecisionRecord)), Is.False);

            string root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", ".."));
            string legacySource = File.ReadAllText(
                Path.Combine(root, "Assets", "Editor", "AI", "IterativeLearningWindow.cs"));
            Assert.That(legacySource, Does.Not.Contain("NormalCheckpointManagementEngine"));
            Assert.That(legacySource, Does.Contain("MinimumCheckpointWinRate = 0.40d"));
        }

        private static NormalCheckpointManagementEngine Engine()
        {
            return new NormalCheckpointManagementEngine();
        }

        private static NormalCheckpointDecisionInput Input(
            PairedEvaluationSummary preliminary,
            int checkpointGeneration = 1,
            PairedEvaluationSummary confirmation = null,
            NormalAdoptionDecisionRecord formal = null,
            bool authentic = true,
            bool integrity = true,
            NormalManagedModelState candidateState = NormalManagedModelState.Candidate)
        {
            NormalManagedModelRecord checkpoint = Checkpoint(checkpointGeneration);
            NormalManagedModelRecord candidate = Model(
                CandidateId,
                CandidateSha,
                candidateState,
                checkpointGeneration + 1,
                checkpoint.ModelId,
                checkpoint.Sha256);
            return new NormalCheckpointDecisionInput(
                51,
                candidate,
                Champion(),
                checkpoint,
                preliminary,
                new NormalCheckpointEvaluationContract(
                    "pre-suite",
                    SuiteSha,
                    NormalSearchProfile.FormalAdoptionEvaluationProfileId,
                    NormalSearchProfile.FormalAdoptionEvaluationV1.SettingsSha256),
                authentic,
                integrity,
                confirmation,
                formal);
        }

        private static NormalManagedModelRecord Champion()
        {
            return Model(
                ChampionId,
                ChampionSha,
                NormalManagedModelState.Champion,
                0,
                string.Empty,
                string.Empty);
        }

        private static NormalManagedModelRecord Checkpoint(int generation)
        {
            return Model(
                "checkpoint-model",
                CheckpointSha,
                NormalManagedModelState.Checkpoint,
                generation,
                generation == 0 ? ChampionId : "parent-model",
                generation == 0 ? ChampionSha : new string('4', 64));
        }

        private static NormalManagedModelRecord Model(
            string id,
            string sha,
            NormalManagedModelState state,
            int generation,
            string parentId,
            string parentSha,
            string trainingChampionId = ChampionId,
            string trainingChampionSha = null,
            IEnumerable<NormalModelEvaluationReference> evaluations = null)
        {
            return new NormalManagedModelRecord(
                id,
                sha,
                new DateTimeOffset(2026, 11, 26, 0, 0, 0, TimeSpan.Zero),
                51,
                parentId,
                parentSha,
                trainingChampionId,
                trainingChampionSha ?? ChampionSha,
                generation,
                state,
                "test-state",
                "TrainingArtifacts/Models/" + id + ".json",
                evaluations);
        }

        private static PairedEvaluationSummary BuildSummary(
            IEnumerable<PairPattern> patterns,
            string evaluationId,
            string suiteId,
            string suiteSha,
            string candidateSha = null)
        {
            return PairedEvaluationStatistics.BuildSummary(
                CreateDataset(patterns, evaluationId, suiteId, suiteSha,
                    candidateSha: candidateSha));
        }

        private static PairedEvaluationDataset CreateDataset(
            IEnumerable<PairPattern> source,
            string evaluationId,
            string suiteId,
            string suiteSha,
            int? expectedPairCount = null,
            bool abnormalLastGame = false,
            string candidateSha = null)
        {
            List<PairPattern> patterns = source.ToList();
            int expected = expectedPairCount ?? patterns.Count;
            var identity = new PairedEvaluationDatasetIdentity(
                evaluationId,
                CandidateId,
                candidateSha ?? CandidateSha,
                ChampionId,
                ChampionSha,
                suiteId,
                suiteSha,
                new string(suiteId == "pre-suite" ? '6' : '7', 64),
                NormalSearchProfile.FormalAdoptionEvaluationProfileId,
                NormalSearchProfile.FormalAdoptionEvaluationV1.SettingsSha256);
            var pairIds = Enumerable.Range(1, expected)
                .Select(i => evaluationId + "-pair-" + i.ToString("D4")).ToList();
            var seeds = Enumerable.Range(1, expected).Select(i => 800000 + i).ToList();
            var games = new List<PairedEvaluationGameObservation>();
            for (int i = 0; i < patterns.Count; i++)
            {
                string pairId = pairIds[i];
                Outcomes(patterns[i], out PairedEvaluationOutcome first, out PairedEvaluationOutcome second);
                games.Add(Observation(pairId, pairId + "-A", PairedEvaluationSeat.CandidatePlayer1, first, false));
                bool abnormal = abnormalLastGame && i == patterns.Count - 1;
                games.Add(Observation(pairId, pairId + "-B", PairedEvaluationSeat.CandidatePlayer2, second, abnormal));
            }
            return new PairedEvaluationDataset(identity, pairIds, games, seeds);
        }

        private static PairedEvaluationGameObservation Observation(
            string pairId,
            string gameId,
            PairedEvaluationSeat seat,
            PairedEvaluationOutcome outcome,
            bool abnormal)
        {
            return abnormal
                ? new PairedEvaluationGameObservation(
                    pairId, gameId, seat, null,
                    isCompleted: true, isValid: false, gameFingerprint: gameId,
                    illegalMoveDetected: true)
                : new PairedEvaluationGameObservation(
                    pairId, gameId, seat, outcome,
                    isCompleted: true, isValid: true, gameFingerprint: gameId);
        }

        private static void Outcomes(
            PairPattern pattern,
            out PairedEvaluationOutcome first,
            out PairedEvaluationOutcome second)
        {
            switch (pattern)
            {
                case PairPattern.CandidateSweep:
                    first = second = PairedEvaluationOutcome.CandidateWin;
                    break;
                case PairPattern.Split:
                    first = PairedEvaluationOutcome.CandidateWin;
                    second = PairedEvaluationOutcome.IncumbentWin;
                    break;
                case PairPattern.IncumbentSweep:
                    first = second = PairedEvaluationOutcome.IncumbentWin;
                    break;
                case PairPattern.CandidateWinAndDraw:
                    first = PairedEvaluationOutcome.CandidateWin;
                    second = PairedEvaluationOutcome.Draw;
                    break;
                case PairPattern.IncumbentWinAndDraw:
                    first = PairedEvaluationOutcome.IncumbentWin;
                    second = PairedEvaluationOutcome.Draw;
                    break;
                default:
                    first = second = PairedEvaluationOutcome.Draw;
                    break;
            }
        }

        private static IEnumerable<PairPattern> Repeat(PairPattern value, int count)
        {
            return Enumerable.Repeat(value, count);
        }
    }
}
