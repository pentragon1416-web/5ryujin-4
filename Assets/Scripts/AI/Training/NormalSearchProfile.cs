using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Goryujin.AI
{
    public enum NormalSearchProfileKind
    {
        TrainingExploration,
        FormalAdoptionEvaluation,
    }

    /// <summary>
    /// Normal AIの学習用探索と正式採用評価用探索を混在させないための不変設定です。
    /// </summary>
    public sealed class NormalSearchProfile
    {
        public const string TrainingExplorationProfileId = "training-exploration-v1";
        public const string FormalAdoptionEvaluationProfileId = "normal-runtime-v1";

        private static readonly NormalSearchProfile formalAdoptionEvaluationV1 =
            new NormalSearchProfile(
                FormalAdoptionEvaluationProfileId,
                NormalSearchProfileKind.FormalAdoptionEvaluation,
                iterationCount: 64,
                rolloutDepth: 0,
                candidateLimit: 12,
                explorationConstant: TrainingMctsAgent.DefaultExplorationConstant,
                allowVoluntaryPass: true,
                rootVisitSamplingMoveCount: 0,
                useArrivalEvaluation: true,
                useArrivalInterference: true,
                requiresPolicyValueModel: true);

        public string ProfileId { get; }
        public NormalSearchProfileKind Kind { get; }
        public int IterationCount { get; }
        public int RolloutDepth { get; }
        public int CandidateLimit { get; }
        public double ExplorationConstant { get; }
        public bool AllowVoluntaryPass { get; }
        public int RootVisitSamplingMoveCount { get; }
        public bool UseArrivalEvaluation { get; }
        public bool UseArrivalInterference { get; }
        public bool RequiresPolicyValueModel { get; }
        public string CanonicalSettings { get; }
        public string SettingsSha256 { get; }

        public static NormalSearchProfile FormalAdoptionEvaluationV1 =>
            formalAdoptionEvaluationV1;

        private NormalSearchProfile(
            string profileId,
            NormalSearchProfileKind kind,
            int iterationCount,
            int rolloutDepth,
            int candidateLimit,
            double explorationConstant,
            bool allowVoluntaryPass,
            int rootVisitSamplingMoveCount,
            bool useArrivalEvaluation,
            bool useArrivalInterference,
            bool requiresPolicyValueModel)
        {
            if (string.IsNullOrWhiteSpace(profileId))
                throw new ArgumentException("探索プロファイルIDが必要です。", nameof(profileId));
            if (!Enum.IsDefined(typeof(NormalSearchProfileKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            if (iterationCount <= 0) throw new ArgumentOutOfRangeException(nameof(iterationCount));
            if (rolloutDepth < 0) throw new ArgumentOutOfRangeException(nameof(rolloutDepth));
            if (candidateLimit <= 0) throw new ArgumentOutOfRangeException(nameof(candidateLimit));
            if (double.IsNaN(explorationConstant)
                || double.IsInfinity(explorationConstant)
                || explorationConstant < 0d)
            {
                throw new ArgumentOutOfRangeException(nameof(explorationConstant));
            }
            if (rootVisitSamplingMoveCount < 0)
                throw new ArgumentOutOfRangeException(nameof(rootVisitSamplingMoveCount));
            if (!useArrivalEvaluation && useArrivalInterference)
            {
                throw new ArgumentException(
                    "到達干渉評価には到達度評価が必要です。",
                    nameof(useArrivalInterference));
            }

            ProfileId = profileId;
            Kind = kind;
            IterationCount = iterationCount;
            RolloutDepth = rolloutDepth;
            CandidateLimit = candidateLimit;
            ExplorationConstant = explorationConstant;
            AllowVoluntaryPass = allowVoluntaryPass;
            RootVisitSamplingMoveCount = rootVisitSamplingMoveCount;
            UseArrivalEvaluation = useArrivalEvaluation;
            UseArrivalInterference = useArrivalInterference;
            RequiresPolicyValueModel = requiresPolicyValueModel;
            CanonicalSettings = BuildCanonicalSettings();
            SettingsSha256 = ComputeSha256(CanonicalSettings);
        }

        public static NormalSearchProfile CreateTrainingExploration(
            int iterationCount,
            int rolloutDepth,
            int candidateLimit,
            int rootVisitSamplingMoveCount)
        {
            return new NormalSearchProfile(
                TrainingExplorationProfileId,
                NormalSearchProfileKind.TrainingExploration,
                iterationCount,
                rolloutDepth,
                candidateLimit,
                TrainingMctsAgent.DefaultExplorationConstant,
                allowVoluntaryPass: false,
                rootVisitSamplingMoveCount,
                useArrivalEvaluation: true,
                useArrivalInterference: true,
                requiresPolicyValueModel: false);
        }

        private string BuildCanonicalSettings()
        {
            var builder = new StringBuilder();
            Append(builder, "profileId", ProfileId);
            Append(builder, "kind", Kind.ToString());
            Append(builder, "iterationCount", IterationCount.ToString(CultureInfo.InvariantCulture));
            Append(builder, "rolloutDepth", RolloutDepth.ToString(CultureInfo.InvariantCulture));
            Append(builder, "candidateLimit", CandidateLimit.ToString(CultureInfo.InvariantCulture));
            Append(builder, "explorationConstant", ExplorationConstant.ToString("R", CultureInfo.InvariantCulture));
            Append(builder, "allowVoluntaryPass", BooleanText(AllowVoluntaryPass));
            Append(builder, "rootVisitSamplingMoveCount", RootVisitSamplingMoveCount.ToString(CultureInfo.InvariantCulture));
            Append(builder, "useArrivalEvaluation", BooleanText(UseArrivalEvaluation));
            Append(builder, "useArrivalInterference", BooleanText(UseArrivalInterference));
            Append(builder, "requiresPolicyValueModel", BooleanText(RequiresPolicyValueModel));
            return builder.ToString();
        }

        private static void Append(StringBuilder builder, string name, string value)
        {
            builder.Append(name).Append('=').Append(value).Append('\n');
        }

        private static string BooleanText(bool value)
        {
            return value ? "true" : "false";
        }

        private static string ComputeSha256(string value)
        {
            using (SHA256 algorithm = SHA256.Create())
            {
                byte[] hash = algorithm.ComputeHash(Encoding.UTF8.GetBytes(value));
                var builder = new StringBuilder(hash.Length * 2);
                foreach (byte item in hash)
                {
                    builder.Append(item.ToString("X2", CultureInfo.InvariantCulture));
                }
                return builder.ToString();
            }
        }
    }

    /// <summary>
    /// プロファイルの用途を検査してからTrainingMctsAgentを生成します。
    /// </summary>
    public static class NormalSearchAgentFactory
    {
        public static TrainingMctsAgent CreateTrainingAgent(
            NormalSearchProfile profile,
            IPolicyValueEvaluator evaluator,
            string id)
        {
            RequireKind(profile, NormalSearchProfileKind.TrainingExploration);
            return Create(profile, evaluator, id);
        }

        public static TrainingMctsAgent CreateFormalEvaluationAgent(
            NormalSearchProfile profile,
            IPolicyValueEvaluator evaluator,
            string id)
        {
            RequireKind(profile, NormalSearchProfileKind.FormalAdoptionEvaluation);
            if (evaluator == null)
            {
                throw new ArgumentNullException(
                    nameof(evaluator),
                    "正式採用評価ではPolicy/Valueモデルが必須です。フォールバックは行いません。");
            }
            return Create(profile, evaluator, id);
        }

        private static TrainingMctsAgent Create(
            NormalSearchProfile profile,
            IPolicyValueEvaluator evaluator,
            string id)
        {
            if (profile.RequiresPolicyValueModel && evaluator == null)
                throw new ArgumentNullException(nameof(evaluator));
            return new TrainingMctsAgent(
                iterationCount: profile.IterationCount,
                rolloutDepth: profile.RolloutDepth,
                candidateLimit: profile.CandidateLimit,
                explorationConstant: profile.ExplorationConstant,
                id: id,
                evaluator: evaluator,
                allowVoluntaryPass: profile.AllowVoluntaryPass,
                rootVisitSamplingMoveCount: profile.RootVisitSamplingMoveCount,
                useArrivalEvaluation: profile.UseArrivalEvaluation,
                useArrivalInterference: profile.UseArrivalInterference);
        }

        private static void RequireKind(
            NormalSearchProfile profile,
            NormalSearchProfileKind expected)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (profile.Kind != expected)
            {
                throw new InvalidOperationException(
                    $"探索プロファイルの用途が違います。期待: {expected}, 実際: {profile.Kind}");
            }
        }
    }
}
