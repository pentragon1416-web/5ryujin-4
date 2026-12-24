using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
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
                () => fixture.Repository.TryAdopt(
                    Evaluated(fixture),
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
            ModelEvaluationResult accepted = Evaluated(fixture);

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
                () => fixture.Repository.TryAdopt(
                    Evaluated(fixture),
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
            string sourceModelPath = Path.Combine(temporaryRoot, "zero.json");
            File.WriteAllText(sourceModelPath, SelfPlayTests.BuildZeroModelJson());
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

        // 本物の40局を実行せず、採用評価終了時と同じ内部処理に合成結果を渡す。
        private static ModelEvaluationResult Evaluated(ModelFixture fixture)
        {
            var complete = typeof(ModelEvaluationResult).GetMethod(
                "FromEvaluation", BindingFlags.Static | BindingFlags.NonPublic);
            return (ModelEvaluationResult)complete.Invoke(null, new object[]
            {
                BuildEvaluation(22).Series, ModelEvaluationSettings.ForHardAdoption(40, 1000, 1, 0.55),
                PolicyValueModel.LoadHard(fixture.CandidatePath), fixture.Repository.LoadCurrentVerified()
            });
        }

        private static HardModelManifest CommitFixture(ModelFixture fixture)
        {
            fixture.Repository.TryAdopt(Evaluated(fixture), fixture.CandidatePath,
                fixture.CandidateId, fixture.IncumbentId);
            return fixture.Repository.RequireCurrentManifest();
        }

        [Test]
        public void Identity_ApprovedBytesProduceIdenticalPredictionsAndSearch()
        {
            var f = CreateModelFixture();
            var evaluated = PolicyValueModel.LoadHard(f.CandidatePath);
            var record = CommitFixture(f);
            var bytes = File.ReadAllBytes(f.CandidatePath);
            var runtime = HardModelRelease.CreateAgent(record, bytes);
            var loaded = (PolicyValueModel)runtime.Evaluator;
            Assert.That(loaded.Id, Is.EqualTo(evaluated.Id));
            Assert.That(record.Sha256, Is.EqualTo(evaluated.SourceSha256));
            Assert.That(loaded.SourceSha256, Is.EqualTo(record.Sha256));
            Assert.That(record.Size, Is.EqualTo(bytes.Length));
            bytes[0] = 0;
            var rules = new GameRules();
            var state = new GameState();
            var moves = rules.GetLegalMoves(state);
            var prediction = evaluated.Predict(state, moves, rules.ShapeCatalog);
            var actual = loaded.Predict(state, moves, rules.ShapeCatalog);
            Assert.That(actual.Value, Is.EqualTo(prediction.Value));
            Assert.That(actual.Policy, Is.EqualTo(prediction.Policy));
            var agent = HardSearchAgentFactory.CreateForAdoption(evaluated, "candidate");
            Assert.That(runtime.SelectMove(state, moves, rules, new DeterministicRandom(75)),
                Is.EqualTo(agent.SelectMove(state, moves, rules, new DeterministicRandom(75))));
            var a = runtime.LastSearchStatistics.Moves;
            var b = agent.LastSearchStatistics.Moves;
            Assert.That(a.Select(x => x.Move), Is.EqualTo(b.Select(x => x.Move)));
            Assert.That(a.Select(x => x.Visits), Is.EqualTo(b.Select(x => x.Visits)));
            Assert.That(a.Select(x => x.MeanValue), Is.EqualTo(b.Select(x => x.MeanValue)));
        }

        [TestCase("missing")]
        [TestCase("truncated")]
        [TestCase("old")]
        [TestCase("one-byte")]
        [TestCase("different-id")]
        [TestCase("same-id")]
        public void Identity_RejectsWrongResource(string fault)
        {
            var f = CreateModelFixture();
            var record = CommitFixture(f);
            string json = File.ReadAllText(f.CandidatePath);
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            switch (fault)
            {
                case "missing": bytes = null; break;
                case "truncated": bytes = bytes.Take(20).ToArray(); break;
                case "old": bytes = File.ReadAllBytes(Path.Combine(f.Repository.Paths.AdoptedDirectory,
                    f.IncumbentId + ".json")); break;
                case "one-byte": bytes[bytes.Length - 1] ^= 1; break;
                case "different-id": bytes = Encoding.UTF8.GetBytes(json.Replace(f.CandidateId, "another")); break;
                case "same-id": bytes = Encoding.UTF8.GetBytes(json.Replace("outputBias\":0", "outputBias\":1")); break;
            }
            Assert.Throws<InvalidDataException>(() => HardModelRelease.CreateAgent(record, bytes));
        }

        [TestCase("formatVersion\":1", "formatVersion\":2")]
        [TestCase("policy-value-v1", "policy-value-v2")]
        [TestCase("rules-v1", "rules-v2")]
        [TestCase("state-v1", "state-v2")]
        [TestCase("action-v1", "action-v2")]
        [TestCase("stateFeatureCount\":393", "stateFeatureCount\":392")]
        [TestCase("moveFeatureCount\":21", "moveFeatureCount\":20")]
        [TestCase("0.5,0.5", "0.4,0.6")]
        [TestCase("verification", "absent")]
        [TestCase("}}", "}")]
        public void Identity_RejectsInvalidDataEvenWithMatchingDigest(string before, string after)
        {
            var f = CreateModelFixture();
            var record = CommitFixture(f);
            string json = File.ReadAllText(f.CandidatePath);
            Assert.That(json, Does.Contain(before));
            File.WriteAllText(f.CandidatePath, json.Replace(before, after));
            var data = File.ReadAllBytes(f.CandidatePath);
            string text = record.Text.Replace(record.Sha256, HardModelRepository.ComputeSha256(f.CandidatePath))
                .Replace("size=" + record.Size, "size=" + data.Length);
            var synthetic = Reparse(text);
            Assert.Catch(() => HardModelRelease.CreateAgent(synthetic, data));
        }

        private HardModelManifest Reparse(string text)
        {
            string file = Path.Combine(temporaryRoot, "synthetic.manifest");
            File.WriteAllText(file, text, new UTF8Encoding(false));
            return HardModelManifest.Parse(text, HardModelRepository.ComputeSha256(file));
        }

        [Test]
        public void Identity_RequiresRecordAndChecksIdIndependentlyOfHash()
        {
            var f = CreateModelFixture();
            Assert.Throws<InvalidDataException>(() => f.Repository.RequireCurrentManifest());
            var record = CommitFixture(f);
            byte[] bytes = File.ReadAllBytes(f.CandidatePath);
            Assert.Throws<InvalidDataException>(() => HardModelRelease.CreateAgent(null, bytes));
            Assert.Throws<InvalidDataException>(() => HardModelManifest.Parse("", record.Digest));
            Assert.Throws<InvalidDataException>(() => HardModelManifest.Parse(record.Text + "x", record.Digest));
            Assert.Throws<InvalidDataException>(() => Reparse(record.Text.Replace("wins=22", "wins=21")));
            Assert.Throws<InvalidDataException>(() => Reparse(record.Text.Replace("hard-c-v1", "hard-c-v0")));
            var wrongId = Reparse(record.Text.Replace(f.CandidateId, "other-id"));
            Assert.Throws<InvalidDataException>(() => HardModelRelease.CreateAgent(wrongId, bytes));
            Assert.Throws<InvalidDataException>(() => HardModelRelease.RequireCurrent(wrongId, record));
        }

        [TestCase("candidate")]
        [TestCase("incumbent")]
        [TestCase("unbound")]
        public void Identity_EvaluationCannotAuthorizeOtherBytes(string fault)
        {
            var f = CreateModelFixture();
            var result = fault == "unbound" ? BuildEvaluation(22) : Evaluated(f);
            var paths = f.Repository.Paths;
            if (fault == "candidate") File.AppendAllText(f.CandidatePath, " ");
            if (fault == "incumbent")
            {
                File.AppendAllText(paths.CurrentModelPath, " ");
                File.AppendAllText(Path.Combine(paths.AdoptedDirectory, f.IncumbentId + ".json"), " ");
            }
            string before = HardModelRepository.ComputeSha256(paths.CurrentModelPath);
            Assert.Throws<InvalidDataException>(() => f.Repository.TryAdopt(result, f.CandidatePath,
                f.CandidateId, f.IncumbentId));
            Assert.That(HardModelRepository.ComputeSha256(paths.CurrentModelPath), Is.EqualTo(before));
        }

        [TestCase("missing-manifest")]
        [TestCase("missing-marker")]
        [TestCase("corrupt")]
        [TestCase("mismatch")]
        public void Identity_RejectsIncompleteCommit(string fault)
        {
            var f = CreateModelFixture();
            CommitFixture(f);
            var paths = f.Repository.Paths;
            string file = Path.Combine(paths.AdoptedDirectory, f.CandidateId + ".json.manifest");
            if (fault == "missing-manifest") File.Delete(file);
            if (fault == "missing-marker") File.Delete(Path.Combine(paths.CurrentDirectory, "adoption.sha256"));
            if (fault == "corrupt") File.AppendAllText(file, "x");
            if (fault == "mismatch") File.AppendAllText(paths.CurrentModelPath, " ");
            Assert.Throws<InvalidDataException>(() => f.Repository.RequireCurrentManifest());
        }

        [Test]
        public void Identity_SecondCommitProtectsHistoryAndNeverPublishesPartialUpdate()
        {
            var f = CreateModelFixture();
            var old = CommitFixture(f);
            string json = File.ReadAllText(f.CandidatePath);
            File.WriteAllText(f.CandidatePath, json.Replace(f.CandidateId, "next-id"));
            var result = Evaluated(f);
            Assert.Throws<InvalidDataException>(() => f.Repository.TryAdopt(result, f.CandidatePath,
                "next-id", f.CandidateId, stage =>
                {
                    if (stage != HardModelUpdateStage.CurrentVerified) return;
                    Assert.Throws<InvalidDataException>(() => f.Repository.RequireCurrentManifest());
                    File.AppendAllText(f.CandidatePath, " ");
                }));
            Assert.That(f.Repository.RequireCurrentManifest().Text, Is.EqualTo(old.Text));
            f.Repository.TryAdopt(Evaluated(f), f.CandidatePath, "next-id", f.CandidateId);
            var current = f.Repository.RequireCurrentManifest();
            Assert.That(current.ModelId, Is.EqualTo("next-id"));
            Assert.Throws<InvalidDataException>(() => HardModelRelease.RequireCurrent(old, current));
            string archive = Path.Combine(f.Repository.Paths.AdoptedDirectory, f.CandidateId + ".json");
            Assert.That(File.ReadAllText(archive + ".manifest"), Is.EqualTo(old.Text));
            Assert.That(HardModelRepository.ComputeSha256(archive), Is.EqualTo(old.Sha256));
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
