using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Goryujin.GameCore;
using NUnit.Framework;

namespace Goryujin.AI.Tests
{
    public sealed class ParallelLearningStage4Tests
    {
        private string temporaryRoot;

        [SetUp]
        public void SetUp()
        {
            temporaryRoot = Path.Combine(
                Path.GetTempPath(),
                "GoryujinStage4Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporaryRoot);
        }

        [TearDown]
        public void TearDown()
        {
            if (!string.IsNullOrEmpty(temporaryRoot) && Directory.Exists(temporaryRoot))
                Directory.Delete(temporaryRoot, true);
        }

        [Test]
        public void ExistingNormalAndHardEnvironments_AreReadyAndUnchangedByPreflight()
        {
            string statePath = ProjectPath("TrainingArtifacts", "iteration_state.json");
            string stateHash = NormalTrainingProgressStore.ComputeSha256(statePath);
            var store = new NormalTrainingProgressStore(statePath);
            NormalTrainingRunReservation reservation = store.Prepare(20000, 100, 40);

            Assert.That(reservation.CompletedIterationsBefore, Is.EqualTo(50));
            Assert.That(reservation.RunSeed, Is.EqualTo(30610));
            Assert.That(NormalTrainingProgressStore.ComputeSha256(statePath), Is.EqualTo(stateHash));

            PolicyValueModel champion = PolicyValueModel.Load(
                ProjectPath("TrainingArtifacts", "champion.json"));
            PolicyValueModel checkpoint = PolicyValueModel.Load(
                ProjectPath("TrainingArtifacts", "symmetric_training_checkpoint.json"));
            Assert.That(champion.Id, Is.EqualTo("policy-value-20261123_095119_171"));
            Assert.That(checkpoint.Id, Is.EqualTo("policy-value-20261123_095119_171"));

            string hardRoot = ProjectPath("TrainingArtifacts", "Hard");
            var hardRepository = new HardModelRepository(hardRoot);
            Assert.That(
                hardRepository.LoadCurrentVerified().Id,
                Is.EqualTo("human-policy-20261104-150802"));

            HumanTrainingSelection human = HumanTrainingDataSelector.Select(
                Path.Combine(hardRoot, "Human"),
                HumanTrainingSelectionMode.AllHumanVsCpu,
                validateSamples: false);
            Assert.That(human.Files, Has.Count.EqualTo(88));
            Assert.That(human.HardFileCount, Is.EqualTo(71));
            Assert.That(human.NormalFileCount, Is.EqualTo(17));
        }

        [Test]
        public void NormalProgress_InterruptionDoesNotAdvanceAndSuccessfulCompletionCommitsOnce()
        {
            string statePath = Path.Combine(temporaryRoot, "TrainingArtifacts", "iteration_state.json");
            Directory.CreateDirectory(Path.GetDirectoryName(statePath));
            WriteState(statePath, 45, 29910);
            string originalHash = NormalTrainingProgressStore.ComputeSha256(statePath);
            var store = new NormalTrainingProgressStore(statePath);

            NormalTrainingRunReservation interrupted = store.Prepare(20000, 100, 40);
            Assert.That(interrupted.RunSeed, Is.EqualTo(29910));
            Assert.That(NormalTrainingProgressStore.ComputeSha256(statePath), Is.EqualTo(originalHash));

            var restartedStore = new NormalTrainingProgressStore(statePath);
            NormalTrainingRunReservation restarted = restartedStore.Prepare(20000, 100, 40);
            Assert.That(restarted.RunSeed, Is.EqualTo(29910));
            Assert.That(restarted.CompletedIterationsBefore, Is.EqualTo(45));

            restartedStore.Commit(restarted);
            NormalTrainingProgressState completed = restartedStore.Load();
            Assert.That(completed.completedIterations, Is.EqualTo(46));
            Assert.That(completed.nextSeed, Is.EqualTo(30050));
        }

        [Test]
        public void NormalProgress_UpdateFailureRestoresPreviousState()
        {
            string statePath = Path.Combine(temporaryRoot, "TrainingArtifacts", "iteration_state.json");
            Directory.CreateDirectory(Path.GetDirectoryName(statePath));
            WriteState(statePath, 45, 29910);
            string originalHash = NormalTrainingProgressStore.ComputeSha256(statePath);
            var store = new NormalTrainingProgressStore(statePath);
            NormalTrainingRunReservation reservation = store.Prepare(20000, 100, 40);

            Assert.That(
                () => store.Commit(
                    reservation,
                    stage =>
                    {
                        if (stage == NormalProgressCommitStage.StateReplaced)
                            throw new IOException("injected progress failure");
                    }),
                Throws.TypeOf<IOException>());
            Assert.That(NormalTrainingProgressStore.ComputeSha256(statePath), Is.EqualTo(originalHash));
            Assert.That(store.Load().completedIterations, Is.EqualTo(45));
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(statePath), "*.new-*"), Is.Empty);
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(statePath), "*.rollback-*"), Is.Empty);
        }

        [Test]
        public void NormalProgress_ConcurrentChangeIsNotOverwritten()
        {
            string statePath = Path.Combine(temporaryRoot, "TrainingArtifacts", "iteration_state.json");
            Directory.CreateDirectory(Path.GetDirectoryName(statePath));
            WriteState(statePath, 45, 29910);
            var store = new NormalTrainingProgressStore(statePath);
            NormalTrainingRunReservation reservation = store.Prepare(20000, 100, 40);

            WriteState(statePath, 46, 30050);
            string concurrentHash = NormalTrainingProgressStore.ComputeSha256(statePath);

            Assert.That(() => store.Commit(reservation), Throws.TypeOf<InvalidOperationException>());
            Assert.That(NormalTrainingProgressStore.ComputeSha256(statePath), Is.EqualTo(concurrentHash));
        }

        [Test]
        public void WorkspaceSafety_RejectsCloudAndCrossEnvironmentPaths()
        {
            LearningWorkspaceSafety.RequireLocalUnsynchronizedProject(
                Path.Combine(temporaryRoot, "LocalLearning", "5ryujin-4"));
            Assert.That(
                () => LearningWorkspaceSafety.RequireLocalUnsynchronizedProject(
                    Path.Combine(temporaryRoot, "OneDrive", "5ryujin-4")),
                Throws.TypeOf<InvalidOperationException>());
            Assert.That(
                () => LearningWorkspaceSafety.RequireLocalUnsynchronizedProject(
                    Path.Combine(temporaryRoot, "OneDrive - Company", "5ryujin-4")),
                Throws.TypeOf<InvalidOperationException>());
            Assert.That(
                () => LearningWorkspaceSafety.RequireNormalOutput(
                    Path.Combine(temporaryRoot, "TrainingArtifacts", "Hard", "Current", "model.json"),
                    "Normalモデル"),
                Throws.TypeOf<InvalidOperationException>());

            var hardPaths = new HardTrainingPaths(
                Path.Combine(temporaryRoot, "TrainingArtifacts", "Hard"));
            Assert.That(
                () => hardPaths.RequireInside(
                    Path.Combine(temporaryRoot, "TrainingArtifacts", "champion.json"),
                    "Hardモデル"),
                Throws.TypeOf<InvalidOperationException>());
        }

        [Test]
        [Timeout(120000)]
        public void TemporaryPipelines_RunSelfPlayPythonResumeCandidateLoadAndEvaluation()
        {
            string normalChampionPath = ProjectPath("TrainingArtifacts", "champion.json");
            string normalCheckpointPath = ProjectPath(
                "TrainingArtifacts",
                "symmetric_training_checkpoint.json");
            string hardCurrentPath = ProjectPath(
                "TrainingArtifacts",
                "Hard",
                "Current",
                "human_policy_model.json");
            string normalHash = NormalTrainingProgressStore.ComputeSha256(normalCheckpointPath);
            string hardHash = NormalTrainingProgressStore.ComputeSha256(hardCurrentPath);

            PolicyValueModel normalCheckpoint = PolicyValueModel.Load(normalCheckpointPath);
            var normalRunner = new SelfPlayRunner(moveLimit: 512);
            SelfPlaySeriesResult normalSelfPlay = normalRunner.RunSeriesParallel(
                () => CreateSmokeAgent(normalCheckpoint, "normal-a"),
                () => CreateSmokeAgent(normalCheckpoint, "normal-b"),
                2,
                41000,
                alternateSeats: true,
                maxDegreeOfParallelism: 1);
            Assert.That(normalSelfPlay.GameCount, Is.EqualTo(2));
            Assert.That(normalSelfPlay.FailureCount, Is.EqualTo(0));

            string selfPlayPath = Path.Combine(temporaryRoot, "Normal", "selfplay.jsonl");
            string normalTrainingPath = Path.Combine(temporaryRoot, "Normal", "training.jsonl");
            Directory.CreateDirectory(Path.GetDirectoryName(selfPlayPath));
            SelfPlayJsonlWriter.Save(selfPlayPath, normalSelfPlay);
            int normalSamples = PolicyValueTrainingExporter.ExportFile(
                selfPlayPath,
                normalTrainingPath);
            Assert.That(normalSamples, Is.GreaterThan(0));

            string normalCandidatePath = Path.Combine(temporaryRoot, "Normal", "candidate.json");
            RunPythonTraining(
                normalTrainingPath,
                normalCandidatePath,
                normalCheckpointPath,
                "stage4-normal-candidate");
            PolicyValueModel normalCandidate = LoadVerified(normalCandidatePath);
            Assert.That(normalCandidate.Id, Is.EqualTo("stage4-normal-candidate"));

            string resumedCandidatePath = Path.Combine(temporaryRoot, "Normal", "candidate-resumed.json");
            RunPythonTraining(
                normalTrainingPath,
                resumedCandidatePath,
                normalCandidatePath,
                "stage4-normal-resumed");
            Assert.That(LoadVerified(resumedCandidatePath).Id, Is.EqualTo("stage4-normal-resumed"));

            string hardInputPath = CreateOneSampleHardInput();
            string hardCandidatePath = Path.Combine(temporaryRoot, "Hard", "Runs", "candidate.json");
            Directory.CreateDirectory(Path.GetDirectoryName(hardCandidatePath));
            RunPythonTraining(
                hardInputPath,
                hardCandidatePath,
                hardCurrentPath,
                "stage4-hard-candidate");
            PolicyValueModel hardCandidate = LoadVerified(hardCandidatePath);
            PolicyValueModel hardCurrent = PolicyValueModel.Load(hardCurrentPath);

            var settings = new ModelEvaluationSettings(
                2,
                42000,
                1,
                0,
                1,
                1,
                0.55d,
                allowVoluntaryPass: true);
            ModelEvaluationResult evaluation = new ModelEvaluationRunner().Evaluate(
                hardCandidate,
                hardCurrent,
                settings);
            Assert.That(evaluation.Series.GameCount, Is.EqualTo(2));
            Assert.That(
                evaluation.Series.Matches.Count(match =>
                    match.Player1AgentId == ModelEvaluationRunner.CandidateAgentId),
                Is.EqualTo(1));
            Assert.That(
                evaluation.Series.Matches.Count(match =>
                    match.Player2AgentId == ModelEvaluationRunner.CandidateAgentId),
                Is.EqualTo(1));

            Assert.That(NormalTrainingProgressStore.ComputeSha256(normalCheckpointPath), Is.EqualTo(normalHash));
            Assert.That(NormalTrainingProgressStore.ComputeSha256(hardCurrentPath), Is.EqualTo(hardHash));
            Assert.That(File.Exists(normalChampionPath), Is.True);
        }

        private static TrainingMctsAgent CreateSmokeAgent(
            IPolicyValueEvaluator evaluator,
            string id)
        {
            return new TrainingMctsAgent(
                1,
                0,
                1,
                id: id,
                evaluator: evaluator,
                allowVoluntaryPass: false,
                rootVisitSamplingMoveCount: 0,
                useArrivalEvaluation: true,
                useArrivalInterference: true);
        }

        private string CreateOneSampleHardInput()
        {
            string source = Directory.GetFiles(
                    ProjectPath("TrainingArtifacts", "Hard", "Human"),
                    "*.jsonl")
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .First();
            string destination = Path.Combine(temporaryRoot, "Hard", "human-smoke.jsonl");
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            using (var reader = new StreamReader(source, Encoding.UTF8, true))
            using (var writer = new StreamWriter(destination, false, new UTF8Encoding(false)))
            {
                writer.WriteLine(reader.ReadLine());
                writer.WriteLine(reader.ReadLine());
            }
            return destination;
        }

        private static void RunPythonTraining(
            string inputPath,
            string outputPath,
            string resumePath,
            string modelId)
        {
            string python = FindPythonExecutable();
            string script = ProjectPath("Training", "train.py");
            var startInfo = new ProcessStartInfo
            {
                FileName = python,
                Arguments = Quote(script)
                    + " " + Quote(inputPath)
                    + " " + Quote(outputPath)
                    + " --epochs 1 --hidden-size 1 --learning-rate 0.0001 --l2 0"
                    + " --seed 43000 --model-id " + Quote(modelId)
                    + " --resume-from " + Quote(resumePath),
                WorkingDirectory = ProjectPath(),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (var process = Process.Start(startInfo))
            {
                Assert.That(process, Is.Not.Null, "Pythonを開始できませんでした。");
                string standardOutput = process.StandardOutput.ReadToEnd();
                string standardError = process.StandardError.ReadToEnd();
                Assert.That(process.WaitForExit(60000), Is.True, "Python検証がタイムアウトしました。");
                Assert.That(
                    process.ExitCode,
                    Is.EqualTo(0),
                    standardError + Environment.NewLine + standardOutput);
            }
        }

        private static string FindPythonExecutable()
        {
            string installRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs",
                "Python");
            if (Directory.Exists(installRoot))
            {
                string executable = Directory
                    .EnumerateDirectories(installRoot, "Python*")
                    .OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase)
                    .Select(path => Path.Combine(path, "python.exe"))
                    .FirstOrDefault(File.Exists);
                if (!string.IsNullOrEmpty(executable)) return executable;
            }
            return "python";
        }

        private static PolicyValueModel LoadVerified(string path)
        {
            PolicyValueModel model = PolicyValueModel.Load(path);
            Assert.That(model.VerifyEmbeddedPrediction(1e-9, out string message), Is.True, message);
            return model;
        }

        private static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static void WriteState(string path, int completedIterations, int nextSeed)
        {
            File.WriteAllText(
                path,
                "{\"formatVersion\":1,\"seedBase\":20000,\"nextSeed\":"
                + nextSeed
                + ",\"completedIterations\":"
                + completedIterations
                + "}\n",
                new UTF8Encoding(false));
        }

        private static string ProjectPath(params string[] segments)
        {
            string path = Path.GetFullPath(".");
            foreach (string segment in segments) path = Path.Combine(path, segment);
            return path;
        }
    }
}
