using System;
using System.IO;
using System.Text;

namespace Goryujin.AI
{
    /// <summary>配布時に確定した採用記録。モデルファイルと独立してPlayerに組み込む。</summary>
    public static partial class HardModelRelease
    {
        // 記録のないチェックアウトでもコンパイルできるが、HARDは開始できない。
        static partial void GetRecord(ref string encoded, ref string digest);

        public static HardModelManifest RequireRecord()
        {
            return ReadRecord() ?? throw new InvalidDataException("HARDの正式採用記録が未収録です。");
        }

        public static HardModelManifest ReadRecord()
        {
            string encoded = null;
            string digest = null;
            GetRecord(ref encoded, ref digest);
            if (encoded == null && digest == null) return null;
            return HardModelManifest.Parse(
                new UTF8Encoding(false, true).GetString(Convert.FromBase64String(encoded)), digest);
        }

        public static void RequireCurrent(HardModelManifest release, HardModelManifest current)
        {
            if (release == null || current == null || release.Text != current.Text)
                throw new InvalidDataException("収録したHARD採用記録が現在の正式採用記録と違います。");
        }

        public static MctsAgent CreateAgent(HardModelManifest release, byte[] data)
        {
            if (release == null) throw new InvalidDataException("HARD採用記録がありません。");
            return HardSearchAgentFactory.Create(release.LoadModel(data));
        }
    }
}
