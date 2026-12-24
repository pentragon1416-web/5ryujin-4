using System;
using System.IO;
using System.Text;
using Goryujin.AI;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>モデルの配布許可・配置は別工程。ここでは正式採用記録だけを取り込む。</summary>
public sealed class HardModelBuildCheck : IPreprocessBuildWithReport
{
    private const string Binding = "Assets/Scripts/AI/Agents/HardModelRelease.Generated.cs";
    private const string AssetPath = "Assets/Resources/" + HardSearchAgentFactory.HardResourcePath + ".bytes";
    public int callbackOrder => int.MaxValue;

    private static HardModelManifest ReadCurrent()
    {
        return new HardModelRepository("TrainingArtifacts/Hard").RequireCurrentManifest();
    }

    private static void VerifyAsset(HardModelManifest record)
    {
        var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(AssetPath);
        if (asset == null) throw new InvalidDataException("正式HARDモデルが未収録です。" + AssetPath);
        record.LoadModel(File.ReadAllBytes(AssetPath));
        record.LoadModel(asset.bytes);
    }

    [MenuItem("Tools/五竜陣/HARD収録モデルを照合して採用記録を組み込む")]
    private static void PrepareRecord()
    {
        var record = ReadCurrent();
        VerifyAsset(record);
        if (!EditorUtility.DisplayDialog("HARD採用記録の組込み",
            record.ModelId + "\n" + record.Sha256 + "\n配布用の採用記録を生成します。", "生成", "中止"))
            return;

        // IDなどを直接コードに展開しない。モデル本体・棋譜・ローカルパスは含めない。
        HardModelRelease.RequireCurrent(record, ReadCurrent());
        VerifyAsset(record);
        string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(record.Text));
        string code = "// Auto-generated HARD adoption record\n"
            + "namespace Goryujin.AI { public static partial class HardModelRelease {\n"
            + "static partial void GetRecord(ref string encoded, ref string digest) {\n"
            + "encoded = \"" + encoded + "\";\ndigest = \"" + record.Digest + "\";\n} } }\n";
        string pending = Binding + ".tmp";
        File.WriteAllText(pending, code, new UTF8Encoding(false));
        if (File.Exists(Binding)) File.Replace(pending, Binding, null);
        else File.Move(pending, Binding);
        AssetDatabase.ImportAsset(Binding, ImportAssetOptions.ForceUpdate);
    }

    public void OnPreprocessBuild(BuildReport report)
    {
        try
        {
            var release = HardModelRelease.ReadRecord();
            if (release == null && !File.Exists(Binding) && !File.Exists(AssetPath))
            {
                Debug.LogWarning("HARDモデルと採用記録は未収録です。HARD対戦は開始できません。");
                return;
            }
            if (release == null) throw new InvalidDataException("HARD採用記録がありません。");
            HardModelRelease.RequireCurrent(release, ReadCurrent());
            VerifyAsset(release);
        }
        catch (Exception error)
        {
            throw new BuildFailedException("HARD収録検査に失敗しました。" + error.Message);
        }
    }
}
