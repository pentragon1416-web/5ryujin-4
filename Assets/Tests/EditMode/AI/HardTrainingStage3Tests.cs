using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Goryujin.GameCore;
using NUnit.Framework;

namespace Goryujin.AI.Tests
{
    public sealed class HardTrainingStage3Tests
    {
        private string temporaryRoot;

        [SetUp]
        public void SetUp()
        {
            temporaryRoot = Path.Combine(
                Path.GetTempPath(),
                "GoryujinHardTrainingTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporaryRoot);
        }

        [TearDown]
        public void TearDown()
        {
            if (!string.IsNullOrEmpty(temporaryRoot) && Directory.Exists(temporaryRoot))
            {
                Directory.Delete(temporaryRoot, true);
            }
        }

        [Test]
        public void ExistingHumanRecords_SelectsAll88OrHard71()
        {
            string directory = Path.GetFullPath(Path.Combine(
                "TrainingArtifacts",
                "Hard",
                "Human"));

            HumanTrainingSelection all = HumanTrainingDataSelector.Select(
                directory,
                HumanTrainingSelectionMode.AllHumanVsCpu,
                validateSamples: false);
            HumanTrainingSelection hard = HumanTrainingDataSelector.Select(
                directory,
                HumanTrainingSelectionMode.HardOnly,
                validateSamples: false);

            Assert.That(all.Files, Has.Count.EqualTo(88));
            Assert.That(all.HardFileCount, Is.EqualTo(71));
            Assert.That(all.NormalFileCount, Is.EqualTo(17));
            Assert.That(hard.Files, Has.Count.EqualTo(71));
            Assert.That(hard.Files.All(file => file.IsHardOpponent), Is.True);
        }

        [Test]
        public void ExistingHumanRecords_AllSamplesPassSchemaAndOutcomeValidation()
        {
            string directory = Path.GetFullPath(Path.Combine(
                "TrainingArtifacts",
                "Hard",
                "Human"));

            HumanTrainingSelection selection = HumanTrainingDataSelector.Select(
                directory,
                HumanTrainingSelectionMode.AllHumanVsCpu,
                validateSamples: true);

            Assert.That(selection.Files, Has.Count.EqualTo(88));
            Assert.That(selection.HardFileCount, Is.EqualTo(71));
            Assert.That(selection.NormalFileCount, Is.EqualTo(17));
        }

        [Test]
        public void ExistingHardCurrent_LoadsAndMatchesAdoptedHistory()
        {
            string hardRoot = Path.GetFullPath(Path.Combine(
                "TrainingArtifacts",
                "Hard"));
            var repository = new HardModelRepository(hardRoot);

            PolicyValueModel current = repository.LoadCurrentVerified();

            Assert.That(current.Id, Is.EqualTo("human-policy-20261104-150802"));
            Assert.That(
                current.VerifyEmbeddedPrediction(0.000000001d, out string message),
                Is.True,
                message);
        }

        [Test]
        public void HumanTrainingValidator_RejectsInvalidRecord()
        {
            string path = Path.Combine(temporaryRoot, "invalid.jsonl");
            File.WriteAllText(
                path,
                "{\"recordType\":\"metadata\",\"formatVersion\":1,"
                + "\"trainingDataVersion\":\"wrong-version\"}\n");

            Assert.That(
                () => HumanTrainingDataSelector.Validate(path, validateSamples: true),
                Throws.TypeOf<InvalidDataException>());
        }

        [Test]
        public void HumanTrainingRecorder_UsesHumanTurnsAndRejectsIllegalMovesByOfficialRules()
        {
            var state = new GameState();
            var rules = new GameRules();
            var recorder = new HumanPolicyTrainingRecorder();
            GameMove illegalFirstMove = GameMove.Place(PieceType.I, 0, 0, 0);

            Assert.That(rules.GetLegalMoves(state).Contains(illegalFirstMove), Is.False);
            Assert.That(
                () => recorder.RecordChoice(state, illegalFirstMove, rules),
                Throws.TypeOf<ArgumentException>());

            GameMove firstHumanMove = rules.GetLegalMoves(state).First(move => !move.IsPass);
            recorder.RecordChoice(state, firstHumanMove, rules);
            Assert.That(rules.TryApplyMove(state, firstHumanMove, out _), Is.True);

            GameMove aiMove = rules.GetLegalMoves(state).First(move => !move.IsPass);
            Assert.That(rules.TryApplyMove(state, aiMove, out _), Is.True);

            GameMove secondHumanMove = rules.GetLegalMoves(state).First(move => !move.IsPass);
            recorder.RecordChoice(state, secondHumanMove, rules);

            string path = Path.Combine(temporaryRoot, "valid-human.jsonl");
            int sampleCount = recorder.Save(
                path,
                winner: false,
                humanPlayer: false,
                opponentAgentId: "cpu-normal-test");
            HumanTrainingFile validated = HumanTrainingDataSelector.Validate(
                path,
                validateSamples: true);

            Assert.That(sampleCount, Is.EqualTo(4));
            Assert.That(validated.IsHardOpponent, Is.False);
            Assert.That(validated.HumanWon, Is.True);
        }

        [Test]
        public void HardPaths_KeepNormalAndHardStorageSeparated()
        {
            string normalPath = Path.Combine(temporaryRoot, "TrainingArtifacts", "champion.json");
            string hardRoot = Path.Combine(temporaryRoot, "TrainingArtifacts", "Hard");
            var paths = new HardTrainingPaths(hardRoot);

            Assert.That(paths.CurrentModelPath, Does.StartWith(Path.GetFullPath(hardRoot)));
            Assert.That(paths.HumanDirectory, Does.StartWith(Path.GetFullPath(hardRoot)));
            Assert.That(paths.CurrentModelPath, Is.Not.EqualTo(Path.GetFullPath(normalPath)));
            Assert.That(
                () => paths.RequireInside(normalPath, "テスト保存先"),
                Throws.TypeOf<InvalidOperationException>());
        }

        [Test]
        public void HardRepository_RejectsCandidateOutsideRuns()
        {
            ModelFixture fixture = CreateModelFixture();
            string outsideCandidate = Path.Combine(temporaryRoot, "outside-candidate.json");
            File.Copy(fixture.CandidatePath, outsideCandidate);

            Assert.That(
                () => fixture.Repository.Adopt(
                    outsideCandidate,
                    fixture.CandidateId,
                    fixture.IncumbentId),
                Throws.TypeOf<InvalidOperationException>());
            Assert.That(
                HardModelRepository.ComputeSha256(fixture.Repository.Paths.CurrentModelPath),
                Is.EqualTo(fixture.IncumbentHash));
        }

        [Test]
        public void ModelEvaluation_UsesFiftyFivePercentAndEqualSeats()
        {
            ModelEvaluationResult accepted = BuildEvaluation(candidateWins: 22);
            int candidateFirst = accepted.Series.Matches.Count(
                match => match.Player1AgentId == ModelEvaluationRunner.CandidateAgentId);
            int candidateSecond = accepted.Series.Matches.Count(
                match => match.Player2AgentId == ModelEvaluationRunner.CandidateAgentId);

            Assert.That(accepted.Series.GameCount, Is.EqualTo(40));
            Assert.That(candidateFirst, Is.EqualTo(20));
            Assert.That(candidateSecond, Is.EqualTo(20));
            Assert.That(accepted.CandidateWinRate, Is.EqualTo(0.55d));
            Assert.That(accepted.IsAccepted, Is.True);
            Assert.That(BuildEvaluation(candidateWins: 21).IsAccepted, Is.False);
        }

        [Test]
        public void AcceptedModel_ProtectsOldModelUpdatesCurrentAndReloadsAfterRestart()
        {
            ModelFixture fixture = CreateModelFixture();
            ModelEvaluationResult accepted = BuildEvaluation(candidateWins: 22);

            HardModelUpdateResult result = fixture.Repository.TryAdopt(
                accepted,
                fixture.CandidatePath,
                fixture.CandidateId,
                fixture.IncumbentId);

            Assert.That(result, Is.Not.Null);
            Assert.That(File.Exists(result.PreviousModelArchivePath), Is.True);
            Assert.That(File.Exists(result.AdoptedModelPath), Is.True);
            Assert.That(
                HardModelRepository.ComputeSha256(result.PreviousModelArchivePath),
                Is.EqualTo(fixture.IncumbentHash));
            Assert.That(
                HardModelRepository.ComputeSha256(result.CurrentModelPath),
                Is.EqualTo(HardModelRepository.ComputeSha256(fixture.CandidatePath)));

            var repositoryAfterRestart = new HardModelRepository(fixture.Repository.Paths.Root);
            PolicyValueModel reloaded = repositoryAfterRestart.LoadCurrentVerified();
            Assert.That(reloaded.Id, Is.EqualTo(fixture.CandidateId));
        }

        [Test]
        public void RejectedModel_DoesNotChangeCurrent()
        {
            ModelFixture fixture = CreateModelFixture();
            ModelEvaluationResult rejected = BuildEvaluation(candidateWins: 21);

            HardModelUpdateResult result = fixture.Repository.TryAdopt(
                rejected,
                fixture.CandidatePath,
                fixture.CandidateId,
                fixture.IncumbentId);

            Assert.That(result, Is.Null);
            Assert.That(
                HardModelRepository.ComputeSha256(fixture.Repository.Paths.CurrentModelPath),
                Is.EqualTo(fixture.IncumbentHash));
            Assert.That(
                Directory.GetFiles(fixture.Repository.Paths.AdoptedDirectory, "*.json"),
                Has.Length.EqualTo(1));
        }

        [Test]
        public void FailedCurrentUpdate_RestoresPreviousModel()
        {
            ModelFixture fixture = CreateModelFixture();

            Assert.That(
                () => fixture.Repository.Adopt(
                    fixture.CandidatePath,
                    fixture.CandidateId,
                    fixture.IncumbentId,
                    stage =>
                    {
                        if (stage == HardModelUpdateStage.CurrentReplaced)
                        {
                            throw new IOException("injected update failure");
                        }
                    }),
                Throws.TypeOf<IOException>());
            Assert.That(
                HardModelRepository.ComputeSha256(fixture.Repository.Paths.CurrentModelPath),
                Is.EqualTo(fixture.IncumbentHash));
            Assert.That(fixture.Repository.LoadCurrentVerified().Id, Is.EqualTo(fixture.IncumbentId));
            Assert.That(
                Directory.GetFiles(fixture.Repository.Paths.CurrentDirectory, "*.rollback-*"),
                Is.Empty);
            Assert.That(
                Directory.GetFiles(fixture.Repository.Paths.CurrentDirectory, "*.new-*"),
                Is.Empty);
        }

        private ModelFixture CreateModelFixture()
        {
            string sourceModelPath = Path.GetFullPath(Path.Combine(
                "TrainingArtifacts",
                "Hard",
                "Current",
                "human_policy_model.json"));
            PolicyValueModel sourceModel = PolicyValueModel.Load(sourceModelPath);
            string hardRoot = Path.Combine(temporaryRoot, "TrainingArtifacts", "Hard");
            var repository = new HardModelRepository(hardRoot);
            Directory.CreateDirectory(repository.Paths.CurrentDirectory);
            Directory.CreateDirectory(repository.Paths.AdoptedDirectory);
            Directory.CreateDirectory(repository.Paths.RunsDirectory);

            File.Copy(sourceModelPath, repository.Paths.CurrentModelPath);
            string incumbentArchivePath = Path.Combine(
                repository.Paths.AdoptedDirectory,
                sourceModel.Id + ".json");
            File.Copy(sourceModelPath, incumbentArchivePath);

            string candidateId = "human-policy-stage3-test-" + Guid.NewGuid().ToString("N");
            string candidatePath = Path.Combine(repository.Paths.RunsDirectory, "candidate.json");
            string json = File.ReadAllText(sourceModelPath);
            string oldId = "\"id\":\"" + sourceModel.Id + "\"";
            string newId = "\"id\":\"" + candidateId + "\"";
            Assert.That(json, Does.Contain(oldId));
            File.WriteAllText(candidatePath, json.Replace(oldId, newId));

            return new ModelFixture(
                repository,
                sourceModel.Id,
                candidateId,
                candidatePath,
                HardModelRepository.ComputeSha256(repository.Paths.CurrentModelPath));
        }

        private static ModelEvaluationResult BuildEvaluation(int candidateWins)
        {
            var matches = new List<SelfPlayMatchRecord>();
            for (int index = 0; index < 40; index++)
            {
                bool candidateFirst = (index & 1) == 0;
                bool candidateWon = index < candidateWins;
                string player1 = candidateFirst
                    ? ModelEvaluationRunner.CandidateAgentId
                    : ModelEvaluationRunner.IncumbentAgentId;
                string player2 = candidateFirst
                    ? ModelEvaluationRunner.IncumbentAgentId
                    : ModelEvaluationRunner.CandidateAgentId;
                bool player1Won = candidateWon == candidateFirst;
                matches.Add(new SelfPlayMatchRecord(
                    1000 + index,
                    player1,
                    player2,
                    Array.Empty<SelfPlayMoveRecord>(),
                    player1Won ? GameStatus.Player1Won : GameStatus.Player2Won,
                    SelfPlayTerminationReason.FourConsecutivePasses,
                    null,
                    4,
                    1,
                    1));
            }
            return ModelEvaluationResult.FromSeries(new SelfPlaySeriesResult(matches), 0.55d);
        }

        private sealed class ModelFixture
        {
            public HardModelRepository Repository { get; }
            public string IncumbentId { get; }
            public string CandidateId { get; }
            public string CandidatePath { get; }
            public string IncumbentHash { get; }

            public ModelFixture(
                HardModelRepository repository,
                string incumbentId,
                string candidateId,
                string candidatePath,
                string incumbentHash)
            {
                Repository = repository;
                IncumbentId = incumbentId;
                CandidateId = candidateId;
                CandidatePath = candidatePath;
                IncumbentHash = incumbentHash;
            }
        }
    }
}
