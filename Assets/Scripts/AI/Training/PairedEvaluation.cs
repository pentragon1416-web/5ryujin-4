using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Goryujin.GameCore;

namespace Goryujin.AI
{
    public enum PairedEvaluationStage
    {
        Preliminary,
        ConfirmationIntermediate,
        ConfirmationFinal,
    }

    public enum PairedEvaluationSeat
    {
        CandidatePlayer1,
        CandidatePlayer2,
    }

    public enum PairedEvaluationTerminationReason
    {
        Touchdown,
        FourConsecutivePasses,
        MoveLimitReached,
        AgentReturnedNoMove,
        AgentReturnedIllegalMove,
        EngineRejectedLegalMove,
        Exception,
    }

    /// <summary>
    /// 読み込み元、モデルID、ファイルSHA-256を一体で検証し、代替読込を許しません。
    /// </summary>
    public sealed class PairedEvaluationModel
    {
        internal PolicyValueModel Model { get; }

        public string FilePath { get; }
        public string ModelId { get; }
        public string FileSha256 { get; }

        private PairedEvaluationModel(
            string filePath,
            string modelId,
            string fileSha256,
            PolicyValueModel model)
        {
            FilePath = filePath;
            ModelId = modelId;
            FileSha256 = fileSha256;
            Model = model;
        }

        public static PairedEvaluationModel LoadVerified(
            string path,
            string expectedModelId,
            string expectedSha256)
        {
            if (string.IsNullOrWhiteSpace(expectedModelId))
                throw new ArgumentException("期待するモデルIDが必要です。", nameof(expectedModelId));
            if (string.IsNullOrWhiteSpace(expectedSha256))
                throw new ArgumentException("期待するSHA-256が必要です。", nameof(expectedSha256));

            string fullPath = Path.GetFullPath(path ?? throw new ArgumentNullException(nameof(path)));
            if (!File.Exists(fullPath)) throw new FileNotFoundException("モデルファイルがありません。", fullPath);
            string actualSha = PairedEvaluationHash.File(fullPath);
            if (!string.Equals(actualSha, expectedSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("モデルファイルのSHA-256が指定値と一致しません。");

            PolicyValueModel model = PolicyValueModel.Load(fullPath);
            if (!string.Equals(model.Id, expectedModelId, StringComparison.Ordinal))
                throw new InvalidDataException("読み込んだモデルIDが指定値と一致しません。");

            return new PairedEvaluationModel(
                fullPath,
                model.Id,
                actualSha.ToUpperInvariant(),
                model);
        }

        public void VerifyUnchanged()
        {
            if (!File.Exists(FilePath))
                throw new FileNotFoundException("評価中にモデルファイルが失われました。", FilePath);
            string actual = PairedEvaluationHash.File(FilePath);
            if (!string.Equals(actual, FileSha256, StringComparison.Ordinal))
                throw new InvalidDataException("評価中にモデルファイルのSHA-256が変化しました。");
        }
    }

    public sealed class PairedEvaluationDefinition
    {
        public string EvaluationId { get; }
        public PairedEvaluationStage Stage { get; }
        public PairedEvaluationOpeningSuite Suite { get; }
        public PairedEvaluationModel Candidate { get; }
        public PairedEvaluationModel Incumbent { get; }
        public NormalSearchProfile SearchProfile { get; }
        public int PairCount { get; }

        public PairedEvaluationDefinition(
            string evaluationId,
            PairedEvaluationStage stage,
            PairedEvaluationOpeningSuite suite,
            PairedEvaluationModel candidate,
            PairedEvaluationModel incumbent,
            NormalSearchProfile searchProfile,
            int? pairCount = null)
        {
            if (string.IsNullOrWhiteSpace(evaluationId))
                throw new ArgumentException("評価IDが必要です。", nameof(evaluationId));
            if (!Enum.IsDefined(typeof(PairedEvaluationStage), stage))
                throw new ArgumentOutOfRangeException(nameof(stage));

            EvaluationId = evaluationId;
            Stage = stage;
            Suite = suite ?? throw new ArgumentNullException(nameof(suite));
            Candidate = candidate ?? throw new ArgumentNullException(nameof(candidate));
            Incumbent = incumbent ?? throw new ArgumentNullException(nameof(incumbent));
            SearchProfile = searchProfile ?? throw new ArgumentNullException(nameof(searchProfile));
            PairCount = pairCount ?? Suite.Cases.Count;
            if (PairCount <= 0 || PairCount > Suite.Cases.Count)
                throw new ArgumentOutOfRangeException(nameof(pairCount));
            if (stage != PairedEvaluationStage.ConfirmationIntermediate
                && PairCount != Suite.Cases.Count)
            {
                throw new InvalidOperationException(
                    "予備評価と最終確認は局面スイート全体を使用する必要があります。");
            }

            PairedEvaluationSuitePurpose requiredPurpose = stage == PairedEvaluationStage.Preliminary
                ? PairedEvaluationSuitePurpose.Preliminary
                : PairedEvaluationSuitePurpose.Confirmation;
            if (Suite.Purpose != requiredPurpose)
            {
                throw new InvalidOperationException(
                    $"評価段階と局面群の用途が違います。期待: {requiredPurpose}, 実際: {Suite.Purpose}");
            }
            if (SearchProfile.Kind != NormalSearchProfileKind.FormalAdoptionEvaluation
                || !string.Equals(
                    SearchProfile.SettingsSha256,
                    NormalSearchProfile.FormalAdoptionEvaluationV1.SettingsSha256,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException("正式評価には固定のnormal-runtime-v1が必要です。");
            }
        }

        public IReadOnlyList<PairedEvaluationPairSpecification> CreatePairSpecifications()
        {
            var result = new List<PairedEvaluationPairSpecification>(PairCount);
            for (int i = 0; i < PairCount; i++)
            {
                result.Add(new PairedEvaluationPairSpecification(this, Suite.Cases[i], i + 1));
            }
            return result;
        }
    }

    public sealed class PairedEvaluationPairSpecification
    {
        public string PairId { get; }
        public PairedEvaluationGameSpecification CandidateFirstGame { get; }
        public PairedEvaluationGameSpecification CandidateSecondGame { get; }

        internal PairedEvaluationPairSpecification(
            PairedEvaluationDefinition definition,
            PairedEvaluationOpeningCase openingCase,
            int pairNumber)
        {
            PairId = definition.EvaluationId + "-pair-" + pairNumber.ToString("D4", CultureInfo.InvariantCulture);
            CandidateFirstGame = new PairedEvaluationGameSpecification(
                definition,
                openingCase,
                PairId,
                PairId + "-A",
                PairedEvaluationSeat.CandidatePlayer1);
            CandidateSecondGame = new PairedEvaluationGameSpecification(
                definition,
                openingCase,
                PairId,
                PairId + "-B",
                PairedEvaluationSeat.CandidatePlayer2);
        }
    }

    public sealed class PairedEvaluationGameSpecification
    {
        public string EvaluationId { get; }
        public string PairId { get; }
        public string GameId { get; }
        public PairedEvaluationSeat Seat { get; }
        public PairedEvaluationOpening Opening { get; }
        public int MatchSeed { get; }
        public PairedEvaluationModel Candidate { get; }
        public PairedEvaluationModel Incumbent { get; }
        public PairedEvaluationModel Player1Model =>
            Seat == PairedEvaluationSeat.CandidatePlayer1 ? Candidate : Incumbent;
        public PairedEvaluationModel Player2Model =>
            Seat == PairedEvaluationSeat.CandidatePlayer1 ? Incumbent : Candidate;
        public NormalSearchProfile SearchProfile { get; }

        internal PairedEvaluationGameSpecification(
            PairedEvaluationDefinition definition,
            PairedEvaluationOpeningCase openingCase,
            string pairId,
            string gameId,
            PairedEvaluationSeat seat)
        {
            EvaluationId = definition.EvaluationId;
            PairId = pairId;
            GameId = gameId;
            Seat = seat;
            Opening = openingCase.Opening;
            MatchSeed = openingCase.MatchSeed;
            Candidate = definition.Candidate;
            Incumbent = definition.Incumbent;
            SearchProfile = definition.SearchProfile;
        }
    }

    public sealed class PairedEvaluationMoveRecord
    {
        public int Ply { get; }
        public bool Player { get; }
        public GameMove Move { get; }
        public bool IsOpeningMove { get; }
        public int? CompletedSearchIterations { get; }

        public PairedEvaluationMoveRecord(
            int ply,
            bool player,
            GameMove move,
            bool isOpeningMove,
            int? completedSearchIterations)
        {
            if (ply <= 0) throw new ArgumentOutOfRangeException(nameof(ply));
            Ply = ply;
            Player = player;
            Move = move ?? throw new ArgumentNullException(nameof(move));
            IsOpeningMove = isOpeningMove;
            CompletedSearchIterations = completedSearchIterations;
        }
    }

    public sealed class PairedEvaluationGameRecord
    {
        private readonly List<PairedEvaluationMoveRecord> moves;

        public PairedEvaluationGameSpecification Specification { get; }
        public IReadOnlyList<PairedEvaluationMoveRecord> Moves => moves;
        public GameStatus Status { get; }
        public bool? Winner { get; }
        public PairedEvaluationTerminationReason TerminationReason { get; }
        public int TotalMoveCount { get; }
        public double ElapsedSeconds { get; }
        public bool IllegalMoveDetected { get; }
        public bool SearchFailureDetected { get; }
        public bool ModelLoadFailureDetected { get; }
        public bool FallbackDetected { get; }
        public bool AbnormalTerminationDetected { get; }
        public string FailureMessage { get; }
        public bool IsValid => Status != GameStatus.InProgress
            && !IllegalMoveDetected
            && !SearchFailureDetected
            && !ModelLoadFailureDetected
            && !FallbackDetected
            && !AbnormalTerminationDetected
            && string.IsNullOrEmpty(FailureMessage);
        public double CandidateScore => !Winner.HasValue
            ? 0.5d
            : CandidateWon ? 1d : 0d;
        public bool CandidateWon => Winner.HasValue
            && (Specification.Seat == PairedEvaluationSeat.CandidatePlayer1
                ? !Winner.Value
                : Winner.Value);

        public PairedEvaluationGameRecord(
            PairedEvaluationGameSpecification specification,
            IEnumerable<PairedEvaluationMoveRecord> moves,
            GameStatus status,
            PairedEvaluationTerminationReason terminationReason,
            int totalMoveCount,
            double elapsedSeconds,
            bool illegalMoveDetected = false,
            bool searchFailureDetected = false,
            bool modelLoadFailureDetected = false,
            bool fallbackDetected = false,
            bool abnormalTerminationDetected = false,
            string failureMessage = null)
        {
            if (totalMoveCount < 0) throw new ArgumentOutOfRangeException(nameof(totalMoveCount));
            if (double.IsNaN(elapsedSeconds) || double.IsInfinity(elapsedSeconds) || elapsedSeconds < 0d)
                throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
            Specification = specification ?? throw new ArgumentNullException(nameof(specification));
            this.moves = new List<PairedEvaluationMoveRecord>(moves ?? throw new ArgumentNullException(nameof(moves)));
            Status = status;
            Winner = status == GameStatus.Player1Won
                ? (bool?)false
                : status == GameStatus.Player2Won ? true : (bool?)null;
            TerminationReason = terminationReason;
            TotalMoveCount = totalMoveCount;
            ElapsedSeconds = elapsedSeconds;
            IllegalMoveDetected = illegalMoveDetected;
            SearchFailureDetected = searchFailureDetected;
            ModelLoadFailureDetected = modelLoadFailureDetected;
            FallbackDetected = fallbackDetected;
            AbnormalTerminationDetected = abnormalTerminationDetected;
            FailureMessage = failureMessage;
        }
    }

    public interface IPairedEvaluationGameExecutor
    {
        PairedEvaluationGameRecord Execute(PairedEvaluationGameSpecification specification);
    }

    /// <summary>
    /// 開始局面から正式評価用Normal AI同士を実行します。本評価機能には自動接続されません。
    /// </summary>
    public sealed class FormalPairedEvaluationGameExecutor : IPairedEvaluationGameExecutor
    {
        private readonly GameRules rules;
        public int MoveLimit { get; }

        public FormalPairedEvaluationGameExecutor(
            GameRules rules = null,
            int moveLimit = SelfPlayRunner.DefaultMoveLimit)
        {
            if (moveLimit <= 0) throw new ArgumentOutOfRangeException(nameof(moveLimit));
            this.rules = rules ?? new GameRules();
            MoveLimit = moveLimit;
        }

        public PairedEvaluationGameRecord Execute(PairedEvaluationGameSpecification specification)
        {
            if (specification == null) throw new ArgumentNullException(nameof(specification));
            specification.Candidate.VerifyUnchanged();
            specification.Incumbent.VerifyUnchanged();

            GameState state = specification.Opening.Replay(rules);
            var records = BuildOpeningRecords(specification.Opening);
            var random = new DeterministicRandom(specification.MatchSeed);
            var watch = Stopwatch.StartNew();
            bool illegalMove = false;
            bool searchFailure = false;
            bool abnormal = false;
            string failure = null;
            PairedEvaluationTerminationReason termination = PairedEvaluationTerminationReason.MoveLimitReached;

            try
            {
                IRyujinAgent player1 = NormalSearchAgentFactory.CreateFormalEvaluationAgent(
                    specification.SearchProfile,
                    specification.Player1Model.Model,
                    specification.Player1Model.ModelId);
                IRyujinAgent player2 = NormalSearchAgentFactory.CreateFormalEvaluationAgent(
                    specification.SearchProfile,
                    specification.Player2Model.Model,
                    specification.Player2Model.ModelId);

                int evaluatedMoves = 0;
                while (!state.IsFinished && evaluatedMoves < MoveLimit)
                {
                    IReadOnlyList<GameMove> legal = rules.GetLegalMoves(state);
                    bool player = state.CurrentPlayer;
                    IRyujinAgent agent = player ? player2 : player1;
                    GameMove selected = agent.SelectMove(state.Clone(), legal, rules, random);
                    int? completedIterations = null;
                    if (agent is ISearchStatisticsProvider statisticsProvider
                        && statisticsProvider.LastSearchStatistics != null)
                    {
                        completedIterations = statisticsProvider.LastSearchStatistics.CompletedIterations;
                        if (completedIterations.Value != specification.SearchProfile.IterationCount)
                        {
                            searchFailure = true;
                            failure = "探索完了回数が正式評価プロファイルと一致しません。";
                            break;
                        }
                    }

                    if (selected == null)
                    {
                        searchFailure = true;
                        termination = PairedEvaluationTerminationReason.AgentReturnedNoMove;
                        failure = agent.Id + " が手を返しませんでした。";
                        break;
                    }
                    if (!Contains(legal, selected))
                    {
                        illegalMove = true;
                        termination = PairedEvaluationTerminationReason.AgentReturnedIllegalMove;
                        failure = agent.Id + " が合法手一覧にない手を返しました。";
                        break;
                    }
                    if (!rules.TryApplyMove(state, selected, out GameResult applyResult))
                    {
                        illegalMove = true;
                        termination = PairedEvaluationTerminationReason.EngineRejectedLegalMove;
                        failure = "合法手一覧にあった手をエンジンが拒否しました: " + applyResult.RejectionReason;
                        break;
                    }

                    evaluatedMoves++;
                    records.Add(new PairedEvaluationMoveRecord(
                        state.MoveCount,
                        player,
                        selected,
                        isOpeningMove: false,
                        completedIterations));
                }

                if (state.IsFinished)
                {
                    termination = state.TerminationReason == GameTerminationReason.Touchdown
                        ? PairedEvaluationTerminationReason.Touchdown
                        : PairedEvaluationTerminationReason.FourConsecutivePasses;
                }
                else if (failure == null)
                {
                    abnormal = true;
                    failure = MoveLimit + "手の上限までに対局が終了しませんでした。";
                }
            }
            catch (Exception exception)
            {
                searchFailure = true;
                abnormal = true;
                termination = PairedEvaluationTerminationReason.Exception;
                failure = exception.GetType().Name + ": " + exception.Message;
            }
            finally
            {
                watch.Stop();
            }

            return new PairedEvaluationGameRecord(
                specification,
                records,
                state.Status,
                termination,
                state.MoveCount,
                watch.Elapsed.TotalSeconds,
                illegalMoveDetected: illegalMove,
                searchFailureDetected: searchFailure,
                modelLoadFailureDetected: false,
                fallbackDetected: false,
                abnormalTerminationDetected: abnormal,
                failureMessage: failure);
        }

        private static List<PairedEvaluationMoveRecord> BuildOpeningRecords(PairedEvaluationOpening opening)
        {
            var result = new List<PairedEvaluationMoveRecord>(opening.Moves.Count);
            bool player = false;
            for (int i = 0; i < opening.Moves.Count; i++)
            {
                result.Add(new PairedEvaluationMoveRecord(
                    i + 1,
                    player,
                    opening.Moves[i],
                    isOpeningMove: true,
                    completedSearchIterations: null));
                player = !player;
            }
            return result;
        }

        private static bool Contains(IReadOnlyList<GameMove> moves, GameMove selected)
        {
            foreach (GameMove move in moves)
            {
                if (move.Equals(selected)) return true;
            }
            return false;
        }
    }

    public sealed class PairedEvaluationPairRecord
    {
        public string PairId { get; }
        public PairedEvaluationGameRecord CandidateFirstGame { get; }
        public PairedEvaluationGameRecord CandidateSecondGame { get; }
        public int CandidateWins { get; }
        public double CandidateScore { get; }
        public bool IsValid => CandidateFirstGame.IsValid && CandidateSecondGame.IsValid;

        public PairedEvaluationPairRecord(
            PairedEvaluationPairSpecification specification,
            PairedEvaluationGameRecord candidateFirstGame,
            PairedEvaluationGameRecord candidateSecondGame)
        {
            if (specification == null) throw new ArgumentNullException(nameof(specification));
            CandidateFirstGame = candidateFirstGame ?? throw new ArgumentNullException(nameof(candidateFirstGame));
            CandidateSecondGame = candidateSecondGame ?? throw new ArgumentNullException(nameof(candidateSecondGame));
            PairId = specification.PairId;

            RequireMatches(specification.CandidateFirstGame, CandidateFirstGame);
            RequireMatches(specification.CandidateSecondGame, CandidateSecondGame);
            if (!string.Equals(
                    CandidateFirstGame.Specification.Opening.StateSha256,
                    CandidateSecondGame.Specification.Opening.StateSha256,
                    StringComparison.Ordinal)
                || CandidateFirstGame.Specification.MatchSeed != CandidateSecondGame.Specification.MatchSeed)
            {
                throw new InvalidOperationException("ペア内の開始局面または評価シードが一致しません。");
            }

            CandidateWins = (CandidateFirstGame.CandidateWon ? 1 : 0)
                + (CandidateSecondGame.CandidateWon ? 1 : 0);
            CandidateScore = CandidateFirstGame.CandidateScore + CandidateSecondGame.CandidateScore;
        }

        private static void RequireMatches(
            PairedEvaluationGameSpecification expected,
            PairedEvaluationGameRecord actual)
        {
            PairedEvaluationGameSpecification value = actual.Specification;
            if (!string.Equals(expected.GameId, value.GameId, StringComparison.Ordinal)
                || expected.Seat != value.Seat
                || !string.Equals(expected.Opening.StateSha256, value.Opening.StateSha256, StringComparison.Ordinal)
                || expected.MatchSeed != value.MatchSeed
                || !string.Equals(
                    expected.SearchProfile.SettingsSha256,
                    value.SearchProfile.SettingsSha256,
                    StringComparison.Ordinal)
                || !string.Equals(expected.Player1Model.FileSha256, value.Player1Model.FileSha256, StringComparison.Ordinal)
                || !string.Equals(expected.Player2Model.FileSha256, value.Player2Model.FileSha256, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("対局結果が予定した席、局面、シード、モデル、プロファイルと一致しません。");
            }
        }
    }

    public sealed class PairedEvaluationResult
    {
        private readonly List<PairedEvaluationPairRecord> pairs;

        public PairedEvaluationDefinition Definition { get; }
        public IReadOnlyList<PairedEvaluationPairRecord> Pairs => pairs;
        public int PairCount => pairs.Count;
        public int GameCount => pairs.Count * 2;
        public int CandidateTwoWinPairs { get; }
        public int CandidateSplitPairs { get; }
        public int CandidateZeroWinPairs { get; }
        public int CandidatePlayer1Wins { get; }
        public int CandidatePlayer2Wins { get; }
        public double CandidateTotalScore { get; }
        public int InvalidGameCount { get; }

        public PairedEvaluationResult(
            PairedEvaluationDefinition definition,
            IEnumerable<PairedEvaluationPairRecord> pairs)
        {
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
            this.pairs = new List<PairedEvaluationPairRecord>(pairs ?? throw new ArgumentNullException(nameof(pairs)));
            int two = 0;
            int split = 0;
            int zero = 0;
            int player1Wins = 0;
            int player2Wins = 0;
            int invalid = 0;
            double score = 0d;
            foreach (PairedEvaluationPairRecord pair in this.pairs)
            {
                if (pair.CandidateWins == 2) two++;
                else if (pair.CandidateWins == 1) split++;
                else zero++;
                if (pair.CandidateFirstGame.CandidateWon) player1Wins++;
                if (pair.CandidateSecondGame.CandidateWon) player2Wins++;
                if (!pair.CandidateFirstGame.IsValid) invalid++;
                if (!pair.CandidateSecondGame.IsValid) invalid++;
                score += pair.CandidateScore;
            }
            CandidateTwoWinPairs = two;
            CandidateSplitPairs = split;
            CandidateZeroWinPairs = zero;
            CandidatePlayer1Wins = player1Wins;
            CandidatePlayer2Wins = player2Wins;
            CandidateTotalScore = score;
            InvalidGameCount = invalid;
        }
    }

    /// <summary>
    /// 1ペアを1並列単位とし、各ペア内のA局、B局を同じ作業者で順番に実行します。
    /// </summary>
    public sealed class PairedEvaluationRunner
    {
        public PairedEvaluationResult Run(
            PairedEvaluationDefinition definition,
            IPairedEvaluationGameExecutor executor,
            int maxDegreeOfParallelism = 1)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            if (executor == null) throw new ArgumentNullException(nameof(executor));
            if (maxDegreeOfParallelism <= 0) throw new ArgumentOutOfRangeException(nameof(maxDegreeOfParallelism));

            definition.Candidate.VerifyUnchanged();
            definition.Incumbent.VerifyUnchanged();
            IReadOnlyList<PairedEvaluationPairSpecification> specifications =
                definition.CreatePairSpecifications();
            var records = new PairedEvaluationPairRecord[specifications.Count];
            var options = new ParallelOptions { MaxDegreeOfParallelism = maxDegreeOfParallelism };
            Parallel.For(0, specifications.Count, options, i =>
            {
                PairedEvaluationPairSpecification pair = specifications[i];
                PairedEvaluationGameRecord first = executor.Execute(pair.CandidateFirstGame);
                PairedEvaluationGameRecord second = executor.Execute(pair.CandidateSecondGame);
                records[i] = new PairedEvaluationPairRecord(pair, first, second);
            });
            definition.Candidate.VerifyUnchanged();
            definition.Incumbent.VerifyUnchanged();
            return new PairedEvaluationResult(definition, records);
        }
    }

    /// <summary>
    /// 後続段階が利用する保存形式です。既存結果への追記や上書きは行いません。
    /// </summary>
    public static class PairedEvaluationRecordWriter
    {
        public static void WriteNew(string outputDirectory, PairedEvaluationResult result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            string directory = Path.GetFullPath(
                outputDirectory ?? throw new ArgumentNullException(nameof(outputDirectory)));
            Directory.CreateDirectory(directory);
            WriteFile(Path.Combine(directory, "evaluation_manifest.json"), BuildManifest(result));
            WriteFile(Path.Combine(directory, "evaluation_games.jsonl"), BuildGames(result));
            WriteFile(Path.Combine(directory, "pair_results.csv"), BuildPairs(result));
            WriteFile(Path.Combine(directory, "summary.json"), BuildSummary(result));
        }

        private static string BuildManifest(PairedEvaluationResult result)
        {
            PairedEvaluationDefinition d = result.Definition;
            return "{"
                + Json("evaluationId", d.EvaluationId) + ","
                + Json("stage", d.Stage.ToString()) + ","
                + Json("rulesVersion", GameState.RulesVersion) + ","
                + Json("randomVersion", DeterministicRandom.Version) + ","
                + Json("suiteId", d.Suite.SuiteId) + ","
                + Json("suiteSha256", d.Suite.SuiteSha256) + ","
                + Json("profileId", d.SearchProfile.ProfileId) + ","
                + Json("profileSha256", d.SearchProfile.SettingsSha256) + ","
                + Json("profileSettings", d.SearchProfile.CanonicalSettings) + ","
                + Json("candidateModelId", d.Candidate.ModelId) + ","
                + Json("candidateModelPath", d.Candidate.FilePath) + ","
                + Json("candidateSha256", d.Candidate.FileSha256) + ","
                + Json("incumbentModelId", d.Incumbent.ModelId) + ","
                + Json("incumbentModelPath", d.Incumbent.FilePath) + ","
                + Json("incumbentSha256", d.Incumbent.FileSha256)
                + "}\n";
        }

        private static string BuildGames(PairedEvaluationResult result)
        {
            var builder = new StringBuilder();
            foreach (PairedEvaluationPairRecord pair in result.Pairs)
            {
                AppendGame(builder, pair.CandidateFirstGame);
                AppendGame(builder, pair.CandidateSecondGame);
            }
            return builder.ToString();
        }

        private static void AppendGame(StringBuilder builder, PairedEvaluationGameRecord game)
        {
            PairedEvaluationGameSpecification s = game.Specification;
            builder.Append('{')
                .Append(Json("evaluationId", s.EvaluationId)).Append(',')
                .Append(Json("pairId", s.PairId)).Append(',')
                .Append(Json("gameId", s.GameId)).Append(',')
                .Append(Json("openingId", s.Opening.OpeningId)).Append(',')
                .Append(Json("openingSha256", s.Opening.OpeningSha256)).Append(',')
                .Append(Json("stateSha256", s.Opening.StateSha256)).Append(',')
                .Append("\"matchSeed\":").Append(s.MatchSeed).Append(',')
                .Append(Json("player1ModelId", s.Player1Model.ModelId)).Append(',')
                .Append(Json("player1ModelPath", s.Player1Model.FilePath)).Append(',')
                .Append(Json("player1ModelSha256", s.Player1Model.FileSha256)).Append(',')
                .Append(Json("player2ModelId", s.Player2Model.ModelId)).Append(',')
                .Append(Json("player2ModelPath", s.Player2Model.FilePath)).Append(',')
                .Append(Json("player2ModelSha256", s.Player2Model.FileSha256)).Append(',')
                .Append(Json("profileId", s.SearchProfile.ProfileId)).Append(',')
                .Append(Json("profileSha256", s.SearchProfile.SettingsSha256)).Append(',')
                .Append(Json("status", game.Status.ToString())).Append(',')
                .Append(Json("terminationReason", game.TerminationReason.ToString())).Append(',')
                .Append("\"winner\":").Append(game.Winner.HasValue ? (game.Winner.Value ? "2" : "1") : "null").Append(',')
                .Append("\"totalMoveCount\":").Append(game.TotalMoveCount).Append(',')
                .Append("\"elapsedSeconds\":").Append(game.ElapsedSeconds.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append("\"illegalMove\":").Append(Bool(game.IllegalMoveDetected)).Append(',')
                .Append("\"searchFailure\":").Append(Bool(game.SearchFailureDetected)).Append(',')
                .Append("\"modelLoadFailure\":").Append(Bool(game.ModelLoadFailureDetected)).Append(',')
                .Append("\"fallback\":").Append(Bool(game.FallbackDetected)).Append(',')
                .Append("\"abnormalTermination\":").Append(Bool(game.AbnormalTerminationDetected)).Append(',')
                .Append(Json("failureMessage", game.FailureMessage)).Append(',')
                .Append("\"moves\":[");
            for (int i = 0; i < game.Moves.Count; i++)
            {
                if (i > 0) builder.Append(',');
                PairedEvaluationMoveRecord move = game.Moves[i];
                builder.Append('{')
                    .Append("\"ply\":").Append(move.Ply).Append(',')
                    .Append("\"player\":").Append(move.Player ? '2' : '1').Append(',')
                    .Append(Json("move", PairedEvaluationOpening.MoveKey(move.Move))).Append(',')
                    .Append("\"opening\":").Append(Bool(move.IsOpeningMove)).Append(',')
                    .Append("\"searchIterations\":")
                    .Append(move.CompletedSearchIterations.HasValue
                        ? move.CompletedSearchIterations.Value.ToString(CultureInfo.InvariantCulture)
                        : "null")
                    .Append('}');
            }
            builder.Append("]}\n");
        }

        private static string BuildPairs(PairedEvaluationResult result)
        {
            var builder = new StringBuilder("pairId,openingId,matchSeed,candidatePlayer1Score,candidatePlayer2Score,candidateWins,candidateScore,valid\n");
            foreach (PairedEvaluationPairRecord pair in result.Pairs)
            {
                builder.Append(Csv(pair.PairId)).Append(',')
                    .Append(Csv(pair.CandidateFirstGame.Specification.Opening.OpeningId)).Append(',')
                    .Append(pair.CandidateFirstGame.Specification.MatchSeed).Append(',')
                    .Append(pair.CandidateFirstGame.CandidateScore.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                    .Append(pair.CandidateSecondGame.CandidateScore.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                    .Append(pair.CandidateWins).Append(',')
                    .Append(pair.CandidateScore.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                    .Append(pair.IsValid ? "true" : "false").Append('\n');
            }
            return builder.ToString();
        }

        private static string BuildSummary(PairedEvaluationResult result)
        {
            return "{"
                + "\"pairCount\":" + result.PairCount + ","
                + "\"gameCount\":" + result.GameCount + ","
                + "\"candidateTwoWinPairs\":" + result.CandidateTwoWinPairs + ","
                + "\"candidateSplitPairs\":" + result.CandidateSplitPairs + ","
                + "\"candidateZeroWinPairs\":" + result.CandidateZeroWinPairs + ","
                + "\"candidatePlayer1Wins\":" + result.CandidatePlayer1Wins + ","
                + "\"candidatePlayer2Wins\":" + result.CandidatePlayer2Wins + ","
                + "\"candidateTotalScore\":" + result.CandidateTotalScore.ToString("R", CultureInfo.InvariantCulture) + ","
                + "\"invalidGameCount\":" + result.InvalidGameCount
                + "}\n";
        }

        private static void WriteFile(string path, string content)
        {
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(content);
            }
        }

        private static string Json(string name, string value)
        {
            return "\"" + Escape(name) + "\":" + (value == null ? "null" : "\"" + Escape(value) + "\"");
        }

        private static string Escape(string value)
        {
            if (value == null) return string.Empty;
            return value.Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n")
                .Replace("\t", "\\t");
        }

        private static string Csv(string value)
        {
            return "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";
        }

        private static string Bool(bool value)
        {
            return value ? "true" : "false";
        }
    }
}
