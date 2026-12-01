using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Goryujin.AI;
using Goryujin.GameCore;
using UnityEngine;

/// <summary>
/// プレイヤー1（下側）とCPU（上側）のローカル対局を進行します。
/// </summary>
public sealed class CpuMatchController : MonoBehaviour
{
    private const bool HumanPlayer = false;
    private const bool CpuPlayer = true;
    private const string ModelResourcePath = "AI/policy_value_model";

    public static CpuMatchController Active { get; private set; }

    private readonly GameRules rules = new GameRules();
    private GameState state;
    private IRyujinAgent agent;
    private DeterministicRandom random;
    private MoveDataLoader moveDataLoader;
    private PieceCursor pieceCursor;
    private MessageController messageController;
    private Coroutine cpuTurnCoroutine;
    private bool isThinking;

    public bool IsThinking => isThinking;
    public bool IsFinished => state != null && state.IsFinished;
    public string AgentId => agent != null ? agent.Id : string.Empty;

    public void Initialize(
        CpuDifficulty difficulty,
        MoveDataLoader loader,
        PieceCursor cursor,
        MessageController messages)
    {
        if (loader == null)
        {
            throw new ArgumentNullException(nameof(loader));
        }

        if (cursor == null)
        {
            throw new ArgumentNullException(nameof(cursor));
        }

        Active = this;
        moveDataLoader = loader;
        pieceCursor = cursor;
        messageController = messages;
        state = new GameState();
        agent = CreateAgent(difficulty);
        random = new DeterministicRandom(unchecked(Environment.TickCount));

        GameRecord.ResetMoveDataList();
        GameRecord.SetMatchId(string.Empty);
        GameRecord.SetLocalRecord(true);
        GameRecord.ChangeModeTo(RecordMode.Record);

        Board.instance.ChangeTo(HumanPlayer);
        pieceCursor.enabled = true;
        pieceCursor.SetCanOperate(true);
        Timer.StartCounter();
        messageController?.HideMessage();

        Debug.Log($"CPU対戦を開始しました。難易度={difficulty}, CPU={agent.Id}");
    }

    public bool TrySubmitHumanMove(MoveData move)
    {
        if (move == null || state == null || state.IsFinished || isThinking)
        {
            return false;
        }

        if (state.CurrentPlayer != HumanPlayer || move.player != HumanPlayer)
        {
            return false;
        }

        GameMove gameMove;
        try
        {
            gameMove = CpuMoveDataAdapter.ToGameMove(move, rules.ShapeCatalog);
        }
        catch (Exception exception)
        {
            Debug.LogError("プレイヤーの手をCPUルールへ変換できません: " + exception.Message);
            return false;
        }

        if (!rules.TryApplyMove(state, gameMove, out GameResult result))
        {
            Debug.LogWarning("CPUルールでは配置できない手です: " + result.RejectionReason);
            return false;
        }

        move.turn = state.MoveCount - 1;
        RecordAndDisplay(move);
        FinishOrStartCpuTurn(result);
        return true;
    }

    public bool TryPass(bool player)
    {
        if (state == null || state.IsFinished || isThinking || state.CurrentPlayer != player)
        {
            return false;
        }

        if (player != HumanPlayer)
        {
            return false;
        }

        GameMove pass = GameMove.Pass();
        if (!rules.TryApplyMove(state, pass, out GameResult result))
        {
            return false;
        }

        MoveData move = CpuMoveDataAdapter.ToMoveData(
            pass,
            player,
            state.MoveCount - 1,
            rules.ShapeCatalog);
        RecordAndDisplay(move);
        FinishOrStartCpuTurn(result);
        return true;
    }

    private void FinishOrStartCpuTurn(GameResult result)
    {
        if (result.Status != GameStatus.InProgress)
        {
            FinishMatch(result);
            return;
        }

        if (state.CurrentPlayer == CpuPlayer)
        {
            cpuTurnCoroutine = StartCoroutine(PlayCpuTurn());
        }
    }

    private IEnumerator PlayCpuTurn()
    {
        isThinking = true;
        pieceCursor.SetCanOperate(false);
        Timer.StopCounter();
        messageController?.ShowMessage("CPU THINKING...");

        // 表示を1フレーム描画してから探索を始めます。
        yield return null;

        IReadOnlyList<GameMove> legalMoves = rules.GetLegalMoves(state);
        GameMove selectedMove;
        try
        {
            selectedMove = agent.SelectMove(state, legalMoves, rules, random);
        }
        catch (Exception exception)
        {
            Debug.LogError("CPUの思考中にエラーが発生しました: " + exception);
            selectedMove = GameMove.Pass();
        }

        bool movingPlayer = state.CurrentPlayer;
        if (!rules.TryApplyMove(state, selectedMove, out GameResult result))
        {
            Debug.LogError("CPUが選んだ手を適用できませんでした: " + result.RejectionReason);
            yield break;
        }

        MoveData move = CpuMoveDataAdapter.ToMoveData(
            selectedMove,
            movingPlayer,
            state.MoveCount - 1,
            rules.ShapeCatalog);
        RecordAndDisplay(move);

        isThinking = false;
        cpuTurnCoroutine = null;
        messageController?.HideMessage();

        if (result.Status != GameStatus.InProgress)
        {
            FinishMatch(result);
            yield break;
        }

        pieceCursor.SetCanOperate(true);
        Timer.StartCounter();
    }

    private void RecordAndDisplay(MoveData move)
    {
        // 勝利手も欠けないよう、画面反映より先に棋譜へ追加します。
        GameRecord.AddMoveData(move);
        LocalCpuGameRecordStore.Save(GameRecord.GetMoveDataList());
        moveDataLoader.LoadMoveData(move);
    }

    private void FinishMatch(GameResult result)
    {
        isThinking = false;
        if (cpuTurnCoroutine != null)
        {
            StopCoroutine(cpuTurnCoroutine);
            cpuTurnCoroutine = null;
        }

        pieceCursor.SetCanOperate(false);
        Timer.StopCounter();
        messageController?.HideMessage();

        if (!result.Winner.HasValue || Board.instance == null)
        {
            return;
        }

        Board.instance.Win(result.Winner.Value ? 2 : 1);
    }

    private static IRyujinAgent CreateAgent(CpuDifficulty difficulty)
    {
        switch (difficulty)
        {
            case CpuDifficulty.Easy:
                return new RandomAgent("cpu-easy-random-v1");

            case CpuDifficulty.Hard:
                IPolicyValueEvaluator evaluator = LoadModel();
                return new MctsAgent(
                    iterationCount: 256,
                    rolloutDepth: evaluator == null ? 10 : 0,
                    candidateLimit: 24,
                    id: evaluator == null
                        ? "cpu-hard-mcts-v1-arrival-v3"
                        : "cpu-hard-model-v1-arrival-v3",
                    evaluator: evaluator,
                    useArrivalEvaluation: true);

            case CpuDifficulty.Normal:
            default:
                return new MctsAgent(
                    iterationCount: 64,
                    rolloutDepth: 6,
                    candidateLimit: 12,
                    id: "cpu-normal-mcts-v1-arrival-v3",
                    useArrivalEvaluation: true);
        }
    }

    private static IPolicyValueEvaluator LoadModel()
    {
        TextAsset modelAsset = Resources.Load<TextAsset>(ModelResourcePath);
        if (modelAsset == null)
        {
            return null;
        }

        try
        {
            using (var reader = new StringReader(modelAsset.text))
            {
                return PolicyValueModel.Read(reader);
            }
        }
        catch (Exception exception)
        {
            Debug.LogWarning("CPUモデルを読み込めないためMCTSだけで対戦します: " + exception.Message);
            return null;
        }
    }

    private void OnDestroy()
    {
        if (Active == this)
        {
            Active = null;
        }
    }
}
