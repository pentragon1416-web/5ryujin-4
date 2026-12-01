using System;
using System.Collections.Generic;
using System.IO;

namespace Goryujin.AI
{
    public sealed class NormalIntegratedPreflightResult
    {
        public IReadOnlyList<string> Checks { get; }
        public IReadOnlyList<string> Errors { get; }
        public string ChampionSha256 { get; }
        public long CDriveFreeBytes { get; }
        public bool Passed => Errors.Count == 0;

        internal NormalIntegratedPreflightResult(
            List<string> checks,
            List<string> errors,
            string championSha256,
            long cDriveFreeBytes)
        {
            Checks = checks.AsReadOnly();
            Errors = errors.AsReadOnly();
            ChampionSha256 = championSha256 ?? string.Empty;
            CDriveFreeBytes = cDriveFreeBytes;
        }
    }

    public static class NormalIntegratedPreflight
    {
        public const string ApprovedProjectPath = @"C:\Users\pentr\5ryujin-4";
        public const string Stage5F1ReportSha256 =
            "5AD1071F757EC643C918ED00EF165642C617853F276393BBFCC0FE9CECCEA65A";
        public const string Stage5F1SupplementSha256 =
            "3C88B78019B5BD34AC030852C35DCCAB340FB36C98C682745E8A98F090BC09E4";

        public static NormalIntegratedPreflightResult Inspect(string projectRoot)
        {
            var checks = new List<string>();
            var errors = new List<string>();
            string root = Path.GetFullPath(projectRoot ?? string.Empty).TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.Equals(root, ApprovedProjectPath, StringComparison.OrdinalIgnoreCase))
                errors.Add("作業対象プロジェクトがPC-A承認パスと一致しません。");
            else
                checks.Add("project-path");

            string report = Path.Combine(root, "Docs", "NormalIntegrationDesign_Stage5F1_20261127.md");
            string supplement = Path.Combine(root, "Docs", "NormalIntegrationDesign_Stage5F1_Supplement_20261127.md");
            RequireHash(report, Stage5F1ReportSha256, "stage5f1-report", checks, errors);
            RequireHash(supplement, Stage5F1SupplementSha256, "stage5f1-supplement", checks, errors);

            string champion = Path.Combine(root, "TrainingArtifacts", "champion.json");
            string checkpoint = Path.Combine(root, "TrainingArtifacts", "symmetric_training_checkpoint.json");
            string runtime = Path.Combine(root, "Assets", "Resources", "AI", "policy_value_model.json");
            string championSha = ExistingSha(champion, "champion", errors);
            string checkpointSha = ExistingSha(checkpoint, "checkpoint", errors);
            string runtimeSha = ExistingSha(runtime, "runtime", errors);
            if (!string.IsNullOrEmpty(championSha)
                && championSha == checkpointSha
                && championSha == runtimeSha)
                checks.Add("model-three-way-sha");
            else
                errors.Add("Champion、Checkpoint、実行用NormalモデルのSHAが一致しません。");
            if (File.Exists(champion)
                && File.ReadAllText(champion).Contains(
                    "\"id\":\"" + NormalIntegratedLearningSettings.ApprovedChampionId + "\""))
                checks.Add("approved-champion-id");
            else
                errors.Add("現Champion IDが承認値と一致しません。");

            string iterationState = Path.Combine(root, "TrainingArtifacts", "iteration_state.json");
            if (File.Exists(iterationState))
            {
                string state = File.ReadAllText(iterationState);
                if (state.Contains("\"nextSeed\": 30610") && state.Contains("\"completedIterations\": 50"))
                    checks.Add("iteration-state-50-30610");
                else
                    errors.Add("iteration_state.jsonが50回完了・次seed 30610ではありません。");
            }
            else errors.Add("iteration_state.jsonがありません。");

            RequireHash(
                Path.Combine(root, "EvaluationSuites", "Normal", "Stage5B2_20261126", "preliminary", "opening_suite.json"),
                NormalIntegratedLearningSettings.PreliminarySuiteSha256,
                "preliminary-suite-unchanged", checks, errors);
            RequireHash(
                Path.Combine(root, "EvaluationSuites", "Normal", "Stage5B2_20261126", "confirmation", "opening_suite.json"),
                NormalIntegratedLearningSettings.ConfirmationSuiteSha256,
                "confirmation-suite-unchanged", checks, errors);

            string activeLock = Path.Combine(root, "TrainingArtifacts", "NormalIntegrated", "active.lock");
            if (File.Exists(activeLock)) errors.Add("所有未確認の統合lockがあります。");
            else checks.Add("no-integration-lock");

            long free = -1;
            try
            {
                free = new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace;
                if (free <= 0) errors.Add("Cドライブ空き容量を確認できません。");
                else checks.Add("drive-free-space-readable");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                errors.Add("Cドライブ空き容量確認に失敗しました: " + ex.Message);
            }

            return new NormalIntegratedPreflightResult(checks, errors, championSha, free);
        }

        private static void RequireHash(
            string path,
            string expected,
            string check,
            List<string> checks,
            List<string> errors)
        {
            if (!File.Exists(path))
            {
                errors.Add(check + "がありません。");
                return;
            }
            string actual = NormalSafeFileStore.FileSha256(path);
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                errors.Add(check + "のSHA-256が一致しません。");
            else
                checks.Add(check);
        }

        private static string ExistingSha(string path, string role, List<string> errors)
        {
            if (!File.Exists(path))
            {
                errors.Add(role + "モデルがありません。");
                return string.Empty;
            }
            return NormalSafeFileStore.FileSha256(path);
        }
    }
}
