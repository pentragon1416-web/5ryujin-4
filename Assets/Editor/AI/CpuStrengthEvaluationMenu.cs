using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Goryujin.AI;
using UnityEditor;
using UnityEngine;

public sealed class CpuStrengthEvaluationMenu : EditorWindow
{
    private int games = CpuStrengthEvaluator.MinimumGames;
    private int workers = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2));
    private int completed;
    private CancellationTokenSource cancellation;
    private string result;
    private string savedPath;
    private string error;
    private Vector2 scroll;

    [MenuItem("Tools/五竜陣/CPUの強さを測定...")]
    private static void Open()
    {
        GetWindow<CpuStrengthEvaluationMenu>("CPUの強さを測定");
    }

    private void OnDisable()
    {
        cancellation?.Cancel();
    }

    private void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);
        EditorGUILayout.LabelField("HARDモデル 対 従来MCTS（モデルなし）", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("ゲームの採用モデルを読み取り専用で測定します。各序盤で先手と後手を入れ替えます。" +
            "長時間かかります。測定中にこの画面を閉じると中止します。", MessageType.Info);
        bool running = cancellation != null;
        using (new EditorGUI.DisabledScope(running))
        {
            games = EditorGUILayout.IntField("対局数（200以上の偶数）", games);
            workers = Mathf.Clamp(EditorGUILayout.IntField("同時に進める対局数", workers),
                1, Environment.ProcessorCount);
        }
        if (running)
        {
            EditorGUILayout.LabelField($"完了　{completed} / {games} 局");
            if (cancellation.IsCancellationRequested) EditorGUILayout.LabelField("中止しています…");
            else if (GUILayout.Button("測定を中止")) cancellation.Cancel();
        }
        else
        {
            bool valid = games >= CpuStrengthEvaluator.MinimumGames && games % 2 == 0;
            using (new EditorGUI.DisabledScope(!valid))
            {
                if (GUILayout.Button("測定を開始")) Measure();
            }
        }
        if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Error);
        if (!string.IsNullOrEmpty(result)) EditorGUILayout.HelpBox(result, MessageType.None);
        if (!string.IsNullOrEmpty(savedPath) && GUILayout.Button("保存した結果を表示"))
            EditorUtility.RevealInFinder(savedPath);
        EditorGUILayout.EndScrollView();
    }

    private async void Measure()
    {
        cancellation = new CancellationTokenSource();
        CancellationToken token = cancellation.Token;
        completed = 0;
        result = savedPath = error = null;
        string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string model = Path.Combine(Application.dataPath, "Resources", HardSearchAgentFactory.ModelResourcePath + ".json");
        int count = games;
        int parallelism = workers;
        IProgress<int> progress = new Progress<int>(value =>
        {
            if (this && cancellation?.Token == token)
            {
                completed = value;
                Repaint();
            }
        });
        try
        {
            var summary = await Task.Run(() => CpuStrengthEvaluator.Run(
                model, count, parallelism, progress.Report, token), token);
            token.ThrowIfCancellationRequested();
            result = CpuStrengthReport.Format(summary);
            savedPath = CpuStrengthReport.SaveNew(root, summary, result);
            Debug.Log(result + "\n" + savedPath);
        }
        catch (OperationCanceledException)
        {
            result = "測定を中止しました。途中の勝敗は集計していません。";
        }
        catch (Exception exception)
        {
            error = (result == null ? "測定に失敗しました。" : "結果を保存できませんでした。") +
                "\n" + exception.GetBaseException().Message;
            Debug.LogException(exception);
        }
        finally
        {
            cancellation.Dispose();
            cancellation = null;
            if (this) Repaint();
        }
    }
}
