using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Goryujin.AI;
using UnityEditor;
using UnityEngine;
using Process = System.Diagnostics.Process;
using ProcessStartInfo = System.Diagnostics.ProcessStartInfo;

/// <summary>
/// プレイヤー対CPUで記録した人間の手だけを使ってモデルを学習します。
/// </summary>
public sealed class HumanLearningWindow : EditorWindow
{
    private const double MinimumWinRate = 0.55d;
    private const int EvaluationGameCount = 40;
    private const int EvaluationIterations = 256;
    private const int EvaluationCandidateLimit = 24;

    private string pythonExecutable = FindDefaultPythonExecutable();
    private string humanTrainingDirectory = "TrainingArtifacts/Hard/Human";
    private string outputModelPath = "TrainingArtifacts/Hard/Current/human_policy_model.json";
    private HumanTrainingSelectionMode trainingSelectionMode =
        HumanTrainingSelectionMode.AllHumanVsCpu;
    private int epochs = 10;
    private int hiddenSize = 32;
    private float learningRate = 0.002f;
    private float l2 = 0.000001f;
    private int randomSeed = 20261029;

    [MenuItem("Tools/五竜陣/プレイヤー対CPUデータを学習...")]
    private static void Open()
    {
        GetWindow<HumanLearningWindow>("プレイヤー学習");
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("HARD CPU 評価付き人間学習", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "人間がNormalまたはHARDと対戦したときの指し手と最終勝敗からHARD候補を学習します。"
            + "候補と現行HARDを先手・後手20局ずつ対戦させ、"
            + "全40局が正常終了し、候補勝率55%以上の場合だけ採用します。",
            MessageType.Info);

        pythonExecutable = EditorGUILayout.TextField("Pythonコマンド", pythonExecutable);
        humanTrainingDirectory = EditorGUILayout.TextField(
            "人間データの場所",
            humanTrainingDirectory);
        trainingSelectionMode = (HumanTrainingSelectionMode)EditorGUILayout.EnumPopup(
            "学習対象",
            trainingSelectionMode);
        EditorGUILayout.HelpBox(
            trainingSelectionMode == HumanTrainingSelectionMode.AllHumanVsCpu
                ? "Normal戦とHARD戦の全棋譜を使用します。"
                : "比較評価用にHARD戦の棋譜だけを使用します。",
            MessageType.None);
        using (new EditorGUI.DisabledScope(true))
        {
            EditorGUILayout.TextField("現在の採用モデル", outputModelPath);
        }
        epochs = Mathf.Max(1, EditorGUILayout.IntField("学習epoch数", epochs));
        hiddenSize = Mathf.Max(1, EditorGUILayout.IntField("中間層の大きさ", hiddenSize));
        learningRate = Mathf.Max(
            0.000001f,
            EditorGUILayout.FloatField("学習率", learningRate));
        l2 = Mathf.Max(0f, EditorGUILayout.FloatField("L2正則化", l2));
        randomSeed = EditorGUILayout.IntField("乱数シード", randomSeed);

        EditorGUILayout.Space();
        if (GUILayout.Button("候補を学習して40局評価", GUILayout.Height(34f)))
        {
            RunTraining();
        }
    }

    private void RunTraining()
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        LearningWorkspaceSafety.RequireLocalUnsynchronizedProject(projectRoot);
        bool modelUpdated = false;

        try
        {
            var hardPaths = new HardTrainingPaths(Path.Combine(
                projectRoot,
                "TrainingArtifacts",
                "Hard"));
            var modelRepository = new HardModelRepository(hardPaths.Root);
            string trainingDirectory = hardPaths.RequireInside(
                Path.IsPathRooted(humanTrainingDirectory)
                    ? humanTrainingDirectory
                    : Path.Combine(projectRoot, humanTrainingDirectory),
                "人間データの場所");
            string modelPath = hardPaths.RequireInside(
                Path.IsPathRooted(outputModelPath)
                    ? outputModelPath
                    : Path.Combine(projectRoot, outputModelPath),
                "モデルの保存先");
            if (!string.Equals(
                modelPath,
                hardPaths.CurrentModelPath,
                StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "現在の採用モデルはTrainingArtifacts/Hard/Current/human_policy_model.jsonに固定されています。");
            }
            string scriptPath = Path.Combine(projectRoot, "Training", "train.py");
            if (!File.Exists(modelPath))
            {
                throw new FileNotFoundException(
                    "比較相手となる現行HARDモデルがありません。",
                    modelPath);
            }

            if (!Directory.Exists(trainingDirectory))
            {
                throw new DirectoryNotFoundException(
                    "人間対戦データがまだありません。先にプレイヤー対CPU戦を最後まで行ってください。\n"
                    + trainingDirectory);
            }

            HumanTrainingSelection selection = HumanTrainingDataSelector.Select(
                trainingDirectory,
                trainingSelectionMode,
                validateSamples: true);
            string[] trainingFiles = selection.Files.Select(file => file.Path).ToArray();
            if (!File.Exists(scriptPath))
            {
                throw new FileNotFoundException("学習スクリプトがありません。", scriptPath);
            }

            string stamp = DateTime.UtcNow.ToString(
                "yyyyMMdd_HHmmss_fff",
                CultureInfo.InvariantCulture);
            string runDirectory = Path.Combine(
                projectRoot,
                "TrainingArtifacts",
                "Hard",
                "Runs",
                "run_" + stamp + "_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string candidatePath = Path.Combine(runDirectory, "candidate.json");
            string incumbentBackupPath = Path.Combine(runDirectory, "incumbent_before.json");
            string evaluationPath = Path.Combine(runDirectory, "evaluation_games.jsonl");
            string reportPath = Path.Combine(runDirectory, "report.json");
            Directory.CreateDirectory(runDirectory);
            File.Copy(modelPath, incumbentBackupPath, false);

            PolicyValueModel incumbent = modelRepository.LoadCurrentVerified();
            var arguments = new StringBuilder();
            arguments.Append(" -u");
            AppendArgument(arguments, scriptPath);
            AppendArgument(arguments, trainingFiles[0]);
            AppendArgument(arguments, candidatePath);
            for (int i = 1; i < trainingFiles.Length; i++)
            {
                AppendOption(arguments, "--additional-input", trainingFiles[i]);
            }
            AppendOption(arguments, "--resume-from", modelPath);
            AppendOption(arguments, "--epochs", epochs.ToString(CultureInfo.InvariantCulture));
            AppendOption(arguments, "--hidden-size", hiddenSize.ToString(CultureInfo.InvariantCulture));
            AppendOption(
                arguments,
                "--learning-rate",
                learningRate.ToString("R", CultureInfo.InvariantCulture));
            AppendOption(arguments, "--l2", l2.ToString("R", CultureInfo.InvariantCulture));
            AppendOption(arguments, "--seed", randomSeed.ToString(CultureInfo.InvariantCulture));
            int trainingWorkerCount = Math.Max(1, Environment.ProcessorCount - 1);
            AppendOption(
                arguments,
                "--workers",
                trainingWorkerCount.ToString(CultureInfo.InvariantCulture));
            AppendOption(
                arguments,
                "--model-id",
                "human-policy-" + DateTime.UtcNow.ToString(
                    "yyyyMMdd-HHmmss",
                    CultureInfo.InvariantCulture));

            var startInfo = new ProcessStartInfo
            {
                FileName = ResolvePythonExecutable(pythonExecutable),
                Arguments = arguments.ToString(),
                WorkingDirectory = projectRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            string standardOutput;
            string standardError;
            using (var process = new Process { StartInfo = startInfo })
            {
                if (!process.Start())
                {
                    throw new InvalidOperationException("Pythonを開始できませんでした。");
                }

                Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
                Task<string> errorTask = process.StandardError.ReadToEndAsync();
                while (!process.WaitForExit(250))
                {
                    float progress = 0.1f + Mathf.PingPong(
                        (float)EditorApplication.timeSinceStartup * 0.05f,
                        0.8f);
                    EditorUtility.DisplayProgressBar(
                        "プレイヤー対CPU学習",
                        $"{trainingFiles.Length}ファイルを学習しています...",
                        progress);
                }
                process.WaitForExit();
                standardOutput = outputTask.GetAwaiter().GetResult();
                standardError = errorTask.GetAwaiter().GetResult();

                if (process.ExitCode != 0)
                {
                    throw new InvalidOperationException(
                        "Python学習に失敗しました。\n"
                        + standardError
                        + "\n"
                        + standardOutput);
                }
            }

            PolicyValueModel candidate = LoadVerifiedModel(candidatePath);

            EditorUtility.DisplayProgressBar(
                "HARD CPU人間学習",
                $"候補と現行HARDを評価しています（{EvaluationGameCount}局）...",
                0.85f);
            int workerCount = Math.Max(1, Math.Min(4, Environment.ProcessorCount - 1));
            var evaluationSettings = new ModelEvaluationSettings(
                EvaluationGameCount,
                randomSeed,
                EvaluationIterations,
                0,
                EvaluationCandidateLimit,
                workerCount,
                MinimumWinRate,
                allowVoluntaryPass: true);
            ModelEvaluationResult evaluation = new ModelEvaluationRunner().Evaluate(
                candidate,
                incumbent,
                evaluationSettings);
            SelfPlayJsonlWriter.Save(evaluationPath, evaluation.Series);

            int candidateFirstGames = evaluation.Series.Matches.Count(
                match => match.Player1AgentId == ModelEvaluationRunner.CandidateAgentId);
            int candidateSecondGames = evaluation.Series.Matches.Count(
                match => match.Player2AgentId == ModelEvaluationRunner.CandidateAgentId);
            if (candidateFirstGames != EvaluationGameCount / 2
                || candidateSecondGames != EvaluationGameCount / 2)
            {
                throw new InvalidDataException(
                    $"先後の対局数が同数ではありません: 先手{candidateFirstGames}局、後手{candidateSecondGames}局");
            }

            var report = new HumanLearningEvaluationReport
            {
                formatVersion = 1,
                createdUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                humanGameFileCount = trainingFiles.Length,
                hardGameFileCount = selection.HardFileCount,
                normalGameFileCount = selection.NormalFileCount,
                selectionMode = trainingSelectionMode.ToString(),
                incumbentModelId = incumbent.Id,
                candidateModelId = candidate.Id,
                evaluationGameCount = evaluation.Series.GameCount,
                candidateFirstGames = candidateFirstGames,
                candidateSecondGames = candidateSecondGames,
                candidateWins = evaluation.CandidateWins,
                incumbentWins = evaluation.IncumbentWins,
                failureCount = evaluation.FailureCount,
                candidateWinRate = evaluation.CandidateWinRate,
                minimumWinRate = MinimumWinRate,
                accepted = evaluation.IsAccepted,
                seed = randomSeed,
                epochs = epochs,
                learningRate = learningRate,
                mctsIterations = EvaluationIterations,
                candidateLimit = EvaluationCandidateLimit,
                workerCount = workerCount,
                trainingWorkerCount = trainingWorkerCount,
            };
            File.WriteAllText(
                reportPath,
                JsonUtility.ToJson(report, true) + Environment.NewLine,
                new UTF8Encoding(false));

            if (evaluation.IsAccepted)
            {
                modelRepository.TryAdopt(
                    evaluation,
                    candidatePath,
                    candidate.Id,
                    incumbent.Id);
                modelUpdated = true;
            }

            Debug.Log(
                $"HARD CPU人間学習完了: {trainingFiles.Length}ファイル\n"
                + $"{evaluation}\n記録: {reportPath}\n{standardOutput}");
            string resultMessage = evaluation.IsAccepted
                ? "候補を採用し、HARD CPUモデルを更新しました。"
                : "候補は不採用です。現行HARD CPUモデルは変更していません。";
            EditorUtility.DisplayDialog(
                "HARD CPU人間学習完了",
                $"{resultMessage}\n\n{evaluation}\n"
                + $"先手 {candidateFirstGames}局 / 後手 {candidateSecondGames}局\n\n"
                + $"記録: {reportPath}",
                "閉じる");
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            string modelState = modelUpdated
                ? "候補モデルへの置き換え後にエラーが発生しました。HARD CPUモデルの内容を確認してください。"
                : "処理を中止しました。現行HARD CPUモデルは変更していません。";
            EditorUtility.DisplayDialog(
                "HARD CPU人間学習エラー",
                modelState + "\n\n" + exception.Message,
                "閉じる");
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }

    private static PolicyValueModel LoadVerifiedModel(string path)
    {
        PolicyValueModel model = PolicyValueModel.Load(path);
        if (!model.VerifyEmbeddedPrediction(0.000000001d, out string message))
        {
            throw new InvalidDataException("モデル照合に失敗しました: " + message);
        }
        return model;
    }

    private static string ResolvePythonExecutable(string configuredExecutable)
    {
        bool useDefault = Application.platform == RuntimePlatform.WindowsEditor
            && (string.Equals(configuredExecutable, "python", StringComparison.OrdinalIgnoreCase)
                || string.Equals(configuredExecutable, "python.exe", StringComparison.OrdinalIgnoreCase));
        return useDefault ? FindDefaultPythonExecutable() : configuredExecutable;
    }

    private static string FindDefaultPythonExecutable()
    {
        if (Application.platform != RuntimePlatform.WindowsEditor)
        {
            return "python3";
        }

        string localAppData = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData);
        string installRoot = Path.Combine(localAppData, "Programs", "Python");
        if (!Directory.Exists(installRoot))
        {
            return "python";
        }

        try
        {
            return Directory
                .EnumerateDirectories(installRoot, "Python*")
                .OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase)
                .Select(path => Path.Combine(path, "python.exe"))
                .FirstOrDefault(File.Exists) ?? "python";
        }
        catch (IOException)
        {
            return "python";
        }
        catch (UnauthorizedAccessException)
        {
            return "python";
        }
    }

    private static void AppendOption(StringBuilder builder, string name, string value)
    {
        builder.Append(' ').Append(name);
        AppendArgument(builder, value);
    }

    private static void AppendArgument(StringBuilder builder, string value)
    {
        builder.Append(' ').Append('"').Append(value.Replace("\"", "\\\"")).Append('"');
    }

    [Serializable]
    private sealed class HumanLearningEvaluationReport
    {
        public int formatVersion;
        public string createdUtc;
        public int humanGameFileCount;
        public int hardGameFileCount;
        public int normalGameFileCount;
        public string selectionMode;
        public string incumbentModelId;
        public string candidateModelId;
        public int evaluationGameCount;
        public int candidateFirstGames;
        public int candidateSecondGames;
        public int candidateWins;
        public int incumbentWins;
        public int failureCount;
        public double candidateWinRate;
        public double minimumWinRate;
        public bool accepted;
        public int seed;
        public int epochs;
        public double learningRate;
        public int mctsIterations;
        public int candidateLimit;
        public int workerCount;
        public int trainingWorkerCount;
    }
}
