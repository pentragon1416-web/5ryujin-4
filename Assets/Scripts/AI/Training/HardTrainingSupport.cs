using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Goryujin.GameCore;

namespace Goryujin.AI
{
    public enum HumanTrainingSelectionMode
    {
        AllHumanVsCpu,
        HardOnly,
    }

    public sealed class HumanTrainingFile
    {
        public string Path { get; }
        public string OpponentAgentId { get; }
        public bool HumanWon { get; }
        public bool IsHardOpponent => OpponentAgentId.StartsWith(
            "cpu-hard-",
            StringComparison.OrdinalIgnoreCase);

        internal HumanTrainingFile(string path, string opponentAgentId, bool humanWon)
        {
            Path = path;
            OpponentAgentId = opponentAgentId;
            HumanWon = humanWon;
        }
    }

    public sealed class HumanTrainingSelection
    {
        private readonly List<HumanTrainingFile> files;

        public IReadOnlyList<HumanTrainingFile> Files => files;
        public int HardFileCount => files.Count(file => file.IsHardOpponent);
        public int NormalFileCount => files.Count - HardFileCount;

        internal HumanTrainingSelection(IEnumerable<HumanTrainingFile> files)
        {
            this.files = new List<HumanTrainingFile>(files);
        }
    }

    /// <summary>
    /// 人間対CPU学習ファイルを検証し、全対局またはHARD対局だけを選択します。
    /// サンプルは人間の手だけを教師とし、AIの手は次の人間手局面の状態に反映されます。
    /// </summary>
    public static class HumanTrainingDataSelector
    {
        public static HumanTrainingSelection Select(
            string directory,
            HumanTrainingSelectionMode mode,
            bool validateSamples)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new ArgumentException("人間学習データの場所を指定してください。", nameof(directory));
            }

            string fullDirectory = System.IO.Path.GetFullPath(directory);
            if (!Directory.Exists(fullDirectory))
            {
                throw new DirectoryNotFoundException(fullDirectory);
            }

            var selected = new List<HumanTrainingFile>();
            foreach (string path in Directory
                .EnumerateFiles(fullDirectory, "*.jsonl", SearchOption.TopDirectoryOnly)
                .OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
            {
                HumanTrainingFile file = Validate(path, validateSamples);
                if (mode == HumanTrainingSelectionMode.AllHumanVsCpu || file.IsHardOpponent)
                {
                    selected.Add(file);
                }
            }

            if (selected.Count == 0)
            {
                throw new InvalidDataException("条件に合う人間対CPU学習データがありません。");
            }

            return new HumanTrainingSelection(selected);
        }

        public static HumanTrainingFile Validate(string path, bool validateSamples)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("検証するファイルを指定してください。", nameof(path));
            }

            string fullPath = System.IO.Path.GetFullPath(path);
            using (var reader = new StreamReader(fullPath, Encoding.UTF8, true))
            {
                string metadataLine = reader.ReadLine();
                if (string.IsNullOrWhiteSpace(metadataLine))
                {
                    throw Invalid(fullPath, 1, "metadataがありません。");
                }

                Dictionary<string, object> metadata = ParseObject(fullPath, 1, metadataLine);
                RequireString(metadata, "recordType", fullPath, 1, "metadata");
                RequireNumber(metadata, "formatVersion", fullPath, 1, 1);
                RequireString(
                    metadata,
                    "trainingDataVersion",
                    fullPath,
                    1,
                    PolicyValueFeatureEncoder.TrainingDataVersion);
                RequireString(metadata, "rulesVersion", fullPath, 1, GameState.RulesVersion);
                RequireString(
                    metadata,
                    "stateVersion",
                    fullPath,
                    1,
                    PolicyValueFeatureEncoder.StateVersion);
                RequireString(
                    metadata,
                    "actionVersion",
                    fullPath,
                    1,
                    PolicyValueFeatureEncoder.ActionVersion);
                RequireNumber(
                    metadata,
                    "stateFeatureCount",
                    fullPath,
                    1,
                    PolicyValueFeatureEncoder.StateFeatureCount);
                RequireNumber(
                    metadata,
                    "moveFeatureCount",
                    fullPath,
                    1,
                    PolicyValueFeatureEncoder.MoveFeatureCount);
                RequireString(metadata, "source", fullPath, 1, "human-vs-cpu");

                bool humanWon = RequireBool(metadata, "humanWon", fullPath, 1);
                bool requiresMirrorPairs = metadata.TryGetValue(
                        "horizontalMirrorAugmentation",
                        out object mirrorValue)
                    && mirrorValue is bool mirrorEnabled
                    && mirrorEnabled;
                string opponentAgentId = RequireString(metadata, "opponentAgentId", fullPath, 1);
                bool supportedOpponent = opponentAgentId.StartsWith(
                        "cpu-hard-",
                        StringComparison.OrdinalIgnoreCase)
                    || opponentAgentId.StartsWith(
                        "cpu-normal-",
                        StringComparison.OrdinalIgnoreCase);
                if (!supportedOpponent)
                {
                    throw Invalid(fullPath, 1, "対戦相手がNormalまたはHard CPUではありません。");
                }

                if (validateSamples)
                {
                    ValidateSamples(reader, fullPath, humanWon, requiresMirrorPairs);
                }

                return new HumanTrainingFile(fullPath, opponentAgentId, humanWon);
            }
        }

        private static void ValidateSamples(
            TextReader reader,
            string path,
            bool humanWon,
            bool requiresMirrorPairs)
        {
            int lineNumber = 1;
            int sampleCount = 0;
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                Dictionary<string, object> sample = ParseObject(path, lineNumber, line);
                RequireString(sample, "recordType", path, lineNumber, "sample");
                RequireString(sample, "source", path, lineNumber, "human");
                RequireVector(
                    sample,
                    "state",
                    PolicyValueFeatureEncoder.StateFeatureCount,
                    path,
                    lineNumber);

                double value = RequireNumber(sample, "value", path, lineNumber);
                double expectedValue = humanWon ? 1d : -1d;
                if (Math.Abs(value - expectedValue) > 0.000000001d)
                {
                    throw Invalid(path, lineNumber, "勝敗とvalueが一致しません。");
                }

                if (!sample.TryGetValue("policy", out object policyValue)
                    || !(policyValue is List<object> policy)
                    || policy.Count == 0)
                {
                    throw Invalid(path, lineNumber, "policyがありません。");
                }

                double probabilityTotal = 0d;
                int selectedMoveCount = 0;
                foreach (object entryValue in policy)
                {
                    if (!(entryValue is Dictionary<string, object> entry))
                    {
                        throw Invalid(path, lineNumber, "policy要素が不正です。");
                    }

                    RequireVector(
                        entry,
                        "move",
                        PolicyValueFeatureEncoder.MoveFeatureCount,
                        path,
                        lineNumber);
                    double probability = RequireNumber(entry, "probability", path, lineNumber);
                    if (probability < 0d || probability > 1d)
                    {
                        throw Invalid(path, lineNumber, "policy確率が0～1の範囲外です。");
                    }

                    probabilityTotal += probability;
                    if (Math.Abs(probability - 1d) <= 0.000000001d)
                    {
                        selectedMoveCount++;
                    }
                }

                if (selectedMoveCount != 1 || Math.Abs(probabilityTotal - 1d) > 0.000000001d)
                {
                    throw Invalid(path, lineNumber, "人間の選択手が一意ではありません。");
                }

                sampleCount++;
            }

            if (sampleCount == 0 || (requiresMirrorPairs && (sampleCount & 1) != 0))
            {
                throw Invalid(path, lineNumber, "反転拡張を含む学習サンプル数が不正です。");
            }
        }

        private static Dictionary<string, object> ParseObject(string path, int lineNumber, string line)
        {
            try
            {
                return JsonLineParser.ParseObject(line);
            }
            catch (Exception exception)
            {
                throw Invalid(path, lineNumber, "JSONを解析できません。", exception);
            }
        }

        private static string RequireString(
            IDictionary<string, object> value,
            string name,
            string path,
            int lineNumber,
            string expected = null)
        {
            if (!value.TryGetValue(name, out object raw) || !(raw is string result))
            {
                throw Invalid(path, lineNumber, name + "がありません。");
            }

            if (expected != null && !string.Equals(result, expected, StringComparison.Ordinal))
            {
                throw Invalid(path, lineNumber, name + "が対応バージョンではありません。");
            }
            return result;
        }

        private static bool RequireBool(
            IDictionary<string, object> value,
            string name,
            string path,
            int lineNumber)
        {
            if (!value.TryGetValue(name, out object raw) || !(raw is bool result))
            {
                throw Invalid(path, lineNumber, name + "がありません。");
            }
            return result;
        }

        private static double RequireNumber(
            IDictionary<string, object> value,
            string name,
            string path,
            int lineNumber,
            double? expected = null)
        {
            if (!value.TryGetValue(name, out object raw) || !TryGetFiniteNumber(raw, out double result))
            {
                throw Invalid(path, lineNumber, name + "が有限数ではありません。");
            }
            if (expected.HasValue && Math.Abs(result - expected.Value) > 0.000000001d)
            {
                throw Invalid(path, lineNumber, name + "が期待値と一致しません。");
            }
            return result;
        }

        private static void RequireVector(
            IDictionary<string, object> value,
            string name,
            int expectedCount,
            string path,
            int lineNumber)
        {
            if (!value.TryGetValue(name, out object raw)
                || !(raw is List<object> vector)
                || vector.Count != expectedCount)
            {
                throw Invalid(path, lineNumber, name + "の要素数が不正です。");
            }
            foreach (object item in vector)
            {
                if (!TryGetFiniteNumber(item, out _))
                {
                    throw Invalid(path, lineNumber, name + "に有限でない値があります。");
                }
            }
        }

        private static bool TryGetFiniteNumber(object value, out double number)
        {
            if (value is long integer)
            {
                number = integer;
                return true;
            }
            if (value is double floatingPoint
                && !double.IsNaN(floatingPoint)
                && !double.IsInfinity(floatingPoint))
            {
                number = floatingPoint;
                return true;
            }
            number = 0d;
            return false;
        }

        private static InvalidDataException Invalid(
            string path,
            int lineNumber,
            string message,
            Exception inner = null)
        {
            string fullMessage = $"{path} ({lineNumber}行目): {message}";
            return inner == null
                ? new InvalidDataException(fullMessage)
                : new InvalidDataException(fullMessage, inner);
        }
    }

    public sealed class HardTrainingPaths
    {
        public string Root { get; }
        public string HumanDirectory => System.IO.Path.Combine(Root, "Human");
        public string CurrentDirectory => System.IO.Path.Combine(Root, "Current");
        public string AdoptedDirectory => System.IO.Path.Combine(Root, "Adopted");
        public string RunsDirectory => System.IO.Path.Combine(Root, "Runs");
        public string CurrentModelPath => System.IO.Path.Combine(CurrentDirectory, "human_policy_model.json");

        public HardTrainingPaths(string root)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                throw new ArgumentException("Hard専用領域を指定してください。", nameof(root));
            }
            Root = System.IO.Path.GetFullPath(root).TrimEnd(
                System.IO.Path.DirectorySeparatorChar,
                System.IO.Path.AltDirectorySeparatorChar);
        }

        public string RequireInside(string path, string displayName)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException(displayName + "を指定してください。", nameof(path));
            }

            string fullPath = System.IO.Path.GetFullPath(path);
            string prefix = Root + System.IO.Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(displayName + "はHard専用領域内を指定してください。");
            }
            return fullPath;
        }

        public string RequireInsideRuns(string path, string displayName)
        {
            string fullPath = RequireInside(path, displayName);
            string runsPrefix = RunsDirectory.TrimEnd(
                System.IO.Path.DirectorySeparatorChar,
                System.IO.Path.AltDirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(runsPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(displayName + "はHard/Runs内を指定してください。");
            }
            return fullPath;
        }
    }

    public enum HardModelUpdateStage
    {
        ArchivesVerified,
        CurrentReplaced,
        CurrentVerified,
    }

    public sealed class HardModelUpdateResult
    {
        public string PreviousModelArchivePath { get; }
        public string AdoptedModelPath { get; }
        public string CurrentModelPath { get; }
        public string PreviousSha256 { get; }
        public string AdoptedSha256 { get; }

        internal HardModelUpdateResult(
            string previousModelArchivePath,
            string adoptedModelPath,
            string currentModelPath,
            string previousSha256,
            string adoptedSha256)
        {
            PreviousModelArchivePath = previousModelArchivePath;
            AdoptedModelPath = adoptedModelPath;
            CurrentModelPath = currentModelPath;
            PreviousSha256 = previousSha256;
            AdoptedSha256 = adoptedSha256;
        }
    }

    /// <summary>
    /// Hardモデルの履歴を上書きせず、Currentだけを置換可能な形で安全に更新します。
    /// </summary>
    public sealed class HardModelRepository
    {
        private const double VerificationTolerance = 0.000000001d;
        private readonly HardTrainingPaths paths;

        public HardTrainingPaths Paths => paths;

        public HardModelRepository(string hardRoot)
        {
            paths = new HardTrainingPaths(hardRoot);
        }

        public PolicyValueModel LoadCurrentVerified()
        {
            PolicyValueModel current = LoadVerifiedModel(paths.CurrentModelPath);
            string archivePath = GetArchivePath(current.Id);
            if (!File.Exists(archivePath))
            {
                throw new InvalidDataException("Currentに対応する採用履歴がありません: " + archivePath);
            }
            EnsureHash(archivePath, ComputeSha256(paths.CurrentModelPath));
            return current;
        }

        public HardModelUpdateResult TryAdopt(
            ModelEvaluationResult evaluation,
            string candidatePath,
            string candidateModelId,
            string incumbentModelId,
            Action<HardModelUpdateStage> stageHook = null)
        {
            if (evaluation == null) throw new ArgumentNullException(nameof(evaluation));
            return evaluation.IsAccepted
                ? Adopt(candidatePath, candidateModelId, incumbentModelId, stageHook)
                : null;
        }

        public HardModelUpdateResult Adopt(
            string candidatePath,
            string candidateModelId,
            string incumbentModelId,
            Action<HardModelUpdateStage> stageHook = null)
        {
            string fullCandidatePath = paths.RequireInsideRuns(candidatePath, "候補モデル");
            if (!File.Exists(paths.CurrentModelPath))
            {
                throw new FileNotFoundException("現在のHard採用モデルがありません。", paths.CurrentModelPath);
            }

            PolicyValueModel incumbent = LoadVerifiedModel(paths.CurrentModelPath);
            PolicyValueModel candidate = LoadVerifiedModel(fullCandidatePath);
            if (!string.Equals(incumbent.Id, incumbentModelId, StringComparison.Ordinal))
            {
                throw new InvalidDataException("CurrentモデルIDが評価時のモデルIDと一致しません。");
            }
            if (!string.Equals(candidate.Id, candidateModelId, StringComparison.Ordinal))
            {
                throw new InvalidDataException("候補モデルIDが評価時のモデルIDと一致しません。");
            }

            Directory.CreateDirectory(paths.CurrentDirectory);
            Directory.CreateDirectory(paths.AdoptedDirectory);

            string previousHash = ComputeSha256(paths.CurrentModelPath);
            string candidateHash = ComputeSha256(fullCandidatePath);
            string previousArchivePath = EnsureArchived(
                paths.CurrentModelPath,
                incumbent.Id,
                previousHash,
                out _);
            string adoptedPath = EnsureArchived(
                fullCandidatePath,
                candidate.Id,
                candidateHash,
                out bool candidateArchiveCreated);
            stageHook?.Invoke(HardModelUpdateStage.ArchivesVerified);

            string temporaryPath = paths.CurrentModelPath + ".new-" + Guid.NewGuid().ToString("N");
            string rollbackPath = paths.CurrentModelPath + ".rollback-" + Guid.NewGuid().ToString("N");
            bool currentReplaced = false;
            try
            {
                File.Copy(adoptedPath, temporaryPath, false);
                EnsureHash(temporaryPath, candidateHash);
                File.Replace(temporaryPath, paths.CurrentModelPath, rollbackPath, true);
                currentReplaced = true;
                stageHook?.Invoke(HardModelUpdateStage.CurrentReplaced);

                EnsureHash(paths.CurrentModelPath, candidateHash);
                PolicyValueModel reloaded = LoadVerifiedModel(paths.CurrentModelPath);
                if (!string.Equals(reloaded.Id, candidate.Id, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("更新後のCurrentモデルIDが候補と一致しません。");
                }
                stageHook?.Invoke(HardModelUpdateStage.CurrentVerified);

                File.Delete(rollbackPath);
                return new HardModelUpdateResult(
                    previousArchivePath,
                    adoptedPath,
                    paths.CurrentModelPath,
                    previousHash,
                    candidateHash);
            }
            catch
            {
                if (currentReplaced)
                {
                    RestoreCurrent(rollbackPath, previousHash);
                }
                if (candidateArchiveCreated && File.Exists(adoptedPath))
                {
                    File.Delete(adoptedPath);
                }
                throw;
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
                if (File.Exists(rollbackPath)) File.Delete(rollbackPath);
            }
        }

        public static string ComputeSha256(string path)
        {
            using (SHA256 sha256 = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
            {
                return BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", string.Empty);
            }
        }

        private string EnsureArchived(
            string sourcePath,
            string modelId,
            string expectedHash,
            out bool created)
        {
            string archivePath = GetArchivePath(modelId);
            if (File.Exists(archivePath))
            {
                EnsureHash(archivePath, expectedHash);
                created = false;
                return archivePath;
            }

            string temporaryPath = archivePath + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.Copy(sourcePath, temporaryPath, false);
                EnsureHash(temporaryPath, expectedHash);
                File.Move(temporaryPath, archivePath);
                EnsureHash(archivePath, expectedHash);
                created = true;
                return archivePath;
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }

        private void RestoreCurrent(string rollbackPath, string expectedHash)
        {
            if (!File.Exists(rollbackPath))
            {
                throw new IOException("Currentの復元用ファイルがありません。");
            }

            string restorePath = paths.CurrentModelPath + ".restore-" + Guid.NewGuid().ToString("N");
            try
            {
                File.Copy(rollbackPath, restorePath, false);
                EnsureHash(restorePath, expectedHash);
                File.Replace(restorePath, paths.CurrentModelPath, null, true);
                EnsureHash(paths.CurrentModelPath, expectedHash);
            }
            finally
            {
                if (File.Exists(restorePath)) File.Delete(restorePath);
            }
        }

        private string GetArchivePath(string modelId)
        {
            if (string.IsNullOrWhiteSpace(modelId))
            {
                throw new InvalidDataException("モデルIDがありません。");
            }
            char[] invalid = System.IO.Path.GetInvalidFileNameChars();
            string safeId = new string(modelId
                .Select(character => invalid.Contains(character) ? '_' : character)
                .ToArray());
            return System.IO.Path.Combine(paths.AdoptedDirectory, safeId + ".json");
        }

        private static PolicyValueModel LoadVerifiedModel(string path)
        {
            PolicyValueModel model = PolicyValueModel.Load(path);
            if (!model.VerifyEmbeddedPrediction(VerificationTolerance, out string message))
            {
                throw new InvalidDataException("モデル照合に失敗しました: " + message);
            }
            return model;
        }

        private static void EnsureHash(string path, string expectedHash)
        {
            string actualHash = ComputeSha256(path);
            if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "SHA-256が一致しません: {0} (expected={1}, actual={2})",
                        path,
                        expectedHash,
                        actualHash));
            }
        }
    }
}
