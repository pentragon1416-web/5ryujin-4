using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Goryujin.AI
{
    public enum NormalProgressCommitStage
    {
        TemporaryWritten,
        StateReplaced,
    }

    [Serializable]
    public sealed class NormalTrainingProgressState
    {
        public int formatVersion;
        public int seedBase;
        public int nextSeed;
        public int completedIterations;
    }

    /// <summary>
    /// Reserves the next Normal seed without changing iteration_state.json.
    /// Progress is advanced only after the complete iteration succeeds.
    /// </summary>
    public sealed class NormalTrainingRunReservation
    {
        internal string StatePath { get; }
        internal string OriginalHash { get; }
        internal bool OriginalExists { get; }

        public int SeedBase { get; }
        public int RunSeed { get; }
        public int NextSeed { get; }
        public int CompletedIterationsBefore { get; }
        public int CompletedIterationsAfter => CompletedIterationsBefore + 1;

        internal NormalTrainingRunReservation(
            string statePath,
            string originalHash,
            bool originalExists,
            int seedBase,
            int runSeed,
            int nextSeed,
            int completedIterationsBefore)
        {
            StatePath = statePath;
            OriginalHash = originalHash;
            OriginalExists = originalExists;
            SeedBase = seedBase;
            RunSeed = runSeed;
            NextSeed = nextSeed;
            CompletedIterationsBefore = completedIterationsBefore;
        }
    }

    public sealed class NormalTrainingProgressStore
    {
        public string StatePath { get; }

        public NormalTrainingProgressStore(string statePath)
        {
            if (string.IsNullOrWhiteSpace(statePath))
                throw new ArgumentException("進捗ファイルを指定してください。", nameof(statePath));

            StatePath = Path.GetFullPath(statePath);
            LearningWorkspaceSafety.RequireNormalOutput(StatePath, "Normal進捗ファイル");
        }

        public NormalTrainingProgressState Load()
        {
            if (!File.Exists(StatePath)) return null;

            Dictionary<string, object> json;
            try
            {
                json = JsonLineParser.ParseObject(File.ReadAllText(StatePath, Encoding.UTF8));
            }
            catch (Exception exception)
            {
                throw new InvalidDataException(
                    "Normalの進捗ファイルを読み込めません: " + StatePath,
                    exception);
            }
            var state = new NormalTrainingProgressState
            {
                formatVersion = GetInt(json, "formatVersion"),
                seedBase = GetInt(json, "seedBase"),
                nextSeed = GetInt(json, "nextSeed"),
                completedIterations = GetInt(json, "completedIterations"),
            };
            if (state == null || state.formatVersion != 1 || state.completedIterations < 0)
                throw new InvalidDataException("Normalの進捗ファイルが不正です: " + StatePath);
            return state;
        }

        public NormalTrainingRunReservation Prepare(
            int configuredSeedBase,
            int selfPlayGameCount,
            int evaluationGameCount,
            int? migratedNextSeed = null)
        {
            if (selfPlayGameCount <= 0)
                throw new ArgumentOutOfRangeException(nameof(selfPlayGameCount));
            if (evaluationGameCount <= 0)
                throw new ArgumentOutOfRangeException(nameof(evaluationGameCount));

            bool exists = File.Exists(StatePath);
            string originalHash = exists ? ComputeSha256(StatePath) : null;
            NormalTrainingProgressState state = Load();
            int runSeed;
            int completedIterations;
            if (state != null && state.seedBase == configuredSeedBase)
            {
                runSeed = state.nextSeed;
                completedIterations = state.completedIterations;
            }
            else
            {
                runSeed = migratedNextSeed ?? configuredSeedBase;
                completedIterations = 0;
            }

            int seedStep = Math.Max(1, selfPlayGameCount + evaluationGameCount);
            return new NormalTrainingRunReservation(
                StatePath,
                originalHash,
                exists,
                configuredSeedBase,
                runSeed,
                unchecked(runSeed + seedStep),
                completedIterations);
        }

        public void Commit(
            NormalTrainingRunReservation reservation,
            Action<NormalProgressCommitStage> stageHook = null)
        {
            if (reservation == null) throw new ArgumentNullException(nameof(reservation));
            if (!string.Equals(StatePath, reservation.StatePath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("別のNormal進捗ファイル用の予約です。");

            bool currentExists = File.Exists(StatePath);
            string currentHash = currentExists ? ComputeSha256(StatePath) : null;
            if (currentExists != reservation.OriginalExists
                || !string.Equals(currentHash, reservation.OriginalHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "学習開始後にNormal進捗ファイルが変更されたため、上書きを中止しました。");
            }

            var nextState = new NormalTrainingProgressState
            {
                formatVersion = 1,
                seedBase = reservation.SeedBase,
                nextSeed = reservation.NextSeed,
                completedIterations = reservation.CompletedIterationsAfter,
            };
            WriteAtomically(Serialize(nextState), stageHook);

            NormalTrainingProgressState verified = Load();
            if (verified.seedBase != nextState.seedBase
                || verified.nextSeed != nextState.nextSeed
                || verified.completedIterations != nextState.completedIterations)
                throw new IOException("Normal進捗ファイルの更新後検証に失敗しました。");
        }

        private void WriteAtomically(
            string contents,
            Action<NormalProgressCommitStage> stageHook)
        {
            string directory = Path.GetDirectoryName(StatePath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            string suffix = Guid.NewGuid().ToString("N");
            string temporaryPath = StatePath + ".new-" + suffix;
            string rollbackPath = StatePath + ".rollback-" + suffix;
            bool hadOriginal = File.Exists(StatePath);
            bool replaced = false;
            try
            {
                File.WriteAllText(temporaryPath, contents, new UTF8Encoding(false));
                stageHook?.Invoke(NormalProgressCommitStage.TemporaryWritten);
                if (hadOriginal) File.Replace(temporaryPath, StatePath, rollbackPath);
                else File.Move(temporaryPath, StatePath);
                replaced = true;
                stageHook?.Invoke(NormalProgressCommitStage.StateReplaced);
                if (File.Exists(rollbackPath)) File.Delete(rollbackPath);
            }
            catch (Exception updateException)
            {
                try
                {
                    if (replaced)
                    {
                        if (hadOriginal && File.Exists(rollbackPath))
                        {
                            if (File.Exists(StatePath)) File.Replace(rollbackPath, StatePath, null);
                            else File.Move(rollbackPath, StatePath);
                        }
                        else if (!hadOriginal && File.Exists(StatePath))
                        {
                            File.Delete(StatePath);
                        }
                    }
                }
                catch (Exception restoreException)
                {
                    throw new IOException(
                        "Normal進捗ファイルの更新と復元に失敗しました。退避ファイルを保護します: "
                        + rollbackPath,
                        new AggregateException(updateException, restoreException));
                }
                throw;
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }

        public static string ComputeSha256(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var algorithm = SHA256.Create())
            {
                byte[] hash = algorithm.ComputeHash(stream);
                var builder = new StringBuilder(hash.Length * 2);
                foreach (byte value in hash) builder.Append(value.ToString("X2"));
                return builder.ToString();
            }
        }

        private static int GetInt(IDictionary<string, object> json, string name)
        {
            if (!json.TryGetValue(name, out object value))
                throw new InvalidDataException("Normal進捗ファイルに" + name + "がありません。");
            try
            {
                long converted = Convert.ToInt64(value, CultureInfo.InvariantCulture);
                return checked((int)converted);
            }
            catch (Exception exception) when (
                exception is FormatException
                || exception is InvalidCastException
                || exception is OverflowException)
            {
                throw new InvalidDataException(
                    "Normal進捗ファイルの" + name + "が整数ではありません。",
                    exception);
            }
        }

        private static string Serialize(NormalTrainingProgressState state)
        {
            return "{\n"
                + "    \"formatVersion\": " + state.formatVersion.ToString(CultureInfo.InvariantCulture) + ",\n"
                + "    \"seedBase\": " + state.seedBase.ToString(CultureInfo.InvariantCulture) + ",\n"
                + "    \"nextSeed\": " + state.nextSeed.ToString(CultureInfo.InvariantCulture) + ",\n"
                + "    \"completedIterations\": "
                + state.completedIterations.ToString(CultureInfo.InvariantCulture)
                + "\n}\n";
        }
    }

    public static class LearningWorkspaceSafety
    {
        private static readonly string[] CloudDirectoryNames =
        {
            "OneDrive",
            "Dropbox",
            "Google Drive",
            "GoogleDrive",
            "iCloudDrive",
        };

        public static void RequireLocalUnsynchronizedProject(string projectRoot)
        {
            if (string.IsNullOrWhiteSpace(projectRoot))
                throw new ArgumentException("プロジェクトの場所を指定してください。", nameof(projectRoot));

            string fullPath = Path.GetFullPath(projectRoot);
            string[] segments = fullPath.Split(
                new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                StringSplitOptions.RemoveEmptyEntries);
            foreach (string segment in segments)
            {
                foreach (string cloudName in CloudDirectoryNames)
                {
                    if (string.Equals(segment, cloudName, StringComparison.OrdinalIgnoreCase)
                        || segment.StartsWith(cloudName + " -", StringComparison.OrdinalIgnoreCase)
                        || segment.StartsWith(cloudName + " (", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException(
                            "学習プロジェクトを自動同期フォルダーに置くことはできません: " + fullPath);
                    }
                }
            }
        }

        public static void RequireNormalOutput(string path, string targetName)
        {
            string fullPath = Path.GetFullPath(path);
            string marker = Path.DirectorySeparatorChar + "Hard" + Path.DirectorySeparatorChar;
            if (fullPath.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
                throw new InvalidOperationException(targetName + "をHard専用領域に保存することはできません。");
        }
    }
}
