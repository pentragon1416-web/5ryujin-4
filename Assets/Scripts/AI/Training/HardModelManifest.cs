using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Goryujin.GameCore;

namespace Goryujin.AI
{
    /// <summary>正式採用の記録。文字コード・改行・順序を固定して記録全体も照合する。</summary>
    public sealed class HardModelManifest
    {
        private const int Games = ModelEvaluationSettings.HardGameCount;
        private const double Threshold = ModelEvaluationSettings.HardMinimumWinRate;
        public string ModelId { get; private set; }
        public string Sha256 { get; private set; }
        public int Size { get; private set; }
        public string Text { get; private set; }
        public string Digest => PairedEvaluationHash.Text(Text);

        private HardModelManifest() { }

        internal static HardModelManifest Create(ModelEvaluationResult evaluation)
        {
            var settings = evaluation.HardSettings;
            var candidate = evaluation.EvaluatedCandidate;
            var previous = evaluation.EvaluatedIncumbent;
            if (settings == null || settings.GameCount != Games || settings.MinimumWinRate != Threshold
                || !evaluation.IsAccepted || evaluation.CompletedGames != Games
                || candidate?.SourceSha256 == null || previous?.SourceSha256 == null
                || candidate.Id == previous.Id)
                throw new InvalidDataException("正式HARD評価の条件、結果またはモデル識別情報が不正です。");

            for (int i = 0; i < Games; i++)
            {
                var match = evaluation.Series.Matches[i];
                bool first = i % 2 == 0;
                const string a = ModelEvaluationRunner.CandidateAgentId;
                const string b = ModelEvaluationRunner.IncumbentAgentId;
                if (match.Seed != unchecked(settings.FirstSeed + i) || !match.IsValid
                    || match.Player1AgentId != (first ? a : b) || match.Player2AgentId != (first ? b : a))
                    throw new InvalidDataException("HARD評価の先後、シードまたは結果が不正です。");
            }

            return Build(candidate.Id, candidate.SourceSha256, candidate.SourceSize,
                previous.Id, previous.SourceSha256, DateTime.UtcNow, settings.FirstSeed,
                settings.WorkerCount, evaluation.CandidateWins);
        }

        private static HardModelManifest Build(string id, string hash, int size, string previousId,
            string previousHash, DateTime utc, int seed, int workers, int wins)
        {
            if (!ValidId(id) || !ValidId(previousId) || id == previousId || !ValidHash(hash)
                || !ValidHash(previousHash) || hash == previousHash || size <= 0 || workers < 1
                || utc.Kind != DateTimeKind.Utc || wins > Games || wins < Games * Threshold)
                throw new InvalidDataException("HARD採用記録のID、SHA-256、日時または評価値が不正です。");

            string text = string.Join("\n", new[]
            {
                "manifest=hard-v1", "modelId=" + id, "sha256=" + hash, Number("size", size),
                "previousId=" + previousId, "previousSha256=" + previousHash,
                "adoptedUtc=" + utc.ToString("O", CultureInfo.InvariantCulture),
                Number("firstSeed", seed), Number("workers", workers), Number("wins", wins),
                Number("losses", Games - wins), "failures=0", "accepted=true",
                Number("games", Games), Number("first", Games / 2), Number("second", Games / 2),
                "minimumWinRate=" + Threshold.ToString("R", CultureInfo.InvariantCulture),
                "search=" + HardSearchAgentFactory.SearchId,
                "format=json-v1", "modelVersion=" + PolicyValueFeatureEncoder.ModelVersion,
                "rulesVersion=" + GameState.RulesVersion,
                "stateVersion=" + PolicyValueFeatureEncoder.StateVersion,
                "actionVersion=" + PolicyValueFeatureEncoder.ActionVersion,
                Number("stateFeatureCount", PolicyValueFeatureEncoder.StateFeatureCount),
                Number("moveFeatureCount", PolicyValueFeatureEncoder.MoveFeatureCount),
            });
            return new HardModelManifest { ModelId = id, Sha256 = hash, Size = size, Text = text };
        }

        private static string Number(string name, int value) =>
            name + "=" + value.ToString(CultureInfo.InvariantCulture);

        private static bool ValidId(string id) => !string.IsNullOrWhiteSpace(id)
            && id.All(c => !char.IsControl(c) && c != '=' && c != '/' && c != '\\');

        private static bool ValidHash(string value) => value != null && value.Length == 64
            && value.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F'));

        public static HardModelManifest Parse(string text, string expectedDigest)
        {
            if (string.IsNullOrEmpty(text) || !ValidHash(expectedDigest)
                || PairedEvaluationHash.Text(text) != expectedDigest)
                throw new InvalidDataException("HARD採用記録がないか、記録のSHA-256が一致しません。");

            var fields = text.Split('\n');
            string Field(int index, string name)
            {
                if (index >= fields.Length || !fields[index].StartsWith(name + "=", StringComparison.Ordinal))
                    throw new InvalidDataException("HARD採用記録の項目が不正です。" + name);
                return fields[index].Substring(name.Length + 1);
            }
            int Integer(int index, string name) =>
                int.Parse(Field(index, name), CultureInfo.InvariantCulture);

            var record = Build(Field(1, "modelId"), Field(2, "sha256"), Integer(3, "size"),
                Field(4, "previousId"), Field(5, "previousSha256"),
                DateTime.ParseExact(Field(6, "adoptedUtc"), "O", CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind),
                Integer(7, "firstSeed"), Integer(8, "workers"), Integer(9, "wins"));
            // 固定項目、バージョン、探索設定、勝敗、重複・欠落・余分な項目を含む全文を検査。
            if (text != record.Text)
                throw new InvalidDataException("HARD採用記録の形式、評価条件、特徴量または探索設定が不一致です。");
            return record;
        }

        internal void RequireSame(PolicyValueModel model)
        {
            if (model.Id != ModelId || model.SourceSha256 != Sha256 || model.SourceSize != Size)
                throw new InvalidDataException("HARD採用記録とモデルのID、SHA-256またはサイズが不一致です。");
        }

        public PolicyValueModel LoadModel(byte[] data)
        {
            // 呼び出し側が配列を書き換えても、ハッシュと推論は同じ非公開コピーを参照する。
            return PolicyValueModel.ReadHard((byte[])data?.Clone(), this);
        }
    }
}
