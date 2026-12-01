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
    public static class FormalEvaluationOpeningSuiteStorage
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public static string SaveNew(string path, FormalEvaluationOpeningSuiteArtifact suite)
        {
            if (suite == null) throw new ArgumentNullException(nameof(suite));
            FormalEvaluationOpeningSuiteValidator.ValidateSuite(suite);
            string fullPath = Path.GetFullPath(path ?? throw new ArgumentNullException(nameof(path)));
            string directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            using (var stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, Utf8NoBom))
            {
                writer.Write(Serialize(suite));
            }
            return ComputeFileSha256(fullPath);
        }

        public static FormalEvaluationOpeningSuiteArtifact LoadAndVerify(string path)
        {
            string fullPath = Path.GetFullPath(path ?? throw new ArgumentNullException(nameof(path)));
            if (!File.Exists(fullPath)) throw new FileNotFoundException("Opening suite was not found.", fullPath);
            FormalEvaluationOpeningSuiteArtifact suite = Deserialize(File.ReadAllText(fullPath, Encoding.UTF8));
            FormalEvaluationOpeningSuiteValidator.ValidateSuite(suite);
            return suite;
        }

        public static string Serialize(FormalEvaluationOpeningSuiteArtifact suite)
        {
            if (suite == null) throw new ArgumentNullException(nameof(suite));
            var builder = new StringBuilder(262144);
            builder.Append("{\n");
            AppendNumber(builder, "formatVersion", suite.FormatVersion, true, 1);
            AppendString(builder, "suiteId", suite.SuiteId, true, 1);
            AppendString(builder, "purpose", suite.Purpose.ToString(), true, 1);
            AppendString(builder, "rulesVersion", suite.RulesVersion, true, 1);
            AppendString(builder, "randomVersion", suite.RandomVersion, true, 1);
            AppendString(builder, "generatorVersion", suite.GeneratorVersion, true, 1);
            AppendNumber(builder, "masterSeed", suite.MasterSeed, true, 1);
            AppendNumber(builder, "matchSeedBase", suite.MatchSeedBase, true, 1);
            AppendNumber(builder, "firstPlyCount", suite.FirstPlyCount, true, 1);
            AppendNumber(builder, "lastPlyCount", suite.LastPlyCount, true, 1);
            AppendNumber(builder, "openingsPerPly", suite.OpeningsPerPly, true, 1);
            AppendNumber(builder, "candidateCountPerPly", suite.CandidateCountPerPly, true, 1);
            AppendString(builder, "selectionPolicy", suite.SelectionPolicy, true, 1);
            AppendString(builder, "suiteSha256", suite.SuiteSha256, true, 1);
            Indent(builder, 1).Append("\"openings\": [\n");
            for (int index = 0; index < suite.Openings.Count; index++)
            {
                AppendRecord(builder, suite.Openings[index], 2);
                if (index + 1 < suite.Openings.Count) builder.Append(',');
                builder.Append('\n');
            }
            Indent(builder, 1).Append("]\n}\n");
            return builder.ToString();
        }

        public static FormalEvaluationOpeningSuiteArtifact Deserialize(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new FormatException("Opening suite JSON is empty.");
            Dictionary<string, object> root = JsonLineParser.ParseObject(json);
            var records = new List<FormalEvaluationOpeningRecord>();
            foreach (object item in Array(root, "openings"))
            {
                Dictionary<string, object> value = Object(item, "openings");
                string openingId = String(value, "openingId");
                var moves = new List<GameMove>();
                foreach (object moveItem in Array(value, "moves"))
                {
                    Dictionary<string, object> moveValue = Object(moveItem, "moves");
                    if (!Enum.TryParse(String(moveValue, "piece"), false, out PieceType pieceType)
                        || pieceType == PieceType.td)
                        throw new FormatException("Invalid opening piece type.");
                    moves.Add(GameMove.Place(
                        pieceType,
                        Int(moveValue, "orientation"),
                        Int(moveValue, "x"),
                        Int(moveValue, "y")));
                }

                var opening = new PairedEvaluationOpening(
                    openingId,
                    moves,
                    Bool(value, "expectedCurrentPlayer"));
                RequireEqual(String(value, "stateSha256"), opening.StateSha256, "stateSha256");
                RequireEqual(String(value, "mirroredStateSha256"), opening.MirroredStateSha256, "mirroredStateSha256");
                RequireEqual(String(value, "duplicateKey"), opening.DuplicateKey, "duplicateKey");
                RequireEqual(String(value, "legalMovesSha256"), opening.LegalMovesSha256, "legalMovesSha256");
                RequireEqual(String(value, "openingSha256"), opening.OpeningSha256, "openingSha256");
                records.Add(new FormalEvaluationOpeningRecord(
                    opening,
                    Int(value, "generationSeed"),
                    Int(value, "matchSeed"),
                    ParseFeatures(Object(value["features"], "features"))));
            }

            var suite = new FormalEvaluationOpeningSuiteArtifact(
                Int(root, "formatVersion"),
                String(root, "suiteId"),
                EnumValue<PairedEvaluationSuitePurpose>(String(root, "purpose")),
                String(root, "rulesVersion"),
                String(root, "randomVersion"),
                String(root, "generatorVersion"),
                Int(root, "masterSeed"),
                Int(root, "matchSeedBase"),
                Int(root, "firstPlyCount"),
                Int(root, "lastPlyCount"),
                Int(root, "openingsPerPly"),
                Int(root, "candidateCountPerPly"),
                String(root, "selectionPolicy"),
                records);
            RequireEqual(String(root, "suiteSha256"), suite.SuiteSha256, "suiteSha256");
            return suite;
        }

        public static string BuildFeatureCsv(IEnumerable<FormalEvaluationOpeningSuiteArtifact> suites)
        {
            if (suites == null) throw new ArgumentNullException(nameof(suites));
            var builder = new StringBuilder();
            builder.AppendLine("suiteId,purpose,openingId,generationSeed,matchSeed,plyCount,currentPlayer,occupiedCells,p1Used,p2Used,p1DistinctTypes,p2DistinctTypes,distinctOrientations,p1Depth,p2Depth,p1Magnets,p2Magnets,p1Legal,p2Legal,p1MeanX,p2MeanX,centralCells,flankCells,laneClass,advanceClass,routeClass,balanceScore,stateSha256,duplicateKey,openingSha256");
            foreach (FormalEvaluationOpeningSuiteArtifact suite in suites)
            {
                foreach (FormalEvaluationOpeningRecord record in suite.Openings)
                {
                    FormalEvaluationOpeningFeatures feature = record.Features;
                    builder.Append(Csv(suite.SuiteId)).Append(',')
                        .Append(Csv(suite.Purpose.ToString())).Append(',')
                        .Append(Csv(record.Opening.OpeningId)).Append(',')
                        .Append(record.GenerationSeed).Append(',')
                        .Append(record.MatchSeed).Append(',')
                        .Append(feature.PlyCount).Append(',')
                        .Append(record.Opening.ExpectedCurrentPlayer ? "Player2" : "Player1").Append(',')
                        .Append(feature.OccupiedCells).Append(',')
                        .Append(feature.Player1UsedPieces).Append(',')
                        .Append(feature.Player2UsedPieces).Append(',')
                        .Append(feature.Player1DistinctPieceTypes).Append(',')
                        .Append(feature.Player2DistinctPieceTypes).Append(',')
                        .Append(feature.DistinctOrientations).Append(',')
                        .Append(feature.Player1ForwardDepth).Append(',')
                        .Append(feature.Player2ForwardDepth).Append(',')
                        .Append(feature.Player1Magnets).Append(',')
                        .Append(feature.Player2Magnets).Append(',')
                        .Append(feature.Player1LegalPlacements).Append(',')
                        .Append(feature.Player2LegalPlacements).Append(',')
                        .Append(Invariant(feature.Player1MeanX)).Append(',')
                        .Append(Invariant(feature.Player2MeanX)).Append(',')
                        .Append(feature.CentralCells).Append(',')
                        .Append(feature.FlankCells).Append(',')
                        .Append(Csv(feature.LaneClass)).Append(',')
                        .Append(Csv(feature.AdvanceClass)).Append(',')
                        .Append(Csv(feature.RouteClass)).Append(',')
                        .Append(Invariant(feature.BalanceScore)).Append(',')
                        .Append(record.Opening.StateSha256).Append(',')
                        .Append(record.Opening.DuplicateKey).Append(',')
                        .Append(record.Opening.OpeningSha256).AppendLine();
                }
            }
            return builder.ToString();
        }

        public static string BuildAuditCsv(IEnumerable<FormalEvaluationOpeningGenerationAudit> audits)
        {
            if (audits == null) throw new ArgumentNullException(nameof(audits));
            var builder = new StringBuilder();
            builder.AppendLine("suiteId,plyCount,candidateIndex,seed,eligible,selected,reason,duplicateKey,laneClass,advanceClass,routeClass,balanceScore");
            foreach (FormalEvaluationOpeningGenerationAudit audit in audits)
            {
                builder.Append(Csv(audit.SuiteId)).Append(',')
                    .Append(audit.PlyCount).Append(',')
                    .Append(audit.CandidateIndex).Append(',')
                    .Append(audit.Seed).Append(',')
                    .Append(audit.Eligible ? "true" : "false").Append(',')
                    .Append(audit.Selected ? "true" : "false").Append(',')
                    .Append(Csv(audit.Reason)).Append(',')
                    .Append(Csv(audit.DuplicateKey)).Append(',');
                if (audit.Features != null)
                {
                    builder.Append(Csv(audit.Features.LaneClass)).Append(',')
                        .Append(Csv(audit.Features.AdvanceClass)).Append(',')
                        .Append(Csv(audit.Features.RouteClass)).Append(',')
                        .Append(Invariant(audit.Features.BalanceScore));
                }
                else builder.Append(",,,");
                builder.AppendLine();
            }
            return builder.ToString();
        }

        public static string ComputeFileSha256(string path)
        {
            using (var stream = File.OpenRead(Path.GetFullPath(path)))
            using (SHA256 algorithm = SHA256.Create())
                return Hex(algorithm.ComputeHash(stream));
        }

        public static void WriteUtf8New(string path, string text)
        {
            string fullPath = Path.GetFullPath(path ?? throw new ArgumentNullException(nameof(path)));
            string directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            using (var stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, Utf8NoBom)) writer.Write(text ?? string.Empty);
        }

        private static void AppendRecord(
            StringBuilder builder,
            FormalEvaluationOpeningRecord record,
            int indent)
        {
            Indent(builder, indent).Append("{\n");
            AppendString(builder, "openingId", record.Opening.OpeningId, true, indent + 1);
            AppendNumber(builder, "generationSeed", record.GenerationSeed, true, indent + 1);
            AppendNumber(builder, "matchSeed", record.MatchSeed, true, indent + 1);
            AppendNumber(builder, "plyCount", record.Features.PlyCount, true, indent + 1);
            AppendBool(builder, "expectedCurrentPlayer", record.Opening.ExpectedCurrentPlayer, true, indent + 1);
            AppendString(builder, "stateSha256", record.Opening.StateSha256, true, indent + 1);
            AppendString(builder, "mirroredStateSha256", record.Opening.MirroredStateSha256, true, indent + 1);
            AppendString(builder, "duplicateKey", record.Opening.DuplicateKey, true, indent + 1);
            AppendString(builder, "legalMovesSha256", record.Opening.LegalMovesSha256, true, indent + 1);
            AppendString(builder, "openingSha256", record.Opening.OpeningSha256, true, indent + 1);
            Indent(builder, indent + 1).Append("\"features\": ");
            AppendFeatures(builder, record.Features, indent + 1);
            builder.Append(",\n");
            Indent(builder, indent + 1).Append("\"moves\": [\n");
            for (int index = 0; index < record.Opening.Moves.Count; index++)
            {
                GameMove move = record.Opening.Moves[index];
                Indent(builder, indent + 2).Append("{");
                AppendInlineString(builder, "piece", move.PieceType.ToString(), true);
                AppendInlineNumber(builder, "orientation", move.Orientation, true);
                AppendInlineNumber(builder, "x", move.X, true);
                AppendInlineNumber(builder, "y", move.Y, false);
                builder.Append('}');
                if (index + 1 < record.Opening.Moves.Count) builder.Append(',');
                builder.Append('\n');
            }
            Indent(builder, indent + 1).Append("]\n");
            Indent(builder, indent).Append('}');
        }

        private static void AppendFeatures(
            StringBuilder builder,
            FormalEvaluationOpeningFeatures feature,
            int indent)
        {
            builder.Append("{\n");
            AppendNumber(builder, "plyCount", feature.PlyCount, true, indent + 1);
            AppendNumber(builder, "occupiedCells", feature.OccupiedCells, true, indent + 1);
            AppendNumber(builder, "player1UsedPieces", feature.Player1UsedPieces, true, indent + 1);
            AppendNumber(builder, "player2UsedPieces", feature.Player2UsedPieces, true, indent + 1);
            AppendNumber(builder, "player1DistinctPieceTypes", feature.Player1DistinctPieceTypes, true, indent + 1);
            AppendNumber(builder, "player2DistinctPieceTypes", feature.Player2DistinctPieceTypes, true, indent + 1);
            AppendNumber(builder, "distinctOrientations", feature.DistinctOrientations, true, indent + 1);
            AppendNumber(builder, "player1ForwardDepth", feature.Player1ForwardDepth, true, indent + 1);
            AppendNumber(builder, "player2ForwardDepth", feature.Player2ForwardDepth, true, indent + 1);
            AppendNumber(builder, "player1Magnets", feature.Player1Magnets, true, indent + 1);
            AppendNumber(builder, "player2Magnets", feature.Player2Magnets, true, indent + 1);
            AppendNumber(builder, "player1LegalPlacements", feature.Player1LegalPlacements, true, indent + 1);
            AppendNumber(builder, "player2LegalPlacements", feature.Player2LegalPlacements, true, indent + 1);
            AppendDouble(builder, "player1MeanX", feature.Player1MeanX, true, indent + 1);
            AppendDouble(builder, "player2MeanX", feature.Player2MeanX, true, indent + 1);
            AppendNumber(builder, "centralCells", feature.CentralCells, true, indent + 1);
            AppendNumber(builder, "flankCells", feature.FlankCells, true, indent + 1);
            AppendString(builder, "laneClass", feature.LaneClass, true, indent + 1);
            AppendString(builder, "advanceClass", feature.AdvanceClass, true, indent + 1);
            AppendString(builder, "routeClass", feature.RouteClass, true, indent + 1);
            AppendDouble(builder, "balanceScore", feature.BalanceScore, false, indent + 1);
            Indent(builder, indent).Append('}');
        }

        private static FormalEvaluationOpeningFeatures ParseFeatures(Dictionary<string, object> value)
        {
            return new FormalEvaluationOpeningFeatures(
                Int(value, "plyCount"),
                Int(value, "occupiedCells"),
                Int(value, "player1UsedPieces"),
                Int(value, "player2UsedPieces"),
                Int(value, "player1DistinctPieceTypes"),
                Int(value, "player2DistinctPieceTypes"),
                Int(value, "distinctOrientations"),
                Int(value, "player1ForwardDepth"),
                Int(value, "player2ForwardDepth"),
                Int(value, "player1Magnets"),
                Int(value, "player2Magnets"),
                Int(value, "player1LegalPlacements"),
                Int(value, "player2LegalPlacements"),
                Double(value, "player1MeanX"),
                Double(value, "player2MeanX"),
                Int(value, "centralCells"),
                Int(value, "flankCells"),
                String(value, "laneClass"),
                String(value, "advanceClass"),
                String(value, "routeClass"),
                Double(value, "balanceScore"));
        }

        private static StringBuilder Indent(StringBuilder builder, int count)
        {
            return builder.Append(' ', count * 2);
        }

        private static void AppendString(StringBuilder builder, string name, string value, bool comma, int indent)
        {
            Indent(builder, indent).Append('"').Append(name).Append("\":");
            AppendQuoted(builder, value);
            if (comma) builder.Append(',');
            builder.Append('\n');
        }

        private static void AppendNumber(StringBuilder builder, string name, int value, bool comma, int indent)
        {
            Indent(builder, indent).Append('"').Append(name).Append("\":")
                .Append(value.ToString(CultureInfo.InvariantCulture));
            if (comma) builder.Append(',');
            builder.Append('\n');
        }

        private static void AppendDouble(StringBuilder builder, string name, double value, bool comma, int indent)
        {
            Indent(builder, indent).Append('"').Append(name).Append("\":").Append(Invariant(value));
            if (comma) builder.Append(',');
            builder.Append('\n');
        }

        private static void AppendBool(StringBuilder builder, string name, bool value, bool comma, int indent)
        {
            Indent(builder, indent).Append('"').Append(name).Append("\":")
                .Append(value ? "true" : "false");
            if (comma) builder.Append(',');
            builder.Append('\n');
        }

        private static void AppendInlineString(StringBuilder builder, string name, string value, bool comma)
        {
            builder.Append('"').Append(name).Append("\":");
            AppendQuoted(builder, value);
            if (comma) builder.Append(',');
        }

        private static void AppendInlineNumber(StringBuilder builder, string name, int value, bool comma)
        {
            builder.Append('"').Append(name).Append("\":")
                .Append(value.ToString(CultureInfo.InvariantCulture));
            if (comma) builder.Append(',');
        }

        private static void AppendQuoted(StringBuilder builder, string value)
        {
            builder.Append('"');
            foreach (char character in value ?? string.Empty)
            {
                switch (character)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    default:
                        if (character < 0x20)
                            builder.Append("\\u").Append(((int)character).ToString("X4", CultureInfo.InvariantCulture));
                        else builder.Append(character);
                        break;
                }
            }
            builder.Append('"');
        }

        private static string Csv(string value)
        {
            string text = value ?? string.Empty;
            return '"' + text.Replace("\"", "\"\"") + '"';
        }

        private static string Invariant(double value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static Dictionary<string, object> Object(object value, string name)
        {
            if (!(value is Dictionary<string, object> result))
                throw new FormatException(name + " must be an object.");
            return result;
        }

        private static List<object> Array(Dictionary<string, object> value, string name)
        {
            if (!value.TryGetValue(name, out object raw) || !(raw is List<object> result))
                throw new FormatException(name + " must be an array.");
            return result;
        }

        private static string String(Dictionary<string, object> value, string name)
        {
            if (!value.TryGetValue(name, out object raw) || !(raw is string result))
                throw new FormatException(name + " must be a string.");
            return result;
        }

        private static bool Bool(Dictionary<string, object> value, string name)
        {
            if (!value.TryGetValue(name, out object raw) || !(raw is bool result))
                throw new FormatException(name + " must be a boolean.");
            return result;
        }

        private static int Int(Dictionary<string, object> value, string name)
        {
            double number = Double(value, name);
            int result = checked((int)number);
            if (result != number) throw new FormatException(name + " must be an integer.");
            return result;
        }

        private static double Double(Dictionary<string, object> value, string name)
        {
            if (!value.TryGetValue(name, out object raw))
                throw new FormatException(name + " must be a finite number.");
            double result;
            if (raw is long integer) result = integer;
            else if (raw is double floatingPoint) result = floatingPoint;
            else throw new FormatException(name + " must be a finite number.");
            if (double.IsNaN(result) || double.IsInfinity(result))
                throw new FormatException(name + " must be a finite number.");
            return result;
        }

        private static T EnumValue<T>(string value) where T : struct
        {
            if (!Enum.TryParse(value, false, out T result) || !Enum.IsDefined(typeof(T), result))
                throw new FormatException("Invalid enum value: " + value);
            return result;
        }

        private static void RequireEqual(string stored, string actual, string name)
        {
            if (!string.Equals(stored, actual, StringComparison.Ordinal))
                throw new FormatException(name + " does not match replayed data.");
        }

        private static string Hex(byte[] hash)
        {
            var builder = new StringBuilder(hash.Length * 2);
            foreach (byte item in hash) builder.Append(item.ToString("X2", CultureInfo.InvariantCulture));
            return builder.ToString();
        }
    }
}
