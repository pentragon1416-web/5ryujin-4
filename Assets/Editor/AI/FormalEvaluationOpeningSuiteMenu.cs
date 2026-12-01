using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Goryujin.AI;
using Goryujin.GameCore;
using UnityEditor;
using UnityEngine;

public static class FormalEvaluationOpeningSuiteMenu
{
    private const string OutputRelativePath =
        "EvaluationSuites/Normal/Stage5B2_20261126";

    [MenuItem("Tools/Goryujin AI/Generate Stage 5-B-2 Formal Opening Suites")]
    public static void GenerateStage5B2Artifacts()
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string outputDirectory = Path.Combine(projectRoot, OutputRelativePath);
        if (Directory.Exists(outputDirectory))
            throw new IOException("Output directory already exists; refusing to overwrite: " + outputDirectory);

        FormalEvaluationOpeningSuiteBundle bundle = FormalEvaluationOpeningSuiteGenerator.GenerateBundle();
        string preliminaryDirectory = Path.Combine(outputDirectory, "preliminary");
        string confirmationDirectory = Path.Combine(outputDirectory, "confirmation");
        string preliminaryPath = Path.Combine(preliminaryDirectory, "opening_suite.json");
        string confirmationPath = Path.Combine(confirmationDirectory, "opening_suite.json");
        string preliminaryFileHash = FormalEvaluationOpeningSuiteStorage.SaveNew(
            preliminaryPath,
            bundle.Preliminary.Suite);
        string confirmationFileHash = FormalEvaluationOpeningSuiteStorage.SaveNew(
            confirmationPath,
            bundle.Confirmation.Suite);

        FormalEvaluationOpeningSuiteStorage.WriteUtf8New(
            Path.Combine(preliminaryDirectory, "opening_suite.sha256"),
            preliminaryFileHash + "  opening_suite.json\n");
        FormalEvaluationOpeningSuiteStorage.WriteUtf8New(
            Path.Combine(confirmationDirectory, "opening_suite.sha256"),
            confirmationFileHash + "  opening_suite.json\n");

        var reloadedPreliminary = FormalEvaluationOpeningSuiteStorage.LoadAndVerify(preliminaryPath);
        var reloadedConfirmation = FormalEvaluationOpeningSuiteStorage.LoadAndVerify(confirmationPath);
        FormalEvaluationOpeningSuiteValidator.ValidateBundle(reloadedPreliminary, reloadedConfirmation);

        FormalEvaluationOpeningSuiteStorage.WriteUtf8New(
            Path.Combine(outputDirectory, "opening_features.csv"),
            FormalEvaluationOpeningSuiteStorage.BuildFeatureCsv(
                new[] { reloadedPreliminary, reloadedConfirmation }));
        FormalEvaluationOpeningSuiteStorage.WriteUtf8New(
            Path.Combine(outputDirectory, "generation_audit.csv"),
            FormalEvaluationOpeningSuiteStorage.BuildAuditCsv(
                bundle.Preliminary.Audit.Concat(bundle.Confirmation.Audit)));
        FormalEvaluationOpeningSuiteStorage.WriteUtf8New(
            Path.Combine(outputDirectory, "diversity_summary.json"),
            BuildDiversitySummary(reloadedPreliminary, reloadedConfirmation));

        string legacyComparison = BuildLegacyComparison(
            GetCommandLineValue("-stage5B2LegacySuitePath"),
            reloadedPreliminary,
            reloadedConfirmation);
        FormalEvaluationOpeningSuiteStorage.WriteUtf8New(
            Path.Combine(outputDirectory, "legacy_stage3b3_comparison.txt"),
            legacyComparison);

        var manifest = new StringBuilder();
        manifest.AppendLine("format=normal-formal-opening-bundle-v1");
        manifest.AppendLine("createdFor=Stage5-B-2");
        manifest.AppendLine("createdDate=2026-11-26");
        manifest.AppendLine("rulesVersion=" + GameState.RulesVersion);
        manifest.AppendLine("randomVersion=" + DeterministicRandom.Version);
        manifest.AppendLine("generatorVersion=" + FormalEvaluationOpeningSuiteDefinition.GeneratorVersion);
        manifest.AppendLine("selectionPolicy=" + FormalEvaluationOpeningSuiteDefinition.SelectionPolicy);
        manifest.AppendLine("preliminarySuiteId=" + reloadedPreliminary.SuiteId);
        manifest.AppendLine("preliminaryPurpose=" + reloadedPreliminary.Purpose);
        manifest.AppendLine("preliminaryOpeningCount=" + reloadedPreliminary.Openings.Count);
        manifest.AppendLine("preliminaryMasterSeed=" + reloadedPreliminary.MasterSeed);
        manifest.AppendLine("preliminaryMatchSeedBase=" + reloadedPreliminary.MatchSeedBase);
        manifest.AppendLine("preliminarySuiteSha256=" + reloadedPreliminary.SuiteSha256);
        manifest.AppendLine("preliminaryFileSha256=" + preliminaryFileHash);
        manifest.AppendLine("confirmationSuiteId=" + reloadedConfirmation.SuiteId);
        manifest.AppendLine("confirmationPurpose=" + reloadedConfirmation.Purpose);
        manifest.AppendLine("confirmationOpeningCount=" + reloadedConfirmation.Openings.Count);
        manifest.AppendLine("confirmationIntermediateCount=50");
        manifest.AppendLine("confirmationMasterSeed=" + reloadedConfirmation.MasterSeed);
        manifest.AppendLine("confirmationMatchSeedBase=" + reloadedConfirmation.MatchSeedBase);
        manifest.AppendLine("confirmationSuiteSha256=" + reloadedConfirmation.SuiteSha256);
        manifest.AppendLine("confirmationFileSha256=" + confirmationFileHash);
        manifest.AppendLine("formalEvaluationGames=240");
        manifest.AppendLine("completeGamesExecuted=0");
        manifest.AppendLine("modelsUsed=none");
        manifest.AppendLine("evaluationResultsUsedForSelection=false");
        FormalEvaluationOpeningSuiteStorage.WriteUtf8New(
            Path.Combine(outputDirectory, "generation_manifest.txt"),
            manifest.ToString());

        Debug.Log(
            "Stage 5-B-2 formal opening suites generated and replay-verified: "
            + outputDirectory);
    }

    private static string BuildDiversitySummary(
        FormalEvaluationOpeningSuiteArtifact preliminary,
        FormalEvaluationOpeningSuiteArtifact confirmation)
    {
        SimilarityMetrics preliminarySimilarity = MeasureSimilarity(preliminary.Openings);
        SimilarityMetrics confirmationSimilarity = MeasureSimilarity(confirmation.Openings);
        double crossMaximum = MeasureCrossMaximum(preliminary.Openings, confirmation.Openings);
        var builder = new StringBuilder();
        builder.AppendLine("{");
        builder.AppendLine("  \"formatVersion\": 1,");
        builder.AppendLine("  \"classificationNote\": \"Lane, advance and route classes are model-independent geometric proxies, not proof of attack or defense quality.\",");
        builder.AppendLine("  \"preliminary\": " + BuildSuiteSummary(preliminary, preliminarySimilarity) + ",");
        builder.AppendLine("  \"confirmation\": " + BuildSuiteSummary(confirmation, confirmationSimilarity) + ",");
        builder.AppendLine("  \"crossSuiteMaximumOccupiedCellJaccard\": " + Invariant(crossMaximum));
        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string BuildSuiteSummary(
        FormalEvaluationOpeningSuiteArtifact suite,
        SimilarityMetrics similarity)
    {
        return "{"
            + "\"openingCount\":" + suite.Openings.Count + ","
            + "\"plyCounts\":" + CountsJson(suite.Openings, item => item.Features.PlyCount.ToString(CultureInfo.InvariantCulture)) + ","
            + "\"laneClasses\":" + CountsJson(suite.Openings, item => item.Features.LaneClass) + ","
            + "\"advanceClasses\":" + CountsJson(suite.Openings, item => item.Features.AdvanceClass) + ","
            + "\"routeClasses\":" + CountsJson(suite.Openings, item => item.Features.RouteClass) + ","
            + "\"player1ToMove\":" + suite.Openings.Count(item => !item.Opening.ExpectedCurrentPlayer) + ","
            + "\"player2ToMove\":" + suite.Openings.Count(item => item.Opening.ExpectedCurrentPlayer) + ","
            + "\"maximumOccupiedCellJaccard\":" + Invariant(similarity.Maximum) + ","
            + "\"meanNearestOccupiedCellJaccard\":" + Invariant(similarity.MeanNearest)
            + "}";
    }

    private static string CountsJson(
        IEnumerable<FormalEvaluationOpeningRecord> records,
        Func<FormalEvaluationOpeningRecord, string> selector)
    {
        return "{" + string.Join(",", records.GroupBy(selector)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => "\"" + group.Key + "\":" + group.Count())) + "}";
    }

    private static SimilarityMetrics MeasureSimilarity(
        IReadOnlyList<FormalEvaluationOpeningRecord> records)
    {
        List<HashSet<int>> occupied = records.Select(OccupiedCells).ToList();
        double maximum = 0d;
        double nearestSum = 0d;
        for (int left = 0; left < occupied.Count; left++)
        {
            double nearest = 0d;
            for (int right = 0; right < occupied.Count; right++)
            {
                if (left == right) continue;
                double similarity = Jaccard(occupied[left], occupied[right]);
                maximum = Math.Max(maximum, similarity);
                nearest = Math.Max(nearest, similarity);
            }
            nearestSum += nearest;
        }
        return new SimilarityMetrics(
            maximum,
            occupied.Count == 0 ? 0d : nearestSum / occupied.Count);
    }

    private static double MeasureCrossMaximum(
        IReadOnlyList<FormalEvaluationOpeningRecord> left,
        IReadOnlyList<FormalEvaluationOpeningRecord> right)
    {
        List<HashSet<int>> leftCells = left.Select(OccupiedCells).ToList();
        List<HashSet<int>> rightCells = right.Select(OccupiedCells).ToList();
        double maximum = 0d;
        foreach (HashSet<int> a in leftCells)
        foreach (HashSet<int> b in rightCells)
            maximum = Math.Max(maximum, Jaccard(a, b));
        return maximum;
    }

    private static HashSet<int> OccupiedCells(FormalEvaluationOpeningRecord record)
    {
        GameState state = record.Opening.Replay();
        var result = new HashSet<int>();
        for (int y = 0; y < GameState.BoardHeight; y++)
        for (int x = 0; x < GameState.BoardWidth; x++)
            if (state.TryGetCell(x, y, out _)) result.Add((y * GameState.BoardWidth) + x);
        return result;
    }

    private static double Jaccard(ISet<int> left, ISet<int> right)
    {
        int intersection = left.Count(item => right.Contains(item));
        int union = left.Count + right.Count - intersection;
        return union == 0 ? 1d : intersection / (double)union;
    }

    private static string BuildLegacyComparison(
        string legacyPath,
        FormalEvaluationOpeningSuiteArtifact preliminary,
        FormalEvaluationOpeningSuiteArtifact confirmation)
    {
        if (string.IsNullOrWhiteSpace(legacyPath))
            return "status=not-requested\noverlapCheck=not-performed\n";
        string fullPath = Path.GetFullPath(legacyPath);
        string json = File.ReadAllText(fullPath, Encoding.UTF8);
        LegacyOpeningSuite legacy = JsonUtility.FromJson<LegacyOpeningSuite>(json);
        if (legacy == null || legacy.openings == null)
            throw new InvalidDataException("Legacy Stage3-B-3 opening suite could not be parsed.");

        var newKeys = new HashSet<string>(
            preliminary.Openings.Concat(confirmation.Openings)
                .Select(item => item.Opening.DuplicateKey),
            StringComparer.Ordinal);
        int overlap = 0;
        foreach (LegacyOpeningEntry entry in legacy.openings)
        {
            var moves = new List<GameMove>();
            foreach (LegacyOpeningMove move in entry.moves)
            {
                if (!Enum.TryParse(move.piece, false, out PieceType pieceType))
                    throw new InvalidDataException("Unknown legacy piece type: " + move.piece);
                moves.Add(GameMove.Place(pieceType, move.orientation, move.x, move.y));
            }
            var opening = new PairedEvaluationOpening(
                "legacy-stage3b3-" + entry.openingId,
                moves,
                entry.expectedCurrentPlayer);
            if (newKeys.Contains(opening.DuplicateKey)) overlap++;
        }

        return "status=verified\n"
            + "purpose=regression-only\n"
            + "sourcePath=" + fullPath + "\n"
            + "sourceFileSha256=" + FormalEvaluationOpeningSuiteStorage.ComputeFileSha256(fullPath) + "\n"
            + "legacySuiteId=" + legacy.suiteId + "\n"
            + "legacyOpeningCount=" + legacy.openings.Length + "\n"
            + "replayedUnderCurrentRules=" + legacy.openings.Length + "\n"
            + "exactOrHorizontalMirrorOverlapWithNew120=" + overlap + "\n"
            + "eligibleForFormalReuse=false\n";
    }

    private static string GetCommandLineValue(string key)
    {
        string[] arguments = Environment.GetCommandLineArgs();
        for (int index = 0; index + 1 < arguments.Length; index++)
            if (string.Equals(arguments[index], key, StringComparison.Ordinal)) return arguments[index + 1];
        return null;
    }

    private static string Invariant(double value)
    {
        return value.ToString("R", CultureInfo.InvariantCulture);
    }

    private sealed class SimilarityMetrics
    {
        public double Maximum { get; }
        public double MeanNearest { get; }

        public SimilarityMetrics(double maximum, double meanNearest)
        {
            Maximum = maximum;
            MeanNearest = meanNearest;
        }
    }

    [Serializable]
    private sealed class LegacyOpeningSuite
    {
        public string suiteId;
        public LegacyOpeningEntry[] openings;
    }

    [Serializable]
    private sealed class LegacyOpeningEntry
    {
        public string openingId;
        public bool expectedCurrentPlayer;
        public LegacyOpeningMove[] moves;
    }

    [Serializable]
    private sealed class LegacyOpeningMove
    {
        public string piece;
        public int orientation;
        public int x;
        public int y;
    }
}
