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
        private string CommitPath => Path.Combine(paths.CurrentDirectory, "adoption.sha256");
        private readonly HardTrainingPaths paths;

        public HardTrainingPaths Paths => paths;

        public HardModelRepository(string hardRoot)
        {
            paths = new HardTrainingPaths(hardRoot);
        }

        public PolicyValueModel LoadCurrentVerified()
        {
            return ReadCurrent(out _);
        }

        public HardModelManifest RequireCurrentManifest()
        {
            ReadCurrent(out var record);
            return record ?? throw new InvalidDataException("旧HARD履歴の正式採用条件は未確認です。本番収録できません。");
        }

        private PolicyValueModel ReadCurrent(out HardModelManifest record)
        {
            var model = PolicyValueModel.LoadHard(paths.CurrentModelPath);
            string archive = GetArchivePath(model.Id);
            EnsureHash(archive, model.SourceSha256);
            string manifest = archive + ".manifest";
            record = null;
            // 旧形式は評価相手としてのみ使用可能。片方だけ存在する場合は更新途中または破損。
            if (File.Exists(CommitPath) || File.Exists(manifest))
            {
                if (!File.Exists(CommitPath) || !File.Exists(manifest))
                    throw new InvalidDataException("HARD採用記録が不完全です。Currentと履歴を確認してください。");
                record = HardModelManifest.Parse(ReadExact(manifest), ReadExact(CommitPath));
                record.RequireSame(model);
            }
            return model;
        }

        private static string ReadExact(string path) =>
            new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path));

        public HardModelUpdateResult TryAdopt(
            ModelEvaluationResult evaluation,
            string candidatePath,
            string candidateModelId,
            string incumbentModelId,
            Action<HardModelUpdateStage> stageHook = null)
        {
            if (evaluation == null) throw new ArgumentNullException(nameof(evaluation));
            if (!evaluation.IsAccepted) return null;
            string source = paths.RequireInsideRuns(candidatePath, "候補モデル");
            var record = HardModelManifest.Create(evaluation);
            var previous = evaluation.EvaluatedIncumbent;
            if (record.ModelId != candidateModelId || previous.Id != incumbentModelId)
                throw new InvalidDataException("候補または現行のIDが評価と一致しません。");

            using (File.Open(CommitPath + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
            {
                var current = ReadCurrent(out var oldRecord);
                if (current.Id != previous.Id || current.SourceSha256 != previous.SourceSha256)
                    throw new InvalidDataException("評価後にCurrentが変更されました。");
                record.RequireSame(PolicyValueModel.LoadHard(source));
                return Commit(source, record, previous, oldRecord, stageHook);
            }
        }

        private HardModelUpdateResult Commit(string source, HardModelManifest record,
            PolicyValueModel previous, HardModelManifest oldRecord, Action<HardModelUpdateStage> stageHook)
        {
            string previousArchive = GetArchivePath(previous.Id);
            string archive = GetArchivePath(record.ModelId);
            string manifest = archive + ".manifest";
            string suffix = Guid.NewGuid().ToString("N");
            string temporary = paths.CurrentModelPath + ".new-" + suffix;
            string rollback = paths.CurrentModelPath + ".rollback-" + suffix;
            string pending = CommitPath + ".new-" + suffix;
            bool replaced = false;
            bool archiveCreated = false;
            bool manifestCreated = false;
            try
            {
                if (File.Exists(archive) || File.Exists(manifest))
                    throw new InvalidDataException("同じIDのHARD履歴があります。上書きできません。");
                ArchiveNew(source, archive, record.Sha256);
                archiveCreated = true;
                using (var writer = new StreamWriter(File.Open(manifest, FileMode.CreateNew, FileAccess.Write),
                    new UTF8Encoding(false)))
                {
                    manifestCreated = true;
                    writer.Write(record.Text);
                }
                File.WriteAllText(pending, record.Digest, new UTF8Encoding(false));
                HardModelManifest.Parse(ReadExact(manifest), ReadExact(pending));
                stageHook?.Invoke(HardModelUpdateStage.ArchivesVerified);

                File.Copy(archive, temporary, false);
                EnsureHash(temporary, record.Sha256);
                EnsureHash(paths.CurrentModelPath, previous.SourceSha256);
                File.Replace(temporary, paths.CurrentModelPath, rollback, true);
                replaced = true;
                stageHook?.Invoke(HardModelUpdateStage.CurrentReplaced);
                record.RequireSame(PolicyValueModel.LoadHard(paths.CurrentModelPath));
                stageHook?.Invoke(HardModelUpdateStage.CurrentVerified);

                EnsureHash(source, record.Sha256);
                EnsureHash(archive, record.Sha256);
                EnsureHash(paths.CurrentModelPath, record.Sha256);
                EnsureHash(previousArchive, previous.SourceSha256);
                EnsureHash(rollback, previous.SourceSha256);
                EnsureHash(manifest, record.Digest);
                if (ReadExact(pending) != record.Digest)
                    throw new InvalidDataException("採用確定前に記録が変更されました。");
                var result = new HardModelUpdateResult(previousArchive, archive,
                    paths.CurrentModelPath, previous.SourceSha256, record.Sha256);

                // 最後の同一ディレクトリ内の移動・置換だけが確定点。それまでは新Currentを収録できない。
                if (oldRecord == null)
                    File.Move(pending, CommitPath);
                else
                {
                    if (ReadExact(CommitPath) != oldRecord.Digest)
                        throw new InvalidDataException("旧採用記録が変更されました。");
                    File.Replace(pending, CommitPath, CommitPath + ".previous-" + suffix, true);
                }
                RemoveTemporary(rollback);
                return result;
            }
            catch
            {
                // 復元に失敗した場合は旧本体の退避ファイルと両世代の履歴を残す。
                if (replaced) RestoreCurrent(rollback, previous.SourceSha256);
                if (manifestCreated) File.Delete(manifest);
                if (archiveCreated) File.Delete(archive);
                RemoveTemporary(rollback);
                throw;
            }
            finally
            {
                RemoveTemporary(temporary);
                RemoveTemporary(pending);
            }
        }

        private static void RemoveTemporary(string path)
        {
            // 確定済みの更新を一時ファイルの削除失敗で巻き戻さない。
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static string ComputeSha256(string path)
        {
            using (SHA256 sha256 = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
            {
                return BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", string.Empty);
            }
        }

        private static void ArchiveNew(string sourcePath, string archivePath, string expectedHash)
        {
            string temporaryPath = archivePath + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.Copy(sourcePath, temporaryPath, false);
                EnsureHash(temporaryPath, expectedHash);
                File.Move(temporaryPath, archivePath);
            }
            finally
            {
                RemoveTemporary(temporaryPath);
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
