using System;

namespace Goryujin.AI
{
    /// <summary>本番対戦、採用評価、強さ測定のHARD設定を一元管理します。</summary>
    public static class HardSearchAgentFactory
    {
        public const string ModelResourcePath = "AI/policy_value_model";
        public const string HardResourcePath = "AI/hard_adopted";
        internal static string SearchId => FormattableString.Invariant(
            $"hard-c-v1/i{Iterations}/c{CandidateLimit}/d{ModelRolloutDepth}/pass{AllowVoluntaryPass}/sample0/arrival-v3/interference/puctBits{BitConverter.DoubleToInt64Bits(MctsAgent.DefaultExplorationConstant):X16}");
        internal const int Iterations = 256;
        internal const int CandidateLimit = 24;
        internal const int ModelRolloutDepth = 0;
        internal const bool AllowVoluntaryPass = true;

        public static MctsAgent Create(IPolicyValueEvaluator evaluator)
        {
            return Create(evaluator, evaluator == null
                ? "cpu-hard-mcts-v1-arrival-v3"
                : "cpu-hard-model-v1-arrival-v3");
        }

        // 採用評価は両モデルが必須。勝敗集計用のIDだけを本番から差し替えます。
        public static MctsAgent CreateForAdoption(IPolicyValueEvaluator evaluator, string id)
        {
            if (evaluator == null) throw new ArgumentNullException(nameof(evaluator));
            return Create(evaluator, id);
        }

        private static MctsAgent Create(IPolicyValueEvaluator evaluator, string id)
        {
            return new MctsAgent(
                iterationCount: Iterations,
                rolloutDepth: evaluator == null ? 10 : ModelRolloutDepth,
                candidateLimit: CandidateLimit,
                id: id,
                evaluator: evaluator,
                allowVoluntaryPass: AllowVoluntaryPass,
                rootVisitSamplingMoveCount: 0,
                useArrivalEvaluation: true,
                useArrivalInterference: true);
        }
    }
}
