namespace Goryujin.AI
{
    /// <summary>ゲームと強さ測定で共通のHARD設定。モデルなしの場合は従来の探索を使う。</summary>
    public static class HardSearchAgentFactory
    {
        public const string ModelResourcePath = "AI/policy_value_model";

        public static MctsAgent Create(IPolicyValueEvaluator evaluator)
        {
            return new MctsAgent(
                iterationCount: 256,
                rolloutDepth: evaluator == null ? 10 : 0,
                candidateLimit: 24,
                id: evaluator == null
                    ? "cpu-hard-mcts-v1-arrival-v3"
                    : "cpu-hard-model-v1-arrival-v3",
                evaluator: evaluator,
                useArrivalEvaluation: true);
        }
    }
}
